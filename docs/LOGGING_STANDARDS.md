# ZMDebugKit 团队日志系统使用规范

本规范适用于所有接入 ZMDebugKit 的 Unity 商业项目。遵循本规范可确保：**日志信息高信噪比、高频路径零卡顿、正式包零性能与隐私泄露、多人联调不互相刷屏**。

---

## 1. 统一入口规范（禁止混用原生 `Debug.Log`）

- **MUST（必须）**：所有业务代码统一通过 `Debuger.*` 或 `ModuleLogger.*` 输出日志。
- **MUST NOT（禁止）**：严禁在业务代码中直接调用 `UnityEngine.Debug.Log / LogWarning / LogError`（核心框架自身兜底及单元测试除外），否则无法受 `OPEN_LOG` 编译期剔除、模块过滤与限频控制。
- **SHOULD（推荐）**：每个业务模块/系统维护一个 `static readonly ModuleLogger` 常量句柄，而不是到处散落裸 `Debuger.Log`：
  ```csharp
  private static readonly ModuleLogger Log = Debuger.GetLogger("Battle");
  ```

---

## 2. 日志级别判定标准（LogLevel）

团队必须严格按以下语义选择日志等级，保证在 `Testing`（默认 `Debug`）和联调排查（切 `Info` / `Warning`）时层次分明：

| 等级 | 语义定位 | 应该记什么（正例） | 禁止记什么（反例） |
| :--- | :--- | :--- | :--- |
| **`Trace`** | 最细粒度流水追踪 | 状态机逐帧/子步骤流转、协议字节级解析细节 | 正常流程无意义的重复心跳 |
| **`Debug`** | 研发期调试信息 | 配置加载结果、缓存命中/未命中、AI 决策原因、分支选择 | 正式玩家运营级指标 |
| **`Info`** | 关键业务里程碑 | 登录成功、进出场景/副本、资源热更完成、重大状态切换 | `Update` 每帧状态、循环体逐元素打印 |
| **`Warning`** | 可恢复的异常或退化 | 网络超时重试、配置缺失使用默认值、慢调用超阈值、限频触发 | 必然导致功能不可用的严重错误 |
| **`Error`** | 当前操作失败但进程可继续 | 登录/支付接口失败、必选资源缺失、反序列化失败、非法状态跃迁 | 预期内的正常业务拒绝（如“金币不足”应属 `Debug`/`Info`） |
| **`Fatal`** | 不可恢复的系统级崩溃/阻断 | 核心表损坏、初始化关键依赖缺失、数据一致性严重破坏 | 普通单次请求失败（注：`LogFatal` 仅标级别，不会退出进程） |

---

## 3. 业务模块命名规范（Module）

- **稳定扁平词表**：模块名建议采用 **PascalCase 英文短词**，全项目控制在 **10~30 个稳定模块**，避免随意起名导致筛选列表碎片化。推荐标准词表：
  `Boot` · `Login` · `Network` · `Battle` · `UI` · `Asset` · `Audio` · `SDK` · `Payment` · `Scene` · `Table` · `AI` · `Input` · `Pool`
- **禁止动态模块名**：**严禁**把用户 ID、房间号、时间戳或随机值拼进模块名（例如 `Debuger.GetLogger("Room_" + roomId)`），否则会撑满模块注册表并破坏按模块开关过滤的能力！动态上下文请放在日志正文里。

---

## 4. 日志正文格式与可读性规范

1. **禁止写 `{0}` 占位符到 `params object[]` 重载**：
   - ZMDebugKit 的 `Debuger.Log(string, params object[])` 执行**顺序拼接**而非 `string.Format`。
   - 正确：`Log.Error("LoadAsset failed, key=", assetKey, ", code=", errCode);`
   - 正确：`Log.Error($"LoadAsset failed, key={assetKey}, code={errCode}");`
   - 错误：`Log.Error("LoadAsset failed, key={0}", assetKey);`
2. **结构化 `key=value` 便于搜索与机器解析**：
   - 推荐格式：`[动作/事件] key1=val1, key2=val2`
   - 正例：`NetLog.Warning("Reconnect scheduled, attempt=", retry, ", delaySec=", delay, ", reason=", reason);`
   - 反例：`NetLog.Warning("重连了");`（缺少次数、耗时、原因，排查时毫无价值）
3. **关键上下文三要素**：凡是 `Warning` / `Error` / `Fatal`，必须包含 **① 发生了什么（动作）② 关键非敏感标识（模块/配置 ID/错误码）③ 实际值 vs 期望值**。

---

## 5. 高频路径与性能红线

### 5.1 严禁在高频路径裸打日志
- `Update`、`FixedUpdate`、`LateUpdate`、`OnGUI`、渲染回调、大数组 `for/foreach` 循环内部**严禁**直接调用 `Debuger.Log` / `ModuleLogger.Info`！
- 替代方案：
  1. 只需要看最新值 → 使用 **`Debuger.Watch("名称", () => val, owner: this)`**（面板关闭时 0 采样开销）。
  2. 只关心首次发生 → 使用 **`Debuger.LogOnce`** / **`Debuger.LogOnceByKey`**。
  3. 需要定期观测状态 → 使用 **`Debuger.LogInterval(2f, ...)`** / **`Debuger.LogIntervalByKey`**。
  4. 容忍少量报错但不允许刷屏 → 使用 **`Debuger.LogLimited(5, ...)`**。

### 5.2 理解 `[Conditional("OPEN_LOG")]` 与非 Conditional 接口的成本差异
- **零成本自动剔除**：`Debuger.InitLog`、`Debuger.Log*`、`Debuger.LogModule*`、`Debuger.LogOnce/Interval/Limited*`、`ModuleLogger.*`、`Debuger.ShowPerformance`、`Debuger.ShowViewer` 均标记 `[Conditional("OPEN_LOG")]`。关闭 `OPEN_LOG` 宏后，连实参里的字符串插值、LINQ 和装箱都会被编译器彻底删除。
- **需注意实参构造的接口（返回值 API 与委托兼容 API）**：
  - `Debuger.Measure(...)`、`Debuger.Watch(...)`、`Debuger.RegisterModule(...)`、`Debuger.GetLogger(...)`、`Debuger.RegisterDeveloper(...)`、`ProtoBuffConvert.ToJson(...)` 因 C# 语言限制不能标 `[Conditional]`。
  - 虽然它们在关闭 `OPEN_LOG` 宏时内部均为**零副作用空实现**，但**调用方若传入昂贵的动态参数或会捕获变量的 Lambda 闭包，实参表达式在关宏时仍会被求值**。
  - **规范**：
    - `Debuger.Measure("Battle.SyncEntities", 16f)` 传编译期常量字符串即可（零分配）。
    - 如果 `Measure` 的名字必须动态拼接，或 `Watch` 处于极热路径，请包裹 `#if OPEN_LOG ... #endif`：
      ```csharp
      #if OPEN_LOG
      using (Debuger.Measure("Load_" + dynamicKey, 16f))
      #endif
      {
          LoadAsset(dynamicKey);
      }
      ```

### 5.3 耗时统计与性能压测规范
- `Debuger.Measure` 名称也必须是**稳定常量名**（内部上限追踪 512 个独立名称），禁止把实体实例 ID 拼进 `name`。
- 做性能基线对比或低端机压测时，**禁止在展开调试面板或性能浮层的状态下记录最终帧率**；务必使用 `Debuger.StartHeadlessBenchmark(30f, "场景名")` 消除调试 UI 观察者效应。

---

## 6. 安全、隐私与合规红线

1. **严禁明文打印敏感数据**：
   - 绝对禁止输出：用户密码、AccessToken / RefreshToken / SessionKey、支付凭据/银行卡信息、身份证号、真实手机号、完整私有密钥（含 `dingTalkSecret` 本身）。
   - 若必须排查账号或订单问题，只输出脱敏尾号或服务端生成的脱敏追踪 ID（`traceId` / `maskedUid`）。
2. **强制配置双脱敏回调（提测包与灰度包）**：
   - `LogConfig.logFileFilter`：负责本地 `.log` 落盘脱敏。**特别注意：它在后台写入线程运行，严禁调用任何 Unity 主线程 API**（如 `Application`、`GameObject`、`Time` 等），只做纯 C# 字符串/正则脱敏！
   - `LogConfig.snapshotAndExportFilter`：负责异常快照、导出文件、Android/iOS 原生分享与钉钉 Webhook 推送脱敏。
   - **失败封闭原则**：绝不要在脱敏回调里 `catch` 后返回原文！如果不确定或出错，让其抛异常或直接返回脱敏占位符，框架会保证写入 `[CONTENT FILTER FAILED]` 而绝不泄露原文。
3. **钉钉 Webhook 安全规范**：
   - **禁止**把包含真实 `access_token` 与 `SEC` 密钥的测试群配置提交到公网开源仓库，建议通过内部配置表、环境变量或打包机注入。
   - 正式上线包中必须保证 `dingTalkWebhookUrl = null` 且已关闭 `OPEN_LOG`。

---

## 7. 跨平台与生命周期规范

- **F08 `Watch` 与 `RegisterModule` 生命周期**：
  - 始终传入 `owner: this`（对 `MonoBehaviour` / `ScriptableObject`），并在 `OnDisable()` / `OnDestroy()` 中显式 `handle?.Dispose()`，做到双保险零泄漏。
- **WebGL / 微信小游戏规范**：
  - 严禁在业务代码里假设 `Debuger.cfg.logFileSavePath` 一定存在本地磁盘文件；WebGL/小游戏默认运行在内存模式。
  - 若需在微信小游戏显示中文调试 UI，在启动时将内置精简中文字体赋给 `LogConfig.viewerFont`。
- **多人协作规范**：
  - `Debuger.RegisterDeveloper` 仅限开发分支本地或通过 Editor 配置中心个人列表使用，**严禁在主干公共初始化代码里堆满个人名字和临时调试彩色日志**；合入主干前清理个人临时 `Debuger.LogRed/Cyan`。

---

## 8. 打包环境预设与 Code Review 检查表

### 三环境配置对照

| 环境 | `OPEN_LOG` 宏 | 推荐预设 | `panelMode` | 异常快照 | 钉钉推送 |
| :--- | :---: | :---: | :---: | :---: | :---: |
| **本地开发** | 开启 | `Development` | `ModernViewer` | 按需 | 关闭 |
| **QA 提测 / 内测** | 开启 | `Testing` | `ModernViewer` | 开启 | 可选（测试群 + 脱敏） |
| **正式上线 Release** | **必须关闭** | `Release` | `Disabled` | 关闭 | 关闭 |

### PR / Code Review 必查 6 项清单

- [ ] 新增日志均使用 `Debuger` / `ModuleLogger`，无裸 `UnityEngine.Debug.Log*`。
- [ ] 无 `Update` / 高频循环内裸打日志（已改为 `LogInterval` / `LogOnce` / `Debuger.Watch`）。
- [ ] 无 `Debuger.Log("x={0}", val)` 误把顺序拼接当 `string.Format` 的写法。
- [ ] 模块名与 `Measure` 名称为稳定常量，无动态 ID 拼接。
- [ ] `Watch` / `RegisterModule` 已绑定 `owner` 并在 `OnDisable` 释放。
- [ ] 无明文 Token/密码/手机号等敏感数据输出，正式构建已过 `LogBuildValidator` 强校验。
