---
name: zmdebugkit
description: >-
  Integrate, configure, refactor, and verify ZMDebugKit in Unity projects across
  Standalone, Android, iOS, WebGL, and WeChat Mini Game. Use this skill when the
  user asks to set up ZMDebugKit logging, migrate UnityEngine.Debug.Log calls,
  add module loggers, rate-limiting, Measure timing scopes, Watch/IDebugModule
  panels, headless benchmarks, Android/iOS log sharing, DingTalk Webhook push,
  WebGL/WeChat Mini Game support, or CI release build checks.
---

# ZMDebugKit Integration & Engineering Workflow

Follow this structured procedure whenever integrating, configuring, refactoring, or extending **ZMDebugKit** in a Unity project.

## 1. Choose the Right ZMDebugKit Capability

| User Goal | Recommended API / Feature | Key Constraint |
| :--- | :--- | :--- |
| Standard module logging | `private static readonly ModuleLogger Log = Debuger.GetLogger("Module");` | Stable PascalCase module name; never embed dynamic IDs |
| One-off / periodic / capped log in `Update` or loops | `Debuger.LogOnce` / `LogInterval` / `LogLimited` (or `*ByKey`) | Never call bare `Debuger.Log` in hot loops |
| Frame-drop / slow-path profiling | `using (Debuger.Measure("Stable.Tag", 16f))` | Use constant tag names; wrap dynamic tags in `#if OPEN_LOG` |
| Pure performance baseline (0 HUD interference) | `Debuger.StartHeadlessBenchmark(30f, "Label")` | Hides all debug UI during capture to eliminate observer effect |
| Live value dashboard (0 cost when hidden) | `Debuger.Watch("Name", () => val, owner: this, group: "Group")` | Pass `owner: this` and dispose handle in `OnDisable()` |
| Custom read-only debug panel tab | Implement `IDebugModule` + `Debuger.RegisterModule(mod, owner: this)` | Max 128 rows / 512 chars per text; zero UI code required |
| ProtoBuf / DTO inspection | `ProtoBuffConvert.ToJson(dto)` | Skips serialization when `OPEN_LOG` off or `openLog == false` |
| Sensitive field redaction | `LogConfig.logFileFilter` + `LogConfig.snapshotAndExportFilter` | `logFileFilter` runs on background thread (pure C# only!) |
| Jenkins / CI dynamic preset & `OPEN_LOG` switch | `ZMDebugKitBuildController.ConfigureForJenkinsBuild(...)` / `SwitchToRelease(...)` / `SetOpenLogEnabled(...)` / CLI `CliApplyPreset` | Idempotent; injects DingTalk secrets from env vars; never commit real secrets |
| Release build gatekeeping | `LogBuildValidator.BuildPlayerWithValidation(options, explicitReleaseOverride: true)` | Also triggered by `ZM_DEBUGKIT_RELEASE_BUILD=1` or `ZM_RELEASE_BUILD` |

For ready-to-use C# snippets (initialization, `ModuleLogger`, `IDebugModule`, sanitization, DingTalk Webhook, WebGL/WX config, CI build script), read [quick_patterns.md](./references/quick_patterns.md).

## 2. Standard Operating Procedure

### Step 1: Audit Target Context
1. Identify how ZMDebugKit is installed:
   - UPM package (`com.zm.debugkit` at `Packages/com.zm.debugkit/`, installed via Git URL `https://github.com/ZMteacher/ZMDebugKit-Unity.git#upm`, `.tgz` tarball, or local disk `package.json`), OR
   - Legacy in-project folder (`Assets/ZMPackages/ZMDebuger`).
2. Inspect existing startup scripts (e.g., `GameLauncher`, `AppMain`) or check if `ZM/DebugKit/调试工具中心` (`Resources/ZMDebugKitRuntimeSettings.asset` with `AutoByBuildEnvironment` routing & optional `autoInitializeOnStartup`) or the slim `ZM.DebugerKit.LogSystem` bootstrapper (`FollowControlCenter` by default) is configured.
3. Identify target platforms (Desktop, Android, iOS, WebGL, WeChat Mini Game) and whether `OPEN_LOG` is configured for each active build target group.
   - Note: `ZM/DebugKit/打开日志系统` manages `Standalone`, `Android`, and `iOS`; for **WebGL / WeChat Mini Game**, ensure `OPEN_LOG` is explicitly managed on `BuildTargetGroup.WebGL`.

### Step 2: Implement Cleanly Without Pitfalls
1. **Formatting trap check**: `Debuger.Log(string, params object[])` concatenates arguments sequentially. Never write `{0}` format placeholders inside `params object[]` calls; use `Log.Info("code=", code)` or `Log.Info($"code={code}")`.
2. **Panel mode**: Default `LogConfig.panelMode` is `DebugPanelMode.ModernViewer` (frosted dark-glass HUD, low DrawCall batching, headless benchmark, native sharing, default minimum font scale `0.8x`). Set `DebugPanelMode.Disabled` for pure headless or release configurations.
3. **Platform-specific setup**:
   - **Android**: Remind or run `ZM/DebugKit/配置 Android 日志分享 (一键生成 FileProvider)` so `Assets/Plugins/Android/AndroidManifest.xml` includes the zero-AndroidX `com.zm.debugkit.ZMDebugKitFileProvider`.
   - **iOS**: `ZMDebugShareBridge.mm` works out of the box.
   - **WebGL / WeChat Mini Game**:
     - Never assume local disk files exist (`logSave` automatically switches to single-threaded in-memory mode).
     - Pass a bundled Chinese `Font` to `LogConfig.viewerFont` if Chinese UI is desired; otherwise ZMDebugKit automatically falls back to clean ASCII English.
     - Clipboard (`wx.setClipboardData` / browser clipboard) and browser `.log`/`.json` downloads work automatically via `ZMDebugWebGLBridge.jslib`; optionally wire `fileShareHandler` for custom server upload.
     - For DingTalk Webhook on WeChat Mini Game, note that `https://oapi.dingtalk.com` must be in the Mini Game `request` domain whitelist (and browser WebGL may face CORS unless proxied).
4. **Security & Secrets**:
   - Never hardcode real DingTalk `access_token` or `SEC` secrets into committed source files; read from external config / build injection (`ZMDebugKitBuildController.ConfigureForJenkinsBuild` or env vars `ZM_DEBUGKIT_DINGTALK_URL` / `ZM_DEBUGKIT_DINGTALK_SECRET`).
   - Ensure `logFileFilter` uses pure C# only (no UnityEngine API) and never swallows exceptions to return raw text.
5. **Control Center & CI Build Pipelines**:
   - In Editor, switching presets inside `ZM/DebugKit/调试工具中心` updates the draft without triggering script recompiles; `OPEN_LOG` is synced cleanly on Save (`保存配置`).
   - In Jenkins/CI scripts, call `ZMDebugKitBuildController.SwitchToDevelopment/Testing/Release(...)`, `SetOpenLogEnabled(...)`, or invoke `-executeMethod ZM.DebugerKit.ZMDebugKitBuildController.CliApplyPreset -zmDebugPreset=Release -zmDebugTarget=Android` before building.

### Step 3: Verify Before Finishing
Run every applicable check from this list:
1. Search modified business files to verify zero stray `UnityEngine.Debug.Log*` calls and zero `Log("...{0}...", x)` format-string bugs.
2. Verify every `Debuger.Watch` / `Debuger.RegisterModule` passes `owner` and disposes cleanly in `OnDisable` / `OnDestroy`.
3. If modifying files inside `Packages/com.zm.debugkit/`:
   - Confirm `ZM.DebugerKit.asmdef` still has `"references": []`.
   - Confirm every new asset/folder under `Assets/` has a unique `.meta` file (`MissingMeta = 0`, `DuplicateGuids = 0`).
   - Run unit tests and verify compilation with both `OPEN_LOG` enabled and `OPEN_LOG` disabled (plus `UNITY_WEBGL` if runtime code changed).
4. For release preparation, verify `ZM/DebugKit/检查发布构建配置` or `LogBuildValidator.ValidateReleaseBuild(...)` reports zero errors.
