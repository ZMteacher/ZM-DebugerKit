# ZMDebugKit 开发交接总结（供后续 AI 接续工作）

> **生成时间**：2026-12-23  
> **工作区路径**：`d:\GitHub Project\ZMDebugerToolkit`  
> **Git 基线**：HEAD 为 `e326c50`；以下全部优化与八项核心功能均在**当前工作区（未提交）**，**严禁执行 `git reset` / `git checkout -- .` 或覆盖工作区已有改动**。

---

## 1. 工作区与环境现状

| 项目 | 当前状态 | 说明 |
| --- | --- | --- |
| Git 状态 | 大量已修改与未跟踪文件（未提交） | 包含 5 轮完整代码、测试、`.meta`、文档及工程 IDE/临时文件 |
| `ProjectVersion.txt` | `2022.3.62f3c1`（Git 基线为 `2021.3.38f1c1`） | 用户已在本机用 `2022.3.62f3c1` 打开工程，联动修改了 `ProjectVersion.txt`、`Packages/manifest.json`、`Packages/packages-lock.json` 并删除了 `ProjectSettings/boot.config`；**勿擅自升降级或回退这 4 个工程级文件**，提交前请与用户确认目标基线 |
| 包内 `.meta` 状态 | **`MissingMeta = 0`** | `ZMDebugKit/Assets/ZMPackages/ZMDebuger` 下全部新增文件与目录均已由 Unity 自动生成有效 `.meta`，既有 `.meta` 与 GUID 未被修改 |
| 参考规划文档 | 仓库根目录 4 份 `.md` | `ZMDebugKit-v1.1.1-稳定性优化方案.md`、`ZMDebugKit-v1.1.2-性能与稳定性收尾方案.md`、`ZMDebugKit-v1.1.3-优化清单与发布验收.md`、`ZMDebugKit-八项核心功能实施方案.md` |
| 本机离线校验工具 | `.NET 8.0.411` + Roslyn `csc.dll` + Unity Managed DLL | 离线单测与编译矩阵可用；本机 `Unity2021.3.38f1c1` 目录缺失 `Unity.exe`，**严禁用本机 `Unity6000.3.10f1` 打开工程** |

---

## 2. 不可违背的红线与已定稿架构约定

后续 AI 在修改、精修或扩展任何模块时，必须严格遵守以下既有约束：

1. **三步零侵入接入红线**：复制 `Assets/ZMPackages/ZMDebuger` → `ZMLog/打开日志系统` → `Debuger.InitLog()`；旧项目业务改动 **0 行**，新增必填配置 **0 项**，新增接入步骤 **0 个**；`ZM.DebugerKit.asmdef` 保持 `"references": []`（零 UGUI/TMP/InputSystem 外部包依赖）。
2. **公开 API 与旧语义冻结**：
   - 全局类 `public partial class Debuger`、程序集名 `ZM.DebugerKit`、既有 `LogConfig` 字段与默认值不得破坏。
   - `Debuger.Log("网络", "连接成功")` 仍按 `params object[]` 拼接为 `"网络连接成功"`，**严禁增加 `(string, string)` 重载抢占**。
   - `Debuger.InitLog` 及全部公开 `void` 输出方法保留 `[Conditional("OPEN_LOG")]`；`Debuger.RegisterDeveloper` 与 `ProtoBuffConvert.ToJson<T>` **严禁**添加 `Conditional`（保持方法组委托绑定兼容，内部用 `#if OPEN_LOG` 跳过工作）。
   - 返回值 API（`GetLogger`、`Measure`、`Watch`、`RegisterModule`、`GetTimingStats`、`GetLatestPerformanceSnapshot`）不使用 `Conditional`，关宏时必须返回零分配/安全空句柄（不建线程、不挂组件、不采样、不保留回调）。
3. **统一日志事件与“只记一次”机制（S0）**：
   - `Debuger.LogApi.cs` 先做开关、等级、模块与限频校验（被过滤对象**绝不调用 `ToString()`**），再通过 `LogEventHub.DispatchFrameworkLog` 的 `[ThreadStatic]` 帧包裹 `UnityEngine.Debug.Log*`。
   - `LogEventHub` 订阅 `Application.logMessageReceivedThreaded`，同步命中 `[ThreadStatic]` 帧时合并结构化元数据（`Module`/`Developer`/`Level`/`Color`）并复用 Unity 原生堆栈；非框架来源记为 `UnityNative`；回调未触发时由 `finally` 兜底发布一次。**严禁按正文相等去重**。
   - 保留 `UnityLogHelper` 作为原文件落盘独立订阅入口，互不干扰。
4. **跨平台文件归属确权（用户批准的“务实平衡路线”）**：
   - `LogFileManifest` 通过 `IFileIdentityProvider` 区分 `Available` / `UnavailableOnPlatform` / `ReadFailed`。
   - Windows 使用 Win32 `GetFileInformationByHandle` 核对 `FileId + LinkCount <= 1 + Length + SHA-256 + RecordMac`；Android / iOS 等平台**不引入高风险 Unix `stat` P/Invoke**，对 **0 字节空文件保守保留**，非空受管日志凭 V3 `RecordMac + Length + SHA-256` 正常清理；`ReadFailed`/IO 占用标为 `TemporarilyUnverifiable` 保守保留并设磁盘滞留上限。
   - 清单落盘使用同目录唯一 `.tmp`（`FileMode.CreateNew`）与带 `#ZMLOG_MANIFEST_V3` 头归属校验的 `.bak`，绝不覆写用户同名文件。
5. **失败封闭与零反射隐私保护**：
   - `logFileFilter`（仅作用于原文件写入器）与 `snapshotAndExportFilter`（作用于 F06 快照与 F07 导出）均严格失败封闭：回调抛异常一律替换为 `[CONTENT FILTER FAILED]`，严禁回退原文或在诊断日志中打印敏感内容，防递归重入。
   - F06 异常快照与 F07 快照导出已采用**零反射、零外部依赖的标准 RFC 8259 JSON 序列化器**（`ExceptionSnapshotRecord.ToIndentedJson()`），避免仓库旧版 `Newtonsoft.Json.dll` 在 IL2CPP 裁剪或 `.NET 8` 下缺失程序集异常（`ProtoBuffConvert.ToJson<T>` 维持原 `Newtonsoft.Json` 不变）。
6. **旧面板兼容与默认关闭原则**：
   - `LogConfig.panelMode` 默认 `DebugPanelMode.LegacyReporter`，旧项目继续沿用 `Reporter`，零代码可切换 `ModernViewer` 或回退。
   - `LogEditor` 均支持 `Undo`、仅标脏不静默保存场景；`UnityLogHelper` 默认按外部业务宿主处理，仅 `Debuger.InitLog` 创建的纯净专用宿主在失败时才销毁 `GameObject`。

---

## 3. 已完成的 5 轮迭代成果总览

### Round 1–4（v1.1.0 – v1.1.3 稳定性与性能基座）
- **程序集与编辑器安全**：拆分 `ZM.DebugerKit.Editor.asmdef`、`ZM.DebugerKit.Reporter.Editor.asmdef`、`Tests/Editor`、`Tests/Runtime`；加固 `LogEditor.cs`、`ScriptingDefineSymbols.cs`、`LogRedirection.cs`、`DeveloperLogger.cs`、`FrameRateDisplay.cs`、`Reporter.cs`/`ReporterGUI.cs`（`sActiveInstance` 单持有者 + `SubsystemRegistration` 复位）；脱敏 `Assets/StreamingAssets/build_info` 并移除 `ReporterEditor.cs` 自动写入。
- **异步零主线程 I/O 日志写入**：将 `LogFileWriter` 拆分为 `BoundedLogQueue`、`LogEntryFormatter`、`LogFileManifest`、`LogFileRotation`；主线程仅快照配置启线程，后台懒校验清理（近期受管文件在限额内历史内容读取为 `0` 字节）；`FileShare.Read` 允许多读禁外写；V3 清单、外部宿主保护、`.tmp`/`.bak` 防覆写、跨平台务实平衡确权。
- **Reporter 接收缓冲与构建校验**：`ReporterIncomingBuffer`（2,048 条 / 2 MiB / 单条 32 KiB / 每帧 64 条 / 2 ms 预算，丢弃汇总计入单帧 64 条上限）；`LogBuildValidator` 支持 `IPreprocessBuildWithReport` + `IProcessSceneWithReport`、多行/嵌套 Prefab 与截断 YAML 三态检测、`ValidateBuildPlayerOptions` 合并 `extraScriptingDefines`、`BuildPlayerWithValidation` + `ThrowIfBuildNotSucceeded` 传播 `BuildReport` 失败给 CI。

### Round 5（S0 + F01–F08 八项核心功能 + 共用视觉 + 示例 + Review）

| 模块 | 状态 | 核心实现文件（均位于 `ZMDebugKit/Assets/ZMPackages/ZMDebuger/` 下） | 关键能力 |
| --- | --- | --- | --- |
| **S0 契约与总线** | 已完成 | `Runtime/LogSystem/LogLevel.cs`<br>`Runtime/LogSystem/LogEventRecord.cs`<br>`Runtime/LogSystem/LogEventHub.cs`<br>`Runtime/Extensions/DebugExtensionContracts.cs`<br>`Runtime/LogSystem/LogConfig.cs`<br>`Runtime/LogSystem/Debuger.cs` | 统一不可变事件记录、`[ThreadStatic]` 无重复分发、原子序号前置截取、`IDebugModule`/`IDebugExtensionDataSource` 只读契约、全模块 `ResetSessionState`（兼容关闭 Domain Reload） |
| **F01 配置中心** | 已完成 | `Runtime/LogSystem/ZMDebugKitRuntimeSettings.cs`<br>`Editor/Settings/ZMDebugKitEditorSettings.cs`<br>`Editor/Settings/LogHistoryBrowser.cs`<br>`Editor/Settings/ZMDebugKitControlCenterWindow.cs` | `ZMLog/调试工具中心`（8 页签）、`打开日志目录`、`查看历史日志`；开发/测试/正式三预设差异预览与显式应用；运行时资产与编辑器配置（开发者名单）物理分离；非法限额与 TAG 冲突实时提示；历史日志只读搜索/分片预览（无批量删除） |
| **F02 等级与模块** | 已完成 | `Runtime/LogSystem/Filtering/LogFilterRegistry.cs`<br>`Runtime/LogSystem/Filtering/ModuleLogger.cs`<br>`Runtime/LogSystem/Debuger.Modules.cs`<br>`Runtime/LogSystem/Debuger.LogApi.cs` | `Trace..Off` 分级、`ModuleLogger` 零分配只读结构体句柄（可存 `static readonly`）、全局与模块取更严格阈值且 `Off` 优先、被过滤跳过 `ToString()`、`LogRedirection` 跳过新增封装帧 |
| **F03 限频与汇总** | 已完成 | `Runtime/LogSystem/Filtering/LogRateLimiter.cs`<br>`Runtime/LogSystem/Debuger.RateLimit.cs` | `LogOnce` / `LogInterval` / `LogLimited` 及 `*ByKey`；单调时钟、64 位 FNV 路径哈希（不落盘绝对路径）、有界 2,048 LRU 键、非法参数防刷屏、可选重复 Error 窗口汇总（防重入）、抑制计数独立于溢出丢弃 |
| **F04 耗时统计** | 已完成 | `Runtime/Diagnostics/CodeTimingTracker.cs`<br>`Runtime/Diagnostics/Debuger.Measure.cs` | 零装箱 `LogMeasureScope`（`using (Debuger.Measure(...))`）、超阈值 Warning、异常不掩盖业务、每名称 256 样本懒算 P95、最多 512 名称 |
| **F05 性能中心** | 已完成 | `Runtime/Diagnostics/PerformanceMonitorService.cs`<br>`Runtime/Diagnostics/PerformanceOverlay.cs`<br>`Runtime/Diagnostics/Debuger.Performance.cs`<br>`Runtime/ToolKit/FrameRateDisplay.cs` | 单一共享采样源、600 帧平均 FPS 与 1% Low（`<100` 帧显示“采样中”，前后台切换排除暂停间隔）、消费者引用计数按需启停 `ProfilerRecorder`（不支持项显示“不可用”）、精简/详细双模式浮层与 `FrameRateDisplay` 防重叠、主线程不可变发布供 F06 后台只读 |
| **F06 异常快照** | 已完成 | `Runtime/Snapshots/ExceptionSnapshotModels.cs`<br>`Runtime/Snapshots/ExceptionSnapshotManager.cs` | 按 `SequenceId` 精确截取触发前 100 条上下文（绝不混入触发后多线程日志）、30 秒同类合并、默认关盘（可按预设开启）、独立队列与清单（单份 ≤ 512 KiB、最多 10 份、总量 ≤ 5 MiB、删除前复核文件头归属）、零反射 JSON、失败封闭脱敏 |
| **F07 面板与导出** | 已完成 | `Runtime/Presentation/DebugThemePalette.cs`<br>`Runtime/Presentation/DebugVectorIconLibrary.cs`<br>`Runtime/Viewer/ViewerLogStore.cs`<br>`Runtime/Viewer/ZMDebugViewer.cs`<br>`Runtime/Viewer/Debuger.Viewer.cs`<br>`Runtime/Export/DebugLogExporter.cs` | 零依赖深色主题 + 30 个 2×2 超采样 SDF 代码矢量图标；虚拟化 Console、分帧搜索、重复折叠、上翻不抢滚动、7 页签（Console/Perf/Snapshots/Files/Watch/Modules/System）、`F12` 与触摸可拖拽浮标、360×640 窄屏自适应与安全区/软键盘适配；异步可取消脱敏导出（取消清理 `.tmp` 不伤已有文件） |
| **F08 扩展与示例** | 已完成 | `Runtime/Extensions/DebugExtensionManager.cs`<br>`Runtime/Extensions/Debuger.Extensions.cs`<br>`Samples/Scripts/BattleDebugModule.cs`<br>`Samples/Scripts/ZMDebugKitExperienceDemo.cs` | `Debuger.Watch`（4 Hz 仅可见时采样、异常隔离与恢复）与 `Debuger.RegisterModule`（ID 冲突拒绝不覆盖、Token 防旧句柄误注销、`UnityEngine.Object` owner 销毁/切场景自动清委托防闭包泄漏）；端到端可交互体验脚本 |
| **构建检查与文档** | 已完成 | `Editor/LogBuildValidator.cs`<br>`Editor/LogRedirection.cs`<br>`README.md` | 扩展检测实际构建场景中的 `ZMDebugViewer`/`PerformanceOverlay` 与 `ZMDebugKitRuntimeSettings` 发布阻断项；更新 `LogRedirection` 封装帧表与完整 `README.md` |

### 已完成的代码 Review 修复记录
1. F06/F07 替换为零反射标准 RFC 8259 JSON 序列化器并增加旧快照文件头归属复核。
2. 修复 `ExceptionSnapshotManager.WaitForPendingWrites` 的出队与落盘竞态（新增 `mInFlightWrites` 原子计数）。
3. 修复 `ZMDebugViewer` 在 360×640 竖屏下控制台工具栏与 System 等级按钮可能裁切的问题（改为自动换行），并将 `mExportMessage` 改为 `volatile`。
4. 为 `ZMDebugKitControlCenterWindow` 左侧导航栏补充最小高度保底。
5. 新增分辨率/DPI 自适应原生字号缩放与 `A-`/`A+` 实时调节（作用于 `ZMDebugViewer`、`PerformanceOverlay` 与 `ZMDebugKitExperienceDemo`，同步支持 `LogConfig.viewerFontScale` / `Debuger.SetViewerFontScale` 与 `PlayerPrefs` 记忆），修复高分屏/Game View 下字体过小问题。
6. 将 `Runtime/LogSystem/LogEventHub.cs` 加入 `LogRedirection` 封装跳过白名单，并补强防正文伪帧、详情区点击保护与 UPM `Packages/` 路径回退。
7. 将 F01 调试工具中心（`ZMDebugKitControlCenterWindow.cs` + 新增 `ControlCenterUIKit.cs`）按原「方案 A（深邃石墨蓝 · 8 页商业版）」全面重构为 Unity Editor 原生 UI Toolkit 界面（顶部状态胶囊栏、左侧 8 页激活竖条导航、3 张商业预设卡与差异预览抽屉、自定义胶囊拨动开关、分栏日志预览、2×2 发布体检卡片与底部固定操作栏）。

---

## 4. 最新自动化验证证据（已全部通过）

1. **`.NET 8` Roslyn 离线单元测试**：**61 passed, 0 failed（0 错误、0 警告）**
   - 既有 7 套回归测试 + 新增 3 套：`LogLevelRateLimitTimingTests.cs`、`PerformanceSnapshotViewerExportTests.cs`、`ConfigAndExtensionsTests.cs`。
   - `StrippingCaller (OPEN_LOG OFF)`：**PASS**（原有及 F02–F07 全部 `Conditional` 方法实参求值 `0` 次；`Measure`/`GetLogger`/`Watch`/`RegisterModule` 零副作用；`RegisterDeveloper`/`ProtoBuffConvert.ToJson` 委托绑定编译通过且 0 序列化）。
2. **离线 YAML 与 CI `BuildReport` 校验（`YamlVerify`）**：**5 / 5 PASS**。
3. **启动与压测基准（无性能回退）**：
   - 0..4 个 ~9.46 MiB 近期历史文件：`Start` 中位 `0.102–0.114 ms`（最大 `0.139 ms`），历史文件/字节读取 `0 / 0`；定向清理仅读 `1` 个目标文件（`4,108 B`）。
   - `Storm 100,000 Mixed`（`ReporterIncomingBuffer` & `ViewerLogStore`）：峰值 `2,048` 条 / `237,026 B`，33 帧排空，每帧严格 `<= 64`（含丢弃汇总），中位 `0.0064 ms`，`0` 条 Error 丢弃，`GC0 = 0`。
4. **真实 Unity Managed DLL 编译矩阵（19 / 19 全部 PASS，0 错误、0 警告）**：
   - Android IL2CPP Player（`OPEN_LOG` 开/关，含 `UNITY_2020_2_OR_NEWER` 实测 `ProfilerRecorder`）、Windows Standalone Player（开/关）、阴性对照（验证 Player 严格隔离 `UnityEditor`）、Editor / Reporter.Editor / EditMode Tests / PlayMode Tests（开/关）、旧项目兼容与委托样例（开/关）、Samples（`BattleDebugModule` + `ZMDebugKitExperienceDemo` 开/关）、README CI `ReleaseBuildEntry` 样例。

---

## 5. 待后续 AI 接续推进的工作清单（按优先级）

### P0 · Unity Editor 实机与 Test Runner 验收（尚未在真实 Unity 进程中运行）
1. **执行真实 Unity Test Runner**：
   - 在 Unity `2022.3.62f3c1` 中运行全部 **10 个 EditMode 测试文件** 与 **PlayMode 测试**（`Tests/Runtime/DebugerPlayModeTests.cs`，重点验证 `UnityLogHelper_ExternalBusinessHostFailure_PreservesHostAndSupportsRetryOnce` 与 `FeaturesF05ToF08_LifecycleOwnerDestroyAndDomainReloadReset_LeaveZeroLeaks`）。
   - 关闭 Domain Reload（Enter Play Mode Options）连续二次进入 PlayMode，验证无重复订阅、无残留 `ZMDebugViewer`/`PerformanceOverlay`/线程。
2. **端到端体验与 UI 交互精修**：
   - 实际运行 `ZMLog/调试工具中心`（800×520 及 100%/150%/200% DPI 缩放）检查各页签排版、样式对比度、Undo 撤销、配置保存/取消/重置与历史日志定位。
   - 挂载 `Samples/Scripts/ZMDebugKitExperienceDemo.cs` 完整走一遍实施方案第 5 节的“最终贯通演示”5 步，检查 IMGUI 皮肤深色背景、字体清晰度、按钮点击响应、滚轮/触控滚动体验与详情复制。
   - 如有视觉或交互粗糙处（例如默认 Unity IMGUI `GUI.skin` 在不同主题下的按钮/输入框贴图、文本截断、Module/Developer 下拉筛选快捷入口），结合用户体感反馈做精修。

### P1 · Player 整包构建与真机验收
1. **实包构建矩阵**：执行真实 Windows Standalone 与 Android IL2CPP（及可用时 iOS Xcode 导出）构建：
   - 普通测试包开启 `OPEN_LOG` 构建通过。
   - 正式发布模式（`ZM_DEBUGKIT_RELEASE_BUILD=1` 或 `ZM_RELEASE_BUILD`）验证：含残留 `Reporter`/`ZMDebugViewer`/`OPEN_LOG`/未切正式预设的 `ZMDebugKitRuntimeSettings` 时阻断构建；清理后正常出包且无面板/手势唤起。
2. **真机实测与参数校准**：在 Android / iOS 真机验证 360×640 竖屏与 640×360 横屏、安全区、软键盘遮挡、10 万条日志洪峰下真实 UI 帧耗时/GC、切后台暂停恢复及空文件保守保留；记录真实数据更新验收表。
3. **旧版本兼容复核（可选）**：如目标发布需支持 `2021.3.38f1c1`，在独立副本中验证无 API 兼容报错。

### P2 · Git 提交整理
- 提交前请核对并排除 IDE/临时生成文件（如 `ZMDebugKit/.idea/`、`*.csproj`、`*.sln`、`ZMDebugKit/UserSettings/` 及临时规划文档），并与用户确认 `ProjectVersion.txt` / `Packages/manifest.json` / `Packages/packages-lock.json` / `ProjectSettings/boot.config` 是否保留 `2022.3.62f3c1` 变更。
- 可将本总结中涉及的最终验收结果回填到 `ZMDebugKit-八项核心功能实施方案.md` 末尾的交付表格。
