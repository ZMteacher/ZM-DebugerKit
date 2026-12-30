using System.Collections.Generic;
using System.Diagnostics;
using ZM.DebugerKit;

/// <summary>
/// F02 日志等级与业务模块接口。
/// </summary>
public partial class Debuger
{
    [Conditional("OPEN_LOG")]
    public static void SetLogLevel(LogLevel level)
    {
        LogFilterRegistry.GlobalLevel = level;
        if (cfg != null)
        {
            cfg.minLogLevel = LogFilterRegistry.GlobalLevel;
        }
    }

    public static LogLevel GetLogLevel()
    {
#if OPEN_LOG
        return LogFilterRegistry.GlobalLevel;
#else
        return LogLevel.Off;
#endif
    }

    [Conditional("OPEN_LOG")]
    public static void SetModuleEnabled(string module, bool enabled)
    {
        LogFilterRegistry.SetModuleEnabled(module, enabled);
    }

    [Conditional("OPEN_LOG")]
    public static void SetModuleLogLevel(string module, LogLevel? minLevel)
    {
        LogFilterRegistry.SetModuleMinLevel(module, minLevel);
    }

    /// <summary>
    /// 获取可复用轻量模块日志句柄。
    /// 不标记 Conditional（返回值 API）；关闭 OPEN_LOG 时返回安全空句柄且不注册模块。
    /// </summary>
    public static ModuleLogger GetLogger(string module)
    {
#if OPEN_LOG
        string normalized = LogFilterRegistry.NormalizeModuleName(module);
        if (normalized.Length > 0)
        {
            LogFilterRegistry.RegisterModuleIfSpace(normalized);
        }
        return new ModuleLogger(normalized);
#else
        return default;
#endif
    }

    public static IReadOnlyList<LogModuleState> GetRegisteredModules()
    {
#if OPEN_LOG
        return LogFilterRegistry.GetAllModules();
#else
        return System.Array.Empty<LogModuleState>();
#endif
    }

    #region 扩展严重级别日志（Trace / Debug / Fatal）

    [Conditional("OPEN_LOG")]
    public static void LogTrace(object obj) => EmitObject(LogLevel.Trace, LogColor.None, null, obj);

    [Conditional("OPEN_LOG")]
    public static void LogTrace(string message, params object[] args) => EmitCombined(LogLevel.Trace, LogColor.None, null, message, args);

    [Conditional("OPEN_LOG")]
    public static void LogDebug(object obj) => EmitObject(LogLevel.Debug, LogColor.None, null, obj);

    [Conditional("OPEN_LOG")]
    public static void LogDebug(string message, params object[] args) => EmitCombined(LogLevel.Debug, LogColor.None, null, message, args);

    /// <summary>
    /// Fatal 仅表明严重级别，不会退出或中断应用程序。
    /// </summary>
    [Conditional("OPEN_LOG")]
    public static void LogFatal(object obj) => EmitObject(LogLevel.Fatal, LogColor.None, null, obj);

    [Conditional("OPEN_LOG")]
    public static void LogFatal(string message, params object[] args) => EmitCombined(LogLevel.Fatal, LogColor.None, null, message, args);

    #endregion

    #region 业务模块快捷入口

    [Conditional("OPEN_LOG")]
    public static void LogModule(string module, object msg) => EmitObject(LogLevel.Info, LogColor.None, module, msg);

    [Conditional("OPEN_LOG")]
    public static void LogModule(string module, LogLevel level, object msg) => EmitObject(level, LogColor.None, module, msg);

    [Conditional("OPEN_LOG")]
    public static void LogModule(string module, LogColor color, object msg) => EmitObject(LogLevel.Info, color, module, msg);

    [Conditional("OPEN_LOG")]
    public static void LogModuleWarning(string module, object msg) => EmitObject(LogLevel.Warning, LogColor.None, module, msg);

    [Conditional("OPEN_LOG")]
    public static void LogModuleError(string module, object msg) => EmitObject(LogLevel.Error, LogColor.None, module, msg);

    [Conditional("OPEN_LOG")]
    public static void LogModuleFatal(string module, object msg) => EmitObject(LogLevel.Fatal, LogColor.None, module, msg);

    #endregion
}
