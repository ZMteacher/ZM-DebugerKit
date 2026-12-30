using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using NUnit.Framework;
using UnityEngine;

namespace ZM.DebugerKit.Tests.Editor
{
    public class ConfigAndExtensionsTests
    {
        private string mTempDir;

        [SetUp]
        public void SetUp()
        {
            Debuger.ResetSessionState();
            mTempDir = Path.Combine(Path.GetTempPath(), "ZMDebugKit_F01F08_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(mTempDir);
        }

        [TearDown]
        public void TearDown()
        {
            Debuger.ResetSessionState();
            if (Directory.Exists(mTempDir))
            {
                try { Directory.Delete(mTempDir, true); } catch { }
            }
        }

        [Test]
        public void F01_RuntimeSettingsPresetsValidationAndFallback_BehaveSafely()
        {
            ZMDebugKitRuntimeSettings settings = ScriptableObject.CreateInstance<ZMDebugKitRuntimeSettings>();
            try
            {
                settings.ApplyPreset(DebugPresetKind.Testing);
                Assert.IsTrue(settings.openLog);
                Assert.AreEqual(LogLevel.Debug, settings.minLogLevel);
                Assert.IsTrue(settings.enableDuplicateErrorSummary);
                Assert.IsTrue(settings.enableExceptionSnapshots);
                Assert.AreEqual(DebugPanelMode.ModernViewer, settings.panelMode);
                Assert.IsTrue(settings.HasReleaseBlockingDebugFlags(out List<string> testBlocking));
                Assert.IsNotEmpty(testBlocking);

                settings.ApplyPreset(DebugPresetKind.Release);
                Assert.IsFalse(settings.openLog);
                Assert.AreEqual(LogLevel.Off, settings.minLogLevel);
                Assert.AreEqual(DebugPanelMode.Disabled, settings.panelMode);
                Assert.IsFalse(settings.HasReleaseBlockingDebugFlags(out _));

                // 非法限额校验与安全回退
                settings.maxQueueCount = -10;
                settings.maxFileSizeBytes = 10;
                settings.duplicateSummaryWindowSeconds = float.NaN;
                Assert.IsFalse(settings.Validate(out List<string> issues));
                Assert.GreaterOrEqual(issues.Count, 3);

                LogConfig safe = settings.ToSafeLogConfig();
                Assert.AreEqual(LogConfig.DefaultMaxQueueCount, safe.maxQueueCount);
                Assert.AreEqual(LogConfig.DefaultMaxFileSizeBytes, safe.maxFileSizeBytes);
                Assert.AreEqual(5f, safe.duplicateSummaryWindowSeconds);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(settings);
            }
        }

        [Test]
        public void F01_EditorSettingsCorruptedFallbackDeveloperConflictsAndHistoryBrowser()
        {
            // 1. 损坏 JSON 安全回退默认值
            string badPath = Path.Combine(mTempDir, "corrupted.json");
            File.WriteAllText(badPath, "{ not valid json !!!", Encoding.UTF8);
            ZMDebugKitEditorSettings fallback = ZMDebugKitEditorSettings.LoadOrDefault(badPath);
            Assert.IsNotNull(fallback);
            Assert.AreEqual(DebugPresetKind.Development, fallback.lastSelectedPreset);

            // 2. 冲突颜色通道与非法 TAG 检测
            fallback.developers.Add(new DeveloperMappingEntry { tag = "张三", color = LogColor.Cyan });
            fallback.developers.Add(new DeveloperMappingEntry { tag = "李四", color = LogColor.Cyan });
            fallback.developers.Add(new DeveloperMappingEntry { tag = "<<<>>>", color = LogColor.Green });
            List<string> devIssues = fallback.ValidateDeveloperMappings();
            Assert.AreEqual(2, devIssues.Count);

            // 3. 历史日志只读浏览（识别分片，绝不删除）
            string f1 = Path.Combine(mTempDir, "app.log");
            string f2 = Path.Combine(mTempDir, "app.part001.log");
            File.WriteAllText(f1, "line1\n", Encoding.UTF8);
            File.WriteAllText(f2, "line2\n", Encoding.UTF8);
            List<LogHistoryFileEntry> entries = LogHistoryBrowser.ScanDirectory(mTempDir, "app");
            Assert.AreEqual(2, entries.Count);
            Assert.IsTrue(entries.Exists(e => e.FileName == "app.part001.log" && e.IsShard));
            Assert.IsTrue(File.Exists(f1) && File.Exists(f2));
        }

        [Test]
        public void F01_BuildController_CliParsersAndEnvFallback_WorkReliably()
        {
            Assert.IsTrue(ZMDebugKitBuildController.TryParsePreset("Development", out DebugPresetKind pDev));
            Assert.AreEqual(DebugPresetKind.Development, pDev);
            Assert.IsTrue(ZMDebugKitBuildController.TryParsePreset("qa", out DebugPresetKind pQa));
            Assert.AreEqual(DebugPresetKind.Testing, pQa);
            Assert.IsTrue(ZMDebugKitBuildController.TryParsePreset("prod", out DebugPresetKind pRel));
            Assert.AreEqual(DebugPresetKind.Release, pRel);
            Assert.IsFalse(ZMDebugKitBuildController.TryParsePreset("unknown_preset", out _));

            Assert.IsTrue(ZMDebugKitBuildController.TryParseBool("true", out bool b1) && b1);
            Assert.IsTrue(ZMDebugKitBuildController.TryParseBool("0", out bool b0) && !b0);
            Assert.IsFalse(ZMDebugKitBuildController.TryParseBool("maybe", out _));

            Assert.IsTrue(ZMDebugKitBuildController.TryParseRoutingMode("Auto", out DebugEnvironmentRoutingMode rAuto));
            Assert.AreEqual(DebugEnvironmentRoutingMode.AutoByBuildEnvironment, rAuto);
            Assert.IsTrue(ZMDebugKitBuildController.TryParseRoutingMode("Fixed", out DebugEnvironmentRoutingMode rFixed));
            Assert.AreEqual(DebugEnvironmentRoutingMode.FixedPreset, rFixed);

            Assert.IsTrue(ZMDebugKitBuildController.TryParseTargetGroup("Android", out UnityEditor.BuildTargetGroup? gAndroid));
            Assert.AreEqual(UnityEditor.BuildTargetGroup.Android, gAndroid);
            Assert.IsTrue(ZMDebugKitBuildController.TryParseTargetGroup("wx", out UnityEditor.BuildTargetGroup? gWebGl));
            Assert.AreEqual(UnityEditor.BuildTargetGroup.WebGL, gWebGl);
            Assert.IsTrue(ZMDebugKitBuildController.TryParseTargetGroup("All", out UnityEditor.BuildTargetGroup? gAll));
            Assert.IsNull(gAll);

            string[] fakeArgs = { "Unity.exe", "-zmDebugPreset=Testing", "-zmDebugTarget", "Android" };
            Assert.AreEqual("Testing", ZMDebugKitBuildController.GetArgOrEnv(fakeArgs, "-zmDebugPreset", null));
            Assert.AreEqual("Android", ZMDebugKitBuildController.GetArgOrEnv(fakeArgs, "-zmDebugTarget", null));
        }

        [Test]
        public void F08_WatchesAndCustomModules_VisibilityGatedErrorIsolatedConflictSafeAndLifecycleBound()
        {
            DebugExtensionManager mgr = DebugExtensionManager.Shared;
            int gold = 100;
            int getterCalls = 0;
            bool shouldThrow = false;

            IDisposable h1 = Debuger.Watch("当前金币", () =>
            {
                getterCalls++;
                if (shouldThrow) throw new InvalidOperationException("watch_err");
                return gold;
            });

            // 1. 未打开 Watch 页时不采样（0 次调用）
            Assert.AreEqual(0, getterCalls);

            // 2. 页面可见时按 4 Hz 间隔采样
            mgr.SampleVisibleWatches(10.0, DateTime.UtcNow);
            Assert.AreEqual(1, getterCalls);
            Assert.AreEqual("100", mgr.GetWatchSnapshots()[0].ValueText);

            mgr.SampleVisibleWatches(10.10, DateTime.UtcNow); // < 0.25s，不重复调用
            Assert.AreEqual(1, getterCalls);

            gold = 250;
            mgr.SampleVisibleWatches(10.30, DateTime.UtcNow); // >= 0.25s，刷新
            Assert.AreEqual(2, getterCalls);
            Assert.AreEqual("250", mgr.GetWatchSnapshots()[0].ValueText);

            // 3. getter 抛错仅隔离该项，且下次恢复正常
            shouldThrow = true;
            mgr.SampleVisibleWatches(10.60, DateTime.UtcNow);
            DebugWatchSnapshot errSnap = mgr.GetWatchSnapshots()[0];
            Assert.IsTrue(errSnap.HasError);
            Assert.AreEqual(nameof(InvalidOperationException), errSnap.ErrorText);

            shouldThrow = false;
            mgr.SampleVisibleWatches(11.00, DateTime.UtcNow);
            Assert.IsFalse(mgr.GetWatchSnapshots()[0].HasError);
            Assert.AreEqual("250", mgr.GetWatchSnapshots()[0].ValueText);

            // 4. 重复 Dispose 幂等，注销后停止调用
            h1.Dispose();
            h1.Dispose();
            Assert.AreEqual(0, mgr.WatchCount);
            mgr.SampleVisibleWatches(12.00, DateTime.UtcNow);
            Assert.AreEqual(4, getterCalls);

            // 5. 自定义模块：冲突拒绝不覆盖、旧句柄释放不注销新实例、异常模块不影响健康模块
            StubModule m1 = new StubModule("mod.battle", "战斗A", false);
            StubModule mConflict = new StubModule("mod.battle", "战斗冲突", false);
            StubModule mThrowing = new StubModule("mod.broken", "故障模块", true);

            IDisposable reg1 = Debuger.RegisterModule(m1);
            IDisposable regConflict = Debuger.RegisterModule(mConflict); // 应拒绝且不覆盖 m1
            IDisposable regThrowing = Debuger.RegisterModule(mThrowing);

            Assert.AreEqual(2, mgr.ModuleCount);
            List<DebugModuleViewData> views = mgr.CollectVisibleModuleViews();
            Assert.AreEqual(2, views.Count);
            Assert.AreEqual("战斗A", views[0].Title);
            Assert.IsFalse(views[0].HasError);
            Assert.IsTrue(views[1].HasError);

            // 注销 m1 后以相同 ID 注册 mNew；再次 Dispose 旧句柄 reg1 与 regConflict 不得误注销 mNew
            reg1.Dispose();
            StubModule mNew = new StubModule("mod.battle", "战斗新版", false);
            IDisposable regNew = Debuger.RegisterModule(mNew);
            reg1.Dispose();
            regConflict.Dispose();

            Assert.AreEqual(2, mgr.ModuleCount);
            List<DebugModuleViewData> views2 = mgr.CollectVisibleModuleViews();
            Assert.IsTrue(views2.Exists(v => v.Title == "战斗新版"));

            // 6. 会话重置清空所有注册
            Debuger.ResetSessionState();
            Assert.AreEqual(0, mgr.ModuleCount);
            Assert.AreEqual(0, mgr.WatchCount);
            regNew.Dispose();
            regThrowing.Dispose();
        }

        private sealed class StubModule : IDebugModule
        {
            private readonly bool mThrow;
            public string Id { get; }
            public string Title { get; }

            public StubModule(string id, string title, bool shouldThrow)
            {
                Id = id;
                Title = title;
                mThrow = shouldThrow;
            }

            public void CollectViewData(DebugModuleViewBuilder builder)
            {
                if (mThrow) throw new InvalidOperationException("module_view_failed");
                builder.Summary("ok").Section("基础").Row("状态", "正常", DebugValueTone.Success);
            }
        }
    }
}
