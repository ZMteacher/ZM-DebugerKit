# ZMDebugKit 完整 API 参考手册

本文档依据最新源码逐项整理，涵盖 `Debuger`（全局命名空间）、`ZM.DebugerKit` 运行时配置与数据模型、`ProtoBuffConvert`、以及 `Editor` 菜单与 CI 发布校验 API。

> **命名空间提示**：
> - `Debuger` 位于**全局命名空间**（可直接调用 `Debuger.Log(...)`）。
> - `LogConfig`、`LogLevel`、`LogColor`、`ModuleLogger`、`DebugPanelMode`、`IDebugModule`、`ProtoBuffConvert`、`LogBuildValidator` 等均位于 `namespace ZM.DebugerKit`（需 `using ZM.DebugerKit;`）。

---

## 一、`Debuger` 静态入口全览

### 1.1 初始化与配置状态

| 签名 | 是否 `[Conditional("OPEN_LOG")]` | 说明 |
| :--- | :---: | :--- |
| `Debuger.InitLog(LogConfig _cfg = null)` | 是 | 初始化日志系统、事件总线、后台落盘、FPS、性能浮层与调试面板；重复调用安全幂等，不产生重复组件或线程。传 `null` 时优先加载 `Resources/ZMDebugKitRuntimeSettings`，否则回退内置默认值。 |
| `Debuger.cfg` (`public static LogConfig`) | — | 当前生效的运行时配置对象。 |
| `Debuger.ActiveConfigSource` (`LogConfigSource`) | — | 只读属性，返回当前配置来源：`BuiltInDefault` / `ProjectRuntimeAsset` / `ExplicitCodeConfig` / `SessionOverride`。 |

---

### 1.2 基础日志、彩色日志与开发者通道

> **重要语义**：`params object[] args` 重载执行**按顺序字符串拼接**（非 `string.Format`）。例如 `Debuger.Log("uid=", 1001)` 输出 `uid=1001`。

| 签名 | 是否 `[Conditional("OPEN_LOG")]` | 说明 |
| :--- | :---: | :--- |
| `Debuger.Log(object obj)` | 是 | 输出 `Info` 级日志 |
| `Debuger.Log(string obj, params object[] args)` | 是 | 顺序拼接输出 `Info` 级日志 |
| `Debuger.LogWarning(object obj)` / `(string, params object[])` | 是 | 输出 `Warning` 级日志 |
| `Debuger.LogError(object obj)` / `(string, params object[])` | 是 | 输出 `Error` 级日志 |
| `Debuger.LogGreen(object msg)` | 是 | 绿色 `Info` 日志 |
| `Debuger.LogYellow(object msg)` | 是 | 黄色 `Info` 日志 |
| `Debuger.LogOrange(object msg)` | 是 | 橙色 `Info` 日志 |
| `Debuger.LogRed(object msg)` | 是 | 红色 `Info` 日志 |
| `Debuger.LogBlue(object msg)` | 是 | 蓝色 `Info` 日志 |
| `Debuger.LogMagenta(object msg)` | 是 | 品红色 `Info` 日志 |
| `Debuger.LogCyan(object msg)` | 是 | 青色 `Info` 日志 |
| `Debuger.RegisterDeveloper(string developerTag, LogColor color)` | 否（内部 `#if OPEN_LOG`） | 将开发者标签绑定到指定颜色通道（自动清洗方括号、尖括号与控制字符，最长 32 字符；重复注册幂等；支持直接委托绑定）。关宏时无副作用。 |

---

### 1.3 日志分级与业务模块（F02）

过滤规则：**全局阈值**与**模块专属阈值**取更严格者；被过滤的日志不会调用 `obj.ToString()`。

| 签名 | 是否 `[Conditional("OPEN_LOG")]` | 说明 |
| :--- | :---: | :--- |
| `Debuger.SetLogLevel(LogLevel level)` | 是 | 设置全局最低日志等级（同步更新 `cfg.minLogLevel`） |
| `Debuger.GetLogLevel()` | 否 | 获取当前全局等级；关宏时返回 `LogLevel.Off` |
| `Debuger.LogTrace(object obj)` / `(string, params object[])` | 是 | 输出 `Trace` 级日志 |
| `Debuger.LogDebug(object obj)` / `(string, params object[])` | 是 | 输出 `Debug` 级日志 |
| `Debuger.LogFatal(object obj)` / `(string, params object[])` | 是 | 输出 `Fatal` 级日志（仅表严重级别，**不会退出程序**） |
| `Debuger.GetLogger(string module)` | 否 | 返回轻量不可变值类型 `ModuleLogger`；可安全存为 `static readonly`；关宏时返回安全空句柄且不注册模块 |
| `Debuger.SetModuleEnabled(string module, bool enabled)` | 是 | 运行期开关指定业务模块日志 |
| `Debuger.SetModuleLogLevel(string module, LogLevel? minLevel)` | 是 | 设置或清除（传 `null`）模块专属最低等级 |
| `Debuger.GetRegisteredModules()` | 否 | 获取已注册模块状态只读列表 `IReadOnlyList<LogModuleState>`；关宏返回空数组 |
| `Debuger.LogModule(string module, object msg)` | 是 | 按模块输出 `Info` 日志 |
| `Debuger.LogModule(string module, LogLevel level, object msg)` | 是 | 按模块输出指定等级日志 |
| `Debuger.LogModule(string module, LogColor color, object msg)` | 是 | 按模块输出彩色 `Info` 日志 |
| `Debuger.LogModuleWarning(string module, object msg)` | 是 | 按模块输出 `Warning` 日志 |
| `Debuger.LogModuleError(string module, object msg)` | 是 | 按模块输出 `Error` 日志 |
| `Debuger.LogModuleFatal(string module, object msg)` | 是 | 按模块输出 `Fatal` 日志 |

#### `ModuleLogger`（`public readonly struct`）

| 成员 | 是否 `[Conditional("OPEN_LOG")]` | 说明 |
| :--- | :---: | :--- |
| `ModuleName` (`string`) / `IsValid` (`bool`) | — | 模块名称与有效性标识 |
| `Trace(object)` / `Trace(string, params object[])` | 是 | 输出 `Trace` 日志 |
| `Debug(object)` / `Debug(string, params object[])` | 是 | 输出 `Debug` 日志 |
| `Log(object)` / `Log(string, params object[])` | 是 | 输出 `Info` 日志（与 `Info` 等价） |
| `Info(object)` / `Info(string, params object[])` | 是 | 输出 `Info` 日志 |
| `Warning(object)` / `Warning(string, params object[])` | 是 | 输出 `Warning` 日志 |
| `Error(object)` / `Error(string, params object[])` | 是 | 输出 `Error` 日志 |
| `Fatal(object)` / `Fatal(string, params object[])` | 是 | 输出 `Fatal` 日志 |
| `ColorLog(LogColor color, object msg)` | 是 | 输出指定颜色的 `Info` 日志 |

---

### 1.4 限频、去重与错误汇总（F03）

所有限频均基于**单调时钟**与有界桶，防内存无限增长。非 `*ByKey` 版本自动按 `[CallerFilePath] + [CallerLineNumber]` 区分调用点；在循环或工具封装中需区分不同实体时请使用 `*ByKey` 版本。

| 签名 | 是否 `[Conditional("OPEN_LOG")]` | 说明 |
| :--- | :---: | :--- |
| `Debuger.LogOnce(object message, LogLevel level = LogLevel.Info, string module = null, ...)` | 是 | 本次会话中该调用点仅输出 1 次 |
| `Debuger.LogOnceByKey(string key, object message, LogLevel level = LogLevel.Info, string module = null)` | 是 | 按显式 `key` 仅输出 1 次 |
| `Debuger.LogInterval(float intervalSeconds, object message, LogLevel level = LogLevel.Info, string module = null, ...)` | 是 | 每 `intervalSeconds` 秒最多输出 1 次，并自动附带 `(期间抑制 N 条)` |
| `Debuger.LogIntervalByKey(string key, float intervalSeconds, object message, LogLevel level = LogLevel.Info, string module = null)` | 是 | 按显式 `key` 执行间隔限频 |
| `Debuger.LogLimited(int maxCount, object message, LogLevel level = LogLevel.Info, string module = null, ...)` | 是 | 本次会话最多输出 `maxCount` 次 |
| `Debuger.LogLimitedByKey(string key, int maxCount, object message, LogLevel level = LogLevel.Info, string module = null)` | 是 | 按显式 `key` 限制最大输出次数 |
| `Debuger.FlushDuplicateErrorSummaries()` | 是 | 主动刷出当前尚未到期的重复 `Error/Fatal` 窗口汇总 |
| `Debuger.RateLimitSuppressedCount` (`long`) | 否 | 只读属性，当前会话累计被限频抑制的总条数（关宏返回 `0`） |

---

### 1.5 代码耗时统计（F04）

| 签名 | 是否 `[Conditional("OPEN_LOG")]` | 说明 |
| :--- | :---: | :--- |
| `Debuger.Measure(string name, float thresholdMs = -1f)` | 否（返回值 API） | 返回零装箱 `LogMeasureScope` 结构体配合 `using` 使用。`thresholdMs < 0` 时每次结束打印 `Info`；`thresholdMs >= 0` 时全量计入统计（最近 256 样本环形窗），仅超阈值时打印 `Warning`。关宏返回 `default`（0 分配、0 采样）。 |
| `Debuger.GetTimingStats(string name)` | 否 | 返回指定名称的只读 `TimingStatSnapshot`（未命中或关宏返回 `null`） |
| `Debuger.GetAllTimingStats()` | 否 | 返回全部耗时统计 `IReadOnlyList<TimingStatSnapshot>`（最多追踪 512 个名称） |
| `Debuger.ClearTimingStats()` | 否 | 清空所有耗时统计样本 |

#### `TimingStatSnapshot` 属性
`Name`、`Count`、`TotalMs`、`AverageMs`、`MinMs`、`MaxMs`、`P95Ms`、`WindowSampleCount`、`WindowCapacity`（默认 256）。

---

### 1.6 性能监控中心与无头静默压测（F05）

| 签名 | 是否 `[Conditional("OPEN_LOG")]` | 说明 |
| :--- | :---: | :--- |
| `Debuger.ShowPerformance(bool detailed = false)` | 是 | 打开独立悬浮性能监控 HUD（`false`=精简卡片，`true`=详细卡片含慢调用排行） |
| `Debuger.HidePerformance()` | 是 | 隐藏独立悬浮性能监控 HUD |
| `Debuger.IsPerformanceOverlayVisible` (`bool`) | 否 | 独立性能浮层当前是否可见 |
| `Debuger.GetLatestPerformanceSnapshot()` | 否 | 只读获取最近一次主线程发布的不可变 `PerformanceSnapshot`（线程安全） |
| `Debuger.StartHeadlessBenchmark(float targetDurationSeconds = 30f, string label = null)` | 是 | 启动**无头静默压测录帧**：自动隐藏全部 HUD（0 调试 UI DrawCall 干扰）。`targetDurationSeconds > 0` 到时自动结束并弹窗报告；`<= 0` 需摇一摇/三指/F12 或调 `StopHeadlessBenchmark()` 结束 |
| `Debuger.StopHeadlessBenchmark()` | 否 | 主动结束无头压测并返回 `HeadlessBenchmarkReport` |
| `Debuger.IsHeadlessBenchmarkRunning` (`bool`) | 否 | 是否正在无头静默录帧中 |
| `Debuger.GetLatestBenchmarkReport()` | 否 | 获取最近一次无头压测报告 `HeadlessBenchmarkReport`（未录过返回 `null`） |

#### `PerformanceSnapshot` & `HeadlessBenchmarkReport` 核心属性
- **`PerformanceSnapshot`**：`SampleTimeUtc`、`ValidSampleCount`、`InstantFps`、`FrameTimeMs`、`AverageFps`、`OnePercentLowFps`、`IsOnePercentLowReady`、`ManagedMemoryBytes`、`GcCollectionCount`、`UnityAllocatedMemory` (`OptionalMetric`)、`GcAllocInFrame` (`OptionalMetric`)、`DrawCalls` (`OptionalMetric`)、`Batches` (`OptionalMetric`)、`SceneName`、`DeviceModel`、`OperatingSystem`。
- **`OptionalMetric`**：`Available` (`bool`)、`Value` (`long`)、`FormatCount()`、`FormatBytes()`（不支持平台明确返回 `"不可用"` / `"N/A"`，绝不把不支持伪装为 `0`）。
- **`HeadlessBenchmarkReport`**：`Label`、`DurationSeconds`、`TotalFrames`、`AverageFps`、`MinFps`、`OnePercentLowFps`、`P50FrameMs`、`P95FrameMs`、`P99FrameMs`、`Jank16Count`、`Jank33Count`、`StartManagedMiB`、`PeakManagedMiB`、`EndManagedMiB`、`GcCollectionsDelta`、`PeakUnityMemory`、`AveragePureDrawCalls`、`PeakPureDrawCalls`、`AveragePureBatches`、`PeakPureBatches`、`SceneName`、`DeviceModel`、`TopSlowCalls`。

---

### 1.7 自研磨砂调试面板控制（F07）

| 签名 | 是否 `[Conditional("OPEN_LOG")]` | 说明 |
| :--- | :---: | :--- |
| `Debuger.ShowViewer()` | 是 | 展开自研主调试面板 |
| `Debuger.HideViewer()` | 是 | 收起自研主调试面板 |
| `Debuger.ToggleViewer()` | 是 | 切换展开/收起状态（桌面默认快捷键 `F12`，移动端支持摇一摇与三指长按） |
| `Debuger.IsViewerOpen` (`bool`) | 否 | 主调试面板当前是否处于展开状态 |
| `Debuger.SetViewerFontScale(float scale)` | 是 | 设置面板与浮层字号倍率（范围 `0.8f` ~ `2.0f`，叠加分辨率/DPI 自适应并持久化） |

---

### 1.8 实时数据监视与自定义业务模块（F08）

| 签名 | 是否 `[Conditional("OPEN_LOG")]` | 说明 |
| :--- | :---: | :--- |
| `Debuger.Watch(string name, Func<object> getter, object owner = null, string group = null, float intervalSeconds = 0.25f)` | 否（返回值 API） | 注册按需采样的实时监视项（默认 4 Hz，仅在「监视」页可见时执行 `getter`）。传入 `owner`（如 `this`）在 Unity 对象销毁后自动清理，返回可重复调用的 `IDisposable` 句柄；关宏返回空句柄且不保留委托引用。 |
| `Debuger.Unwatch(string idOrName)` | 否 | 按 ID 或名称手动移除监视项 |
| `Debuger.RegisterModule(IDebugModule module, object owner = null)` | 否（返回值 API） | 注册只读自定义调试模块，由 F07「模块」页统一绘制；返回 `IDisposable` 句柄；关宏返回空句柄 |
| `Debuger.UnregisterModule(string moduleId)` | 否 | 按 `module.Id` 手动注销自定义模块 |

#### `IDebugModule` 契约与 `DebugModuleViewBuilder`
```csharp
public interface IDebugModule
{
    string Id { get; }                               // 唯一稳定标识，如 "game.battle"
    string Title { get; }                            // 面板展示标题
    void CollectViewData(DebugModuleViewBuilder builder);
}
```
- `builder.Summary(string)`：顶部摘要文本（单段最长 512 字符）。
- `builder.Section(string)`：开启分组标题。
- `builder.Row(string label, object value, DebugValueTone tone = DebugValueTone.Normal)`：添加只读键值行（单模块上限 `128` 行，超出自动截断提示）。
- `DebugValueTone`：`Normal` / `Muted` / `Info` / `Success` / `Warning` / `Error`。

---

### 1.9 协议转 JSON：`ProtoBuffConvert`

```csharp
ProtoBuffConvert.ToJson<T>(T proto);
```
- 使用内置零外部依赖缩进 JSON 序列化器（无需 `Newtonsoft.Json.dll`）将 ProtoBuf 对象、普通 DTO、集合、字典、`byte[]` 与 Unity 常用数学结构体格式化为缩进 JSON 并输出到 `Debuger.Log`（内置循环引用保护、最大深度与输出截断防护）。
- 兼容直接委托绑定（如 `Action<MyProto> dump = ProtoBuffConvert.ToJson<MyProto>;`）。
- 关闭 `OPEN_LOG` 宏或运行时 `Debuger.cfg.openLog == false` 时均跳过序列化与输出。

---

## 二、`LogConfig` 全量配置字段参考

所有字段均内置安全默认值，**零项必填**。

### 2.1 基础日志与格式

| 字段 | 类型 | 默认值 | 说明 |
| :--- | :--- | :--- | :--- |
| `openLog` | `bool` | `true` | 运行时总开关；`false` 时抑制 `Debuger` 与 `ProtoBuffConvert` 输出 |
| `minLogLevel` | `LogLevel` | `LogLevel.Trace` | 全局最低日志等级阈值 |
| `logHeadFix` | `string` | `"###"` | 统一日志前缀 |
| `openTime` | `bool` | `true` | 是否附带 `HH:mm:ss-fff` 时间戳 |
| `showThreadID` | `bool` | `true` | 是否附带托管线程 ID |
| `showColorName` | `bool` | `true` | 是否在正文显示颜色名称 |
| `showFPS` | `bool` | `true` | 是否创建轻量 `FrameRateDisplay` 组件 |

### 2.2 后台有界落盘与容灾保护（桌面 / Android / iOS 生效；WebGL 自动跳过）

| 字段 | 类型 | 默认值 | 说明 |
| :--- | :--- | :--- | :--- |
| `logSave` | `bool` | `true` | 是否启用后台本地 `.log` 写入（WebGL/微信小游戏自动切换内存模式） |
| `maxQueueCount` | `int` | `10000` | 内存写入队列最大条数（与 `maxQueueBytes` 先到者生效） |
| `maxQueueBytes` | `int` | `8 MiB` | 内存写入队列最大估算字节数 |
| `maxSingleLogBytes` | `int` | `64 KiB` | 单条落盘日志上限，超出截断并追加 `... [TRUNCATED]` |
| `maxFileSizeBytes` | `long` | `10 MiB` | 单文件 UTF-8 字节轮转阈值（生成 `.part001.log` 等分片） |
| `maxManagedFileCount` | `int` | `5` | 最多保留的受管日志文件数（含当前文件） |
| `maxFileRetentionDays` | `int` | `7` | 受管已关闭日志文件的最长保留天数 |
| `shutdownFlushTimeoutMs` | `int` | `1000` | 应用退出时等待后台写入线程排空的最长毫秒数 |
| `logFileFilter` | `Func<string, string>` | `null` | **后台写入线程执行**的落盘脱敏回调；严禁调用 Unity 主线程 API；抛异常时字段强制写 `[CONTENT FILTER FAILED]` |
| `logFileSavePath`（只读） | `string` | `Application.persistentDataPath + "/"` | 日志落盘目录 |
| `logFileName`（只读） | `string` | `"{productName} yyyy-MM-dd HH-mm-ss-fff.log"` | 首个日志文件名 |

### 2.3 限频汇总与异常现场快照（F03 / F06）

| 字段 | 类型 | 默认值 | 说明 |
| :--- | :--- | :--- | :--- |
| `enableDuplicateErrorSummary` | `bool` | `false` | 是否开启重复 `Error/Fatal` 时间窗口折叠汇总 |
| `duplicateSummaryWindowSeconds` | `float` | `5f` | 重复错误汇总窗口（秒） |
| `enableExceptionSnapshots` | `bool` | `false` | 是否开启 F06 异常现场磁盘快照（保留触发前 100 条上下文） |
| `snapshotIncludeError` | `bool` | `false` | 是否把普通 `Error` 也纳入异常快照触发条件（默认仅 `Exception / Assert / Fatal`） |
| `snapshotAndExportFilter` | `Func<string, string>` | `null` | 快照、导出、原生分享与钉钉推送共用的脱敏回调（失败封闭，异常替换 `[CONTENT FILTER FAILED]`） |

### 2.4 面板表现、交互与跨平台分享/推送（F05 / F07 / WebGL / 微信小游戏）

| 字段 | 类型 | 默认值 | 说明 |
| :--- | :--- | :--- | :--- |
| `panelMode` | `DebugPanelMode` | `ModernViewer` | 面板模式：`ModernViewer`（默认现代磨砂自研面板）/ `Disabled`（彻底关闭） |
| `viewerFontScale` | `float` | `0.8f` | 自研面板与性能浮层字号倍率（默认最小字号 `0.8`，范围 `0.8` ~ `2.0`） |
| `viewerFont` | `Font` | `null` | 自定义字体；WebGL / 微信小游戏传入中文字体可显示中文，留空自动切无乱码英文 UI |
| `enableBackdropBlur` | `bool` | `false` | 是否启用主面板单次抓帧真毛玻璃背景（默认 `false` 使用纯半透明暗色玻璃，零抓帧开销） |
| `enableShakeToToggle` | `bool` | `true` | 是否启用手机摇一摇（及三指长按）开关面板 / 提前结束无头压测 |
| `hideFloatingFpsCapsule` | `bool` | `false` | 纯净隐藏模式：`true` 时收起面板同时隐藏右上角悬浮 FPS 胶囊（0 遮挡、0 DrawCall） |
| `showPerformanceOverlay` | `bool` | `false` | 初始化时是否自动展示 F05 独立性能浮层 |
| `performanceDetailedMode` | `bool` | `false` | F05 性能浮层默认是否为详细模式 |
| `clipboardCopyHandler` | `Action<string>` | `null` | 自定义剪贴板复制回调（留空时：WebGL/小游戏自动走 `.jslib` 含 `wx.setClipboardData`，其余平台走 `GUIUtility.systemCopyBuffer`） |
| `fileShareHandler` | `Action<string, string>` | `null` | 自定义文件分享/上传回调 `(sanitizedFilePath, summaryText)`；留空时自动调用 Android/iOS 原生系统分享或桌面目录定位 |
| `androidFileProviderAuthority` | `string` | `null` | Android 7+ 分享 `.log` 附件用的 `FileProvider` Authority；留空自动探测 `${Application.identifier}.zmdebugkit.fileprovider` / `.fileprovider` |
| `dingTalkWebhookUrl` | `string` | `null` | 钉钉群自定义机器人 Webhook URL（仅手动点击「推钉钉」触发，绝不自动外发） |
| `dingTalkSecret` | `string` | `null` | 钉钉机器人加签密钥（`SEC...` 开头；填写后自动计算 HMAC-SHA256 签名） |

---

## 三、核心枚举速查

- **`LogLevel`**：`Trace = 0`, `Debug = 1`, `Info = 2`, `Warning = 3`, `Error = 4`, `Fatal = 5`, `Off = 6`
- **`LogColor`**：`None`, `Blue`, `Cyan`, `Darkblue`, `Green`, `Grey`, `Orange`, `Purple`, `Magenta`, `Red`, `Yellow`
- **`DebugPanelMode`**：`ModernViewer = 1`, `Disabled = 2`
- **`DebugPresetKind`**：`Development = 0`, `Testing = 1`, `Release = 2`
- **`LogConfigSource`**：`BuiltInDefault = 0`, `ProjectRuntimeAsset = 1`, `ExplicitCodeConfig = 2`, `SessionOverride = 3`
- **`DebugExportStatus`**：`Idle = 0`, `Running = 1`, `Succeeded = 2`, `Cancelled = 3`, `Failed = 4`

---

## 四、Unity Editor 菜单与 CI / 构建脚本 API

### 4.1 全部 Unity 顶部菜单（`ZMLog/*`）

| 菜单路径 | 功能说明 |
| :--- | :--- |
| `ZMLog/调试工具中心` | 打开 F01 可视化配置中心（预设切换、差异预览、模块过滤、历史日志浏览、发布检查） |
| `ZMLog/打开日志系统` | 为 Standalone / Android / iOS / WebGL 添加 `OPEN_LOG` 宏，配合 `LogSystem` 预设组件或 `Debuger.InitLog()` 启用现代磨砂面板 |
| `ZMLog/关闭日志系统` | 移除 Standalone / Android / iOS / WebGL 的 `OPEN_LOG` 宏并安全清理场景中残留的独立调试面板对象（不碰业务物体） |
| `ZMLog/打开日志目录` | 在系统文件管理器中打开 `Application.persistentDataPath` 日志目录 |
| `ZMLog/查看历史日志` | 直接打开调试工具中心并跳转到历史日志只读浏览页 |
| `ZMLog/检查发布构建配置` | 只读检查当前激活平台与构建场景是否存在 `OPEN_LOG` / 调试面板（`ZMDebugViewer`/`PerformanceOverlay`） / `build_info` 残留 |
| `ZMLog/配置 Android 日志分享 (一键生成 FileProvider)` | 无损注入零 AndroidX 依赖的 `ZMDebugKitFileProvider` 到 `Assets/Plugins/Android/AndroidManifest.xml` |
| `ZMLog/一键打 Demo 体验 APK (Android)` | 一键构建 `Demo.unity` 的 Android ARM64 IL2CPP 体验 APK（自动兼容 UPM 导入后的 `Assets/Samples/...` 路径） |
| `ZMLog/导出 UPM 安装包 (.tgz)` | 校验 `package.json`、`.meta` 与零 DLL 约束后，导出标准 `package/` 根结构的 UPM 离线安装包（`Builds/com.zm.debugkit-<version>.tgz`） |

### 4.2 CI / 自动化构建校验 API（`#if UNITY_EDITOR`）

```csharp
using UnityEditor;
using UnityEditor.Build.Reporting;
using ZM.DebugerKit;

// 方式 1：推荐的一体化正式包构建（使用同一份 BuildPlayerOptions 核验场景与 extraScriptingDefines）
BuildReport report = LogBuildValidator.BuildPlayerWithValidation(options, explicitReleaseOverride: true);
LogBuildValidator.ThrowIfBuildNotSucceeded(report);

// 方式 2：仅执行只读预检
LogBuildValidationResult check = LogBuildValidator.ValidateBuildPlayerOptions(options, explicitReleaseOverride: true);
if (check.HasErrors)
{
    throw new System.Exception(check.FormatReport());
}

// 平台宏编程工具（含 WebGL 等非默认管理平台）
ScriptingDefineSymbols.AddScriptingDefineSymbol(BuildTargetGroup.WebGL, "OPEN_LOG");
ScriptingDefineSymbols.RemoveScriptingDefineSymbol(BuildTargetGroup.WebGL, "OPEN_LOG");
```

- **触发正式发布严格阻断模式的两种全局标志**：
  - 环境变量：`ZM_DEBUGKIT_RELEASE_BUILD=1`（或 `true`）
  - 脚本宏：`ZM_RELEASE_BUILD`
- **商业项目 Jenkins / CI 动态控制开关与预设（`ZMDebugKitBuildController`）**：

```csharp
using UnityEditor;
using ZM.DebugerKit;

// 1. 一键切换预设（同步写入 Resources/ZMDebugKitRuntimeSettings.asset 并幂等更新 OPEN_LOG 宏）
ZMDebugKitBuildController.SwitchToDevelopment(BuildTargetGroup.Android);
ZMDebugKitBuildController.SwitchToTesting(BuildTargetGroup.Android);
ZMDebugKitBuildController.SwitchToRelease(BuildTargetGroup.Android);

// 2. 仅动态开关 OPEN_LOG 编译宏（targetGroup 传 null 则同步 Standalone/Android/iOS/WebGL + 当前平台）
ZMDebugKitBuildController.SetOpenLogEnabled(enabled: false, targetGroup: BuildTargetGroup.Android);

// 3. Jenkins 打包管线一站式配置（钉钉密钥建议从 CI 环境变量注入，切勿提交到仓库）
ZMDebugKitBuildController.ConfigureForJenkinsBuild(
    preset: DebugPresetKind.Testing,
    target: BuildTarget.Android,
    autoRouteByEnvironment: true,
    autoInitializeOnStartup: false,
    openLogOverride: null,
    dingTalkWebhookUrl: System.Environment.GetEnvironmentVariable("DINGTALK_URL"),
    dingTalkSecret: System.Environment.GetEnvironmentVariable("DINGTALK_SEC"));
```

- **Jenkins / Unity CLI 直接命令行入口（免写包装脚本）**：
  - 通用预设与开关：`-executeMethod ZM.DebugerKit.ZMDebugKitBuildController.CliApplyPreset -zmDebugPreset=Testing -zmDebugTarget=Android -zmDebugRouting=Auto`（亦支持 `-zmDebugOpenLog=true|false`、`-zmDebugAutoInit=true|false` 或同名环境变量 `ZM_DEBUGKIT_PRESET` / `ZM_DEBUGKIT_OPEN_LOG` / `ZM_DEBUGKIT_TARGET`）
  - 快捷预设入口：`CliSwitchToDevelopment` / `CliSwitchToTesting` / `CliSwitchToRelease`
  - 快捷宏开关：`CliEnableOpenLog` / `CliDisableOpenLog`
- **命令行批处理构建与打包入口**：
  - Android Demo APK：`-executeMethod ZM.DebugerKit.ZMDebugAndroidShareSetup.BuildDemoAndroidApkBatch`
  - WebGL 验证构建：`-executeMethod ZM.DebugerKit.ZMDebugAndroidShareSetup.BuildDemoWebGlBatch`
  - 导出 UPM `.tgz` 包：`-executeMethod ZM.DebugerKit.ZMDebugUpmExporter.ExportUpmTarballBatch`（或直接运行 `scripts/pack_upm.ps1`）
