using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text;

namespace ZM.DebugerKit
{
    /// <summary>
    /// 单个业务模块的只读配置快照。
    /// </summary>
    public sealed class LogModuleState
    {
        public string Name { get; }
        public bool Enabled { get; }
        public LogLevel? MinLevel { get; }

        public LogModuleState(string name, bool enabled, LogLevel? minLevel)
        {
            Name = name;
            Enabled = enabled;
            MinLevel = minLevel;
        }
    }

    /// <summary>
    /// F02 全局日志等级与业务模块过滤注册表（线程安全、容量有界）。
    /// </summary>
    internal static class LogFilterRegistry
    {
        internal const int MaxModuleNameLength = 48;
        internal const int MaxRegisteredModules = 256;

        private sealed class ModuleEntry
        {
            public readonly string Name;
            public volatile bool Enabled = true;
            private int mMinLevelEncoded = -1; // -1 表示未覆盖，跟随全局

            public ModuleEntry(string name)
            {
                Name = name;
            }

            public LogLevel? MinLevel
            {
                get
                {
                    int encoded = System.Threading.Volatile.Read(ref mMinLevelEncoded);
                    return encoded < 0 ? (LogLevel?)null : (LogLevel)encoded;
                }
                set
                {
                    int encoded = value.HasValue ? (int)value.Value : -1;
                    System.Threading.Volatile.Write(ref mMinLevelEncoded, encoded);
                }
            }
        }

        private static readonly object SyncRoot = new object();
        private static readonly ConcurrentDictionary<string, ModuleEntry> Modules =
            new ConcurrentDictionary<string, ModuleEntry>(StringComparer.Ordinal);

        private static int sGlobalLevel = (int)LogLevel.Trace;

        internal static LogLevel GlobalLevel
        {
            get => (LogLevel)System.Threading.Volatile.Read(ref sGlobalLevel);
            set
            {
                LogLevel safe = NormalizeLevel(value);
                System.Threading.Volatile.Write(ref sGlobalLevel, (int)safe);
            }
        }

        internal static void ResetSession()
        {
            lock (SyncRoot)
            {
                Modules.Clear();
                GlobalLevel = LogLevel.Trace;
            }
        }

        internal static void ApplyFromConfig(LogConfig config)
        {
            if (config == null)
            {
                return;
            }

            GlobalLevel = config.minLogLevel;
        }

        internal static string NormalizeModuleName(string module)
        {
            if (string.IsNullOrEmpty(module))
            {
                return string.Empty;
            }

            // 零分配快路径：绝大多数业务模块名（如 "Network"、"Battle"）已是合法短字符串，直接原样返回
            int len = module.Length;
            if (len <= MaxModuleNameLength && !char.IsWhiteSpace(module[0]) && !char.IsWhiteSpace(module[len - 1]))
            {
                bool allClean = true;
                for (int i = 0; i < len; i++)
                {
                    char ch = module[i];
                    if (char.IsControl(ch) || ch == '<' || ch == '>' || ch == '[' || ch == ']')
                    {
                        allClean = false;
                        break;
                    }
                }

                if (allClean)
                {
                    return module;
                }
            }

            if (string.IsNullOrWhiteSpace(module))
            {
                return string.Empty;
            }

            string trimmed = module.Trim();
            StringBuilder sb = new StringBuilder(Math.Min(trimmed.Length, MaxModuleNameLength));
            for (int i = 0; i < trimmed.Length && sb.Length < MaxModuleNameLength; i++)
            {
                char ch = trimmed[i];
                if (!char.IsControl(ch) && ch != '<' && ch != '>' && ch != '[' && ch != ']')
                {
                    sb.Append(ch);
                }
            }

            return sb.ToString().Trim();
        }

        internal static void RegisterModuleIfSpace(string module)
        {
            RegisterNormalizedModuleIfSpace(NormalizeModuleName(module));
        }

        internal static void RegisterNormalizedModuleIfSpace(string normalized)
        {
            if (string.IsNullOrEmpty(normalized) || Modules.ContainsKey(normalized))
            {
                return;
            }

            lock (SyncRoot)
            {
                if (!Modules.ContainsKey(normalized) && Modules.Count < MaxRegisteredModules)
                {
                    Modules[normalized] = new ModuleEntry(normalized);
                }
            }
        }

        internal static void SetModuleEnabled(string module, bool enabled)
        {
            string normalized = NormalizeModuleName(module);
            if (normalized.Length == 0)
            {
                return;
            }

            ModuleEntry entry = GetOrCreateEntry(normalized);
            if (entry != null)
            {
                entry.Enabled = enabled;
            }
        }

        internal static void SetModuleMinLevel(string module, LogLevel? minLevel)
        {
            string normalized = NormalizeModuleName(module);
            if (normalized.Length == 0)
            {
                return;
            }

            ModuleEntry entry = GetOrCreateEntry(normalized);
            if (entry != null)
            {
                entry.MinLevel = minLevel.HasValue ? NormalizeLevel(minLevel.Value) : (LogLevel?)null;
            }
        }

        internal static bool IsModuleEnabled(string module)
        {
            string normalized = NormalizeModuleName(module);
            if (normalized.Length == 0)
            {
                return true;
            }

            return !Modules.TryGetValue(normalized, out ModuleEntry entry) || entry.Enabled;
        }

        internal static LogLevel? GetModuleMinLevel(string module)
        {
            string normalized = NormalizeModuleName(module);
            if (normalized.Length == 0)
            {
                return null;
            }

            return Modules.TryGetValue(normalized, out ModuleEntry entry) ? entry.MinLevel : null;
        }

        /// <summary>
        /// 统一判定：全局阈值与模块阈值取更严格者，Off 优先。
        /// 调用方必须在调用 obj.ToString() 和格式化之前调用本方法。
        /// </summary>
        internal static bool ShouldEmit(LogLevel level, string normalizedModule)
        {
            LogConfig current = Debuger.cfg;
            if (current == null || !current.openLog)
            {
                return false;
            }

            LogLevel global = GlobalLevel;
            if (global == LogLevel.Off || level == LogLevel.Off)
            {
                return false;
            }

            LogLevel effective = global;

            if (!string.IsNullOrEmpty(normalizedModule) && Modules.TryGetValue(normalizedModule, out ModuleEntry entry))
            {
                if (!entry.Enabled)
                {
                    return false;
                }

                LogLevel? moduleMin = entry.MinLevel;
                if (moduleMin.HasValue)
                {
                    if (moduleMin.Value == LogLevel.Off)
                    {
                        return false;
                    }

                    if (moduleMin.Value > effective)
                    {
                        effective = moduleMin.Value;
                    }
                }
            }

            return level >= effective;
        }

        internal static List<LogModuleState> GetAllModules()
        {
            List<LogModuleState> list = new List<LogModuleState>(Modules.Count);
            foreach (KeyValuePair<string, ModuleEntry> pair in Modules)
            {
                list.Add(new LogModuleState(pair.Value.Name, pair.Value.Enabled, pair.Value.MinLevel));
            }

            list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            return list;
        }

        internal static int ModuleCount => Modules.Count;

        private static ModuleEntry GetOrCreateEntry(string normalized)
        {
            if (Modules.TryGetValue(normalized, out ModuleEntry existing))
            {
                return existing;
            }

            lock (SyncRoot)
            {
                if (Modules.TryGetValue(normalized, out existing))
                {
                    return existing;
                }

                if (Modules.Count >= MaxRegisteredModules)
                {
                    return null;
                }

                ModuleEntry created = new ModuleEntry(normalized);
                Modules[normalized] = created;
                return created;
            }
        }

        private static LogLevel NormalizeLevel(LogLevel level)
        {
            if (level < LogLevel.Trace) return LogLevel.Trace;
            if (level > LogLevel.Off) return LogLevel.Off;
            return level;
        }
    }
}
