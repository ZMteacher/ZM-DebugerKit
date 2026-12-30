# Changelog

All notable changes to **ZMDebugKit (`com.zm.debugkit`)** are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [1.6.0] - 2026-12-25

### Added
- Official Unity Package Manager (UPM) package manifest (`com.zm.debugkit`), `Samples~/ExperienceDemo`, `Documentation~`, `AI~` (built-in `AGENTS.md` rules & dual AI Skills non-destructively auto-synced to host projects on UPM import/upgrade via `ZMDebugAiRuleInstaller`), `LICENSE.md`, and `.tgz` tarball packager (`scripts/pack_upm.ps1` / `ZMDebugUpmExporter.ExportUpmTarballBatch`).
- Unified `ZMDebugKitRuntimeSettings` as the Single Source of Truth in `ZM/DebugKit/调试工具中心`, adding multi-environment auto routing (`AutoByBuildEnvironment`: Editor -> Development, Development Build -> Testing, Release -> Release), optional zero-component auto initialization (`autoInitializeOnStartup`), consolidated UI/gesture/font/sanitizer/DingTalk fields, deferred `OPEN_LOG` macro sync on Save (zero recompile lag when switching presets), Jenkins/CI dynamic switch API & CLI entrypoints (`ZMDebugKitBuildController`), and slimmed `LogSystem` into a clean zero-overlap bootstrapper (`FollowControlCenter` by default).
- Full WebGL & WeChat Mini Game support via zero-dependency `ZMDebugWebGLBridge.jslib` (auto `wx.setClipboardData`, browser `.log`/`.json` download, automatic ASCII fallback when `viewerFont` is unset, single-threaded memory workbench).
- Headless silent stress benchmark recorder (`60s` / `360s` / `Manual`) with 60,000-frame buffer, 0 HUD DrawCall interference, and DingTalk Robot HMAC-SHA256 Markdown push.
- Zero-AndroidX `ZMDebugKitFileProvider` + one-click Android Manifest setup menu (`ZM/DebugKit/配置 Android 日志分享`) and iOS `ZMDebugShareBridge.mm`.
- Target FPS cap switcher (`30` / `60` / `120` / `Uncapped`) in runtime Settings tab, and disabled Android Swappy (`androidUseSwappy: 0`) in Demo project settings to prevent 120Hz Android screens from halving `60 FPS` down to `30 FPS`.

### Changed
- Removed legacy `Unity-Logs-Viewer` (`Reporter`) prefab/scripts/docs and `ReporterIncomingBuffer`; `DebugPanelMode.ModernViewer` is now the sole built-in runtime viewer default (while preserving enum values for serialized assets).
- Defaulted runtime viewer font scale to minimum `0.8x`, cached log/snapshot/file detail layouts across touch-drag `OnGUI` events, smoothed 0.25s instant FPS against single-frame VSync slips, and added word-wrapping empty-state cards + adaptive narrow-screen tab bar sizing.
- Removed `Newtonsoft.Json.dll` completely and replaced `ProtoBuffConvert.ToJson<T>` with a built-in zero-dependency indented JSON serializer (supporting properties, fields, collections, dictionaries, `byte[]` Base64, Unity math structs, and cycle protection).
- Batched floating FPS capsule down to constant **2 DrawCalls** (even with Error/Warning badges) and eliminated 4 hidden idle main-thread/GC overheads (`useGUILayout = false`, event-driven scene name caching, zero-alloc idle FPS updates, auto-sleeping legacy `FrameRateDisplay`).
- Updated Shake / 3-finger gesture to toggle the floating FPS capsule (with lockout protection) and tightened landscape log row density (+41% visible logs) while keeping portrait detail drawer anchored at bottom.

### Fixed
- Fixed single-threaded WebGL export hang caused by ThreadPool `.ContinueWith` scheduling.
- Fixed portrait high-DPI split-layout incorrectly placing the detail drawer on the right side.
- Fixed floating FPS capsule drag anchor lag and NaN/offscreen self-recovery.

## [1.1.3] - 2026-07-01

### Added
- Complete F01–F08 diagnostics suite: Visual Control Center (`ZM/DebugKit/调试工具中心`), Log Levels & `ModuleLogger`, Rate Limiting (`LogOnce`/`LogInterval`/`LogLimited`), zero-alloc `Debuger.Measure`, shared Performance Monitor & Overlay, F06 Exception Context Snapshots, F07 Modern Runtime Viewer, and F08 `Debuger.Watch` / `IDebugModule`.
- Read-only `LogBuildValidator` release checks and CI build entry (`BuildPlayerWithValidation`).
- V3 file ownership verification, bounded dual-priority queue, and fail-closed log sanitization.
