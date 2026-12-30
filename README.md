# ZMDebugKit

> 面向 Unity 商业项目的全平台、零外部依赖运行时日志与性能调试工具箱。

[![Unity](https://img.shields.io/badge/Unity-2021.3%20%7C%202022.3%20%7C%20Unity%206-000000?logo=unity)](https://unity.com/)
[![Platform](https://img.shields.io/badge/Platform-Win%20%7C%20Mac%20%7C%20Android%20%7C%20iOS%20%7C%20WebGL%20%7C%20%E5%BE%AE%E4%BF%A1%E5%B0%8F%E6%B8%B8%E6%88%8F-2563eb)](#全平台兼容一览)
[![ZeroDeps](https://img.shields.io/badge/Runtime%20Dependencies-Zero-0ea5e9)](#核心优势)
[![Release](https://img.shields.io/badge/Release-Conditional%20Log%20Stripping-16a34a)](#正式上线防泄露保障)

**ZMDebugKit** 将分级分模块日志、主线程零 I/O 有界落盘、极低 DrawCall 磨砂 HUD 调试面板、无头静默性能压测、异常现场前后 100 条上下文自动快照、Android/iOS 原生分享（钉钉/微信）、钉钉群机器人 Webhook 推送、WebGL/微信小游戏零依赖桥接、以及 CI 发布红线检查整合进同一套轻量工程工具链。

[GitHub 仓库](https://github.com/ZMteacher/ZMDebugKit-Unity) · [教学课程](https://www.yxtown.com/goods/show/46?targetId=70&preview=0) · [作者主页](https://www.yxtown.com/user/38633b977fadc0db8e56483c8ee365a2cafbe96b)

---

## 文档导航地图（按你的身份直接跳转）

| 你现在想做什么 | 推荐阅读 |
| :--- | :--- |
| **第一次接触，想 5 分钟跑通并学会日常用法** | [新手使用教程](docs/BEGINNER_GUIDE.md) |
| **了解它比 `Debug.Log` 强在哪、有哪些黑科技** | [产品优势与功能全景介绍](docs/FEATURES_AND_ADVANTAGES.md) |
| **查具体方法签名、`LogConfig` 参数、菜单与 CI 接口** | [完整 API 参考手册](docs/API_REFERENCE.md) |
| **给团队落地日志分级、命名、性能与隐私规范** | [日志系统使用规范](docs/LOGGING_STANDARDS.md) |
| **让 AI 助手（Antigravity / Cursor / Claude / Copilot）写对日志、帮你分析日志** | [AI 辅助编程使用规范](docs/AI_USAGE_GUIDE.md) · [AGENTS.md](AGENTS.md) · [开发接入 Skill](.agents/skills/zmdebugkit/SKILL.md) · [日志排错 Skill](.agents/skills/zmdebugkit-log-diagnose/SKILL.md) |

---

## 核心优势

| 维度 | Unity 原生 `Debug.Log` | 传统开源日志面板 | ZMDebugKit |
| :--- | :---: | :---: | :---: |
| **正式包真正零开销**（连参数求值与拼接都剔除） | 不支持 | 仅运行时判断 | **`[Conditional("OPEN_LOG")]` 编译期彻底剔除** |
| **启动主线程零磁盘 I/O / 防 OOM** | 无落盘 | 常见主线程写盘或无限缓存 | **双优先级有界队列 + 单后台线程按字节轮转与懒清理** |
| **低端机 HUD 渲染开销** | 无面板 | 常暴涨 100~200+ DrawCall | **单纹理贴图合批 + SDF 矢量图标 + 纯净 0-DrawCall 隐藏模式** |
| **消除性能监测“观察者效应”** | 无 | 开着面板测不准真帧率 | **无头静默压测录帧（自动隐藏 HUD，输出 P50/P95/P99/1% Low/纯游戏 Batches）** |
| **异常上下文还原** | 仅一条报错堆栈 | 需人工翻找 | **自动原子捕获异常前 100 条日志 + 性能快照，30 秒同类合并** |
| **移动端真机日志回传研发** | 需连数据线拉取 | 导出困难 | **Android 零 AndroidX `FileProvider` / iOS 系统分享到钉钉微信 + 钉钉 Webhook 直推** |
| **WebGL / 微信小游戏支持** | 基础控制台 | 多因多线程/IO 报错 | **内置 `.jslib` 零依赖桥接：浏览器直下文件、小游戏自动调 `wx.setClipboardData`、无字体自动切英文防方块字** |
| **防误删与隐私脱敏** | 无 | 无 | **V3 归属确权防误删 + 失败封闭脱敏（回调异常输出 `[CONTENT FILTER FAILED]` 绝不泄密）** |
| **外部包依赖** | — | 常强依赖 UGUI / TMP / AndroidX | **`ZM.DebugerKit.asmdef` 零外部包依赖，即插即用** |

> 更详细的技术原理解析与场景剧本请阅读 [产品优势与功能全景介绍](docs/FEATURES_AND_ADVANTAGES.md)。

---

## 3 分钟极速上手

### 第 1 步：通过 Unity Package Manager (UPM) 安装

推荐直接通过 **Unity Package Manager** 安装 `com.zm.debugkit`（支持以下任意一种方式）：

1. **方式 1：Git URL 一键安装（推荐 · 纯净 `upm` 分支，体积最小极速拉取）**
   打开 Unity `Window -> Package Manager` → 点击左上角 **`+`** → **`Add package from git URL...`**，填入：
   ```text
   https://github.com/ZMteacher/ZMDebugKit-Unity.git#upm
   ```
   *(如需锁定固定版本可使用 `#v1.6.0`：`https://github.com/ZMteacher/ZMDebugKit-Unity.git#v1.6.0`；也可直接在项目 `Packages/manifest.json` 的 `"dependencies"` 中添加 `"com.zm.debugkit": "https://github.com/ZMteacher/ZMDebugKit-Unity.git#upm"`)*
2. **方式 2：离线 Tarball 安装（内网/无 Git 推荐）**
   点击 **`+`** → **`Add package from tarball...`** → 选择已打包好的 `ZMDebugKit/Builds/com.zm.debugkit-1.6.0.tgz`（仓库维护者随时可通过 `scripts/pack_upm.ps1` 重新生成）。
3. **方式 3：本地磁盘安装（二次开发推荐）**
   克隆仓库后点击 **`+`** → **`Add package from disk...`** → 选择 `ZMDebugKit/Packages/com.zm.debugkit/package.json`。

> 零第三方托管 DLL 依赖、零外部 UPM 包依赖，直接安装即可编译运行，绝不与宿主项目的 `Newtonsoft.Json` 或其他插件发生冲突。
> **AI 规范开箱自动生效**：首次导入或升级 UPM 包时，框架会自动将 `AGENTS.md` 受管区块与双 AI Skills（`.agents/skills/zmdebugkit*`）**无损合并/注入**到你的工程根目录（不覆盖你原有的 `AGENTS.md`，Jenkins `-batchmode` 自动跳过；也可在 `ZM/DebugKit/调试工具中心` 一键重同步或无损卸载）。
> 若旧项目希望直接放入 `Assets` 目录，也可以直接将 `ZMDebugKit/Packages/com.zm.debugkit` 复制到项目 `Packages/` 或 `Assets/` 下。

### 第 2 步：开启日志系统

- **桌面 / Android / iOS**：点击 Unity 顶部菜单 **`ZM/DebugKit/打开日志系统`**（自动为 Standalone / Android / iOS 添加 `OPEN_LOG` 宏），或直接打开可视化配置中心 **`ZM/DebugKit/调试工具中心`** 一键切换 `Development / Testing / Release` 预设。
- **WebGL / 微信小游戏**：切换到 WebGL 平台后，在 `Project Settings -> Player -> Scripting Define Symbols` 中添加 `OPEN_LOG`（或在自定义构建脚本中调用 `ScriptingDefineSymbols.AddScriptingDefineSymbol(BuildTargetGroup.WebGL, "OPEN_LOG")`）。

> **一键导入官方交互体验场景**：在 `Window -> Package Manager` 选中 **ZMDebugKit** → 展开 **Samples** → 点击 **Experience Demo (F01-F08) -> Import**，打开导入后的 `Demo.unity` 点击 Play 即可直观体验全部功能。

### 第 3 步：调试中心统一配置（单一配置源）+ 零代码启动

- **推荐方式 A（调试工具中心 + 零代码引导）**：
  1. 点击菜单 **`ZM/DebugKit/调试工具中心`**，统一配置各环境预设、字号、字体、手势、内置敏感词脱敏与钉钉 Webhook 并点「保存配置」（默认**按构建环境自动匹配预设**：Unity 编辑器命中 **开发预设**，真机提测包 `Development Build` 命中 **测试预设**，正式包命中 **正式预设**）。
  2. **二选一自动启动**：
     - 在调试工具中心勾选 **「免挂 LogSystem 自动初始化」**（连场景物体都不用挂）；或
     - 在首个启动场景挂载极简启动引导器 **`ZMDebugKit/LogSystem (零代码启动引导器)`**（默认 `FollowControlCenter`，直接读取调试工具中心资产并按环境生效，不再与调试中心重复配置）。
- **方式 B（代码初始化）**：在你的启动脚本 `Awake()` 中调用 `Debuger.InitLog()`（无参自动读取调试中心按环境匹配的预设）或显式传入 `Debuger.InitLog(new LogConfig { ... })`：

```csharp
using UnityEngine;
using ZM.DebugerKit;

public sealed class GameLauncher : MonoBehaviour
{
    private static readonly ModuleLogger NetLog = Debuger.GetLogger("Network");

    private void Awake()
    {
        // 极简初始化：不传参时自动优先读取「调试工具中心」保存的配置资产，否则用内置安全默认值
        Debuger.InitLog(new LogConfig
        {
            openLog = true,
            logSave = true,
            showFPS = true,
            enableExceptionSnapshots = true,
            panelMode = DebugPanelMode.ModernViewer // 推荐使用现代磨砂自研面板
        });

        Debuger.Log("游戏启动完成");
        Debuger.LogGreen("资源初始化成功");
        NetLog.Info("连接网关成功, rtt=", 32, "ms");

        // 耗时统计（超 16ms 自动告警，全量计入 P95 慢调用排行）
        using (Debuger.Measure("GameLauncher.Init", 16f))
        {
            InitSubsystems();
        }
    }

    private void Update()
    {
        // 高频循环防刷屏：每 2 秒最多打印一次，自动汇报期间抑制条数
        Debuger.LogInterval(2f, "心跳同步中", LogLevel.Debug, "Network");
    }

    private void InitSubsystems() { }
}
```

> **重要提醒**：带 `params object[]` 的重载执行**顺序拼接**而非 `string.Format`。例如 `Debuger.Log("uid=", 1001)` 输出 `uid=1001`；不要写 `{0}` 占位符。

---

## 运行时操控方式一览

开启 `DebugPanelMode.ModernViewer` 后，可在各平台随时操控面板：

- **桌面端**：按 **`F12`** 切换主调试面板，或点击可拖拽的右上角 **FPS 胶囊**。
- **手机端（Android / iOS）**：点击/拖拽右上角 **FPS 胶囊**、**摇一摇手机**、或**三指长按屏幕**均可唤出/收起面板（纯净隐藏模式下可关闭悬浮胶囊实现 0 遮挡 + 0 DrawCall）。
- **7 大诊断页签**：`日志`（虚拟滚动/搜索/折叠/导出）· `性能`（FPS/1% Low/内存/Batches/慢调用/无头压测）· `快照`（异常前后 100 条上下文）· `文件`（本地日志预览、原生分享、钉钉直推；WebGL/小游戏自动切内存导出工作台）· `监视`（`Debuger.Watch` 4Hz 实时数据）· `模块`（`IDebugModule` 业务自定义面板）· `设置`（字号、悬浮球、摇一摇、脱敏配置来源）。

---

## 全平台兼容一览

| 平台 | 日志与调试面板 | 后台文件落盘 | 日志导出 / 分享 | 备注 |
| :--- | :---: | :---: | :---: | :--- |
| **Windows / macOS** | 完整支持 | 完整支持（Win 含句柄级归属确权） | 导出目录定位 / 剪贴板 / 钉钉 Webhook | 支持 `F12` 快捷键与 Console 双击跳转业务代码 |
| **Android** | 完整支持 | 完整支持（零主线程 I/O） | 内置零 AndroidX `ZMDebugKitFileProvider` 原生分享到钉钉/微信 + 钉钉 Webhook | 运行 `ZM/DebugKit/配置 Android 日志分享` 一键注入清单 |
| **iOS** | 完整支持 | 完整支持（零主线程 I/O） | 内置 `ZMDebugShareBridge.mm` 调起系统 `UIActivityViewController` + 钉钉 Webhook | 开箱即用，无需第三方插件 |
| **WebGL 浏览器** | 完整支持 | 自动切内存模式（单线程安全） | `.jslib` 一键下载 `.log`/`.json` + 浏览器剪贴板 | 未传 `viewerFont` 自动切英文防方块字；钉钉直推受浏览器 CORS 限制 |
| **微信小游戏** | 完整支持 | 自动切内存模式（单线程安全） | `.jslib` 自动调用 `wx.setClipboardData` + 钉钉 Webhook + `fileShareHandler` | 钉钉推送需在小程序后台配置 `https://oapi.dingtalk.com` 合法域名 |

---

## 正式上线防泄露与 Jenkins / CI 动态控制

### 1. 编辑器可视化配置（防重编译卡顿）

- 在 **`ZM/DebugKit/调试工具中心`** 中切换 **开发预设 / 测试预设 / 正式预设** 仅修改草稿视图，**不会中途触发 Unity 脚本重编译**；
- 点击右下角 **`保存配置`** 时统一落盘 `Assets/Resources/ZMDebugKitRuntimeSettings.asset` 并幂等同步 **`OPEN_LOG`** 宏（保存「正式预设」自动移除 `OPEN_LOG`，保存「开发/测试预设」自动确保开启 `OPEN_LOG`）。
- 移除 `OPEN_LOG` 后，所有 `Debuger.InitLog` 与公开 `void Log*` 调用点及实参求值将在编译期彻底消失。

### 2. Jenkins / CI 自动化打包动态开关（`ZMDebugKitBuildController`）

商业项目通常由 Jenkins / GitLab CI 统一出包，可在构建管线中通过 **C# 代码** 或 **Unity CLI `-executeMethod`** 动态切换预设与 `OPEN_LOG` 宏（全部幂等，未变化不触发多余编译）：

**方式 A：在打包脚本（`BuildPipeline.BuildPlayer` 前）用代码控制**

```csharp
using System;
using UnityEditor;
using ZM.DebugerKit;

// 1. 一键切换预设（同步写入运行时配置资产并自动开关 OPEN_LOG 宏）
ZMDebugKitBuildController.SwitchToDevelopment(BuildTargetGroup.Android);
ZMDebugKitBuildController.SwitchToTesting(BuildTargetGroup.Android);
ZMDebugKitBuildController.SwitchToRelease(BuildTargetGroup.Android);

// 2. 仅单独动态开关 OPEN_LOG 宏（targetGroup 传 null 则同步 Standalone/Android/iOS/WebGL + 当前平台）
ZMDebugKitBuildController.SetOpenLogEnabled(enabled: false, targetGroup: BuildTargetGroup.Android);

// 3. Jenkins 打包管线一站式配置（钉钉密钥建议从 CI 环境变量注入，切勿提交到代码库）
ZMDebugKitBuildController.ConfigureForJenkinsBuild(
    preset: DebugPresetKind.Testing,
    target: BuildTarget.Android,
    autoRouteByEnvironment: true,
    autoInitializeOnStartup: false,
    openLogOverride: null,
    dingTalkWebhookUrl: Environment.GetEnvironmentVariable("DINGTALK_URL"),
    dingTalkSecret: Environment.GetEnvironmentVariable("DINGTALK_SEC"));
```

**方式 B：Jenkins 命令行直接调用（无需写包装脚本）**

```bash
# 通用入口：支持命令行参数或环境变量（ZM_DEBUGKIT_PRESET / ZM_DEBUGKIT_OPEN_LOG / ZM_DEBUGKIT_TARGET / ZM_DEBUGKIT_ROUTING / ZM_DEBUGKIT_AUTO_INIT）
Unity.exe -batchmode -quit -projectPath <项目路径> \
  -executeMethod ZM.DebugerKit.ZMDebugKitBuildController.CliApplyPreset \
  -zmDebugPreset=Release -zmDebugTarget=Android

# 常用无参快捷入口（同步所有受管平台）
# -executeMethod ZM.DebugerKit.ZMDebugKitBuildController.CliSwitchToDevelopment
# -executeMethod ZM.DebugerKit.ZMDebugKitBuildController.CliSwitchToTesting
# -executeMethod ZM.DebugerKit.ZMDebugKitBuildController.CliSwitchToRelease
# -executeMethod ZM.DebugerKit.ZMDebugKitBuildController.CliEnableOpenLog
# -executeMethod ZM.DebugerKit.ZMDebugKitBuildController.CliDisableOpenLog
```

### 3. 自动只读预检与 CI 强阻断门禁

- **只读预检**：菜单 **`ZM/DebugKit/检查发布构建配置`**，以及构建钩子 `LogBuildValidator`。
- **CI 强制门禁**：设置环境变量 `ZM_DEBUGKIT_RELEASE_BUILD=1` 或定义 `ZM_RELEASE_BUILD`，或调用 `LogBuildValidator.BuildPlayerWithValidation(options, explicitReleaseOverride: true)`，一旦检测到 `OPEN_LOG` 未关、场景残留运行时调试面板（`ZMDebugViewer` / `PerformanceOverlay`）、正式档案仍开调试开关或 `build_info` 敏感信息立即阻断出包。

---

## 工程目录结构

```text
ZMDebugerToolkit/
├─ README.md                                 # 仓库总览门户（本文件）
├─ AGENTS.md                                 # AI 编码代理全局项目规则（Antigravity/Codex/Cursor 通用）
├─ .agents/skills/
│  ├─ zmdebugkit/                            # Skill：ZMDebugKit 接入、开发、配置与发布流程
│  └─ zmdebugkit-log-diagnose/               # Skill：基于导出日志、异常快照与压测报告智能排错
├─ docs/
│  ├─ FEATURES_AND_ADVANTAGES.md             # 产品优势、横向对比与功能全景
│  ├─ BEGINNER_GUIDE.md                      # 零基础保姆级新手使用教程
│  ├─ API_REFERENCE.md                       # 全量公开 API、LogConfig、菜单与 CI 参考手册
│  ├─ LOGGING_STANDARDS.md                   # 团队日志分级、命名、性能与脱敏工程规范
│  └─ AI_USAGE_GUIDE.md                      # AI 辅助编程使用规范与 Prompt 模板库
├─ scripts/
│  ├─ pack_upm.ps1                           # CLI 一键校验并导出标准 UPM .tgz 安装包
│  └─ sync_upm_branch.ps1                    # 一键从 Packages/com.zm.debugkit 同步发布纯净 upm 分支
└─ ZMDebugKit/
   ├─ Assets/Samples/ZMDebugKit/             # 本仓库本地演示工程的 Demo.unity 副本
   ├─ Assets/Tests/                          # 本仓库开发回归用的 EditMode 与 PlayMode 自动化测试（不随 UPM 包分发）
   └─ Packages/com.zm.debugkit/              # 标准原生嵌入式 UPM 包根目录 (com.zm.debugkit)
      ├─ package.json / CHANGELOG.md / LICENSE.md / README.md
      ├─ AI~/                                # UPM 隐藏 AI 规则与双 Skills 模板（导入宿主工程时无损自动注入）
      ├─ Documentation~/                     # UPM 隐藏文档入口
      ├─ Samples~/ExperienceDemo/            # UPM 标准隐藏示例（Package Manager 一键 Import）
      ├─ Editor/                             # 菜单、配置中心(F01)、Console 跳转、Android 分享配置、发布校验
      └─ Runtime/
         ├─ ZM.DebugerKit.asmdef             # 零外部依赖运行时程序集
         ├─ LogSystem/                       # Debuger、LogSystem 零代码启动引导器、统一运行时配置资产、LogConfig、事件总线、F02/F03
         ├─ Diagnostics/                     # 作用域计时(F04)、性能监控中心与无头压测(F05)
         ├─ Snapshots/                       # 异常现场前后上下文快照(F06)
         ├─ Export/                          # 异步可取消脱敏导出、原生分享、钉钉 Webhook
         ├─ Presentation/                    # 磨砂深色视觉体系、SDF 矢量图标、2-DC 合批与跨平台桥接
         ├─ Viewer/                          # 自研虚拟化低 DrawCall 调试面板(F07)
         ├─ Extensions/                      # Debuger.Watch 与 IDebugModule 扩展系统(F08)
         ├─ ToolKit/                         # 有界队列、V3 清单确权、字节轮转、FPS、零依赖 ProtoBuffConvert
         └─ Plugins/                         # Android FileProvider / iOS ShareBridge / WebGL jslib（零第三方 DLL）
```

---

## 高频排错速查

- **调用了 `Debuger.Log` 但控制台没有任何输出？**
  依次检查：① 当前目标平台是否包含 `OPEN_LOG` 宏（WebGL 需单独确认）；② 是否已调用 `Debuger.InitLog(...)`；③ `Debuger.cfg.openLog` 是否为 `true` 及当前 `minLogLevel` 是否高于该日志等级。
- **WebGL / 微信小游戏里中文变成英文或方块？**
  未传 `LogConfig.viewerFont` 时，框架会自动切为无乱码英文 UI；如需中文界面，请将项目内置中文字体（`Font`）赋给 `cfg.viewerFont`。
- **Console 双击日志没有跳转到业务代码？**
  日志重定向仅在 Unity Editor 生效，且需 Console 窗口处于焦点状态；解析失败会自动回退 Unity 默认打开逻辑。
