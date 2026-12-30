using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace ZM.DebugerKit
{
    /// <summary>
    /// F04 单项代码耗时统计只读快照（P95 按需计算，写入路径零排序）。
    /// </summary>
    public sealed class TimingStatSnapshot
    {
        public string Name { get; }
        public long Count { get; }
        public double TotalMs { get; }
        public double AverageMs => Count > 0 ? TotalMs / Count : 0.0;
        public double MinMs { get; }
        public double MaxMs { get; }
        public double P95Ms { get; }
        public int WindowSampleCount { get; }
        public int WindowCapacity { get; }

        public TimingStatSnapshot(
            string name,
            long count,
            double totalMs,
            double minMs,
            double maxMs,
            double p95Ms,
            int windowSampleCount,
            int windowCapacity)
        {
            Name = name;
            Count = count;
            TotalMs = totalMs;
            MinMs = minMs;
            MaxMs = maxMs;
            P95Ms = p95Ms;
            WindowSampleCount = windowSampleCount;
            WindowCapacity = windowCapacity;
        }
    }

    /// <summary>
    /// F04 轻量值类型计时作用域，配合 using 使用零装箱分配。
    /// 关宏或运行时关闭时为默认空值，重复 Dispose 或对 default 调用均安全无副作用。
    /// </summary>
    public struct LogMeasureScope : IDisposable
    {
        private string mName;
        private double mThresholdMs;
        private long mStartTimestamp;
        private int mSessionId;
        private bool mActive;

        internal LogMeasureScope(string name, double thresholdMs, long startTimestamp, int sessionId)
        {
            mName = name;
            mThresholdMs = thresholdMs;
            mStartTimestamp = startTimestamp;
            mSessionId = sessionId;
            mActive = true;
        }

        public void Dispose()
        {
            if (!mActive)
            {
                return;
            }

            mActive = false;
            try
            {
                if (mSessionId != LogEventHub.CurrentSessionId)
                {
                    return;
                }

                long endTimestamp = CodeTimingTracker.GetTimestamp();
                double elapsedMs = CodeTimingTracker.ComputeElapsedMs(mStartTimestamp, endTimestamp);
                CodeTimingTracker.CompleteMeasurement(mName, elapsedMs, mThresholdMs);
            }
            catch
            {
                // 计时器失败绝不掩盖业务异常
            }
        }
    }

    /// <summary>
    /// F04 代码耗时统计引擎：每名称保留最近 256 样本环形窗、限制名称总量、查询时延迟计算 P95。
    /// </summary>
    internal static class CodeTimingTracker
    {
        internal const int DefaultWindowSize = 256;
        internal const int DefaultMaxTrackedNames = 512;
        internal const string TimingModuleName = "Timing";

        private sealed class TimingBucket
        {
            public readonly string Name;
            public readonly double[] Samples = new double[DefaultWindowSize];
            public long Count;
            public double TotalMs;
            public double MinMs = double.MaxValue;
            public double MaxMs;
            public int SampleCount;
            public int NextIndex;

            public TimingBucket(string name)
            {
                Name = name;
            }

            public void AddSample(double elapsedMs)
            {
                if (elapsedMs < 0.0 || double.IsNaN(elapsedMs) || double.IsInfinity(elapsedMs))
                {
                    elapsedMs = 0.0;
                }

                Count++;
                TotalMs += elapsedMs;
                if (elapsedMs < MinMs) MinMs = elapsedMs;
                if (elapsedMs > MaxMs) MaxMs = elapsedMs;

                Samples[NextIndex] = elapsedMs;
                NextIndex = (NextIndex + 1) % DefaultWindowSize;
                if (SampleCount < DefaultWindowSize)
                {
                    SampleCount++;
                }
            }

            public TimingStatSnapshot BuildSnapshotLocked(double[] sortScratch)
            {
                double p95 = 0.0;
                if (SampleCount > 0)
                {
                    Array.Copy(Samples, 0, sortScratch, 0, SampleCount);
                    Array.Sort(sortScratch, 0, SampleCount);
                    // 最近窗口 P95：向上取整第 95% 位置（1-based index = ceil(0.95 * N)）
                    int rank = (int)Math.Ceiling(0.95 * SampleCount);
                    int idx = Math.Max(0, Math.Min(SampleCount - 1, rank - 1));
                    p95 = sortScratch[idx];
                }

                return new TimingStatSnapshot(
                    Name,
                    Count,
                    TotalMs,
                    Count > 0 ? MinMs : 0.0,
                    MaxMs,
                    p95,
                    SampleCount,
                    DefaultWindowSize);
            }
        }

        private static readonly object SyncRoot = new object();
        private static readonly Dictionary<string, TimingBucket> Buckets =
            new Dictionary<string, TimingBucket>(StringComparer.Ordinal);
        private static readonly double[] SortScratch = new double[DefaultWindowSize];

        private static int sMaxTrackedNames = DefaultMaxTrackedNames;
        private static int sMutationVersion;
        private static Func<long> sTimestampProvider;
        private static double sTicksToMs = 1000.0 / Stopwatch.Frequency;

        internal static int MutationVersion => System.Threading.Volatile.Read(ref sMutationVersion);

        internal static Func<long> TimestampProvider
        {
            get => sTimestampProvider ?? Stopwatch.GetTimestamp;
            set => sTimestampProvider = ReferenceEquals(value, (Func<long>)Stopwatch.GetTimestamp) ? null : value;
        }

        internal static double TicksToMs
        {
            get => sTicksToMs;
            set => sTicksToMs = value > 0.0 ? value : (1000.0 / Stopwatch.Frequency);
        }

        internal static int MaxTrackedNames
        {
            get
            {
                lock (SyncRoot) return sMaxTrackedNames;
            }
            set
            {
                lock (SyncRoot) sMaxTrackedNames = Math.Max(4, value);
            }
        }

        internal static long GetTimestamp()
        {
            Func<long> custom = sTimestampProvider;
            return custom != null ? custom() : Stopwatch.GetTimestamp();
        }

        internal static double ComputeElapsedMs(long startTimestamp, long endTimestamp)
        {
            long delta = endTimestamp - startTimestamp;
            return delta <= 0 ? 0.0 : delta * sTicksToMs;
        }

        internal static void ResetSession()
        {
            lock (SyncRoot)
            {
                Buckets.Clear();
                sMaxTrackedNames = DefaultMaxTrackedNames;
                System.Threading.Interlocked.Increment(ref sMutationVersion);
            }
        }

        internal static void Clear()
        {
            lock (SyncRoot)
            {
                Buckets.Clear();
                System.Threading.Interlocked.Increment(ref sMutationVersion);
            }
        }

        internal static void CompleteMeasurement(string name, double elapsedMs, double thresholdMs)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return;
            }

            RecordSample(name, elapsedMs);

            if (thresholdMs < 0.0)
            {
                if (LogFilterRegistry.ShouldEmit(LogLevel.Info, TimingModuleName))
                {
                    Debuger.EmitRawAfterFilter(LogLevel.Info, LogColor.None, TimingModuleName, $"{name}: {elapsedMs:F2} ms");
                }
            }
            else if (elapsedMs > thresholdMs)
            {
                if (LogFilterRegistry.ShouldEmit(LogLevel.Warning, TimingModuleName))
                {
                    Debuger.EmitRawAfterFilter(
                        LogLevel.Warning,
                        LogColor.None,
                        TimingModuleName,
                        $"{name} 耗时过长: {elapsedMs:F2} ms (阈值 {thresholdMs:F2} ms)");
                }
            }
        }

        private static string NormalizeName(string name)
        {
            int len = name.Length;
            if (len > 0 && len <= 96 && !char.IsWhiteSpace(name[0]) && !char.IsWhiteSpace(name[len - 1]))
            {
                return name;
            }

            string normalized = name.Trim();
            if (normalized.Length > 96)
            {
                normalized = normalized.Substring(0, 96).TrimEnd();
            }
            return normalized;
        }

        internal static void RecordSample(string name, double elapsedMs)
        {
            string normalized = NormalizeName(name);
            if (normalized.Length == 0)
            {
                return;
            }

            lock (SyncRoot)
            {
                if (!Buckets.TryGetValue(normalized, out TimingBucket bucket))
                {
                    if (Buckets.Count >= sMaxTrackedNames)
                    {
                        return;
                    }

                    bucket = new TimingBucket(normalized);
                    Buckets[normalized] = bucket;
                }

                bucket.AddSample(elapsedMs);
                System.Threading.Volatile.Write(ref sMutationVersion, sMutationVersion + 1);
            }
        }

        internal static TimingStatSnapshot GetStats(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return null;
            }

            string normalized = NormalizeName(name);
            lock (SyncRoot)
            {
                return Buckets.TryGetValue(normalized, out TimingBucket bucket) ? bucket.BuildSnapshotLocked(SortScratch) : null;
            }
        }

        internal static List<TimingStatSnapshot> GetAllStats()
        {
            List<TimingStatSnapshot> results;
            lock (SyncRoot)
            {
                results = new List<TimingStatSnapshot>(Buckets.Count);
                foreach (TimingBucket bucket in Buckets.Values)
                {
                    results.Add(bucket.BuildSnapshotLocked(SortScratch));
                }
            }

            // 默认按 P95 降序、再按 MaxMs 降序，便于 F05/F07 直接展示慢调用排名
            results.Sort((a, b) =>
            {
                int cmp = b.P95Ms.CompareTo(a.P95Ms);
                return cmp != 0 ? cmp : b.MaxMs.CompareTo(a.MaxMs);
            });
            return results;
        }
    }
}
