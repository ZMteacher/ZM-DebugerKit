using System.Diagnostics;
using ZM.DebugerKit;

/// <summary>
/// F05 性能监控中心公开入口。
/// </summary>
public partial class Debuger
{
    [Conditional("OPEN_LOG")]
    public static void ShowPerformance(bool detailed = false)
    {
        PerformanceOverlay.Show(detailed);
    }

    [Conditional("OPEN_LOG")]
    public static void HidePerformance()
    {
        PerformanceOverlay.Hide();
    }

    /// <summary>
    /// 当前独立性能监控浮层是否处于可见状态。
    /// </summary>
    public static bool IsPerformanceOverlayVisible
    {
        get
        {
#if OPEN_LOG
            return PerformanceOverlay.IsOverlayVisible;
#else
            return false;
#endif
        }
    }

    /// <summary>
    /// 当前是否正在执行“无头静默压测录帧”（期间自动隐藏全部 HUD，实现 0 调试 UI DrawCall 干扰）。
    /// </summary>
    public static bool IsHeadlessBenchmarkRunning
    {
        get
        {
#if OPEN_LOG
            return PerformanceMonitorService.IsHeadlessBenchmarkRunning;
#else
            return false;
#endif
        }
    }

    /// <summary>
    /// 启动无头静默压测录帧：自动隐藏全部调试 HUD（0 UI DrawCall 干扰），后台持续采样 FPS / 1% Low / P95 / 内存增长 / 纯游戏 Batches。
    /// targetDurationSeconds > 0 时到时自动结束并弹出报告；<= 0 时可通过手机摇一摇、三指长按、F12 或调用 StopHeadlessBenchmark() 结束。
    /// </summary>
    [Conditional("OPEN_LOG")]
    public static void StartHeadlessBenchmark(float targetDurationSeconds = 30f, string label = null)
    {
        PerformanceMonitorService.StartHeadlessBenchmark(targetDurationSeconds, label);
    }

    /// <summary>
    /// 主动结束无头压测录帧并生成体检报告。
    /// </summary>
    public static HeadlessBenchmarkReport StopHeadlessBenchmark()
    {
#if OPEN_LOG
        return PerformanceMonitorService.StopHeadlessBenchmark();
#else
        return null;
#endif
    }

    /// <summary>
    /// 获取最近一次无头压测生成的性能体检报告（未录制过时返回 null）。
    /// </summary>
    public static HeadlessBenchmarkReport GetLatestBenchmarkReport()
    {
#if OPEN_LOG
        return PerformanceMonitorService.LatestBenchmarkReport;
#else
        return null;
#endif
    }

    /// <summary>
    /// 只读获取最近一次主线程发布的性能快照；关宏或尚未采样时返回 null。
    /// </summary>
    public static PerformanceSnapshot GetLatestPerformanceSnapshot()
    {
#if OPEN_LOG
        return PerformanceMonitorService.LatestSnapshot;
#else
        return null;
#endif
    }
}
