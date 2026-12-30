using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace ZM.DebugerKit.Tests.Editor
{
    public class LogLevelRateLimitTimingTests
    {
        [SetUp]
        public void SetUp()
        {
            Debuger.ResetSessionState();
            LogEventHub.UtcNowProvider = () => DateTime.UtcNow;
            LogRateLimiter.MonotonicSecondsProvider = null;
            CodeTimingTracker.TimestampProvider = null;
            CodeTimingTracker.TicksToMs = 0;
        }

        [TearDown]
        public void TearDown()
        {
            LogRateLimiter.MonotonicSecondsProvider = null;
            CodeTimingTracker.TimestampProvider = null;
            CodeTimingTracker.TicksToMs = 0;
            Debuger.ResetSessionState();
        }

        [Test]
        public void EventHub_RecordsFrameworkAndNativeLogsExactlyOnce_WithoutTextDedupCollision()
        {
            Debuger.cfg = new LogConfig { openLog = true, logSave = false, showFPS = false };
            LogEventHub.ClearHistory();

            // 相同正文连续两条必须都保留，不得按正文去重
            Debuger.LogModule("Network", "same_payload");
            Debuger.LogModule("Network", "same_payload");
            // 模拟 Unity 原生回调（第三方异常/原生警告）
            LogEventHub.SimulateUnityLogCallback("NativeThirdPartyWarning", "NativeTrace", LogType.Warning);
            LogEventHub.SimulateUnityLogCallback("NullReferenceException: boom", "ExcTrace", LogType.Exception);

            List<LogEventRecord> history = LogEventHub.GetHistorySnapshot();
            Assert.AreEqual(4, history.Count);
            Assert.AreEqual(LogEventSource.Debuger, history[0].Source);
            Assert.AreEqual("Network", history[0].Module);
            Assert.AreEqual(history[0].SequenceId + 1, history[1].SequenceId);
            Assert.AreEqual(LogEventSource.UnityNative, history[2].Source);
            Assert.AreEqual(LogType.Exception, history[3].UnityLogType);
            Assert.AreEqual(LogLevel.Fatal, history[3].Level);
        }

        [Test]
        public void LogLevelsAndModules_EnforceStrictThreshold_SkipToStringWhenFiltered_AndPreserveTags()
        {
            bool prevIgnore = LogAssert.ignoreFailingMessages;
            LogAssert.ignoreFailingMessages = true;
            try
            {
            Debuger.cfg = new LogConfig { openLog = true, logSave = false, showFPS = false, openTime = false, showThreadID = false };
            LogEventHub.ClearHistory();

            // 文档验收样例：SetLogLevel(Warning) -> Info 被抑制，Warning/Error 各出现一次
            Debuger.SetLogLevel(LogLevel.Warning);
            Debuger.LogModule("Network", "连接服务器");
            ModuleLogger network = Debuger.GetLogger("Network");
            network.Warning("连接超时");
            network.Error("重试失败");

            List<LogEventRecord> h1 = LogEventHub.GetHistorySnapshot();
            Assert.AreEqual(2, h1.Count);
            Assert.AreEqual("连接超时", h1[0].RawMessage);
            Assert.AreEqual(LogLevel.Warning, h1[0].Level);
            Assert.AreEqual("Network", h1[0].Module);
            Assert.AreEqual("重试失败", h1[1].RawMessage);
            Assert.AreEqual(LogLevel.Error, h1[1].Level);

            // 被过滤的对象绝对不能调用 ToString()
            int toStringCalls = 0;
            CountingPayload probe = new CountingPayload(() => toStringCalls++);
            Debuger.Log(probe);
            Debuger.LogTrace(probe);
            Debuger.LogDebug(probe);
            network.Info(probe);
            Assert.AreEqual(0, toStringCalls, "被等级过滤的对象不得调用 ToString()");

            // 全局与模块取更严格阈值，Off 优先
            Debuger.SetLogLevel(LogLevel.Trace);
            Debuger.SetModuleLogLevel("Network", LogLevel.Error);
            network.Warning(probe);
            Assert.AreEqual(0, toStringCalls, "模块阈值更严格时不得调用 ToString()");
            network.Error(probe);
            Assert.AreEqual(1, toStringCalls);

            Debuger.SetModuleEnabled("Network", false);
            network.Fatal(probe);
            Assert.AreEqual(1, toStringCalls, "模块禁用后 Fatal 也应被抑制");

            // 不同模块同文独立，且颜色/开发者/模块互不冲突
            Debuger.RegisterDeveloper("小明", LogColor.Cyan);
            Debuger.SetModuleEnabled("Battle", true);
            LogEventHub.ClearHistory();
            Debuger.LogModule("Battle", LogColor.Cyan, "同步完成");
            Debuger.LogModule("UI", LogColor.Cyan, "同步完成");
            Debuger.LogFatal("致命状态仅记录不退出");

            List<LogEventRecord> h2 = LogEventHub.GetHistorySnapshot();
            Assert.AreEqual(3, h2.Count);
            Assert.AreEqual("Battle", h2[0].Module);
            Assert.AreEqual("小明", h2[0].Developer);
            Assert.AreEqual(LogColor.Cyan, h2[0].Color);
            Assert.AreEqual("UI", h2[1].Module);
            Assert.AreEqual(LogLevel.Fatal, h2[2].Level);
            }
            finally
            {
                LogAssert.ignoreFailingMessages = prevIgnore;
            }
        }

        [Test]
        public void RateLimiter_OnceIntervalLimitedConcurrencyInvalidArgsAndEviction_BehaveAccurately()
        {
            Debuger.cfg = new LogConfig { openLog = true, logSave = false, showFPS = false };
            LogEventHub.ClearHistory();

            double fakeNow = 100.0;
            LogRateLimiter.MonotonicSecondsProvider = () => fakeNow;

            // 1. 并发 1,000 次 Once 只输出 1 次；并发 1,000 次 Limited(5) 只输出 5 次
            Parallel.For(0, 1000, i =>
            {
                Debuger.LogOnceByKey("concurrent_once", $"dynamic_{i}");
                Debuger.LogLimitedByKey("concurrent_lim5", 5, $"dynamic_{i}");
            });

            List<LogEventRecord> afterConcurrent = LogEventHub.GetHistorySnapshot();
            int onceCount = afterConcurrent.Count(r => r.RawMessage.StartsWith("dynamic_"));
            Assert.AreEqual(6, onceCount, "1,000 并发 Once (1) + Limited(5) (5) 合计应严格输出 6 条");

            // 2. Interval 边界（可控时钟）
            LogEventHub.ClearHistory();
            Debuger.LogIntervalByKey("reconnect", 2.0f, "重连中");
            fakeNow = 101.99;
            Debuger.LogIntervalByKey("reconnect", 2.0f, "重连中"); // 抑制
            fakeNow = 102.0;
            Debuger.LogIntervalByKey("reconnect", 2.0f, "重连中"); // 放行并附带抑制数

            List<LogEventRecord> intervalLogs = LogEventHub.GetHistorySnapshot();
            Assert.AreEqual(2, intervalLogs.Count);
            StringAssert.Contains("抑制 1 条", intervalLogs[1].RawMessage);

            // 3. 非法参数（NaN / 负数 / 0 / +Infinity / N=0）不刷屏不抛异常
            LogEventHub.ClearHistory();
            for (int i = 0; i < 50; i++)
            {
                Debuger.LogLimitedByKey("zero_limit", 0, "never");
                Debuger.LogLimitedByKey("neg_limit", -3, "never");
                Debuger.LogIntervalByKey("nan_iv", float.NaN, "nan");
                Debuger.LogIntervalByKey("neg_iv", -5f, "neg");
                Debuger.LogIntervalByKey("inf_iv", float.PositiveInfinity, "inf");
            }

            List<LogEventRecord> invalidLogs = LogEventHub.GetHistorySnapshot();
            Assert.AreEqual(3, invalidLogs.Count, "N<=0 应输出 0 条；NaN/负数/+Infinity 在同一时刻各最多输出 1 条，绝不刷屏");

            // 4. 被等级过滤的消息不得消耗限频额度
            LogEventHub.ClearHistory();
            Debuger.SetLogLevel(LogLevel.Error);
            Debuger.LogOnceByKey("level_filtered_once", "ignored_info", LogLevel.Info);
            Debuger.SetLogLevel(LogLevel.Trace);
            Debuger.LogOnceByKey("level_filtered_once", "real_info", LogLevel.Info);
            Assert.AreEqual(1, LogEventHub.GetHistorySnapshot().Count, "被等级过滤的日志不应消耗 Once 额度");

            // 5. 容量淘汰（LRU 上限）后重新计数
            LogRateLimiter.MaxStateKeys = 16;
            LogEventHub.ClearHistory();
            Debuger.LogOnceByKey("evict_me", "first");
            for (int i = 0; i < 20; i++)
            {
                Debuger.LogOnceByKey($"filler_{i}", "x");
            }
            Debuger.LogOnceByKey("evict_me", "second_after_evict");
            Assert.AreEqual(2, LogEventHub.GetHistorySnapshot().Count(r => r.RawMessage == "first" || r.RawMessage == "second_after_evict"));

            // 6. 重复错误窗口汇总：保留首条、窗口内抑制、窗口结束或会话结束汇总一次且不重入
            LogEventHub.ClearHistory();
            Debuger.cfg.enableDuplicateErrorSummary = true;
            Debuger.cfg.duplicateSummaryWindowSeconds = 5f;
            bool prevIgnoreErr = LogAssert.ignoreFailingMessages;
            LogAssert.ignoreFailingMessages = true;
            try
            {
                Debuger.LogError("连接断开");
                fakeNow += 1.0;
                Debuger.LogError("连接断开");
                Debuger.LogError("连接断开");
            }
            finally
            {
                LogAssert.ignoreFailingMessages = prevIgnoreErr;
            }
            Assert.AreEqual(1, LogEventHub.GetHistorySnapshot().Count, "窗口内重复 Error 应只保留首条");

            Debuger.FlushDuplicateErrorSummaries();
            List<LogEventRecord> afterFlush = LogEventHub.GetHistorySnapshot();
            Assert.AreEqual(2, afterFlush.Count);
            Assert.AreEqual(LogEventSource.InternalDiagnostic, afterFlush[1].Source);
            StringAssert.Contains("共抑制 2 条", afterFlush[1].RawMessage);
        }

        [Test]
        public void CodeTiming_MeasuresNormalExceptionNestedBoundaryAndFixedSampleP95()
        {
            Debuger.cfg = new LogConfig { openLog = true, logSave = false, showFPS = false };
            LogEventHub.ClearHistory();

            long fakeTick = 0;
            CodeTimingTracker.TimestampProvider = () => fakeTick;
            CodeTimingTracker.TicksToMs = 1.0; // 1 tick = 1 ms 精确复算

            // 1. 阈值边界：等于阈值不告警，超出阈值输出 Warning；两者全部计入统计
            using (Debuger.Measure("BattleInit", 20f))
            {
                fakeTick += 20; // == 20ms -> 不告警
            }
            Assert.AreEqual(0, LogEventHub.GetHistorySnapshot().Count);

            using (Debuger.Measure("BattleInit", 20f))
            {
                fakeTick += 25; // > 20ms -> Warning
            }
            Assert.AreEqual(1, LogEventHub.GetHistorySnapshot().Count);
            Assert.AreEqual(LogLevel.Warning, LogEventHub.GetHistorySnapshot()[0].Level);

            // 2. 业务异常退出：仍记录耗时且绝不掩盖业务异常
            Assert.Throws<InvalidOperationException>(() =>
            {
                using (Debuger.Measure("BattleInit", 20f))
                {
                    fakeTick += 10;
                    throw new InvalidOperationException("business_boom");
                }
            });

            TimingStatSnapshot s = Debuger.GetTimingStats("BattleInit");
            Assert.IsNotNull(s);
            Assert.AreEqual(3, s.Count);
            Assert.AreEqual(10.0, s.MinMs, 1e-6);
            Assert.AreEqual(25.0, s.MaxMs, 1e-6);
            Assert.AreEqual(55.0, s.TotalMs, 1e-6);

            // 3. 嵌套同名与默认空结构体释放安全
            default(LogMeasureScope).Dispose();
            using (Debuger.Measure("NestedOp", 100f))
            {
                fakeTick += 5;
                using (Debuger.Measure("NestedOp", 100f))
                {
                    fakeTick += 10;
                }
                fakeTick += 5;
            }
            TimingStatSnapshot nested = Debuger.GetTimingStats("NestedOp");
            Assert.AreEqual(2, nested.Count);
            Assert.AreEqual(10.0, nested.MinMs, 1e-6);
            Assert.AreEqual(20.0, nested.MaxMs, 1e-6);

            // 4. 固定样本（1..100 ms）精确验证 P95 = 95 ms
            Debuger.ClearTimingStats();
            for (int ms = 1; ms <= 100; ms++)
            {
                CodeTimingTracker.RecordSample("Fixed100", ms);
            }
            TimingStatSnapshot p95Stat = Debuger.GetTimingStats("Fixed100");
            Assert.AreEqual(100, p95Stat.Count);
            Assert.AreEqual(1.0, p95Stat.MinMs, 1e-6);
            Assert.AreEqual(100.0, p95Stat.MaxMs, 1e-6);
            Assert.AreEqual(50.5, p95Stat.AverageMs, 1e-6);
            Assert.AreEqual(95.0, p95Stat.P95Ms, 1e-6);
        }

        [Test]
        public void LogRedirection_SkipsNewF02F03F04WrapperFrames()
        {
            string stack =
                "ZM.DebugerKit.ModuleLogger:Warning (object) (at Assets/ZMPackages/ZMDebuger/Runtime/LogSystem/Filtering/ModuleLogger.cs:40)\n" +
                "Debuger:EmitObject (ZM.DebugerKit.LogLevel,ZM.DebugerKit.LogColor,string,object) (at Assets/ZMPackages/ZMDebuger/Runtime/LogSystem/Debuger.LogApi.cs:78)\n" +
                "Game.Net.LoginClient:OnTimeout () (at Assets/Scripts/Net/LoginClient.cs:88)";

            bool resolved = LogRedirection.TryResolveBusinessFrame(stack, "Assets/ZMPackages/ZMDebuger", out string path, out int line);
            Assert.IsTrue(resolved);
            Assert.AreEqual("Assets/Scripts/Net/LoginClient.cs", path);
            Assert.AreEqual(88, line);
        }

        private sealed class CountingPayload
        {
            private readonly Action mOnToString;
            public CountingPayload(Action onToString) => mOnToString = onToString;
            public override string ToString()
            {
                mOnToString();
                return "EvaluatedPayload";
            }
        }
    }
}
