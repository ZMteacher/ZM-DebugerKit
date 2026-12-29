using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace ZM.DebugerKit
{
    internal enum RateLimitStrategy : byte
    {
        Once = 0,
        Interval = 1,
        Limited = 2
    }

    /// <summary>
    /// F03 日志限频、去重与可选重复错误窗口汇总引擎。
    /// 采用单调时钟（不受 Time.timeScale / 暂停影响），有界 LRU 状态键（默认 2,048），线程安全。
    /// 调用路径仅做内部 64 位哈希识别，绝不落盘或打印本地绝对路径。
    /// </summary>
    internal static class LogRateLimiter
    {
        internal const int DefaultMaxStateKeys = 2048;
        internal const int DefaultMaxDuplicateSummaryKeys = 256;
        internal const double InvalidIntervalFallbackSeconds = 1.0;

        private readonly struct RateKey : IEquatable<RateKey>
        {
            public readonly int SessionId;
            public readonly RateLimitStrategy Strategy;
            public readonly LogLevel Level;
            public readonly string Module;
            public readonly ulong CallerPathHash;
            public readonly int LineNumber;
            public readonly string ExplicitKey;

            public RateKey(
                int sessionId,
                RateLimitStrategy strategy,
                LogLevel level,
                string module,
                ulong callerPathHash,
                int lineNumber,
                string explicitKey)
            {
                SessionId = sessionId;
                Strategy = strategy;
                Level = level;
                Module = module ?? string.Empty;
                CallerPathHash = callerPathHash;
                LineNumber = lineNumber;
                ExplicitKey = explicitKey ?? string.Empty;
            }

            public bool Equals(RateKey other)
            {
                return SessionId == other.SessionId
                       && Strategy == other.Strategy
                       && Level == other.Level
                       && CallerPathHash == other.CallerPathHash
                       && LineNumber == other.LineNumber
                       && string.Equals(Module, other.Module, StringComparison.Ordinal)
                       && string.Equals(ExplicitKey, other.ExplicitKey, StringComparison.Ordinal);
            }

            public override bool Equals(object obj) => obj is RateKey other && Equals(other);

            public override int GetHashCode()
            {
                unchecked
                {
                    int hash = SessionId;
                    hash = (hash * 397) ^ (int)Strategy;
                    hash = (hash * 397) ^ (int)Level;
                    hash = (hash * 397) ^ Module.GetHashCode();
                    hash = (hash * 397) ^ CallerPathHash.GetHashCode();
                    hash = (hash * 397) ^ LineNumber;
                    hash = (hash * 397) ^ ExplicitKey.GetHashCode();
                    return hash;
                }
            }
        }

        private sealed class RateState
        {
            public RateKey Key;
            public int EmittedCount;
            public int SuppressedSinceLastEmit;
            public double LastEmitSeconds;
            public LinkedListNode<RateState> LruNode;
        }

        private sealed class DuplicateErrorBucket
        {
            public string Signature;
            public string Module;
            public LogLevel Level;
            public string SampleMessage;
            public double WindowStartSeconds;
            public double WindowDurationSeconds;
            public int SuppressedCount;
            public LinkedListNode<DuplicateErrorBucket> LruNode;
        }

        private static readonly object SyncRoot = new object();
        private static readonly Dictionary<RateKey, RateState> States = new Dictionary<RateKey, RateState>();
        private static readonly LinkedList<RateState> LruOrder = new LinkedList<RateState>();

        private static readonly Dictionary<string, DuplicateErrorBucket> DuplicateBuckets =
            new Dictionary<string, DuplicateErrorBucket>(StringComparer.Ordinal);
        private static readonly LinkedList<DuplicateErrorBucket> DuplicateLru = new LinkedList<DuplicateErrorBucket>();

        private static int sMaxStateKeys = DefaultMaxStateKeys;
        private static long sTotalSuppressedCount;
        private static long sDuplicateErrorSuppressedCount;
        private static Func<double> sMonotonicSecondsProvider = DefaultMonotonicSeconds;

        internal static Func<double> MonotonicSecondsProvider
        {
            get => sMonotonicSecondsProvider;
            set => sMonotonicSecondsProvider = value ?? DefaultMonotonicSeconds;
        }

        internal static int MaxStateKeys
        {
            get
            {
                lock (SyncRoot) return sMaxStateKeys;
            }
            set
            {
                lock (SyncRoot)
                {
                    sMaxStateKeys = Math.Max(8, value);
                    TrimStatesLocked();
                }
            }
        }

        internal static int ActiveStateKeyCount
        {
            get
            {
                lock (SyncRoot) return States.Count;
            }
        }

        /// <summary>
        /// 因限频或重复错误汇总而被抑制的总条数（严格区别于文件队列与面板缓存的溢出丢弃数）。
        /// </summary>
        internal static long TotalSuppressedCount => Interlocked.Read(ref sTotalSuppressedCount);
        internal static long DuplicateErrorSuppressedCount => Interlocked.Read(ref sDuplicateErrorSuppressedCount);

        internal static void ResetSession()
        {
            lock (SyncRoot)
            {
                States.Clear();
                LruOrder.Clear();
                DuplicateBuckets.Clear();
                DuplicateLru.Clear();
                sMaxStateKeys = DefaultMaxStateKeys;
                Interlocked.Exchange(ref sTotalSuppressedCount, 0);
                Interlocked.Exchange(ref sDuplicateErrorSuppressedCount, 0);
            }
        }

        internal static bool TryAcquireOnce(
            LogLevel level,
            string module,
            string callerFilePath,
            int callerLineNumber,
            string explicitKey)
        {
            RateKey key = BuildKey(RateLimitStrategy.Once, level, module, callerFilePath, callerLineNumber, explicitKey);
            lock (SyncRoot)
            {
                if (States.TryGetValue(key, out RateState state))
                {
                    TouchStateLocked(state);
                    state.SuppressedSinceLastEmit++;
                    Interlocked.Increment(ref sTotalSuppressedCount);
                    return false;
                }

                state = CreateStateLocked(key);
                state.EmittedCount = 1;
                state.LastEmitSeconds = sMonotonicSecondsProvider();
                return true;
            }
        }

        internal static bool TryAcquireInterval(
            float intervalSeconds,
            LogLevel level,
            string module,
            string callerFilePath,
            int callerLineNumber,
            string explicitKey,
            out int suppressedSinceLastEmit)
        {
            suppressedSinceLastEmit = 0;
            bool infiniteInterval = float.IsPositiveInfinity(intervalSeconds);
            double effectiveInterval = infiniteInterval
                ? double.PositiveInfinity
                : (float.IsNaN(intervalSeconds) || float.IsNegativeInfinity(intervalSeconds) || intervalSeconds <= 0f
                    ? InvalidIntervalFallbackSeconds
                    : intervalSeconds);

            RateKey key = BuildKey(RateLimitStrategy.Interval, level, module, callerFilePath, callerLineNumber, explicitKey);
            double now = sMonotonicSecondsProvider();

            lock (SyncRoot)
            {
                if (!States.TryGetValue(key, out RateState state))
                {
                    state = CreateStateLocked(key);
                    state.EmittedCount = 1;
                    state.LastEmitSeconds = now;
                    return true;
                }

                TouchStateLocked(state);

                if (infiniteInterval || now - state.LastEmitSeconds < effectiveInterval)
                {
                    state.SuppressedSinceLastEmit++;
                    Interlocked.Increment(ref sTotalSuppressedCount);
                    return false;
                }

                suppressedSinceLastEmit = state.SuppressedSinceLastEmit;
                state.SuppressedSinceLastEmit = 0;
                state.EmittedCount++;
                state.LastEmitSeconds = now;
                return true;
            }
        }

        internal static bool TryAcquireLimited(
            int maxCount,
            LogLevel level,
            string module,
            string callerFilePath,
            int callerLineNumber,
            string explicitKey)
        {
            if (maxCount <= 0)
            {
                Interlocked.Increment(ref sTotalSuppressedCount);
                return false;
            }

            RateKey key = BuildKey(RateLimitStrategy.Limited, level, module, callerFilePath, callerLineNumber, explicitKey);
            lock (SyncRoot)
            {
                if (!States.TryGetValue(key, out RateState state))
                {
                    state = CreateStateLocked(key);
                    state.EmittedCount = 1;
                    state.LastEmitSeconds = sMonotonicSecondsProvider();
                    return true;
                }

                TouchStateLocked(state);
                if (state.EmittedCount >= maxCount)
                {
                    state.SuppressedSinceLastEmit++;
                    Interlocked.Increment(ref sTotalSuppressedCount);
                    return false;
                }

                state.EmittedCount++;
                state.LastEmitSeconds = sMonotonicSecondsProvider();
                return true;
            }
        }

        /// <summary>
        /// 可选重复错误窗口汇总：保留首条、累计被抑制数，窗口结束或会话结束时输出一次汇总且绝不重入自身。
        /// 返回 true 表示本条应正常输出；若上一窗口刚结束，expiredSummary 返回待输出的汇总文案。
        /// </summary>
        internal static bool EvaluateDuplicateErrorSummary(
            LogLevel level,
            string module,
            string rawMessage,
            float windowSeconds,
            out string expiredSummary)
        {
            expiredSummary = null;
            if (level < LogLevel.Error)
            {
                return true;
            }

            double safeWindow = float.IsNaN(windowSeconds) || float.IsInfinity(windowSeconds) || windowSeconds <= 0f
                ? 5.0
                : windowSeconds;

            string safeModule = module ?? string.Empty;
            string safeRaw = rawMessage ?? string.Empty;
            string signature = ((int)level).ToString() + "|" + safeModule + "|" + ComputeFnv1a64(safeRaw).ToString("X16") + "|" + safeRaw.Length;
            double now = sMonotonicSecondsProvider();

            lock (SyncRoot)
            {
                if (DuplicateBuckets.TryGetValue(signature, out DuplicateErrorBucket bucket))
                {
                    DuplicateLru.Remove(bucket.LruNode);
                    DuplicateLru.AddLast(bucket.LruNode);

                    if (now - bucket.WindowStartSeconds < bucket.WindowDurationSeconds)
                    {
                        bucket.SuppressedCount++;
                        Interlocked.Increment(ref sTotalSuppressedCount);
                        Interlocked.Increment(ref sDuplicateErrorSuppressedCount);
                        return false;
                    }

                    if (bucket.SuppressedCount > 0)
                    {
                        expiredSummary = FormatDuplicateSummary(bucket, now - bucket.WindowStartSeconds);
                        bucket.SuppressedCount = 0;
                    }

                    bucket.WindowStartSeconds = now;
                    bucket.WindowDurationSeconds = safeWindow;
                    bucket.SampleMessage = TruncateSample(safeRaw);
                    return true;
                }

                if (DuplicateBuckets.Count >= DefaultMaxDuplicateSummaryKeys && DuplicateLru.First != null)
                {
                    DuplicateErrorBucket evicted = DuplicateLru.First.Value;
                    DuplicateLru.RemoveFirst();
                    DuplicateBuckets.Remove(evicted.Signature);
                }

                DuplicateErrorBucket created = new DuplicateErrorBucket
                {
                    Signature = signature,
                    Module = safeModule,
                    Level = level,
                    SampleMessage = TruncateSample(safeRaw),
                    WindowStartSeconds = now,
                    WindowDurationSeconds = safeWindow,
                    SuppressedCount = 0
                };
                created.LruNode = DuplicateLru.AddLast(created);
                DuplicateBuckets[signature] = created;
                return true;
            }
        }

        internal static List<string> FlushPendingDuplicateSummaries(bool onlyExpired)
        {
            List<string> summaries = null;
            double now = sMonotonicSecondsProvider();

            lock (SyncRoot)
            {
                if (DuplicateBuckets.Count == 0)
                {
                    return summaries;
                }

                List<string> toRemove = null;
                foreach (KeyValuePair<string, DuplicateErrorBucket> pair in DuplicateBuckets)
                {
                    DuplicateErrorBucket bucket = pair.Value;
                    double elapsed = Math.Max(0.0, now - bucket.WindowStartSeconds);
                    if (onlyExpired && elapsed < bucket.WindowDurationSeconds)
                    {
                        continue;
                    }

                    if (bucket.SuppressedCount > 0)
                    {
                        if (summaries == null) summaries = new List<string>();
                        summaries.Add(FormatDuplicateSummary(bucket, elapsed));
                        bucket.SuppressedCount = 0;
                    }

                    if (!onlyExpired || elapsed >= bucket.WindowDurationSeconds)
                    {
                        if (toRemove == null) toRemove = new List<string>();
                        toRemove.Add(pair.Key);
                    }
                }

                if (toRemove != null)
                {
                    for (int i = 0; i < toRemove.Count; i++)
                    {
                        if (DuplicateBuckets.TryGetValue(toRemove[i], out DuplicateErrorBucket b))
                        {
                            DuplicateLru.Remove(b.LruNode);
                            DuplicateBuckets.Remove(toRemove[i]);
                        }
                    }
                }
            }

            return summaries;
        }

        private static RateKey BuildKey(
            RateLimitStrategy strategy,
            LogLevel level,
            string module,
            string callerFilePath,
            int callerLineNumber,
            string explicitKey)
        {
            bool hasExplicit = !string.IsNullOrEmpty(explicitKey);
            ulong pathHash = hasExplicit ? 0UL : ComputeFnv1a64(callerFilePath ?? string.Empty);
            int line = hasExplicit ? 0 : callerLineNumber;
            return new RateKey(
                LogEventHub.CurrentSessionId,
                strategy,
                level,
                module ?? string.Empty,
                pathHash,
                line,
                hasExplicit ? explicitKey : string.Empty);
        }

        private static RateState CreateStateLocked(RateKey key)
        {
            RateState state = new RateState { Key = key };
            state.LruNode = LruOrder.AddLast(state);
            States[key] = state;
            TrimStatesLocked();
            return state;
        }

        private static void TouchStateLocked(RateState state)
        {
            LruOrder.Remove(state.LruNode);
            LruOrder.AddLast(state.LruNode);
        }

        private static void TrimStatesLocked()
        {
            while (States.Count > sMaxStateKeys && LruOrder.First != null)
            {
                RateState oldest = LruOrder.First.Value;
                LruOrder.RemoveFirst();
                States.Remove(oldest.Key);
            }
        }

        private static string FormatDuplicateSummary(DuplicateErrorBucket bucket, double elapsedSeconds)
        {
            string modPart = string.IsNullOrEmpty(bucket.Module) ? string.Empty : $"[{bucket.Module}] ";
            return $"[ZMDebugKit] 重复错误汇总：{modPart}\"{bucket.SampleMessage}\" 在 {elapsedSeconds:F1}s 内共抑制 {bucket.SuppressedCount} 条重复 {bucket.Level} 日志。";
        }

        private static string TruncateSample(string text)
        {
            if (string.IsNullOrEmpty(text) || text.Length <= 120)
            {
                return text ?? string.Empty;
            }

            return text.Substring(0, 120) + "...";
        }

        internal static ulong ComputeFnv1a64(string text)
        {
            const ulong offsetBasis = 14695981039346656037UL;
            const ulong prime = 1099511628211UL;
            ulong hash = offsetBasis;
            if (!string.IsNullOrEmpty(text))
            {
                for (int i = 0; i < text.Length; i++)
                {
                    hash ^= text[i];
                    hash *= prime;
                }
            }
            return hash;
        }

        private static double DefaultMonotonicSeconds()
        {
            return Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
        }
    }
}
