using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;

namespace ZM.DebugerKit
{
    /// <summary>
    /// F07 折叠索引键（零字符串拼接分配、消除分隔符歧义）。
    /// </summary>
    internal readonly struct CollapseKey : IEquatable<CollapseKey>
    {
        public readonly LogLevel Level;
        public readonly LogType UnityLogType;
        public readonly string Module;
        public readonly string RawMessage;

        public CollapseKey(LogEventRecord record)
        {
            Level = record.Level;
            UnityLogType = record.UnityLogType;
            Module = record.Module ?? string.Empty;
            RawMessage = record.RawMessage ?? string.Empty;
        }

        public bool Equals(CollapseKey other)
        {
            return Level == other.Level
                && UnityLogType == other.UnityLogType
                && string.Equals(Module, other.Module, StringComparison.Ordinal)
                && string.Equals(RawMessage, other.RawMessage, StringComparison.Ordinal);
        }

        public override bool Equals(object obj) => obj is CollapseKey other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                int h = (int)Level;
                h = (h * 397) ^ (int)UnityLogType;
                h = (h * 397) ^ Module.GetHashCode();
                h = (h * 397) ^ RawMessage.GetHashCode();
                return h;
            }
        }
    }

    /// <summary>
    /// F07 控制台列表单行展示项（支持重复折叠计数与按行渲染缓存，消除 256 上限字典整表清空抖动）。
    /// </summary>
    internal sealed class ViewerDisplayRow
    {
        public LogEventRecord Record;
        public int RepeatCount;
        public CollapseKey Key;

        // 按行绑定的零分配 UI 渲染缓存
        public long CachedMetaSeqId = long.MinValue;
        public string CachedMetaRich;
        public long CachedPreviewSeqId = long.MinValue;
        public int CachedPreviewLayoutKey = -1;
        public string CachedPreviewText;
        public int CachedRepeatCount = -1;
        public int CachedRepeatFontPx = -1;
        public string CachedRepeatText;
        public float CachedRepeatWidth;
    }

    /// <summary>
    /// F07 组合筛选条件（仅影响面板可见性，绝不改写全局日志等级或 Unity Logger）。
    /// </summary>
    internal sealed class ViewerFilterState
    {
        public bool ShowTrace = true;
        public bool ShowDebug = true;
        public bool ShowInfo = true;
        public bool ShowWarning = true;
        public bool ShowError = true;
        public bool ShowFatal = true;
        public string ModuleFilter = string.Empty;
        public string DeveloperFilter = string.Empty;
        public string SearchKeyword = string.Empty;
        public bool CollapseDuplicates = false;

        public bool Matches(LogEventRecord r)
        {
            if (r == null) return false;
            if (!IsLevelAllowed(r.Level, r.UnityLogType)) return false;

            if (!string.IsNullOrEmpty(ModuleFilter) &&
                !string.Equals(r.Module, ModuleFilter, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (!string.IsNullOrEmpty(DeveloperFilter) &&
                !string.Equals(r.Developer, DeveloperFilter, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (!string.IsNullOrEmpty(SearchKeyword))
            {
                string kw = SearchKeyword;
                bool hit = (r.RawMessage != null && r.RawMessage.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0)
                           || (r.Module != null && r.Module.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0)
                           || (r.Developer != null && r.Developer.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0)
                           || (r.StackTrace != null && r.StackTrace.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0);
                if (!hit) return false;
            }

            return true;
        }

        private bool IsLevelAllowed(LogLevel level, LogType unityType)
        {
            if (unityType == LogType.Exception) return ShowFatal || ShowError;
            if (unityType == LogType.Assert) return ShowError;

            switch (level)
            {
                case LogLevel.Trace: return ShowTrace;
                case LogLevel.Debug: return ShowDebug;
                case LogLevel.Info: return ShowInfo;
                case LogLevel.Warning: return ShowWarning;
                case LogLevel.Error: return ShowError;
                case LogLevel.Fatal: return ShowFatal;
                default: return true;
            }
        }
    }

    /// <summary>
    /// F07 有界事件接收、分帧搜索与折叠存储引擎（纯 C# 可离线压测 10 万条瞬时洪峰）。
    /// 默认预算对齐既有标尺：2,048 条 / 2 MiB / 每帧 64 条 / 2 ms 软预算，丢弃汇总计入单帧条数预算。
    /// </summary>
    internal sealed class ViewerLogStore
    {
        internal const int DefaultMaxPendingCount = 2048;
        internal const int DefaultMaxPendingBytes = 2 * 1024 * 1024;
        internal const int DefaultMaxStoredEntries = 2048;
        internal const int DefaultMaxEntriesPerFrame = 64;
        internal const double DefaultFrameBudgetMs = 2.0;
        internal const int DefaultFilterSliceBudget = 256;

        private readonly object mPendingLock = new object();
        private readonly LinkedList<LogEventRecord> mPendingNormal = new LinkedList<LogEventRecord>();
        private readonly LinkedList<LogEventRecord> mPendingHigh = new LinkedList<LogEventRecord>();
        private readonly Queue<LogEventRecord> mInFlight = new Queue<LogEventRecord>();

        private readonly List<LogEventRecord> mStoredRecords = new List<LogEventRecord>();
        private readonly List<ViewerDisplayRow> mDisplayRows = new List<ViewerDisplayRow>();
        private readonly Dictionary<CollapseKey, ViewerDisplayRow> mCollapseIndex = new Dictionary<CollapseKey, ViewerDisplayRow>();
        private readonly HashSet<string> mKnownModules = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> mKnownDevelopers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> mCachedSortedModules = new List<string>();
        private bool mKnownModulesDirty = true;

        private readonly int mMaxPendingCount;
        private readonly int mMaxPendingBytes;
        private readonly int mMaxStoredEntries;
        private readonly int mMaxEntriesPerFrame;
        private readonly double mFrameBudgetMs;

        private int mQueuedBytes;
        private int mInFlightBytes;
        private int mPeakPendingCount;
        private int mPeakPendingBytes;
        private long mTotalDroppedCount;
        private long mTotalDroppedNormal;
        private long mTotalDroppedError;
        private long mPendingDroppedTotal;
        private long mPendingDroppedNormal;
        private long mPendingDroppedError;
        private long mNextSyntheticSeqId;

        private int mFilterCursor;
        private bool mFilterRebuildActive;
        private bool mPauseScroll;
        private int mUnseenWhilePaused;
        private int mCollapsedHiddenCount;
        private int mAppendVersion;
        private int mPendingFrontEvictedRows;
        private int mErrorBadgeCount;
        private int mWarningBadgeCount;
        private int mInfoBadgeCount;
        private int mDebugBadgeCount;
        private int mTraceBadgeCount;

        internal ViewerFilterState Filter { get; } = new ViewerFilterState();
        internal IReadOnlyList<ViewerDisplayRow> DisplayRows => mDisplayRows;
        internal IReadOnlyList<LogEventRecord> StoredRecords => mStoredRecords;
        internal int StoredCount => mStoredRecords.Count;
        internal int DisplayRowCount => mDisplayRows.Count;
        internal int PeakPendingCount => mPeakPendingCount;
        internal int PeakPendingBytes => mPeakPendingBytes;
        internal long TotalDroppedCount => System.Threading.Interlocked.Read(ref mTotalDroppedCount);
        internal long TotalDroppedError => System.Threading.Interlocked.Read(ref mTotalDroppedError);
        internal int ErrorBadgeCount => mErrorBadgeCount;
        internal int WarningBadgeCount => mWarningBadgeCount;
        internal int InfoBadgeCount => mInfoBadgeCount;
        internal int DebugBadgeCount => mDebugBadgeCount;
        internal int TraceBadgeCount => mTraceBadgeCount;
        internal bool IsFilteringInProgress => mFilterRebuildActive;
        internal int UnseenWhilePaused => mUnseenWhilePaused;

        internal bool PauseScroll
        {
            get => mPauseScroll;
            set
            {
                mPauseScroll = value;
                if (!value)
                {
                    mUnseenWhilePaused = 0;
                }
            }
        }

        internal int CollapsedHiddenCount => mCollapsedHiddenCount;
        internal int AppendVersion => mAppendVersion;

        internal int TakeFrontEvictedDisplayRows()
        {
            int count = mPendingFrontEvictedRows;
            mPendingFrontEvictedRows = 0;
            return count;
        }

        internal int PendingTotalCount
        {
            get
            {
                lock (mPendingLock)
                {
                    return mPendingNormal.Count + mPendingHigh.Count + mInFlight.Count;
                }
            }
        }

        internal bool HasPendingWork
        {
            get
            {
                lock (mPendingLock)
                {
                    return mPendingNormal.Count > 0
                           || mPendingHigh.Count > 0
                           || mInFlight.Count > 0
                           || mPendingDroppedTotal > 0;
                }
            }
        }

        internal ViewerLogStore(
            int maxPendingCount = DefaultMaxPendingCount,
            int maxPendingBytes = DefaultMaxPendingBytes,
            int maxStoredEntries = DefaultMaxStoredEntries,
            int maxEntriesPerFrame = DefaultMaxEntriesPerFrame,
            double frameBudgetMs = DefaultFrameBudgetMs)
        {
            mMaxPendingCount = Math.Max(16, maxPendingCount);
            mMaxPendingBytes = Math.Max(16 * 1024, maxPendingBytes);
            mMaxStoredEntries = Math.Max(64, maxStoredEntries);
            mMaxEntriesPerFrame = Math.Max(1, maxEntriesPerFrame);
            mFrameBudgetMs = Math.Max(0.2, frameBudgetMs);
        }

        internal void EnqueueFromAnyThread(LogEventRecord record)
        {
            if (record == null) return;

            int bytes = record.EstimatedBytes;
            bool isHigh = record.IsHighPriority;

            lock (mPendingLock)
            {
                // 腾出足够空间：优先淘汰旧普通日志；全高优先级仍严格有界
                while (mPendingNormal.Count + mPendingHigh.Count + mInFlight.Count >= mMaxPendingCount
                       || mQueuedBytes + mInFlightBytes + bytes > mMaxPendingBytes)
                {
                    if (mPendingNormal.Count > 0)
                    {
                        LogEventRecord victim = mPendingNormal.First.Value;
                        mPendingNormal.RemoveFirst();
                        mQueuedBytes -= victim.EstimatedBytes;
                        RecordDropLocked(isError: false);
                    }
                    else if (isHigh && mPendingHigh.Count > 0)
                    {
                        LogEventRecord victim = mPendingHigh.First.Value;
                        mPendingHigh.RemoveFirst();
                        mQueuedBytes -= victim.EstimatedBytes;
                        RecordDropLocked(isError: true);
                    }
                    else
                    {
                        RecordDropLocked(isError: isHigh);
                        return;
                    }
                }

                if (isHigh) mPendingHigh.AddLast(record);
                else mPendingNormal.AddLast(record);
                mQueuedBytes += bytes;

                int totalCount = mPendingNormal.Count + mPendingHigh.Count + mInFlight.Count;
                int totalBytes = mQueuedBytes + mInFlightBytes;
                if (totalCount > mPeakPendingCount) mPeakPendingCount = totalCount;
                if (totalBytes > mPeakPendingBytes) mPeakPendingBytes = totalBytes;
            }
        }

        /// <summary>
        /// 主线程每帧按条数（<= 64，含丢弃汇总）与耗时软预算（2 ms）消费，并推进分帧筛选切片。
        /// </summary>
        internal int TickMainThreadFrame(int filterSliceBudget = DefaultFilterSliceBudget)
        {
            long startTimestamp = Stopwatch.GetTimestamp();
            double ticksToMs = 1000.0 / Stopwatch.Frequency;
            int processed = 0;

            while (processed < mMaxEntriesPerFrame)
            {
                if (processed > 0 && (Stopwatch.GetTimestamp() - startTimestamp) * ticksToMs >= mFrameBudgetMs)
                {
                    break;
                }

                LogEventRecord next = DequeueOneForMainThread();
                if (next == null)
                {
                    break;
                }

                IngestOnMainThread(next);
                processed++;
            }

            // 丢弃汇总严格计入同一帧条数与耗时预算
            if (processed < mMaxEntriesPerFrame && (processed == 0 || (Stopwatch.GetTimestamp() - startTimestamp) * ticksToMs < mFrameBudgetMs))
            {
                LogEventRecord summary = TryTakePendingDropSummary();
                if (summary != null)
                {
                    IngestOnMainThread(summary);
                    processed++;
                }
            }

            if (mFilterRebuildActive)
            {
                AdvanceFilterRebuildSlice(Math.Max(32, filterSliceBudget));
            }

            return processed;
        }

        internal void MarkFilterDirty()
        {
            mDisplayRows.Clear();
            mCollapseIndex.Clear();
            mCollapsedHiddenCount = 0;
            mPendingFrontEvictedRows = 0;
            mFilterCursor = 0;
            mFilterRebuildActive = true;
        }

        internal void JumpToLatest()
        {
            mPauseScroll = false;
            mUnseenWhilePaused = 0;
        }

        internal void ClearAll()
        {
            lock (mPendingLock)
            {
                mPendingNormal.Clear();
                mPendingHigh.Clear();
                mInFlight.Clear();
                mQueuedBytes = 0;
                mInFlightBytes = 0;
                mPendingDroppedTotal = 0;
                mPendingDroppedNormal = 0;
                mPendingDroppedError = 0;
            }

            mStoredRecords.Clear();
            mDisplayRows.Clear();
            mCollapseIndex.Clear();
            mKnownModules.Clear();
            mCachedSortedModules.Clear();
            mKnownModulesDirty = true;
            mKnownDevelopers.Clear();
            mCollapsedHiddenCount = 0;
            mPendingFrontEvictedRows = 0;
            mErrorBadgeCount = 0;
            mWarningBadgeCount = 0;
            mInfoBadgeCount = 0;
            mDebugBadgeCount = 0;
            mTraceBadgeCount = 0;
            mUnseenWhilePaused = 0;
            mFilterRebuildActive = false;
            mFilterCursor = 0;
        }

        internal IReadOnlyList<string> GetKnownModulesCached()
        {
            if (mKnownModulesDirty)
            {
                mKnownModulesDirty = false;
                mCachedSortedModules.Clear();
                mCachedSortedModules.AddRange(mKnownModules);
                mCachedSortedModules.Sort(StringComparer.OrdinalIgnoreCase);
            }
            return mCachedSortedModules;
        }

        internal List<string> GetKnownModules()
        {
            return new List<string>(GetKnownModulesCached());
        }

        internal List<string> GetKnownDevelopers()
        {
            List<string> list = new List<string>(mKnownDevelopers);
            list.Sort(StringComparer.OrdinalIgnoreCase);
            return list;
        }

        internal List<LogEventRecord> CreateFilteredExportSnapshot()
        {
            // 若分帧重建尚未完成，基于完整 mStoredRecords 立刻生成一致的筛选快照，保证导出完整性
            List<LogEventRecord> snapshot = new List<LogEventRecord>();
            for (int i = 0; i < mStoredRecords.Count; i++)
            {
                LogEventRecord r = mStoredRecords[i];
                if (Filter.Matches(r))
                {
                    snapshot.Add(r);
                }
            }
            return snapshot;
        }

        private LogEventRecord DequeueOneForMainThread()
        {
            lock (mPendingLock)
            {
                if (mInFlight.Count == 0)
                {
                    int batch = Math.Min(mMaxEntriesPerFrame, mPendingNormal.Count + mPendingHigh.Count);
                    for (int i = 0; i < batch; i++)
                    {
                        LogEventRecord item = PopEarliestPendingLocked();
                        if (item == null) break;
                        mInFlight.Enqueue(item);
                        mInFlightBytes += item.EstimatedBytes;
                    }
                }

                if (mInFlight.Count == 0)
                {
                    return null;
                }

                LogEventRecord next = mInFlight.Dequeue();
                mInFlightBytes -= next.EstimatedBytes;
                if (mInFlightBytes < 0) mInFlightBytes = 0;
                return next;
            }
        }

        private LogEventRecord PopEarliestPendingLocked()
        {
            if (mPendingNormal.Count == 0 && mPendingHigh.Count == 0) return null;
            if (mPendingNormal.Count == 0)
            {
                LogEventRecord h = mPendingHigh.First.Value;
                mPendingHigh.RemoveFirst();
                mQueuedBytes -= h.EstimatedBytes;
                return h;
            }
            if (mPendingHigh.Count == 0)
            {
                LogEventRecord n = mPendingNormal.First.Value;
                mPendingNormal.RemoveFirst();
                mQueuedBytes -= n.EstimatedBytes;
                return n;
            }

            if (mPendingHigh.First.Value.SequenceId <= mPendingNormal.First.Value.SequenceId)
            {
                LogEventRecord h = mPendingHigh.First.Value;
                mPendingHigh.RemoveFirst();
                mQueuedBytes -= h.EstimatedBytes;
                return h;
            }

            LogEventRecord n2 = mPendingNormal.First.Value;
            mPendingNormal.RemoveFirst();
            mQueuedBytes -= n2.EstimatedBytes;
            return n2;
        }

        private LogEventRecord TryTakePendingDropSummary()
        {
            long total, normal, err;
            lock (mPendingLock)
            {
                if (mPendingDroppedTotal <= 0)
                {
                    return null;
                }

                total = mPendingDroppedTotal;
                normal = mPendingDroppedNormal;
                err = mPendingDroppedError;
                mPendingDroppedTotal = 0;
                mPendingDroppedNormal = 0;
                mPendingDroppedError = 0;
            }

            string msg = $"[ZMDebugKit] 面板接收队列溢出：丢弃 {total} 条（普通 {normal}，高优先级 {err}）。该计数独立于限频抑制与列表折叠。";
            long syntheticSeqId = System.Threading.Interlocked.Decrement(ref mNextSyntheticSeqId);
            return new LogEventRecord(
                syntheticSeqId,
                DateTime.UtcNow,
                System.Threading.Thread.CurrentThread.ManagedThreadId,
                LogLevel.Warning,
                LogType.Warning,
                string.Empty,
                string.Empty,
                LogColor.None,
                msg,
                msg,
                string.Empty,
                LogEventSource.InternalDiagnostic);
        }

        private void RecordDropLocked(bool isError)
        {
            System.Threading.Interlocked.Increment(ref mTotalDroppedCount);
            mPendingDroppedTotal++;
            if (isError)
            {
                System.Threading.Interlocked.Increment(ref mTotalDroppedError);
                mPendingDroppedError++;
            }
            else
            {
                mTotalDroppedNormal++;
                mPendingDroppedNormal++;
            }
        }

        private void IngestOnMainThread(LogEventRecord record)
        {
            if (mStoredRecords.Count >= mMaxStoredEntries)
            {
                LogEventRecord removed = mStoredRecords[0];
                mStoredRecords.RemoveAt(0);
                AdjustLevelBadgeCount(removed, -1);

                bool wasAlreadyScanned = !mFilterRebuildActive || mFilterCursor > 0;
                if (mFilterRebuildActive && mFilterCursor > 0)
                {
                    mFilterCursor--;
                }

                if (wasAlreadyScanned && mDisplayRows.Count > 0)
                {
                    if (Filter.CollapseDuplicates)
                    {
                        if (Filter.Matches(removed))
                        {
                            CollapseKey key = new CollapseKey(removed);
                            if (mCollapseIndex.TryGetValue(key, out ViewerDisplayRow row))
                            {
                                if (row.RepeatCount > 1)
                                {
                                    row.RepeatCount--;
                                    if (mCollapsedHiddenCount > 0) mCollapsedHiddenCount--;
                                    if (ReferenceEquals(row.Record, removed))
                                    {
                                        // 原显示行指向已淘汰记录但仍有同名副本，触发增量重建刷新最新代表记录
                                        MarkFilterDirty();
                                    }
                                }
                                else
                                {
                                    mCollapseIndex.Remove(key);
                                    int idx = mDisplayRows.IndexOf(row);
                                    if (idx == 0)
                                    {
                                        mPendingFrontEvictedRows++;
                                    }
                                    if (idx >= 0)
                                    {
                                        mDisplayRows.RemoveAt(idx);
                                    }
                                }
                            }
                        }
                    }
                    else if (ReferenceEquals(mDisplayRows[0].Record, removed))
                    {
                        mDisplayRows.RemoveAt(0);
                        mPendingFrontEvictedRows++;
                    }
                }
            }

            mStoredRecords.Add(record);
            AdjustLevelBadgeCount(record, +1);

            if (!string.IsNullOrEmpty(record.Module) && mKnownModules.Add(record.Module))
            {
                mKnownModulesDirty = true;
            }
            if (!string.IsNullOrEmpty(record.Developer)) mKnownDevelopers.Add(record.Developer);

            bool matches = Filter.Matches(record);
            if (matches)
            {
                if (mPauseScroll)
                {
                    mUnseenWhilePaused++;
                }

                if (!mFilterRebuildActive)
                {
                    AppendToDisplay(record);
                }
            }
        }

        private void AdvanceFilterRebuildSlice(int sliceBudget)
        {
            int processed = 0;
            while (mFilterCursor < mStoredRecords.Count && processed < sliceBudget)
            {
                LogEventRecord r = mStoredRecords[mFilterCursor++];
                if (Filter.Matches(r))
                {
                    AppendToDisplay(r);
                }
                processed++;
            }

            if (mFilterCursor >= mStoredRecords.Count)
            {
                mFilterRebuildActive = false;
            }
        }

        private void AppendToDisplay(LogEventRecord record)
        {
            mAppendVersion++;
            if (Filter.CollapseDuplicates)
            {
                CollapseKey key = new CollapseKey(record);
                if (mCollapseIndex.TryGetValue(key, out ViewerDisplayRow existing))
                {
                    existing.RepeatCount++;
                    existing.Record = record;
                    mCollapsedHiddenCount++;
                    return;
                }

                ViewerDisplayRow collapsedRow = new ViewerDisplayRow
                {
                    Record = record,
                    RepeatCount = 1,
                    Key = key
                };
                mCollapseIndex[key] = collapsedRow;
                mDisplayRows.Add(collapsedRow);
                return;
            }

            mDisplayRows.Add(new ViewerDisplayRow
            {
                Record = record,
                RepeatCount = 1
            });
        }

        private void AdjustLevelBadgeCount(LogEventRecord record, int delta)
        {
            if (record == null) return;
            if (record.IsHighPriority)
            {
                mErrorBadgeCount = Math.Max(0, mErrorBadgeCount + delta);
            }
            else if (record.Level == LogLevel.Warning)
            {
                mWarningBadgeCount = Math.Max(0, mWarningBadgeCount + delta);
            }
            else if (record.Level == LogLevel.Info)
            {
                mInfoBadgeCount = Math.Max(0, mInfoBadgeCount + delta);
            }
            else if (record.Level == LogLevel.Debug)
            {
                mDebugBadgeCount = Math.Max(0, mDebugBadgeCount + delta);
            }
            else if (record.Level == LogLevel.Trace)
            {
                mTraceBadgeCount = Math.Max(0, mTraceBadgeCount + delta);
            }
        }
    }
}
