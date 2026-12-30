/*------------------------------------------------------------------
*
* Title: 毕业级日志系统
*
* Description: 支持本地文件写入、自定义颜色日志、FPS实时显示、手机日志运行时查看、日志代码编译剔除、ProtoBuff转Json、日志重定向
*
* Author: https://github.com/ZMteacher/ZMDebugKit-Unity 铸梦
*
* Date: 2023.8.13
*
* Modify: 瘦身为「调试工具中心」单一配置源的零代码启动引导器（默认按当前构建环境自动匹配预设，不再与调试中心重叠配置）
-------------------------------------------------------------------*/

using UnityEngine;

namespace ZM.DebugerKit
{
    /// <summary>
    /// <see cref="LogSystem"/> 启动引导模式。
    /// 默认 <see cref="FollowControlCenter"/> 直接读取「ZM/DebugKit/调试工具中心」保存的项目配置资产并按构建环境自动命中预设。
    /// </summary>
    public enum LogSystemLaunchMode
    {
        /// <summary>
        /// 推荐默认：完全跟随「ZM/DebugKit/调试工具中心」配置资产，并按当前运行环境自动选择对应预设
        /// （Editor -> 开发预设，Development Build -> 测试预设，Release -> 正式预设；未生成资产时使用安全内置默认值）。
        /// </summary>
        FollowControlCenter = 0,

        /// <summary>
        /// 仅限临时单场景调试：强制使用开发预设（不修改调试工具中心全局资产）。
        /// </summary>
        ForceDevelopment = 1,

        /// <summary>
        /// 仅限临时单场景调试：强制使用测试预设（Debug + 异常快照 + 内置脱敏）。
        /// </summary>
        ForceTesting = 2,

        /// <summary>
        /// 仅限临时单场景调试：纯净隐藏模式（隐藏右上角悬浮球，摇一摇 / 三指长按 / F12 唤出）。
        /// </summary>
        ForcePureStealth = 3
    }

    /// <summary>
    /// ZMDebugKit 零代码启动引导组件（Bootstrapper）。
    /// 所有日志等级、落盘限额、异常快照、磨砂面板、手势、字体、脱敏与钉钉推送均在「ZM/DebugKit/调试工具中心」统一维护；
    /// 将本组件挂载到首场景任意物体上即可零代码按环境自动初始化（也可在调试工具中心勾选「免挂组件自动初始化」）。
    /// </summary>
    [AddComponentMenu("ZMDebugKit/LogSystem (零代码启动引导器)")]
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-5000)]
    public class LogSystem : MonoBehaviour
    {
        private static LogSystem sActiveInstance;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void OnSubsystemRegistration()
        {
            sActiveInstance = null;
        }

        [Header("启动引导（所有参数请在「ZM/DebugKit/调试工具中心」统一配置）")]
        [Tooltip("默认 FollowControlCenter：启动时调用 Debuger.InitLog()，自动读取调试工具中心资产并按当前构建环境命中预设")]
        public LogSystemLaunchMode launchMode = LogSystemLaunchMode.FollowControlCenter;

        [Tooltip("跨场景常驻（建议开启）")]
        public bool dontDestroyOnLoad = true;

        [Tooltip("防止切回启动场景时重复初始化")]
        public bool preventDuplicateInstance = true;

        [Tooltip("初始化完成后打印 1 条简短启动确认日志（默认关闭，避免污染业务日志）")]
        public bool emitStartupLog = false;

        private void Awake()
        {
            if (preventDuplicateInstance)
            {
                if (sActiveInstance != null && !ReferenceEquals(sActiveInstance, this))
                {
                    if (CanSafelyDestroyDuplicateHost())
                    {
                        Destroy(gameObject);
                    }
                    else
                    {
                        Destroy(this);
                    }
                    return;
                }
                sActiveInstance = this;
            }

            if (dontDestroyOnLoad && Application.isPlaying)
            {
                DontDestroyOnLoad(gameObject);
            }

            InitializeFromSettings();
        }

        private void OnDestroy()
        {
            if (ReferenceEquals(sActiveInstance, this))
            {
                sActiveInstance = null;
            }
        }

        private bool CanSafelyDestroyDuplicateHost()
        {
            if (gameObject == null || transform.childCount > 0)
            {
                return false;
            }

            Component[] components = gameObject.GetComponents<Component>();
            for (int i = 0; i < components.Length; i++)
            {
                Component c = components[i];
                if (c == null || (!(c is Transform) && !(c is LogSystem)))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// 按调试工具中心配置（或显式场景覆写）初始化 ZMDebugKit。关闭 OPEN_LOG 宏时零输出、零运行开销。
        /// </summary>
        public void InitializeFromSettings()
        {
#if OPEN_LOG
            if (launchMode == LogSystemLaunchMode.FollowControlCenter)
            {
                // 若 BeforeSceneLoad 自动初始化已按项目配置资产完成初始化，则直接复用避免重复初始化
                if (!(Debuger.IsInitialized && Debuger.ActiveConfigSource == LogConfigSource.ProjectRuntimeAsset))
                {
                    Debuger.InitLog();
                }
            }
            else
            {
                Debuger.InitLog(BuildOverrideLogConfig());
            }

            if (emitStartupLog && Debuger.cfg != null)
            {
                Debuger.LogGreen($"【ZMDebugKit】 initialized Success!, source={Debuger.ActiveConfigSource}, preset={Debuger.ActivePresetKind}, panel={Debuger.cfg.panelMode}");
            }
#else
#if UNITY_EDITOR
            if (emitStartupLog)
            {
                Debug.Log("[ZMDebugKit] OPEN_LOG 宏当前未开启；如需在开发期启用日志，请点击菜单 ZM/DebugKit/打开日志系统。");
            }
#endif
#endif
        }

        /// <summary>
        /// 当 <see cref="launchMode"/> 选择场景级临时覆写时构建对应 <see cref="LogConfig"/>；
        /// 若为默认 <see cref="LogSystemLaunchMode.FollowControlCenter"/> 则返回 null 表示直接交由 <see cref="Debuger.InitLog()"/> 读取调试工具中心资产。
        /// </summary>
        public LogConfig BuildOverrideLogConfig()
        {
            if (launchMode == LogSystemLaunchMode.FollowControlCenter)
            {
                return null;
            }

            DebugPresetKind kind = launchMode == LogSystemLaunchMode.ForceTesting
                ? DebugPresetKind.Testing
                : DebugPresetKind.Development;

            EnvironmentPresetProfile profile = EnvironmentPresetProfile.CreateDefault(kind);
            if (launchMode == LogSystemLaunchMode.ForcePureStealth)
            {
                profile.minLogLevel = LogLevel.Debug;
                profile.hideFloatingFpsCapsule = true;
            }

            LogConfig cfg = new LogConfig
            {
                openLog = profile.openLog,
                minLogLevel = profile.minLogLevel,
                logHeadFix = profile.logHeadFix ?? "###",
                openTime = profile.openTime,
                showThreadID = profile.showThreadID,
                showColorName = profile.showColorName,
                logSave = profile.logSave,
                showFPS = profile.showFPS,
                enableDuplicateErrorSummary = profile.enableDuplicateErrorSummary,
                duplicateSummaryWindowSeconds = profile.duplicateSummaryWindowSeconds > 0f ? profile.duplicateSummaryWindowSeconds : 5f,
                enableExceptionSnapshots = profile.enableExceptionSnapshots,
                snapshotIncludeError = profile.snapshotIncludeError,
                panelMode = profile.panelMode,
                enableShakeToToggle = true,
                hideFloatingFpsCapsule = profile.hideFloatingFpsCapsule,
                showPerformanceOverlay = profile.showPerformanceOverlay,
                performanceDetailedMode = profile.performanceDetailedMode,
                viewerFontScale = DebugThemePalette.DefaultUserUiScale
            };

            if (profile.enableBuiltInSensitiveFilter)
            {
                cfg.logFileFilter = ZMDebugKitRuntimeSettings.SanitizeSensitiveContent;
                cfg.snapshotAndExportFilter = ZMDebugKitRuntimeSettings.SanitizeSensitiveContent;
            }

            return cfg;
        }

        /// <summary>
        /// 兼容入口：转发至 <see cref="ZMDebugKitRuntimeSettings.SanitizeSensitiveContent"/>。
        /// </summary>
        public static string SanitizeSensitiveContent(string input)
        {
            return ZMDebugKitRuntimeSettings.SanitizeSensitiveContent(input);
        }
    }
}
