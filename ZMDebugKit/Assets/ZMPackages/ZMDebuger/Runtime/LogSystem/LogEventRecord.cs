using System;
using UnityEngine;

namespace ZM.DebugerKit
{
    /// <summary>
    /// 统一事件历史中的不可变日志记录，供 F06 异常快照与 F07 调试面板共用。
    /// </summary>
    public sealed class LogEventRecord
    {
        public long SequenceId { get; }
        public DateTime TimestampUtc { get; }
        public DateTime LocalTime { get; }
        public int ThreadId { get; }
        public LogLevel Level { get; }
        public LogType UnityLogType { get; }
        public string Module { get; }
        public string Developer { get; }
        public LogColor Color { get; }
        public string RawMessage { get; }
        public string FormattedMessage { get; }
        public string StackTrace { get; }
        public LogEventSource Source { get; }
        internal int EstimatedBytes { get; }

        public bool IsHighPriority =>
            UnityLogType == LogType.Error
            || UnityLogType == LogType.Exception
            || UnityLogType == LogType.Assert
            || Level >= LogLevel.Error;

        internal LogEventRecord(
            long sequenceId,
            DateTime timestampUtc,
            int threadId,
            LogLevel level,
            LogType unityLogType,
            string module,
            string developer,
            LogColor color,
            string rawMessage,
            string formattedMessage,
            string stackTrace,
            LogEventSource source)
        {
            SequenceId = sequenceId;
            TimestampUtc = timestampUtc.Kind == DateTimeKind.Utc ? timestampUtc : timestampUtc.ToUniversalTime();
            LocalTime = TimestampUtc.ToLocalTime();
            ThreadId = threadId;
            Level = level;
            UnityLogType = unityLogType;
            Module = module ?? string.Empty;
            Developer = developer ?? string.Empty;
            Color = color;
            RawMessage = rawMessage ?? string.Empty;
            FormattedMessage = formattedMessage ?? string.Empty;
            StackTrace = stackTrace ?? string.Empty;
            Source = source;
            EstimatedBytes = EstimateRecordBytes(Module, Developer, RawMessage, FormattedMessage, StackTrace);
        }

        private static int EstimateRecordBytes(
            string module,
            string developer,
            string rawMessage,
            string formattedMessage,
            string stackTrace)
        {
            const int baseOverhead = 128;
            int charCount = module.Length + developer.Length + rawMessage.Length + formattedMessage.Length + stackTrace.Length;
            return baseOverhead + charCount * 2;
        }
    }
}
