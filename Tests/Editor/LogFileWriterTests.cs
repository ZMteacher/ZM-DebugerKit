using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;

namespace ZM.DebugerKit.Tests.Editor
{
    public class LogFileWriterTests
    {
        private string mTempDir;

        [SetUp]
        public void SetUp()
        {
            mTempDir = Path.Combine(Path.GetTempPath(), "ZMDebugKitTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(mTempDir);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(mTempDir))
            {
                try
                {
                    Directory.Delete(mTempDir, true);
                }
                catch
                {
                    // 忽略临时目录锁延迟
                }
            }
        }

        [Test]
        public void NormalLoad_WritesAllEntriesWithoutDuplicatesOrDrops()
        {
            LogFileWriter writer = new LogFileWriter();
            LogFileWriter.Options options = CreateSilentOptions();
            writer.Start(mTempDir, "normal.log", options);

            const int total = 200;
            for (int i = 0; i < total; i++)
            {
                Assert.IsTrue(writer.Enqueue(new LogData
                {
                    type = i % 10 == 0 ? LogType.Error : LogType.Log,
                    log = $"Entry-{i:D4}",
                    trace = i % 20 == 0 ? "StackLine1\nStackLine2" : string.Empty
                }));
            }

            writer.Shutdown();

            Assert.AreEqual(0, writer.TotalDroppedCount);
            Assert.AreEqual(total, writer.TotalWrittenCount);
            Assert.IsFalse(writer.ShutdownTimedOut);
            Assert.IsNull(writer.FirstWriteException);

            string content = File.ReadAllText(Path.Combine(mTempDir, "normal.log"), Encoding.UTF8);
            for (int i = 0; i < total; i++)
            {
                StringAssert.Contains($"Entry-{i:D4}", content);
            }
        }

        [Test]
        public void MultiProducerConcurrency_DeliversExactUniqueEntries()
        {
            LogFileWriter writer = new LogFileWriter();
            LogFileWriter.Options options = CreateSilentOptions();
            options.MaxQueueCount = 5000;
            writer.Start(mTempDir, "concurrent.log", options);

            const int producerCount = 4;
            const int perProducer = 100;

            Task[] tasks = new Task[producerCount];
            for (int p = 0; p < producerCount; p++)
            {
                int pid = p;
                tasks[p] = Task.Run(() =>
                {
                    for (int i = 0; i < perProducer; i++)
                    {
                        writer.Enqueue(new LogData
                        {
                            type = LogType.Log,
                            log = $"P{pid}-M{i:D3}",
                            trace = string.Empty
                        });
                    }
                });
            }

            Assert.IsTrue(Task.WaitAll(tasks, TimeSpan.FromSeconds(10)));
            writer.Shutdown();

            Assert.AreEqual(producerCount * perProducer, writer.TotalWrittenCount);
            Assert.AreEqual(0, writer.TotalDroppedCount);
        }

        [Test]
        public void SingleOversizedEntry_TruncatedWithExplicitMarker()
        {
            LogFileWriter writer = new LogFileWriter();
            LogFileWriter.Options options = CreateSilentOptions();
            options.MaxQueueBytes = 4096;
            options.MaxSingleLogBytes = 512;
            writer.Start(mTempDir, "truncate.log", options);

            string hugeMessage = new string('X', 5000);
            string hugeTrace = new string('S', 5000);
            Assert.IsTrue(writer.Enqueue(new LogData
            {
                type = LogType.Error,
                log = hugeMessage,
                trace = hugeTrace
            }));

            writer.Shutdown();

            string content = File.ReadAllText(Path.Combine(mTempDir, "truncate.log"), Encoding.UTF8);
            StringAssert.Contains(LogFileWriter.TruncationMarker, content);
            Assert.Less(content.Length, 1024);
        }

        [Test]
        public void QueueSaturation_PreservesHighPriorityOverNormal_AndStaysBoundedWhenAllHighPriority()
        {
            ManualResetEventSlim gate = new ManualResetEventSlim(false);
            ManualResetEventSlim workerEnteredFirst = new ManualResetEventSlim(false);
            int hookCalls = 0;

            LogFileWriter writer = new LogFileWriter();
            LogFileWriter.Options options = CreateSilentOptions();
            // 1 条在写线程 in-flight（GateBlocker） + 4 条待写队列槽位 = 总容量 5
            options.MaxQueueCount = 5;
            options.MaxQueueBytes = 64 * 1024;
            options.BeforeWriteEntryHook = _ =>
            {
                if (Interlocked.Increment(ref hookCalls) == 1)
                {
                    workerEnteredFirst.Set();
                    gate.Wait(TimeSpan.FromSeconds(5));
                }
            };

            writer.Start(mTempDir, "priority.log", options);

            // 放入首条把写线程卡在 gate 上
            Assert.IsTrue(writer.Enqueue(new LogData { type = LogType.Log, log = "GateBlocker" }));
            Assert.IsTrue(workerEnteredFirst.Wait(TimeSpan.FromSeconds(3)));

            // 填满 4 条普通日志
            for (int i = 0; i < 4; i++)
            {
                Assert.IsTrue(writer.Enqueue(new LogData { type = LogType.Log, log = $"Normal-{i}" }));
            }

            // 再来普通日志应被直接丢弃
            Assert.IsFalse(writer.Enqueue(new LogData { type = LogType.Log, log = "Normal-Overflow" }));

            // 高优先级 Error 应挤出旧普通日志并成功入队
            Assert.IsTrue(writer.Enqueue(new LogData { type = LogType.Error, log = "Critical-Error-1" }));
            Assert.IsTrue(writer.Enqueue(new LogData { type = LogType.Exception, log = "Critical-Exception-2" }));
            Assert.IsTrue(writer.Enqueue(new LogData { type = LogType.Assert, log = "Critical-Assert-3" }));
            Assert.IsTrue(writer.Enqueue(new LogData { type = LogType.Error, log = "Critical-Error-4" }));

            // 队列现已 100% 满载高优先级日志，再来高优先级仍必须有界丢弃
            Assert.IsFalse(writer.Enqueue(new LogData { type = LogType.Error, log = "Critical-Error-Overflow" }));
            Assert.LessOrEqual(writer.PeakQueueCount, 5);

            gate.Set();
            writer.Shutdown();
            gate.Dispose();
            workerEnteredFirst.Dispose();

            Assert.GreaterOrEqual(writer.TotalDroppedLog, 5);
            Assert.AreEqual(1, writer.TotalDroppedError);

            string content = File.ReadAllText(Path.Combine(mTempDir, "priority.log"), Encoding.UTF8);
            StringAssert.Contains("Critical-Error-1", content);
            StringAssert.Contains("Critical-Exception-2", content);
            StringAssert.Contains("Critical-Assert-3", content);
            StringAssert.Contains("Critical-Error-4", content);
            StringAssert.DoesNotContain("Critical-Error-Overflow", content);
            StringAssert.Contains("已汇总丢弃日志", content);
        }

        [Test]
        public void SlowDiskShutdown_RespectsTimeoutReportsRemaining_AndReleasesCleanlyWhenWorkerFinishes()
        {
            ManualResetEventSlim releaseSlowWrite = new ManualResetEventSlim(false);
            ManualResetEventSlim firstWriteStarted = new ManualResetEventSlim(false);
            List<string> warnings = new List<string>();

            LogFileWriter writer = new LogFileWriter();
            LogFileWriter.Options options = CreateSilentOptions(warnings);
            options.ShutdownFlushTimeoutMs = 80;
            options.BeforeWriteEntryHook = _ =>
            {
                firstWriteStarted.Set();
                releaseSlowWrite.Wait(TimeSpan.FromSeconds(5));
            };

            writer.Start(mTempDir, "slow.log", options);
            for (int i = 0; i < 5; i++)
            {
                writer.Enqueue(new LogData { type = LogType.Log, log = $"Slow-{i}" });
            }

            Assert.IsTrue(firstWriteStarted.Wait(TimeSpan.FromSeconds(3)));

            // 有限等待超时，不应无限阻塞，也不应抛 ObjectDisposedException
            Assert.DoesNotThrow(() => writer.Shutdown());
            Assert.IsTrue(writer.ShutdownTimedOut);
            Assert.Greater(writer.RemainingOnShutdownTimeout, 0);
            Assert.IsNotEmpty(warnings);

            // 重复 Shutdown 保持幂等
            Assert.DoesNotThrow(() => writer.Shutdown());

            // 释放慢盘后，后台线程应自行干净结束，无未捕获异常
            releaseSlowWrite.Set();
            DateTime deadline = DateTime.UtcNow.AddSeconds(3);
            while (writer.IsWorkerAlive && DateTime.UtcNow < deadline)
            {
                Thread.Sleep(20);
            }

            Assert.IsFalse(writer.IsWorkerAlive);
            Assert.IsNull(writer.FirstWriteException);

            releaseSlowWrite.Dispose();
            firstWriteStarted.Dispose();
        }

        [Test]
        public void WriteFailure_RetainsFirstExceptionReportsOnce_AndDoesNotCrash()
        {
            List<string> errors = new List<string>();
            LogFileWriter writer = new LogFileWriter();
            LogFileWriter.Options options = CreateSilentOptions(errors: errors);
            options.BeforeWriteEntryHook = _ => throw new IOException("Simulated disk full");

            writer.Start(mTempDir, "fail.log", options);
            writer.Enqueue(new LogData { type = LogType.Log, log = "TriggerFail-1" });
            writer.Enqueue(new LogData { type = LogType.Log, log = "TriggerFail-2" });

            DateTime deadline = DateTime.UtcNow.AddSeconds(3);
            while (writer.IsAcceptingLogs && DateTime.UtcNow < deadline)
            {
                Thread.Sleep(20);
            }

            writer.Shutdown();

            Assert.IsNotNull(writer.FirstWriteException);
            Assert.IsInstanceOf<IOException>(writer.FirstWriteException);
            StringAssert.Contains("Simulated disk full", writer.FirstWriteException.Message);
            Assert.AreEqual(1, errors.Count, "写入失败诊断应限频，避免重复刷屏。");
        }

        [Test]
        public void InitFailure_RollsBackCleanly_AndAllowsSubsequentRetry()
        {
            // 创建一个与目标目录同名的普通文件，使后台 Directory.CreateDirectory 必然失败
            string blockedPath = Path.Combine(mTempDir, "occupied_as_file");
            File.WriteAllText(blockedPath, "not a directory");

            LogFileWriter failedWriter = new LogFileWriter();
            failedWriter.Start(blockedPath, "init_fail.log", CreateSilentOptions());
            Assert.IsTrue(failedWriter.WaitForInitialization(3000));
            Assert.AreEqual(LogWriterState.Failed, failedWriter.State);
            Assert.IsInstanceOf<IOException>(failedWriter.FirstWriteException);
            Assert.DoesNotThrow(() => failedWriter.Shutdown());

            // 换回合法目录重试成功
            string validDir = Path.Combine(mTempDir, "retry_ok");
            LogFileWriter okWriter = new LogFileWriter();
            Assert.DoesNotThrow(() => okWriter.Start(validDir, "retry.log", CreateSilentOptions()));
            Assert.IsTrue(okWriter.WaitForInitialization(3000));
            Assert.AreEqual(LogWriterState.Ready, okWriter.State);
            okWriter.Enqueue(new LogData { type = LogType.Log, log = "RetrySuccess" });
            okWriter.Shutdown();

            StringAssert.Contains("RetrySuccess", File.ReadAllText(Path.Combine(validDir, "retry.log"), Encoding.UTF8));
        }

        [Test]
        public void ByteRotationAndManagedCleanup_PreservesUnrelatedAndPreUpgradeLogFiles()
        {
            // 预先混放其他模块日志与升级前历史日志
            string unrelatedLog = Path.Combine(mTempDir, "other_sdk.log");
            string legacyHistoryLog = Path.Combine(mTempDir, "MyApp 2020-01-01 00-00-00-000.log");
            File.WriteAllText(unrelatedLog, "unrelated content");
            File.WriteAllText(legacyHistoryLog, "legacy history content");
            File.SetLastWriteTimeUtc(unrelatedLog, DateTime.UtcNow.AddDays(-30));
            File.SetLastWriteTimeUtc(legacyHistoryLog, DateTime.UtcNow.AddDays(-30));

            LogFileWriter writer = new LogFileWriter();
            LogFileWriter.Options options = CreateSilentOptions();
            options.MaxFileSizeBytes = 300;
            options.MaxManagedFileCount = 3;
            options.MaxFileRetentionDays = 7;

            writer.Start(mTempDir, "session.log", options);
            for (int i = 0; i < 30; i++)
            {
                writer.Enqueue(new LogData
                {
                    type = LogType.Log,
                    log = $"RotatePayload-{i:D2}-" + new string('A', 80)
                });
            }

            writer.Shutdown();

            // 无关文件与升级前历史文件必须原样保留
            Assert.IsTrue(File.Exists(unrelatedLog), "无关模块日志不得被删除");
            Assert.IsTrue(File.Exists(legacyHistoryLog), "升级前历史日志不得被删除");

            // 受管文件应轮转出 .partNNN.log 分片，且总受管文件数不超过 3
            string[] sessionShards = Directory.GetFiles(mTempDir, "session*.log");
            Assert.LessOrEqual(sessionShards.Length, 3, "受管日志文件总数不应超过 MaxManagedFileCount");
            Assert.IsTrue(sessionShards.Any(p => Path.GetFileName(p).Contains(".part")), "应产生可识别的分片后缀 .partNNN.log");
        }

        [Test]
        public void RetentionDaysCleanup_DeletesExpiredManagedFileOnly()
        {
            DateTime baseTime = new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);

            // 第一次会话产生受管文件 old_session.log
            LogFileWriter first = new LogFileWriter();
            LogFileWriter.Options firstOptions = CreateSilentOptions();
            firstOptions.UtcNowProvider = () => baseTime;
            first.Start(mTempDir, "old_session.log", firstOptions);
            first.Enqueue(new LogData { type = LogType.Log, log = "OldEntry" });
            first.Shutdown();

            string oldFilePath = Path.Combine(mTempDir, "old_session.log");
            File.SetLastWriteTimeUtc(oldFilePath, baseTime);

            // 同期存在一个未入清单的用户文件，时间更老
            string userFile = Path.Combine(mTempDir, "user_custom.log");
            File.WriteAllText(userFile, "keep me");
            File.SetLastWriteTimeUtc(userFile, baseTime.AddDays(-100));

            // 10 天后启动第二次会话（保留 7 天）
            LogFileWriter second = new LogFileWriter();
            LogFileWriter.Options secondOptions = CreateSilentOptions();
            secondOptions.MaxFileRetentionDays = 7;
            secondOptions.UtcNowProvider = () => baseTime.AddDays(10);
            second.Start(mTempDir, "new_session.log", secondOptions);
            second.Shutdown();

            Assert.IsFalse(File.Exists(oldFilePath), "超过保留天数的受管已关闭日志应被清理");
            Assert.IsTrue(File.Exists(userFile), "非受管用户日志即使过期也必须原样保留");
            Assert.IsTrue(File.Exists(Path.Combine(mTempDir, "new_session.log")));
        }

        [Test]
        public void CorruptedOrTraversalManifest_SkipsDeletionAndWarns()
        {
            string outsideFile = Path.Combine(Path.GetTempPath(), "zm_outside_" + Guid.NewGuid().ToString("N") + ".log");
            File.WriteAllText(outsideFile, "do not touch");

            string oldManaged = Path.Combine(mTempDir, "old_valid.log");
            File.WriteAllText(oldManaged, "old valid");
            File.SetLastWriteTimeUtc(oldManaged, DateTime.UtcNow.AddDays(-30));

            try
            {
                string manifestPath = Path.Combine(mTempDir, LogFileWriter.ManifestFileName);
                File.WriteAllLines(manifestPath, new[]
                {
                    "../" + Path.GetFileName(outsideFile),
                    "old_valid.log"
                }, new UTF8Encoding(false));

                List<string> warnings = new List<string>();
                LogFileWriter writer = new LogFileWriter();
                LogFileWriter.Options options = CreateSilentOptions(warnings);
                options.MaxFileRetentionDays = 1;
                writer.Start(mTempDir, "safe.log", options);
                writer.Shutdown();

                Assert.IsTrue(File.Exists(outsideFile), "路径穿越目标文件绝不可被删除");
                Assert.IsTrue(File.Exists(oldManaged), "清单损坏时应跳过自动清理以策安全");
                Assert.IsNotEmpty(warnings, "清单异常时应给出诊断提示");
            }
            finally
            {
                if (File.Exists(outsideFile))
                {
                    File.Delete(outsideFile);
                }
            }
        }

        [Test]
        public void OwnershipCountLimit_CorruptedManifestTwoRunsAndReplacedFiles_NeverDeletesUnmanaged()
        {
            string plainTextFile = Path.Combine(mTempDir, "notes.txt");
            string otherModuleLog = Path.Combine(mTempDir, "other_sdk.log");
            string legacyLog = Path.Combine(mTempDir, "MyApp 2020-01-01 00-00-00-000.log");
            string preExistingSameName = Path.Combine(mTempDir, "session.log");
            string outsideFile = Path.Combine(Path.GetTempPath(), "zm_escape_" + Guid.NewGuid().ToString("N") + ".log");

            File.WriteAllText(plainTextFile, "plain-note-content", Encoding.UTF8);
            File.WriteAllText(otherModuleLog, "other-module-log", Encoding.UTF8);
            File.WriteAllText(legacyLog, "legacy-v1-log", Encoding.UTF8);
            File.WriteAllText(preExistingSameName, "user-preexisting-session", Encoding.UTF8);
            File.WriteAllText(outsideFile, "outside-file-content", Encoding.UTF8);

            try
            {
                // 故意污染清单：混入普通文本、其他模块日志、旧版纯文件名和非法路径
                string manifestPath = Path.Combine(mTempDir, LogFileWriter.ManifestFileName);
                File.WriteAllLines(manifestPath, new[]
                {
                    "notes.txt",
                    "other_sdk.log",
                    "MyApp 2020-01-01 00-00-00-000.log",
                    "../" + Path.GetFileName(outsideFile)
                }, new UTF8Encoding(false));

                // 第 1 次启动：触发轮转且 MaxManagedFileCount = 1
                LogFileWriter run1 = new LogFileWriter();
                LogFileWriter.Options opts1 = CreateSilentOptions();
                opts1.MaxManagedFileCount = 1;
                opts1.MaxFileSizeBytes = 256;
                run1.Start(mTempDir, "session.log", opts1);
                Assert.IsTrue(run1.WaitForInitialization(3000));
                string run1FirstFile = run1.CurrentFilePath;
                Assert.AreNotEqual(
                    Path.GetFullPath(preExistingSameName),
                    Path.GetFullPath(run1FirstFile),
                    "遇到同名非受管文件时必须另选不冲突文件名，不得追加或接管");
                for (int i = 0; i < 6; i++)
                {
                    run1.Enqueue(new LogData { type = LogType.Log, log = $"Run1-{i}-" + new string('R', 90) });
                }
                run1.Shutdown();
                string replacedTarget = run1.CurrentFilePath;

                // 用外部内容替换掉框架刚关闭的文件（模拟同名替换文件）
                Assert.IsTrue(File.Exists(replacedTarget), "run1 最终关闭的受管文件应存在");
                File.WriteAllText(replacedTarget, "externally-replaced-content", Encoding.UTF8);

                // 第 2 次启动：再次触发 MaxManagedFileCount = 1 与轮转
                LogFileWriter run2 = new LogFileWriter();
                LogFileWriter.Options opts2 = CreateSilentOptions();
                opts2.MaxManagedFileCount = 1;
                opts2.MaxFileSizeBytes = 256;
                run2.Start(mTempDir, "session.log", opts2);
                for (int i = 0; i < 6; i++)
                {
                    run2.Enqueue(new LogData { type = LogType.Log, log = $"Run2-{i}-" + new string('S', 90) });
                }
                run2.Shutdown();

                // 所有非受管及同名替换文件的内容必须原封不动
                Assert.AreEqual("plain-note-content", File.ReadAllText(plainTextFile, Encoding.UTF8));
                Assert.AreEqual("other-module-log", File.ReadAllText(otherModuleLog, Encoding.UTF8));
                Assert.AreEqual("legacy-v1-log", File.ReadAllText(legacyLog, Encoding.UTF8));
                Assert.AreEqual("user-preexisting-session", File.ReadAllText(preExistingSameName, Encoding.UTF8));
                Assert.AreEqual("outside-file-content", File.ReadAllText(outsideFile, Encoding.UTF8));
                Assert.AreEqual("externally-replaced-content", File.ReadAllText(replacedTarget, Encoding.UTF8), "同名替换文件不得被误删");
            }
            finally
            {
                if (File.Exists(outsideFile)) File.Delete(outsideFile);
            }
        }

        [Test]
        public void OwnershipRetentionExpiry_CorruptedManifestTwoRunsAndReplacedFiles_NeverDeletesUnmanaged()
        {
            DateTime baseTime = new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);

            string plainTextFile = Path.Combine(mTempDir, "notes.txt");
            string otherModuleLog = Path.Combine(mTempDir, "other_sdk.log");
            string legacyLog = Path.Combine(mTempDir, "MyApp 2020-01-01 00-00-00-000.log");
            File.WriteAllText(plainTextFile, "old-plain", Encoding.UTF8);
            File.WriteAllText(otherModuleLog, "old-other", Encoding.UTF8);
            File.WriteAllText(legacyLog, "old-legacy", Encoding.UTF8);
            File.SetLastWriteTimeUtc(plainTextFile, baseTime.AddDays(-30));
            File.SetLastWriteTimeUtc(otherModuleLog, baseTime.AddDays(-30));
            File.SetLastWriteTimeUtc(legacyLog, baseTime.AddDays(-30));

            // 写入旧版纯文件名清单
            string manifestPath = Path.Combine(mTempDir, LogFileWriter.ManifestFileName);
            File.WriteAllLines(manifestPath, new[] { "notes.txt", "other_sdk.log", "MyApp 2020-01-01 00-00-00-000.log" }, new UTF8Encoding(false));

            // 第 1 次真实受管会话写入两个文件：一个后续被替换，一个保持真实受管
            LogFileWriter realA = new LogFileWriter();
            LogFileWriter.Options optsA = CreateSilentOptions();
            optsA.UtcNowProvider = () => baseTime;
            realA.Start(mTempDir, "managed_replaced.log", optsA);
            realA.Enqueue(new LogData { type = LogType.Log, log = "OriginalManagedContent" });
            realA.Shutdown();

            LogFileWriter realB = new LogFileWriter();
            LogFileWriter.Options optsB = CreateSilentOptions();
            optsB.UtcNowProvider = () => baseTime;
            realB.Start(mTempDir, "managed_genuine.log", optsB);
            realB.Enqueue(new LogData { type = LogType.Log, log = "GenuineManagedContent" });
            realB.Shutdown();

            string replacedPath = Path.Combine(mTempDir, "managed_replaced.log");
            string genuinePath = Path.Combine(mTempDir, "managed_genuine.log");

            // 外部覆盖 managed_replaced.log（同名替换，长度甚至与原内容不同或相同）
            File.WriteAllText(replacedPath, "user-overwrote-this-file", Encoding.UTF8);
            File.SetLastWriteTimeUtc(replacedPath, baseTime);
            File.SetLastWriteTimeUtc(genuinePath, baseTime);

            // 10 天后连续启动两次（保留 7 天）
            for (int run = 0; run < 2; run++)
            {
                LogFileWriter later = new LogFileWriter();
                LogFileWriter.Options optsLater = CreateSilentOptions();
                optsLater.MaxFileRetentionDays = 7;
                optsLater.UtcNowProvider = () => baseTime.AddDays(10 + run);
                later.Start(mTempDir, $"later_{run}.log", optsLater);
                later.Enqueue(new LogData { type = LogType.Log, log = $"LaterEntry-{run}" });
                later.Shutdown();
            }

            // 真实受管的过期文件应被清理
            Assert.IsFalse(File.Exists(genuinePath), "真实受管的过期已关闭日志应按天数清理");

            // 非受管文件与同名替换文件均必须完整保留
            Assert.AreEqual("old-plain", File.ReadAllText(plainTextFile, Encoding.UTF8));
            Assert.AreEqual("old-other", File.ReadAllText(otherModuleLog, Encoding.UTF8));
            Assert.AreEqual("old-legacy", File.ReadAllText(legacyLog, Encoding.UTF8));
            Assert.AreEqual("user-overwrote-this-file", File.ReadAllText(replacedPath, Encoding.UTF8));
        }

        [Test]
        public void ContentFilter_FailClosedAcrossBodyTraceNullAndRecovery_NeverLeaksSecretToFilesOrDiagnostics()
        {
            const string bodySecret = "SECRET_BODY_ALPHA_991";
            const string bodyExSecret = "SECRET_BODY_EX_992";
            const string traceSecret = "SECRET_TRACE_BETA_993";
            const string traceExSecret = "SECRET_TRACE_EX_994";
            const string bothBodySecret = "SECRET_BOTH_BODY_995";
            const string bothTraceSecret = "SECRET_BOTH_TRACE_996";
            const string normalSecret = "SECRET_NORMAL_997";

            List<string> warnings = new List<string>();
            List<string> errors = new List<string>();
            LogFileWriter writer = new LogFileWriter();
            LogFileWriter.Options options = CreateSilentOptions(warnings, errors);
            options.MaxFileSizeBytes = 256; // 强制跨分片验证
            options.ContentFilter = text =>
            {
                if (text.Contains(bodySecret))
                {
                    throw new InvalidOperationException("leak-in-ex: " + bodyExSecret);
                }
                if (text.Contains(traceSecret))
                {
                    throw new ArgumentException("leak-in-ex: " + traceExSecret);
                }
                if (text.Contains(bothBodySecret) || text.Contains(bothTraceSecret))
                {
                    throw new InvalidOperationException("leak-both: " + bothBodySecret + " " + bothTraceSecret);
                }
                if (text.Contains("RETURN_NULL"))
                {
                    return null;
                }
                return text.Replace(normalSecret, "***REDACTED***");
            };

            writer.Start(mTempDir, "filtered_failclosed.log", options);

            // 1. 仅正文失败，堆栈正常过滤
            writer.Enqueue(new LogData { type = LogType.Error, log = "BodyFail " + bodySecret, trace = "TraceSafe " + normalSecret });
            // 2. 仅堆栈失败，正文正常过滤
            writer.Enqueue(new LogData { type = LogType.Error, log = "BodySafe " + normalSecret, trace = "TraceFail " + traceSecret });
            // 3. 正文与堆栈同时失败
            writer.Enqueue(new LogData { type = LogType.Error, log = "BothFail " + bothBodySecret, trace = "BothFail " + bothTraceSecret });
            // 4. 回调返回 null -> 视为空内容
            writer.Enqueue(new LogData { type = LogType.Log, log = "RETURN_NULL_BODY", trace = "RETURN_NULL_TRACE" });
            // 5. 失败后继续处理后续正常日志
            writer.Enqueue(new LogData { type = LogType.Log, log = "AfterRecovery " + normalSecret, trace = "RecoveryTrace " + normalSecret });

            writer.Shutdown();
            Assert.IsFalse(writer.ShutdownTimedOut);
            Assert.IsNull(writer.FirstWriteException);

            // 合并所有日志分片内容
            string[] shards = Directory.GetFiles(mTempDir, "filtered_failclosed*.log");
            Assert.IsNotEmpty(shards);
            string allFileContent = string.Join("\n", shards.Select(f => File.ReadAllText(f, Encoding.UTF8)));
            string allDiagnostics = string.Join("\n", warnings.Concat(errors));

            // 断言任何分片与任何诊断中均不含任何合成敏感原文或异常消息
            string[] forbiddenSecrets = { bodySecret, bodyExSecret, traceSecret, traceExSecret, bothBodySecret, bothTraceSecret, normalSecret };
            foreach (string secret in forbiddenSecrets)
            {
                StringAssert.DoesNotContain(secret, allFileContent, $"日志分片中不得泄漏敏感原文：{secret}");
                StringAssert.DoesNotContain(secret, allDiagnostics, $"框架诊断中不得泄漏敏感原文：{secret}");
            }

            // 断言占位符、正常字段过滤、后续恢复写入以及告警限频
            StringAssert.Contains(LogFileWriter.ContentFilterFailedMarker, allFileContent);
            StringAssert.Contains("TraceSafe ***REDACTED***", allFileContent);
            StringAssert.Contains("BodySafe ***REDACTED***", allFileContent);
            StringAssert.Contains("AfterRecovery ***REDACTED***", allFileContent);
            StringAssert.Contains("RecoveryTrace ***REDACTED***", allFileContent);
            Assert.AreEqual(1, warnings.Count, "过滤器失败告警应按写入器限频为 1 次");
            Assert.IsEmpty(errors);
        }

        [Test]
        public void ContentFilter_NullFilter_PreservesOriginalContent()
        {
            LogFileWriter writer = new LogFileWriter();
            LogFileWriter.Options options = CreateSilentOptions();
            options.ContentFilter = null;
            writer.Start(mTempDir, "nofilter.log", options);
            writer.Enqueue(new LogData { type = LogType.Log, log = "RawLine123", trace = "RawTrace456" });
            writer.Shutdown();

            string content = File.ReadAllText(Path.Combine(mTempDir, "nofilter.log"), Encoding.UTF8);
            StringAssert.Contains("RawLine123", content);
            StringAssert.Contains("RawTrace456", content);
        }

        [Test]
        public void AsyncInit_StartReturnsImmediatelyWhileBlocked_AndDrainsEarlyLogsInOrderWithoutLoss()
        {
            ManualResetEventSlim initEntered = new ManualResetEventSlim(false);
            ManualResetEventSlim allowInitFinish = new ManualResetEventSlim(false);

            LogFileWriter writer = new LogFileWriter();
            LogFileWriter.Options options = CreateSilentOptions();
            options.BeforeInitHook = () =>
            {
                initEntered.Set();
                allowInitFinish.Wait(TimeSpan.FromSeconds(5));
            };

            System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
            writer.Start(mTempDir, "async_init.log", options);
            sw.Stop();

            Assert.Less(sw.ElapsedMilliseconds, 200, "Start 必须在后台初始化完成前立即返回，不得阻塞主线程");
            Assert.IsTrue(initEntered.Wait(TimeSpan.FromSeconds(3)), "后台线程应进入初始化阶段");
            Assert.AreEqual(LogWriterState.Starting, writer.State);

            // 在文件尚未就绪期间写入有序编号日志
            const int count = 50;
            for (int i = 0; i < count; i++)
            {
                Assert.IsTrue(writer.Enqueue(new LogData { type = LogType.Log, log = $"EarlySeq-{i:D3}" }));
            }

            allowInitFinish.Set();
            Assert.IsTrue(writer.WaitForInitialization(3000));
            Assert.AreEqual(LogWriterState.Ready, writer.State);

            writer.Shutdown();
            initEntered.Dispose();
            allowInitFinish.Dispose();

            Assert.AreEqual(0, writer.TotalDroppedCount);
            Assert.AreEqual(count, writer.TotalWrittenCount);

            string content = File.ReadAllText(Path.Combine(mTempDir, "async_init.log"), Encoding.UTF8);
            int lastPos = -1;
            for (int i = 0; i < count; i++)
            {
                int pos = content.IndexOf($"EarlySeq-{i:D3}", StringComparison.Ordinal);
                Assert.Greater(pos, lastPos, $"EarlySeq-{i:D3} 缺失或乱序");
                lastPos = pos;
            }
        }

        [Test]
        public void AsyncInit_FailureTransitionsToFailedWithUnwrittenCount_AndAllowsCleanRetry()
        {
            string blockedPath = Path.Combine(mTempDir, "blocked_file");
            File.WriteAllText(blockedPath, "file-not-dir");

            List<string> errors = new List<string>();
            LogFileWriter failed = new LogFileWriter();
            LogFileWriter.Options failOpts = CreateSilentOptions(errors: errors);
            failed.Start(blockedPath, "fail_async.log", failOpts);
            failed.Enqueue(new LogData { type = LogType.Error, log = "EarlyBeforeFail" });

            Assert.IsTrue(failed.WaitForInitialization(3000));
            Assert.AreEqual(LogWriterState.Failed, failed.State);
            Assert.IsNotNull(failed.FirstWriteException);
            Assert.AreEqual(1, errors.Count);
            Assert.DoesNotThrow(() => failed.Shutdown());

            // 显式重试到合法目录
            string validDir = Path.Combine(mTempDir, "retry_async_ok");
            LogFileWriter ok = new LogFileWriter();
            ok.Start(validDir, "retry_async.log", CreateSilentOptions());
            ok.Enqueue(new LogData { type = LogType.Log, log = "RetryAsyncOk" });
            Assert.IsTrue(ok.WaitForInitialization(3000));
            Assert.AreEqual(LogWriterState.Ready, ok.State);
            ok.Shutdown();

            StringAssert.Contains("RetryAsyncOk", File.ReadAllText(Path.Combine(validDir, "retry_async.log"), Encoding.UTF8));
        }

        [Test]
        public void LazyCleanup_RecentFilesWithinLimit_PerformsZeroHistoryContentReads()
        {
            // 先创建 4 个近期已关闭受管文件（默认 MaxManagedFileCount = 5，加第 5 个当前文件后无需删除）
            for (int i = 0; i < 4; i++)
            {
                LogFileWriter prev = new LogFileWriter();
                LogFileWriter.Options prevOpts = CreateSilentOptions();
                prevOpts.MaxManagedFileCount = 5;
                prev.Start(mTempDir, $"recent_{i}.log", prevOpts);
                prev.Enqueue(new LogData { type = LogType.Log, log = $"Payload-{i}-" + new string('Z', 2000) });
                Assert.IsTrue(prev.WaitForInitialization(3000));
                prev.Shutdown();
            }

            // 第 5 次启动：4 个近期历史 + 1 个当前 = 5 <= 5，必须完全跳过历史文件内容读取
            LogFileWriter fifth = new LogFileWriter();
            LogFileWriter.Options fifthOpts = CreateSilentOptions();
            fifthOpts.MaxManagedFileCount = 5;
            fifth.Start(mTempDir, "recent_4.log", fifthOpts);
            Assert.IsTrue(fifth.WaitForInitialization(3000));
            fifth.Shutdown();

            Assert.AreEqual(0, fifth.HistoryFilesReadCount, "无待删候选时不得读取任何历史文件内容");
            Assert.AreEqual(0, fifth.HistoryBytesReadTotal, "无待删候选时历史读取字节必须为 0");
        }

        [Test]
        public void LazyCleanup_FailedCandidateRecalculatesQuota_DoesNotOverDeleteNewerGenuineFile()
        {
            DateTime t0 = new DateTime(2026, 7, 1, 0, 0, 0, DateTimeKind.Utc);

            // 创建两个真实受管文件：oldest 和 newer
            LogFileWriter w1 = new LogFileWriter();
            var o1 = CreateSilentOptions();
            o1.MaxManagedFileCount = 5;
            o1.UtcNowProvider = () => t0;
            w1.Start(mTempDir, "oldest.log", o1);
            w1.Enqueue(new LogData { type = LogType.Log, log = "OldestOriginal" });
            w1.Shutdown();

            LogFileWriter w2 = new LogFileWriter();
            var o2 = CreateSilentOptions();
            o2.MaxManagedFileCount = 5;
            o2.UtcNowProvider = () => t0.AddMinutes(1);
            w2.Start(mTempDir, "newer.log", o2);
            w2.Enqueue(new LogData { type = LogType.Log, log = "NewerOriginal" });
            w2.Shutdown();

            string oldestPath = Path.Combine(mTempDir, "oldest.log");
            string newerPath = Path.Combine(mTempDir, "newer.log");
            File.SetLastWriteTimeUtc(oldestPath, t0);
            File.SetLastWriteTimeUtc(newerPath, t0.AddMinutes(1));

            // 用外部内容替换 oldest.log（保持相同长度或不同长度均可）
            File.WriteAllText(oldestPath, "REPLACED_OLDEST_FILE_CONTENT", Encoding.UTF8);
            File.SetLastWriteTimeUtc(oldestPath, t0);

            // 启动第 3 个文件，限制 MaxManagedFileCount = 2（最多 1 个历史 + 1 个当前）
            // oldest 校验失败被移出受管后，仅剩 newer + active = 2 <= 2，绝不可为了凑数删掉 newer！
            LogFileWriter w3 = new LogFileWriter();
            var o3 = CreateSilentOptions();
            o3.MaxManagedFileCount = 2;
            o3.UtcNowProvider = () => t0.AddMinutes(2);
            w3.Start(mTempDir, "current.log", o3);
            Assert.IsTrue(w3.WaitForInitialization(3000));
            w3.Shutdown();

            Assert.IsTrue(File.Exists(oldestPath), "被外部替换的 oldest.log 必须保留");
            Assert.IsTrue(File.Exists(newerPath), "重算受管数量后 newer.log 在限额内，不得为了凑数被删");
            Assert.AreEqual(0, w3.HistoryFilesReadCount, "长度失配的 oldest 在元数据阶段即可剔除，无需读取 newer 内容");
        }

        [Test]
        public void OwnershipProtection_EmptyLogMispointedManifestReplacedSameTimestampAndExternalWriteLock()
        {
            // 场景 1 & 2：空日志关闭后，清单错指到另一空文件 & 原位替换为同时间戳空文件
            LogFileWriter emptyWriter = new LogFileWriter();
            var optsEmpty = CreateSilentOptions();
            optsEmpty.MaxManagedFileCount = 5;
            emptyWriter.Start(mTempDir, "empty_orig.log", optsEmpty);
            Assert.IsTrue(emptyWriter.WaitForInitialization(3000));
            emptyWriter.Shutdown();

            string emptyOrigPath = Path.Combine(mTempDir, "empty_orig.log");
            string otherEmptyPath = Path.Combine(mTempDir, "other_empty.log");
            Assert.IsTrue(File.Exists(emptyOrigPath));
            DateTime origCreated = File.GetCreationTimeUtc(emptyOrigPath);
            DateTime origWritten = File.GetLastWriteTimeUtc(emptyOrigPath);

            // 创建另一个空 .log
            File.WriteAllBytes(otherEmptyPath, Array.Empty<byte>());
            File.SetCreationTimeUtc(otherEmptyPath, origCreated);
            File.SetLastWriteTimeUtc(otherEmptyPath, origWritten);

            // 1) 把清单中 empty_orig.log 错指到 other_empty.log，连续启动两次 MaxManagedFileCount=1
            string manifestPath = Path.Combine(mTempDir, LogFileWriter.ManifestFileName);
            string manifestText = File.ReadAllText(manifestPath, Encoding.UTF8);
            File.WriteAllText(manifestPath, manifestText.Replace("empty_orig.log", "other_empty.log"), new UTF8Encoding(false));

            for (int r = 0; r < 2; r++)
            {
                LogFileWriter check1 = new LogFileWriter();
                var o = CreateSilentOptions();
                o.MaxManagedFileCount = 1;
                check1.Start(mTempDir, $"after_mispoint_{r}.log", o);
                Assert.IsTrue(check1.WaitForInitialization(3000));
                check1.Shutdown();
            }
            Assert.IsTrue(File.Exists(otherEmptyPath), "清单错指到另一个空 .log 时绝不可误删");

            // 2) 创建第二个真实空日志，移走并在原位放同名同时间戳新空文件，连续启动两次 MaxManagedFileCount=1
            LogFileWriter empty2 = new LogFileWriter();
            var oEmpty2 = CreateSilentOptions();
            oEmpty2.MaxManagedFileCount = 5;
            empty2.Start(mTempDir, "empty_swap.log", oEmpty2);
            Assert.IsTrue(empty2.WaitForInitialization(3000));
            empty2.Shutdown();

            string swapPath = Path.Combine(mTempDir, "empty_swap.log");
            DateTime swapCreated = File.GetCreationTimeUtc(swapPath);
            DateTime swapWritten = File.GetLastWriteTimeUtc(swapPath);
            string movedAway = Path.Combine(mTempDir, "moved_away_backup.tmp");
            File.Move(swapPath, movedAway);
            File.WriteAllBytes(swapPath, Array.Empty<byte>());
            File.SetCreationTimeUtc(swapPath, swapCreated);
            File.SetLastWriteTimeUtc(swapPath, swapWritten);

            for (int r = 0; r < 2; r++)
            {
                LogFileWriter check2 = new LogFileWriter();
                var o = CreateSilentOptions();
                o.MaxManagedFileCount = 1;
                check2.Start(mTempDir, $"after_swap_{r}.log", o);
                Assert.IsTrue(check2.WaitForInitialization(3000));
                check2.Shutdown();
            }
            Assert.IsTrue(File.Exists(swapPath), "原位替换为同名同时间戳空文件后绝不可误删");

            // 3) 写入器持有文件期间：拒绝外部写入，但允许外部只读查看
            LogFileWriter activeWriter = new LogFileWriter();
            activeWriter.Start(mTempDir, "exclusive_write.log", CreateSilentOptions());
            Assert.IsTrue(activeWriter.WaitForInitialization(3000));
            string activePath = activeWriter.CurrentFilePath;

            Assert.Throws<IOException>(() =>
            {
                using (FileStream externalWrite = new FileStream(activePath, FileMode.Open, FileAccess.Write, FileShare.ReadWrite))
                {
                    externalWrite.WriteByte((byte)'!');
                }
            }, "写入器持有活跃日志文件期间应拒绝外部写入");

            Assert.DoesNotThrow(() =>
            {
                using (FileStream externalRead = new FileStream(activePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    Assert.IsTrue(externalRead.CanRead);
                }
            }, "写入器持有活跃日志文件期间应允许外部只读查看");

            activeWriter.Shutdown();
        }

        [Test]
        public void ManifestSaveAndRecovery_NeverOverwritesUserTmpOrBakFiles_AndRecoversWhenMainMissing()
        {
            string userTmpPath = Path.Combine(mTempDir, LogFileManifest.ManifestFileName + ".tmp");
            string userBakPath = Path.Combine(mTempDir, LogFileManifest.PrimaryBackupFileName);
            const string tmpContent = "USER_CUSTOM_TMP_DO_NOT_TOUCH";
            const string bakContent = "USER_CUSTOM_BAK_DO_NOT_TOUCH";

            File.WriteAllText(userTmpPath, tmpContent, Encoding.UTF8);
            File.WriteAllText(userBakPath, bakContent, Encoding.UTF8);

            // 连续两次启动与关闭，验证用户同名 .tmp 与 .bak 逐字节完好无损
            for (int run = 0; run < 2; run++)
            {
                LogFileWriter writer = new LogFileWriter();
                var opts = CreateSilentOptions();
                opts.MaxManagedFileCount = 5;
                writer.Start(mTempDir, $"manifest_safe_{run}.log", opts);
                writer.Enqueue(new LogData { type = LogType.Log, log = $"SafeEntry-{run}" });
                Assert.IsTrue(writer.WaitForInitialization(3000));
                writer.Shutdown();
            }

            Assert.AreEqual(tmpContent, File.ReadAllText(userTmpPath, Encoding.UTF8), "同名 .tmp 用户文件不得被覆写或删除");
            Assert.AreEqual(bakContent, File.ReadAllText(userBakPath, Encoding.UTF8), "同名 .bak 用户文件不得被覆写或删除");
            Assert.IsTrue(File.Exists(Path.Combine(mTempDir, LogFileManifest.ManifestFileName)), "主清单应正常落盘");

            // 模拟目录冲突：把次级备份路径占成目录 -> 不崩溃且继续保留用户文件与主清单
            string secondaryBakDir = Path.Combine(mTempDir, LogFileManifest.SecondaryBackupFileName);
            Directory.CreateDirectory(secondaryBakDir);
            List<string> warnings = new List<string>();
            LogFileWriter wDirCollision = new LogFileWriter();
            wDirCollision.Start(mTempDir, "dir_collision.log", CreateSilentOptions(warnings));
            wDirCollision.Enqueue(new LogData { type = LogType.Log, log = "StillWritesDespiteBackupCollision" });
            Assert.IsTrue(wDirCollision.WaitForInitialization(3000));
            wDirCollision.Shutdown();
            Assert.AreEqual(tmpContent, File.ReadAllText(userTmpPath, Encoding.UTF8));
            Assert.AreEqual(bakContent, File.ReadAllText(userBakPath, Encoding.UTF8));
            Assert.IsTrue(Directory.Exists(secondaryBakDir));
            StringAssert.Contains("StillWritesDespiteBackupCollision", File.ReadAllText(Path.Combine(mTempDir, "dir_collision.log"), Encoding.UTF8));
            Directory.Delete(secondaryBakDir, true);

            // 模拟写入中断导致主清单丢失但留存有效 V3 备份 -> Load 应能从受管 V3 备份恢复
            string mainManifest = Path.Combine(mTempDir, LogFileManifest.ManifestFileName);
            string v3SecondaryBak = Path.Combine(mTempDir, LogFileManifest.SecondaryBackupFileName);
            File.Move(mainManifest, v3SecondaryBak);
            Assert.IsFalse(File.Exists(mainManifest));

            LogFileManifest manifestReader = new LogFileManifest(mTempDir, _ => { });
            List<ManagedFileRecord> recovered = manifestReader.Load(out bool valid);
            Assert.IsTrue(valid);
            Assert.GreaterOrEqual(recovered.Count, 2, "主清单缺失时应能从带 V3 头的备份清单恢复记录");
        }

        [Test]
        public void FileIdentityProvider_UnavailableOnPlatformAndReadFailed_BalancedPolicyAndConservativeProtection()
        {
            // 1. 模拟无原生文件身份平台（如 Android/iOS）：非空真实日志正常按上限清理，0 字节空文件保守保留
            string nonNativeDir = Path.Combine(mTempDir, "non_native_platform");
            DateTime t0 = new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc);
            IFileIdentityProvider unavailableProvider = new StubFileIdentityProvider(supportsNative: false, FileIdentityProbeStatus.UnavailableOnPlatform);

            // 创建 1 个非空受管日志和 1 个空受管日志
            LogFileWriter nonEmptyW = new LogFileWriter();
            var o1 = CreateSilentOptions();
            o1.MaxManagedFileCount = 5;
            o1.FileIdentityProvider = unavailableProvider;
            o1.UtcNowProvider = () => t0;
            nonEmptyW.Start(nonNativeDir, "mobile_nonempty.log", o1);
            nonEmptyW.Enqueue(new LogData { type = LogType.Log, log = "MobileContent12345" });
            Assert.IsTrue(nonEmptyW.WaitForInitialization(3000));
            nonEmptyW.Shutdown();

            LogFileWriter emptyW = new LogFileWriter();
            var o2 = CreateSilentOptions();
            o2.MaxManagedFileCount = 5;
            o2.FileIdentityProvider = unavailableProvider;
            o2.UtcNowProvider = () => t0.AddMinutes(1);
            emptyW.Start(nonNativeDir, "mobile_empty.log", o2);
            Assert.IsTrue(emptyW.WaitForInitialization(3000));
            emptyW.Shutdown();

            // 触发 MaxManagedFileCount = 1 清理：非空日志凭 RecordMac+Length+SHA256 正常清理，0 字节空文件保守保留
            LogFileWriter triggerW = new LogFileWriter();
            var o3 = CreateSilentOptions();
            o3.MaxManagedFileCount = 1;
            o3.FileIdentityProvider = unavailableProvider;
            o3.UtcNowProvider = () => t0.AddMinutes(2);
            triggerW.Start(nonNativeDir, "mobile_cur.log", o3);
            Assert.IsTrue(triggerW.WaitForInitialization(3000));
            triggerW.Shutdown();

            Assert.IsFalse(File.Exists(Path.Combine(nonNativeDir, "mobile_nonempty.log")), "无原生身份平台下非空强指纹受管日志应支持正常轮转清理");
            Assert.IsTrue(File.Exists(Path.Combine(nonNativeDir, "mobile_empty.log")), "无原生身份平台下 0 字节空文件必须保守保留");

            // 2. 模拟身份读取失败（ReadFailed）：必须标记为 TemporarilyUnverifiable 并保守保留文件，绝不误删
            string readFailDir = Path.Combine(mTempDir, "read_failed_dir");
            LogFileWriter goodCreate = new LogFileWriter();
            var oc = CreateSilentOptions();
            oc.MaxManagedFileCount = 5;
            oc.UtcNowProvider = () => t0;
            goodCreate.Start(readFailDir, "rf_old.log", oc);
            goodCreate.Enqueue(new LogData { type = LogType.Log, log = "ImportantPayload" });
            Assert.IsTrue(goodCreate.WaitForInitialization(3000));
            goodCreate.Shutdown();

            IFileIdentityProvider readFailProvider = new StubFileIdentityProvider(supportsNative: true, FileIdentityProbeStatus.ReadFailed);
            LogFileWriter failCheck = new LogFileWriter();
            var of = CreateSilentOptions();
            of.MaxManagedFileCount = 1;
            of.FileIdentityProvider = readFailProvider;
            of.UtcNowProvider = () => t0.AddMinutes(5);
            failCheck.Start(readFailDir, "rf_cur.log", of);
            Assert.IsTrue(failCheck.WaitForInitialization(3000));
            failCheck.Shutdown();

            Assert.IsTrue(File.Exists(Path.Combine(readFailDir, "rf_old.log")), "身份读取失败时必须保守保留旧文件");
            Assert.GreaterOrEqual(failCheck.TemporarilyUnverifiableCount, 1);
        }

        private sealed class StubFileIdentityProvider : IFileIdentityProvider
        {
            private readonly FileIdentityProbeStatus mStatus;
            public bool SupportsNativeIdentity { get; }

            public StubFileIdentityProvider(bool supportsNative, FileIdentityProbeStatus status)
            {
                SupportsNativeIdentity = supportsNative;
                mStatus = status;
            }

            public FileIdentityProbeResult Probe(FileStream stream)
            {
                return new FileIdentityProbeResult
                {
                    Status = mStatus,
                    FileId = LogFileManifest.NoFileId,
                    LinkCount = 1,
                    IsReparsePoint = false
                };
            }
        }

        private static LogFileWriter.Options CreateSilentOptions(List<string> warnings = null, List<string> errors = null)
        {
            return new LogFileWriter.Options
            {
                DiagnosticWarningSink = msg => warnings?.Add(msg),
                DiagnosticErrorSink = msg => errors?.Add(msg),
            };
        }
    }
}
