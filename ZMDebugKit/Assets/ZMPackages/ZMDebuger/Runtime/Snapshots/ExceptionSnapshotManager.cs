using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using UnityEngine;

namespace ZM.DebugerKit
{
    /// <summary>
    /// F06 异常专项记录与现场快照管理器：
    /// - 精确按 SequenceId 截取触发前最多 100 条上下文（多线程后续日志绝不混入），触发事件独立列示一次
    /// - 相同异常 30 秒内合并计数
    /// - 独立失败封闭脱敏（异常一律替换为 [CONTENT FILTER FAILED]，严禁回退原文）
    /// - 默认关闭磁盘快照（测试预设可开启）；磁盘写入走独立小队列，单份 ≤ 512 KiB，最多 10 份，总量 ≤ 5 MiB，只清理自身清单受管文件
    /// - 说明：原生崩溃、强制结束进程及系统强杀不能保证拿到完整快照
    /// </summary>
    internal sealed class ExceptionSnapshotManager
    {
        internal const int DefaultContextEventLimit = 100;
        internal const int DefaultContextBytesLimit = 256 * 1024;
        internal const int MaxSingleSnapshotBytes = 512 * 1024;
        internal const int MaxManagedSnapshotFiles = 10;
        internal const long MaxTotalSnapshotBytes = 5L * 1024 * 1024;
        internal const int MaxWriteQueueCount = 16;
        internal const double DefaultCoalesceWindowSeconds = 30.0;
        internal const string SnapshotFilterFailedPlaceholder = "[CONTENT FILTER FAILED]";
        internal const string SnapshotManifestFileName = ".zmlog_snapshots_manifest.txt";
        private const string ManifestHeader = "#ZMLOG_SNAPSHOT_MANIFEST_V1";

        private static readonly ExceptionSnapshotManager sShared = new ExceptionSnapshotManager();
        internal static ExceptionSnapshotManager Shared => sShared;

        private static readonly char[] PathSeparatorChars = { '/', '\\' };
        private static readonly char[] LineBreakChars = { '\r', '\n' };

        private sealed class WriterWorker
        {
            private readonly ExceptionSnapshotManager mOwner;
            private readonly string mDirectory;
            private readonly object mQueueSync = new object();
            private readonly ConcurrentQueue<ExceptionSnapshotRecord> mQueue = new ConcurrentQueue<ExceptionSnapshotRecord>();
            private AutoResetEvent mSignal = new AutoResetEvent(false);
            private readonly Thread mThread;
            private volatile bool mStopRequested;
            private int mStopStarted;
            private int mSharedUsers = 2; // 1: Stop 控制方; 1: 后台线程
            private int mEnqueuedCount;
            private int mInFlightWrites;

            internal string Directory => mDirectory;
            internal bool HasPendingWrites => (mThread != null && mThread.IsAlive) && (!mQueue.IsEmpty || Volatile.Read(ref mInFlightWrites) > 0);

            internal WriterWorker(ExceptionSnapshotManager owner, string directory)
            {
                mOwner = owner;
                mDirectory = directory;
                mThread = new Thread(RunLoop)
                {
                    Name = "ZMDebugKit.SnapshotWriter",
                    IsBackground = true
                };
                mThread.Start();
            }

            internal bool TryEnqueue(ExceptionSnapshotRecord snapshot)
            {
                lock (mQueueSync)
                {
                    if (mStopRequested)
                    {
                        return false;
                    }

                    if (Interlocked.Increment(ref mEnqueuedCount) > MaxWriteQueueCount)
                    {
                        Interlocked.Decrement(ref mEnqueuedCount);
                        Interlocked.Increment(ref mOwner.mDroppedWriteCount);
                        mOwner.ReportRateLimitedWarning("[ZMDebugKit] 异常快照写入队列已满，已丢弃超出限额的落盘任务（内存快照仍保留）。");
                        return false;
                    }

                    Interlocked.Increment(ref mInFlightWrites);
                    mQueue.Enqueue(snapshot);
                }

                TrySignal();
                return true;
            }

            internal void Stop(int joinTimeoutMs)
            {
                if (Interlocked.Exchange(ref mStopStarted, 1) != 0)
                {
                    return;
                }

                lock (mQueueSync)
                {
                    mStopRequested = true;
                }
                TrySignal();

                if (mThread != null && mThread.IsAlive && !ReferenceEquals(Thread.CurrentThread, mThread))
                {
                    mThread.Join(Math.Max(0, joinTimeoutMs));
                }

                ReleaseSharedHandle();
            }

            private void RunLoop()
            {
                try
                {
                    while (true)
                    {
                        while (mQueue.TryDequeue(out ExceptionSnapshotRecord snapshot))
                        {
                            Interlocked.Decrement(ref mEnqueuedCount);
                            try
                            {
                                mOwner.WriteSnapshotToDiskSafely(snapshot, mDirectory);
                            }
                            finally
                            {
                                Interlocked.Decrement(ref mInFlightWrites);
                            }

                            if (mStopRequested)
                            {
                                break;
                            }
                        }

                        if (mStopRequested)
                        {
                            // 若退出前仍有残余未写条目，只清队列与计数避免旧线程拖死后续会话
                            while (mQueue.TryDequeue(out _))
                            {
                                Interlocked.Decrement(ref mEnqueuedCount);
                                Interlocked.Decrement(ref mInFlightWrites);
                            }
                            break;
                        }

                        AutoResetEvent sig = mSignal;
                        if (sig == null)
                        {
                            break;
                        }

                        try
                        {
                            sig.WaitOne(200);
                        }
                        catch (ObjectDisposedException)
                        {
                            break;
                        }
                    }
                }
                finally
                {
                    ReleaseSharedHandle();
                }
            }

            private void TrySignal()
            {
                AutoResetEvent sig = mSignal;
                if (sig == null) return;
                try { sig.Set(); } catch (ObjectDisposedException) { }
            }

            private void ReleaseSharedHandle()
            {
                if (Interlocked.Decrement(ref mSharedUsers) == 0)
                {
                    AutoResetEvent sig = Interlocked.Exchange(ref mSignal, null);
                    if (sig != null)
                    {
                        try { sig.Dispose(); } catch { }
                    }
                }
            }
        }

        private readonly object mStateLock = new object();
        private readonly List<ExceptionSnapshotRecord> mMemorySnapshots = new List<ExceptionSnapshotRecord>();

        private WriterWorker mActiveWorker;
        private int mSessionGeneration;
        private volatile bool mDiskPersistenceEnabled;
        private volatile bool mIncludeNormalError;
        private volatile bool mSubscribed;
        private volatile bool mQuittingHooked;
        private string mSnapshotDirectory;
        private Func<string, string> mSanitizer;
        private Func<double> mMonotonicSecondsProvider = DefaultMonotonicSeconds;
        private string mCachedAppVersion = "未采集";
        private string mCachedBuildId = "未采集";
        private long mLastDiagnosticWarningTicks;
        private int mDroppedWriteCount;
        private volatile string mLastWriteError;

        internal bool DiskPersistenceEnabled => mDiskPersistenceEnabled;
        internal int DroppedWriteCount => Volatile.Read(ref mDroppedWriteCount);
        internal string LastWriteError => mLastWriteError;
        internal Func<double> MonotonicSecondsProvider
        {
            get => mMonotonicSecondsProvider;
            set => mMonotonicSecondsProvider = value ?? DefaultMonotonicSeconds;
        }

        private void EnsureQuittingHook()
        {
            if (mQuittingHooked) return;
            mQuittingHooked = true;
            Application.quitting -= OnApplicationQuitting;
            Application.quitting += OnApplicationQuitting;
        }

        private void OnApplicationQuitting()
        {
            ShutdownAndReset();
        }

        internal void ConfigureFromConfig(LogConfig config, string customSnapshotDirectory = null)
        {
            CaptureMainThreadAppInfo();
            EnsureQuittingHook();
            bool enableCapture = config != null && config.openLog;
            bool enableDisk = enableCapture
                              && config.enableExceptionSnapshots
                              && config.logSave
                              && RuntimeHudUIKit.SupportsBackgroundFileThreads;
            bool includeError = enableCapture && config.snapshotIncludeError;
            Func<string, string> sanitizer = config?.snapshotAndExportFilter;

            string dir = customSnapshotDirectory;
            if (string.IsNullOrWhiteSpace(dir))
            {
                string baseDir = config != null ? config.logFileSavePath : Application.persistentDataPath;
                dir = Path.Combine(baseDir ?? string.Empty, "ZMDebugSnapshots");
            }

            WriterWorker workerToStop = null;
            lock (mStateLock)
            {
                mIncludeNormalError = includeError;
                mSanitizer = sanitizer;
                mSnapshotDirectory = dir;
                mDiskPersistenceEnabled = enableDisk;

                if (enableCapture && !mSubscribed)
                {
                    mSubscribed = true;
                    LogEventHub.Subscribe(OnLogEvent);
                }
                else if (!enableCapture && mSubscribed)
                {
                    mSubscribed = false;
                    LogEventHub.Unsubscribe(OnLogEvent);
                    mSessionGeneration++;
                }

                if (enableDisk)
                {
                    if (mActiveWorker != null && !string.Equals(mActiveWorker.Directory, dir, StringComparison.Ordinal))
                    {
                        workerToStop = mActiveWorker;
                        mActiveWorker = null;
                    }

                    if (mActiveWorker == null)
                    {
                        mActiveWorker = new WriterWorker(this, dir);
                    }
                }
                else if (mActiveWorker != null)
                {
                    workerToStop = mActiveWorker;
                    mActiveWorker = null;
                }
            }

            workerToStop?.Stop(500);
        }

        internal void ShutdownAndReset()
        {
            WriterWorker workerToStop;
            lock (mStateLock)
            {
                if (mSubscribed)
                {
                    mSubscribed = false;
                    LogEventHub.Unsubscribe(OnLogEvent);
                }

                mSessionGeneration++;
                mDiskPersistenceEnabled = false;
                workerToStop = mActiveWorker;
                mActiveWorker = null;
                mMemorySnapshots.Clear();
                mSanitizer = null;
                mIncludeNormalError = false;
                mSnapshotDirectory = null;
            }

            workerToStop?.Stop(500);

            Interlocked.Exchange(ref mDroppedWriteCount, 0);
            Interlocked.Exchange(ref mLastDiagnosticWarningTicks, 0);
            mLastWriteError = null;
            mMonotonicSecondsProvider = DefaultMonotonicSeconds;
        }

        internal int SnapshotCount
        {
            get
            {
                lock (mStateLock)
                {
                    return mMemorySnapshots.Count;
                }
            }
        }

        internal List<ExceptionSnapshotRecord> GetSnapshots()
        {
            lock (mStateLock)
            {
                return new List<ExceptionSnapshotRecord>(mMemorySnapshots);
            }
        }

        internal void CopySnapshotsTo(List<ExceptionSnapshotRecord> destination)
        {
            if (destination == null) return;
            destination.Clear();
            lock (mStateLock)
            {
                for (int i = 0; i < mMemorySnapshots.Count; i++)
                {
                    destination.Add(mMemorySnapshots[i]);
                }
            }
        }

        internal bool WaitForPendingWrites(int timeoutMs = 3000)
        {
            WriterWorker worker;
            lock (mStateLock)
            {
                worker = mActiveWorker;
            }

            if (worker == null || !worker.HasPendingWrites)
            {
                return true;
            }

            if (!RuntimeHudUIKit.SupportsBackgroundFileThreads)
            {
                return !worker.HasPendingWrites;
            }

            Stopwatch sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                if (!worker.HasPendingWrites)
                {
                    return true;
                }
                Thread.Sleep(10);
            }
            return !worker.HasPendingWrites;
        }

        private void CaptureMainThreadAppInfo()
        {
            try
            {
                mCachedAppVersion = string.IsNullOrEmpty(Application.version) ? "未采集" : Application.version;
                mCachedBuildId = string.IsNullOrEmpty(Application.buildGUID) ? "未采集" : Application.buildGUID;
            }
            catch
            {
                // 后台或离线单测维持默认
            }
        }

        internal void OnLogEvent(LogEventRecord record)
        {
            if (record == null || record.Source == LogEventSource.InternalDiagnostic)
            {
                return;
            }

            if (!ShouldTriggerSnapshot(record))
            {
                return;
            }

            CaptureSnapshotForTrigger(record);
        }

        private bool ShouldTriggerSnapshot(LogEventRecord record)
        {
            if (record.UnityLogType == LogType.Exception
                || record.UnityLogType == LogType.Assert
                || record.Level == LogLevel.Fatal)
            {
                return true;
            }

            return mIncludeNormalError && (record.UnityLogType == LogType.Error || record.Level == LogLevel.Error);
        }

        internal ExceptionSnapshotRecord CaptureSnapshotForTrigger(LogEventRecord trigger)
        {
            string exceptionType = ResolveExceptionType(trigger);
            string topStack = ExtractFirstLine(trigger.StackTrace);
            string signature = exceptionType + "|" + (trigger.RawMessage ?? string.Empty) + "|" + topStack;
            double nowMonotonic = mMonotonicSecondsProvider();

            Func<string, string> sanitizer;
            int generation;

            lock (mStateLock)
            {
                sanitizer = mSanitizer;
                generation = mSessionGeneration;

                // 30 秒内相同异常合并计数
                for (int i = mMemorySnapshots.Count - 1; i >= 0; i--)
                {
                    ExceptionSnapshotRecord existing = mMemorySnapshots[i];
                    if (string.Equals(existing.SignatureKey, signature, StringComparison.Ordinal)
                        && (nowMonotonic - existing.CreatedMonotonicSeconds) <= DefaultCoalesceWindowSeconds)
                    {
                        existing.MergedCount++;
                        return existing;
                    }
                }
            }

            // 严格截取触发序号之前的最多 100 条上下文，不混入触发后其他线程日志
            List<LogEventRecord> contextRecords = LogEventHub.CaptureContextBefore(
                trigger.SequenceId,
                DefaultContextEventLimit,
                DefaultContextBytesLimit);

            PerformanceSnapshot perf = PerformanceMonitorService.GetFreshSnapshotForCapture();

            ExceptionSnapshotRecord snapshot = new ExceptionSnapshotRecord
            {
                SchemaVersion = ExceptionSnapshotRecord.CurrentSchemaVersion,
                SnapshotId = $"snap_{trigger.TimestampUtc:yyyyMMdd_HHmmss_fff}_{trigger.SequenceId}",
                TimestampUtc = trigger.TimestampUtc.ToString("O"),
                TriggerSequenceId = trigger.SequenceId,
                ExceptionType = ApplySanitizerFailClosed(sanitizer, exceptionType, "trigger.type"),
                Message = ApplySanitizerFailClosed(sanitizer, trigger.RawMessage, "trigger.message"),
                StackTrace = ApplySanitizerFailClosed(sanitizer, trigger.StackTrace, "trigger.stack"),
                MergedCount = 1,
                AppVersion = mCachedAppVersion,
                BuildIdentifier = mCachedBuildId,
                SceneName = perf != null ? perf.SceneName : PerformanceMonitorService.CachedSceneName,
                DeviceModel = perf != null ? perf.DeviceModel : PerformanceMonitorService.CachedDeviceModel,
                OperatingSystem = perf != null ? perf.OperatingSystem : PerformanceMonitorService.CachedOperatingSystem,
                PerfSampleTimeUtc = perf != null ? perf.SampleTimeUtc.ToString("O") : "未采集",
                PerfSummary = perf != null
                    ? $"FPS={perf.InstantFps:F1}, Avg={perf.AverageFps:F1}, 1%Low={(perf.IsOnePercentLowReady ? perf.OnePercentLowFps.ToString("F1") : "采样中")}, Frame={perf.FrameTimeMs:F2}ms, Managed={(perf.ManagedMemoryBytes / (1024.0 * 1024.0)):F1}MiB, GC={perf.GcCollectionCount}"
                    : "未采集",
                ContextEvents = new List<SnapshotEventItem>(contextRecords.Count),
                SignatureKey = signature,
                CreatedMonotonicSeconds = nowMonotonic
            };

            for (int i = 0; i < contextRecords.Count; i++)
            {
                LogEventRecord e = contextRecords[i];
                snapshot.ContextEvents.Add(new SnapshotEventItem
                {
                    SequenceId = e.SequenceId,
                    TimeUtc = e.TimestampUtc.ToString("O"),
                    ThreadId = e.ThreadId,
                    Level = GetLogLevelName(e.Level),
                    UnityLogType = GetUnityLogTypeName(e.UnityLogType),
                    Module = e.Module,
                    Developer = e.Developer,
                    Source = GetLogSourceName(e.Source),
                    Message = ApplySanitizerFailClosed(sanitizer, e.RawMessage, "context.message"),
                    StackTrace = string.IsNullOrEmpty(e.StackTrace)
                        ? string.Empty
                        : ApplySanitizerFailClosed(sanitizer, e.StackTrace, "context.stack")
                });
            }

            WriterWorker targetWorker = null;
            lock (mStateLock)
            {
                // 若捕获期间发生了会话重置或关闭，放弃陈旧快照
                if (generation != mSessionGeneration)
                {
                    return snapshot;
                }

                // 二次核查 30 秒内并发到达的同签名异常，杜绝 TOCTOU 产生重复快照
                for (int i = mMemorySnapshots.Count - 1; i >= 0; i--)
                {
                    ExceptionSnapshotRecord existing = mMemorySnapshots[i];
                    if (string.Equals(existing.SignatureKey, signature, StringComparison.Ordinal)
                        && (nowMonotonic - existing.CreatedMonotonicSeconds) <= DefaultCoalesceWindowSeconds)
                    {
                        existing.MergedCount++;
                        return existing;
                    }
                }

                mMemorySnapshots.Add(snapshot);
                while (mMemorySnapshots.Count > 32)
                {
                    mMemorySnapshots.RemoveAt(0);
                }

                if (mDiskPersistenceEnabled)
                {
                    targetWorker = mActiveWorker;
                }
            }

            targetWorker?.TryEnqueue(snapshot);
            return snapshot;
        }

        internal static string ApplySanitizerFailClosed(Func<string, string> sanitizer, string input, string fieldCategory)
        {
            if (sanitizer == null)
            {
                return input ?? string.Empty;
            }

            try
            {
                string filtered = sanitizer(input ?? string.Empty);
                return filtered ?? string.Empty;
            }
            catch (Exception ex)
            {
                // 严禁回退原文，严禁打印原始消息或异常详情文本，防递归
                sShared.ReportRateLimitedWarning($"[ZMDebugKit] 快照脱敏回调失败（字段：{fieldCategory}，异常类型：{ex.GetType().Name}），已使用安全占位符替换。");
                return SnapshotFilterFailedPlaceholder;
            }
        }

        private void WriteSnapshotToDiskSafely(ExceptionSnapshotRecord snapshot, string dir)
        {
            if (string.IsNullOrWhiteSpace(dir))
            {
                return;
            }

            try
            {
                Directory.CreateDirectory(dir);
                string json = SerializeBoundedJson(snapshot, MaxSingleSnapshotBytes);
                byte[] bytes = Encoding.UTF8.GetBytes(json);

                string fileName = BuildUniqueSnapshotFileName(dir, snapshot.SnapshotId);
                string fullPath = Path.Combine(dir, fileName);

                using (FileStream fs = new FileStream(fullPath, FileMode.CreateNew, FileAccess.Write, FileShare.Read))
                {
                    fs.Write(bytes, 0, bytes.Length);
                    fs.Flush();
                }

                snapshot.DiskFilePath = fullPath;
                UpdateSnapshotManifestAndCleanup(dir, fileName, bytes.Length);
            }
            catch (Exception ex)
            {
                mLastWriteError = $"{ex.GetType().Name}: {ex.Message}";
                ReportRateLimitedWarning($"[ZMDebugKit] 异常快照写入磁盘失败（{ex.GetType().Name}），已降级为仅内存保留。");
            }
        }

        private static string SerializeBoundedJson(ExceptionSnapshotRecord snapshot, int maxBytes)
        {
            string json = snapshot.ToIndentedJson();
            if (Encoding.UTF8.GetByteCount(json) <= maxBytes)
            {
                return json;
            }

            // 超出单份上限时逐步裁剪最旧上下文并截断堆栈，绝不突破 512 KiB
            ExceptionSnapshotRecord trimmed = new ExceptionSnapshotRecord
            {
                SchemaVersion = snapshot.SchemaVersion,
                SnapshotId = snapshot.SnapshotId,
                TimestampUtc = snapshot.TimestampUtc,
                TriggerSequenceId = snapshot.TriggerSequenceId,
                ExceptionType = snapshot.ExceptionType,
                Message = TruncateString(snapshot.Message, 8192),
                StackTrace = TruncateString(snapshot.StackTrace, 16384),
                MergedCount = snapshot.MergedCount,
                AppVersion = snapshot.AppVersion,
                BuildIdentifier = snapshot.BuildIdentifier,
                SceneName = snapshot.SceneName,
                DeviceModel = snapshot.DeviceModel,
                OperatingSystem = snapshot.OperatingSystem,
                PerfSampleTimeUtc = snapshot.PerfSampleTimeUtc,
                PerfSummary = snapshot.PerfSummary
            };

            for (int i = Math.Max(0, snapshot.ContextEvents.Count - 40); i < snapshot.ContextEvents.Count; i++)
            {
                SnapshotEventItem src = snapshot.ContextEvents[i];
                trimmed.ContextEvents.Add(new SnapshotEventItem
                {
                    SequenceId = src.SequenceId,
                    TimeUtc = src.TimeUtc,
                    ThreadId = src.ThreadId,
                    Level = src.Level,
                    UnityLogType = src.UnityLogType,
                    Module = src.Module,
                    Developer = src.Developer,
                    Source = src.Source,
                    Message = TruncateString(src.Message, 1024),
                    StackTrace = string.Empty
                });
            }

            json = trimmed.ToIndentedJson();
            while (trimmed.ContextEvents.Count > 0 && Encoding.UTF8.GetByteCount(json) > maxBytes)
            {
                int drop = Math.Max(1, trimmed.ContextEvents.Count / 2);
                trimmed.ContextEvents.RemoveRange(0, drop);
                json = trimmed.ToIndentedJson();
            }

            return json;
        }

        private static string BuildUniqueSnapshotFileName(string dir, string snapshotId)
        {
            string safeBase = SanitizeFileName(string.IsNullOrEmpty(snapshotId) ? "snapshot" : snapshotId);
            string candidate = safeBase + ".json";
            if (!File.Exists(Path.Combine(dir, candidate)))
            {
                return candidate;
            }

            for (int i = 1; i <= 100; i++)
            {
                candidate = $"{safeBase}_{i}.json";
                if (!File.Exists(Path.Combine(dir, candidate)))
                {
                    return candidate;
                }
            }

            return $"{safeBase}_{Guid.NewGuid():N}.json";
        }

        private static void UpdateSnapshotManifestAndCleanup(string dir, string newFileName, long newSizeBytes)
        {
            string manifestPath = Path.Combine(dir, SnapshotManifestFileName);
            List<(string name, long size)> managed = LoadSnapshotManifest(manifestPath);
            managed.Add((newFileName, newSizeBytes));

            // 仅清理本模块清单可确认归属且存在的最旧文件，绝不触碰非框架文件
            long totalBytes = 0;
            for (int i = 0; i < managed.Count; i++)
            {
                totalBytes += managed[i].size;
            }

            List<(string name, long size)> retainedLocked = null;
            while (managed.Count > 1 && (managed.Count + (retainedLocked?.Count ?? 0) > MaxManagedSnapshotFiles || totalBytes > MaxTotalSnapshotBytes))
            {
                (string oldName, long oldSize) = managed[0];
                managed.RemoveAt(0);
                totalBytes -= oldSize;

                if (string.IsNullOrEmpty(oldName) || oldName.IndexOfAny(PathSeparatorChars) >= 0)
                {
                    continue;
                }

                string oldPath = Path.Combine(dir, oldName);
                try
                {
                    if (File.Exists(oldPath) && new FileInfo(oldPath).Length == oldSize && IsFrameworkSnapshotJsonFile(oldPath))
                    {
                        File.Delete(oldPath);
                    }
                }
                catch
                {
                    // 临时被占用删除失败时恢复字节统计并保留进清单，继续淘汰下一个可删旧文件避免突破总上限
                    totalBytes += oldSize;
                    if (retainedLocked == null) retainedLocked = new List<(string, long)>();
                    retainedLocked.Add((oldName, oldSize));
                }
            }

            if (retainedLocked != null && retainedLocked.Count > 0)
            {
                retainedLocked.AddRange(managed);
                managed = retainedLocked;
            }

            SaveSnapshotManifest(dir, manifestPath, managed);
        }

        private static List<(string name, long size)> LoadSnapshotManifest(string manifestPath)
        {
            List<(string name, long size)> list = new List<(string, long)>();
            if (!File.Exists(manifestPath))
            {
                return list;
            }

            try
            {
                string[] lines = File.ReadAllLines(manifestPath, Encoding.UTF8);
                if (lines.Length == 0 || !string.Equals(lines[0].Trim(), ManifestHeader, StringComparison.Ordinal))
                {
                    return list;
                }

                for (int i = 1; i < lines.Length; i++)
                {
                    string[] parts = lines[i].Split('|');
                    if (parts.Length == 2
                        && !string.IsNullOrWhiteSpace(parts[0])
                        && parts[0].IndexOfAny(PathSeparatorChars) < 0
                        && long.TryParse(parts[1], out long sz)
                        && sz >= 0)
                    {
                        list.Add((parts[0], sz));
                    }
                }
            }
            catch
            {
                list.Clear();
            }

            return list;
        }

        private static void SaveSnapshotManifest(string dir, string manifestPath, List<(string name, long size)> records)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine(ManifestHeader);
            for (int i = 0; i < records.Count; i++)
            {
                sb.Append(records[i].name).Append('|').Append(records[i].size).AppendLine();
            }

            string tmpPath = Path.Combine(dir, $".zmlog_snapshots_manifest.{Guid.NewGuid():N}.tmp");
            try
            {
                using (FileStream fs = new FileStream(tmpPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    byte[] data = new UTF8Encoding(false).GetBytes(sb.ToString());
                    fs.Write(data, 0, data.Length);
                    fs.Flush();
                }

                if (File.Exists(manifestPath))
                {
                    try
                    {
                        File.Replace(tmpPath, manifestPath, destinationBackupFileName: null, ignoreMetadataErrors: true);
                    }
                    catch (PlatformNotSupportedException)
                    {
                        File.Delete(manifestPath);
                        File.Move(tmpPath, manifestPath);
                    }
                }
                else
                {
                    File.Move(tmpPath, manifestPath);
                }
            }
            catch
            {
                try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
            }
        }

        private void ReportRateLimitedWarning(string warning)
        {
            long now = Stopwatch.GetTimestamp();
            long prev = Interlocked.Read(ref mLastDiagnosticWarningTicks);
            if (prev != 0 && (now - prev) < Stopwatch.Frequency * 5)
            {
                return;
            }

            if (Interlocked.CompareExchange(ref mLastDiagnosticWarningTicks, now, prev) == prev)
            {
                using (LogEventHub.EnterInternalDiagnosticScope())
                {
                    UnityEngine.Debug.LogWarning(warning);
                }
            }
        }

        private static bool IsFrameworkSnapshotJsonFile(string fullPath)
        {
            try
            {
                byte[] buf = new byte[256];
                int read;
                using (FileStream fs = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    read = fs.Read(buf, 0, buf.Length);
                }

                if (read <= 0) return false;
                string preview = Encoding.UTF8.GetString(buf, 0, read);
                return preview.IndexOf("\"SchemaVersion\"", StringComparison.Ordinal) >= 0
                       && preview.IndexOf("\"SnapshotId\"", StringComparison.Ordinal) >= 0;
            }
            catch
            {
                return false;
            }
        }

        private static string ResolveExceptionType(LogEventRecord trigger)
        {
            if (trigger.UnityLogType == LogType.Exception)
            {
                string msg = trigger.RawMessage ?? string.Empty;
                int colon = msg.IndexOf(':');
                if (colon > 0 && colon <= 80 && msg.IndexOf(' ', 0, colon) < 0)
                {
                    return msg.Substring(0, colon);
                }
                return "Exception";
            }

            if (trigger.UnityLogType == LogType.Assert) return "Assert";
            if (trigger.Level == LogLevel.Fatal) return "Fatal";
            return "Error";
        }

        private static string GetLogLevelName(LogLevel level)
        {
            switch (level)
            {
                case LogLevel.Trace: return "Trace";
                case LogLevel.Debug: return "Debug";
                case LogLevel.Info: return "Info";
                case LogLevel.Warning: return "Warning";
                case LogLevel.Error: return "Error";
                case LogLevel.Fatal: return "Fatal";
                case LogLevel.Off: return "Off";
                default: return level.ToString();
            }
        }

        private static string GetUnityLogTypeName(LogType type)
        {
            switch (type)
            {
                case LogType.Log: return "Log";
                case LogType.Warning: return "Warning";
                case LogType.Error: return "Error";
                case LogType.Assert: return "Assert";
                case LogType.Exception: return "Exception";
                default: return type.ToString();
            }
        }

        private static string GetLogSourceName(LogEventSource source)
        {
            switch (source)
            {
                case LogEventSource.Debuger: return "Debuger";
                case LogEventSource.UnityNative: return "UnityNative";
                case LogEventSource.InternalDiagnostic: return "InternalDiagnostic";
                default: return source.ToString();
            }
        }

        private static string ExtractFirstLine(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            int idx = text.IndexOfAny(LineBreakChars);
            return idx >= 0 ? text.Substring(0, idx) : text;
        }

        private static string TruncateString(string text, int maxChars)
        {
            if (string.IsNullOrEmpty(text) || text.Length <= maxChars) return text ?? string.Empty;
            int safeLen = maxChars;
            if (safeLen > 0 && char.IsHighSurrogate(text[safeLen - 1]))
            {
                safeLen--;
            }
            return text.Substring(0, safeLen) + "... [TRUNCATED]";
        }

        private static string SanitizeFileName(string name)
        {
            StringBuilder sb = new StringBuilder(name.Length);
            for (int i = 0; i < name.Length; i++)
            {
                char ch = name[i];
                sb.Append((char.IsLetterOrDigit(ch) || ch == '_' || ch == '-') ? ch : '_');
            }
            return sb.ToString();
        }

        private static double DefaultMonotonicSeconds()
        {
            return Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
        }
    }
}
