using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using ZM.DebugerKit;

/// <summary>
/// F03 日志限频、去重与重复错误汇总接口。
/// 所有输出入口均标记 [Conditional("OPEN_LOG")]，关闭 OPEN_LOG 后调用点及实参完全剔除。
/// </summary>
public partial class Debuger
{
    public static long RateLimitSuppressedCount
    {
        get
        {
#if OPEN_LOG
            return LogRateLimiter.TotalSuppressedCount;
#else
            return 0;
#endif
        }
    }

    [Conditional("OPEN_LOG")]
    public static void LogOnce(
        object message,
        LogLevel level = LogLevel.Info,
        string module = null,
        [CallerFilePath] string callerFilePath = "",
        [CallerLineNumber] int callerLineNumber = 0)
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

        if (!LogRateLimiter.TryAcquireOnce(level, normalizedModule, callerFilePath, callerLineNumber, null))
        {
            return;
        }

        EmitObjectAfterFilter(level, LogColor.None, normalizedModule, message, bypassDuplicateSummary: true);
    }

    [Conditional("OPEN_LOG")]
    public static void LogOnceByKey(string key, object message, LogLevel level = LogLevel.Info, string module = null)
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

        string effectiveKey = string.IsNullOrEmpty(key) ? "__default_once__" : key;
        if (!LogRateLimiter.TryAcquireOnce(level, normalizedModule, null, 0, effectiveKey))
        {
            return;
        }

        EmitObjectAfterFilter(level, LogColor.None, normalizedModule, message, bypassDuplicateSummary: true);
    }

    [Conditional("OPEN_LOG")]
    public static void LogInterval(
        float intervalSeconds,
        object message,
        LogLevel level = LogLevel.Info,
        string module = null,
        [CallerFilePath] string callerFilePath = "",
        [CallerLineNumber] int callerLineNumber = 0)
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

        if (!LogRateLimiter.TryAcquireInterval(intervalSeconds, level, normalizedModule, callerFilePath, callerLineNumber, null, out int suppressed))
        {
            return;
        }

        EmitRateLimitedWithSuffix(level, normalizedModule, message, suppressed);
    }

    [Conditional("OPEN_LOG")]
    public static void LogIntervalByKey(string key, float intervalSeconds, object message, LogLevel level = LogLevel.Info, string module = null)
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

        string effectiveKey = string.IsNullOrEmpty(key) ? "__default_interval__" : key;
        if (!LogRateLimiter.TryAcquireInterval(intervalSeconds, level, normalizedModule, null, 0, effectiveKey, out int suppressed))
        {
            return;
        }

        EmitRateLimitedWithSuffix(level, normalizedModule, message, suppressed);
    }

    [Conditional("OPEN_LOG")]
    public static void LogLimited(
        int maxCount,
        object message,
        LogLevel level = LogLevel.Info,
        string module = null,
        [CallerFilePath] string callerFilePath = "",
        [CallerLineNumber] int callerLineNumber = 0)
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

        if (!LogRateLimiter.TryAcquireLimited(maxCount, level, normalizedModule, callerFilePath, callerLineNumber, null))
        {
            return;
        }

        EmitObjectAfterFilter(level, LogColor.None, normalizedModule, message, bypassDuplicateSummary: true);
    }

    [Conditional("OPEN_LOG")]
    public static void LogLimitedByKey(string key, int maxCount, object message, LogLevel level = LogLevel.Info, string module = null)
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

        string effectiveKey = string.IsNullOrEmpty(key) ? "__default_limited__" : key;
        if (!LogRateLimiter.TryAcquireLimited(maxCount, level, normalizedModule, null, 0, effectiveKey))
        {
            return;
        }

        EmitObjectAfterFilter(level, LogColor.None, normalizedModule, message, bypassDuplicateSummary: true);
    }

    [Conditional("OPEN_LOG")]
    public static void FlushDuplicateErrorSummaries()
    {
        List<string> pending = LogRateLimiter.FlushPendingDuplicateSummaries(onlyExpired: false);
        EmitInternalDiagnosticSummaries(pending);
    }

    private static void EmitRateLimitedWithSuffix(LogLevel level, string normalizedModule, object message, int suppressedSinceLast)
    {
        string raw = message == null ? "null" : message.ToString();
        if (suppressedSinceLast > 0)
        {
            raw = raw + $" (期间抑制 {suppressedSinceLast} 条)";
        }

        EmitRawAfterFilter(level, LogColor.None, normalizedModule, raw, bypassDuplicateSummary: true);
    }

    internal static void EmitInternalDiagnosticSummaries(List<string> summaries)
    {
        if (summaries == null || summaries.Count == 0)
        {
            return;
        }

        for (int i = 0; i < summaries.Count; i++)
        {
            string summary = summaries[i];
            if (string.IsNullOrEmpty(summary))
            {
                continue;
            }

            // 汇总通过内部诊断来源直接下发，不再次触发重复错误汇总
            EmitSummaryBypassingDuplicateFilter(summary);
        }
    }
}
