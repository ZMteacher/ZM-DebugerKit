using System;
using System.Collections.Concurrent;
using System.Text;

namespace ZM.DebugerKit
{
    /// <summary>
    /// 开发者日志通道注册表。每种颜色通道最多绑定一个开发者 TAG。
    /// </summary>
    internal static class DeveloperLogRegistry
    {
        private const int MaxTagLength = 32;
        private static readonly object SyncRoot = new object();
        private static readonly ConcurrentDictionary<LogColor, string> Developers = new ConcurrentDictionary<LogColor, string>();

        internal static void Register(string tag, LogColor color)
        {
            string normalizedTag = NormalizeTag(tag);
            if (color == LogColor.None || !Enum.IsDefined(typeof(LogColor), color))
            {
                throw new ArgumentException("开发者日志通道必须选择一种有效颜色。", nameof(color));
            }

            lock (SyncRoot)
            {
                if (Developers.TryGetValue(color, out string existingTag) && !string.IsNullOrEmpty(existingTag))
                {
                    if (!string.Equals(existingTag, normalizedTag, StringComparison.Ordinal))
                    {
                        throw new InvalidOperationException(
                            $"颜色通道 {color} 已被开发者 TAG [{existingTag}] 占用，不能再绑定给 [{normalizedTag}]。");
                    }

                    return;
                }

                Developers[color] = normalizedTag;
            }
        }

        public static string GetDeveloper(LogColor color)
        {
            if (color == LogColor.None)
            {
                return null;
            }

            return Developers.TryGetValue(color, out string developerName) ? developerName : null;
        }

        internal static string NormalizeTag(string tag)
        {
            if (string.IsNullOrWhiteSpace(tag))
            {
                throw new ArgumentException("开发者 TAG 不能为空。", nameof(tag));
            }

            string normalized = tag.Trim();
            while (normalized.Length >= 2 && normalized[0] == '[' && normalized[normalized.Length - 1] == ']')
            {
                normalized = normalized.Substring(1, normalized.Length - 2).Trim();
            }

            StringBuilder builder = new StringBuilder(normalized.Length);
            foreach (char character in normalized)
            {
                if (!char.IsControl(character)
                    && character != '<'
                    && character != '>'
                    && character != '['
                    && character != ']')
                {
                    builder.Append(character);
                }
            }

            normalized = builder.ToString().Trim();
            if (normalized.Length == 0)
            {
                throw new ArgumentException("开发者 TAG 不能只包含括号、控制字符或富文本符号。", nameof(tag));
            }

            if (normalized.Length > MaxTagLength)
            {
                throw new ArgumentException($"开发者 TAG 不能超过 {MaxTagLength} 个字符。", nameof(tag));
            }

            return normalized;
        }

        public static void ClearDeveloper()
        {
            lock (SyncRoot)
            {
                Developers.Clear();
            }
        }
    }
}
