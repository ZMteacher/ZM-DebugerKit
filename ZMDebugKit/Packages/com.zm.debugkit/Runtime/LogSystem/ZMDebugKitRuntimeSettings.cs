using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using UnityEngine;

namespace ZM.DebugerKit
{
    /// <summary>
    /// 生效配置来源说明（供 F01 配置中心与 F07 设置页直观展示）。
    /// </summary>
    public enum LogConfigSource
    {
        BuiltInDefault = 0,
        ProjectRuntimeAsset = 1,
        ExplicitCodeConfig = 2,
        SessionOverride = 3
    }

    [Serializable]
    public sealed class ModuleConfigEntry
    {
        public string moduleName = string.Empty;
        public bool enabled = true;
        public bool overrideMinLevel = false;
        public LogLevel minLevel = LogLevel.Trace;
    }

    /// <summary>
    /// 单个构建环境（开发 / 测试 / 正式）的独立运行期开关档案。
    /// 在「按构建环境自动匹配预设」模式下，调试工具中心在同一份资产内独立维护三套环境档案，启动时自动按环境命中。
    /// </summary>
    [Serializable]
    public sealed class EnvironmentPresetProfile
    {
        public bool openLog = true;
        public LogLevel minLogLevel = LogLevel.Trace;
        public string logHeadFix = "###";
        public bool openTime = true;
        public bool showThreadID = true;
        public bool showColorName = true;
        public bool logSave = true;
        public bool showFPS = true;
        public bool enableDuplicateErrorSummary = false;
        public float duplicateSummaryWindowSeconds = 5f;
        public bool enableExceptionSnapshots = false;
        public bool snapshotIncludeError = false;
        public bool enableBuiltInSensitiveFilter = true;
        public DebugPanelMode panelMode = DebugPanelMode.ModernViewer;
        public bool enableShakeToToggle = true;
        public bool hideFloatingFpsCapsule = false;
        public float viewerFontScale = 0.8f;
        public bool showPerformanceOverlay = false;
        public bool performanceDetailedMode = false;

        public static EnvironmentPresetProfile CreateDefault(DebugPresetKind preset)
        {
            switch (preset)
            {
                case DebugPresetKind.Testing:
                    return new EnvironmentPresetProfile
                    {
                        openLog = true,
                        minLogLevel = LogLevel.Debug,
                        logHeadFix = "###",
                        openTime = true,
                        showThreadID = true,
                        showColorName = true,
                        logSave = true,
                        showFPS = true,
                        enableDuplicateErrorSummary = true,
                        duplicateSummaryWindowSeconds = 5f,
                        enableExceptionSnapshots = true,
                        snapshotIncludeError = true,
                        enableBuiltInSensitiveFilter = true,
                        panelMode = DebugPanelMode.ModernViewer,
                        enableShakeToToggle = true,
                        hideFloatingFpsCapsule = false,
                        viewerFontScale = DebugThemePalette.DefaultUserUiScale,
                        showPerformanceOverlay = false,
                        performanceDetailedMode = false
                    };

                case DebugPresetKind.Release:
                    return new EnvironmentPresetProfile
                    {
                        openLog = false,
                        minLogLevel = LogLevel.Off,
                        logHeadFix = "###",
                        openTime = false,
                        showThreadID = false,
                        showColorName = false,
                        logSave = false,
                        showFPS = false,
                        enableDuplicateErrorSummary = false,
                        duplicateSummaryWindowSeconds = 5f,
                        enableExceptionSnapshots = false,
                        snapshotIncludeError = false,
                        enableBuiltInSensitiveFilter = true,
                        panelMode = DebugPanelMode.Disabled,
                        enableShakeToToggle = false,
                        hideFloatingFpsCapsule = true,
                        viewerFontScale = DebugThemePalette.DefaultUserUiScale,
                        showPerformanceOverlay = false,
                        performanceDetailedMode = false
                    };

                case DebugPresetKind.Development:
                default:
                    return new EnvironmentPresetProfile
                    {
                        openLog = true,
                        minLogLevel = LogLevel.Trace,
                        logHeadFix = "###",
                        openTime = true,
                        showThreadID = true,
                        showColorName = true,
                        logSave = true,
                        showFPS = true,
                        enableDuplicateErrorSummary = false,
                        duplicateSummaryWindowSeconds = 5f,
                        enableExceptionSnapshots = false,
                        snapshotIncludeError = false,
                        enableBuiltInSensitiveFilter = true,
                        panelMode = DebugPanelMode.ModernViewer,
                        enableShakeToToggle = true,
                        hideFloatingFpsCapsule = false,
                        viewerFontScale = DebugThemePalette.DefaultUserUiScale,
                        showPerformanceOverlay = false,
                        performanceDetailedMode = false
                    };
            }
        }

        public EnvironmentPresetProfile Clone()
        {
            return new EnvironmentPresetProfile
            {
                openLog = openLog,
                minLogLevel = minLogLevel,
                logHeadFix = logHeadFix,
                openTime = openTime,
                showThreadID = showThreadID,
                showColorName = showColorName,
                logSave = logSave,
                showFPS = showFPS,
                enableDuplicateErrorSummary = enableDuplicateErrorSummary,
                duplicateSummaryWindowSeconds = duplicateSummaryWindowSeconds,
                enableExceptionSnapshots = enableExceptionSnapshots,
                snapshotIncludeError = snapshotIncludeError,
                enableBuiltInSensitiveFilter = enableBuiltInSensitiveFilter,
                panelMode = panelMode,
                enableShakeToToggle = enableShakeToToggle,
                hideFloatingFpsCapsule = hideFloatingFpsCapsule,
                viewerFontScale = viewerFontScale,
                showPerformanceOverlay = showPerformanceOverlay,
                performanceDetailedMode = performanceDetailedMode
            };
        }
    }

    /// <summary>
    /// F01 统一项目运行时配置资产（Single Source of Truth）：
    /// - 仅包含运行期安全字段，绝不包含开发者名单、委托或编辑器偏好
    /// - 支持「按构建环境自动匹配预设」（Editor -> Development / Development Build -> Testing / Release -> Release）与「固定使用当前配置」双模式
    /// - 统一收口面板手势、纯净隐藏、字号倍率、自定义字体、内置脱敏、钉钉 Webhook 与免挂组件自动启动开关
    /// - 仅当用户在配置中心显式保存时创建；缺失、损坏或旧版时安全回退内置默认值
    /// </summary>
    public sealed class ZMDebugKitRuntimeSettings : ScriptableObject
    {
        public const int CurrentSchemaVersion = 3;
        public const string ResourcesLoadName = "ZMDebugKitRuntimeSettings";
        public const string DefaultAssetPath = "Assets/Resources/ZMDebugKitRuntimeSettings.asset";

        // 纯 C# 正则（不启用 Compiled 以免 IL2CPP / WebGL AOT 解释开销，并同时覆盖 key=val、JSON "key": "val" 与 Authorization: Bearer <jwt>）：
        // 供后台落盘线程与快照/导出/钉钉脱敏安全共用（绝不调用任何 Unity 主线程 API）
        private static readonly Regex BuiltInSecretPattern = new Regex(
            @"(token|access_token|refresh_token|password|passwd|pwd|secret|session_?key|authorization)""?\s*[:=]\s*(?:""[^""\r\n]*""|'[^'\r\n]*'|Bearer\s+[^\s,&""';\r\n}]+|[^\s,&""';\r\n}]+)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public int schemaVersion = CurrentSchemaVersion;
        public DebugPresetKind presetKind = DebugPresetKind.Development;
        public DebugEnvironmentRoutingMode environmentRouting = DebugEnvironmentRoutingMode.FixedPreset;
        public bool autoInitializeOnStartup = false;

        [Header("基础与日志等级（当前编辑中的预设视图）")]
        public bool openLog = true;
        public LogLevel minLogLevel = LogLevel.Trace;
        public string logHeadFix = "###";
        public bool openTime = true;
        public bool showThreadID = true;
        public bool showColorName = true;
        public bool showFPS = true;
        public bool enableBuiltInSensitiveFilter = true;

        [Header("文件与存储保护")]
        public bool logSave = true;
        public int maxQueueCount = LogConfig.DefaultMaxQueueCount;
        public int maxQueueBytes = LogConfig.DefaultMaxQueueBytes;
        public int maxSingleLogBytes = LogConfig.DefaultMaxSingleLogBytes;
        public long maxFileSizeBytes = LogConfig.DefaultMaxFileSizeBytes;
        public int maxManagedFileCount = LogConfig.DefaultMaxManagedFileCount;
        public int maxFileRetentionDays = LogConfig.DefaultMaxFileRetentionDays;
        public int shutdownFlushTimeoutMs = LogConfig.DefaultShutdownFlushTimeoutMs;

        [Header("限频汇总与异常快照")]
        public bool enableDuplicateErrorSummary = false;
        public float duplicateSummaryWindowSeconds = 5f;
        public bool enableExceptionSnapshots = false;
        public bool snapshotIncludeError = false;

        [Header("面板、手势、字体与协同推送")]
        public DebugPanelMode panelMode = DebugPanelMode.ModernViewer;
        public bool enableShakeToToggle = true;
        public bool hideFloatingFpsCapsule = false;
        public float viewerFontScale = 0.8f;
        public Font viewerFont;
        public bool showPerformanceOverlay = false;
        public bool performanceDetailedMode = false;
        public string dingTalkWebhookUrl = string.Empty;
        public string dingTalkSecret = string.Empty;

        [Header("业务模块预设")]
        public List<ModuleConfigEntry> modules = new List<ModuleConfigEntry>();

        [Header("多环境独立预设档案（AutoByBuildEnvironment 模式使用）")]
        public bool profilesInitialized = false;
        public EnvironmentPresetProfile developmentProfile = EnvironmentPresetProfile.CreateDefault(DebugPresetKind.Development);
        public EnvironmentPresetProfile testingProfile = EnvironmentPresetProfile.CreateDefault(DebugPresetKind.Testing);
        public EnvironmentPresetProfile releaseProfile = EnvironmentPresetProfile.CreateDefault(DebugPresetKind.Release);

        /// <summary>
        /// 线程安全、纯 C# 的内置敏感信息脱敏回调（绝不触碰 Unity 主线程 API，可用于后台写盘线程与快照/导出/钉钉）。
        /// </summary>
        public static string SanitizeSensitiveContent(string input)
        {
            if (string.IsNullOrEmpty(input))
            {
                return string.Empty;
            }

            // 99.9% 的常规日志与 C# 堆栈不包含任何敏感关键字：零分配字符/子串预筛跳过正则状态机
            if (!ContainsPotentialSecretKeyword(input))
            {
                return input;
            }

            return BuiltInSecretPattern.Replace(input, "$1=***");
        }

        private static bool ContainsPotentialSecretKeyword(string input)
        {
            if (input.IndexOf('=') < 0 && input.IndexOf(':') < 0)
            {
                return false;
            }

            return input.IndexOf("tok", StringComparison.OrdinalIgnoreCase) >= 0
                || input.IndexOf("pass", StringComparison.OrdinalIgnoreCase) >= 0
                || input.IndexOf("pwd", StringComparison.OrdinalIgnoreCase) >= 0
                || input.IndexOf("sec", StringComparison.OrdinalIgnoreCase) >= 0
                || input.IndexOf("key", StringComparison.OrdinalIgnoreCase) >= 0
                || input.IndexOf("auth", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static RuntimeBuildEnvironment DetectCurrentBuildEnvironment()
        {
            return DetectCurrentBuildEnvironment(DebugPresetKind.Development);
        }

        public static RuntimeBuildEnvironment DetectCurrentBuildEnvironment(DebugPresetKind savedPresetKind)
        {
#if UNITY_EDITOR
            const bool isEditor = true;
#else
            const bool isEditor = false;
#endif
#if DEVELOPMENT_BUILD
            const bool isDevCompile = true;
#else
            const bool isDevCompile = false;
#endif
#if OPEN_LOG
            const bool openLogDefined = true;
#else
            const bool openLogDefined = false;
#endif
            return DetectBuildEnvironment(isEditor, isDevCompile || Debug.isDebugBuild, openLogDefined, savedPresetKind);
        }

        internal static RuntimeBuildEnvironment DetectBuildEnvironment(
            bool isEditor,
            bool isDevBuild,
            bool openLogDefined,
            DebugPresetKind savedPresetKind)
        {
            if (isEditor)
            {
                return RuntimeBuildEnvironment.Editor;
            }

            if (isDevBuild)
            {
                return RuntimeBuildEnvironment.DevelopmentPlayer;
            }

            // 商业项目常以非 Development（正式性能 IL2CPP）+ 开启 OPEN_LOG 打 QA 提测包：
            // 只要资产未切至正式预设，即按提测环境命中 Testing 档案，防止静默静音
            if (openLogDefined && savedPresetKind != DebugPresetKind.Release)
            {
                return RuntimeBuildEnvironment.DevelopmentPlayer;
            }

            return RuntimeBuildEnvironment.ReleasePlayer;
        }

        public static DebugPresetKind MapEnvironmentToPresetKind(RuntimeBuildEnvironment env)
        {
            switch (env)
            {
                case RuntimeBuildEnvironment.Editor:
                    return DebugPresetKind.Development;
                case RuntimeBuildEnvironment.DevelopmentPlayer:
                    return DebugPresetKind.Testing;
                case RuntimeBuildEnvironment.ReleasePlayer:
                default:
                    return DebugPresetKind.Release;
            }
        }

        public DebugPresetKind ResolvePresetKindForEnvironment(RuntimeBuildEnvironment env)
        {
            return environmentRouting == DebugEnvironmentRoutingMode.AutoByBuildEnvironment
                ? MapEnvironmentToPresetKind(env)
                : presetKind;
        }

        public void EnsureProfilesInitialized()
        {
            if (developmentProfile == null) developmentProfile = EnvironmentPresetProfile.CreateDefault(DebugPresetKind.Development);
            if (testingProfile == null) testingProfile = EnvironmentPresetProfile.CreateDefault(DebugPresetKind.Testing);
            if (releaseProfile == null) releaseProfile = EnvironmentPresetProfile.CreateDefault(DebugPresetKind.Release);

            if (!profilesInitialized)
            {
                // 旧版 schemaVersion==1 资产升级时，将原顶层字段同步到其 presetKind 对应档案，其余环境保持安全默认
                developmentProfile = EnvironmentPresetProfile.CreateDefault(DebugPresetKind.Development);
                testingProfile = EnvironmentPresetProfile.CreateDefault(DebugPresetKind.Testing);
                releaseProfile = EnvironmentPresetProfile.CreateDefault(DebugPresetKind.Release);
                profilesInitialized = true;
                schemaVersion = CurrentSchemaVersion;
                SyncActiveProfileFromTopLevel();
                return;
            }

            if (schemaVersion < 3)
            {
                // schemaVersion 2 -> 3 迁移：补齐新增到独立环境档案的输出格式、手势、字号与汇总窗口字段，避免旧资产反序列化为 false/0
                string safeHead = string.IsNullOrEmpty(logHeadFix) ? "###" : logHeadFix;
                float safeWin = (!float.IsNaN(duplicateSummaryWindowSeconds) && !float.IsInfinity(duplicateSummaryWindowSeconds) && duplicateSummaryWindowSeconds > 0f)
                    ? duplicateSummaryWindowSeconds
                    : 5f;
                float safeScale = (!float.IsNaN(viewerFontScale) && !float.IsInfinity(viewerFontScale) && viewerFontScale >= DebugThemePalette.MinUserUiScale)
                    ? Mathf.Clamp(viewerFontScale, DebugThemePalette.MinUserUiScale, DebugThemePalette.MaxUserUiScale)
                    : DebugThemePalette.DefaultUserUiScale;

                MigrateV2ProfileFields(developmentProfile, DebugPresetKind.Development, safeHead, safeWin, safeScale);
                MigrateV2ProfileFields(testingProfile, DebugPresetKind.Testing, safeHead, safeWin, safeScale);
                MigrateV2ProfileFields(releaseProfile, DebugPresetKind.Release, safeHead, safeWin, safeScale);
                schemaVersion = CurrentSchemaVersion;
            }
        }

        private static void MigrateV2ProfileFields(
            EnvironmentPresetProfile profile,
            DebugPresetKind kind,
            string fallbackHead,
            float fallbackWindowSec,
            float fallbackFontScale)
        {
            if (profile == null) return;
            bool isRelease = kind == DebugPresetKind.Release;
            profile.logHeadFix = string.IsNullOrEmpty(profile.logHeadFix) ? fallbackHead : profile.logHeadFix;
            profile.openTime = !isRelease;
            profile.showThreadID = !isRelease;
            profile.showColorName = !isRelease;
            profile.enableShakeToToggle = !isRelease;
            profile.duplicateSummaryWindowSeconds = profile.duplicateSummaryWindowSeconds > 0f ? profile.duplicateSummaryWindowSeconds : fallbackWindowSec;
            profile.viewerFontScale = profile.viewerFontScale >= DebugThemePalette.MinUserUiScale ? profile.viewerFontScale : fallbackFontScale;
        }

        public EnvironmentPresetProfile GetProfile(DebugPresetKind kind)
        {
            EnsureProfilesInitialized();
            switch (kind)
            {
                case DebugPresetKind.Testing: return testingProfile;
                case DebugPresetKind.Release: return releaseProfile;
                case DebugPresetKind.Development:
                default: return developmentProfile;
            }
        }

        public void SyncActiveProfileFromTopLevel()
        {
            if (developmentProfile == null) developmentProfile = EnvironmentPresetProfile.CreateDefault(DebugPresetKind.Development);
            if (testingProfile == null) testingProfile = EnvironmentPresetProfile.CreateDefault(DebugPresetKind.Testing);
            if (releaseProfile == null) releaseProfile = EnvironmentPresetProfile.CreateDefault(DebugPresetKind.Release);
            profilesInitialized = true;

            EnvironmentPresetProfile target = presetKind == DebugPresetKind.Testing
                ? testingProfile
                : (presetKind == DebugPresetKind.Release ? releaseProfile : developmentProfile);

            target.openLog = openLog;
            target.minLogLevel = ClampLevel(minLogLevel);
            target.logHeadFix = logHeadFix ?? "###";
            target.openTime = openTime;
            target.showThreadID = showThreadID;
            target.showColorName = showColorName;
            target.logSave = logSave;
            target.showFPS = showFPS;
            target.enableDuplicateErrorSummary = enableDuplicateErrorSummary;
            target.duplicateSummaryWindowSeconds = duplicateSummaryWindowSeconds;
            target.enableExceptionSnapshots = enableExceptionSnapshots;
            target.snapshotIncludeError = snapshotIncludeError;
            target.enableBuiltInSensitiveFilter = enableBuiltInSensitiveFilter;
            target.panelMode = panelMode == DebugPanelMode.Disabled ? DebugPanelMode.Disabled : DebugPanelMode.ModernViewer;
            target.enableShakeToToggle = enableShakeToToggle;
            target.hideFloatingFpsCapsule = hideFloatingFpsCapsule;
            target.viewerFontScale = viewerFontScale;
            target.showPerformanceOverlay = showPerformanceOverlay;
            target.performanceDetailedMode = performanceDetailedMode;
        }

        public void SelectEditingPreset(DebugPresetKind kind)
        {
            EnsureProfilesInitialized();
            SyncActiveProfileFromTopLevel();
            presetKind = kind;
            LoadTopLevelFromProfile(kind);
        }

        public void LoadTopLevelFromProfile(DebugPresetKind kind)
        {
            EnvironmentPresetProfile src = GetProfile(kind);
            presetKind = kind;
            openLog = src.openLog;
            minLogLevel = ClampLevel(src.minLogLevel);
            logHeadFix = src.logHeadFix ?? "###";
            openTime = src.openTime;
            showThreadID = src.showThreadID;
            showColorName = src.showColorName;
            logSave = src.logSave;
            showFPS = src.showFPS;
            enableDuplicateErrorSummary = src.enableDuplicateErrorSummary;
            duplicateSummaryWindowSeconds = (!float.IsNaN(src.duplicateSummaryWindowSeconds) && !float.IsInfinity(src.duplicateSummaryWindowSeconds) && src.duplicateSummaryWindowSeconds > 0f)
                ? src.duplicateSummaryWindowSeconds
                : 5f;
            enableExceptionSnapshots = src.enableExceptionSnapshots;
            snapshotIncludeError = src.snapshotIncludeError;
            enableBuiltInSensitiveFilter = src.enableBuiltInSensitiveFilter;
            panelMode = src.panelMode == DebugPanelMode.Disabled ? DebugPanelMode.Disabled : DebugPanelMode.ModernViewer;
            enableShakeToToggle = src.enableShakeToToggle;
            hideFloatingFpsCapsule = src.hideFloatingFpsCapsule;
            viewerFontScale = (!float.IsNaN(src.viewerFontScale) && !float.IsInfinity(src.viewerFontScale) && src.viewerFontScale >= DebugThemePalette.MinUserUiScale)
                ? Mathf.Clamp(src.viewerFontScale, DebugThemePalette.MinUserUiScale, DebugThemePalette.MaxUserUiScale)
                : DebugThemePalette.DefaultUserUiScale;
            showPerformanceOverlay = src.showPerformanceOverlay;
            performanceDetailedMode = src.performanceDetailedMode;
        }

        public void ApplyPreset(DebugPresetKind preset)
        {
            EnsureProfilesInitialized();
            schemaVersion = CurrentSchemaVersion;
            EnvironmentPresetProfile fresh = EnvironmentPresetProfile.CreateDefault(preset);
            switch (preset)
            {
                case DebugPresetKind.Testing:
                    testingProfile = fresh;
                    break;
                case DebugPresetKind.Release:
                    releaseProfile = fresh;
                    // 正式预设严禁将钉钉 Webhook 或签名密钥固化在 Resources 配置资产内，切换正式预设时主动清空
                    dingTalkWebhookUrl = string.Empty;
                    dingTalkSecret = string.Empty;
                    break;
                case DebugPresetKind.Development:
                default:
                    developmentProfile = fresh;
                    break;
            }
            LoadTopLevelFromProfile(preset);
        }

        public void ResetAllProfilesToDefault()
        {
            schemaVersion = CurrentSchemaVersion;
            autoInitializeOnStartup = false;
            maxQueueCount = LogConfig.DefaultMaxQueueCount;
            maxQueueBytes = LogConfig.DefaultMaxQueueBytes;
            maxSingleLogBytes = LogConfig.DefaultMaxSingleLogBytes;
            maxFileSizeBytes = LogConfig.DefaultMaxFileSizeBytes;
            maxManagedFileCount = LogConfig.DefaultMaxManagedFileCount;
            maxFileRetentionDays = LogConfig.DefaultMaxFileRetentionDays;
            shutdownFlushTimeoutMs = LogConfig.DefaultShutdownFlushTimeoutMs;
            logHeadFix = "###";
            duplicateSummaryWindowSeconds = 5f;
            developmentProfile = EnvironmentPresetProfile.CreateDefault(DebugPresetKind.Development);
            testingProfile = EnvironmentPresetProfile.CreateDefault(DebugPresetKind.Testing);
            releaseProfile = EnvironmentPresetProfile.CreateDefault(DebugPresetKind.Release);
            profilesInitialized = true;
            enableShakeToToggle = true;
            viewerFontScale = DebugThemePalette.DefaultUserUiScale;
            viewerFont = null;
            dingTalkWebhookUrl = string.Empty;
            dingTalkSecret = string.Empty;
            LoadTopLevelFromProfile(DebugPresetKind.Development);
        }

        public bool Validate(out List<string> issues)
        {
            issues = new List<string>();
            if (maxQueueCount < 64 || maxQueueCount > 200000)
                issues.Add($"maxQueueCount ({maxQueueCount}) 超出合理范围 [64, 200000]");
            if (maxQueueBytes < 64 * 1024 || maxQueueBytes > 256 * 1024 * 1024)
                issues.Add($"maxQueueBytes ({maxQueueBytes}) 超出合理范围 [64 KiB, 256 MiB]");
            if (maxSingleLogBytes < 1024 || maxSingleLogBytes > 2 * 1024 * 1024)
                issues.Add($"maxSingleLogBytes ({maxSingleLogBytes}) 超出合理范围 [1 KiB, 2 MiB]");
            if (maxFileSizeBytes < 64 * 1024 || maxFileSizeBytes > 512L * 1024 * 1024)
                issues.Add($"maxFileSizeBytes ({maxFileSizeBytes}) 超出合理范围 [64 KiB, 512 MiB]");
            if (maxManagedFileCount < 1 || maxManagedFileCount > 100)
                issues.Add($"maxManagedFileCount ({maxManagedFileCount}) 超出合理范围 [1, 100]");
            if (maxFileRetentionDays < 1 || maxFileRetentionDays > 365)
                issues.Add($"maxFileRetentionDays ({maxFileRetentionDays}) 超出合理范围 [1, 365]");
            if (shutdownFlushTimeoutMs < 50 || shutdownFlushTimeoutMs > 10000)
                issues.Add($"shutdownFlushTimeoutMs ({shutdownFlushTimeoutMs}) 超出合理范围 [50, 10000]");

            if (environmentRouting == DebugEnvironmentRoutingMode.AutoByBuildEnvironment)
            {
                EnsureProfilesInitialized();
                ValidateProfileValues("开发预设", developmentProfile, issues);
                ValidateProfileValues("测试预设", testingProfile, issues);
                ValidateProfileValues("正式预设", releaseProfile, issues);
            }
            else
            {
                if (float.IsNaN(duplicateSummaryWindowSeconds) || float.IsInfinity(duplicateSummaryWindowSeconds) || duplicateSummaryWindowSeconds <= 0f)
                    issues.Add($"duplicateSummaryWindowSeconds ({duplicateSummaryWindowSeconds}) 必须为正数");
                if (float.IsNaN(viewerFontScale) || float.IsInfinity(viewerFontScale) || viewerFontScale < DebugThemePalette.MinUserUiScale || viewerFontScale > DebugThemePalette.MaxUserUiScale)
                    issues.Add($"viewerFontScale ({viewerFontScale}) 超出合理范围 [{DebugThemePalette.MinUserUiScale:F1}, {DebugThemePalette.MaxUserUiScale:F1}]");
            }

            return issues.Count == 0;
        }

        private static void ValidateProfileValues(string label, EnvironmentPresetProfile profile, List<string> issues)
        {
            if (profile == null) return;
            if (float.IsNaN(profile.duplicateSummaryWindowSeconds) || float.IsInfinity(profile.duplicateSummaryWindowSeconds) || profile.duplicateSummaryWindowSeconds <= 0f)
                issues.Add($"{label}.duplicateSummaryWindowSeconds ({profile.duplicateSummaryWindowSeconds}) 必须为正数");
            if (float.IsNaN(profile.viewerFontScale) || float.IsInfinity(profile.viewerFontScale) || profile.viewerFontScale < DebugThemePalette.MinUserUiScale || profile.viewerFontScale > DebugThemePalette.MaxUserUiScale)
                issues.Add($"{label}.viewerFontScale ({profile.viewerFontScale}) 超出合理范围 [{DebugThemePalette.MinUserUiScale:F1}, {DebugThemePalette.MaxUserUiScale:F1}]");
        }

        public LogConfig ToSafeLogConfig()
        {
            return ToSafeLogConfigForEnvironment(DetectCurrentBuildEnvironment(presetKind), out _);
        }

        public LogConfig ToSafeLogConfigForEnvironment(RuntimeBuildEnvironment env, out DebugPresetKind resolvedPreset)
        {
            resolvedPreset = ResolvePresetKindForEnvironment(env);

            bool effOpenLog;
            LogLevel effMinLevel;
            string effLogHeadFix;
            bool effOpenTime;
            bool effShowThreadId;
            bool effShowColorName;
            bool effLogSave;
            bool effShowFps;
            bool effDupSummary;
            float effDupWindowSec;
            bool effSnap;
            bool effSnapErr;
            bool effSanitizer;
            DebugPanelMode effPanel;
            bool effShake;
            bool effHideCap;
            float effFontScaleRaw;
            bool effPerfOverlay;
            bool effPerfDetail;

            if (environmentRouting == DebugEnvironmentRoutingMode.AutoByBuildEnvironment)
            {
                EnvironmentPresetProfile p = GetProfile(resolvedPreset);
                effOpenLog = p.openLog;
                effMinLevel = ClampLevel(p.minLogLevel);
                effLogHeadFix = p.logHeadFix ?? "###";
                effOpenTime = p.openTime;
                effShowThreadId = p.showThreadID;
                effShowColorName = p.showColorName;
                effLogSave = p.logSave;
                effShowFps = p.showFPS;
                effDupSummary = p.enableDuplicateErrorSummary;
                effDupWindowSec = p.duplicateSummaryWindowSeconds;
                effSnap = p.enableExceptionSnapshots;
                effSnapErr = p.snapshotIncludeError;
                effSanitizer = p.enableBuiltInSensitiveFilter;
                effPanel = p.panelMode == DebugPanelMode.Disabled ? DebugPanelMode.Disabled : DebugPanelMode.ModernViewer;
                effShake = p.enableShakeToToggle;
                effHideCap = p.hideFloatingFpsCapsule;
                effFontScaleRaw = p.viewerFontScale;
                effPerfOverlay = p.showPerformanceOverlay;
                effPerfDetail = p.performanceDetailedMode;
            }
            else
            {
                effOpenLog = openLog;
                effMinLevel = ClampLevel(minLogLevel);
                effLogHeadFix = logHeadFix ?? "###";
                effOpenTime = openTime;
                effShowThreadId = showThreadID;
                effShowColorName = showColorName;
                effLogSave = logSave;
                effShowFps = showFPS;
                effDupSummary = enableDuplicateErrorSummary;
                effDupWindowSec = duplicateSummaryWindowSeconds;
                effSnap = enableExceptionSnapshots;
                effSnapErr = snapshotIncludeError;
                effSanitizer = enableBuiltInSensitiveFilter;
                effPanel = panelMode == DebugPanelMode.Disabled ? DebugPanelMode.Disabled : DebugPanelMode.ModernViewer;
                effShake = enableShakeToToggle;
                effHideCap = hideFloatingFpsCapsule;
                effFontScaleRaw = viewerFontScale;
                effPerfOverlay = showPerformanceOverlay;
                effPerfDetail = performanceDetailedMode;
            }

            float safeFontScale = (float.IsNaN(effFontScaleRaw) || float.IsInfinity(effFontScaleRaw) || effFontScaleRaw < DebugThemePalette.MinUserUiScale)
                ? DebugThemePalette.DefaultUserUiScale
                : Mathf.Clamp(effFontScaleRaw, DebugThemePalette.MinUserUiScale, DebugThemePalette.MaxUserUiScale);

            LogConfig cfg = new LogConfig
            {
                openLog = effOpenLog,
                minLogLevel = effMinLevel,
                logHeadFix = effLogHeadFix,
                openTime = effOpenTime,
                showThreadID = effShowThreadId,
                showColorName = effShowColorName,
                logSave = effLogSave,
                showFPS = effShowFps,
                maxQueueCount = ClampInt(maxQueueCount, 64, 200000, LogConfig.DefaultMaxQueueCount),
                maxQueueBytes = ClampInt(maxQueueBytes, 64 * 1024, 256 * 1024 * 1024, LogConfig.DefaultMaxQueueBytes),
                maxSingleLogBytes = ClampInt(maxSingleLogBytes, 1024, 2 * 1024 * 1024, LogConfig.DefaultMaxSingleLogBytes),
                maxFileSizeBytes = ClampLong(maxFileSizeBytes, 64 * 1024, 512L * 1024 * 1024, LogConfig.DefaultMaxFileSizeBytes),
                maxManagedFileCount = ClampInt(maxManagedFileCount, 1, 100, LogConfig.DefaultMaxManagedFileCount),
                maxFileRetentionDays = ClampInt(maxFileRetentionDays, 1, 365, LogConfig.DefaultMaxFileRetentionDays),
                shutdownFlushTimeoutMs = ClampInt(shutdownFlushTimeoutMs, 50, 10000, LogConfig.DefaultShutdownFlushTimeoutMs),
                enableDuplicateErrorSummary = effDupSummary,
                duplicateSummaryWindowSeconds = (!float.IsNaN(effDupWindowSec) && !float.IsInfinity(effDupWindowSec) && effDupWindowSec > 0f)
                    ? effDupWindowSec
                    : 5f,
                enableExceptionSnapshots = effSnap,
                snapshotIncludeError = effSnapErr,
                panelMode = effPanel,
                enableShakeToToggle = effShake,
                hideFloatingFpsCapsule = effHideCap,
                viewerFontScale = safeFontScale,
                viewerFont = viewerFont,
                showPerformanceOverlay = effPerfOverlay,
                performanceDetailedMode = effPerfDetail,
                dingTalkWebhookUrl = resolvedPreset == DebugPresetKind.Release || string.IsNullOrWhiteSpace(dingTalkWebhookUrl)
                    ? string.Empty
                    : dingTalkWebhookUrl.Trim(),
                dingTalkSecret = resolvedPreset == DebugPresetKind.Release || string.IsNullOrWhiteSpace(dingTalkSecret)
                    ? string.Empty
                    : dingTalkSecret.Trim()
            };

            if (effSanitizer)
            {
                cfg.logFileFilter = SanitizeSensitiveContent;
                cfg.snapshotAndExportFilter = SanitizeSensitiveContent;
            }

            return cfg;
        }

        public string FormatProfileSummary(DebugPresetKind kind)
        {
            EnvironmentPresetProfile p = environmentRouting == DebugEnvironmentRoutingMode.AutoByBuildEnvironment
                ? GetProfile(kind)
                : new EnvironmentPresetProfile
                {
                    openLog = openLog,
                    minLogLevel = ClampLevel(minLogLevel),
                    logSave = logSave,
                    showFPS = showFPS,
                    enableDuplicateErrorSummary = enableDuplicateErrorSummary,
                    enableExceptionSnapshots = enableExceptionSnapshots,
                    snapshotIncludeError = snapshotIncludeError,
                    enableBuiltInSensitiveFilter = enableBuiltInSensitiveFilter,
                    panelMode = panelMode,
                    hideFloatingFpsCapsule = hideFloatingFpsCapsule,
                    showPerformanceOverlay = showPerformanceOverlay,
                    performanceDetailedMode = performanceDetailedMode
                };

            if (!p.openLog && p.panelMode == DebugPanelMode.Disabled)
            {
                return "关闭日志 · 关闭面板 · 正式安全";
            }

            string panel = p.panelMode == DebugPanelMode.Disabled
                ? "无面板"
                : (p.hideFloatingFpsCapsule ? "磨砂面板(纯净隐藏胶囊)" : "磨砂面板");
            string snap = p.enableExceptionSnapshots ? (p.snapshotIncludeError ? "快照(含Error)" : "快照开") : "快照关";
            string save = p.logSave ? "落盘开" : "仅内存";
            string filter = p.enableBuiltInSensitiveFilter ? "脱敏开" : "脱敏关";
            return $"{p.minLogLevel} · {panel} · {save} · {snap} · {filter}";
        }

        internal void ApplyModuleSettingsToRegistry()
        {
            if (modules == null)
            {
                return;
            }

            for (int i = 0; i < modules.Count; i++)
            {
                ModuleConfigEntry entry = modules[i];
                if (entry == null || string.IsNullOrWhiteSpace(entry.moduleName))
                {
                    continue;
                }

                LogFilterRegistry.SetModuleEnabled(entry.moduleName, entry.enabled);
                LogFilterRegistry.SetModuleMinLevel(
                    entry.moduleName,
                    entry.overrideMinLevel ? ClampLevel(entry.minLevel) : (LogLevel?)null);
            }
        }

        internal bool HasReleaseBlockingDebugFlags(out List<string> reasons)
        {
            reasons = new List<string>();
            if (environmentRouting == DebugEnvironmentRoutingMode.AutoByBuildEnvironment)
            {
                // 按环境自动匹配模式下，正式发布实际命中的是 Release 档案；仅检查 Release 档案是否误开调试开关
                EnvironmentPresetProfile rel = GetProfile(DebugPresetKind.Release);
                if (rel.openLog) reasons.Add("Release.openLog=true");
                if (rel.enableExceptionSnapshots) reasons.Add("Release.enableExceptionSnapshots=true");
                if (rel.panelMode != DebugPanelMode.Disabled) reasons.Add($"Release.panelMode={rel.panelMode}");
                if (rel.showPerformanceOverlay) reasons.Add("Release.showPerformanceOverlay=true");
            }
            else
            {
                if (openLog) reasons.Add("openLog=true");
                if (enableExceptionSnapshots) reasons.Add("enableExceptionSnapshots=true");
                if (panelMode != DebugPanelMode.Disabled) reasons.Add($"panelMode={panelMode}");
                if (showPerformanceOverlay) reasons.Add("showPerformanceOverlay=true");
            }

            // Resources 资产会以明文打入 resources.assets，正式发布严禁固化钉钉 Webhook 或签名密钥
            if (!string.IsNullOrWhiteSpace(dingTalkWebhookUrl))
            {
                reasons.Add("dingTalkWebhookUrl(非空，正式包禁止固化Webhook)");
            }
            if (!string.IsNullOrWhiteSpace(dingTalkSecret))
            {
                reasons.Add("dingTalkSecret(非空，正式包禁止固化签名密钥)");
            }

            return reasons.Count > 0;
        }

        internal static ZMDebugKitRuntimeSettings TryLoadFromResources()
        {
#if OPEN_LOG
            try
            {
                ZMDebugKitRuntimeSettings loaded = Resources.Load<ZMDebugKitRuntimeSettings>(ResourcesLoadName);
                if (loaded == null || loaded.schemaVersion <= 0)
                {
                    return null;
                }
                return loaded;
            }
            catch
            {
                return null;
            }
#else
            return null;
#endif
        }

        private static LogLevel ClampLevel(LogLevel level)
        {
            if (level < LogLevel.Trace) return LogLevel.Trace;
            if (level > LogLevel.Off) return LogLevel.Off;
            return level;
        }

        private static int ClampInt(int value, int min, int max, int fallback)
        {
            return value < min || value > max ? fallback : value;
        }

        private static long ClampLong(long value, long min, long max, long fallback)
        {
            return value < min || value > max ? fallback : value;
        }
    }
}
