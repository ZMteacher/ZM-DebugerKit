# ZMDebugKit B站商业发布片 · 制作与运营全案（路线 A：OBS 真录屏 + Remotion AI 自动化渲染）

本目录是一套可直接运行的 **Remotion + AI 配音/字幕 + 实机录屏插槽** 视频生产工程：
- **不录屏也能直接出片**：所有镜头内置高保真动效演示，先跑通配音、字幕、动效和 1080p 60fps 成片预览；
- **放入真机/Unity 录屏即刻升级为商业实拍大片**：按下方清单用 OBS 录 6 段 10~20 秒短片放进 `promo-video/public/clips/`，一条命令即可自动合成带暗色边框、缩放聚焦、高能角标、AI 语音和精准字幕的最终 B 站投稿视频，同时支持一键导出 1920×1080 高清封面图！

---

## 一、快速上手命令（在 `promo-video/` 目录执行）

```powershell
# 1. 安装依赖（首次）
npm install

# 2. 用你自己的声音克隆配音（路线 2 · Fish Audio 云端 3 分钟极速版，推荐！）
#    复制 .env.example 为 .env.local，填入 Fish Audio 的 FISH_API_KEY 与 FISH_VOICE_ID
npm run tts:fish

#    （也可切免费微软音色：npm run tts:edge；或后续用本地 GPU F5-TTS：npm run tts:clone）

# 3. 同步你放入 public/clips/ 的实机录屏清单
npm run sync-clips

# 4. 打开可视化预览器（浏览器实时看动画、调镜头、听配音）
npm run studio

# 5. 一键导出 B 站 1080p 60fps 正片 + 1920×1080 高清封面
npm run render:all
```

输出文件位置：
- 正片：`promo-video/out/ZMDebugKit-Bilibili-1080p60.mp4`
- 封面：`promo-video/out/ZMDebugKit-Bilibili-Cover.png`

---

## 二、OBS 实机录屏清单（共 6 段，总耗时约 15 分钟）

> **OBS 推荐参数**：分辨率 `1920×1080`、帧率 `60 fps`、格式 `MP4 (H.264)`、码率 `8000~12000 Kbps`、关闭麦克风（配音由 AI 或后期统一替换）。Unity Editor 建议使用 **Dark 主题**。

| 序号 | 放进 `public/clips/` 的文件名 | 建议时长 | 录制画面与操作步骤 |
| :---: | :--- | :---: | :--- |
| 1 | `01_control_center.mp4` | 15~20s | Unity 中打开 `ZM/DebugKit/调试工具中心`，依次点选「开发预设 / 测试预设 / 正式预设」展示下方**差异对比条**，切到「文件与历史」点选一条 `.log` 展示右侧末尾预览，最后双击 Console 里的“资源加载完成”展示**精准跳到业务脚本第 53 行**。 |
| 2 | `02_modern_viewer_hud.mp4` | 15~20s | 运行 `Demo.unity`，点击右上角悬浮 FPS 胶囊打开 `ModernViewer` 磨砂玻璃面板，切换「日志 / 模块 / 监视」页签，点一下 `A+` 缩放字号、点选模块筛选，最后切到「纯净隐藏模式」展示 0 遮挡并用 `F12` 唤出。 |
| 3 | `03_headless_benchmark.mp4` | 15~18s | 在 `ModernViewer` 的「性能」页点击 **开始录 60s（或演示短录）**，展示全部调试 UI 自动彻底隐藏进入 0 DrawCall 静默采样，提前按 `F12` 结束并弹出包含 **平均 FPS / 1% Low / P95 / P99 / 纯游戏 Batches / Top 慢调用** 的完整压测卡片。 |
| 4 | `04_mobile_and_dingtalk.mp4` | 15~20s | 点击 Demo 的「触发合成托管异常快照」按钮，在「快照」页查看自动冻结的**异常前 100 条上下文 JSON**；如有钉钉测试群可顺带展示点击「推钉钉」后钉钉收到的 Markdown 诊断卡片截图或录屏。 |
| 5 | `05_ai_skill_diagnose.mp4` | 15~20s | 在 Cursor / Claude / Antigravity 中展示仓库的 `AGENTS.md` 与 `.agents/skills/zmdebugkit*`，把导出的异常快照 `.json` 丢给 AI，录下 AI 自动分析根因并给出修复代码的瞬间。 |
| 6 | `06_upm_quickstart.mp4` | 15~20s | 打开 `Window -> Package Manager -> + -> Add package from git URL...`，粘贴 Git URL 完成安装，展示空物体添加 `LogSystem` 一键下拉选预设或导入 Samples 里的 `Experience Demo` 直接 Play 跑通。 |

> 提示：你不需要 6 段全部录完才渲染——**先录哪几段就放哪几段**，没放 MP4 的镜头会自动显示内置商业级动画演示，放入后运行 `npm run sync-clips` 就会无缝切换成你的真实录屏！

---

## 三、完整分镜与口播逐字稿（与 `src/scriptData.ts` 1:1 同步）

1. **S01｜痛点开场（约 17s）**  
   “做 Unity 游戏开发，你是不是也踩过这些坑？正式包忘删 Debug.Log，满屏字符串拼接狂产 GC 掉帧；测试机出 Bug 没带数据线，日志根本抓不出来；一上微信小游戏，开源日志插件直接多线程报错，满屏方块字？今天把我打磨多年的商业级日志与调试框架 ZMDebugKit 彻底开源，零依赖、全平台通吃！”
2. **S02｜核心对比与零开销（约 18s）**  
   “为什么别再用原生 Debug.Log？ZMDebugKit 全系列打印方法带 Conditional 编译期宏剔除，正式包关掉 OPEN_LOG 后，连参数求值和字符串拼接都被编译器整行抹除，真正零 CPU、零 GC！同时启动主线程零磁盘 I/O，双优先级有界队列优先保 Error 防 OOM，且核心程序集零外部包依赖。”
3. **S03｜可视化调试工具中心 + 双击跳转（约 19s）**  
   “编辑器内自带商业级调试工具中心：开发、测试、正式三套预设先看差异预览再确认应用，绝不静默改场景；文件与历史页支持 V3 归属确权防误删与末尾只读预览；最爽的是双击 Console 日志，自动跳过框架内部调用栈，精准直达你的业务代码行！”
4. **S04｜磨砂 HUD 面板与 Watch 监视（约 19s）**  
   “运行时内置零外部 UI 依赖的磨砂玻璃面板 ModernViewer，单纹理合批搭配 SDF 矢量图标压低 DrawCall，自带 DPI 自适应与字号缩放。不想在 Update 里刷屏？用 Debuger.Watch 实时盯血量、状态，面板关闭时零采样开销；还能一键进入零 DrawCall 纯净隐藏模式，摇一摇或按 F12 随时唤出。”
5. **S05｜独创无头静默压测（约 19s）**  
   “低端机性能摸底最怕观察者效应——开着调试面板测不准真实帧率。ZMDebugKit 独创无头静默压测，一键隐藏全部调试 UI 纯后台录帧，结束后自动生成包含平均帧率、1% Low、P95、P99 耗时、纯游戏 Batches 以及 Debuger.Measure 慢调用排行的完整体检报告。”
6. **S06｜异常快照 + 钉钉微信闭环 + 微信小游戏（约 22s）**  
   “真机偶发崩溃只剩最后一条报错？异常快照功能自动原子冻结崩溃前 100 条日志和性能状态，30 秒同类合并。安卓零 AndroidX 依赖、iOS 原生分享直发微信和钉钉，还能通过加签 Webhook 一键推研发钉钉群！针对 WebGL 与微信小游戏内置 jslib 零依赖桥接，浏览器直下文件，小游戏自动适配剪贴板与英文字体防豆腐块。”
7. **S07｜AI 时代王牌：内置 AGENTS.md 与双 Skill（约 20s）**  
   “更硬核的是，仓库原生自带 AGENTS.md 工程规范和两个 AI Skill：开发接入 Skill 能让 Cursor、Claude、Antigravity 自动写出零 GC 的模块日志与限频代码；日志排错 Skill 只要把导出的异常快照 JSON 或压测报告扔给 AI，几秒钟就能定位卡顿和崩溃根因！”
8. **S08｜30 秒极速上手（约 20s）**  
   “接入只要 30 秒：第一步在 Package Manager 粘贴 Git URL 一键安装，也提供离线 tgz 包；第二步在菜单点击打开日志系统；第三步挂上零代码 LogSystem 预设组件，或者直接导入官方 Experience Demo 场景点 Play 体验全部八大功能，上线前还能一键跑发布红线体检。”
9. **S09｜开源号召与领取方式（约 14s）**  
   “ZMDebugKit 完整支持 Unity 2021.3、2022.3 与 Unity 6，全平台零依赖开源免费。GitHub 仓库地址和 UPM 一键安装链接我都放在了置顶评论，觉得有帮助请一键三连支持一下，评论区告诉我你还想加什么功能！”

---

## 四、B 站投稿运营打包物料

### 1. 高点击率标题池（任选 1 个）
1. **【开源免费】别再用Debug.Log了！肝了一套全平台Unity商业级日志与性能调试框架，支持微信小游戏+钉钉推送+AI排错！**（综合最强，推荐）
2. **【Unity开源】零依赖！30秒接入的商业级日志调试工具箱：真·0开销剔除 + 无头压测 + 异常前100条快照**
3. **再见Debug.Log！给Unity做了一套支持AI自动排错的开源日志框架（Win/Android/iOS/微信小游戏全通）**
4. **为了治好Unity手机抓日志和微信小游戏方块字，我开源了一套商业级调试框架 ZMDebugKit**

### 2. 视频简介模板
```text
一套面向 Unity 商业项目的全平台、零外部依赖运行时日志与性能调试工具箱 —— ZMDebugKit 正式开源！
兼容 Unity 2021.3 / 2022.3 / Unity 6，全平台支持 Windows / macOS / Android / iOS / WebGL / 微信小游戏。

🔥 核心亮点：
• 编译期 [Conditional("OPEN_LOG")] 彻底剔除，正式包真·0 CPU / 0 GC
• 主线程零磁盘 I/O 启动 + 双优先级有界队列防 OOM + V3 归属确权防误删
• 商业级可视化调试工具中心 + Console 双击精准跳业务代码行
• 极低 DrawCall 磨砂玻璃 HUD + 0-DrawCall 纯净隐藏 + 独创“无头静默压测”
• 异常前 100 条上下文自动快照 + Android(零AndroidX)/iOS 分享 + 钉钉 Webhook 推送
• WebGL / 微信小游戏内置 .jslib 零依赖桥接，自动防中文方块字
• 内置 AGENTS.md + 开发接入 Skill + 日志排错 Skill，AI 助手直接帮你写日志、查崩溃！

📦 开源地址（欢迎点个 Star 支持！）：
GitHub：https://github.com/ZMteacher/ZM-DebugerKit

⚡ Unity Package Manager 一键安装 URL：
https://github.com/ZMteacher/ZM-DebugerKit.git?path=ZMDebugKit/Assets/ZMPackages/ZMDebuger

⏱️ 章节时间轴：
00:00 痛点开场：为什么原生 Debug.Log 不够用
00:18 编译期真·零开销 & 零外部包依赖对比
00:36 商业级可视化控制中心 & Console 双击精准跳转
00:55 磨砂玻璃 HUD 面板 & Watch 实时监视
01:14 独创无头静默压测（消除观察者效应）
01:33 异常前 100 条快照 + 钉钉/微信闭环 + 微信小游戏支持
01:55 AI 时代王牌：AGENTS.md + 双 AI Skill 自动排错
02:15 30 秒 UPM 极速上手演示
02:35 开源地址与后续计划
```

### 3. 置顶评论模板
```text
📦 开源仓库地址（免费商用，欢迎 Star 收藏防走丢）：
https://github.com/ZMteacher/ZM-DebugerKit

⚡ Unity Package Manager 一键安装（Window -> Package Manager -> + -> Add package from git URL）：
https://github.com/ZMteacher/ZM-DebugerKit.git?path=ZMDebugKit/Assets/ZMPackages/ZMDebuger

💡 安装后在 Package Manager 选中 ZMDebugKit -> Samples -> Import「Experience Demo (F01-F08)」，打开 Demo 场景直接 Play 就能体验视频里的全部功能！
有 Bug 或想加的功能欢迎直接在评论区或 GitHub Issue 留言，看到都会回～
```

### 4. 分区与标签
- **推荐分区**：`科技 → 计算机技术`（或 `知识 → 野生技术协会`）
- **推荐标签**：`Unity` `游戏开发` `独立游戏` `开源项目` `C#` `性能优化` `微信小游戏` `AI编程` `编程` `工具推荐`
