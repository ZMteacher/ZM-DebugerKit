using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;

namespace ZM.DebugerKit.Tests.Editor
{
    public class DeveloperLoggerTests
    {
        [SetUp]
        public void SetUp()
        {
            DeveloperLogRegistry.ClearDeveloper();
        }

        [TearDown]
        public void TearDown()
        {
            DeveloperLogRegistry.ClearDeveloper();
        }

        [Test]
        public void Register_BracketedAndPlainTag_AreIdempotentAndOutputSingleBrackets()
        {
            DeveloperLogRegistry.Register("[铸梦]", LogColor.Cyan);
            Assert.DoesNotThrow(() => DeveloperLogRegistry.Register("铸梦", LogColor.Cyan));
            Assert.DoesNotThrow(() => DeveloperLogRegistry.Register("  [[铸梦]]  ", LogColor.Cyan));

            Assert.AreEqual("铸梦", DeveloperLogRegistry.GetDeveloper(LogColor.Cyan));

            LogConfig previous = Debuger.cfg;
            try
            {
                Debuger.cfg = new LogConfig { logHeadFix = "###", openTime = false, showThreadID = false, showColorName = true };
                string log = Debuger.GenerateLog("登录成功", LogColor.Cyan);
                Assert.AreEqual("### [铸梦] 铸梦 登录成功", log);
                Assert.IsFalse(log.Contains("Cyan"), "绑定开发者后 showColorName 应输出开发者名称而非颜色枚举名");
                Assert.IsFalse(log.Contains("[["));
            }
            finally
            {
                Debuger.cfg = previous;
            }
        }

        [Test]
        public void Register_StripsControlCharsAndRichTextCharacters()
        {
            DeveloperLogRegistry.Register("  <b>客户端\t-A\r\n</b>  ", LogColor.Green);
            Assert.AreEqual("b客户端-A/b", DeveloperLogRegistry.GetDeveloper(LogColor.Green));
        }

        [Test]
        public void Register_LengthBoundary_32Allowed_33Rejected()
        {
            string tag32 = new string('A', 32);
            string tag33 = new string('B', 33);

            Assert.DoesNotThrow(() => DeveloperLogRegistry.Register(tag32, LogColor.Blue));
            Assert.AreEqual(tag32, DeveloperLogRegistry.GetDeveloper(LogColor.Blue));
            Assert.Throws<ArgumentException>(() => DeveloperLogRegistry.Register(tag33, LogColor.Red));
        }

        [Test]
        public void Register_InvalidTagsAndNoneColor_ThrowArgumentException()
        {
            Assert.Throws<ArgumentException>(() => DeveloperLogRegistry.Register(null, LogColor.Cyan));
            Assert.Throws<ArgumentException>(() => DeveloperLogRegistry.Register("   ", LogColor.Cyan));
            Assert.Throws<ArgumentException>(() => DeveloperLogRegistry.Register("[]<>\t\n", LogColor.Cyan));
            Assert.Throws<ArgumentException>(() => DeveloperLogRegistry.Register("开发者A", LogColor.None));
        }

        [Test]
        public void Register_DifferentDeveloperOnOccupiedColor_ThrowsWithOccupiedColorAndOwner()
        {
            DeveloperLogRegistry.Register("铸梦", LogColor.Yellow);
            InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() =>
                DeveloperLogRegistry.Register("客户端-B", LogColor.Yellow));

            StringAssert.Contains("Yellow", ex.Message);
            StringAssert.Contains("铸梦", ex.Message);
            StringAssert.Contains("客户端-B", ex.Message);
        }

        [Test]
        public void Registry_ConcurrentRegisterReadClear_IsThreadSafe()
        {
            List<Exception> unexpected = new List<Exception>();
            object errLock = new object();
            LogColor[] colors = { LogColor.Blue, LogColor.Cyan, LogColor.Green, LogColor.Orange, LogColor.Magenta, LogColor.Red, LogColor.Yellow };

            Task[] tasks = new Task[8];
            for (int t = 0; t < tasks.Length; t++)
            {
                int workerId = t;
                tasks[t] = Task.Run(() =>
                {
                    try
                    {
                        for (int i = 0; i < 400; i++)
                        {
                            LogColor color = colors[(workerId + i) % colors.Length];
                            if (i % 50 == 0)
                            {
                                DeveloperLogRegistry.ClearDeveloper();
                            }
                            else
                            {
                                try
                                {
                                    DeveloperLogRegistry.Register($"Dev-{color}", color);
                                }
                                catch (InvalidOperationException)
                                {
                                    // 并发竞争颜色冲突属预期异常
                                }
                            }

                            string dev = DeveloperLogRegistry.GetDeveloper(color);
                            if (dev != null)
                            {
                                Assert.IsTrue(dev.StartsWith("Dev-"));
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        lock (errLock)
                        {
                            unexpected.Add(ex);
                        }
                    }
                });
            }

            Assert.IsTrue(Task.WaitAll(tasks, TimeSpan.FromSeconds(10)));
            Assert.IsEmpty(unexpected);
        }
    }
}
