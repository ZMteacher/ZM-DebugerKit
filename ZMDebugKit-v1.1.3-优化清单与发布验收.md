# ZMDebugKit v1.1.3 优化清单与发布验收

本轮只收尾对象销毁、文件保护、构建结果和 Unity 交付问题。**易用性是第一验收条件。** 旧项目无需改业务代码，新项目仍然只需复制框架目录、点击「ZMLog/打开日志系统」、在启动处调用一次 `Debuger.InitLog()`。

## 执行说明

先核对 [README](README.md)、[上一轮方案](ZMDebugKit-v1.1.2-性能与稳定性收尾方案.md) 和当前工作区。复查时 HEAD 为 `e326c50`，多轮成果仍在未提交或未跟踪文件中。请从当前工作区继续，保留用户已有改动。若缺少 `LogFileManifest.cs` 或 `ReporterIncomingBuffer.cs`，先确认拿到完整源码。

- [ ] 每项先补复现测试，再做最小修改，最后记录结果。02、03 共用清单逻辑，按顺序实施。已完成的功能只做回归。
- [ ] 保留全局 `Debuger`、程序集名、原有公开签名、配置默认值、菜单、日志路径与格式。新增必填配置、日常操作和业务迁移均为 0。
- [ ] 不升级 Unity 或依赖，不重构日志体系，不引入新面板。测试使用独立临时目录、合成数据和隔离场景。不要清理用户数据、重置工作区或擅自提交。

| 编号 | 优先级 | 任务 | 验收关键点 |
|---|---|---|---|
| 01 | P1 | 文件模块失败时保护业务对象 | 外部宿主、组件及子节点仍在，修复后可重试 |
| 02 | P1 | 保护清单临时文件与备份 | 同名文件内容不变，写入中断后清单可恢复 |
| 03 | P1 | 无原生文件身份时安全清理 | 同名同内容替换文件不误删，磁盘占用有明确处理 |
| 04 | P2 | 正确传递最终构建结果 | 预检通过但构建失败时，CI 不报成功 |
| 05 | P2 | 补齐 Unity 元数据 | 新资源与目录有稳定 GUID，干净副本可导入 |
| 06 | 可选 | Reporter 汇总计入每帧预算 | 不超出回调条数，汇总不丢失、不重复 |

## 01 · 只销毁框架拥有的对象

**源码风险，待 PlayMode 复现。** [UnityLogHelper.Update](ZMDebugKit/Assets/ZMPackages/ZMDebuger/Runtime/ToolKit/UnityLogHelper.cs#L104) 发现后台写入失败后直接销毁整个 GameObject。外部调用者可以把这个公开组件挂到自己的业务对象上。

- [ ] 在 [Debuger.InitLog](ZMDebugKit/Assets/ZMPackages/ZMDebuger/Runtime/LogSystem/Debuger.cs#L61) 创建独立宿主时明确记录归属。默认按外部宿主处理，不依赖对象名称。同步失败、异步失败、重试替换统一遵守同一规则。
- [ ] 外部宿主失败时只停止本次写入、退订并释放资源，保留组件以便重试。只有确认框架创建且仍为专用宿主时才销毁整个对象。旧实例退出不得清掉新实例引用。
- [ ] 在 [PlayMode 测试](ZMDebugKit/Assets/ZMPackages/ZMDebuger/Tests/Runtime/DebugerPlayModeTests.cs) 创建带业务组件和子节点的宿主，挂载 `UnityLogHelper`，用临时普通文件充当目录触发初始化失败。等待失败处理后断言对象完整，改用有效路径重试，确认同一条日志只写一次。另测框架专用宿主失败后无残留。测试清理仅销毁本用例创建的对象。

## 02 · 清单写入和恢复只操作自己的文件

**已复现。** [LogFileManifest.Save](ZMDebugKit/Assets/ZMPackages/ZMDebuger/Runtime/ToolKit/LogFileManifest.cs#L138) 使用固定的 `.zmlog_managed_files.txt.tmp` 和 `.zmlog_managed_files.txt.bak`。预先放入同名普通文件后，启动并关闭写入器，两个文件的原内容均未保留。

- [ ] 临时文件在同目录使用唯一名称和 `FileMode.CreateNew`。创建失败时不得删除碰撞文件。备份也要确认归属，只清理本次操作明确创建且可安全移除的文件。
- [ ] 保留原子更新和恢复能力。明确替换失败、应用中断、主清单缺失时如何找到上一份有效清单。不能仅改为随机备份名却没有恢复入口。无法确认文件来源时跳过覆盖并限频提示。
- [ ] 在 [LogFileWriterTests](ZMDebugKit/Assets/ZMPackages/ZMDebuger/Tests/Editor/LogFileWriterTests.cs) 覆盖主清单有无、同名普通文件、目录冲突、写入中断和连续两次启动。逐字节核对原文件，验证清单可恢复、正常日志能继续写入。禁止按通配符删除历史临时文件。

## 03 · 文件归属不明时保留原文件

**Windows 对照与模拟分支已复现，待 Android、iOS 真机确认。** [归属校验](ZMDebugKit/Assets/ZMPackages/ZMDebuger/Runtime/ToolKit/LogFileManifest.cs#L331) 只在 Windows 获取原生文件身份。模拟无原生身份时，移走已关闭的非空日志、在原位置复制一份内容相同的新文件，再以文件上限 1 启动，新文件被删除。

- [ ] 通过内部可替换的文件身份读取方式覆盖“可获取、不可获取、读取失败”。关闭登记和删除前都核对身份。路径、时间、长度、内容指纹和清单记录不能单独证明同一文件仍在原位。
- [ ] 无法确认归属时禁止自动删除或覆盖。保留旧目录与历史文件，不静默迁移。若目标平台无法可靠删除，需限制后续磁盘增长，例如达到安全预算后暂停文件写入并限频提示，Console 和 Reporter 继续工作。记录实际策略及恢复条件，避免无限生成分片。
- [ ] 在 [轮转清理](ZMDebugKit/Assets/ZMPackages/ZMDebuger/Runtime/ToolKit/LogFileRotation.cs#L361) 中区分“身份不符”“暂时无法验证”和“已删除”。不得为凑数量继续误删其他有效日志。不要恢复主线程扫描或全量读取。
- [ ] 分别触发数量上限和过期清理，覆盖空文件、非空同内容替换、时间戳相同、清单错指、活动文件、外部写入和身份不可用。连续启动两次。正向用例须证明可可靠识别的受管文件仍按策略清理。

## 04 · 让 CI 看见最终构建失败

[BuildPlayerWithValidation](ZMDebugKit/Assets/ZMPackages/ZMDebuger/Editor/LogBuildValidator.cs#L269) 完成预检后返回 `BuildReport`。保留这套公开返回行为，优先完善 README 中的 CI 调用示例和项目已有打包入口。

- [ ] 同一份 `BuildPlayerOptions` 用于预检与构建，保留场景列表、目标平台及额外宏检查。只有报告存在且 `summary.result == BuildResult.Succeeded` 才报告成功。失败、取消、未知、无报告及异常分别记录，并向 CI 传递非成功状态。
- [ ] 在 [构建测试](ZMDebugKit/Assets/ZMPackages/ZMDebuger/Tests/Editor/LogEditorAndBuildValidatorTests.cs) 覆盖预检失败、预检通过但最终失败、取消及成功。实际运行自定义场景列表构建，验证显式正式包遇到 `OPEN_LOG`、未激活或嵌套 Reporter、构建机信息残留会阻断。普通测试包继续允许开日志。

## 05 · 补齐资源与发布清单

- [ ] 使用项目指定 Unity `2021.3.38f1c1` 导入并复查。此前缺少 17 个 C#、4 个 asmdef、3 个测试相关目录的 `.meta`，共 24 项。按最新工作区重新统计，保留已有 GUID，检查重复 GUID、Missing Script 和程序集引用。
- [ ] 在干净副本验证目录复制接入及旧项目覆盖升级。交付清单必须包含新增源码、程序集、测试和对应元数据。排除 Library、Temp、IDE、UserSettings 与生成产物。未安装指定版本时不要用新版编辑器直接升级原工程。

## 06 · 可选的 Reporter 帧预算修正

[ReporterIncomingBuffer.DrainForFrame](ZMDebugKit/Assets/ZMPackages/ZMDebuger/Runtime/ToolKit/ReporterIncomingBuffer.cs#L143) 在消费满 64 条后还可能追加 1 条丢弃汇总。建议预算耗尽时延迟到下一帧，不提前清空统计。即使普通队列已空，下一帧仍能发出汇总。

- [ ] 更新 [ReporterBufferTests](ZMDebugKit/Assets/ZMPackages/ZMDebuger/Tests/Editor/ReporterBufferTests.cs)，统计实际回调次数。10 万条瞬时输入时，默认待处理峰值不超过 2,048 条及 2 MiB 估算上限，每帧含汇总不超过 64 次。核对实际消费数加丢弃数等于输入数，汇总另计。2 ms 是消费预算，单条回调实际耗时需另测。

## 发布前验收

以下为上一轮参考数据，**本轮必须重测**。不同设备的耗时不能直接横向判定通过或失败。

| 检查项 | 上轮基线 | 本轮交付证据 |
|---|---|---|
| 启动性能 | 4 个各 9,924,480 字节的近期日志，本机 Mono 预热后 10 次中位数，Start 返回 0.160 ms，后台就绪 6.671 ms，首条可读 6.835 ms | 相同条件记录中位数和最大值。无待删候选时历史内容读取 0 B，主线程不等待磁盘 |
| 自动化回归 | Mono 独立执行 33 个方法通过，Reporter 有 3 个既有未使用字段警告 | 原用例、新回归、Unity EditMode 与 PlayMode 分开报告，注明跳过项及新增警告 |
| 调用兼容 | 宏开关两种状态下旧调用和委托均可编译 | 核对双字符串顺序拼接、关闭宏后日志参数不求值、委托绑定和脱敏异常不泄漏 |
| 实际构建 | 此前仅用 Unity 2022.3 引用做脚本编译 | 分别记录指定版本 Standalone、Android IL2CPP、iOS 导出、原生构建与真机结果 |
| 真机运行 | 此前 Reporter 洪峰为隔离缓存测试 | 记录设备、持续多线程输入、主线程耗时、GC、面板操作、前后台切换、异常退出重启和磁盘增长 |

**交付格式**：逐项填写编号、完成状态、修改文件、复现与回归结果、剩余风险及回退范围。无法运行的验证写明具体原因和替代检查。仍有业务对象误销毁、无关文件误删、旧调用编译失败或正式构建误报成功时，不建议发布。完成收尾后冻结核心 API，后续产品功能单独立项。
