# ZMDebugKit Quick Implementation Patterns

Canonical copy-pasteable C# patterns verified against the current ZMDebugKit API.

## 1. Recommended Startup Initialization (Multi-Platform + Sanitization)

```csharp
using System.Text.RegularExpressions;
using UnityEngine;
using ZM.DebugerKit;

public sealed class GameBootstrap : MonoBehaviour
{
    [SerializeField] private Font mDebugChineseFont; // Optional: required only if Chinese UI is wanted on WebGL / WeChat Mini Game

    private static readonly Regex SecretPattern = new Regex(
        @"(token|password|passwd|secret|authorization)\s*[:=]\s*[^\s,&""']+",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private void Awake()
    {
        Debuger.InitLog(new LogConfig
        {
            openLog = true,
            minLogLevel = LogLevel.Debug,
            logSave = true,                        // Automatically falls back to memory mode on WebGL / WeChat Mini Game
            showFPS = true,
            enableDuplicateErrorSummary = true,
            enableExceptionSnapshots = true,
            panelMode = DebugPanelMode.ModernViewer,
            viewerFont = mDebugChineseFont,
            enableShakeToToggle = true,
            hideFloatingFpsCapsule = false,
            logFileFilter = SanitizeText,          // Pure C# only! Runs on background thread
            snapshotAndExportFilter = SanitizeText
        });
    }

    // Pure C# only — NEVER touch UnityEngine APIs here, and never return raw input on failure.
    private static string SanitizeText(string input)
    {
        if (string.IsNullOrEmpty(input)) return string.Empty;
        return SecretPattern.Replace(input, "$1=***");
    }
}
```

## 2. Module Logger + Rate Limiting + Scope Timing

```csharp
using ZM.DebugerKit;

public sealed class BattleController
{
    private static readonly ModuleLogger Log = Debuger.GetLogger("Battle");

    public void OnFrameTick(int entityCount, int rttMs)
    {
        // Periodic log inside Update (auto-reports suppressed count)
        Debuger.LogInterval(2f, $"Tick entities={entityCount}, rtt={rttMs}ms", LogLevel.Debug, "Battle");

        // Zero-alloc scope timing; warns only when >= 8ms, always tracked in P95 slow-call ranking
        using (Debuger.Measure("Battle.SyncEntities", thresholdMs: 8f))
        {
            SyncEntities();
        }
    }

    public void OnMissingConfig(int skillId)
    {
        // Emit once per unique skillId across the session
        Debuger.LogOnceByKey($"missing_skill_{skillId}", $"Missing skill config, id={skillId}", LogLevel.Warning, "Battle");
    }

    private void SyncEntities() { }
}
```

## 3. Live Watch + Custom Read-Only `IDebugModule`

```csharp
using System;
using UnityEngine;
using ZM.DebugerKit;

public sealed class NetworkDebugModule : IDebugModule
{
    public string Id => "game.network";
    public string Title => "Network";

    public bool Connected { get; set; }
    public int RttMs { get; set; }
    public int PendingPackets { get; set; }

    public void CollectViewData(DebugModuleViewBuilder builder)
    {
        builder.Summary(Connected ? $"Connected ({RttMs} ms)" : "Disconnected")
            .Section("Session")
            .Row("State", Connected ? "Online" : "Offline", Connected ? DebugValueTone.Success : DebugValueTone.Error)
            .Row("RTT", $"{RttMs} ms", RttMs > 120 ? DebugValueTone.Warning : DebugValueTone.Normal)
            .Row("Pending Queue", PendingPackets, PendingPackets > 32 ? DebugValueTone.Warning : DebugValueTone.Muted);
    }
}

public sealed class NetworkHudBinder : MonoBehaviour
{
    private readonly NetworkDebugModule mModule = new NetworkDebugModule();
    private IDisposable mRttWatch;
    private IDisposable mModuleHandle;

    private void OnEnable()
    {
        mRttWatch = Debuger.Watch("Network RTT", () => $"{mModule.RttMs} ms", owner: this, group: "Network");
        mModuleHandle = Debuger.RegisterModule(mModule, owner: this);
    }

    private void OnDisable()
    {
        mRttWatch?.Dispose();
        mModuleHandle?.Dispose();
    }
}
```

## 4. Headless Benchmark + DingTalk Webhook (Injected from Non-Committed Config)

```csharp
using ZM.DebugerKit;

public static class QaDebugHelper
{
    public static void ConfigureQaDingTalk(string webhookUrl, string secret)
    {
        if (Debuger.cfg == null) return;
        Debuger.cfg.dingTalkWebhookUrl = webhookUrl; // Inject from CI / local config; never commit real secrets
        Debuger.cfg.dingTalkSecret = secret;
    }

    public static void RunStressCapture(string sceneLabel, float durationSeconds = 30f)
    {
        // Hides all debug HUDs during capture (0 debug DrawCalls)
        Debuger.StartHeadlessBenchmark(durationSeconds, sceneLabel);
    }
}
```

## 5. Jenkins / CI Dynamic Preset Switching & Release Gate (`#if UNITY_EDITOR`)

```csharp
#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEditor.Build.Reporting;
using ZM.DebugerKit;

public static class CiBuildPipeline
{
    public static BuildReport BuildQa(BuildPlayerOptions options)
    {
        // Configure Testing preset + ensure OPEN_LOG ON; inject DingTalk creds from Jenkins env vars
        ZMDebugKitBuildController.ConfigureForJenkinsBuild(
            preset: DebugPresetKind.Testing,
            target: options.target,
            autoRouteByEnvironment: true,
            autoInitializeOnStartup: false,
            openLogOverride: true,
            dingTalkWebhookUrl: Environment.GetEnvironmentVariable("DINGTALK_URL"),
            dingTalkSecret: Environment.GetEnvironmentVariable("DINGTALK_SEC"));

        return BuildPipeline.BuildPlayer(options);
    }

    public static BuildReport BuildRelease(BuildPlayerOptions options)
    {
        // Switch runtime settings to Release + idempotently remove OPEN_LOG macro for target platform
        BuildTargetGroup group = BuildPipeline.GetBuildTargetGroup(options.target);
        ZMDebugKitBuildController.SwitchToRelease(group, saveRuntimeAsset: true);

        // Validates active scenes + extraScriptingDefines; throws BuildFailedException on any OPEN_LOG / debug panel / build_info leak
        BuildReport report = LogBuildValidator.BuildPlayerWithValidation(options, explicitReleaseOverride: true);
        LogBuildValidator.ThrowIfBuildNotSucceeded(report);
        return report;
    }
}
#endif
```

CLI direct invocation (no wrapper C# required):
```bash
Unity.exe -batchmode -quit -projectPath <ProjectPath> \
  -executeMethod ZM.DebugerKit.ZMDebugKitBuildController.CliApplyPreset \
  -zmDebugPreset=Release -zmDebugTarget=Android
# Shortcuts: CliSwitchToDevelopment / CliSwitchToTesting / CliSwitchToRelease / CliEnableOpenLog / CliDisableOpenLog
# Env vars:  ZM_DEBUGKIT_PRESET, ZM_DEBUGKIT_OPEN_LOG, ZM_DEBUGKIT_TARGET, ZM_DEBUGKIT_ROUTING, ZM_DEBUGKIT_AUTO_INIT
```
