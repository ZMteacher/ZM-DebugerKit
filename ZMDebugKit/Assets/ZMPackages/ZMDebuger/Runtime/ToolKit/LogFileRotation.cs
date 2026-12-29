using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;

namespace ZM.DebugerKit
{
    /// <summary>
    /// 日志文件创建、按字节轮转与懒校验清理执行器：
    /// 1. 使用 FileMode.CreateNew + FileShare.Read 避免同名接管及写入期外部篡改，同时允许只读查看；
    /// 2. 清理时先按状态/元数据/过期/数量筛选候选，仅对准备删除的候选读取内容验证身份；
    /// 3. 候选校验失败时重算受管限额，绝不为了凑数量误删更新的真实受管日志；
    /// 4. 支持分批增量清理，避免清理长期阻塞新日志写入。
    /// </summary>
    internal sealed class LogFileRotation
    {
        private const int MaxShardSearchLimit = 100000;

        private sealed class PendingCleanupPlan
        {
            public List<ManagedFileRecord> Records;
            public string ActiveFileName;
            public Queue<ManagedFileRecord> ExpiredCandidates;
            public Queue<ManagedFileRecord> OverflowOrderedCandidates;
            public int RemainingManagedTotal;
            public bool ManifestDirty;
        }

        private readonly string mSaveDirectoryFullPath;
        private readonly long mMaxFileSizeBytes;
        private readonly int mMaxManagedFileCount;
        private readonly int mMaxFileRetentionDays;
        private readonly Func<DateTime> mUtcNowProvider;
        private readonly LogFileManifest mManifest;
        private readonly Action<string> mReportCleanupWarningOnce;
        private readonly UTF8Encoding mUtf8NoBom = new UTF8Encoding(false);

        private string mBaseFileStem;
        private string mBaseFileExtension;
        private volatile string mCurrentFileName;
        private string mCurrentFileId;
        private long mCurrentFileCreatedUtcTicks;
        private int mCurrentShardIndex;
        private long mCurrentFileBytes;
        private int mCurrentFileEntries;

        private FileStream mFileStream;
        private StreamWriter mStreamWriter;
        private PendingCleanupPlan mPendingCleanup;

        private int mHistoryFilesReadCount;
        private long mHistoryBytesReadTotal;
        private int mTemporarilyUnverifiableCount;
        private long mRetainedUndeletableBytes;

        internal LogFileRotation(
            string saveDirectoryFullPath,
            long maxFileSizeBytes,
            int maxManagedFileCount,
            int maxFileRetentionDays,
            Func<DateTime> utcNowProvider,
            LogFileManifest manifest,
            Action<string> reportCleanupWarningOnce)
        {
            mSaveDirectoryFullPath = saveDirectoryFullPath;
            mMaxFileSizeBytes = Math.Max(256L, maxFileSizeBytes);
            mMaxManagedFileCount = Math.Max(1, maxManagedFileCount);
            mMaxFileRetentionDays = Math.Max(1, maxFileRetentionDays);
            mUtcNowProvider = utcNowProvider;
            mManifest = manifest;
            mReportCleanupWarningOnce = reportCleanupWarningOnce;
        }

        internal string CurrentFilePath
        {
            get
            {
                string currentName = mCurrentFileName;
                return string.IsNullOrEmpty(mSaveDirectoryFullPath) || string.IsNullOrEmpty(currentName)
                    ? null
                    : Path.Combine(mSaveDirectoryFullPath, currentName);
            }
        }

        internal bool HasPendingCleanup => mPendingCleanup != null
            && (mPendingCleanup.ExpiredCandidates.Count > 0
                || (mPendingCleanup.RemainingManagedTotal > mMaxManagedFileCount && mPendingCleanup.OverflowOrderedCandidates.Count > 0));

        internal int HistoryFilesReadCount => Volatile.Read(ref mHistoryFilesReadCount);
        internal long HistoryBytesReadTotal => Interlocked.Read(ref mHistoryBytesReadTotal);
        internal int TemporarilyUnverifiableCount => Volatile.Read(ref mTemporarilyUnverifiableCount);

        internal void OpenInitialFile(string safeRequestedFileName)
        {
            string actualFileName = CreateNewNonConflictingFile(safeRequestedFileName);
            mBaseFileStem = Path.GetFileNameWithoutExtension(actualFileName);
            mBaseFileExtension = Path.GetExtension(actualFileName);
            if (string.IsNullOrEmpty(mBaseFileExtension))
            {
                mBaseFileExtension = ".log";
            }

            RegisterActiveAndPrepareCleanup(actualFileName, mCurrentFileId, mCurrentFileCreatedUtcTicks, closedFileToSeal: null);
        }

        internal void WriteFormattedEntry(string formattedEntry)
        {
            int entryUtf8Bytes = mUtf8NoBom.GetByteCount(formattedEntry);
            if (mCurrentFileEntries > 0 && mCurrentFileBytes + entryUtf8Bytes > mMaxFileSizeBytes)
            {
                Rotate();
            }

            mStreamWriter.Write(formattedEntry);
            mCurrentFileBytes += entryUtf8Bytes;
            mCurrentFileEntries++;
        }

        internal void Flush()
        {
            if (mStreamWriter != null)
            {
                mStreamWriter.Flush();
            }
        }

        /// <summary>
        /// 增量处理最多 maxCandidates 个待删候选（仅在准备删除时读取内容验证身份）。
        /// </summary>
        internal void ProcessPendingCleanupBatch(int maxCandidates)
        {
            PendingCleanupPlan plan = mPendingCleanup;
            if (plan == null || maxCandidates <= 0)
            {
                return;
            }

            int processed = 0;

            // 1. 先处理过期候选
            while (processed < maxCandidates && plan.ExpiredCandidates.Count > 0)
            {
                ManagedFileRecord candidate = plan.ExpiredCandidates.Dequeue();
                processed++;
                VerifyAndTryDeleteCandidate(plan, candidate, countsTowardQuota: false);
            }

            // 2. 再按时间从旧到新处理超量候选；若某候选校验失败则重算受管总数，绝不凑数误删更新的真实受管文件
            while (processed < maxCandidates
                   && plan.RemainingManagedTotal > mMaxManagedFileCount
                   && plan.OverflowOrderedCandidates.Count > 0)
            {
                ManagedFileRecord candidate = plan.OverflowOrderedCandidates.Dequeue();
                processed++;
                VerifyAndTryDeleteCandidate(plan, candidate, countsTowardQuota: true);
            }

            bool finished = plan.ExpiredCandidates.Count == 0
                && (plan.RemainingManagedTotal <= mMaxManagedFileCount || plan.OverflowOrderedCandidates.Count == 0);

            if (finished)
            {
                if (plan.ManifestDirty)
                {
                    mManifest.Save(plan.Records);
                }
                mPendingCleanup = null;
            }
            else if (plan.ManifestDirty)
            {
                mManifest.Save(plan.Records);
                plan.ManifestDirty = false;
            }
        }

        internal void CloseAndSeal(bool writeFailed, Action<Exception> onCloseException)
        {
            if (mPendingCleanup != null && mPendingCleanup.ManifestDirty)
            {
                mManifest.Save(mPendingCleanup.Records);
                mPendingCleanup.ManifestDirty = false;
            }
            mPendingCleanup = null;

            string closingFile = mCurrentFileName;
            string closingFileId = mCurrentFileId;
            long closingCreatedTicks = mCurrentFileCreatedUtcTicks;
            CloseStreamSafely(writeFailed, onCloseException);

            if (!string.IsNullOrEmpty(closingFile) && LogFileManifest.IsAllowedManagedLogFileName(closingFile))
            {
                ManagedFileRecord sealedRecord = mManifest.BuildClosedRecord(closingFile, closingFileId, closingCreatedTicks);
                if (sealedRecord != null)
                {
                    List<ManagedFileRecord> records = mManifest.Load(out _);
                    LogFileManifest.Upsert(records, sealedRecord);
                    mManifest.Save(records);
                }
            }
        }

        internal void CloseStreamSafely(bool writeFailed, Action<Exception> onCloseException)
        {
            StreamWriter writer = mStreamWriter;
            FileStream stream = mFileStream;
            mStreamWriter = null;
            mFileStream = null;

            if (writer != null)
            {
                try
                {
                    if (!writeFailed)
                    {
                        writer.Flush();
                    }
                }
                catch (Exception ex)
                {
                    onCloseException?.Invoke(ex);
                }

                try
                {
                    writer.Dispose();
                }
                catch (Exception ex)
                {
                    onCloseException?.Invoke(ex);
                }
            }
            else if (stream != null)
            {
                try
                {
                    stream.Dispose();
                }
                catch (Exception ex)
                {
                    onCloseException?.Invoke(ex);
                }
            }
        }

        private void Rotate()
        {
            long safetyByteBudget = mMaxFileSizeBytes * Math.Max(2L, mMaxManagedFileCount * 2L);
            if (Interlocked.Read(ref mRetainedUndeletableBytes) >= safetyByteBudget)
            {
                throw new IOException("受管日志目录因存在持续无法验证或无法删除的旧日志已达安全磁盘预算，已暂停继续创建新分片以防磁盘无限增长（Console 与调试面板不受影响）。");
            }

            string previousFileName = mCurrentFileName;
            string previousFileId = mCurrentFileId;
            long previousCreatedTicks = mCurrentFileCreatedUtcTicks;

            Flush();
            CloseStreamSafely(writeFailed: false, onCloseException: null);

            ManagedFileRecord sealedPrevious = mManifest.BuildClosedRecord(previousFileName, previousFileId, previousCreatedTicks);
            string nextFileName = AllocateAndCreateNextShard();
            RegisterActiveAndPrepareCleanup(nextFileName, mCurrentFileId, mCurrentFileCreatedUtcTicks, sealedPrevious);
        }

        private void RegisterActiveAndPrepareCleanup(
            string activeFileName,
            string activeFileId,
            long activeCreatedTicks,
            ManagedFileRecord closedFileToSeal)
        {
            List<ManagedFileRecord> records = mManifest.Load(out bool manifestValid);

            if (closedFileToSeal != null)
            {
                LogFileManifest.Upsert(records, closedFileToSeal);
            }

            if (LogFileManifest.IsAllowedManagedLogFileName(activeFileName))
            {
                LogFileManifest.Upsert(records, mManifest.BuildActiveRecord(activeFileName, activeFileId, activeCreatedTicks));
            }

            if (manifestValid)
            {
                mPendingCleanup = BuildLazyCleanupPlan(records, activeFileName);
            }
            else
            {
                mPendingCleanup = null;
            }

            mManifest.Save(records);
        }

        /// <summary>
        /// 纯元数据筛选待删候选（0 次历史文件内容读取）。
        /// </summary>
        private PendingCleanupPlan BuildLazyCleanupPlan(List<ManagedFileRecord> records, string activeFileName)
        {
            DateTime utcNow = mUtcNowProvider != null ? mUtcNowProvider() : DateTime.UtcNow;
            TimeSpan maxAge = TimeSpan.FromDays(mMaxFileRetentionDays);

            Queue<ManagedFileRecord> expiredQueue = new Queue<ManagedFileRecord>();
            List<(ManagedFileRecord record, DateTime lastWriteUtc)> nonExpiredClosed =
                new List<(ManagedFileRecord, DateTime)>();

            for (int i = records.Count - 1; i >= 0; i--)
            {
                ManagedFileRecord record = records[i];
                if (string.Equals(record.FileName, activeFileName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                // 未关闭（异常中断遗留）文件保守保留且不计入受管上限
                if (!record.IsClosed)
                {
                    continue;
                }

                // 仅用路径与文件元数据做轻量预筛（不读取内容）
                if (!mManifest.PassesMetadataPreCheck(record, activeFileName, out _, out DateTime lastWriteUtc))
                {
                    // 已不存在或元数据已明确失配（归属不明/被外部改写）：解除受管记录、保留磁盘文件、不计入受管上限
                    records.RemoveAt(i);
                    continue;
                }

                if (utcNow - lastWriteUtc > maxAge)
                {
                    expiredQueue.Enqueue(record);
                }
                else
                {
                    nonExpiredClosed.Add((record, lastWriteUtc));
                }
            }

            // 当前活跃文件计入受管上限（+1）
            int remainingManagedTotal = nonExpiredClosed.Count + 1;
            Queue<ManagedFileRecord> overflowQueue = new Queue<ManagedFileRecord>();

            if (remainingManagedTotal > mMaxManagedFileCount)
            {
                nonExpiredClosed.Sort((a, b) => a.lastWriteUtc.CompareTo(b.lastWriteUtc));
                for (int i = 0; i < nonExpiredClosed.Count; i++)
                {
                    overflowQueue.Enqueue(nonExpiredClosed[i].record);
                }
            }

            if (expiredQueue.Count == 0 && overflowQueue.Count == 0)
            {
                // 没有任何需要删除的候选：完全跳过所有历史文件内容读取！
                return null;
            }

            return new PendingCleanupPlan
            {
                Records = records,
                ActiveFileName = activeFileName,
                ExpiredCandidates = expiredQueue,
                OverflowOrderedCandidates = overflowQueue,
                RemainingManagedTotal = remainingManagedTotal,
                ManifestDirty = false
            };
        }

        private void VerifyAndTryDeleteCandidate(PendingCleanupPlan plan, ManagedFileRecord candidate, bool countsTowardQuota)
        {
            CandidateVerificationOutcome outcome = mManifest.VerifyCandidateOwnershipBeforeDelete(
                candidate,
                plan.ActiveFileName,
                out string fullPath,
                out long bytesRead);

            if (bytesRead > 0 || outcome == CandidateVerificationOutcome.VerifiedDeletable)
            {
                Interlocked.Increment(ref mHistoryFilesReadCount);
                Interlocked.Add(ref mHistoryBytesReadTotal, bytesRead);
            }

            if (outcome == CandidateVerificationOutcome.IdentityMismatch)
            {
                // 身份明确不符（非框架原文件或空文件无原生身份）：保留磁盘文件，解除受管记录并从受管总数扣除（绝不凑数误删更新的真实日志）
                LogFileManifest.Remove(plan.Records, candidate.FileName);
                plan.ManifestDirty = true;
                if (countsTowardQuota && plan.RemainingManagedTotal > 1)
                {
                    plan.RemainingManagedTotal--;
                }
                return;
            }

            if (outcome == CandidateVerificationOutcome.TemporarilyUnverifiable)
            {
                // 暂时无法验证（身份读取失败或文件被占用）：保守保留文件与清单记录，不凑数删其他有效日志，计入不可清理字节防无限增长
                Interlocked.Increment(ref mTemporarilyUnverifiableCount);
                Interlocked.Add(ref mRetainedUndeletableBytes, Math.Max(0L, candidate.ByteLength));
                if (countsTowardQuota && plan.RemainingManagedTotal > 1)
                {
                    plan.RemainingManagedTotal--;
                }
                return;
            }

            if (TryDeleteFile(fullPath))
            {
                LogFileManifest.Remove(plan.Records, candidate.FileName);
                plan.ManifestDirty = true;
                if (countsTowardQuota && plan.RemainingManagedTotal > 1)
                {
                    plan.RemainingManagedTotal--;
                }
            }
            else
            {
                // 删除失败（如被外部锁住）：保留记录，计入不可清理字节，不凑数删其他有效日志
                Interlocked.Add(ref mRetainedUndeletableBytes, Math.Max(0L, candidate.ByteLength));
                if (countsTowardQuota && plan.RemainingManagedTotal > 1)
                {
                    plan.RemainingManagedTotal--;
                }
            }
        }

        private string CreateNewNonConflictingFile(string requestedFileName)
        {
            string candidate = requestedFileName;
            string stem = Path.GetFileNameWithoutExtension(requestedFileName);
            string ext = Path.GetExtension(requestedFileName);

            for (int attempt = 0; attempt <= MaxShardSearchLimit; attempt++)
            {
                if (attempt > 0)
                {
                    candidate = $"{stem}.{attempt:D3}{ext}";
                }

                if (TryCreateNewFile(candidate))
                {
                    return candidate;
                }
            }

            string fallback = $"{stem}.{DateTime.UtcNow.Ticks}{ext}";
            if (TryCreateNewFile(fallback))
            {
                return fallback;
            }

            throw new IOException($"无法在目录中创建不冲突的新日志文件：{requestedFileName}");
        }

        private string AllocateAndCreateNextShard()
        {
            for (int attempt = 0; attempt < MaxShardSearchLimit; attempt++)
            {
                mCurrentShardIndex++;
                string candidate = $"{mBaseFileStem}.part{mCurrentShardIndex:D3}{mBaseFileExtension}";
                if (TryCreateNewFile(candidate))
                {
                    return candidate;
                }
            }

            string fallback = $"{mBaseFileStem}.part{DateTime.UtcNow.Ticks}{mBaseFileExtension}";
            if (TryCreateNewFile(fallback))
            {
                return fallback;
            }

            throw new IOException("无法分配新的日志轮转分片文件。");
        }

        private bool TryCreateNewFile(string fileName)
        {
            string fullPath = Path.Combine(mSaveDirectoryFullPath, fileName);
            if (File.Exists(fullPath))
            {
                return false;
            }

            try
            {
                // FileMode.CreateNew 防同名接管；FileShare.Read 允许外部只读查看并拒绝外部并发写入
                FileStream stream = new FileStream(fullPath, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
                StreamWriter writer = new StreamWriter(stream, mUtf8NoBom);

                mFileStream = stream;
                mStreamWriter = writer;
                mCurrentFileName = fileName;
                mCurrentFileId = mManifest.TryGetFileIdFromOpenStream(stream);
                mCurrentFileBytes = 0;
                mCurrentFileEntries = 0;
                mCurrentFileCreatedUtcTicks = SafeGetCreationTimeUtcTicks(fullPath);
                return true;
            }
            catch (IOException) when (File.Exists(fullPath))
            {
                return false;
            }
        }

        private bool TryDeleteFile(string fullPath)
        {
            try
            {
                if (File.Exists(fullPath))
                {
                    File.Delete(fullPath);
                }
                return true;
            }
            catch (Exception ex)
            {
                mReportCleanupWarningOnce?.Invoke(
                    $"[ZMDebugKit] 清理过期受管日志文件失败（{ex.GetType().Name}），不影响当前日志写入。");
                return false;
            }
        }

        private static long SafeGetCreationTimeUtcTicks(string fullPath)
        {
            try
            {
                return File.GetCreationTimeUtc(fullPath).Ticks;
            }
            catch
            {
                return DateTime.UtcNow.Ticks;
            }
        }
    }
}
