# ZMDebugKit (`com.zm.debugkit`)

> Zero-external-dependency Unity runtime logging & diagnostics SDK for Standalone, Android, iOS, WebGL, and WeChat Mini Game.

## Quick Start (UPM)

1. **Enable Logging Macro**
   - Desktop / Android / iOS: Unity menu **`ZM/DebugKit/打开日志系统`** (or configure presets via **`ZM/DebugKit/调试工具中心`**).
   - WebGL / WeChat Mini Game: add `OPEN_LOG` in `Project Settings -> Player -> WebGL -> Scripting Define Symbols`.
2. **Unified Control Center + Zero-Code Startup**
   - Open **`ZM/DebugKit/调试工具中心`** to configure per-environment presets (**AutoByBuildEnvironment**: Editor -> Development, Development Build -> Testing, Release -> Release), font scale/custom font, gestures, built-in sanitizer, and DingTalk Webhook, then save.
   - Either toggle **Auto Initialize On Startup** in Control Center, attach **`ZMDebugKit/LogSystem (零代码启动引导器)`** (`FollowControlCenter` by default), or call `Debuger.InitLog()` in code.
3. **Import Interactive Sample (Optional)**
   - Open **Window -> Package Manager -> ZMDebugKit -> Samples -> Experience Demo (F01-F08) -> Import**, then open `Demo.unity`.

## Jenkins / CI Dynamic Control

- **C# Build Script API** (`ZM.DebugerKit.ZMDebugKitBuildController`):
  - `SwitchToDevelopment(group)` / `SwitchToTesting(group)` / `SwitchToRelease(group)`
  - `SetOpenLogEnabled(enabled, group)` (pass `null` to sync Standalone/Android/iOS/WebGL + active target)
  - `ConfigureForJenkinsBuild(preset, target, autoRouteByEnvironment, autoInitializeOnStartup, openLogOverride, dingTalkUrl, dingTalkSecret)`
- **Unity CLI `-executeMethod` Entrypoints**:
  - `-executeMethod ZM.DebugerKit.ZMDebugKitBuildController.CliApplyPreset -zmDebugPreset=Release -zmDebugTarget=Android` (also reads env vars `ZM_DEBUGKIT_PRESET`, `ZM_DEBUGKIT_OPEN_LOG`, `ZM_DEBUGKIT_TARGET`, `ZM_DEBUGKIT_ROUTING`, `ZM_DEBUGKIT_AUTO_INIT`)
  - Shortcuts: `CliSwitchToDevelopment` / `CliSwitchToTesting` / `CliSwitchToRelease` / `CliEnableOpenLog` / `CliDisableOpenLog`

## Full Documentation

- Repository & Portal: https://github.com/ZMteacher/ZMDebugKit-Unity
- UPM Git URL (Pure `upm` branch): `https://github.com/ZMteacher/ZMDebugKit-Unity.git#upm`
- Beginner Guide: `docs/BEGINNER_GUIDE.md`
- API Reference: `docs/API_REFERENCE.md`
- Team Logging Standards: `docs/LOGGING_STANDARDS.md`
- AI Agent Rules & Skills: `AGENTS.md` + `.agents/skills/zmdebugkit/`
