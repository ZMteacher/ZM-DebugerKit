# ZMDebugKit v1.1.1 稳定性优化方案

**交付目标是旧项目原样编译，新项目仍然三步接入，异常时不误删文件、不泄漏原文。** 本轮只处理复查发现的问题，保留已有功能和默认配置。优先级相同时，选择使用者需要了解和操作最少的实现。

## 一、执行入口

执行 AI 请先读取本文和 [README](README.md)，在**当前工作区**继续修改。复查时 HEAD 为 `e326c50`，第一轮优化包含未提交和未跟踪的源码、程序集定义及测试。仅检出该提交会缺失第一轮成果。若关键文件不存在，先核对工作区，不能用旧版覆盖现有实现。

本文是[第一轮方案](ZMDebugKit优化方案.md)的补充。已完成的程序集隔离、菜单 Undo、TAG 清洗、有界队列、FPS 修复和自动化测试均保留。若两份文档对委托兼容性或过滤异常的要求有差异，以本文为准。下文路径相对于 [ZMDebuger 目录](ZMDebugKit/Assets/ZMPackages/ZMDebuger/)。

| 顺序 | 优先级 | 执行内容 | 完成证据 |
|---|---|---|---|
| 01 | P0 | 文件归属与清理 | 错误清单连续两次加载都不误删，真实受管日志仍能轮转 |
| 02 | P0 | 过滤异常保护 | 主动让过滤器失败，所有分片与诊断中均找不到合成敏感文本 |
| 03 | P1 | API 兼容性 | 宏开关两种状态下旧调用和委托样例都编译通过 |
| 04 | P1 | 正式发布检查 | 实际构建场景、嵌套 Prefab、无法检查的资源都有明确处理 |
| 05 | P1 | Reporter 生命周期 | 连续两次播放、重复实例和销毁重建均可用 |
| 06 | P2 | 内部职责拆分 | 对外调用和文件行为不变，拆分前后同一套回归测试通过 |
| 07 | P2 | Unity 元数据与交付 | 资源引用完整，文档、测试和验证记录一致 |

每项先补失败用例，再修改和复测。按编号分开整理差异，便于逐项回退。01、02、06 都涉及 `LogFileWriter.cs`，请串行执行。不要批量格式化、重置工作区、升级 Unity 或依赖，也不要擅自提交。测试只使用独立临时目录、测试场景和合成数据。

## 二、易用性红线

1. 接入仍为复制原目录、点击 `ZMLog/打开日志系统`、启动时调用一次 `Debuger.InitLog()`。沿用 Unity 正常保存场景的流程。无需配置资源、额外组件、服务注册、手写宏或退出清理。
2. 保留全局 `Debuger`、`ZM.DebugerKit` 程序集、原公开签名、参数名、枚举值、`Debuger.cfg`、`LogConfig` 原有默认值以及两个开关菜单。保留 `Debuger.Log("网络", "连接成功")` 的正文为 `网络连接成功`，不要引入抢占原有调用的重载。
3. 业务层不感知队列、清单、线程、文件轮转和构建检查的内部变化。新增必填配置、接入步骤、业务改动均为 **0**。本轮不做远程日志、GM 指令、新面板、UPM 迁移或全新日志体系。

## 三、逐项修改与验收

### 01 · P0 · 只有能证明归属的日志才允许删除

**复现已确认。** [LogFileWriter.cs](ZMDebugKit/Assets/ZMPackages/ZMDebuger/Runtime/ToolKit/LogFileWriter.cs#L632) 当前校验了路径，却把清单中的合法文件名直接当成框架文件。在临时目录将普通文本文件名写入 `.zmlog_managed_files.txt`，设置 `MaxManagedFileCount = 1` 后启动写入，普通文件被删除。

- [ ] 分开判断“路径在受管目录内”和“文件确实由框架创建”。删除前同时核对规范化路径、允许的日志命名和独立的归属证据。仅有清单条目、扩展名或时间戳均不足以证明归属。
- [ ] 推荐在新日志创建时记录独立的文件身份信息，关闭后才允许进入清理候选。需要识别同名替换文件，保留原日志目录、首文件名和正文格式。遇到同名非受管文件时另选不冲突的文件名，不追加、不覆盖、不接管。保留自定义合法日志文件名的写入能力。
- [ ] 对旧版纯文件名清单、损坏清单、链接、越界路径、当前活动文件、归属不明的文件，保守跳过。异常条目不能经过一次清单重写就变成下次启动可删除的条目。旧版日志默认保留，文档说明它们不计入新受管文件限额。
- [ ] 清单更新失败时保留可恢复的旧记录，避免先删旧清单再移动临时文件。清理失败限频提示，不中断正常日志输出。禁止扫描目录后按通配符批量删除。

**验收**：扩展 [LogFileWriterTests.cs](ZMDebugKit/Assets/ZMPackages/ZMDebuger/Tests/Editor/LogFileWriterTests.cs)。在两个独立用例中分别触发数量上限和过期清理。混入普通文本、其他模块的 `.log`、旧版日志、同名替换文件及非法路径。连续启动两次并触发轮转，逐一核对原文件内容。另设正向用例，证明真实受管的关闭文件仍按数量和天数清理。

### 02 · P0 · 脱敏失败时禁止回写原文

**复现已确认。** [ApplyContentFilter](ZMDebugKit/Assets/ZMPackages/ZMDebuger/Runtime/ToolKit/LogFileWriter.cs#L976) 在回调抛异常后返回输入文本，正文和堆栈均会原样落盘。现有过滤测试还要求保留异常时的原文，需同步修正。

- [ ] 保留 `logFileFilter == null` 时的原有行为。配置过滤器后，正文与堆栈分别处理。异常字段统一替换为固定标记 `[CONTENT FILTER FAILED]`，正常字段仍使用过滤后的结果，返回 null 时保持空内容。
- [ ] 告警只记录操作、字段类别和异常类型，禁止拼接原文、回调异常消息或包含敏感数据的堆栈。每个写入器限频，确保告警不会递归进入过滤流程。失败后继续处理后续正常日志。
- [ ] 更新 README 和配置注释，明确回调在写线程执行，不能依赖 Unity 主线程 API。过滤范围仅限该写入器的文件，Unity Console、Reporter 及其独立导出不在保护范围内。

**验收**：覆盖仅正文失败、仅堆栈失败、两者均失败、回调返回 null、未配置过滤器及恢复后成功。将不同合成标记同时放入输入和异常消息，断言所有日志分片及框架诊断均无对应原文。检查占位符、告警次数、后续写入和正常退出。

### 03 · P1 · 恢复旧项目委托兼容性

**复现已确认。** 第一轮在 [RegisterDeveloper](ZMDebugKit/Assets/ZMPackages/ZMDebuger/Runtime/LogSystem/Debuger.LogApi.cs#L20) 和 [ToJson](ZMDebugKit/Assets/ZMPackages/ZMDebuger/Runtime/ToolKit/ProtoBuffConvert.cs#L28) 上新增 `Conditional`。以下旧代码在原版可以编译，优化版无论宏是否开启都报 `CS1618`。

```csharp
using System;
using ZM.DebugerKit;

public static class LegacyBindings
{
    public static readonly Action<string, LogColor> Register = Debuger.RegisterDeveloper;
    public static readonly Action<string> Print = ProtoBuffConvert.ToJson<string>;
}
```

- [ ] 仅移除这两个公开方法上的 `[Conditional("OPEN_LOG")]`，保留签名与可委托绑定能力。内部使用 `#if OPEN_LOG` 包住注册、序列化和输出。关闭宏时不执行这些工作。开启宏但 `openLog=false` 时继续跳过 JSON 序列化。
- [ ] `Debuger.InitLog` 和所有原有公开 `Log*` 保留 `Conditional`。更新 [CompatibilityAndApiTests.cs](ZMDebugKit/Assets/ZMPackages/ZMDebuger/Tests/Editor/CompatibilityAndApiTests.cs#L80) 中要求四类入口全部带该特性的旧断言，增加真正的编译调用样例。
- [ ] 在 README 写清取舍。恢复委托绑定后，前两个方法的调用方仍会计算参数。需要避免昂贵参数构造时可在对应调用处按需加宏，普通业务调用无需修改。

**验收**：分别使用默认业务程序集和独立调用程序集编译旧样例。宏开、关各跑一次，用计数器验证关闭时 `InitLog` 和 `Log*` 参数求值为 0，另外两个方法的参数仍会求值，但不注册、不序列化。不要通过修改调用方为 lambda 来掩盖兼容性问题。

### 04 · P1 · 以实际进入构建的场景为准

[LogBuildValidator.cs](ZMDebugKit/Assets/ZMPackages/ZMDebuger/Editor/LogBuildValidator.cs#L141) 自动检查读取 `EditorBuildSettings.scenes`，可能与打包脚本传入的场景不同。复查时，多行 Prefab YAML 片段的嵌套引用匹配数为 0。部分读取失败也会返回空结果。

- [ ] 保留手动预检菜单与 `ValidateReleaseBuild(target, scenePaths, ...)`。调用方提供场景列表时准确使用。明确文档中该方法返回检查结果，CI 直接调用必须检查 `HasErrors` 并中止失败构建。
- [ ] 在 Player 构建中增加 `IProcessSceneWithReport` 或等效的实际场景检查，遍历根对象和未激活子节点，按 Reporter 组件类型识别。跳过与 Player 构建无关的回调。检查只读，不修改源场景。自动预处理不得仅凭未参与本次构建的默认场景阻断自定义构建。
- [ ] 修复离线预检的多行匹配、嵌套递归及同名脚本误认问题。优先依据真实组件类型或精确资源身份。区分“检查通过”“存在残留”“无法检查”，记录资源路径和原因。无法读取、非支持格式或解析失败时不能报告为安全。
- [ ] 继续使用 `ZM_DEBUGKIT_RELEASE_BUILD=1` 或 `ZM_RELEASE_BUILD` 显式识别正式发布。检查目标平台实际生效的 `OPEN_LOG`、场景及 `build_info`。自定义脚本额外传入宏时，在打包入口合并检查。正式发布遇到残留或无法确认时阻断并给出修复路径，普通测试构建维持告警策略。

**验收**：测试默认场景干净但实际第二场景含未激活 Reporter、默认场景残留但实际构建未包含该场景、两层嵌套 Prefab、同名无关脚本、无法读取的资源和无残留正常包。正式与普通模式分别核对结果。至少做一次使用自定义 `BuildPlayerOptions.scenes` 的集成验证。

### 05 · P1 · 修复 Reporter 跨会话与重复实例处理

[Reporter.cs](ZMDebugKit/Assets/ZMPackages/ZMDebuger/Runtime/Unity-Logs-Viewer/Reporter/Reporter.cs#L235) 的静态 `created` 只置为 true，销毁时未重置。该风险来自源码审查，需在 Unity 中复现。

- [ ] 用明确的活动实例引用管理所有权，进入新会话时通过 `SubsystemRegistration` 重置。只有当前持有者销毁时才能清空引用。重复实例退出后不得继续订阅 `sceneLoaded` 或日志回调。
- [ ] 保留原面板、手势、Prefab 和序列化字段兼容性。重复组件不得连带销毁业务对象或其子节点。兼顾关闭场景重载时已有对象的重新绑定，避免重复订阅。

**验收**：Domain Reload 开、关各连续进入播放模式两次。验证跨场景、同时存在两个实例、销毁非持有者、销毁持有者后重建。每次只保留一个有效面板，每条测试日志只记录一次。失败或退出后恢复原编辑器设置。

### 06 · P2 · 在行为稳定后拆分内部职责

先完成 01、02 的回归，再单独重构。建议保留 `LogFileWriter` 作为内部入口与写线程所有者，按下表提取清晰职责。沿用现有程序集，所有新类型保持 `internal`。

| 内部类型 | 职责 |
|---|---|
| `BoundedLogQueue` | 数量与字节上限、优先级淘汰、按序消费、丢弃计数 |
| `LogFileManifest` | 归属证据、清单读写、异常恢复及删除资格判定 |
| `LogFileRotation` | 分片命名与切换、保留策略、只清理已确认归属的关闭文件 |
| `LogEntryFormatter` | 截断、过滤、级别和正文格式化 |

保持写入顺序、单消费者、异步刷新、限时退出及资源释放语义。禁止为拆分引入新包、公开服务或新线程。保留 `UnityLogHelper` 等 Unity 脚本 GUID，移动现有文件须连同原 `.meta` 一起移动。重构前后用同一套测试和输入对照输出。

### 07 · P2 · 工程与文档收尾

- [ ] 复查时有 15 个新增 C# 或 asmdef 文件缺少配套 `.meta`。用工程指定的 Unity `2021.3.38f1c1` 导入后重新统计文件与目录元数据。保留已有 GUID，检查丢失引用和重复程序集。不要用新版 Unity 直接升级原工程。
- [ ] 交付清单覆盖第一轮和本轮必需的未跟踪源码、测试、程序集定义及其元数据，排除 Library、Temp、IDE、UserSettings、生成的工程文件和测试产物。
- [ ] 更新 README 的快速开始、过滤失败行为、历史文件保留规则、宏与委托语义、正式发布检查及 CI 调用示例。核对示例能直接编译。不要用新增手工步骤补偿内部缺陷。

## 四、最终验证与交付

**此前的验证只作基线。** Unity 2022.3.62f3c1 引用下的 Android 与编辑器脚本在两种宏状态下均编译通过，Reporter 原有 3 个未使用字段警告。Mono 独立调用写入、标签、跳转测试分别通过 11、6、4 项。以上未覆盖完整 Unity Test Runner、指定版本构建或真机。更新预期后要重新运行，不能沿用旧结果。

| 验收层次 | 本轮必须记录 |
|---|---|
| 接入与兼容 | 干净项目、旧项目覆盖升级、原 API、委托、宏开关、两字符串拼接。必填配置增量和业务改动均为 0 |
| 自动化 | 原有测试、01–05 新回归、Unity EditMode 与 PlayMode 分项结果。测试使用临时场景，恢复原场景布局和宏，不覆盖未保存的用户工作 |
| 构建 | Standalone、Android、iOS 分别记录宏开关、普通包与显式正式包的实际结果。区分脚本编译、Player 构建、Xcode 导出、原生构建与真机 |
| 真机 | 记录设备与后端，检查面板唤起、后台切换、日志洪峰、慢盘、轮转和退出。记录队列峰值、丢弃数、主线程耗时、GC 和退出耗时 |
| 差异复核 | 按 01–07 报告修改文件、对应测试、警告、未验证项及原因、可独立回退范围。不得将未运行项标为通过 |

若缺少目标版本编辑器、平台模块或设备，完成可用的替代验证，并明确剩余风险。**P0 回归失败、旧调用不能编译或正式构建检查漏检时，不得标记为可发布。**
