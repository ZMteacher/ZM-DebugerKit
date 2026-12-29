/*------------------------------------------------------------------
*
* Title: 毕业级日志系统
*
* Description: 支持本地文件写入、自定义颜色日志、FPS实时显示、手机日志运行时查看、日志代码编译剔除、ProtoBuff转Json、日志重定向
*
* Author: https://www.yxtown.com/user/38633b977fadc0db8e56483c8ee365a2cafbe96b 铸梦
*
* Date: 2023.8.13
*
* Modify:
-------------------------------------------------------------------*/
using System;
using UnityEngine;

namespace ZM.DebugerKit
{
    public class LogConfig
    {
        public const int DefaultMaxQueueCount = 10000;
        public const int DefaultMaxQueueBytes = 8 * 1024 * 1024;
        public const int DefaultMaxSingleLogBytes = 64 * 1024;
        public const long DefaultMaxFileSizeBytes = 10 * 1024 * 1024;
        public const int DefaultMaxManagedFileCount = 5;
        public const int DefaultMaxFileRetentionDays = 7;
        public const int DefaultShutdownFlushTimeoutMs = 1000;

        /// <summary>
        /// 是否打开日志系统
        /// </summary>
        public bool openLog = true;

        /// <summary>
        /// 日志前缀
        /// </summary>
        public string logHeadFix = "###";

        /// <summary>
        /// 是否显示时间
        /// </summary>
        public bool openTime = true;

        /// <summary>
        /// 显示线程id
        /// </summary>
        public bool showThreadID = true;

        /// <summary>
        /// 日志文件储存开关
        /// </summary>
        public bool logSave = true;

        /// <summary>
        /// 是否显示FPS
        /// </summary>
        public bool showFPS = true;

        /// <summary>
        /// 显示颜色名称
        /// </summary>
        public bool showColorName = true;

        /// <summary>
        /// 异步文件写入队列最大缓存条数（可选，默认 10,000 条）
        /// </summary>
        public int maxQueueCount = DefaultMaxQueueCount;

        /// <summary>
        /// 异步文件写入队列最大估算字节数（可选，默认 8 MiB，与条数上限先到者生效）
        /// </summary>
        public int maxQueueBytes = DefaultMaxQueueBytes;

        /// <summary>
        /// 单条日志写入文件前的最大估算字节数，超出将截断并附加 [TRUNCATED] 标记（可选，默认 64 KiB）
        /// </summary>
        public int maxSingleLogBytes = DefaultMaxSingleLogBytes;

        /// <summary>
        /// 单个日志文件的字节轮转阈值（可选，默认 10 MiB）
        /// </summary>
        public long maxFileSizeBytes = DefaultMaxFileSizeBytes;

        /// <summary>
        /// 最多保留的受管日志文件数，含当前正在写入的文件（可选，默认 5 个）
        /// </summary>
        public int maxManagedFileCount = DefaultMaxManagedFileCount;

        /// <summary>
        /// 受管日志文件的最长保留天数（可选，默认 7 天）
        /// </summary>
        public int maxFileRetentionDays = DefaultMaxFileRetentionDays;

        /// <summary>
        /// 退出时等待后台写入线程排空的最长时间，单位毫秒（可选，默认 1000 ms）
        /// </summary>
        public int shutdownFlushTimeoutMs = DefaultShutdownFlushTimeoutMs;

        /// <summary>
        /// 写入本地日志文件前的可选过滤/脱敏回调。
        /// 注意：该回调在后台写入线程执行，不能调用 Unity 主线程 API；
        /// 仅作用于本写入器的本地日志文件（不保护 Unity Console、运行时调试面板及其独立导出）；
        /// 回调抛异常时对应字段将替换为固定占位符 [CONTENT FILTER FAILED]，绝不回写原文。
        /// </summary>
        public Func<string, string> logFileFilter;

        /// <summary>
        /// 全局最低日志等级（可选，默认 Trace，兼容全部既有日志）。
        /// </summary>
        public LogLevel minLogLevel = LogLevel.Trace;

        /// <summary>
        /// 是否启用重复 Error/Fatal 窗口汇总（可选，默认关闭，保持原有普通日志语义）。
        /// </summary>
        public bool enableDuplicateErrorSummary = false;

        /// <summary>
        /// 重复错误汇总窗口秒数（可选，默认 5 秒）。
        /// </summary>
        public float duplicateSummaryWindowSeconds = 5f;

        /// <summary>
        /// 是否启用 F06 异常现场磁盘快照（可选，默认关闭，测试预设可启用）。
        /// </summary>
        public bool enableExceptionSnapshots = false;

        /// <summary>
        /// 异常现场快照是否包含普通 Error（可选，默认仅捕获 Exception / Assert / Fatal）。
        /// </summary>
        public bool snapshotIncludeError = false;

        /// <summary>
        /// 快照与导出使用的独立脱敏回调（可选，失败封闭，异常时替换为 [CONTENT FILTER FAILED]）。
        /// </summary>
        public Func<string, string> snapshotAndExportFilter;

        /// <summary>
        /// 运行时调试面板模式（默认 ModernViewer 自研磨砂玻璃浮窗，正式发布可设为 Disabled）。
        /// </summary>
        public DebugPanelMode panelMode = DebugPanelMode.ModernViewer;

        /// <summary>
        /// F07 自研面板与 F05 性能浮层的用户字号倍率（可选，默认 0.8 最小字号，范围 0.8~2.0；会叠加屏幕分辨率/DPI 自动适配）。
        /// </summary>
        public float viewerFontScale = 0.8f;

        /// <summary>
        /// F07/F05 运行时面板可选自定义字体（默认 null 使用系统字体；WebGL/微信小游戏若需显示中文界面可传入项目内置中文字体，未传时小游戏自动回退清晰英文界面避免缺字）。
        /// </summary>
        public Font viewerFont;

        /// <summary>
        /// 可选剪贴板复制回调（WebGL/微信小游戏可桥接 WX.SetClipboardData；默认 null 时使用 GUIUtility.systemCopyBuffer）。
        /// </summary>
        public Action<string> clipboardCopyHandler;

        /// <summary>
        /// 是否启用 F07 主面板单次抓帧真毛玻璃背景模糊（默认 false：使用零抓帧延迟的半透明暗色磨砂渐变壳；需要真模糊光斑时可设为 true）。
        /// </summary>
        public bool enableBackdropBlur = false;

        /// <summary>
        /// 可选第三方文件分享回调 (sanitizedFilePath, summaryText)。
        /// 接入 NativeShare、钉钉自定义分享或微信小游戏 wx.shareFileMessage 时可直接注入；默认 null 时自动调用 Android/iOS 原生系统分享或桌面文件定位。
        /// </summary>
        public Action<string, string> fileShareHandler;

        /// <summary>
        /// Android 7+ 直接分享 .log 文件附件所需的 FileProvider Authority（可选；留空时自动探测 ${Application.identifier}.fileprovider，若未配置则自动降级为原生系统文本分享到钉钉/微信）。
        /// </summary>
        public string androidFileProviderAuthority;

        /// <summary>
        /// 钉钉自定义群机器人 Webhook 地址（可选，默认空；配置后可在文件/性能页一键将脱敏报告直推研发钉钉群，绝不自动外发）。
        /// </summary>
        public string dingTalkWebhookUrl;

        /// <summary>
        /// 钉钉自定义群机器人加签密钥（可选，SEC 开头；填写后自动按钉钉规范计算 HMAC-SHA256 timestamp + sign）。
        /// </summary>
        public string dingTalkSecret;

        /// <summary>
        /// 是否允许手机“摇一摇”（及无陀螺仪设备的三指长按）切换悬浮 FPS 胶囊显隐（主面板展开时先收起回胶囊），或在无头压测录帧期间提前结束录制（默认 true）。
        /// </summary>
        public bool enableShakeToToggle = true;

        /// <summary>
        /// 纯净隐藏模式：收起调试面板时一并隐藏悬浮 FPS 胶囊（0 屏幕遮挡、0 DrawCall，配合摇一摇 / 三指长按 / F12 唤出，默认 false）。
        /// </summary>
        public bool hideFloatingFpsCapsule = false;

        /// <summary>
        /// 初始化时是否自动展示 F05 性能浮层（可选，默认 false，保持原有 showFPS 行为）。
        /// </summary>
        public bool showPerformanceOverlay = false;

        /// <summary>
        /// F05 性能浮层默认是否展开详细模式（可选，默认 false 为精简模式）。
        /// </summary>
        public bool performanceDetailedMode = false;

        /// <summary>
        /// 文件储存路径
        /// </summary>
        public string logFileSavePath
        {
            get { return Application.persistentDataPath + "/"; }
        }

        /// <summary>
        /// 日志文件名称
        /// </summary>
        public string logFileName
        {
            get { return Application.productName + " " + DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss-fff") + ".log"; }
        }
    }
}
