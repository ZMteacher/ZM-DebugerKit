using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace ZM.DebugerKit
{
    internal enum FileIdentityProbeStatus
    {
        Available = 0,
        UnavailableOnPlatform = 1,
        ReadFailed = 2
    }

    internal struct FileIdentityProbeResult
    {
        public FileIdentityProbeStatus Status;
        public string FileId;
        public uint LinkCount;
        public bool IsReparsePoint;
    }

    internal interface IFileIdentityProvider
    {
        bool SupportsNativeIdentity { get; }
        FileIdentityProbeResult Probe(FileStream stream);
    }

    internal enum CandidateVerificationOutcome
    {
        VerifiedDeletable = 0,
        IdentityMismatch = 1,
        TemporarilyUnverifiable = 2
    }

    internal sealed class PlatformFileIdentityProvider : IFileIdentityProvider
    {
        internal static readonly PlatformFileIdentityProvider Instance = new PlatformFileIdentityProvider();

        public bool SupportsNativeIdentity
        {
            get
            {
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
                return RuntimeInformation.IsOSPlatform(OSPlatform.Windows);
#else
                return false;
#endif
            }
        }

        public FileIdentityProbeResult Probe(FileStream stream)
        {
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
            if (!SupportsNativeIdentity)
            {
                return new FileIdentityProbeResult
                {
                    Status = FileIdentityProbeStatus.UnavailableOnPlatform,
                    FileId = LogFileManifest.NoFileId,
                    LinkCount = 1,
                    IsReparsePoint = false
                };
            }

            if (stream == null)
            {
                return new FileIdentityProbeResult
                {
                    Status = FileIdentityProbeStatus.ReadFailed,
                    FileId = LogFileManifest.NoFileId,
                    LinkCount = 1,
                    IsReparsePoint = false
                };
            }

            try
            {
                SafeFileHandle handle = stream.SafeFileHandle;
                if (handle == null || handle.IsInvalid || handle.IsClosed)
                {
                    return new FileIdentityProbeResult { Status = FileIdentityProbeStatus.ReadFailed, FileId = LogFileManifest.NoFileId };
                }

                if (!GetFileInformationByHandle(handle, out BY_HANDLE_FILE_INFORMATION info))
                {
                    return new FileIdentityProbeResult { Status = FileIdentityProbeStatus.ReadFailed, FileId = LogFileManifest.NoFileId };
                }

                string fileId = string.Format(
                    CultureInfo.InvariantCulture,
                    "{0:x8}:{1:x8}{2:x8}",
                    info.VolumeSerialNumber,
                    info.FileIndexHigh,
                    info.FileIndexLow);

                return new FileIdentityProbeResult
                {
                    Status = FileIdentityProbeStatus.Available,
                    FileId = fileId,
                    LinkCount = info.NumberOfLinks,
                    IsReparsePoint = (info.FileAttributes & 0x0400u) != 0
                };
            }
            catch
            {
                return new FileIdentityProbeResult { Status = FileIdentityProbeStatus.ReadFailed, FileId = LogFileManifest.NoFileId };
            }
#else
            return new FileIdentityProbeResult
            {
                Status = FileIdentityProbeStatus.UnavailableOnPlatform,
                FileId = LogFileManifest.NoFileId,
                LinkCount = 1,
                IsReparsePoint = false
            };
#endif
        }

#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
        [StructLayout(LayoutKind.Sequential)]
        private struct BY_HANDLE_FILE_INFORMATION
        {
            public uint FileAttributes;
            public uint CreationTimeLow;
            public uint CreationTimeHigh;
            public uint LastAccessTimeLow;
            public uint LastAccessTimeHigh;
            public uint LastWriteTimeLow;
            public uint LastWriteTimeHigh;
            public uint VolumeSerialNumber;
            public uint FileSizeHigh;
            public uint FileSizeLow;
            public uint NumberOfLinks;
            public uint FileIndexHigh;
            public uint FileIndexLow;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetFileInformationByHandle(
            SafeFileHandle hFile,
            out BY_HANDLE_FILE_INFORMATION lpFileInformation);
#endif
    }

    internal sealed class ManagedFileRecord
    {
        public string FileName;
        public bool IsClosed;
        public string FileId;
        public long CreatedUtcTicks;
        public long ByteLength;
        public string Sha256Hex;
        public string RecordMac;
    }

    /// <summary>
    /// 受管日志文件清单与归属证据管理器（V3）：
    /// 1. 写入清单使用同目录唯一名 + FileMode.CreateNew 临时文件，且仅在确认备份文件归属框架后才替换/恢复；
    /// 2. 结合规范化路径、非软链接、允许命名、记录完整性校验、可替换 OS 独立文件身份提供器及内容 SHA-256 判定归属；
    /// 3. 务实平衡跨平台策略：支持原生文件身份的平台（Windows）全量核对 FileId；无原生文件身份的平台（Android/iOS 等）
    ///    保守保留 0 字节空文件，非空受管日志凭 RecordMac + Length + SHA-256 正常轮转清理，身份读取失败则保守跳过。
    /// </summary>
    internal sealed class LogFileManifest
    {
        internal const string ManifestFileName = ".zmlog_managed_files.txt";
        internal const string PrimaryBackupFileName = ".zmlog_managed_files.txt.bak";
        internal const string SecondaryBackupFileName = ".zmlog_managed_files.v3.bak";
        internal const string ManifestHeaderV3 = "#ZMLOG_MANIFEST_V3";
        internal const string NoFileId = "-";
        private const string StateActive = "ACTIVE";
        private const string StateClosed = "CLOSED";
        private const string MacDomainSalt = "ZMLOG_MANIFEST_V3_INTEGRITY|";
        private const int MaxTempFileCreateAttempts = 8;

        private readonly string mSaveDirectoryFullPath;
        private readonly IFileIdentityProvider mIdentityProvider;
        private readonly UTF8Encoding mUtf8NoBom = new UTF8Encoding(false);
        private readonly Action<string> mReportManifestWarningOnce;

        internal LogFileManifest(
            string saveDirectoryFullPath,
            Action<string> reportManifestWarningOnce,
            IFileIdentityProvider identityProvider = null)
        {
            mSaveDirectoryFullPath = saveDirectoryFullPath;
            mReportManifestWarningOnce = reportManifestWarningOnce;
            mIdentityProvider = identityProvider ?? PlatformFileIdentityProvider.Instance;
        }

        internal string ManifestPath => Path.Combine(mSaveDirectoryFullPath, ManifestFileName);
        internal string PrimaryBackupPath => Path.Combine(mSaveDirectoryFullPath, PrimaryBackupFileName);
        internal string SecondaryBackupPath => Path.Combine(mSaveDirectoryFullPath, SecondaryBackupFileName);
        internal bool SupportsNativeFileId => mIdentityProvider.SupportsNativeIdentity;

        internal List<ManagedFileRecord> Load(out bool manifestValid)
        {
            manifestValid = true;
            List<ManagedFileRecord> validRecords = new List<ManagedFileRecord>();

            string readablePath = ResolveReadableManifestPath(out bool pathAbnormal);
            if (pathAbnormal)
            {
                manifestValid = false;
                mReportManifestWarningOnce?.Invoke(
                    "[ZMDebugKit] 受管日志清单路径异常（疑似软链接或目录），已保守跳过历史条目清理。");
                return validRecords;
            }

            if (string.IsNullOrEmpty(readablePath))
            {
                return validRecords;
            }

            try
            {
                string[] lines = File.ReadAllLines(readablePath, mUtf8NoBom);
                if (lines.Length == 0)
                {
                    return validRecords;
                }

                if (!string.Equals(lines[0].Trim(), ManifestHeaderV3, StringComparison.Ordinal))
                {
                    // 旧版（V1/V2）或损坏清单：保守跳过全部历史条目，绝不转正为新清单受管条目
                    manifestValid = false;
                    mReportManifestWarningOnce?.Invoke(
                        "[ZMDebugKit] 检测到旧版或异常日志清单格式，已保守跳过历史条目清理（原有文件均保留且不计入新受管限额）。");
                    return validRecords;
                }

                for (int i = 1; i < lines.Length; i++)
                {
                    string rawLine = lines[i];
                    if (string.IsNullOrWhiteSpace(rawLine))
                    {
                        continue;
                    }

                    if (!TryParseRecordV3(rawLine, out ManagedFileRecord record))
                    {
                        manifestValid = false;
                        mReportManifestWarningOnce?.Invoke(
                            "[ZMDebugKit] 受管日志清单包含损坏或篡改条目，已保守跳过该条目与本轮自动清理。");
                        continue;
                    }

                    if (!IsAllowedManagedLogFileName(record.FileName)
                        || !IsPathInsideManagedDirectoryAndNotLink(record.FileName, out string resolvedFullPath))
                    {
                        manifestValid = false;
                        mReportManifestWarningOnce?.Invoke(
                            "[ZMDebugKit] 受管日志清单中存在非日志命名、软链接或越界路径，已保守跳过。");
                        continue;
                    }

                    if (!File.Exists(resolvedFullPath))
                    {
                        continue;
                    }

                    Upsert(validRecords, record);
                }
            }
            catch (Exception ex)
            {
                manifestValid = false;
                mReportManifestWarningOnce?.Invoke(
                    $"[ZMDebugKit] 读取受管日志清单失败（{ex.GetType().Name}），已跳过历史文件清理。");
            }

            return validRecords;
        }

        internal void Save(List<ManagedFileRecord> records)
        {
            string manifestPath = ManifestPath;
            if (IsReparsePointOrDirectory(manifestPath))
            {
                mReportManifestWarningOnce?.Invoke(
                    "[ZMDebugKit] 主清单路径存在异常（软链接或目录），已跳过清单写入以防覆盖非框架文件。");
                return;
            }

            string createdTempPath = null;
            try
            {
                // 1. 在同目录以唯一名称 + FileMode.CreateNew 创建临时文件，碰撞绝不覆盖或删除既有同名文件
                createdTempPath = WriteUniqueTempManifest(records);
                if (string.IsNullOrEmpty(createdTempPath))
                {
                    mReportManifestWarningOnce?.Invoke(
                        "[ZMDebugKit] 无法创建唯一受管清单临时文件，已跳过本轮清单更新并保留旧记录。");
                    return;
                }

                if (!File.Exists(manifestPath))
                {
                    File.Move(createdTempPath, manifestPath);
                    createdTempPath = null; // 移动成功后不再由本方法清理
                    return;
                }

                // 2. 仅选择“不存在”或“已验证带 V3 头归属框架”的备份路径执行原子替换，绝不覆盖用户同名 .bak 文件
                string safeBackupPath = SelectSafeBackupPath();
                if (string.IsNullOrEmpty(safeBackupPath))
                {
                    mReportManifestWarningOnce?.Invoke(
                        "[ZMDebugKit] 检测到清单备份路径被非框架文件或目录占用，已跳过覆盖以保护原文件并保留现有清单。");
                    return;
                }

                File.Replace(createdTempPath, manifestPath, safeBackupPath, ignoreMetadataErrors: true);
                createdTempPath = null; // 已被 Replace 消耗

                // 仅清理本次原子替换明确生成的框架备份文件
                TryDeleteOwnedBackupQuietly(safeBackupPath);
            }
            catch (Exception ex)
            {
                mReportManifestWarningOnce?.Invoke(
                    $"[ZMDebugKit] 更新受管日志清单失败（{ex.GetType().Name}），已保留旧清单记录且不影响当前日志写入。");
            }
            finally
            {
                // 仅清理本次明确新建的唯一临时文件，绝不按通配符清理或误删碰撞文件
                if (!string.IsNullOrEmpty(createdTempPath))
                {
                    TryDeleteQuietly(createdTempPath);
                }
            }
        }

        internal ManagedFileRecord BuildActiveRecord(string fileName, string fileId, long createdUtcTicks)
        {
            string normalizedId = string.IsNullOrEmpty(fileId) ? NoFileId : fileId;
            return new ManagedFileRecord
            {
                FileName = fileName,
                IsClosed = false,
                FileId = normalizedId,
                CreatedUtcTicks = createdUtcTicks,
                ByteLength = 0,
                Sha256Hex = "-",
                RecordMac = ComputeRecordMac(fileName, StateActive, normalizedId, createdUtcTicks, 0, "-")
            };
        }

        internal ManagedFileRecord BuildClosedRecord(string fileName, string expectedFileId, long createdUtcTicks)
        {
            if (string.IsNullOrEmpty(fileName) || !IsAllowedManagedLogFileName(fileName))
            {
                return null;
            }

            if (!IsPathInsideManagedDirectoryAndNotLink(fileName, out string fullPath) || !File.Exists(fullPath))
            {
                return null;
            }

            try
            {
                using (FileStream fs = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    FileIdentityProbeResult probe = mIdentityProvider.Probe(fs);
                    if (probe.Status == FileIdentityProbeStatus.ReadFailed)
                    {
                        // 身份读取失败时保守不登记为可清理的 CLOSED 记录
                        return null;
                    }

                    string actualFileId = NoFileId;
                    if (probe.Status == FileIdentityProbeStatus.Available)
                    {
                        if (probe.IsReparsePoint || probe.LinkCount > 1)
                        {
                            return null;
                        }

                        actualFileId = string.IsNullOrEmpty(probe.FileId) ? NoFileId : probe.FileId;
                        if (!string.IsNullOrEmpty(expectedFileId)
                            && !string.Equals(expectedFileId, NoFileId, StringComparison.Ordinal)
                            && !string.Equals(actualFileId, expectedFileId, StringComparison.OrdinalIgnoreCase))
                        {
                            // 文件在关闭前已被替换，不纳入受管关闭记录
                            return null;
                        }
                    }

                    long byteLength = fs.Length;
                    string sha256 = ComputeStreamSha256Hex(fs);
                    if (string.IsNullOrEmpty(sha256))
                    {
                        return null;
                    }

                    return new ManagedFileRecord
                    {
                        FileName = fileName,
                        IsClosed = true,
                        FileId = actualFileId,
                        CreatedUtcTicks = createdUtcTicks,
                        ByteLength = byteLength,
                        Sha256Hex = sha256,
                        RecordMac = ComputeRecordMac(fileName, StateClosed, actualFileId, createdUtcTicks, byteLength, sha256)
                    };
                }
            }
            catch
            {
                return null;
            }
        }

        internal string TryGetFileIdFromOpenStream(FileStream stream)
        {
            if (stream == null)
            {
                return NoFileId;
            }

            FileIdentityProbeResult probe = mIdentityProvider.Probe(stream);
            if (probe.Status == FileIdentityProbeStatus.Available
                && !probe.IsReparsePoint
                && probe.LinkCount <= 1
                && !string.IsNullOrEmpty(probe.FileId))
            {
                return probe.FileId;
            }

            return NoFileId;
        }

        /// <summary>
        /// 仅使用路径与文件元数据做轻量预筛（零文件内容读取），排除明显不归框架管理或已失配的记录。
        /// </summary>
        internal bool PassesMetadataPreCheck(
            ManagedFileRecord record,
            string activeFileName,
            out string resolvedFullPath,
            out DateTime lastWriteUtc)
        {
            resolvedFullPath = null;
            lastWriteUtc = default;

            if (record == null
                || !record.IsClosed
                || string.Equals(record.FileName, activeFileName, StringComparison.OrdinalIgnoreCase)
                || record.ByteLength < 0
                || !IsValidSha256Hex(record.Sha256Hex)
                || !IsAllowedManagedLogFileName(record.FileName))
            {
                return false;
            }

            // 无原生文件身份平台下的 0 字节空文件保守保留（缺乏内容熵与原生身份，避免空文件错认）
            bool hasRecordedNativeId = !string.IsNullOrEmpty(record.FileId)
                && !string.Equals(record.FileId, NoFileId, StringComparison.Ordinal);
            if (!hasRecordedNativeId && record.ByteLength == 0)
            {
                return false;
            }

            if (!IsPathInsideManagedDirectoryAndNotLink(record.FileName, out string fullPath))
            {
                return false;
            }

            try
            {
                FileInfo info = new FileInfo(fullPath);
                if (!info.Exists
                    || (info.Attributes & FileAttributes.ReparsePoint) != 0
                    || (info.Attributes & FileAttributes.Directory) != 0)
                {
                    return false;
                }

                if (info.Length != record.ByteLength)
                {
                    return false;
                }

                resolvedFullPath = fullPath;
                lastWriteUtc = info.LastWriteTimeUtc;
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// 删除前的完整身份与内容复核，严格区分三态：VerifiedDeletable / IdentityMismatch / TemporarilyUnverifiable。
        /// </summary>
        internal CandidateVerificationOutcome VerifyCandidateOwnershipBeforeDelete(
            ManagedFileRecord record,
            string activeFileName,
            out string resolvedFullPath,
            out long bytesRead)
        {
            resolvedFullPath = null;
            bytesRead = 0;

            if (!PassesMetadataPreCheck(record, activeFileName, out string fullPath, out _))
            {
                return CandidateVerificationOutcome.IdentityMismatch;
            }

            try
            {
                // 以 FileShare.Read 打开复核，防止校验期间被外部进程并发改写
                using (FileStream fs = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    bool hasExpectedNativeId = !string.IsNullOrEmpty(record.FileId)
                        && !string.Equals(record.FileId, NoFileId, StringComparison.Ordinal);

                    FileIdentityProbeResult probe = mIdentityProvider.Probe(fs);
                    if (probe.Status == FileIdentityProbeStatus.ReadFailed)
                    {
                        // 暂时无法读取文件身份 -> 保守保留且记为暂时无法验证
                        return CandidateVerificationOutcome.TemporarilyUnverifiable;
                    }

                    if (probe.Status == FileIdentityProbeStatus.Available)
                    {
                        if (probe.IsReparsePoint || probe.LinkCount > 1)
                        {
                            return CandidateVerificationOutcome.IdentityMismatch;
                        }

                        if (hasExpectedNativeId)
                        {
                            if (!string.Equals(probe.FileId, record.FileId, StringComparison.OrdinalIgnoreCase))
                            {
                                return CandidateVerificationOutcome.IdentityMismatch;
                            }
                        }
                        else if (SupportsNativeFileId)
                        {
                            // 支持原生文件身份的平台上缺少原生身份记录 -> 身份不明，保守保留
                            return CandidateVerificationOutcome.IdentityMismatch;
                        }
                    }
                    else
                    {
                        // UnavailableOnPlatform（如 Android / iOS 务实平衡策略）：
                        // 若记录原本带原生 ID（跨平台迁移文件）或为空文件（0 字节），无法确认归属 -> 保守保留
                        if (hasExpectedNativeId || record.ByteLength == 0)
                        {
                            return CandidateVerificationOutcome.IdentityMismatch;
                        }
                    }

                    if (fs.Length != record.ByteLength)
                    {
                        return CandidateVerificationOutcome.IdentityMismatch;
                    }

                    bytesRead = fs.Length;
                    string actualSha256 = ComputeStreamSha256Hex(fs);
                    if (!string.Equals(actualSha256, record.Sha256Hex, StringComparison.OrdinalIgnoreCase))
                    {
                        return CandidateVerificationOutcome.IdentityMismatch;
                    }

                    resolvedFullPath = fullPath;
                    return CandidateVerificationOutcome.VerifiedDeletable;
                }
            }
            catch (FileNotFoundException)
            {
                return CandidateVerificationOutcome.IdentityMismatch;
            }
            catch (DirectoryNotFoundException)
            {
                return CandidateVerificationOutcome.IdentityMismatch;
            }
            catch
            {
                // 文件被占用或临时 IO/权限错误 -> 暂时无法验证，保守跳过
                return CandidateVerificationOutcome.TemporarilyUnverifiable;
            }
        }

        internal bool IsPathInsideManagedDirectoryAndNotLink(string entry, out string resolvedFullPath)
        {
            resolvedFullPath = null;
            if (string.IsNullOrWhiteSpace(entry))
            {
                return false;
            }

            if (Path.IsPathRooted(entry)
                || entry.Contains("..")
                || entry.IndexOf('/') >= 0
                || entry.IndexOf('\\') >= 0
                || entry.IndexOf(':') >= 0
                || entry.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                return false;
            }

            try
            {
                string candidate = Path.GetFullPath(Path.Combine(mSaveDirectoryFullPath, entry));
                string normalizedDir = EnsureTrailingDirectorySeparator(mSaveDirectoryFullPath);
                if (!candidate.StartsWith(normalizedDir, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }

                string parentDir = Path.GetDirectoryName(candidate);
                if (!string.Equals(
                        EnsureTrailingDirectorySeparator(parentDir),
                        normalizedDir,
                        StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }

                if (File.Exists(candidate) && IsReparsePointOrDirectory(candidate))
                {
                    return false;
                }

                resolvedFullPath = candidate;
                return true;
            }
            catch
            {
                return false;
            }
        }

        internal static bool IsAllowedManagedLogFileName(string fileName)
        {
            if (string.IsNullOrWhiteSpace(fileName))
            {
                return false;
            }

            string trimmed = fileName.Trim();
            if (trimmed.StartsWith(".", StringComparison.Ordinal)
                || string.Equals(trimmed, ManifestFileName, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            return trimmed.EndsWith(".log", StringComparison.OrdinalIgnoreCase);
        }

        internal static string ValidateAndNormalizeSingleFileName(string fileName)
        {
            string trimmed = fileName.Trim();
            if (Path.IsPathRooted(trimmed)
                || trimmed.Contains("..")
                || trimmed.IndexOf('/') >= 0
                || trimmed.IndexOf('\\') >= 0)
            {
                throw new ArgumentException($"日志文件名必须是单个相对文件名：{fileName}", nameof(fileName));
            }

            char[] invalidChars = Path.GetInvalidFileNameChars();
            StringBuilder sanitized = new StringBuilder(trimmed.Length);
            foreach (char ch in trimmed)
            {
                bool invalid = Array.IndexOf(invalidChars, ch) >= 0;
                sanitized.Append(invalid ? '_' : ch);
            }

            string result = sanitized.ToString().Trim();
            if (string.IsNullOrEmpty(result) || string.Equals(result, ManifestFileName, StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException($"日志文件名无效：{fileName}", nameof(fileName));
            }

            return result;
        }

        internal static void Upsert(List<ManagedFileRecord> records, ManagedFileRecord record)
        {
            for (int i = 0; i < records.Count; i++)
            {
                if (string.Equals(records[i].FileName, record.FileName, StringComparison.OrdinalIgnoreCase))
                {
                    records[i] = record;
                    return;
                }
            }
            records.Add(record);
        }

        internal static void Remove(List<ManagedFileRecord> records, string fileName)
        {
            for (int i = records.Count - 1; i >= 0; i--)
            {
                if (string.Equals(records[i].FileName, fileName, StringComparison.OrdinalIgnoreCase))
                {
                    records.RemoveAt(i);
                }
            }
        }

        private string ResolveReadableManifestPath(out bool pathAbnormal)
        {
            pathAbnormal = false;
            string manifestPath = ManifestPath;
            if (File.Exists(manifestPath) || Directory.Exists(manifestPath))
            {
                if (IsReparsePointOrDirectory(manifestPath))
                {
                    pathAbnormal = true;
                    return null;
                }
                return manifestPath;
            }

            // 主清单缺失时（例如写入替换瞬间异常中断），仅从已确认带 V3 头的框架备份文件恢复
            string[] backupCandidates = { PrimaryBackupPath, SecondaryBackupPath };
            foreach (string backup in backupCandidates)
            {
                if (File.Exists(backup) && !IsReparsePointOrDirectory(backup) && HasV3ManifestHeader(backup))
                {
                    return backup;
                }
            }

            return null;
        }

        private string WriteUniqueTempManifest(List<ManagedFileRecord> records)
        {
            for (int attempt = 0; attempt < MaxTempFileCreateAttempts; attempt++)
            {
                string uniqueName = $".zmlog_managed_files.{Guid.NewGuid().ToString("N").Substring(0, 12)}.tmp";
                string candidatePath = Path.Combine(mSaveDirectoryFullPath, uniqueName);
                if (File.Exists(candidatePath) || Directory.Exists(candidatePath))
                {
                    continue;
                }

                try
                {
                    using (FileStream fs = new FileStream(candidatePath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    using (StreamWriter sw = new StreamWriter(fs, mUtf8NoBom))
                    {
                        sw.WriteLine(ManifestHeaderV3);
                        for (int i = 0; i < records.Count; i++)
                        {
                            ManagedFileRecord r = records[i];
                            string state = r.IsClosed ? StateClosed : StateActive;
                            string fileId = string.IsNullOrEmpty(r.FileId) ? NoFileId : r.FileId;
                            string hash = string.IsNullOrEmpty(r.Sha256Hex) ? "-" : r.Sha256Hex;
                            string mac = ComputeRecordMac(r.FileName, state, fileId, r.CreatedUtcTicks, r.ByteLength, hash);
                            r.RecordMac = mac;
                            sw.WriteLine($"V3\t{r.FileName}\t{state}\t{fileId}\t{r.CreatedUtcTicks}\t{r.ByteLength}\t{hash}\t{mac}");
                        }
                        sw.Flush();
                        fs.Flush(true);
                    }

                    return candidatePath;
                }
                catch (IOException) when (File.Exists(candidatePath))
                {
                    // 碰撞绝不删除碰撞文件，换新唯一名重试
                    continue;
                }
            }

            return null;
        }

        private string SelectSafeBackupPath()
        {
            string[] candidates = { PrimaryBackupPath, SecondaryBackupPath };
            foreach (string candidate in candidates)
            {
                if (IsOwnedOrAbsentBackupPath(candidate))
                {
                    return candidate;
                }
            }

            return null;
        }

        private bool IsOwnedOrAbsentBackupPath(string path)
        {
            if (!File.Exists(path) && !Directory.Exists(path))
            {
                return true;
            }

            if (IsReparsePointOrDirectory(path))
            {
                return false;
            }

            // 同名文件已存在时，只有确认其首行为 #ZMLOG_MANIFEST_V3 才认定属于框架旧备份
            return HasV3ManifestHeader(path);
        }

        private bool HasV3ManifestHeader(string path)
        {
            try
            {
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (StreamReader reader = new StreamReader(fs, mUtf8NoBom))
                {
                    string firstLine = reader.ReadLine();
                    return firstLine != null && string.Equals(firstLine.Trim(), ManifestHeaderV3, StringComparison.Ordinal);
                }
            }
            catch
            {
                return false;
            }
        }

        private void TryDeleteOwnedBackupQuietly(string backupPath)
        {
            try
            {
                if (File.Exists(backupPath) && !IsReparsePointOrDirectory(backupPath) && HasV3ManifestHeader(backupPath))
                {
                    File.Delete(backupPath);
                }
            }
            catch
            {
                // 忽略备份清理失败（保留备份可继续用于异常恢复）
            }
        }

        private static bool TryParseRecordV3(string line, out ManagedFileRecord record)
        {
            record = null;
            string[] parts = line.Split('\t');
            if (parts.Length != 8 || !string.Equals(parts[0], "V3", StringComparison.Ordinal))
            {
                return false;
            }

            string fileName = parts[1];
            string stateText = parts[2];
            bool isClosed;
            if (string.Equals(stateText, StateClosed, StringComparison.Ordinal))
            {
                isClosed = true;
            }
            else if (string.Equals(stateText, StateActive, StringComparison.Ordinal))
            {
                isClosed = false;
            }
            else
            {
                return false;
            }

            string fileId = parts[3];
            if (string.IsNullOrWhiteSpace(fileId))
            {
                return false;
            }

            if (!long.TryParse(parts[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out long createdTicks)
                || !long.TryParse(parts[5], NumberStyles.Integer, CultureInfo.InvariantCulture, out long byteLength)
                || byteLength < 0)
            {
                return false;
            }

            string sha256 = parts[6];
            if (isClosed && !IsValidSha256Hex(sha256))
            {
                return false;
            }

            string storedMac = parts[7];
            string expectedMac = ComputeRecordMac(fileName, stateText, fileId, createdTicks, byteLength, sha256);
            if (!string.Equals(storedMac, expectedMac, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            record = new ManagedFileRecord
            {
                FileName = fileName,
                IsClosed = isClosed,
                FileId = fileId,
                CreatedUtcTicks = createdTicks,
                ByteLength = byteLength,
                Sha256Hex = sha256,
                RecordMac = storedMac
            };
            return true;
        }

        private static string ComputeRecordMac(
            string fileName,
            string state,
            string fileId,
            long createdUtcTicks,
            long byteLength,
            string sha256Hex)
        {
            string payload = $"{MacDomainSalt}{fileName}|{state}|{fileId}|{createdUtcTicks}|{byteLength}|{sha256Hex}";
            using (SHA256 sha = SHA256.Create())
            {
                byte[] digest = sha.ComputeHash(Encoding.UTF8.GetBytes(payload));
                StringBuilder sb = new StringBuilder(16);
                for (int i = 0; i < 8; i++)
                {
                    sb.Append(digest[i].ToString("x2", CultureInfo.InvariantCulture));
                }
                return sb.ToString();
            }
        }

        private static bool IsValidSha256Hex(string hex)
        {
            if (string.IsNullOrEmpty(hex) || hex.Length != 64)
            {
                return false;
            }

            for (int i = 0; i < hex.Length; i++)
            {
                char c = hex[i];
                bool isHex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
                if (!isHex)
                {
                    return false;
                }
            }

            return true;
        }

        private static string ComputeStreamSha256Hex(FileStream stream)
        {
            stream.Position = 0;
            using (SHA256 sha256 = SHA256.Create())
            {
                byte[] hash = sha256.ComputeHash(stream);
                StringBuilder sb = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++)
                {
                    sb.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
                }
                return sb.ToString();
            }
        }

        private static bool IsReparsePointOrDirectory(string path)
        {
            try
            {
                if (!File.Exists(path) && !Directory.Exists(path))
                {
                    return false;
                }

                FileAttributes attrs = File.GetAttributes(path);
                return (attrs & FileAttributes.ReparsePoint) != 0 || (attrs & FileAttributes.Directory) != 0;
            }
            catch
            {
                return true;
            }
        }

        private static string EnsureTrailingDirectorySeparator(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return string.Empty;
            }

            char last = path[path.Length - 1];
            if (last == Path.DirectorySeparatorChar || last == Path.AltDirectorySeparatorChar)
            {
                return path;
            }

            return path + Path.DirectorySeparatorChar;
        }

        private static void TryDeleteQuietly(string path)
        {
            try
            {
                if (File.Exists(path) && !IsReparsePointOrDirectory(path))
                {
                    File.Delete(path);
                }
            }
            catch
            {
                // 忽略临时文件清理失败
            }
        }
    }
}
