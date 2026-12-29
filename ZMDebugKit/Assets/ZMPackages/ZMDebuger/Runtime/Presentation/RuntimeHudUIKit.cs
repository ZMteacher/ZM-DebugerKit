using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;

namespace ZM.DebugerKit
{
    /// <summary>
    /// 移动端防误触“摇一摇”加速度高通滤波检测器（纯逻辑可离线单测）。
    /// 需在 0.45 秒内出现 2 次 ≥1.5g 的瞬时加速脉冲，且带 1.0 秒冷却，防止日常持机抖动误触发。
    /// </summary>
    internal struct ShakeGestureDetector
    {
        private const float LowPassFactor = 0.12f;
        private const float ThresholdSqr = 2.25f; // (1.5g)^2
        private const float WindowSeconds = 0.45f;
        private const float CooldownSeconds = 1.0f;

        private Vector3 mLowPass;
        private bool mInitialized;
        private float mFirstPeakTime;
        private float mCooldownUntil;

        internal void Reset()
        {
            mInitialized = false;
            mFirstPeakTime = -10f;
            mCooldownUntil = 0f;
        }

        internal bool Update(Vector3 acceleration, float unscaledTime)
        {
            if (acceleration.sqrMagnitude < 0.0001f)
            {
                return false;
            }

            if (!mInitialized)
            {
                mLowPass = acceleration;
                mInitialized = true;
                mFirstPeakTime = -10f;
                return false;
            }

            mLowPass = Vector3.Lerp(mLowPass, acceleration, LowPassFactor);
            Vector3 delta = acceleration - mLowPass;

            if (unscaledTime < mCooldownUntil)
            {
                return false;
            }

            if (delta.sqrMagnitude >= ThresholdSqr)
            {
                if (unscaledTime - mFirstPeakTime <= WindowSeconds && unscaledTime - mFirstPeakTime >= 0.06f)
                {
                    mFirstPeakTime = -10f;
                    mCooldownUntil = unscaledTime + CooldownSeconds;
                    return true;
                }

                if (unscaledTime - mFirstPeakTime > WindowSeconds)
                {
                    mFirstPeakTime = unscaledTime;
                }
            }

            return false;
        }
    }

    internal enum RuntimeHudTone
    {
        Neutral = 0,
        Cyan = 1,
        Amber = 2,
        Emerald = 3,
        Crimson = 4,
        Indigo = 5
    }

    internal enum RuntimeHudButtonStyle
    {
        Ghost = 0,
        PrimaryCyan = 1,
        ToggledCyan = 2,
        ToggledAmber = 3,
        DangerGhost = 4
    }

    /// <summary>
    /// A+B 融合方案「深邃石墨磨砂玻璃 HUD · 青色/琥珀色高亮」运行时零依赖高保真渲染引擎：
    /// - 按有效 DPI 缩放分档烘焙 4x4 MSAA 超采样圆角九宫贴图（确保高分屏下圆角、全圆胶囊、微徽章与顶部把手 100% 精准不发方）
    /// - 深石墨冷蓝纵向渐变 + 细腻微磨砂晶粒 + 1px 冰白高光描边 + 两端渐隐顶部青色高光线
    /// - 内置触屏手指直接拖拽滑动（Android / iOS / WebGL / 微信小游戏通用，自动区分轻点与滑动）
    /// - WebGL / 微信小游戏无内置中文字体时自动回退精简英文界面，支持 LogConfig.viewerFont 与 clipboardCopyHandler
    /// - 零外部包依赖、稳态每帧零分配
    /// </summary>
    internal static class RuntimeHudUIKit
    {
        private static readonly List<Texture2D> sOwnedTextures = new List<Texture2D>();
        private static bool sTexturesReady;
        private static float sBuiltScaleBucket = -1f;
        private static float sLastFontScale = -1f;
        private static Font sAppliedFont;
        private static Font sPrewarmedFont;
        private static int sPrewarmedBodyPx = -1;
        private static int sPrewarmedMicroPx = -1;

        // 空态卡片排版高度缓存（杜绝快照/文件/监视/模块空态页每帧重复 CalcTextHeight）
        private static string sLastEmptyText;
        private static int sLastEmptyWidthInt = -1;
        private static int sLastEmptyFontPx = -1;
        private static float sLastEmptyNeededH;

        // 覆盖 7 个页签静态中文文案的去重字集，面板首次展开时一次性预热动态字体图集，避免首次切页签触发 FreeType 图集扩容卡顿
        private const string PrewarmUiCharsZh =
            "日志性能快照文件监视模块设置大半屏全关闭实时帧耗时托管内存渲染批次趋势无头静默压测隐藏面板摇一摇停开始录手动代码排行按降序清空暂无记录异常磁盘开启仅导出尚未捕获触发自动目录刷新未发现本地预览分析分享推钉钉复制已点击上方任意查看末尾统计错误警告直发微信数据实时项待采样注册自定义调试系统与当前会话信息影响磨砂浮窗布局手势唤出背景不透明度右上角悬浮球目标上限测试模拟用锁不限群机器人可选加签密钥连通自检配置后可一键将脱敏报告上报字号缩放实际默认全局最低等级独立性能浮层跟随暂停折叠搜索堆栈显示限频丢弃条新定位最新体检流畅达标轻度波动存在卡顿平均低严重涨跌峰值弹窗共程干扰完整推送";
        private const string PrewarmUiCharsBoldZh =
            "日志性能快照文件监视模块设置异常磁盘开启仅实时帧耗时托管内存渲染批次趋势无头静默压测代码排行自定义调试系统当前会话信息磨砂浮窗布局手势唤出钉钉群机器人直推字号缩放全局最低等级目录刷新预览分析分享复制已导出清空体检报告弹窗";

        // 共享底层贴图
        private static Texture2D sCircleDotTex;
        private static Texture2D sShadowTex;
        private static Texture2D sTopCatchLightTex;
        private static Texture2D sGlassBorderShellTex;
        private static Texture2D sGlassShellSmallTex;
        private static Texture2D sMicroPillTex;

        // 帧耗时波形图整图烘焙缓存（双槽位：精简 36 粗柱 / 详细 56 粗柱，整图 1 次 GUI.DrawTexture，仅 4 Hz 刷新）
        internal const int FrameChartTexWidth = 360;
        internal const int FrameChartTexHeight = 96;
        internal const int CompactChartVisibleBars = 36;
        internal const int DetailedChartVisibleBars = 56;

        private struct BakedChartSlot
        {
            public Texture2D Texture;
            public Color32[] Pixels;
            public int RenderedVersion;
            public int RenderedBars;
            public float MaxMs;
        }
        private static readonly BakedChartSlot[] sChartSlots = new BakedChartSlot[2];

        // 容器九宫盒样式
        private static GUIStyle sGlassShellStyle;
        private static GUIStyle sGlassRimOnlyStyle;
        private static GUIStyle sGlassSmallShellStyle;
        private static GUIStyle sCapsuleNormalStyle;
        private static GUIStyle sCapsuleDragStyle;
        private static GUIStyle sCapsuleErrorStyle;
        private static GUIStyle sMicroPillStyle;
        private static GUIStyle sShadowStyle;
        private static GUIStyle sInputBoxStyle;
        private static GUIStyle sInputFocusedBoxStyle;
        private static GUIStyle sCodeWellBoxStyle;
        private static GUIStyle sDetailDrawerBoxStyle;
        private static GUIStyle sCompactPrimaryBtnStyle;
        private static GUIStyle sCompactToggledCyanBtnStyle;
        private static GUIStyle sBarTrackStyle;
        private static GUIStyle sBarFillStyle;
        private static GUIStyle sTabHoverBoxStyle;

        // 按语义色分层的卡片、胶囊、小徽章与按钮样式
        private static GUIStyle[] sCardBoxes;
        private static GUIStyle[] sCardSelectedBoxes;
        private static GUIStyle[] sLogCardBoxes;
        private static GUIStyle[] sLogCardSelectedBoxes;
        private static GUIStyle[] sPillOffBoxes;
        private static GUIStyle[] sPillOnBoxes;
        private static GUIStyle[] sMiniBadgeBoxes;
        private static GUIStyle[] sBadgeBoxes;
        private static GUIStyle[] sButtonBoxes;

        // 零分配文本测量复用的 GUIContent
        private static readonly GUIContent sTempContent = new GUIContent();

        // 低开销单次抓帧真毛玻璃背景缓存（0 自定义 Shader，0 稳态每帧 GPU 模糊开销，全管线/低端机通用）
        internal static bool IsCapturingBackdrop { get; set; }
        private static Color32[] sBlurredScreenPixels;
        private static int sBlurredScreenW;
        private static int sBlurredScreenH;
        private static bool sBlurredScreenFlipY;
        private static Texture2D sFrostedPanelTex;
        private static Color32[] sFrostedPanelPixels;
        private static int sFrostedPanelVersion;
        private static int sFrostedBuiltVersion = -1;
        private static int sFrostedBuiltKeyW = -1;
        private static int sFrostedBuiltKeyH = -1;
        private static int sFrostedBuiltKeyX = -1;
        private static int sFrostedBuiltKeyY = -1;
        private static int sFrostedBuiltOpacityPct = -1;
        private static float sFrostedBuiltScale = -1f;

        // 顶栏与筛选条单贴图合批引擎（将 ~18~22 个圆角按钮框/输入框/筛选胶囊/分隔线合为 1 次 GUI.DrawTexture，状态不变时 0 重绘）
        internal enum ChromeItemKind : byte
        {
            ButtonGhost = 0,
            ButtonPrimaryCyan = 1,
            ButtonToggledCyan = 2,
            ButtonToggledAmber = 3,
            ButtonDangerGhost = 4,
            InputBox = 5,
            InputFocused = 6,
            PillOff = 7,
            PillOn = 8,
            StatusPillEmerald = 9,
            StatusPillAmber = 10,
            StatusPillCrimson = 11,
            StatusPillNeutral = 12,
            HorizontalDivider = 13,
            CloseIcon = 14,
            SearchIcon = 15,
            FloatingCapsuleShell = 16,
            FloatingStatusDot = 17
        }

        private struct ChromeDrawCmd
        {
            public Rect LocalRect;
            public ChromeItemKind Kind;
            public RuntimeHudTone Tone;
            public float RadiusDp;
        }

        private struct ChromeBatchSlot
        {
            public Texture2D Texture;
            public Color32[] Pixels;
            public int TexW;
            public int TexH;
            public int BuiltHash;
        }

        private static readonly List<ChromeDrawCmd> sChromeCmds = new List<ChromeDrawCmd>(32);
        private static readonly ChromeBatchSlot[] sChromeSlots = new ChromeBatchSlot[3];

        // ScrollView 皮肤暂存栈（支持嵌套调用，彻底替换原生灰色滚动条）
        private struct SavedScrollbarSkin
        {
            public GUIStyle VBar, VThumb, VUp, VDown;
            public GUIStyle HBar, HThumb, HLeft, HRight;
        }
        private static readonly Stack<SavedScrollbarSkin> sScrollbarSkinStack = new Stack<SavedScrollbarSkin>(4);

        // 触屏/鼠标内容区直接拖拽滚动状态（Android / iOS / WebGL / 微信小游戏丝滑手势）
        private static int sActiveDragScrollId;
        private static Vector2 sDragStartMouse;
        private static Vector2 sDragLastMouse;
        private static bool sDragMovedBeyondThreshold;

        // 自定义暗色细滚动条
        internal static GUIStyle VerticalScrollbar { get; private set; }
        internal static GUIStyle VerticalScrollbarThumb { get; private set; }
        internal static GUIStyle HorizontalScrollbar { get; private set; }
        internal static GUIStyle HorizontalScrollbarThumb { get; private set; }

        // 缓存文本样式（仅在有效缩放或自定义字体变化时更新）
        internal static GUIStyle TitleStyle { get; private set; }
        internal static GUIStyle BodyStyle { get; private set; }
        internal static GUIStyle CardBodyWrapStyle { get; private set; }
        internal static GUIStyle BoldStyle { get; private set; }
        internal static GUIStyle MutedStyle { get; private set; }
        internal static GUIStyle MicroStyle { get; private set; }
        internal static GUIStyle MicroBoldStyle { get; private set; }
        internal static GUIStyle RichMicroStyle { get; private set; }
        internal static GUIStyle RichMicroBoldStyle { get; private set; }
        internal static GUIStyle KpiValueStyle { get; private set; }
        internal static GUIStyle WrapStyle { get; private set; }
        internal static GUIStyle CodeWrapStyle { get; private set; }
        internal static GUIStyle CenterBoldStyle { get; private set; }
        internal static GUIStyle CenterNormalStyle { get; private set; }
        internal static GUIStyle CenterWrapStyle { get; private set; }
        internal static GUIStyle CenterMicroStyle { get; private set; }
        internal static GUIStyle MicroWrapStyle { get; private set; }
        internal static GUIStyle TransparentInputStyle { get; private set; }

        internal static bool IsRepaintEvent
        {
            get
            {
                Event ev = Event.current;
                return ev == null || ev.type == EventType.Repaint;
            }
        }

        // FPS 字符串零分配缓存
        private static int sCachedFpsInt = -1;
        private static string sCachedFpsLabel = "-- FPS";

#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")]
        private static extern int ZMDebugKit_WebGLIsWeChatMiniGame();
        [DllImport("__Internal")]
        private static extern int ZMDebugKit_WebGLCopyToClipboard(string text);
        [DllImport("__Internal")]
        private static extern int ZMDebugKit_WebGLDownloadTextFile(string fileName, string text, string mimeType);
#endif

        // 单元测试可注入的平台覆写（null 时使用真实编译目标行为）
        internal static bool? WebGlAsciiOverrideForTests;
        internal static bool? SupportsBackgroundThreadsOverrideForTests;
        internal static Func<string, string, string, bool> WebGlDownloadOverrideForTests;

        /// <summary>
        /// WebGL / 微信小游戏默认无系统 CJK 字体回退；未显式传入 viewerFont 时自动使用英文标签避免缺字方框。
        /// </summary>
        internal static bool UseAsciiLabels
        {
            get
            {
                if (WebGlAsciiOverrideForTests.HasValue)
                {
                    return WebGlAsciiOverrideForTests.Value;
                }
#if UNITY_WEBGL && !UNITY_EDITOR
                return Debuger.cfg == null || Debuger.cfg.viewerFont == null;
#else
                return false;
#endif
            }
        }

        internal static bool SupportsBackgroundFileThreads
        {
            get
            {
                if (SupportsBackgroundThreadsOverrideForTests.HasValue)
                {
                    return SupportsBackgroundThreadsOverrideForTests.Value;
                }
#if UNITY_WEBGL && !UNITY_EDITOR
                return false;
#else
                return true;
#endif
            }
        }

        internal static bool IsWeChatMiniGameRuntime
        {
            get
            {
#if UNITY_WEBGL && !UNITY_EDITOR
                try { return ZMDebugKit_WebGLIsWeChatMiniGame() != 0; }
                catch { return false; }
#else
                return false;
#endif
            }
        }

        internal static string L(string zh, string en) => UseAsciiLabels ? en : zh;

        internal static bool TryDownloadTextFileOnWebGL(string fileName, string text, string mimeType = "text/plain;charset=utf-8")
        {
            if (WebGlDownloadOverrideForTests != null)
            {
                try { return WebGlDownloadOverrideForTests(fileName, text ?? string.Empty, mimeType); }
                catch { return false; }
            }
#if UNITY_WEBGL && !UNITY_EDITOR
            try
            {
                return ZMDebugKit_WebGLDownloadTextFile(fileName ?? "ZMDebugKit_export.log", text ?? string.Empty, mimeType ?? "text/plain;charset=utf-8") != 0;
            }
            catch
            {
                return false;
            }
#else
            return false;
#endif
        }

        internal static void CopyToClipboard(string text)
        {
            string safe = text ?? string.Empty;
            Action<string> customHandler = Debuger.cfg?.clipboardCopyHandler;
            if (customHandler != null)
            {
                try { customHandler(safe); } catch { }
                return;
            }

#if UNITY_WEBGL && !UNITY_EDITOR
            try
            {
                if (ZMDebugKit_WebGLCopyToClipboard(safe) != 0)
                {
                    return;
                }
            }
            catch
            {
                // 回退到 GUIUtility.systemCopyBuffer
            }
#endif

            try
            {
                GUIUtility.systemCopyBuffer = safe;
            }
            catch
            {
                // WebGL / 小游戏沙盒剪贴板受限时静默保护
            }
        }

        private static bool sQuittingHooked;

        private static void EnsureQuittingHook()
        {
            if (sQuittingHooked) return;
            sQuittingHooked = true;
            Application.quitting -= OnApplicationQuitting;
            Application.quitting += OnApplicationQuitting;
        }

        private static void OnApplicationQuitting()
        {
            DisposeResources(immediate: true);
            DebugVectorIconLibrary.DisposeCache(immediate: true);
            DebugThemePalette.DisposeCachedTextures(immediate: true);
        }

        internal static void ResetDragScrollState()
        {
            sActiveDragScrollId = 0;
            sDragMovedBeyondThreshold = false;
        }

        internal static void EnsureReady(float effectiveScale)
        {
            EnsureQuittingHook();
            // 向下取整分档（scaleBucket <= effectiveScale），从数学上彻底杜绝任何 9-slice 边框在控件中线重叠出现横线
            float scaleBucket = Mathf.Clamp(Mathf.Floor(effectiveScale * 4f) * 0.25f, 0.75f, 2.5f);
            if (!sTexturesReady || sCircleDotTex == null || sGlassShellStyle == null || Mathf.Abs(sBuiltScaleBucket - scaleBucket) > 0.01f)
            {
                BuildTexturesAndBoxStyles(scaleBucket);
            }

            if (TitleStyle == null)
            {
                BuildTextStyles();
            }

            Font desiredFont = Debuger.cfg != null ? Debuger.cfg.viewerFont : null;
            if (!ReferenceEquals(sAppliedFont, desiredFont))
            {
                sAppliedFont = desiredFont;
                ApplyCustomFont(desiredFont);
            }

            if (Mathf.Abs(sLastFontScale - effectiveScale) > 0.01f)
            {
                sLastFontScale = effectiveScale;
                ApplyFontScale(effectiveScale);
            }
        }

        /// <summary>
        /// 仅销毁与当前 DPI 缩放档位强绑定的九宫格与合批贴图；绝不误清毛玻璃抓帧、IsCapturingBackdrop 或测试覆写钩子。
        /// </summary>
        private static void DisposeScaleDependentTextures(bool immediate = false)
        {
            for (int i = 0; i < sOwnedTextures.Count; i++)
            {
                Texture2D tex = sOwnedTextures[i];
                if (tex != null)
                {
                    if (!immediate && Application.isPlaying) UnityEngine.Object.Destroy(tex);
                    else UnityEngine.Object.DestroyImmediate(tex);
                }
            }
            sOwnedTextures.Clear();
            DisposeTopChromeCache(immediate);
            sTexturesReady = false;
            sBuiltScaleBucket = -1f;
            sCircleDotTex = null;
            sShadowTex = null;
            sTopCatchLightTex = null;
            sGlassBorderShellTex = null;
            sGlassShellSmallTex = null;
            sMicroPillTex = null;
            sGlassShellStyle = null;
            sGlassRimOnlyStyle = null;
            sGlassSmallShellStyle = null;
            sCapsuleNormalStyle = null;
            sCapsuleDragStyle = null;
            sCapsuleErrorStyle = null;
            sMicroPillStyle = null;
            sShadowStyle = null;
            sTabHoverBoxStyle = null;
            sLogCardBoxes = null;
            sLogCardSelectedBoxes = null;
        }

        internal static void DisposeResources(bool immediate = false)
        {
            DisposeScaleDependentTextures(immediate);
            for (int i = 0; i < sChartSlots.Length; i++)
            {
                if (sChartSlots[i].Texture != null)
                {
                    if (!immediate && Application.isPlaying) UnityEngine.Object.Destroy(sChartSlots[i].Texture);
                    else UnityEngine.Object.DestroyImmediate(sChartSlots[i].Texture);
                }
                sChartSlots[i].Texture = null;
                sChartSlots[i].RenderedVersion = -1;
                sChartSlots[i].RenderedBars = 0;
                sChartSlots[i].MaxMs = 40f;
            }
            DisposeFrostedBackdrop(immediate);
            TitleStyle = null;
            RichMicroStyle = null;
            RichMicroBoldStyle = null;
            CenterWrapStyle = null;
            MicroWrapStyle = null;
            sLastFontScale = -1f;
            sAppliedFont = null;
            sPrewarmedFont = null;
            sPrewarmedBodyPx = -1;
            sPrewarmedMicroPx = -1;
            sLastEmptyText = null;
            sLastEmptyWidthInt = -1;
            sLastEmptyFontPx = -1;
            sLastEmptyNeededH = 0f;
            sCachedFpsInt = -1;
            sCachedFpsLabel = "-- FPS";
            sCachedErrBadgeCount = -1;
            sCachedErrBadgeText = string.Empty;
            sCachedWrnBadgeCount = -1;
            sCachedWrnBadgeText = string.Empty;
            sCachedFloatFpsBucket = -2;
            sCachedFloatErrBucket = -2;
            sCachedFloatWrnBucket = -2;
            sCachedFloatBoldPx = -1;
            sCachedFloatMicroPx = -1;
            sCachedFloatScale = -1f;
            sCachedThreshFontPx = -1;
            sScrollbarSkinStack.Clear();
            sActiveDragScrollId = 0;
            sDragMovedBeyondThreshold = false;
            IsCapturingBackdrop = false;
            WebGlAsciiOverrideForTests = null;
            SupportsBackgroundThreadsOverrideForTests = null;
            WebGlDownloadOverrideForTests = null;
        }

        internal static string GetCachedFpsText(float fps)
        {
            if (fps <= 0.1f || float.IsNaN(fps) || float.IsInfinity(fps))
            {
                return "-- FPS";
            }

            int rounded = Mathf.Clamp(Mathf.RoundToInt(fps), 0, 9999);
            if (rounded != sCachedFpsInt)
            {
                sCachedFpsInt = rounded;
                sCachedFpsLabel = rounded + " FPS";
            }
            return sCachedFpsLabel;
        }

        internal static Color GetFpsColor(float fps)
        {
            if (fps <= 0.1f) return DebugThemePalette.TextMuted;
            if (fps >= 50f) return DebugThemePalette.EmeraldText;
            if (fps >= 30f) return DebugThemePalette.AmberText;
            return DebugThemePalette.DangerText;
        }

        internal static Color GetToneAccent(RuntimeHudTone tone)
        {
            switch (tone)
            {
                case RuntimeHudTone.Cyan: return DebugThemePalette.AccentHover;
                case RuntimeHudTone.Amber: return DebugThemePalette.AmberAccent;
                case RuntimeHudTone.Emerald: return DebugThemePalette.SeveritySuccess;
                case RuntimeHudTone.Crimson: return DebugThemePalette.SeverityError;
                case RuntimeHudTone.Indigo: return DebugThemePalette.SeverityDebug;
                default: return DebugThemePalette.TextSecondary;
            }
        }

        internal static Color GetToneText(RuntimeHudTone tone)
        {
            switch (tone)
            {
                case RuntimeHudTone.Cyan: return DebugThemePalette.AccentBright;
                case RuntimeHudTone.Amber: return DebugThemePalette.AmberText;
                case RuntimeHudTone.Emerald: return DebugThemePalette.EmeraldText;
                case RuntimeHudTone.Crimson: return DebugThemePalette.DangerText;
                case RuntimeHudTone.Indigo: return Hex(0xA5, 0xB4, 0xFC);
                default: return DebugThemePalette.TextSecondary;
            }
        }

        internal static RuntimeHudTone GetLevelTone(LogLevel level, LogType unityType = LogType.Log)
        {
            if (unityType == LogType.Exception || unityType == LogType.Assert) return RuntimeHudTone.Crimson;
            switch (level)
            {
                case LogLevel.Fatal:
                case LogLevel.Error: return RuntimeHudTone.Crimson;
                case LogLevel.Warning: return RuntimeHudTone.Amber;
                case LogLevel.Info: return RuntimeHudTone.Cyan;
                case LogLevel.Debug: return RuntimeHudTone.Indigo;
                default: return RuntimeHudTone.Neutral;
            }
        }

        // ==================== 核心磨砂玻璃原子绘制 ====================

        /// <summary>
        /// 绘制高保真 A+B 融合磨砂玻璃主浮窗壳体：
        /// 柔和深外影 + 按 DPI 精准缩放的 4x4 MSAA 大圆角深石墨冷蓝渐变 + 细微磨砂质感 + 1px 冰白高光描边 + 两端渐隐顶部青色镜面高光。
        /// </summary>
        internal static void DrawGlassPanelShell(Rect rect, float opacity, float scale, bool compactCorners = false, bool includeOuterShadows = true)
        {
            if (!IsRepaintEvent) return;
            EnsureReady(scale);
            float alpha = Mathf.Clamp(opacity, 0.58f, 0.98f);

            Color prev = GUI.color;
            if (includeOuterShadows)
            {
                // 1. 多层柔和外投影（复刻 CSS 0 22px 54px rgba(0,0,0,0.65) 的悬浮深度感）
                float sh1 = Mathf.Max(5f, 8f * scale);
                GUI.color = new Color(0f, 0f, 0f, 0.28f);
                GUI.Box(new Rect(rect.x - sh1 * 0.55f, rect.y + sh1 * 0.30f, rect.width + sh1 * 1.1f, rect.height + sh1 * 0.95f), GUIContent.none, sShadowStyle);

                float sh2 = Mathf.Max(2f, 3.5f * scale);
                GUI.color = new Color(0f, 0f, 0f, 0.36f);
                GUI.Box(new Rect(rect.x - sh2 * 0.5f, rect.y + sh2 * 0.35f, rect.width + sh2, rect.height + sh2 * 0.85f), GUIContent.none, sShadowStyle);
            }

            // 2. 一体化 4x4 MSAA 大圆角磨砂玻璃渐变壳体
            GUI.color = new Color(1f, 1f, 1f, alpha);
            GUI.Box(rect, GUIContent.none, compactCorners ? sGlassSmallShellStyle : sGlassShellStyle);

            // 3. 顶部两端平滑渐隐青色镜面反光线（完全无硬截断）
            if (sTopCatchLightTex != null)
            {
                float cornerPad = Mathf.Min(rect.width * 0.16f, (compactCorners ? 14f : 20f) * scale);
                Rect catchLight = new Rect(rect.x + cornerPad, rect.y + Mathf.Max(1f, 1.1f * scale), Mathf.Max(0f, rect.width - cornerPad * 2f), Mathf.Max(1.5f, 1.5f * scale));
                GUI.color = Color.white;
                GUI.DrawTexture(catchLight, sTopCatchLightTex, ScaleMode.StretchToFill, true);
            }

            GUI.color = prev;
        }

        /// <summary>
        /// 绘制顶部标准胶囊拖拽把手（9-slice 零椭圆变形），点击一键切换大半屏/全屏。
        /// </summary>
        internal static bool DrawTopDragHandle(Rect hitRect, float scale)
        {
            if (IsRepaintEvent)
            {
                EnsureReady(scale);
                bool hovered = Event.current != null && hitRect.Contains(Event.current.mousePosition);
                float pillW = Mathf.Min(hitRect.width * 0.26f, 40f * scale);
                float pillH = Mathf.Max(3.5f, 4f * scale);
                Rect bar = new Rect(hitRect.x + (hitRect.width - pillW) * 0.5f, hitRect.y + (hitRect.height - pillH) * 0.5f, pillW, pillH);

                Color prev = GUI.color;
                GUI.color = hovered ? DebugThemePalette.AccentHover : new Color(0.58f, 0.68f, 0.82f, 0.48f);
                GUI.Box(bar, GUIContent.none, sMicroPillStyle);
                GUI.color = prev;
            }

            return GUI.Button(hitRect, GUIContent.none, GUIStyle.none);
        }

        /// <summary>
        /// 绘制收起态单悬浮 FPS 玻璃胶囊（● 288 FPS [!N] [▲M]）。
        /// 壳体底色与高光描边烘焙为单张九宫贴图，无告警时仅 3 DrawCalls。
        /// </summary>
        // 悬浮 FPS 小球文本零分配缓存（稳态帧 0 字符串分配）
        private static int sCachedErrBadgeCount = -1;
        private static string sCachedErrBadgeText = string.Empty;
        private static int sCachedWrnBadgeCount = -1;
        private static string sCachedWrnBadgeText = string.Empty;

        private static string GetCachedErrorBadgeText(int count)
        {
            int clamped = count > 99 ? 100 : count;
            if (clamped != sCachedErrBadgeCount)
            {
                sCachedErrBadgeCount = clamped;
                sCachedErrBadgeText = clamped > 99 ? "!99+" : ("!" + clamped);
            }
            return sCachedErrBadgeText;
        }

        private static string GetCachedWarningBadgeText(int count)
        {
            int clamped = count > 99 ? 100 : count;
            if (clamped != sCachedWrnBadgeCount)
            {
                sCachedWrnBadgeCount = clamped;
                sCachedWrnBadgeText = clamped > 99 ? "▲99+" : ("▲" + clamped);
            }
            return sCachedWrnBadgeText;
        }

        private static int sCachedFloatFpsBucket = -2;
        private static int sCachedFloatErrBucket = -2;
        private static int sCachedFloatWrnBucket = -2;
        private static int sCachedFloatBoldPx = -1;
        private static int sCachedFloatMicroPx = -1;
        private static float sCachedFloatScale = -1f;
        private static float sCachedFloatLabelW;
        private static float sCachedFloatErrW;
        private static float sCachedFloatWrnW;
        private static int sCachedThreshFontPx = -1;
        private static float sCachedThresh16W;
        private static float sCachedThresh33W;

        internal static int GetDigitBucket(int count)
        {
            if (count < 0) return -1;
            if (count < 10) return 1;
            if (count < 100) return 2;
            if (count < 1000) return 3;
            return 4;
        }

        internal static string GetDigitTemplate(int digitBucket)
        {
            switch (digitBucket)
            {
                case 1: return "8";
                case 2: return "88";
                case 3: return "888";
                default: return "8888";
            }
        }

        private static void EnsureFloatingCapsuleLayoutCache(float fps, int errorCount, int warningCount, float scale)
        {
            int fpsBucket = (fps <= 0.1f || float.IsNaN(fps) || float.IsInfinity(fps))
                ? -1
                : GetDigitBucket(Mathf.Clamp(Mathf.RoundToInt(fps), 0, 9999));
            int errBucket = errorCount <= 0 ? 0 : (errorCount > 99 ? 3 : (errorCount >= 10 ? 2 : 1));
            int wrnBucket = warningCount <= 0 ? 0 : (warningCount > 99 ? 3 : (warningCount >= 10 ? 2 : 1));
            int boldPx = BoldStyle.fontSize;
            int microPx = CenterMicroStyle.fontSize;

            if (fpsBucket == sCachedFloatFpsBucket
                && errBucket == sCachedFloatErrBucket
                && wrnBucket == sCachedFloatWrnBucket
                && boldPx == sCachedFloatBoldPx
                && microPx == sCachedFloatMicroPx
                && Mathf.Abs(scale - sCachedFloatScale) <= 0.005f)
            {
                return;
            }

            sCachedFloatFpsBucket = fpsBucket;
            sCachedFloatErrBucket = errBucket;
            sCachedFloatWrnBucket = wrnBucket;
            sCachedFloatBoldPx = boldPx;
            sCachedFloatMicroPx = microPx;
            sCachedFloatScale = scale;

            string fpsTpl = fpsBucket < 0 ? "-- FPS" : (GetDigitTemplate(fpsBucket) + " FPS");
            sCachedFloatLabelW = CalcTextWidth(BoldStyle, fpsTpl) + 4f * scale;
            sCachedFloatErrW = errBucket == 0 ? 0f : Mathf.Max(22f * scale, CalcTextWidth(CenterMicroStyle, errBucket >= 3 ? "!99+" : (errBucket == 2 ? "!88" : "!8")) + 10f * scale);
            sCachedFloatWrnW = wrnBucket == 0 ? 0f : Mathf.Max(22f * scale, CalcTextWidth(CenterMicroStyle, wrnBucket >= 3 ? "▲99+" : (wrnBucket == 2 ? "▲88" : "▲8")) + 10f * scale);
        }

        internal static void DrawFloatingFpsCapsule(Rect rect, float fps, int errorCount, int warningCount, float scale, bool isDragging)
        {
            EnsureReady(scale);
            EnsureFloatingCapsuleLayoutCache(fps, errorCount, warningCount, scale);

            float safeScale = Mathf.Max(0.1f, scale);
            float x = rect.x + 11f * scale;
            float dotSz = 7f * scale;
            Color fpsCol = GetFpsColor(fps);
            RuntimeHudTone shellTone = errorCount > 0
                ? RuntimeHudTone.Crimson
                : (isDragging ? RuntimeHudTone.Cyan : RuntimeHudTone.Neutral);
            RuntimeHudTone dotTone = fps <= 0.1f
                ? RuntimeHudTone.Neutral
                : (fps >= 50f ? RuntimeHudTone.Emerald : (fps >= 30f ? RuntimeHudTone.Amber : RuntimeHudTone.Crimson));

            Rect dotRect = new Rect(x, rect.y + (rect.height - dotSz) * 0.5f, dotSz, dotSz);
            x += dotSz + 6f * scale;

            string fpsText = GetCachedFpsText(fps);
            float labelW = sCachedFloatLabelW;
            Rect fpsRect = new Rect(x, rect.y, labelW, rect.height);
            x += labelW + 4f * scale;

            float badgeH = Mathf.Max(18f, rect.height - 13f * scale);
            float badgeY = rect.y + (rect.height - badgeH) * 0.5f;

            bool drawErr = false;
            string errTxt = null;
            Rect errRect = default;
            if (errorCount > 0)
            {
                errTxt = GetCachedErrorBadgeText(errorCount);
                float ew = sCachedFloatErrW;
                if (x + ew <= rect.xMax - 6f * scale)
                {
                    errRect = new Rect(x, badgeY, ew, badgeH);
                    drawErr = true;
                    x += ew + 4f * scale;
                }
            }

            bool drawWrn = false;
            string wrnTxt = null;
            Rect wrnRect = default;
            if (warningCount > 0)
            {
                wrnTxt = GetCachedWarningBadgeText(warningCount);
                float ww = sCachedFloatWrnW;
                if (x + ww <= rect.xMax - 6f * scale)
                {
                    wrnRect = new Rect(x, badgeY, ww, badgeH);
                    drawWrn = true;
                }
            }

            // 单贴图合批（槽位 2）：按数字位数分桶锁定几何尺寸，日常帧率跳动 0 CalcSize、0 Texture2D 重建、0 GC
            BeginTopChromeBatch();
            AddTopChromeItem(rect, rect, ChromeItemKind.FloatingCapsuleShell, (rect.height * 0.5f) / safeScale, shellTone);
            AddTopChromeItem(dotRect, rect, ChromeItemKind.FloatingStatusDot, (dotSz * 0.5f) / safeScale, dotTone);
            if (drawErr)
            {
                AddTopChromeItem(errRect, rect, ChromeItemKind.PillOn, (badgeH * 0.5f) / safeScale, RuntimeHudTone.Crimson);
            }
            if (drawWrn)
            {
                AddTopChromeItem(wrnRect, rect, ChromeItemKind.PillOn, (badgeH * 0.5f) / safeScale, RuntimeHudTone.Amber);
            }
            FlushTopChromeBatch(rect, scale, slotIndex: 2);

            // 全部文字共用 1 张动态字体图集（+1 DrawCall -> 悬浮小球恒定 2 DrawCalls）
            DrawColoredLabel(fpsRect, fpsText, BoldStyle, fpsCol);
            if (drawErr)
            {
                DrawColoredLabel(errRect, errTxt, CenterMicroStyle, DebugThemePalette.DangerText);
            }
            if (drawWrn)
            {
                DrawColoredLabel(wrnRect, wrnTxt, CenterMicroStyle, DebugThemePalette.AmberText);
            }
        }

        internal static float MeasureFloatingCapsuleWidth(float fps, int errorCount, int warningCount, float scale)
        {
            EnsureReady(scale);
            EnsureFloatingCapsuleLayoutCache(fps, errorCount, warningCount, scale);
            float w = 11f * scale + 7f * scale + 6f * scale + sCachedFloatLabelW + 10f * scale;
            if (errorCount > 0)
            {
                w += sCachedFloatErrW + 4f * scale;
            }
            if (warningCount > 0)
            {
                w += sCachedFloatWrnW + 4f * scale;
            }
            return Mathf.Max(82f * scale, w + 4f * scale);
        }

        /// <summary>
        /// 自定义暗色细滚动条 + 移动端触屏/鼠标内容区直接手指拖拽滚动。
        /// </summary>
        internal static Vector2 BeginScrollView(int scrollId, Rect position, Vector2 scrollPosition, Rect viewRect, float scale, bool alwaysShowHorizontal = false, bool alwaysShowVertical = false)
        {
            float maxX = Mathf.Max(0f, viewRect.width - position.width);
            float maxY = Mathf.Max(0f, viewRect.height - position.height);
            scrollPosition.x = Mathf.Clamp(scrollPosition.x, 0f, maxX);
            scrollPosition.y = Mathf.Clamp(scrollPosition.y, 0f, maxY);

            bool canScrollV = viewRect.height > position.height + 1f;
            bool canScrollH = viewRect.width > position.width + 1f;

            if (canScrollV || canScrollH)
            {
                Event ev = Event.current;
                if (ev != null)
                {
                    float sbStripW = canScrollV ? 12f * scale : 0f;
                    float sbStripH = canScrollH ? 8f * scale : 0f;
                    Rect dragZone = new Rect(position.x, position.y, Mathf.Max(0f, position.width - sbStripW), Mathf.Max(0f, position.height - sbStripH));

                    if (ev.type == EventType.MouseDown && ev.button == 0)
                    {
                        if (dragZone.Contains(ev.mousePosition))
                        {
                            sActiveDragScrollId = scrollId;
                            sDragStartMouse = ev.mousePosition;
                            sDragLastMouse = ev.mousePosition;
                            sDragMovedBeyondThreshold = false;
                        }
                        else if (sActiveDragScrollId == scrollId)
                        {
                            // 点击滚动条滑块或其他区域时立即清理陈旧拖拽态，避免后续拖动滚动条被反向劫持
                            sActiveDragScrollId = 0;
                            sDragMovedBeyondThreshold = false;
                        }
                    }
                    else if (ev.type == EventType.MouseDrag && sActiveDragScrollId == scrollId)
                    {
                        Vector2 totalDelta = ev.mousePosition - sDragStartMouse;
                        float thresh = 7f * scale;
                        bool exceedH = canScrollH && Mathf.Abs(totalDelta.x) >= thresh;
                        bool exceedV = canScrollV && Mathf.Abs(totalDelta.y) >= thresh;
                        if (!sDragMovedBeyondThreshold && (exceedH || exceedV))
                        {
                            sDragMovedBeyondThreshold = true;
                            // 仅在真正的可滚动轴超过阈值时才接管滚动，避免竖向滚动页内横向拖拽 TextField 选词被中断
                            GUIUtility.hotControl = 0;
                        }

                        if (sDragMovedBeyondThreshold)
                        {
                            Vector2 step = ev.mousePosition - sDragLastMouse;
                            if (canScrollH)
                            {
                                scrollPosition.x = Mathf.Clamp(scrollPosition.x - step.x, 0f, maxX);
                            }
                            if (canScrollV)
                            {
                                scrollPosition.y = Mathf.Clamp(scrollPosition.y - step.y, 0f, maxY);
                            }
                            sDragLastMouse = ev.mousePosition;
                            ev.Use();
                        }
                    }
                    else if ((ev.type == EventType.MouseUp || ev.type == EventType.Ignore) && sActiveDragScrollId == scrollId)
                    {
                        bool wasSwipe = sDragMovedBeyondThreshold;
                        sActiveDragScrollId = 0;
                        sDragMovedBeyondThreshold = false;
                        if (wasSwipe && ev.type == EventType.MouseUp)
                        {
                            // 归零 hotControl 并消费滑动抬手事件，避免误点中下方卡片且绝不锁死 IMGUI 输入
                            GUIUtility.hotControl = 0;
                            ev.Use();
                        }
                    }
                }
            }
            else if (sActiveDragScrollId == scrollId)
            {
                sActiveDragScrollId = 0;
                sDragMovedBeyondThreshold = false;
            }

            GUISkin skin = GUI.skin;
            sScrollbarSkinStack.Push(new SavedScrollbarSkin
            {
                VBar = skin.verticalScrollbar,
                VThumb = skin.verticalScrollbarThumb,
                VUp = skin.verticalScrollbarUpButton,
                VDown = skin.verticalScrollbarDownButton,
                HBar = skin.horizontalScrollbar,
                HThumb = skin.horizontalScrollbarThumb,
                HLeft = skin.horizontalScrollbarLeftButton,
                HRight = skin.horizontalScrollbarRightButton
            });

            skin.verticalScrollbar = VerticalScrollbar;
            skin.verticalScrollbarThumb = VerticalScrollbarThumb;
            skin.verticalScrollbarUpButton = GUIStyle.none;
            skin.verticalScrollbarDownButton = GUIStyle.none;
            skin.horizontalScrollbar = HorizontalScrollbar;
            skin.horizontalScrollbarThumb = HorizontalScrollbarThumb;
            skin.horizontalScrollbarLeftButton = GUIStyle.none;
            skin.horizontalScrollbarRightButton = GUIStyle.none;

            return GUI.BeginScrollView(position, scrollPosition, viewRect, alwaysShowHorizontal, alwaysShowVertical);
        }

        internal static void EndScrollView()
        {
            GUI.EndScrollView();
            if (sScrollbarSkinStack.Count > 0)
            {
                SavedScrollbarSkin saved = sScrollbarSkinStack.Pop();
                GUISkin skin = GUI.skin;
                skin.verticalScrollbar = saved.VBar;
                skin.verticalScrollbarThumb = saved.VThumb;
                skin.verticalScrollbarUpButton = saved.VUp;
                skin.verticalScrollbarDownButton = saved.VDown;
                skin.horizontalScrollbar = saved.HBar;
                skin.horizontalScrollbarThumb = saved.HThumb;
                skin.horizontalScrollbarLeftButton = saved.HLeft;
                skin.horizontalScrollbarRightButton = saved.HRight;
            }
        }

        internal static float CalcTextWidth(GUIStyle style, string text)
        {
            if (style == null || string.IsNullOrEmpty(text)) return 0f;
            sTempContent.text = text;
            return Mathf.Ceil(style.CalcSize(sTempContent).x);
        }

        internal static float CalcTextHeight(GUIStyle style, string text, float maxWidth)
        {
            if (style == null || string.IsNullOrEmpty(text)) return 0f;
            sTempContent.text = text;
            return style.CalcHeight(sTempContent, maxWidth);
        }

        internal static string GetToneHex(RuntimeHudTone tone)
        {
            switch (tone)
            {
                case RuntimeHudTone.Cyan: return "#22D3EE";
                case RuntimeHudTone.Amber: return "#F59E0B";
                case RuntimeHudTone.Emerald: return "#22C55E";
                case RuntimeHudTone.Crimson: return "#EF4444";
                case RuntimeHudTone.Indigo: return "#818CF8";
                default: return "#94A3B8";
            }
        }

        internal static void DisposeTopChromeCache(bool immediate = false)
        {
            for (int i = 0; i < sChromeSlots.Length; i++)
            {
                if (sChromeSlots[i].Texture != null)
                {
                    if (!immediate && Application.isPlaying) UnityEngine.Object.Destroy(sChromeSlots[i].Texture);
                    else UnityEngine.Object.DestroyImmediate(sChromeSlots[i].Texture);
                    sChromeSlots[i].Texture = null;
                }
                sChromeSlots[i].Pixels = null;
                sChromeSlots[i].TexW = 0;
                sChromeSlots[i].TexH = 0;
                sChromeSlots[i].BuiltHash = int.MinValue;
            }
            sChromeCmds.Clear();
        }

        /// <summary>
        /// 防 IMGUI TextMesh 65535 顶点上限截断保护（超长递归堆栈或大文件预览首尾保留，复制仍走完整原文）。
        /// </summary>
        internal static string ClampForImGuiTextMesh(string text, int maxChars = 10000)
        {
            if (string.IsNullOrEmpty(text) || text.Length <= maxChars)
            {
                return text ?? string.Empty;
            }

            int safeMax = Math.Max(1024, maxChars);
            int head = (int)(safeMax * 0.65f);
            int tail = Math.Max(256, safeMax - head - 120);
            int omitted = text.Length - head - tail;
            if (omitted <= 0)
            {
                return text;
            }

            string notice = UseAsciiLabels
                ? $"\n\n... [Omitted {omitted} chars to keep IMGUI <65k verts; tap Copy for full text] ...\n\n"
                : $"\n\n... [已折叠中间 {omitted} 字符防止 IMGUI 顶点爆表；点击右上角「复制」仍可复制完整原文] ...\n\n";
            return text.Substring(0, head) + notice + text.Substring(text.Length - tail, tail);
        }

        internal static void BeginTopChromeBatch()
        {
            sChromeCmds.Clear();
        }

        internal static void AddTopChromeItem(Rect screenRect, Rect originRect, ChromeItemKind kind, float radiusDp = 9f, RuntimeHudTone tone = RuntimeHudTone.Neutral)
        {
            sChromeCmds.Add(new ChromeDrawCmd
            {
                LocalRect = new Rect(screenRect.x - originRect.x, screenRect.y - originRect.y, screenRect.width, screenRect.height),
                Kind = kind,
                Tone = tone,
                RadiusDp = radiusDp
            });
        }

        /// <summary>
        /// 将本帧收集的顶栏按钮框、输入框、筛选胶囊底与分隔线合批烘焙为 1 张复用 Texture2D，并用 1 次 GUI.DrawTexture 绘制。
        /// 仅在布局尺寸或按钮状态哈希发生变化时重绘（稳态帧 0 CPU、0 上传、0 GC；槽位 0=顶栏导航，槽位 1=日志工具栏与筛选胶囊，合计立省 ~22 DrawCalls）。
        /// </summary>
        internal static void FlushTopChromeBatch(Rect chromeBounds, float scale, int slotIndex = 0)
        {
            if (!IsRepaintEvent || sChromeCmds.Count == 0 || chromeBounds.width < 16f || chromeBounds.height < 8f)
            {
                return;
            }

            int idx = (slotIndex >= 0 && slotIndex < sChromeSlots.Length) ? slotIndex : 0;
            // 原生 1:1 像素分辨率烘焙（1080p/1440p 竖屏不降采样，杜绝顶栏按钮与图标发糊，仍仅 1 DrawCall 且稳态帧 0 重绘）
            float texScale = Mathf.Min(1.0f, Mathf.Min(1440f / chromeBounds.width, 320f / chromeBounds.height));
            int tw = Mathf.Clamp(Mathf.RoundToInt(chromeBounds.width * texScale), 32, 1440);
            int th = Mathf.Clamp(Mathf.RoundToInt(chromeBounds.height * texScale), 16, 320);

            int hash = 17;
            hash = hash * 31 + tw;
            hash = hash * 31 + th;
            hash = hash * 31 + sChromeCmds.Count;
            for (int i = 0; i < sChromeCmds.Count; i++)
            {
                ChromeDrawCmd c = sChromeCmds[i];
                hash = hash * 31 + (int)c.Kind;
                hash = hash * 31 + (int)c.Tone;
                hash = hash * 31 + Mathf.RoundToInt(c.LocalRect.x * 2f);
                hash = hash * 31 + Mathf.RoundToInt(c.LocalRect.y * 2f);
                hash = hash * 31 + Mathf.RoundToInt(c.LocalRect.width * 2f);
                hash = hash * 31 + Mathf.RoundToInt(c.LocalRect.height * 2f);
            }

            ref ChromeBatchSlot slot = ref sChromeSlots[idx];
            if (slot.Texture == null || slot.TexW != tw || slot.TexH != th || slot.BuiltHash != hash)
            {
                if (slot.Texture == null || slot.TexW != tw || slot.TexH != th)
                {
                    if (slot.Texture != null)
                    {
                        if (Application.isPlaying) UnityEngine.Object.Destroy(slot.Texture);
                        else UnityEngine.Object.DestroyImmediate(slot.Texture);
                    }
                    slot.Texture = new Texture2D(tw, th, TextureFormat.RGBA32, false)
                    {
                        hideFlags = HideFlags.HideAndDontSave,
                        wrapMode = TextureWrapMode.Clamp,
                        filterMode = FilterMode.Bilinear
                    };
                    slot.TexW = tw;
                    slot.TexH = th;
                    slot.Pixels = new Color32[tw * th];
                }

                RasterizeTopChromePixels(slot.Pixels, tw, th, chromeBounds.width, chromeBounds.height, scale, sChromeCmds);
                slot.Texture.SetPixels32(slot.Pixels);
                slot.Texture.Apply(false, false);
                slot.BuiltHash = hash;
            }

            GUI.DrawTexture(chromeBounds, slot.Texture, ScaleMode.StretchToFill, true);
        }

        private static void RasterizeTopChromePixels(Color32[] pixels, int tw, int th, float boundsW, float boundsH, float uiScale, List<ChromeDrawCmd> cmds)
        {
            Array.Clear(pixels, 0, pixels.Length);
            float sx = tw / Mathf.Max(1f, boundsW);
            float sy = th / Mathf.Max(1f, boundsH);
            float avgScale = (sx + sy) * 0.5f;
            float strokeW = Mathf.Max(1f, 1.05f * uiScale);

            for (int i = 0; i < cmds.Count; i++)
            {
                ChromeDrawCmd cmd = cmds[i];
                float gx = cmd.LocalRect.x * (sx / avgScale);
                float gy = cmd.LocalRect.y * (sy / avgScale);
                float gw = cmd.LocalRect.width * (sx / avgScale);
                float gh = cmd.LocalRect.height * (sy / avgScale);
                float r = cmd.RadiusDp * uiScale;

                if (cmd.Kind == ChromeItemKind.HorizontalDivider)
                {
                    BlitRoundedRectGui(pixels, tw, th, avgScale, gx, gy, gw, Mathf.Max(1f, gh), 0f, new Color(1f, 1f, 1f, 0.085f), new Color(1f, 1f, 1f, 0.085f), Color.clear, 0f);
                    continue;
                }

                if (cmd.Kind == ChromeItemKind.CloseIcon)
                {
                    BlitCloseIconGui(pixels, tw, th, avgScale, gx + gw * 0.5f, gy + gh * 0.5f, 4.6f * uiScale, 1.35f * uiScale, DebugThemePalette.TextPrimary);
                    continue;
                }

                if (cmd.Kind == ChromeItemKind.SearchIcon)
                {
                    // 放大镜圆环 + 45° 抗锯齿斜柄直接合入顶栏贴图（零额外图标 DrawCall）
                    Color ic = cmd.Tone == RuntimeHudTone.Cyan
                        ? DebugThemePalette.AccentHover
                        : new Color(0.133f, 0.827f, 0.933f, 0.72f);
                    BlitSearchIconGui(pixels, tw, th, avgScale, gx + gw * 0.5f, gy + gh * 0.5f, gw * 0.5f, ic);
                    continue;
                }

                GetChromeColors(cmd.Kind, cmd.Tone, out Color fill, out Color border, out float bwMult);
                BlitRoundedRectGui(pixels, tw, th, avgScale, gx, gy, gw, gh, r, fill, fill, border, strokeW * bwMult);
            }
        }

        private static void BlitSearchIconGui(Color32[] pixels, int texW, int texH, float texScale, float centerGx, float centerGy, float halfSizeGui, Color color)
        {
            float cx = (centerGx - halfSizeGui * 0.14f) * texScale;
            float cy = texH - (centerGy - halfSizeGui * 0.14f) * texScale;
            float ringR = Mathf.Max(2.2f, halfSizeGui * 0.54f * texScale);
            float halfThick = Mathf.Max(0.65f, halfSizeGui * 0.14f * texScale);

            // 斜柄在 Texture2D 坐标系（Y 向上）指向右下 (+x, -y)
            float hStartX = cx + ringR * 0.68f;
            float hStartY = cy - ringR * 0.68f;
            float hEndX = cx + ringR * 1.48f;
            float hEndY = cy - ringR * 1.48f;

            float pad = ringR * 1.7f + halfThick + 2f;
            int minX = Mathf.Clamp(Mathf.FloorToInt(cx - pad), 0, texW - 1);
            int maxX = Mathf.Clamp(Mathf.CeilToInt(cx + pad), 0, texW - 1);
            int minY = Mathf.Clamp(Mathf.FloorToInt(cy - pad), 0, texH - 1);
            int maxY = Mathf.Clamp(Mathf.CeilToInt(cy + pad), 0, texH - 1);

            byte cr = (byte)Mathf.Clamp(Mathf.RoundToInt(color.r * 255f), 0, 255);
            byte cg = (byte)Mathf.Clamp(Mathf.RoundToInt(color.g * 255f), 0, 255);
            byte cb = (byte)Mathf.Clamp(Mathf.RoundToInt(color.b * 255f), 0, 255);

            for (int py = minY; py <= maxY; py++)
            {
                float fy = py + 0.5f;
                int rowOffset = py * texW;
                for (int px = minX; px <= maxX; px++)
                {
                    float fx = px + 0.5f;
                    float dx = fx - cx;
                    float dy = fy - cy;
                    float dRing = Mathf.Abs((float)Math.Sqrt(dx * dx + dy * dy) - ringR);
                    float dHandle = DistanceToSegment(fx, fy, hStartX, hStartY, hEndX, hEndY);
                    float d = Mathf.Min(dRing, dHandle);
                    float cov = Mathf.Clamp01(0.5f - (d - halfThick));
                    if (cov <= 0.002f) continue;
                    BlendPixelOver(ref pixels[rowOffset + px], cr, cg, cb, (byte)Mathf.Clamp(Mathf.RoundToInt(cov * color.a * 255f), 0, 255));
                }
            }
        }

        private static void GetChromeColors(ChromeItemKind kind, RuntimeHudTone tone, out Color fill, out Color border, out float bwMult)
        {
            bwMult = 1f;
            switch (kind)
            {
                case ChromeItemKind.ButtonPrimaryCyan:
                    fill = DebugThemePalette.AccentHover;
                    border = DebugThemePalette.AccentBright;
                    return;
                case ChromeItemKind.ButtonToggledCyan:
                    fill = new Color(0.024f, 0.714f, 0.831f, 0.20f);
                    border = new Color(0.133f, 0.827f, 0.933f, 0.58f);
                    return;
                case ChromeItemKind.ButtonToggledAmber:
                    fill = new Color(0.961f, 0.620f, 0.043f, 0.20f);
                    border = new Color(0.984f, 0.749f, 0.141f, 0.58f);
                    return;
                case ChromeItemKind.ButtonDangerGhost:
                    fill = new Color(0.937f, 0.267f, 0.267f, 0.18f);
                    border = new Color(0.973f, 0.443f, 0.443f, 0.50f);
                    return;
                case ChromeItemKind.InputBox:
                    fill = Hex(0x06, 0x0A, 0x12, 218);
                    border = new Color(1f, 1f, 1f, 0.13f);
                    return;
                case ChromeItemKind.InputFocused:
                    fill = Hex(0x06, 0x0B, 0x14, 232);
                    border = DebugThemePalette.AccentHover;
                    bwMult = 1.25f;
                    return;
                case ChromeItemKind.StatusPillEmerald:
                    fill = new Color(0.063f, 0.725f, 0.506f, 0.18f);
                    border = new Color(0.204f, 0.827f, 0.600f, 0.52f);
                    return;
                case ChromeItemKind.StatusPillAmber:
                    fill = new Color(0.961f, 0.620f, 0.043f, 0.22f);
                    border = new Color(0.984f, 0.749f, 0.141f, 0.65f);
                    return;
                case ChromeItemKind.StatusPillCrimson:
                    fill = new Color(0.937f, 0.267f, 0.267f, 0.24f);
                    border = new Color(0.973f, 0.443f, 0.443f, 0.65f);
                    return;
                case ChromeItemKind.StatusPillNeutral:
                    fill = new Color(1f, 1f, 1f, 0.11f);
                    border = new Color(1f, 1f, 1f, 0.24f);
                    return;
                case ChromeItemKind.PillOff:
                    fill = new Color(1f, 1f, 1f, 0.048f);
                    border = new Color(1f, 1f, 1f, 0.115f);
                    return;
                case ChromeItemKind.PillOn:
                    switch (tone)
                    {
                        case RuntimeHudTone.Cyan:
                            fill = new Color(0.024f, 0.714f, 0.831f, 0.22f);
                            border = new Color(0.133f, 0.827f, 0.933f, 0.65f);
                            return;
                        case RuntimeHudTone.Amber:
                            fill = new Color(0.961f, 0.620f, 0.043f, 0.22f);
                            border = new Color(0.984f, 0.749f, 0.141f, 0.65f);
                            return;
                        case RuntimeHudTone.Crimson:
                            fill = new Color(0.937f, 0.267f, 0.267f, 0.24f);
                            border = new Color(0.973f, 0.443f, 0.443f, 0.65f);
                            return;
                        case RuntimeHudTone.Indigo:
                            fill = new Color(0.506f, 0.549f, 0.973f, 0.20f);
                            border = new Color(0.647f, 0.706f, 0.988f, 0.58f);
                            return;
                        case RuntimeHudTone.Emerald:
                            fill = new Color(0.063f, 0.725f, 0.506f, 0.18f);
                            border = new Color(0.204f, 0.827f, 0.600f, 0.52f);
                            return;
                        default:
                            fill = new Color(1f, 1f, 1f, 0.11f);
                            border = new Color(1f, 1f, 1f, 0.24f);
                            return;
                    }
                case ChromeItemKind.FloatingCapsuleShell:
                    bwMult = 1.2f;
                    if (tone == RuntimeHudTone.Crimson)
                    {
                        fill = new Color(0.06f, 0.09f, 0.15f, 0.91f);
                        border = new Color(0.96f, 0.36f, 0.38f, 0.86f);
                    }
                    else if (tone == RuntimeHudTone.Cyan)
                    {
                        fill = new Color(0.06f, 0.09f, 0.15f, 0.95f);
                        border = DebugThemePalette.AccentHover;
                    }
                    else
                    {
                        fill = new Color(0.06f, 0.09f, 0.15f, 0.91f);
                        border = new Color(0.40f, 0.91f, 0.98f, 0.56f);
                    }
                    return;
                case ChromeItemKind.FloatingStatusDot:
                    bwMult = 0f;
                    border = Color.clear;
                    switch (tone)
                    {
                        case RuntimeHudTone.Emerald: fill = DebugThemePalette.EmeraldText; return;
                        case RuntimeHudTone.Amber: fill = DebugThemePalette.AmberText; return;
                        case RuntimeHudTone.Crimson: fill = DebugThemePalette.DangerText; return;
                        default: fill = DebugThemePalette.TextMuted; return;
                    }
                default:
                    fill = new Color(1f, 1f, 1f, 0.065f);
                    border = new Color(1f, 1f, 1f, 0.125f);
                    return;
            }
        }

        internal static bool HasCapturedScreenBackdrop => sBlurredScreenPixels != null && sBlurredScreenW > 0 && sBlurredScreenH > 0;

        internal static void DisposeFrostedBackdrop(bool immediate = false)
        {
            if (sFrostedPanelTex != null)
            {
                if (!immediate && Application.isPlaying) UnityEngine.Object.Destroy(sFrostedPanelTex);
                else UnityEngine.Object.DestroyImmediate(sFrostedPanelTex);
                sFrostedPanelTex = null;
            }
            sFrostedPanelPixels = null;
            sBlurredScreenPixels = null;
            sBlurredScreenW = 0;
            sBlurredScreenH = 0;
            sFrostedBuiltVersion = -1;
        }

        /// <summary>
        /// 接收一次降采样后的屏幕像素快照并在 CPU 执行 2-Pass 可分离高斯模糊（1/12 分辨率下耗时 < 0.35ms，零 Shader 跨全管线）。
        /// </summary>
        internal static void SetCapturedScreenBackdrop(Color32[] downsampledPixels, int width, int height, bool flipY)
        {
            if (downsampledPixels == null || width < 4 || height < 4 || downsampledPixels.Length < width * height)
            {
                return;
            }

            Color32[] work = new Color32[width * height];
            Color32[] tmp = new Color32[width * height];
            Array.Copy(downsampledPixels, work, width * height);

            // 2 Pass 半径 2 可分离盒式模糊 ≈ 极平滑高斯模糊（等效 1080p 下 ~24px CSS backdrop-filter: blur）
            BlurSeparableBoxPass(work, tmp, width, height, 2);
            BlurSeparableBoxPass(work, tmp, width, height, 2);

            sBlurredScreenPixels = work;
            sBlurredScreenW = width;
            sBlurredScreenH = height;
            sBlurredScreenFlipY = flipY;
            sFrostedPanelVersion++;
        }

        internal static void BlurSeparableBoxPass(Color32[] data, Color32[] scratch, int width, int height, int radius)
        {
            if (data == null || scratch == null || width <= 1 || height <= 1 || radius <= 0) return;

            // 水平 Pass
            for (int y = 0; y < height; y++)
            {
                int row = y * width;
                for (int x = 0; x < width; x++)
                {
                    int rSum = 0, gSum = 0, bSum = 0, cnt = 0;
                    int xMin = Math.Max(0, x - radius);
                    int xMax = Math.Min(width - 1, x + radius);
                    for (int k = xMin; k <= xMax; k++)
                    {
                        Color32 c = data[row + k];
                        rSum += c.r;
                        gSum += c.g;
                        bSum += c.b;
                        cnt++;
                    }
                    scratch[row + x] = new Color32((byte)(rSum / cnt), (byte)(gSum / cnt), (byte)(bSum / cnt), 255);
                }
            }

            // 垂直 Pass
            for (int x = 0; x < width; x++)
            {
                for (int y = 0; y < height; y++)
                {
                    int rSum = 0, gSum = 0, bSum = 0, cnt = 0;
                    int yMin = Math.Max(0, y - radius);
                    int yMax = Math.Min(height - 1, y + radius);
                    for (int k = yMin; k <= yMax; k++)
                    {
                        Color32 c = scratch[k * width + x];
                        rSum += c.r;
                        gSum += c.g;
                        bSum += c.b;
                        cnt++;
                    }
                    data[y * width + x] = new Color32((byte)(rSum / cnt), (byte)(gSum / cnt), (byte)(bSum / cnt), 255);
                }
            }
        }

        /// <summary>
        /// 单 DrawCall 绘制真毛玻璃主浮窗壳体（含高斯模糊背景 + 磨砂暗色玻璃渐变 + 晶粒 + 1px 冰白描边 + 顶部青色高光 + 顶部拖拽把手）。
        /// 未启用或尚未抓帧时平滑回退到轻量 2-DrawCall 半透明磨砂壳。
        /// </summary>
        internal static void DrawFrostedPanelShellWithHandle(
            Rect panelRect,
            float opacity,
            float scale,
            bool enableRealBlur,
            int screenW,
            int screenH)
        {
            if (!IsRepaintEvent) return;
            EnsureReady(scale);

            if (!enableRealBlur || !HasCapturedScreenBackdrop || screenW <= 0 || screenH <= 0)
            {
                DrawGlassPanelShell(panelRect, opacity, scale, compactCorners: false, includeOuterShadows: false);
                return;
            }

            int rx = Mathf.RoundToInt(panelRect.x);
            int ry = Mathf.RoundToInt(panelRect.y);
            int rw = Mathf.RoundToInt(panelRect.width);
            int rh = Mathf.RoundToInt(panelRect.height);
            int opPct = Mathf.RoundToInt(Mathf.Clamp(opacity, 0.58f, 0.98f) * 100f);

            bool needRebuild = sFrostedPanelTex == null
                || sFrostedBuiltVersion != sFrostedPanelVersion
                || sFrostedBuiltKeyX != rx
                || sFrostedBuiltKeyY != ry
                || sFrostedBuiltKeyW != rw
                || sFrostedBuiltKeyH != rh
                || sFrostedBuiltOpacityPct != opPct
                || Mathf.Abs(sFrostedBuiltScale - scale) > 0.02f;

            if (needRebuild)
            {
                // 锁定等比例缩放因子，彻底杜绝竖屏全屏或横屏宽窗下圆角拉成椭圆、上下/左右边框粗细不一致
                float uniformFactor = Mathf.Min(
                    0.45f,
                    Mathf.Min(360f / Mathf.Max(1f, panelRect.width), 480f / Mathf.Max(1f, panelRect.height)));
                int outW = Mathf.Clamp(Mathf.RoundToInt(panelRect.width * uniformFactor), 96, 360);
                int outH = Mathf.Clamp(Mathf.RoundToInt(panelRect.height * uniformFactor), 96, 480);

                if (sFrostedPanelTex == null || sFrostedPanelTex.width != outW || sFrostedPanelTex.height != outH)
                {
                    if (sFrostedPanelTex != null)
                    {
                        if (Application.isPlaying) UnityEngine.Object.Destroy(sFrostedPanelTex);
                        else UnityEngine.Object.DestroyImmediate(sFrostedPanelTex);
                    }
                    sFrostedPanelTex = new Texture2D(outW, outH, TextureFormat.RGBA32, false)
                    {
                        hideFlags = HideFlags.HideAndDontSave,
                        wrapMode = TextureWrapMode.Clamp,
                        filterMode = FilterMode.Bilinear
                    };
                    sFrostedPanelPixels = new Color32[outW * outH];
                }

                BakeFrostedPanelPixels(
                    sFrostedPanelPixels, outW, outH,
                    sBlurredScreenPixels, sBlurredScreenW, sBlurredScreenH, sBlurredScreenFlipY,
                    panelRect, screenW, screenH, opacity, scale);

                sFrostedPanelTex.SetPixels32(sFrostedPanelPixels);
                sFrostedPanelTex.Apply(false, false);
                sFrostedBuiltVersion = sFrostedPanelVersion;
                sFrostedBuiltKeyX = rx;
                sFrostedBuiltKeyY = ry;
                sFrostedBuiltKeyW = rw;
                sFrostedBuiltKeyH = rh;
                sFrostedBuiltOpacityPct = opPct;
                sFrostedBuiltScale = scale;
            }

            // 1. 柔滑模糊玻璃内芯（1 DrawCall）
            GUI.DrawTexture(panelRect, sFrostedPanelTex, ScaleMode.StretchToFill, true);
            // 2. 原生 4x4 MSAA 锐利冰白高光描边 + 顶部青色镜面反光线（不随模糊图降采样拉伸，1080p/2K/4K 边缘 100% 锐利）
            GUI.Box(panelRect, GUIContent.none, sGlassRimOnlyStyle);
            float lineMargin = 20f * scale;
            GUI.DrawTexture(new Rect(panelRect.x + lineMargin, panelRect.y + 1f, Mathf.Max(12f, panelRect.width - lineMargin * 2f), Mathf.Max(1.5f, 1.5f * scale)), sTopCatchLightTex, ScaleMode.StretchToFill, true);
        }

        internal static void BakeFrostedPanelPixels(
            Color32[] dst,
            int outW,
            int outH,
            Color32[] blurredScreen,
            int srcW,
            int srcH,
            bool srcFlipY,
            Rect panelRect,
            int screenW,
            int screenH,
            float opacity,
            float scale)
        {
            float logicalW = Mathf.Max(64f, panelRect.width / Mathf.Max(0.25f, scale));
            float logicalH = Mathf.Max(64f, panelRect.height / Mathf.Max(0.25f, scale));
            float sx = outW / logicalW;
            float sy = outH / logicalH;
            float avgScale = (sx + sy) * 0.5f;

            float halfW = outW * 0.5f;
            float halfH = outH * 0.5f;
            float r = Mathf.Min(17f * avgScale, Mathf.Min(halfW, halfH));
            float bx = halfW - r;
            float by = halfH - r;

            // 76% 透视档透出更多柔和光斑，88% 标准档兼顾质感与文字对比度，95% 实底档保留微弱毛玻璃氛围
            float tintAlpha = Mathf.Clamp(Mathf.Lerp(0.64f, 0.91f, Mathf.Clamp01((opacity - 0.76f) / 0.19f)), 0.58f, 0.94f);
            float invTint = 1f - tintAlpha;
            float invOutW = 1f / Mathf.Max(1, outW);
            float invOutH = 1f / Mathf.Max(1, outH);
            float invScrW = 1f / Mathf.Max(1, screenW);
            float invScrH = 1f / Mathf.Max(1, screenH);

            Color topTint = DebugThemePalette.GlassTopTint;
            Color botTint = DebugThemePalette.GlassBottomTint;

            for (int py = 0; py < outH; py++)
            {
                float vLocal = (py + 0.5f) * invOutH; // 0 = bottom, 1 = top
                float guiY = panelRect.y + (1f - vLocal) * panelRect.height;
                float scrV = Mathf.Clamp01(guiY * invScrH); // 0 = screen top, 1 = screen bottom
                float srcYf = (srcFlipY ? scrV : (1f - scrV)) * (srcH - 1);
                int sy0 = Mathf.Clamp(Mathf.FloorToInt(srcYf), 0, srcH - 1);
                int sy1 = Mathf.Min(srcH - 1, sy0 + 1);
                float fy = srcYf - sy0;

                float dy = Mathf.Abs((py + 0.5f) - halfH) - by;
                float dyPos = dy > 0f ? dy : 0f;
                float dyPosSq = dyPos * dyPos;
                Color glass = Color.Lerp(botTint, topTint, vLocal);
                int dstRow = py * outW;
                int srcRow0 = sy0 * srcW;
                int srcRow1 = sy1 * srcW;

                for (int px = 0; px < outW; px++)
                {
                    float dx = Mathf.Abs((px + 0.5f) - halfW) - bx;
                    float dxPos = dx > 0f ? dx : 0f;
                    float outDist = (dxPos > 0f || dyPos > 0f) ? (float)Math.Sqrt(dxPos * dxPos + dyPosSq) : 0f;
                    float inDist = Mathf.Min(Mathf.Max(dx, dy), 0f);
                    float sdf = outDist + inDist - r;

                    float outerCov = Mathf.Clamp01(0.5f - sdf);
                    if (outerCov <= 0.002f)
                    {
                        dst[dstRow + px] = default;
                        continue;
                    }

                    // 双线性采样高斯模糊背景
                    float uLocal = (px + 0.5f) * invOutW;
                    float guiX = panelRect.x + uLocal * panelRect.width;
                    float srcXf = Mathf.Clamp01(guiX * invScrW) * (srcW - 1);
                    int sx0 = Mathf.Clamp(Mathf.FloorToInt(srcXf), 0, srcW - 1);
                    int sx1 = Mathf.Min(srcW - 1, sx0 + 1);
                    float fx = srcXf - sx0;

                    Color32 c00 = blurredScreen[srcRow0 + sx0];
                    Color32 c10 = blurredScreen[srcRow0 + sx1];
                    Color32 c01 = blurredScreen[srcRow1 + sx0];
                    Color32 c11 = blurredScreen[srcRow1 + sx1];

                    float w00 = (1f - fx) * (1f - fy);
                    float w10 = fx * (1f - fy);
                    float w01 = (1f - fx) * fy;
                    float w11 = fx * fy;

                    float bgR = (c00.r * w00 + c10.r * w10 + c01.r * w01 + c11.r * w11) / 255f;
                    float bgG = (c00.g * w00 + c10.g * w10 + c01.g * w01 + c11.g * w11) / 255f;
                    float bgB = (c00.b * w00 + c10.b * w10 + c01.b * w01 + c11.b * w11) / 255f;

                    // 细腻磨砂微晶粒
                    uint h = (uint)(px * 374761393 + py * 668265263);
                    h = (h ^ (h >> 13)) * 1274126177u;
                    float grain = (((h >> 24) / 255f) - 0.5f) * 0.020f;

                    float fillR = Mathf.Clamp01(bgR * invTint + (glass.r + grain) * tintAlpha);
                    float fillG = Mathf.Clamp01(bgG * invTint + (glass.g + grain) * tintAlpha);
                    float fillB = Mathf.Clamp01(bgB * invTint + (glass.b + grain * 1.1f) * tintAlpha);

                    dst[dstRow + px] = new Color32(
                        (byte)Mathf.RoundToInt(fillR * 255f),
                        (byte)Mathf.RoundToInt(fillG * 255f),
                        (byte)Mathf.RoundToInt(fillB * 255f),
                        (byte)Mathf.RoundToInt(outerCov * 255f));
                }
            }
        }

        internal static void DrawGlassCard(Rect rect, RuntimeHudTone tone = RuntimeHudTone.Neutral, bool selected = false)
        {
            if (!IsRepaintEvent) return;
            int idx = (int)tone;
            GUI.Box(rect, GUIContent.none, selected ? sCardSelectedBoxes[idx] : sCardBoxes[idx]);
        }

        /// <summary>
        /// 面板展开后一次性预热 7 个页签常用中文静态字形，避免首次点击快照/文件/监视/模块/设置时触发 Unity 动态字体图集扩容同步上传卡顿。
        /// </summary>
        internal static void PrewarmViewerUiGlyphs()
        {
            if (UseAsciiLabels) return;
            Font font = sAppliedFont;
            if (font == null)
            {
                try
                {
                    font = GUI.skin != null ? GUI.skin.font : null;
                }
                catch (ArgumentException)
                {
                    // 非 OnGUI 上下文调用（如离线单测）且未指定自定义字体时安全跳过
                    return;
                }
            }
            if (font == null || !font.dynamic) return;

            int bodyPx = BodyStyle != null ? BodyStyle.fontSize : 0;
            int microPx = MicroStyle != null ? MicroStyle.fontSize : 0;
            if (ReferenceEquals(font, sPrewarmedFont) && bodyPx == sPrewarmedBodyPx && microPx == sPrewarmedMicroPx)
            {
                return;
            }

            sPrewarmedFont = font;
            sPrewarmedBodyPx = bodyPx;
            sPrewarmedMicroPx = microPx;

            try
            {
                if (bodyPx > 0)
                {
                    font.RequestCharactersInTexture(PrewarmUiCharsZh, bodyPx, FontStyle.Normal);
                    font.RequestCharactersInTexture(PrewarmUiCharsBoldZh, bodyPx, FontStyle.Bold);
                }
                if (microPx > 0 && microPx != bodyPx)
                {
                    font.RequestCharactersInTexture(PrewarmUiCharsZh, microPx, FontStyle.Normal);
                    font.RequestCharactersInTexture(PrewarmUiCharsBoldZh, microPx, FontStyle.Bold);
                }
            }
            catch
            {
                // 非动态字体或无头环境静默跳过
            }
        }

        /// <summary>
        /// 绘制带内边距且支持自动换行的居中空态提示卡片（窄屏或大字号下自动撑高并缓存高度，稳态 0 CalcTextHeight）。
        /// </summary>
        internal static void DrawEmptyStateCard(Rect minRect, string text, float scale, RuntimeHudTone tone = RuntimeHudTone.Neutral)
        {
            if (!IsRepaintEvent) return;
            float padX = 14f * scale;
            float padY = 10f * scale;
            float textW = Mathf.Max(40f, minRect.width - padX * 2f);
            int widthInt = Mathf.RoundToInt(textW);
            int fontPx = CenterWrapStyle != null ? CenterWrapStyle.fontSize : 0;

            float neededH;
            if (widthInt == sLastEmptyWidthInt && fontPx == sLastEmptyFontPx && string.Equals(text, sLastEmptyText, StringComparison.Ordinal))
            {
                neededH = sLastEmptyNeededH;
            }
            else
            {
                neededH = CalcTextHeight(CenterWrapStyle, text, textW) + padY * 2f;
                sLastEmptyText = text;
                sLastEmptyWidthInt = widthInt;
                sLastEmptyFontPx = fontPx;
                sLastEmptyNeededH = neededH;
            }

            Rect cardRect = new Rect(minRect.x, minRect.y, minRect.width, Mathf.Max(minRect.height, neededH));
            DrawGlassCard(cardRect, tone);
            DrawColoredLabel(
                new Rect(cardRect.x + padX, cardRect.y + padY, textW, Mathf.Max(16f, cardRect.height - padY * 2f)),
                text,
                CenterWrapStyle,
                DebugThemePalette.TextMuted);
        }

        /// <summary>
        /// 绘制自带内缩左色条的日志卡片（卡片底 + 边框 + 3dp 胶囊左色条合为 1 次 GUI.Box，每张可见卡片省 1 DrawCall）。
        /// </summary>
        internal static void DrawAccentedLogCard(Rect rect, RuntimeHudTone severityTone, bool selected = false)
        {
            if (!IsRepaintEvent) return;
            int idx = (int)severityTone;
            GUI.Box(rect, GUIContent.none, selected ? sLogCardSelectedBoxes[idx] : sLogCardBoxes[idx]);
        }

        /// <summary>
        /// 导航页签背景：仅激活态绘制青色发光玻璃胶囊；未激活态完全透明无边框（悬停时浮现柔和微亮），还原效果图清爽呼吸感。
        /// </summary>
        internal static void DrawNavTabBackground(Rect rect, bool active)
        {
            if (!IsRepaintEvent) return;
            if (active)
            {
                GUI.Box(rect, GUIContent.none, sButtonBoxes[(int)RuntimeHudButtonStyle.ToggledCyan]);
            }
            else if (Event.current != null && rect.Contains(Event.current.mousePosition))
            {
                GUI.Box(rect, GUIContent.none, sTabHoverBoxStyle);
            }
        }

        internal static void DrawCodeWell(Rect rect)
        {
            if (!IsRepaintEvent) return;
            GUI.Box(rect, GUIContent.none, sCodeWellBoxStyle);
        }

        /// <summary>
        /// 底部详情抽屉卡片：深邃近黑玻璃底 + 极细 1px 柔和青色边框（与效果图底部详情区 1:1 一致）。
        /// </summary>
        internal static void DrawDetailDrawerCard(Rect rect)
        {
            if (!IsRepaintEvent) return;
            GUI.Box(rect, GUIContent.none, sDetailDrawerBoxStyle);
        }

        /// <summary>
        /// 紧凑圆角复制按钮（6dp 小圆角，高度约 20~22dp，与效果图「复制」按钮完全一致）。
        /// </summary>
        internal static bool DrawCompactCyanButton(Rect rect, string text, bool softToggled, float scale)
        {
            if (IsRepaintEvent)
            {
                bool hovered = Event.current != null && rect.Contains(Event.current.mousePosition);
                Color prev = GUI.color;
                if (hovered) GUI.color = new Color(1.10f, 1.12f, 1.16f, 1f);
                GUI.Box(rect, GUIContent.none, softToggled ? sCompactToggledCyanBtnStyle : sCompactPrimaryBtnStyle);
                GUI.color = prev;

                Color fg = softToggled ? DebugThemePalette.AccentBright : Hex(0x06, 0x10, 0x18);
                DrawColoredLabel(rect, text, CenterMicroStyle, fg);
            }
            return GUI.Button(rect, GUIContent.none, GUIStyle.none);
        }

        /// <summary>
        /// 无边框极简关闭图标按钮（常态柔和银灰，悬停纯白，零多余方框）。
        /// </summary>
        internal static bool DrawIconOnlyCloseButton(Rect rect, float scale)
        {
            if (IsRepaintEvent)
            {
                bool hovered = Event.current != null && rect.Contains(Event.current.mousePosition);
                float sz = 10.5f * scale;
                DebugVectorIconLibrary.DrawIcon(
                    new Rect(rect.x + (rect.width - sz) * 0.5f, rect.y + (rect.height - sz) * 0.5f, sz, sz),
                    DebugIconId.Close,
                    hovered ? DebugThemePalette.TextPrimary : DebugThemePalette.TextMuted);
            }
            return GUI.Button(rect, GUIContent.none, GUIStyle.none);
        }

        /// <summary>
        /// 内缩圆角胶囊式左侧严重度色条（距左 8dp、距上下 8dp、3dp 宽，两端完整半圆）。
        /// </summary>
        internal static void DrawInsetLeftAccentBar(Rect cardRect, Color color, float scale)
        {
            if (!IsRepaintEvent) return;
            float padX = 8f * scale;
            float padY = Mathf.Min(cardRect.height * 0.22f, 8f * scale);
            float w = Mathf.Max(2.5f, 3f * scale);
            float h = Mathf.Max(8f, cardRect.height - padY * 2f);
            Color prev = GUI.color;
            GUI.color = color;
            GUI.Box(new Rect(cardRect.x + padX, cardRect.y + padY, w, h), GUIContent.none, sMicroPillStyle);
            GUI.color = prev;
        }

        internal static void DrawDot(Rect rect, Color color)
        {
            if (!IsRepaintEvent) return;
            Color prev = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(rect, sCircleDotTex, ScaleMode.StretchToFill, true);
            GUI.color = prev;
        }

        /// <summary>
        /// 卡片内无硬边框的柔和圆角微徽章（[INF]、[WRN]、[ERR]、[Network]）。
        /// </summary>
        internal static void DrawToneBadgeBgOnly(Rect rect, RuntimeHudTone tone)
        {
            if (!IsRepaintEvent) return;
            GUI.Box(rect, GUIContent.none, sBadgeBoxes[(int)tone]);
        }

        internal static void DrawToneBadge(Rect rect, string text, RuntimeHudTone tone)
        {
            if (!IsRepaintEvent) return;
            GUI.Box(rect, GUIContent.none, sBadgeBoxes[(int)tone]);
            DrawColoredLabel(rect, text, CenterMicroStyle, GetToneText(tone));
        }

        /// <summary>
        /// 紧凑全圆角小徽章（16~18dp 高，用于页签未读红点、卡片重复次数 ×14、胶囊告警 !2 ▲2，绝不挤压变形）。
        /// </summary>
        internal static void DrawCapsuleBadgeBgOnly(Rect rect, RuntimeHudTone tone)
        {
            if (!IsRepaintEvent) return;
            GUI.Box(rect, GUIContent.none, sMiniBadgeBoxes[(int)tone]);
        }

        internal static void DrawCapsuleBadge(Rect rect, string text, RuntimeHudTone tone)
        {
            if (!IsRepaintEvent) return;
            GUI.Box(rect, GUIContent.none, sMiniBadgeBoxes[(int)tone]);
            DrawColoredLabel(rect, text, CenterMicroStyle, GetToneText(tone));
        }

        internal static void DrawButtonVisualOnly(Rect rect, string text, RuntimeHudButtonStyle styleKind, float scale, bool hovered, DebugIconId? icon = null)
        {
            if (!IsRepaintEvent) return;
            Color prev = GUI.color;
            if (hovered)
            {
                GUI.color = new Color(1.12f, 1.15f, 1.20f, 1f);
            }
            GUI.Box(rect, GUIContent.none, sButtonBoxes[(int)styleKind]);
            GUI.color = prev;

            Color fg;
            switch (styleKind)
            {
                case RuntimeHudButtonStyle.PrimaryCyan: fg = Hex(0x06, 0x10, 0x18); break;
                case RuntimeHudButtonStyle.ToggledCyan: fg = DebugThemePalette.AccentBright; break;
                case RuntimeHudButtonStyle.ToggledAmber: fg = DebugThemePalette.AmberText; break;
                case RuntimeHudButtonStyle.DangerGhost: fg = DebugThemePalette.DangerText; break;
                default: fg = DebugThemePalette.TextPrimary; break;
            }

            bool hasText = !string.IsNullOrEmpty(text);
            float iconSz = 13.5f * scale;
            GUIStyle lbl = styleKind == RuntimeHudButtonStyle.PrimaryCyan ? CenterBoldStyle : CenterNormalStyle;

            if (icon.HasValue && !hasText)
            {
                DebugVectorIconLibrary.DrawIcon(
                    new Rect(rect.x + (rect.width - iconSz) * 0.5f, rect.y + (rect.height - iconSz) * 0.5f, iconSz, iconSz),
                    icon.Value,
                    fg);
            }
            else if (icon.HasValue && hasText)
            {
                float textW = CalcTextWidth(lbl, text);
                float gap = 4f * scale;
                float totalW = iconSz + gap + textW;
                float startX = rect.x + Mathf.Max(5f * scale, (rect.width - totalW) * 0.5f);
                DebugVectorIconLibrary.DrawIcon(new Rect(startX, rect.y + (rect.height - iconSz) * 0.5f, iconSz, iconSz), icon.Value, fg);
                DrawColoredLabel(new Rect(startX + iconSz + gap, rect.y, Mathf.Max(4f, rect.xMax - (startX + iconSz + gap) - 4f * scale), rect.height), text, lbl, fg);
            }
            else if (hasText)
            {
                DrawColoredLabel(rect, text, lbl, fg);
            }
        }

        internal static float MeasurePillWidth(string text, bool hasDot, float scale)
        {
            float tw = CalcTextWidth(CenterMicroStyle, text ?? string.Empty);
            return tw + (hasDot ? 22f * scale : 18f * scale);
        }

        internal static bool DrawPreformattedPillLabelAndHit(Rect rect, string richText, RuntimeHudTone tone, bool active)
        {
            if (IsRepaintEvent)
            {
                DrawColoredLabel(rect, richText, RichMicroBoldStyle, active ? GetToneText(tone) : DebugThemePalette.TextSecondary);
            }
            return GUI.Button(rect, GUIContent.none, GUIStyle.none);
        }

        internal static bool DrawPreformattedFilterPill(Rect rect, string richText, RuntimeHudTone tone, bool active)
        {
            if (IsRepaintEvent)
            {
                bool hovered = Event.current != null && rect.Contains(Event.current.mousePosition);
                Color prev = GUI.color;
                if (hovered && !active) GUI.color = new Color(1.15f, 1.15f, 1.18f, 1f);
                GUI.Box(rect, GUIContent.none, active ? sPillOnBoxes[(int)tone] : sPillOffBoxes[(int)tone]);
                GUI.color = prev;
                DrawColoredLabel(rect, richText, RichMicroBoldStyle, active ? GetToneText(tone) : DebugThemePalette.TextSecondary);
            }
            return GUI.Button(rect, GUIContent.none, GUIStyle.none);
        }

        internal static bool DrawFilterPillLabelAndHit(Rect rect, string text, RuntimeHudTone tone, bool active, bool showDot)
        {
            if (IsRepaintEvent)
            {
                if (showDot)
                {
                    string dotHex = GetToneHex(tone);
                    string rich = active
                        ? "<color=" + dotHex + ">•</color> " + (text ?? string.Empty)
                        : "<color=" + dotHex + "B8>•</color> " + (text ?? string.Empty);
                    DrawColoredLabel(rect, rich, RichMicroBoldStyle, active ? GetToneText(tone) : DebugThemePalette.TextSecondary);
                }
                else
                {
                    DrawColoredLabel(rect, text, CenterMicroStyle, active ? GetToneText(tone) : DebugThemePalette.TextSecondary);
                }
            }

            return GUI.Button(rect, GUIContent.none, GUIStyle.none);
        }

        internal static bool DrawButtonContentAndHit(Rect rect, string text, RuntimeHudButtonStyle styleKind, float scale, DebugIconId? icon = null)
        {
            if (IsRepaintEvent)
            {
                Color fg;
                switch (styleKind)
                {
                    case RuntimeHudButtonStyle.PrimaryCyan: fg = Hex(0x06, 0x10, 0x18); break;
                    case RuntimeHudButtonStyle.ToggledCyan: fg = DebugThemePalette.AccentBright; break;
                    case RuntimeHudButtonStyle.ToggledAmber: fg = DebugThemePalette.AmberText; break;
                    case RuntimeHudButtonStyle.DangerGhost: fg = DebugThemePalette.DangerText; break;
                    default: fg = DebugThemePalette.TextPrimary; break;
                }

                bool hasText = !string.IsNullOrEmpty(text);
                float iconSz = 13.5f * scale;
                GUIStyle lbl = styleKind == RuntimeHudButtonStyle.PrimaryCyan ? CenterBoldStyle : CenterNormalStyle;

                if (icon.HasValue && !hasText)
                {
                    DebugVectorIconLibrary.DrawIcon(
                        new Rect(rect.x + (rect.width - iconSz) * 0.5f, rect.y + (rect.height - iconSz) * 0.5f, iconSz, iconSz),
                        icon.Value,
                        fg);
                }
                else if (icon.HasValue && hasText)
                {
                    float textW = CalcTextWidth(lbl, text);
                    float gap = 4f * scale;
                    float totalW = iconSz + gap + textW;
                    float startX = rect.x + Mathf.Max(5f * scale, (rect.width - totalW) * 0.5f);
                    DebugVectorIconLibrary.DrawIcon(new Rect(startX, rect.y + (rect.height - iconSz) * 0.5f, iconSz, iconSz), icon.Value, fg);
                    DrawColoredLabel(new Rect(startX + iconSz + gap, rect.y, Mathf.Max(4f, rect.xMax - (startX + iconSz + gap) - 4f * scale), rect.height), text, lbl, fg);
                }
                else if (hasText)
                {
                    DrawColoredLabel(rect, text, lbl, fg);
                }
            }

            return GUI.Button(rect, GUIContent.none, GUIStyle.none);
        }

        internal static string DrawSearchFieldInputOnly(Rect rect, string value, string controlName, string placeholder, float scale, out bool cleared)
        {
            cleared = false;
            bool hasVal = !string.IsNullOrEmpty(value);
            float clearW = hasVal ? 24f * scale : 0f;
            Rect inputRect = new Rect(rect.x + 28f * scale, rect.y, Mathf.Max(20f, rect.width - 32f * scale - clearW), rect.height);

            if (!string.IsNullOrEmpty(controlName))
            {
                GUI.SetNextControlName(controlName);
            }

            Color prevCursor = GUI.skin.settings.cursorColor;
            Color prevSel = GUI.skin.settings.selectionColor;
            GUI.skin.settings.cursorColor = DebugThemePalette.AccentHover;
            GUI.skin.settings.selectionColor = new Color(0.024f, 0.714f, 0.831f, 0.38f);

            string safe = value ?? string.Empty;
            string updated = GUI.TextField(inputRect, safe, TransparentInputStyle);

            GUI.skin.settings.cursorColor = prevCursor;
            GUI.skin.settings.selectionColor = prevSel;

            if (string.IsNullOrEmpty(updated) && !string.IsNullOrEmpty(placeholder))
            {
                DrawColoredLabel(inputRect, placeholder, MutedStyle, DebugThemePalette.TextMuted);
            }

            if (hasVal)
            {
                Rect clrRect = new Rect(rect.xMax - clearW - 2f * scale, rect.y + 2f, clearW, rect.height - 4f);
                if (IsRepaintEvent)
                {
                    float xSz = 11f * scale;
                    DebugVectorIconLibrary.DrawIcon(
                        new Rect(clrRect.x + (clrRect.width - xSz) * 0.5f, clrRect.y + (clrRect.height - xSz) * 0.5f, xSz, xSz),
                        DebugIconId.Close,
                        DebugThemePalette.TextSecondary);
                }
                if (GUI.Button(clrRect, GUIContent.none, GUIStyle.none))
                {
                    cleared = true;
                    updated = string.Empty;
                    GUI.FocusControl(null);
                }
            }

            return updated;
        }

        internal static bool DrawFilterPill(Rect rect, string text, RuntimeHudTone tone, bool active, bool showDot, float scale)
        {
            if (IsRepaintEvent)
            {
                bool hovered = Event.current != null && rect.Contains(Event.current.mousePosition);
                Color prev = GUI.color;
                if (hovered && !active) GUI.color = new Color(1.15f, 1.15f, 1.18f, 1f);
                GUI.Box(rect, GUIContent.none, active ? sPillOnBoxes[(int)tone] : sPillOffBoxes[(int)tone]);
                GUI.color = prev;

                if (showDot)
                {
                    // 将语义色圆点以富文本合入同一 Label，5 颗级别胶囊共省 5 DrawCalls
                    string dotHex = GetToneHex(tone);
                    string rich = active
                        ? "<color=" + dotHex + ">•</color> " + (text ?? string.Empty)
                        : "<color=" + dotHex + "B8>•</color> " + (text ?? string.Empty);
                    DrawColoredLabel(rect, rich, RichMicroBoldStyle, active ? GetToneText(tone) : DebugThemePalette.TextSecondary);
                }
                else
                {
                    DrawColoredLabel(rect, text, CenterMicroStyle, active ? GetToneText(tone) : DebugThemePalette.TextSecondary);
                }
            }

            return GUI.Button(rect, GUIContent.none, GUIStyle.none);
        }

        /// <summary>
        /// 绘制动态状态胶囊底框（如顶栏实时 FPS 胶囊），直接复用常驻显存的 4x4 MSAA 九宫贴图，杜绝帧率档位切换触发顶栏整图 CPU 重绘上传。
        /// </summary>
        internal static void DrawStatusPillBackground(Rect rect, RuntimeHudTone tone)
        {
            if (!IsRepaintEvent) return;
            GUI.Box(rect, GUIContent.none, sPillOnBoxes[(int)tone]);
        }

        internal static void DrawStatusPillStatic(Rect rect, string text, RuntimeHudTone tone, Color? dotColor, float scale)
        {
            if (!IsRepaintEvent) return;
            GUI.Box(rect, GUIContent.none, sPillOnBoxes[(int)tone]);
            if (dotColor.HasValue)
            {
                float x = rect.x + 8f * scale;
                float dotSz = 6f * scale;
                DrawDot(new Rect(x, rect.y + (rect.height - dotSz) * 0.5f, dotSz, dotSz), dotColor.Value);
                x += dotSz + 5f * scale;
                DrawColoredLabel(new Rect(x, rect.y, Mathf.Max(4f, rect.xMax - x - 6f * scale), rect.height), text, MicroBoldStyle, GetToneText(tone));
            }
            else
            {
                DrawColoredLabel(rect, text, CenterMicroStyle, GetToneText(tone));
            }
        }

        internal static bool DrawButton(Rect rect, string text, RuntimeHudButtonStyle styleKind, float scale, DebugIconId? icon = null)
        {
            if (IsRepaintEvent)
            {
                bool hovered = Event.current != null && rect.Contains(Event.current.mousePosition);
                DrawButtonVisualOnly(rect, text, styleKind, scale, hovered, icon);
            }

            return GUI.Button(rect, GUIContent.none, GUIStyle.none);
        }

        internal static string DrawSearchField(Rect rect, string value, string controlName, string placeholder, float scale, out bool cleared, bool isPassword = false)
        {
            cleared = false;
            if (IsRepaintEvent)
            {
                bool focused = !string.IsNullOrEmpty(controlName) && GUI.GetNameOfFocusedControl() == controlName;
                GUI.Box(rect, GUIContent.none, focused ? sInputFocusedBoxStyle : sInputBoxStyle);

                float iconSz = 13.5f * scale;
                DebugVectorIconLibrary.DrawIcon(
                    new Rect(rect.x + 9f * scale, rect.y + (rect.height - iconSz) * 0.5f, iconSz, iconSz),
                    isPassword ? DebugIconId.Shield : DebugIconId.Search,
                    focused ? DebugThemePalette.AccentHover : new Color(0.133f, 0.827f, 0.933f, 0.72f));
            }

            bool hasVal = !string.IsNullOrEmpty(value);
            float clearW = hasVal ? 24f * scale : 0f;
            Rect inputRect = new Rect(rect.x + 28f * scale, rect.y, Mathf.Max(20f, rect.width - 32f * scale - clearW), rect.height);

            if (!string.IsNullOrEmpty(controlName))
            {
                GUI.SetNextControlName(controlName);
            }

            Color prevCursor = GUI.skin.settings.cursorColor;
            Color prevSel = GUI.skin.settings.selectionColor;
            GUI.skin.settings.cursorColor = DebugThemePalette.AccentHover;
            GUI.skin.settings.selectionColor = new Color(0.024f, 0.714f, 0.831f, 0.38f);

            string safe = value ?? string.Empty;
            string updated = isPassword
                ? GUI.PasswordField(inputRect, safe, '*', TransparentInputStyle)
                : GUI.TextField(inputRect, safe, TransparentInputStyle);

            GUI.skin.settings.cursorColor = prevCursor;
            GUI.skin.settings.selectionColor = prevSel;

            if (string.IsNullOrEmpty(updated) && !string.IsNullOrEmpty(placeholder))
            {
                DrawColoredLabel(inputRect, placeholder, MutedStyle, DebugThemePalette.TextMuted);
            }

            if (hasVal)
            {
                Rect clrRect = new Rect(rect.xMax - clearW - 2f * scale, rect.y + 2f, clearW, rect.height - 4f);
                if (IsRepaintEvent)
                {
                    float xSz = 11f * scale;
                    DebugVectorIconLibrary.DrawIcon(
                        new Rect(clrRect.x + (clrRect.width - xSz) * 0.5f, clrRect.y + (clrRect.height - xSz) * 0.5f, xSz, xSz),
                        DebugIconId.Close,
                        DebugThemePalette.TextSecondary);
                }
                if (GUI.Button(clrRect, GUIContent.none, GUIStyle.none))
                {
                    cleared = true;
                    updated = string.Empty;
                    GUI.FocusControl(null);
                }
            }

            return updated;
        }

        internal static void DrawProgressBar(Rect rect, float ratio, Color fillColor)
        {
            if (!IsRepaintEvent) return;
            GUI.Box(rect, GUIContent.none, sBarTrackStyle);
            float clamped = Mathf.Clamp01(ratio);
            if (clamped <= 0.005f) return;

            float fw = Mathf.Max(rect.height, rect.width * clamped);
            Color prev = GUI.color;
            GUI.color = fillColor;
            GUI.Box(new Rect(rect.x, rect.y, Mathf.Min(rect.width, fw), rect.height), GUIContent.none, sBarFillStyle);
            GUI.color = prev;
        }

        /// <summary>
        /// 感知非线性帧耗时映射：放大 4~16.7ms 流畅区间的可视波动幅度，同时保证柱体与 16.7ms/33.3ms 双虚线基准严格对齐。
        /// </summary>
        internal static float MapFrameMsToNormalizedHeight(float ms, float maxMs)
        {
            if (ms <= 0f || maxMs <= 0.001f) return 0f;
            return Mathf.Pow(Mathf.Clamp01(ms / maxMs), 0.60f);
        }

        /// <summary>
        /// 单 DrawCall 整图烘焙帧耗时趋势图：
        /// 将最近 N 根圆顶粗柱体与 16.7ms/33.3ms 双虚线基准光栅化到复用 Texture2D 中（仅随 4 Hz 采样刷新，稳态帧 0 分配、0 CPU 重绘），
        /// 整张波形仅消耗 1 次 GUI.DrawTexture。
        /// </summary>
        internal static void DrawFrameTimeChart(Rect rect, float[] buffer, float scale, bool showThresholdLabels = true, int maxVisibleBars = 0)
        {
            if (!IsRepaintEvent) return;
            EnsureReady(scale);
            DrawCodeWell(rect);

            float padX = 6f * scale;
            float padY = 5f * scale;
            Rect plot = new Rect(rect.x + padX, rect.y + padY, Mathf.Max(10f, rect.width - padX * 2f), Mathf.Max(10f, rect.height - padY * 2f));

            int visibleBars = maxVisibleBars > 0
                ? Mathf.Clamp(maxVisibleBars, 12, PerformanceMetricsCalculator.TrendHistoryCapacity)
                : (showThresholdLabels ? DetailedChartVisibleBars : CompactChartVisibleBars);
            int slotIdx = showThresholdLabels ? 1 : 0;

            int trendVersion = PerformanceMonitorService.TrendVersion;
            ref BakedChartSlot slot = ref sChartSlots[slotIdx];
            if (slot.Texture == null || slot.RenderedVersion != trendVersion || slot.RenderedBars != visibleBars)
            {
                if (slot.Texture == null)
                {
                    slot.Texture = new Texture2D(FrameChartTexWidth, FrameChartTexHeight, TextureFormat.RGBA32, false)
                    {
                        hideFlags = HideFlags.HideAndDontSave,
                        wrapMode = TextureWrapMode.Clamp,
                        filterMode = FilterMode.Bilinear
                    };
                }

                if (slot.Pixels == null || slot.Pixels.Length != FrameChartTexWidth * FrameChartTexHeight)
                {
                    slot.Pixels = new Color32[FrameChartTexWidth * FrameChartTexHeight];
                }

                int count = PerformanceMonitorService.CopyTrendHistory(buffer);
                RasterizeFrameTimeChartPixels(buffer, count, FrameChartTexWidth, FrameChartTexHeight, slot.Pixels, out slot.MaxMs, visibleBars);
                slot.Texture.SetPixels32(slot.Pixels);
                slot.Texture.Apply(false, false);
                slot.RenderedVersion = trendVersion;
                slot.RenderedBars = visibleBars;
            }

            GUI.DrawTexture(plot, slot.Texture, ScaleMode.StretchToFill, true);

            if (showThresholdLabels)
            {
                DrawThresholdTagLabel(plot, MapFrameMsToNormalizedHeight(16.7f, slot.MaxMs), "16.7ms · 60fps", DebugThemePalette.AccentBright, scale);
                DrawThresholdTagLabel(plot, MapFrameMsToNormalizedHeight(33.3f, slot.MaxMs), "33.3ms · 30fps", DebugThemePalette.AmberText, scale);
            }
        }

        internal static void RasterizeFrameTimeChartPixels(
            float[] samples,
            int count,
            int width,
            int height,
            Color32[] pixels,
            out float maxMs,
            int maxVisibleBars = CompactChartVisibleBars)
        {
            Array.Clear(pixels, 0, pixels.Length);

            int safeCount = samples != null ? Mathf.Clamp(count, 0, samples.Length) : 0;
            int visibleCap = Mathf.Clamp(maxVisibleBars, 12, PerformanceMetricsCalculator.TrendHistoryCapacity);
            int drawCount = Mathf.Min(safeCount, visibleCap);
            int startIdx = safeCount - drawCount;

            maxMs = 40f;
            for (int i = 0; i < drawCount; i++)
            {
                float v = samples[startIdx + i];
                if (v > maxMs) maxMs = v;
            }
            maxMs = Mathf.Min(maxMs * 1.06f, 120f);

            // 先绘双虚线参考线，再在前景叠绘饱满圆顶柱体（高亮卡顿柱能自然跃过参考线，层次更清晰）
            RasterizeFrameTimeChartRegion(samples, count, width, height, 0, 0, width, height, pixels, out maxMs, maxVisibleBars);
        }

        /// <summary>
        /// 将最近 N 根圆顶粗柱体与双虚线参考线直接光栅化到目标像素缓冲的任意子区域（供整卡合成纹理单 DrawCall 复用）。
        /// subY 为 Texture2D 坐标系（0 在底部）下的子区域底边。
        /// </summary>
        internal static void RasterizeFrameTimeChartRegion(
            float[] samples,
            int count,
            int texWidth,
            int texHeight,
            int subX,
            int subY,
            int subW,
            int subH,
            Color32[] pixels,
            out float maxMs,
            int maxVisibleBars = CompactChartVisibleBars)
        {
            int safeCount = samples != null ? Mathf.Clamp(count, 0, samples.Length) : 0;
            int visibleCap = Mathf.Clamp(maxVisibleBars, 12, PerformanceMetricsCalculator.TrendHistoryCapacity);
            int drawCount = Mathf.Min(safeCount, visibleCap);
            int startIdx = safeCount - drawCount;

            maxMs = 40f;
            for (int i = 0; i < drawCount; i++)
            {
                float v = samples[startIdx + i];
                if (v > maxMs) maxMs = v;
            }
            maxMs = Mathf.Min(maxMs * 1.06f, 120f);

            if (subW <= 2 || subH <= 4 || texWidth <= 0 || texHeight <= 0)
            {
                return;
            }

            RasterizeDashedLineInRegion(pixels, texWidth, texHeight, subX, subY, subW, subH, MapFrameMsToNormalizedHeight(16.7f, maxMs), new Color32(34, 211, 238, 138));
            RasterizeDashedLineInRegion(pixels, texWidth, texHeight, subX, subY, subW, subH, MapFrameMsToNormalizedHeight(33.3f, maxMs), new Color32(245, 158, 11, 152));

            if (drawCount <= 0)
            {
                return;
            }

            int offset = visibleCap - drawCount;
            float slotSpan = (float)subW / visibleCap;

            for (int i = 0; i < drawCount; i++)
            {
                float v = samples[startIdx + i];
                float normH = MapFrameMsToNormalizedHeight(v, maxMs);
                int barH = Mathf.Clamp(Mathf.RoundToInt(normH * (subH - 3)), 6, subH - 2);

                byte baseR, baseG, baseB;
                if (v > 33.3f)
                {
                    baseR = 244; baseG = 67; baseB = 74;
                }
                else if (v > 16.7f)
                {
                    baseR = 245; baseG = 158; baseB = 11;
                }
                else
                {
                    baseR = 34; baseG = 211; baseB = 238;
                }

                int lx0 = Mathf.Clamp(Mathf.FloorToInt((offset + i) * slotSpan), 0, subW - 1);
                int lxNext = Mathf.Clamp(Mathf.FloorToInt((offset + i + 1) * slotSpan), lx0 + 1, subW);
                int gapPx = (lxNext - lx0) >= 8 ? 3 : ((lxNext - lx0) >= 5 ? 2 : 1);
                int lx1 = Mathf.Max(lx0 + 1, lxNext - gapPx);
                int barW = lx1 - lx0;
                bool roundTop = barW >= 4 && barH >= 5;

                for (int ly = 0; ly < barH; ly++)
                {
                    int py = subY + ly;
                    if (py < 0 || py >= texHeight) continue;

                    float grad = barH > 1 ? (0.72f + 0.28f * ((float)ly / (barH - 1))) : 1f;
                    byte cr = (byte)Mathf.Clamp(Mathf.RoundToInt(baseR * grad), 0, 255);
                    byte cg = (byte)Mathf.Clamp(Mathf.RoundToInt(baseG * grad), 0, 255);
                    byte cb = (byte)Mathf.Clamp(Mathf.RoundToInt(baseB * grad), 0, 255);
                    int rowOffset = py * texWidth;
                    bool isTopRow = roundTop && ly == barH - 1;
                    bool isSubTopRow = roundTop && barW >= 6 && ly == barH - 2;

                    for (int lx = lx0; lx < lx1; lx++)
                    {
                        int px = subX + lx;
                        if (px < 0 || px >= texWidth) continue;

                        bool isOuterCorner = lx == lx0 || lx == lx1 - 1;
                        if (isTopRow && isOuterCorner)
                        {
                            BlendPixelOver(ref pixels[rowOffset + px], cr, cg, cb, 72);
                        }
                        else if (isSubTopRow && isOuterCorner)
                        {
                            BlendPixelOver(ref pixels[rowOffset + px], cr, cg, cb, 218);
                        }
                        else
                        {
                            pixels[rowOffset + px] = new Color32(cr, cg, cb, 255);
                        }
                    }
                }
            }
        }

        private static void RasterizeDashedLineInRegion(
            Color32[] pixels,
            int texWidth,
            int texHeight,
            int subX,
            int subY,
            int subW,
            int subH,
            float normalizedFromBottom,
            Color32 lineColor)
        {
            if (normalizedFromBottom <= 0.05f || normalizedFromBottom >= 0.96f || subW <= 0 || subH <= 0)
            {
                return;
            }

            int py = subY + Mathf.Clamp(Mathf.RoundToInt(normalizedFromBottom * (subH - 1)), 0, subH - 1);
            if (py < 0 || py >= texHeight) return;

            int rowOffset = py * texWidth;
            for (int lx = 0; lx < subW; lx++)
            {
                if ((lx % 11) >= 6) continue;
                int px = subX + lx;
                if (px < 0 || px >= texWidth) continue;
                BlendPixelOver(ref pixels[rowOffset + px], lineColor.r, lineColor.g, lineColor.b, lineColor.a);
            }
        }

        // ==================== 单贴图合成光栅化原语（整张 HUD 壳体/卡片/图标合为 1 DrawCall） ====================

        internal static void BlendPixelOver(ref Color32 dst, byte sr, byte sg, byte sb, byte sa)
        {
            if (sa == 0) return;
            if (sa == 255 || dst.a == 0)
            {
                dst = new Color32(sr, sg, sb, sa);
                return;
            }

            float fa = sa / 255f;
            float da = dst.a / 255f;
            float outA = fa + da * (1f - fa);
            if (outA <= 0.0001f)
            {
                dst = default;
                return;
            }

            float invOut = 1f / outA;
            float dstFactor = da * (1f - fa);
            dst = new Color32(
                (byte)Mathf.Clamp(Mathf.RoundToInt((sr * fa + dst.r * dstFactor) * invOut), 0, 255),
                (byte)Mathf.Clamp(Mathf.RoundToInt((sg * fa + dst.g * dstFactor) * invOut), 0, 255),
                (byte)Mathf.Clamp(Mathf.RoundToInt((sb * fa + dst.b * dstFactor) * invOut), 0, 255),
                (byte)Mathf.Clamp(Mathf.RoundToInt(outA * 255f), 0, 255));
        }

        internal static void BlitRoundedRectGui(
            Color32[] pixels,
            int texW,
            int texH,
            float texScale,
            float gx,
            float gy,
            float gw,
            float gh,
            float cornerRadiusDp,
            Color fillTop,
            Color fillBottom,
            Color border,
            float borderWidthDp,
            bool frostedGrain = false,
            bool topLitRim = false)
        {
            float x0 = gx * texScale;
            float x1 = (gx + gw) * texScale;
            float y1 = texH - gy * texScale;
            float y0 = texH - (gy + gh) * texScale;
            float r = cornerRadiusDp * texScale;
            float bw = borderWidthDp > 0f ? Mathf.Max(1f, borderWidthDp * texScale) : 0f;

            float halfW = (x1 - x0) * 0.5f;
            float halfH = (y1 - y0) * 0.5f;
            if (halfW <= 0.5f || halfH <= 0.5f) return;

            float cx = (x0 + x1) * 0.5f;
            float cy = (y0 + y1) * 0.5f;
            float clampedR = Mathf.Min(r, Mathf.Min(halfW, halfH));
            float bx = halfW - clampedR;
            float by = halfH - clampedR;
            float invH = 1f / Mathf.Max(1f, y1 - y0);

            int minX = Mathf.Clamp(Mathf.FloorToInt(x0) - 1, 0, texW - 1);
            int maxX = Mathf.Clamp(Mathf.CeilToInt(x1) + 1, 0, texW - 1);
            int minY = Mathf.Clamp(Mathf.FloorToInt(y0) - 1, 0, texH - 1);
            int maxY = Mathf.Clamp(Mathf.CeilToInt(y1) + 1, 0, texH - 1);

            for (int py = minY; py <= maxY; py++)
            {
                float t = Mathf.Clamp01((py + 0.5f - y0) * invH);
                float dy = Mathf.Abs((py + 0.5f) - cy) - by;
                float dyPos = dy > 0f ? dy : 0f;
                float dyPosSq = dyPos * dyPos;
                Color rowFill = Color.Lerp(fillBottom, fillTop, t);
                float rimMult = topLitRim ? Mathf.Lerp(0.78f, 1.26f, t) : 1f;
                int rowOffset = py * texW;

                for (int px = minX; px <= maxX; px++)
                {
                    float dx = Mathf.Abs((px + 0.5f) - cx) - bx;
                    float dxPos = dx > 0f ? dx : 0f;
                    float outDist = (dxPos > 0f || dyPos > 0f) ? (float)Math.Sqrt(dxPos * dxPos + dyPosSq) : 0f;
                    float inDist = Mathf.Min(Mathf.Max(dx, dy), 0f);
                    float sdf = outDist + inDist - clampedR;

                    float outerCov = Mathf.Clamp01(0.5f - sdf);
                    if (outerCov <= 0.002f) continue;

                    float fillCov = bw <= 0.01f ? outerCov : Mathf.Clamp01(0.5f - (sdf + bw));
                    float borderCov = Mathf.Clamp01(outerCov - fillCov);

                    float fr = rowFill.r;
                    float fg = rowFill.g;
                    float fb = rowFill.b;
                    if (frostedGrain && fillCov > 0.01f)
                    {
                        uint h = (uint)(px * 374761393 + py * 668265263);
                        h = (h ^ (h >> 13)) * 1274126177u;
                        float grain = (((h >> 24) / 255f) - 0.5f) * 0.020f;
                        fr = Mathf.Clamp01(fr + grain);
                        fg = Mathf.Clamp01(fg + grain);
                        fb = Mathf.Clamp01(fb + grain * 1.1f);
                    }

                    float fillA = rowFill.a * fillCov;
                    float borderA = Mathf.Clamp01(border.a * rimMult) * borderCov;
                    float totalA = fillA + borderA;
                    if (totalA <= 0.002f) continue;

                    float invA = 1f / totalA;
                    byte cr = (byte)Mathf.Clamp(Mathf.RoundToInt((fr * fillA + border.r * borderA) * invA * 255f), 0, 255);
                    byte cg = (byte)Mathf.Clamp(Mathf.RoundToInt((fg * fillA + border.g * borderA) * invA * 255f), 0, 255);
                    byte cb = (byte)Mathf.Clamp(Mathf.RoundToInt((fb * fillA + border.b * borderA) * invA * 255f), 0, 255);
                    byte ca = (byte)Mathf.Clamp(Mathf.RoundToInt(Mathf.Clamp01(totalA) * 255f), 0, 255);
                    BlendPixelOver(ref pixels[rowOffset + px], cr, cg, cb, ca);
                }
            }
        }

        internal static void BlitTopCatchLightGui(
            Color32[] pixels,
            int texW,
            int texH,
            float texScale,
            float gx,
            float gy,
            float gw,
            float gh,
            Color tint,
            float peakAlpha)
        {
            int x0 = Mathf.Clamp(Mathf.FloorToInt(gx * texScale), 0, texW - 1);
            int x1 = Mathf.Clamp(Mathf.CeilToInt((gx + gw) * texScale), x0 + 1, texW);
            int y1 = Mathf.Clamp(Mathf.CeilToInt(texH - gy * texScale), 1, texH);
            int y0 = Mathf.Clamp(Mathf.FloorToInt(texH - (gy + gh) * texScale), 0, y1 - 1);
            float span = Mathf.Max(1f, x1 - x0);
            byte cr = (byte)Mathf.Clamp(Mathf.RoundToInt(tint.r * 255f), 0, 255);
            byte cg = (byte)Mathf.Clamp(Mathf.RoundToInt(tint.g * 255f), 0, 255);
            byte cb = (byte)Mathf.Clamp(Mathf.RoundToInt(tint.b * 255f), 0, 255);

            for (int py = y0; py < y1; py++)
            {
                int rowOffset = py * texW;
                for (int px = x0; px < x1; px++)
                {
                    float u = (px - x0 + 0.5f) / span;
                    float fade = Mathf.Pow(Mathf.Sin(u * Mathf.PI), 1.35f);
                    byte ca = (byte)Mathf.Clamp(Mathf.RoundToInt(peakAlpha * fade * 255f), 0, 255);
                    BlendPixelOver(ref pixels[rowOffset + px], cr, cg, cb, ca);
                }
            }
        }

        internal static void BlitCircleDotGui(
            Color32[] pixels,
            int texW,
            int texH,
            float texScale,
            float centerGx,
            float centerGy,
            float radiusDp,
            Color color)
        {
            float cx = centerGx * texScale;
            float cy = texH - centerGy * texScale;
            float r = radiusDp * texScale;
            float glowR = r + 2.2f * texScale;

            int minX = Mathf.Clamp(Mathf.FloorToInt(cx - glowR) - 1, 0, texW - 1);
            int maxX = Mathf.Clamp(Mathf.CeilToInt(cx + glowR) + 1, 0, texW - 1);
            int minY = Mathf.Clamp(Mathf.FloorToInt(cy - glowR) - 1, 0, texH - 1);
            int maxY = Mathf.Clamp(Mathf.CeilToInt(cy + glowR) + 1, 0, texH - 1);

            byte cr = (byte)Mathf.Clamp(Mathf.RoundToInt(color.r * 255f), 0, 255);
            byte cg = (byte)Mathf.Clamp(Mathf.RoundToInt(color.g * 255f), 0, 255);
            byte cb = (byte)Mathf.Clamp(Mathf.RoundToInt(color.b * 255f), 0, 255);

            for (int py = minY; py <= maxY; py++)
            {
                float dy = (py + 0.5f) - cy;
                int rowOffset = py * texW;
                for (int px = minX; px <= maxX; px++)
                {
                    float dx = (px + 0.5f) - cx;
                    float dist = (float)Math.Sqrt(dx * dx + dy * dy);
                    float coreCov = Mathf.Clamp01(0.5f - (dist - r));
                    float haloCov = dist < glowR ? Mathf.Clamp01(1f - (dist - r) / Mathf.Max(1f, glowR - r)) * 0.24f : 0f;
                    float a = Mathf.Max(coreCov, haloCov) * color.a;
                    if (a <= 0.002f) continue;
                    BlendPixelOver(ref pixels[rowOffset + px], cr, cg, cb, (byte)Mathf.Clamp(Mathf.RoundToInt(a * 255f), 0, 255));
                }
            }
        }

        internal static void BlitCloseIconGui(
            Color32[] pixels,
            int texW,
            int texH,
            float texScale,
            float centerGx,
            float centerGy,
            float halfSpanDp,
            float thicknessDp,
            Color color)
        {
            float cx = centerGx * texScale;
            float cy = texH - centerGy * texScale;
            float hs = halfSpanDp * texScale;
            float halfThick = Mathf.Max(0.65f, thicknessDp * texScale * 0.5f);
            float pad = hs + halfThick + 2f;

            int minX = Mathf.Clamp(Mathf.FloorToInt(cx - pad), 0, texW - 1);
            int maxX = Mathf.Clamp(Mathf.CeilToInt(cx + pad), 0, texW - 1);
            int minY = Mathf.Clamp(Mathf.FloorToInt(cy - pad), 0, texH - 1);
            int maxY = Mathf.Clamp(Mathf.CeilToInt(cy + pad), 0, texH - 1);

            byte cr = (byte)Mathf.Clamp(Mathf.RoundToInt(color.r * 255f), 0, 255);
            byte cg = (byte)Mathf.Clamp(Mathf.RoundToInt(color.g * 255f), 0, 255);
            byte cb = (byte)Mathf.Clamp(Mathf.RoundToInt(color.b * 255f), 0, 255);

            for (int py = minY; py <= maxY; py++)
            {
                float ly = (py + 0.5f) - cy;
                int rowOffset = py * texW;
                for (int px = minX; px <= maxX; px++)
                {
                    float lx = (px + 0.5f) - cx;
                    float d1 = DistanceToSegment(lx, ly, -hs, -hs, hs, hs);
                    float d2 = DistanceToSegment(lx, ly, -hs, hs, hs, -hs);
                    float d = Mathf.Min(d1, d2);
                    float cov = Mathf.Clamp01(0.5f - (d - halfThick));
                    if (cov <= 0.002f) continue;
                    BlendPixelOver(ref pixels[rowOffset + px], cr, cg, cb, (byte)Mathf.Clamp(Mathf.RoundToInt(cov * color.a * 255f), 0, 255));
                }
            }
        }

        private static float DistanceToSegment(float px, float py, float ax, float ay, float bx, float by)
        {
            float abx = bx - ax;
            float aby = by - ay;
            float lenSq = abx * abx + aby * aby;
            float t = lenSq > 0.0001f ? Mathf.Clamp01(((px - ax) * abx + (py - ay) * aby) / lenSq) : 0f;
            float dx = px - (ax + abx * t);
            float dy = py - (ay + aby * t);
            return (float)Math.Sqrt(dx * dx + dy * dy);
        }

        internal static void DrawColoredLabel(Rect rect, string text, GUIStyle style, Color color)
        {
            if (!IsRepaintEvent) return;
            Color prev = style.normal.textColor;
            style.normal.textColor = color;
            sTempContent.text = text ?? string.Empty;
            sTempContent.image = null;
            sTempContent.tooltip = null;
            GUI.Label(rect, sTempContent, style);
            style.normal.textColor = prev;
        }

        internal static void DrawHorizontalDivider(Rect rect)
        {
            if (!IsRepaintEvent) return;
            DebugThemePalette.DrawSolidRect(rect, new Color(1f, 1f, 1f, 0.085f));
        }

        private static void DrawThresholdTagLabel(Rect plot, float normalizedFromBottom, string label, Color labelColor, float scale)
        {
            if (string.IsNullOrEmpty(label) || normalizedFromBottom <= 0.05f || normalizedFromBottom >= 0.96f)
            {
                return;
            }

            int microPx = MicroStyle.fontSize;
            if (microPx != sCachedThreshFontPx)
            {
                sCachedThreshFontPx = microPx;
                sCachedThresh16W = CalcTextWidth(MicroStyle, "16.7ms · 60fps");
                sCachedThresh33W = CalcTextWidth(MicroStyle, "33.3ms · 30fps");
            }

            float textW = string.Equals(label, "16.7ms · 60fps", StringComparison.Ordinal)
                ? sCachedThresh16W
                : (string.Equals(label, "33.3ms · 30fps", StringComparison.Ordinal) ? sCachedThresh33W : CalcTextWidth(MicroStyle, label));
            float y = plot.yMax - normalizedFromBottom * plot.height;
            float lw = textW + 4f * scale;
            float lh = 14f * scale;
            Rect tagRect = new Rect(plot.xMax - lw - 2f, Mathf.Max(plot.y, y - lh - 1f), lw, lh);
            DrawColoredLabel(tagRect, label, MicroStyle, labelColor);
        }

        // ==================== 按 DPI 分档超采样纹理与样式工厂 ====================

        private static void BuildTexturesAndBoxStyles(float s)
        {
            DisposeScaleDependentTextures();
            sBuiltScaleBucket = s;

            // 1. 通用矢量圆点与渐隐青色高光线
            sCircleDotTex = CreateRoundedTexture(28, 14f, Color.white, Color.clear, 0f);
            sTopCatchLightTex = CreateHorizontalFadeLineTexture(64, DebugThemePalette.AccentBright, 0.48f);

            // 2. 主浮窗大圆角磨砂渐变壳体（随有效 DPI 真实放大圆角半径！）
            int shellR = Mathf.Clamp(Mathf.RoundToInt(17f * s), 14, 38);
            int shellSz = shellR * 2 + 16;
            float shellBorderW = Mathf.Max(1.1f, 1.15f * s);
            sGlassBorderShellTex = CreateRoundedFrostedGlassTexture(shellSz, shellR, DebugThemePalette.GlassTopTint, DebugThemePalette.GlassBottomTint, new Color(1f, 1f, 1f, 0.18f), shellBorderW);
            sGlassShellStyle = CreateBoxStyle(sGlassBorderShellTex, shellR + 2);
            sGlassRimOnlyStyle = CreateBoxStyle(CreateRoundedFrostedGlassTexture(shellSz, shellR, Color.clear, Color.clear, new Color(1f, 1f, 1f, 0.20f), shellBorderW), shellR + 2);

            int smallShellR = Mathf.Clamp(Mathf.RoundToInt(13f * s), 11, 28);
            int smallShellSz = smallShellR * 2 + 12;
            sGlassShellSmallTex = CreateRoundedFrostedGlassTexture(smallShellSz, smallShellR, DebugThemePalette.GlassTopTint, DebugThemePalette.GlassBottomTint, new Color(1f, 1f, 1f, 0.18f), shellBorderW);
            sGlassSmallShellStyle = CreateBoxStyle(sGlassShellSmallTex, smallShellR + 2);

            sShadowTex = CreateRoundedTexture(shellSz, shellR + 2, Color.white, Color.clear, 0f);
            sShadowStyle = CreateBoxStyle(sShadowTex, shellR + 3);

            // 3. 悬浮 FPS 胶囊（底色 + 描边一体化烘焙为单张九宫贴图，保留充足中心拉伸带，零中线接缝且仅 1 DrawCall）
            int capR = Mathf.Clamp(Mathf.FloorToInt(15.5f * s), 13, 35);
            int capSz = capR * 2 + 6;
            float capStroke = Mathf.Max(1.2f, 1.25f * s);
            Color capFill = new Color(0.06f, 0.09f, 0.15f, 0.91f);
            sCapsuleNormalStyle = CreateBoxStyle(CreateRoundedTexture(capSz, capR, capFill, new Color(0.40f, 0.91f, 0.98f, 0.56f), capStroke), capR);
            sCapsuleDragStyle = CreateBoxStyle(CreateRoundedTexture(capSz, capR, new Color(0.06f, 0.09f, 0.15f, 0.95f), DebugThemePalette.AccentHover, capStroke), capR);
            sCapsuleErrorStyle = CreateBoxStyle(CreateRoundedTexture(capSz, capR, capFill, new Color(0.96f, 0.36f, 0.38f, 0.86f), capStroke), capR);

            // 4. 细胶囊（用于拖拽把手 & 卡片内缩左色条）
            int microR = Mathf.Clamp(Mathf.RoundToInt(3f * s), 2, 7);
            int microSz = microR * 2 + 4;
            sMicroPillTex = CreateRoundedTexture(microSz, microR, Color.white, Color.clear, 0f);
            sMicroPillStyle = CreateBoxStyle(sMicroPillTex, microR);

            // 5. 输入框、代码块容器、进度条与未激活 Tab 悬停底
            int btnR = Mathf.Clamp(Mathf.RoundToInt(9f * s), 7, 20);
            int btnSz = btnR * 2 + 6;
            float strokeW = Mathf.Max(1f, 1.05f * s);
            float focusW = Mathf.Max(1.25f, 1.35f * s);

            sInputBoxStyle = CreateBoxStyle(CreateRoundedTexture(btnSz, btnR, Hex(0x06, 0x0A, 0x12, 218), new Color(1f, 1f, 1f, 0.13f), strokeW), btnR + 1);
            sInputFocusedBoxStyle = CreateBoxStyle(CreateRoundedTexture(btnSz, btnR, Hex(0x06, 0x0B, 0x14, 232), DebugThemePalette.AccentHover, focusW), btnR + 1);
            sCodeWellBoxStyle = CreateBoxStyle(CreateRoundedTexture(btnSz, btnR, Hex(0x04, 0x07, 0x0E, 214), new Color(1f, 1f, 1f, 0.08f), strokeW), btnR + 1);
            sTabHoverBoxStyle = CreateBoxStyle(CreateRoundedTexture(btnSz, btnR, new Color(1f, 1f, 1f, 0.06f), Color.clear, 0f), btnR + 1);

            int cmpR = Mathf.Clamp(Mathf.RoundToInt(6f * s), 5, 14);
            int cmpSz = cmpR * 2 + 4;
            sCompactPrimaryBtnStyle = CreateBoxStyle(CreateRoundedTexture(cmpSz, cmpR, DebugThemePalette.AccentHover, Color.clear, 0f), cmpR + 1);
            sCompactToggledCyanBtnStyle = CreateBoxStyle(CreateRoundedTexture(cmpSz, cmpR, new Color(0.024f, 0.714f, 0.831f, 0.22f), new Color(0.133f, 0.827f, 0.933f, 0.55f), strokeW), cmpR + 1);

            int barR = Mathf.Clamp(Mathf.RoundToInt(4f * s), 3, 9);
            int barSz = barR * 2 + 4;
            sBarTrackStyle = CreateBoxStyle(CreateRoundedTexture(barSz, barR, new Color(1f, 1f, 1f, 0.085f), Color.clear, 0f), barR);
            sBarFillStyle = CreateBoxStyle(CreateRoundedTexture(barSz, barR, Color.white, Color.clear, 0f), barR);

            // 6. 6 种语义色：高对比柔和卡片 / 选中态 / 真全圆过滤胶囊 / 无框微徽章
            int cardR = Mathf.Clamp(Mathf.RoundToInt(11f * s), 9, 24);
            int cardSz = cardR * 2 + 6;
            sDetailDrawerBoxStyle = CreateBoxStyle(
                CreateRoundedTexture(cardSz, cardR, Hex(0x06, 0x0A, 0x12, 206), new Color(0.133f, 0.827f, 0.933f, 0.45f), strokeW),
                cardR + 1);
            int pillR = Mathf.Clamp(Mathf.FloorToInt(10.5f * s), 9, 25);
            int pillSz = pillR * 2 + 6;
            int miniR = Mathf.Clamp(Mathf.FloorToInt(6f * s), 5, 14);
            int miniSz = miniR * 2 + 4;
            int badgeR = Mathf.Clamp(Mathf.RoundToInt(5f * s), 4, 12);
            int badgeSz = badgeR * 2 + 4;

            int toneCount = 6;
            sCardBoxes = new GUIStyle[toneCount];
            sCardSelectedBoxes = new GUIStyle[toneCount];
            sLogCardBoxes = new GUIStyle[toneCount];
            sLogCardSelectedBoxes = new GUIStyle[toneCount];
            sPillOffBoxes = new GUIStyle[toneCount];
            sPillOnBoxes = new GUIStyle[toneCount];
            sMiniBadgeBoxes = new GUIStyle[toneCount];
            sBadgeBoxes = new GUIStyle[toneCount];

            Color neutralCardFill = Hex(0x16, 0x20, 0x31, 184);
            Color neutralCardBorder = new Color(1f, 1f, 1f, 0.09f);
            Color neutralSelFill = Hex(0x0D, 0x3D, 0x50, 212);

            BuildToneStyles(RuntimeHudTone.Neutral, cardSz, cardR, pillSz, pillR, miniSz, miniR, badgeSz, badgeR, strokeW, focusW,
                cardFill: neutralCardFill, cardBorder: neutralCardBorder,
                selFill: neutralSelFill, selBorder: DebugThemePalette.AccentHover,
                pillFill: new Color(1f, 1f, 1f, 0.11f), pillBorder: new Color(1f, 1f, 1f, 0.24f),
                badgeFill: new Color(1f, 1f, 1f, 0.09f));

            BuildToneStyles(RuntimeHudTone.Cyan, cardSz, cardR, pillSz, pillR, miniSz, miniR, badgeSz, badgeR, strokeW, focusW,
                cardFill: Hex(0x0B, 0x35, 0x47, 190), cardBorder: new Color(0.133f, 0.827f, 0.933f, 0.34f),
                selFill: Hex(0x0D, 0x44, 0x5A, 220), selBorder: DebugThemePalette.AccentHover,
                pillFill: new Color(0.024f, 0.714f, 0.831f, 0.22f), pillBorder: new Color(0.133f, 0.827f, 0.933f, 0.65f),
                badgeFill: new Color(0.024f, 0.714f, 0.831f, 0.22f));

            Color amberCardFill = Hex(0x3B, 0x29, 0x0F, 188);
            Color amberCardBorder = new Color(0.961f, 0.620f, 0.043f, 0.44f);
            Color amberSelFill = Hex(0x47, 0x33, 0x13, 218);
            BuildToneStyles(RuntimeHudTone.Amber, cardSz, cardR, pillSz, pillR, miniSz, miniR, badgeSz, badgeR, strokeW, focusW,
                cardFill: amberCardFill, cardBorder: amberCardBorder,
                selFill: amberSelFill, selBorder: DebugThemePalette.AccentHover,
                pillFill: new Color(0.961f, 0.620f, 0.043f, 0.22f), pillBorder: new Color(0.984f, 0.749f, 0.141f, 0.65f),
                badgeFill: new Color(0.961f, 0.620f, 0.043f, 0.24f));

            BuildToneStyles(RuntimeHudTone.Emerald, cardSz, cardR, pillSz, pillR, miniSz, miniR, badgeSz, badgeR, strokeW, focusW,
                cardFill: Hex(0x0E, 0x34, 0x2B, 188), cardBorder: new Color(0.204f, 0.827f, 0.600f, 0.38f),
                selFill: Hex(0x11, 0x42, 0x36, 218), selBorder: DebugThemePalette.EmeraldText,
                pillFill: new Color(0.063f, 0.725f, 0.506f, 0.18f), pillBorder: new Color(0.204f, 0.827f, 0.600f, 0.52f),
                badgeFill: new Color(0.063f, 0.725f, 0.506f, 0.22f));

            Color crimsonCardFill = Hex(0x3D, 0x15, 0x1D, 192);
            Color crimsonCardBorder = new Color(0.937f, 0.267f, 0.267f, 0.48f);
            Color crimsonSelFill = Hex(0x4C, 0x1A, 0x24, 222);
            BuildToneStyles(RuntimeHudTone.Crimson, cardSz, cardR, pillSz, pillR, miniSz, miniR, badgeSz, badgeR, strokeW, focusW,
                cardFill: crimsonCardFill, cardBorder: crimsonCardBorder,
                selFill: crimsonSelFill, selBorder: DebugThemePalette.AccentHover,
                pillFill: new Color(0.937f, 0.267f, 0.267f, 0.24f), pillBorder: new Color(0.973f, 0.443f, 0.443f, 0.65f),
                badgeFill: new Color(0.937f, 0.267f, 0.267f, 0.26f));

            BuildToneStyles(RuntimeHudTone.Indigo, cardSz, cardR, pillSz, pillR, miniSz, miniR, badgeSz, badgeR, strokeW, focusW,
                cardFill: Hex(0x1C, 0x22, 0x40, 184), cardBorder: new Color(0.506f, 0.549f, 0.973f, 0.34f),
                selFill: Hex(0x23, 0x2B, 0x52, 214), selBorder: DebugThemePalette.AccentHover,
                pillFill: new Color(0.506f, 0.549f, 0.973f, 0.20f), pillBorder: new Color(0.647f, 0.706f, 0.988f, 0.58f),
                badgeFill: new Color(0.506f, 0.549f, 0.973f, 0.22f));

            // 6b. 烘焙自带左侧 3dp 内缩胶囊色条的日志卡片（单 GUI.Box 替代 卡片 + 色条 = 每张可见卡片少 1 DrawCall）
            BuildAccentedLogCardStyle(RuntimeHudTone.Neutral, s, cardR, strokeW, focusW, neutralCardFill, neutralCardBorder, neutralSelFill, DebugThemePalette.AccentHover, GetToneAccent(RuntimeHudTone.Neutral));
            BuildAccentedLogCardStyle(RuntimeHudTone.Cyan, s, cardR, strokeW, focusW, neutralCardFill, neutralCardBorder, neutralSelFill, DebugThemePalette.AccentHover, GetToneAccent(RuntimeHudTone.Cyan));
            BuildAccentedLogCardStyle(RuntimeHudTone.Indigo, s, cardR, strokeW, focusW, neutralCardFill, neutralCardBorder, neutralSelFill, DebugThemePalette.AccentHover, GetToneAccent(RuntimeHudTone.Indigo));
            BuildAccentedLogCardStyle(RuntimeHudTone.Emerald, s, cardR, strokeW, focusW, neutralCardFill, neutralCardBorder, neutralSelFill, DebugThemePalette.EmeraldText, GetToneAccent(RuntimeHudTone.Emerald));
            BuildAccentedLogCardStyle(RuntimeHudTone.Amber, s, cardR, strokeW, focusW, amberCardFill, amberCardBorder, amberSelFill, DebugThemePalette.AccentHover, GetToneAccent(RuntimeHudTone.Amber));
            BuildAccentedLogCardStyle(RuntimeHudTone.Crimson, s, cardR, strokeW, focusW, crimsonCardFill, crimsonCardBorder, crimsonSelFill, DebugThemePalette.AccentHover, GetToneAccent(RuntimeHudTone.Crimson));

            // 7. 按钮样式（与搜索框统一圆角）
            sButtonBoxes = new GUIStyle[5];
            sButtonBoxes[(int)RuntimeHudButtonStyle.Ghost] = CreateBoxStyle(
                CreateRoundedTexture(btnSz, btnR, new Color(1f, 1f, 1f, 0.065f), new Color(1f, 1f, 1f, 0.125f), strokeW), btnR + 1);
            sButtonBoxes[(int)RuntimeHudButtonStyle.PrimaryCyan] = CreateBoxStyle(
                CreateRoundedTexture(btnSz, btnR, DebugThemePalette.AccentHover, DebugThemePalette.AccentBright, strokeW), btnR + 1);
            sButtonBoxes[(int)RuntimeHudButtonStyle.ToggledCyan] = CreateBoxStyle(
                CreateRoundedTexture(btnSz, btnR, new Color(0.024f, 0.714f, 0.831f, 0.20f), new Color(0.133f, 0.827f, 0.933f, 0.58f), strokeW), btnR + 1);
            sButtonBoxes[(int)RuntimeHudButtonStyle.ToggledAmber] = CreateBoxStyle(
                CreateRoundedTexture(btnSz, btnR, new Color(0.961f, 0.620f, 0.043f, 0.20f), new Color(0.984f, 0.749f, 0.141f, 0.58f), strokeW), btnR + 1);
            sButtonBoxes[(int)RuntimeHudButtonStyle.DangerGhost] = CreateBoxStyle(
                CreateRoundedTexture(btnSz, btnR, new Color(0.937f, 0.267f, 0.267f, 0.18f), new Color(0.973f, 0.443f, 0.443f, 0.50f), strokeW), btnR + 1);

            // 8. 自绘极简暗色细滚动条
            float sbW = Mathf.Clamp(Mathf.Round(6f * s), 5f, 10f);
            Texture2D sbTrackTex = CreateRoundedTexture(12, 4f, new Color(1f, 1f, 1f, 0.025f), Color.clear, 0f);
            Texture2D sbThumbTex = CreateRoundedTexture(12, 5f, new Color(0.20f, 0.82f, 0.94f, 0.34f), Color.clear, 0f);
            Texture2D sbThumbHoverTex = CreateRoundedTexture(12, 5f, new Color(0.20f, 0.82f, 0.94f, 0.60f), Color.clear, 0f);

            VerticalScrollbar = new GUIStyle(GUIStyle.none) { fixedWidth = sbW, border = new RectOffset(3, 3, 3, 3), normal = { background = sbTrackTex } };
            VerticalScrollbarThumb = new GUIStyle(GUIStyle.none) { fixedWidth = sbW, border = new RectOffset(3, 3, 3, 3), normal = { background = sbThumbTex }, hover = { background = sbThumbHoverTex }, active = { background = sbThumbHoverTex } };
            HorizontalScrollbar = new GUIStyle(GUIStyle.none) { fixedHeight = 4f, border = new RectOffset(2, 2, 2, 2), normal = { background = sbTrackTex } };
            HorizontalScrollbarThumb = new GUIStyle(GUIStyle.none) { fixedHeight = 4f, border = new RectOffset(2, 2, 2, 2), normal = { background = sbThumbTex }, hover = { background = sbThumbHoverTex }, active = { background = sbThumbHoverTex } };

            sTexturesReady = true;
        }

        private static void BuildToneStyles(
            RuntimeHudTone tone,
            int cardSz, int cardR,
            int pillSz, int pillR,
            int miniSz, int miniR,
            int badgeSz, int badgeR,
            float strokeW, float focusW,
            Color cardFill, Color cardBorder,
            Color selFill, Color selBorder,
            Color pillFill, Color pillBorder,
            Color badgeFill)
        {
            int idx = (int)tone;
            sCardBoxes[idx] = CreateBoxStyle(CreateRoundedTexture(cardSz, cardR, cardFill, cardBorder, strokeW), cardR + 1);
            sCardSelectedBoxes[idx] = CreateBoxStyle(CreateRoundedTexture(cardSz, cardR, selFill, selBorder, focusW), cardR + 1);
            sPillOffBoxes[idx] = CreateBoxStyle(CreateRoundedTexture(pillSz, pillR, new Color(1f, 1f, 1f, 0.048f), new Color(1f, 1f, 1f, 0.115f), strokeW), pillR);
            sPillOnBoxes[idx] = CreateBoxStyle(CreateRoundedTexture(pillSz, pillR, pillFill, pillBorder, strokeW), pillR);
            sMiniBadgeBoxes[idx] = CreateBoxStyle(CreateRoundedTexture(miniSz, miniR, badgeFill, Color.clear, 0f), miniR);
            sBadgeBoxes[idx] = CreateBoxStyle(CreateRoundedTexture(badgeSz, badgeR, badgeFill, Color.clear, 0f), badgeR + 1);
        }

        private static void BuildAccentedLogCardStyle(
            RuntimeHudTone tone,
            float s,
            int cardR,
            float strokeW,
            float focusW,
            Color fill,
            Color border,
            Color selFill,
            Color selBorder,
            Color barColor)
        {
            float barX = 8f * s;
            float barW = Mathf.Max(2.5f, 3f * s);
            float barPadY = 8f * s;
            int leftBorder = Mathf.Max(cardR + 1, Mathf.CeilToInt(barX + barW + 2f));
            int rightBorder = cardR + 1;
            int vertBorder = Mathf.Max(cardR + 1, Mathf.CeilToInt(barPadY + barW));
            int texW = leftBorder + rightBorder + 6;
            int texH = vertBorder * 2 + 6;

            Texture2D normalTex = CreateAccentedLogCardTexture(texW, texH, cardR, fill, border, strokeW, barColor, barX, barW, barPadY);
            Texture2D selTex = CreateAccentedLogCardTexture(texW, texH, cardR, selFill, selBorder, focusW, barColor, barX, barW, barPadY);

            int idx = (int)tone;
            sLogCardBoxes[idx] = new GUIStyle(GUIStyle.none)
            {
                border = new RectOffset(leftBorder, rightBorder, vertBorder, vertBorder),
                normal = { background = normalTex }
            };
            sLogCardSelectedBoxes[idx] = new GUIStyle(GUIStyle.none)
            {
                border = new RectOffset(leftBorder, rightBorder, vertBorder, vertBorder),
                normal = { background = selTex }
            };
        }

        private static Texture2D CreateAccentedLogCardTexture(
            int texW,
            int texH,
            float radius,
            Color fill,
            Color border,
            float borderW,
            Color barColor,
            float barX,
            float barW,
            float barPadY)
        {
            Texture2D tex = new Texture2D(texW, texH, TextureFormat.RGBA32, false)
            {
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };

            Color32[] pixels = new Color32[texW * texH];
            BlitRoundedRectGui(pixels, texW, texH, 1f, 0f, 0f, texW, texH, radius, fill, fill, border, borderW);
            BlitRoundedRectGui(pixels, texW, texH, 1f, barX, barPadY, barW, Mathf.Max(4f, texH - barPadY * 2f), barW * 0.5f, barColor, barColor, Color.clear, 0f);
            tex.SetPixels32(pixels);
            tex.Apply(false, true);
            sOwnedTextures.Add(tex);
            return tex;
        }

        private static void BuildTextStyles()
        {
            TitleStyle = CreateLabel(FontStyle.Bold, DebugThemePalette.TextPrimary, TextAnchor.MiddleLeft);
            BodyStyle = CreateLabel(FontStyle.Normal, DebugThemePalette.TextPrimary, TextAnchor.MiddleLeft);
            CardBodyWrapStyle = CreateLabel(FontStyle.Normal, DebugThemePalette.TextPrimary, TextAnchor.UpperLeft, wrap: true);
            BoldStyle = CreateLabel(FontStyle.Bold, DebugThemePalette.TextPrimary, TextAnchor.MiddleLeft);
            MutedStyle = CreateLabel(FontStyle.Normal, DebugThemePalette.TextMuted, TextAnchor.MiddleLeft);
            MicroStyle = CreateLabel(FontStyle.Normal, DebugThemePalette.TextSecondary, TextAnchor.MiddleLeft);
            MicroBoldStyle = CreateLabel(FontStyle.Bold, DebugThemePalette.TextPrimary, TextAnchor.MiddleLeft);
            RichMicroStyle = CreateLabel(FontStyle.Normal, DebugThemePalette.TextSecondary, TextAnchor.MiddleLeft);
            RichMicroStyle.richText = true;
            RichMicroBoldStyle = CreateLabel(FontStyle.Bold, DebugThemePalette.TextSecondary, TextAnchor.MiddleCenter);
            RichMicroBoldStyle.richText = true;
            KpiValueStyle = CreateLabel(FontStyle.Bold, DebugThemePalette.TextPrimary, TextAnchor.MiddleLeft);
            WrapStyle = CreateLabel(FontStyle.Normal, DebugThemePalette.TextPrimary, TextAnchor.UpperLeft, wrap: true);
            CodeWrapStyle = CreateLabel(FontStyle.Normal, DebugThemePalette.TextSecondary, TextAnchor.UpperLeft, wrap: true);
            CodeWrapStyle.richText = false;

            CenterBoldStyle = CreateLabel(FontStyle.Bold, DebugThemePalette.TextPrimary, TextAnchor.MiddleCenter);
            CenterNormalStyle = CreateLabel(FontStyle.Normal, DebugThemePalette.TextPrimary, TextAnchor.MiddleCenter);
            CenterWrapStyle = CreateLabel(FontStyle.Normal, DebugThemePalette.TextPrimary, TextAnchor.MiddleCenter, wrap: true);
            CenterMicroStyle = CreateLabel(FontStyle.Bold, DebugThemePalette.TextSecondary, TextAnchor.MiddleCenter);
            MicroWrapStyle = CreateLabel(FontStyle.Normal, DebugThemePalette.TextSecondary, TextAnchor.UpperLeft, wrap: true);

            TransparentInputStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleLeft,
                wordWrap = false,
                clipping = TextClipping.Clip,
                padding = new RectOffset(0, 0, 0, 0),
                margin = new RectOffset(0, 0, 0, 0)
            };
            TransparentInputStyle.normal.background = null;
            TransparentInputStyle.focused.background = null;
            TransparentInputStyle.hover.background = null;
            TransparentInputStyle.active.background = null;
            TransparentInputStyle.normal.textColor = DebugThemePalette.TextPrimary;
            TransparentInputStyle.focused.textColor = DebugThemePalette.TextPrimary;
            TransparentInputStyle.hover.textColor = DebugThemePalette.TextPrimary;
            TransparentInputStyle.active.textColor = DebugThemePalette.TextPrimary;
        }

        private static void ApplyCustomFont(Font font)
        {
            if (TitleStyle == null) return;
            TitleStyle.font = font;
            BodyStyle.font = font;
            CardBodyWrapStyle.font = font;
            BoldStyle.font = font;
            MutedStyle.font = font;
            MicroStyle.font = font;
            MicroBoldStyle.font = font;
            RichMicroStyle.font = font;
            RichMicroBoldStyle.font = font;
            KpiValueStyle.font = font;
            WrapStyle.font = font;
            CodeWrapStyle.font = font;
            CenterBoldStyle.font = font;
            CenterNormalStyle.font = font;
            CenterWrapStyle.font = font;
            CenterMicroStyle.font = font;
            MicroWrapStyle.font = font;
            TransparentInputStyle.font = font;
        }

        private static void ApplyFontScale(float scale)
        {
            int titleSz = DebugThemePalette.ScaleFontSize(15f, scale);
            int bodySz = DebugThemePalette.ScaleFontSize(13.5f, scale);
            int btnSz = DebugThemePalette.ScaleFontSize(12.5f, scale);
            int mutedSz = DebugThemePalette.ScaleFontSize(12.5f, scale);
            int microSz = DebugThemePalette.ScaleFontSize(11.5f, scale);
            int kpiSz = DebugThemePalette.ScaleFontSize(18f, scale);

            TitleStyle.fontSize = titleSz;
            BodyStyle.fontSize = bodySz;
            CardBodyWrapStyle.fontSize = bodySz;
            BoldStyle.fontSize = bodySz;
            WrapStyle.fontSize = bodySz;
            CodeWrapStyle.fontSize = mutedSz;
            MutedStyle.fontSize = mutedSz;
            MicroStyle.fontSize = microSz;
            MicroBoldStyle.fontSize = microSz;
            RichMicroStyle.fontSize = microSz;
            RichMicroBoldStyle.fontSize = microSz;
            KpiValueStyle.fontSize = kpiSz;
            CenterBoldStyle.fontSize = btnSz;
            CenterNormalStyle.fontSize = btnSz;
            CenterWrapStyle.fontSize = btnSz;
            CenterMicroStyle.fontSize = microSz;
            MicroWrapStyle.fontSize = microSz;
            TransparentInputStyle.fontSize = bodySz;
        }

        private static GUIStyle CreateLabel(FontStyle fontStyle, Color color, TextAnchor align, bool wrap = false)
        {
            GUIStyle s = new GUIStyle(GUI.skin.label)
            {
                fontStyle = fontStyle,
                alignment = align,
                wordWrap = wrap,
                clipping = TextClipping.Clip,
                padding = new RectOffset(0, 0, 0, 0),
                margin = new RectOffset(0, 0, 0, 0)
            };
            s.normal.textColor = color;
            return s;
        }

        private static GUIStyle CreateBoxStyle(Texture2D bg, int border)
        {
            return new GUIStyle(GUIStyle.none)
            {
                border = new RectOffset(border, border, border, border),
                normal = { background = bg }
            };
        }

        private static Texture2D CreateHorizontalFadeLineTexture(int width, Color tint, float peakAlpha)
        {
            Texture2D tex = new Texture2D(width, 1, TextureFormat.RGBA32, false)
            {
                hideFlags = HideFlags.HideAndDontSave,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };

            for (int x = 0; x < width; x++)
            {
                float u = (x + 0.5f) / width;
                float fade = Mathf.Pow(Mathf.Sin(u * Mathf.PI), 1.35f);
                tex.SetPixel(x, 0, new Color(tint.r, tint.g, tint.b, peakAlpha * fade));
            }

            tex.Apply(false, true);
            sOwnedTextures.Add(tex);
            return tex;
        }

        /// <summary>
        /// 4x4 MSAA 超采样大圆角磨砂玻璃纹理：纵向深石墨冷蓝渐变 + 2% 细微磨砂晶粒 + 1px 冰白高光描边。
        /// </summary>
        private static Texture2D CreateRoundedFrostedGlassTexture(int size, float radius, Color topFill, Color bottomFill, Color border, float borderWidth)
        {
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };

            const int samplesPerAxis = 4;
            const float invSamples = 1f / (samplesPerAxis * samplesPerAxis);

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float accR = 0f, accG = 0f, accB = 0f, accA = 0f;
                    int covered = 0;

                    // 极细腻确定性磨砂微晶粒（±0.012 亮度微扰，不发脏且增添玻璃层次感）
                    uint h = (uint)(x * 374761393 + y * 668265263);
                    h = (h ^ (h >> 13)) * 1274126177u;
                    float grain = (((h >> 24) / 255f) - 0.5f) * 0.022f;

                    for (int sy = 0; sy < samplesPerAxis; sy++)
                    {
                        for (int sx = 0; sx < samplesPerAxis; sx++)
                        {
                            float sampleX = x + (sx + 0.5f) / samplesPerAxis;
                            float sampleY = y + (sy + 0.5f) / samplesPerAxis;
                            if (!InsideRoundedRect(sampleX, sampleY, size, radius, 0f))
                            {
                                continue;
                            }

                            bool insideFill = borderWidth <= 0f || InsideRoundedRect(sampleX, sampleY, size, radius, borderWidth);
                            float t = Mathf.Clamp01(sampleY / size);
                            Color c;
                            if (insideFill)
                            {
                                Color baseC = Color.Lerp(bottomFill, topFill, t);
                                c = new Color(
                                    Mathf.Clamp01(baseC.r + grain),
                                    Mathf.Clamp01(baseC.g + grain),
                                    Mathf.Clamp01(baseC.b + grain * 1.1f),
                                    baseC.a);
                            }
                            else
                            {
                                // 顶部边缘比底部边缘略亮，模拟环境光自上而下打在玻璃倒角上
                                float rimBoost = Mathf.Lerp(0.78f, 1.25f, t);
                                c = new Color(border.r, border.g, border.b, Mathf.Clamp01(border.a * rimBoost));
                            }

                            if (c.a <= 0.001f) continue;
                            accR += c.r;
                            accG += c.g;
                            accB += c.b;
                            accA += c.a;
                            covered++;
                        }
                    }

                    if (covered == 0)
                    {
                        tex.SetPixel(x, y, Color.clear);
                    }
                    else
                    {
                        float coverage = covered * invSamples;
                        tex.SetPixel(x, y, new Color(accR / covered, accG / covered, accB / covered, (accA / covered) * coverage));
                    }
                }
            }

            tex.Apply(false, true);
            sOwnedTextures.Add(tex);
            return tex;
        }

        private static Texture2D CreateRoundedTexture(int size, float radius, Color fill, Color border, float borderWidth)
        {
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };

            const int samplesPerAxis = 4;
            const float invSamples = 1f / (samplesPerAxis * samplesPerAxis);

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float accR = 0f, accG = 0f, accB = 0f, accA = 0f;
                    int covered = 0;

                    for (int sy = 0; sy < samplesPerAxis; sy++)
                    {
                        for (int sx = 0; sx < samplesPerAxis; sx++)
                        {
                            float sampleX = x + (sx + 0.5f) / samplesPerAxis;
                            float sampleY = y + (sy + 0.5f) / samplesPerAxis;
                            if (!InsideRoundedRect(sampleX, sampleY, size, radius, 0f))
                            {
                                continue;
                            }

                            bool insideFill = borderWidth <= 0f || InsideRoundedRect(sampleX, sampleY, size, radius, borderWidth);
                            Color c = insideFill ? fill : border;
                            if (c.a <= 0.001f) continue;

                            accR += c.r;
                            accG += c.g;
                            accB += c.b;
                            accA += c.a;
                            covered++;
                        }
                    }

                    if (covered == 0)
                    {
                        tex.SetPixel(x, y, Color.clear);
                    }
                    else
                    {
                        float coverage = covered * invSamples;
                        tex.SetPixel(x, y, new Color(accR / covered, accG / covered, accB / covered, (accA / covered) * coverage));
                    }
                }
            }

            tex.Apply(false, true);
            sOwnedTextures.Add(tex);
            return tex;
        }

        private static bool InsideRoundedRect(float x, float y, float size, float radius, float inset)
        {
            float left = inset;
            float top = inset;
            float right = size - inset;
            float bottom = size - inset;
            if (x < left || x > right || y < top || y > bottom)
            {
                return false;
            }

            float innerRadius = Mathf.Max(0f, radius - inset);
            if (innerRadius <= 0f)
            {
                return true;
            }

            float cx = Mathf.Clamp(x, left + innerRadius, right - innerRadius);
            float cy = Mathf.Clamp(y, top + innerRadius, bottom - innerRadius);
            float dx = x - cx;
            float dy = y - cy;
            return dx * dx + dy * dy <= innerRadius * innerRadius;
        }

        private static Color Hex(byte r, byte g, byte b, byte a = 255)
        {
            return new Color(r / 255f, g / 255f, b / 255f, a / 255f);
        }
    }
}
