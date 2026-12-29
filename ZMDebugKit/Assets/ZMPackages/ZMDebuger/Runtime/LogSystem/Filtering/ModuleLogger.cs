using System.Diagnostics;

namespace ZM.DebugerKit
{
    /// <summary>
    /// F02 轻量不可变业务模块日志句柄。
    /// 可安全缓存在 static readonly 字段中（在 InitLog 之前或关闭 Domain Reload 跨会话均有效）。
    /// 关宏时由 Debuger.GetLogger 返回空句柄，所有 void 输出方法由 [Conditional("OPEN_LOG")] 剔除。
    /// </summary>
    public readonly struct ModuleLogger
    {
        public string ModuleName { get; }
        public bool IsValid => !string.IsNullOrEmpty(ModuleName);

        internal ModuleLogger(string moduleName)
        {
            ModuleName = moduleName ?? string.Empty;
        }

        [Conditional("OPEN_LOG")]
        public void Trace(object msg) => Debuger.EmitObjectPreNormalized(LogLevel.Trace, LogColor.None, ModuleName, msg);

        [Conditional("OPEN_LOG")]
        public void Trace(string msg, params object[] args) => Debuger.EmitCombinedPreNormalized(LogLevel.Trace, LogColor.None, ModuleName, msg, args);

        [Conditional("OPEN_LOG")]
        public void Debug(object msg) => Debuger.EmitObjectPreNormalized(LogLevel.Debug, LogColor.None, ModuleName, msg);

        [Conditional("OPEN_LOG")]
        public void Debug(string msg, params object[] args) => Debuger.EmitCombinedPreNormalized(LogLevel.Debug, LogColor.None, ModuleName, msg, args);

        [Conditional("OPEN_LOG")]
        public void Log(object msg) => Debuger.EmitObjectPreNormalized(LogLevel.Info, LogColor.None, ModuleName, msg);

        [Conditional("OPEN_LOG")]
        public void Log(string msg, params object[] args) => Debuger.EmitCombinedPreNormalized(LogLevel.Info, LogColor.None, ModuleName, msg, args);

        [Conditional("OPEN_LOG")]
        public void Info(object msg) => Debuger.EmitObjectPreNormalized(LogLevel.Info, LogColor.None, ModuleName, msg);

        [Conditional("OPEN_LOG")]
        public void Info(string msg, params object[] args) => Debuger.EmitCombinedPreNormalized(LogLevel.Info, LogColor.None, ModuleName, msg, args);

        [Conditional("OPEN_LOG")]
        public void Warning(object msg) => Debuger.EmitObjectPreNormalized(LogLevel.Warning, LogColor.None, ModuleName, msg);

        [Conditional("OPEN_LOG")]
        public void Warning(string msg, params object[] args) => Debuger.EmitCombinedPreNormalized(LogLevel.Warning, LogColor.None, ModuleName, msg, args);

        [Conditional("OPEN_LOG")]
        public void Error(object msg) => Debuger.EmitObjectPreNormalized(LogLevel.Error, LogColor.None, ModuleName, msg);

        [Conditional("OPEN_LOG")]
        public void Error(string msg, params object[] args) => Debuger.EmitCombinedPreNormalized(LogLevel.Error, LogColor.None, ModuleName, msg, args);

        [Conditional("OPEN_LOG")]
        public void Fatal(object msg) => Debuger.EmitObjectPreNormalized(LogLevel.Fatal, LogColor.None, ModuleName, msg);

        [Conditional("OPEN_LOG")]
        public void Fatal(string msg, params object[] args) => Debuger.EmitCombinedPreNormalized(LogLevel.Fatal, LogColor.None, ModuleName, msg, args);

        [Conditional("OPEN_LOG")]
        public void ColorLog(LogColor color, object msg) => Debuger.EmitObjectPreNormalized(LogLevel.Info, color, ModuleName, msg);
    }
}
