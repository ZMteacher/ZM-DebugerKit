using System;
using System.Text;
using UnityEngine;

namespace ZM.DebugerKit
{
    /// <summary>
    /// 日志条目截断、脱敏过滤（fail-closed）与文本格式化器。
    /// </summary>
    internal sealed class LogEntryFormatter
    {
        [ThreadStatic]
        private static StringBuilder tEntryBuilder;

        internal const string TruncationMarker = "... [TRUNCATED]";
        internal const string ContentFilterFailedMarker = "[CONTENT FILTER FAILED]";
        private const int EntryFixedOverheadBytes = 64;

        private readonly int mMaxSingleLogBytes;
        private readonly Func<string, string> mContentFilter;
        private readonly Action<string> mReportFilterWarningOnce;

        internal LogEntryFormatter(int maxSingleLogBytes, Func<string, string> contentFilter, Action<string> reportFilterWarningOnce)
        {
            mMaxSingleLogBytes = Math.Max(128, maxSingleLogBytes);
            mContentFilter = contentFilter;
            mReportFilterWarningOnce = reportFilterWarningOnce;
        }

        internal LogData PrepareBoundedEntry(LogData source, out int estimatedBytes)
        {
            int maxPayloadBytes = Math.Max(64, mMaxSingleLogBytes - EntryFixedOverheadBytes);

            string logText = source.log ?? string.Empty;
            string traceText = source.trace ?? string.Empty;

            int logBytes = EstimateStringBytes(logText);
            int traceBytes = EstimateStringBytes(traceText);
            int markerBytes = EstimateStringBytes(TruncationMarker);

            if ((long)logBytes + traceBytes > maxPayloadBytes)
            {
                int maxLogBytes;
                if (traceBytes == 0)
                {
                    maxLogBytes = maxPayloadBytes;
                }
                else
                {
                    int twoThirds = (int)(((long)maxPayloadBytes * 2L) / 3L);
                    int budgetForLog = Math.Max(markerBytes, maxPayloadBytes - markerBytes);
                    maxLogBytes = Math.Min(budgetForLog, Math.Max(Math.Min(64, budgetForLog), twoThirds));
                }

                if (logBytes > maxLogBytes)
                {
                    logText = TruncateToByteBudget(logText, maxLogBytes);
                    logBytes = EstimateStringBytes(logText);
                }

                int remainingForTrace = Math.Max(0, maxPayloadBytes - logBytes);
                if (traceBytes > remainingForTrace)
                {
                    traceText = remainingForTrace >= markerBytes
                        ? TruncateToByteBudget(traceText, remainingForTrace)
                        : string.Empty;
                    traceBytes = EstimateStringBytes(traceText);
                }
            }

            int prefixBytes = source.timestampLocalTicks > 0 ? 48 : 0;
            long totalEst = (long)EntryFixedOverheadBytes + prefixBytes + logBytes + traceBytes;
            estimatedBytes = (int)Math.Min(totalEst, mMaxSingleLogBytes);

            if (source.log != null && source.trace != null && ReferenceEquals(logText, source.log) && ReferenceEquals(traceText, source.trace))
            {
                return source;
            }

            return new LogData
            {
                log = logText,
                trace = traceText,
                type = source.type,
                timestampLocalTicks = source.timestampLocalTicks
            };
        }

        internal string FormatLogEntry(LogData data)
        {
            string logText = ApplyContentFilter(data.log, "message");
            string traceText = string.IsNullOrEmpty(data.trace) ? null : ApplyContentFilter(data.trace, "stackTrace");
            return FormatRawEntry(data.type, data.timestampLocalTicks, logText, traceText);
        }

        internal static string FormatDropSummary(DroppedLogSnapshot dropped)
        {
            string message =
                $"[ZMDebugKit] 队列达到上限，已汇总丢弃日志：Log={dropped.Log}, Warning={dropped.Warning}, Error={dropped.Error}, Assert={dropped.Assert}, Exception={dropped.Exception}";
            return FormatRawEntry(LogType.Warning, DateTime.Now.Ticks, message, null);
        }

        private string ApplyContentFilter(string text, string fieldCategory)
        {
            if (mContentFilter == null || string.IsNullOrEmpty(text))
            {
                return text;
            }

            try
            {
                return mContentFilter(text) ?? string.Empty;
            }
            catch (Exception ex)
            {
                // 严禁拼接原文、ex.Message 或堆栈，防止敏感信息泄漏至诊断通道
                mReportFilterWarningOnce?.Invoke(
                    $"[ZMDebugKit] 日志文件过滤失败（操作：ApplyContentFilter，字段：{fieldCategory}，异常类型：{ex.GetType().Name}），已替换为固定占位符且禁止回写原文。");
                return ContentFilterFailedMarker;
            }
        }

        private static string FormatRawEntry(LogType type, long timestampLocalTicks, string log, string trace)
        {
            StringBuilder sb = tEntryBuilder;
            if (sb != null)
            {
                tEntryBuilder = null;
                sb.Clear();
            }
            else
            {
                sb = new StringBuilder(256);
            }

            try
            {
                sb.Append(GetLogTypeName(type));
                sb.Append(" >>> ");
                if (timestampLocalTicks > 0)
                {
                    AppendLocalTimestampPrefix(sb, new DateTime(timestampLocalTicks, DateTimeKind.Local));
                }
                sb.AppendLine(log ?? string.Empty);
                if (!string.IsNullOrEmpty(trace))
                {
                    sb.AppendLine(trace);
                }
                sb.AppendLine();
                return sb.ToString();
            }
            finally
            {
                if (sb.Capacity <= 65536 && tEntryBuilder == null)
                {
                    sb.Clear();
                    tEntryBuilder = sb;
                }
            }
        }

        private static void AppendLocalTimestampPrefix(StringBuilder sb, DateTime dt)
        {
            int y = dt.Year;
            sb.Append((char)('0' + (y / 1000) % 10));
            sb.Append((char)('0' + (y / 100) % 10));
            sb.Append((char)('0' + (y / 10) % 10));
            sb.Append((char)('0' + (y % 10)));
            sb.Append('-');
            AppendTwoDigits(sb, dt.Month);
            sb.Append('-');
            AppendTwoDigits(sb, dt.Day);
            sb.Append(' ');
            AppendTwoDigits(sb, dt.Hour);
            sb.Append(':');
            AppendTwoDigits(sb, dt.Minute);
            sb.Append(':');
            AppendTwoDigits(sb, dt.Second);
            sb.Append('.');
            int ms = dt.Millisecond;
            sb.Append((char)('0' + (ms / 100) % 10));
            sb.Append((char)('0' + (ms / 10) % 10));
            sb.Append((char)('0' + (ms % 10)));
            sb.Append(' ');
        }

        private static void AppendTwoDigits(StringBuilder sb, int v)
        {
            sb.Append((char)('0' + (v / 10) % 10));
            sb.Append((char)('0' + (v % 10)));
        }

        private static string GetLogTypeName(LogType type)
        {
            switch (type)
            {
                case LogType.Warning: return "Warning";
                case LogType.Error: return "Error";
                case LogType.Assert: return "Assert";
                case LogType.Exception: return "Exception";
                default: return "Log";
            }
        }

        private static string TruncateToByteBudget(string text, int maxBytes)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }

            int markerBytes = EstimateStringBytes(TruncationMarker);
            if (maxBytes <= markerBytes)
            {
                return TruncationMarker;
            }

            int allowedChars = Math.Max(0, (maxBytes - markerBytes) / 2);
            if (allowedChars >= text.Length)
            {
                return text;
            }

            if (allowedChars > 0 && char.IsHighSurrogate(text[allowedChars - 1]))
            {
                allowedChars--;
            }

            return text.Substring(0, allowedChars) + TruncationMarker;
        }

        private static int EstimateStringBytes(string value)
        {
            return string.IsNullOrEmpty(value) ? 0 : value.Length * 2;
        }
    }
}
