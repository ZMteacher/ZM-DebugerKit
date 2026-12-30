using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace ZM.DebugerKit
{
    /// <summary>
    /// F01 商业版可视化配置中心（方案 A · 深邃石墨蓝 × ZMAsset 同款商业 IMGUI 管线）：
    /// - 全部中文字体走 Unity EditorStyles.label 原生点阵对齐渲染（零 UI Toolkit CJK 混排与发虚）
    /// - 全部圆角卡片/状态胶囊/拨动开关/按钮/暗色弹窗采用 4x4 MSAA 超采样九宫贴图绘制
    /// - 打开窗口绝不静默修改场景、宏或资产；仅在用户显式点击确认/保存时应用改动
    /// </summary>
    internal sealed class ZMDebugKitControlCenterWindow : EditorWindow
    {
        private const float HeaderHeight = 62f;
        private const float FooterHeight = 52f;
        private const float SidebarWidth = 196f;

        private enum PageTab
        {
            Basic = 0,
            LogLevel = 1,
            StorageAndHistory = 2,
            Developers = 3,
            Modules = 4,
            PerfAndSnapshots = 5,
            Panel = 6,
            ReleaseCheck = 7
        }

        private sealed class PresetDiffItem
        {
            public string Label;
            public string Before;
            public string After;
        }

        private static readonly string[] PageLabels =
        {
            "基础与预设",
            "日志等级",
            "文件与历史",
            "开发者与颜色",
            "业务模块",
            "性能与快照",
            "调试面板",
            "发布检查"
        };

        private static readonly DebugIconId[] PageIcons =
        {
            DebugIconId.Sliders,
            DebugIconId.Filter,
            DebugIconId.File,
            DebugIconId.Users,
            DebugIconId.Layers,
            DebugIconId.Perf,
            DebugIconId.System,
            DebugIconId.Shield
        };

        private static readonly LogLevel[] AllLogLevels =
        {
            LogLevel.Trace,
            LogLevel.Debug,
            LogLevel.Info,
            LogLevel.Warning,
            LogLevel.Error,
            LogLevel.Fatal,
            LogLevel.Off
        };

        private static readonly string[] AllLogLevelNames =
        {
            "Trace", "Debug", "Info", "Warning", "Error", "Fatal", "Off"
        };

        private static readonly LogColor[] SelectableLogColors =
        {
            LogColor.Blue,
            LogColor.Cyan,
            LogColor.Darkblue,
            LogColor.Green,
            LogColor.Grey,
            LogColor.Orange,
            LogColor.Purple,
            LogColor.Magenta,
            LogColor.Red,
            LogColor.Yellow
        };

        private static readonly string[] SelectableLogColorNames =
        {
            "Blue", "Cyan", "Darkblue", "Green", "Grey", "Orange", "Purple", "Magenta", "Red", "Yellow"
        };

        private PageTab mCurrentTab = PageTab.Basic;
        private ZMDebugKitRuntimeSettings mDraftRuntime;
        private ZMDebugKitEditorSettings mDraftEditor;
        private bool mHasSavedRuntimeAsset;
        private bool mHasUnsavedChanges;

        private DebugPresetKind? mPreviewPreset;
        private readonly List<PresetDiffItem> mPresetDiffs = new List<PresetDiffItem>();
        private LogBuildValidationResult mLastValidationResult;

        private string mHistorySearch = string.Empty;
        private List<LogHistoryFileEntry> mAllHistoryFiles = new List<LogHistoryFileEntry>();
        private List<LogHistoryFileEntry> mHistoryFiles = new List<LogHistoryFileEntry>();
        private string mSelectedHistoryPath;
        private string mSelectedHistoryPreview;
        private string mCachedPreviewBodyRef;
        private int mCachedPreviewEstWidth = -1;
        private float mCachedPreviewEstHeight;
        private int mCachedPreviewFinalWidth = -1;
        private float mCachedPreviewFinalHeight;
        private float mViewportHeight;
        private float mCachedHistoryCardTopY = -1f;

        private LogBuildValidationResult mCachedReportResultRef;
        private string mCachedReportText;
        private int mCachedReportWidth = -1;
        private float mCachedReportHeight;

        private double mNextHeaderMacroRefreshAt;
        private BuildTarget mCachedActiveTarget;
        private BuildTargetGroup mCachedActiveGroup;
        private bool mCachedOpenLogMacro;
        private string mCachedPlatformText = string.Empty;

        private string mPrePlayUnsavedRuntimeJson;
        private string mPrePlayUnsavedEditorJson;
        private bool mPrePlayHadUnsavedChanges;

        private string mNewModuleName = "Network";
        private string mStatusBanner;
        private MessageType mStatusBannerType = MessageType.Info;

        // 滚动位置
        private Vector2 mPageScroll;
        private Vector2 mHistoryListScroll;
        private Vector2 mHistoryPreviewScroll;

        // 数值输入文本缓冲（避免编辑中途被立即格式化打断输入）与非法输入标记
        private readonly Dictionary<string, string> mNumericInputBuffers = new Dictionary<string, string>();
        private readonly HashSet<string> mInvalidNumericBufferKeys = new HashSet<string>(StringComparer.Ordinal);

        [MenuItem("ZM/DebugKit/调试工具中心", priority = 10)]
        public static void OpenControlCenter()
        {
            ZMDebugKitControlCenterWindow window = GetWindow<ZMDebugKitControlCenterWindow>("ZMDebugKit 调试工具中心");
            Texture2D logo = ControlCenterUIKit.LoadBrandLogo();
            if (logo != null)
            {
                window.titleContent = new GUIContent("ZMDebugKit 调试工具中心", logo);
            }
            window.minSize = new Vector2(880f, 560f);
            if (window.position.width < 880f)
            {
                window.position = CenteredRect(1080f, 700f);
            }
            window.Show();
        }

        [MenuItem("ZM/DebugKit/打开日志目录", priority = 25)]
        public static void OpenLogDirectory()
        {
            string rawDir = Application.persistentDataPath;
            if (string.IsNullOrWhiteSpace(rawDir))
            {
                EditorUtility.DisplayDialog("无法定位日志目录", "当前环境未返回有效的 Application.persistentDataPath。", "确定");
                return;
            }

            string logDir = Path.GetFullPath(rawDir);
            if (!Directory.Exists(logDir))
            {
                bool create = EditorUtility.DisplayDialog(
                    "ZMDebugKit 日志目录尚未创建",
                    $"当前日志目录不存在：\n{logDir}\n\n通常在首次运行并启用 logSave=true 后会自动创建。是否立即创建并打开该目录？",
                    "创建并打开",
                    "取消");
                if (!create)
                {
                    return;
                }

                try
                {
                    Directory.CreateDirectory(logDir);
                }
                catch (Exception ex)
                {
                    EditorUtility.DisplayDialog("创建目录失败", ex.Message, "确定");
                    return;
                }
            }

            OpenFolderInFileManager(logDir);
        }

        private static void OpenFolderInFileManager(string fullDirPath)
        {
            try
            {
                string normalized = Path.GetFullPath(fullDirPath);
#if UNITY_EDITOR_WIN
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = normalized,
                    UseShellExecute = true
                });
#else
                EditorUtility.RevealInFinder(normalized);
#endif
            }
            catch
            {
                EditorUtility.RevealInFinder(fullDirPath);
            }
        }

        private static void RevealFileInFileManager(string fullFilePath)
        {
            if (string.IsNullOrWhiteSpace(fullFilePath))
            {
                return;
            }

            try
            {
                string normalized = Path.GetFullPath(fullFilePath);
#if UNITY_EDITOR_WIN
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"/select,\"{normalized}\"",
                    UseShellExecute = true
                });
#else
                EditorUtility.RevealInFinder(normalized);
#endif
            }
            catch
            {
                EditorUtility.RevealInFinder(fullFilePath);
            }
        }

        internal static void OpenHistoryLogTab()
        {
            ZMDebugKitControlCenterWindow window = GetWindow<ZMDebugKitControlCenterWindow>("ZMDebugKit 调试工具中心");
            Texture2D logo = ControlCenterUIKit.LoadBrandLogo();
            if (logo != null)
            {
                window.titleContent = new GUIContent("ZMDebugKit 调试工具中心", logo);
            }
            window.minSize = new Vector2(880f, 560f);
            window.mCurrentTab = PageTab.StorageAndHistory;
            window.RefreshHistoryFilesData();
            window.Show();
            window.Repaint();
        }

        private static Rect CenteredRect(float width, float height)
        {
            Rect main = EditorGUIUtility.GetMainWindowPosition();
            return new Rect(
                main.x + (main.width - width) * 0.5f,
                main.y + (main.height - height) * 0.5f,
                width,
                height);
        }

        private void OnEnable()
        {
            wantsMouseMove = true;
            ReloadDraftFromDisk();
            RefreshHistoryFilesData();
            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
            Undo.undoRedoPerformed -= OnUndoRedoPerformed;
            Undo.undoRedoPerformed += OnUndoRedoPerformed;
            ControlCenterAnim.Restart("ZMDK.Page", 0.16f);
        }

        private void OnDisable()
        {
            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
            Undo.undoRedoPerformed -= OnUndoRedoPerformed;
            if (mDraftRuntime != null)
            {
                DestroyImmediate(mDraftRuntime);
                mDraftRuntime = null;
            }
        }

        private void OnUndoRedoPerformed()
        {
            if (!Application.isPlaying && !mHasUnsavedChanges)
            {
                ReloadDraftFromDisk();
                Repaint();
            }
        }

        private void OnDestroy()
        {
            ControlCenterUIKit.DisposeResources();
        }

        private void OnPlayModeStateChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.ExitingEditMode)
            {
                mPrePlayHadUnsavedChanges = mHasUnsavedChanges && (mDraftRuntime != null || mDraftEditor != null);
                mPrePlayUnsavedRuntimeJson = (mHasUnsavedChanges && mDraftRuntime != null)
                    ? EditorJsonUtility.ToJson(mDraftRuntime)
                    : null;
                mPrePlayUnsavedEditorJson = (mHasUnsavedChanges && mDraftEditor != null)
                    ? JsonUtility.ToJson(mDraftEditor)
                    : null;
            }
            else if (state == PlayModeStateChange.EnteredPlayMode)
            {
                if (!mHasUnsavedChanges)
                {
                    SyncDraftFromLivePlaySession();
                }
                else
                {
                    ApplyDraftToLiveSessionIfPlaying();
                }
            }
            else if (state == PlayModeStateChange.ExitingPlayMode)
            {
                RefreshHistoryFilesData();
            }
            else if (state == PlayModeStateChange.EnteredEditMode)
            {
                if (mPrePlayHadUnsavedChanges)
                {
                    ReloadDraftFromDisk();
                    if (!string.IsNullOrEmpty(mPrePlayUnsavedRuntimeJson) && mDraftRuntime != null)
                    {
                        EditorJsonUtility.FromJsonOverwrite(mPrePlayUnsavedRuntimeJson, mDraftRuntime);
                        mDraftRuntime.hideFlags = HideFlags.HideAndDontSave;
                    }
                    if (!string.IsNullOrEmpty(mPrePlayUnsavedEditorJson) && mDraftEditor != null)
                    {
                        JsonUtility.FromJsonOverwrite(mPrePlayUnsavedEditorJson, mDraftEditor);
                        mDraftEditor.developers = mDraftEditor.developers ?? new List<DeveloperMappingEntry>();
                    }
                    mHasUnsavedChanges = true;
                    mPrePlayHadUnsavedChanges = false;
                    mPrePlayUnsavedRuntimeJson = null;
                    mPrePlayUnsavedEditorJson = null;
                }
                else
                {
                    ReloadDraftFromDisk();
                }
                RefreshHistoryFilesData();
            }
            Repaint();
        }

        private void SyncDraftFromLivePlaySession()
        {
            if (mDraftRuntime == null || Debuger.cfg == null)
            {
                return;
            }

            mDraftRuntime.EnsureProfilesInitialized();
            mDraftRuntime.presetKind = Debuger.ActivePresetKind;
            LogConfig live = Debuger.cfg;
            mDraftRuntime.openLog = live.openLog;
            mDraftRuntime.minLogLevel = Debuger.GetLogLevel();
            mDraftRuntime.logHeadFix = live.logHeadFix ?? "###";
            mDraftRuntime.openTime = live.openTime;
            mDraftRuntime.showThreadID = live.showThreadID;
            mDraftRuntime.showColorName = live.showColorName;
            mDraftRuntime.logSave = live.logSave;
            mDraftRuntime.showFPS = live.showFPS;
            mDraftRuntime.enableDuplicateErrorSummary = live.enableDuplicateErrorSummary;
            mDraftRuntime.duplicateSummaryWindowSeconds = live.duplicateSummaryWindowSeconds;
            mDraftRuntime.enableExceptionSnapshots = live.enableExceptionSnapshots;
            mDraftRuntime.snapshotIncludeError = live.snapshotIncludeError;
            mDraftRuntime.enableBuiltInSensitiveFilter = live.logFileFilter != null || live.snapshotAndExportFilter != null;
            mDraftRuntime.panelMode = live.panelMode;
            mDraftRuntime.enableShakeToToggle = live.enableShakeToToggle;
            mDraftRuntime.hideFloatingFpsCapsule = live.hideFloatingFpsCapsule;
            mDraftRuntime.viewerFontScale = DebugThemePalette.UserUiScale;
            mDraftRuntime.viewerFont = live.viewerFont;
            mDraftRuntime.showPerformanceOverlay = live.showPerformanceOverlay;
            mDraftRuntime.performanceDetailedMode = live.performanceDetailedMode;
            mDraftRuntime.dingTalkWebhookUrl = live.dingTalkWebhookUrl ?? string.Empty;
            mDraftRuntime.dingTalkSecret = live.dingTalkSecret ?? string.Empty;
            mDraftRuntime.SyncActiveProfileFromTopLevel();
            mNumericInputBuffers.Clear();
            mInvalidNumericBufferKeys.Clear();
        }

        private void ReloadDraftFromDisk()
        {
            if (mDraftRuntime != null)
            {
                DestroyImmediate(mDraftRuntime);
            }

            mDraftRuntime = CreateInstance<ZMDebugKitRuntimeSettings>();
            mDraftRuntime.hideFlags = HideFlags.HideAndDontSave;

            ZMDebugKitRuntimeSettings savedAsset = AssetDatabase.LoadAssetAtPath<ZMDebugKitRuntimeSettings>(ZMDebugKitRuntimeSettings.DefaultAssetPath);
            mHasSavedRuntimeAsset = savedAsset != null;
            if (savedAsset != null)
            {
                EditorUtility.CopySerialized(savedAsset, mDraftRuntime);
                mDraftRuntime.hideFlags = HideFlags.HideAndDontSave;
                mDraftRuntime.EnsureProfilesInitialized();
                mDraftRuntime.LoadTopLevelFromProfile(mDraftRuntime.presetKind);
            }
            else
            {
                // 首次配置默认开启「按构建环境自动匹配预设」（Editor -> 开发 / DevBuild -> 测试 / Release -> 正式）
                mDraftRuntime.environmentRouting = DebugEnvironmentRoutingMode.AutoByBuildEnvironment;
                mDraftRuntime.ResetAllProfilesToDefault();
            }

            mDraftEditor = ZMDebugKitEditorSettings.LoadOrDefault();
            mHasUnsavedChanges = false;
            mPreviewPreset = null;
            mPresetDiffs.Clear();
            mNumericInputBuffers.Clear();
            mInvalidNumericBufferKeys.Clear();
            mNextHeaderMacroRefreshAt = 0d;
        }

        private void RefreshCachedTargetAndMacroState()
        {
            BuildTarget target = EditorUserBuildSettings.activeBuildTarget;
            double now = EditorApplication.timeSinceStartup;
            if (now < mNextHeaderMacroRefreshAt && target == mCachedActiveTarget && !string.IsNullOrEmpty(mCachedPlatformText))
            {
                return;
            }

            mNextHeaderMacroRefreshAt = now + 0.25d;
            mCachedActiveTarget = target;
            mCachedActiveGroup = BuildPipeline.GetBuildTargetGroup(target);
            mCachedOpenLogMacro = ScriptingDefineSymbols.HasScriptingDefineSymbol(mCachedActiveGroup, LogEditor.OpenLogSymbol);
            string backendLabel = FormatScriptingBackendLabel(mCachedActiveGroup);
            mCachedPlatformText = string.IsNullOrEmpty(backendLabel)
                ? FormatTargetLabel(target)
                : $"{FormatTargetLabel(target)} · {backendLabel}";
        }

        private void OnGUI()
        {
            ControlCenterAnim.BindHostWindow(this);
            if (mDraftRuntime == null || mDraftEditor == null)
            {
                ReloadDraftFromDisk();
                RefreshHistoryFilesData();
            }
            else if (mHistoryFiles == null)
            {
                RefreshHistoryFilesData();
            }

            RefreshCachedTargetAndMacroState();

            ControlCenterUIKit.EnsureStyles();
            if (Event.current.type == EventType.MouseMove)
            {
                Repaint();
            }

            float w = position.width;
            float h = position.height;
            float middleH = Mathf.Max(100f, h - HeaderHeight - FooterHeight);

            EditorGUI.DrawRect(new Rect(0f, 0f, w, h), ControlCenterUIKit.Canvas);

            DrawHeader(new Rect(0f, 0f, w, HeaderHeight));
            DrawSidebar(new Rect(0f, HeaderHeight, SidebarWidth, middleH));
            DrawMainViewport(new Rect(SidebarWidth, HeaderHeight, Mathf.Max(200f, w - SidebarWidth), middleH));
            DrawFooter(new Rect(0f, h - FooterHeight, w, FooterHeight));
        }

        // ==================== 顶部商业状态栏 ====================
        private void DrawHeader(Rect rect)
        {
            EditorGUI.DrawRect(rect, ControlCenterUIKit.Surface);
            EditorGUI.DrawRect(new Rect(rect.x, rect.yMax - 1f, rect.width, 1f), ControlCenterUIKit.Border);

            // 左侧几何光棱 Z 品牌 Logo（缺失时优雅回退内置护盾矢量图标）
            Texture2D brandLogo = ControlCenterUIKit.LoadBrandLogo();
            if (brandLogo != null)
            {
                Rect logoRect = new Rect(14f, rect.y + 12f, 38f, 38f);
                GUI.DrawTexture(logoRect, brandLogo, ScaleMode.ScaleToFit, true);
            }
            else
            {
                Rect iconBox = new Rect(16f, rect.y + 14f, 34f, 34f);
                GUI.Box(iconBox, GUIContent.none, ControlCenterUIKit.IconBadgeBox);
                ControlCenterUIKit.DrawIcon(new Rect(iconBox.x + 8f, iconBox.y + 8f, 18f, 18f), DebugIconId.Shield, ControlCenterUIKit.AccentHover);
            }

            // 标题 + v1.6.0 徽章
            const string titleText = "ZMDebugKit 调试工具中心";
            float titleW = Mathf.Ceil(ControlCenterUIKit.HeaderTitle.CalcSize(new GUIContent(titleText)).x) + 4f;
            GUI.Label(new Rect(60f, rect.y + 11f, titleW, 22f), titleText, ControlCenterUIKit.HeaderTitle);

            float verW = ControlCenterUIKit.MeasureTagBadgeWidth("v1.6.0");
            ControlCenterUIKit.DrawTagBadge(new Rect(60f + titleW + 6f, rect.y + 12f, verW, 20f), "v1.6.0", ControlCenterTone.Accent);

            // 当前编辑/生效环境档案标识徽章（切到任意左侧页签都一目了然）
            string presetTag = (Application.isPlaying ? "会话：" : "档案：") + GetPresetChineseName(mDraftRuntime.presetKind);
            ControlCenterTone presetTone = mDraftRuntime.presetKind == DebugPresetKind.Release
                ? ControlCenterTone.Warning
                : (mDraftRuntime.presetKind == DebugPresetKind.Testing ? ControlCenterTone.Accent : ControlCenterTone.Success);
            float presetTagW = ControlCenterUIKit.MeasureTagBadgeWidth(presetTag);
            ControlCenterUIKit.DrawTagBadge(new Rect(60f + titleW + 6f + verW + 6f, rect.y + 12f, presetTagW, 20f), presetTag, presetTone);

            // 副标题
            string subText = Application.isPlaying
                ? "运行中 · 调节立即生效于当前会话，退出播放自动还原，不回写项目资产"
                : "编辑态 · 显式保存才落盘 · 零侵入三步接入";
            GUI.Label(new Rect(60f, rect.y + 34f, Mathf.Max(180f, rect.width - 420f), 18f), subText, ControlCenterUIKit.HeaderSubtitle);

            // 右侧 3 枚自动测宽圆形端帽状态胶囊（复用 0.25s 节流缓存，避免 MouseMove 逐像素查询 PlayerSettings）
            bool openLogMacro = mCachedOpenLogMacro;
            string platformText = mCachedPlatformText;
            string macroText = openLogMacro ? "OPEN_LOG 已开启" : "OPEN_LOG 已关闭";
            string sourceText = "来源：" + GetEffectiveSourceText();

            float w3 = ControlCenterUIKit.MeasureStatusPillWidth(sourceText, hasDot: false);
            float w2 = ControlCenterUIKit.MeasureStatusPillWidth(macroText, hasDot: true);
            float w1 = ControlCenterUIKit.MeasureStatusPillWidth(platformText, hasDot: true);

            float pillY = rect.y + (rect.height - 24f) * 0.5f;
            float rightX = rect.xMax - 16f;
            float minLeftX = 60f + titleW + verW + presetTagW + 30f;

            if (rightX - w3 >= minLeftX)
            {
                rightX -= w3;
                ControlCenterUIKit.DrawStatusPill(new Rect(rightX, pillY, w3, 24f), sourceText, ControlCenterTone.Neutral);
                rightX -= 8f;
            }
            if (rightX - w2 >= minLeftX)
            {
                rightX -= w2;
                ControlCenterUIKit.DrawStatusPill(
                    new Rect(rightX, pillY, w2, 24f),
                    macroText,
                    openLogMacro ? ControlCenterTone.Success : ControlCenterTone.Warning,
                    openLogMacro ? ControlCenterUIKit.Success : ControlCenterUIKit.Warning);
                rightX -= 8f;
            }
            if (rightX - w1 >= minLeftX)
            {
                rightX -= w1;
                ControlCenterUIKit.DrawStatusPill(new Rect(rightX, pillY, w1, 24f), platformText, ControlCenterTone.Neutral, ControlCenterUIKit.Accent);
            }
        }

        // ==================== 左侧 8 页导航栏 + 底部快捷动作 ====================
        private void DrawSidebar(Rect rect)
        {
            EditorGUI.DrawRect(rect, ControlCenterUIKit.Sidebar);
            EditorGUI.DrawRect(new Rect(rect.xMax - 1f, rect.y, 1f, rect.height), ControlCenterUIKit.Border);

            float y = rect.y + 12f;
            for (int i = 0; i < PageLabels.Length; i++)
            {
                PageTab tab = (PageTab)i;
                Rect itemRect = new Rect(rect.x + 10f, y, rect.width - 20f, 36f);
                bool active = mCurrentTab == tab;
                bool hovered = itemRect.Contains(Event.current.mousePosition);

                float selAnim = ControlCenterAnim.Tween($"ZMDK.Nav.Sel.{i}", active ? 1f : 0f, 0.16f);
                float hovAnim = ControlCenterAnim.Tween($"ZMDK.Nav.Hov.{i}", hovered && !active ? 1f : 0f, 0.11f);

                if (hovAnim > 0.001f)
                {
                    EditorGUI.DrawRect(itemRect, new Color(1f, 1f, 1f, 0.045f * hovAnim));
                }
                if (selAnim > 0.001f)
                {
                    Color selBg = ControlCenterUIKit.NavSelectedBg;
                    EditorGUI.DrawRect(itemRect, new Color(selBg.r, selBg.g, selBg.b, selAnim));
                    Color acc = ControlCenterUIKit.Accent;
                    EditorGUI.DrawRect(
                        new Rect(itemRect.x, itemRect.y + 6f, Mathf.Lerp(1f, 3f, selAnim), itemRect.height - 12f),
                        new Color(acc.r, acc.g, acc.b, selAnim));
                }

                Color iconColor = active ? ControlCenterUIKit.AccentHover : ControlCenterUIKit.TextMuted;
                ControlCenterUIKit.DrawIcon(new Rect(itemRect.x + 12f, itemRect.y + 10f, 16f, 16f), PageIcons[i], iconColor);

                GUI.Label(
                    new Rect(itemRect.x + 36f, itemRect.y, itemRect.width - 54f, itemRect.height),
                    PageLabels[i],
                    active ? ControlCenterUIKit.NavLabelSelected : ControlCenterUIKit.NavLabel);

                if (tab == PageTab.ReleaseCheck)
                {
                    Color dotCol = mLastValidationResult == null
                        ? ControlCenterUIKit.Success
                        : (mLastValidationResult.HasErrors
                            ? ControlCenterUIKit.Danger
                            : (mLastValidationResult.HasWarnings ? ControlCenterUIKit.Warning : ControlCenterUIKit.Success));
                    ControlCenterUIKit.DrawDot(new Rect(itemRect.xMax - 17f, itemRect.y + 14.5f, 7f, 7f), dotCol);
                }

                EditorGUIUtility.AddCursorRect(itemRect, MouseCursor.Link);
                if (GUI.Button(itemRect, GUIContent.none, GUIStyle.none))
                {
                    if (mCurrentTab != tab)
                    {
                        mCurrentTab = tab;
                        mPageScroll = Vector2.zero;
                        if (mCurrentTab == PageTab.StorageAndHistory)
                        {
                            RefreshHistoryFilesData();
                        }
                        GUI.FocusControl(null);
                        ControlCenterAnim.Restart("ZMDK.Page", 0.16f);
                        Repaint();
                    }
                }

                y += 39f;
            }

            // 底部快捷动作区（固定贴底，小窗口下绝不与导航重叠）
            float quickY = Mathf.Max(y + 12f, rect.yMax - 126f);
            EditorGUI.DrawRect(new Rect(rect.x + 12f, quickY, rect.width - 24f, 1f), ControlCenterUIKit.Border);
            quickY += 8f;

            GUI.Label(new Rect(rect.x + 18f, quickY, rect.width - 36f, 18f), "快捷动作", ControlCenterUIKit.QuickActionTitle);
            quickY += 22f;

            DrawSidebarQuickAction(new Rect(rect.x + 10f, quickY, rect.width - 20f, 28f), "打开日志目录", DebugIconId.Folder, () =>
            {
                EditorApplication.delayCall += OpenLogDirectory;
            });
            quickY += 30f;

            DrawSidebarQuickAction(new Rect(rect.x + 10f, quickY, rect.width - 20f, 28f), "打开日志系统", DebugIconId.Play, () =>
            {
                EditorApplication.delayCall += () =>
                {
                    LogEditor.LoadReport();
                    if (this != null)
                    {
                        mNextHeaderMacroRefreshAt = 0d;
                        SetBanner("已执行 ZM/DebugKit/打开日志系统（已启用 OPEN_LOG 宏，挂载 LogSystem 或调用 Debuger.InitLog() 即可使用）。", MessageType.Info);
                    }
                };
            });
            quickY += 30f;

            DrawSidebarQuickAction(new Rect(rect.x + 10f, quickY, rect.width - 20f, 28f), "关闭日志系统", DebugIconId.Close, () =>
            {
                EditorApplication.delayCall += () =>
                {
                    LogEditor.CloseReport();
                    if (this != null)
                    {
                        mNextHeaderMacroRefreshAt = 0d;
                        SetBanner("已执行 ZM/DebugKit/关闭日志系统（已移除 OPEN_LOG 宏并清理场景内残留调试面板，不自动保存场景）。", MessageType.Info);
                    }
                };
            });
        }

        private void DrawSidebarQuickAction(Rect rect, string label, DebugIconId icon, Action onClick)
        {
            bool hovered = rect.Contains(Event.current.mousePosition);
            if (hovered)
            {
                EditorGUI.DrawRect(rect, new Color(1f, 1f, 1f, 0.055f));
            }
            ControlCenterUIKit.DrawIcon(new Rect(rect.x + 10f, rect.y + 7f, 14f, 14f), icon, hovered ? ControlCenterUIKit.TextPrimary : ControlCenterUIKit.TextMuted);
            GUI.Label(new Rect(rect.x + 32f, rect.y, rect.width - 38f, rect.height), label, ControlCenterUIKit.QuickActionLabel);
            EditorGUIUtility.AddCursorRect(rect, MouseCursor.Link);
            if (GUI.Button(rect, GUIContent.none, GUIStyle.none))
            {
                GUI.FocusControl(null);
                onClick?.Invoke();
                Repaint();
            }
        }

        // ==================== 底部固定操作栏 ====================
        private void DrawFooter(Rect rect)
        {
            EditorGUI.DrawRect(rect, ControlCenterUIKit.Surface);
            EditorGUI.DrawRect(new Rect(rect.x, rect.y, rect.width, 1f), ControlCenterUIKit.Border);

            Color dotColor;
            string statusText;
            bool curMacroOn = mCachedOpenLogMacro;
            bool targetMacroOn = mDraftRuntime.presetKind != DebugPresetKind.Release;
            bool pendingMacroSync = curMacroOn != targetMacroOn;

            if (mHasUnsavedChanges || pendingMacroSync)
            {
                dotColor = ControlCenterUIKit.Warning;
                if (pendingMacroSync)
                {
                    statusText = targetMacroOn
                        ? "有未保存修改（点击「保存配置」落盘并开启 OPEN_LOG 宏）"
                        : "有未保存修改（点击「保存配置」落盘并移除 OPEN_LOG 宏）";
                }
                else
                {
                    statusText = "有未保存修改（编辑态不会自动落盘，点击「保存配置」生效）";
                }
            }
            else if (mHasSavedRuntimeAsset)
            {
                dotColor = ControlCenterUIKit.Success;
                statusText = "已同步项目配置资产 · 开发者名单仅保存于编辑器侧";
            }
            else
            {
                dotColor = ControlCenterUIKit.TextMuted;
                statusText = "使用内置默认配置（未生成额外资产）";
            }

            ControlCenterUIKit.DrawDot(new Rect(18f, rect.y + (rect.height - 8f) * 0.5f, 8f, 8f), dotColor);
            GUI.Label(new Rect(34f, rect.y, Mathf.Max(140f, rect.width - 356f), rect.height), statusText, ControlCenterUIKit.FooterStatusLabel);

            float btnY = rect.y + (rect.height - 32f) * 0.5f;
            float saveW = 108f;
            float cancelW = 86f;
            float resetW = 86f;

            Rect saveRect = new Rect(rect.xMax - 16f - saveW, btnY, saveW, 32f);
            Rect cancelRect = new Rect(saveRect.x - 8f - cancelW, btnY, cancelW, 32f);
            Rect resetRect = new Rect(cancelRect.x - 8f - resetW, btnY, resetW, 32f);

            if (ControlCenterUIKit.DrawButton(resetRect, "恢复默认", primary: false))
            {
                GUI.FocusControl(null);
                mDraftRuntime.ResetAllProfilesToDefault();
                mDraftRuntime.modules.Clear();
                mPreviewPreset = null;
                mPresetDiffs.Clear();
                mNumericInputBuffers.Clear();
                mInvalidNumericBufferKeys.Clear();
                MarkChanged();
                SetBanner("草稿已恢复为内置默认值（尚未写入磁盘，点击“保存配置”生效）。", MessageType.Info);
            }

            if (ControlCenterUIKit.DrawButton(cancelRect, "取消修改", primary: false))
            {
                GUI.FocusControl(null);
                ReloadDraftFromDisk();
                SetBanner("已放弃未保存修改。", MessageType.Info);
            }

            string saveTip = Application.isPlaying
                ? "运行态下修改仅影响当前会话，退出播放后再保存项目资产。"
                : "保存运行时资产与编辑器配置";
            if (ControlCenterUIKit.DrawButton(saveRect, "保存配置", primary: true, icon: DebugIconId.Check, enabled: !Application.isPlaying, tooltip: saveTip))
            {
                GUI.FocusControl(null);
                EditorApplication.delayCall += () =>
                {
                    if (this != null) SaveDraftToProject();
                };
            }
        }

        // ==================== 主内容滚动视口 ====================
        private void DrawMainViewport(Rect rect)
        {
            mViewportHeight = rect.height;
            float prevContentWidth = ControlCenterUIKit.CurrentContentWidth;
            ControlCenterUIKit.CurrentContentWidth = Mathf.Max(260f, rect.width - 60f);
            GUILayout.BeginArea(rect);
            float pageProgress = ControlCenterAnim.Tween("ZMDK.Page", 1f, 0.16f);
            Color prevGuiColor = GUI.color;
            Matrix4x4 prevMatrix = GUI.matrix;
            if (pageProgress < 0.999f)
            {
                GUI.color = new Color(prevGuiColor.r, prevGuiColor.g, prevGuiColor.b, prevGuiColor.a * Mathf.Lerp(0.45f, 1f, pageProgress));
                GUI.matrix = Matrix4x4.TRS(new Vector3((1f - pageProgress) * 10f, 0f, 0f), Quaternion.identity, Vector3.one) * prevMatrix;
            }

            mPageScroll = EditorGUILayout.BeginScrollView(mPageScroll, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            GUILayout.Space(18f);
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Space(22f);
                using (new EditorGUILayout.VerticalScope(GUILayout.ExpandWidth(true)))
                {
                    if (!string.IsNullOrEmpty(mStatusBanner))
                    {
                        ControlCenterTone bannerTone = mStatusBannerType == MessageType.Error
                            ? ControlCenterTone.Danger
                            : (mStatusBannerType == MessageType.Warning ? ControlCenterTone.Warning : ControlCenterTone.Accent);
                        DebugIconId bannerIcon = mStatusBannerType == MessageType.Error
                            ? DebugIconId.Error
                            : (mStatusBannerType == MessageType.Warning ? DebugIconId.Warning : DebugIconId.Info);

                        ControlCenterUIKit.DrawAlertCard(mStatusBanner, bannerTone, bannerIcon, () =>
                        {
                            mStatusBanner = null;
                            Repaint();
                        });
                        GUILayout.Space(14f);
                    }

                    switch (mCurrentTab)
                    {
                        case PageTab.Basic: DrawBasicPage(); break;
                        case PageTab.LogLevel: DrawLogLevelPage(); break;
                        case PageTab.StorageAndHistory: DrawStorageAndHistoryPage(); break;
                        case PageTab.Developers: DrawDevelopersPage(); break;
                        case PageTab.Modules: DrawModulesPage(); break;
                        case PageTab.PerfAndSnapshots: DrawPerfAndSnapshotsPage(); break;
                        case PageTab.Panel: DrawPanelPage(); break;
                        case PageTab.ReleaseCheck: DrawReleaseCheckPage(); break;
                    }

                    GUILayout.Space(20f);
                }
                GUILayout.Space(22f);
            }
            EditorGUILayout.EndScrollView();

            GUI.matrix = prevMatrix;
            GUI.color = prevGuiColor;
            GUILayout.EndArea();
            ControlCenterUIKit.CurrentContentWidth = prevContentWidth;
        }

        // ==================== Page 1: 基础与预设 ====================
        private void DrawBasicPage()
        {
            bool autoMode = mDraftRuntime.environmentRouting == DebugEnvironmentRoutingMode.AutoByBuildEnvironment;

            ControlCenterUIKit.DrawSectionHeader(
                "环境路由与自动初始化",
                "调试工具中心为唯一配置源：保存后 Debuger.InitLog() 与 LogSystem 自动按环境生效");

            // 全局配置卡：仅包含跨环境全局项（环境路由 + 免挂自动初始化）
            const float routeCardH = 136f;
            Rect routeCard = GUILayoutUtility.GetRect(10f, routeCardH, GUILayout.ExpandWidth(true), GUILayout.Height(routeCardH));
            GUI.Box(routeCard, GUIContent.none, ControlCenterUIKit.CardBox);
            float rx = routeCard.x + 16f;
            float rw = routeCard.width - 32f;
            float ry = routeCard.y + 12f;

            GUI.Label(new Rect(rx, ry, rw, 20f), "启动预设选择策略 (environmentRouting)", ControlCenterUIKit.RowTitleBold);
            float modeGap = 10f;
            float modeBtnW = Mathf.Floor((rw - modeGap) * 0.5f);
            if (ControlCenterUIKit.DrawButton(
                new Rect(rx, ry + 26f, modeBtnW, 30f),
                "按构建环境自动匹配预设（推荐）",
                primary: autoMode))
            {
                if (!autoMode)
                {
                    mDraftRuntime.EnsureProfilesInitialized();
                    mDraftRuntime.SyncActiveProfileFromTopLevel();
                    mDraftRuntime.environmentRouting = DebugEnvironmentRoutingMode.AutoByBuildEnvironment;
                    mPreviewPreset = null;
                    mPresetDiffs.Clear();
                    MarkChanged();
                }
            }
            if (ControlCenterUIKit.DrawButton(
                new Rect(rx + modeBtnW + modeGap, ry + 26f, rw - modeBtnW - modeGap, 30f),
                "固定使用单一预设",
                primary: !autoMode))
            {
                if (autoMode)
                {
                    mDraftRuntime.environmentRouting = DebugEnvironmentRoutingMode.FixedPreset;
                    mPreviewPreset = null;
                    mPresetDiffs.Clear();
                    MarkChanged();
                }
            }

            EditorGUI.DrawRect(new Rect(rx, ry + 64f, rw, 1f), ControlCenterUIKit.Divider);
            DrawRectToggleRow(
                new Rect(rx, ry + 66f, rw, 56f),
                "免挂 LogSystem 自动初始化 (autoInitializeOnStartup)",
                "开启后无需在首场景挂载 LogSystem 或手写 Debuger.InitLog()，首场景加载前自动按本中心配置初始化",
                mDraftRuntime.autoInitializeOnStartup,
                "basic.autoInit",
                false,
                v => { mDraftRuntime.autoInitializeOnStartup = v; MarkChanged(); });

            GUILayout.Space(14f);

            string presetSub = autoMode
                ? $"当前生效视图：「{GetPresetChineseName(mDraftRuntime.presetKind)}」（自由切换零编译卡顿，点击右下角「保存配置」时统一落盘并同步 OPEN_LOG 宏）"
                : "先预览差异，再显式应用到草稿，点击「保存配置」时统一落盘并同步 OPEN_LOG 宏";
            ControlCenterUIKit.DrawSectionHeader("环境预设", presetSub);

            // 3 张等宽商业预设卡片
            Rect cardsRowRect = GUILayoutUtility.GetRect(10f, 162f, GUILayout.ExpandWidth(true), GUILayout.Height(162f));
            const float gap = 12f;
            float cardW = Mathf.Floor((cardsRowRect.width - gap * 2f) / 3f);

            DrawPresetCard(
                new Rect(cardsRowRect.x, cardsRowRect.y, cardW, cardsRowRect.height),
                DebugPresetKind.Development,
                DebugIconId.Sliders,
                "开发预设",
                autoMode ? "Editor 命中" : "详细调试",
                ControlCenterTone.Neutral,
                autoMode ? mDraftRuntime.FormatProfileSummary(DebugPresetKind.Development) : "全级别 Trace · 现代磨砂面板 · 本地落盘");

            DrawPresetCard(
                new Rect(cardsRowRect.x + cardW + gap, cardsRowRect.y, cardW, cardsRowRect.height),
                DebugPresetKind.Testing,
                DebugIconId.Flask,
                "测试预设",
                autoMode ? "DevBuild 命中" : "推荐联调",
                ControlCenterTone.Accent,
                autoMode ? mDraftRuntime.FormatProfileSummary(DebugPresetKind.Testing) : "Debug 等级 · 错误汇总 · 异常快照 · 内置脱敏");

            DrawPresetCard(
                new Rect(cardsRowRect.x + (cardW + gap) * 2f, cardsRowRect.y, cardsRowRect.width - (cardW + gap) * 2f, cardsRowRect.height),
                DebugPresetKind.Release,
                DebugIconId.Shield,
                "正式预设",
                autoMode ? "Release 命中" : "上线安全",
                ControlCenterTone.Warning,
                autoMode ? mDraftRuntime.FormatProfileSummary(DebugPresetKind.Release) : "关闭日志与面板 · 移除宏 · 自动发布体检");

            GUILayout.Space(14f);

            // 预设差异预览条
            if (mPreviewPreset.HasValue)
            {
                DrawPresetDiffPanel(mPreviewPreset.Value);
                GUILayout.Space(16f);
            }

            // 基础开关与输出格式（双列商业卡片，按所选环境档案完全独立保存）
            string basicToggleSub = autoMode
                ? $"当前作用于「{GetPresetChineseName(mDraftRuntime.presetKind)}」独立档案，与其余环境预设互不串扰"
                : "当前作用于固定预设配置";
            ControlCenterUIKit.DrawSectionHeader("基础开关与输出格式", basicToggleSub);

            const float cardPadV = 8f;
            const float cardPadH = 16f;
            const float rowH = 56f;
            float toggleCardH = cardPadV * 2f + rowH * 4f;
            Rect cardRect = GUILayoutUtility.GetRect(10f, toggleCardH, GUILayout.ExpandWidth(true), GUILayout.Height(toggleCardH));
            GUI.Box(cardRect, GUIContent.none, ControlCenterUIKit.CardBox);

            float innerW = cardRect.width - cardPadH * 2f;
            float colGap = 36f;
            float colW = (innerW - colGap) * 0.5f;
            float leftX = cardRect.x + cardPadH;
            float rightX = leftX + colW + colGap;
            float startY = cardRect.y + cardPadV;

            // 中间竖向分割线（仅跨越前 3 行双列区域）
            EditorGUI.DrawRect(new Rect(leftX + colW + colGap * 0.5f, cardRect.y + 12f, 1f, rowH * 3f - 10f), ControlCenterUIKit.Divider);

            // 左列 3 项开关
            DrawRectToggleRow(new Rect(leftX, startY, colW, rowH), "启用运行时日志 (openLog)", "关闭后抑制 Debuger 与 ProtoBuffConvert 输出", mDraftRuntime.openLog, "basic.openLog", true, v => { mDraftRuntime.openLog = v; MarkChanged(); });
            DrawRectToggleRow(new Rect(leftX, startY + rowH, colW, rowH), "显示时间戳 (openTime)", "正文前附加 HH:mm:ss-fff 时间", mDraftRuntime.openTime, "basic.openTime", true, v => { mDraftRuntime.openTime = v; MarkChanged(); });
            DrawRectToggleRow(new Rect(leftX, startY + rowH * 2f, colW, rowH), "显示线程 ID (showThreadID)", "便于定位多线程日志来源", mDraftRuntime.showThreadID, "basic.showThreadID", false, v => { mDraftRuntime.showThreadID = v; MarkChanged(); });

            // 右列 2 项开关 + 日志前缀输入
            DrawRectToggleRow(new Rect(rightX, startY, colW, rowH), "显示颜色名称 (showColorName)", "正文中显示绑定开发者名或颜色标签", mDraftRuntime.showColorName, "basic.showColorName", true, v => { mDraftRuntime.showColorName = v; MarkChanged(); });
            DrawRectToggleRow(new Rect(rightX, startY + rowH, colW, rowH), "显示默认 FPS (showFPS)", "修改后需重新 InitLog 生效", mDraftRuntime.showFPS, "basic.showFPS", true, v => { mDraftRuntime.showFPS = v; MarkChanged(); });

            Rect prefixRect = new Rect(rightX, startY + rowH * 2f, colW, rowH);
            float inputW = 112f;
            float prefixTextW = Mathf.Max(60f, prefixRect.width - inputW - 12f);
            GUI.Label(new Rect(prefixRect.x, prefixRect.y + 8f, prefixTextW, 20f), "日志前缀 (logHeadFix)", ControlCenterUIKit.RowTitle);
            GUI.Label(new Rect(prefixRect.x, prefixRect.y + 29f, prefixTextW, 20f), "默认 ### 兼容旧版格式", ControlCenterUIKit.RowSubtitle);
            string nextPrefix = ControlCenterUIKit.DrawTextField(
                new Rect(prefixRect.xMax - inputW, prefixRect.y + (rowH - 28f) * 0.5f, inputW, 28f),
                mDraftRuntime.logHeadFix,
                "field.logHeadFix");
            if (!string.Equals(nextPrefix, mDraftRuntime.logHeadFix, StringComparison.Ordinal))
            {
                mDraftRuntime.logHeadFix = nextPrefix;
                MarkChanged();
            }

            // 第 4 行整宽：内置敏感词脱敏（按当前环境档案独立保存）
            EditorGUI.DrawRect(new Rect(leftX, startY + rowH * 3f, innerW, 1f), ControlCenterUIKit.Divider);
            DrawRectToggleRow(
                new Rect(leftX, startY + rowH * 3f, innerW, rowH),
                "启用内置敏感词脱敏 (enableBuiltInSensitiveFilter)",
                "自动将落盘、快照、导出与钉钉文本中的 token / password / secret 替换为 ***（后台线程安全，按环境独立）",
                mDraftRuntime.enableBuiltInSensitiveFilter,
                "basic.builtinSanitizer",
                false,
                v => { mDraftRuntime.enableBuiltInSensitiveFilter = v; MarkChanged(); });

            GUILayout.Space(14f);
            ControlCenterUIKit.DrawSectionHeader(
                "AI 编程规范与 Skills 自动注入",
                "首次通过 UPM 导入或版本升级时，自动无损同步 AGENTS.md 受管区块与双 Skills 到宿主工程根目录（绝不覆盖宿主原有规则）");

            Rect aiCard = GUILayoutUtility.GetRect(10f, 108f, GUILayout.ExpandWidth(true), GUILayout.Height(108f));
            GUI.Box(aiCard, GUIContent.none, ControlCenterUIKit.CardBox);
            float aix = aiCard.x + cardPadH;
            float aiw = aiCard.width - cardPadH * 2f;
            DrawRectToggleRow(
                new Rect(aix, aiCard.y + 4f, aiw, 54f),
                "导入 / 升级包时自动无损注入 AI 规范 (autoSyncAiRulesOnImport)",
                "同一版本仅首次导入执行一次；Jenkins / CLI -batchmode 打包时自动跳过，不产生未跟踪文件",
                mDraftEditor.autoSyncAiRulesOnImport,
                "basic.autoSyncAiRules",
                false,
                v => { mDraftEditor.autoSyncAiRulesOnImport = v; MarkChanged(); });

            EditorGUI.DrawRect(new Rect(aix, aiCard.y + 60f, aiw, 1f), ControlCenterUIKit.Divider);
            float actionY = aiCard.y + 69f;
            float btnRemoveW = 128f;
            float btnSyncW = 148f;
            GUI.Label(
                new Rect(aix, actionY + 4f, Mathf.Max(80f, aiw - btnRemoveW - btnSyncW - 24f), 20f),
                "可随时一键手动重同步修复，或无损卸载已注入的 ZMDebugKit AI 区块与专属 Skills",
                ControlCenterUIKit.RowSubtitle);

            if (ControlCenterUIKit.DrawButton(
                new Rect(aix + aiw - btnRemoveW - 8f - btnSyncW, actionY, btnSyncW, 28f),
                "立即同步 AI 规范",
                primary: true,
                compact: true))
            {
                bool ok = ZMDebugAiRuleInstaller.SyncToCurrentProject(out string syncMsg);
                SetBanner(syncMsg, ok ? MessageType.Info : MessageType.Warning);
            }

            if (ControlCenterUIKit.DrawButton(
                new Rect(aix + aiw - btnRemoveW, actionY, btnRemoveW, 28f),
                "移除已注入规范",
                primary: false,
                compact: true))
            {
                bool ok = ZMDebugAiRuleInstaller.RemoveFromCurrentProject(out string rmMsg);
                SetBanner(rmMsg, ok ? MessageType.Info : MessageType.Warning);
            }
        }

        private void DrawRectToggleRow(Rect rect, string title, string subtitle, bool value, string animKey, bool divider, Action<bool> onChanged)
        {
            float swW = 40f;
            float swH = 20f;
            float textW = Mathf.Max(60f, rect.width - swW - 14f);
            GUI.Label(new Rect(rect.x, rect.y + 8f, textW, 20f), title, ControlCenterUIKit.RowTitle);
            GUI.Label(new Rect(rect.x, rect.y + 29f, textW, 20f), subtitle, ControlCenterUIKit.RowSubtitle);

            bool next = ControlCenterUIKit.DrawPillSwitch(new Rect(rect.xMax - swW, rect.y + (rect.height - swH) * 0.5f, swW, swH), value, animKey);
            if (next != value)
            {
                onChanged?.Invoke(next);
            }
            if (divider)
            {
                EditorGUI.DrawRect(new Rect(rect.x, rect.yMax - 1f, rect.width, 1f), ControlCenterUIKit.Divider);
            }
        }

        private void DrawPresetCard(Rect rect, DebugPresetKind kind, DebugIconId icon, string title, string badgeText, ControlCenterTone badgeTone, string desc)
        {
            bool autoMode = mDraftRuntime.environmentRouting == DebugEnvironmentRoutingMode.AutoByBuildEnvironment;
            bool isActiveThis = mDraftRuntime.presetKind == kind;
            bool isPreviewed = !autoMode && mPreviewPreset.HasValue && mPreviewPreset.Value == kind;
            bool highlight = autoMode ? isActiveThis : (isPreviewed || (isActiveThis && !mPreviewPreset.HasValue));
            bool hovered = rect.Contains(Event.current.mousePosition);

            if (highlight)
            {
                ControlCenterUIKit.DrawSelectedCardSurface(rect);
            }
            else
            {
                GUI.Box(rect, GUIContent.none, hovered ? ControlCenterUIKit.CardHoverBox : ControlCenterUIKit.CardBox);
            }

            float innerX = rect.x + 14f;
            float innerW = rect.width - 28f;

            // 顶行：图标 + 右上角徽章
            ControlCenterUIKit.DrawIcon(new Rect(innerX, rect.y + 14f, 18f, 18f), icon, highlight ? ControlCenterUIKit.AccentHover : ControlCenterUIKit.TextSecondary);
            float badgeW = ControlCenterUIKit.MeasureTagBadgeWidth(badgeText);
            ControlCenterUIKit.DrawTagBadge(new Rect(rect.xMax - 14f - badgeW, rect.y + 13f, badgeW, 22f), badgeText, badgeTone);

            // 标题与说明
            GUI.Label(new Rect(innerX, rect.y + 44f, innerW, 22f), title, ControlCenterUIKit.CardTitle);
            GUI.Label(new Rect(innerX, rect.y + 68f, innerW, 44f), desc, ControlCenterUIKit.CardBody);

            // 底部动作按钮（先检测按钮点击，避免与整卡点击冲突）
            Rect btnRect = new Rect(innerX, rect.yMax - 42f, innerW, 30f);
            if (autoMode)
            {
                string btnLabel = isActiveThis ? "生效中" : "切换生效";
                if (ControlCenterUIKit.DrawButton(btnRect, btnLabel, primary: isActiveThis))
                {
                    GUI.FocusControl(null);
                    DebugPresetKind captured = kind;
                    EditorApplication.delayCall += () =>
                    {
                        if (this != null) ActivateAutoModePreset(captured);
                    };
                    return;
                }

                if (!isActiveThis && Event.current.type == EventType.MouseDown && Event.current.button == 0 && rect.Contains(Event.current.mousePosition) && !btnRect.Contains(Event.current.mousePosition))
                {
                    GUI.FocusControl(null);
                    DebugPresetKind captured = kind;
                    EditorApplication.delayCall += () =>
                    {
                        if (this != null) ActivateAutoModePreset(captured);
                    };
                    Event.current.Use();
                }
                return;
            }

            string fixedBtnLabel = isPreviewed
                ? "已预览 · 确认应用"
                : (isActiveThis && !mPreviewPreset.HasValue ? "生效中" : "预览差异");
            bool btnClicked = ControlCenterUIKit.DrawButton(
                btnRect,
                fixedBtnLabel,
                primary: isPreviewed || (isActiveThis && !mPreviewPreset.HasValue));

            if (btnClicked)
            {
                GUI.FocusControl(null);
                if (isPreviewed)
                {
                    DebugPresetKind captured = kind;
                    EditorApplication.delayCall += () =>
                    {
                        if (this != null) ApplyPreviewedPreset(captured);
                    };
                }
                else if (isActiveThis && !mPreviewPreset.HasValue)
                {
                    // 已处于该预设时若与宏不一致，温和提醒点击保存配置统一同步，不中途触发重编译
                    SetBanner("当前预设已选中，请点击右下角「保存配置」落盘并同步 OPEN_LOG 宏。", MessageType.Info);
                }
                else
                {
                    BuildPresetPreview(kind);
                }
                return;
            }

            // 点击卡片空白区域直接切换预览
            if (!isPreviewed && !isActiveThis && Event.current.type == EventType.MouseDown && Event.current.button == 0 && rect.Contains(Event.current.mousePosition) && !btnRect.Contains(Event.current.mousePosition))
            {
                GUI.FocusControl(null);
                BuildPresetPreview(kind);
                Event.current.Use();
            }
        }

        private void DrawPresetDiffPanel(DebugPresetKind kind)
        {
            float rowHeight = 34f;
            float rowsH = mPresetDiffs.Count == 0 ? 24f : (mPresetDiffs.Count * rowHeight + (mPresetDiffs.Count - 1) * 6f);
            float totalH = 14f + 28f + 10f + rowsH + 14f;

            Rect panelRect = GUILayoutUtility.GetRect(10f, totalH, GUILayout.ExpandWidth(true), GUILayout.Height(totalH));
            GUI.Box(panelRect, GUIContent.none, ControlCenterUIKit.DiffPanelBox);
            ControlCenterUIKit.DrawLeftAccentStrip(panelRect, ControlCenterUIKit.Accent, 3f);

            float x = panelRect.x + 16f;
            float w = panelRect.width - 30f;
            float y = panelRect.y + 12f;

            // 标题 + 右侧双按钮
            Color prev = ControlCenterUIKit.SmallBoldLabel.normal.textColor;
            ControlCenterUIKit.SmallBoldLabel.normal.textColor = ControlCenterUIKit.AccentHover;
            GUI.Label(new Rect(x, y + 3f, Mathf.Max(120f, w - 220f), 22f), $"即将变更（{GetPresetChineseName(kind)}差异预览）", ControlCenterUIKit.SmallBoldLabel);
            ControlCenterUIKit.SmallBoldLabel.normal.textColor = prev;

            float applyW = 114f;
            float cancelW = 78f;
            if (ControlCenterUIKit.DrawButton(new Rect(panelRect.xMax - 14f - applyW, y, applyW, 26f), "确认应用到草稿", primary: true, compact: true))
            {
                DebugPresetKind captured = kind;
                EditorApplication.delayCall += () =>
                {
                    if (this != null) ApplyPreviewedPreset(captured);
                };
                return;
            }
            if (ControlCenterUIKit.DrawButton(new Rect(panelRect.xMax - 14f - applyW - 8f - cancelW, y, cancelW, 26f), "取消预览", primary: false, compact: true))
            {
                mPreviewPreset = null;
                mPresetDiffs.Clear();
                Repaint();
                return;
            }

            y += 38f;
            if (mPresetDiffs.Count == 0)
            {
                GUI.Label(new Rect(x, y, w, 22f), "当前草稿与该预设完全一致，无需字段变更。", ControlCenterUIKit.SecondaryLabel);
            }
            else
            {
                for (int i = 0; i < mPresetDiffs.Count; i++)
                {
                    PresetDiffItem item = mPresetDiffs[i];
                    Rect r = new Rect(x, y, w, rowHeight);
                    GUI.Box(r, GUIContent.none, ControlCenterUIKit.InsetBox);

                    bool isPositive = item.After == "开启" || item.After == "确保开启" || item.After == "ModernViewer";
                    ControlCenterTone afterTone = isPositive ? ControlCenterTone.Success : ControlCenterTone.Accent;

                    float afterW = ControlCenterUIKit.MeasureTagBadgeWidth(item.After);
                    float beforeW = ControlCenterUIKit.MeasureTagBadgeWidth(item.Before);
                    float arrowW = 24f;
                    float rightTotal = beforeW + arrowW + afterW + 10f;

                    GUI.Label(new Rect(r.x + 12f, r.y, Mathf.Max(80f, r.width - rightTotal - 20f), r.height), item.Label, ControlCenterUIKit.SecondaryLabel);

                    float badgeY = r.y + (r.height - 22f) * 0.5f;
                    float afterX = r.xMax - 10f - afterW;
                    float arrowX = afterX - arrowW;
                    float beforeX = arrowX - beforeW;

                    ControlCenterUIKit.DrawTagBadge(new Rect(beforeX, badgeY, beforeW, 22f), item.Before, ControlCenterTone.Neutral);
                    Color prevArrow = ControlCenterUIKit.SmallBoldLabel.normal.textColor;
                    TextAnchor prevAlign = ControlCenterUIKit.SmallBoldLabel.alignment;
                    ControlCenterUIKit.SmallBoldLabel.normal.textColor = ControlCenterUIKit.AccentHover;
                    ControlCenterUIKit.SmallBoldLabel.alignment = TextAnchor.MiddleCenter;
                    GUI.Label(new Rect(arrowX, r.y, arrowW, r.height), "→", ControlCenterUIKit.SmallBoldLabel);
                    ControlCenterUIKit.SmallBoldLabel.normal.textColor = prevArrow;
                    ControlCenterUIKit.SmallBoldLabel.alignment = prevAlign;
                    ControlCenterUIKit.DrawTagBadge(new Rect(afterX, badgeY, afterW, 22f), item.After, afterTone);

                    y += rowHeight + 6f;
                }
            }
        }

        // ==================== Page 2: 日志等级 ====================
        private void DrawLogLevelPage()
        {
            string liveText = Application.isPlaying
                ? $"当前运行态生效等级：{Debuger.GetLogLevel()}（切换立即生效，仅影响本会话）"
                : "全局与业务模块取更严格阈值，Off 优先；被过滤对象跳过 ToString()";
            ControlCenterUIKit.DrawSectionHeader("全局日志等级与重复汇总", liveText);

            // 等级分段按钮卡片
            Rect levelCard = GUILayoutUtility.GetRect(10f, 88f, GUILayout.ExpandWidth(true), GUILayout.Height(88f));
            GUI.Box(levelCard, GUIContent.none, ControlCenterUIKit.CardBox);
            GUI.Label(new Rect(levelCard.x + 16f, levelCard.y + 12f, levelCard.width - 32f, 20f), "全局最低输出等级 (minLogLevel)", ControlCenterUIKit.RowTitleBold);

            float btnAreaX = levelCard.x + 16f;
            float btnAreaW = levelCard.width - 32f;
            const float btnGap = 8f;
            float btnW = Mathf.Floor((btnAreaW - btnGap * (AllLogLevels.Length - 1)) / AllLogLevels.Length);
            for (int i = 0; i < AllLogLevels.Length; i++)
            {
                LogLevel lv = AllLogLevels[i];
                bool selected = mDraftRuntime.minLogLevel == lv;
                float bw = (i == AllLogLevels.Length - 1) ? (btnAreaX + btnAreaW - (btnAreaX + i * (btnW + btnGap))) : btnW;
                Rect bRect = new Rect(btnAreaX + i * (btnW + btnGap), levelCard.y + 42f, bw, 32f);
                if (ControlCenterUIKit.DrawButton(bRect, lv.ToString(), primary: selected))
                {
                    mDraftRuntime.minLogLevel = lv;
                    MarkChanged();
                    if (Application.isPlaying)
                    {
                        Debuger.SetLogLevel(lv);
                        SetBanner($"已将当前运行会话全局等级切换为 {lv}（不回写项目资产）。", MessageType.Info);
                    }
                }
            }

            GUILayout.Space(14f);

            // 重复错误窗口汇总卡片
            Rect dupCard = GUILayoutUtility.GetRect(10f, 124f, GUILayout.ExpandWidth(true), GUILayout.Height(124f));
            GUI.Box(dupCard, GUIContent.none, ControlCenterUIKit.CardBox);

            float dx = dupCard.x + 16f;
            float dw = dupCard.width - 32f;
            DrawRectToggleRow(
                new Rect(dx, dupCard.y + 8f, dw, 58f),
                "启用重复 Error / Fatal 窗口汇总 (F03)",
                "保留首条错误并统计窗口内被抑制条数，窗口或会话结束时输出汇总且绝不重入自身",
                mDraftRuntime.enableDuplicateErrorSummary,
                "level.dupSummary",
                true,
                v =>
                {
                    mDraftRuntime.enableDuplicateErrorSummary = v;
                    MarkChanged();
                    if (Application.isPlaying && Debuger.cfg != null)
                    {
                        Debuger.cfg.enableDuplicateErrorSummary = v;
                    }
                });

            Rect winRow = new Rect(dx, dupCard.y + 72f, dw, 42f);
            GUI.Label(new Rect(winRow.x, winRow.y, winRow.width - 130f, winRow.height), "重复汇总时间窗口（秒）", ControlCenterUIKit.RowTitle);
            string winRaw = GetNumericBuffer("dup.window", mDraftRuntime.duplicateSummaryWindowSeconds.ToString("0.##", CultureInfo.InvariantCulture));
            string winNext = ControlCenterUIKit.DrawTextField(new Rect(winRow.xMax - 110f, winRow.y + 7f, 110f, 28f), winRaw, "field.dupWindow");
            if (!string.Equals(winNext, winRaw, StringComparison.Ordinal))
            {
                mNumericInputBuffers["dup.window"] = winNext;
                if (float.TryParse(winNext, NumberStyles.Float, CultureInfo.InvariantCulture, out float sec)
                    || float.TryParse(winNext, out sec))
                {
                    mInvalidNumericBufferKeys.Remove("dup.window");
                    mDraftRuntime.duplicateSummaryWindowSeconds = sec;
                    MarkChanged();
                    if (Application.isPlaying && Debuger.cfg != null)
                    {
                        Debuger.cfg.duplicateSummaryWindowSeconds = sec;
                    }
                }
                else
                {
                    mInvalidNumericBufferKeys.Add("dup.window");
                    mHasUnsavedChanges = true;
                }
            }
        }

        // ==================== Page 3: 文件与历史 ====================
        private void DrawStorageAndHistoryPage()
        {
            ControlCenterUIKit.DrawSectionHeader(
                "本地落盘与容量保护",
                "主线程零磁盘 I/O 启动 · V3 归属确权防误删 · 限额修改需重新 InitLog 生效");

            // 存储限额卡片
            bool hasStorageIssues = !mDraftRuntime.Validate(out List<string> storageIssues);
            float cardH = 8f + 56f + 12f + 62f + 10f + 62f + 14f;
            Rect storageCard = GUILayoutUtility.GetRect(10f, cardH, GUILayout.ExpandWidth(true), GUILayout.Height(cardH));
            GUI.Box(storageCard, GUIContent.none, ControlCenterUIKit.CardBox);

            float sx = storageCard.x + 16f;
            float sw = storageCard.width - 32f;

            DrawRectToggleRow(
                new Rect(sx, storageCard.y + 8f, sw, 56f),
                "启用后台文件落盘 (logSave)",
                "开启后由单写入线程执行文件创建、轮转与清理，关闭则零磁盘写入",
                mDraftRuntime.logSave,
                "storage.logSave",
                true,
                v => { mDraftRuntime.logSave = v; MarkChanged(); });

            // 第一行 4 格指标瓷砖
            const float tileGap = 10f;
            float r1Y = storageCard.y + 76f;
            float tileW4 = Mathf.Floor((sw - tileGap * 3f) / 4f);
            DrawIntMetricTile(new Rect(sx, r1Y, tileW4, 62f), "tile.maxQueue", "队列最大条数", mDraftRuntime.maxQueueCount, "条", v => { mDraftRuntime.maxQueueCount = v; MarkChanged(); });
            DrawIntMetricTile(new Rect(sx + tileW4 + tileGap, r1Y, tileW4, 62f), "tile.maxQueueBytes", "队列最大字节", mDraftRuntime.maxQueueBytes / 1024, "KiB", v => { mDraftRuntime.maxQueueBytes = v * 1024; MarkChanged(); });
            DrawIntMetricTile(new Rect(sx + (tileW4 + tileGap) * 2f, r1Y, tileW4, 62f), "tile.maxSingle", "单条截断阈值", mDraftRuntime.maxSingleLogBytes / 1024, "KiB", v => { mDraftRuntime.maxSingleLogBytes = v * 1024; MarkChanged(); });
            DrawLongMetricTile(new Rect(sx + (tileW4 + tileGap) * 3f, r1Y, sw - (tileW4 + tileGap) * 3f, 62f), "tile.maxFile", "单文件轮转阈值", mDraftRuntime.maxFileSizeBytes / (1024L * 1024L), "MiB", v => { mDraftRuntime.maxFileSizeBytes = v * 1024L * 1024L; MarkChanged(); });

            // 第二行 3 格指标瓷砖
            float r2Y = r1Y + 72f;
            float tileW3 = Mathf.Floor((sw - tileGap * 2f) / 3f);
            DrawIntMetricTile(new Rect(sx, r2Y, tileW3, 62f), "tile.maxCount", "最多保留受管文件", mDraftRuntime.maxManagedFileCount, "个", v => { mDraftRuntime.maxManagedFileCount = v; MarkChanged(); });
            DrawIntMetricTile(new Rect(sx + tileW3 + tileGap, r2Y, tileW3, 62f), "tile.maxDays", "最长保留天数", mDraftRuntime.maxFileRetentionDays, "天", v => { mDraftRuntime.maxFileRetentionDays = v; MarkChanged(); });
            DrawIntMetricTile(new Rect(sx + (tileW3 + tileGap) * 2f, r2Y, sw - (tileW3 + tileGap) * 2f, 62f), "tile.flushTimeout", "退出排空超时", mDraftRuntime.shutdownFlushTimeoutMs, "ms", v => { mDraftRuntime.shutdownFlushTimeoutMs = v; MarkChanged(); });

            if (hasStorageIssues)
            {
                GUILayout.Space(10f);
                ControlCenterUIKit.DrawAlertCard(
                    "参数校验发现非法限额：\n• " + string.Join("\n• ", storageIssues),
                    ControlCenterTone.Danger,
                    DebugIconId.Error);
            }

            GUILayout.Space(14f);

            // 分栏历史日志只读浏览卡片（跟随窗口高度自适应撑满至底栏上方，极小窗口下保底 240px）
            const float toolbarH = 48f;
            float estimatedTopY = 18f + 56f + cardH + 14f
                + (!string.IsNullOrEmpty(mStatusBanner) ? 64f : 0f)
                + (hasStorageIssues ? 70f : 0f);
            float topY = mCachedHistoryCardTopY > 0f ? mCachedHistoryCardTopY : estimatedTopY;
            float splitH = Mathf.Max(240f, Mathf.Floor(mViewportHeight - topY - 22f - toolbarH));
            Rect historyCard = GUILayoutUtility.GetRect(10f, toolbarH + splitH, GUILayout.ExpandWidth(true), GUILayout.Height(toolbarH + splitH));
            if (Event.current.type == EventType.Repaint && Mathf.Abs(historyCard.y - mCachedHistoryCardTopY) > 0.5f)
            {
                mCachedHistoryCardTopY = historyCard.y;
                Repaint();
            }
            GUI.Box(historyCard, GUIContent.none, ControlCenterUIKit.CardBox);

            // 工具栏
            Rect tbRect = new Rect(historyCard.x, historyCard.y, historyCard.width, toolbarH);
            EditorGUI.DrawRect(new Rect(tbRect.x + 1f, tbRect.yMax - 1f, tbRect.width - 2f, 1f), ControlCenterUIKit.Border);

            GUI.Label(new Rect(tbRect.x + 14f, tbRect.y, 130f, tbRect.height), "历史日志只读浏览", ControlCenterUIKit.RowTitleBold);
            string countText = $"共 {mHistoryFiles.Count} 个 .log · 不提供无差别批量删除";
            float openDirW = 92f;
            float refreshW = 72f;
            float searchW = 165f;
            float rightControlsW = openDirW + refreshW + searchW + 16f + 14f;
            float countAvailW = tbRect.width - 150f - rightControlsW;
            if (countAvailW > 70f)
            {
                GUI.Label(new Rect(tbRect.x + 146f, tbRect.y, countAvailW, tbRect.height), countText, ControlCenterUIKit.MutedLabel);
            }

            float ctrlY = tbRect.y + (tbRect.height - 28f) * 0.5f;
            Rect openDirRect = new Rect(tbRect.xMax - 14f - openDirW, ctrlY, openDirW, 28f);
            Rect refreshRect = new Rect(openDirRect.x - 6f - refreshW, ctrlY, refreshW, 28f);
            Rect searchRect = new Rect(refreshRect.x - 6f - searchW, ctrlY, searchW, 28f);

            string nextSearch = ControlCenterUIKit.DrawTextField(searchRect, mHistorySearch, "field.historySearch", "按文件名过滤 .log");
            if (!string.Equals(nextSearch, mHistorySearch, StringComparison.Ordinal))
            {
                mHistorySearch = nextSearch;
                FilterHistoryFilesInMemory();
            }

            if (ControlCenterUIKit.DrawButton(refreshRect, "刷新", primary: false, icon: DebugIconId.Refresh, compact: true))
            {
                RefreshHistoryFilesData();
            }

            if (ControlCenterUIKit.DrawButton(openDirRect, "打开目录", primary: false, icon: DebugIconId.Folder, compact: true))
            {
                GUI.FocusControl(null);
                EditorApplication.delayCall += OpenLogDirectory;
            }

            // 下方分栏：左文件列表 + 右只读末尾预览（纯 GUI.BeginScrollView 绘制，禁止在 BeginArea 内嵌套 BeginArea）
            Rect splitRect = new Rect(historyCard.x + 1f, historyCard.y + toolbarH, historyCard.width - 2f, splitH - 1f);
            float leftW = Mathf.Floor(splitRect.width * 0.48f);
            Rect leftPane = new Rect(splitRect.x, splitRect.y, leftW, splitRect.height);
            Rect rightPane = new Rect(splitRect.x + leftW + 1f, splitRect.y, splitRect.width - leftW - 1f, splitRect.height);

            EditorGUI.DrawRect(new Rect(splitRect.x + leftW, splitRect.y, 1f, splitRect.height), ControlCenterUIKit.Border);
            EditorGUI.DrawRect(rightPane, ControlCenterUIKit.InputBg);

            // 左栏：文件列表（固定 Rect + GUI.BeginScrollView）
            const float itemH = 56f;
            if (mHistoryFiles.Count == 0)
            {
                string displayDir = string.IsNullOrWhiteSpace(Application.persistentDataPath)
                    ? string.Empty
                    : Path.GetFullPath(Application.persistentDataPath);
                GUI.Label(
                    new Rect(leftPane.x + 14f, leftPane.y + 18f, Mathf.Max(40f, leftPane.width - 28f), leftPane.height - 28f),
                    $"目录 {displayDir} 中暂无匹配的 .log 文件。",
                    ControlCenterUIKit.RowSubtitle);
            }
            else
            {
                float listContentH = mHistoryFiles.Count * itemH;
                bool listHasScroll = listContentH > leftPane.height + 0.5f;
                float itemW = Mathf.Max(80f, leftPane.width - (listHasScroll ? 15f : 0f));

                mHistoryListScroll = GUI.BeginScrollView(
                    leftPane,
                    mHistoryListScroll,
                    new Rect(0f, 0f, itemW, Mathf.Max(leftPane.height, listContentH)),
                    false,
                    listHasScroll);

                for (int i = 0; i < mHistoryFiles.Count; i++)
                {
                    float rowY = i * itemH;
                    LogHistoryFileEntry entry = mHistoryFiles[i];
                    bool selected = string.Equals(mSelectedHistoryPath, entry.FullPath, StringComparison.OrdinalIgnoreCase);

                    Rect row = new Rect(0f, rowY, itemW, itemH);
                    bool rowHovered = row.Contains(Event.current.mousePosition);

                    if (selected)
                    {
                        EditorGUI.DrawRect(row, ControlCenterUIKit.NavSelectedBg);
                        EditorGUI.DrawRect(new Rect(row.x, row.y, 3f, row.height), ControlCenterUIKit.Accent);
                    }
                    else if (rowHovered)
                    {
                        EditorGUI.DrawRect(row, new Color(1f, 1f, 1f, 0.035f));
                    }
                    EditorGUI.DrawRect(new Rect(row.x, row.yMax - 1f, row.width, 1f), ControlCenterUIKit.Divider);

                    Rect locateRect = new Rect(row.xMax - 60f, row.y + 16f, 48f, 24f);
                    bool locateClicked = ControlCenterUIKit.DrawButton(locateRect, "定位", primary: false, compact: true);

                    float infoX = row.x + 12f;
                    float infoMaxX = locateRect.x - 8f;

                    ControlCenterTone badgeTone = entry.IsManaged
                        ? (entry.IsClosed ? ControlCenterTone.Neutral : ControlCenterTone.Success)
                        : ControlCenterTone.Warning;
                    string badgeText = entry.IsManaged ? (entry.IsClosed ? "受管·已关" : "受管·活跃") : "非受管";
                    float bW = ControlCenterUIKit.MeasureTagBadgeWidth(badgeText);
                    ControlCenterUIKit.DrawTagBadge(new Rect(infoX, row.y + 8f, bW, 20f), badgeText, badgeTone);
                    float curX = infoX + bW + 6f;

                    if (entry.IsShard)
                    {
                        float shardW = ControlCenterUIKit.MeasureTagBadgeWidth("分片");
                        ControlCenterUIKit.DrawTagBadge(new Rect(curX, row.y + 8f, shardW, 20f), "分片", ControlCenterTone.Accent);
                        curX += shardW + 6f;
                    }

                    GUI.Label(new Rect(curX, row.y + 8f, Mathf.Max(20f, infoMaxX - curX), 20f), entry.FileName, ControlCenterUIKit.EllipsisBoldLabel);
                    GUI.Label(
                        new Rect(infoX, row.y + 31f, Mathf.Max(20f, infoMaxX - infoX), 18f),
                        $"{LogHistoryBrowser.FormatBytes(entry.SizeBytes)} · 更新于 {entry.LastWriteLocal:MM-dd HH:mm:ss}",
                        ControlCenterUIKit.MutedLabel);

                    if (locateClicked)
                    {
                        string pathToReveal = entry.FullPath;
                        EditorApplication.delayCall += () => RevealFileInFileManager(pathToReveal);
                    }
                    else if (Event.current.type == EventType.MouseDown && Event.current.button == 0 && row.Contains(Event.current.mousePosition) && !locateRect.Contains(Event.current.mousePosition))
                    {
                        mSelectedHistoryPath = entry.FullPath;
                        mSelectedHistoryPreview = LogHistoryBrowser.ReadTailPreview(entry.FullPath);
                        mHistoryPreviewScroll = Vector2.zero;
                        Event.current.Use();
                        Repaint();
                    }
                }

                GUI.EndScrollView();
            }

            // 右栏：末尾只读预览（固定 Rect + GUI.BeginScrollView）
            const float prevHeadH = 38f;
            Rect prevHead = new Rect(rightPane.x, rightPane.y, rightPane.width, prevHeadH);
            EditorGUI.DrawRect(new Rect(prevHead.x, prevHead.yMax - 1f, prevHead.width, 1f), ControlCenterUIKit.Border);

            string previewTitle = string.IsNullOrEmpty(mSelectedHistoryPath)
                ? "末尾只读预览"
                : ("末尾只读预览 · " + Path.GetFileName(mSelectedHistoryPath));
            bool canCopy = !string.IsNullOrEmpty(mSelectedHistoryPreview);
            float copyW = canCopy ? 86f : 0f;
            GUI.Label(new Rect(prevHead.x + 12f, prevHead.y, Mathf.Max(40f, prevHead.width - 24f - copyW), prevHead.height), previewTitle, ControlCenterUIKit.EllipsisSecondaryBold);

            if (canCopy && ControlCenterUIKit.DrawButton(new Rect(prevHead.xMax - 10f - copyW, prevHead.y + 7f, copyW, 24f), "复制片段", primary: false, icon: DebugIconId.Copy, compact: true))
            {
                EditorGUIUtility.systemCopyBuffer = mSelectedHistoryPreview;
                SetBanner("已复制日志末尾预览片段到剪贴板。", MessageType.Info);
            }

            Rect prevBody = new Rect(rightPane.x, rightPane.y + prevHeadH, rightPane.width, rightPane.height - prevHeadH);
            string bodyText = string.IsNullOrEmpty(mSelectedHistoryPath)
                ? "点击左侧任意日志文件查看末尾只读内容。"
                : (mSelectedHistoryPreview ?? string.Empty);
            GUIStyle bodyStyle = string.IsNullOrEmpty(mSelectedHistoryPath)
                ? ControlCenterUIKit.RowSubtitle
                : ControlCenterUIKit.CodePreviewLabel;

            int estTextWInt = Mathf.RoundToInt(Mathf.Max(60f, prevBody.width - 38f));
            if (!ReferenceEquals(bodyText, mCachedPreviewBodyRef) || estTextWInt != mCachedPreviewEstWidth)
            {
                mCachedPreviewBodyRef = bodyText;
                mCachedPreviewEstWidth = estTextWInt;
                mCachedPreviewEstHeight = bodyStyle.CalcHeight(new GUIContent(bodyText), estTextWInt);
                mCachedPreviewFinalWidth = -1;
            }
            float textH = mCachedPreviewEstHeight;
            bool prevHasScroll = textH + 20f > prevBody.height + 0.5f;
            float prevContentW = Mathf.Max(60f, prevBody.width - (prevHasScroll ? 15f : 0f));
            float finalTextW = Mathf.Max(60f, prevContentW - 24f);
            int finalTextWInt = Mathf.RoundToInt(finalTextW);
            if (finalTextWInt != mCachedPreviewFinalWidth)
            {
                mCachedPreviewFinalWidth = finalTextWInt;
                mCachedPreviewFinalHeight = (finalTextWInt == estTextWInt)
                    ? textH
                    : bodyStyle.CalcHeight(new GUIContent(bodyText), finalTextWInt);
            }
            float finalTextH = mCachedPreviewFinalHeight;

            mHistoryPreviewScroll = GUI.BeginScrollView(
                prevBody,
                mHistoryPreviewScroll,
                new Rect(0f, 0f, prevContentW, Mathf.Max(prevBody.height, finalTextH + 20f)),
                false,
                prevHasScroll);
            GUI.Label(new Rect(12f, 10f, finalTextW, finalTextH + 4f), bodyText, bodyStyle);
            GUI.EndScrollView();
        }

        private void DrawIntMetricTile(Rect rect, string key, string label, int currentValue, string unit, Action<int> onValidChanged)
        {
            bool focused = GUI.GetNameOfFocusedControl() == key;
            GUI.Box(rect, GUIContent.none, focused ? ControlCenterUIKit.FieldFocusedBox : ControlCenterUIKit.InsetBox);

            GUI.Label(new Rect(rect.x + 10f, rect.y + 8f, rect.width - 20f, 18f), label, ControlCenterUIKit.MetricLabel);

            float unitW = Mathf.Ceil(ControlCenterUIKit.MetricUnit.CalcSize(new GUIContent(unit)).x) + 4f;
            Rect inputRect = new Rect(rect.x + 10f, rect.y + 29f, Mathf.Max(28f, rect.width - 20f - unitW - 4f), 24f);
            string raw = GetNumericBuffer(key, currentValue.ToString());
            string next = ControlCenterUIKit.DrawTextField(inputRect, raw, key, null, ControlCenterUIKit.MetricInputStyle, drawBox: false);
            if (!string.Equals(next, raw, StringComparison.Ordinal))
            {
                mNumericInputBuffers[key] = next;
                if (int.TryParse(next, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
                {
                    mInvalidNumericBufferKeys.Remove(key);
                    onValidChanged?.Invoke(parsed);
                }
                else
                {
                    mInvalidNumericBufferKeys.Add(key);
                    mHasUnsavedChanges = true;
                }
            }

            GUI.Label(new Rect(rect.xMax - 10f - unitW, rect.y + 30f, unitW, 22f), unit, ControlCenterUIKit.MetricUnit);
        }

        private void DrawLongMetricTile(Rect rect, string key, string label, long currentValue, string unit, Action<long> onValidChanged)
        {
            bool focused = GUI.GetNameOfFocusedControl() == key;
            GUI.Box(rect, GUIContent.none, focused ? ControlCenterUIKit.FieldFocusedBox : ControlCenterUIKit.InsetBox);

            GUI.Label(new Rect(rect.x + 10f, rect.y + 8f, rect.width - 20f, 18f), label, ControlCenterUIKit.MetricLabel);

            float unitW = Mathf.Ceil(ControlCenterUIKit.MetricUnit.CalcSize(new GUIContent(unit)).x) + 4f;
            Rect inputRect = new Rect(rect.x + 10f, rect.y + 29f, Mathf.Max(28f, rect.width - 20f - unitW - 4f), 24f);
            string raw = GetNumericBuffer(key, currentValue.ToString());
            string next = ControlCenterUIKit.DrawTextField(inputRect, raw, key, null, ControlCenterUIKit.MetricInputStyle, drawBox: false);
            if (!string.Equals(next, raw, StringComparison.Ordinal))
            {
                mNumericInputBuffers[key] = next;
                if (long.TryParse(next, NumberStyles.Integer, CultureInfo.InvariantCulture, out long parsed))
                {
                    mInvalidNumericBufferKeys.Remove(key);
                    onValidChanged?.Invoke(parsed);
                }
                else
                {
                    mInvalidNumericBufferKeys.Add(key);
                    mHasUnsavedChanges = true;
                }
            }

            GUI.Label(new Rect(rect.xMax - 10f - unitW, rect.y + 30f, unitW, 22f), unit, ControlCenterUIKit.MetricUnit);
        }

        private string GetNumericBuffer(string key, string fallbackValue)
        {
            if (mNumericInputBuffers.TryGetValue(key, out string cached))
            {
                return cached;
            }
            return fallbackValue;
        }

        // ==================== Page 4: 开发者与颜色 ====================
        private void DrawDevelopersPage()
        {
            Rect topRow = GUILayoutUtility.GetRect(10f, 46f, GUILayout.ExpandWidth(true), GUILayout.Height(46f));
            GUI.Label(new Rect(topRow.x, topRow.y, topRow.width - 160f, 22f), "开发者 TAG 与颜色通道", ControlCenterUIKit.SectionTitle);
            GUI.Label(new Rect(topRow.x, topRow.y + 24f, topRow.width - 160f, 20f), "仅保存于 ProjectSettings/ZMDebugKitEditorSettings.json，正式包绝不携带开发者名单", ControlCenterUIKit.SectionSubtitle);

            if (ControlCenterUIKit.DrawButton(new Rect(topRow.xMax - 146f, topRow.y + 7f, 146f, 32f), "+ 添加开发者通道", primary: true))
            {
                mDraftEditor.developers.Add(new DeveloperMappingEntry { tag = "Dev", color = PickUnusedDeveloperColor() });
                MarkChanged();
            }

            GUILayout.Space(12f);

            List<string> devIssues = mDraftEditor.ValidateDeveloperMappings();
            if (devIssues.Count > 0)
            {
                ControlCenterUIKit.DrawAlertCard(
                    "发现冲突或非法 TAG：\n• " + string.Join("\n• ", devIssues),
                    ControlCenterTone.Danger,
                    DebugIconId.Error);
                GUILayout.Space(12f);
            }

            int count = mDraftEditor.developers.Count;
            float listH = count == 0 ? 56f : (16f + count * 46f);
            Rect listCard = GUILayoutUtility.GetRect(10f, listH, GUILayout.ExpandWidth(true), GUILayout.Height(listH));
            GUI.Box(listCard, GUIContent.none, ControlCenterUIKit.CardBox);

            if (count == 0)
            {
                GUI.Label(
                    new Rect(listCard.x + 16f, listCard.y + 18f, listCard.width - 32f, 22f),
                    "尚未配置编辑器开发者通道（仍可在代码中使用 Debuger.RegisterDeveloper 注册）。",
                    ControlCenterUIKit.MutedLabel);
                return;
            }

            Color[] colorSwatches = new Color[SelectableLogColors.Length];
            for (int c = 0; c < SelectableLogColors.Length; c++)
            {
                colorSwatches[c] = ControlCenterUIKit.GetLogColorSwatch(SelectableLogColors[c]);
            }

            int removeIdx = -1;
            for (int i = 0; i < count; i++)
            {
                DeveloperMappingEntry entry = mDraftEditor.developers[i];
                Rect row = new Rect(listCard.x + 14f, listCard.y + 8f + i * 46f, listCard.width - 28f, 46f);
                if (i < count - 1)
                {
                    EditorGUI.DrawRect(new Rect(row.x, row.yMax - 1f, row.width, 1f), ControlCenterUIKit.Divider);
                }

                Color swatch = ControlCenterUIKit.GetLogColorSwatch(entry.color);
                ControlCenterUIKit.DrawDot(new Rect(row.x + 2f, row.y + 18f, 10f, 10f), swatch);

                string nextTag = ControlCenterUIKit.DrawTextField(new Rect(row.x + 22f, row.y + 9f, 220f, 28f), entry.tag, $"field.devTag.{i}");
                if (!string.Equals(nextTag, entry.tag, StringComparison.Ordinal))
                {
                    entry.tag = nextTag;
                    MarkChanged();
                }

                Rect colorRect = new Rect(row.x + 252f, row.y + 9f, 134f, 28f);
                if (ControlCenterUIKit.DrawDropdownButton(colorRect, entry.color.ToString(), swatch))
                {
                    int selectedColorIdx = Mathf.Max(0, Array.IndexOf(SelectableLogColors, entry.color));
                    DeveloperMappingEntry capturedEntry = entry;
                    Rect screenAnchor = GUIUtility.GUIToScreenRect(colorRect);
                    ControlCenterDropdownPopup.Show(screenAnchor, SelectableLogColorNames, selectedColorIdx, chosen =>
                    {
                        capturedEntry.color = SelectableLogColors[chosen];
                        MarkChanged();
                        Repaint();
                    }, colorSwatches);
                }

                if (ControlCenterUIKit.DrawButton(new Rect(row.xMax - 64f, row.y + 10f, 64f, 26f), "移除", primary: false, compact: true))
                {
                    removeIdx = i;
                }
            }

            if (removeIdx >= 0)
            {
                GUI.FocusControl(null);
                mDraftEditor.developers.RemoveAt(removeIdx);
                MarkChanged();
            }
        }

        private LogColor PickUnusedDeveloperColor()
        {
            LogColor[] order = { LogColor.Cyan, LogColor.Green, LogColor.Yellow, LogColor.Orange, LogColor.Blue, LogColor.Magenta, LogColor.Purple, LogColor.Red };
            for (int i = 0; i < order.Length; i++)
            {
                bool used = mDraftEditor.developers.Exists(d => d != null && d.color == order[i]);
                if (!used) return order[i];
            }
            return LogColor.Cyan;
        }

        // ==================== Page 5: 业务模块 ====================
        private void DrawModulesPage()
        {
            ControlCenterUIKit.DrawSectionHeader(
                "业务模块开关与独立阈值 (F02)",
                "全局与模块取更严格阈值，Off 优先；运行中开关即时作用于当前会话");

            // 添加模块工具栏卡片
            Rect addCard = GUILayoutUtility.GetRect(10f, 52f, GUILayout.ExpandWidth(true), GUILayout.Height(52f));
            GUI.Box(addCard, GUIContent.none, ControlCenterUIKit.CardBox);
            GUI.Label(new Rect(addCard.x + 16f, addCard.y, 76f, addCard.height), "新增模块名", ControlCenterUIKit.SecondaryLabel);
            mNewModuleName = ControlCenterUIKit.DrawTextField(new Rect(addCard.x + 96f, addCard.y + 12f, 220f, 28f), mNewModuleName, "field.newModule", "例如：Network");
            if (ControlCenterUIKit.DrawButton(new Rect(addCard.x + 326f, addCard.y + 12f, 108f, 28f), "+ 添加模块", primary: true, compact: true))
            {
                string clean = LogFilterRegistry.NormalizeModuleName(mNewModuleName);
                if (!string.IsNullOrEmpty(clean) && !mDraftRuntime.modules.Exists(m => string.Equals(m.moduleName, clean, StringComparison.Ordinal)))
                {
                    mDraftRuntime.modules.Add(new ModuleConfigEntry { moduleName = clean, enabled = true });
                    MarkChanged();
                }
            }

            GUILayout.Space(12f);

            int count = mDraftRuntime.modules.Count;
            float listH = count == 0 ? 56f : (16f + count * 48f);
            Rect listCard = GUILayoutUtility.GetRect(10f, listH, GUILayout.ExpandWidth(true), GUILayout.Height(listH));
            GUI.Box(listCard, GUIContent.none, ControlCenterUIKit.CardBox);

            if (count == 0)
            {
                GUI.Label(
                    new Rect(listCard.x + 16f, listCard.y + 18f, listCard.width - 32f, 22f),
                    "尚未添加模块预设（代码中仍可随时调用 Debuger.GetLogger(\"Network\") 动态注册）。",
                    ControlCenterUIKit.MutedLabel);
                return;
            }

            int removeIdx = -1;
            for (int i = 0; i < count; i++)
            {
                ModuleConfigEntry mod = mDraftRuntime.modules[i];
                Rect row = new Rect(listCard.x + 14f, listCard.y + 8f + i * 48f, listCard.width - 28f, 48f);
                if (i < count - 1)
                {
                    EditorGUI.DrawRect(new Rect(row.x, row.yMax - 1f, row.width, 1f), ControlCenterUIKit.Divider);
                }

                bool nextEnabled = ControlCenterUIKit.DrawPillSwitch(new Rect(row.x, row.y + 14f, 40f, 20f), mod.enabled, $"mod.en.{mod.moduleName}");
                if (nextEnabled != mod.enabled)
                {
                    mod.enabled = nextEnabled;
                    MarkChanged();
                    if (Application.isPlaying) Debuger.SetModuleEnabled(mod.moduleName, nextEnabled);
                }

                GUI.Label(new Rect(row.x + 54f, row.y, 136f, row.height), mod.moduleName, ControlCenterUIKit.EllipsisBoldLabel);
                GUI.Label(new Rect(row.x + 196f, row.y, 60f, row.height), "独立阈值", ControlCenterUIKit.MutedLabel);

                bool nextOverride = ControlCenterUIKit.DrawPillSwitch(new Rect(row.x + 258f, row.y + 14f, 40f, 20f), mod.overrideMinLevel, $"mod.ov.{mod.moduleName}");
                if (nextOverride != mod.overrideMinLevel)
                {
                    mod.overrideMinLevel = nextOverride;
                    MarkChanged();
                    if (Application.isPlaying) Debuger.SetModuleLogLevel(mod.moduleName, nextOverride ? mod.minLevel : (LogLevel?)null);
                }

                Rect levelRect = new Rect(row.x + 310f, row.y + 10f, 152f, 28f);
                string levelLabel = mod.overrideMinLevel ? mod.minLevel.ToString() : $"跟随全局 ({mDraftRuntime.minLogLevel})";
                if (ControlCenterUIKit.DrawDropdownButton(levelRect, levelLabel, enabled: mod.overrideMinLevel))
                {
                    int curIdx = Mathf.Max(0, Array.IndexOf(AllLogLevels, mod.minLevel));
                    ModuleConfigEntry capturedMod = mod;
                    Rect screenAnchor = GUIUtility.GUIToScreenRect(levelRect);
                    ControlCenterDropdownPopup.Show(screenAnchor, AllLogLevelNames, curIdx, chosen =>
                    {
                        capturedMod.minLevel = AllLogLevels[chosen];
                        MarkChanged();
                        if (Application.isPlaying) Debuger.SetModuleLogLevel(capturedMod.moduleName, capturedMod.minLevel);
                        Repaint();
                    });
                }

                if (ControlCenterUIKit.DrawButton(new Rect(row.xMax - 64f, row.y + 11f, 64f, 26f), "移除", primary: false, compact: true))
                {
                    removeIdx = i;
                }
            }

            if (removeIdx >= 0)
            {
                string removedName = mDraftRuntime.modules[removeIdx]?.moduleName;
                mDraftRuntime.modules.RemoveAt(removeIdx);
                if (Application.isPlaying && !string.IsNullOrEmpty(removedName))
                {
                    Debuger.SetModuleEnabled(removedName, true);
                    Debuger.SetModuleLogLevel(removedName, null);
                }
                MarkChanged();
            }
        }

        // ==================== Page 6: 性能与快照 ====================
        private void DrawPerfAndSnapshotsPage()
        {
            ControlCenterUIKit.DrawSectionHeader(
                "F05 性能监控中心 & F06 异常现场快照",
                "所有高级采集默认关闭，按需开启；退出最后一位消费者后自动释放 ProfilerRecorder");

            const float rowH = 58f;
            Rect card = GUILayoutUtility.GetRect(10f, 16f + rowH * 4f, GUILayout.ExpandWidth(true), GUILayout.Height(16f + rowH * 4f));
            GUI.Box(card, GUIContent.none, ControlCenterUIKit.CardBox);

            float x = card.x + 16f;
            float w = card.width - 32f;
            float y = card.y + 8f;

            DrawRectToggleRow(new Rect(x, y, w, rowH), "启动时显示 F05 性能监控浮层", "精简/详细双模式、600 帧平均 FPS、1% Low 与渲染/GC 指标", mDraftRuntime.showPerformanceOverlay, "perf.overlay", true, v => { mDraftRuntime.showPerformanceOverlay = v; MarkChanged(); });
            DrawRectToggleRow(new Rect(x, y + rowH, w, rowH), "默认展开详细性能模式", "包含帧时间趋势条与 F04 代码耗时 P95 排名", mDraftRuntime.performanceDetailedMode, "perf.detail", true, v => { mDraftRuntime.performanceDetailedMode = v; MarkChanged(); });
            DrawRectToggleRow(new Rect(x, y + rowH * 2f, w, rowH), "启用 F06 异常现场磁盘快照（默认关闭）", "异常触发时原子截取前 100 条日志上下文 + 最近性能样本并脱敏落盘", mDraftRuntime.enableExceptionSnapshots, "perf.snap", true, v => { mDraftRuntime.enableExceptionSnapshots = v; MarkChanged(); });
            DrawRectToggleRow(new Rect(x, y + rowH * 3f, w, rowH), "快照同时捕获普通 Error", "默认仅在 Exception / Assert / Fatal 时生成现场快照", mDraftRuntime.snapshotIncludeError, "perf.snapErr", false, v => { mDraftRuntime.snapshotIncludeError = v; MarkChanged(); });

            GUILayout.Space(14f);

            ControlCenterUIKit.DrawAlertCard(
                "容量与边界说明：单份快照上限 512 KiB，最多保留 10 份且总量 ≤ 5 MiB，30 秒内相同异常自动合并计数；原生崩溃或系统强杀进程无法保证拿到完整快照。",
                ControlCenterTone.Accent,
                DebugIconId.Info);
        }

        // ==================== Page 7: 调试面板 ====================
        private void DrawPanelPage()
        {
            ControlCenterUIKit.DrawSectionHeader(
                "F07 运行时调试面板模式",
                "默认启用自研零依赖磨砂玻璃面板 ModernViewer，正式发布可一键切为 Disabled 彻底关闭");

            Rect rowRect = GUILayoutUtility.GetRect(10f, 168f, GUILayout.ExpandWidth(true), GUILayout.Height(168f));
            const float gap = 12f;
            float cardW = Mathf.Floor((rowRect.width - gap) * 0.5f);

            DrawPanelModeCard(
                new Rect(rowRect.x, rowRect.y, cardW, rowRect.height),
                DebugPanelMode.ModernViewer,
                "ModernViewer",
                "默认推荐",
                ControlCenterTone.Accent,
                "零外部 UI 依赖、DPI 自适应清晰字号 + A-/A+ 缩放、虚拟化 7 页签诊断、悬浮 FPS 胶囊与脱敏一键导出。");

            DrawPanelModeCard(
                new Rect(rowRect.x + cardW + gap, rowRect.y, rowRect.width - cardW - gap, rowRect.height),
                DebugPanelMode.Disabled,
                "Disabled",
                "正式发布推荐",
                ControlCenterTone.Success,
                "禁用一切运行时调试面板与手势唤起，保障正式上线包纯净安全。");

            GUILayout.Space(14f);

            ControlCenterUIKit.DrawSectionHeader(
                "磨砂浮窗交互、字号与跨平台字体",
                "统一收口原 LogSystem 组件参数，保存后全局生效");

            const float uxCardH = 236f;
            Rect uxCard = GUILayoutUtility.GetRect(10f, uxCardH, GUILayout.ExpandWidth(true), GUILayout.Height(uxCardH));
            GUI.Box(uxCard, GUIContent.none, ControlCenterUIKit.CardBox);
            float ux = uxCard.x + 16f;
            float uw = uxCard.width - 32f;
            float uy = uxCard.y + 8f;

            DrawRectToggleRow(
                new Rect(ux, uy, uw, 54f),
                "允许手机摇一摇 / 三指长按唤出悬浮胶囊 (enableShakeToToggle)",
                "主面板展开时先收起回胶囊；收起态摇一摇可切换右上角胶囊显隐，并在无头压测中随时停止录帧",
                mDraftRuntime.enableShakeToToggle,
                "panel.shake",
                true,
                v => { mDraftRuntime.enableShakeToToggle = v; MarkChanged(); });

            DrawRectToggleRow(
                new Rect(ux, uy + 54f, uw, 54f),
                "纯净隐藏模式：默认隐藏右上角悬浮球 (hideFloatingFpsCapsule)",
                "收起态 0 屏幕遮挡、0 DrawCall；配合摇一摇 / 三指长按 / F12 随时唤出（按当前环境档案保存）",
                mDraftRuntime.hideFloatingFpsCapsule,
                "panel.hideCap",
                true,
                v =>
                {
                    mDraftRuntime.hideFloatingFpsCapsule = v;
                    bool clearedOverlay = false;
                    if (v && mDraftRuntime.showPerformanceOverlay)
                    {
                        mDraftRuntime.showPerformanceOverlay = false;
                        clearedOverlay = true;
                    }
                    MarkChanged();
                    if (clearedOverlay)
                    {
                        SetBanner("已开启纯净隐藏模式，并同步关闭了「启动时显示 F05 性能监控浮层」，确保启动 0 屏幕遮挡、0 DrawCall（摇一摇 / 三指长按 / F12 随时唤出）。", MessageType.Info);
                    }
                });

            // 字号倍率快捷档位
            float scaleRowY = uy + 114f;
            GUI.Label(new Rect(ux, scaleRowY, 210f, 22f), $"默认字号缩放倍率 ({mDraftRuntime.viewerFontScale:F2}x)", ControlCenterUIKit.RowTitle);
            float[] scaleOpts = { 0.8f, 1.0f, 1.25f, 1.5f, 1.8f };
            string[] scaleNames = { "0.8x (默认)", "1.0x", "1.25x", "1.5x", "1.8x" };
            float sbGap = 6f;
            float sbAreaX = ux + 216f;
            float sbAreaW = Mathf.Max(220f, uw - 216f);
            float sbW = Mathf.Floor((sbAreaW - sbGap * (scaleOpts.Length - 1)) / scaleOpts.Length);
            for (int i = 0; i < scaleOpts.Length; i++)
            {
                bool cur = Mathf.Abs(mDraftRuntime.viewerFontScale - scaleOpts[i]) < 0.04f;
                if (ControlCenterUIKit.DrawButton(new Rect(sbAreaX + i * (sbW + sbGap), scaleRowY - 2f, sbW, 26f), scaleNames[i], primary: cur, compact: true))
                {
                    mDraftRuntime.viewerFontScale = scaleOpts[i];
                    MarkChanged();
                }
            }
            EditorGUI.DrawRect(new Rect(ux, scaleRowY + 34f, uw, 1f), ControlCenterUIKit.Divider);

            // 自定义字体（WebGL / 微信小游戏中文支持）
            float fontRowY = scaleRowY + 42f;
            GUI.Label(new Rect(ux, fontRowY + 2f, uw - 250f, 20f), "自定义面板字体 (viewerFont)", ControlCenterUIKit.RowTitle);
            GUI.Label(new Rect(ux, fontRowY + 22f, uw - 250f, 20f), "WebGL / 微信小游戏若需显示中文界面，请拖入内置中文字体；留空自动切清晰英文避免方块字", ControlCenterUIKit.RowSubtitle);
            Font nextFont = (Font)EditorGUI.ObjectField(new Rect(ux + uw - 236f, fontRowY + 8f, 236f, 22f), mDraftRuntime.viewerFont, typeof(Font), false);
            if (!ReferenceEquals(nextFont, mDraftRuntime.viewerFont))
            {
                mDraftRuntime.viewerFont = nextFont;
                MarkChanged();
            }

            GUILayout.Space(14f);

            ControlCenterUIKit.DrawSectionHeader(
                "钉钉群机器人 Webhook 直推（可选）",
                "仅手动点击「文件 / 性能」页「推钉钉」触发，全程强制脱敏，绝不自动外发");

            const float dingCardH = 114f;
            Rect dingCard = GUILayoutUtility.GetRect(10f, dingCardH, GUILayout.ExpandWidth(true), GUILayout.Height(dingCardH));
            GUI.Box(dingCard, GUIContent.none, ControlCenterUIKit.CardBox);
            float dx = dingCard.x + 16f;
            float dw = dingCard.width - 32f;
            float dy = dingCard.y + 14f;

            GUI.Label(new Rect(dx, dy + 4f, 148f, 22f), "Webhook 地址", ControlCenterUIKit.RowTitle);
            string nextUrl = ControlCenterUIKit.DrawTextField(new Rect(dx + 154f, dy, dw - 154f, 28f), mDraftRuntime.dingTalkWebhookUrl, "panel.dingUrl", "https://oapi.dingtalk.com/robot/send?access_token=...");
            if (!string.Equals(nextUrl, mDraftRuntime.dingTalkWebhookUrl, StringComparison.Ordinal))
            {
                mDraftRuntime.dingTalkWebhookUrl = nextUrl;
                MarkChanged();
            }

            GUI.Label(new Rect(dx, dy + 44f, 148f, 22f), "加签密钥 (可选 SEC)", ControlCenterUIKit.RowTitle);
            string nextSec = ControlCenterUIKit.DrawTextField(new Rect(dx + 154f, dy + 40f, dw - 154f, 28f), mDraftRuntime.dingTalkSecret, "panel.dingSec", "SEC...（请勿将真实生产密钥提交至公开仓库）");
            if (!string.Equals(nextSec, mDraftRuntime.dingTalkSecret, StringComparison.Ordinal))
            {
                mDraftRuntime.dingTalkSecret = nextSec;
                MarkChanged();
            }
        }

        private void DrawPanelModeCard(Rect rect, DebugPanelMode mode, string title, string badge, ControlCenterTone badgeTone, string desc)
        {
            bool selected = mDraftRuntime.panelMode == mode;
            bool hovered = rect.Contains(Event.current.mousePosition);

            if (selected)
            {
                ControlCenterUIKit.DrawSelectedCardSurface(rect);
            }
            else
            {
                GUI.Box(rect, GUIContent.none, hovered ? ControlCenterUIKit.CardHoverBox : ControlCenterUIKit.CardBox);
            }

            float x = rect.x + 14f;
            float w = rect.width - 28f;

            float badgeW = ControlCenterUIKit.MeasureTagBadgeWidth(badge);
            GUI.Label(new Rect(x, rect.y + 14f, Mathf.Max(60f, w - badgeW - 8f), 22f), title, ControlCenterUIKit.CardTitle);
            ControlCenterUIKit.DrawTagBadge(new Rect(rect.xMax - 14f - badgeW, rect.y + 14f, badgeW, 22f), badge, badgeTone);

            GUI.Label(new Rect(x, rect.y + 48f, w, 66f), desc, ControlCenterUIKit.CardBody);

            Rect btnRect = new Rect(x, rect.yMax - 44f, w, 30f);
            if (ControlCenterUIKit.DrawButton(btnRect, selected ? "当前已选" : "选择此模式", primary: selected))
            {
                mDraftRuntime.panelMode = mode;
                MarkChanged();
                return;
            }

            if (!selected && Event.current.type == EventType.MouseDown && Event.current.button == 0 && rect.Contains(Event.current.mousePosition) && !btnRect.Contains(Event.current.mousePosition))
            {
                mDraftRuntime.panelMode = mode;
                MarkChanged();
                Event.current.Use();
            }
        }

        // ==================== Page 8: 发布检查 ====================
        private void DrawReleaseCheckPage()
        {
            ControlCenterUIKit.DrawSectionHeader(
                "正式发布只读安全体检",
                "基于 LogBuildValidator，只读核查目标平台宏、实际构建场景、新旧面板、配置资产与 build_info，绝不自动修改工程");

            bool hasResult = mLastValidationResult != null;
            bool hasErr = hasResult && mLastValidationResult.HasErrors;
            bool hasWarn = hasResult && mLastValidationResult.HasWarnings;

            Color accentCol = !hasResult
                ? ControlCenterUIKit.Accent
                : (hasErr ? ControlCenterUIKit.Danger : (hasWarn ? ControlCenterUIKit.Warning : ControlCenterUIKit.Success));

            Rect banner = GUILayoutUtility.GetRect(10f, 68f, GUILayout.ExpandWidth(true), GUILayout.Height(68f));
            GUI.Box(banner, GUIContent.none, ControlCenterUIKit.CardBox);
            ControlCenterUIKit.DrawLeftAccentStrip(banner, accentCol, 3f);

            string bTitle = !hasResult
                ? "尚未执行本次发布体检"
                : (hasErr
                    ? $"体检发现 {mLastValidationResult.Errors.Count} 项发布阻断错误"
                    : (hasWarn ? $"体检通过，含 {mLastValidationResult.Warnings.Count} 条告警" : "正式发布体检全部通过"));
            string bSub = $"检查目标：{EditorUserBuildSettings.activeBuildTarget} · 检查过程全程只读，不会保存场景或改动宏";

            float btnW = 186f;
            GUI.Label(new Rect(banner.x + 18f, banner.y + 13f, banner.width - btnW - 44f, 22f), bTitle, ControlCenterUIKit.CardTitle);
            GUI.Label(new Rect(banner.x + 18f, banner.y + 37f, banner.width - btnW - 44f, 20f), bSub, ControlCenterUIKit.MutedLabel);

            if (ControlCenterUIKit.DrawButton(new Rect(banner.xMax - 16f - btnW, banner.y + 18f, btnW, 32f), "立即执行正式发布检查", primary: true, icon: DebugIconId.Shield))
            {
                EditorApplication.delayCall += () =>
                {
                    if (this == null) return;
                    mLastValidationResult = LogBuildValidator.ValidateReleaseBuild(EditorUserBuildSettings.activeBuildTarget);
                    Repaint();
                };
            }

            if (!hasResult)
            {
                return;
            }

            GUILayout.Space(14f);

            // 2x2 状态体检摘要卡片
            const float gap = 12f;
            Rect row1 = GUILayoutUtility.GetRect(10f, 82f, GUILayout.ExpandWidth(true), GUILayout.Height(82f));
            float halfW = Mathf.Floor((row1.width - gap) * 0.5f);

            DrawCheckSummaryCard(
                new Rect(row1.x, row1.y, halfW, row1.height),
                "脚本宏 OPEN_LOG",
                !mLastValidationResult.OpenLogEnabled,
                mLastValidationResult.OpenLogEnabled ? "当前平台仍开启 OPEN_LOG，正式包必须移除" : "已关闭，日志调用点将在编译期完整剔除");

            DrawCheckSummaryCard(
                new Rect(row1.x + halfW + gap, row1.y, row1.width - halfW - gap, row1.height),
                "StreamingAssets/build_info",
                string.IsNullOrEmpty(mLastValidationResult.BuildInfoIssue),
                string.IsNullOrEmpty(mLastValidationResult.BuildInfoIssue) ? "文件干净，无构建主机名或时间戳残留" : mLastValidationResult.BuildInfoIssue);

            GUILayout.Space(10f);

            Rect row2 = GUILayoutUtility.GetRect(10f, 82f, GUILayout.ExpandWidth(true), GUILayout.Height(82f));
            bool sceneOk = mLastValidationResult.ResidualDebugPanels.Count == 0 && mLastValidationResult.UnverifiableAssets.Count == 0;
            DrawCheckSummaryCard(
                new Rect(row2.x, row2.y, halfW, row2.height),
                "构建场景调试面板残留",
                sceneOk,
                sceneOk
                    ? "已启用的构建场景中未发现 ZMDebugViewer / PerformanceOverlay 残留或不可检查资源"
                    : $"残留面板 {mLastValidationResult.ResidualDebugPanels.Count} 处，不可检查资源 {mLastValidationResult.UnverifiableAssets.Count} 处");

            DrawCheckSummaryCard(
                new Rect(row2.x + halfW + gap, row2.y, row2.width - halfW - gap, row2.height),
                "运行时配置资产 (RuntimeSettings)",
                string.IsNullOrEmpty(mLastValidationResult.RuntimeSettingsIssue),
                string.IsNullOrEmpty(mLastValidationResult.RuntimeSettingsIssue) ? "无调试开关残留或未生成额外配置资产" : mLastValidationResult.RuntimeSettingsIssue);

            GUILayout.Space(14f);

            // 完整只读检查报告（缓存格式化字符串与折行高度，避免 MouseMove 悬停每像素重复生成报告）
            int estWInt = Mathf.RoundToInt(Mathf.Max(260f, position.width - SidebarWidth - 96f));
            if (!ReferenceEquals(mLastValidationResult, mCachedReportResultRef) || string.IsNullOrEmpty(mCachedReportText))
            {
                mCachedReportResultRef = mLastValidationResult;
                mCachedReportText = mLastValidationResult.FormatReport();
                mCachedReportWidth = -1;
            }
            if (estWInt != mCachedReportWidth)
            {
                mCachedReportWidth = estWInt;
                mCachedReportHeight = ControlCenterUIKit.CodePreviewLabel.CalcHeight(new GUIContent(mCachedReportText), estWInt);
            }
            string report = mCachedReportText;
            float bodyH = mCachedReportHeight;
            Rect repCard = GUILayoutUtility.GetRect(10f, bodyH + 46f, GUILayout.ExpandWidth(true), GUILayout.Height(bodyH + 46f));
            GUI.Box(repCard, GUIContent.none, ControlCenterUIKit.InsetBox);
            GUI.Label(new Rect(repCard.x + 14f, repCard.y + 10f, repCard.width - 28f, 20f), "完整只读检查报告", ControlCenterUIKit.EllipsisSecondaryBold);
            GUI.Label(new Rect(repCard.x + 14f, repCard.y + 34f, repCard.width - 28f, bodyH + 4f), report, ControlCenterUIKit.CodePreviewLabel);
        }

        private void DrawCheckSummaryCard(Rect rect, string title, bool passed, string detail)
        {
            GUI.Box(rect, GUIContent.none, ControlCenterUIKit.CardBox);
            string badgeText = passed ? "通过" : "阻断";
            float badgeW = ControlCenterUIKit.MeasureTagBadgeWidth(badgeText);

            GUI.Label(new Rect(rect.x + 14f, rect.y + 11f, Mathf.Max(60f, rect.width - 36f - badgeW), 22f), title, ControlCenterUIKit.RowTitleBold);
            ControlCenterUIKit.DrawTagBadge(
                new Rect(rect.xMax - 14f - badgeW, rect.y + 11f, badgeW, 22f),
                badgeText,
                passed ? ControlCenterTone.Success : ControlCenterTone.Danger);

            GUI.Label(new Rect(rect.x + 14f, rect.y + 38f, rect.width - 28f, rect.height - 46f), detail, ControlCenterUIKit.CardBody);
        }

        // ==================== 预设、保存与数据逻辑（100% 沿用既有契约） ====================
        private void BuildPresetPreview(DebugPresetKind preset)
        {
            mPreviewPreset = preset;
            mPresetDiffs.Clear();

            ZMDebugKitRuntimeSettings candidate = CreateInstance<ZMDebugKitRuntimeSettings>();
            candidate.hideFlags = HideFlags.HideAndDontSave;
            try
            {
                EditorUtility.CopySerialized(mDraftRuntime, candidate);
                candidate.ApplyPreset(preset);

                CompareDiff("openLog（运行时日志）", FormatBool(mDraftRuntime.openLog), FormatBool(candidate.openLog));
                CompareDiff("openTime（时间戳）", FormatBool(mDraftRuntime.openTime), FormatBool(candidate.openTime));
                CompareDiff("showThreadID（线程 ID）", FormatBool(mDraftRuntime.showThreadID), FormatBool(candidate.showThreadID));
                CompareDiff("showColorName（颜色名称）", FormatBool(mDraftRuntime.showColorName), FormatBool(candidate.showColorName));
                CompareDiff("minLogLevel（最低等级）", mDraftRuntime.minLogLevel.ToString(), candidate.minLogLevel.ToString());
                CompareDiff("logSave（本地落盘）", FormatBool(mDraftRuntime.logSave), FormatBool(candidate.logSave));
                CompareDiff("showFPS（默认 FPS）", FormatBool(mDraftRuntime.showFPS), FormatBool(candidate.showFPS));
                CompareDiff("enableShakeToToggle（摇一摇）", FormatBool(mDraftRuntime.enableShakeToToggle), FormatBool(candidate.enableShakeToToggle));
                CompareDiff("hideFloatingFpsCapsule（纯净隐藏）", FormatBool(mDraftRuntime.hideFloatingFpsCapsule), FormatBool(candidate.hideFloatingFpsCapsule));
                CompareDiff("enableBuiltInSensitiveFilter（内置脱敏）", FormatBool(mDraftRuntime.enableBuiltInSensitiveFilter), FormatBool(candidate.enableBuiltInSensitiveFilter));
                CompareDiff("enableDuplicateErrorSummary", FormatBool(mDraftRuntime.enableDuplicateErrorSummary), FormatBool(candidate.enableDuplicateErrorSummary));
                CompareDiff("enableExceptionSnapshots", FormatBool(mDraftRuntime.enableExceptionSnapshots), FormatBool(candidate.enableExceptionSnapshots));
                CompareDiff("panelMode（调试面板）", mDraftRuntime.panelMode.ToString(), candidate.panelMode.ToString());
                CompareDiff("showPerformanceOverlay", FormatBool(mDraftRuntime.showPerformanceOverlay), FormatBool(candidate.showPerformanceOverlay));

                BuildTargetGroup group = BuildPipeline.GetBuildTargetGroup(EditorUserBuildSettings.activeBuildTarget);
                bool currentMacro = ScriptingDefineSymbols.HasScriptingDefineSymbol(group, LogEditor.OpenLogSymbol);
                bool targetMacro = preset != DebugPresetKind.Release;
                if (currentMacro != targetMacro)
                {
                    mPresetDiffs.Add(new PresetDiffItem
                    {
                        Label = "平台脚本宏 OPEN_LOG",
                        Before = currentMacro ? "已开启" : "已关闭",
                        After = targetMacro ? "确保开启" : "确保移除"
                    });
                }
            }
            finally
            {
                DestroyImmediate(candidate);
            }

            Repaint();
        }

        private void CompareDiff(string label, string before, string after)
        {
            if (!string.Equals(before, after, StringComparison.Ordinal))
            {
                mPresetDiffs.Add(new PresetDiffItem { Label = label, Before = before, After = after });
            }
        }

        private void ActivateAutoModePreset(DebugPresetKind preset)
        {
            if (mDraftRuntime.presetKind != preset)
            {
                mDraftRuntime.SelectEditingPreset(preset);
                mDraftEditor.lastSelectedPreset = preset;
                mNumericInputBuffers.Clear();
                mInvalidNumericBufferKeys.Clear();
                MarkChanged();
            }

            NotifyDraftPresetSelected(preset);
            Repaint();
        }

        private void ApplyPreviewedPreset(DebugPresetKind preset)
        {
            mDraftRuntime.ApplyPreset(preset);
            mDraftEditor.lastSelectedPreset = preset;
            mPreviewPreset = null;
            mPresetDiffs.Clear();
            mNumericInputBuffers.Clear();
            mInvalidNumericBufferKeys.Clear();
            MarkChanged();

            NotifyDraftPresetSelected(preset);
            Repaint();
        }

        private void NotifyDraftPresetSelected(DebugPresetKind preset)
        {
            if (Application.isPlaying)
            {
                ApplyDraftToLiveSessionIfPlaying();

                if (preset == DebugPresetKind.Release)
                {
                    SetBanner("当前处于 Play 运行态：已立即静默本次会话日志与面板；退出运行后点击「保存配置」即可落盘并移除 OPEN_LOG 宏。", MessageType.Warning);
                }
                else
                {
                    SetBanner($"当前处于 Play 运行态：已将本会话切为「{GetPresetChineseName(preset)}」（退出运行后点「保存配置」落盘并同步 OPEN_LOG 宏）。", MessageType.Info);
                }
                return;
            }

            BuildTargetGroup activeGroup = BuildPipeline.GetBuildTargetGroup(EditorUserBuildSettings.activeBuildTarget);
            bool curMacroOn = ScriptingDefineSymbols.HasScriptingDefineSymbol(activeGroup, LogEditor.OpenLogSymbol);
            bool wantMacroOn = preset != DebugPresetKind.Release;

            if (curMacroOn != wantMacroOn)
            {
                string macroAction = wantMacroOn ? "开启 OPEN_LOG 宏" : "移除 OPEN_LOG 宏";
                SetBanner($"草稿已切为「{GetPresetChineseName(preset)}」· 点击右下角「保存配置」时将统一落盘并{macroAction}（切换过程零编译卡顿）。", MessageType.Info);
            }
            else
            {
                SetBanner($"草稿已切为「{GetPresetChineseName(preset)}」，点击右下角「保存配置」生效。", MessageType.Info);
            }
        }

        private void SaveDraftToProject()
        {
            if (mInvalidNumericBufferKeys.Count > 0)
            {
                SetBanner("保存被阻止：存在未修正的非数字输入项（" + string.Join(", ", mInvalidNumericBufferKeys) + "），请填写有效数值后再保存。", MessageType.Error);
                return;
            }

            if (mDraftRuntime.presetKind == DebugPresetKind.Release)
            {
                // 正式预设落盘时强制清空顶层钉钉 Webhook / 密钥，防止明文固化进 resources.assets 阻断发布检查
                mDraftRuntime.dingTalkWebhookUrl = string.Empty;
                mDraftRuntime.dingTalkSecret = string.Empty;
            }

            mDraftRuntime.SyncActiveProfileFromTopLevel();
            mDraftRuntime.schemaVersion = ZMDebugKitRuntimeSettings.CurrentSchemaVersion;

            if (!mDraftRuntime.Validate(out List<string> runtimeIssues))
            {
                SetBanner("保存被阻止：存在非法限额 -> " + string.Join("; ", runtimeIssues), MessageType.Error);
                return;
            }

            List<string> devIssues = mDraftEditor.ValidateDeveloperMappings();
            if (devIssues.Count > 0)
            {
                SetBanner("保存被阻止：开发者通道存在冲突 -> " + string.Join("; ", devIssues), MessageType.Error);
                return;
            }

            if (!mDraftEditor.Save())
            {
                SetBanner("保存被阻止：无法写入 ProjectSettings/ZMDebugKitEditorSettings.json，请检查目录或文件只读权限。", MessageType.Error);
                return;
            }

            ZMDebugKitRuntimeSettings asset = AssetDatabase.LoadAssetAtPath<ZMDebugKitRuntimeSettings>(ZMDebugKitRuntimeSettings.DefaultAssetPath);
            if (asset == null)
            {
                EnsureFolderExists("Assets/Resources");
                asset = CreateInstance<ZMDebugKitRuntimeSettings>();
                EditorUtility.CopySerialized(mDraftRuntime, asset);
                asset.hideFlags = HideFlags.None;
                AssetDatabase.CreateAsset(asset, ZMDebugKitRuntimeSettings.DefaultAssetPath);
                Undo.RegisterCreatedObjectUndo(asset, "Create ZMDebugKit Runtime Settings");
            }
            else
            {
                Undo.RegisterCompleteObjectUndo(asset, "Update ZMDebugKit Runtime Settings");
                EditorUtility.CopySerialized(mDraftRuntime, asset);
                asset.hideFlags = HideFlags.None;
                EditorUtility.SetDirty(asset);
            }

            AssetDatabase.SaveAssets();
            mNumericInputBuffers.Clear();
            mInvalidNumericBufferKeys.Clear();
            mHasSavedRuntimeAsset = true;
            mHasUnsavedChanges = false;
            mNextHeaderMacroRefreshAt = 0d;

            // 仅在点击「保存配置」时统一同步 OPEN_LOG 宏（幂等，宏未变化时不触发多余重编译）
            bool wantOpenLog = mDraftRuntime.presetKind != DebugPresetKind.Release;
            bool macroChanged = ZMDebugKitBuildController.SetOpenLogEnabled(wantOpenLog);

            if (mDraftRuntime.presetKind == DebugPresetKind.Release)
            {
                mLastValidationResult = LogBuildValidator.ValidateReleaseBuild(EditorUserBuildSettings.activeBuildTarget);
                string macroMsg = macroChanged ? "并已移除 OPEN_LOG 宏" : "（OPEN_LOG 宏已处于关闭状态）";
                SetBanner(
                    $"已保存「正式预设」配置资产{macroMsg}；可在左侧「发布检查」查看完整体检。",
                    mLastValidationResult.HasErrors ? MessageType.Warning : MessageType.Info);
            }
            else
            {
                string macroMsg = macroChanged ? "并已开启 OPEN_LOG 宏" : "（OPEN_LOG 宏已开启）";
                SetBanner($"已保存「{GetPresetChineseName(mDraftRuntime.presetKind)}」配置资产与编辑器设置{macroMsg}。", MessageType.Info);
            }

            Repaint();
        }

        private void RefreshHistoryFilesData()
        {
            string rawDir = Application.persistentDataPath;
            string scanDir = string.IsNullOrWhiteSpace(rawDir) ? string.Empty : Path.GetFullPath(rawDir);
            mAllHistoryFiles = LogHistoryBrowser.ScanDirectory(scanDir, string.Empty);
            FilterHistoryFilesInMemory();
        }

        private void FilterHistoryFilesInMemory()
        {
            if (mAllHistoryFiles == null || mAllHistoryFiles.Count == 0)
            {
                mHistoryFiles = new List<LogHistoryFileEntry>();
            }
            else if (string.IsNullOrWhiteSpace(mHistorySearch))
            {
                mHistoryFiles = new List<LogHistoryFileEntry>(mAllHistoryFiles);
            }
            else
            {
                string kw = mHistorySearch.Trim();
                List<LogHistoryFileEntry> filtered = new List<LogHistoryFileEntry>(mAllHistoryFiles.Count);
                for (int i = 0; i < mAllHistoryFiles.Count; i++)
                {
                    LogHistoryFileEntry item = mAllHistoryFiles[i];
                    if (item != null
                        && !string.IsNullOrEmpty(item.FileName)
                        && item.FileName.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        filtered.Add(item);
                    }
                }
                mHistoryFiles = filtered;
            }

            if (mHistoryFiles.Count == 0)
            {
                mSelectedHistoryPath = null;
                mSelectedHistoryPreview = null;
                return;
            }

            bool stillExists = !string.IsNullOrEmpty(mSelectedHistoryPath)
                && mHistoryFiles.Exists(e => string.Equals(e.FullPath, mSelectedHistoryPath, StringComparison.OrdinalIgnoreCase));
            if (!stillExists)
            {
                mSelectedHistoryPath = mHistoryFiles[0].FullPath;
                mSelectedHistoryPreview = LogHistoryBrowser.ReadTailPreview(mSelectedHistoryPath);
            }
            else if (mSelectedHistoryPreview == null)
            {
                mSelectedHistoryPreview = LogHistoryBrowser.ReadTailPreview(mSelectedHistoryPath);
            }
        }

        private void MarkChanged()
        {
            mDraftRuntime?.SyncActiveProfileFromTopLevel();
            if (Application.isPlaying)
            {
                ApplyDraftToLiveSessionIfPlaying();
            }
            mHasUnsavedChanges = true;
            Repaint();
        }

        private void ApplyDraftToLiveSessionIfPlaying()
        {
            if (!Application.isPlaying || mDraftRuntime == null || Debuger.cfg == null)
            {
                return;
            }

            LogConfig live = Debuger.cfg;
            live.openLog = mDraftRuntime.openLog;
            live.minLogLevel = mDraftRuntime.minLogLevel;
            live.logHeadFix = mDraftRuntime.logHeadFix ?? "###";
            live.openTime = mDraftRuntime.openTime;
            live.showThreadID = mDraftRuntime.showThreadID;
            live.showColorName = mDraftRuntime.showColorName;
            live.showFPS = mDraftRuntime.showFPS;
            live.enableDuplicateErrorSummary = mDraftRuntime.enableDuplicateErrorSummary;
            if (!float.IsNaN(mDraftRuntime.duplicateSummaryWindowSeconds)
                && !float.IsInfinity(mDraftRuntime.duplicateSummaryWindowSeconds)
                && mDraftRuntime.duplicateSummaryWindowSeconds > 0f)
            {
                live.duplicateSummaryWindowSeconds = mDraftRuntime.duplicateSummaryWindowSeconds;
            }
            live.enableExceptionSnapshots = mDraftRuntime.enableExceptionSnapshots;
            live.snapshotIncludeError = mDraftRuntime.snapshotIncludeError;
            live.panelMode = mDraftRuntime.panelMode;
            live.enableShakeToToggle = mDraftRuntime.enableShakeToToggle;
            live.hideFloatingFpsCapsule = mDraftRuntime.hideFloatingFpsCapsule;
            live.viewerFontScale = mDraftRuntime.viewerFontScale;
            live.viewerFont = mDraftRuntime.viewerFont;
            live.showPerformanceOverlay = mDraftRuntime.showPerformanceOverlay;
            live.performanceDetailedMode = mDraftRuntime.performanceDetailedMode;
            live.dingTalkWebhookUrl = string.IsNullOrWhiteSpace(mDraftRuntime.dingTalkWebhookUrl) ? string.Empty : mDraftRuntime.dingTalkWebhookUrl.Trim();
            live.dingTalkSecret = string.IsNullOrWhiteSpace(mDraftRuntime.dingTalkSecret) ? string.Empty : mDraftRuntime.dingTalkSecret.Trim();

            if (mDraftRuntime.enableBuiltInSensitiveFilter)
            {
                if (live.logFileFilter == null) live.logFileFilter = ZMDebugKitRuntimeSettings.SanitizeSensitiveContent;
                if (live.snapshotAndExportFilter == null) live.snapshotAndExportFilter = ZMDebugKitRuntimeSettings.SanitizeSensitiveContent;
            }
            else
            {
                if (live.logFileFilter == (Func<string, string>)ZMDebugKitRuntimeSettings.SanitizeSensitiveContent) live.logFileFilter = null;
                if (live.snapshotAndExportFilter == (Func<string, string>)ZMDebugKitRuntimeSettings.SanitizeSensitiveContent) live.snapshotAndExportFilter = null;
            }

            Debuger.SetLogLevel(mDraftRuntime.minLogLevel);
            if (mDraftEditor != null)
            {
                DeveloperLogRegistry.ClearDeveloper();
                mDraftEditor.ApplyDevelopersToRegistry();
            }
            DebugThemePalette.SetUserUiScale(mDraftRuntime.viewerFontScale, persist: false);
            ExceptionSnapshotManager.Shared.ConfigureFromConfig(live);

            if (live.openLog && live.showPerformanceOverlay)
            {
                PerformanceOverlay.Show(live.performanceDetailedMode);
            }
            else
            {
                PerformanceOverlay.Hide();
            }

            if (live.openLog && live.panelMode == DebugPanelMode.ModernViewer)
            {
                ZMDebugViewer viewer = ZMDebugViewer.EnsureActiveInstance();
                viewer?.OnConfigReloaded();
            }
            else
            {
                ZMDebugViewer.Hide();
            }

            Debuger.MarkSessionConfigOverridden();
        }

        private void SetBanner(string message, MessageType type)
        {
            mStatusBanner = message;
            mStatusBannerType = type;
            Repaint();
        }

        private string GetEffectiveSourceText()
        {
            if (Application.isPlaying)
            {
                return Debuger.ActiveConfigSource.ToString();
            }

            return mHasSavedRuntimeAsset ? "项目配置资产" : "内置默认值";
        }

        private static string FormatBool(bool v) => v ? "开启" : "关闭";

        private static string FormatTargetLabel(BuildTarget target)
        {
            if (target == BuildTarget.StandaloneWindows64 || target == BuildTarget.StandaloneWindows) return "Windows";
            if (target == BuildTarget.StandaloneOSX) return "macOS";
            return target.ToString();
        }

        private static string FormatScriptingBackendLabel(BuildTargetGroup group)
        {
            try
            {
#if UNITY_2021_2_OR_NEWER
                ScriptingImplementation impl = PlayerSettings.GetScriptingBackend(UnityEditor.Build.NamedBuildTarget.FromBuildTargetGroup(group));
#else
                ScriptingImplementation impl = PlayerSettings.GetScriptingBackend(group);
#endif
                return impl == ScriptingImplementation.Mono2x ? "Mono" : impl.ToString();
            }
            catch
            {
                return string.Empty;
            }
        }

        private static string GetPresetChineseName(DebugPresetKind kind)
        {
            switch (kind)
            {
                case DebugPresetKind.Development: return "开发预设";
                case DebugPresetKind.Testing: return "测试预设";
                case DebugPresetKind.Release: return "正式预设";
                default: return kind.ToString();
            }
        }

        private static void EnsureFolderExists(string assetFolderPath)
        {
            if (AssetDatabase.IsValidFolder(assetFolderPath))
            {
                return;
            }

            string parent = Path.GetDirectoryName(assetFolderPath)?.Replace('\\', '/');
            string leaf = Path.GetFileName(assetFolderPath);
            if (!string.IsNullOrEmpty(parent) && !AssetDatabase.IsValidFolder(parent))
            {
                EnsureFolderExists(parent);
            }

            AssetDatabase.CreateFolder(parent, leaf);
        }
    }
}
