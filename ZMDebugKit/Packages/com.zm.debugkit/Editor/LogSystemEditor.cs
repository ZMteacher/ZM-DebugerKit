using UnityEditor;
using UnityEngine;

namespace ZM.DebugerKit
{
    /// <summary>
    /// <see cref="LogSystem"/> 自定义 Inspector：
    /// 顶部呈现几何光棱 Z 品牌横幅、OPEN_LOG 状态胶囊、一键打开「调试工具中心」按钮、当前环境生效配置只读摘要，
    /// 以及全中文化启动引导参数（底层仍绑定 SerializedProperty，完整保留 Undo / Prefab 覆盖 / 多选编辑能力）。
    /// </summary>
    [CustomEditor(typeof(LogSystem))]
    [CanEditMultipleObjects]
    public sealed class LogSystemEditor : Editor
    {
        private static readonly string[] LaunchModeDisplayNames =
        {
            "跟随调试工具中心（推荐 · 按环境自动匹配）",
            "临时覆写 · 开发预设（仅本场景生效）",
            "临时覆写 · 测试预设（仅本场景生效）",
            "临时覆写 · 纯净隐藏模式（仅本场景生效）"
        };

        private static readonly GUIContent LaunchModeLabel = new GUIContent(
            "启动配置模式",
            "推荐保持「跟随调试工具中心」：自动读取调试工具中心资产并按当前构建环境（编辑器 / 提测包 / 正式包）命中预设；仅在单个测试场景需要临时覆盖时再切换为临时覆写。");

        private static readonly GUIContent DontDestroyLabel = new GUIContent(
            "切换场景时常驻",
            "启用后自动调用 DontDestroyOnLoad，切换游戏场景时不销毁本启动引导对象（建议开启）。");

        private static readonly GUIContent PreventDuplicateLabel = new GUIContent(
            "防止重复初始化",
            "若切回首个启动场景导致出现第二个 LogSystem，自动销毁多余副本，防止重复初始化（建议开启）。");

        private static readonly GUIContent EmitStartupLogLabel = new GUIContent(
            "输出启动确认日志",
            "初始化完成后在控制台打印 1 条简短配置来源确认日志（默认关闭，避免污染业务日志）。");

        private SerializedProperty mLaunchModeProp;
        private SerializedProperty mDontDestroyProp;
        private SerializedProperty mPreventDuplicateProp;
        private SerializedProperty mEmitStartupLogProp;

        private GUIStyle mBannerTitleStyle;
        private GUIStyle mBannerSubStyle;
        private GUIStyle mSummaryTitleStyle;
        private GUIStyle mSummaryLineStyle;
        private GUIStyle mGroupHeaderStyle;

        private double mNextCacheRefreshAt;
        private BuildTarget mCachedTarget;
        private BuildTargetGroup mCachedGroup;
        private bool mCachedOpenLogEnabled;
        private string mCachedSummaryTitle;
        private string mCachedSummaryBody;
        private Color mCachedSummaryAccent;
        private LogSystemLaunchMode mCachedSummaryMode = (LogSystemLaunchMode)(-1);

        private void OnEnable()
        {
            mLaunchModeProp = null;
            mDontDestroyProp = null;
            mPreventDuplicateProp = null;
            mEmitStartupLogProp = null;
            mNextCacheRefreshAt = 0d;
            TryBindSerializedProperties();
        }

        public override void OnInspectorGUI()
        {
            if (!TryBindSerializedProperties())
            {
                return;
            }

            LogSystem sys = target as LogSystem;
            if (sys == null)
            {
                return;
            }

            ControlCenterUIKit.EnsureStyles();
            EnsureStyles();

            RefreshInspectorCacheIfNeeded(sys);

            DrawBrandBanner(mCachedOpenLogEnabled, mCachedTarget);
            GUILayout.Space(6f);
            DrawQuickActionBar(mCachedGroup, mCachedOpenLogEnabled);
            GUILayout.Space(6f);
            DrawEffectiveConfigSummary();
            GUILayout.Space(8f);

            serializedObject.Update();
            DrawChineseBootstrapFields();
            serializedObject.ApplyModifiedProperties();
        }

        private bool HasValidTargets()
        {
            if (target == null)
            {
                return false;
            }

            Object[] allTargets = targets;
            if (allTargets == null || allTargets.Length == 0)
            {
                return false;
            }

            for (int i = 0; i < allTargets.Length; i++)
            {
                if (allTargets[i] == null)
                {
                    return false;
                }
            }

            return true;
        }

        private bool TryBindSerializedProperties()
        {
            if (!HasValidTargets())
            {
                mLaunchModeProp = null;
                return false;
            }

            if (mLaunchModeProp != null)
            {
                return true;
            }

            try
            {
                SerializedObject so = serializedObject;
                if (so == null)
                {
                    return false;
                }

                mLaunchModeProp = so.FindProperty("launchMode");
                mDontDestroyProp = so.FindProperty("dontDestroyOnLoad");
                mPreventDuplicateProp = so.FindProperty("preventDuplicateInstance");
                mEmitStartupLogProp = so.FindProperty("emitStartupLog");
                return mLaunchModeProp != null;
            }
            catch
            {
                mLaunchModeProp = null;
                return false;
            }
        }

        private void RefreshInspectorCacheIfNeeded(LogSystem sys)
        {
            double now = EditorApplication.timeSinceStartup;
            BuildTarget activeTarget = EditorUserBuildSettings.activeBuildTarget;
            if (now < mNextCacheRefreshAt
                && activeTarget == mCachedTarget
                && sys.launchMode == mCachedSummaryMode
                && !string.IsNullOrEmpty(mCachedSummaryTitle))
            {
                return;
            }

            mNextCacheRefreshAt = now + 0.25d;
            mCachedTarget = activeTarget;
            mCachedGroup = BuildPipeline.GetBuildTargetGroup(activeTarget);
            mCachedOpenLogEnabled = ScriptingDefineSymbols.HasScriptingDefineSymbol(mCachedGroup, LogEditor.OpenLogSymbol);
            mCachedSummaryMode = sys.launchMode;

            if (sys.launchMode != LogSystemLaunchMode.FollowControlCenter)
            {
                mCachedSummaryAccent = ControlCenterUIKit.Warning;
                mCachedSummaryTitle = $"单场景临时覆写：{GetLaunchModeChineseName(sys.launchMode)}（不影响全局配置）";
                mCachedSummaryBody = sys.launchMode == LogSystemLaunchMode.ForcePureStealth
                    ? "强制以纯净隐藏模式启动：默认隐藏右上角悬浮球，随时摇一摇 / 三指长按 / F12 唤出。"
                    : (sys.launchMode == LogSystemLaunchMode.ForceTesting
                        ? "强制以测试预设启动：Debug 起步 + 异常快照(含Error) + 内置敏感词脱敏。"
                        : "强制以开发预设启动：Trace 全量日志 + 现代磨砂面板 + 本地落盘。");
                return;
            }

            mCachedSummaryAccent = ControlCenterUIKit.Accent;
            ZMDebugKitRuntimeSettings asset = AssetDatabase.LoadAssetAtPath<ZMDebugKitRuntimeSettings>(ZMDebugKitRuntimeSettings.DefaultAssetPath);
            if (asset == null)
            {
                mCachedSummaryTitle = "当前配置源：内置默认值（尚未在调试工具中心保存资产）";
                mCachedSummaryBody = "当前将按内置安全默认值启动（Trace · 现代磨砂面板 · 本地落盘）。\n点击上方「打开调试工具中心」即可统一配置多环境预设、字号、字体、脱敏与钉钉推送。";
            }
            else if (asset.environmentRouting == DebugEnvironmentRoutingMode.AutoByBuildEnvironment)
            {
                mCachedSummaryAccent = ControlCenterUIKit.Success;
                string autoInit = asset.autoInitializeOnStartup ? "已开启免挂自动初始化" : "由本组件启动引导";
                mCachedSummaryTitle = $"当前配置源：调试工具中心 · 按环境自动匹配（{autoInit}）";
                mCachedSummaryBody =
                    $"• 编辑器运行：{asset.FormatProfileSummary(DebugPresetKind.Development)}\n" +
                    $"• 真机提测包：{asset.FormatProfileSummary(DebugPresetKind.Testing)}\n" +
                    $"• 正式发布包：{asset.FormatProfileSummary(DebugPresetKind.Release)}";
            }
            else
            {
                mCachedSummaryTitle = $"当前配置源：调试工具中心 · 固定使用「{GetPresetChineseName(asset.presetKind)}」";
                mCachedSummaryBody = $"所有环境统一生效：{asset.FormatProfileSummary(asset.presetKind)}";
            }
        }

        private void DrawChineseBootstrapFields()
        {
            EditorGUILayout.LabelField("启动引导设置（所有日志与面板参数请在上方「调试工具中心」统一配置）", mGroupHeaderStyle);
            GUILayout.Space(4f);

            // 1. 启动配置模式（全中文枚举下拉，兼容多选混合值与 Prefab 覆写加粗）
            if (mLaunchModeProp != null)
            {
                Rect rect = EditorGUILayout.GetControlRect(true, EditorGUIUtility.singleLineHeight);
                GUIContent label = EditorGUI.BeginProperty(rect, LaunchModeLabel, mLaunchModeProp);
                EditorGUI.showMixedValue = mLaunchModeProp.hasMultipleDifferentValues;
                EditorGUI.BeginChangeCheck();
                int currentIdx = Mathf.Clamp(mLaunchModeProp.enumValueIndex, 0, LaunchModeDisplayNames.Length - 1);
                int nextIdx = EditorGUI.Popup(rect, label.text, currentIdx, LaunchModeDisplayNames);
                if (EditorGUI.EndChangeCheck())
                {
                    mLaunchModeProp.enumValueIndex = nextIdx;
                }
                EditorGUI.showMixedValue = false;
                EditorGUI.EndProperty();
            }

            GUILayout.Space(2f);

            if (mDontDestroyProp != null)
            {
                EditorGUILayout.PropertyField(mDontDestroyProp, DontDestroyLabel);
            }

            if (mPreventDuplicateProp != null)
            {
                EditorGUILayout.PropertyField(mPreventDuplicateProp, PreventDuplicateLabel);
            }

            if (mEmitStartupLogProp != null)
            {
                EditorGUILayout.PropertyField(mEmitStartupLogProp, EmitStartupLogLabel);
            }
        }

        private void DrawBrandBanner(bool openLogEnabled, BuildTarget activeTarget)
        {
            Rect bannerRect = GUILayoutUtility.GetRect(0f, 68f, GUILayout.ExpandWidth(true));
            bannerRect.x += 1f;
            bannerRect.width = Mathf.Max(120f, bannerRect.width - 2f);

            GUI.Box(bannerRect, GUIContent.none, ControlCenterUIKit.CardSelectedBox);
            EditorGUI.DrawRect(new Rect(bannerRect.x + 12f, bannerRect.y + 1f, Mathf.Max(0f, bannerRect.width - 24f), 1f), new Color(0.133f, 0.827f, 0.933f, 0.42f));

            Texture2D logo = ControlCenterUIKit.LoadBrandLogo();
            Rect logoRect = new Rect(bannerRect.x + 12f, bannerRect.y + 10f, 48f, 48f);
            if (logo != null)
            {
                GUI.DrawTexture(logoRect, logo, ScaleMode.ScaleToFit, true);
            }
            else
            {
                GUI.Box(logoRect, GUIContent.none, ControlCenterUIKit.IconBadgeBox);
                ControlCenterUIKit.DrawIcon(new Rect(logoRect.x + 14f, logoRect.y + 14f, 20f, 20f), DebugIconId.Shield, ControlCenterUIKit.AccentHover);
            }

            string macroLabel = openLogEnabled ? "OPEN_LOG 已开" : "OPEN_LOG 已关";
            float pillW = ControlCenterUIKit.MeasureStatusPillWidth(macroLabel, hasDot: true);
            bool showRightPill = bannerRect.width >= 340f;
            float textLeft = logoRect.xMax + 12f;
            float textRight = showRightPill ? (bannerRect.xMax - pillW - 18f) : (bannerRect.xMax - 12f);
            float textW = Mathf.Max(80f, textRight - textLeft);

            const string titleText = "ZMDebugKit · 日志启动器";
            float titleW = Mathf.Min(textW, Mathf.Ceil(mBannerTitleStyle.CalcSize(new GUIContent(titleText)).x) + 4f);
            GUI.Label(new Rect(textLeft, bannerRect.y + 13f, titleW, 22f), titleText, mBannerTitleStyle);

            float verW = ControlCenterUIKit.MeasureTagBadgeWidth("v1.6.0");
            if (textLeft + titleW + 6f + verW <= textRight)
            {
                ControlCenterUIKit.DrawTagBadge(new Rect(textLeft + titleW + 6f, bannerRect.y + 14f, verW, 19f), "v1.6.0", ControlCenterTone.Accent);
            }

            string subText = $"零代码启动引导器 · 当前平台: {activeTarget}";
            GUI.Label(new Rect(textLeft, bannerRect.y + 37f, textW, 18f), subText, mBannerSubStyle);

            if (showRightPill)
            {
                Rect pillRect = new Rect(bannerRect.xMax - pillW - 12f, bannerRect.y + (bannerRect.height - 24f) * 0.5f, pillW, 24f);
                ControlCenterUIKit.DrawStatusPill(
                    pillRect,
                    macroLabel,
                    openLogEnabled ? ControlCenterTone.Success : ControlCenterTone.Warning,
                    openLogEnabled ? ControlCenterUIKit.Success : ControlCenterUIKit.Warning);
            }
        }

        private void DrawQuickActionBar(BuildTargetGroup targetGroup, bool openLogEnabled)
        {
            Rect row = GUILayoutUtility.GetRect(0f, 28f, GUILayout.ExpandWidth(true));
            const float gap = 6f;
            float openBtnW = Mathf.Floor((row.width - gap) * 0.62f);

            Rect r1 = new Rect(row.x, row.y, openBtnW, 28f);
            Rect r2 = new Rect(r1.xMax + gap, row.y, row.xMax - (r1.xMax + gap), 28f);

            if (ControlCenterUIKit.DrawButton(r1, "打开调试工具中心（统一配置参数）", primary: true))
            {
                ZMDebugKitControlCenterWindow.OpenControlCenter();
            }

            if (ControlCenterUIKit.DrawButton(r2, openLogEnabled ? "关闭 OPEN_LOG" : "开启 OPEN_LOG", primary: false))
            {
                bool nextState = !openLogEnabled;
                BuildTargetGroup capturedGroup = targetGroup;
                EditorApplication.delayCall += () =>
                {
                    ZMDebugKitBuildController.SetOpenLogEnabled(nextState, capturedGroup);
                    if (this != null)
                    {
                        mNextCacheRefreshAt = 0d;
                        Repaint();
                    }
                };
            }
        }

        private void DrawEffectiveConfigSummary()
        {
            Color accentCol = mCachedSummaryAccent;
            string title = mCachedSummaryTitle ?? string.Empty;
            string body = mCachedSummaryBody ?? string.Empty;

            float availW = Mathf.Max(160f, EditorGUIUtility.currentViewWidth - 52f);
            float bodyH = mSummaryLineStyle.CalcHeight(new GUIContent(body), availW);
            float boxH = 26f + bodyH + 12f;
            Rect box = GUILayoutUtility.GetRect(0f, boxH, GUILayout.ExpandWidth(true));

            EditorGUI.DrawRect(box, new Color(0.08f, 0.13f, 0.22f, 0.62f));
            EditorGUI.DrawRect(new Rect(box.x, box.y, 3f, box.height), accentCol);
            GUI.Label(new Rect(box.x + 11f, box.y + 6f, box.width - 16f, 18f), title, mSummaryTitleStyle);
            GUI.Label(new Rect(box.x + 11f, box.y + 25f, box.width - 16f, bodyH + 4f), body, mSummaryLineStyle);
        }

        private static string GetLaunchModeChineseName(LogSystemLaunchMode mode)
        {
            switch (mode)
            {
                case LogSystemLaunchMode.ForceDevelopment: return "开发预设";
                case LogSystemLaunchMode.ForceTesting: return "测试预设";
                case LogSystemLaunchMode.ForcePureStealth: return "纯净隐藏模式";
                default: return "跟随调试工具中心";
            }
        }

        private static string GetPresetChineseName(DebugPresetKind preset)
        {
            switch (preset)
            {
                case DebugPresetKind.Testing: return "测试预设";
                case DebugPresetKind.Release: return "正式预设";
                case DebugPresetKind.Development:
                default: return "开发预设";
            }
        }

        private void EnsureStyles()
        {
            if (mBannerTitleStyle == null)
            {
                mBannerTitleStyle = new GUIStyle(EditorStyles.boldLabel)
                {
                    fontSize = 14,
                    alignment = TextAnchor.MiddleLeft,
                    normal = { textColor = new Color(0.95f, 0.97f, 0.99f, 1f) }
                };
            }
            if (mBannerSubStyle == null)
            {
                mBannerSubStyle = new GUIStyle(EditorStyles.miniLabel)
                {
                    fontSize = 11,
                    alignment = TextAnchor.MiddleLeft,
                    normal = { textColor = new Color(0.62f, 0.70f, 0.80f, 1f) }
                };
            }
            if (mSummaryTitleStyle == null)
            {
                mSummaryTitleStyle = new GUIStyle(EditorStyles.boldLabel)
                {
                    fontSize = 11,
                    normal = { textColor = new Color(0.86f, 0.94f, 1f, 1f) }
                };
            }
            if (mSummaryLineStyle == null)
            {
                mSummaryLineStyle = new GUIStyle(EditorStyles.wordWrappedMiniLabel)
                {
                    fontSize = 11,
                    normal = { textColor = new Color(0.74f, 0.82f, 0.92f, 1f) }
                };
            }
            if (mGroupHeaderStyle == null)
            {
                mGroupHeaderStyle = new GUIStyle(EditorStyles.boldLabel)
                {
                    fontSize = 11,
                    wordWrap = true,
                    normal = { textColor = new Color(0.78f, 0.86f, 0.95f, 1f) }
                };
            }
        }
    }
}
