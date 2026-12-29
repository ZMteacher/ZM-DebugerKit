using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using UnityEngine;

namespace ZM.DebugerKit
{
    internal enum LogWriterState
    {
        NotStarted = 0,
        Starting = 1,
        Ready = 2,
        Failed = 3,
        Stopped = 4
    }

    /// <summary>
    /// 后台单线程异步文件日志写入器内部协调入口：
    /// 主线程 Start 零磁盘 I/O（仅快照配置、建队列、启后台线程）；
    /// 文件打开、清单读取、懒校验清理、轮转与关闭全部在单写入线程完成。
    /// </summary>
    internal sealed class LogFileWriter
    {
        internal const string ManifestFileName = LogFileManifest.ManifestFileName;
        internal const string ManifestHeaderV3 = LogFileManifest.ManifestHeaderV3;
        internal const string TruncationMarker = LogEntryFormatter.TruncationMarker;
        internal const string ContentFilterFailedMarker = LogEntryFormatter.ContentFilterFailedMarker;

        private const int DrainBatchSize = 256;
        private const int CleanupCandidatesPerSlice = 1;

        [ThreadStatic]
        private static int tDiagnosticReportDepth;
        internal static bool IsReportingDiagnosticOnCurrentThread => tDiagnosticReportDepth > 0;

        internal sealed class Options
        {
            public int MaxQueueCount = LogConfig.DefaultMaxQueueCount;
            public int MaxQueueBytes = LogConfig.DefaultMaxQueueBytes;
            public int MaxSingleLogBytes = LogConfig.DefaultMaxSingleLogBytes;
            public long MaxFileSizeBytes = LogConfig.DefaultMaxFileSizeBytes;
            public int MaxManagedFileCount = LogConfig.DefaultMaxManagedFileCount;
            public int MaxFileRetentionDays = LogConfig.DefaultMaxFileRetentionDays;
            public int ShutdownFlushTimeoutMs = LogConfig.DefaultShutdownFlushTimeoutMs;
            public Func<string, string> ContentFilter;
            public Func<DateTime> UtcNowProvider;
            public Action<string> DiagnosticWarningSink;
            public Action<string> DiagnosticErrorSink;
            public Action BeforeInitHook;
            public Action<LogData> BeforeWriteEntryHook;
            public IFileIdentityProvider FileIdentityProvider;

            public static Options FromConfig(LogConfig config)
            {
                LogConfig source = config ?? new LogConfig();
                return new Options
                {
                    MaxQueueCount = Math.Max(1, source.maxQueueCount),
                    MaxQueueBytes = Math.Max(256, source.maxQueueBytes),
                    MaxSingleLogBytes = Math.Max(128, source.maxSingleLogBytes),
                    MaxFileSizeBytes = Math.Max(256L, source.maxFileSizeBytes),
                    MaxManagedFileCount = Math.Max(1, source.maxManagedFileCount),
                    MaxFileRetentionDays = Math.Max(1, source.maxFileRetentionDays),
                    ShutdownFlushTimeoutMs = Math.Max(10, source.shutdownFlushTimeoutMs),
                    ContentFilter = source.logFileFilter,
                };
            }
        }

        private Options mOptions;
        private string mFullDirectory;
        private string mSafeInitialFileName;

        private BoundedLogQueue mQueue;
        private LogEntryFormatter mFormatter;
        private LogFileManifest mManifest;
        private LogFileRotation mRotation;

        private AutoResetEvent mLogAvailableEvent;
        private ManualResetEventSlim mInitializedEvent;
        private Thread mWorkerThread;

        private int mState = (int)LogWriterState.NotStarted;
        private long mTotalWrittenCount;
        private volatile bool mStopRequested;
        private volatile bool mFlushRequested;
        private volatile bool mWriteFailed;
        private int mShutdownStarted;
        private int mSharedHandleUsers;
        private int mWriteErrorReported;
        private int mFilterErrorReported;
        private int mManifestWarningReported;
        private int mCleanupWarningReported;

        private Exception mFirstWriteException;
        private bool mShutdownTimedOut;
        private int mRemainingOnShutdownTimeout;
        private long mShutdownRequestedTimestamp;

        internal LogWriterState State => (LogWriterState)Volatile.Read(ref mState);
        internal bool IsAcceptingLogs
        {
            get
            {
                LogWriterState state = State;
                return (state == LogWriterState.Starting || state == LogWriterState.Ready)
                       && mQueue != null
                       && mQueue.IsAccepting
                       && !mWriteFailed;
            }
        }
        internal string CurrentFilePath => mRotation?.CurrentFilePath;
        internal int QueuedCount => mQueue != null ? mQueue.QueuedCount : 0;
        internal int PendingUnwrittenCount => mQueue != null ? mQueue.PendingUnwrittenCount : 0;
        internal long QueuedBytes => mQueue != null ? mQueue.QueuedBytes : 0;
        internal int PeakQueueCount => mQueue != null ? mQueue.PeakQueueCount : 0;
        internal long PeakQueueBytes => mQueue != null ? mQueue.PeakQueueBytes : 0;
        internal long TotalDroppedCount => mQueue != null ? mQueue.TotalDroppedCount : 0;
        internal long TotalDroppedLog => mQueue != null ? mQueue.TotalDroppedLog : 0;
        internal long TotalDroppedWarning => mQueue != null ? mQueue.TotalDroppedWarning : 0;
        internal long TotalDroppedError => mQueue != null ? mQueue.TotalDroppedError : 0;
        internal long TotalDroppedAssert => mQueue != null ? mQueue.TotalDroppedAssert : 0;
        internal long TotalDroppedException => mQueue != null ? mQueue.TotalDroppedException : 0;
        internal long TotalWrittenCount => Interlocked.Read(ref mTotalWrittenCount);
        internal Exception FirstWriteException => Volatile.Read(ref mFirstWriteException);
        internal bool ShutdownTimedOut => mShutdownTimedOut;
        internal int RemainingOnShutdownTimeout => mRemainingOnShutdownTimeout;
        internal bool IsWorkerAlive => mWorkerThread != null && mWorkerThread.IsAlive;
        internal int HistoryFilesReadCount => mRotation != null ? mRotation.HistoryFilesReadCount : 0;
        internal long HistoryBytesReadTotal => mRotation != null ? mRotation.HistoryBytesReadTotal : 0;
        internal int TemporarilyUnverifiableCount => mRotation != null ? mRotation.TemporarilyUnverifiableCount : 0;

        /// <summary>
        /// 异步启动写入器：在调用线程上不执行任何磁盘 I/O 或历史文件扫描，立即返回并可接收日志。
        /// </summary>
        internal void Start(string savePath, string logFileName, Options options)
        {
            if (!RuntimeHudUIKit.SupportsBackgroundFileThreads)
            {
                // WebGL / 微信小游戏为单线程沙盒，不创建后台文件线程，保持纯内存日志/导出安全降级
                return;
            }

            if (string.IsNullOrWhiteSpace(savePath))
            {
                throw new ArgumentException("日志目录路径不能为空。", nameof(savePath));
            }

            if (string.IsNullOrWhiteSpace(logFileName))
            {
                throw new ArgumentException("日志文件名不能为空。", nameof(logFileName));
            }

            if (Interlocked.CompareExchange(ref mState, (int)LogWriterState.Starting, (int)LogWriterState.NotStarted) != (int)LogWriterState.NotStarted)
            {
                return;
            }

            mOptions = options ?? new Options();
            NormalizeOptions(mOptions);

            try
            {
                mSafeInitialFileName = LogFileManifest.ValidateAndNormalizeSingleFileName(logFileName);
                mFullDirectory = Path.GetFullPath(savePath.Trim());

                mQueue = new BoundedLogQueue(mOptions.MaxQueueCount, mOptions.MaxQueueBytes);
                mFormatter = new LogEntryFormatter(
                    mOptions.MaxSingleLogBytes,
                    mOptions.ContentFilter,
                    msg => ReportWarningOnce(ref mFilterErrorReported, msg));
                mManifest = new LogFileManifest(
                    mFullDirectory,
                    msg => ReportWarningOnce(ref mManifestWarningReported, msg),
                    mOptions.FileIdentityProvider);
                mRotation = new LogFileRotation(
                    mFullDirectory,
                    mOptions.MaxFileSizeBytes,
                    mOptions.MaxManagedFileCount,
                    mOptions.MaxFileRetentionDays,
                    mOptions.UtcNowProvider,
                    mManifest,
                    msg => ReportWarningOnce(ref mCleanupWarningReported, msg));

                mLogAvailableEvent = new AutoResetEvent(false);
                mInitializedEvent = new ManualResetEventSlim(false);
                mSharedHandleUsers = 2; // 1: Shutdown 控制方；1: 后台写入线程

                mWorkerThread = new Thread(WorkerLoop)
                {
                    IsBackground = true,
                    Name = "ZMLogFileWriter"
                };
                mWorkerThread.Start();
            }
            catch
            {
                RollbackPreThreadStartFailure();
                throw;
            }
        }

        /// <summary>
        /// 供自动化测试在有超时边界下等待后台初始化进入 Ready / Failed / Stopped，避免固定休眠猜测。
        /// </summary>
        internal bool WaitForInitialization(int timeoutMs)
        {
            LogWriterState current = State;
            if (current == LogWriterState.Ready || current == LogWriterState.Failed || current == LogWriterState.Stopped)
            {
                return true;
            }

            ManualResetEventSlim initEvent = mInitializedEvent;
            if (initEvent == null)
            {
                return State != LogWriterState.Starting;
            }

            try
            {
                return initEvent.Wait(Math.Max(0, timeoutMs));
            }
            catch (ObjectDisposedException)
            {
                return State != LogWriterState.Starting;
            }
        }

        internal bool Enqueue(LogData data)
        {
            if (data == null || !IsAcceptingLogs)
            {
                return false;
            }

            LogData prepared = mFormatter.PrepareBoundedEntry(data, out int estimatedBytes);
            if (!mQueue.TryEnqueue(prepared, estimatedBytes))
            {
                return false;
            }

            TrySignalWorker();
            return true;
        }

        internal void RequestAsyncFlush()
        {
            if (mShutdownStarted != 0 || mWriteFailed)
            {
                return;
            }

            mFlushRequested = true;
            TrySignalWorker();
        }

        internal void Shutdown(Action beforeWakeupUnsubscribe = null)
        {
            if (Interlocked.Exchange(ref mShutdownStarted, 1) != 0)
            {
                return;
            }

            // 1. 先停止接收新日志
            mQueue?.StopAccepting();

            // 2. 退订外部回调
            try
            {
                beforeWakeupUnsubscribe?.Invoke();
            }
            catch (Exception ex)
            {
                ReportWarningOnce(ref mWriteErrorReported, $"[ZMDebugKit] 退订日志回调时发生异常：{ex.GetType().Name}");
            }

            // 3. 记录退出请求时间并唤醒后台线程排空
            Interlocked.Exchange(ref mShutdownRequestedTimestamp, Stopwatch.GetTimestamp());
            mStopRequested = true;
            TrySignalWorker();

            // 4. 有限等待后台线程结束；绝不在写线程存活时强行关闭流或等待句柄
            if (mWorkerThread != null && mWorkerThread.IsAlive && Thread.CurrentThread != mWorkerThread)
            {
                bool exited = mWorkerThread.Join(mOptions.ShutdownFlushTimeoutMs);
                if (!exited)
                {
                    mShutdownTimedOut = true;
                    mRemainingOnShutdownTimeout = PendingUnwrittenCount;
                    ReportWarning(
                        $"[ZMDebugKit] 日志后台线程在 {mOptions.ShutdownFlushTimeoutMs} ms 内未完成排空，当前剩余未落盘条数：{mRemainingOnShutdownTimeout}。已避免强行关闭文件流，将在后台线程结束时释放资源。");
                }
            }

            if (State != LogWriterState.Failed)
            {
                Interlocked.Exchange(ref mState, (int)LogWriterState.Stopped);
            }

            // 5. 释放控制方对共享同步对象的引用；最后一个退出者负责 Dispose
            ReleaseSharedHandles();
        }

        private void WorkerLoop()
        {
            List<LogData> batch = new List<LogData>(DrainBatchSize);
            List<int> batchBytes = new List<int>(DrainBatchSize);
            bool initialized = false;
            try
            {
                initialized = InitializeOnWorkerThread();
                if (!initialized)
                {
                    return;
                }

                // 初始化完成后立即先排空启动期间缓存的日志，再进入等待循环
                while (true)
                {
                    bool didWork = false;

                    while (mQueue.TryDequeueBatch(batch, batchBytes, DrainBatchSize))
                    {
                        didWork = true;
                        WriteBatch(batch, batchBytes);
                        batch.Clear();
                        batchBytes.Clear();

                        if (mWriteFailed)
                        {
                            break;
                        }

                        // 非退出期间穿插分批处理待删候选，避免清理长期阻塞新日志写入
                        if (!mStopRequested && mRotation.HasPendingCleanup)
                        {
                            mRotation.ProcessPendingCleanupBatch(CleanupCandidatesPerSlice);
                        }
                    }

                    if (!mWriteFailed)
                    {
                        bool queueEmpty = mQueue.IsEmpty;
                        if (queueEmpty || mStopRequested)
                        {
                            WriteDropSummaryIfNeeded(force: mStopRequested);
                        }

                        if (mFlushRequested || mStopRequested)
                        {
                            mFlushRequested = false;
                            mRotation.Flush();
                        }

                        // 优先排空全部日志；仅在队列为空且仍在退出预算内时推进剩余清理
                        if (mQueue.IsEmpty && mRotation.HasPendingCleanup && HasCleanupBudget())
                        {
                            didWork = true;
                            mRotation.ProcessPendingCleanupBatch(CleanupCandidatesPerSlice);
                        }
                    }

                    if (mWriteFailed || (mStopRequested && mQueue.IsEmpty && (!mRotation.HasPendingCleanup || !HasCleanupBudget())))
                    {
                        break;
                    }

                    if (!didWork)
                    {
                        mLogAvailableEvent.WaitOne();
                    }
                }
            }
            catch (Exception ex)
            {
                HandleWriteFailure(ex, isInitPhase: !initialized);
            }
            finally
            {
                if (initialized)
                {
                    mRotation?.CloseAndSeal(mWriteFailed, RecordFirstWriteException);
                }
                else
                {
                    mRotation?.CloseStreamSafely(writeFailed: true, RecordFirstWriteException);
                }

                SignalInitializedSafely();
                ReleaseSharedHandles();
            }
        }

        private bool InitializeOnWorkerThread()
        {
            try
            {
                mOptions.BeforeInitHook?.Invoke();
                Directory.CreateDirectory(mFullDirectory);
                mRotation.OpenInitialFile(mSafeInitialFileName);

                Interlocked.CompareExchange(ref mState, (int)LogWriterState.Ready, (int)LogWriterState.Starting);
                SignalInitializedSafely();
                return true;
            }
            catch (Exception ex)
            {
                HandleWriteFailure(ex, isInitPhase: true);
                SignalInitializedSafely();
                return false;
            }
        }

        private bool HasCleanupBudget()
        {
            if (!mStopRequested)
            {
                return true;
            }

            long startTs = Interlocked.Read(ref mShutdownRequestedTimestamp);
            if (startTs <= 0)
            {
                return true;
            }

            double elapsedMs = (Stopwatch.GetTimestamp() - startTs) * 1000.0 / Stopwatch.Frequency;
            // 退出时预留至少一半时间给排空与关闭，超预算则直接退出避免拖慢退出
            return elapsedMs < (mOptions.ShutdownFlushTimeoutMs * 0.6);
        }

        private void WriteBatch(List<LogData> batch, List<int> batchBytes)
        {
            int remainingInBatch = batch.Count;
            long remainingBytes = 0;
            for (int i = 0; i < batchBytes.Count; i++)
            {
                remainingBytes += batchBytes[i];
            }

            try
            {
                for (int i = 0; i < batch.Count; i++)
                {
                    if (mWriteFailed)
                    {
                        return;
                    }

                    LogData data = batch[i];
                    int entryBytes = i < batchBytes.Count ? batchBytes[i] : 0;
                    try
                    {
                        mOptions.BeforeWriteEntryHook?.Invoke(data);
                        string formatted = mFormatter.FormatLogEntry(data);
                        mRotation.WriteFormattedEntry(formatted);
                        Interlocked.Increment(ref mTotalWrittenCount);
                        mQueue.MarkInFlightCompleted(1, entryBytes);
                        remainingInBatch--;
                        remainingBytes -= entryBytes;
                    }
                    catch (Exception ex)
                    {
                        HandleWriteFailure(ex, isInitPhase: false);
                        return;
                    }
                }

                try
                {
                    mRotation.Flush();
                }
                catch (Exception ex)
                {
                    HandleWriteFailure(ex, isInitPhase: false);
                }
            }
            finally
            {
                if (remainingInBatch > 0 || remainingBytes > 0)
                {
                    mQueue.MarkInFlightCompleted(remainingInBatch, remainingBytes);
                }
            }
        }

        private void WriteDropSummaryIfNeeded(bool force)
        {
            if (!mQueue.TryConsumePendingDrops(force, out DroppedLogSnapshot dropped))
            {
                return;
            }

            try
            {
                string formatted = LogEntryFormatter.FormatDropSummary(dropped);
                mRotation.WriteFormattedEntry(formatted);
            }
            catch (Exception ex)
            {
                HandleWriteFailure(ex, isInitPhase: false);
            }
        }

        private void HandleWriteFailure(Exception ex, bool isInitPhase)
        {
            RecordFirstWriteException(ex);
            mWriteFailed = true;
            mQueue?.StopAccepting();
            Interlocked.Exchange(ref mState, (int)LogWriterState.Failed);

            int unwritten = PendingUnwrittenCount;
            string phaseText = isInitPhase ? "后台初始化" : "文件写入";
            ReportErrorOnce(
                ref mWriteErrorReported,
                $"[ZMDebugKit] 本地日志文件{phaseText}失败，已停用本次文件落盘（{ex.GetType().Name}: {ex.Message}，未写入条数：{unwritten}）。Console、FPS 与业务运行不受影响。");
        }

        private void RecordFirstWriteException(Exception ex)
        {
            if (ex != null)
            {
                Interlocked.CompareExchange(ref mFirstWriteException, ex, null);
            }
        }

        private void RollbackPreThreadStartFailure()
        {
            mQueue?.StopAccepting();
            mStopRequested = true;
            Interlocked.Exchange(ref mState, (int)LogWriterState.Failed);
            mRotation?.CloseStreamSafely(writeFailed: true, onCloseException: null);

            AutoResetEvent waitHandle = Interlocked.Exchange(ref mLogAvailableEvent, null);
            if (waitHandle != null)
            {
                try { waitHandle.Dispose(); } catch { }
            }

            ManualResetEventSlim initEvent = Interlocked.Exchange(ref mInitializedEvent, null);
            if (initEvent != null)
            {
                try { initEvent.Dispose(); } catch { }
            }

            mSharedHandleUsers = 0;
        }

        private void TrySignalWorker()
        {
            AutoResetEvent handle = mLogAvailableEvent;
            if (handle == null)
            {
                return;
            }

            try
            {
                handle.Set();
            }
            catch (ObjectDisposedException)
            {
                // 正常并发退出边界，忽略
            }
        }

        private void SignalInitializedSafely()
        {
            ManualResetEventSlim initEvent = mInitializedEvent;
            if (initEvent == null)
            {
                return;
            }

            try
            {
                initEvent.Set();
            }
            catch (ObjectDisposedException)
            {
                // 正常并发退出边界，忽略
            }
        }

        private void ReleaseSharedHandles()
        {
            if (Interlocked.Decrement(ref mSharedHandleUsers) == 0)
            {
                AutoResetEvent handle = Interlocked.Exchange(ref mLogAvailableEvent, null);
                if (handle != null)
                {
                    try { handle.Dispose(); } catch { }
                }

                ManualResetEventSlim initEvent = Interlocked.Exchange(ref mInitializedEvent, null);
                if (initEvent != null)
                {
                    try { initEvent.Dispose(); } catch { }
                }
            }
        }

        private void ReportWarning(string message)
        {
            tDiagnosticReportDepth++;
            try
            {
                if (mOptions.DiagnosticWarningSink != null)
                {
                    mOptions.DiagnosticWarningSink(message);
                }
                else
                {
                    UnityEngine.Debug.LogWarning(message);
                }
            }
            finally
            {
                tDiagnosticReportDepth--;
            }
        }

        private void ReportWarningOnce(ref int flag, string message)
        {
            if (Interlocked.Exchange(ref flag, 1) == 0)
            {
                ReportWarning(message);
            }
        }

        private void ReportErrorOnce(ref int flag, string message)
        {
            if (Interlocked.Exchange(ref flag, 1) == 0)
            {
                tDiagnosticReportDepth++;
                try
                {
                    if (mOptions.DiagnosticErrorSink != null)
                    {
                        mOptions.DiagnosticErrorSink(message);
                    }
                    else
                    {
                        UnityEngine.Debug.LogError(message);
                    }
                }
                finally
                {
                    tDiagnosticReportDepth--;
                }
            }
        }

        private static void NormalizeOptions(Options options)
        {
            options.MaxQueueCount = Math.Max(1, options.MaxQueueCount);
            options.MaxQueueBytes = Math.Max(256, options.MaxQueueBytes);
            options.MaxSingleLogBytes = Math.Max(128, Math.Min(options.MaxSingleLogBytes, options.MaxQueueBytes));
            options.MaxFileSizeBytes = Math.Max(256L, options.MaxFileSizeBytes);
            options.MaxManagedFileCount = Math.Max(1, options.MaxManagedFileCount);
            options.MaxFileRetentionDays = Math.Max(1, options.MaxFileRetentionDays);
            options.ShutdownFlushTimeoutMs = Math.Max(10, options.ShutdownFlushTimeoutMs);
        }
    }
}
