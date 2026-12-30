using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace ZM.DebugerKit.Tests.Runtime
{
    public class DebugerPlayModeTests
    {
        private float mOriginalTimeScale;

        [SetUp]
        public void SetUp()
        {
            mOriginalTimeScale = Time.timeScale;
            CleanupDebugerObjects();
            Debuger.ResetSessionState();
        }

        [TearDown]
        public void TearDown()
        {
            Time.timeScale = mOriginalTimeScale;
            CleanupDebugerObjects();
            Debuger.ResetSessionState();
        }

        [UnityTest]
        public IEnumerator InitLog_RepeatedCalls_DoNotDuplicateLogHelperOrFpsDisplay()
        {
#if OPEN_LOG
            Debuger.InitLog(new LogConfig { logSave = true, showFPS = true });
            Debuger.InitLog(new LogConfig { logSave = true, showFPS = true });
            yield return null;

            UnityLogHelper[] helpers = FindAllComponents<UnityLogHelper>();
            FrameRateDisplay[] fpsDisplays = FindAllComponents<FrameRateDisplay>();

            Assert.AreEqual(1, helpers.Length, "重复调用 InitLog 不应创建多个 UnityLogHelper");
            Assert.AreEqual(1, fpsDisplays.Length, "重复调用 InitLog 不应创建多个 FrameRateDisplay");
#else
            yield return null;
            Assert.Pass("OPEN_LOG 未开启，跳过运行态初始化断言。");
#endif
        }

        [UnityTest]
        public IEnumerator InitLog_ShowFpsFalse_DoesNotCreateFrameRateDisplay()
        {
#if OPEN_LOG
            Debuger.InitLog(new LogConfig { logSave = false, showFPS = false });
            yield return null;

            FrameRateDisplay[] fpsDisplays = FindAllComponents<FrameRateDisplay>();
            Assert.AreEqual(0, fpsDisplays.Length, "showFPS=false 时不应创建 FrameRateDisplay");
#else
            yield return null;
            Assert.Pass("OPEN_LOG 未开启。");
#endif
        }

        [UnityTest]
        public IEnumerator DeveloperRegistry_PersistsAcrossSceneLoad_AndClearsOnSessionResetWithoutLogSave()
        {
#if OPEN_LOG
            Debuger.InitLog(new LogConfig { logSave = false, showFPS = false });
            Debuger.RegisterDeveloper("客户端-A", LogColor.Cyan);
            Assert.AreEqual("客户端-A", DeveloperLogRegistry.GetDeveloper(LogColor.Cyan));

            // 模拟场景切换（加载附加空场景并卸载）
            Scene tempScene = SceneManager.CreateScene("ZMDebugKit_TempPlayScene");
            yield return null;
            Assert.AreEqual("客户端-A", DeveloperLogRegistry.GetDeveloper(LogColor.Cyan), "场景切换不应清空仍在使用的开发者标签");

            AsyncOperation unload = SceneManager.UnloadSceneAsync(tempScene);
            while (unload != null && !unload.isDone)
            {
                yield return null;
            }

            Assert.AreEqual("客户端-A", DeveloperLogRegistry.GetDeveloper(LogColor.Cyan));

            // 模拟关闭 Domain Reload 后再次进入播放模式（SubsystemRegistration 触发 ResetSessionState）
            Debuger.ResetSessionState();
            Assert.IsNull(DeveloperLogRegistry.GetDeveloper(LogColor.Cyan), "新播放会话不应残留上一次会话的开发者标签");
            Assert.DoesNotThrow(() => Debuger.RegisterDeveloper("客户端-B", LogColor.Cyan));
            Assert.AreEqual("客户端-B", DeveloperLogRegistry.GetDeveloper(LogColor.Cyan));
#else
            yield return null;
            Assert.Pass("OPEN_LOG 未开启。");
#endif
        }

        [UnityTest]
        public IEnumerator FrameRateDisplay_UnaffectedByTimeScaleZeroHalfOneTwo()
        {
            GameObject host = new GameObject("PlayModeFpsHost");
            FrameRateDisplay fps = host.AddComponent<FrameRateDisplay>();
            fps.RefreshInterval = 0f;

            float[] scales = { 0f, 0.5f, 1f, 2f };
            foreach (float scale in scales)
            {
                Time.timeScale = scale;
                yield return null;
                yield return null;

                Assert.IsFalse(float.IsNaN(fps.CurrentFps), $"timeScale={scale} 时 FPS 不得为 NaN");
                Assert.IsFalse(float.IsInfinity(fps.CurrentFps), $"timeScale={scale} 时 FPS 不得为 Infinity");
                Assert.Greater(fps.CurrentFps, 0f, $"timeScale={scale} 时应基于未缩放帧时间统计真实渲染 FPS");
                StringAssert.DoesNotContain("Infinity", fps.CachedText);
                StringAssert.DoesNotContain("NaN", fps.CachedText);
            }

            Object.Destroy(host);
            yield return null;
        }

        [UnityTest]
        public IEnumerator ZMDebugViewer_DuplicateAndSessionReset_MaintainsSingleOwnerAndPreservesBusinessObjects()
        {
            ZMDebugViewer.ResetSession();

            // 1. 创建首个有效 ZMDebugViewer 持有者
            GameObject ownerObj = new GameObject("ViewerOwner");
            ZMDebugViewer owner = ownerObj.AddComponent<ZMDebugViewer>();
            yield return null;
            Assert.AreSame(owner, ZMDebugViewer.ActiveInstance);

            // 2. 在带业务组件的宿主上重复挂载 ZMDebugViewer -> 仅移除重复组件，绝不销毁业务对象或子节点
            GameObject businessObj = new GameObject("BusinessHostWithDuplicateViewer");
            businessObj.AddComponent<BoxCollider>();
            GameObject businessChild = new GameObject("BusinessChild");
            businessChild.transform.SetParent(businessObj.transform);
            businessObj.AddComponent<ZMDebugViewer>();
            yield return null;

            Assert.IsTrue(businessObj != null, "重复 ZMDebugViewer 不得连带销毁业务对象");
            Assert.IsTrue(businessChild != null, "重复 ZMDebugViewer 不得连带销毁业务子节点");
            Assert.IsNull(businessObj.GetComponent<ZMDebugViewer>(), "重复 ZMDebugViewer 组件应已被移除");
            Assert.AreSame(owner, ZMDebugViewer.ActiveInstance, "移除重复实例不得清空当前活动实例引用");

            // 3. 重置会话后彻底释放，且支持重建
            Object.Destroy(businessObj);
            ZMDebugViewer.ResetSession();
            yield return null;
            Assert.IsNull(ZMDebugViewer.ActiveInstance);

            ZMDebugViewer rebuilt = ZMDebugViewer.EnsureActiveInstance();
            yield return null;
            Assert.IsNotNull(rebuilt);
            Assert.AreSame(rebuilt, ZMDebugViewer.ActiveInstance);

            ZMDebugViewer.ResetSession();
            yield return null;
        }

        [UnityTest]
        public IEnumerator UnityLogHelper_ExternalBusinessHostFailure_PreservesHostAndSupportsRetryOnce()
        {
            string tempRoot = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ZMDebugKit_HostTest_" + System.Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(tempRoot);
            string blockedFilePath = System.IO.Path.Combine(tempRoot, "not_a_dir");
            System.IO.File.WriteAllText(blockedFilePath, "occupied");
            string validDir = System.IO.Path.Combine(tempRoot, "valid_logs");

            GameObject businessHost = new GameObject("BusinessHostWithLogHelper");
            businessHost.AddComponent<BoxCollider>();
            GameObject businessChild = new GameObject("BusinessChildNode");
            businessChild.transform.SetParent(businessHost.transform);
            UnityLogHelper externalHelper = businessHost.AddComponent<UnityLogHelper>();
            GameObject dedicatedHost = null;

            try
            {
                // 1. 外部宿主触发后台初始化失败 -> 绝不能销毁业务对象、组件、子节点或 UnityLogHelper 本身
                LogAssert.ignoreFailingMessages = true;
                externalHelper.InitLogFileModule(blockedFilePath, "fail_ext.log");
                Assert.IsTrue(externalHelper.Writer == null || externalHelper.Writer.WaitForInitialization(3000));
                yield return null; // 让 UnityLogHelper.Update 处理失败态
                yield return null;
                LogAssert.ignoreFailingMessages = false;

                Assert.IsTrue(businessHost != null, "外部业务宿主对象绝不可被销毁");
                Assert.IsTrue(businessChild != null, "外部业务子节点绝不可被销毁");
                Assert.IsNotNull(businessHost.GetComponent<BoxCollider>(), "外部业务组件绝不可被销毁");
                Assert.IsNotNull(businessHost.GetComponent<UnityLogHelper>(), "外部宿主上的 UnityLogHelper 应保留以供重试");

                // 2. 改用有效路径重试，确认同一条测试日志只写入一次（无重复订阅）
                externalHelper.InitLogFileModule(validDir, "retry_ext.log");
                Assert.IsTrue(externalHelper.Writer.WaitForInitialization(3000));
                yield return null;

                string probeToken = "ZMDebugKit_ExternalHostRetryProbe_" + System.Guid.NewGuid().ToString("N");
                Debug.Log(probeToken);
                yield return null;
                externalHelper.Shutdown();

                string content = System.IO.File.ReadAllText(System.IO.Path.Combine(validDir, "retry_ext.log"), System.Text.Encoding.UTF8);
                int firstIdx = content.IndexOf(probeToken, System.StringComparison.Ordinal);
                int lastIdx = content.LastIndexOf(probeToken, System.StringComparison.Ordinal);
                Assert.GreaterOrEqual(firstIdx, 0, "重试后应成功写入探测日志");
                Assert.AreEqual(firstIdx, lastIdx, "同一条探测日志应仅写入一次，不得重复订阅");

                // 3. 框架专用宿主失败后应销毁专用宿主，无残留
                dedicatedHost = new GameObject("DedicatedLogHelper");
                UnityLogHelper dedicatedHelper = dedicatedHost.AddComponent<UnityLogHelper>();
                dedicatedHelper.MarkAsFrameworkOwnedHost();

                LogAssert.ignoreFailingMessages = true;
                dedicatedHelper.InitLogFileModule(blockedFilePath, "fail_dedicated.log");
                Assert.IsTrue(dedicatedHelper.Writer == null || dedicatedHelper.Writer.WaitForInitialization(3000));
                yield return null;
                yield return null;
                LogAssert.ignoreFailingMessages = false;

                Assert.IsTrue(dedicatedHost == null, "框架专用宿主失败后应自动清理无残留");
            }
            finally
            {
                LogAssert.ignoreFailingMessages = false;
                if (externalHelper != null)
                {
                    externalHelper.Shutdown();
                }
                if (dedicatedHost != null)
                {
                    Object.DestroyImmediate(dedicatedHost);
                }
                if (businessHost != null)
                {
                    Object.DestroyImmediate(businessHost);
                }
                if (System.IO.Directory.Exists(tempRoot))
                {
                    try { System.IO.Directory.Delete(tempRoot, true); } catch { }
                }
            }
        }

        [UnityTest]
        public IEnumerator FeaturesF05ToF08_LifecycleOwnerDestroyAndDomainReloadReset_LeaveZeroLeaks()
        {
#if OPEN_LOG
            Debuger.InitLog(new LogConfig
            {
                logSave = false,
                showFPS = true,
                enableExceptionSnapshots = false,
                panelMode = DebugPanelMode.ModernViewer
            });
            yield return null;

            // F05：显示/隐藏性能监控中心，释放消费者计数后采样器应关闭
            Debuger.ShowPerformance(detailed: true);
            yield return null;
            Assert.IsTrue(PerformanceOverlay.IsOverlayVisible);
            Assert.IsTrue(PerformanceMonitorService.HasActiveDetailedConsumers);
            Debuger.HidePerformance();
            yield return null;
            Assert.IsFalse(PerformanceOverlay.IsOverlayVisible);
            Assert.IsFalse(PerformanceMonitorService.HasActiveDetailedConsumers);

            // F08：绑定 Unity owner，销毁 owner 对象后自动解除监视与模块，不再调用 getter
            GameObject ownerGo = new GameObject("F08Owner");
            int watchHits = 0;
            Debuger.Watch("OwnerHp", () => { watchHits++; return 99; }, owner: ownerGo);
            Debuger.RegisterModule(new PlayModeStubModule(), owner: ownerGo);
            Assert.AreEqual(1, DebugExtensionManager.Shared.WatchCount);
            Assert.AreEqual(1, DebugExtensionManager.Shared.ModuleCount);

            Object.Destroy(ownerGo);
            yield return null;
            DebugExtensionManager.Shared.SweepDisposedOwners();
            Assert.AreEqual(0, DebugExtensionManager.Shared.WatchCount, "Unity owner 销毁后 Watch 应自动清理");
            Assert.AreEqual(0, DebugExtensionManager.Shared.ModuleCount, "Unity owner 销毁后自定义模块应自动清理");
            DebugExtensionManager.Shared.SampleVisibleWatches(999.0, System.DateTime.UtcNow);
            Assert.AreEqual(0, watchHits, "owner 已销毁的 Watch 不得再执行 getter");

            // F07：自研面板单实例与会话重置无残留
            Debuger.ShowViewer();
            yield return null;
            Assert.IsTrue(ZMDebugViewer.IsViewerOpen);
            Debuger.ResetSessionState();
            yield return null;
            Assert.IsNull(ZMDebugViewer.ActiveInstance);
#else
            yield return null;
            Assert.Pass("OPEN_LOG 未开启。");
#endif
        }

        [UnityTest]
        public IEnumerator EndToEnd_PureStealth_HeadlessBenchmarkAutoModal_AllSevenTabs_RenderCleanlyInPlayMode()
        {
#if OPEN_LOG
            GameObject camGo = new GameObject("SelfTestCamera");
            Camera cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.06f, 0.14f, 0.24f, 1f);

            GameObject bootGo = new GameObject("SelfTestLogSystem");
            bootGo.SetActive(false);
            LogSystem boot = bootGo.AddComponent<LogSystem>();
            boot.launchMode = LogSystemLaunchMode.ForcePureStealth;
            boot.dontDestroyOnLoad = false;
            boot.emitStartupLog = true;
            bootGo.SetActive(true);
            yield return null;
            yield return null;

            try
            {
                // 1. 验证纯净隐藏模式：右上角悬浮胶囊与独立性能浮层均默认隐藏（0 屏幕遮挡）
                Assert.IsTrue(Debuger.IsInitialized);
                Assert.IsTrue(Debuger.cfg.hideFloatingFpsCapsule, "ForcePureStealth 必须开启纯净隐藏模式");
                Assert.IsFalse(PerformanceOverlay.IsOverlayVisible, "纯净隐藏模式下不应弹出独立性能浮层");
                ZMDebugViewer viewer = ZMDebugViewer.ActiveInstance;
                Assert.IsNotNull(viewer);
                Assert.IsFalse(ZMDebugViewer.IsViewerOpen);
                Assert.IsFalse(viewer.IsFloatingCapsuleVisibleForTests, "纯净隐藏模式下收起态悬浮球必须隐藏");

                // 2. 注入真实模块日志、重复折叠日志、F04 耗时样本、F08 泛型 Watch<int> 与模块、F06 异常现场快照
                ModuleLogger netLog = Debuger.GetLogger("Network");
                ModuleLogger battleLog = Debuger.GetLogger("Battle");
                for (int i = 0; i < 6; i++)
                {
                    netLog.Info("连接战斗网关成功 RTT=18ms");
                    battleLog.Warning("弱网抖动触发帧同步插值补偿");
                }
                using (Debuger.Measure("Battle.StepFrame", 2f))
                {
                    double acc = 0;
                    for (int i = 0; i < 20000; i++) acc += System.Math.Sqrt(i);
                    if (acc < 0) Debuger.Log(acc);
                }
                int heroHp = 96;
                using System.IDisposable watchHandle = Debuger.Watch<int>("玩家血量", () => heroHp, owner: camGo, group: "角色");
                using System.IDisposable modHandle = Debuger.RegisterModule(new PlayModeStubModule(), owner: camGo);

                Debuger.cfg.enableExceptionSnapshots = true;
                ExceptionSnapshotManager.Shared.ConfigureFromConfig(Debuger.cfg);
                LogEventHub.SimulateUnityLogCallback(
                    "InvalidOperationException: 端到端自测异常快照",
                    "at Game.BattleController.Tick () [0x00012] in Assets/BattleController.cs:88",
                    LogType.Exception);

                // 3. 启动真实无头静默压测 (0.20s)：录制期间面板与胶囊必须隐藏，到期后自动展开性能页并居中弹出压测体检报告弹窗
                Debuger.ShowViewer();
                yield return null;
                PerformanceMonitorService.StartHeadlessBenchmark(0.20f, "端到端自测压测");
                Assert.IsTrue(PerformanceMonitorService.IsHeadlessBenchmarkRunning);
                Assert.IsFalse(ZMDebugViewer.IsViewerOpen, "无头压测录制期间必须自动隐藏主面板");
                Assert.IsFalse(viewer.IsFloatingCapsuleVisibleForTests, "无头压测录制期间必须隐藏悬浮胶囊");

                float deadline = Time.realtimeSinceStartup + 4.0f;
                while (PerformanceMonitorService.IsHeadlessBenchmarkRunning && Time.realtimeSinceStartup < deadline)
                {
                    heroHp = 80 + (int)(Time.frameCount % 20);
                    yield return null;
                }

                Assert.IsFalse(PerformanceMonitorService.IsHeadlessBenchmarkRunning, "定时无头压测应在到期后自动停止");
                Assert.IsNotNull(PerformanceMonitorService.LatestBenchmarkReport);
                Assert.IsTrue(ZMDebugViewer.IsViewerOpen, "无头压测结束后必须自动重新展开调试面板");
                Assert.AreEqual(1, viewer.ActiveTabIndexForTests, "无头压测结束后应定位到性能页");
                Assert.IsTrue(viewer.IsBenchmarkReportModalOpen, "无头压测结束后必须自动居中弹出体检报告模态弹窗");

                // 等待毛玻璃抓帧协程完成并真实渲染多帧模态弹窗
                yield return null;
                yield return null;
                yield return null;
                yield return CaptureOptionalSelfTestScreenshot("01_benchmark_modal.png");

                // 验证关闭弹窗与重新打开弹窗
                viewer.DismissBenchmarkModalForTests();
                yield return null;
                Assert.IsFalse(viewer.IsBenchmarkReportModalOpen);
                Assert.IsTrue(ZMDebugViewer.IsViewerOpen);
                yield return CaptureOptionalSelfTestScreenshot("02_perf_tab_with_reopen_btn.png");

                viewer.ReopenBenchmarkModalForTests();
                yield return null;
                Assert.IsTrue(viewer.IsBenchmarkReportModalOpen, "点击查看弹窗入口应能随时重新呼出上次压测报告");
                viewer.DismissBenchmarkModalForTests();

                // 4. 遍历全部 7 个页签 + 独立性能浮层精简/详细双态，驱动真实 Unity IMGUI OnGUI 渲染，确保 0 异常、0 布局错位
                viewer.Store.Filter.CollapseDuplicates = true;
                viewer.Store.MarkFilterDirty();
                for (int tab = 0; tab < 7; tab++)
                {
                    viewer.ActiveTabIndexForTests = tab;
                    yield return null;
                    yield return null;
                    if (tab == 0)
                    {
                        yield return CaptureOptionalSelfTestScreenshot("03_console_tab.png");
                    }
                }

                // 5. 手动录帧 (targetDuration=0) 并在运行几帧后主动停止 -> 同样必须自动展开并居中弹出压测报告弹窗
                PerformanceMonitorService.StartHeadlessBenchmark(0f, "手动停止压测");
                Assert.IsTrue(PerformanceMonitorService.IsHeadlessBenchmarkRunning);
                Assert.IsFalse(ZMDebugViewer.IsViewerOpen);
                yield return null;
                yield return null;
                HeadlessBenchmarkReport manualReport = PerformanceMonitorService.StopHeadlessBenchmark();
                Assert.IsNotNull(manualReport);
                Assert.IsTrue(ZMDebugViewer.IsViewerOpen);
                Assert.IsTrue(viewer.IsBenchmarkReportModalOpen, "手动停止无头压测后同样必须自动弹出体检报告弹窗");
                Assert.AreSame(manualReport, viewer.ActiveBenchmarkModalReportForTests);
                StringAssert.Contains("手动停止压测", manualReport.ToFormattedReport());
                StringAssert.Contains("Headless Benchmark Report", manualReport.ToFormattedReport(useAscii: true));
                viewer.DismissBenchmarkModalForTests();

                Debuger.ShowPerformance(detailed: false);
                yield return null;
                Debuger.ShowPerformance(detailed: true);
                yield return null;
                Debuger.HidePerformance();
                yield return null;
            }
            finally
            {
                if (bootGo != null) Object.DestroyImmediate(bootGo);
                if (camGo != null) Object.DestroyImmediate(camGo);
            }
#else
            yield return null;
            Assert.Pass("OPEN_LOG 未开启。");
#endif
        }

        private static IEnumerator CaptureOptionalSelfTestScreenshot(string fileName)
        {
            string outDir = System.Environment.GetEnvironmentVariable("ZM_SELF_TEST_SCREENSHOT_DIR");
            if (Application.isBatchMode || string.IsNullOrWhiteSpace(outDir))
            {
                yield break;
            }

            yield return new WaitForEndOfFrame();
            Texture2D tex = null;
            try
            {
                int w = Screen.width;
                int h = Screen.height;
                if (w >= 64 && h >= 64)
                {
                    System.IO.Directory.CreateDirectory(outDir);
                    tex = new Texture2D(w, h, TextureFormat.RGB24, false);
                    tex.ReadPixels(new Rect(0f, 0f, w, h), 0, 0, false);
                    tex.Apply(false, false);
                    byte[] png = ImageConversion.EncodeToPNG(tex);
                    if (png != null && png.Length > 0)
                    {
                        System.IO.File.WriteAllBytes(System.IO.Path.Combine(outDir, fileName), png);
                    }
                }
            }
            catch
            {
                // 无图形设备 (-nographics) 环境下安全跳过截图导出
            }
            finally
            {
                if (tex != null) Object.Destroy(tex);
            }
        }

        private sealed class PlayModeStubModule : IDebugModule
        {
            public string Id => "playmode.stub";
            public string Title => "PlayModeStub";
            public void CollectViewData(DebugModuleViewBuilder builder) => builder.Row("ok", 1);
        }

        private static T[] FindAllComponents<T>() where T : Object
        {
#if UNITY_2022_2_OR_NEWER
            return Object.FindObjectsByType<T>(FindObjectsInactive.Include, FindObjectsSortMode.None);
#else
            return Object.FindObjectsOfType<T>(true);
#endif
        }

        private static void CleanupDebugerObjects()
        {
            foreach (UnityLogHelper helper in FindAllComponents<UnityLogHelper>())
            {
                helper.Shutdown();
                Object.DestroyImmediate(helper.gameObject);
            }

            foreach (FrameRateDisplay display in FindAllComponents<FrameRateDisplay>())
            {
                Object.DestroyImmediate(display.gameObject);
            }

            ZMDebugViewer.ResetSession();
            PerformanceOverlay.ResetSession();
        }
    }
}
