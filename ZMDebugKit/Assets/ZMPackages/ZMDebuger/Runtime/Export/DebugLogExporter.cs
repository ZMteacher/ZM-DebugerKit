using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;

namespace ZM.DebugerKit
{
    public enum DebugExportStatus
    {
        Idle = 0,
        Running = 1,
        Succeeded = 2,
        Cancelled = 3,
        Failed = 4
    }

    public sealed class DebugExportResult
    {
        public DebugExportStatus Status { get; }
        public string OutputPath { get; }
        public long WrittenBytes { get; }
        public int ExportedItemCount { get; }
        public bool WasTruncated { get; }
        public string ErrorMessage { get; }

        public DebugExportResult(
            DebugExportStatus status,
            string outputPath,
            long writtenBytes,
            int exportedItemCount,
            bool wasTruncated,
            string errorMessage)
        {
            Status = status;
            OutputPath = outputPath ?? string.Empty;
            WrittenBytes = writtenBytes;
            ExportedItemCount = exportedItemCount;
            WasTruncated = wasTruncated;
            ErrorMessage = errorMessage ?? string.Empty;
        }
    }

    /// <summary>
    /// F07 本地一键导出器：
    /// - 基于脱敏后的稳定内存快照导出，绝不直接拼接原始磁盘日志文件绕过过滤
    /// - 支持进度汇报、异步取消、最大体积限制（默认 8 MiB）、同名冲突防覆盖（CreateNew）
    /// - 取消或失败时严格清理本次未完成临时文件，不破坏此前已完成导出的文件，绝不自动上传
    /// </summary>
    internal static class DebugLogExporter
    {
        internal const long DefaultMaxExportBytes = 8L * 1024 * 1024;
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        internal static Task<DebugExportResult> ExportLogRecordsAsync(
            IReadOnlyList<LogEventRecord> stableSnapshot,
            string exportDirectory,
            string scopeDescription,
            Func<string, string> sanitizer,
            CancellationToken cancellationToken,
            Action<float> onProgress = null,
            long maxExportBytes = DefaultMaxExportBytes,
            int perBatchDelayMs = 0)
        {
            List<LogEventRecord> copy = stableSnapshot != null
                ? new List<LogEventRecord>(stableSnapshot)
                : new List<LogEventRecord>();

            if (!RuntimeHudUIKit.SupportsBackgroundFileThreads)
            {
                // WebGL / 微信小游戏单线程沙盒：不调用 Task.Run / 本地文件流；
                // 标准 WebGL 浏览器优先触发脱敏文件下载，同时写入剪贴板；微信小游戏自动通过 wx.setClipboardData / clipboardCopyHandler 交付。
                return Task.FromResult(ExportLogRecordsInMemory(copy, scopeDescription, sanitizer, onProgress, maxExportBytes, cancellationToken));
            }

            return Task.Run(() => ExportLogRecordsCore(
                copy,
                exportDirectory,
                scopeDescription,
                sanitizer,
                cancellationToken,
                onProgress,
                maxExportBytes,
                perBatchDelayMs));
        }

        internal static DebugExportResult ExportLogRecordsInMemory(
            IReadOnlyList<LogEventRecord> records,
            string scopeDescription,
            Func<string, string> sanitizer,
            Action<float> onProgress = null,
            long maxExportBytes = DefaultMaxExportBytes,
            CancellationToken cancellationToken = default)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return new DebugExportResult(DebugExportStatus.Cancelled, null, 0, 0, false, "用户取消导出");
            }

            string memText = BuildSanitizedLogsText(records, scopeDescription, sanitizer, maxExportBytes, out int exportedCount, out bool truncated);
            if (cancellationToken.IsCancellationRequested)
            {
                return new DebugExportResult(DebugExportStatus.Cancelled, null, 0, exportedCount, truncated, "用户取消导出");
            }

            onProgress?.Invoke(1f);
            string fileName = $"zm_logs_{DateTime.UtcNow:yyyyMMdd_HHmmss}.log";
            bool downloaded = RuntimeHudUIKit.TryDownloadTextFileOnWebGL(fileName, memText, "text/plain;charset=utf-8");
            RuntimeHudUIKit.CopyToClipboard(memText);
            return new DebugExportResult(
                DebugExportStatus.Succeeded,
                downloaded ? ("download://" + fileName) : "clipboard://zm_logs",
                Encoding.UTF8.GetByteCount(memText),
                exportedCount,
                truncated,
                string.Empty);
        }

        internal static Task<DebugExportResult> ExportExceptionSnapshotAsync(
            ExceptionSnapshotRecord snapshot,
            string exportDirectory,
            Func<string, string> sanitizer,
            CancellationToken cancellationToken,
            Action<float> onProgress = null,
            long maxExportBytes = DefaultMaxExportBytes)
        {
            if (!RuntimeHudUIKit.SupportsBackgroundFileThreads)
            {
                return Task.FromResult(ExportExceptionSnapshotInMemory(snapshot, sanitizer, onProgress, maxExportBytes, cancellationToken));
            }

            return Task.Run(() => ExportExceptionSnapshotCore(
                snapshot,
                exportDirectory,
                sanitizer,
                cancellationToken,
                onProgress,
                maxExportBytes));
        }

        internal static DebugExportResult ExportExceptionSnapshotInMemory(
            ExceptionSnapshotRecord snapshot,
            Func<string, string> sanitizer,
            Action<float> onProgress = null,
            long maxExportBytes = DefaultMaxExportBytes,
            CancellationToken cancellationToken = default)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return new DebugExportResult(DebugExportStatus.Cancelled, null, 0, 0, false, "用户取消导出");
            }

            if (snapshot == null)
            {
                return new DebugExportResult(DebugExportStatus.Failed, null, 0, 0, false, "Snapshot is null");
            }

            ExceptionSnapshotRecord exportCopy = BuildSanitizedSnapshotCopy(snapshot, sanitizer, "export.mem.snapshot");
            string json = SerializeBoundedSnapshotJson(exportCopy, maxExportBytes, encodeBytes: false, out _, out int byteLen, out bool truncated);
            if (cancellationToken.IsCancellationRequested)
            {
                return new DebugExportResult(DebugExportStatus.Cancelled, null, 0, 0, truncated, "用户取消导出");
            }

            onProgress?.Invoke(1f);
            string fileName = SanitizeBaseName(snapshot.SnapshotId ?? "zm_snapshot") + ".json";
            bool downloaded = RuntimeHudUIKit.TryDownloadTextFileOnWebGL(fileName, json, "application/json;charset=utf-8");
            RuntimeHudUIKit.CopyToClipboard(json);
            return new DebugExportResult(
                DebugExportStatus.Succeeded,
                downloaded ? ("download://" + fileName) : "clipboard://zm_snapshot",
                byteLen,
                exportCopy.ContextEvents.Count + 1,
                truncated,
                string.Empty);
        }

        internal static string BuildSanitizedLogsText(
            IReadOnlyList<LogEventRecord> records,
            string scopeDescription,
            Func<string, string> sanitizer,
            long maxExportBytes,
            out int exportedCount,
            out bool truncated)
        {
            long byteBudget = Math.Max(4096L, maxExportBytes);
            string safeScope = ExceptionSnapshotManager.ApplySanitizerFailClosed(sanitizer, scopeDescription ?? "Filtered Console", "export.mem.scope");
            StringBuilder sb = new StringBuilder(4096);
            sb.AppendLine("# ZMDebugKit Export (Sanitized Snapshot)");
            sb.AppendLine($"# TimeUtc: {DateTime.UtcNow:O}");
            sb.AppendLine($"# Scope: {safeScope}");
            sb.AppendLine($"# Count: {(records != null ? records.Count : 0)}");
            sb.AppendLine();

            exportedCount = 0;
            truncated = false;
            if (records == null) return sb.ToString();

            long utf8Bytes = Utf8NoBom.GetByteCount(sb.ToString());
            StringBuilder rowSb = new StringBuilder(256);
            for (int i = 0; i < records.Count; i++)
            {
                LogEventRecord r = records[i];
                if (r == null) continue;
                string msg = ExceptionSnapshotManager.ApplySanitizerFailClosed(sanitizer, r.FormattedMessage, "export.mem.message");
                string stack = string.IsNullOrEmpty(r.StackTrace)
                    ? string.Empty
                    : ExceptionSnapshotManager.ApplySanitizerFailClosed(sanitizer, r.StackTrace, "export.mem.stack");

                rowSb.Clear();
                rowSb.Append('#').Append(r.SequenceId)
                     .Append(" [").Append(r.TimestampUtc.ToString("O"))
                     .Append("] [").Append(GetLevelName(r.Level))
                     .Append("] ").Append(msg).Append('\n');
                if (!string.IsNullOrEmpty(stack))
                {
                    rowSb.Append(stack).Append('\n');
                }
                string block = rowSb.ToString();

                int blockBytes = Utf8NoBom.GetByteCount(block);
                if (utf8Bytes + blockBytes > byteBudget)
                {
                    sb.AppendLine("[EXPORT TRUNCATED BY MAX SIZE LIMIT]");
                    truncated = true;
                    break;
                }

                sb.Append(block);
                utf8Bytes += blockBytes;
                exportedCount++;
            }

            return sb.ToString();
        }

        internal static string BuildSanitizedSnapshotJson(ExceptionSnapshotRecord snapshot, Func<string, string> sanitizer)
        {
            if (snapshot == null) return string.Empty;
            ExceptionSnapshotRecord copy = BuildSanitizedSnapshotCopy(snapshot, sanitizer, "export.mem.snapshot");
            return copy.ToIndentedJson();
        }

        private static ExceptionSnapshotRecord BuildSanitizedSnapshotCopy(ExceptionSnapshotRecord snapshot, Func<string, string> sanitizer, string categoryPrefix)
        {
            ExceptionSnapshotRecord copy = new ExceptionSnapshotRecord
            {
                SchemaVersion = snapshot.SchemaVersion,
                SnapshotId = snapshot.SnapshotId,
                TimestampUtc = snapshot.TimestampUtc,
                TriggerSequenceId = snapshot.TriggerSequenceId,
                ExceptionType = ExceptionSnapshotManager.ApplySanitizerFailClosed(sanitizer, snapshot.ExceptionType, categoryPrefix + ".type"),
                Message = ExceptionSnapshotManager.ApplySanitizerFailClosed(sanitizer, snapshot.Message, categoryPrefix + ".message"),
                StackTrace = ExceptionSnapshotManager.ApplySanitizerFailClosed(sanitizer, snapshot.StackTrace, categoryPrefix + ".stack"),
                MergedCount = snapshot.MergedCount,
                AppVersion = snapshot.AppVersion,
                BuildIdentifier = snapshot.BuildIdentifier,
                SceneName = snapshot.SceneName,
                DeviceModel = snapshot.DeviceModel,
                OperatingSystem = snapshot.OperatingSystem,
                PerfSampleTimeUtc = snapshot.PerfSampleTimeUtc,
                PerfSummary = snapshot.PerfSummary
            };
            if (snapshot.ContextEvents != null)
            {
                for (int i = 0; i < snapshot.ContextEvents.Count; i++)
                {
                    SnapshotEventItem e = snapshot.ContextEvents[i];
                    if (e == null) continue;
                    copy.ContextEvents.Add(new SnapshotEventItem
                    {
                        SequenceId = e.SequenceId,
                        TimeUtc = e.TimeUtc,
                        ThreadId = e.ThreadId,
                        Level = e.Level,
                        UnityLogType = e.UnityLogType,
                        Module = e.Module,
                        Developer = e.Developer,
                        Source = e.Source,
                        Message = ExceptionSnapshotManager.ApplySanitizerFailClosed(sanitizer, e.Message, categoryPrefix + ".ctx.message"),
                        StackTrace = string.IsNullOrEmpty(e.StackTrace)
                            ? string.Empty
                            : ExceptionSnapshotManager.ApplySanitizerFailClosed(sanitizer, e.StackTrace, categoryPrefix + ".ctx.stack")
                    });
                }
            }
            return copy;
        }

        private static string SerializeBoundedSnapshotJson(
            ExceptionSnapshotRecord copy,
            long maxExportBytes,
            bool encodeBytes,
            out byte[] bytes,
            out int utf8ByteLength,
            out bool truncated)
        {
            long byteBudget = Math.Max(1024L, maxExportBytes);
            truncated = false;
            string json = copy.ToIndentedJson();
            utf8ByteLength = Utf8NoBom.GetByteCount(json);
            if (utf8ByteLength <= byteBudget)
            {
                bytes = encodeBytes ? Utf8NoBom.GetBytes(json) : null;
                return json;
            }

            truncated = true;
            // 优先从最早的前置上下文开始二分裁剪（全程仅计算 GetByteCount，零中间 byte[] 分配）
            while (utf8ByteLength > byteBudget && copy.ContextEvents.Count > 0)
            {
                int drop = Math.Max(1, copy.ContextEvents.Count / 2);
                copy.ContextEvents.RemoveRange(0, drop);
                json = copy.ToIndentedJson();
                utf8ByteLength = Utf8NoBom.GetByteCount(json);
            }

            int stackCap = 2048;
            int msgCap = 1024;
            while (utf8ByteLength > byteBudget && (stackCap >= 64 || msgCap >= 64))
            {
                if (!string.IsNullOrEmpty(copy.StackTrace) && copy.StackTrace.Length > stackCap)
                {
                    copy.StackTrace = SafeTruncatePrefix(copy.StackTrace, stackCap) + "... [TRUNCATED]";
                }
                if (!string.IsNullOrEmpty(copy.Message) && copy.Message.Length > msgCap)
                {
                    copy.Message = SafeTruncatePrefix(copy.Message, msgCap) + "... [TRUNCATED]";
                }
                json = copy.ToIndentedJson();
                utf8ByteLength = Utf8NoBom.GetByteCount(json);
                if (utf8ByteLength <= byteBudget || (stackCap == 64 && msgCap == 64))
                {
                    break;
                }
                stackCap = Math.Max(64, stackCap / 2);
                msgCap = Math.Max(64, msgCap / 2);
            }

            bytes = encodeBytes ? Utf8NoBom.GetBytes(json) : null;
            return json;
        }

        private static string GetLevelName(LogLevel level)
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

        private static DebugExportResult ExportLogRecordsCore(
            List<LogEventRecord> records,
            string exportDirectory,
            string scopeDescription,
            Func<string, string> sanitizer,
            CancellationToken ct,
            Action<float> onProgress,
            long maxExportBytes,
            int perBatchDelayMs)
        {
            if (string.IsNullOrWhiteSpace(exportDirectory))
            {
                return new DebugExportResult(DebugExportStatus.Failed, null, 0, 0, false, "导出目录为空");
            }

            long byteBudget = Math.Max(4096L, maxExportBytes);
            string tmpPath = null;
            string finalPath = null;

            try
            {
                Directory.CreateDirectory(exportDirectory);
                string baseName = $"zm_logs_{DateTime.Now:yyyyMMdd_HHmmss_fff}";
                tmpPath = Path.Combine(exportDirectory, $".zm_export_{Guid.NewGuid():N}.tmp");

                UTF8Encoding utf8 = new UTF8Encoding(false);
                long writtenBytes = 0;
                int exportedCount = 0;
                bool truncated = false;
                string safeScope = ExceptionSnapshotManager.ApplySanitizerFailClosed(sanitizer, scopeDescription ?? "Filtered Console", "export.scope");

                using (FileStream fs = new FileStream(tmpPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                using (StreamWriter writer = new StreamWriter(fs, utf8, 16 * 1024))
                {
                    string header =
                        $"# ZMDebugKit Export (Sanitized Snapshot)\n" +
                        $"# TimeUtc: {DateTime.UtcNow:O}\n" +
                        $"# Scope: {safeScope}\n" +
                        $"# Count: {records.Count}\n\n";
                    WriteChunk(writer, utf8, header, ref writtenBytes);

                    int total = Math.Max(1, records.Count);
                    StringBuilder line = new StringBuilder(256);
                    for (int i = 0; i < records.Count; i++)
                    {
                        if (ct.IsCancellationRequested)
                        {
                            writer.Dispose();
                            fs.Dispose();
                            SafeDeleteFile(tmpPath);
                            return new DebugExportResult(DebugExportStatus.Cancelled, null, 0, exportedCount, false, "用户取消导出");
                        }

                        if (perBatchDelayMs > 0 && (i % 32 == 0))
                        {
                            Thread.Sleep(perBatchDelayMs);
                        }

                        LogEventRecord r = records[i];
                        if (r == null) continue;
                        string safeMsg = ExceptionSnapshotManager.ApplySanitizerFailClosed(sanitizer, r.RawMessage, "export.message");
                        string safeStack = string.IsNullOrEmpty(r.StackTrace)
                            ? string.Empty
                            : ExceptionSnapshotManager.ApplySanitizerFailClosed(sanitizer, r.StackTrace, "export.stack");

                        line.Clear();
                        line.Append('[').Append(r.TimestampUtc.ToString("HH:mm:ss.fff")).Append("] ");
                        line.Append('[').Append(GetLevelName(r.Level)).Append("] ");
                        if (!string.IsNullOrEmpty(r.Module)) line.Append('[').Append(r.Module).Append("] ");
                        if (!string.IsNullOrEmpty(r.Developer)) line.Append('[').Append(r.Developer).Append("] ");
                        line.Append("(T").Append(r.ThreadId).Append(") ");
                        line.AppendLine(safeMsg);
                        if (!string.IsNullOrEmpty(safeStack))
                        {
                            line.AppendLine(safeStack);
                        }

                        string entryText = line.ToString();
                        int entryBytes = utf8.GetByteCount(entryText);
                        if (writtenBytes + entryBytes > byteBudget)
                        {
                            truncated = true;
                            WriteChunk(writer, utf8, "\n... [EXPORT TRUNCATED: SIZE LIMIT REACHED]\n", ref writtenBytes);
                            break;
                        }

                        writer.Write(entryText);
                        writtenBytes += entryBytes;
                        exportedCount++;

                        if ((i & 31) == 0 || i == records.Count - 1)
                        {
                            onProgress?.Invoke((i + 1) / (float)total);
                        }
                    }

                    writer.Flush();
                }

                if (ct.IsCancellationRequested)
                {
                    SafeDeleteFile(tmpPath);
                    return new DebugExportResult(DebugExportStatus.Cancelled, null, 0, exportedCount, truncated, "用户取消导出");
                }

                finalPath = MoveTempFileToUniqueDestination(tmpPath, exportDirectory, baseName, ".log");
                tmpPath = null;
                onProgress?.Invoke(1f);
                return new DebugExportResult(DebugExportStatus.Succeeded, finalPath, writtenBytes, exportedCount, truncated, null);
            }
            catch (Exception ex)
            {
                SafeDeleteFile(tmpPath);
                return new DebugExportResult(DebugExportStatus.Failed, null, 0, 0, false, $"{ex.GetType().Name}: {ex.Message}");
            }
        }

        private static DebugExportResult ExportExceptionSnapshotCore(
            ExceptionSnapshotRecord snapshot,
            string exportDirectory,
            Func<string, string> sanitizer,
            CancellationToken ct,
            Action<float> onProgress,
            long maxExportBytes)
        {
            if (snapshot == null)
            {
                return new DebugExportResult(DebugExportStatus.Failed, null, 0, 0, false, "未选择异常快照");
            }

            if (string.IsNullOrWhiteSpace(exportDirectory))
            {
                return new DebugExportResult(DebugExportStatus.Failed, null, 0, 0, false, "导出目录为空");
            }

            string tmpPath = null;
            try
            {
                ct.ThrowIfCancellationRequested();
                Directory.CreateDirectory(exportDirectory);
                onProgress?.Invoke(0.25f);

                // 二次走脱敏，确保即使快照最初生成时未配置脱敏器，导出时也严格遵守导出脱敏策略
                ExceptionSnapshotRecord exportCopy = new ExceptionSnapshotRecord
                {
                    SchemaVersion = snapshot.SchemaVersion,
                    SnapshotId = snapshot.SnapshotId,
                    TimestampUtc = snapshot.TimestampUtc,
                    TriggerSequenceId = snapshot.TriggerSequenceId,
                    ExceptionType = ExceptionSnapshotManager.ApplySanitizerFailClosed(sanitizer, snapshot.ExceptionType, "export.snapshot.type"),
                    Message = ExceptionSnapshotManager.ApplySanitizerFailClosed(sanitizer, snapshot.Message, "export.snapshot.message"),
                    StackTrace = ExceptionSnapshotManager.ApplySanitizerFailClosed(sanitizer, snapshot.StackTrace, "export.snapshot.stack"),
                    MergedCount = snapshot.MergedCount,
                    AppVersion = snapshot.AppVersion,
                    BuildIdentifier = snapshot.BuildIdentifier,
                    SceneName = snapshot.SceneName,
                    DeviceModel = snapshot.DeviceModel,
                    OperatingSystem = snapshot.OperatingSystem,
                    PerfSampleTimeUtc = snapshot.PerfSampleTimeUtc,
                    PerfSummary = snapshot.PerfSummary
                };

                if (snapshot.ContextEvents != null)
                {
                    for (int i = 0; i < snapshot.ContextEvents.Count; i++)
                    {
                        if (ct.IsCancellationRequested)
                        {
                            return new DebugExportResult(DebugExportStatus.Cancelled, null, 0, 0, false, "用户取消导出");
                        }

                        SnapshotEventItem e = snapshot.ContextEvents[i];
                        if (e == null) continue;
                        exportCopy.ContextEvents.Add(new SnapshotEventItem
                        {
                            SequenceId = e.SequenceId,
                            TimeUtc = e.TimeUtc,
                            ThreadId = e.ThreadId,
                            Level = e.Level,
                            UnityLogType = e.UnityLogType,
                            Module = e.Module,
                            Developer = e.Developer,
                            Source = e.Source,
                            Message = ExceptionSnapshotManager.ApplySanitizerFailClosed(sanitizer, e.Message, "export.snapshot.ctx.message"),
                            StackTrace = string.IsNullOrEmpty(e.StackTrace)
                                ? string.Empty
                                : ExceptionSnapshotManager.ApplySanitizerFailClosed(sanitizer, e.StackTrace, "export.snapshot.ctx.stack")
                        });
                    }
                }

                onProgress?.Invoke(0.6f);
                SerializeBoundedSnapshotJson(exportCopy, maxExportBytes, encodeBytes: true, out byte[] bytes, out _, out bool truncated);

                tmpPath = Path.Combine(exportDirectory, $".zm_snap_export_{Guid.NewGuid():N}.tmp");

                using (FileStream fs = new FileStream(tmpPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    fs.Write(bytes, 0, bytes.Length);
                    fs.Flush();
                }

                if (ct.IsCancellationRequested)
                {
                    SafeDeleteFile(tmpPath);
                    return new DebugExportResult(DebugExportStatus.Cancelled, null, 0, 0, truncated, "用户取消导出");
                }

                string finalPath = MoveTempFileToUniqueDestination(tmpPath, exportDirectory, snapshot.SnapshotId ?? "zm_snapshot", ".json");
                tmpPath = null;
                onProgress?.Invoke(1f);
                return new DebugExportResult(DebugExportStatus.Succeeded, finalPath, bytes.Length, exportCopy.ContextEvents.Count + 1, truncated, null);
            }
            catch (OperationCanceledException)
            {
                SafeDeleteFile(tmpPath);
                return new DebugExportResult(DebugExportStatus.Cancelled, null, 0, 0, false, "用户取消导出");
            }
            catch (Exception ex)
            {
                SafeDeleteFile(tmpPath);
                return new DebugExportResult(DebugExportStatus.Failed, null, 0, 0, false, $"{ex.GetType().Name}: {ex.Message}");
            }
        }

        private static string MoveTempFileToUniqueDestination(string tmpPath, string dir, string baseName, string extension)
        {
            for (int attempt = 0; attempt < 8; attempt++)
            {
                string dest = ResolveUniqueDestinationPath(dir, baseName, extension);
                try
                {
                    File.Move(tmpPath, dest);
                    return dest;
                }
                catch (IOException) when (File.Exists(dest) && attempt < 7)
                {
                    // 并发同毫秒落盘目标冲突，重试分配新文件名
                }
            }

            string fallback = Path.Combine(dir, $"{SanitizeBaseName(baseName)}_{Guid.NewGuid():N}{extension}");
            File.Move(tmpPath, fallback);
            return fallback;
        }

        internal static string SafeTruncatePrefix(string text, int maxChars)
        {
            if (string.IsNullOrEmpty(text) || maxChars <= 0 || text.Length <= maxChars)
            {
                return text ?? string.Empty;
            }
            int cut = maxChars;
            if (cut > 0 && char.IsHighSurrogate(text[cut - 1]))
            {
                cut--;
            }
            return text.Substring(0, cut);
        }

        internal static string SafeTruncateSuffix(string text, int maxChars)
        {
            if (string.IsNullOrEmpty(text) || maxChars <= 0 || text.Length <= maxChars)
            {
                return text ?? string.Empty;
            }
            int start = text.Length - maxChars;
            if (start < text.Length && char.IsLowSurrogate(text[start]))
            {
                start++;
            }
            return text.Substring(start);
        }

        private static string ResolveUniqueDestinationPath(string dir, string baseName, string extension)
        {
            string safeBase = SanitizeBaseName(baseName);
            string candidate = Path.Combine(dir, safeBase + extension);
            if (!File.Exists(candidate))
            {
                return candidate;
            }

            for (int i = 1; i <= 500; i++)
            {
                candidate = Path.Combine(dir, $"{safeBase}_{i}{extension}");
                if (!File.Exists(candidate))
                {
                    return candidate;
                }
            }

            return Path.Combine(dir, $"{safeBase}_{Guid.NewGuid():N}{extension}");
        }

        private static string SanitizeBaseName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "zm_export";
            StringBuilder sb = new StringBuilder(name.Length);
            for (int i = 0; i < name.Length; i++)
            {
                char ch = name[i];
                sb.Append((char.IsLetterOrDigit(ch) || ch == '_' || ch == '-') ? ch : '_');
            }
            return sb.ToString();
        }

        private static void WriteChunk(StreamWriter writer, UTF8Encoding utf8, string text, ref long writtenBytes)
        {
            writer.Write(text);
            writtenBytes += utf8.GetByteCount(text);
        }

        private static void SafeDeleteFile(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                if (File.Exists(path)) File.Delete(path);
            }
            catch
            {
                // 清理失败忽略
            }
        }

        // ==================== 本地日志文件流式分析与跨平台分享（支持钉钉/微信系统分享） ====================

        internal sealed class LogFileAnalysisReport
        {
            public string FileName;
            public long FileBytes;
            public int TotalLines;
            public int ErrorCount;
            public int ExceptionCount;
            public int WarningCount;
            public int InfoCount;
            public bool TruncatedScan;
            public readonly List<KeyValuePair<string, int>> TopIssues = new List<KeyValuePair<string, int>>();

            public string ToFormattedReport()
            {
                StringBuilder sb = new StringBuilder(512);
                sb.AppendLine($"=== 日志诊断分析报告: {FileName} ===");
                sb.AppendLine($"文件大小: {FileBytes / 1024.0:F1} KiB · 扫描行数: {TotalLines}{(TruncatedScan ? " (已达 8 MiB 安全上限)" : string.Empty)}");
                sb.AppendLine($"级别分布: Exception {ExceptionCount} · Error {ErrorCount} · Warning {WarningCount} · Info/Log {InfoCount}");
                if (TopIssues.Count == 0)
                {
                    sb.AppendLine("\n[健康状态] 未检测到 Error / Exception 异常记录。");
                }
                else
                {
                    sb.AppendLine($"\n--- 高频异常/错误 Top {TopIssues.Count} ---");
                    for (int i = 0; i < TopIssues.Count; i++)
                    {
                        sb.AppendLine($"{i + 1}. (×{TopIssues[i].Value}) {TopIssues[i].Key}");
                    }
                }
                return sb.ToString();
            }
        }

        internal static LogFileAnalysisReport AnalyzeLogFile(string fullPath, Func<string, string> sanitizer = null, long maxScanBytes = DefaultMaxExportBytes)
        {
            LogFileAnalysisReport report = new LogFileAnalysisReport
            {
                FileName = string.IsNullOrEmpty(fullPath) ? "unknown.log" : Path.GetFileName(fullPath)
            };

            if (string.IsNullOrEmpty(fullPath) || !File.Exists(fullPath))
            {
                return report;
            }

            Dictionary<string, int> issueCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            try
            {
                using (FileStream fs = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    report.FileBytes = fs.Length;
                    long scannedBytes = 0;
                    using (StreamReader reader = new StreamReader(fs, Encoding.UTF8, true, 16 * 1024))
                    {
                        string line;
                        while ((line = reader.ReadLine()) != null)
                        {
                            report.TotalLines++;
                            scannedBytes += Encoding.UTF8.GetByteCount(line) + 2;
                            if (scannedBytes > maxScanBytes)
                            {
                                report.TruncatedScan = true;
                                break;
                            }

                            if (line.Length == 0) continue;

                            int headLen = Math.Min(line.Length, 256);
                            bool isExc = line.IndexOf("Exception >>>", 0, headLen, StringComparison.OrdinalIgnoreCase) >= 0
                                         || line.IndexOf("[EXC]", 0, headLen, StringComparison.OrdinalIgnoreCase) >= 0
                                         || line.IndexOf("[FTL]", 0, headLen, StringComparison.OrdinalIgnoreCase) >= 0
                                         || line.IndexOf("[Fatal]", 0, headLen, StringComparison.OrdinalIgnoreCase) >= 0
                                         || line.IndexOf("Exception:", 0, headLen, StringComparison.Ordinal) >= 0;
                            bool isErr = !isExc && (line.StartsWith("Error >>>", StringComparison.OrdinalIgnoreCase)
                                                    || line.IndexOf("[ERR]", 0, headLen, StringComparison.OrdinalIgnoreCase) >= 0
                                                    || line.IndexOf("[Error]", 0, headLen, StringComparison.OrdinalIgnoreCase) >= 0
                                                    || line.StartsWith("Assert >>>", StringComparison.OrdinalIgnoreCase));
                            bool isWrn = !isExc && !isErr && (line.StartsWith("Warning >>>", StringComparison.OrdinalIgnoreCase)
                                                              || line.IndexOf("[WRN]", 0, headLen, StringComparison.OrdinalIgnoreCase) >= 0
                                                              || line.IndexOf("[Warning]", 0, headLen, StringComparison.OrdinalIgnoreCase) >= 0);
                            bool isInf = !isExc && !isErr && !isWrn && (line.StartsWith("Log >>>", StringComparison.OrdinalIgnoreCase)
                                                                        || line.IndexOf("[INF]", 0, headLen, StringComparison.OrdinalIgnoreCase) >= 0
                                                                        || line.IndexOf("[Info]", 0, headLen, StringComparison.OrdinalIgnoreCase) >= 0);

                            if (isExc)
                            {
                                report.ExceptionCount++;
                                RecordIssueSignature(issueCounts, line, sanitizer);
                            }
                            else if (isErr)
                            {
                                report.ErrorCount++;
                                RecordIssueSignature(issueCounts, line, sanitizer);
                            }
                            else if (isWrn)
                            {
                                report.WarningCount++;
                            }
                            else if (isInf)
                            {
                                report.InfoCount++;
                            }
                        }
                    }
                }
            }
            catch
            {
                // 文件读取异常时返回已采集部分
            }

            if (issueCounts.Count > 0)
            {
                List<KeyValuePair<string, int>> sorted = new List<KeyValuePair<string, int>>(issueCounts);
                sorted.Sort((a, b) => b.Value.CompareTo(a.Value));
                int take = Math.Min(5, sorted.Count);
                for (int i = 0; i < take; i++)
                {
                    report.TopIssues.Add(sorted[i]);
                }
            }

            return report;
        }

        private static void RecordIssueSignature(Dictionary<string, int> counts, string rawLine, Func<string, string> sanitizer)
        {
            string normalized = StripTimestampForIssueSignature(rawLine);
            if (normalized.Length > 512)
            {
                normalized = SafeTruncatePrefix(normalized, 512);
            }

            string safe = sanitizer != null
                ? ExceptionSnapshotManager.ApplySanitizerFailClosed(sanitizer, normalized, "analyze.issue")
                : normalized;
            string sig = safe.Length > 120 ? SafeTruncatePrefix(safe, 120) + "…" : safe;
            if (counts.TryGetValue(sig, out int existing))
            {
                counts[sig] = existing + 1;
            }
            else if (counts.Count < 128)
            {
                counts[sig] = 1;
            }
        }

        private static string StripTimestampForIssueSignature(string line)
        {
            if (string.IsNullOrEmpty(line)) return string.Empty;

            // 格式 1: "Error >>> [yyyy-MM-dd ]HH:mm:ss[.fff] ### [HH:mm:ss-fff ]..."
            int arrow = line.IndexOf(">>>", StringComparison.Ordinal);
            if (arrow >= 0 && arrow < 16)
            {
                string kind = line.Substring(0, arrow + 3);
                int rest = arrow + 3;
                while (rest < line.Length && (line[rest] == ' ' || char.IsDigit(line[rest]) || line[rest] == '-' || line[rest] == ':' || line[rest] == '.'))
                {
                    rest++;
                }

                // 若紧接 ### 再跳过内部时间段 " HH:mm:ss-fff"
                int hashIdx = line.IndexOf("###", rest, Math.Min(16, line.Length - rest), StringComparison.Ordinal);
                if (hashIdx >= 0)
                {
                    int afterHash = hashIdx + 3;
                    int bodyIdx = afterHash;
                    while (bodyIdx < line.Length && (line[bodyIdx] == ' ' || char.IsDigit(line[bodyIdx]) || line[bodyIdx] == ':' || line[bodyIdx] == '-'))
                    {
                        bodyIdx++;
                    }
                    return kind + " ### " + line.Substring(bodyIdx);
                }

                return kind + " " + line.Substring(rest);
            }

            // 格式 2: "[HH:mm:ss.fff] [Error] ..." 或 "2026-12-27 [Error] ..."
            int bracket = line.IndexOf('[', 0, Math.Min(32, line.Length));
            if (bracket > 0)
            {
                return line.Substring(bracket);
            }

            return line;
        }

        internal static string PrepareSanitizedShareCopy(string sourceFilePath, Func<string, string> sanitizer, string exportDir)
        {
            if (string.IsNullOrEmpty(sourceFilePath) || !File.Exists(sourceFilePath))
            {
                return string.Empty;
            }

            string tmpPath = null;
            try
            {
                Directory.CreateDirectory(exportDir);
                string dstPath = Path.Combine(exportDir, "share_" + Path.GetFileName(sourceFilePath));
                tmpPath = Path.Combine(exportDir, $".share_{Guid.NewGuid():N}.tmp");
                UTF8Encoding utf8 = new UTF8Encoding(false);
                int nlBytes = Environment.NewLine.Length;
                long written = 0;
                // 统一先写临时文件再原子替换至 ZMDebugExports（即便无脱敏回调，也避免直接分享活跃写入中的日志文件，失败时不留残损文件）
                using (FileStream inFs = new FileStream(sourceFilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (StreamReader reader = new StreamReader(inFs, Encoding.UTF8, true, 16 * 1024))
                using (FileStream outFs = new FileStream(tmpPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                using (StreamWriter writer = new StreamWriter(outFs, utf8, 16 * 1024))
                {
                    string line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        string safe = sanitizer != null
                            ? ExceptionSnapshotManager.ApplySanitizerFailClosed(sanitizer, line, "share.file.line")
                            : line;
                        int lineBytes = utf8.GetByteCount(safe) + nlBytes;
                        if (written + lineBytes > DefaultMaxExportBytes)
                        {
                            writer.WriteLine("[SHARE FILE TRUNCATED BY MAX SIZE LIMIT]");
                            break;
                        }
                        writer.WriteLine(safe);
                        written += lineBytes;
                    }
                    writer.Flush();
                }

                if (File.Exists(dstPath))
                {
                    try
                    {
                        File.Replace(tmpPath, dstPath, destinationBackupFileName: null, ignoreMetadataErrors: true);
                    }
                    catch (PlatformNotSupportedException)
                    {
                        SafeDeleteFile(dstPath);
                        File.Move(tmpPath, dstPath);
                    }
                }
                else
                {
                    File.Move(tmpPath, dstPath);
                }
                tmpPath = null;

                PruneOldShareCopies(exportDir, maxKeep: 5);
                return dstPath;
            }
            catch
            {
                SafeDeleteFile(tmpPath);
                return string.Empty;
            }
        }

        private static void PruneOldShareCopies(string exportDir, int maxKeep)
        {
            try
            {
                string[] files = Directory.GetFiles(exportDir, "share_*.log", SearchOption.TopDirectoryOnly);
                if (files.Length <= maxKeep) return;
                long[] writeTicks = new long[files.Length];
                for (int i = 0; i < files.Length; i++)
                {
                    writeTicks[i] = -File.GetLastWriteTimeUtc(files[i]).Ticks;
                }
                Array.Sort(writeTicks, files);
                for (int i = maxKeep; i < files.Length; i++)
                {
                    SafeDeleteFile(files[i]);
                }
            }
            catch
            {
                // 清理旧临时分享副本失败时忽略
            }
        }
    }

    internal sealed class PreparedShareBundle
    {
        public bool Succeeded;
        public string ShareFilePath;
        public string Subject;
        public string ShareText;
        public string ErrorMessage;
    }

    /// <summary>
    /// 跨平台日志文件分享桥接器（零外部插件依赖）：
    /// - 支持后台线程异步准备脱敏副本与分析摘要（PrepareShareBundle），再回到主线程安全拉起系统分享界面（InvokePreparedShareOnMainThread）
    /// - 优先支持宿主自定义 LogConfig.fileShareHandler（可一键对接 NativeShare / 钉钉 SDK / wx.shareFileMessage）
    /// - Android：自动探测 FileProvider 直接弹出原生系统分享面板附带 .log 文件到钉钉/微信；未配置 FileProvider 时自动安全降级为系统文本分享（绝不触发 FileUriExposedException）
    /// - iOS：调用原生 UIActivityViewController 直接分享 .log 文件到钉钉/微信/AirDrop
    /// - 桌面端/Editor：在系统文件管理器高亮定位该日志文件并复制路径/分析摘要到剪贴板
    /// </summary>
    internal static class DebugLogShareBridge
    {
#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")]
        private static extern int ZMDebugKit_ShareLogFile(string filePath, string subject, string fallbackText);
#endif

        /// <summary>
        /// 线程安全准备分享包（可在后台 Task.Run 执行大文件扫描与脱敏拷贝，不卡主线程）。
        /// </summary>
        internal static PreparedShareBundle PrepareShareBundle(
            string sourceFilePath,
            string exportDir,
            string analysisSummary,
            string fallbackTailText,
            Func<string, string> sanitizer)
        {
            if (string.IsNullOrEmpty(sourceFilePath) || !File.Exists(sourceFilePath))
            {
                return new PreparedShareBundle { Succeeded = false, ErrorMessage = "Log file not found" };
            }

            string sharePath = DebugLogExporter.PrepareSanitizedShareCopy(sourceFilePath, sanitizer, exportDir);
            if (string.IsNullOrEmpty(sharePath))
            {
                return new PreparedShareBundle { Succeeded = false, ErrorMessage = "Failed to sanitize file" };
            }

            string subject = "ZMDebugKit Log - " + Path.GetFileName(sharePath);
            string shareText = BuildSharePayloadText(subject, analysisSummary, fallbackTailText, sanitizer);
            return new PreparedShareBundle
            {
                Succeeded = true,
                ShareFilePath = sharePath,
                Subject = subject,
                ShareText = shareText
            };
        }

        internal static bool ShareLogFile(
            string sourceFilePath,
            string analysisSummary,
            string fallbackTailText,
            Func<string, string> sanitizer,
            out string statusMessage)
        {
            string exportDir = Path.Combine(Application.persistentDataPath, "ZMDebugExports");
            PreparedShareBundle bundle = PrepareShareBundle(sourceFilePath, exportDir, analysisSummary, fallbackTailText, sanitizer);
            return InvokePreparedShareOnMainThread(bundle, out statusMessage);
        }

        internal static bool InvokePreparedShareOnMainThread(PreparedShareBundle bundle, out string statusMessage)
        {
            statusMessage = string.Empty;
            if (bundle == null || !bundle.Succeeded)
            {
                statusMessage = bundle != null && !string.IsNullOrEmpty(bundle.ErrorMessage)
                    ? bundle.ErrorMessage
                    : RuntimeHudUIKit.L("分享准备失败", "Share preparation failed");
                return false;
            }

            string sharePath = bundle.ShareFilePath;
            string subject = bundle.Subject;
            string shareText = bundle.ShareText;

            // 1. 优先回调宿主自定义分享（如 NativeShare / 钉钉 SDK / 微信小游戏 wx.shareFileMessage）
            Action<string, string> customShare = Debuger.cfg != null ? Debuger.cfg.fileShareHandler : null;
            if (customShare != null)
            {
                try
                {
                    customShare(sharePath, shareText);
                    statusMessage = RuntimeHudUIKit.L("已调用自定义分享接口", "Shared via custom handler");
                    return true;
                }
                catch (Exception ex)
                {
                    statusMessage = "Share handler failed: " + ex.Message;
                    return false;
                }
            }

#if UNITY_ANDROID && !UNITY_EDITOR
            return ShareOnAndroid(sharePath, subject, shareText, out statusMessage);
#elif UNITY_IOS && !UNITY_EDITOR
            try
            {
                if (ZMDebugKit_ShareLogFile(sharePath, subject, shareText) != 0)
                {
                    statusMessage = RuntimeHudUIKit.L("已拉起 iOS 系统分享（可选钉钉/微信）", "Opened iOS Share Sheet");
                    return true;
                }
            }
            catch
            {
                // 回退剪贴板
            }
            RuntimeHudUIKit.CopyToClipboard(shareText);
            statusMessage = RuntimeHudUIKit.L("已复制脱敏摘要与日志到剪贴板", "Copied sanitized log to clipboard");
            return true;
#elif UNITY_WEBGL && !UNITY_EDITOR
            RuntimeHudUIKit.CopyToClipboard(shareText);
            statusMessage = RuntimeHudUIKit.L("已复制脱敏日志到剪贴板，可直接粘贴到钉钉", "Copied log to clipboard");
            return true;
#else
            RuntimeHudUIKit.CopyToClipboard(shareText);
            TryRevealFileInDesktopExplorer(sharePath);
            statusMessage = RuntimeHudUIKit.L($"已定位文件并复制摘要: {Path.GetFileName(sharePath)}", $"Revealed & copied: {Path.GetFileName(sharePath)}");
            return true;
#endif
        }

        private static string BuildSharePayloadText(string subject, string summary, string tail, Func<string, string> sanitizer)
        {
            StringBuilder sb = new StringBuilder(2048);
            sb.AppendLine(subject);
            if (!string.IsNullOrEmpty(summary))
            {
                string safeSummary = sanitizer != null
                    ? ExceptionSnapshotManager.ApplySanitizerFailClosed(sanitizer, summary, "share.summary")
                    : summary;
                sb.AppendLine(safeSummary);
            }
            if (!string.IsNullOrEmpty(tail))
            {
                string safeTail = sanitizer != null
                    ? ExceptionSnapshotManager.ApplySanitizerFailClosed(sanitizer, tail, "share.tail")
                    : tail;
                if (safeTail.Length > 4000)
                {
                    safeTail = DebugLogExporter.SafeTruncateSuffix(safeTail, 4000);
                }
                sb.AppendLine("--- 末尾日志节选 ---");
                sb.Append(safeTail);
            }
            return sb.ToString();
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        private static bool ShareOnAndroid(string filePath, string subject, string fallbackText, out string statusMessage)
        {
            try
            {
                using (AndroidJavaClass unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (AndroidJavaObject activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity"))
                using (AndroidJavaObject intentClass = new AndroidJavaClass("android.content.Intent"))
                using (AndroidJavaObject intent = new AndroidJavaObject("android.content.Intent"))
                {
                    using (intent.Call<AndroidJavaObject>("setAction", intentClass.GetStatic<string>("ACTION_SEND"))) { }
                    using (intent.Call<AndroidJavaObject>("setType", "text/plain")) { }
                    using (intent.Call<AndroidJavaObject>("putExtra", intentClass.GetStatic<string>("EXTRA_SUBJECT"), subject)) { }

                    AndroidJavaObject contentUri = TryResolveAndroidContentUri(activity, filePath);
                    try
                    {
                        bool attachedFile = contentUri != null;
                        if (attachedFile)
                        {
                            using (intent.Call<AndroidJavaObject>("putExtra", intentClass.GetStatic<string>("EXTRA_STREAM"), contentUri)) { }
                            using (intent.Call<AndroidJavaObject>("addFlags", intentClass.GetStatic<int>("FLAG_GRANT_READ_URI_PERMISSION"))) { }
                            try
                            {
                                using (AndroidJavaClass clipDataClass = new AndroidJavaClass("android.content.ClipData"))
                                using (AndroidJavaObject clip = clipDataClass.CallStatic<AndroidJavaObject>("newRawUri", subject, contentUri))
                                {
                                    intent.Call("setClipData", clip);
                                }
                            }
                            catch
                            {
                                // 旧系统或非标准 ROM 不支持 ClipData 时忽略
                            }
                        }
                        else
                        {
                            // 宿主 APK 未声明 FileProvider 时自动降级为系统文本分享（避免 Android 7+ FileUriExposedException）
                            using (intent.Call<AndroidJavaObject>("putExtra", intentClass.GetStatic<string>("EXTRA_TEXT"), fallbackText)) { }
                            RuntimeHudUIKit.CopyToClipboard(fallbackText);
                        }

                        using (AndroidJavaObject chooser = intentClass.CallStatic<AndroidJavaObject>("createChooser", intent, "分享日志到钉钉 / 微信"))
                        {
                            activity.Call("startActivity", chooser);
                        }

                        statusMessage = attachedFile
                            ? "已拉起系统分享（.log 完整文件，可直接发钉钉）"
                            : "已拉起系统分享（摘要文本；配置 FileProvider 可发整文件）";
                        return true;
                    }
                    finally
                    {
                        contentUri?.Dispose();
                    }
                }
            }
            catch (Exception ex)
            {
                RuntimeHudUIKit.CopyToClipboard(fallbackText);
                statusMessage = $"系统分享不可用({ex.GetType().Name})，已复制日志到剪贴板";
                return false;
            }
        }

        private static AndroidJavaObject TryResolveAndroidContentUri(AndroidJavaObject activity, string filePath)
        {
            string pkg = activity.Call<string>("getPackageName");
            string configured = Debuger.cfg != null ? Debuger.cfg.androidFileProviderAuthority : null;
            string[] authorities = string.IsNullOrEmpty(configured)
                ? new[] { pkg + ".zmdebugkit.fileprovider", pkg + ".fileprovider", pkg + ".provider" }
                : new[] { configured, pkg + ".zmdebugkit.fileprovider", pkg + ".fileprovider" };
            string[] providerClasses = { "com.zm.debugkit.ZMDebugKitFileProvider", "androidx.core.content.FileProvider", "android.support.v4.content.FileProvider" };

            using (AndroidJavaObject javaFile = new AndroidJavaObject("java.io.File", filePath))
            {
                for (int c = 0; c < providerClasses.Length; c++)
                {
                    try
                    {
                        using (AndroidJavaClass fp = new AndroidJavaClass(providerClasses[c]))
                        {
                            for (int a = 0; a < authorities.Length; a++)
                            {
                                try
                                {
                                    AndroidJavaObject uri = fp.CallStatic<AndroidJavaObject>("getUriForFile", activity, authorities[a], javaFile);
                                    if (uri != null) return uri;
                                }
                                catch
                                {
                                    // 尝试下一个 authority
                                }
                            }
                        }
                    }
                    catch
                    {
                        // 尝试下一个 FileProvider 类
                    }
                }
            }
            return null;
        }
#endif

        private static void TryRevealFileInDesktopExplorer(string fullPath)
        {
#if UNITY_EDITOR || UNITY_STANDALONE_WIN || UNITY_STANDALONE_OSX
            try
            {
                if (Application.platform == RuntimePlatform.WindowsEditor || Application.platform == RuntimePlatform.WindowsPlayer)
                {
                    string safeWin = (fullPath ?? string.Empty).Replace('/', '\\').Replace("\"", string.Empty);
                    using (Process.Start("explorer.exe", "/select,\"" + safeWin + "\"")) { }
                }
                else if (Application.platform == RuntimePlatform.OSXEditor || Application.platform == RuntimePlatform.OSXPlayer)
                {
                    string safeMac = (fullPath ?? string.Empty).Replace("\"", "\\\"");
                    using (Process.Start("open", "-R \"" + safeMac + "\"")) { }
                }
            }
            catch
            {
                // 桌面文件管理器拉起失败时静默忽略（剪贴板已复制）
            }
#endif
        }
    }

    /// <summary>
    /// 钉钉群自定义机器人 Webhook 直推引擎（零外部依赖，支持可选 HMAC-SHA256 加签与强制失败封闭脱敏）。
    /// 仅在开发者/测试手动触发点击时外发，绝不后台静默上报。
    /// </summary>
    internal static class DingTalkWebhookSender
    {
        internal const int MaxMarkdownBodyChars = 12000;

        private static bool IsDingTalkErrCodeZero(string resp)
        {
            int idx = resp.IndexOf("\"errcode\"", StringComparison.OrdinalIgnoreCase);
            if (idx < 0) return false;
            int p = idx + 9;
            while (p < resp.Length && char.IsWhiteSpace(resp[p])) p++;
            if (p >= resp.Length || resp[p] != ':') return false;
            p++;
            while (p < resp.Length && char.IsWhiteSpace(resp[p])) p++;
            if (p >= resp.Length || resp[p] != '0') return false;
            return p + 1 >= resp.Length || !char.IsDigit(resp[p + 1]);
        }

        internal static string BuildSignedWebhookUrl(string webhookUrl, string secret, long? timestampMsOverride = null)
        {
            string trimmedUrl = (webhookUrl ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(trimmedUrl))
            {
                return string.Empty;
            }

            string trimmedSecret = (secret ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(trimmedSecret))
            {
                return trimmedUrl;
            }

            long ts = timestampMsOverride ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            string stringToSign = ts + "\n" + trimmedSecret;
            byte[] keyBytes = Encoding.UTF8.GetBytes(trimmedSecret);
            byte[] msgBytes = Encoding.UTF8.GetBytes(stringToSign);
            string signBase64;
            using (HMACSHA256 hmac = new HMACSHA256(keyBytes))
            {
                signBase64 = Convert.ToBase64String(hmac.ComputeHash(msgBytes));
            }

            string encodedSign = Uri.EscapeDataString(signBase64);
            string sep = trimmedUrl.IndexOf('?') >= 0 ? "&" : "?";
            return trimmedUrl + sep + "timestamp=" + ts + "&sign=" + encodedSign;
        }

        internal static string BuildMarkdownPayloadJson(string title, string markdownBody, Func<string, string> sanitizer)
        {
            string safeTitle = ExceptionSnapshotManager.ApplySanitizerFailClosed(sanitizer, title ?? "ZMDebugKit 报告", "dingtalk.title");
            string safeBody = ExceptionSnapshotManager.ApplySanitizerFailClosed(sanitizer, markdownBody ?? string.Empty, "dingtalk.body");
            if (safeBody.Length > MaxMarkdownBodyChars)
            {
                safeBody = DebugLogExporter.SafeTruncatePrefix(safeBody, MaxMarkdownBodyChars) + "\n\n> *(内容超出钉钉单条消息长度限制，已截断)*";
            }

            StringBuilder sb = new StringBuilder(safeBody.Length + 160);
            sb.Append("{\"msgtype\":\"markdown\",\"markdown\":{\"title\":\"");
            AppendJsonEscaped(sb, safeTitle);
            sb.Append("\",\"text\":\"");
            AppendJsonEscaped(sb, safeBody);
            sb.Append("\"}}");
            return sb.ToString();
        }

        internal static IEnumerator SendMarkdownCoroutine(
            string webhookUrl,
            string secret,
            string title,
            string markdownBody,
            Func<string, string> sanitizer,
            Action<bool, string> onComplete)
        {
            string signedUrl = BuildSignedWebhookUrl(webhookUrl, secret);
            if (string.IsNullOrEmpty(signedUrl))
            {
                onComplete?.Invoke(false, RuntimeHudUIKit.L("请先在「设置」页配置钉钉机器人 Webhook", "Configure DingTalk Webhook in System tab first"));
                yield break;
            }

            if (!Uri.TryCreate(signedUrl, UriKind.Absolute, out Uri parsedUri)
                || !string.Equals(parsedUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                onComplete?.Invoke(false, RuntimeHudUIKit.L("钉钉 Webhook 地址格式无效（仅支持 https://）", "Invalid DingTalk Webhook URL (https:// required)"));
                yield break;
            }

            string json = BuildMarkdownPayloadJson(title, markdownBody, sanitizer);
            byte[] payload = Encoding.UTF8.GetBytes(json);

            UnityWebRequest req = null;
            try
            {
                req = new UnityWebRequest(signedUrl, UnityWebRequest.kHttpVerbPOST);
                req.uploadHandler = new UploadHandlerRaw(payload);
                req.downloadHandler = new DownloadHandlerBuffer();
                req.SetRequestHeader("Content-Type", "application/json; charset=utf-8");
                req.timeout = 10;
            }
            catch (Exception ex)
            {
                req?.Dispose();
                // 仅输出异常类型，绝不拼接 ex.Message 避免把 signedUrl 中的 access_token/sign 暴露在界面上
                onComplete?.Invoke(false, RuntimeHudUIKit.L("创建钉钉请求失败: ", "DingTalk request error: ") + ex.GetType().Name);
                yield break;
            }

            using (req)
            {
                yield return req.SendWebRequest();

#if UNITY_2020_2_OR_NEWER
                bool netOk = req.result == UnityWebRequest.Result.Success;
#else
                bool netOk = !req.isNetworkError && !req.isHttpError;
#endif
                string resp = req.downloadHandler != null ? req.downloadHandler.text : string.Empty;
                if (netOk && (string.IsNullOrEmpty(resp) || IsDingTalkErrCodeZero(resp)))
                {
                    onComplete?.Invoke(true, RuntimeHudUIKit.L("已直推钉钉群！", "Pushed to DingTalk!"));
                }
                else
                {
                    string errInfo = !string.IsNullOrEmpty(resp) ? resp : (req.error ?? "HTTP " + req.responseCode);
                    if (errInfo.Length > 72) errInfo = DebugLogExporter.SafeTruncatePrefix(errInfo, 72) + "…";
                    onComplete?.Invoke(false, RuntimeHudUIKit.L("钉钉推送失败: ", "DingTalk failed: ") + errInfo);
                }
            }
        }

        private static void AppendJsonEscaped(StringBuilder sb, string s)
        {
            if (string.IsNullOrEmpty(s)) return;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20)
                        {
                            sb.Append("\\u").Append(((int)c).ToString("x4"));
                        }
                        else
                        {
                            sb.Append(c);
                        }
                        break;
                }
            }
        }
    }
}
