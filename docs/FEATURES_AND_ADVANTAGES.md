# ZMDebugKit 产品优势与功能全景介绍

如果你平时一直用 Unity 自带的 `Debug.Log`，或者用过早期的开源日志插件，可能会觉得“打印日志嘛，能输出就行”。但在商业游戏项目（尤其是手游、跨平台、多人协作、低端机调优和真机提测）中，原生 `Debug.Log` 往往会带来隐蔽而昂贵的代价。

本文系统梳理 **ZMDebugKit 的 10 大核心优势**、**F01–F08 全模块能力**以及**真实项目高频排错剧本**。

---

## 一、10 大核心工程优势

### 1. 编译期真正零开销（不仅不输出，连参数都不算）
- Unity 原生 `Debug.Log("hp=" + hp + ", pos=" + pos)` 即使在 Release 包关闭日志，字符串拼接、装箱与临时对象分配依然照常发生，悄悄制造 GC 抖动。
- ZMDebugKit 将 `Debuger.InitLog` 及全部公开 `void Log*` / `ModuleLogger.*` / `LogOnce` / `LogInterval` / `LogLimited` 标记了 `[Conditional("OPEN_LOG")]`。
- 一旦正式包移除 `OPEN_LOG` 宏，**编译器直接把调用点和所有实参表达式整体抹除**，Release 包做到真正的 0 CPU、0 GC、0 体积残留。

### 2. 主线程零磁盘 I/O 启动 + 防 OOM 有界落盘
- 很多日志工具在 `Awake` 创建/清理旧文件或同步写盘，直接拖慢手游冷启动甚至引发卡顿。
- ZMDebugKit 启动时主线程**零磁盘 I/O**：文件创建、历史清单校验、按 UTF-8 字节轮转（默认 10 MiB 分片）、过期与数量清理（默认保留 5 个文件 / 7 天）全部交由单后台写入线程完成。
- 内置**双优先级有界内存队列**（默认上限 10,000 条 / 8 MiB，单条超 64 KiB 自动截断）：发生日志风暴时绝不 OOM，且队列满时**优先保 `Error / Exception / Assert`**，淘汰低优先级普通日志。

### 3. 极致低 DrawCall 渲染 + “无头静默压测”消除观察者效应
- 传统 IMGUI/UGUI 调试面板打开后动辄飙升 150~250+ DrawCall，导致开发者根本分不清“是游戏太卡，还是调试面板把低端机拖卡了”。
- ZMDebugKit 的磨砂暗色玻璃自研面板（`ModernViewer`）与悬浮性能 HUD 采用**单纹理贴图合批**与**代码生成 SDF 矢量图标**，大幅压低 DrawCall；并支持**纯净隐藏模式**（隐藏右上角 FPS 胶囊，实现 0 遮挡、0 DrawCall，通过摇一摇/三指长按/`F12` 随时唤出）。
- 针对真机性能摸底，独创 **无头静默压测录帧（Headless Benchmark）**：点击开始后自动隐藏全部调试 UI，纯后台零干扰采样 FPS、1% Low、P50/P95/P99 帧耗时、掉帧计数（>16.7ms / >33.3ms）、内存增长、GC 次数及纯游戏 Batches，结束自动生成完整体检报告并可一键推送钉钉群。

### 4. 异常现场前后 100 条上下文自动快照（F06）
- 线上内测或 QA 报 Bug 时，往往只截到最后一条 `NullReferenceException`，根本不知道异常发生前 5 秒玩家点过什么、收了什么协议。
- 开启 `enableExceptionSnapshots` 后，一旦捕获未处理异常 / `Assert` / `Fatal`（可选包含普通 `Error`），框架按事件序号**原子冻结触发前 100 条日志 + 当时 FPS/内存/场景性能快照**，自动执行 30 秒同类合并防刷爆，并落盘为无反射、零依赖的标准 JSON（IL2CPP 高裁剪安全）。

### 5. 真机日志闭环：一键分享到钉钉/微信 + 钉钉机器人 Webhook 直推
- **Android 7+**：内置**零 AndroidX 依赖**的 `com.zm.debugkit.ZMDebugKitFileProvider`，通过菜单一键注入清单即可在手机上把脱敏后的完整 `.log` 文件直接分享到钉钉/微信（绝不因缺少 AndroidX 库导致启动闪退）。
- **iOS**：内置 `ZMDebugShareBridge.mm` 直接调起原生 `UIActivityViewController` 分享文件或摘要。
- **钉钉群机器人 Webhook**：配置 Webhook 与加签 Secret（自动 HMAC-SHA256 签名）后，在手机/PC/微信小游戏上可一键把**脱敏后的日志摘要或无头压测报告**以 Markdown 卡片直推研发钉钉群（仅在手动点击时发送，绝不后台偷发）。

### 6. 全平台开箱即用：全面支持 WebGL 与微信小游戏
- WebGL 与微信小游戏是单线程 WASM 沙盒，没有传统后台线程与本地磁盘，且默认不含操作系统中文字体。
- ZMDebugKit 内置零外部依赖的 `ZMDebugWebGLBridge.jslib`：
  - 自动禁用后台写线程与阻塞等待，切为单线程安全的内存工作台模式；
  - 标准 WebGL 浏览器导出日志/快照时**直接触发浏览器文件下载** + 写入剪贴板；
  - 微信小游戏自动识别 `wx` 宿主，复制时**直调 `wx.setClipboardData`**；
  - 未传入中文字体 `LogConfig.viewerFont` 时**自动回退清晰英文界面**，杜绝满屏 `□□□` 豆腐块。

### 7. V3 文件归属确权，严防误删宿主业务文件
- 新日志统一使用 `FileMode.CreateNew` + `FileShare.Read`，遇到同名非框架文件自动改名，绝不覆盖、不接管。
- Windows 下核对句柄级 OS 文件身份（卷号 + 文件索引 + 硬链接数）与 SHA-256；移动端核对 V3 清单完整性与 SHA-256。**绝不扫描目录按 `*.log` 通配符乱删文件**，保护项目原有业务日志。

### 8. 失败封闭式（Fail-Closed）隐私脱敏
- 支持独立配置 `logFileFilter`（落盘脱敏）和 `snapshotAndExportFilter`（快照与导出/分享/钉钉脱敏）。
- 如果脱敏回调本身意外抛异常，框架**绝不回写原文**，而是强制替换为固定占位符 `[CONTENT FILTER FAILED]`，防止 Token、密码、手机号在异常分支中泄露。

### 9. 零外部包依赖 + 老项目平滑兼容
- 核心运行时程序集 `ZM.DebugerKit.asmdef` 声明 `"references": []`，不依赖 UGUI、TextMeshPro、UniTask、Addressables 或 AndroidX。
- 默认启用现代自研 `DebugPanelMode.ModernViewer` 磨砂玻璃面板，正式发布可一键切为 `DebugPanelMode.Disabled`。

### 10. 发布红线自动拦截（守住正式包底线）
- `LogBuildValidator` 在 Unity 构建管线和 CI 中自动只读核查：`OPEN_LOG` 是否忘关、构建场景（含未激活物体和嵌套 Prefab）是否残留运行时调试面板（`ZMDebugViewer` / `PerformanceOverlay`）、`StreamingAssets/build_info` 是否泄露构建机隐私信息。
- 正式发布模式（`ZM_DEBUGKIT_RELEASE_BUILD=1` 或 `ZM_RELEASE_BUILD` 宏）下发现红线直接阻断出包。

---

## 二、F01 – F08 核心能力全景图

| 编号 | 模块名称 | 核心作用 | 适用角色 |
| :--- | :--- | :--- | :--- |
| **F01** | **可视化调试工具中心** | 菜单 `ZM/DebugKit/调试工具中心` 一站式管理配置、切换 `Development / Testing / Release` 三预设、查看差异预览、只读浏览历史 `.log`、查看有效配置来源 | 主程 / 全员 |
| **F02** | **日志分级与业务模块** | `Trace / Debug / Info / Warning / Error / Fatal / Off` 分级阈值；轻量值类型 `ModuleLogger`（可存 `static readonly`），全局与模块取更严格阈值，被过滤日志不触发 `ToString()` | 业务开发 |
| **F03** | **限频去重与错误汇总** | `LogOnce`、`LogInterval`、`LogLimited`（均支持显式 Key 版本）+ 可选重复 `Error/Fatal` 窗口汇总，彻底消灭 `Update` 或断线重连日志风暴 | 战斗 / 网络开发 |
| **F04** | **零分配作用域耗时统计** | `using (Debuger.Measure("Tag", 16f))` 高精度计时，超阈值自动 Warning，全量进入最近 256 样本环形窗并自动汇总 P95 慢调用排行 | 性能优化 |
| **F05** | **共享性能监控与无头压测** | 单源采样 FPS / 1% Low / 帧耗时波形 / 托管与 Unity 内存 / GC / DrawCall & Batches，支持精简/详细悬浮卡片与 0-DrawCall 无头静默压测 | 客户端性能 / QA |
| **F06** | **异常现场快照** | 捕获异常前 100 条上下文与性能状态，30 秒同类合并，独立有界落盘与 JSON 导出 | 全员 / QA |
| **F07** | **磨砂暗色玻璃调试面板** | 虚拟化滚动控制台、关键词/等级/模块过滤、重复折叠、上翻锁定、7 页签诊断、异步可取消脱敏导出、原生分享与钉钉推送、摇一摇/三指唤出 | 全员 / QA |
| **F08** | **实时监视与自定义模块** | `Debuger.Watch`（仅在监视页可见时按 4 Hz 采样）+ 只读 `IDebugModule` 扩展页，绑定 `owner` 销毁自动解绑，零内存泄漏 | 玩法 / 系统开发 |

---

## 三、四个真实项目实战场景

### 场景 A：联机战斗偶发卡顿与掉线，怎么一次定位？
1. 在核心战斗循环关键步骤套上 `using (Debuger.Measure("Battle.SyncFrame", 8f))`。
2. 网络收发统一用 `static readonly ModuleLogger NetLog = Debuger.GetLogger("Network");`，重连轮询用 `Debuger.LogInterval(2f, "Reconnecting...", LogLevel.Warning, "Network")`。
3. 提测包选用 `Testing` 预设（自动开启 `ModernViewer` + 异常快照）。
4. QA 复现后**摇一摇手机**唤出面板 → 进「快照」或「文件」页 → 点**分享**（发钉钉/微信）或**推钉钉** → 研发直接拿到包含异常前 100 条网络/战斗日志与当时 FPS/内存的完整现场。

### 场景 B：低端安卓机怀疑掉帧，如何拿到不被 HUD 污染的真实数据？
1. 在测试机打开主面板 → 切到「性能」页 → 点击 **开始录 60s** / **开始录 360s**（或代码中调用 `Debuger.StartHeadlessBenchmark(60f, "主城跑图")`）。
2. 所有调试 UI 会瞬间彻底隐藏（0 调试 DrawCall），测试人员正常游玩（也可摇一摇/三指长按/`F12` 提前结束）。
3. 到时自动弹窗呈现 **均帧、1% Low、P95/P99、>33ms 严重卡顿次数、内存增量、纯游戏平均/峰值 Batches、Top 慢调用**，一键推钉钉归档对比优化前后效果。

### 场景 C：策划/测试想实时盯玩家血量、波次、AI 状态，但不想满屏刷日志？
- 别在 `Update` 里打 `Debuger.Log`！
- 用 `Debuger.Watch("玩家血量", () => player.Hp, owner: this, group: "战斗")`，或者实现一个简单的 `IDebugModule` 挂到「模块」页。面板关闭时**完全不执行采样回调**，零运行开销；展开即可像仪表盘一样实时看数据。

### 场景 D：团队 5 个人同时联调，Console 里满屏日志分不清谁打的？
- 每人注册自己的颜色通道：`Debuger.RegisterDeveloper("张三", LogColor.Cyan);`
- 打印时用 `Debuger.LogCyan("技能释放成功")`，日志自动带 `[张三]` 标签并高亮青色；双击 Console 直接跳过框架内部栈跳到你的业务代码行！
