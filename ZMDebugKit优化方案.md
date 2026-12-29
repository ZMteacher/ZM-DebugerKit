# ZMDebugKit 优化方案与执行清单

**第一验收条件是易用性。** 旧项目升级后，原来的业务代码和配置直接可用。新项目按现有 README 接入，仍然只需要导入目录、打开菜单、在启动处初始化一次。日常打日志只写一行。

适用基线为 `e326c50`，Unity `2021.3.38f1c1`。下文的 `Runtime/`、`Editor/` 和 `Samples/` 均相对于 `ZMDebugKit/Assets/ZMPackages/ZMDebuger/`。其他版本执行前先核对现状，已经修复的条目只做回归验证。

## 1. 给执行 AI 的指令

按 **A → B → C → D → E** 顺序推进第一轮，每项单独交付可审查、可回退的差异和验证结果。测试随每项一起补，E 负责综合验收。第 5 节是后续备选，不纳入第一轮。遵守仓库及用户的 AGENTS.md，保留工作区已有改动，不升级 Unity、包版本或第三方插件。

1. 先读 [README](README.md)、[日志入口](ZMDebugKit/Assets/ZMPackages/ZMDebuger/Runtime/LogSystem/Debuger.cs) 和 [公开方法](ZMDebugKit/Assets/ZMPackages/ZMDebuger/Runtime/LogSystem/Debuger.LogApi.cs)。记录当前 Git 状态、公开签名、宏、场景和可用构建环境。
2. 先用第 2 节的调用方式建立兼容性测试，再改实现。发现现有问题时记录复现条件和预期结果，避免把错误行为固化为兼容要求。
3. 每项只修改解决该问题所需的文件。保留脚本与资源的 `.meta` 和 GUID。禁止批量重写场景、修改业务调用、清理用户工程文件或提交 Unity 缓存、IDE 状态、构建产物。
4. 若某种实现需要用户新增接入步骤、改变旧调用语义或迁移已有资源，换用内部兼容实现。确实无法兼容时单列冲突和选择，继续其余独立工作。

## 2. 易用性与兼容性契约

### 2.1 必须原样通过的接入示例

保留 `ZMLog/打开日志系统` 和 `ZMLog/关闭日志系统`。默认用法不要求创建配置资源、注册服务、手工维护平台宏、挂载额外脚本或编写退出清理代码。

```csharp
using UnityEngine;
using ZM.DebugerKit;

public sealed class GameLauncher : MonoBehaviour
{
    private void Awake()
    {
        Debuger.InitLog();
        Debuger.Log("启动完成");
    }
}
```

已有项目也应能继续使用以下写法。它与上例是两种独立的初始化方式。

```csharp
#if OPEN_LOG
Debuger.InitLog(new LogConfig { logSave = true, showFPS = false });
Debuger.RegisterDeveloper("客户端-A", LogColor.Cyan);
#endif

Debuger.Log("玩家ID=", playerId);
Debuger.Log("网络", "连接成功");
Debuger.LogCyan("登录成功");
Debuger.LogWarning("资源加载慢");
Debuger.LogError("登录失败，错误码=", errorCode);
ProtoBuffConvert.ToJson(response);
```

### 2.2 不允许退化的行为

| 使用者依赖的行为 | 验收方式 |
|---|---|
| 原有类型、命名空间和引用关系 | 保留全局 `Debuger`、`ZM.DebugerKit` 程序集名称、原有公开字段、属性、方法签名和枚举值。使用默认业务程序集和已引用该程序集的自定义 asmdef 分别编译 |
| 开箱即用 | 保留 `Debuger.InitLog()`、`InitLog(LogConfig)`、`Debuger.cfg` 和原有配置默认值。新配置都有安全默认值，零项必填。已有项目无需重新设置 |
| 旧调用的输出语义 | `Debuger.Log("网络", "连接成功")` 的正文仍为 `网络连接成功`。禁止新增会抢占原有 `params object[]` 调用的双字符串重载。保留颜色快捷方法、日志级别和 null 处理 |
| 编译期剔除 | 保留 `InitLog` 与所有公开 `Log*` 的 `[Conditional("OPEN_LOG")]`。在调用方关闭宏时，用带计数副作用的参数验证求值次数为 0 |
| 运行时开关 | `openLog=false` 抑制 Debuger 输出。保持 `logSave`、`showFPS` 独立，不擅自更改 Unity 原生日志采集策略。明确运行时关闭无法阻止调用方事先计算参数 |
| 日常操作 | 反复开关菜单、切换场景、连续进入播放模式都不产生重复面板、线程、订阅或日志。已有场景不出现 Missing Script |

**取舍原则**：复杂度由框架内部承担。保留现有静态入口、Unity 日志回调和单写入线程。第一轮不引入依赖注入容器、强制配置窗口、自研面板或新日志调用体系。

## 3. 第一轮实施任务

### A · P0 · 隔离编辑器代码，恢复 Player 编译

**证据。** [ReporterEditor.cs](ZMDebugKit/Assets/ZMPackages/ZMDebuger/Runtime/Unity-Logs-Viewer/Reporter/Editor/ReporterEditor.cs) 直接依赖 UnityEditor，上层 [运行时 asmdef](ZMDebugKit/Assets/ZMPackages/ZMDebuger/Runtime/ZM.DebugerKit.asmdef) 包含该文件。本机使用 Unity 2022.3.62f3c1 Android IL2CPP 托管引用做过 Roslyn 对照。宏开关两种情况下，原始 16 个脚本均报错，单独排除该文件后其余 15 个脚本均通过。这是脚本级证据，尚未完成指定 Unity 版本的 Player 构建。

- [ ] 优先在 `Runtime/Unity-Logs-Viewer/Reporter/Editor/` 原位添加仅支持 Editor 的独立 asmdef，单向引用 `ZM.DebugerKit`。保留原路径，避免旧项目覆盖导入后遗留第二份脚本。验证顶层 `Editor/` 现有工具仍可编译。
- [ ] 检查实际 Player 编译输入，确认不包含 `ReporterEditor.cs`，运行时代码无 UnityEditor 引用。禁止通过删除 Reporter、关闭整套 Runtime 或永久打开宏绕过问题。
- [ ] 验证两个 ZMLog 菜单、原 Reporter 菜单及 Console 跳转仍可用。构建矩阵见第 4 节。

**完成条件**：Editor 功能保留，Player 宏开、关均能编译。单独回退此项只需恢复程序集边界相关改动。

### B · P0 · 菜单可撤销，发布构建可检查

涉及 [LogEditor.cs](ZMDebugKit/Assets/ZMPackages/ZMDebuger/Editor/LogEditor.cs)、[ScriptingDefineSymbols.cs](ZMDebugKit/Assets/ZMPackages/ZMDebuger/Editor/ScriptingDefineSymbols.cs)、`ReporterEditor.cs` 和构建检查代码。

- [ ] 保留三个既有目标组 Standalone、Android、iOS 的一键宏管理。重复操作幂等，不改动无关宏。创建前先验证 Prefab 和目标场景，失败时提示原因，避免只完成一半。
- [ ] 在目标场景中按组件查找，包括未激活对象。通过对应 Prefab 来源或框架明确持有的标记判断归属。仅凭名称或组件类型均不能删除对象。对旧版解包实例、带业务组件或子对象的实例，保留对象并提示具体位置，避免重复创建。
- [ ] 场景创建和移除接入 Unity Undo，标记实际变更的场景为脏。取消无条件 `SaveScene`、`SaveAssets`，由用户按原本的 Unity 保存流程处理。明确场景 Undo 的范围，不能暗示它会同步恢复平台宏。构建时再次核对二者。
- [ ] 保留原有测试包开日志能力。以现有 `OPEN_LOG` 为主要开关，区分开发构建、普通测试构建与明确指定的正式发布。不能仅凭非 Development Build 判断为正式包。正式发布检查接入已有打包入口，若仓库没有相应入口，提供可选的编辑器或 CI 检查方法，普通接入零额外配置。
- [ ] 正式发布检查目标平台实际生效的宏、所有参与构建的场景及未激活 Reporter。发现残留时阻止明确的正式发布并列出平台、对象路径及修复方式。检查只读，不要自动保存源场景或静默修改全局宏。普通构建发现宏关闭但面板仍在时给出明确告警。
- [ ] 移除编辑器每次编译后自动写入设备名的副作用。仓库已跟踪 `ZMDebugKit/Assets/StreamingAssets/build_info`，仅停止写入仍会留下旧内容。核对文件归属，替换仓库自带样本中的机器信息，保留用户自有文件。面板兼容缺失或空值，正式包检查残留信息。

**完成条件**：临时场景分别验证同名业务对象、未激活面板、解包旧实例、多场景、未保存修改、重复开关和 Undo。对照操作前后场景文件及平台宏，确认没有误删或隐式保存。正式发布检查能定位第二个构建场景中的残留面板。

### C · P1 · 修复开发者标签、跳转与 FPS

三个小项独立修改和验证，便于单独回退。

| 文件 | 修改 | 回归用例 |
|---|---|---|
| [DeveloperLogger.cs](ZMDebugKit/Assets/ZMPackages/ZMDebuger/Runtime/LogSystem/DeveloperLogger.cs) | 使用清洗后的 TAG 比较、存储和输出。注册、读取、清理使用统一同步策略。冲突提示应说明已占用的颜色 | `[铸梦]` 与 `铸梦` 重复注册同一颜色保持幂等，输出只包一层括号。空白、控制字符、32/33 字符、None、不同人争用同色及并发读写均有断言 |
| [LogRedirection.cs](ZMDebugKit/Assets/ZMPackages/ZMDebuger/Editor/LogRedirection.cs) | 跳过实际封装脚本，包含 `Debuger.LogApi.cs`。按框架路径识别，保留跨平台路径。反射或解析失败时交还 Unity 默认打开流程 | 普通、彩色、警告及错误日志双击定位到对应业务行。业务目录中的同名文件仍能打开，原生日志跳转不受影响 |
| [FrameRateDisplay.cs](ZMDebugKit/Assets/ZMPackages/ZMDebuger/Runtime/ToolKit/FrameRateDisplay.cs) | 使用未缩放帧时间，保护首帧和零间隔。缓存显示文本，限制刷新频率，避免 OnGUI 重复格式化 | 在 timeScale 为 0、0.5、1、2 时对照实际渲染帧率，不出现 Infinity 或 NaN。关闭 showFPS 时不创建组件 |

同时核对 `Debuger.cs` 中开发者注册表的生命周期。当前清理依赖文件组件销毁，关闭落盘时也要能正确结束会话。关闭 Domain Reload 后连续进入播放模式两次，验证既无上次会话的标签残留，也不会因切换场景清空仍在使用的标签。

### D · P1 · 限制日志资源占用，完善异常与退出路径

涉及 [UnityLogHelper.cs](ZMDebugKit/Assets/ZMPackages/ZMDebuger/Runtime/ToolKit/UnityLogHelper.cs)、[LogConfig.cs](ZMDebugKit/Assets/ZMPackages/ZMDebuger/Runtime/LogSystem/LogConfig.cs) 和 `Debuger.cs`。建议分为生命周期、缓存限额、文件轮转三个独立改动。

1. **初始化与失败恢复**。目录创建、打开文件、订阅和线程启动任一步失败都要撤销已完成的步骤，清除失效实例，允许下次显式初始化重试。Console、FPS 和业务启动继续工作。写入、刷新及释放异常须保留首个原因并限频报告，防止诊断消息反复进入失败队列。
2. **并发与退出**。保留事件唤醒、单消费者和批量写入。先停止接收，再退订、唤醒、排空并释放。退出只允许有限等待，超时要报告剩余量。文件流和等待句柄在最后一个使用者退出后释放，禁止主线程在写线程仍使用时强行关闭。覆盖重复 Shutdown 和移动端暂停时的异步刷新。
3. **队列上限**。同时限制积压条数与估算字节数，包含正文和堆栈。设定单条超大日志处理方式，截断需有标记。队列饱和时优先保留 Error、Exception、Assert，全部为高优先级时仍要有界。按级别累计丢弃量，在恢复或退出时汇总，避免每丢一条都产生新日志。生产线程不等待磁盘。
4. **文件管理**。保留现有目录、UTF-8、首个文件命名及正文格式。按实际写入字节轮转，分片使用可识别后缀。仅清理可确认由本功能管理的已关闭文件，例如通过本模块维护的相对文件清单识别。校验路径归属，清单损坏或归属不清时跳过并诊断。不得按 `*.log` 清空应用目录，不自动删除升级前的历史文件。
5. **敏感内容**。核对协议对象输出和 Unity 原生日志两条路径。新增诊断不打印完整协议、凭据或个人信息。需要脱敏时提供可选过滤入口，明确只过滤文件不能保护 Console、Reporter 及其导出文件，不承诺自动识别所有敏感数据。

**初始试验值**：缓存上限 10,000 条或约 8 MiB，先到者生效。单文件 10 MiB，最多 5 个受管文件（含当前文件），最长保留 7 天，退出最多等待 1 秒。以上为建议起点，未经真机测量。先用小阈值做确定性测试，再根据低端设备数据调整并记录最终默认值。用户无需填写这些参数。

**完成条件**：正常负载且存储可用时，已接收日志无重复、无遗漏。模拟慢盘、磁盘满、无权限、超大堆栈和多生产者持续写入，验证队列有界、丢弃可观测、退出有时限且无二次异常。混放用户日志和历史文件，确认轮转清理后它们原样保留。

### E · P1 · 自动化回归、接入文档与交付

- [ ] 使用项目已有 Unity Test Framework。测试代码放在独立测试程序集，保证运行时和普通 Player 不引用 NUnit。第三方 `TestReporter` 用于生成日志，不能替代断言测试。
- [ ] EditMode 覆盖公开 API 兼容性、格式化、TAG、调用栈解析、菜单归属、发布检查、队列与文件策略。PlayMode 覆盖初始化、重复调用、跨场景、退出、FPS 与面板。用独立临时目录和测试场景，结束后恢复宏与编辑器状态。
- [ ] README 第一屏保留最短接入路径，进阶设置另列。说明菜单保存行为变化、运行时与编译期开关的区别、队列满时的处理和历史日志保留规则。样例代码必须编译验证。
- [ ] 对比升级前后的调用代码、接入步骤和必填配置。任何一项增加都要在交付前解决。报告实际执行的测试、警告、未验证平台及原因。

## 4. 最终验收矩阵

| 验收场景 | 必须得到的结果 |
|---|---|
| 干净项目接入 | 复制原目录、使用原菜单、调用一次 `InitLog()` 即可。无手工绑定、必填配置和额外包安装 |
| 旧项目覆盖升级 | 旧示例、既有宏和自定义配置不改即可编译。无重复类型、丢失引用、重复面板或二次订阅 |
| Editor 与 Player | 优先使用指定 Unity 版本。Standalone、Android、iOS 分别记录宏开关两种状态的实际编译与构建结果。iOS 区分导出 Xcode 工程、原生构建和真机运行 |
| 发布关闭 | 在调用方验证 `Log*`、`InitLog` 参数不求值。明确检查 `RegisterDeveloper`、`ProtoBuffConvert.ToJson` 外层调用和场景组件的独立行为，不能笼统宣称全部调试代码零开销 |
| 真机与压力 | 记录设备、Unity 版本、脚本后端、输入速率、日志大小、持续时间、主线程耗时、GC、队列峰值、丢弃数及退出耗时。相同条件对照升级前后 |
| 文件和场景安全 | 不改用户场景内容、不删除其他模块文件、不泄漏构建机名称。仅用户主动执行菜单操作产生预期场景改动，可撤销 |

**验证口径**：仓库默认构建场景 `Assets/Scenes/SampleScene.unity` 只有摄像机。功能验收使用 `Samples/Demo.unity` 的临时副本或独立测试场景，避免空场景通过造成误判。不要提交临时构建场景列表。缺少指定编辑器、平台模块或设备时，标记“未验证”并列出已完成的替代检查，不能将脚本编译通过写成真机通过。

每项交付按以下格式填写，便于下一位执行者接手。

```text
任务编号及状态
改动文件与行为变化
旧项目是否需要修改 / 新项目新增步骤数 / 新增必填配置数
验证环境、执行命令或操作、实际结果
已有警告 / 新增警告 / 未验证项与原因
回退范围与剩余风险
```

## 5. 后续备选，第一轮不实施

| 优先方向 | 启动条件 | 易用性限制 |
|---|---|---|
| 模块与级别过滤 | 多人协作时颜色通道不足，确实需要按业务检索 | 开发者、模块与颜色分离。可增加独立分类入口，保留原有一行日志调用 |
| 真机导出与配置界面 | 测试人员频繁手工查找文件、修改配置 | 默认值直接可用。高级面板按需打开，导出前明确内容范围和脱敏能力 |
| 结构化日志与多输出端 | 确认存在第二种持久化或远程输出需求 | 在原入口后按需引入内部日志记录和输出接口，防止 Unity 回调递归与重复记录 |
| 自研面板、远程查看、GM 指令、UPM | 分别明确实际需求、维护成本、权限边界与发布隔离方案后另行立项 | 保留现有复制目录的接入方式。远程和指令能力默认关闭，独立评审 |

**第一轮成功标准**：开发者继续使用原有调用，测试人员可以稳定获取日志，发布人员能发现配置错误。没有新增必须学习的 API，也没有新增日常操作。
