/*------------------------------------------------------------------
*
* Title: 毕业级日志系统
*
* Description: 支持本地文件写入、自定义颜色日志、FPS实时显示、手机日志运行时查看、日志代码编译剔除、ProtoBuff转Json、日志重定向
*
* Author: https://www.yxtown.com/user/38633b977fadc0db8e56483c8ee365a2cafbe96b 铸梦
*
* Date: 2023.8.13
*
* Modify:
-------------------------------------------------------------------*/
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using ZM.DebugerKit;

public partial class Debuger
{
    public static LogConfig cfg = new LogConfig();
    private static UnityLogHelper sLogHelper;
    private static FrameRateDisplay _sFrameRateDisplay;
    private static LogConfigSource sActiveConfigSource = LogConfigSource.BuiltInDefault;
    private static DebugPresetKind sActivePresetKind = DebugPresetKind.Development;
    private static bool sInitializedInCurrentSession;
    private static bool sAppliedExplicitFontScale;

    internal static UnityLogHelper CurrentLogHelper => sLogHelper;
    internal static FrameRateDisplay CurrentFrameRateDisplay => _sFrameRateDisplay;
    public static LogConfigSource ActiveConfigSource => sActiveConfigSource;
    public static DebugPresetKind ActivePresetKind => sActivePresetKind;
    public static bool IsInitialized => sInitializedInCurrentSession;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void OnSubsystemRegistration()
    {
        ResetSessionState();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void TryAutoInitializeFromRuntimeSettings()
    {
#if OPEN_LOG
        if (sInitializedInCurrentSession)
        {
            return;
        }

        ZMDebugKitRuntimeSettings asset = ZMDebugKitRuntimeSettings.TryLoadFromResources();
        if (asset != null && asset.autoInitializeOnStartup)
        {
            InitLog();
        }
#endif
    }

    internal static void MarkSessionConfigOverridden()
    {
        sActiveConfigSource = LogConfigSource.SessionOverride;
    }

    internal static void ResetSessionState()
    {
        // 会话结束前先输出残留的重复错误汇总
        List<string> pendingSummaries = LogRateLimiter.FlushPendingDuplicateSummaries(onlyExpired: false);
        EmitInternalDiagnosticSummaries(pendingSummaries);

        ExceptionSnapshotManager.Shared.ShutdownAndReset();
        ZMDebugViewer.ResetSession();
        PerformanceOverlay.ResetSession();
        PerformanceMonitorService.ResetSession();
        DebugExtensionManager.Shared.ResetSession();

        if (sLogHelper != null)
        {
            sLogHelper.Shutdown();
            sLogHelper = null;
        }

        _sFrameRateDisplay = null;
        cfg = new LogConfig();
        sActiveConfigSource = LogConfigSource.BuiltInDefault;
        sActivePresetKind = DebugPresetKind.Development;
        sInitializedInCurrentSession = false;
        sAppliedExplicitFontScale = false;
        DeveloperLogRegistry.ClearDeveloper();
        LogFilterRegistry.ResetSession();
        LogRateLimiter.ResetSession();
        CodeTimingTracker.ResetSession();
        LogEventHub.ResetSession();
        DebugVectorIconLibrary.DisposeCache();
        RuntimeHudUIKit.DisposeResources();
        DebugThemePalette.DisposeCachedTextures();
        DebugThemePalette.ResetUserUiScaleSession();
    }

    [Conditional("OPEN_LOG")]
    public static void InitLog(LogConfig _cfg = null)
    {
        sInitializedInCurrentSession = true;
        if (_cfg != null)
        {
            // 显式传入的 LogConfig 作为完整基础配置，不猜测字段来源
            cfg = _cfg;
            sActiveConfigSource = LogConfigSource.ExplicitCodeConfig;
        }
        else
        {
            ZMDebugKitRuntimeSettings asset = ZMDebugKitRuntimeSettings.TryLoadFromResources();
            if (asset != null)
            {
                cfg = asset.ToSafeLogConfigForEnvironment(ZMDebugKitRuntimeSettings.DetectCurrentBuildEnvironment(asset.presetKind), out sActivePresetKind);
                asset.ApplyModuleSettingsToRegistry();
                sActiveConfigSource = LogConfigSource.ProjectRuntimeAsset;
            }
            else
            {
                cfg = new LogConfig();
                sActivePresetKind = DebugPresetKind.Development;
                sActiveConfigSource = LogConfigSource.BuiltInDefault;
            }
        }

        LogFilterRegistry.ApplyFromConfig(cfg);
        bool nonDefaultScale = Mathf.Abs(cfg.viewerFontScale - DebugThemePalette.DefaultUserUiScale) > 0.001f;
        if (nonDefaultScale || sAppliedExplicitFontScale)
        {
            DebugThemePalette.SetUserUiScale(cfg.viewerFontScale, persist: false);
            sAppliedExplicitFontScale = nonDefaultScale;
        }
        LogEventHub.EnsureSubscribed();
        ZMDebugViewer.BindExtensionDataSource(DebugExtensionManager.Shared);
        ExceptionSnapshotManager.Shared.ConfigureFromConfig(cfg);

        bool wantFileSave = cfg.openLog && cfg.logSave && RuntimeHudUIKit.SupportsBackgroundFileThreads;
        if (wantFileSave)
        {
            // 若旧实例已异步初始化失败，按统一的归属规则回收旧实例再重试；旧实例延迟结束不会清掉新实例
            if (sLogHelper != null && !sLogHelper.IsHealthy)
            {
                UnityLogHelper failedHelper = sLogHelper;
                sLogHelper = null;
                failedHelper.CleanupAndDestroyHostIfOwned();
            }

            if (sLogHelper == null)
            {
                GameObject logObj = new GameObject("LogHelper");
                if (Application.isPlaying)
                {
                    Object.DontDestroyOnLoad(logObj);
                }

                UnityLogHelper helper = logObj.AddComponent<UnityLogHelper>();
                helper.MarkAsFrameworkOwnedHost();

                sLogHelper = helper;
                if (!helper.TryInitLogFileModule(cfg.logFileSavePath, cfg.logFileName, cfg))
                {
                    if (ReferenceEquals(sLogHelper, helper))
                    {
                        sLogHelper = null;
                    }
                    helper.CleanupAndDestroyHostIfOwned();
                }
            }
        }
        else if (sLogHelper != null)
        {
            UnityLogHelper prevHelper = sLogHelper;
            sLogHelper = null;
            prevHelper.CleanupAndDestroyHostIfOwned();
        }

        bool wantFps = cfg.openLog && cfg.showFPS;
        if (wantFps)
        {
            if (_sFrameRateDisplay == null)
            {
                GameObject fpsObj = new GameObject("FrameRateDisplay");
                if (Application.isPlaying)
                {
                    Object.DontDestroyOnLoad(fpsObj);
                }

                _sFrameRateDisplay = fpsObj.AddComponent<FrameRateDisplay>();
            }
        }

        bool wantPerfOverlay = cfg.openLog && cfg.showPerformanceOverlay;
        if (wantPerfOverlay)
        {
            PerformanceOverlay.Show(cfg.performanceDetailedMode);
        }
        else
        {
            PerformanceOverlay.Hide();
            if (cfg.openLog && (cfg.enableExceptionSnapshots || cfg.panelMode == DebugPanelMode.ModernViewer))
            {
                PerformanceMonitorService.EnsureInitializedOnMainThread();
            }
        }

        bool wantModernViewer = cfg.openLog && cfg.panelMode == DebugPanelMode.ModernViewer;
        if (wantModernViewer)
        {
            ZMDebugViewer viewer = ZMDebugViewer.EnsureActiveInstance();
            viewer?.OnConfigReloaded();
            // 现代磨砂面板已接管 FPS 显示，自动休眠旧版 FrameRateDisplay 避免每帧空跑 Update 与 OnGUI
            if (_sFrameRateDisplay != null)
            {
                _sFrameRateDisplay.enabled = false;
            }
        }
        else
        {
            ZMDebugViewer.ResetSession();
            if (_sFrameRateDisplay != null)
            {
                _sFrameRateDisplay.enabled = wantFps;
            }
        }
    }

    internal static void NotifyLogHelperDestroyed(UnityLogHelper helper)
    {
        if (ReferenceEquals(sLogHelper, helper))
        {
            sLogHelper = null;
        }
    }
}
