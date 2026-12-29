using System;
using System.Threading;
using UnityEngine;

namespace ZM.DebugerKit
{
    public class LogData
    {
        public string log;
        public string trace;
        public LogType type;
        internal long timestampLocalTicks;
    }

    public class UnityLogHelper : MonoBehaviour
    {
        private LogFileWriter mWriter;
        private int mSubscribed;
        private int mShutdownStarted;
        private bool mReadyPathLogged;
        private bool mFailureCleanedUpOnMainThread;
        // 默认按外部业务宿主处理，仅由 Debuger.InitLog 创建专用宿主时显式标记归属，绝不依赖对象名称判断
        private bool mOwnsHostGameObject;

        private static string NowTime => DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff");

        internal LogFileWriter Writer => mWriter;
        internal LogWriterState WriterState => mWriter != null ? mWriter.State : LogWriterState.NotStarted;
        internal bool OwnsHostGameObject => mOwnsHostGameObject;
        internal bool IsHealthy
        {
            get
            {
                LogFileWriter writer = mWriter;
                if (writer == null || mShutdownStarted != 0)
                {
                    return false;
                }

                LogWriterState state = writer.State;
                return state == LogWriterState.Starting || state == LogWriterState.Ready;
            }
        }

        internal void MarkAsFrameworkOwnedHost()
        {
            mOwnsHostGameObject = true;
        }

        public void InitLogFileModule(string savePath, string logFileName)
        {
            TryInitLogFileModule(savePath, logFileName, Debuger.cfg);
        }

        internal bool TryInitLogFileModule(string savePath, string logFileName, LogConfig config)
        {
            if (!RuntimeHudUIKit.SupportsBackgroundFileThreads)
            {
                // WebGL / 微信小游戏单线程环境不启动本地文件线程，直接返回 false 避免报错并保持内存日志/面板正常可用
                return false;
            }

            if (IsHealthy)
            {
                return true;
            }

            if (mWriter != null)
            {
                Shutdown();
            }

            LogFileWriter writer = new LogFileWriter();
            try
            {
                // 主线程仅快照配置、启动后台写入线程并建立订阅（零磁盘 I/O）
                LogFileWriter.Options options = LogFileWriter.Options.FromConfig(config);
                mShutdownStarted = 0;
                mReadyPathLogged = false;
                mFailureCleanedUpOnMainThread = false;
                mWriter = writer;

                if (Interlocked.Exchange(ref mSubscribed, 1) == 0)
                {
                    Application.logMessageReceivedThreaded += OnLogMessageReceivedThreaded;
                }

                writer.Start(savePath, logFileName, options);
                return true;
            }
            catch (Exception ex)
            {
                UnsubscribeCallback();
                writer.Shutdown();
                mWriter = null;
                Debug.LogError($"[ZMDebugKit] 启动本地日志模块失败（{ex.GetType().Name}: {ex.Message}）。Console、FPS 与业务启动不受影响，可在修复后重新调用 InitLogFileModule / Debuger.InitLog 重试。");
                return false;
            }
        }

        internal void CleanupAndDestroyHostIfOwned()
        {
            Shutdown();
            if (CanSafelyDestroyHostGameObject())
            {
                if (Application.isPlaying)
                {
                    Destroy(gameObject);
                }
                else
                {
                    DestroyImmediate(gameObject);
                }
            }
        }

        internal bool CanSafelyDestroyHostGameObject()
        {
            if (!mOwnsHostGameObject || gameObject == null)
            {
                return false;
            }

            if (transform.childCount > 0)
            {
                return false;
            }

            Component[] components = gameObject.GetComponents<Component>();
            for (int i = 0; i < components.Length; i++)
            {
                Component comp = components[i];
                if (comp == null)
                {
                    return false;
                }

                if (!(comp is Transform) && !(comp is UnityLogHelper))
                {
                    return false;
                }
            }

            return true;
        }

        private void Update()
        {
            LogFileWriter writer = mWriter;
            if (writer == null)
            {
                return;
            }

            LogWriterState state = writer.State;
            if (state == LogWriterState.Ready && !mReadyPathLogged)
            {
                string finalPath = writer.CurrentFilePath;
                if (!string.IsNullOrEmpty(finalPath))
                {
                    mReadyPathLogged = true;
                    Debug.Log("logFilePath:" + finalPath);
                }
            }
            else if (state == LogWriterState.Failed && !mFailureCleanedUpOnMainThread)
            {
                // 仅在确认是框架创建且仍为专用宿主时才销毁整个 GameObject；外部业务宿主仅停止写入、退订并保留组件以便重试
                mFailureCleanedUpOnMainThread = true;
                CleanupAndDestroyHostIfOwned();
            }
        }

        private void OnApplicationPause(bool pauseStatus)
        {
            if (pauseStatus)
            {
                mWriter?.RequestAsyncFlush();
            }
        }

        private void OnApplicationQuit()
        {
            Shutdown();
        }

        private void OnDestroy()
        {
            Shutdown();
        }

        internal void Shutdown()
        {
            if (Interlocked.Exchange(ref mShutdownStarted, 1) != 0)
            {
                return;
            }

            LogFileWriter writer = mWriter;
            mWriter = null;

            if (writer != null)
            {
                writer.Shutdown(UnsubscribeCallback);
            }
            else
            {
                UnsubscribeCallback();
            }

            Debuger.NotifyLogHelperDestroyed(this);
        }

        private void UnsubscribeCallback()
        {
            if (Interlocked.Exchange(ref mSubscribed, 0) == 1)
            {
                Application.logMessageReceivedThreaded -= OnLogMessageReceivedThreaded;
            }
        }

        private void OnLogMessageReceivedThreaded(string condition, string stackTrace, LogType type)
        {
            if (LogFileWriter.IsReportingDiagnosticOnCurrentThread)
            {
                return;
            }

            LogFileWriter writer = mWriter;
            if (writer == null || !writer.IsAcceptingLogs)
            {
                return;
            }

            writer.Enqueue(new LogData
            {
                log = condition,
                trace = stackTrace,
                type = type,
                timestampLocalTicks = DateTime.Now.Ticks
            });
        }
    }
}
