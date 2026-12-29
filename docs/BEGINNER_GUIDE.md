# ZMDebugKit 新手使用教程（从 0 到 1 上手）

第一次接触 ZMDebugKit？不用背 API，跟着下面 **7 个循序渐进的步骤**，10 分钟就能完全掌握开发、真机调试、微信小游戏适配和正式上线全流程。

---

## 第 1 步：通过 Package Manager 安装并跑通 Demo

### 1.1 通过 Unity Package Manager 安装（推荐）
打开 Unity 顶部菜单 **`Window -> Package Manager`**，点击左上角 **`+`** 号，任选以下 3 种方式之一即可：

- **Git URL 安装（最省心）**：选 **`Add package from git URL...`**，输入：
  ```text
  https://github.com/ZMteacher/ZM-DebugerKit.git?path=ZMDebugKit/Assets/ZMPackages/ZMDebuger
  ```
- **离线 `.tgz` 包安装（内网/无网络推荐）**：选 **`Add package from tarball...`**，选择 `com.zm.debugkit-1.6.0.tgz`。
- **本地磁盘安装**：克隆仓库后选 **`Add package from disk...`**，选择 `ZMDebugKit/Assets/ZMPackages/ZMDebuger/package.json`。

> **提示**：框架完全零第三方 DLL 与外部包依赖，直接安装即可使用，不会与宿主项目的 `Newtonsoft.Json` 等插件冲突。

### 1.2 开启日志系统宏
在 Unity 顶部菜单栏点击：

```text
ZM -> DebugKit -> 打开日志系统
```

这会自动为 **Windows/macOS (Standalone)、Android、iOS** 添加 `OPEN_LOG` 编译宏（如果做 **WebGL / 微信小游戏**，见第 6 步补充加宏）。

### 1.3 导入并运行官方体验场景（强烈建议！）
- 如果通过 **UPM** 安装：在 `Window -> Package Manager` 中选中 **ZMDebugKit** → 展开 **Samples** → 点击 **Experience Demo (F01-F08) -> Import**，然后打开导入到 `Assets/Samples/ZMDebugKit/<版本>/ExperienceDemo/Demo.unity` 的场景点击运行。
- 如果直接打开本仓库自带的 `ZMDebugKit` 演示工程：直接打开 `Assets/Samples/ZMDebugKit/ExperienceDemo/Demo.unity` 点击运行即可。

点击运行后，你可以直接点左上角的 **`+ 模拟触发日志`** 和 **`演示菜单`**，亲自感受：
- 右上角可拖拽的 **FPS 悬浮胶囊**（点击展开/收起底部磨砂调试面板）；
- 按键盘 **`F12`** 快速开关面板；
- 体验「日志 / 性能 / 快照 / 文件 / 监视 / 模块 / 设置」7 个页签。

---

## 第 2 步：零代码一键挂载（或写下第一段初始化代码）

### 方式 A（最简单 · 调试中心统一配置 + 零代码启动）
1. 点击 Unity 顶部菜单 **`ZM/DebugKit/调试工具中心`**，配置多环境预设（默认**按构建环境自动匹配**：编辑器自动用「开发预设」，真机 `Development Build` 自动用「测试预设」，正式包自动用「正式预设」），以及字号、字体、摇一摇、隐藏悬浮球、内置脱敏和钉钉 Webhook，点击右下角 **保存配置**。
2. 任选一种方式完成启动（二选一）：
   - **免挂组件自动启动**：直接在调试工具中心「基础与预设」勾选 **`免挂 LogSystem 自动初始化`**，连场景物体都无需创建；或
   - **挂载引导组件**：在首个启动场景新建空物体 → **Add Component → `ZMDebugKit/LogSystem (零代码启动引导器)`**（默认 `FollowControlCenter`，启动即读取调试中心配置，Inspector 中实时展示各环境命中摘要）。
3. 直接点 Play 即可在业务代码里随处调用 `Debuger.Log(...)`！

### 方式 B（代码手动初始化）
如果你习惯在自己的游戏启动管理器（比如 `GameLauncher.cs` 的 `Awake()`）里用代码初始化：

```csharp
using UnityEngine;
using ZM.DebugerKit;

public sealed class GameLauncher : MonoBehaviour
{
    private void Awake()
    {
        // 最简方式：不传参，直接读取「ZM/DebugKit/调试工具中心」的配置（或安全默认值）
        Debuger.InitLog();

        // 推荐方式：显式开启现代自研磨砂调试面板 + 异常快照
        // Debuger.InitLog(new LogConfig
        // {
        //     openLog = true,
        //     logSave = true,
        //     showFPS = true,
        //     enableExceptionSnapshots = true,
        //     panelMode = DebugPanelMode.ModernViewer
        // });

        Debuger.Log("游戏启动完成");
        Debuger.LogWarning("检测到测试环境");
        Debuger.LogError("示例错误日志");
    }
}
```

### 常用彩色日志与多人协作
```csharp
// 1. 直接打印彩色日志（在 Unity Console 高亮显示，一眼定位）
Debuger.LogGreen("资源加载成功");
Debuger.LogYellow("当前网络波动");
Debuger.LogCyan("收到登录回包");
Debuger.LogRed("状态机异常");

// 2. 多人协作：给颜色绑定你的名字，后面打该颜色会自动带上 [你的名字]
Debuger.RegisterDeveloper("铸梦", LogColor.Cyan);
Debuger.LogCyan("背包数据刷新完成"); // 输出包含 [铸梦]
```

> **新手第 1 个常见坑：多参数是“直接拼接”，不是 `string.Format`！**
> - 正确写法：`Debuger.Log("玩家登录成功 uid=", uid, ", level=", lv);` → 输出 `玩家登录成功 uid=1001, level=12`
> - 错误写法：`Debuger.Log("玩家 {0} 登录", uid);` → 会原样输出 `玩家 {0} 登录1001`！
> - 如果习惯插值语法，直接写 `Debuger.Log($"玩家 {uid} 登录");` 即可（注意：因为 `Debuger.Log` 带 `[Conditional("OPEN_LOG")]`，正式包关闭 `OPEN_LOG` 宏后，`$""` 插值拼接也会被编译器整体剔除，不会产生 GC！）。

> **爽点体验**：在 Unity Console 里**双击任意一条 `Debuger.Log` 输出**，框架会自动跳过 `Debuger` 内部封装文件，直接把 IDE 光标精准定位到你写业务日志的那一行！

---

## 第 3 步：学会用「调试工具中心」，告别反复改代码

点击 Unity 顶部菜单：

```text
ZM -> DebugKit -> 调试工具中心
```

这是一个专门为新手和主程设计的可视化面板，不需要背配置项名字：

1. **三套内置预设一键切换**：
   - **Development（开发预设）**：`Trace` 全开日志、落盘、兼容旧面板（也可以手动改成 `ModernViewer`）。
   - **Testing（提测预设，推荐给测试包用）**：`Debug` 起步、开启重复错误汇总、开启异常现场快照、自动启用现代自研面板 `ModernViewer` + 性能浮层。
   - **Release（正式预设）**：关闭日志、关闭落盘、关闭面板（配合正式包移除 `OPEN_LOG` 宏实现双保险）。
2. **保存配置**：点击右下角 **保存配置** 会生成 `Assets/Resources/ZMDebugKitRuntimeSettings.asset`。之后代码里只需写一句无参 `Debuger.InitLog()` 就会自动加载它！
   - 注意优先级：**代码显式传入 `new LogConfig { ... }`** > **配置中心资产 `ZMDebugKitRuntimeSettings`** > **框架内置默认值**。
3. **只读历史日志浏览器**：在「文件与历史」页可以直接预览本机生成的 `.log` 文件尾部内容、过滤文件名并一键复制片段，不用切出 Unity 翻文件夹。

---

## 第 4 步：掌握日常开发最实用的 5 个进阶功能

### 招式 1：按业务模块打日志（查问题效率翻倍）
不要把所有日志混成一团！给每个系统建一个 `static readonly ModuleLogger`：

```csharp
using ZM.DebugerKit;

public class BattleManager
{
    // 轻量值类型结构体，可安全声明为 static readonly（即使在 InitLog 之前初始化也安全）
    private static readonly ModuleLogger Log = Debuger.GetLogger("Battle");

    public void StartWave(int wave)
    {
        Log.Info("开始波次 wave=", wave);
        Log.Warning("怪物数量接近上限");
        Log.Error("找不到怪物配置表 id=", 999);
    }
}
```
运行后，你可以在调试面板顶部直接按模块筛选，或用代码一键静音某个太吵的模块：
```csharp
Debuger.SetModuleEnabled("Audio", false);                  // 关闭 Audio 模块日志
Debuger.SetModuleLogLevel("Network", LogLevel.Warning);    // Network 模块只看 Warning 及以上
```

### 招式 2：在 `Update` / 高频回调里防刷屏
绝对不要在 `Update()` 里直接写 `Debuger.Log(...)`！改用 F03 限频接口：

```csharp
void Update()
{
    // 只打印 1 次（按代码文件+行号自动识别）
    Debuger.LogOnce("进入战斗主循环");

    // 每 2 秒最多打印 1 次（下一次输出时会自动附带 "(期间抑制 XX 条)"）
    Debuger.LogInterval(2f, "同步角色位置中...", LogLevel.Debug, "Battle");

    // 本次会话最多打印 5 次，超过自动静音
    Debuger.LogLimited(5, "收到非法协议包", LogLevel.Warning, "Network");
}
```
如果在循环或工具方法里同一个代码行会处理不同 ID，用 `*ByKey` 版本即可：`Debuger.LogOnceByKey("missing_cfg_" + itemId, "缺少配置 " + itemId, LogLevel.Warning);`

### 招式 3：一行代码定位哪段逻辑卡顿（`Debuger.Measure`）
怀疑某个加载/战斗逻辑拖慢帧率？用 `using` 包住它：

```csharp
// 超过 16ms 自动打印 Warning，且无论超不超时都会自动计入「性能页 -> 慢调用排行 (P95)」
using (Debuger.Measure("Battle.SpawnWave", thresholdMs: 16f))
{
    SpawnAllEnemies();
}
```
- 传 `thresholdMs = -1f`（默认）：每次结束都会打印 `Info` 耗时；
- 传 `thresholdMs >= 0f`：平时静默统计，只有超阈值才打印 `Warning` 提醒你！

### 招式 4：不刷屏，实时盯业务数值（`Debuger.Watch`）
想看血量、金币、当前状态机状态、在线人数？注册成监视项，到面板「监视」页看：

```csharp
private System.IDisposable mHpWatch;

private void OnEnable()
{
    // 传入 owner: this，物体销毁后框架会自动清理；推荐也在 OnDisable 显式 Dispose
    mHpWatch = Debuger.Watch("玩家血量", () => playerHp, owner: this, group: "角色");
}

private void OnDisable()
{
    mHpWatch?.Dispose();
}
```
> 只有当你打开面板切到「监视」页时才会按 4 Hz 采样；平时完全不执行 getter，零额外性能开销！

### 招式 5：给业务系统做一个专属调试页（`IDebugModule`）
实现 `IDebugModule` 接口即可在面板「模块」页拥有自己分组清晰的只读仪表盘（无需写任何 UI 代码，完整示例见 `Assets/ZMPackages/ZMDebuger/Samples/Scripts/BattleDebugModule.cs`）：

```csharp
public sealed class ShopDebugModule : IDebugModule
{
    public string Id => "game.shop";
    public string Title => "商城状态";

    public void CollectViewData(DebugModuleViewBuilder builder)
    {
        builder.Summary("正常营业")
            .Section("商品缓存")
            .Row("已加载商品数", 128, DebugValueTone.Info)
            .Row("最近拉取延迟", "45 ms", DebugValueTone.Success);
    }
}

// 注册：var handle = Debuger.RegisterModule(new ShopDebugModule(), owner: this);
```

---

## 第 5 步：手机真机（Android / iOS）调试与发日志给研发

### 5.1 唤出与隐藏面板
- **右上角 FPS 悬浮胶囊**：点击展开/收起主面板，长按拖拽可挪到任意角落（防挡游戏按钮）。
- **摇一摇 / 三指长按**：真机上轻轻摇一摇手机（或三指同时长按屏幕）即可一键开关面板。
- **零遮挡纯净模式**：觉得右上角悬浮球也挡画面？在面板「设置」页把 **右上角悬浮球** 设为 **关**（或配置 `hideFloatingFpsCapsule = true`），收起后屏幕 0 遮挡、0 DrawCall，需要时摇一摇或三指长按即可唤出！

### 5.2 用「无头压测」测真实低端机性能
1. 打开主面板 → 切到 **性能** 页 → 点击 **开始录 60s** 或 **开始录 360s**（也可点 **手动录帧** 自由起止）。
2. 面板和悬浮球会自动全部隐身（0 调试 UI 干扰），此时正常游玩录制时长（或摇一摇/三指长按/`F12` 提前结束）。
3. 结束后自动弹出体检卡片：均帧、1% Low、P50/P95/P99、卡顿帧数、内存变化、纯游戏 Batches、慢调用排行一清二楚。

### 5.3 真机把 `.log` 分享到钉钉 / 微信
- **Android 必做一步**：打包前在 Unity 顶部菜单点击 **`ZM -> DebugKit -> 配置 Android 日志分享 (一键生成 FileProvider)`**。框架会无损合并内置零 AndroidX 依赖的 `ZMDebugKitFileProvider` 到 `Assets/Plugins/Android/AndroidManifest.xml`。
- **iOS**：无需额外配置，内置原生 `UIActivityViewController` 桥接开箱即用。
- **真机操作**：打开面板 → **文件** 页 → 点选任意一条日志文件 → 点击 **分析/分享**，选择钉钉或微信即可发送脱敏后的日志或完整 `.log` 附件。

### 5.4 一键直推钉钉研发群（推荐给 QA 测试包）
在钉钉群添加一个自定义机器人（安全设置选「加签」拿到 `SEC...` 密钥），在 `InitLog` 里填入：

```csharp
Debuger.InitLog(new LogConfig
{
    panelMode = DebugPanelMode.ModernViewer,
    dingTalkWebhookUrl = "https://oapi.dingtalk.com/robot/send?access_token=你的Token",
    dingTalkSecret = "SEC你的加签密钥",
    // 强烈建议配置脱敏函数，外发前自动抹掉密码/Token/手机号
    snapshotAndExportFilter = text => System.Text.RegularExpressions.Regex.Replace(
        text, @"(token|password)=[^&\s]+", "$1=***", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
});
```
之后测试人员在「文件」页或「性能压测报告」里点一下 **推钉钉**，研发群立刻收到结构化 Markdown 排查卡片！

---

## 第 6 步：WebGL 与微信小游戏打包专篇

1. **添加宏**：切换到 `WebGL` 平台，在 `Project Settings -> Player -> Scripting Define Symbols` 中确认加入 `OPEN_LOG`（测试包开启，上线包移除）。
2. **中文字体（可选）**：
   - 如果不传 `cfg.viewerFont`，WebGL/微信小游戏会自动切换为清晰英文 UI，绝不出现 `□□□` 方块字。
   - 如果希望界面依然显示中文，准备一个轻量中文字体并赋给 `cfg.viewerFont`：
     ```csharp
     Debuger.InitLog(new LogConfig
     {
         panelMode = DebugPanelMode.ModernViewer,
         viewerFont = myEmbeddedChineseFont
     });
     ```
3. **日志导出差异**：
   - WebGL/微信小游戏自动关闭后台写盘，切为内存工作台（0 线程异常、0 卡死）。
   - 在「文件」页点导出：**WebGL 浏览器**会自动下载 `.log`/`.json` 到电脑；**微信小游戏**会自动调用 `wx.setClipboardData` 复制到手机剪贴板（也可配置 `cfg.fileShareHandler` 走你们自己的文件上传接口）。
4. **微信小游戏钉钉推送**：若要在真机微信小游戏里用「推钉钉」，请到微信小程序后台「开发管理 → 服务器域名 → `request` 合法域名」添加 `https://oapi.dingtalk.com`。

---

## 第 7 步：上线前 30 秒发布检查清单

正式发商店/提审包之前，务必按这 3 步收尾：

1. 在 Unity 菜单点击 **`ZM -> DebugKit -> 关闭日志系统`**（如果使用 WebGL，同步检查移除 WebGL 平台的 `OPEN_LOG` 宏），并按 `Ctrl+S` 保存修改过的场景。
2. 如使用了「调试工具中心」，切换为 **Release** 预设并保存。
3. 点击菜单 **`ZM -> DebugKit -> 检查发布构建配置`**，确认 Console 输出 **检查通过（无错误、无残留）**。
   - 使用 CI 自动打包时，直接设置环境变量 `ZM_DEBUGKIT_RELEASE_BUILD=1` 或调用 `LogBuildValidator.BuildPlayerWithValidation(options, explicitReleaseOverride: true)`，任何日志残留都会自动拦截，彻底杜绝上线事故！

---

## 新手最常踩的 8 个坑（速查）

| 现象 | 原因 | 一秒解决 |
| :--- | :--- | :--- |
| 写了 `Debuger.Log` 但 Console 没反应 | 没开 `OPEN_LOG` 宏，或没调用 `Debuger.InitLog()` | 点 `ZM/DebugKit/打开日志系统`（WebGL 手动加 `OPEN_LOG`），并确保启动先调 `InitLog` |
| 日志打印出 `{0}` 原文 | `Debuger.Log(string, params object[])` 是直接拼接不是 `string.Format` | 改为 `Debuger.Log("id=", id)` 或 `Debuger.Log($"id={id}")` |
| 正式包不需要运行时面板或悬浮球 | 默认 `panelMode = DebugPanelMode.ModernViewer` | 初始化或配置中心改为 `DebugPanelMode.Disabled`（正式发布同步移除 `OPEN_LOG` 宏） |
| 右上角 FPS 悬浮球找不到了 | 开启了纯净隐藏模式，或悬浮球开关被关了 | 摇一摇手机 / 三指长按 / 按 `F12` 唤出主面板 →「设置」页打开「右上角悬浮球」 |
| Android 点分享只能发文字发不了 `.log` 文件 | 没注入 `FileProvider` 清单 | 点击 `ZM/DebugKit/配置 Android 日志分享 (一键生成 FileProvider)` 后重新打 APK |
| `logFileFilter` 脱敏回调里调用 `Application.productName` 崩溃或输出 `[CONTENT FILTER FAILED]` | `logFileFilter` 在后台写入线程执行，不能碰 Unity 主线程 API | 脱敏回调只做纯 C# 字符串/正则处理，勿调用任何 UnityEngine API |
| 关闭 `OPEN_LOG` 宏后 `Debuger.Watch` 里的高开销 lambda 仍有创建开销 | 返回值 API（`Watch`/`Measure`/`RegisterModule`）不能标 `[Conditional]` | 高频或构造昂贵的实参外包一层 `#if OPEN_LOG ... #endif` |
| ProtoBuf 协议想看结构但手写拼字段太累 | 没用内置协议转 JSON 工具 | 直接调 `ProtoBuffConvert.ToJson(resp)`，关宏时自动跳过序列化 |
