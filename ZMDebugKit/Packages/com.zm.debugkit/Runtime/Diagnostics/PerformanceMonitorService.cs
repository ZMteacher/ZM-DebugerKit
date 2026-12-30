using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using UnityEngine;
using UnityEngine.SceneManagement;
#if UNITY_2020_2_OR_NEWER
using Unity.Profiling;
#endif

namespace ZM.DebugerKit
{
    /// <summary>
    /// 区分“真实数值 0”与“平台/构建类型不支持（不可用）”的可选指标值。
    /// </summary>
    public readonly struct OptionalMetric
    {
        public bool Available { get; }
        public long Value { get; }

        public OptionalMetric(bool available, long value)
        {
            Available = available;
            Value = available ? value : 0L;
        }

        public static OptionalMetric Unavailable => new OptionalMetric(false, 0L);

        public string FormatCount() => Available ? Value.ToString("N0") : RuntimeHudUIKit.L("不可用", "N/A");

        public string FormatBytes()
        {
            if (!Available) return RuntimeHudUIKit.L("不可用", "N/A");
            if (Value < 1024L) return Value + " B";
            if (Value < 1024L * 1024L) return (Value / 1024.0).ToString("F1") + " KiB";
            return (Value / (1024.0 * 1024.0)).ToString("F2") + " MiB";
        }
    }

    /// <summary>
    /// 主线程发布的不可变性能快照，可供 F05 浮层、F07 面板与 F06 后台线程安全只读读取。
    /// </summary>
    public sealed class PerformanceSnapshot
    {
        public DateTime SampleTimeUtc { get; }
        public int ValidSampleCount { get; }
        public float InstantFps { get; }
        public float FrameTimeMs { get; }
        public float AverageFps { get; }
        public float OnePercentLowFps { get; }
        public bool IsOnePercentLowReady { get; }
        public long ManagedMemoryBytes { get; }
        public int GcCollectionCount { get; }
        public OptionalMetric UnityAllocatedMemory { get; }
        public OptionalMetric GcAllocInFrame { get; }
        public OptionalMetric DrawCalls { get; }
        public OptionalMetric Batches { get; }
        public string SceneName { get; }
        public string DeviceModel { get; }
        public string OperatingSystem { get; }

        public PerformanceSnapshot(
            DateTime sampleTimeUtc,
            int validSampleCount,
            float instantFps,
            float frameTimeMs,
            float averageFps,
            float onePercentLowFps,
            bool isOnePercentLowReady,
            long managedMemoryBytes,
            int gcCollectionCount,
            OptionalMetric unityAllocatedMemory,
            OptionalMetric gcAllocInFrame,
            OptionalMetric drawCalls,
            OptionalMetric batches,
            string sceneName,
            string deviceModel,
            string operatingSystem)
        {
            SampleTimeUtc = sampleTimeUtc;
            ValidSampleCount = validSampleCount;
            InstantFps = instantFps;
            FrameTimeMs = frameTimeMs;
            AverageFps = averageFps;
            OnePercentLowFps = onePercentLowFps;
            IsOnePercentLowReady = isOnePercentLowReady;
            ManagedMemoryBytes = managedMemoryBytes;
            GcCollectionCount = gcCollectionCount;
            UnityAllocatedMemory = unityAllocatedMemory;
            GcAllocInFrame = gcAllocInFrame;
            DrawCalls = drawCalls;
            Batches = batches;
            SceneName = sceneName ?? "未采集";
            DeviceModel = deviceModel ?? "未采集";
            OperatingSystem = operatingSystem ?? "未采集";
        }
    }

    /// <summary>
    /// 压测“无头静默录帧”结束后的完整性能体检报告（录制期间隐藏全部 HUD，杜绝观察者效应）。
    /// </summary>
    public sealed class HeadlessBenchmarkReport
    {
        public string Label { get; }
        public DateTime StartTimeUtc { get; }
        public DateTime EndTimeUtc { get; }
        public float DurationSeconds { get; }
        public int TotalFrames { get; }
        public float AverageFps { get; }
        public float MinFps { get; }
        public float OnePercentLowFps { get; }
        public float P50FrameMs { get; }
        public float P95FrameMs { get; }
        public float P99FrameMs { get; }
        public int Jank16Count { get; }
        public int Jank33Count { get; }
        public float StartManagedMiB { get; }
        public float PeakManagedMiB { get; }
        public float EndManagedMiB { get; }
        public int GcCollectionsDelta { get; }
        public OptionalMetric PeakUnityMemory { get; }
        public OptionalMetric AveragePureDrawCalls { get; }
        public OptionalMetric PeakPureDrawCalls { get; }
        public OptionalMetric AveragePureBatches { get; }
        public OptionalMetric PeakPureBatches { get; }
        public string SceneName { get; }
        public string DeviceModel { get; }
        public IReadOnlyList<TimingStatSnapshot> TopSlowCalls { get; }

        public HeadlessBenchmarkReport(
            string label,
            DateTime startTimeUtc,
            DateTime endTimeUtc,
            float durationSeconds,
            int totalFrames,
            float averageFps,
            float minFps,
            float onePercentLowFps,
            float p50FrameMs,
            float p95FrameMs,
            float p99FrameMs,
            int jank16Count,
            int jank33Count,
            float startManagedMiB,
            float peakManagedMiB,
            float endManagedMiB,
            int gcCollectionsDelta,
            OptionalMetric peakUnityMemory,
            OptionalMetric averagePureDrawCalls,
            OptionalMetric peakPureDrawCalls,
            OptionalMetric averagePureBatches,
            OptionalMetric peakPureBatches,
            string sceneName,
            string deviceModel,
            IReadOnlyList<TimingStatSnapshot> topSlowCalls)
        {
            Label = string.IsNullOrEmpty(label) ? "无头压测" : label;
            StartTimeUtc = startTimeUtc;
            EndTimeUtc = endTimeUtc;
            DurationSeconds = durationSeconds;
            TotalFrames = totalFrames;
            AverageFps = averageFps;
            MinFps = minFps;
            OnePercentLowFps = onePercentLowFps;
            P50FrameMs = p50FrameMs;
            P95FrameMs = p95FrameMs;
            P99FrameMs = p99FrameMs;
            Jank16Count = jank16Count;
            Jank33Count = jank33Count;
            StartManagedMiB = startManagedMiB;
            PeakManagedMiB = peakManagedMiB;
            EndManagedMiB = endManagedMiB;
            GcCollectionsDelta = gcCollectionsDelta;
            PeakUnityMemory = peakUnityMemory;
            AveragePureDrawCalls = averagePureDrawCalls;
            PeakPureDrawCalls = peakPureDrawCalls;
            AveragePureBatches = averagePureBatches;
            PeakPureBatches = peakPureBatches;
            SceneName = sceneName ?? "未采集";
            DeviceModel = deviceModel ?? "未采集";
            TopSlowCalls = topSlowCalls ?? Array.Empty<TimingStatSnapshot>();
        }

        public string ToFormattedReport()
        {
            return ToFormattedReport(useAscii: false);
        }

        public string ToFormattedReport(bool useAscii)
        {
            float jank16Pct = TotalFrames > 0 ? (Jank16Count * 100f / TotalFrames) : 0f;
            float jank33Pct = TotalFrames > 0 ? (Jank33Count * 100f / TotalFrames) : 0f;
            float memDelta = EndManagedMiB - StartManagedMiB;
            string sign = memDelta >= 0f ? "+" : string.Empty;

            StringBuilder sb = new StringBuilder(640);
            if (useAscii)
            {
                sb.AppendLine($"=== ZMDebugKit Headless Benchmark Report ({Label}) ===");
                sb.AppendLine($"Scene: {SceneName} · Device: {DeviceModel}");
                sb.AppendLine($"Duration: {DurationSeconds:F1}s · Frames: {TotalFrames} (0 HUD DrawCall interference)");
                sb.AppendLine($"FPS: Avg {AverageFps:F1} FPS · 1% Low {OnePercentLowFps:F1} FPS · Min {MinFps:F1} FPS");
                sb.AppendLine($"Frame Time: P50 {P50FrameMs:F1}ms · P95 {P95FrameMs:F1}ms · P99 {P99FrameMs:F1}ms");
                sb.AppendLine($"Jank: >16.7ms {Jank16Count} ({jank16Pct:F1}%) · >33.3ms {Jank33Count} ({jank33Pct:F1}%)");
                sb.AppendLine($"Managed Mem: {StartManagedMiB:F1} -> {EndManagedMiB:F1} MiB ({sign}{memDelta:F1} MiB) · Peak {PeakManagedMiB:F1} MiB · GC +{GcCollectionsDelta}");
                sb.AppendLine($"Pure Render: DrawCall Avg {AveragePureDrawCalls.FormatCount()} / Pk {PeakPureDrawCalls.FormatCount()} · Batch Avg {AveragePureBatches.FormatCount()} / Pk {PeakPureBatches.FormatCount()} · Unity Pk {PeakUnityMemory.FormatBytes()}");
                if (TopSlowCalls != null && TopSlowCalls.Count > 0)
                {
                    sb.AppendLine("\n--- Slow Calls (F04 P95 Top 5) ---");
                    int show = Math.Min(5, TopSlowCalls.Count);
                    for (int i = 0; i < show; i++)
                    {
                        TimingStatSnapshot t = TopSlowCalls[i];
                        sb.AppendLine($"{i + 1}. {t.Name} · P95 {t.P95Ms:F1}ms · Avg {t.AverageMs:F1}ms (x{t.Count})");
                    }
                }
                return sb.ToString();
            }

            sb.AppendLine($"=== ZMDebugKit 无头压测性能体检报告 ({Label}) ===");
            sb.AppendLine($"场景: {SceneName} · 设备: {DeviceModel}");
            sb.AppendLine($"时长: {DurationSeconds:F1}s · 总帧数: {TotalFrames} (录制期间 0 HUD DrawCall 干扰)");
            sb.AppendLine($"帧率: Avg {AverageFps:F1} FPS · 1% Low {OnePercentLowFps:F1} FPS · Min {MinFps:F1} FPS");
            sb.AppendLine($"帧耗时: P50 {P50FrameMs:F1}ms · P95 {P95FrameMs:F1}ms · P99 {P99FrameMs:F1}ms");
            sb.AppendLine($"卡顿分布: >16.7ms {Jank16Count} 帧 ({jank16Pct:F1}%) · >33.3ms {Jank33Count} 帧 ({jank33Pct:F1}%)");
            sb.AppendLine($"托管内存: {StartManagedMiB:F1} → {EndManagedMiB:F1} MiB ({sign}{memDelta:F1} MiB) · 峰值 {PeakManagedMiB:F1} MiB · GC +{GcCollectionsDelta} 次");
            sb.AppendLine($"纯游戏渲染: DrawCall 均 {AveragePureDrawCalls.FormatCount()} / 峰 {PeakPureDrawCalls.FormatCount()} · Batch 均 {AveragePureBatches.FormatCount()} / 峰 {PeakPureBatches.FormatCount()} · Unity峰 {PeakUnityMemory.FormatBytes()}");
            if (TopSlowCalls != null && TopSlowCalls.Count > 0)
            {
                sb.AppendLine("\n--- 慢调用排行 (F04 P95 Top 5) ---");
                int show = Math.Min(5, TopSlowCalls.Count);
                for (int i = 0; i < show; i++)
                {
                    TimingStatSnapshot t = TopSlowCalls[i];
                    sb.AppendLine($"{i + 1}. {t.Name} · P95 {t.P95Ms:F1}ms · Avg {t.AverageMs:F1}ms (×{t.Count})");
                }
            }
            return sb.ToString();
        }
    }

    /// <summary>
    /// F05 核心性能采样计算引擎（纯逻辑部分可在离线单测中用固定帧序列精确复算）。
    /// </summary>
    internal sealed class PerformanceMetricsCalculator
    {
        internal const int DefaultFrameWindowSize = 600;
        internal const int MinSamplesForOnePercentLow = 100;
        internal const int TrendHistoryCapacity = 120;
        internal const float MinValidDeltaSeconds = 0.0001f;
        internal const float MaxValidDeltaSeconds = 5.0f;
        internal const float RecentFpsWindowSeconds = 0.25f;

        private readonly float[] mFrameTimes;
        private readonly float[] mSortScratch;
        private readonly float[] mTrendFrameMs = new float[TrendHistoryCapacity];

        private int mCount;
        private int mWriteIndex;
        private double mTotalSeconds;
        private float mLastFrameSeconds;
        private bool mSkipNextFrameAfterPause;

        private int mTrendCount;
        private int mTrendWriteIndex;

        internal int SampleCount => mCount;
        internal int WindowCapacity => mFrameTimes.Length;

        internal PerformanceMetricsCalculator(int windowSize = DefaultFrameWindowSize)
        {
            int cap = Math.Max(100, windowSize);
            mFrameTimes = new float[cap];
            mSortScratch = new float[cap];
        }

        internal void Reset()
        {
            mCount = 0;
            mWriteIndex = 0;
            mTotalSeconds = 0.0;
            mLastFrameSeconds = 0f;
            mSkipNextFrameAfterPause = false;
            mTrendCount = 0;
            mTrendWriteIndex = 0;
        }

        internal void NotifyApplicationPauseOrFocusResume()
        {
            mSkipNextFrameAfterPause = true;
        }

        internal bool RecordFrame(float unscaledDeltaTime)
        {
            if (mSkipNextFrameAfterPause)
            {
                mSkipNextFrameAfterPause = false;
                return false;
            }

            if (float.IsNaN(unscaledDeltaTime) || float.IsInfinity(unscaledDeltaTime) || unscaledDeltaTime <= 0f)
            {
                return false;
            }

            float dt = unscaledDeltaTime;
            if (dt < MinValidDeltaSeconds) dt = MinValidDeltaSeconds;
            if (dt > MaxValidDeltaSeconds) dt = MaxValidDeltaSeconds;

            if (mCount == mFrameTimes.Length)
            {
                mTotalSeconds -= mFrameTimes[mWriteIndex];
            }
            else
            {
                mCount++;
            }

            mFrameTimes[mWriteIndex] = dt;
            mTotalSeconds += dt;
            mWriteIndex = (mWriteIndex + 1) % mFrameTimes.Length;
            mLastFrameSeconds = dt;
            return true;
        }

        internal void PushTrendPoint(float frameTimeMs)
        {
            mTrendFrameMs[mTrendWriteIndex] = frameTimeMs;
            mTrendWriteIndex = (mTrendWriteIndex + 1) % TrendHistoryCapacity;
            if (mTrendCount < TrendHistoryCapacity)
            {
                mTrendCount++;
            }
        }

        internal int CopyTrendHistory(float[] destination)
        {
            if (destination == null || destination.Length == 0 || mTrendCount == 0)
            {
                return 0;
            }

            int count = Math.Min(mTrendCount, destination.Length);
            int start = (mTrendWriteIndex - count + TrendHistoryCapacity) % TrendHistoryCapacity;
            for (int i = 0; i < count; i++)
            {
                destination[i] = mTrendFrameMs[(start + i) % TrendHistoryCapacity];
            }

            return count;
        }

        /// <summary>
        /// 按最近 0.25 秒真实帧间隔窗口计算平滑即时 FPS 与平均帧耗时（零排序、零分配）。
        /// 可彻底避免 60Hz 手机单帧错过 VSync（16.7ms -> 33.3ms）导致 FPS 读数剧烈 60/30 跳变，同时在真实降帧时 0.25s 内如实反映。
        /// </summary>
        internal void ComputeRecentFps(out float recentFps, out float recentAvgMs)
        {
            if (mCount <= 0 || mTotalSeconds <= 0.0)
            {
                recentFps = 0f;
                recentAvgMs = 0f;
                return;
            }

            int cap = mFrameTimes.Length;
            int idx = (mWriteIndex - 1 + cap) % cap;
            double windowSec = 0.0;
            int frames = 0;

            while (frames < mCount)
            {
                windowSec += mFrameTimes[idx];
                frames++;
                if (windowSec >= RecentFpsWindowSeconds)
                {
                    break;
                }
                idx = (idx - 1 + cap) % cap;
            }

            if (windowSec >= MinValidDeltaSeconds && frames > 0)
            {
                recentFps = (float)(frames / windowSec);
                recentAvgMs = (float)((windowSec * 1000.0) / frames);
            }
            else
            {
                recentFps = 0f;
                recentAvgMs = 0f;
            }
        }

        /// <summary>
        /// 精确计算近期即时 FPS、平均 FPS 与 1% Low FPS：
        /// - 近期 FPS = 最近 0.25s 窗口帧数 / 窗口总秒数（避免单帧 VSync 混叠跳变）
        /// - 平均 FPS = 样本数 / 总秒数
        /// - 1% Low = 最慢 ceil(N * 0.01) 帧的平均帧时间取倒数；不足 100 帧时 isOnePercentLowReady = false
        /// </summary>
        internal void ComputeFpsMetrics(
            out float instantFps,
            out float lastFrameMs,
            out float averageFps,
            out float onePercentLowFps,
            out bool isOnePercentLowReady)
        {
            if (mCount <= 0 || mTotalSeconds <= 0.0)
            {
                instantFps = 0f;
                lastFrameMs = 0f;
                averageFps = 0f;
                onePercentLowFps = 0f;
                isOnePercentLowReady = false;
                return;
            }

            ComputeRecentFps(out instantFps, out lastFrameMs);
            averageFps = (float)(mCount / mTotalSeconds);

            if (mCount < MinSamplesForOnePercentLow)
            {
                onePercentLowFps = 0f;
                isOnePercentLowReady = false;
                return;
            }

            int slowestCount = (int)Math.Ceiling(mCount * 0.01);
            if (slowestCount < 1) slowestCount = 1;
            if (slowestCount > mCount) slowestCount = mCount;

            double slowestSum = 0.0;
            if (slowestCount <= 16)
            {
                // 默认 600 帧窗口下 slowestCount 最多为 6：单趟 O(N) 线性扫描维护 Top-K 最慢帧，省去 600 元素拷贝与 Array.Sort
                for (int k = 0; k < slowestCount; k++)
                {
                    mSortScratch[k] = 0f;
                }

                for (int i = 0; i < mCount; i++)
                {
                    float v = mFrameTimes[i];
                    if (v <= mSortScratch[0])
                    {
                        continue;
                    }

                    int pos = 0;
                    while (pos + 1 < slowestCount && mSortScratch[pos + 1] < v)
                    {
                        mSortScratch[pos] = mSortScratch[pos + 1];
                        pos++;
                    }
                    mSortScratch[pos] = v;
                }

                for (int k = 0; k < slowestCount; k++)
                {
                    slowestSum += mSortScratch[k];
                }
            }
            else
            {
                Array.Copy(mFrameTimes, 0, mSortScratch, 0, mCount);
                Array.Sort(mSortScratch, 0, mCount);
                for (int i = mCount - slowestCount; i < mCount; i++)
                {
                    slowestSum += mSortScratch[i];
                }
            }

            double avgSlowestDt = slowestSum / slowestCount;
            onePercentLowFps = avgSlowestDt >= MinValidDeltaSeconds ? (float)(1.0 / avgSlowestDt) : 0f;
            isOnePercentLowReady = true;
        }
    }

    /// <summary>
    /// F05 共享性能监控服务：单一采样源，按需启用详细采样器，关闭最后一位消费者时立即释放采样器。
    /// </summary>
    internal static class PerformanceMonitorService
    {
        internal const float UiRefreshIntervalSeconds = 0.25f; // 4 Hz

        private static readonly PerformanceMetricsCalculator Calculator = new PerformanceMetricsCalculator();
        private static readonly object TrendLock = new object();
        private static readonly float[] TrendScratch = new float[PerformanceMetricsCalculator.TrendHistoryCapacity];

        private static PerformanceSnapshot sLatestPublished;
        private static float sLatestInstantFps;
        private static int sTrendVersion;
        private static int sDetailedConsumerCount;
        private static bool sSamplersActive;
        private static float sRefreshAccumulator;
        private static float sBackgroundSnapAccumulator;
        private static int sMainThreadId;
        private static string sCachedSceneName = "未采集";
        private static string sCachedDeviceModel = "未采集";
        private static string sCachedOperatingSystem = "未采集";
        private static bool sStaticDeviceInfoCaptured;
        private static PerformanceDriver sDriver;

        // 无头静默压测录帧状态（0 HUD DrawCall 干扰，按 1 Hz 采样纯游戏渲染批次与内存；60000 帧可完整覆盖 360s @ 144Hz）
        private const int MaxBenchmarkFrames = 60000;
        private static bool sBenchmarkRunning;
        private static bool sBenchmarkHoldingConsumer;
        private static string sBenchmarkLabel;
        private static DateTime sBenchmarkStartUtc;
        private static float sBenchmarkTargetDuration;
        private static float sBenchmarkElapsed;
        private static double sBenchmarkElapsedDouble;
        private static float sBenchmarkSampleAccum;
        private static readonly List<float> sBenchmarkFrameTimes = new List<float>(2048);
        private static int sBenchmarkTotalFrames;
        private static float sBenchmarkWorstDt;
        private static int sBenchmarkJank16;
        private static int sBenchmarkJank33;
        private static long sBenchmarkStartManagedBytes;
        private static long sBenchmarkPeakManagedBytes;
        private static int sBenchmarkStartGcCount;
        private static long sBenchmarkPeakUnityMem;
        private static bool sBenchmarkHasUnityMem;
        private static long sBenchmarkDrawSum;
        private static long sBenchmarkDrawPeak;
        private static int sBenchmarkDrawSamples;
        private static long sBenchmarkBatchSum;
        private static long sBenchmarkBatchPeak;
        private static int sBenchmarkBatchSamples;
        private static HeadlessBenchmarkReport sLatestBenchmarkReport;
        internal static Action<HeadlessBenchmarkReport> OnHeadlessBenchmarkCompleted;

#if UNITY_2020_2_OR_NEWER
        private static ProfilerRecorder sUnityMemoryRecorder;
        private static ProfilerRecorder sGcAllocRecorder;
        private static ProfilerRecorder sDrawCallsRecorder;
        private static ProfilerRecorder sBatchesRecorder;
#endif

        internal static PerformanceSnapshot LatestSnapshot => Volatile.Read(ref sLatestPublished);
        internal static float CurrentInstantFps => sLatestInstantFps;
        internal static int TrendVersion => Volatile.Read(ref sTrendVersion);
        internal static bool HasActiveDetailedConsumers => Volatile.Read(ref sDetailedConsumerCount) > 0;
        internal static bool AreSamplersActive => sSamplersActive;
        internal static bool IsHeadlessBenchmarkRunning => sBenchmarkRunning;
        internal static float HeadlessBenchmarkElapsedSeconds => sBenchmarkElapsed;
        internal static float HeadlessBenchmarkTargetSeconds => sBenchmarkTargetDuration;
        internal static HeadlessBenchmarkReport LatestBenchmarkReport => sLatestBenchmarkReport;
        internal static string CachedSceneName => Volatile.Read(ref sCachedSceneName);
        internal static string CachedDeviceModel => Volatile.Read(ref sCachedDeviceModel);
        internal static string CachedOperatingSystem => Volatile.Read(ref sCachedOperatingSystem);

        internal static void EnsureInitializedOnMainThread()
        {
            CaptureMainThreadContextMetadata();
            if (sDriver == null && Application.isPlaying)
            {
                GameObject host = new GameObject("ZMDebugPerformanceDriver");
                UnityEngine.Object.DontDestroyOnLoad(host);
                sDriver = host.AddComponent<PerformanceDriver>();
            }
        }

        internal static void CaptureMainThreadContextMetadata()
        {
            try
            {
                if (!sStaticDeviceInfoCaptured)
                {
                    sCachedDeviceModel = string.IsNullOrEmpty(SystemInfo.deviceModel) ? "未采集" : SystemInfo.deviceModel;
                    sCachedOperatingSystem = string.IsNullOrEmpty(SystemInfo.operatingSystem) ? "未采集" : SystemInfo.operatingSystem;
                    sStaticDeviceInfoCaptured = true;
                }

                Scene activeScene = SceneManager.GetActiveScene();
                if (activeScene.IsValid() && !string.IsNullOrEmpty(activeScene.name))
                {
                    Volatile.Write(ref sCachedSceneName, activeScene.name);
                }
            }
            catch
            {
                // 离线单测或非主线程场景下保持已有缓存
            }
        }

        internal static void AcquireDetailedConsumer()
        {
            int count = Interlocked.Increment(ref sDetailedConsumerCount);
            if (count == 1)
            {
                StartDetailedSamplers();
            }

            EnsureInitializedOnMainThread();
        }

        internal static void ReleaseDetailedConsumer()
        {
            int count = Interlocked.Decrement(ref sDetailedConsumerCount);
            if (count <= 0)
            {
                Interlocked.Exchange(ref sDetailedConsumerCount, 0);
                DisposeDetailedSamplers();
            }
        }

        internal static void NotifyPauseOrResume()
        {
            Calculator.NotifyApplicationPauseOrFocusResume();
        }

        internal static void TickFrameOnMainThread(float unscaledDeltaTime)
        {
            if (sMainThreadId == 0)
            {
                sMainThreadId = Thread.CurrentThread.ManagedThreadId;
            }

            if (!Calculator.RecordFrame(unscaledDeltaTime))
            {
                return;
            }

            if (sBenchmarkRunning)
            {
                RecordBenchmarkFrame(unscaledDeltaTime);
            }

            sRefreshAccumulator += unscaledDeltaTime;
            sBackgroundSnapAccumulator += unscaledDeltaTime;
            if (sRefreshAccumulator < UiRefreshIntervalSeconds && sLatestPublished != null)
            {
                return;
            }

            sRefreshAccumulator = 0f;

            // 严格区分可见 UI 消费者与后台静默状态：
            // 1. 无头静默压测期间若无可见 UI，绝不以 4Hz 分配 PerformanceSnapshot 与排序，避免观测者效应污染 GC 指标；
            // 2. 仅开启异常快照而无可见 UI 时按 1Hz 低频刷新，闲置仅显示 FPS 胶囊时保持零分配。
            int uiConsumers = sDetailedConsumerCount - (sBenchmarkHoldingConsumer ? 1 : 0);
            bool hasVisibleUi = uiConsumers > 0 || PerformanceOverlay.IsOverlayVisible;
            bool needBackgroundSnap = !sBenchmarkRunning
                && Debuger.cfg != null
                && Debuger.cfg.enableExceptionSnapshots
                && sBackgroundSnapAccumulator >= 1.0f;

            if (hasVisibleUi || needBackgroundSnap || sLatestPublished == null)
            {
                sBackgroundSnapAccumulator = 0f;
                PublishSnapshotNow();
            }
            else
            {
                Calculator.ComputeRecentFps(out float instantFps, out _);
                sLatestInstantFps = instantFps;
            }
        }

        /// <summary>
        /// 供异常快照捕获时获取最新性能样本：若在主线程触发且缓存快照已陈旧（>1s），即时刷新一次避免附带陈旧首帧数据。
        /// </summary>
        internal static PerformanceSnapshot GetFreshSnapshotForCapture()
        {
            PerformanceSnapshot current = LatestSnapshot;
            if (sMainThreadId != 0 && Thread.CurrentThread.ManagedThreadId == sMainThreadId && Calculator.SampleCount > 0)
            {
                if (current == null || (DateTime.UtcNow - current.SampleTimeUtc).TotalSeconds > 1.0)
                {
                    return PublishSnapshotNow();
                }
            }
            return current;
        }

        internal static void StartHeadlessBenchmark(float targetDurationSeconds = 30f, string label = null)
        {
            EnsureInitializedOnMainThread();

            // 隐藏所有悬浮调试 UI，确保录制期间 0 HUD 渲染干扰
            ZMDebugViewer.Hide();
            PerformanceOverlay.Hide();

            sBenchmarkRunning = true;
            sBenchmarkLabel = string.IsNullOrEmpty(label)
                ? (targetDurationSeconds > 0f ? $"{targetDurationSeconds:F0}s 压测" : "手动压测")
                : label;
            sBenchmarkStartUtc = DateTime.UtcNow;
            sBenchmarkTargetDuration = targetDurationSeconds > 0f ? targetDurationSeconds : 0f;
            sBenchmarkElapsed = 0f;
            sBenchmarkElapsedDouble = 0.0;
            sBenchmarkSampleAccum = 0f;
            sBenchmarkFrameTimes.Clear();
            int desiredCap = targetDurationSeconds > 0f
                ? Mathf.Clamp(Mathf.CeilToInt(targetDurationSeconds * 144f), 2048, MaxBenchmarkFrames)
                : Math.Max(sBenchmarkFrameTimes.Capacity, 16384);
            if (sBenchmarkFrameTimes.Capacity < desiredCap)
            {
                sBenchmarkFrameTimes.Capacity = desiredCap;
            }
            sBenchmarkTotalFrames = 0;
            sBenchmarkWorstDt = 0f;
            sBenchmarkJank16 = 0;
            sBenchmarkJank33 = 0;
            sBenchmarkStartManagedBytes = GC.GetTotalMemory(false);
            sBenchmarkPeakManagedBytes = sBenchmarkStartManagedBytes;
            sBenchmarkStartGcCount = GC.CollectionCount(0);
            sBenchmarkPeakUnityMem = 0;
            sBenchmarkHasUnityMem = false;
            sBenchmarkDrawSum = 0;
            sBenchmarkDrawPeak = 0;
            sBenchmarkDrawSamples = 0;
            sBenchmarkBatchSum = 0;
            sBenchmarkBatchPeak = 0;
            sBenchmarkBatchSamples = 0;

            if (!sBenchmarkHoldingConsumer)
            {
                AcquireDetailedConsumer();
                sBenchmarkHoldingConsumer = true;
            }
        }

        internal static HeadlessBenchmarkReport StopHeadlessBenchmark()
        {
            return StopHeadlessBenchmarkInternal(alreadySampledThisFrame: false);
        }

        private static HeadlessBenchmarkReport StopHeadlessBenchmarkInternal(bool alreadySampledThisFrame)
        {
            if (!sBenchmarkRunning)
            {
                return sLatestBenchmarkReport;
            }

            // 结束瞬间若本帧尚未做过 1 Hz 采样则补采一次，既保证短压测有 Draw/Batch 又避免末帧重复双计
            if (!alreadySampledThisFrame)
            {
                SampleBenchmarkCoarseMetrics();
            }
            sBenchmarkRunning = false;

            if (sBenchmarkHoldingConsumer)
            {
                sBenchmarkHoldingConsumer = false;
                ReleaseDetailedConsumer();
            }

            HeadlessBenchmarkReport report = BuildBenchmarkReport();
            sLatestBenchmarkReport = report;
            if (sMainThreadId != 0 && Thread.CurrentThread.ManagedThreadId == sMainThreadId && Calculator.SampleCount > 0)
            {
                PublishSnapshotNow();
            }
            try
            {
                OnHeadlessBenchmarkCompleted?.Invoke(report);
            }
            catch
            {
                // 防止外部回调打断主循环
            }
            return report;
        }

        private static void RecordBenchmarkFrame(float unscaledDeltaTime)
        {
            float dt = Mathf.Clamp(unscaledDeltaTime, PerformanceMetricsCalculator.MinValidDeltaSeconds, PerformanceMetricsCalculator.MaxValidDeltaSeconds);
            sBenchmarkTotalFrames++;
            if (dt > sBenchmarkWorstDt) sBenchmarkWorstDt = dt;
            if (sBenchmarkFrameTimes.Count < MaxBenchmarkFrames)
            {
                sBenchmarkFrameTimes.Add(dt);
            }
            if (dt > 0.0167f) sBenchmarkJank16++;
            if (dt > 0.0333f) sBenchmarkJank33++;

            sBenchmarkElapsedDouble += dt;
            sBenchmarkElapsed = (float)sBenchmarkElapsedDouble;
            sBenchmarkSampleAccum += dt;
            bool sampledThisFrame = false;
            if (sBenchmarkSampleAccum >= 1.0f)
            {
                sBenchmarkSampleAccum -= 1.0f;
                if (sBenchmarkSampleAccum >= 1.0f) sBenchmarkSampleAccum = 0f;
                SampleBenchmarkCoarseMetrics();
                sampledThisFrame = true;
            }

            if (sBenchmarkTargetDuration > 0f && sBenchmarkElapsed >= sBenchmarkTargetDuration)
            {
                StopHeadlessBenchmarkInternal(alreadySampledThisFrame: sampledThisFrame);
            }
        }

        private static void SampleBenchmarkCoarseMetrics()
        {
            long curManaged = GC.GetTotalMemory(false);
            if (curManaged > sBenchmarkPeakManagedBytes)
            {
                sBenchmarkPeakManagedBytes = curManaged;
            }

#if UNITY_2020_2_OR_NEWER
            if (sSamplersActive)
            {
                OptionalMetric uMem = ReadRecorderMetric(sUnityMemoryRecorder, requirePositiveCount: true);
                if (uMem.Available)
                {
                    sBenchmarkHasUnityMem = true;
                    if (uMem.Value > sBenchmarkPeakUnityMem) sBenchmarkPeakUnityMem = uMem.Value;
                }
                OptionalMetric dc = ReadRecorderMetric(sDrawCallsRecorder, requirePositiveCount: true);
                if (dc.Available)
                {
                    sBenchmarkDrawSum += dc.Value;
                    sBenchmarkDrawSamples++;
                    if (dc.Value > sBenchmarkDrawPeak) sBenchmarkDrawPeak = dc.Value;
                }
                OptionalMetric bt = ReadRecorderMetric(sBatchesRecorder, requirePositiveCount: true);
                if (bt.Available)
                {
                    sBenchmarkBatchSum += bt.Value;
                    sBenchmarkBatchSamples++;
                    if (bt.Value > sBenchmarkBatchPeak) sBenchmarkBatchPeak = bt.Value;
                }
            }
#endif
        }

        private static HeadlessBenchmarkReport BuildBenchmarkReport()
        {
            int n = sBenchmarkFrameTimes.Count;
            int totalFrames = Math.Max(n, sBenchmarkTotalFrames);
            float avgFps = 0f, minFps = 0f, low1Fps = 0f;
            float p50Ms = 0f, p95Ms = 0f, p99Ms = 0f;

            if (n > 0)
            {
                double sumSec = sBenchmarkElapsedDouble;
                if (sumSec <= 0.0)
                {
                    for (int i = 0; i < n; i++) sumSec += sBenchmarkFrameTimes[i];
                }
                avgFps = sumSec > 0.0 ? (float)(totalFrames / sumSec) : 0f;

                float[] sorted = sBenchmarkFrameTimes.ToArray();
                Array.Sort(sorted);

                float worstDt = Math.Max(sorted[n - 1], sBenchmarkWorstDt);
                minFps = worstDt >= PerformanceMetricsCalculator.MinValidDeltaSeconds ? (1f / worstDt) : 0f;
                p50Ms = sorted[Math.Min(n - 1, (int)(n * 0.50f))] * 1000f;
                p95Ms = sorted[Math.Min(n - 1, (int)(n * 0.95f))] * 1000f;
                p99Ms = sorted[Math.Min(n - 1, (int)(n * 0.99f))] * 1000f;

                int slowCount = Math.Max(1, (int)Math.Ceiling(n * 0.01));
                double slowSum = 0.0;
                for (int i = n - slowCount; i < n; i++) slowSum += sorted[i];
                double avgSlowDt = slowSum / slowCount;
                low1Fps = avgSlowDt >= PerformanceMetricsCalculator.MinValidDeltaSeconds ? (float)(1.0 / avgSlowDt) : 0f;
            }

            long endManaged = GC.GetTotalMemory(false);
            if (endManaged > sBenchmarkPeakManagedBytes) sBenchmarkPeakManagedBytes = endManaged;
            int gcDelta = Math.Max(0, GC.CollectionCount(0) - sBenchmarkStartGcCount);
            const float invMiB = 1f / (1024f * 1024f);

            List<TimingStatSnapshot> slowCalls = CodeTimingTracker.GetAllStats();
            int takeSlow = Math.Min(5, slowCalls.Count);
            List<TimingStatSnapshot> topSlow = new List<TimingStatSnapshot>(takeSlow);
            for (int i = 0; i < takeSlow; i++) topSlow.Add(slowCalls[i]);

            return new HeadlessBenchmarkReport(
                sBenchmarkLabel,
                sBenchmarkStartUtc,
                DateTime.UtcNow,
                sBenchmarkElapsed,
                totalFrames,
                avgFps,
                minFps,
                low1Fps,
                p50Ms,
                p95Ms,
                p99Ms,
                sBenchmarkJank16,
                sBenchmarkJank33,
                sBenchmarkStartManagedBytes * invMiB,
                sBenchmarkPeakManagedBytes * invMiB,
                endManaged * invMiB,
                gcDelta,
                sBenchmarkHasUnityMem ? new OptionalMetric(true, sBenchmarkPeakUnityMem) : OptionalMetric.Unavailable,
                sBenchmarkDrawSamples > 0 ? new OptionalMetric(true, sBenchmarkDrawSum / sBenchmarkDrawSamples) : OptionalMetric.Unavailable,
                sBenchmarkDrawSamples > 0 ? new OptionalMetric(true, sBenchmarkDrawPeak) : OptionalMetric.Unavailable,
                sBenchmarkBatchSamples > 0 ? new OptionalMetric(true, sBenchmarkBatchSum / sBenchmarkBatchSamples) : OptionalMetric.Unavailable,
                sBenchmarkBatchSamples > 0 ? new OptionalMetric(true, sBenchmarkBatchPeak) : OptionalMetric.Unavailable,
                Volatile.Read(ref sCachedSceneName),
                Volatile.Read(ref sCachedDeviceModel),
                topSlow);
        }

        internal static PerformanceSnapshot PublishSnapshotNow()
        {
            Calculator.ComputeFpsMetrics(
                out float instantFps,
                out float frameTimeMs,
                out float averageFps,
                out float onePercentLow,
                out bool isOnePercentLowReady);
            sLatestInstantFps = instantFps;

            lock (TrendLock)
            {
                Calculator.PushTrendPoint(frameTimeMs);
                Interlocked.Increment(ref sTrendVersion);
            }

            long managedMem = GC.GetTotalMemory(false);
            int gcCount = GC.CollectionCount(0);

            OptionalMetric unityMem = OptionalMetric.Unavailable;
            OptionalMetric gcAlloc = OptionalMetric.Unavailable;
            OptionalMetric drawCalls = OptionalMetric.Unavailable;
            OptionalMetric batches = OptionalMetric.Unavailable;

#if UNITY_2020_2_OR_NEWER
            if (sSamplersActive)
            {
                unityMem = ReadRecorderMetric(sUnityMemoryRecorder, requirePositiveCount: true);
                gcAlloc = ReadRecorderMetric(sGcAllocRecorder, requirePositiveCount: true);
                drawCalls = ReadRecorderMetric(sDrawCallsRecorder, requirePositiveCount: true);
                batches = ReadRecorderMetric(sBatchesRecorder, requirePositiveCount: true);
            }
#endif

            PerformanceSnapshot snapshot = new PerformanceSnapshot(
                DateTime.UtcNow,
                Calculator.SampleCount,
                instantFps,
                frameTimeMs,
                averageFps,
                onePercentLow,
                isOnePercentLowReady,
                managedMem,
                gcCount,
                unityMem,
                gcAlloc,
                drawCalls,
                batches,
                Volatile.Read(ref sCachedSceneName),
                Volatile.Read(ref sCachedDeviceModel),
                Volatile.Read(ref sCachedOperatingSystem));

            Volatile.Write(ref sLatestPublished, snapshot);
            return snapshot;
        }

        internal static int CopyTrendHistory(float[] destination)
        {
            lock (TrendLock)
            {
                return Calculator.CopyTrendHistory(destination);
            }
        }

        internal static float[] GetTrendSnapshotCopy()
        {
            lock (TrendLock)
            {
                int count = Calculator.CopyTrendHistory(TrendScratch);
                float[] copy = new float[count];
                Array.Copy(TrendScratch, 0, copy, 0, count);
                return copy;
            }
        }

        internal static void ResetSession()
        {
            Interlocked.Exchange(ref sDetailedConsumerCount, 0);
            sBenchmarkRunning = false;
            sBenchmarkHoldingConsumer = false;
            sBenchmarkLabel = null;
            sBenchmarkTargetDuration = 0f;
            sBenchmarkElapsed = 0f;
            sBenchmarkElapsedDouble = 0.0;
            sBenchmarkSampleAccum = 0f;
            sBenchmarkFrameTimes.Clear();
            sBenchmarkTotalFrames = 0;
            sBenchmarkWorstDt = 0f;
            sBenchmarkJank16 = 0;
            sBenchmarkJank33 = 0;
            sBenchmarkStartManagedBytes = 0;
            sBenchmarkPeakManagedBytes = 0;
            sBenchmarkStartGcCount = 0;
            sBenchmarkPeakUnityMem = 0;
            sBenchmarkHasUnityMem = false;
            sBenchmarkDrawSum = 0;
            sBenchmarkDrawPeak = 0;
            sBenchmarkDrawSamples = 0;
            sBenchmarkBatchSum = 0;
            sBenchmarkBatchPeak = 0;
            sBenchmarkBatchSamples = 0;
            sLatestBenchmarkReport = null;
            OnHeadlessBenchmarkCompleted = null;
            DisposeDetailedSamplers();
            lock (TrendLock)
            {
                Calculator.Reset();
            }
            Volatile.Write(ref sLatestPublished, null);
            sLatestInstantFps = 0f;
            Interlocked.Exchange(ref sTrendVersion, 0);
            sRefreshAccumulator = 0f;
            sStaticDeviceInfoCaptured = false;
            Volatile.Write(ref sCachedSceneName, "未采集");
            Volatile.Write(ref sCachedDeviceModel, "未采集");
            Volatile.Write(ref sCachedOperatingSystem, "未采集");

            if (sDriver != null)
            {
                GameObject go = sDriver.gameObject;
                sDriver = null;
                if (go != null)
                {
                    if (Application.isPlaying) UnityEngine.Object.Destroy(go);
                    else UnityEngine.Object.DestroyImmediate(go);
                }
            }
        }

        private static void StartDetailedSamplers()
        {
            if (sSamplersActive)
            {
                return;
            }

#if UNITY_2020_2_OR_NEWER
            try
            {
                sUnityMemoryRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "Total Used Memory");
                sGcAllocRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame");
                sDrawCallsRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Draw Calls Count");
                sBatchesRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Batches Count");
                sSamplersActive = true;
            }
            catch
            {
                DisposeDetailedSamplers();
            }
#else
            sSamplersActive = false;
#endif
        }

        private static void DisposeDetailedSamplers()
        {
            sSamplersActive = false;
#if UNITY_2020_2_OR_NEWER
            DisposeRecorder(ref sUnityMemoryRecorder);
            DisposeRecorder(ref sGcAllocRecorder);
            DisposeRecorder(ref sDrawCallsRecorder);
            DisposeRecorder(ref sBatchesRecorder);
#endif
        }

#if UNITY_2020_2_OR_NEWER
        private static OptionalMetric ReadRecorderMetric(ProfilerRecorder recorder, bool requirePositiveCount)
        {
            if (!recorder.Valid)
            {
                return OptionalMetric.Unavailable;
            }

            if (requirePositiveCount && recorder.Count <= 0)
            {
                return OptionalMetric.Unavailable;
            }

            return new OptionalMetric(true, recorder.LastValue);
        }

        private static void DisposeRecorder(ref ProfilerRecorder recorder)
        {
            if (recorder.Valid)
            {
                recorder.Dispose();
            }
            recorder = default;
        }
#endif

        private sealed class PerformanceDriver : MonoBehaviour
        {
            private void OnEnable()
            {
                CaptureMainThreadContextMetadata();
                SceneManager.activeSceneChanged += OnActiveSceneChanged;
            }

            private void OnDisable()
            {
                SceneManager.activeSceneChanged -= OnActiveSceneChanged;
            }

            private static void OnActiveSceneChanged(Scene prev, Scene next)
            {
                if (next.IsValid() && !string.IsNullOrEmpty(next.name))
                {
                    Volatile.Write(ref sCachedSceneName, next.name);
                }
            }

            private void Update()
            {
                TickFrameOnMainThread(Time.unscaledDeltaTime);
            }

            private void OnApplicationPause(bool pauseStatus)
            {
                NotifyPauseOrResume();
            }

            private void OnApplicationFocus(bool hasFocus)
            {
                if (hasFocus)
                {
                    NotifyPauseOrResume();
                }
            }

            private void OnApplicationQuit()
            {
                if (ReferenceEquals(sDriver, this))
                {
                    sBenchmarkRunning = false;
                    sBenchmarkHoldingConsumer = false;
                    Interlocked.Exchange(ref sDetailedConsumerCount, 0);
                    DisposeDetailedSamplers();
                }
            }

            private void OnDestroy()
            {
                if (ReferenceEquals(sDriver, this))
                {
                    sDriver = null;
                    sBenchmarkRunning = false;
                    if (sBenchmarkHoldingConsumer)
                    {
                        sBenchmarkHoldingConsumer = false;
                        ReleaseDetailedConsumer();
                    }
                    else if (Volatile.Read(ref sDetailedConsumerCount) <= 0)
                    {
                        DisposeDetailedSamplers();
                    }
                }
            }
        }
    }
}
