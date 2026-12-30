When writing, refactoring, or diagnosing Unity C# code in this project (which integrates **ZMDebugKit** `com.zm.debugkit`), follow these non-negotiable rules:

### 1. Logging API & Semantic Rules

- **Never emit bare `UnityEngine.Debug.Log*`** in business code; use `Debuger.*` (global namespace) or `ModuleLogger` (`using ZM.DebugerKit;`).
- **Prefer module loggers**: Declare `private static readonly ModuleLogger Log = Debuger.GetLogger("ModuleName");` using stable PascalCase module names (`Network`, `Battle`, `UI`, `Asset`, etc.). Never concatenate dynamic IDs into module names or `Debuger.Measure` names.
- **No `string.Format` placeholders in `params object[]` overloads**: `Debuger.Log(string, params object[])` and `ModuleLogger.Info(string, params object[])` perform **sequential concatenation**, NOT `string.Format`. Write `Log.Info("uid=", uid)` or `Log.Info($"uid={uid}")`, NEVER `Log.Info("uid={0}", uid)`.
- **No raw logging in hot loops**: Never put bare `Debuger.Log` inside `Update`, `FixedUpdate`, `LateUpdate`, `OnGUI`, or large loops. Use `Debuger.LogOnce`, `Debuger.LogInterval`, `Debuger.LogLimited`, or `Debuger.Watch<T>`.
- **Conditional stripping awareness**:
  - `Debuger.InitLog`, `Debuger.Log*`, `Debuger.LogModule*`, `Debuger.LogOnce/Interval/Limited*`, `ModuleLogger.*`, `Debuger.ShowPerformance`, and `Debuger.ShowViewer` carry `[Conditional("OPEN_LOG")]` and strip calls + arguments completely when `OPEN_LOG` is undefined.
  - Non-`void` / delegate-compatible APIs (`Debuger.Measure`, `Debuger.Watch`, `Debuger.RegisterModule`, `Debuger.GetLogger`, `Debuger.RegisterDeveloper`, `ProtoBuffConvert.ToJson`) are safe no-ops when `OPEN_LOG` is off, but callers still evaluate argument expressions. Wrap expensive dynamic arguments or hot-path closures in `#if OPEN_LOG ... #endif`.
- **Lifecycle safety**: Always pass `owner: this` to `Debuger.Watch(...)` and `Debuger.RegisterModule(...)`, and dispose returned `IDisposable` handles in `OnDisable()` / `OnDestroy()`.

### 2. Privacy, Desensitization, Cross-Platform & Release Safety

- **Never log plaintext secrets**: Do not print passwords, tokens, session keys, payment credentials, phone numbers, ID numbers, or DingTalk `SEC` secrets.
- **`logFileFilter` threading rule**: `LogConfig.logFileFilter` executes on the **background writer thread** — NEVER call Unity main-thread APIs inside it. Use pure C# string/regex transforms only, and never catch exceptions to return raw text (let failures substitute `[CONTENT FILTER FAILED]`).
- **Single Source of Truth & Jenkins/CI dynamic control**: Keep project-wide runtime presets in `ZM/DebugKit/调试工具中心` (`Resources/ZMDebugKitRuntimeSettings.asset`, supporting `AutoByBuildEnvironment` and `autoInitializeOnStartup`) paired with parameterless `Debuger.InitLog()` or `LogSystem` (`FollowControlCenter`) — do not duplicate config flags on custom bootstrap scripts. In Jenkins/CI pipelines, dynamically switch presets or `OPEN_LOG` via `ZMDebugKitBuildController` (`SwitchToDevelopment/Testing/Release`, `SetOpenLogEnabled`, `ConfigureForJenkinsBuild`, or CLI `-executeMethod ZM.DebugerKit.ZMDebugKitBuildController.CliApplyPreset`) and inject DingTalk secrets only via CI env vars.
- **Release guardrails**: Never weaken `LogBuildValidator` release checks (`ZM_DEBUGKIT_RELEASE_BUILD=1` / `ZM_RELEASE_BUILD`).

### 3. ZMDebugKit AI Skills Reference

- For SDK integration, refactoring, platform setup (Android/iOS/WebGL/WeChat Mini Game), and CI verification: load the **`zmdebugkit`** skill (`.agents/skills/zmdebugkit/SKILL.md`, with usage guide & prompt templates in `.agents/skills/zmdebugkit/AI_USAGE_GUIDE.md`).
- For analyzing exported `.log` files, F06 exception snapshot `.json`, or F05 headless benchmark reports: load the **`zmdebugkit-log-diagnose`** skill (`.agents/skills/zmdebugkit-log-diagnose/SKILL.md`).
