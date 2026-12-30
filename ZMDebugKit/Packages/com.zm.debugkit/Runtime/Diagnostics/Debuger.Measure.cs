using System;
using System.Collections.Generic;
using ZM.DebugerKit;

/// <summary>
/// F04 代码耗时统计公开入口。
/// 返回值 API 不使用 [Conditional("OPEN_LOG")]；关宏时返回空值结构体（0 分配、0 采样）。
/// </summary>
public partial class Debuger
{
    /// <summary>
    /// 使用高精度单调计时器统计作用域耗时。
    /// thresholdMs &lt; 0 时记录统计并输出 Info；thresholdMs &gt;= 0 时全部计入统计，仅超出阈值时输出 Warning。
    /// </summary>
    public static LogMeasureScope Measure(string name, float thresholdMs = -1f)
    {
#if OPEN_LOG
        if (!IsLogEnabled() || string.IsNullOrWhiteSpace(name))
        {
            return default;
        }

        double effectiveThreshold = (float.IsNaN(thresholdMs) || float.IsInfinity(thresholdMs))
            ? -1.0
            : thresholdMs;

        return new LogMeasureScope(
            name,
            effectiveThreshold,
            CodeTimingTracker.GetTimestamp(),
            LogEventHub.CurrentSessionId);
#else
        return default;
#endif
    }

    public static TimingStatSnapshot GetTimingStats(string name)
    {
#if OPEN_LOG
        return CodeTimingTracker.GetStats(name);
#else
        return null;
#endif
    }

    public static IReadOnlyList<TimingStatSnapshot> GetAllTimingStats()
    {
#if OPEN_LOG
        return CodeTimingTracker.GetAllStats();
#else
        return Array.Empty<TimingStatSnapshot>();
#endif
    }

    public static void ClearTimingStats()
    {
#if OPEN_LOG
        CodeTimingTracker.Clear();
#endif
    }
}
