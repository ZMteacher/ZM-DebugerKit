using System;
using System.Collections.Generic;
using UnityEngine;

namespace ZM.DebugerKit
{
    /// <summary>
    /// 丢弃日志分级别统计快照。
    /// </summary>
    internal struct DroppedLogSnapshot
    {
        public long Log;
        public long Warning;
        public long Error;
        public long Assert;
        public long Exception;

        public long Total => Log + Warning + Error + Assert + Exception;
    }

    /// <summary>
    /// 有界双优先级日志队列：按条数与估算字节同时限流，饱和时优先保留 Error/Exception/Assert 并按序消费。
    /// </summary>
    internal sealed class BoundedLogQueue
    {
        private struct QueuedEntry
        {
            public long Sequence;
            public LogData Data;
            public int EstimatedBytes;
        }

        private readonly object mLock = new object();
        private readonly Queue<QueuedEntry> mHighPriorityQueue = new Queue<QueuedEntry>();
        private readonly Queue<QueuedEntry> mNormalPriorityQueue = new Queue<QueuedEntry>();
        private readonly int mMaxQueueCount;
        private readonly int mMaxQueueBytes;

        private long mNextSequence;
        private int mQueuedCount;
        private int mInFlightCount;
        private long mQueuedBytes;
        private long mNormalQueuedBytes;
        private long mInFlightBytes;
        private int mPeakQueueCount;
        private long mPeakQueueBytes;

        private long mPendingDroppedLog;
        private long mPendingDroppedWarning;
        private long mPendingDroppedError;
        private long mPendingDroppedAssert;
        private long mPendingDroppedException;

        private long mTotalDroppedLog;
        private long mTotalDroppedWarning;
        private long mTotalDroppedError;
        private long mTotalDroppedAssert;
        private long mTotalDroppedException;

        private volatile bool mAccepting = true;

        internal BoundedLogQueue(int maxQueueCount, int maxQueueBytes)
        {
            mMaxQueueCount = Math.Max(1, maxQueueCount);
            mMaxQueueBytes = Math.Max(256, maxQueueBytes);
        }

        internal bool IsAccepting => mAccepting;

        internal int QueuedCount
        {
            get { lock (mLock) { return mQueuedCount; } }
        }

        internal int PendingUnwrittenCount
        {
            get { lock (mLock) { return mQueuedCount + mInFlightCount; } }
        }

        internal long QueuedBytes
        {
            get { lock (mLock) { return mQueuedBytes; } }
        }

        internal long PendingUnwrittenBytes
        {
            get { lock (mLock) { return mQueuedBytes + mInFlightBytes; } }
        }

        internal int PeakQueueCount
        {
            get { lock (mLock) { return mPeakQueueCount; } }
        }

        internal long PeakQueueBytes
        {
            get { lock (mLock) { return mPeakQueueBytes; } }
        }

        internal long TotalDroppedCount
        {
            get
            {
                lock (mLock)
                {
                    return mTotalDroppedLog + mTotalDroppedWarning + mTotalDroppedError + mTotalDroppedAssert + mTotalDroppedException;
                }
            }
        }

        internal long TotalDroppedLog { get { lock (mLock) { return mTotalDroppedLog; } } }
        internal long TotalDroppedWarning { get { lock (mLock) { return mTotalDroppedWarning; } } }
        internal long TotalDroppedError { get { lock (mLock) { return mTotalDroppedError; } } }
        internal long TotalDroppedAssert { get { lock (mLock) { return mTotalDroppedAssert; } } }
        internal long TotalDroppedException { get { lock (mLock) { return mTotalDroppedException; } } }

        internal bool IsEmpty
        {
            get { lock (mLock) { return mQueuedCount == 0; } }
        }

        internal bool HasPendingDrops
        {
            get
            {
                lock (mLock)
                {
                    return (mPendingDroppedLog + mPendingDroppedWarning + mPendingDroppedError + mPendingDroppedAssert + mPendingDroppedException) > 0;
                }
            }
        }

        internal void StopAccepting()
        {
            lock (mLock)
            {
                mAccepting = false;
            }
        }

        internal bool TryEnqueue(LogData prepared, int estimatedBytes)
        {
            if (prepared == null || !mAccepting)
            {
                return false;
            }

            int safeBytes = Math.Max(0, estimatedBytes);
            bool isHighPriority = IsHighPriority(prepared.type);

            lock (mLock)
            {
                if (!mAccepting)
                {
                    return false;
                }

                if (!EnsureCapacityLocked(isHighPriority, safeBytes))
                {
                    RecordDropLocked(prepared.type);
                    return false;
                }

                QueuedEntry entry = new QueuedEntry
                {
                    Sequence = ++mNextSequence,
                    Data = prepared,
                    EstimatedBytes = safeBytes
                };

                if (isHighPriority)
                {
                    mHighPriorityQueue.Enqueue(entry);
                }
                else
                {
                    mNormalPriorityQueue.Enqueue(entry);
                    mNormalQueuedBytes += safeBytes;
                }

                mQueuedCount++;
                mQueuedBytes += safeBytes;
                int totalCount = mQueuedCount + mInFlightCount;
                long totalBytes = mQueuedBytes + mInFlightBytes;
                if (totalCount > mPeakQueueCount)
                {
                    mPeakQueueCount = totalCount;
                }
                if (totalBytes > mPeakQueueBytes)
                {
                    mPeakQueueBytes = totalBytes;
                }

                return true;
            }
        }

        internal bool TryDequeueBatch(List<LogData> destination, int maxBatchSize)
        {
            return TryDequeueBatch(destination, null, maxBatchSize);
        }

        internal bool TryDequeueBatch(List<LogData> destination, List<int> destinationBytes, int maxBatchSize)
        {
            if (destination == null || maxBatchSize <= 0)
            {
                return false;
            }

            destination.Clear();
            destinationBytes?.Clear();
            lock (mLock)
            {
                while (destination.Count < maxBatchSize && mQueuedCount > 0)
                {
                    bool hasHigh = mHighPriorityQueue.Count > 0;
                    bool hasNormal = mNormalPriorityQueue.Count > 0;
                    if (!hasHigh && !hasNormal)
                    {
                        break;
                    }

                    QueuedEntry next;
                    if (hasHigh && (!hasNormal || mHighPriorityQueue.Peek().Sequence < mNormalPriorityQueue.Peek().Sequence))
                    {
                        next = mHighPriorityQueue.Dequeue();
                    }
                    else
                    {
                        next = mNormalPriorityQueue.Dequeue();
                        mNormalQueuedBytes = Math.Max(0, mNormalQueuedBytes - next.EstimatedBytes);
                    }

                    mQueuedCount--;
                    mQueuedBytes = Math.Max(0, mQueuedBytes - next.EstimatedBytes);
                    mInFlightCount++;
                    mInFlightBytes += next.EstimatedBytes;
                    destination.Add(next.Data);
                    destinationBytes?.Add(next.EstimatedBytes);
                }
            }

            return destination.Count > 0;
        }

        internal void MarkInFlightCompleted(int count, long completedBytes = 0)
        {
            if (count <= 0 && completedBytes <= 0)
            {
                return;
            }

            lock (mLock)
            {
                if (count > 0)
                {
                    mInFlightCount = Math.Max(0, mInFlightCount - count);
                }
                if (completedBytes > 0)
                {
                    mInFlightBytes = Math.Max(0, mInFlightBytes - completedBytes);
                }
                if (mInFlightCount == 0)
                {
                    mInFlightBytes = 0;
                }
            }
        }

        internal void ClearPendingAndResetInFlight()
        {
            lock (mLock)
            {
                mHighPriorityQueue.Clear();
                mNormalPriorityQueue.Clear();
                mQueuedCount = 0;
                mQueuedBytes = 0;
                mNormalQueuedBytes = 0;
                mInFlightCount = 0;
                mInFlightBytes = 0;
            }
        }

        internal bool TryConsumePendingDrops(bool force, out DroppedLogSnapshot snapshot)
        {
            lock (mLock)
            {
                long totalPending = mPendingDroppedLog + mPendingDroppedWarning + mPendingDroppedError + mPendingDroppedAssert + mPendingDroppedException;
                if (totalPending == 0 || (!force && mQueuedCount >= mMaxQueueCount))
                {
                    snapshot = default;
                    return false;
                }

                snapshot = new DroppedLogSnapshot
                {
                    Log = mPendingDroppedLog,
                    Warning = mPendingDroppedWarning,
                    Error = mPendingDroppedError,
                    Assert = mPendingDroppedAssert,
                    Exception = mPendingDroppedException
                };

                mPendingDroppedLog = 0;
                mPendingDroppedWarning = 0;
                mPendingDroppedError = 0;
                mPendingDroppedAssert = 0;
                mPendingDroppedException = 0;
                return true;
            }
        }

        private bool EnsureCapacityLocked(bool isHighPriority, int incomingBytes)
        {
            if (incomingBytes > mMaxQueueBytes)
            {
                return false;
            }

            long totalAfterCount = (long)mQueuedCount + mInFlightCount + 1L;
            long totalAfterBytes = mQueuedBytes + mInFlightBytes + incomingBytes;
            if (totalAfterCount <= mMaxQueueCount && totalAfterBytes <= mMaxQueueBytes)
            {
                return true;
            }

            if (!isHighPriority || mNormalPriorityQueue.Count == 0)
            {
                return false;
            }

            // 预判：即使把全部普通日志淘汰也仍放不下当前高优先级日志时，不白白丢弃已排队的普通日志
            long minPossibleCount = (long)(mQueuedCount - mNormalPriorityQueue.Count) + mInFlightCount + 1L;
            long minPossibleBytes = Math.Max(0L, mQueuedBytes - mNormalQueuedBytes) + mInFlightBytes + incomingBytes;
            if (minPossibleCount > mMaxQueueCount || minPossibleBytes > mMaxQueueBytes)
            {
                return false;
            }

            // 交换缓冲区时同时计入待消费队列与当前正在消费中的 in-flight 数据，确保双端总量严格有界
            while (((long)mQueuedCount + mInFlightCount + 1L) > mMaxQueueCount
                   || (mQueuedBytes + mInFlightBytes + incomingBytes) > mMaxQueueBytes)
            {
                if (mNormalPriorityQueue.Count == 0)
                {
                    return false;
                }

                QueuedEntry evicted = mNormalPriorityQueue.Dequeue();
                mQueuedCount--;
                mQueuedBytes = Math.Max(0, mQueuedBytes - evicted.EstimatedBytes);
                mNormalQueuedBytes = Math.Max(0, mNormalQueuedBytes - evicted.EstimatedBytes);
                RecordDropLocked(evicted.Data.type);
            }

            return true;
        }

        private void RecordDropLocked(LogType type)
        {
            switch (type)
            {
                case LogType.Warning:
                    mPendingDroppedWarning++;
                    mTotalDroppedWarning++;
                    break;
                case LogType.Error:
                    mPendingDroppedError++;
                    mTotalDroppedError++;
                    break;
                case LogType.Assert:
                    mPendingDroppedAssert++;
                    mTotalDroppedAssert++;
                    break;
                case LogType.Exception:
                    mPendingDroppedException++;
                    mTotalDroppedException++;
                    break;
                default:
                    mPendingDroppedLog++;
                    mTotalDroppedLog++;
                    break;
            }
        }

        private static bool IsHighPriority(LogType type)
        {
            return type == LogType.Error || type == LogType.Exception || type == LogType.Assert;
        }
    }
}
