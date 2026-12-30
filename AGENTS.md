---
description: ZMDebugKit Unity logging & runtime diagnostics rules for AI coding agents
---

# ZMDebugKit Workspace Rules (`AGENTS.md`)

This repository contains **ZMDebugKit**, a zero-external-dependency Unity logging and runtime diagnostics SDK (`ZMDebugKit/Packages/com.zm.debugkit`, published to the pure `upm` branch as `com.zm.debugkit`), plus documentation and sample scenes.

When writing, refactoring, or diagnosing code in this repository (or any host Unity project using ZMDebugKit), follow these non-negotiable rules:

## 1. Logging API & Semantic Rules (Business & Sample Code)

- **Never emit bare `UnityEngine.Debug.Log*`** in business/sample code; use `Debuger.*` (global namespace) or `ModuleLogger` (`using ZM.DebugerKit;`).
- **Prefer module loggers**: Declare `private static readonly ModuleLogger Log = Debuger.GetLogger("ModuleName");` using stable PascalCase module names (`Network`, `Battle`, `UI`, `Asset`, etc.). Never concatenate dynamic IDs into module names or `Debuger.Measure` names.
- **No `string.Format` placeholders in `params object[]` overloads**: `Debuger.Log(string, params object[])` and `ModuleLogger.Info(string, params object[])` perform **sequential concatenation**, NOT `string.Format`. Write `Log.Info("uid=", uid)` or `Log.Info($"uid={uid}")`, NEVER `Log.Info("uid={0}", uid)`.
- **No raw logging in hot loops**: Never put bare `Debuger.Log` inside `Update`, `FixedUpdate`, `LateUpdate`, `OnGUI`, or large loops. Use `Debuger.LogOnce`, `Debuger.LogInterval`, `Debuger.LogLimited`, or `Debuger.Watch`.
- **Conditional stripping awareness**:
  - `Debuger.InitLog`, `Debuger.Log*`, `Debuger.LogModule*`, `Debuger.LogOnce/Interval/Limited*`, `ModuleLogger.*`, `Debuger.ShowPerformance`, and `Debuger.ShowViewer` carry `[Conditional("OPEN_LOG")]` and strip calls + arguments completely when `OPEN_LOG` is undefined.
  - Non-`void` / delegate-compatible APIs (`Debuger.Measure`, `Debuger.Watch`, `Debuger.RegisterModule`, `Debuger.GetLogger`, `Debuger.RegisterDeveloper`, `ProtoBuffConvert.ToJson`) are safe no-ops when `OPEN_LOG` is off, but callers still evaluate argument expressions. Wrap expensive dynamic arguments or hot-path closures in `#if OPEN_LOG ... #endif`.
- **Lifecycle safety**: Always pass `owner: this` to `Debuger.Watch(...)` and `Debuger.RegisterModule(...)`, and dispose returned `IDisposable` handles in `OnDisable()` / `OnDestroy()`.

## 2. Privacy, Desensitization & Release Safety

- **Never log plaintext secrets**: Do not print passwords, tokens, session keys, payment credentials, phone numbers, ID numbers, or DingTalk `SEC` secrets.
- **`logFileFilter` threading rule**: `LogConfig.logFileFilter` executes on the **background writer thread** — NEVER call Unity main-thread APIs inside it. Use pure C# string/regex transforms only.
- **Fail-closed sanitization**: Never catch exceptions in `logFileFilter` / `snapshotAndExportFilter` and return raw text; let failures substitute `[CONTENT FILTER FAILED]`.
- **Single Source of Truth & Jenkins/CI dynamic control**: Keep project-wide runtime presets in `ZM/DebugKit/调试工具中心` (`Resources/ZMDebugKitRuntimeSettings.asset`, supporting `AutoByBuildEnvironment` and `autoInitializeOnStartup`) paired with parameterless `Debuger.InitLog()` or slim `LogSystem` (`FollowControlCenter`) — do not duplicate config flags on custom bootstrap scripts. In Jenkins/CI pipelines, dynamically switch presets or `OPEN_LOG` via `ZMDebugKitBuildController` (`SwitchToDevelopment/Testing/Release`, `SetOpenLogEnabled`, `ConfigureForJenkinsBuild`, or CLI `-executeMethod ZM.DebugerKit.ZMDebugKitBuildController.CliApplyPreset`) and inject DingTalk secrets only via CI env vars.
- **Release guardrails**: Never weaken `LogBuildValidator` release checks (`ZM_DEBUGKIT_RELEASE_BUILD=1` / `ZM_RELEASE_BUILD`).

## 3. Cross-Platform & SDK Architecture Invariants (When Editing `Packages/com.zm.debugkit/`)

- **Zero external runtime dependencies**: Keep `ZM.DebugerKit.asmdef` strictly `"references": []`. Never add UGUI, TMP, UniTask, Addressables, or AndroidX dependencies to core runtime.
- **WebGL & WeChat Mini Game single-thread safety**:
  - Guard background threads, file streams, `Task.Run`, `Thread.Sleep`, and `Process.Start` behind `RuntimeHudUIKit.SupportsBackgroundFileThreads` or platform `#if` guards.
  - Isolate Windows P/Invoke (`kernel32.dll`) behind `#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN`.
  - Keep UI text localized via `RuntimeHudUIKit.L(zh, en)` so WebGL/Mini Game without `LogConfig.viewerFont` falls back cleanly to ASCII without tofu (`□□□`) glyphs.
  - Clipboard/download/WX detection on WebGL goes through `Runtime/Plugins/WebGL/ZMDebugWebGLBridge.jslib`.
- **Unity asset hygiene**: Every new file or directory under `ZMDebugKit/Packages/com.zm.debugkit/` (outside `*~` hidden folders) and `ZMDebugKit/Assets/` MUST have a valid `.meta` file with a unique 32-hex GUID (`MissingMeta = 0`, `DuplicateGuids = 0`).
- **Low DrawCall UI discipline**: Avoid per-item `GUI.Box`/`DrawTexture` bloat in `ZMDebugViewer` and `PerformanceOverlay`; preserve single-texture chrome batching and SDF vector icons.

## 4. Deep Reference & Skills

- For step-by-step SDK integration, refactoring, platform setup, and verification: load the **`zmdebugkit`** skill (`.agents/skills/zmdebugkit/SKILL.md`).
- For analyzing exported `.log` files, F06 exception snapshot `.json`, or F05 headless benchmark reports: load the **`zmdebugkit-log-diagnose`** skill (`.agents/skills/zmdebugkit-log-diagnose/SKILL.md`).
- Detailed human docs live in `docs/BEGINNER_GUIDE.md`, `docs/API_REFERENCE.md`, `docs/LOGGING_STANDARDS.md`, `docs/FEATURES_AND_ADVANTAGES.md`, and `docs/AI_USAGE_GUIDE.md`.
