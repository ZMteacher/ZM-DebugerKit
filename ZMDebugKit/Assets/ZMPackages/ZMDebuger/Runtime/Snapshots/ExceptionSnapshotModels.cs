using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace ZM.DebugerKit
{
    /// <summary>
    /// F06 异常现场快照中的单条脱敏日志上下文。
    /// </summary>
    public sealed class SnapshotEventItem
    {
        public long SequenceId { get; set; }
        public string TimeUtc { get; set; }
        public int ThreadId { get; set; }
        public string Level { get; set; }
        public string UnityLogType { get; set; }
        public string Module { get; set; }
        public string Developer { get; set; }
        public string Source { get; set; }
        public string Message { get; set; }
        public string StackTrace { get; set; }
    }

    /// <summary>
    /// F06 异常现场快照数据模型（带版本号，不含账号、设备唯一标识、机器名与完整协议对象）。
    /// </summary>
    public sealed class ExceptionSnapshotRecord
    {
        public const int CurrentSchemaVersion = 1;

        public int SchemaVersion { get; set; } = CurrentSchemaVersion;
        public string SnapshotId { get; set; }
        public string TimestampUtc { get; set; }
        public long TriggerSequenceId { get; set; }
        public string ExceptionType { get; set; }
        public string Message { get; set; }
        public string StackTrace { get; set; }
        public int MergedCount { get; set; } = 1;

        public string AppVersion { get; set; }
        public string BuildIdentifier { get; set; }
        public string SceneName { get; set; }
        public string DeviceModel { get; set; }
        public string OperatingSystem { get; set; }

        public string PerfSampleTimeUtc { get; set; }
        public string PerfSummary { get; set; }
        public string DiskFilePath { get; set; }

        public List<SnapshotEventItem> ContextEvents { get; set; } = new List<SnapshotEventItem>();

        internal string SignatureKey { get; set; }
        internal double CreatedMonotonicSeconds { get; set; }

        /// <summary>
        /// 零反射、零外部依赖的标准 JSON 序列化（IL2CPP 高裁剪与全平台安全）。
        /// </summary>
        internal string ToIndentedJson()
        {
            int ctxCount = ContextEvents != null ? ContextEvents.Count : 0;
            StringBuilder sb = new StringBuilder(1024 + ctxCount * 256);
            sb.Append("{\n");
            AppendNumberProp(sb, "SchemaVersion", SchemaVersion, 2, true);
            AppendStringProp(sb, "SnapshotId", SnapshotId, 2, true);
            AppendStringProp(sb, "TimestampUtc", TimestampUtc, 2, true);
            AppendNumberProp(sb, "TriggerSequenceId", TriggerSequenceId, 2, true);
            AppendStringProp(sb, "ExceptionType", ExceptionType, 2, true);
            AppendStringProp(sb, "Message", Message, 2, true);
            AppendStringProp(sb, "StackTrace", StackTrace, 2, true);
            AppendNumberProp(sb, "MergedCount", MergedCount, 2, true);
            AppendStringProp(sb, "AppVersion", AppVersion, 2, true);
            AppendStringProp(sb, "BuildIdentifier", BuildIdentifier, 2, true);
            AppendStringProp(sb, "SceneName", SceneName, 2, true);
            AppendStringProp(sb, "DeviceModel", DeviceModel, 2, true);
            AppendStringProp(sb, "OperatingSystem", OperatingSystem, 2, true);
            AppendStringProp(sb, "PerfSampleTimeUtc", PerfSampleTimeUtc, 2, true);
            AppendStringProp(sb, "PerfSummary", PerfSummary, 2, true);

            sb.Append("  \"ContextEvents\": [");
            if (ContextEvents != null && ContextEvents.Count > 0)
            {
                sb.Append('\n');
                for (int i = 0; i < ContextEvents.Count; i++)
                {
                    SnapshotEventItem item = ContextEvents[i];
                    sb.Append("    {\n");
                    AppendNumberProp(sb, "SequenceId", item.SequenceId, 6, true);
                    AppendStringProp(sb, "TimeUtc", item.TimeUtc, 6, true);
                    AppendNumberProp(sb, "ThreadId", item.ThreadId, 6, true);
                    AppendStringProp(sb, "Level", item.Level, 6, true);
                    AppendStringProp(sb, "UnityLogType", item.UnityLogType, 6, true);
                    AppendStringProp(sb, "Module", item.Module, 6, true);
                    AppendStringProp(sb, "Developer", item.Developer, 6, true);
                    AppendStringProp(sb, "Source", item.Source, 6, true);
                    AppendStringProp(sb, "Message", item.Message, 6, true);
                    AppendStringProp(sb, "StackTrace", item.StackTrace, 6, false);
                    sb.Append(i < ContextEvents.Count - 1 ? "    },\n" : "    }\n");
                }
                sb.Append("  ]\n");
            }
            else
            {
                sb.Append("]\n");
            }

            sb.Append("}\n");
            return sb.ToString();
        }

        private static void AppendNumberProp(StringBuilder sb, string key, long value, int indent, bool comma)
        {
            sb.Append(' ', indent).Append('"').Append(key).Append("\": ")
              .Append(value.ToString(System.Globalization.CultureInfo.InvariantCulture));
            sb.Append(comma ? ",\n" : "\n");
        }

        private static void AppendStringProp(StringBuilder sb, string key, string value, int indent, bool comma)
        {
            sb.Append(' ', indent).Append('"').Append(key).Append("\": ");
            AppendEscapedJsonString(sb, value ?? string.Empty);
            sb.Append(comma ? ",\n" : "\n");
        }

        private static void AppendEscapedJsonString(StringBuilder sb, string s)
        {
            sb.Append('"');
            for (int i = 0; i < s.Length; i++)
            {
                char ch = s[i];
                switch (ch)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (ch < 0x20)
                        {
                            sb.Append("\\u").Append(((int)ch).ToString("x4"));
                        }
                        else
                        {
                            sb.Append(ch);
                        }
                        break;
                }
            }
            sb.Append('"');
        }
    }
}
