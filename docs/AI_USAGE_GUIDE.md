# ZMDebugKit AI 辅助编程使用规范

随着 Antigravity、Cursor、Claude Code、Codex、GitHub Copilot 等 AI 编码工具成为日常开发主力，**如果不给 AI 提供明确约束，AI 往往会按通用 Unity 习惯写出 `Debug.Log`、在 `Update` 里刷日志、误把 `Debuger.Log` 当 `string.Format`，或引入破坏 WebGL/微信小游戏单线程安全的代码**。

本仓库已内置**开箱即用的 AI 规则与技能包**，并整理了可直接复用的 Prompt 模板与多工具接入方式。

---

## 一、仓库内置的 AI 协作资产

| 文件 / 目录 | 类型 | 作用 | 何时生效 |
| :--- | :--- | :--- | :--- |
| [AGENTS.md](../AGENTS.md) | 项目常驻规则（Rule） | 约束 AI 始终遵守 ZMDebugKit 的 API 语义、零开销宏规则、脱敏红线、WebGL/小游戏单线程安全与 `.meta` 规范 | 在本仓库对话时**自动生效** |
| [.agents/skills/zmdebugkit/SKILL.md](../.agents/skills/zmdebugkit/SKILL.md) | 工作流技能（Skill） | 教 AI 按标准步骤完成 ZMDebugKit 接入、旧 `Debug.Log` 迁移、性能埋点、自定义 `IDebugModule`、脱敏/分享/钉钉配置、WebGL/微信小游戏适配与发布检查 | 当你让 AI 接入、改造、配置或调试 ZMDebugKit 时**按需自动激活** |
| [.agents/skills/zmdebugkit-log-diagnose/SKILL.md](../.agents/skills/zmdebugkit-log-diagnose/SKILL.md) | 排错诊断技能（Skill） | 教 AI 读懂 ZMDebugKit 导出的 `.log`、F06 异常快照 `.json`、F05 无头压测报告与钉钉排查卡片，自动定位崩溃根因、卡顿热点与内存泄漏 | 当你把日志、快照或压测报告发给 AI 排查问题时**按需自动激活** |

---

## 二、把 AI 能力带到你的业务 Unity 工程（UPM 导入即自动无损注入！）

通过 UPM（`https://github.com/ZMteacher/ZMDebugKit-Unity.git#upm` 或离线 `.tgz` 包）将 `com.zm.debugkit` 导入业务 Unity 工程后，**无需任何手动拷贝**：

1. **首次导入 / 版本升级自动无损同步**（`ZMDebugAiRuleInstaller`）：
   - 自动将包内 `AI~/` 隐藏资产下的双 Skills 同步到业务工程根目录 `.agents/skills/zmdebugkit/` 与 `.agents/skills/zmdebugkit-log-diagnose/`；
   - 自动检查业务工程根目录的 `AGENTS.md`：若不存在则自动生成；若业务工程**已有自己的 `AGENTS.md`**，仅在末尾无损追加/更新 `<!-- ZMDEBUGKIT-AI-RULES:BEGIN ... END -->` 受管区块，**绝不覆盖或删改宿主原有的半行规则**；
   - 同一版本仅在首次导入时同步一次（日常编译与进出 Play 零磁盘开销），且在 Jenkins / CLI `-batchmode` 打包机上自动跳过，绝不污染 CI 工作区。
   - 可随时在 **`ZM/DebugKit/调试工具中心 -> 基础与预设 -> AI 编程规范与 Skills 自动注入`** 中开关自动同步、一键手动重同步修复，或一键无损移除已注入的规范。
2. **各主流 AI 编程工具的兼容说明**：

| 你使用的 AI 工具 | 生效方式 |
| :--- | :--- |
| **Antigravity / Codex / OpenCode** | **零配置自动生效**（原生自动扫描工程根目录 `AGENTS.md` 与 `.agents/skills/*/SKILL.md`）。 |
| **Cursor** | **零配置自动识别根目录 `AGENTS.md`**；也可按需在 `.cursor/rules/` 引用。 |
| **Claude Code** | 自动识别 `.agents/skills/`，建议在项目的 `CLAUDE.md` 中加一行 `@AGENTS.md` 引用即可。 |
| **GitHub Copilot** | 可将根目录 `AGENTS.md` 中的受管区块引用或复制到 `.github/copilot-instructions.md`。 |

---

## 三、AI 写日志代码的 8 条硬红线（Review AI 产出必查）

向 AI 提需求或审查 AI 生成代码时，重点核对下面 8 点（均已写入 `AGENTS.md`）：

1. **禁止生成裸 `UnityEngine.Debug.Log*`**：业务代码必须用 `Debuger.*` 或 `ModuleLogger.*`。
2. **严禁把 `Debuger.Log(string, params object[])` 当 `string.Format`**：禁止生成 `Debuger.Log("id={0}", id)`，必须用顺序拼接 `Debuger.Log("id=", id)` 或插值 `Debuger.Log($"id={id}")`。
3. **禁止在 `Update` / 高频循环里裸打日志**：AI 必须改用 `Debuger.LogInterval`、`Debuger.LogOnce` 或 `Debuger.Watch`。
4. **禁止动态拼接模块名与 `Measure` 名**：必须使用稳定常量，如 `Debuger.GetLogger("Network")`、`Debuger.Measure("Battle.Tick", 16f)`。
5. **正确区分 `[Conditional("OPEN_LOG")]` 与非 Conditional 接口**：对 `Measure` / `Watch` / `RegisterModule` 的高开销动态实参或热路径闭包，必要时由 AI 自动外包 `#if OPEN_LOG ... #endif`。
6. **必须绑定生命周期**：AI 生成的 `Debuger.Watch` / `Debuger.RegisterModule` 必须传 `owner: this` 并在 `OnDisable` 中 `Dispose()`。
7. **禁止脱敏回调触碰 Unity 主线程 API**：AI 编写 `LogConfig.logFileFilter` 时必须使用纯 C# 字符串/正则，绝不访问 `Application`、`GameObject` 等主线程 API，且严禁在 `catch` 中回写原文。
8. **禁止破坏全平台兼容性与零外部依赖**：
   - 不在 WebGL / 微信小游戏路径引入 `new Thread`、`Task.Run`、`File.WriteAllText` 或 `Process.Start`；
   - 修改插件源码时，绝不给 `ZM.DebugerKit.asmdef` 新增外部包引用，且必须同步补齐新增资源的 `.meta` 文件。

---

## 四、统一配置源与 Jenkins / CI 动态打包（AI 必须遵守的接入方式）

让 AI 帮你接入初始化逻辑或编写 Jenkins 打包脚本时，AI 应遵循以下单一配置源约定（已同步写入 `AGENTS.md` 与 `zmdebugkit` Skill）：

1. **优先走「调试工具中心」单一配置源，不重复造配置项**：
   - 在 `ZM/DebugKit/调试工具中心` 配置三套环境档案（`AutoByBuildEnvironment`：`UNITY_EDITOR` → 开发预设、`DEVELOPMENT_BUILD` → 测试预设、正式包 → 正式预设），点击「保存配置」时统一落盘并幂等同步 `OPEN_LOG` 宏（切换草稿不触发重编译）。
   - 启动时直接调用无参 **`Debuger.InitLog()`**、挂载极简引导器 **`LogSystem`**（默认 `FollowControlCenter`），或在调试中心勾选 **`免挂 LogSystem 自动初始化`**。仅在需要代码级动态定制回调时才传入 `new LogConfig { ... }`。
2. **Jenkins / CI 打包必须使用 `ZMDebugKitBuildController` 动态控制开关**：
   - 切预设并同步 `OPEN_LOG`：`ZMDebugKitBuildController.SwitchToDevelopment/Testing/Release(targetGroup)` 或 `ZMDebugKitBuildController.ConfigureForJenkinsBuild(...)`。
   - 单独开关宏：`ZMDebugKitBuildController.SetOpenLogEnabled(enabled, targetGroup)`（幂等，无变化不触碰 `PlayerSettings`）。
   - CLI 直接入口：`-executeMethod ZM.DebugerKit.ZMDebugKitBuildController.CliApplyPreset -zmDebugPreset=Release -zmDebugTarget=Android`（同时支持环境变量 `ZM_DEBUGKIT_PRESET` / `ZM_DEBUGKIT_OPEN_LOG` / `ZM_DEBUGKIT_TARGET` 以及 `CliSwitchToRelease` / `CliEnableOpenLog` / `CliDisableOpenLog` 等快捷方法）。
   - 正式包出包必须配合 `LogBuildValidator.BuildPlayerWithValidation(options, explicitReleaseOverride: true)`（或 `ZM_DEBUGKIT_RELEASE_BUILD=1`）执行只读发布门禁。

---

## 五、直接复制就能用的高频 Prompt 模板库

### 模板 1：给新项目一键接入 ZMDebugKit
> 请按 ZMDebugKit 规范，在 `GameLauncher.cs` 的 `Awake()` 中完成日志系统初始化：默认启用 `ModernViewer` 面板、开启异常现场快照与重复错误汇总、配置脱敏回调屏蔽 `token` 和 `password`，并兼容 WebGL/微信小游戏（允许在 Inspector 拖入可选中文字体 `viewerFont`）。不要修改其他无关逻辑。

### 模板 2：把老项目里的 `Debug.Log` 批量重构为规范模块日志
> 请扫描 `Assets/Scripts/Battle/` 目录下的全部 `UnityEngine.Debug.Log*` 调用，按 `docs/LOGGING_STANDARDS.md` 重构为 `static readonly ModuleLogger Log = Debuger.GetLogger("Battle");`：
> 1. 区分 `Trace/Debug/Info/Warning/Error` 等级；
> 2. 处于 `Update` 或循环内的日志改为 `Debuger.LogInterval` 或 `Debuger.Watch`；
> 3. 检查并修正任何 `{0}` 占位符拼接错误；
> 4. 严禁输出敏感凭据。

### 模板 3：排查掉帧与慢调用埋点
> 玩家反映进入战斗第 3 波明显掉帧。请在不改变业务逻辑的前提下，给 `BattleWaveSpawner.cs` 的关键阶段补充 `using (Debuger.Measure("Battle.xxx", 16f))` 耗时埋点，并在 `BattleDebugController` 中增加触发 60 秒 `Debuger.StartHeadlessBenchmark(60f, "Wave3Stress")` 的测试入口。

### 模板 4：为业务系统新建专属只读调试页
> 请参考 `BattleDebugModule.cs`，为我们的背包与商店系统新建一个实现 `IDebugModule` 的 `InventoryDebugModule`：展示背包槽位占用率、脏数据标记、最近同步延迟与异常物品数（按阈值标 `Success`/`Warning`/`Error`），并在 `InventoryManager` 中绑定 `owner: this` 注册且在 `OnDisable` 释放。

### 模板 5：配置真机提测包（Android 分享 + 钉钉推送 + 脱敏）
> 请帮我写一套 QA 提测环境专用的 `LogConfig` 构建辅助方法：启用 `ModernViewer`、`enableExceptionSnapshots`、脱敏回调（屏蔽手机号、Token、密钥），接入可从外部配置注入的 `dingTalkWebhookUrl` / `dingTalkSecret`（不要硬编码真实密钥），并核对是否满足正式包 `LogBuildValidator` 发布门禁要求。

### 模板 6：把真机导出的日志 / 异常快照 / 压测报告丢给 AI 排错
> 这是真机通过 ZMDebugKit 导出的异常现场快照（或 `.log` / 无头压测报告）：`[粘贴或附加文件]`。
> 请按 `zmdebugkit-log-diagnose` 流程帮我分析：
> 1. 异常触发点（`TriggerSequenceId`）与触发前关键因果链路；
> 2. 当时的性能指标（FPS、1% Low、P95、托管内存、纯游戏 Batches、Top 慢调用）是否存在卡顿或内存增长异常；
> 3. 结合仓库源码给出最可能的根因排序和最小修复方案。

### 模板 7：给 Jenkins / CI 打包脚本接入 ZMDebugKit 动态预设与发布门禁
> 请改造我们的 `Editor/JenkinsBuild.cs`，在调用 `BuildPipeline.BuildPlayer` 前接入 `ZMDebugKitBuildController`：
> 1. 根据 Jenkins 传入参数（`Dev` / `QA` / `Release`）调用 `ZMDebugKitBuildController.ConfigureForJenkinsBuild(...)` 动态切换预设与 `OPEN_LOG` 宏；
> 2. QA 包从环境变量 `DINGTALK_URL` / `DINGTALK_SEC` 注入钉钉机器人配置（绝不硬编码真实密钥）；
> 3. Release 包自动移除 `OPEN_LOG` 并改用 `LogBuildValidator.BuildPlayerWithValidation(options, explicitReleaseOverride: true)` 严格校验防泄露。
