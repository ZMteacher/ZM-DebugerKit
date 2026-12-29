using System;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;

namespace ZM.DebugerKit
{
    /// <summary>
    /// 统一日志事件总线与有界环形历史。
    /// 通过 ThreadStatic 上下文将框架日志与 Unity logMessageReceivedThreaded 精确关联，
    /// 确保每条框架日志、Unity 原生日志与第三方异常仅记录一次、线程不串、不依赖正文去重。
    /// </summary>
    internal static class LogEventHub
    {
        internal const int DefaultMaxHistoryCount = 2048;
        internal const int DefaultMaxHistoryBytes = 4 * 1024 * 1024;
        internal const int MaxSingleFieldChars = 16384;

        private sealed class PendingFrameworkFrame
        {
            public string Module;
            public string Developer;
            public LogLevel Level;
            public LogColor Color;
            public LogType ExpectedUnityType;
            public string RawMessage;
            public string FormattedMessage;
            public LogEventSource Source;
            public bool Consumed;
            public PendingFrameworkFrame Previous;
        }

        [ThreadStatic]
        private static PendingFrameworkFrame tPendingFrame;

        [ThreadStatic]
        private static PendingFrameworkFrame tReusableFrame;

        [ThreadStatic]
        private static int tInternalDiagnosticDepth;

        private static readonly object SyncRoot = new object();
        private static readonly LinkedList<LogEventRecord> History = new LinkedList<LogEventRecord>();
        private static readonly List<Action<LogEventRecord>> Subscribers = new List<Action<LogEventRecord>>();
        private static volatile Action<LogEventRecord>[] sSubscribersSnapshot = Array.Empty<Action<LogEventRecord>>();

        private static int sMaxHistoryCount = DefaultMaxHistoryCount;
        private static int sMaxHistoryBytes = DefaultMaxHistoryBytes;
        private static long sCurrentHistoryBytes;
        private static long sNextSequenceId;
        private static int sSessionId = 1;
        private static int sUnityCallbackSubscribed;
        private static Func<DateTime> sUtcNowProvider = () => DateTime.UtcNow;

        internal static int CurrentSessionId => Volatile.Read(ref sSessionId);
        internal static bool IsInternalDiagnosticOnCurrentThread => tInternalDiagnosticDepth > 0;

        internal static Func<DateTime> UtcNowProvider
        {
            get => sUtcNowProvider;
            set => sUtcNowProvider = value ?? (() => DateTime.UtcNow);
        }

        internal static void EnsureSubscribed()
        {
            if (Interlocked.Exchange(ref sUnityCallbackSubscribed, 1) == 0)
            {
                Application.logMessageReceivedThreaded += OnUnityLogReceivedThreaded;
            }
        }

        internal static void Unsubscribe()
        {
            if (Interlocked.Exchange(ref sUnityCallbackSubscribed, 0) == 1)
            {
                Application.logMessageReceivedThreaded -= OnUnityLogReceivedThreaded;
            }
        }

        internal static void ConfigureBounds(int maxCount, int maxBytes)
        {
            lock (SyncRoot)
            {
                sMaxHistoryCount = Math.Max(64, maxCount);
                sMaxHistoryBytes = Math.Max(64 * 1024, maxBytes);
                TrimLocked();
            }
        }

        internal static void Subscribe(Action<LogEventRecord> listener)
        {
            if (listener == null)
            {
                return;
            }

            EnsureSubscribed();
            lock (SyncRoot)
            {
                if (!Subscribers.Contains(listener))
                {
                    Subscribers.Add(listener);
                    sSubscribersSnapshot = Subscribers.ToArray();
                }
            }
        }

        internal static void Unsubscribe(Action<LogEventRecord> listener)
        {
            if (listener == null)
            {
                return;
            }

            lock (SyncRoot)
            {
                if (Subscribers.Remove(listener))
                {
                    sSubscribersSnapshot = Subscribers.Count > 0
                        ? Subscribers.ToArray()
                        : Array.Empty<Action<LogEventRecord>>();
                }
            }
        }

        internal static void ResetSession()
        {
            Unsubscribe();
            lock (SyncRoot)
            {
                History.Clear();
                Subscribers.Clear();
                sSubscribersSnapshot = Array.Empty<Action<LogEventRecord>>();
                sCurrentHistoryBytes = 0;
                sNextSequenceId = 0;
                sMaxHistoryCount = DefaultMaxHistoryCount;
                sMaxHistoryBytes = DefaultMaxHistoryBytes;
                Interlocked.Increment(ref sSessionId);
            }
        }

        internal static void ClearHistory()
        {
            lock (SyncRoot)
            {
                History.Clear();
                sCurrentHistoryBytes = 0;
            }
        }

        internal static IDisposable EnterInternalDiagnosticScope()
        {
            tInternalDiagnosticDepth++;
            return new InternalDiagnosticScope();
        }

        /// <summary>
        /// 包裹 Debuger 向 UnityEngine.Debug 的输出：
        /// 若 Unity 同步触发 logMessageReceivedThreaded，则在回调中合入结构化元数据并复用真实堆栈；
        /// 若回调未触发（例如 unityLogger.logEnabled=false 或离线单测），在退出时兜底写入一次历史。
        /// </summary>
        internal static void DispatchFrameworkConsoleLog(
            LogLevel level,
            LogType unityType,
            string module,
            string developer,
            LogColor color,
            string rawMessage,
            string formattedMessage,
            LogEventSource source = LogEventSource.Debuger)
        {
            PendingFrameworkFrame frame = AcquireFrame(level, unityType, module, developer, color, rawMessage, formattedMessage, source);
            tPendingFrame = frame;
            try
            {
                Debuger.EmitToUnityConsoleInternal(unityType, formattedMessage);
            }
            finally
            {
                CompleteAndReleaseFrame(frame);
            }
        }

        internal static void DispatchFrameworkLog(
            LogLevel level,
            LogType unityType,
            string module,
            string developer,
            LogColor color,
            string rawMessage,
            string formattedMessage,
            Action emitToUnity,
            LogEventSource source = LogEventSource.Debuger)
        {
            PendingFrameworkFrame frame = AcquireFrame(level, unityType, module, developer, color, rawMessage, formattedMessage, source);
            tPendingFrame = frame;
            try
            {
                emitToUnity?.Invoke();
            }
            finally
            {
                CompleteAndReleaseFrame(frame);
            }
        }

        private static PendingFrameworkFrame AcquireFrame(
            LogLevel level,
            LogType unityType,
            string module,
            string developer,
            LogColor color,
            string rawMessage,
            string formattedMessage,
            LogEventSource source)
        {
            PendingFrameworkFrame frame = tReusableFrame;
            if (frame != null)
            {
                tReusableFrame = null;
            }
            else
            {
                frame = new PendingFrameworkFrame();
            }

            frame.Module = module ?? string.Empty;
            frame.Developer = developer ?? string.Empty;
            frame.Level = level;
            frame.Color = color;
            frame.ExpectedUnityType = unityType;
            frame.RawMessage = TruncateField(rawMessage);
            frame.FormattedMessage = TruncateField(formattedMessage);
            frame.Source = source;
            frame.Consumed = false;
            frame.Previous = tPendingFrame;
            return frame;
        }

        private static void CompleteAndReleaseFrame(PendingFrameworkFrame frame)
        {
            tPendingFrame = frame.Previous;
            if (!frame.Consumed)
            {
                PublishInternal(
                    frame.Level,
                    frame.ExpectedUnityType,
                    frame.Module,
                    frame.Developer,
                    frame.Color,
                    frame.RawMessage,
                    frame.FormattedMessage,
                    string.Empty,
                    frame.Source);
            }

            frame.Module = null;
            frame.Developer = null;
            frame.RawMessage = null;
            frame.FormattedMessage = null;
            frame.Previous = null;
            if (tReusableFrame == null)
            {
                tReusableFrame = frame;
            }
        }

        /// <summary>
        /// 仅用于测试或离线宿主注入 Unity 原生回调。
        /// </summary>
        internal static void SimulateUnityLogCallback(string condition, string stackTrace, LogType type)
        {
            OnUnityLogReceivedThreaded(condition, stackTrace, type);
        }

        private static void OnUnityLogReceivedThreaded(string condition, string stackTrace, LogType type)
        {
            if (tInternalDiagnosticDepth > 0 || LogFileWriter.IsReportingDiagnosticOnCurrentThread)
            {
                return;
            }

            PendingFrameworkFrame pending = tPendingFrame;
            if (pending != null && !pending.Consumed && pending.ExpectedUnityType == type)
            {
                pending.Consumed = true;
                PublishInternal(
                    pending.Level,
                    type,
                    pending.Module,
                    pending.Developer,
                    pending.Color,
                    pending.RawMessage,
                    string.IsNullOrEmpty(pending.FormattedMessage) ? TruncateField(condition) : pending.FormattedMessage,
                    TruncateField(stackTrace),
                    pending.Source);
                return;
            }

            LogLevel mappedLevel = MapUnityLogTypeToLevel(type);
            string safeCondition = TruncateField(condition);
            PublishInternal(
                mappedLevel,
                type,
                string.Empty,
                string.Empty,
                LogColor.None,
                safeCondition,
                safeCondition,
                TruncateField(stackTrace),
                LogEventSource.UnityNative);
        }

        private static void PublishInternal(
            LogLevel level,
            LogType unityType,
            string module,
            string developer,
            LogColor color,
            string rawMessage,
            string formattedMessage,
            string stackTrace,
            LogEventSource source)
        {
            LogEventRecord record;
            Action<LogEventRecord>[] listenersSnapshot = null;

            lock (SyncRoot)
            {
                long seq = ++sNextSequenceId;
                record = new LogEventRecord(
                    seq,
                    sUtcNowProvider(),
                    Thread.CurrentThread.ManagedThreadId,
                    level,
                    unityType,
                    module,
                    developer,
                    color,
                    rawMessage,
                    formattedMessage,
                    stackTrace,
                    source);

                History.AddLast(record);
                sCurrentHistoryBytes += record.EstimatedBytes;
                TrimLocked();

                listenersSnapshot = sSubscribersSnapshot;
            }

            if (listenersSnapshot != null && listenersSnapshot.Length > 0)
            {
                for (int i = 0; i < listenersSnapshot.Length; i++)
                {
                    try
                    {
                        listenersSnapshot[i](record);
                    }
                    catch
                    {
                        // 单个订阅者异常不得影响其他订阅者或主日志流
                    }
                }
            }
        }

        /// <summary>
        /// 原子截取触发序号之前的最多 maxCount 条事件（且受字节上限约束），
        /// 严格保证不会混入触发时刻之后的其他线程日志。
        /// </summary>
        internal static List<LogEventRecord> CaptureContextBefore(long triggerSequenceId, int maxCount, int maxContextBytes)
        {
            List<LogEventRecord> reversed = new List<LogEventRecord>();
            int safeMaxCount = Math.Max(0, maxCount);
            int safeMaxBytes = Math.Max(1024, maxContextBytes);
            int accumulatedBytes = 0;

            lock (SyncRoot)
            {
                LinkedListNode<LogEventRecord> node = History.Last;
                while (node != null && reversed.Count < safeMaxCount)
                {
                    LogEventRecord item = node.Value;
                    node = node.Previous;

                    if (item.SequenceId >= triggerSequenceId)
                    {
                        continue;
                    }

                    // 快照上下文条目仅保存正文与模块/开发者元数据（不含逐条 C# 调用栈），按实际上下文载荷字节计预算，防止深调用栈误截断 100 条窗口
                    int itemContextBytes = 128 + (((item.RawMessage != null ? item.RawMessage.Length : 0)
                        + (item.Module != null ? item.Module.Length : 0)
                        + (item.Developer != null ? item.Developer.Length : 0)) * 2);
                    if (reversed.Count > 0 && accumulatedBytes + itemContextBytes > safeMaxBytes)
                    {
                        break;
                    }

                    reversed.Add(item);
                    accumulatedBytes += itemContextBytes;
                }
            }

            reversed.Reverse();
            return reversed;
        }

        internal static List<LogEventRecord> GetHistorySnapshot()
        {
            lock (SyncRoot)
            {
                return new List<LogEventRecord>(History);
            }
        }

        internal static int HistoryCount
        {
            get
            {
                lock (SyncRoot)
                {
                    return History.Count;
                }
            }
        }

        internal static long HistoryBytes
        {
            get
            {
                lock (SyncRoot)
                {
                    return sCurrentHistoryBytes;
                }
            }
        }

        private static void TrimLocked()
        {
            while (History.Count > 1 && (History.Count > sMaxHistoryCount || sCurrentHistoryBytes > sMaxHistoryBytes))
            {
                // 优先淘汰最旧的普通日志；全高优先级时淘汰最旧条目保证严格有界
                LinkedListNode<LogEventRecord> victim = FindOldestNormalLocked() ?? History.First;
                if (victim == null)
                {
                    break;
                }

                sCurrentHistoryBytes -= victim.Value.EstimatedBytes;
                History.Remove(victim);
            }

            if (sCurrentHistoryBytes < 0)
            {
                sCurrentHistoryBytes = 0;
            }
        }

        private static LinkedListNode<LogEventRecord> FindOldestNormalLocked()
        {
            LinkedListNode<LogEventRecord> node = History.First;
            while (node != null)
            {
                if (!node.Value.IsHighPriority)
                {
                    return node;
                }
                node = node.Next;
            }

            return null;
        }

        internal static LogLevel MapUnityLogTypeToLevel(LogType type)
        {
            switch (type)
            {
                case LogType.Warning: return LogLevel.Warning;
                case LogType.Error: return LogLevel.Error;
                case LogType.Assert: return LogLevel.Error;
                case LogType.Exception: return LogLevel.Fatal;
                default: return LogLevel.Info;
            }
        }

        private static string TruncateField(string text)
        {
            if (string.IsNullOrEmpty(text) || text.Length <= MaxSingleFieldChars)
            {
                return text ?? string.Empty;
            }

            return text.Substring(0, MaxSingleFieldChars) + "... [TRUNCATED]";
        }

        private sealed class InternalDiagnosticScope : IDisposable
        {
            private bool mDisposed;

            public void Dispose()
            {
                if (!mDisposed)
                {
                    mDisposed = true;
                    if (tInternalDiagnosticDepth > 0)
                    {
                        tInternalDiagnosticDepth--;
                    }
                }
            }
        }
    }
}
