using System;
using System.Collections.Generic;
using UnityEngine;

namespace ZM.DebugerKit
{
    /// <summary>
    /// F07 运行时磨砂玻璃浮窗的高度形态。
    /// </summary>
    internal enum DebugHudHeightMode
    {
        CompactHalf = 0,
        LargeHalf = 1,
        Fullscreen = 2
    }

    /// <summary>
    /// F01 / F05 / F07 / F08 共用的深色专业工具视觉规范与语义配色表。
    /// 纯数据与轻量纹理缓存分离，无外部 UI 依赖。
    /// </summary>
    internal static class DebugThemePalette
    {
        // 间距与尺寸规范（逻辑像素）
        internal const float SpaceXs = 4f;
        internal const float SpaceSm = 8f;
        internal const float SpaceMd = 12f;
        internal const float SpaceLg = 16f;
        internal const float CornerRadius = 8f;
        internal const float BorderWidth = 1f;
        internal const float RowHeightCompact = 30f;
        internal const float RowHeightTouch = 38f;

        // 基准字号（逻辑像素，在 1.0x 缩放下即清晰易读，随分辨率/DPI 与用户缩放原生重绘不模糊）
        internal const float BaseFontSizeTitle = 16f;
        internal const float BaseFontSizeBody = 15f;
        internal const float BaseFontSizeButton = 13.5f;
        internal const float BaseFontSizeMuted = 13f;
        internal const float BaseFontSizeMicro = 12f;

        internal const float MinUserUiScale = 0.8f;
        internal const float MaxUserUiScale = 2.0f;
        internal const float DefaultUserUiScale = MinUserUiScale;
        private const string PlayerPrefsScaleKey = "ZMDebugKit.ViewerUserUiScaleV2";
        private const string PlayerPrefsOpacityKey = "ZMDebugKit.ViewerHudOpacityIndex";
        private const string PlayerPrefsHeightModeKey = "ZMDebugKit.ViewerHudHeightMode";

        private static readonly float[] ScaleSteps = { 0.8f, 0.9f, 1.0f, 1.15f, 1.3f, 1.5f, 1.75f, 2.0f };
        internal static readonly float[] HudOpacityPresets = { 0.76f, 0.88f, 0.95f };
        internal static readonly string[] HudOpacityLabels = { "透视 76%", "标准 88%", "实底 95%" };
        internal static readonly string[] HudOpacityShortLabels = { "76%", "88%", "95%" };

        private static float sUserUiScale = DefaultUserUiScale;
        private static bool sLoadedFromPrefs;
        private static int sHudOpacityIndex = 1; // 默认标准 85%
        private static DebugHudHeightMode sHudHeightMode = DebugHudHeightMode.LargeHalf; // 默认大半屏 72%
        private static bool sLoadedHudPrefs;

        // 深色专业工具色板（保留旧字段兼容 + 升级 A+B 石墨磨砂 HUD 青/琥珀高亮色板）
        internal static readonly Color BgBase = Hex(0x0B, 0x0F, 0x18);
        internal static readonly Color BgSurface = Hex(0x13, 0x1A, 0x26);
        internal static readonly Color BgElevated = Hex(0x1B, 0x24, 0x34);
        internal static readonly Color BgInput = Hex(0x08, 0x0C, 0x14);
        internal static readonly Color BgRowAlt = Hex(0x11, 0x17, 0x22);

        internal static readonly Color Border = Hex(0x27, 0x33, 0x45);
        internal static readonly Color BorderFocus = Hex(0x22, 0xD3, 0xEE);

        internal static readonly Color TextPrimary = Hex(0xEE, 0xF4, 0xFB);
        internal static readonly Color TextSecondary = Hex(0xB4, 0xC2, 0xD4);
        internal static readonly Color TextMuted = Hex(0x7C, 0x8C, 0xA3);

        // A+B 磨砂 HUD 强调色（电光青 + 琥珀金 + 翡翠绿 + 绯红）
        internal static readonly Color Accent = Hex(0x06, 0xB6, 0xD4);
        internal static readonly Color AccentHover = Hex(0x22, 0xD3, 0xEE);
        internal static readonly Color AccentBright = Hex(0x67, 0xE8, 0xF9);
        internal static readonly Color AmberAccent = Hex(0xF5, 0x9E, 0x0B);
        internal static readonly Color AmberText = Hex(0xFB, 0xBF, 0x24);
        internal static readonly Color EmeraldText = Hex(0x34, 0xD3, 0x99);
        internal static readonly Color DangerText = Hex(0xF8, 0x71, 0x71);

        internal static readonly Color GlassTopTint = Hex(0x13, 0x1D, 0x2F);
        internal static readonly Color GlassBottomTint = Hex(0x0A, 0x0F, 0x1A);
        internal static readonly Color GlassBorderSpecular = new Color(1f, 1f, 1f, 0.18f);
        internal static readonly Color GlassTopHighlight = new Color(0.40f, 0.91f, 0.98f, 0.44f);

        internal static readonly Color SelectedBg = new Color(0.024f, 0.714f, 0.831f, 0.22f);
        internal static readonly Color HoverBg = new Color(1f, 1f, 1f, 0.06f);
        internal static readonly Color DisabledTint = new Color(0.45f, 0.50f, 0.58f, 0.55f);

        // 严重程度与状态语义色
        internal static readonly Color SeverityTrace = Hex(0x7C, 0x8B, 0xA0);
        internal static readonly Color SeverityDebug = Hex(0x81, 0x8C, 0xF8);
        internal static readonly Color SeverityInfo = Hex(0x22, 0xD3, 0xEE);
        internal static readonly Color SeveritySuccess = Hex(0x22, 0xC5, 0x5E);
        internal static readonly Color SeverityWarning = Hex(0xF5, 0x9E, 0x0B);
        internal static readonly Color SeverityError = Hex(0xEF, 0x44, 0x44);
        internal static readonly Color SeverityFatal = Hex(0xF4, 0x3F, 0x5E);

        private static readonly Dictionary<int, Texture2D> SolidTextures = new Dictionary<int, Texture2D>();

        internal static Color GetLevelColor(LogLevel level, LogType unityType = LogType.Log)
        {
            if (unityType == LogType.Exception) return SeverityFatal;
            if (unityType == LogType.Assert) return SeverityError;

            switch (level)
            {
                case LogLevel.Trace: return SeverityTrace;
                case LogLevel.Debug: return SeverityDebug;
                case LogLevel.Info: return SeverityInfo;
                case LogLevel.Warning: return SeverityWarning;
                case LogLevel.Error: return SeverityError;
                case LogLevel.Fatal: return SeverityFatal;
                default: return TextMuted;
            }
        }

        internal static string GetLevelLabel(LogLevel level, LogType unityType = LogType.Log)
        {
            if (unityType == LogType.Exception) return "EXC";
            if (unityType == LogType.Assert) return "ASR";

            switch (level)
            {
                case LogLevel.Trace: return "TRC";
                case LogLevel.Debug: return "DBG";
                case LogLevel.Info: return "INF";
                case LogLevel.Warning: return "WRN";
                case LogLevel.Error: return "ERR";
                case LogLevel.Fatal: return "FTL";
                default: return "OFF";
            }
        }

        internal static DebugIconId GetLevelIcon(LogLevel level, LogType unityType = LogType.Log)
        {
            if (unityType == LogType.Exception) return DebugIconId.Fatal;
            if (unityType == LogType.Assert) return DebugIconId.Error;

            switch (level)
            {
                case LogLevel.Trace: return DebugIconId.Trace;
                case LogLevel.Debug: return DebugIconId.Debug;
                case LogLevel.Info: return DebugIconId.Info;
                case LogLevel.Warning: return DebugIconId.Warning;
                case LogLevel.Error: return DebugIconId.Error;
                case LogLevel.Fatal: return DebugIconId.Fatal;
                default: return DebugIconId.Info;
            }
        }

        internal static Color GetToneColor(DebugValueTone tone)
        {
            switch (tone)
            {
                case DebugValueTone.Muted: return TextMuted;
                case DebugValueTone.Info: return AccentHover;
                case DebugValueTone.Success: return SeveritySuccess;
                case DebugValueTone.Warning: return SeverityWarning;
                case DebugValueTone.Error: return SeverityError;
                default: return TextPrimary;
            }
        }

        internal static Texture2D GetSolidTexture(Color color)
        {
            int key = PackColorKey(color);
            if (SolidTextures.TryGetValue(key, out Texture2D existing) && existing != null)
            {
                return existing;
            }

            Texture2D tex = new Texture2D(1, 1, TextureFormat.RGBA32, false)
            {
                hideFlags = HideFlags.HideAndDontSave,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Point
            };
            tex.SetPixel(0, 0, color);
            tex.Apply(false, true);
            SolidTextures[key] = tex;
            return tex;
        }

        internal static void DrawSolidRect(Rect rect, Color color)
        {
            Color prev = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = prev;
        }

        internal static void DrawBorderedBox(Rect rect, Color fillColor, Color borderColor, float border = BorderWidth)
        {
            DrawSolidRect(rect, fillColor);
            if (border <= 0f) return;

            DrawSolidRect(new Rect(rect.x, rect.y, rect.width, border), borderColor);
            DrawSolidRect(new Rect(rect.x, rect.yMax - border, rect.width, border), borderColor);
            DrawSolidRect(new Rect(rect.x, rect.y, border, rect.height), borderColor);
            DrawSolidRect(new Rect(rect.xMax - border, rect.y, border, rect.height), borderColor);
        }

        internal static float UserUiScale
        {
            get
            {
                EnsureUserScaleLoaded();
                return sUserUiScale;
            }
        }

        internal static void SetUserUiScale(float scale, bool persist = true)
        {
            if (float.IsNaN(scale) || float.IsInfinity(scale) || scale <= 0f)
            {
                scale = DefaultUserUiScale;
            }

            sUserUiScale = Mathf.Clamp(scale, MinUserUiScale, MaxUserUiScale);
            sLoadedFromPrefs = true;

            if (persist && Application.isPlaying)
            {
                try
                {
                    PlayerPrefs.SetFloat(PlayerPrefsScaleKey, sUserUiScale);
                }
                catch
                {
                    // 忽略无 PlayerPrefs 权限或离线环境异常
                }
            }
        }

        internal static void StepUserUiScale(int stepDelta)
        {
            EnsureUserScaleLoaded();
            int nearest = 0;
            float bestDist = float.MaxValue;
            for (int i = 0; i < ScaleSteps.Length; i++)
            {
                float d = Math.Abs(ScaleSteps[i] - sUserUiScale);
                if (d < bestDist)
                {
                    bestDist = d;
                    nearest = i;
                }
            }

            int target = Mathf.Clamp(nearest + stepDelta, 0, ScaleSteps.Length - 1);
            SetUserUiScale(ScaleSteps[target], persist: true);
        }

        internal static int HudOpacityIndex
        {
            get
            {
                EnsureHudPrefsLoaded();
                return sHudOpacityIndex;
            }
        }

        internal static float HudOpacity => HudOpacityPresets[HudOpacityIndex];

        internal static string HudOpacityShortLabel => HudOpacityShortLabels[HudOpacityIndex];

        internal static DebugHudHeightMode HudHeightMode
        {
            get
            {
                EnsureHudPrefsLoaded();
                return sHudHeightMode;
            }
        }

        internal static void SetHudOpacityIndex(int index, bool persist = true)
        {
            sHudOpacityIndex = Mathf.Clamp(index, 0, HudOpacityPresets.Length - 1);
            sLoadedHudPrefs = true;
            if (persist && Application.isPlaying)
            {
                try { PlayerPrefs.SetInt(PlayerPrefsOpacityKey, sHudOpacityIndex); } catch { }
            }
        }

        internal static void CycleHudOpacity(bool persist = true)
        {
            SetHudOpacityIndex((HudOpacityIndex + 1) % HudOpacityPresets.Length, persist);
        }

        internal static void SetHudHeightMode(DebugHudHeightMode mode, bool persist = true)
        {
            sHudHeightMode = mode;
            sLoadedHudPrefs = true;
            if (persist && Application.isPlaying)
            {
                try { PlayerPrefs.SetInt(PlayerPrefsHeightModeKey, (int)sHudHeightMode); } catch { }
            }
        }

        internal static void ToggleLargeHalfAndFullscreen(bool persist = true)
        {
            SetHudHeightMode(
                HudHeightMode == DebugHudHeightMode.Fullscreen ? DebugHudHeightMode.LargeHalf : DebugHudHeightMode.Fullscreen,
                persist);
        }

        /// <summary>
        /// 按当前屏幕安全区、缩放与高度模式计算悬浮磨砂玻璃面板的精确矩形（纯数学可离线单测）。
        /// </summary>
        internal static Rect ComputeHudPanelRect(Rect safeGuiArea, float effectiveScale, DebugHudHeightMode mode)
        {
            float margin = Mathf.Round((mode == DebugHudHeightMode.Fullscreen ? 6f : 8f) * effectiveScale);
            float availW = Mathf.Max(0f, safeGuiArea.width - margin * 2f);
            float availH = Mathf.Max(0f, safeGuiArea.height - margin * 2f);
            float maxW = availW > 0f ? availW : Mathf.Max(120f, safeGuiArea.width);
            float maxH = availH > 0f ? availH : Mathf.Max(120f, safeGuiArea.height);

            if (mode == DebugHudHeightMode.Fullscreen)
            {
                return new Rect(safeGuiArea.x + margin, safeGuiArea.y + margin, maxW, maxH);
            }

            float ratio = mode == DebugHudHeightMode.CompactHalf ? 0.52f : 0.72f;
            float minTopGamePeek = Mathf.Min(safeGuiArea.height * 0.24f, 96f * effectiveScale);
            float upperH = Mathf.Min(maxH, Mathf.Max(160f, maxH - minTopGamePeek));
            float lowerH = Mathf.Min(240f * effectiveScale, upperH);
            float targetH = Mathf.Clamp(safeGuiArea.height * ratio, lowerH, upperH);
            float topY = Mathf.Max(safeGuiArea.y + margin, safeGuiArea.yMax - margin - targetH);
            return new Rect(safeGuiArea.x + margin, topY, maxW, targetH);
        }

        internal static void ResetUserUiScaleSession()
        {
            sUserUiScale = DefaultUserUiScale;
            sLoadedFromPrefs = false;
            sHudOpacityIndex = 1;
            sHudHeightMode = DebugHudHeightMode.LargeHalf;
            sLoadedHudPrefs = false;
        }

        private static void EnsureHudPrefsLoaded()
        {
            if (sLoadedHudPrefs) return;
            sLoadedHudPrefs = true;

            if (Application.isPlaying)
            {
                try
                {
                    if (PlayerPrefs.HasKey(PlayerPrefsOpacityKey))
                    {
                        sHudOpacityIndex = Mathf.Clamp(PlayerPrefs.GetInt(PlayerPrefsOpacityKey, 1), 0, HudOpacityPresets.Length - 1);
                    }
                    if (PlayerPrefs.HasKey(PlayerPrefsHeightModeKey))
                    {
                        int raw = PlayerPrefs.GetInt(PlayerPrefsHeightModeKey, (int)DebugHudHeightMode.LargeHalf);
                        if (raw >= 0 && raw <= (int)DebugHudHeightMode.Fullscreen)
                        {
                            sHudHeightMode = (DebugHudHeightMode)raw;
                        }
                    }
                }
                catch
                {
                    // 忽略离线环境异常
                }
            }
        }

        /// <summary>
        /// 按屏幕分辨率与 DPI 自动计算清晰缩放比，再叠乘用户手动缩放（原生调整 fontSize，避免 GUI.matrix 拉伸发糊）。
        /// </summary>
        internal static float ComputeEffectiveUiScale(int screenWidth, int screenHeight, float screenDpi, float userMultiplier)
        {
            int w = Math.Max(320, screenWidth);
            int h = Math.Max(240, screenHeight);
            float shortSide = Math.Min(w, h);

            float resScale = shortSide / 680f;
            float dpiScale = (screenDpi >= 120f && screenDpi <= 800f) ? (screenDpi / 160f) : 1.0f;
            float autoScale = Math.Max(resScale, dpiScale);

            // 保护窄屏：逻辑宽度至少保留 340dp，避免低分辨率 + 高 DPI 挤出屏幕
            float maxSafeForWidth = Math.Max(1.0f, w / 340f);
            autoScale = Mathf.Clamp(Math.Min(autoScale, maxSafeForWidth), 1.0f, 3.0f);

            float safeUser = (float.IsNaN(userMultiplier) || float.IsInfinity(userMultiplier) || userMultiplier <= 0f)
                ? DefaultUserUiScale
                : Mathf.Clamp(userMultiplier, MinUserUiScale, MaxUserUiScale);

            return Mathf.Clamp(autoScale * safeUser, 0.8f, 3.5f);
        }

        internal static float GetCurrentEffectiveUiScale()
        {
            return ComputeEffectiveUiScale(Screen.width, Screen.height, Screen.dpi, UserUiScale);
        }

        internal static int ScaleFontSize(float baseSize, float effectiveScale)
        {
            return Mathf.Clamp(Mathf.RoundToInt(baseSize * effectiveScale), 11, 56);
        }

        private static void EnsureUserScaleLoaded()
        {
            if (sLoadedFromPrefs) return;
            sLoadedFromPrefs = true;

            if (Application.isPlaying)
            {
                try
                {
                    if (PlayerPrefs.HasKey(PlayerPrefsScaleKey))
                    {
                        float saved = PlayerPrefs.GetFloat(PlayerPrefsScaleKey, DefaultUserUiScale);
                        if (!float.IsNaN(saved) && !float.IsInfinity(saved) && saved > 0f)
                        {
                            sUserUiScale = Mathf.Clamp(saved, MinUserUiScale, MaxUserUiScale);
                        }
                    }
                }
                catch
                {
                    // 忽略离线环境异常
                }
            }
        }

        internal static void DisposeCachedTextures(bool immediate = false)
        {
            foreach (Texture2D tex in SolidTextures.Values)
            {
                if (tex != null)
                {
                    if (!immediate && Application.isPlaying) UnityEngine.Object.Destroy(tex);
                    else UnityEngine.Object.DestroyImmediate(tex);
                }
            }
            SolidTextures.Clear();
        }

        private static int PackColorKey(Color c)
        {
            int r = Mathf.Clamp(Mathf.RoundToInt(c.r * 255f), 0, 255);
            int g = Mathf.Clamp(Mathf.RoundToInt(c.g * 255f), 0, 255);
            int b = Mathf.Clamp(Mathf.RoundToInt(c.b * 255f), 0, 255);
            int a = Mathf.Clamp(Mathf.RoundToInt(c.a * 255f), 0, 255);
            return (a << 24) | (r << 16) | (g << 8) | b;
        }

        private static Color Hex(byte r, byte g, byte b, byte a = 255)
        {
            return new Color(r / 255f, g / 255f, b / 255f, a / 255f);
        }
    }
}
