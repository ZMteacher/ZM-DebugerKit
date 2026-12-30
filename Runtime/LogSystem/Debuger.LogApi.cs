using System;
using System.Diagnostics;
using System.Text;
using System.Threading;
using ZM.DebugerKit;

/// <summary>
/// 面向业务层的日志输出接口与统一过滤/分发入口。
/// </summary>
public partial class Debuger
{
    [ThreadStatic]
    private static StringBuilder tLogBuilder;

    [ThreadStatic]
    private static StringBuilder tCombineBuilder;

    /// <summary>
    /// 注册一个绑定开发者 TAG 和对应颜色的日志通道。
    /// 后续开发者在使用这个颜色打印日志时，会输出注册的 Tag 标签。
    /// 在多人协作时，便于区分日志责任人。
    /// </summary>
    public static void RegisterDeveloper(string developerTag, LogColor color)
    {
#if OPEN_LOG
        DeveloperLogRegistry.Register(developerTag, color);
#endif
    }

    #region 普通日志

    [Conditional("OPEN_LOG")]
    public static void Log(object obj) => EmitObject(LogLevel.Info, LogColor.None, null, obj);

    [Conditional("OPEN_LOG")]
    public static void Log(string obj, params object[] args) => EmitCombined(LogLevel.Info, LogColor.None, null, obj, args);

    [Conditional("OPEN_LOG")]
    public static void LogWarning(object obj) => EmitObject(LogLevel.Warning, LogColor.None, null, obj);

    [Conditional("OPEN_LOG")]
    public static void LogWarning(string obj, params object[] args) => EmitCombined(LogLevel.Warning, LogColor.None, null, obj, args);

    [Conditional("OPEN_LOG")]
    public static void LogError(object obj) => EmitObject(LogLevel.Error, LogColor.None, null, obj);

    [Conditional("OPEN_LOG")]
    public static void LogError(string obj, params object[] args) => EmitCombined(LogLevel.Error, LogColor.None, null, obj, args);

    #endregion

    #region 颜色日志

    [Conditional("OPEN_LOG")]
    private static void ColorLog(LogColor color, object obj) => EmitObject(LogLevel.Info, color, null, obj);

    [Conditional("OPEN_LOG")]
    public static void LogGreen(object msg) => ColorLog(LogColor.Green, msg);

    [Conditional("OPEN_LOG")]
    public static void LogYellow(object msg) => ColorLog(LogColor.Yellow, msg);

    [Conditional("OPEN_LOG")]
    public static void LogOrange(object msg) => ColorLog(LogColor.Orange, msg);

    [Conditional("OPEN_LOG")]
    public static void LogRed(object msg) => ColorLog(LogColor.Red, msg);

    [Conditional("OPEN_LOG")]
    public static void LogBlue(object msg) => ColorLog(LogColor.Blue, msg);

    [Conditional("OPEN_LOG")]
    public static void LogMagenta(object msg) => ColorLog(LogColor.Magenta, msg);

    [Conditional("OPEN_LOG")]
    public static void LogCyan(object msg) => ColorLog(LogColor.Cyan, msg);

    #endregion

    #region 统一过滤、格式化与事件分发

    private static bool IsLogEnabled()
    {
        LogConfig current = cfg;
        return current != null && current.openLog;
    }

    internal static bool IsQuickDisabled(LogLevel level)
    {
        LogConfig current = cfg;
        return current == null
            || !current.openLog
            || level == LogLevel.Off
            || LogFilterRegistry.GlobalLevel == LogLevel.Off;
    }

    internal static void EmitObject(LogLevel level, LogColor color, string module, object obj)
    {
        if (IsQuickDisabled(level))
        {
            return;
        }

        string normalizedModule = LogFilterRegistry.NormalizeModuleName(module);
        if (!LogFilterRegistry.ShouldEmit(level, normalizedModule))
        {
            return;
        }

        EmitObjectAfterFilter(level, color, normalizedModule, obj);
    }

    internal static void EmitObjectPreNormalized(LogLevel level, LogColor color, string normalizedModule, object obj)
    {
        if (IsQuickDisabled(level) || !LogFilterRegistry.ShouldEmit(level, normalizedModule))
        {
            return;
        }

        EmitObjectAfterFilter(level, color, normalizedModule ?? string.Empty, obj);
    }

    internal static void EmitCombined(LogLevel level, LogColor color, string module, string message, object[] args)
    {
        if (IsQuickDisabled(level))
        {
            return;
        }

        string normalizedModule = LogFilterRegistry.NormalizeModuleName(module);
        if (!LogFilterRegistry.ShouldEmit(level, normalizedModule))
        {
            return;
        }

        string raw = CombineMessage(message, args);
        EmitRawAfterFilter(level, color, normalizedModule, raw);
    }

    internal static void EmitCombinedPreNormalized(LogLevel level, LogColor color, string normalizedModule, string message, object[] args)
    {
        if (IsQuickDisabled(level) || !LogFilterRegistry.ShouldEmit(level, normalizedModule))
        {
            return;
        }

        string raw = CombineMessage(message, args);
        EmitRawAfterFilter(level, color, normalizedModule ?? string.Empty, raw);
    }

    internal static void EmitRawWithFilter(LogLevel level, LogColor color, string module, string rawMessage)
    {
        if (IsQuickDisabled(level))
        {
            return;
        }

        string normalizedModule = LogFilterRegistry.NormalizeModuleName(module);
        if (!LogFilterRegistry.ShouldEmit(level, normalizedModule))
        {
            return;
        }

        EmitRawAfterFilter(level, color, normalizedModule, rawMessage);
    }

    internal static void EmitObjectAfterFilter(LogLevel level, LogColor color, string normalizedModule, object obj, bool bypassDuplicateSummary = false)
    {
        string raw = obj == null ? "null" : (obj is string s ? s : obj.ToString());
        EmitRawAfterFilter(level, color, normalizedModule, raw, bypassDuplicateSummary);
    }

    internal static void EmitRawAfterFilter(LogLevel level, LogColor color, string normalizedModule, string rawMessage, bool bypassDuplicateSummary = false)
    {
        if (!string.IsNullOrEmpty(normalizedModule))
        {
            LogFilterRegistry.RegisterNormalizedModuleIfSpace(normalizedModule);
        }

        LogConfig current = cfg;
        if (!bypassDuplicateSummary && current != null && current.enableDuplicateErrorSummary && level >= LogLevel.Error)
        {
            bool allow = LogRateLimiter.EvaluateDuplicateErrorSummary(
                level,
                normalizedModule,
                rawMessage,
                current.duplicateSummaryWindowSeconds,
                out string expiredSummary);

            if (!string.IsNullOrEmpty(expiredSummary))
            {
                EmitSummaryBypassingDuplicateFilter(expiredSummary);
            }

            if (!allow)
            {
                return;
            }
        }

        string developerName = color != LogColor.None ? DeveloperLogRegistry.GetDeveloper(color) : null;
        string consolePayload = BuildConsoleLogPayload(rawMessage, color, normalizedModule, level, developerName);
        UnityEngine.LogType unityType = MapLevelToUnityLogType(level);

        LogEventHub.DispatchFrameworkConsoleLog(
            level,
            unityType,
            normalizedModule,
            developerName,
            color,
            rawMessage,
            consolePayload,
            LogEventSource.Debuger);
    }

    internal static void EmitSummaryBypassingDuplicateFilter(string summaryMessage)
    {
        if (string.IsNullOrEmpty(summaryMessage))
        {
            return;
        }

        LogEventHub.DispatchFrameworkConsoleLog(
            LogLevel.Warning,
            UnityEngine.LogType.Warning,
            string.Empty,
            string.Empty,
            LogColor.None,
            summaryMessage,
            summaryMessage,
            LogEventSource.InternalDiagnostic);
    }

    internal static void EmitToUnityConsoleInternal(UnityEngine.LogType unityType, string payload)
    {
        switch (unityType)
        {
            case UnityEngine.LogType.Warning:
                UnityEngine.Debug.LogWarning(payload);
                break;
            case UnityEngine.LogType.Error:
                UnityEngine.Debug.LogError(payload);
                break;
            default:
                UnityEngine.Debug.Log(payload);
                break;
        }
    }

    private static UnityEngine.LogType MapLevelToUnityLogType(LogLevel level)
    {
        switch (level)
        {
            case LogLevel.Warning:
                return UnityEngine.LogType.Warning;
            case LogLevel.Error:
            case LogLevel.Fatal:
                return UnityEngine.LogType.Error;
            default:
                return UnityEngine.LogType.Log;
        }
    }

    internal static string GenerateLog(string log, LogColor color = LogColor.None)
    {
        return GenerateLog(log, color, null, LogLevel.Info);
    }

    internal static string GenerateLog(string log, LogColor color, string normalizedModule, LogLevel level)
    {
        string developerName = color != LogColor.None ? DeveloperLogRegistry.GetDeveloper(color) : null;
        StringBuilder builder = AcquireLogBuilder();
        try
        {
            AppendFormattedLogCore(builder, log, color, normalizedModule, level, developerName);
            return builder.ToString();
        }
        finally
        {
            ReleaseLogBuilder(builder);
        }
    }

    private static string BuildConsoleLogPayload(string log, LogColor color, string normalizedModule, LogLevel level, string developerName)
    {
        string colorPrefix = color != LogColor.None ? GetUnityColorPrefix(color) : null;
        StringBuilder builder = AcquireLogBuilder();
        try
        {
            if (colorPrefix != null)
            {
                builder.Append(colorPrefix);
            }

            AppendFormattedLogCore(builder, log, color, normalizedModule, level, developerName);

            if (colorPrefix != null)
            {
                builder.Append("</color>");
            }

            return builder.ToString();
        }
        finally
        {
            ReleaseLogBuilder(builder);
        }
    }

    private static void AppendFormattedLogCore(StringBuilder builder, string log, LogColor color, string normalizedModule, LogLevel level, string developerName)
    {
        LogConfig current = cfg ?? new LogConfig();
        if (!string.IsNullOrEmpty(current.logHeadFix))
        {
            builder.Append(current.logHeadFix);
        }

        string levelTag = GetOptionalLevelTag(level);
        if (levelTag != null)
        {
            builder.Append(" [");
            builder.Append(levelTag);
            builder.Append(']');
        }

        if (!string.IsNullOrEmpty(normalizedModule))
        {
            builder.Append(" [");
            builder.Append(normalizedModule);
            builder.Append(']');
        }

        if (!string.IsNullOrEmpty(developerName))
        {
            builder.Append(" [");
            builder.Append(developerName);
            builder.Append(']');
        }

        if (current.openTime)
        {
            DateTime now = DateTime.Now;
            builder.Append(' ');
            AppendTwoDigits(builder, now.Hour);
            builder.Append(':');
            AppendTwoDigits(builder, now.Minute);
            builder.Append(':');
            AppendTwoDigits(builder, now.Second);
            builder.Append('-');
            AppendThreeDigits(builder, now.Millisecond);
        }

        if (current.showThreadID)
        {
            builder.Append(" ThreadID ");
            builder.Append(Thread.CurrentThread.ManagedThreadId);
            builder.Append(':');
        }

        if (current.showColorName)
        {
            builder.Append(' ');
            builder.Append(!string.IsNullOrEmpty(developerName) ? developerName : GetColorName(color));
        }

        builder.Append(' ');
        builder.Append(log);
    }

    private static string GetOptionalLevelTag(LogLevel level)
    {
        switch (level)
        {
            case LogLevel.Trace: return "Trace";
            case LogLevel.Debug: return "Debug";
            case LogLevel.Fatal: return "Fatal";
            default: return null;
        }
    }

    private static void AppendTwoDigits(StringBuilder sb, int val)
    {
        sb.Append((char)('0' + (val / 10) % 10));
        sb.Append((char)('0' + (val % 10)));
    }

    private static void AppendThreeDigits(StringBuilder sb, int val)
    {
        sb.Append((char)('0' + (val / 100) % 10));
        sb.Append((char)('0' + (val / 10) % 10));
        sb.Append((char)('0' + (val % 10)));
    }

    private static string GetUnityColorPrefix(LogColor color)
    {
        switch (color)
        {
            case LogColor.Blue: return "<color=#0000FF>";
            case LogColor.Cyan: return "<color=#00FFFF>";
            case LogColor.Darkblue: return "<color=#00008B>";
            case LogColor.Green: return "<color=#00FF00>";
            case LogColor.Grey: return "<color=#808080>";
            case LogColor.Orange: return "<color=#FFA500>";
            case LogColor.Red: return "<color=#FF0000>";
            case LogColor.Yellow: return "<color=#FFFF00>";
            case LogColor.Magenta: return "<color=#FF00FF>";
            case LogColor.Purple: return "<color=#800080>";
            default: return null;
        }
    }

    internal static string GetUnityColor(string msg, LogColor color)
    {
        switch (color)
        {
            case LogColor.Blue: return "<color=#0000FF>" + msg + "</color>";
            case LogColor.Cyan: return "<color=#00FFFF>" + msg + "</color>";
            case LogColor.Darkblue: return "<color=#00008B>" + msg + "</color>";
            case LogColor.Green: return "<color=#00FF00>" + msg + "</color>";
            case LogColor.Grey: return "<color=#808080>" + msg + "</color>";
            case LogColor.Orange: return "<color=#FFA500>" + msg + "</color>";
            case LogColor.Red: return "<color=#FF0000>" + msg + "</color>";
            case LogColor.Yellow: return "<color=#FFFF00>" + msg + "</color>";
            case LogColor.Magenta: return "<color=#FF00FF>" + msg + "</color>";
            case LogColor.Purple: return "<color=#800080>" + msg + "</color>";
            default: return msg;
        }
    }

    private static string GetColorName(LogColor color)
    {
        switch (color)
        {
            case LogColor.None: return "None";
            case LogColor.Blue: return "Blue";
            case LogColor.Cyan: return "Cyan";
            case LogColor.Darkblue: return "Darkblue";
            case LogColor.Green: return "Green";
            case LogColor.Grey: return "Grey";
            case LogColor.Orange: return "Orange";
            case LogColor.Purple: return "Purple";
            case LogColor.Magenta: return "Magenta";
            case LogColor.Red: return "Red";
            case LogColor.Yellow: return "Yellow";
            default: return color.ToString();
        }
    }

    internal static string CombineMessage(string message, object[] args)
    {
        if (args == null || args.Length == 0)
        {
            return message ?? "null";
        }

        StringBuilder content = tCombineBuilder;
        if (content != null)
        {
            tCombineBuilder = null;
            content.Clear();
        }
        else
        {
            content = new StringBuilder(128);
        }

        try
        {
            content.Append(message ?? "null");
            for (int i = 0; i < args.Length; i++)
            {
                content.Append(args[i]);
            }

            return content.ToString();
        }
        finally
        {
            if (content.Capacity <= 4096 && tCombineBuilder == null)
            {
                content.Clear();
                tCombineBuilder = content;
            }
        }
    }

    private static StringBuilder AcquireLogBuilder()
    {
        StringBuilder builder = tLogBuilder;
        if (builder != null)
        {
            tLogBuilder = null;
            builder.Clear();
            return builder;
        }

        return new StringBuilder(128);
    }

    private static void ReleaseLogBuilder(StringBuilder builder)
    {
        if (builder != null && builder.Capacity <= 4096 && tLogBuilder == null)
        {
            builder.Clear();
            tLogBuilder = builder;
        }
    }

    #endregion
}
