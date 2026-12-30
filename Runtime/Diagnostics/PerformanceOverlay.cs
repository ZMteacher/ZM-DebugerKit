using System;
using System.Collections.Generic;
using UnityEngine;

namespace ZM.DebugerKit
{
    /// <summary>
    /// F05 独立性能监控浮层（默认关闭，开发者按需显式开启；统一采用 A+B 深邃石墨磨砂玻璃 HUD 风格）。
    /// 支持拖拽移动、精简/详细双模式、与 ZMDebugViewer 共享 PerformanceMonitorService 单一采样源，隐藏后立即释放详细采样消费者。
    /// </summary>
    internal sealed class PerformanceOverlay : MonoBehaviour
    {
        private static PerformanceOverlay sInstance;
        private bool mVisible;
        private bool mDetailedMode;
        private bool mHoldingDetailedConsumer;

        private float mScale = 1f;
        private Vector2 mOffset;
        private bool mOffsetInitialized;
        private Vector2 mSavedCompactOffset;
        private bool mHasSavedCompactOffset;
        private bool mDragging;
        private Vector2 mDragLastMouse;
        private readonly float[] mTrendBuffer = new float[PerformanceMetricsCalculator.TrendHistoryCapacity];

        // 4 Hz 快照级文本与慢调用缓存（稳态帧 0 字符串/集合 GC）
        private PerformanceSnapshot mCachedSnap;
        private bool mCachedDetailed;
        private bool mCachedUseAscii;
        private int mCachedTimingVersion = -1;
        private int mCachedThreshFontPx = -1;
        private float mCachedThresh16W;
        private float mCachedThresh33W;
        private string mMiniFpsVal = "--";
        private string mMiniMemVal = "--";
        private string mMiniFrameVal = "--";
        private string mDetailFpsVal = "--";
        private string mDetailFpsSub = string.Empty;
        private string mDetailFrameVal = "--";
        private string mDetailFrameSub = string.Empty;
        private string mDetailMemVal = "--";
        private string mDetailMemSub = string.Empty;
        private string mDetailDrawVal = "--";
        private string mDetailDrawSub = string.Empty;
        private Color mCachedFpsColor = DebugThemePalette.EmeraldText;
        private readonly string[] mSlowRankNames = new string[4];
        private readonly string[] mSlowRankValues = new string[4];
        private readonly float[] mSlowRankRatios = new float[4];
        private readonly bool[] mSlowRankWarn = new bool[4];
        private int mSlowRankCount;

        // 单贴图整卡合成缓存：将壳体 + 高光线 + 圆点 + 青色按钮框 + ×图标 + KPI 卡片底 + 波形底 + 柱体 + 进度条合并为 1 次 GUI.DrawTexture
        private Texture2D mCompositeTex;
        private Color32[] mStaticBasePixels;
        private Color32[] mCompositePixels;
        private int mCompositeTexW;
        private int mCompositeTexH;
        private float mCompositeTexScale;
        private bool mCompositeBuiltDetailed;
        private int mCompositeBuiltLogicalW = -1;
        private int mCompositeBuiltLogicalH = -1;
        private int mCompositeBuiltOpacityPct = -1;
        private int mCompositeDynamicVersion = -1;
        private float mCompositeChartMaxMs = 40f;
        private int mCompositeChartSubX;
        private int mCompositeChartSubY;
        private int mCompositeChartSubW;
        private int mCompositeChartSubH;
        private float mCompositeDynamicTopGy;
        private int mLastSlowRankHash;

        internal static bool IsOverlayVisible => sInstance != null && sInstance.mVisible;

        private float S(float logicalPx) => logicalPx * mScale;

        internal static void Show(bool detailed)
        {
            if (!Application.isPlaying)
            {
                return;
            }

            EnsureInstance();
            sInstance.SetVisible(true, detailed);
        }

        internal static void Hide()
        {
            if (sInstance != null)
            {
                sInstance.SetVisible(false, sInstance.mDetailedMode);
            }
        }

        internal static void ResetSession()
        {
            if (sInstance != null)
            {
                sInstance.ReleaseConsumerIfHeld();
                GameObject go = sInstance.gameObject;
                sInstance = null;
                if (go != null)
                {
                    if (Application.isPlaying) Destroy(go);
                    else DestroyImmediate(go);
                }
            }
        }

        private static void EnsureInstance()
        {
            if (sInstance != null)
            {
                return;
            }

            GameObject go = new GameObject("ZMDebugPerformanceOverlay");
            DontDestroyOnLoad(go);
            sInstance = go.AddComponent<PerformanceOverlay>();
        }

        private void Awake()
        {
            // 纯手动 Rect 绘制，关闭 GUILayout 省去每帧 Layout 阶段与 GC 分配
            useGUILayout = false;
        }

        private void SetVisible(bool visible, bool detailed)
        {
            if (visible && mOffsetInitialized && mDetailedMode != detailed)
            {
                mOffset = ResolveToggleOffset(detailed, mOffset, ref mSavedCompactOffset, ref mHasSavedCompactOffset);
            }
            mVisible = visible;
            mDetailedMode = detailed;
            mCachedSnap = null;
            mCachedTimingVersion = -1;
            mCompositeDynamicVersion = -1;
            if (!visible)
            {
                mDragging = false;
            }

            if (visible)
            {
                PerformanceMonitorService.EnsureInitializedOnMainThread();
            }

            SyncDetailedConsumer();
        }

        private void SyncDetailedConsumer()
        {
            bool needDetailed = mVisible && mDetailedMode;
            if (needDetailed && !mHoldingDetailedConsumer)
            {
                PerformanceMonitorService.AcquireDetailedConsumer();
                mHoldingDetailedConsumer = true;
            }
            else if (!needDetailed && mHoldingDetailedConsumer)
            {
                ReleaseConsumerIfHeld();
            }
        }

        private void ReleaseConsumerIfHeld()
        {
            if (mHoldingDetailedConsumer)
            {
                mHoldingDetailedConsumer = false;
                PerformanceMonitorService.ReleaseDetailedConsumer();
            }
        }

        private void OnDestroy()
        {
            ReleaseConsumerIfHeld();
            DisposeCompositeSurface();
            if (ReferenceEquals(sInstance, this))
            {
                sInstance = null;
            }
        }

        private void DisposeCompositeSurface()
        {
            if (mCompositeTex != null)
            {
                if (Application.isPlaying) Destroy(mCompositeTex);
                else DestroyImmediate(mCompositeTex);
                mCompositeTex = null;
            }
            mStaticBasePixels = null;
            mCompositePixels = null;
            mCompositeBuiltLogicalW = -1;
            mCompositeBuiltLogicalH = -1;
            mCompositeDynamicVersion = -1;
        }

        private void OnGUI()
        {
            if (!mVisible || RuntimeHudUIKit.IsCapturingBackdrop)
            {
                return;
            }

            GUI.depth = -900;
            mScale = DebugThemePalette.GetCurrentEffectiveUiScale();
            RuntimeHudUIKit.EnsureReady(mScale);
            PerformanceSnapshot snap = PerformanceMonitorService.LatestSnapshot;

            Rect safe = GetGuiSafeArea();
            float margin = S(8f);
            float logicalW = mDetailedMode
                ? Mathf.Min(368f, (safe.width - margin * 2f) / mScale)
                : Mathf.Min(284f, (safe.width - margin * 2f) / mScale);
            float logicalH = mDetailedMode ? 404f : 176f;
            float width = logicalW * mScale;
            float height = logicalH * mScale;

            if (!mOffsetInitialized
                || float.IsNaN(mOffset.x) || float.IsInfinity(mOffset.x)
                || float.IsNaN(mOffset.y) || float.IsInfinity(mOffset.y))
            {
                mOffset = new Vector2(safe.x + margin, safe.y + margin);
                mOffsetInitialized = true;
                mDragging = false;
            }

            mOffset.x = Mathf.Clamp(mOffset.x, safe.x + margin, Mathf.Max(safe.x + margin, safe.xMax - width - margin));
            mOffset.y = Mathf.Clamp(mOffset.y, safe.y + margin, Mathf.Max(safe.y + margin, safe.yMax - height - margin));

            Rect panelRect = new Rect(mOffset.x, mOffset.y, width, height);
            bool isRepaint = RuntimeHudUIKit.IsRepaintEvent;

            if (isRepaint)
            {
                if (snap != null)
                {
                    RefreshCachedDisplayIfNeeded(snap);
                }

                // 1. 仅在 Repaint 事件执行整卡合成与绘制（1 次 GUI.DrawTexture 绘制全部视觉几何）
                EnsureAndDrawCompositeSurface(panelRect, logicalW, logicalH, DebugThemePalette.HudOpacity);
            }

            // 2. 标题栏交互与文本（仅文本 Label + 零开销隐形按钮命中）
            const float padDp = 11f;
            const float headerHDp = 26f;
            const float toggleWDp = 46f;
            const float toggleHDp = 22f;
            const float closeWDp = 20f;
            const float gapDp = 5f;
            const float headerTopDp = 7f;
            float toggleX = logicalW - padDp - closeWDp - gapDp - toggleWDp;
            float closeX = logicalW - padDp - closeWDp;

            Rect headerDragRect = new Rect(panelRect.x, panelRect.y, S(toggleX - 4f), S(headerTopDp + headerHDp));
            HandleHeaderDrag(headerDragRect);

            Rect toggleRect = new Rect(panelRect.x + S(toggleX), panelRect.y + S(headerTopDp + 1f), S(toggleWDp), S(toggleHDp));
            if (isRepaint)
            {
                RuntimeHudUIKit.DrawColoredLabel(
                    new Rect(panelRect.x + S(padDp + 13f), panelRect.y + S(headerTopDp), S(toggleX - padDp - 17f), S(headerHDp - 2f)),
                    RuntimeHudUIKit.L("性能监控 HUD", "Perf HUD"),
                    RuntimeHudUIKit.BoldStyle,
                    DebugThemePalette.AccentBright);

                bool toggleHover = toggleRect.Contains(Event.current.mousePosition);
                RuntimeHudUIKit.DrawColoredLabel(
                    toggleRect,
                    mDetailedMode ? RuntimeHudUIKit.L("精简", "Mini") : RuntimeHudUIKit.L("详细", "Full"),
                    RuntimeHudUIKit.CenterMicroStyle,
                    toggleHover ? Color.white : DebugThemePalette.AccentBright);
            }
            if (GUI.Button(toggleRect, GUIContent.none, GUIStyle.none))
            {
                ToggleDetailedModePreservingCompactOffset();
                return;
            }

            Rect closeRect = new Rect(panelRect.x + S(closeX), panelRect.y + S(headerTopDp + 1f), S(closeWDp), S(toggleHDp));
            if (GUI.Button(closeRect, GUIContent.none, GUIStyle.none))
            {
                Hide();
                return;
            }

            if (!isRepaint)
            {
                return;
            }

            float innerWDp = logicalW - padDp * 2f;
            float bodyYDp = headerTopDp + headerHDp + 9f;

            if (snap == null)
            {
                RuntimeHudUIKit.DrawColoredLabel(new Rect(panelRect.x + S(padDp), panelRect.y + S(bodyYDp), S(innerWDp), S(24f)), RuntimeHudUIKit.L("采样中...", "Warming..."), RuntimeHudUIKit.MutedStyle, DebugThemePalette.TextMuted);
                return;
            }

            if (!mDetailedMode)
            {
                // 精简模式：仅 6 个清晰留白数值/标签 Label（加顶栏 2 个 + 整卡贴图 1 个 = 全浮层仅 9 DrawCalls！）
                const float tileGapDp = 6f;
                float tileWDp = (innerWDp - tileGapDp * 2f) / 3f;
                const float tileHDp = 54f;

                DrawMiniTileTextOnly(panelRect, padDp, bodyYDp, tileWDp, tileHDp, "FPS", mMiniFpsVal, mCachedFpsColor);
                DrawMiniTileTextOnly(panelRect, padDp + tileWDp + tileGapDp, bodyYDp, tileWDp, tileHDp, RuntimeHudUIKit.L("托管内存", "Mem"), mMiniMemVal, DebugThemePalette.AccentBright);
                DrawMiniTileTextOnly(panelRect, padDp + (tileWDp + tileGapDp) * 2f, bodyYDp, tileWDp, tileHDp, RuntimeHudUIKit.L("帧耗时", "Frame"), mMiniFrameVal, DebugThemePalette.AmberText);
                return;
            }

            // 详细模式：2x2 KPI 文本 + 双阈值文字 + F04 慢调用文字（进度条与波形均已烘焙进整卡 1 DrawCall 贴图）
            const float gridGapDp = 6f;
            float kpiWDp = (innerWDp - gridGapDp) * 0.5f;
            const float kpiHDp = 60f;

            DrawDetailTileTextOnly(panelRect, padDp, bodyYDp, kpiWDp, kpiHDp, "FPS / 1% Low", mDetailFpsVal, mDetailFpsSub, mCachedFpsColor);
            DrawDetailTileTextOnly(panelRect, padDp + kpiWDp + gridGapDp, bodyYDp, kpiWDp, kpiHDp, RuntimeHudUIKit.L("帧耗时", "Frame"), mDetailFrameVal, mDetailFrameSub, DebugThemePalette.TextPrimary);

            float row2YDp = bodyYDp + kpiHDp + gridGapDp;
            DrawDetailTileTextOnly(panelRect, padDp, row2YDp, kpiWDp, kpiHDp, RuntimeHudUIKit.L("托管 / Unity", "Mem / Unity"), mDetailMemVal, mDetailMemSub, DebugThemePalette.AccentBright);
            DrawDetailTileTextOnly(panelRect, padDp + kpiWDp + gridGapDp, row2YDp, kpiWDp, kpiHDp, "Draw / Batch", mDetailDrawVal, mDetailDrawSub, DebugThemePalette.AmberText);

            float chartYDp = row2YDp + kpiHDp + 9f;
            const float chartHDp = 82f;
            Rect plotRect = new Rect(panelRect.x + S(padDp + 6f), panelRect.y + S(chartYDp + 5f), S(innerWDp - 12f), S(chartHDp - 10f));
            DrawOverlayThresholdLabel(plotRect, RuntimeHudUIKit.MapFrameMsToNormalizedHeight(16.7f, mCompositeChartMaxMs), "16.7ms · 60fps", DebugThemePalette.AccentBright);
            DrawOverlayThresholdLabel(plotRect, RuntimeHudUIKit.MapFrameMsToNormalizedHeight(33.3f, mCompositeChartMaxMs), "33.3ms · 30fps", DebugThemePalette.AmberText);

            float slowYDp = chartYDp + chartHDp + 9f;
            RuntimeHudUIKit.DrawColoredLabel(new Rect(panelRect.x + S(padDp), panelRect.y + S(slowYDp), S(innerWDp), S(20f)), RuntimeHudUIKit.L("慢调用排行 (F04 P95)", "Slow Calls (F04 P95)"), RuntimeHudUIKit.BoldStyle, DebugThemePalette.TextPrimary);
            slowYDp += 22f;

            if (mSlowRankCount == 0)
            {
                RuntimeHudUIKit.DrawColoredLabel(new Rect(panelRect.x + S(padDp), panelRect.y + S(slowYDp), S(innerWDp), S(20f)), RuntimeHudUIKit.L("暂无 Measure 统计样本", "No Measure samples"), RuntimeHudUIKit.MutedStyle, DebugThemePalette.TextMuted);
            }
            else
            {
                const float rankHDp = 26f;
                const float vwDp = 48f;
                for (int i = 0; i < mSlowRankCount; i++)
                {
                    bool isWarn = mSlowRankWarn[i];
                    RuntimeHudUIKit.DrawColoredLabel(new Rect(panelRect.x + S(padDp), panelRect.y + S(slowYDp), S(innerWDp - vwDp - 4f), S(16f)), mSlowRankNames[i], RuntimeHudUIKit.MicroStyle, DebugThemePalette.TextPrimary);
                    RuntimeHudUIKit.DrawColoredLabel(new Rect(panelRect.x + S(padDp + innerWDp - vwDp), panelRect.y + S(slowYDp), S(vwDp), S(16f)), mSlowRankValues[i], RuntimeHudUIKit.MicroBoldStyle, isWarn ? DebugThemePalette.AmberText : DebugThemePalette.AccentBright);
                    slowYDp += rankHDp;
                }
            }
        }

        private void EnsureAndDrawCompositeSurface(Rect panelRect, float logicalW, float logicalH, float opacity)
        {
            int lwInt = Mathf.Max(64, Mathf.RoundToInt(logicalW));
            int lhInt = Mathf.Max(64, Mathf.RoundToInt(logicalH));
            int opacityPct = Mathf.RoundToInt(Mathf.Clamp(opacity, 0.58f, 0.98f) * 100f);
            float desiredTexScale = mDetailedMode
                ? Mathf.Clamp(Mathf.Round(mScale * 2f) * 0.5f, 1.0f, 1.5f)
                : Mathf.Clamp(Mathf.Round(mScale * 2f) * 0.5f, 1.25f, 1.5f);

            bool needStaticRebuild = mCompositeTex == null
                || mCompositeBuiltDetailed != mDetailedMode
                || mCompositeBuiltLogicalW != lwInt
                || mCompositeBuiltLogicalH != lhInt
                || mCompositeBuiltOpacityPct != opacityPct
                || Mathf.Abs(mCompositeTexScale - desiredTexScale) > 0.01f;

            if (needStaticRebuild)
            {
                RebuildStaticCompositeChrome(logicalW, logicalH, opacity, desiredTexScale, lwInt, lhInt, opacityPct);
            }

            int trendVer = PerformanceMonitorService.TrendVersion;
            int dynamicKey = (trendVer * 397) ^ mLastSlowRankHash;
            if (needStaticRebuild || mCompositeDynamicVersion != dynamicKey)
            {
                UpdateCompositeDynamicRegion(logicalW, dynamicKey);
            }

            GUI.DrawTexture(panelRect, mCompositeTex, ScaleMode.StretchToFill, true);
        }

        private void RebuildStaticCompositeChrome(float logicalW, float logicalH, float opacity, float texScale, int lwInt, int lhInt, int opacityPct)
        {
            int tw = Mathf.Max(64, Mathf.RoundToInt(logicalW * texScale));
            int th = Mathf.Max(64, Mathf.RoundToInt(logicalH * texScale));

            if (mCompositeTex == null || mCompositeTexW != tw || mCompositeTexH != th)
            {
                if (mCompositeTex != null)
                {
                    if (Application.isPlaying) Destroy(mCompositeTex);
                    else DestroyImmediate(mCompositeTex);
                }

                mCompositeTex = new Texture2D(tw, th, TextureFormat.RGBA32, false)
                {
                    hideFlags = HideFlags.HideAndDontSave,
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear
                };
                mCompositeTexW = tw;
                mCompositeTexH = th;
                mStaticBasePixels = new Color32[tw * th];
                mCompositePixels = new Color32[tw * th];
            }

            mCompositeTexScale = texScale;
            mCompositeBuiltDetailed = mDetailedMode;
            mCompositeBuiltLogicalW = lwInt;
            mCompositeBuiltLogicalH = lhInt;
            mCompositeBuiltOpacityPct = opacityPct;
            mCompositeDynamicVersion = -1;

            Array.Clear(mStaticBasePixels, 0, mStaticBasePixels.Length);

            float alpha = Mathf.Clamp(opacity, 0.58f, 0.98f);
            Color topGlass = new Color(DebugThemePalette.GlassTopTint.r, DebugThemePalette.GlassTopTint.g, DebugThemePalette.GlassTopTint.b, alpha);
            Color botGlass = new Color(DebugThemePalette.GlassBottomTint.r, DebugThemePalette.GlassBottomTint.g, DebugThemePalette.GlassBottomTint.b, alpha);

            // 1. 主磨砂玻璃圆角壳 + 顶部青色镜面反光线
            RuntimeHudUIKit.BlitRoundedRectGui(mStaticBasePixels, tw, th, texScale, 0f, 0f, logicalW, logicalH, 13f, topGlass, botGlass, new Color(1f, 1f, 1f, 0.19f), 1.15f, frostedGrain: true, topLitRim: true);
            RuntimeHudUIKit.BlitTopCatchLightGui(mStaticBasePixels, tw, th, texScale, 14f, 1f, Mathf.Max(8f, logicalW - 28f), 1.6f, DebugThemePalette.AccentBright, 0.48f);

            // 2. 标题栏：青色状态点 + 效果图同款青色发光边框按钮 + 抗锯齿 × 图标
            const float padDp = 11f;
            const float headerHDp = 26f;
            const float toggleWDp = 46f;
            const float toggleHDp = 22f;
            const float closeWDp = 20f;
            const float gapDp = 5f;
            const float headerTopDp = 7f;
            float toggleX = logicalW - padDp - closeWDp - gapDp - toggleWDp;
            float closeX = logicalW - padDp - closeWDp;

            RuntimeHudUIKit.BlitCircleDotGui(mStaticBasePixels, tw, th, texScale, padDp + 3.5f, headerTopDp + (headerHDp - 2f) * 0.5f, 3.5f, DebugThemePalette.AccentHover);

            // 1:1 复刻效果图「展开/详细」青色玻璃框按钮（6dp 小圆角 + 半透青底 + 1px 青色高光描边）
            Color cyanBtnFill = new Color(0.024f, 0.714f, 0.831f, 0.18f);
            Color cyanBtnBorder = new Color(0.133f, 0.827f, 0.933f, 0.58f);
            RuntimeHudUIKit.BlitRoundedRectGui(mStaticBasePixels, tw, th, texScale, toggleX, headerTopDp + 1f, toggleWDp, toggleHDp, 6f, cyanBtnFill, cyanBtnFill, cyanBtnBorder, 1.05f);
            RuntimeHudUIKit.BlitCloseIconGui(mStaticBasePixels, tw, th, texScale, closeX + closeWDp * 0.5f, headerTopDp + 1f + toggleHDp * 0.5f, 4.4f, 1.35f, DebugThemePalette.TextMuted);

            float innerWDp = logicalW - padDp * 2f;
            float bodyYDp = headerTopDp + headerHDp + 9f;

            // 语义卡片配色
            Color emFill = new Color(14f / 255f, 52f / 255f, 43f / 255f, 188f / 255f);
            Color emBorder = new Color(0.204f, 0.827f, 0.600f, 0.38f);
            Color cyFill = new Color(11f / 255f, 53f / 255f, 71f / 255f, 190f / 255f);
            Color cyBorder = new Color(0.133f, 0.827f, 0.933f, 0.34f);
            Color amFill = new Color(59f / 255f, 41f / 255f, 15f / 255f, 188f / 255f);
            Color amBorder = new Color(0.961f, 0.620f, 0.043f, 0.44f);
            Color nuFill = new Color(22f / 255f, 32f / 255f, 49f / 255f, 184f / 255f);
            Color nuBorder = new Color(1f, 1f, 1f, 0.095f);
            Color wellFill = new Color(4f / 255f, 7f / 255f, 14f / 255f, 218f / 255f);
            Color wellBorder = new Color(1f, 1f, 1f, 0.085f);

            float chartYDp;
            float chartHDp;

            if (!mDetailedMode)
            {
                const float tileGapDp = 6f;
                float tileWDp = (innerWDp - tileGapDp * 2f) / 3f;
                const float tileHDp = 54f;

                RuntimeHudUIKit.BlitRoundedRectGui(mStaticBasePixels, tw, th, texScale, padDp, bodyYDp, tileWDp, tileHDp, 10f, emFill, emFill, emBorder, 1.05f);
                RuntimeHudUIKit.BlitRoundedRectGui(mStaticBasePixels, tw, th, texScale, padDp + tileWDp + tileGapDp, bodyYDp, tileWDp, tileHDp, 10f, cyFill, cyFill, cyBorder, 1.05f);
                RuntimeHudUIKit.BlitRoundedRectGui(mStaticBasePixels, tw, th, texScale, padDp + (tileWDp + tileGapDp) * 2f, bodyYDp, tileWDp, tileHDp, 10f, amFill, amFill, amBorder, 1.05f);

                chartYDp = bodyYDp + tileHDp + 9f;
                chartHDp = 64f;
            }
            else
            {
                const float gridGapDp = 6f;
                float kpiWDp = (innerWDp - gridGapDp) * 0.5f;
                const float kpiHDp = 60f;

                RuntimeHudUIKit.BlitRoundedRectGui(mStaticBasePixels, tw, th, texScale, padDp, bodyYDp, kpiWDp, kpiHDp, 10f, emFill, emFill, emBorder, 1.05f);
                RuntimeHudUIKit.BlitRoundedRectGui(mStaticBasePixels, tw, th, texScale, padDp + kpiWDp + gridGapDp, bodyYDp, kpiWDp, kpiHDp, 10f, nuFill, nuFill, nuBorder, 1.05f);

                float row2YDp = bodyYDp + kpiHDp + gridGapDp;
                RuntimeHudUIKit.BlitRoundedRectGui(mStaticBasePixels, tw, th, texScale, padDp, row2YDp, kpiWDp, kpiHDp, 10f, cyFill, cyFill, cyBorder, 1.05f);
                RuntimeHudUIKit.BlitRoundedRectGui(mStaticBasePixels, tw, th, texScale, padDp + kpiWDp + gridGapDp, row2YDp, kpiWDp, kpiHDp, 10f, amFill, amFill, amBorder, 1.05f);

                chartYDp = row2YDp + kpiHDp + 9f;
                chartHDp = 82f;
            }

            // 3. 波形深色凹槽容器（留出内边距给动态柱体区域）
            RuntimeHudUIKit.BlitRoundedRectGui(mStaticBasePixels, tw, th, texScale, padDp, chartYDp, innerWDp, chartHDp, 9f, wellFill, wellFill, wellBorder, 1.05f);

            float plotGx = padDp + 6f;
            float plotGy = chartYDp + 5f;
            float plotGw = Mathf.Max(10f, innerWDp - 12f);
            float plotGh = Mathf.Max(10f, chartHDp - 10f);

            mCompositeChartSubX = Mathf.Clamp(Mathf.RoundToInt(plotGx * texScale), 0, tw - 1);
            mCompositeChartSubW = Mathf.Clamp(Mathf.RoundToInt(plotGw * texScale), 1, tw - mCompositeChartSubX);
            int topPy = Mathf.Clamp(Mathf.RoundToInt(th - plotGy * texScale), 1, th);
            int botPy = Mathf.Clamp(Mathf.RoundToInt(th - (plotGy + plotGh) * texScale), 0, topPy - 1);
            mCompositeChartSubY = botPy;
            mCompositeChartSubH = Mathf.Max(1, topPy - botPy);
            mCompositeDynamicTopGy = chartYDp;

            Array.Copy(mStaticBasePixels, mCompositePixels, mStaticBasePixels.Length);
        }

        private void UpdateCompositeDynamicRegion(float logicalW, int dynamicKey)
        {
            if (mCompositeTex == null || mStaticBasePixels == null || mCompositePixels == null)
            {
                return;
            }

            // 仅恢复动态区域（波形图与详细模式慢调用进度条），避免整帧重算静态玻璃壳
            int maxDynamicPy = Mathf.Clamp(Mathf.CeilToInt(mCompositeTexH - mCompositeDynamicTopGy * mCompositeTexScale) + 2, 0, mCompositeTexH);
            int copyCount = maxDynamicPy * mCompositeTexW;
            if (copyCount > 0 && copyCount <= mStaticBasePixels.Length)
            {
                Array.Copy(mStaticBasePixels, 0, mCompositePixels, 0, copyCount);
            }

            int count = PerformanceMonitorService.CopyTrendHistory(mTrendBuffer);
            int visibleBars = mDetailedMode ? RuntimeHudUIKit.DetailedChartVisibleBars : RuntimeHudUIKit.CompactChartVisibleBars;
            RuntimeHudUIKit.RasterizeFrameTimeChartRegion(
                mTrendBuffer,
                count,
                mCompositeTexW,
                mCompositeTexH,
                mCompositeChartSubX,
                mCompositeChartSubY,
                mCompositeChartSubW,
                mCompositeChartSubH,
                mCompositePixels,
                out mCompositeChartMaxMs,
                visibleBars);

            if (mDetailedMode && mSlowRankCount > 0)
            {
                const float padDp = 11f;
                float innerWDp = logicalW - padDp * 2f;
                float slowYDp = mCompositeDynamicTopGy + 82f + 9f + 22f;
                Color trackCol = new Color(1f, 1f, 1f, 0.085f);

                for (int i = 0; i < mSlowRankCount; i++)
                {
                    float barGy = slowYDp + 17f;
                    RuntimeHudUIKit.BlitRoundedRectGui(mCompositePixels, mCompositeTexW, mCompositeTexH, mCompositeTexScale, padDp, barGy, innerWDp, 4.5f, 2.25f, trackCol, trackCol, Color.clear, 0f);
                    float ratio = Mathf.Clamp01(mSlowRankRatios[i]);
                    if (ratio > 0.005f)
                    {
                        float fw = Mathf.Max(4.5f, innerWDp * ratio);
                        Color fillCol = mSlowRankWarn[i] ? DebugThemePalette.AmberAccent : DebugThemePalette.AccentHover;
                        RuntimeHudUIKit.BlitRoundedRectGui(mCompositePixels, mCompositeTexW, mCompositeTexH, mCompositeTexScale, padDp, barGy, Mathf.Min(innerWDp, fw), 4.5f, 2.25f, fillCol, fillCol, Color.clear, 0f);
                    }
                    slowYDp += 26f;
                }
            }

            mCompositeTex.SetPixels32(mCompositePixels);
            mCompositeTex.Apply(false, false);
            mCompositeDynamicVersion = dynamicKey;
        }

        private void RefreshCachedDisplayIfNeeded(PerformanceSnapshot snap)
        {
            bool curAscii = RuntimeHudUIKit.UseAsciiLabels;
            if (ReferenceEquals(mCachedSnap, snap) && mCachedDetailed == mDetailedMode && mCachedUseAscii == curAscii)
            {
                return;
            }

            mCachedSnap = snap;
            mCachedDetailed = mDetailedMode;
            mCachedUseAscii = curAscii;
            mCachedFpsColor = RuntimeHudUIKit.GetFpsColor(snap.InstantFps);

            if (!mDetailedMode)
            {
                mMiniFpsVal = $"{snap.InstantFps:F0}";
                mMiniMemVal = (snap.ManagedMemoryBytes / (1024.0 * 1024.0)).ToString("F0") + "M";
                mMiniFrameVal = $"{snap.FrameTimeMs:F1}ms";
                mSlowRankCount = 0;
                mLastSlowRankHash = 0;
                mCachedTimingVersion = -1;
                return;
            }

            string low1Text = snap.IsOnePercentLowReady ? $"Low {snap.OnePercentLowFps:F0}" : RuntimeHudUIKit.L("Low 采样中", "Low warming");
            mDetailFpsVal = $"{snap.InstantFps:F1}";
            mDetailFpsSub = $"{low1Text} · {RuntimeHudUIKit.L("均", "Avg")} {snap.AverageFps:F0}";
            mDetailFrameVal = $"{snap.FrameTimeMs:F1} ms";
            mDetailFrameSub = $"{RuntimeHudUIKit.L("GC 分配", "GC Alloc")} {snap.GcAllocInFrame.FormatBytes()}";
            mDetailMemVal = (snap.ManagedMemoryBytes / (1024.0 * 1024.0)).ToString("F1") + "M";
            mDetailMemSub = $"Unity {snap.UnityAllocatedMemory.FormatBytes()}";
            mDetailDrawVal = snap.DrawCalls.FormatCount();
            mDetailDrawSub = $"Batch {snap.Batches.FormatCount()} · GC ×{snap.GcCollectionCount}";

            int timingVer = CodeTimingTracker.MutationVersion;
            if (timingVer == mCachedTimingVersion)
            {
                return;
            }
            mCachedTimingVersion = timingVer;

            List<TimingStatSnapshot> timings = CodeTimingTracker.GetAllStats();
            mSlowRankCount = Math.Min(4, timings.Count);
            int hash = mSlowRankCount * 31;
            if (mSlowRankCount > 0)
            {
                float maxP95 = 20f;
                for (int i = 0; i < mSlowRankCount; i++)
                {
                    if ((float)timings[i].P95Ms > maxP95) maxP95 = (float)timings[i].P95Ms;
                }

                for (int i = 0; i < mSlowRankCount; i++)
                {
                    TimingStatSnapshot t = timings[i];
                    mSlowRankNames[i] = $"{i + 1}. {t.Name}";
                    mSlowRankValues[i] = $"{t.P95Ms:F1}ms";
                    mSlowRankRatios[i] = (float)(t.P95Ms / maxP95);
                    mSlowRankWarn[i] = t.P95Ms > 16.7;
                    hash = hash * 31 + Mathf.RoundToInt(mSlowRankRatios[i] * 100f) + (mSlowRankWarn[i] ? 1000 : 0);
                }
            }
            mLastSlowRankHash = hash;
        }

        private void DrawMiniTileTextOnly(Rect panelRect, float gx, float gy, float gw, float gh, string label, string value, Color valueColor)
        {
            float padX = 8f;
            float innerW = Mathf.Max(8f, gw - padX * 2f);
            RuntimeHudUIKit.DrawColoredLabel(new Rect(panelRect.x + S(gx + padX), panelRect.y + S(gy + 6f), S(innerW), S(15f)), label, RuntimeHudUIKit.MicroStyle, DebugThemePalette.TextMuted);
            RuntimeHudUIKit.DrawColoredLabel(new Rect(panelRect.x + S(gx + padX), panelRect.y + S(gy + 27f), S(innerW), S(21f)), value, RuntimeHudUIKit.TitleStyle, valueColor);
        }

        private void DrawDetailTileTextOnly(Rect panelRect, float gx, float gy, float gw, float gh, string label, string value, string sub, Color valueColor)
        {
            float padX = 8f;
            float innerW = Mathf.Max(8f, gw - padX * 2f);
            RuntimeHudUIKit.DrawColoredLabel(new Rect(panelRect.x + S(gx + padX), panelRect.y + S(gy + 5f), S(innerW), S(14f)), label, RuntimeHudUIKit.MicroStyle, DebugThemePalette.TextMuted);
            RuntimeHudUIKit.DrawColoredLabel(new Rect(panelRect.x + S(gx + padX), panelRect.y + S(gy + 22f), S(innerW), S(19f)), value, RuntimeHudUIKit.TitleStyle, valueColor);
            RuntimeHudUIKit.DrawColoredLabel(new Rect(panelRect.x + S(gx + padX), panelRect.y + S(gy + 43f), S(innerW), S(13f)), sub, RuntimeHudUIKit.MicroStyle, DebugThemePalette.TextSecondary);
        }

        private void DrawOverlayThresholdLabel(Rect plot, float normalizedFromBottom, string label, Color labelColor)
        {
            if (string.IsNullOrEmpty(label) || normalizedFromBottom <= 0.05f || normalizedFromBottom >= 0.96f)
            {
                return;
            }

            int microPx = RuntimeHudUIKit.MicroStyle.fontSize;
            if (microPx != mCachedThreshFontPx)
            {
                mCachedThreshFontPx = microPx;
                mCachedThresh16W = RuntimeHudUIKit.CalcTextWidth(RuntimeHudUIKit.MicroStyle, "16.7ms · 60fps");
                mCachedThresh33W = RuntimeHudUIKit.CalcTextWidth(RuntimeHudUIKit.MicroStyle, "33.3ms · 30fps");
            }

            float textW = string.Equals(label, "16.7ms · 60fps", StringComparison.Ordinal)
                ? mCachedThresh16W
                : (string.Equals(label, "33.3ms · 30fps", StringComparison.Ordinal)
                    ? mCachedThresh33W
                    : RuntimeHudUIKit.CalcTextWidth(RuntimeHudUIKit.MicroStyle, label));
            float y = plot.yMax - normalizedFromBottom * plot.height;
            float lw = textW + S(4f);
            float lh = S(14f);
            Rect tagRect = new Rect(plot.xMax - lw - 2f, Mathf.Max(plot.y, y - lh - 1f), lw, lh);
            RuntimeHudUIKit.DrawColoredLabel(tagRect, label, RuntimeHudUIKit.MicroStyle, labelColor);
        }

        internal void ToggleDetailedModePreservingCompactOffset()
        {
            if (!mDetailedMode)
            {
                // 精简 -> 详细：记住精简态当前准确坐标，避免详细态因底边防溢出被向上顶后回不去原位
                mSavedCompactOffset = mOffset;
                mHasSavedCompactOffset = true;
                mDetailedMode = true;
            }
            else
            {
                // 详细 -> 精简：恢复展开前记住的精简态坐标
                mDetailedMode = false;
                if (mHasSavedCompactOffset)
                {
                    mOffset = mSavedCompactOffset;
                }
            }

            mCachedSnap = null;
            mCompositeDynamicVersion = -1;
            SyncDetailedConsumer();
        }

        internal static Vector2 ResolveToggleOffset(bool expandingToDetailed, Vector2 currentOffset, ref Vector2 savedCompactOffset, ref bool hasSavedCompactOffset)
        {
            if (expandingToDetailed)
            {
                savedCompactOffset = currentOffset;
                hasSavedCompactOffset = true;
                return currentOffset;
            }

            return hasSavedCompactOffset ? savedCompactOffset : currentOffset;
        }

        private void HandleHeaderDrag(Rect headerRect)
        {
            Event ev = Event.current;
            if (ev == null) return;
            if (ev.type == EventType.MouseDown && ev.button == 0 && headerRect.Contains(ev.mousePosition))
            {
                mDragging = true;
                mDragLastMouse = ev.mousePosition - mOffset;
                ev.Use();
            }
            else if (ev.type == EventType.MouseDrag && mDragging)
            {
                mOffset = ev.mousePosition - mDragLastMouse;
                if (mDetailedMode)
                {
                    // 详细态主动拖拽过位置后，不再在收起时弹回旧精简态坐标
                    mHasSavedCompactOffset = false;
                }
                ev.Use();
            }
            else if ((ev.type == EventType.MouseUp || ev.type == EventType.Ignore) && mDragging)
            {
                mDragging = false;
                if (ev.type == EventType.MouseUp) ev.Use();
            }
        }

        private static Rect GetGuiSafeArea()
        {
            Rect sa = Screen.safeArea;
            if (sa.width <= 0f || sa.height <= 0f)
            {
                return new Rect(0f, 0f, Screen.width, Screen.height);
            }
            float guiY = Screen.height - (sa.y + sa.height);
            return new Rect(sa.x, guiY, sa.width, sa.height);
        }

        internal static void DrawFrameTimeSparkline(Rect rect, float[] buffer)
        {
            RuntimeHudUIKit.DrawFrameTimeChart(rect, buffer, DebugThemePalette.GetCurrentEffectiveUiScale(), showThresholdLabels: true);
        }
    }
}
