using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace ZM.DebugerKit
{
    internal enum ControlCenterTone
    {
        Neutral = 0,
        Accent = 1,
        Success = 2,
        Warning = 3,
        Danger = 4
    }

    /// <summary>
    /// F01 商业版调试工具中心轻量缓动动画器（命名空间隔离，避免与 ZMAsset 等同家族插件重名冲突）。
    /// </summary>
    internal static class ControlCenterAnim
    {
        private sealed class State
        {
            internal float Value;
            internal float From;
            internal float Target;
            internal float Duration;
            internal double StartedAt;
        }

        private static readonly Dictionary<string, State> States = new Dictionary<string, State>();
        private static EditorWindow sHostWindow;

        internal static void BindHostWindow(EditorWindow hostWindow)
        {
            sHostWindow = hostWindow;
        }

        internal static float Tween(string key, float target, float duration = 0.16f)
        {
            double now = EditorApplication.timeSinceStartup;
            if (!States.TryGetValue(key, out State state))
            {
                state = new State
                {
                    Value = target,
                    From = target,
                    Target = target,
                    Duration = Mathf.Max(0.01f, duration),
                    StartedAt = now
                };
                States.Add(key, state);
                return target;
            }

            UpdateState(state, now);
            if (!Mathf.Approximately(state.Target, target))
            {
                state.From = state.Value;
                state.Target = target;
                state.Duration = Mathf.Max(0.01f, duration);
                state.StartedAt = now;
            }

            UpdateState(state, now);
            if (!Mathf.Approximately(state.Value, state.Target))
            {
                RequestRepaint();
            }
            return state.Value;
        }

        internal static void Restart(string key, float duration = 0.18f)
        {
            double now = EditorApplication.timeSinceStartup;
            States[key] = new State
            {
                Value = 0f,
                From = 0f,
                Target = 1f,
                Duration = Mathf.Max(0.01f, duration),
                StartedAt = now
            };
            RequestRepaint();
        }

        internal static void Clear()
        {
            States.Clear();
        }

        private static void UpdateState(State state, double now)
        {
            float elapsed = (float)(now - state.StartedAt);
            float t = Mathf.Clamp01(elapsed / state.Duration);
            float eased = t * t * (3f - 2f * t);
            state.Value = Mathf.LerpUnclamped(state.From, state.Target, eased);
            if (t >= 1f)
            {
                state.Value = state.Target;
            }
        }

        private static void RequestRepaint()
        {
            if (sHostWindow != null)
            {
                sHostWindow.Repaint();
            }
            else if (EditorWindow.focusedWindow != null)
            {
                EditorWindow.focusedWindow.Repaint();
            }
        }
    }

    /// <summary>
    /// 商业版暗色自定义下拉弹窗（沿用 ZMAsset DarkDropdownWindow 的延迟提交与安全退出契约，支持可选颜色圆点）。
    /// </summary>
    internal sealed class ControlCenterDropdownPopup : EditorWindow
    {
        private static ControlCenterDropdownPopup sActivePopup;
        private string[] mOptions;
        private Color[] mSwatches;
        private int mSelected;
        private int mKeyboardIndex;
        private Action<int> mOnSelected;
        private Vector2 mScroll;
        private bool mShowCheck;
        private bool mIsSelectionCommitted;

        internal static void Show(Rect screenAnchor, string[] options, int selected, Action<int> onSelected, Color[] swatches = null, bool showCheck = true)
        {
            if (options == null || options.Length == 0)
            {
                return;
            }

            if (sActivePopup != null)
            {
                ControlCenterDropdownPopup prev = sActivePopup;
                sActivePopup = null;
                prev.mIsSelectionCommitted = true;
                prev.mOnSelected = null;
                prev.Close();
            }

            ControlCenterDropdownPopup popup = CreateInstance<ControlCenterDropdownPopup>();
            sActivePopup = popup;
            popup.mOptions = options;
            popup.mSwatches = swatches;
            popup.mSelected = Mathf.Clamp(selected, 0, options.Length - 1);
            popup.mKeyboardIndex = popup.mSelected;
            popup.mOnSelected = onSelected;
            popup.mShowCheck = showCheck;

            float width = Mathf.Max(screenAnchor.width, 150f);
            float height = Mathf.Min(options.Length * 32f + 12f, 260f);
            Rect anchorWithGap = new Rect(screenAnchor.x, screenAnchor.y, screenAnchor.width, screenAnchor.height + 3f);
            popup.ShowAsDropDown(anchorWithGap, new Vector2(width, height));
            popup.Focus();
        }

        private void OnDestroy()
        {
            if (sActivePopup == this)
            {
                sActivePopup = null;
            }
        }

        private void OnLostFocus()
        {
            if (mIsSelectionCommitted)
            {
                return;
            }
            mIsSelectionCommitted = true;
            mOnSelected = null;
            Close();
        }

        private void OnGUI()
        {
            if (mOptions == null || mOptions.Length == 0)
            {
                Close();
                return;
            }

            ControlCenterUIKit.EnsureStyles();
            wantsMouseMove = true;
            Event ev = Event.current;
            bool isMouseMove = ev.type == EventType.MouseMove;
            if (isMouseMove)
            {
                Repaint();
            }

            GUI.Box(new Rect(0f, 0f, position.width, position.height), GUIContent.none, ControlCenterUIKit.DropdownPanelBox);

            Rect viewport = new Rect(6f, 6f, position.width - 12f, position.height - 12f);
            float contentHeight = mOptions.Length * 32f;
            bool hasScroll = contentHeight > viewport.height + 0.5f;
            float itemWidth = viewport.width - (hasScroll ? 15f : 0f);
            int clickedIndex = -1;

            mScroll = GUI.BeginScrollView(viewport, mScroll, new Rect(0f, 0f, itemWidth, contentHeight), false, hasScroll);
            for (int i = 0; i < mOptions.Length; i++)
            {
                Rect itemRect = new Rect(0f, i * 32f, itemWidth, 30f);
                if (isMouseMove && itemRect.Contains(ev.mousePosition))
                {
                    mKeyboardIndex = i;
                }

                bool highlight = i == mKeyboardIndex || i == mSelected;
                GUIStyle bgStyle = i == mSelected
                    ? ControlCenterUIKit.DropdownItemSelected
                    : (highlight ? ControlCenterUIKit.DropdownItemHover : ControlCenterUIKit.DropdownItem);

                if (GUI.Button(itemRect, GUIContent.none, bgStyle))
                {
                    clickedIndex = i;
                }

                float textX = itemRect.x + 10f;
                if (mSwatches != null && i < mSwatches.Length)
                {
                    ControlCenterUIKit.DrawDot(new Rect(textX, itemRect.y + (itemRect.height - 9f) * 0.5f, 9f, 9f), mSwatches[i]);
                    textX += 16f;
                }

                Rect labelRect = new Rect(textX, itemRect.y, itemRect.xMax - textX - 24f, itemRect.height);
                GUI.Label(labelRect, mOptions[i], i == mSelected ? ControlCenterUIKit.DropdownLabelSelected : ControlCenterUIKit.DropdownLabel);

                if (mShowCheck && i == mSelected)
                {
                    ControlCenterUIKit.DrawIcon(new Rect(itemRect.xMax - 22f, itemRect.y + 8f, 14f, 14f), DebugIconId.Check, ControlCenterUIKit.AccentHover);
                }

                EditorGUIUtility.AddCursorRect(itemRect, MouseCursor.Link);
            }
            GUI.EndScrollView();

            if (clickedIndex >= 0)
            {
                Commit(clickedIndex);
                return;
            }

            HandleKeyboard();
        }

        private void HandleKeyboard()
        {
            Event ev = Event.current;
            if (ev.type != EventType.KeyDown)
            {
                return;
            }

            if (ev.keyCode == KeyCode.Escape)
            {
                mIsSelectionCommitted = true;
                mOnSelected = null;
                ev.Use();
                Close();
                GUIUtility.ExitGUI();
            }
            else if (ev.keyCode == KeyCode.UpArrow)
            {
                mKeyboardIndex = Mathf.Max(0, mKeyboardIndex - 1);
                EnsureVisible();
                ev.Use();
                Repaint();
            }
            else if (ev.keyCode == KeyCode.DownArrow)
            {
                mKeyboardIndex = Mathf.Min(mOptions.Length - 1, mKeyboardIndex + 1);
                EnsureVisible();
                ev.Use();
                Repaint();
            }
            else if (ev.keyCode == KeyCode.Return || ev.keyCode == KeyCode.KeypadEnter)
            {
                ev.Use();
                Commit(mKeyboardIndex);
            }
        }

        private void EnsureVisible()
        {
            float top = mKeyboardIndex * 32f;
            float bottom = top + 32f;
            float viewH = position.height - 12f;
            if (top < mScroll.y) mScroll.y = top;
            else if (bottom > mScroll.y + viewH) mScroll.y = bottom - viewH;
        }

        private void Commit(int index)
        {
            if (mIsSelectionCommitted)
            {
                return;
            }

            mIsSelectionCommitted = true;
            int committed = Mathf.Clamp(index, 0, mOptions.Length - 1);
            Action<int> callback = mOnSelected;
            mOnSelected = null;
            EditorApplication.delayCall += () => callback?.Invoke(committed);
            Close();
            GUIUtility.ExitGUI();
        }
    }

    /// <summary>
    /// F01 商业版调试工具中心（方案 A · 深邃石墨蓝 × ZMAsset 同款商业 IMGUI 渲染管线）。
    /// 全部字体基于 Unity 原生 EditorStyles.label 像素对齐点阵渲染（无 UI Toolkit CJK 混排发虚），
    /// 全部圆角卡片/胶囊/拨动开关/按钮采用 4x4 MSAA 超采样九宫纹理绘制，兼容 Unity 2021.3 / 2022.3 / Unity 6。
    /// </summary>
    internal static class ControlCenterUIKit
    {
        // ==================== 方案 A · 深邃石墨蓝商业色板 ====================
        internal static readonly Color Canvas = Hex(0x11, 0x14, 0x1A);
        internal static readonly Color Sidebar = Hex(0x14, 0x18, 0x20);
        internal static readonly Color Surface = Hex(0x18, 0x1D, 0x26);
        internal static readonly Color SurfaceSelected = Hex(0x18, 0x23, 0x36);
        internal static readonly Color DiffSurface = Hex(0x14, 0x1A, 0x24);
        internal static readonly Color Elevated = Hex(0x1F, 0x26, 0x33);
        internal static readonly Color ElevatedHover = Hex(0x28, 0x32, 0x44);
        internal static readonly Color InputBg = Hex(0x0D, 0x10, 0x16);

        internal static readonly Color Border = Hex(0x27, 0x30, 0x40);
        internal static readonly Color BorderStrong = Hex(0x3A, 0x47, 0x5E);
        internal static readonly Color Divider = Hex(0x23, 0x2B, 0x38);

        // 对标 ZMAsset 清晰文字层级，确保暗色面板下中文笔画锐利高对比
        internal static readonly Color TextPrimary = Hex(0xEE, 0xF2, 0xF8);
        internal static readonly Color TextSecondary = Hex(0xB4, 0xC0, 0xD2);
        internal static readonly Color TextMuted = Hex(0x8D, 0x9B, 0xB0);

        internal static readonly Color Accent = Hex(0x3B, 0x82, 0xF6);
        internal static readonly Color AccentHover = Hex(0x60, 0xA5, 0xFA);
        internal static readonly Color AccentSoftSolid = Hex(0x19, 0x28, 0x42);
        internal static readonly Color AccentBorderSolid = Hex(0x2C, 0x55, 0x96);
        internal static readonly Color NavSelectedBg = Hex(0x1A, 0x29, 0x42);

        internal static readonly Color Success = Hex(0x22, 0xC5, 0x5E);
        internal static readonly Color SuccessText = Hex(0x4A, 0xDE, 0x80);
        internal static readonly Color SuccessSoftSolid = Hex(0x14, 0x2B, 0x22);
        internal static readonly Color SuccessBorderSolid = Hex(0x1F, 0x5B, 0x3B);

        internal static readonly Color Warning = Hex(0xF5, 0x9E, 0x0B);
        internal static readonly Color WarningText = Hex(0xFB, 0xBF, 0x24);
        internal static readonly Color WarningSoftSolid = Hex(0x2D, 0x24, 0x15);
        internal static readonly Color WarningBorderSolid = Hex(0x68, 0x4D, 0x1E);

        internal static readonly Color Danger = Hex(0xEF, 0x44, 0x44);
        internal static readonly Color DangerText = Hex(0xF8, 0x71, 0x71);
        internal static readonly Color DangerSoftSolid = Hex(0x2E, 0x1A, 0x1F);
        internal static readonly Color DangerBorderSolid = Hex(0x6F, 0x2C, 0x33);

        internal static readonly Color ToggleOffTrack = Hex(0x2E, 0x37, 0x48);
        internal static readonly Color ToggleOffBorder = Hex(0x42, 0x4F, 0x66);

        // ==================== 缓存样式 ====================
        internal static GUIStyle HeaderTitle { get; private set; }
        internal static GUIStyle HeaderSubtitle { get; private set; }
        internal static GUIStyle SectionTitle { get; private set; }
        internal static GUIStyle SectionSubtitle { get; private set; }
        internal static GUIStyle CardTitle { get; private set; }
        internal static GUIStyle CardBody { get; private set; }
        internal static GUIStyle NavLabel { get; private set; }
        internal static GUIStyle NavLabelSelected { get; private set; }
        internal static GUIStyle QuickActionTitle { get; private set; }
        internal static GUIStyle QuickActionLabel { get; private set; }
        internal static GUIStyle RowTitle { get; private set; }
        internal static GUIStyle RowTitleBold { get; private set; }
        internal static GUIStyle RowSubtitle { get; private set; }
        internal static GUIStyle MutedLabel { get; private set; }
        internal static GUIStyle SecondaryLabel { get; private set; }
        internal static GUIStyle SmallBoldLabel { get; private set; }
        internal static GUIStyle FooterStatusLabel { get; private set; }
        internal static GUIStyle MetricLabel { get; private set; }
        internal static GUIStyle MetricUnit { get; private set; }
        internal static GUIStyle CodePreviewLabel { get; private set; }
        internal static GUIStyle EllipsisBoldLabel { get; private set; }
        internal static GUIStyle EllipsisSecondaryBold { get; private set; }
        internal static GUIStyle PillLabel { get; private set; }
        internal static GUIStyle BadgeLabel { get; private set; }
        internal static GUIStyle ButtonLabelPrimary { get; private set; }
        internal static GUIStyle ButtonLabelSecondary { get; private set; }
        internal static GUIStyle CompactButtonLabelPrimary { get; private set; }
        internal static GUIStyle CompactButtonLabelSecondary { get; private set; }
        internal static GUIStyle InputFieldStyle { get; private set; }
        internal static GUIStyle MetricInputStyle { get; private set; }
        internal static GUIStyle PlaceholderStyle { get; private set; }
        internal static GUIStyle DropdownLabel { get; private set; }
        internal static GUIStyle DropdownLabelSelected { get; private set; }

        // 容器 / 控件九宫盒样式
        internal static GUIStyle IconBadgeBox { get; private set; }
        internal static GUIStyle CardBox { get; private set; }
        internal static GUIStyle CardHoverBox { get; private set; }
        internal static GUIStyle CardSelectedBox { get; private set; }
        internal static GUIStyle DiffPanelBox { get; private set; }
        internal static GUIStyle InsetBox { get; private set; }
        internal static GUIStyle InsetHoverBox { get; private set; }
        internal static GUIStyle FieldBox { get; private set; }
        internal static GUIStyle FieldFocusedBox { get; private set; }
        internal static GUIStyle SwitchOnBox { get; private set; }
        internal static GUIStyle SwitchOffBox { get; private set; }
        internal static GUIStyle SwitchKnobBox { get; private set; }
        internal static GUIStyle PrimaryBtnBox { get; private set; }
        internal static GUIStyle SecondaryBtnBox { get; private set; }
        internal static GUIStyle DisabledBtnBox { get; private set; }
        internal static GUIStyle DropdownPanelBox { get; private set; }
        internal static GUIStyle DropdownItem { get; private set; }
        internal static GUIStyle DropdownItemHover { get; private set; }
        internal static GUIStyle DropdownItemSelected { get; private set; }

        private static GUIStyle[] sPillBoxes;
        private static GUIStyle[] sBadgeBoxes;
        private static GUIStyle[] sAlertBoxes;
        private static Texture2D sCircleDotTex;
        private static readonly List<Texture2D> sOwnedTextures = new List<Texture2D>();
        internal static float CurrentContentWidth;

        static ControlCenterUIKit()
        {
            AssemblyReloadEvents.beforeAssemblyReload -= DisposeResources;
            AssemblyReloadEvents.beforeAssemblyReload += DisposeResources;
        }

        internal static void EnsureStyles()
        {
            if (CardBox != null && CardBox.normal.background != null && sCircleDotTex != null)
            {
                return;
            }

            DisposeResources();

            // 字体层级（全部继承 EditorStyles.label 原生点阵清晰渲染）
            HeaderTitle = CreateLabelStyle(16, FontStyle.Bold, TextPrimary, TextAnchor.MiddleLeft);
            HeaderSubtitle = CreateLabelStyle(12, FontStyle.Normal, TextMuted, TextAnchor.MiddleLeft);
            SectionTitle = CreateLabelStyle(15, FontStyle.Bold, TextPrimary, TextAnchor.MiddleLeft);
            SectionSubtitle = CreateLabelStyle(12, FontStyle.Normal, TextMuted, TextAnchor.UpperLeft, wrap: true);
            CardTitle = CreateLabelStyle(14, FontStyle.Bold, TextPrimary, TextAnchor.MiddleLeft);
            CardBody = CreateLabelStyle(12, FontStyle.Normal, TextSecondary, TextAnchor.UpperLeft, wrap: true);
            NavLabel = CreateLabelStyle(13, FontStyle.Normal, TextSecondary, TextAnchor.MiddleLeft);
            NavLabelSelected = CreateLabelStyle(13, FontStyle.Bold, TextPrimary, TextAnchor.MiddleLeft);
            QuickActionTitle = CreateLabelStyle(12, FontStyle.Normal, TextMuted, TextAnchor.MiddleLeft);
            QuickActionLabel = CreateLabelStyle(12, FontStyle.Normal, TextSecondary, TextAnchor.MiddleLeft);
            RowTitle = CreateLabelStyle(13, FontStyle.Normal, TextPrimary, TextAnchor.MiddleLeft);
            RowTitleBold = CreateLabelStyle(13, FontStyle.Bold, TextPrimary, TextAnchor.MiddleLeft);
            RowSubtitle = CreateLabelStyle(12, FontStyle.Normal, TextMuted, TextAnchor.UpperLeft, wrap: true);
            MutedLabel = CreateLabelStyle(12, FontStyle.Normal, TextMuted, TextAnchor.MiddleLeft);
            SecondaryLabel = CreateLabelStyle(12, FontStyle.Normal, TextSecondary, TextAnchor.MiddleLeft);
            SmallBoldLabel = CreateLabelStyle(12, FontStyle.Bold, TextPrimary, TextAnchor.MiddleLeft);
            FooterStatusLabel = CreateLabelStyle(12, FontStyle.Normal, TextSecondary, TextAnchor.MiddleLeft);
            MetricLabel = CreateLabelStyle(12, FontStyle.Normal, TextMuted, TextAnchor.MiddleLeft);
            MetricUnit = CreateLabelStyle(12, FontStyle.Normal, TextMuted, TextAnchor.MiddleRight);
            CodePreviewLabel = CreateLabelStyle(12, FontStyle.Normal, TextPrimary, TextAnchor.UpperLeft, wrap: true);
            CodePreviewLabel.richText = false;

            EllipsisBoldLabel = CreateLabelStyle(12, FontStyle.Bold, TextPrimary, TextAnchor.MiddleLeft);
            EllipsisBoldLabel.clipping = TextClipping.Clip;
            EllipsisSecondaryBold = CreateLabelStyle(12, FontStyle.Bold, TextSecondary, TextAnchor.MiddleLeft);
            EllipsisSecondaryBold.clipping = TextClipping.Clip;

            PillLabel = CreateLabelStyle(12, FontStyle.Normal, TextSecondary, TextAnchor.MiddleCenter);
            BadgeLabel = CreateLabelStyle(12, FontStyle.Normal, TextSecondary, TextAnchor.MiddleCenter);

            ButtonLabelPrimary = CreateLabelStyle(13, FontStyle.Bold, Color.white, TextAnchor.MiddleCenter);
            ButtonLabelSecondary = CreateLabelStyle(13, FontStyle.Normal, TextPrimary, TextAnchor.MiddleCenter);
            CompactButtonLabelPrimary = CreateLabelStyle(12, FontStyle.Bold, Color.white, TextAnchor.MiddleCenter);
            CompactButtonLabelSecondary = CreateLabelStyle(12, FontStyle.Normal, TextPrimary, TextAnchor.MiddleCenter);

            InputFieldStyle = CreateTransparentInputStyle(13, FontStyle.Normal, new RectOffset(9, 9, 0, 0));
            MetricInputStyle = CreateTransparentInputStyle(14, FontStyle.Bold, new RectOffset(0, 4, 0, 0));
            PlaceholderStyle = CreateLabelStyle(12, FontStyle.Normal, TextMuted, TextAnchor.MiddleLeft);
            PlaceholderStyle.padding = new RectOffset(9, 9, 0, 0);

            DropdownLabel = CreateLabelStyle(12, FontStyle.Normal, TextPrimary, TextAnchor.MiddleLeft);
            DropdownLabelSelected = CreateLabelStyle(12, FontStyle.Bold, Color.white, TextAnchor.MiddleLeft);

            // 4x4 MSAA 超采样圆角九宫贴图
            sCircleDotTex = CreateRoundedTexture(24, 12f, Color.white, Color.clear, 0f);

            IconBadgeBox = CreateBoxStyle(CreateRoundedTexture(26, 8f, AccentSoftSolid, Accent, 1f), 9);
            CardBox = CreateBoxStyle(CreateRoundedTexture(26, 8f, Surface, Border, 1f), 9);
            CardHoverBox = CreateBoxStyle(CreateRoundedTexture(26, 8f, Surface, BorderStrong, 1f), 9);
            CardSelectedBox = CreateBoxStyle(CreateRoundedTexture(26, 8f, SurfaceSelected, Accent, 1.5f), 9);
            DiffPanelBox = CreateBoxStyle(CreateRoundedTexture(26, 8f, DiffSurface, Border, 1f), 9);
            InsetBox = CreateBoxStyle(CreateRoundedTexture(22, 6f, InputBg, Border, 1f), 7);
            InsetHoverBox = CreateBoxStyle(CreateRoundedTexture(22, 6f, InputBg, BorderStrong, 1f), 7);
            FieldBox = CreateBoxStyle(CreateRoundedTexture(22, 6f, InputBg, Border, 1f), 7);
            FieldFocusedBox = CreateBoxStyle(CreateRoundedTexture(22, 6f, InputBg, Accent, 1f), 7);

            // 胶囊开关（精确 4x4 MSAA 圆形端帽）
            SwitchOnBox = CreateBoxStyle(CreateRoundedTexture(24, 10f, Accent, Accent, 1f), 10);
            SwitchOffBox = CreateBoxStyle(CreateRoundedTexture(24, 10f, ToggleOffTrack, ToggleOffBorder, 1f), 10);
            SwitchKnobBox = CreateBoxStyle(CreateRoundedTexture(28, 14f, Color.white, new Color(0.86f, 0.90f, 0.96f, 1f), 0.7f), 0);

            // 按钮九宫背景
            Texture2D priNormal = CreateRoundedTexture(22, 6f, Accent, Accent, 1f);
            Texture2D priHover = CreateRoundedTexture(22, 6f, AccentHover, AccentHover, 1f);
            PrimaryBtnBox = CreateInteractiveBoxStyle(priNormal, priHover, 7);

            Texture2D secNormal = CreateRoundedTexture(22, 6f, Elevated, BorderStrong, 1f);
            Texture2D secHover = CreateRoundedTexture(22, 6f, ElevatedHover, Hex(0x52, 0x64, 0x80), 1f);
            SecondaryBtnBox = CreateInteractiveBoxStyle(secNormal, secHover, 7);

            Texture2D disTex = CreateRoundedTexture(22, 6f, Hex(0x1B, 0x22, 0x2E), Border, 1f);
            DisabledBtnBox = CreateBoxStyle(disTex, 7);

            // 暗色下拉弹窗
            DropdownPanelBox = CreateBoxStyle(CreateRoundedTexture(26, 8f, Hex(0x1B, 0x21, 0x2C), BorderStrong, 1f), 9);
            DropdownItem = CreateBoxStyle(CreateRoundedTexture(18, 5f, new Color(0f, 0f, 0f, 0f), Color.clear, 0f), 6);
            DropdownItemHover = CreateBoxStyle(CreateRoundedTexture(18, 5f, ElevatedHover, Color.clear, 0f), 6);
            DropdownItemSelected = CreateBoxStyle(CreateRoundedTexture(18, 5f, AccentSoftSolid, AccentBorderSolid, 1f), 6);

            // 5 种语义色阶的 24px 全圆角胶囊（半径 12px，九宫切片 12px，绝不变形）
            sPillBoxes = new GUIStyle[5];
            sPillBoxes[(int)ControlCenterTone.Neutral] = CreateBoxStyle(CreateRoundedTexture(26, 12f, Elevated, Border, 1f), 12);
            sPillBoxes[(int)ControlCenterTone.Accent] = CreateBoxStyle(CreateRoundedTexture(26, 12f, AccentSoftSolid, AccentBorderSolid, 1f), 12);
            sPillBoxes[(int)ControlCenterTone.Success] = CreateBoxStyle(CreateRoundedTexture(26, 12f, SuccessSoftSolid, SuccessBorderSolid, 1f), 12);
            sPillBoxes[(int)ControlCenterTone.Warning] = CreateBoxStyle(CreateRoundedTexture(26, 12f, WarningSoftSolid, WarningBorderSolid, 1f), 12);
            sPillBoxes[(int)ControlCenterTone.Danger] = CreateBoxStyle(CreateRoundedTexture(26, 12f, DangerSoftSolid, DangerBorderSolid, 1f), 12);

            // 5 种语义色阶的 5px 圆角小徽章
            sBadgeBoxes = new GUIStyle[5];
            sBadgeBoxes[(int)ControlCenterTone.Neutral] = CreateBoxStyle(CreateRoundedTexture(18, 5f, Elevated, Border, 1f), 6);
            sBadgeBoxes[(int)ControlCenterTone.Accent] = CreateBoxStyle(CreateRoundedTexture(18, 5f, AccentSoftSolid, AccentBorderSolid, 1f), 6);
            sBadgeBoxes[(int)ControlCenterTone.Success] = CreateBoxStyle(CreateRoundedTexture(18, 5f, SuccessSoftSolid, SuccessBorderSolid, 1f), 6);
            sBadgeBoxes[(int)ControlCenterTone.Warning] = CreateBoxStyle(CreateRoundedTexture(18, 5f, WarningSoftSolid, WarningBorderSolid, 1f), 6);
            sBadgeBoxes[(int)ControlCenterTone.Danger] = CreateBoxStyle(CreateRoundedTexture(18, 5f, DangerSoftSolid, DangerBorderSolid, 1f), 6);

            // 5 种语义色阶的提示横幅卡片
            sAlertBoxes = new GUIStyle[5];
            sAlertBoxes[(int)ControlCenterTone.Neutral] = CreateBoxStyle(CreateRoundedTexture(22, 6f, Surface, Border, 1f), 7);
            sAlertBoxes[(int)ControlCenterTone.Accent] = CreateBoxStyle(CreateRoundedTexture(22, 6f, AccentSoftSolid, AccentBorderSolid, 1f), 7);
            sAlertBoxes[(int)ControlCenterTone.Success] = CreateBoxStyle(CreateRoundedTexture(22, 6f, SuccessSoftSolid, SuccessBorderSolid, 1f), 7);
            sAlertBoxes[(int)ControlCenterTone.Warning] = CreateBoxStyle(CreateRoundedTexture(22, 6f, WarningSoftSolid, WarningBorderSolid, 1f), 7);
            sAlertBoxes[(int)ControlCenterTone.Danger] = CreateBoxStyle(CreateRoundedTexture(22, 6f, DangerSoftSolid, DangerBorderSolid, 1f), 7);
        }

        internal static void DisposeResources()
        {
            for (int i = 0; i < sOwnedTextures.Count; i++)
            {
                if (sOwnedTextures[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(sOwnedTextures[i]);
                }
            }
            sOwnedTextures.Clear();
            if (!Application.isPlaying)
            {
                DebugVectorIconLibrary.DisposeCache(immediate: true);
            }

            sCircleDotTex = null;
            HeaderTitle = null;
            HeaderSubtitle = null;
            SectionTitle = null;
            SectionSubtitle = null;
            CardTitle = null;
            CardBody = null;
            NavLabel = null;
            NavLabelSelected = null;
            QuickActionTitle = null;
            QuickActionLabel = null;
            RowTitle = null;
            RowTitleBold = null;
            RowSubtitle = null;
            MutedLabel = null;
            SecondaryLabel = null;
            SmallBoldLabel = null;
            FooterStatusLabel = null;
            MetricLabel = null;
            MetricUnit = null;
            CodePreviewLabel = null;
            EllipsisBoldLabel = null;
            EllipsisSecondaryBold = null;
            PillLabel = null;
            BadgeLabel = null;
            ButtonLabelPrimary = null;
            ButtonLabelSecondary = null;
            CompactButtonLabelPrimary = null;
            CompactButtonLabelSecondary = null;
            InputFieldStyle = null;
            MetricInputStyle = null;
            PlaceholderStyle = null;
            DropdownLabel = null;
            DropdownLabelSelected = null;

            IconBadgeBox = null;
            CardBox = null;
            CardHoverBox = null;
            CardSelectedBox = null;
            DiffPanelBox = null;
            InsetBox = null;
            InsetHoverBox = null;
            FieldBox = null;
            FieldFocusedBox = null;
            SwitchOnBox = null;
            SwitchOffBox = null;
            SwitchKnobBox = null;
            PrimaryBtnBox = null;
            SecondaryBtnBox = null;
            DisabledBtnBox = null;
            DropdownPanelBox = null;
            DropdownItem = null;
            DropdownItemHover = null;
            DropdownItemSelected = null;

            sPillBoxes = null;
            sBadgeBoxes = null;
            sAlertBoxes = null;
            ControlCenterAnim.Clear();
        }

        internal static Color Hex(byte r, byte g, byte b, byte a = 255)
        {
            return new Color(r / 255f, g / 255f, b / 255f, a / 255f);
        }

        internal static Color GetToneTextColor(ControlCenterTone tone)
        {
            switch (tone)
            {
                case ControlCenterTone.Accent: return AccentHover;
                case ControlCenterTone.Success: return SuccessText;
                case ControlCenterTone.Warning: return WarningText;
                case ControlCenterTone.Danger: return DangerText;
                default: return TextSecondary;
            }
        }

        internal static Color GetToneAccentColor(ControlCenterTone tone)
        {
            switch (tone)
            {
                case ControlCenterTone.Accent: return Accent;
                case ControlCenterTone.Success: return Success;
                case ControlCenterTone.Warning: return Warning;
                case ControlCenterTone.Danger: return Danger;
                default: return BorderStrong;
            }
        }

        internal static Color GetLogColorSwatch(LogColor color)
        {
            switch (color)
            {
                case LogColor.Blue: return Hex(0x60, 0xA5, 0xFA);
                case LogColor.Cyan: return Hex(0x22, 0xD3, 0xEE);
                case LogColor.Darkblue: return Hex(0x3B, 0x82, 0xF6);
                case LogColor.Green: return Hex(0x4A, 0xDE, 0x80);
                case LogColor.Grey: return Hex(0x94, 0xA3, 0xB8);
                case LogColor.Orange: return Hex(0xFB, 0x92, 0x3C);
                case LogColor.Purple: return Hex(0xC0, 0x84, 0xFC);
                case LogColor.Magenta: return Hex(0xE8, 0x79, 0xF9);
                case LogColor.Red: return Hex(0xF8, 0x71, 0x71);
                case LogColor.Yellow: return Hex(0xFA, 0xCC, 0x15);
                default: return TextMuted;
            }
        }

        // ==================== 矢量图标与原子绘制 ====================

        internal static void DrawIcon(Rect rect, DebugIconId id, Color tint)
        {
            Texture2D icon = DebugVectorIconLibrary.GetIcon(id, rect.width > 24f ? 64 : 32);
            if (icon == null)
            {
                return;
            }
            Color prev = GUI.color;
            GUI.color = tint;
            GUI.DrawTexture(rect, icon, ScaleMode.ScaleToFit, true);
            GUI.color = prev;
        }

        internal static void DrawDot(Rect rect, Color color)
        {
            EnsureStyles();
            Color prev = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(rect, sCircleDotTex, ScaleMode.StretchToFill, true);
            GUI.color = prev;
        }

        internal static void DrawSelectedCardSurface(Rect rect)
        {
            EnsureStyles();
            GUI.Box(rect, GUIContent.none, CardSelectedBox);
        }

        internal static void DrawLeftAccentStrip(Rect rect, Color color, float width = 3f)
        {
            EditorGUI.DrawRect(new Rect(rect.x + 1f, rect.y + 4f, width, Mathf.Max(0f, rect.height - 8f)), color);
        }

        internal static float MeasureStatusPillWidth(string text, bool hasDot)
        {
            EnsureStyles();
            Vector2 sz = PillLabel.CalcSize(new GUIContent(text ?? string.Empty));
            return Mathf.Ceil(sz.x) + (hasDot ? 32f : 22f);
        }

        internal static void DrawStatusPill(Rect rect, string text, ControlCenterTone tone, Color? dotColor = null)
        {
            EnsureStyles();
            GUI.Box(rect, GUIContent.none, sPillBoxes[(int)tone]);

            float textLeft = rect.x + 10f;
            if (dotColor.HasValue)
            {
                DrawDot(new Rect(rect.x + 10f, rect.y + (rect.height - 6f) * 0.5f, 6f, 6f), dotColor.Value);
                textLeft += 11f;
            }

            Color prev = PillLabel.normal.textColor;
            PillLabel.normal.textColor = GetToneTextColor(tone);
            GUI.Label(new Rect(textLeft, rect.y, Mathf.Max(0f, rect.xMax - textLeft - 9f), rect.height), text ?? string.Empty, PillLabel);
            PillLabel.normal.textColor = prev;
        }

        internal static float MeasureTagBadgeWidth(string text)
        {
            EnsureStyles();
            Vector2 sz = BadgeLabel.CalcSize(new GUIContent(text ?? string.Empty));
            return Mathf.Ceil(sz.x) + 16f;
        }

        internal static void DrawTagBadge(Rect rect, string text, ControlCenterTone tone)
        {
            EnsureStyles();
            GUI.Box(rect, GUIContent.none, sBadgeBoxes[(int)tone]);
            Color prev = BadgeLabel.normal.textColor;
            BadgeLabel.normal.textColor = GetToneTextColor(tone);
            GUI.Label(rect, text ?? string.Empty, BadgeLabel);
            BadgeLabel.normal.textColor = prev;
        }

        internal static bool DrawButton(Rect rect, string text, bool primary = false, DebugIconId? icon = null, bool compact = false, bool enabled = true, string tooltip = null)
        {
            EnsureStyles();
            bool clicked = false;
            using (new EditorGUI.DisabledScope(!enabled))
            {
                GUIStyle bgStyle = !enabled ? DisabledBtnBox : (primary ? PrimaryBtnBox : SecondaryBtnBox);
                GUIContent hitContent = string.IsNullOrEmpty(tooltip) ? GUIContent.none : new GUIContent(string.Empty, tooltip);
                clicked = GUI.Button(rect, hitContent, bgStyle);

                GUIStyle lblStyle = compact
                    ? (primary ? CompactButtonLabelPrimary : CompactButtonLabelSecondary)
                    : (primary ? ButtonLabelPrimary : ButtonLabelSecondary);

                Color textColor = !enabled ? TextMuted : (primary ? Color.white : TextPrimary);
                Color prevColor = lblStyle.normal.textColor;
                lblStyle.normal.textColor = textColor;

                if (icon.HasValue)
                {
                    Vector2 textSz = lblStyle.CalcSize(new GUIContent(text ?? string.Empty));
                    float iconSize = compact ? 13f : 14f;
                    float gap = !string.IsNullOrEmpty(text) ? 6f : 0f;
                    float totalW = textSz.x + iconSize + gap;
                    float startX = rect.x + Mathf.Max(8f, (rect.width - totalW) * 0.5f);
                    DrawIcon(new Rect(startX, rect.y + (rect.height - iconSize) * 0.5f, iconSize, iconSize), icon.Value, textColor);
                    startX += iconSize + gap;
                    GUI.Label(new Rect(startX, rect.y, Mathf.Min(textSz.x + 4f, rect.xMax - startX - 4f), rect.height), text ?? string.Empty, lblStyle);
                }
                else
                {
                    GUI.Label(rect, text ?? string.Empty, lblStyle);
                }
                lblStyle.normal.textColor = prevColor;

                if (enabled)
                {
                    EditorGUIUtility.AddCursorRect(rect, MouseCursor.Link);
                }
            }
            return clicked;
        }

        internal static bool LayoutButton(string text, bool primary = false, DebugIconId? icon = null, bool compact = false, float width = -1f, float height = -1f, bool enabled = true, string tooltip = null)
        {
            EnsureStyles();
            float h = height > 0f ? height : (compact ? 26f : 32f);
            float w = width;
            if (w <= 0f)
            {
                GUIStyle lblStyle = compact
                    ? (primary ? CompactButtonLabelPrimary : CompactButtonLabelSecondary)
                    : (primary ? ButtonLabelPrimary : ButtonLabelSecondary);
                float textW = Mathf.Ceil(lblStyle.CalcSize(new GUIContent(text ?? string.Empty)).x);
                w = textW + (icon.HasValue ? 20f : 0f) + (compact ? 22f : 28f);
            }

            Rect rect = GUILayoutUtility.GetRect(w, h, GUILayout.Width(w), GUILayout.Height(h));
            return DrawButton(rect, text, primary, icon, compact, enabled, tooltip);
        }

        internal static bool DrawPillSwitch(Rect rect, bool value, string animKey)
        {
            EnsureStyles();
            float t = ControlCenterAnim.Tween("ZMDK.Sw." + animKey, value ? 1f : 0f, 0.12f);
            GUI.Box(rect, GUIContent.none, value ? SwitchOnBox : SwitchOffBox);

            float knobSize = rect.height - 6f;
            float knobX = Mathf.Lerp(rect.x + 3f, rect.xMax - knobSize - 3f, t);
            Rect knobRect = new Rect(knobX, rect.y + 3f, knobSize, knobSize);
            GUI.Box(knobRect, GUIContent.none, SwitchKnobBox);

            EditorGUIUtility.AddCursorRect(rect, MouseCursor.Link);
            if (GUI.Button(rect, GUIContent.none, GUIStyle.none))
            {
                GUI.FocusControl(null);
                return !value;
            }
            return value;
        }

        internal static bool DrawToggleRow(string title, string subtitle, bool value, string animKey, bool withBottomDivider = true)
        {
            EnsureStyles();
            float rowHeight = string.IsNullOrEmpty(subtitle) ? 42f : 56f;
            Rect rowRect = GUILayoutUtility.GetRect(10f, rowHeight, GUILayout.ExpandWidth(true), GUILayout.Height(rowHeight));

            float switchW = 40f;
            float switchH = 20f;
            float textW = Mathf.Max(60f, rowRect.width - switchW - 14f);

            if (string.IsNullOrEmpty(subtitle))
            {
                GUI.Label(new Rect(rowRect.x, rowRect.y, textW, rowRect.height), title, RowTitle);
            }
            else
            {
                GUI.Label(new Rect(rowRect.x, rowRect.y + 8f, textW, 20f), title, RowTitle);
                GUI.Label(new Rect(rowRect.x, rowRect.y + 29f, textW, 20f), subtitle, RowSubtitle);
            }

            Rect swRect = new Rect(rowRect.xMax - switchW, rowRect.y + (rowRect.height - switchH) * 0.5f, switchW, switchH);
            bool next = DrawPillSwitch(swRect, value, animKey);

            if (withBottomDivider)
            {
                EditorGUI.DrawRect(new Rect(rowRect.x, rowRect.yMax - 1f, rowRect.width, 1f), Divider);
            }

            return next;
        }

        internal static string DrawTextField(Rect rect, string value, string controlName, string placeholder = null, GUIStyle inputStyle = null, bool drawBox = true)
        {
            EnsureStyles();
            bool focused = !string.IsNullOrEmpty(controlName) && GUI.GetNameOfFocusedControl() == controlName;
            if (drawBox)
            {
                GUI.Box(rect, GUIContent.none, focused ? FieldFocusedBox : FieldBox);
            }

            if (!string.IsNullOrEmpty(controlName))
            {
                GUI.SetNextControlName(controlName);
            }

            Color prevCursor = GUI.skin.settings.cursorColor;
            Color prevSel = GUI.skin.settings.selectionColor;
            GUI.skin.settings.cursorColor = AccentHover;
            GUI.skin.settings.selectionColor = new Color(59f / 255f, 130f / 255f, 246f / 255f, 0.38f);

            string safe = value ?? string.Empty;
            string updated = GUI.TextField(rect, safe, inputStyle ?? InputFieldStyle);

            GUI.skin.settings.cursorColor = prevCursor;
            GUI.skin.settings.selectionColor = prevSel;

            if (string.IsNullOrEmpty(updated) && !string.IsNullOrEmpty(placeholder))
            {
                GUI.Label(rect, placeholder, PlaceholderStyle);
            }

            return updated;
        }

        internal static bool DrawDropdownButton(Rect rect, string text, Color? swatch = null, bool enabled = true)
        {
            EnsureStyles();
            bool clicked = false;
            using (new EditorGUI.DisabledScope(!enabled))
            {
                GUI.Box(rect, GUIContent.none, enabled ? FieldBox : DisabledBtnBox);
                float textX = rect.x + 10f;
                if (swatch.HasValue)
                {
                    DrawDot(new Rect(textX, rect.y + (rect.height - 9f) * 0.5f, 9f, 9f), swatch.Value);
                    textX += 15f;
                }

                GUIStyle lbl = enabled ? RowTitle : MutedLabel;
                GUI.Label(new Rect(textX, rect.y, Mathf.Max(10f, rect.xMax - textX - 24f), rect.height), text ?? string.Empty, lbl);

                // 矢量下拉箭头
                Handles.BeginGUI();
                Color oldHandles = Handles.color;
                Handles.color = enabled ? TextSecondary : TextMuted;
                float ax = rect.xMax - 14f;
                float ay = rect.center.y - 2f;
                Handles.DrawAAPolyLine(1.6f, new Vector3(ax - 4f, ay), new Vector3(ax, ay + 4f), new Vector3(ax + 4f, ay));
                Handles.color = oldHandles;
                Handles.EndGUI();

                if (enabled)
                {
                    EditorGUIUtility.AddCursorRect(rect, MouseCursor.Link);
                }

                clicked = GUI.Button(rect, GUIContent.none, GUIStyle.none);
            }
            return clicked;
        }

        internal static void DrawSectionHeader(string title, string subtitle = null)
        {
            EnsureStyles();
            GUILayout.Label(title, SectionTitle, GUILayout.Height(22f));
            if (!string.IsNullOrEmpty(subtitle))
            {
                GUILayout.Space(2f);
                GUILayout.Label(subtitle, SectionSubtitle);
            }
            GUILayout.Space(10f);
        }

        internal static void DrawAlertCard(string message, ControlCenterTone tone, DebugIconId icon, Action onClose = null, float contentWidth = -1f)
        {
            EnsureStyles();
            float closeW = onClose != null ? 26f : 0f;
            float availableW = contentWidth > 0f
                ? contentWidth
                : (CurrentContentWidth > 0f ? CurrentContentWidth : Mathf.Max(260f, EditorGUIUtility.currentViewWidth - 44f));
            float estWidth = Mathf.Max(180f, availableW - 48f - closeW);
            float textH = CardBody.CalcHeight(new GUIContent(message ?? string.Empty), estWidth);
            float h = Mathf.Max(38f, textH + 18f);

            Rect rect = GUILayoutUtility.GetRect(10f, h, GUILayout.ExpandWidth(true), GUILayout.Height(h));
            GUI.Box(rect, GUIContent.none, sAlertBoxes[(int)tone]);
            DrawLeftAccentStrip(rect, GetToneAccentColor(tone), 3f);

            DrawIcon(new Rect(rect.x + 12f, rect.y + 11f, 16f, 16f), icon, GetToneAccentColor(tone));

            Color prev = CardBody.normal.textColor;
            CardBody.normal.textColor = TextPrimary;
            Rect textRect = new Rect(rect.x + 36f, rect.y + 9f, Mathf.Max(40f, rect.width - 48f - closeW), rect.height - 16f);
            GUI.Label(textRect, message ?? string.Empty, CardBody);
            CardBody.normal.textColor = prev;

            if (onClose != null)
            {
                Rect closeRect = new Rect(rect.xMax - 28f, rect.y + 7f, 22f, 22f);
                DrawIcon(new Rect(closeRect.x + 4f, closeRect.y + 4f, 14f, 14f), DebugIconId.Close, TextSecondary);
                EditorGUIUtility.AddCursorRect(closeRect, MouseCursor.Link);
                if (GUI.Button(closeRect, GUIContent.none, GUIStyle.none))
                {
                    onClose();
                }
            }
        }

        // ==================== 纹理与样式工厂 ====================

        private static GUIStyle CreateLabelStyle(int size, FontStyle fontStyle, Color color, TextAnchor alignment, bool wrap = false)
        {
            return new GUIStyle(EditorStyles.label)
            {
                fontSize = size,
                fontStyle = fontStyle,
                alignment = alignment,
                wordWrap = wrap,
                margin = new RectOffset(0, 0, 0, 0),
                padding = new RectOffset(0, 0, 0, 0),
                normal = { textColor = color }
            };
        }

        private static GUIStyle CreateTransparentInputStyle(int fontSize, FontStyle fontStyle, RectOffset padding)
        {
            GUIStyle style = new GUIStyle(EditorStyles.label)
            {
                fontSize = fontSize,
                fontStyle = fontStyle,
                padding = padding,
                margin = new RectOffset(0, 0, 0, 0),
                border = new RectOffset(0, 0, 0, 0),
                alignment = TextAnchor.MiddleLeft,
                clipping = TextClipping.Clip
            };
            style.normal.background = null;
            style.hover.background = null;
            style.active.background = null;
            style.focused.background = null;
            style.normal.textColor = TextPrimary;
            style.hover.textColor = TextPrimary;
            style.active.textColor = TextPrimary;
            style.focused.textColor = TextPrimary;
            return style;
        }

        private static GUIStyle CreateBoxStyle(Texture2D bg, int border)
        {
            return new GUIStyle(GUIStyle.none)
            {
                border = new RectOffset(border, border, border, border),
                normal = { background = bg }
            };
        }

        private static GUIStyle CreateInteractiveBoxStyle(Texture2D normalBg, Texture2D hoverBg, int border)
        {
            return new GUIStyle(GUIStyle.none)
            {
                border = new RectOffset(border, border, border, border),
                normal = { background = normalBg },
                hover = { background = hoverBg },
                active = { background = hoverBg }
            };
        }

        /// <summary>
        /// 4x4 MSAA 超采样圆角九宫纹理（对标 ZMAsset RoundedTexture，彻底杜绝锯齿与椭圆变形）。
        /// </summary>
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
                    float accR = 0f;
                    float accG = 0f;
                    float accB = 0f;
                    float accA = 0f;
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

        private const string BrandLogoAssetGuid = "f7a4c82e1d5b4903a6e2c9b8d4f17035";
        private static Texture2D sBrandLogoCache;
        private static double sNextBrandLogoRetryTime;

        /// <summary>
        /// 加载 ZMDebugKit 几何光棱 Z 品牌 Logo（通过稳定 GUID 定位，同时兼容 Assets 与 UPM Packages 路径）。
        /// </summary>
        internal static Texture2D LoadBrandLogo()
        {
            if (sBrandLogoCache != null)
            {
                return sBrandLogoCache;
            }
            double now = EditorApplication.timeSinceStartup;
            if (now < sNextBrandLogoRetryTime)
            {
                return null;
            }
            sNextBrandLogoRetryTime = now + 1.0;

            try
            {
                string guidPath = AssetDatabase.GUIDToAssetPath(BrandLogoAssetGuid);
                if (!string.IsNullOrEmpty(guidPath))
                {
                    sBrandLogoCache = AssetDatabase.LoadAssetAtPath<Texture2D>(guidPath);
                    if (sBrandLogoCache != null) return sBrandLogoCache;
                }

                sBrandLogoCache = AssetDatabase.LoadAssetAtPath<Texture2D>("Packages/com.zm.debugkit/Editor/Assets/ZMDebugKitLogo.png")
                                  ?? AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/ZMPackages/ZMDebuger/Editor/Assets/ZMDebugKitLogo.png");
            }
            catch
            {
                sBrandLogoCache = null;
            }

            return sBrandLogoCache;
        }
    }
}
