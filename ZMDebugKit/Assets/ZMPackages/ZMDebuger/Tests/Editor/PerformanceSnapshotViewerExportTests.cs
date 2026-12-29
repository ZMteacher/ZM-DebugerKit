using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using NUnit.Framework;
using UnityEngine;

namespace ZM.DebugerKit.Tests.Editor
{
    public class PerformanceSnapshotViewerExportTests
    {
        private string mTempDir;

        [SetUp]
        public void SetUp()
        {
            Debuger.ResetSessionState();
            mTempDir = Path.Combine(Path.GetTempPath(), "ZMDebugKit_V16_" + Guid.NewGuid().ToString("N"));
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
        public void PerformanceMetricsCalculator_FixedFrameSequence_ComputesExactAverageAnd1PercentLow()
        {
            PerformanceMetricsCalculator calc = new PerformanceMetricsCalculator(600);

            // 1. 不足 100 帧 -> 1% Low 不可就绪（显示“采样中”）
            for (int i = 0; i < 50; i++)
            {
                Assert.IsTrue(calc.RecordFrame(1f / 60f));
            }
            calc.ComputeFpsMetrics(out _, out _, out float avg50, out _, out bool ready50);
            Assert.IsFalse(ready50, "样本不足 100 帧时 1% Low 应处于采样中");
            Assert.AreEqual(60f, avg50, 0.05f);

            // 2. 暂停恢复后跳过恢复首帧长间隔
            calc.NotifyApplicationPauseOrFocusResume();
            Assert.IsFalse(calc.RecordFrame(3.5f), "切回前台后的暂停间隔帧应被排除");
            Assert.AreEqual(50, calc.SampleCount);

            // 3. 固定 100 帧序列：99 帧 10ms + 1 帧 100ms
            //    总秒数 = 0.99 + 0.10 = 1.09s -> Avg = 100 / 1.09 = 91.743 FPS
            //    最慢 ceil(100 * 0.01) = 1 帧 (0.10s) -> 1% Low = 10.0 FPS
            calc.Reset();
            for (int i = 0; i < 99; i++) calc.RecordFrame(0.010f);
            calc.RecordFrame(0.100f);

            calc.ComputeFpsMetrics(out _, out _, out float avg100, out float low1, out bool ready100);
            Assert.IsTrue(ready100);
            Assert.AreEqual(100f / 1.09f, avg100, 0.05f);
            Assert.AreEqual(10f, low1, 0.01f);

            // 4. OptionalMetric 不支持时输出“不可用”，绝不用 0 伪装
            Assert.AreEqual("不可用", OptionalMetric.Unavailable.FormatCount());
            Assert.AreEqual("不可用", OptionalMetric.Unavailable.FormatBytes());
        }

        [Test]
        public void ExceptionSnapshot_CapturesExactPre100Context_Coalesces30s_FailClosedSanitizer_AndBoundedDisk()
        {
            string snapDir = Path.Combine(mTempDir, "snapshots");
            Directory.CreateDirectory(snapDir);
            string userFile = Path.Combine(snapDir, "user_important.json");
            File.WriteAllText(userFile, "{\"keep\":true}", Encoding.UTF8);

            double fakeNow = 500.0;
            ExceptionSnapshotManager mgr = ExceptionSnapshotManager.Shared;
            mgr.MonotonicSecondsProvider = () => fakeNow;

            bool throwInSanitizer = false;
            LogConfig cfg = new LogConfig
            {
                openLog = true,
                logSave = true,
                showFPS = false,
                enableExceptionSnapshots = true,
                snapshotAndExportFilter = text =>
                {
                    if (throwInSanitizer && text.Contains("SECRET_CRASH_TOKEN"))
                        throw new InvalidOperationException("sanitizer_failed_internal_SECRET_LEAK");
                    return text.Replace("SECRET_OK_TOKEN", "***");
                }
            };
            Debuger.cfg = cfg;
            mgr.ConfigureFromConfig(cfg, snapDir);
            LogEventHub.ClearHistory();

            // 顺序写入 150 条普通日志（seq 1..150）
            for (int i = 1; i <= 150; i++)
            {
                Debuger.Log($"ctx_line_{i}_SECRET_OK_TOKEN");
            }

            // 触发异常（seq = 151），随后立即写入后续日志（seq = 152）
            LogEventHub.SimulateUnityLogCallback("InvalidOperationException: crash_SECRET_OK_TOKEN", "at Battle.Tick()", LogType.Exception);
            Debuger.Log("post_exception_log_must_not_mix_in");

            List<ExceptionSnapshotRecord> snaps = mgr.GetSnapshots();
            Assert.AreEqual(1, snaps.Count);
            ExceptionSnapshotRecord s1 = snaps[0];
            Assert.AreEqual(151, s1.TriggerSequenceId);
            Assert.AreEqual(100, s1.ContextEvents.Count, "150 条前置日志后应精确保留第 51..150 条共 100 条");
            Assert.AreEqual(51, s1.ContextEvents[0].SequenceId);
            Assert.AreEqual(150, s1.ContextEvents[99].SequenceId);
            Assert.IsFalse(s1.Message.Contains("SECRET_OK_TOKEN"), "正常脱敏应生效");
            Assert.IsFalse(s1.ContextEvents[99].Message.Contains("SECRET_OK_TOKEN"));

            // 30 秒内同签名异常应合并计数而不新增重复快照
            fakeNow += 10.0;
            LogEventHub.SimulateUnityLogCallback("InvalidOperationException: crash_SECRET_OK_TOKEN", "at Battle.Tick()", LogType.Exception);
            Assert.AreEqual(1, mgr.GetSnapshots().Count);
            Assert.AreEqual(2, mgr.GetSnapshots()[0].MergedCount);

            // 脱敏回调抛异常时必须失败封闭替换占位符，严禁泄露原文
            fakeNow += 40.0;
            throwInSanitizer = true;
            LogEventHub.SimulateUnityLogCallback("NullReferenceException: SECRET_CRASH_TOKEN", "at SecretFrame()", LogType.Exception);
            Assert.AreEqual(2, mgr.GetSnapshots().Count);
            Assert.AreEqual(ExceptionSnapshotManager.SnapshotFilterFailedPlaceholder, mgr.GetSnapshots()[1].Message);
            Assert.IsFalse(mgr.GetSnapshots()[1].Message.Contains("SECRET_CRASH_TOKEN"));

            Assert.IsTrue(mgr.WaitForPendingWrites(3000), "快照后台写入应在超时内完成");
            Assert.IsTrue(File.Exists(userFile), "快照目录内非框架用户文件绝不可被误删");
            string diskPath = mgr.GetSnapshots()[0].DiskFilePath;
            Assert.IsTrue(!string.IsNullOrEmpty(diskPath) && File.Exists(diskPath),
                $"首条快照应成功落盘，当前 DiskFilePath='{diskPath ?? "<null>"}', LastWarning='{mgr.LastWriteError ?? "<none>"}'");
        }

        [Test]
        public void ViewerLogStore_Storm100k_Strict64Budget_FilterSliceCollapsePauseAndExportCancel()
        {
            ViewerLogStore store = new ViewerLogStore();

            // 1. 10 万条混合洪峰（2% Error）-> 峰值受限、每帧<=64、高优先级0丢弃
            for (int i = 0; i < 100000; i++)
            {
                bool isErr = (i % 50) == 0;
                store.EnqueueFromAnyThread(new LogEventRecord(
                    i + 1,
                    DateTime.UtcNow,
                    1,
                    isErr ? LogLevel.Error : LogLevel.Info,
                    isErr ? LogType.Error : LogType.Log,
                    isErr ? "Network" : "Gameplay",
                    "DevA",
                    LogColor.None,
                    $"storm_msg_{i % 10}",
                    $"storm_msg_{i % 10}",
                    string.Empty,
                    LogEventSource.Debuger));
            }

            Assert.LessOrEqual(store.PeakPendingCount, ViewerLogStore.DefaultMaxPendingCount);
            Assert.LessOrEqual(store.PeakPendingBytes, ViewerLogStore.DefaultMaxPendingBytes);
            Assert.AreEqual(0, store.TotalDroppedError, "混合洪峰下高优先级 Error 应优先保留");

            int frames = 0;
            while (store.HasPendingWork && frames < 200)
            {
                int processed = store.TickMainThreadFrame();
                Assert.LessOrEqual(processed, ViewerLogStore.DefaultMaxEntriesPerFrame, "单帧消费（含丢弃汇总）绝不可超 64 条");
                frames++;
            }
            Assert.IsFalse(store.HasPendingWork);
            Assert.Greater(store.TotalDroppedCount, 90000);

            // 2. 分帧筛选 + 折叠 + 暂停滚动不丢采集
            store.Filter.ModuleFilter = "Network";
            store.Filter.CollapseDuplicates = true;
            store.MarkFilterDirty();
            Assert.IsTrue(store.IsFilteringInProgress);
            int sliceFrames = 0;
            while (store.IsFilteringInProgress && sliceFrames < 50)
            {
                store.TickMainThreadFrame(filterSliceBudget: 256);
                sliceFrames++;
            }
            Assert.IsFalse(store.IsFilteringInProgress);
            Assert.Greater(store.DisplayRowCount, 0);
            Assert.Greater(store.CollapsedHiddenCount, 0);

            store.PauseScroll = true;
            store.EnqueueFromAnyThread(new LogEventRecord(
                200001, DateTime.UtcNow, 1, LogLevel.Error, LogType.Error, "Network", "DevA", LogColor.None,
                "paused_still_captured_SECRET_VAL", "paused_still_captured_SECRET_VAL", string.Empty, LogEventSource.Debuger));
            store.TickMainThreadFrame();
            Assert.AreEqual(1, store.UnseenWhilePaused, "暂停滚动时新日志仍须持续采集并统计待看条数");

            // 3. 脱敏一键导出 + 第二次取消不破坏第一份且无 .tmp 残留
            string exportDir = Path.Combine(mTempDir, "exports");
            List<LogEventRecord> exportSnap = store.CreateFilteredExportSnapshot();

            DebugExportResult first = DebugLogExporter.ExportLogRecordsAsync(
                exportSnap,
                exportDir,
                "NetworkOnly",
                text => text.Replace("SECRET_VAL", "***"),
                CancellationToken.None).GetAwaiter().GetResult();

            Assert.AreEqual(DebugExportStatus.Succeeded, first.Status);
            Assert.IsTrue(File.Exists(first.OutputPath));
            string exportedText = File.ReadAllText(first.OutputPath, Encoding.UTF8);
            Assert.IsFalse(exportedText.Contains("SECRET_VAL"), "导出内容必须走脱敏过滤");

            CancellationTokenSource cts = new CancellationTokenSource();
            cts.Cancel();
            DebugExportResult cancelled = DebugLogExporter.ExportLogRecordsAsync(
                exportSnap,
                exportDir,
                "CancelledRun",
                null,
                cts.Token).GetAwaiter().GetResult();

            Assert.AreEqual(DebugExportStatus.Cancelled, cancelled.Status);
            Assert.IsTrue(File.Exists(first.OutputPath), "取消第二次导出绝不可破坏第一份已完成导出");
            Assert.AreEqual(0, Directory.GetFiles(exportDir, "*.tmp").Length, "取消导出后不得残留未完成 .tmp 文件");
        }

        [Test]
        public void VectorIconLibrary_AllIcons_ProduceValidAntiAliasedCoverage()
        {
            foreach (DebugIconId id in Enum.GetValues(typeof(DebugIconId)))
            {
                byte[] mask = DebugVectorIconLibrary.RasterizeAlphaMask(id, 32);
                Assert.AreEqual(32 * 32, mask.Length);
                int lit = mask.Count(a => a > 0);
                int aaPixels = mask.Count(a => a > 0 && a < 255);
                Assert.Greater(lit, 20, $"图标 {id} 必须渲染有效几何像素");
                Assert.Greater(aaPixels, 5, $"图标 {id} 必须包含抗锯齿边缘像素");
            }
        }

        [Test]
        public void UiScale_AdaptsToDesktopMobileDpiAndUserStepsSafely()
        {
            // 360x640 窄屏高 DPI 仍受宽屏保底约束，不挤爆屏幕
            float narrowScale = DebugThemePalette.ComputeEffectiveUiScale(360, 640, 320f, 1.0f);
            Assert.LessOrEqual(narrowScale, 1.1f);
            Assert.GreaterOrEqual(DebugThemePalette.ScaleFontSize(DebugThemePalette.BaseFontSizeBody, narrowScale), 15);

            // 1920x1080 桌面 Game View 自动放大至易读字号（~24px）
            float desktop1080 = DebugThemePalette.ComputeEffectiveUiScale(1920, 1080, 96f, 1.0f);
            Assert.GreaterOrEqual(DebugThemePalette.ScaleFontSize(DebugThemePalette.BaseFontSizeBody, desktop1080), 22);

            // 1080x2400 高分手机按 DPI 适配
            float mobileHighDpi = DebugThemePalette.ComputeEffectiveUiScale(1080, 2400, 420f, 1.0f);
            Assert.Greater(mobileHighDpi, desktop1080);

            // 用户 A+ / A- 步进与异常值保护（默认即为最小字号 0.8x，LogConfig 保持同步）
            DebugThemePalette.ResetUserUiScaleSession();
            Assert.AreEqual(DebugThemePalette.MinUserUiScale, DebugThemePalette.DefaultUserUiScale, 0.001f);
            Assert.AreEqual(DebugThemePalette.MinUserUiScale, DebugThemePalette.UserUiScale, 0.001f);
            Assert.AreEqual(DebugThemePalette.MinUserUiScale, new LogConfig().viewerFontScale, 0.001f);
            DebugThemePalette.StepUserUiScale(+2);
            Assert.Greater(DebugThemePalette.UserUiScale, DebugThemePalette.MinUserUiScale);
            DebugThemePalette.StepUserUiScale(-5);
            Assert.AreEqual(DebugThemePalette.MinUserUiScale, DebugThemePalette.UserUiScale, 0.001f);
            DebugThemePalette.SetUserUiScale(float.NaN, persist: false);
            Assert.AreEqual(DebugThemePalette.DefaultUserUiScale, DebugThemePalette.UserUiScale, 0.001f);
        }

        [Test]
        public void RecentWindowFps_SmoothsSingleVsyncSlip_AndReflectsRealDropsAndZeroAllocVersions()
        {
            PerformanceMetricsCalculator calc = new PerformanceMetricsCalculator(600);

            // 1. 60Hz 手机运行中偶尔 1 帧错过 VSync (33.3ms)：0.25s 滑窗 FPS 应平滑在 ~56 FPS，绝不剧烈抖动到 30 FPS
            for (int i = 0; i < 14; i++) calc.RecordFrame(1f / 60f);
            calc.RecordFrame(1f / 30f);
            calc.ComputeRecentFps(out float smoothFps, out float smoothMs);
            Assert.Greater(smoothFps, 52f, "单帧 VSync 抖动不应导致即时 FPS 读数跳水到 30 FPS");
            Assert.Less(smoothMs, 19.5f);

            // 2. 持续 0.3s 真正跌到 30 FPS 时，应如实反馈 30 FPS
            for (int i = 0; i < 10; i++) calc.RecordFrame(1f / 30f);
            calc.ComputeRecentFps(out float realDropFps, out float realDropMs);
            Assert.AreEqual(30f, realDropFps, 0.5f, "真实持续降帧到 30 FPS 时必须准确反映");
            Assert.AreEqual(33.33f, realDropMs, 0.5f);

            // 3. CodeTimingTracker.MutationVersion 与 ExceptionSnapshotManager.SnapshotCount / CopySnapshotsTo 零分配同步一致
            int ver0 = CodeTimingTracker.MutationVersion;
            CodeTimingTracker.RecordSample("DetailScroll.Test", 1.2);
            Assert.Greater(CodeTimingTracker.MutationVersion, ver0);
            List<ExceptionSnapshotRecord> scratch = new List<ExceptionSnapshotRecord>();
            ExceptionSnapshotManager.Shared.CopySnapshotsTo(scratch);
            Assert.AreEqual(ExceptionSnapshotManager.Shared.SnapshotCount, scratch.Count);
            Assert.AreEqual(ExceptionSnapshotManager.Shared.GetSnapshots().Count, scratch.Count);
            RuntimeHudUIKit.PrewarmViewerUiGlyphs();
        }

        [Test]
        public void FrostedHudLayout_HeightModesOpacityCycleAndPerLevelStoreCounters_WorkConsistently()
        {
            // 1. 默认大半屏 (72%)、标准不透明度 (85%)，独立性能浮层默认关闭
            DebugThemePalette.ResetUserUiScaleSession();
            Assert.AreEqual(DebugHudHeightMode.LargeHalf, DebugThemePalette.HudHeightMode);
            Assert.AreEqual(1, DebugThemePalette.HudOpacityIndex);
            Assert.IsFalse(PerformanceOverlay.IsOverlayVisible);

            Rect portraitSafe = new Rect(0f, 0f, 1080f, 2400f);
            float scale = DebugThemePalette.ComputeEffectiveUiScale(1080, 2400, 420f, 1.0f);
            Rect compactRect = DebugThemePalette.ComputeHudPanelRect(portraitSafe, scale, DebugHudHeightMode.CompactHalf);
            Rect largeRect = DebugThemePalette.ComputeHudPanelRect(portraitSafe, scale, DebugHudHeightMode.LargeHalf);
            Rect fullRect = DebugThemePalette.ComputeHudPanelRect(portraitSafe, scale, DebugHudHeightMode.Fullscreen);

            Assert.Greater(largeRect.height, compactRect.height, "大半屏高度应大于半屏");
            Assert.Greater(fullRect.height, largeRect.height, "全屏高度应大于大半屏");
            Assert.Greater(largeRect.y, portraitSafe.y + portraitSafe.height * 0.22f, "大半屏顶部必须留出足够活游戏视野");
            Assert.LessOrEqual(largeRect.yMax, portraitSafe.yMax, "大半屏底边不得超出安全区");

            // 一键切换大半屏 <-> 全屏与通透度循环
            DebugThemePalette.ToggleLargeHalfAndFullscreen(persist: false);
            Assert.AreEqual(DebugHudHeightMode.Fullscreen, DebugThemePalette.HudHeightMode);
            DebugThemePalette.ToggleLargeHalfAndFullscreen(persist: false);
            Assert.AreEqual(DebugHudHeightMode.LargeHalf, DebugThemePalette.HudHeightMode);

            DebugThemePalette.CycleHudOpacity(persist: false);
            Assert.AreEqual(2, DebugThemePalette.HudOpacityIndex);
            DebugThemePalette.CycleHudOpacity(persist: false);
            Assert.AreEqual(0, DebugThemePalette.HudOpacityIndex);

            // 2. ViewerLogStore 分级别增量计数（入队、环形淘汰、清空）
            ViewerLogStore store = new ViewerLogStore(maxStoredEntries: 64);
            store.EnqueueFromAnyThread(new LogEventRecord(1, DateTime.UtcNow, 1, LogLevel.Trace, LogType.Log, "A", "", LogColor.None, "t", "t", "", LogEventSource.Debuger));
            store.EnqueueFromAnyThread(new LogEventRecord(2, DateTime.UtcNow, 1, LogLevel.Debug, LogType.Log, "A", "", LogColor.None, "d", "d", "", LogEventSource.Debuger));
            store.EnqueueFromAnyThread(new LogEventRecord(3, DateTime.UtcNow, 1, LogLevel.Info, LogType.Log, "A", "", LogColor.None, "i", "i", "", LogEventSource.Debuger));
            store.EnqueueFromAnyThread(new LogEventRecord(4, DateTime.UtcNow, 1, LogLevel.Warning, LogType.Warning, "A", "", LogColor.None, "w", "w", "", LogEventSource.Debuger));
            store.EnqueueFromAnyThread(new LogEventRecord(5, DateTime.UtcNow, 1, LogLevel.Error, LogType.Error, "A", "", LogColor.None, "e", "e", "", LogEventSource.Debuger));
            store.TickMainThreadFrame();

            Assert.AreEqual(1, store.TraceBadgeCount);
            Assert.AreEqual(1, store.DebugBadgeCount);
            Assert.AreEqual(1, store.InfoBadgeCount);
            Assert.AreEqual(1, store.WarningBadgeCount);
            Assert.AreEqual(1, store.ErrorBadgeCount);

            store.ClearAll();
            Assert.AreEqual(0, store.TraceBadgeCount + store.DebugBadgeCount + store.InfoBadgeCount + store.WarningBadgeCount + store.ErrorBadgeCount);

            // 3. FPS 胶囊文本缓存与剪贴板/WebGL 纯内存脱敏导出
            Assert.AreEqual("-- FPS", RuntimeHudUIKit.GetCachedFpsText(0f));
            Assert.AreEqual("60 FPS", RuntimeHudUIKit.GetCachedFpsText(59.8f));
            Assert.AreSame(RuntimeHudUIKit.GetCachedFpsText(60.1f), RuntimeHudUIKit.GetCachedFpsText(59.9f), "同整数 FPS 应复用字符串零分配");

            string copied = null;
            Debuger.cfg.clipboardCopyHandler = text => copied = text;
            RuntimeHudUIKit.CopyToClipboard("wx_clipboard_payload");
            Assert.AreEqual("wx_clipboard_payload", copied, "自定义剪贴板桥接（微信小游戏/WebGL）应被正确调用");

            string memExport = DebugLogExporter.BuildSanitizedLogsText(
                new[] { new LogEventRecord(9, DateTime.UtcNow, 1, LogLevel.Error, LogType.Error, "Net", "", LogColor.None, "tok=SECRET", "tok=SECRET", "", LogEventSource.Debuger) },
                "WebGLScope",
                s => s.Replace("SECRET", "***"),
                64 * 1024,
                out int memCount,
                out bool memTrunc);
            Assert.AreEqual(1, memCount);
            Assert.IsFalse(memTrunc);
            Assert.IsFalse(memExport.Contains("SECRET"), "WebGL 内存导出也必须严格脱敏");
        }

        [Test]
        public void BakedFrameTimeChartAndCapsuleCache_ProduceValidPixelsAndTrackTrendVersion()
        {
            // 1. 趋势图整图烘焙：空样本仍输出双虚线基准，混合样本输出青/琥珀/绯红柱体且无越界
            int w = RuntimeHudUIKit.FrameChartTexWidth;
            int h = RuntimeHudUIKit.FrameChartTexHeight;
            Color32[] pixels = new Color32[w * h];

            RuntimeHudUIKit.RasterizeFrameTimeChartPixels(Array.Empty<float>(), 0, w, h, pixels, out float emptyMaxMs);
            Assert.Greater(emptyMaxMs, 40f);
            int dashOnlyPixels = pixels.Count(p => p.a > 0);
            Assert.Greater(dashOnlyPixels, 100, "空样本时仍应光栅化 16.7ms / 33.3ms 双虚线参考线");

            float[] mixed = { 8.0f, 22.0f, 48.0f };
            RuntimeHudUIKit.RasterizeFrameTimeChartPixels(mixed, mixed.Length, w, h, pixels, out float mixedMaxMs);
            Assert.Greater(mixedMaxMs, 48f);
            int cyanCount = pixels.Count(p => p.a == 255 && p.b > 180 && p.r < 60);
            int amberCount = pixels.Count(p => p.a == 255 && p.r > 180 && p.g > 110 && p.b < 30);
            int crimsonCount = pixels.Count(p => p.a == 255 && p.r > 180 && p.g < 80 && p.b < 80);
            Assert.Greater(cyanCount, 0, "低耗时帧应渲染为青色柱体");
            Assert.Greater(amberCount, 0, "16.7~33.3ms 帧应渲染为琥珀色柱体");
            Assert.Greater(crimsonCount, 0, ">33.3ms 卡顿帧应渲染为绯红色柱体");

            // 感知非线性映射保证高帧率(4ms)柱体饱满可见，且与 16.7ms/33.3ms 参考线严格单调对齐
            float h4 = RuntimeHudUIKit.MapFrameMsToNormalizedHeight(4f, 42f);
            float h16 = RuntimeHudUIKit.MapFrameMsToNormalizedHeight(16.7f, 42f);
            float h33 = RuntimeHudUIKit.MapFrameMsToNormalizedHeight(33.3f, 42f);
            Assert.Greater(h4, 0.20f, "4ms 高帧率帧耗时柱体应占据至少 20% 高度以便肉眼识别波动");
            Assert.Greater(h16, h4);
            Assert.Greater(h33, h16);

            // 2. 单贴图合成原语（圆角玻璃壳 + 发光圆点 + 抗锯齿 × 图标）应输出有效抗锯齿像素且无越界
            Color32[] hudPixels = new Color32[160 * 100];
            RuntimeHudUIKit.BlitRoundedRectGui(hudPixels, 160, 100, 1f, 0f, 0f, 160f, 100f, 10f, DebugThemePalette.GlassTopTint, DebugThemePalette.GlassBottomTint, Color.white, 1f, frostedGrain: true, topLitRim: true);
            RuntimeHudUIKit.BlitCircleDotGui(hudPixels, 160, 100, 1f, 14f, 14f, 3.5f, DebugThemePalette.AccentHover);
            RuntimeHudUIKit.BlitCloseIconGui(hudPixels, 160, 100, 1f, 146f, 14f, 4f, 1.3f, DebugThemePalette.TextPrimary);
            Assert.Greater(hudPixels.Count(p => p.a > 200), 10000, "整卡合成玻璃壳应填充主体像素");
            Assert.AreEqual(0, hudPixels[0].a, "圆角外角像素应保持透明");

            // 3. TrendVersion 随每次快照发布严格递增
            int v0 = PerformanceMonitorService.TrendVersion;
            PerformanceMonitorService.TickFrameOnMainThread(0.016f);
            PerformanceMonitorService.PublishSnapshotNow();
            int v1 = PerformanceMonitorService.TrendVersion;
            Assert.Greater(v1, v0, "发布性能快照后 TrendVersion 必须递增以驱动波形贴图 4 Hz 刷新");

            // 4. 单次降采样真毛玻璃模糊与圆角壳体烘焙（角外透明、中心融合模糊背景暖光）
            Color32[] screenSnap = new Color32[32 * 32];
            for (int i = 0; i < screenSnap.Length; i++) screenSnap[i] = new Color32(255, 160, 40, 255);
            RuntimeHudUIKit.SetCapturedScreenBackdrop(screenSnap, 32, 32, flipY: false);
            Assert.IsTrue(RuntimeHudUIKit.HasCapturedScreenBackdrop);

            Color32[] frostedOut = new Color32[120 * 160];
            RuntimeHudUIKit.BakeFrostedPanelPixels(frostedOut, 120, 160, screenSnap, 32, 32, false, new Rect(0, 200, 300, 400), 300, 600, 0.76f, 1f);
            Assert.AreEqual(0, frostedOut[0].a, "真毛玻璃圆角外部像素必须保持完全透明");
            Color32 centerPx = frostedOut[80 * 120 + 60];
            Assert.AreEqual(255, centerPx.a, "真毛玻璃面板内部不透明度应完整合成");
            Assert.Greater(centerPx.r, centerPx.b, "暖色模糊火光背景应自然透入毛玻璃面板中心");

            // 5. 性能监控 HUD 精简 -> 详细（被屏幕底边顶上移）-> 精简 后必须准确恢复精简前位置
            Vector2 savedCompact = Vector2.zero;
            bool hasSaved = false;
            Vector2 bottomPos = new Vector2(12f, 1580f);
            Vector2 expandedPos = PerformanceOverlay.ResolveToggleOffset(true, bottomPos, ref savedCompact, ref hasSaved);
            Assert.IsTrue(hasSaved);
            Assert.AreEqual(1580f, expandedPos.y, 0.01f);
            Vector2 clampedDetailedPos = new Vector2(12f, 1210f); // 模拟详细态触底后被 Clamp 顶起
            Vector2 restoredCompact = PerformanceOverlay.ResolveToggleOffset(false, clampedDetailedPos, ref savedCompact, ref hasSaved);
            Assert.AreEqual(bottomPos.x, restoredCompact.x, 0.01f);
            Assert.AreEqual(bottomPos.y, restoredCompact.y, 0.01f, "切回精简态应精确恢复展开前的坐标");

            // 6. 日志文件流式分析与脱敏分享桥接（支持钉钉/微信第三方自定义分享回调）
            string sampleLog = Path.Combine(mTempDir, "mobile_diag.log");
            File.WriteAllText(sampleLog,
                "Log >>> 10:00:01 ### 启动完成 token=SECRET_999\n" +
                "Warning >>> 10:00:02 ### 弱网重连\n" +
                "Error >>> 10:00:03 ### 协议超时 token=SECRET_999\n" +
                "Error >>> 10:00:04 ### 协议超时 token=SECRET_999\n" +
                "Exception >>> 10:00:05 ### NullReferenceException: obj is null\n",
                Encoding.UTF8);

            Func<string, string> sanitizer = s => s.Replace("SECRET_999", "***");
            DebugLogExporter.LogFileAnalysisReport report = DebugLogExporter.AnalyzeLogFile(sampleLog, sanitizer);
            Assert.AreEqual(5, report.TotalLines);
            Assert.AreEqual(1, report.ExceptionCount);
            Assert.AreEqual(2, report.ErrorCount);
            Assert.AreEqual(1, report.WarningCount);
            Assert.AreEqual(1, report.InfoCount);
            Assert.GreaterOrEqual(report.TopIssues.Count, 1);
            string reportTxt = report.ToFormattedReport();
            Assert.IsFalse(reportTxt.Contains("SECRET_999"), "分析报告必须严格脱敏");

            string sharedPath = null;
            string sharedPayload = null;
            Debuger.cfg.fileShareHandler = (path, txt) => { sharedPath = path; sharedPayload = txt; };
            bool okShare = DebugLogShareBridge.ShareLogFile(sampleLog, reportTxt, "tail token=SECRET_999", sanitizer, out string shareMsg);
            Assert.IsTrue(okShare, shareMsg);
            Assert.IsTrue(!string.IsNullOrEmpty(sharedPath) && File.Exists(sharedPath), "分享前应生成脱敏后的有效日志文件");
            Assert.IsFalse(File.ReadAllText(sharedPath, Encoding.UTF8).Contains("SECRET_999"), "待分享的日志文件副本必须脱敏");
            Assert.IsFalse(sharedPayload.Contains("SECRET_999"), "分享摘要文本必须脱敏");
        }

        [Test]
        public void HeadlessBenchmark_DingTalkWebhook_Shake_TextClamp_AndAndroidFileProvider_WorkSafely()
        {
            // 1. 无头静默压测录帧：98 帧 10ms + 1 帧 20ms + 1 帧 50ms -> 总耗时 1.05s, Avg≈95.24, 1% Low=20, Jank16=2, Jank33=1
            HeadlessBenchmarkReport completedFromCallback = null;
            PerformanceMonitorService.OnHeadlessBenchmarkCompleted = r => completedFromCallback = r;
            PerformanceMonitorService.StartHeadlessBenchmark(targetDurationSeconds: 0f, label: "UnitTestBench");
            Assert.IsTrue(PerformanceMonitorService.IsHeadlessBenchmarkRunning);

            for (int i = 0; i < 98; i++) PerformanceMonitorService.TickFrameOnMainThread(0.010f);
            PerformanceMonitorService.TickFrameOnMainThread(0.020f);
            PerformanceMonitorService.TickFrameOnMainThread(0.050f);

            HeadlessBenchmarkReport bench = PerformanceMonitorService.StopHeadlessBenchmark();
            Assert.IsFalse(PerformanceMonitorService.IsHeadlessBenchmarkRunning);
            Assert.IsTrue(bench != null && ReferenceEquals(bench, completedFromCallback));
            Assert.AreEqual(100, bench.TotalFrames);
            Assert.AreEqual(100f / 1.05f, bench.AverageFps, 0.1f);
            Assert.AreEqual(20f, bench.OnePercentLowFps, 0.1f);
            Assert.AreEqual(20f, bench.MinFps, 0.1f);
            Assert.AreEqual(10f, bench.P50FrameMs, 0.1f);
            Assert.AreEqual(2, bench.Jank16Count);
            Assert.AreEqual(1, bench.Jank33Count);
            string benchText = bench.ToFormattedReport();
            Assert.IsTrue(benchText.Contains("UnitTestBench"));
            Assert.IsTrue(benchText.Contains("1% Low"));
            string benchAscii = bench.ToFormattedReport(useAscii: true);
            Assert.IsTrue(benchAscii.Contains("Headless Benchmark Report"));
            Assert.IsTrue(benchAscii.Contains("1% Low"));

            // 定时压测到期应自动停止并回调报告
            completedFromCallback = null;
            PerformanceMonitorService.StartHeadlessBenchmark(targetDurationSeconds: 0.05f, label: "AutoStopBench");
            for (int i = 0; i < 10; i++) PerformanceMonitorService.TickFrameOnMainThread(0.010f);
            Assert.IsFalse(PerformanceMonitorService.IsHeadlessBenchmarkRunning, "定时压测到期后应自动停止");
            Assert.IsTrue(completedFromCallback != null && completedFromCallback.Label == "AutoStopBench");

            // 2. 钉钉群机器人 HMAC-SHA256 加签 + Markdown JSON 转义 + 失败封闭脱敏
            string plainUrl = DingTalkWebhookSender.BuildSignedWebhookUrl("https://oapi.dingtalk.com/robot/send?access_token=abc", "");
            Assert.AreEqual("https://oapi.dingtalk.com/robot/send?access_token=abc", plainUrl);

            string signedUrl = DingTalkWebhookSender.BuildSignedWebhookUrl(
                "https://oapi.dingtalk.com/robot/send?access_token=abc",
                "SEC_test_secret_123",
                timestampMsOverride: 1700000000000L);
            Assert.IsTrue(signedUrl.Contains("&timestamp=1700000000000&sign="), "加签 URL 必须附带 timestamp 与 URL 编码后的 sign");
            string signedUrlRepeat = DingTalkWebhookSender.BuildSignedWebhookUrl(
                "https://oapi.dingtalk.com/robot/send?access_token=abc",
                "SEC_test_secret_123",
                timestampMsOverride: 1700000000000L);
            Assert.AreEqual(signedUrl, signedUrlRepeat, "同时间戳加签应完全确定一致");

            string okJson = DingTalkWebhookSender.BuildMarkdownPayloadJson(
                "标题\"A\"",
                "line1\npath=C:\\Logs\\a.log token=SECRET_DT",
                s => s.Replace("SECRET_DT", "***"));
            Assert.IsTrue(okJson.Contains("\"msgtype\":\"markdown\""));
            Assert.IsTrue(okJson.Contains("标题\\\"A\\\""));
            Assert.IsTrue(okJson.Contains("C:\\\\Logs\\\\a.log"));
            Assert.IsFalse(okJson.Contains("SECRET_DT"), "钉钉推送正文明文必须经过脱敏");

            string failClosedJson = DingTalkWebhookSender.BuildMarkdownPayloadJson(
                "Title",
                "RAW_SECRET_LEAK",
                _ => throw new InvalidOperationException("boom"));
            Assert.IsFalse(failClosedJson.Contains("RAW_SECRET_LEAK"), "脱敏回调异常时钉钉推送必须失败封闭，严禁泄露原文");
            Assert.IsTrue(failClosedJson.Contains(ExceptionSnapshotManager.SnapshotFilterFailedPlaceholder));

            // 3. IMGUI 65535 顶点截断保护（未超限零分配直返，超限保留首尾并附提示）
            string shortTxt = "short stack trace";
            Assert.AreSame(shortTxt, RuntimeHudUIKit.ClampForImGuiTextMesh(shortTxt, 10000));

            string hugeTxt = "HEAD_MARKER_" + new string('A', 22000) + "_TAIL_MARKER";
            string clamped = RuntimeHudUIKit.ClampForImGuiTextMesh(hugeTxt, 10000);
            Assert.Less(clamped.Length, 10500);
            Assert.IsTrue(clamped.StartsWith("HEAD_MARKER_"), "截断后应保留头部异常原因");
            Assert.IsTrue(clamped.EndsWith("_TAIL_MARKER"), "截断后应保留尾部关键调用帧");

            // 4. 移动端防误触摇一摇检测器（静置不触发、单次磕碰不触发、0.45s 内双峰值触发、1s 冷却生效）
            ShakeGestureDetector shake = default;
            float t = 1f;
            for (int i = 0; i < 40; i++)
            {
                t += 0.02f;
                Assert.IsFalse(shake.Update(new Vector3(0f, -1f, 0f), t), "静置重力绝不可误触发摇一摇");
            }
            // 单次磕碰后间隔 > 0.45s 不应触发
            t += 0.02f;
            Assert.IsFalse(shake.Update(new Vector3(2.4f, -1f, 0f), t));
            t += 0.60f;
            Assert.IsFalse(shake.Update(new Vector3(0f, -1f, 0f), t));
            // 0.45s 窗口内出现 2 次 ≥1.5g 峰值应精确触发一次
            t += 0.05f;
            Assert.IsFalse(shake.Update(new Vector3(2.8f, -1f, 0f), t));
            t += 0.14f;
            Assert.IsTrue(shake.Update(new Vector3(-2.8f, -1f, 0f), t), "窗口内双加速脉冲应触发摇一摇");
            // 1.0s 冷却期内再摇不应重复触发
            t += 0.10f;
            Assert.IsFalse(shake.Update(new Vector3(3.0f, -1f, 0f), t));
            t += 0.14f;
            Assert.IsFalse(shake.Update(new Vector3(-3.0f, -1f, 0f), t), "冷却期内应屏蔽连续重复触发");

            // 5. 异步文件分享准备阶段纯后台可执行，主线程只负责拉起系统分享/回调
            string asyncLog = Path.Combine(mTempDir, "async_share.log");
            File.WriteAllText(asyncLog, "Error >>> 12:00:00 ### async token=SECRET_ASYNC\n", Encoding.UTF8);
            PreparedShareBundle bundle = DebugLogShareBridge.PrepareShareBundle(
                asyncLog,
                Path.Combine(mTempDir, "exports_async"),
                "summary token=SECRET_ASYNC",
                "tail token=SECRET_ASYNC",
                s => s.Replace("SECRET_ASYNC", "***"));
            Assert.IsTrue(bundle.Succeeded, "异步分享包准备应成功");
            Assert.IsFalse(File.ReadAllText(bundle.ShareFilePath, Encoding.UTF8).Contains("SECRET_ASYNC"), "异步分享文件副本必须脱敏");
            Assert.IsFalse(bundle.ShareText.Contains("SECRET_ASYNC"), "异步分享摘要与末尾节选均必须脱敏");

            // 6. Editor Android FileProvider 一键配置工具（空清单生成、已有清单无损合并、重复执行幂等）
            string pathsXml = ZMDebugAndroidShareSetup.GenerateFilePathsXml();
            Assert.IsTrue(pathsXml.Contains("<external-files-path"));
            Assert.IsTrue(pathsXml.Contains("<files-path"));
            Assert.IsTrue(pathsXml.Contains("<cache-path"));

            string freshManifest = ZMDebugAndroidShareSetup.MergeAndroidManifestWithFileProvider(null, out bool freshAlready);
            Assert.IsFalse(freshAlready);
            Assert.IsTrue(freshManifest.Contains("${applicationId}.zmdebugkit.fileprovider"));
            Assert.IsTrue(freshManifest.Contains("com.unity3d.player.UnityPlayerActivity"), "默认清单必须包含 Unity 启动 Activity，避免桌面找不到图标");
            Assert.IsTrue(freshManifest.Contains("android.intent.action.MAIN"), "默认清单必须包含 MAIN 入口");
            Assert.IsTrue(freshManifest.Contains("android.intent.category.LAUNCHER"), "默认清单必须包含 LAUNCHER 桌面图标声明");

            string hostManifest =
                "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n" +
                "<manifest xmlns:android=\"http://schemas.android.com/apk/res/android\">\n" +
                "    <uses-permission android:name=\"android.permission.INTERNET\" />\n" +
                "    <application android:label=\"HostGame\">\n" +
                "        <activity android:name=\"com.unity3d.player.UnityPlayerActivity\">\n" +
                "            <intent-filter><action android:name=\"android.intent.action.MAIN\" /><category android:name=\"android.intent.category.LAUNCHER\" /></intent-filter>\n" +
                "        </activity>\n" +
                "    </application>\n" +
                "</manifest>\n";
            string merged = ZMDebugAndroidShareSetup.MergeAndroidManifestWithFileProvider(hostManifest, out bool mergedAlready);
            Assert.IsFalse(mergedAlready);
            Assert.IsTrue(merged.Contains("android.permission.INTERNET"), "无损合并必须完整保留宿主权限");
            Assert.IsTrue(merged.Contains("UnityPlayerActivity"), "无损合并必须完整保留宿主 Activity");
            Assert.IsTrue(merged.Contains("ZMDebugKitFileProvider"), "无损合并必须注入零依赖 FileProvider");

            string idempotent = ZMDebugAndroidShareSetup.MergeAndroidManifestWithFileProvider(merged, out bool secondAlready);
            Assert.IsTrue(secondAlready, "重复执行必须幂等检测已配置状态");
            Assert.AreEqual(merged, idempotent);

            // 旧版遗漏 LAUNCHER 的清单应自动自愈补齐 UnityPlayerActivity
            string brokenNoLauncher =
                "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n" +
                "<manifest xmlns:android=\"http://schemas.android.com/apk/res/android\">\n" +
                "    <application>\n" +
                "        <provider android:name=\"com.zm.debugkit.ZMDebugKitFileProvider\" android:authorities=\"${applicationId}.zmdebugkit.fileprovider\" />\n" +
                "    </application>\n" +
                "</manifest>\n";
            string healed = ZMDebugAndroidShareSetup.MergeAndroidManifestWithFileProvider(brokenNoLauncher, out bool healedAlready);
            Assert.IsFalse(healedAlready, "缺失 LAUNCHER 的旧清单应触发自愈补全");
            Assert.IsTrue(healed.Contains("android.intent.category.LAUNCHER"), "自愈后的清单必须恢复桌面启动图标");
        }

        [Test]
        public void WebGL_And_WeChatMiniGame_SingleThreadFallback_Download_Clipboard_AndAsciiLabels_WorkSafely()
        {
            try
            {
                RuntimeHudUIKit.SupportsBackgroundThreadsOverrideForTests = false;
                RuntimeHudUIKit.WebGlAsciiOverrideForTests = true;

                // 1. WebGL / 小游戏无中文字体时自动英文标签，杜绝 □□□ 方框
                Assert.IsTrue(RuntimeHudUIKit.UseAsciiLabels);
                Assert.AreEqual("N/A", OptionalMetric.Unavailable.FormatCount());
                Assert.AreEqual("N/A", OptionalMetric.Unavailable.FormatBytes());
                Assert.AreEqual("Perf HUD", RuntimeHudUIKit.L("性能监控 HUD", "Perf HUD"));

                // 2. 异常快照在单线程沙盒下强制禁用后台落盘线程，但内存快照与脱敏正常工作且 WaitForPendingWrites 立即返回不阻塞
                ExceptionSnapshotManager mgr = ExceptionSnapshotManager.Shared;
                LogConfig wxCfg = new LogConfig
                {
                    openLog = true,
                    logSave = true,
                    enableExceptionSnapshots = true,
                    snapshotAndExportFilter = s => s.Replace("WX_SECRET", "***")
                };
                Debuger.cfg = wxCfg;
                mgr.ConfigureFromConfig(wxCfg, Path.Combine(mTempDir, "wx_snaps"));
                Assert.IsFalse(mgr.DiskPersistenceEnabled, "WebGL / 微信小游戏严禁开启后台落盘线程");
                Assert.IsTrue(mgr.WaitForPendingWrites(10), "单线程下 WaitForPendingWrites 必须立即返回不休眠");

                LogEventHub.ClearHistory();
                Debuger.Log("wx_pre_log WX_SECRET");
                LogEventHub.SimulateUnityLogCallback("InvalidOperationException: wx_boom WX_SECRET", "at WxGame.Tick()", LogType.Exception);
                List<ExceptionSnapshotRecord> snaps = mgr.GetSnapshots();
                Assert.AreEqual(1, snaps.Count, "WebGL / 微信小游戏仍应完整捕获内存异常快照");
                Assert.IsFalse(snaps[0].Message.Contains("WX_SECRET"), "内存异常快照必须严格脱敏");

                // 3. 标准 WebGL 浏览器导出：同步已完成 Task（零 ThreadPool ContinueWith 卡死）+ 触发浏览器文件下载 + 剪贴板同步脱敏复制
                string downloadedName = null;
                string downloadedBody = null;
                string copiedText = null;
                RuntimeHudUIKit.WebGlDownloadOverrideForTests = (name, body, mime) =>
                {
                    downloadedName = name;
                    downloadedBody = body;
                    return true;
                };
                wxCfg.clipboardCopyHandler = txt => copiedText = txt;

                LogEventRecord[] sampleRows =
                {
                    new LogEventRecord(1, DateTime.UtcNow, 1, LogLevel.Error, LogType.Error, "Net", "", LogColor.None, "wx_err WX_SECRET", "wx_err WX_SECRET", "", LogEventSource.Debuger)
                };
                System.Threading.Tasks.Task<DebugExportResult> webGlLogTask = DebugLogExporter.ExportLogRecordsAsync(
                    sampleRows, string.Empty, "WebGL", wxCfg.snapshotAndExportFilter, CancellationToken.None);
                Assert.IsTrue(webGlLogTask.IsCompleted, "WebGL 导出必须同步完成，不得依赖 ThreadPool");
                Assert.AreEqual(DebugExportStatus.Succeeded, webGlLogTask.Result.Status);
                Assert.IsTrue(webGlLogTask.Result.OutputPath.StartsWith("download://", StringComparison.Ordinal));
                Assert.IsTrue(!string.IsNullOrEmpty(downloadedName) && downloadedName.EndsWith(".log"));
                Assert.IsFalse(downloadedBody.Contains("WX_SECRET"), "浏览器下载内容必须脱敏");
                Assert.IsFalse(copiedText.Contains("WX_SECRET"), "剪贴板同步内容必须脱敏");

                // 4. 微信小游戏导出（无浏览器 DOM <a> 下载）：自动回退 clipboard:// + wx.setClipboardData / clipboardCopyHandler
                downloadedName = null;
                copiedText = null;
                RuntimeHudUIKit.WebGlDownloadOverrideForTests = (_, __, ___) => false;

                System.Threading.Tasks.Task<DebugExportResult> wxLogTask = DebugLogExporter.ExportLogRecordsAsync(
                    sampleRows, string.Empty, "WeChatMiniGame", wxCfg.snapshotAndExportFilter, CancellationToken.None);
                Assert.IsTrue(wxLogTask.IsCompleted);
                Assert.AreEqual(DebugExportStatus.Succeeded, wxLogTask.Result.Status);
                Assert.AreEqual("clipboard://zm_logs", wxLogTask.Result.OutputPath);
                Assert.IsTrue(!string.IsNullOrEmpty(copiedText) && !copiedText.Contains("WX_SECRET"));

                // 5. WebGL / 微信小游戏快照导出同样同步完成且严格脱敏
                copiedText = null;
                System.Threading.Tasks.Task<DebugExportResult> wxSnapTask = DebugLogExporter.ExportExceptionSnapshotAsync(
                    snaps[0], string.Empty, wxCfg.snapshotAndExportFilter, CancellationToken.None);
                Assert.IsTrue(wxSnapTask.IsCompleted);
                Assert.AreEqual(DebugExportStatus.Succeeded, wxSnapTask.Result.Status);
                Assert.AreEqual("clipboard://zm_snapshot", wxSnapTask.Result.OutputPath);
                Assert.IsTrue(!string.IsNullOrEmpty(copiedText) && !copiedText.Contains("WX_SECRET"));
            }
            finally
            {
                RuntimeHudUIKit.SupportsBackgroundThreadsOverrideForTests = null;
                RuntimeHudUIKit.WebGlAsciiOverrideForTests = null;
                RuntimeHudUIKit.WebGlDownloadOverrideForTests = null;
            }
        }

        [Test]
        public void IdleFloatingCapsule_SkipsSnapshotAllocations_AndUpdatesInstantFps()
        {
            PerformanceMonitorService.ResetSession();
            Debuger.cfg = new LogConfig { enableExceptionSnapshots = false };

            // 首帧初始化一次基准快照（确保外部查询不为空）
            PerformanceMonitorService.TickFrameOnMainThread(0.016f);
            PerformanceSnapshot firstSnap = PerformanceMonitorService.LatestSnapshot;
            Assert.IsTrue(firstSnap != null, "首次采样应建立初始快照");

            // 闲置模式下推进超过 0.5s：应更新零分配 CurrentInstantFps，但不重复 new PerformanceSnapshot
            for (int i = 0; i < 40; i++)
            {
                PerformanceMonitorService.TickFrameOnMainThread(0.020f);
            }

            Assert.AreSame(firstSnap, PerformanceMonitorService.LatestSnapshot, "闲置仅显示小球时不应重复分配 PerformanceSnapshot");
            Assert.AreEqual(50.0, PerformanceMonitorService.CurrentInstantFps, 1.5, "闲置模式仍需准确刷新零分配即时 FPS");

            // 开启详细性能消费者后应立即恢复 4Hz 完整快照发布
            PerformanceMonitorService.AcquireDetailedConsumer();
            try
            {
                for (int i = 0; i < 20; i++)
                {
                    PerformanceMonitorService.TickFrameOnMainThread(0.016f);
                }
                Assert.IsFalse(ReferenceEquals(firstSnap, PerformanceMonitorService.LatestSnapshot), "详细性能面板开启后应恢复完整快照更新");
            }
            finally
            {
                PerformanceMonitorService.ReleaseDetailedConsumer();
            }
        }

        [Test]
        public void Round2_BenchmarkLongRun_CodeTimingClamp_ViewerCollapseEviction_AndExporterJsonSafety()
        {
            // 1. 超过 60,000 帧的长时无头压测：TotalFrames 准确、Jank% <= 100%、且 MinValidDeltaSeconds 边界值有效
            PerformanceMonitorService.ResetSession();
            PerformanceMonitorService.StartHeadlessBenchmark(targetDurationSeconds: 0f, label: "LongBench");
            for (int i = 0; i < 60120; i++)
            {
                PerformanceMonitorService.TickFrameOnMainThread(i % 2 == 0 ? 0.010f : 0.025f);
            }
            HeadlessBenchmarkReport longReport = PerformanceMonitorService.StopHeadlessBenchmark();
            Assert.IsNotNull(longReport);
            Assert.AreEqual(60120, longReport.TotalFrames);
            float jank16Pct = longReport.Jank16Count * 100f / longReport.TotalFrames;
            Assert.LessOrEqual(jank16Pct, 100f, "超过 60000 帧后 Jank% 绝不得大于 100%");
            Assert.AreEqual(50f, jank16Pct, 0.5f);
            Assert.Greater(longReport.AverageFps, 50f);
            Assert.AreEqual(40f, longReport.MinFps, 0.5f);

            // MinValidDeltaSeconds (0.0001f) 精确边界帧不应导致 MinFps / 1% Low 为 0
            PerformanceMonitorService.StartHeadlessBenchmark(targetDurationSeconds: 0f, label: "MinDeltaBench");
            PerformanceMonitorService.TickFrameOnMainThread(0.0001f);
            HeadlessBenchmarkReport minDeltaReport = PerformanceMonitorService.StopHeadlessBenchmark();
            Assert.AreEqual(1, minDeltaReport.TotalFrames);
            Assert.Greater(minDeltaReport.MinFps, 0f);
            Assert.Greater(minDeltaReport.OnePercentLowFps, 0f);

            // 2. CodeTimingTracker 超长名称 (>96 字符) 写入后 GetStats 必须查回同一条记录
            string longTimingName = new string('T', 120) + "_Suffix";
            CodeTimingTracker.RecordSample(longTimingName, 4.5);
            TimingStatSnapshot longStats = CodeTimingTracker.GetStats(longTimingName);
            Assert.IsNotNull(longStats);
            Assert.AreEqual(1, longStats.Count);
            Assert.AreEqual(4.5, longStats.MaxMs, 0.01);

            // 3. ViewerLogStore 开启折叠 + 环形淘汰时不泄露行且可稳定保持上限
            ViewerLogStore store = new ViewerLogStore(maxStoredEntries: 64);
            store.Filter.CollapseDuplicates = true;
            for (int i = 1; i <= 200; i++)
            {
                string msg = "dup_msg_" + (i % 10);
                store.EnqueueFromAnyThread(new LogEventRecord(i, DateTime.UtcNow, 1, LogLevel.Info, LogType.Log, "Net", "", LogColor.None, msg, msg, "", LogEventSource.Debuger));
            }
            for (int f = 0; f < 30 && (store.HasPendingWork || store.IsFilteringInProgress); f++) store.TickMainThreadFrame();
            Assert.LessOrEqual(store.DisplayRowCount, 10, "10 种重复消息在折叠模式下最多占 10 行");
            Assert.Greater(store.DisplayRowCount, 0);

            // 继续刷入 120 条不重复消息，验证淘汰不会卡死折叠索引或泄露行数
            for (int i = 201; i <= 320; i++)
            {
                string msg = "unique_msg_" + i;
                store.EnqueueFromAnyThread(new LogEventRecord(i, DateTime.UtcNow, 1, LogLevel.Warning, LogType.Warning, "Net", "", LogColor.None, msg, msg, "", LogEventSource.Debuger));
            }
            for (int f = 0; f < 30 && (store.HasPendingWork || store.IsFilteringInProgress); f++) store.TickMainThreadFrame();
            Assert.LessOrEqual(store.DisplayRowCount, 64, "淘汰后折叠视图行数不得超过上限");

            // 4. 异常快照小预算结构化裁剪：产出合法 UTF-8 JSON、无 \0 填充，且 ExceptionType 与 Scope 严格脱敏
            ExceptionSnapshotRecord bigSnap = new ExceptionSnapshotRecord
            {
                SnapshotId = "snap_r2_001",
                TimestampUtc = "2026-12-27T00:00:00.000Z",
                TriggerSequenceId = 999,
                ExceptionType = "SecretType_TOKEN_XYZ",
                Message = "crash token=TOKEN_XYZ",
                StackTrace = new string('S', 4000) + "TOKEN_XYZ",
                ContextEvents = new List<SnapshotEventItem>()
            };
            for (int i = 0; i < 40; i++)
            {
                bigSnap.ContextEvents.Add(new SnapshotEventItem
                {
                    SequenceId = i + 1,
                    TimeUtc = "2026-12-27T00:00:00.000Z",
                    Level = "Info",
                    UnityLogType = "Log",
                    Module = "Battle",
                    Message = $"ctx_{i}_" + new string('A', 200)
                });
            }

            Func<string, string> mask = s => s.Replace("TOKEN_XYZ", "***");
            DebugExportResult tightSnapRes = DebugLogExporter.ExportExceptionSnapshotAsync(
                bigSnap, mTempDir, mask, CancellationToken.None, maxExportBytes: 1200).GetAwaiter().GetResult();
            Assert.AreEqual(DebugExportStatus.Succeeded, tightSnapRes.Status);
            string tightJson = File.ReadAllText(tightSnapRes.OutputPath, Encoding.UTF8);
            Assert.IsFalse(tightJson.Contains("\0"), "结构化裁剪后绝不得包含空字节填充");
            Assert.IsTrue(tightJson.TrimEnd().EndsWith("}"), "结构化裁剪后必须是闭合的合法 JSON 对象");
            Assert.IsFalse(tightJson.Contains("TOKEN_XYZ"), "ExceptionType/Message/StackTrace 必须全部脱敏");

            // 导出普通日志时 scopeDescription 也必须脱敏
            string scopedText = DebugLogExporter.BuildSanitizedLogsText(
                new[] { new LogEventRecord(1, DateTime.UtcNow, 1, LogLevel.Info, LogType.Log, "Net", "", LogColor.None, "hi", "hi", "", LogEventSource.Debuger) },
                "Scope TOKEN_XYZ",
                mask,
                16 * 1024,
                out _,
                out _);
            Assert.IsFalse(scopedText.Contains("TOKEN_XYZ"), "Scope 描述字段也必须脱敏");

            // 5. WebGL 同步导出尊重已取消的 CancellationToken
            try
            {
                RuntimeHudUIKit.SupportsBackgroundThreadsOverrideForTests = false;
                using (CancellationTokenSource cts = new CancellationTokenSource())
                {
                    cts.Cancel();
                    DebugExportResult canceledLog = DebugLogExporter.ExportLogRecordsAsync(
                        Array.Empty<LogEventRecord>(), string.Empty, "WebGL", mask, cts.Token).GetAwaiter().GetResult();
                    Assert.AreEqual(DebugExportStatus.Cancelled, canceledLog.Status);
                    DebugExportResult canceledSnap = DebugLogExporter.ExportExceptionSnapshotAsync(
                        bigSnap, string.Empty, mask, cts.Token).GetAwaiter().GetResult();
                    Assert.AreEqual(DebugExportStatus.Cancelled, canceledSnap.Status);
                }
            }
            finally
            {
                RuntimeHudUIKit.SupportsBackgroundThreadsOverrideForTests = null;
            }

            // 6. 钉钉 Webhook 强制要求 HTTPS（拒绝明文 http://）
            bool dingOk = true;
            string dingMsg = null;
            System.Collections.IEnumerator dingCo = DingTalkWebhookSender.SendMarkdownCoroutine(
                "http://oapi.dingtalk.com/robot/send?access_token=insecure",
                string.Empty,
                "Test",
                "Body",
                null,
                (ok, msg) => { dingOk = ok; dingMsg = msg; });
            while (dingCo.MoveNext()) { }
            Assert.IsFalse(dingOk, "明文 http:// 钉钉 Webhook 必须被拒绝: " + dingMsg);

            // 7. AnalyzeLogFile 识别 [Fatal] 级别
            string fatalLog = Path.Combine(mTempDir, "fatal_check.log");
            File.WriteAllText(fatalLog, "2026-12-27 [Fatal] Core: fatal crash\n2026-12-27 [Error] Net: net err\n", Encoding.UTF8);
            DebugLogExporter.LogFileAnalysisReport fatalReport = DebugLogExporter.AnalyzeLogFile(fatalLog, null);
            Assert.AreEqual(1, fatalReport.ExceptionCount, "[Fatal] 应计入严重/异常统计");
            Assert.AreEqual(1, fatalReport.ErrorCount);
        }

        [Test]
        public void Round3_TopKLowFps_TimingTrimIdempotency_ViewerCollapseFilterEviction_AndCjkSnapshotBudget()
        {
            // 1. O(N) Top-K (600 样本 slowestCount=6) 1% Low FPS 精确度 + 无头压测期间零中途快照分配
            PerformanceMetricsCalculator calc = new PerformanceMetricsCalculator(600);
            for (int i = 0; i < 594; i++) calc.RecordFrame(0.010f); // 100 FPS
            for (int i = 0; i < 6; i++) calc.RecordFrame(0.050f); // 最慢 6 帧 = 50ms -> 1% Low = 20 FPS
            calc.ComputeFpsMetrics(out _, out _, out float avgFps600, out float low1Pct600, out bool lowReady600);
            Assert.IsTrue(lowReady600);
            Assert.AreEqual(20.0f, low1Pct600, 0.05f, "600 帧 O(N) Top-K 路径计算 1% Low FPS 必须精确等于最慢 6 帧均值");
            Assert.Greater(avgFps600, 90f);

            PerformanceMonitorService.ResetSession();
            Debuger.cfg = new LogConfig { enableExceptionSnapshots = true };
            PerformanceMonitorService.TickFrameOnMainThread(0.016f);
            PerformanceSnapshot beforeBench = PerformanceMonitorService.LatestSnapshot;
            PerformanceMonitorService.StartHeadlessBenchmark(targetDurationSeconds: 0f, label: "ZeroNoiseBench");
            for (int i = 0; i < 120; i++)
            {
                PerformanceMonitorService.TickFrameOnMainThread(0.016f);
            }
            Assert.AreSame(beforeBench, PerformanceMonitorService.LatestSnapshot, "无头压测且无 UI 打开时必须跳过中途 PublishSnapshotNow 分配，消除观察者 GC 干扰");
            PerformanceMonitorService.StopHeadlessBenchmark();

            // 2. CodeTimingTracker 名称在第 96 字符处恰为空格时的幂等归一化：GetStats(snapshot.Name) 必须稳定命中
            CodeTimingTracker.ResetSession();
            string spaceAt96 = new string('M', 95) + " TailSegment";
            CodeTimingTracker.RecordSample(spaceAt96, 2.0);
            CodeTimingTracker.RecordSample(spaceAt96, 6.0);
            List<TimingStatSnapshot> allTimings = CodeTimingTracker.GetAllStats();
            Assert.AreEqual(1, allTimings.Count);
            TimingStatSnapshot lookup = CodeTimingTracker.GetStats(allTimings[0].Name);
            Assert.IsNotNull(lookup, "截断后末尾去空白必须幂等，确保二次按快照名查询不丢失");
            Assert.AreEqual(2, lookup.Count);
            Assert.AreEqual(6.0, lookup.MaxMs, 0.01);

            // 3. ViewerLogStore 折叠 + 搜索过滤下环形淘汰未命中旧日志绝不误删已命中新折叠行 + O(1) CollapsedHiddenCount + 满容 AppendVersion 递增
            ViewerLogStore store = new ViewerLogStore(maxStoredEntries: 4);
            store.Filter.CollapseDuplicates = true;
            store.Filter.SearchKeyword = "MATCH_STACK";

            // 第 1 条：同 CollapseKey (Info, Net, "", "dup_body")，但 StackTrace 不含 MATCH_STACK -> 不在展示列表中
            store.EnqueueFromAnyThread(new LogEventRecord(1, DateTime.UtcNow, 1, LogLevel.Info, LogType.Log, "Net", "", LogColor.None, "dup_body", "dup_body", "at Other()", LogEventSource.Debuger));
            // 第 2、3 条：同 CollapseKey，且 StackTrace 含 MATCH_STACK -> 命中并折叠为 1 行 (RepeatCount=2, CollapsedHiddenCount=1)
            store.EnqueueFromAnyThread(new LogEventRecord(2, DateTime.UtcNow, 1, LogLevel.Info, LogType.Log, "Net", "", LogColor.None, "dup_body", "dup_body", "at MATCH_STACK()", LogEventSource.Debuger));
            store.EnqueueFromAnyThread(new LogEventRecord(3, DateTime.UtcNow, 1, LogLevel.Info, LogType.Log, "Net", "", LogColor.None, "dup_body", "dup_body", "at MATCH_STACK()", LogEventSource.Debuger));
            store.EnqueueFromAnyThread(new LogEventRecord(4, DateTime.UtcNow, 1, LogLevel.Info, LogType.Log, "Net", "", LogColor.None, "other_a", "other_a", "at Other()", LogEventSource.Debuger));
            for (int f = 0; f < 10 && (store.HasPendingWork || store.IsFilteringInProgress); f++) store.TickMainThreadFrame();

            Assert.AreEqual(1, store.DisplayRowCount);
            Assert.AreEqual(1, store.CollapsedHiddenCount, "2 条相同命中日志折叠为 1 行时隐藏重复数应为 1");
            int verBeforeEvict = store.AppendVersion;

            // 第 5 条推入触发容量 4 环形淘汰第 1 条（未命中过滤器的旧日志）：绝不能误删展示中的 dup_body 折叠行！
            store.EnqueueFromAnyThread(new LogEventRecord(5, DateTime.UtcNow, 1, LogLevel.Info, LogType.Log, "Net", "", LogColor.None, "other_b", "other_b", "at MATCH_STACK()", LogEventSource.Debuger));
            for (int f = 0; f < 10 && (store.HasPendingWork || store.IsFilteringInProgress); f++) store.TickMainThreadFrame();

            Assert.Greater(store.AppendVersion, verBeforeEvict, "满容状态下新日志追加仍必须递增 AppendVersion 驱动 Live 自动滚底");
            Assert.AreEqual(2, store.DisplayRowCount, "淘汰未命中过滤器的同签名旧日志绝不能误删当前可见折叠行");
            Assert.AreEqual(1, store.CollapsedHiddenCount);

            // 4. AnalyzeLogFile 自动剥离时间戳使不同秒输出的相同错误正确聚合 (TopIssues 计数 = 3)
            string coalescedLog = Path.Combine(mTempDir, "coalesce_err.log");
            File.WriteAllText(coalescedLog,
                "Error >>> 2026-12-28 10:01:01.105 ### 10:01:01-105 [Network] Socket connect timeout\n" +
                "Error >>> 2026-12-28 10:01:03.420 ### 10:01:03-420 [Network] Socket connect timeout\n" +
                "Error >>> 2026-12-28 10:01:09.888 ### 10:01:09-888 [Network] Socket connect timeout\n",
                Encoding.UTF8);
            DebugLogExporter.LogFileAnalysisReport coalescedReport = DebugLogExporter.AnalyzeLogFile(coalescedLog, null);
            Assert.AreEqual(3, coalescedReport.ErrorCount);
            Assert.AreEqual(1, coalescedReport.TopIssues.Count, "仅时间戳不同的相同报错必须聚合为同一条高频问题");
            Assert.AreEqual(3, coalescedReport.TopIssues[0].Value);

            // 5. 多字节中文异常快照在极紧字节预算 (1500 Bytes) 下落盘体积严格 <= 1500 Bytes 且 JSON 闭合有效
            ExceptionSnapshotRecord cjkSnap = new ExceptionSnapshotRecord
            {
                SnapshotId = "snap_cjk_budget",
                TimestampUtc = "2026-12-28T00:00:00.000Z",
                TriggerSequenceId = 42,
                ExceptionType = "InvalidOperationException",
                Message = new string('异', 900),
                StackTrace = new string('栈', 1200),
                ContextEvents = new List<SnapshotEventItem>
                {
                    new SnapshotEventItem { SequenceId = 1, TimeUtc = "2026-12-28T00:00:00.000Z", Level = "Error", UnityLogType = "Error", Module = "战斗", Message = new string('战', 300) }
                }
            };
            DebugExportResult cjkRes = DebugLogExporter.ExportExceptionSnapshotAsync(
                cjkSnap, mTempDir, null, CancellationToken.None, maxExportBytes: 1500).GetAwaiter().GetResult();
            Assert.AreEqual(DebugExportStatus.Succeeded, cjkRes.Status);
            long actualBytes = new FileInfo(cjkRes.OutputPath).Length;
            Assert.LessOrEqual(actualBytes, 1500, "多字节中文快照落盘字节数必须严格遵守 UTF-8 字节预算");
            string cjkJson = File.ReadAllText(cjkRes.OutputPath, Encoding.UTF8);
            Assert.IsTrue(cjkJson.TrimEnd().EndsWith("}"));

            // 6. Android 12+ exported="true" 声明与宿主自定义 Activity 清单不重复注入默认 Activity
            string freshXml = ZMDebugAndroidShareSetup.MergeAndroidManifestWithFileProvider(null, out _);
            Assert.IsTrue(freshXml.Contains("android:exported=\"true\""), "Android 12+ 主入口 Activity 必须显式声明 android:exported=\"true\"");

            string customActivityManifest =
                "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n" +
                "<manifest xmlns:android=\"http://schemas.android.com/apk/res/android\">\n" +
                "    <application>\n" +
                "        <activity android:name=\"com.hostgame.CustomGameActivity\" android:exported=\"true\" />\n" +
                "    </application>\n" +
                "</manifest>\n";
            string mergedCustom = ZMDebugAndroidShareSetup.MergeAndroidManifestWithFileProvider(customActivityManifest, out bool customAlready);
            Assert.IsFalse(customAlready);
            Assert.IsTrue(mergedCustom.Contains("ZMDebugKitFileProvider"));
            Assert.IsFalse(mergedCustom.Contains("UnityPlayerActivity"), "宿主已声明自定义 Activity 时绝不可强插默认 UnityPlayerActivity");
        }
    }
}
