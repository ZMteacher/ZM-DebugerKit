using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ZM.DebugerKit
{
    /// <summary>
    /// F07 自研移动端与桌面运行时调试面板（A+B 融合方案：深邃石墨磨砂玻璃 HUD · 青色/琥珀色高亮）：
    /// - 零外部 UI/输入/Shader 包依赖（支持 Android / iOS / WebGL / 微信小游戏 / 桌面端）
    /// - 收起态仅保留单个可拖拽 FPS 玻璃胶囊，默认不额外弹独立性能浮窗，零遮挡游戏视野
    /// - 展开态默认 72% 大半屏悬浮玻璃浮窗（顶部留活游戏画面可正常操作），支持顶栏一键切 96% 全屏与通透度 76%/88%/95%
    /// - 触屏手指直接滑动、双行自动换行卡片流、透明轻量导航栏、实时计数全圆胶囊筛选、WebGL/小游戏单线程降级与英文回退
    /// </summary>
    public sealed class ZMDebugViewer : MonoBehaviour
    {
        private enum ViewerTab
        {
            Console = 0,
            Performance = 1,
            Snapshots = 2,
            Files = 3,
            Watch = 4,
            Modules = 5,
            System = 6
        }

        private const string SearchControlName = "ZMDebugViewer.ConsoleSearch";
        private const int ScrollIdTabs = 101;
        private const int ScrollIdFilters = 102;
        private const int ScrollIdModules = 103;
        private const int ScrollIdConsole = 104;
        private const int ScrollIdDetail = 105;
        private const int ScrollIdSecondary = 106;
        private const int ScrollIdPerfBody = 107;
        private const int ScrollIdBenchModal = 108;

        private static readonly string[] TabLabelsZh = { "日志", "性能", "快照", "文件", "监视", "模块", "设置" };
        private static readonly string[] TabLabelsEn = { "Console", "Perf", "Snap", "Files", "Watch", "Modules", "System" };

        // 设置页静态常量表（避免每帧 OnGUI 临时分配数组与枚举 ToString）
        private static readonly DebugHudHeightMode[] HeightModes = { DebugHudHeightMode.CompactHalf, DebugHudHeightMode.LargeHalf, DebugHudHeightMode.Fullscreen };
        private static readonly string[] HeightLabelsZh = { "半屏 52%", "大半屏 72%", "全屏 96%" };
        private static readonly string[] HeightLabelsEn = { "Half 52%", "Large 72%", "Full 96%" };
        private static readonly int[] FpsCaps = { 30, 60, 120, -1 };
        private static readonly string[] FpsCapLabelsZh = { "锁 30 帧", "锁 60 帧", "锁 120 帧", "不限帧" };
        private static readonly string[] FpsCapLabelsEn = { "30 FPS", "60 FPS", "120 FPS", "Uncapped" };
        private static readonly float[] ScalePresets = { 0.8f, 1.0f, 1.25f, 1.5f, 1.8f };
        private static readonly string[] ScalePresetLabelsZh = { "默认 0.8x", "1.0x", "1.25x", "1.5x", "1.8x" };
        private static readonly string[] ScalePresetLabelsEn = { "0.8x (Min)", "1.0x", "1.25x", "1.5x", "1.8x" };
        private static readonly LogLevel[] SelectableLogLevels = { LogLevel.Trace, LogLevel.Debug, LogLevel.Info, LogLevel.Warning, LogLevel.Error, LogLevel.Fatal, LogLevel.Off };
        private static readonly string[] SelectableLogLevelNames = { "Trace", "Debug", "Info", "Warning", "Error", "Fatal", "Off" };

        private struct FileListItem
        {
            public string Name;
            public string Path;
            public string Meta;
            public long Bytes;
            public DateTime Time;
        }

        private static ZMDebugViewer sActiveInstance;
        private static IDebugExtensionDataSource sExtensionSource;

        private readonly ViewerLogStore mStore = new ViewerLogStore();
        private readonly float[] mPerfTrendScratch = new float[PerformanceMetricsCalculator.TrendHistoryCapacity];
        private readonly StringBuilder mDetailBuilder = new StringBuilder(1024);

        private bool mIsOpen;
        private ViewerTab mCurrentTab = ViewerTab.Console;
        private bool mHoldingPerfConsumer;
        private float mPerfConsumerGraceUntilTime;
        private bool mSubscribedToHub;
        private bool mModulePickerOpen;
        private bool mScrollToBottomPending;
        private float mCopiedFlashUntilTime;

        // 当前帧有效 UI 缩放比
        private float mScale = 1f;

        // 单悬浮 FPS 玻璃胶囊拖拽状态
        private Rect mBadgeRect = new Rect(12f, 64f, 132f, 34f);
        private bool mBadgeInitialized;
        private bool mDraggingBadge;
        private Vector2 mBadgeDragStart;
        private Vector2 mBadgeDragOffset;
        private bool mBadgeMovedDuringDrag;

        // 滚动与选中状态
        private Vector2 mTabStripScroll;
        private Vector2 mFilterStripScroll;
        private Vector2 mModuleStripScroll;
        private Vector2 mConsoleScroll;
        private Vector2 mDetailScroll;
        private Vector2 mSecondaryScroll;
        private Vector2 mPerfBodyScroll;
        private long mSelectedSequenceId = long.MinValue;
        private string mSelectedSnapshotId = string.Empty;

        // 导出状态
        private CancellationTokenSource mExportCts;
        private int mExportSeq;
        private volatile DebugExportStatus mExportStatus = DebugExportStatus.Idle;
        private volatile float mExportProgress;
        private volatile string mExportMessage = string.Empty;

        // Files 只读缓存与分析/分享状态（全部目录扫盘与末尾读取走后台异步，0 主线程磁盘阻塞）
        private readonly List<FileListItem> mFileList = new List<FileListItem>();
        private string mCachedPersistentDataPath;
        private string mCachedFilesDirLabel = string.Empty;
        private bool mCachedFilesDirAscii;
        private string mSelectedFilePreview = string.Empty;
        private string mSelectedFileName = string.Empty;
        private string mSelectedFilePath = string.Empty;
        private bool mFilePreviewShowingAnalysis;
        private string mFileActionMessage = string.Empty;
        private float mFileCopiedFlashUntilTime;
        private string mLastAnalyzedPath = string.Empty;
        private string mLastAnalyzedReport = string.Empty;
        private long mLastAnalyzedFileLength = -1L;
        private int mLastScreenW;
        private int mLastScreenH;
        private float mPendingBackdropResizeDueTime = -1f;
        private float mLastKeyboardHeight;

        // 异步扫盘/预览/大文件分析/分享主线程编组状态（避免主线程扫盘卡顿与 JNI 重复调用）
        private readonly object mAsyncFileLock = new object();
        private volatile bool mAsyncFileBusy;
        private volatile bool mFilesScanBusy;
        private int mFilesScanSeq;
        private bool mPendingFileListReady;
        private int mPendingFileListSeq;
        private List<FileListItem> mPendingFileList;
        private int mFilePreviewReqSeq;
        private bool mPendingPreviewReady;
        private int mPendingPreviewSeq;
        private string mPendingPreviewPath;
        private string mPendingPreviewText;
        private int mFileAnalysisReqSeq;
        private bool mPendingAnalysisReady;
        private int mPendingAnalysisSeq;
        private string mPendingAnalysisPath;
        private string mPendingAnalysisName;
        private string mPendingAnalysisReport;
        private string mPendingAnalysisMsg;
        private long mPendingAnalysisFileLen;
        private bool mPendingShareReady;
        private PreparedShareBundle mPendingShareBundle;

        // 摇一摇 + 三指长按 + 纯净隐藏悬浮球状态
        private ShakeGestureDetector mShakeDetector;
        private float mThreeFingerHoldSeconds;
        private bool mThreeFingerTriggered;
        private bool mLegacyInputUnavailable;
        private bool mShakeOverrideSet;
        private bool mShakeOverrideValue = true;
        private bool mHideCapsuleOverrideSet;
        private bool mHideCapsuleOverrideValue;

        // 钉钉机器人运行时配置与推送状态
        private string mDingTalkUrlDraft;
        private string mDingTalkSecretDraft;
        private bool mDingTalkDraftInitialized;
        private bool mDingTalkSending;
        private string mDingTalkStatusMsg = string.Empty;
        private float mBenchCopiedFlashUntilTime;

        // 低端机零分配缓存（复用导航栏数组、筛选计数文本、日志卡片元数据与 2 行预览缓存）
        private readonly float[] mTabWidthsScratch = new float[7];
        private readonly float[] mTabTextWidthsScratch = new float[7];
        private readonly float[] mTabBadgeWidthsScratch = new float[7];
        private readonly string[] mTabBadgeTextsScratch = new string[7];
        private int mCachedStoredCount = -1;
        private bool mCachedAllAscii;
        private int mCachedErrCount = -1;
        private int mCachedWrnCount = -1;
        private int mCachedInfCount = -1;
        private int mCachedDbgCount = -1;
        private int mCachedTrcCount = -1;
        private string mCachedAllLbl = "全部 0";
        private int mCachedCapFpsInt = int.MinValue;
        private int mCachedCapErrCount = -1;
        private int mCachedCapWrnCount = -1;
        private float mCachedCapScale = -1f;
        private float mCachedCapWidth = 96f;
        private string mCachedErrLbl = "ERR 0";
        private string mCachedWrnLbl = "WRN 0";
        private string mCachedInfLbl = "INF 0";
        private string mCachedDbgLbl = "DBG 0";
        private string mCachedTrcLbl = "TRC 0";
        private string mCachedErrRichOn = string.Empty;
        private string mCachedErrRichOff = string.Empty;
        private string mCachedWrnRichOn = string.Empty;
        private string mCachedWrnRichOff = string.Empty;
        private string mCachedInfRichOn = string.Empty;
        private string mCachedInfRichOff = string.Empty;
        private string mCachedDbgRichOn = string.Empty;
        private string mCachedDbgRichOff = string.Empty;
        private string mCachedTrcRichOn = string.Empty;
        private string mCachedTrcRichOff = string.Empty;
        private int mCachedPillFontPx = -1;
        private int mCachedAllBucket = -1, mCachedErrBucket = -1, mCachedWrnBucket = -1, mCachedInfBucket = -1, mCachedDbgBucket = -1, mCachedTrcBucket = -1;
        private string mCachedPillModFilterRef;
        private bool mCachedPillModAscii;
        private string mCachedPillModLabel = string.Empty;
        private float mCachedWAll, mCachedWErr, mCachedWWrn, mCachedWInf, mCachedWDbg, mCachedWTrc, mCachedWMod;
        private int mCachedExportPct = -1;
        private string mCachedExportPctText = "0%";
        private int mCachedTitleFontPx = -1;
        private float mCachedTitleFullW, mCachedTitleShortW;
        private int mCachedFooterHintFontPx = -1;
        private bool mCachedFooterHintAscii;
        private float mCachedFooterHintW;
        private int mCachedJumpUnseen = -1;
        private bool mCachedJumpAscii;
        private int mCachedJumpFontPx = -1;
        private string mCachedJumpText = string.Empty;
        private float mCachedJumpTextW;
        private int mCachedModPickerCount = -1;
        private int mCachedModPickerFontPx = -1;
        private bool mCachedModPickerAscii;
        private readonly List<float> mCachedModPickerWidths = new List<float>();
        private float mCachedModPickerAllW;
        private float mCachedModPickerTotalW;
        private int mPendingEvictedScrollRows;

        // 顶栏 FPS 与导航条布局零分配缓存（固定 FPS 胶囊宽度，彻底杜绝数字跳动触发 1080px 顶栏贴图 CPU 重绘上传）
        private int mCachedHeaderFpsInt = int.MinValue;
        private RuntimeHudTone mCachedHeaderFpsTone = RuntimeHudTone.Neutral;
        private string mCachedHeaderFpsRich = "<color=#94A3B8>•</color> -- FPS";
        private float mCachedHeaderFpsScale = -1f;
        private float mCachedHeaderFpsPillW = 68f;
        private int mCachedNavFontPx = -1;
        private int mCachedNavAvailWInt = -1;
        private int mCachedNavErrCount = -1;
        private int mCachedNavSnapCount = -1;
        private bool mCachedNavAscii;
        private float mCachedNavTotalW;
        private float mCachedNavTabPadX;
        private float mCachedNavGap;
        private bool mCachedNavNeedScroll;

        // 卡片等级标签宽度与重复次数缓存
        private int mCachedLvlTagFontPx = -1;
        private float mCachedLvlTagW = 34f;

        // 日志详情 / 快照详情 / 文件预览排版与文本缓存（滑动滚动期间 0 次 CalcTextHeight、0 次 Trim/StringBuilder 分配）
        private long mDetailCacheSeqId = long.MinValue;
        private int mDetailCacheWidthInt = -1;
        private int mDetailCacheHeightInt = -1;
        private int mDetailCacheFontPx = -1;
        private string mDetailCachedLvlTag = string.Empty;
        private float mDetailCachedLvlW;
        private string mDetailCachedTitleMeta = string.Empty;
        private string mDetailCachedRawMsg = string.Empty;
        private string mDetailCachedStack = string.Empty;
        private float mDetailCachedTextW;
        private float mDetailCachedMsgH;
        private float mDetailCachedStackH;
        private float mDetailCachedStackGap;
        private float mDetailCachedTotalH;

        private string mSnapDetailCacheId = string.Empty;
        private int mSnapDetailCacheMerged = -1;
        private int mSnapDetailCacheWidthInt = -1;
        private int mSnapDetailCacheFontPx = -1;
        private string mSnapDetailCachedText = string.Empty;
        private float mSnapDetailCachedTextH;

        private string mFilePreviewCacheName = string.Empty;
        private string mFilePreviewCacheRawRef;
        private int mFilePreviewCacheWidthInt = -1;
        private int mFilePreviewCacheFontPx = -1;
        private string mFilePreviewCachedText = string.Empty;
        private float mFilePreviewCachedTextH;

        // 性能页 4 Hz 文本与慢调用缓存（杜绝每帧字符串插值与 GetAllStats 列表排序 GC）
        private PerformanceSnapshot mPerfTabCachedSnap;
        private bool mPerfTabCachedAscii;
        private string mPerfTabFpsVal = "--";
        private string mPerfTabFpsSub = string.Empty;
        private string mPerfTabFrameVal = "--";
        private string mPerfTabFrameSub = string.Empty;
        private string mPerfTabMemVal = "--";
        private string mPerfTabMemSub = string.Empty;
        private string mPerfTabDrawVal = "--";
        private string mPerfTabDrawSub = string.Empty;
        private string mPerfTabChartHeader = string.Empty;
        private int mPerfTabTimingVer = -1;
        private float mNextPerfTimingRefreshTime;
        private int mPerfTabTimingMetricFontPx = -1;
        private List<TimingStatSnapshot> mPerfTabTimingStats = new List<TimingStatSnapshot>();
        private readonly List<string> mPerfTabTimingNames = new List<string>();
        private readonly List<string> mPerfTabTimingMetrics = new List<string>();
        private readonly List<float> mPerfTabTimingMetricWidths = new List<float>();
        private HeadlessBenchmarkReport mPerfTabCachedBenchReport;
        private bool mPerfTabBenchAscii;
        private string mPerfTabBenchLine1 = string.Empty;
        private string mPerfTabBenchLine2 = string.Empty;

        // 无头静默压测结束自动弹出的体检报告模态弹窗状态与 0-GC 排版缓存
        private bool mShowBenchReportModal;
        private HeadlessBenchmarkReport mBenchModalReport;
        private Vector2 mBenchModalScroll;
        private HeadlessBenchmarkReport mBenchModalCachedRef;
        private bool mBenchModalCachedAscii;
        private int mBenchModalCachedWidthInt = -1;
        private int mBenchModalCachedFontPx = -1;
        private int mBenchModalCachedMicroPx = -1;
        private RuntimeHudTone mBenchModalGradeTone;
        private string mBenchModalGradeText = string.Empty;
        private float mBenchModalGradeW;
        private string mBenchModalTitle = string.Empty;
        private string mBenchModalSub = string.Empty;
        private string mBenchModalKpiFpsVal = string.Empty, mBenchModalKpiFpsSub = string.Empty;
        private string mBenchModalKpiLowVal = string.Empty, mBenchModalKpiLowSub = string.Empty;
        private string mBenchModalKpiJankVal = string.Empty, mBenchModalKpiJankSub = string.Empty;
        private string mBenchModalKpiBatchVal = string.Empty, mBenchModalKpiBatchSub = string.Empty;
        private string mBenchModalKpiMemVal = string.Empty, mBenchModalKpiMemSub = string.Empty;
        private string mBenchModalKpiGcVal = string.Empty, mBenchModalKpiGcSub = string.Empty;
        private Color mBenchModalJankColor;
        private Color mBenchModalMemColor;
        private string mBenchModalReportText = string.Empty;
        private float mBenchModalReportHeight;

        private struct SnapRowCacheEntry
        {
            public int MergedCount;
            public int CtxCount;
            public int TagFontPx;
            public string TagText;
            public float TagTextWidth;
            public string PreviewText;
        }

        // 快照 / 监视 / 模块 / 设置页零分配与 4 Hz 节流缓存（彻底消除切页与稳态帧 GC 与回调重算）
        private readonly List<ExceptionSnapshotRecord> mSnapshotsScratch = new List<ExceptionSnapshotRecord>(16);
        private int mCachedSnapHeaderCount = -1;
        private bool mCachedSnapHeaderDisk;
        private bool mCachedSnapHeaderAscii;
        private string mCachedSnapHeaderText = string.Empty;
        private readonly Dictionary<string, SnapRowCacheEntry> mSnapRowPreviewCache = new Dictionary<string, SnapRowCacheEntry>(16);
        private int mSnapRowPreviewWidthBucket = -1;
        private int mSnapRowPreviewFontPx = -1;

        private List<DebugWatchSnapshot> mCachedWatchItems = new List<DebugWatchSnapshot>();
        private readonly List<string> mCachedWatchValues = new List<string>();
        private readonly List<float> mCachedWatchGroupWidths = new List<float>();
        private int mCachedWatchGroupFontPx = -1;
        private float mNextWatchRefreshTime;
        private bool mWatchCacheDirty = true;
        private int mCachedWatchHeaderCount = -1;
        private bool mCachedWatchHeaderAscii;
        private string mCachedWatchHeaderText = string.Empty;

        private List<DebugModuleViewData> mCachedModuleViews = new List<DebugModuleViewData>();
        private readonly List<string> mCachedModuleTitles = new List<string>();
        private readonly List<string> mCachedModuleErrors = new List<string>();
        private readonly List<string[]> mCachedModuleRowLabels = new List<string[]>();
        private string mCachedFileBarName;
        private bool mCachedFileBarAnalysis;
        private bool mCachedFileBarAscii;
        private string mCachedFileBarTitle = string.Empty;
        private int mCachedWebGlStored = -1, mCachedWebGlErr = -1, mCachedWebGlWrn = -1, mCachedWebGlInf = -1;
        private long mCachedWebGlDrop = -1;
        private string mCachedWebGlSummary = string.Empty;
        private float mNextModulesRefreshTime;
        private bool mModulesCacheDirty = true;
        private int mCachedModulesHeaderCount = -1;
        private bool mCachedModulesHeaderAscii;
        private string mCachedModulesHeaderText = string.Empty;

        private bool mSysInfoDirty = true;
        private float mNextSysInfoRefreshTime;
        private string mCachedSysSceneName = string.Empty;
        private string mCachedSysAppVer;
        private string mCachedSysDeviceModel;
        private int mCachedSysMemMb = -1;
        private int mCachedSysScreenW = -1;
        private int mCachedSysScreenH = -1;
        private int mCachedSysDpi = -1;
        private LogConfigSource mCachedSysConfigSrc = (LogConfigSource)(-1);
        private DebugPresetKind mCachedSysPresetKind = (DebugPresetKind)(-1);
        private string mCachedSysLine1 = string.Empty;
        private string mCachedSysLine2 = string.Empty;
        private int mCachedSysTargetFps = int.MinValue;
        private bool mCachedSysTargetFpsAscii;
        private string mCachedSysTargetFpsHeader = string.Empty;
        private int mCachedSysUserScalePct = -1;
        private int mCachedSysEffScalePct = -1;
        private int mCachedSysBodyFontPx = -1;
        private bool mCachedSysScaleAscii;
        private string mCachedSysScaleHeader = string.Empty;
        private LogLevel mCachedSysLevel = (LogLevel)(-1);
        private bool mCachedSysLevelAscii;
        private string mCachedSysLevelHeader = string.Empty;

        private int mCachedStatsDisplay = -1;
        private int mCachedStatsStored = -1;
        private int mCachedStatsCollapsed = -1;
        private long mCachedStatsRateLimit = -1;
        private long mCachedStatsDropped = -1;
        private bool mCachedStatsFiltering;
        private bool mCachedStatsAscii;
        private string mCachedStatsExportMsg;
        private string mCachedStatsLine = string.Empty;

        // 单次抓帧真毛玻璃状态（默认开启：仅展开瞬间抓 1 帧并降采样模糊，稳态帧 0 GPU 模糊开销）
        private bool mCapturingBackdrop;
        private int mCapturingBackdropStartFrame;
        private Coroutine mBackdropCaptureRoutine;

        internal static ZMDebugViewer ActiveInstance => sActiveInstance;
        internal static bool IsActiveInstancePresent => sActiveInstance != null;
        internal static bool IsViewerOpen => sActiveInstance != null && sActiveInstance.mIsOpen;
        internal ViewerLogStore Store => mStore;
        internal bool IsBenchmarkReportModalOpen => mShowBenchReportModal && mBenchModalReport != null;
        internal HeadlessBenchmarkReport ActiveBenchmarkModalReportForTests => mBenchModalReport;
        internal bool IsFloatingCapsuleVisibleForTests => !mIsOpen && !PerformanceMonitorService.IsHeadlessBenchmarkRunning && !IsFloatingCapsuleHidden();
        internal int ActiveTabIndexForTests
        {
            get => (int)mCurrentTab;
            set => mCurrentTab = (ViewerTab)Mathf.Clamp(value, 0, 6);
        }
        internal void DismissBenchmarkModalForTests() => CloseBenchmarkReportModal();
        internal void ReopenBenchmarkModalForTests()
        {
            if (PerformanceMonitorService.LatestBenchmarkReport != null)
            {
                OpenBenchmarkReportModal(PerformanceMonitorService.LatestBenchmarkReport);
            }
        }

        private float S(float logicalPx) => logicalPx * mScale;
        private static string L(string zh, string en) => RuntimeHudUIKit.L(zh, en);

        internal static void BindExtensionDataSource(IDebugExtensionDataSource dataSource)
        {
            sExtensionSource = dataSource;
        }

        internal static ZMDebugViewer EnsureActiveInstance()
        {
            if (sActiveInstance != null)
            {
                return sActiveInstance;
            }

            if (!Application.isPlaying)
            {
                return null;
            }

            GameObject go = new GameObject("ZMDebugViewer");
            DontDestroyOnLoad(go);
            sActiveInstance = go.AddComponent<ZMDebugViewer>();
            return sActiveInstance;
        }

        internal static void Show()
        {
            ZMDebugViewer viewer = EnsureActiveInstance();
            if (viewer != null)
            {
                viewer.SetOpen(true);
            }
        }

        internal static void Hide()
        {
            if (sActiveInstance != null)
            {
                sActiveInstance.SetOpen(false);
            }
        }

        internal static void Toggle()
        {
            ZMDebugViewer viewer = EnsureActiveInstance();
            if (viewer != null)
            {
                viewer.SetOpen(!viewer.mIsOpen);
            }
        }

        internal static void ResetSession()
        {
            if (sActiveInstance != null)
            {
                sActiveInstance.CleanupOnShutdown();
                GameObject go = sActiveInstance.gameObject;
                sActiveInstance = null;
                if (go != null)
                {
                    if (Application.isPlaying) Destroy(go);
                    else DestroyImmediate(go);
                }
            }
        }

        private void Awake()
        {
            // 纯手动 Rect 绘制，第一时间关闭 GUILayout 避免任何重复实例在销毁前空跑 Layout 阶段
            useGUILayout = false;
            if (sActiveInstance != null && !ReferenceEquals(sActiveInstance, this))
            {
                enabled = false;
                Destroy(this);
                return;
            }

            sActiveInstance = this;
            if (Debuger.CurrentFrameRateDisplay != null)
            {
                Debuger.CurrentFrameRateDisplay.enabled = false;
            }
            PerformanceMonitorService.EnsureInitializedOnMainThread();
            PerformanceMonitorService.OnHeadlessBenchmarkCompleted = OnHeadlessBenchmarkAutoCompleted;
            SubscribeHubAndSeedHistory();
        }

        private void OnHeadlessBenchmarkAutoCompleted(HeadlessBenchmarkReport report)
        {
            if (report == null) return;
            mCurrentTab = ViewerTab.Performance;
            OpenBenchmarkReportModal(report);
            SetOpen(true);
        }

        private void OpenBenchmarkReportModal(HeadlessBenchmarkReport report)
        {
            if (report == null) return;
            mBenchModalReport = report;
            mShowBenchReportModal = true;
            mBenchModalScroll = Vector2.zero;
            mBenchModalCachedRef = null;
            RuntimeHudUIKit.ResetDragScrollState();
        }

        private void CloseBenchmarkReportModal()
        {
            mShowBenchReportModal = false;
            RuntimeHudUIKit.ResetDragScrollState();
        }

        private void SubscribeHubAndSeedHistory()
        {
            if (mSubscribedToHub) return;
            mSubscribedToHub = true;

            List<LogEventRecord> existing = LogEventHub.GetHistorySnapshot();
            for (int i = 0; i < existing.Count; i++)
            {
                mStore.EnqueueFromAnyThread(existing[i]);
            }

            LogEventHub.Subscribe(OnHubLogEvent);
        }

        private void OnHubLogEvent(LogEventRecord record)
        {
            mStore.EnqueueFromAnyThread(record);
        }

        private void Update()
        {
            if (PerformanceMonitorService.OnHeadlessBenchmarkCompleted == null)
            {
                PerformanceMonitorService.OnHeadlessBenchmarkCompleted = OnHeadlessBenchmarkAutoCompleted;
            }

            if (mCapturingBackdrop && (Time.frameCount - mCapturingBackdropStartFrame) > 3)
            {
                // 防止无相机 / 无 GameView / -batchmode 等不触发 WaitForEndOfFrame 的场景下卡在抓屏让位态
                StopBackdropCaptureIfRunning();
            }

            int prevAppendVersion = mStore.AppendVersion;
            mStore.TickMainThreadFrame();
            int evictedFront = mStore.TakeFrontEvictedDisplayRows();

            if (mIsOpen)
            {
                if (!mStore.PauseScroll)
                {
                    mPendingEvictedScrollRows = 0;
                    if (mStore.AppendVersion != prevAppendVersion)
                    {
                        mScrollToBottomPending = true;
                    }
                }
                else if (evictedFront > 0)
                {
                    mPendingEvictedScrollRows += evictedFront;
                }
            }
            else
            {
                mPendingEvictedScrollRows = 0;
            }

            if (mIsOpen && mCurrentTab == ViewerTab.Watch && sExtensionSource != null)
            {
                double monotonic = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
                sExtensionSource.SampleVisibleWatches(monotonic, DateTime.UtcNow);
            }

            bool onPerfTab = mIsOpen && mCurrentTab == ViewerTab.Performance;
            if (onPerfTab)
            {
                // 切离性能页时保留 3 秒宽限期，防止来回切换页签反复启停原生 ProfilerRecorder 触发主线程抖动
                mPerfConsumerGraceUntilTime = Time.unscaledTime + 3.0f;
                if (!mHoldingPerfConsumer)
                {
                    PerformanceMonitorService.AcquireDetailedConsumer();
                    mHoldingPerfConsumer = true;
                }
            }
            else if (mHoldingPerfConsumer && (!mIsOpen || Time.unscaledTime >= mPerfConsumerGraceUntilTime))
            {
                PerformanceMonitorService.ReleaseDetailedConsumer();
                mHoldingPerfConsumer = false;
            }

            if (mIsOpen)
            {
                if (mLastScreenW != Screen.width || mLastScreenH != Screen.height)
                {
                    mLastScreenW = Screen.width;
                    mLastScreenH = Screen.height;
                    // 防抖 0.2s：拖拽缩放窗口期间不连续逐帧抓屏闪烁或重复分配全屏贴图
                    mPendingBackdropResizeDueTime = Time.unscaledTime + 0.20f;
                }
                else if (mPendingBackdropResizeDueTime > 0f && Time.unscaledTime >= mPendingBackdropResizeDueTime)
                {
                    mPendingBackdropResizeDueTime = -1f;
                    if (IsBackdropBlurEnabled())
                    {
                        TriggerBackdropCaptureIfEnabled();
                    }
                }
            }
            else
            {
                mPendingBackdropResizeDueTime = -1f;
            }

            PollAsyncFileResultsOnMainThread();
            PollShakeAndThreeFingerGestures();
        }

        internal void OnConfigReloaded()
        {
            mShakeOverrideSet = false;
            mHideCapsuleOverrideSet = false;
            mDingTalkDraftInitialized = false;
            mSysInfoDirty = true;
            mBadgeInitialized = false;
            mDraggingBadge = false;
        }

        private bool IsShakeToToggleEnabled()
        {
            if (mShakeOverrideSet) return mShakeOverrideValue;
            return Debuger.cfg == null || Debuger.cfg.enableShakeToToggle;
        }

        private bool IsFloatingCapsuleHidden()
        {
            if (mHideCapsuleOverrideSet) return mHideCapsuleOverrideValue;
            return Debuger.cfg != null && Debuger.cfg.hideFloatingFpsCapsule;
        }

        private void SetFloatingCapsuleVisible(bool visible)
        {
            mHideCapsuleOverrideSet = true;
            mHideCapsuleOverrideValue = !visible;
            if (Debuger.cfg != null)
            {
                Debuger.cfg.hideFloatingFpsCapsule = !visible;
            }

            if (visible)
            {
                // 重新唤出悬浮胶囊时自动归位右上角并清除残留拖拽态，确保 100% 可见
                mBadgeInitialized = false;
                mDraggingBadge = false;
            }
            else
            {
                // 隐藏悬浮胶囊时确保摇一摇/三指手势处于开启态，避免手机端无键盘被永久锁死
                mShakeOverrideSet = true;
                mShakeOverrideValue = true;
                if (Debuger.cfg != null)
                {
                    Debuger.cfg.enableShakeToToggle = true;
                }
            }
        }

        private void PollShakeAndThreeFingerGestures()
        {
            if (!Application.isPlaying || mLegacyInputUnavailable) return;

            bool triggered = false;
            bool allowGesture = IsShakeToToggleEnabled() || IsFloatingCapsuleHidden() || PerformanceMonitorService.IsHeadlessBenchmarkRunning;
            if (!allowGesture) return;

#if !ENABLE_INPUT_SYSTEM || ENABLE_LEGACY_INPUT_MANAGER
            try
            {
                // 1. 手机摇一摇（高通滤波去重力 + 双脉冲防误触）
                if (mShakeDetector.Update(Input.acceleration, Time.unscaledTime))
                {
                    triggered = true;
                }

                // 2. 无加速度计设备兜底：三指长按 0.65 秒
                if (Input.touchCount >= 3)
                {
                    mThreeFingerHoldSeconds += Time.unscaledDeltaTime;
                    if (!mThreeFingerTriggered && mThreeFingerHoldSeconds >= 0.65f)
                    {
                        mThreeFingerTriggered = true;
                        triggered = true;
                    }
                }
                else
                {
                    mThreeFingerHoldSeconds = 0f;
                    mThreeFingerTriggered = false;
                }
            }
            catch (InvalidOperationException)
            {
                // 项目仅启用 New Input System 时安全关闭旧版 Input 轮询，绝不每帧抛异常
                mLegacyInputUnavailable = true;
                return;
            }
#else
            return;
#endif

            if (triggered)
            {
                if (PerformanceMonitorService.IsHeadlessBenchmarkRunning)
                {
                    PerformanceMonitorService.StopHeadlessBenchmark();
                }
                else if (mIsOpen)
                {
                    // 主日志窗展开时摇一摇：收起日志窗并回到悬浮胶囊
                    SetOpen(false);
                    SetFloatingCapsuleVisible(true);
                }
                else
                {
                    // 主日志窗收起时摇一摇：切换悬浮胶囊显隐（关闭胶囊后可随时摇出）
                    SetFloatingCapsuleVisible(IsFloatingCapsuleHidden());
                }
            }
        }

        private void PollAsyncFileResultsOnMainThread()
        {
            bool hasFiles = false;
            List<FileListItem> newFiles = null;
            bool hasPreview = false;
            string pPath = null, pText = null;
            bool hasAnalysis = false;
            int aSeq = 0;
            long aLen = -1L;
            string aPath = null, aName = null, aReport = null, aMsg = null;
            bool hasShare = false;
            PreparedShareBundle shareBundle = null;

            lock (mAsyncFileLock)
            {
                if (mPendingFileListReady)
                {
                    hasFiles = true;
                    newFiles = mPendingFileList;
                    mPendingFileList = null;
                    mPendingFileListReady = false;
                }
                if (mPendingPreviewReady)
                {
                    hasPreview = true;
                    pPath = mPendingPreviewPath;
                    pText = mPendingPreviewText;
                    mPendingPreviewReady = false;
                }
                if (mPendingAnalysisReady)
                {
                    hasAnalysis = true;
                    aSeq = mPendingAnalysisSeq;
                    aPath = mPendingAnalysisPath;
                    aName = mPendingAnalysisName;
                    aReport = mPendingAnalysisReport;
                    aMsg = mPendingAnalysisMsg;
                    aLen = mPendingAnalysisFileLen;
                    mPendingAnalysisReady = false;
                }
                if (mPendingShareReady)
                {
                    hasShare = true;
                    shareBundle = mPendingShareBundle;
                    mPendingShareBundle = null;
                    mPendingShareReady = false;
                }
            }

            if (hasFiles)
            {
                mFileList.Clear();
                if (newFiles != null)
                {
                    mFileList.AddRange(newFiles);
                }
            }

            if (hasPreview && !mFilePreviewShowingAnalysis && string.Equals(mSelectedFilePath, pPath, StringComparison.Ordinal))
            {
                mSelectedFilePreview = pText ?? string.Empty;
            }

            if (hasAnalysis && aSeq == mFileAnalysisReqSeq)
            {
                mLastAnalyzedPath = aPath;
                mLastAnalyzedReport = aReport;
                mLastAnalyzedFileLength = aLen;
                if (mFilePreviewShowingAnalysis && string.Equals(mSelectedFilePath, aPath, StringComparison.Ordinal))
                {
                    mSelectedFileName = aName;
                    mSelectedFilePreview = aReport;
                    mFileActionMessage = aMsg;
                    mDetailScroll = Vector2.zero;
                }
            }

            if (hasShare)
            {
                DebugLogShareBridge.InvokePreparedShareOnMainThread(shareBundle, out mFileActionMessage);
            }
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            if (!hasFocus)
            {
                mDraggingBadge = false;
                RuntimeHudUIKit.ResetDragScrollState();
            }
        }

        private void OnDisable()
        {
            mDraggingBadge = false;
            mDingTalkSending = false;
            RuntimeHudUIKit.ResetDragScrollState();
            StopBackdropCaptureIfRunning();
        }

        private void OnDestroy()
        {
            CleanupOnShutdown();
            if (ReferenceEquals(sActiveInstance, this))
            {
                sActiveInstance = null;
                if (Debuger.CurrentFrameRateDisplay != null && Debuger.cfg != null && Debuger.cfg.showFPS)
                {
                    Debuger.CurrentFrameRateDisplay.enabled = true;
                }
            }
        }

        private void CleanupOnShutdown()
        {
            CancelActiveExport();
            StopBackdropCaptureIfRunning();
            mSelectedSequenceId = long.MinValue;
            mSelectedSnapshotId = string.Empty;
            mDetailCacheSeqId = long.MinValue;
            mDingTalkSending = false;
            RuntimeHudUIKit.ResetDragScrollState();
            Action<HeadlessBenchmarkReport> completedHandler = PerformanceMonitorService.OnHeadlessBenchmarkCompleted;
            if (completedHandler != null && ReferenceEquals(completedHandler.Target, this))
            {
                PerformanceMonitorService.OnHeadlessBenchmarkCompleted = null;
            }
            mSnapDetailCacheId = string.Empty;
            mFilePreviewCacheRawRef = null;
            mPerfTabCachedSnap = null;
            mPerfTabTimingVer = -1;
            mNextPerfTimingRefreshTime = 0f;
            mPerfTabTimingStats.Clear();
            mPerfTabTimingNames.Clear();
            mPerfTabTimingMetrics.Clear();
            mPerfTabTimingMetricWidths.Clear();
            mPerfTabCachedBenchReport = null;
            mShowBenchReportModal = false;
            mBenchModalReport = null;
            mBenchModalCachedRef = null;
            mSnapshotsScratch.Clear();
            mSnapRowPreviewCache.Clear();
            mCachedWatchItems.Clear();
            mCachedWatchValues.Clear();
            mCachedWatchGroupWidths.Clear();
            mCachedModuleViews.Clear();
            mCachedModuleTitles.Clear();
            mCachedModuleErrors.Clear();
            mCachedModuleRowLabels.Clear();
            mWatchCacheDirty = true;
            mModulesCacheDirty = true;
            mSysInfoDirty = true;
            mPerfConsumerGraceUntilTime = 0f;
            if (mSubscribedToHub)
            {
                mSubscribedToHub = false;
                LogEventHub.Unsubscribe(OnHubLogEvent);
            }

            if (mHoldingPerfConsumer)
            {
                mHoldingPerfConsumer = false;
                PerformanceMonitorService.ReleaseDetailedConsumer();
            }
        }

        private bool IsBackdropBlurEnabled()
        {
            return Debuger.cfg == null || Debuger.cfg.enableBackdropBlur;
        }

        private void StopBackdropCaptureIfRunning()
        {
            if (mBackdropCaptureRoutine != null)
            {
                try { StopCoroutine(mBackdropCaptureRoutine); } catch { }
                mBackdropCaptureRoutine = null;
            }
            mCapturingBackdrop = false;
            RuntimeHudUIKit.IsCapturingBackdrop = false;
        }

        private void TriggerBackdropCaptureIfEnabled()
        {
            if (!Application.isPlaying
                || Application.isBatchMode
                || SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null
                || !isActiveAndEnabled
                || !IsBackdropBlurEnabled())
            {
                return;
            }

            StopBackdropCaptureIfRunning();
            mCapturingBackdropStartFrame = Time.frameCount;
            mBackdropCaptureRoutine = StartCoroutine(CaptureFrostedBackdropOneShot());
        }

        private IEnumerator CaptureFrostedBackdropOneShot()
        {
            mCapturingBackdrop = true;
            RuntimeHudUIKit.IsCapturingBackdrop = true;
            yield return new WaitForEndOfFrame();

            Texture2D captureTex = null;
            try
            {
                int sw = Screen.width;
                int sh = Screen.height;
                if (sw >= 64 && sh >= 64)
                {
                    // 仅依赖 UnityEngine.CoreModule 的 ReadPixels + GetPixel 步进抽样：
                    // 直接抽样最长边 144px（例如 81×144 ≈ 45 KiB），彻底规避 GetPixels32 分配 ~10 MiB 大对象堆引发低端机 GC 卡顿
                    captureTex = new Texture2D(sw, sh, TextureFormat.RGB24, false);
                    captureTex.ReadPixels(new Rect(0f, 0f, sw, sh), 0, 0, false);

                    int capW, capH;
                    if (sw >= sh)
                    {
                        capW = 144;
                        capH = Mathf.Max(32, Mathf.RoundToInt(144f * sh / sw));
                    }
                    else
                    {
                        capH = 144;
                        capW = Mathf.Max(32, Mathf.RoundToInt(144f * sw / sh));
                    }

                    Color32[] smallPixels = new Color32[capW * capH];
                    Unity.Collections.NativeArray<byte> rawRgb = captureTex.GetRawTextureData<byte>();
                    int rawLen = rawRgb.Length;
                    for (int y = 0; y < capH; y++)
                    {
                        int sy = Mathf.Clamp((int)(((y + 0.5f) / capH) * sh), 0, sh - 1);
                        int dstRow = y * capW;
                        int srcRow = sy * sw;
                        for (int x = 0; x < capW; x++)
                        {
                            int sx = Mathf.Clamp((int)(((x + 0.5f) / capW) * sw), 0, sw - 1);
                            int byteIdx = (srcRow + sx) * 3;
                            if (byteIdx + 2 < rawLen)
                            {
                                smallPixels[dstRow + x] = new Color32(rawRgb[byteIdx], rawRgb[byteIdx + 1], rawRgb[byteIdx + 2], 255);
                            }
                        }
                    }

                    mLastScreenW = sw;
                    mLastScreenH = sh;
                    RuntimeHudUIKit.SetCapturedScreenBackdrop(smallPixels, capW, capH, flipY: false);
                }
            }
            catch
            {
                // 任意平台/无头环境不支持回读时静默回退到无模糊半透明磨砂玻璃
            }
            finally
            {
                if (captureTex != null) Destroy(captureTex);
                mCapturingBackdrop = false;
                RuntimeHudUIKit.IsCapturingBackdrop = false;
                mBackdropCaptureRoutine = null;
            }
        }

        private void SetOpen(bool open)
        {
            bool wasOpen = mIsOpen;
            mIsOpen = open;
            mDraggingBadge = false;
            RuntimeHudUIKit.ResetDragScrollState();
            if (open)
            {
                if (PerformanceMonitorService.IsHeadlessBenchmarkRunning)
                {
                    PerformanceMonitorService.StopHeadlessBenchmark();
                }
                if (!wasOpen)
                {
                    if (!mStore.PauseScroll)
                    {
                        mScrollToBottomPending = true;
                    }
                    TriggerBackdropCaptureIfEnabled();
                }
                if (mCurrentTab == ViewerTab.Files)
                {
                    RefreshFilesListAsync();
                }
                else if (mCurrentTab == ViewerTab.Watch)
                {
                    mWatchCacheDirty = true;
                }
                else if (mCurrentTab == ViewerTab.Modules)
                {
                    mModulesCacheDirty = true;
                }
                else if (mCurrentTab == ViewerTab.System)
                {
                    mSysInfoDirty = true;
                }
            }
            else
            {
                StopBackdropCaptureIfRunning();
                mModulePickerOpen = false;
                mPerfConsumerGraceUntilTime = 0f;
                if (mHoldingPerfConsumer)
                {
                    mHoldingPerfConsumer = false;
                    PerformanceMonitorService.ReleaseDetailedConsumer();
                }
            }
        }

        private float GetLiveFps()
        {
            float instant = PerformanceMonitorService.CurrentInstantFps;
            if (instant > 0.1f)
            {
                return instant;
            }

            PerformanceSnapshot snap = PerformanceMonitorService.LatestSnapshot;
            if (snap != null && snap.InstantFps > 0.1f)
            {
                return snap.InstantFps;
            }

            FrameRateDisplay legacyFps = Debuger.CurrentFrameRateDisplay;
            if (legacyFps != null && legacyFps.CurrentFps > 0.1f)
            {
                return legacyFps.CurrentFps;
            }

            return 0f;
        }

        private void OnGUI()
        {
            GUI.depth = -1000;
            mScale = DebugThemePalette.GetCurrentEffectiveUiScale();
            RuntimeHudUIKit.EnsureReady(mScale);
            HandleGlobalHotkey();

            Rect safe = GetGuiSafeArea();
            float liveFps = GetLiveFps();

            if (!mIsOpen)
            {
                // 无头压测录帧期间或开启纯净模式时彻底隐藏 FPS 胶囊（0 HUD DrawCall 干扰，靠摇一摇 / 三指长按 / F12 唤出）
                if (!PerformanceMonitorService.IsHeadlessBenchmarkRunning && !IsFloatingCapsuleHidden())
                {
                    DrawFloatingFpsCapsule(safe, liveFps);
                }
                return;
            }

            // 展开瞬间单帧让位以便抓到背后纯净游戏画面做低开销真毛玻璃模糊
            if (mCapturingBackdrop)
            {
                return;
            }

            if (RuntimeHudUIKit.IsRepaintEvent)
            {
                RuntimeHudUIKit.PrewarmViewerUiGlyphs();
            }

            Rect panelRect = DebugThemePalette.ComputeHudPanelRect(safe, mScale, DebugThemePalette.HudHeightMode);

            bool kbAnimating = false;
            float curKbH = TouchScreenKeyboard.visible ? TouchScreenKeyboard.area.height : 0f;
            if (Mathf.Abs(curKbH - mLastKeyboardHeight) > 0.5f)
            {
                mLastKeyboardHeight = curKbH;
                kbAnimating = true;
            }

            if (curKbH > 0f)
            {
                float maxBottom = Mathf.Max(safe.y + S(220f), Screen.height - curKbH - S(6f));
                if (panelRect.yMax > maxBottom)
                {
                    float newHeight = Mathf.Min(panelRect.height, maxBottom - safe.y - S(6f));
                    panelRect.height = Mathf.Max(S(200f), newHeight);
                    panelRect.y = Mathf.Max(safe.y + S(6f), maxBottom - panelRect.height);
                }
            }

            // 软键盘升降动画帧暂时回退 9-slice 玻璃壳，避免逐帧重建分配 675 KiB 毛玻璃像素缓冲
            bool blurActive = !kbAnimating && IsBackdropBlurEnabled() && RuntimeHudUIKit.HasCapturedScreenBackdrop;
            bool modalOpen = mShowBenchReportModal && mBenchModalReport != null;

            // 模态弹窗开启时：Repaint 阶段照常绘制下层面板作暗色背景衬托，非 Repaint 输入事件阶段完全屏蔽下层面板控件避免点击穿透
            if (!modalOpen || RuntimeHudUIKit.IsRepaintEvent)
            {
                RuntimeHudUIKit.DrawFrostedPanelShellWithHandle(panelRect, DebugThemePalette.HudOpacity, mScale, blurActive, Screen.width, Screen.height);

                // 1. 顶部拖拽把手（原生 4x4 MSAA 九宫胶囊，1080p/2K/4K 边缘 100% 锐利）
                float handleH = S(16f);
                Rect handleRect = new Rect(panelRect.x, panelRect.y + S(2f), panelRect.width, handleH);
                if (RuntimeHudUIKit.DrawTopDragHandle(handleRect, mScale) && !modalOpen)
                {
                    DebugThemePalette.ToggleLargeHalfAndFullscreen(persist: true);
                }

                // 2+3. 顶栏与导航条单贴图合批渲染（将全部按钮框、FPS 胶囊、选中页签底与分隔线合为 1 次 GUI.DrawTexture，省 ~10 DrawCalls）
                float y = DrawHeaderAndNavBatched(panelRect, panelRect.y + handleH + S(2f), liveFps);

                // 4. 内容主体
                float pad = S(12f);
                Rect bodyRect = new Rect(panelRect.x + pad, y + S(8f), panelRect.width - pad * 2f, Mathf.Max(S(60f), panelRect.yMax - y - S(18f)));
                switch (mCurrentTab)
                {
                    case ViewerTab.Console: DrawConsoleTab(bodyRect); break;
                    case ViewerTab.Performance: DrawPerformanceTab(bodyRect); break;
                    case ViewerTab.Snapshots: DrawSnapshotsTab(bodyRect); break;
                    case ViewerTab.Files: DrawFilesTab(bodyRect); break;
                    case ViewerTab.Watch: DrawWatchTab(bodyRect); break;
                    case ViewerTab.Modules: DrawModulesTab(bodyRect); break;
                    case ViewerTab.System: DrawSystemAndSettingsTab(bodyRect); break;
                }
            }

            if (modalOpen)
            {
                DrawBenchmarkReportModal(safe);
                return;
            }

            AbsorbPointerInside(panelRect);
        }

        private void HandleGlobalHotkey()
        {
            Event ev = Event.current;
            if (ev != null && ev.type == EventType.KeyDown)
            {
                if (ev.keyCode == KeyCode.Escape && mShowBenchReportModal)
                {
                    CloseBenchmarkReportModal();
                    ev.Use();
                    return;
                }

                if (ev.keyCode == KeyCode.F12)
                {
                    if (PerformanceMonitorService.IsHeadlessBenchmarkRunning)
                    {
                        PerformanceMonitorService.StopHeadlessBenchmark();
                    }
                    else if (mShowBenchReportModal)
                    {
                        CloseBenchmarkReportModal();
                    }
                    else
                    {
                        SetOpen(!mIsOpen);
                    }
                    ev.Use();
                }
            }
        }

        private static void AbsorbPointerInside(Rect rect)
        {
            Event ev = Event.current;
            if (ev == null) return;
            if ((ev.type == EventType.MouseDown || ev.type == EventType.MouseUp || ev.type == EventType.MouseDrag || ev.type == EventType.ScrollWheel)
                && rect.Contains(ev.mousePosition))
            {
                ev.Use();
            }
        }

        private void DrawFloatingFpsCapsule(Rect safe, float liveFps)
        {
            float capsuleH = S(34f);
            int fpsInt = liveFps > 0.1f ? Mathf.Clamp(Mathf.RoundToInt(liveFps), 0, 9999) : -1;
            int errCount = mStore.ErrorBadgeCount;
            int wrnCount = mStore.WarningBadgeCount;
            if (fpsInt != mCachedCapFpsInt || errCount != mCachedCapErrCount || wrnCount != mCachedCapWrnCount || Mathf.Abs(mScale - mCachedCapScale) > 0.005f)
            {
                mCachedCapFpsInt = fpsInt;
                mCachedCapErrCount = errCount;
                mCachedCapWrnCount = wrnCount;
                mCachedCapScale = mScale;
                mCachedCapWidth = RuntimeHudUIKit.MeasureFloatingCapsuleWidth(liveFps, errCount, wrnCount, mScale);
            }
            float capsuleW = Mathf.Min(safe.width - S(16f), mCachedCapWidth);
            float margin = S(6f);

            // 防止屏幕旋转、异常触摸事件等导致的 NaN / Infinity 坐标使悬浮球永久消失
            if (!mBadgeInitialized
                || float.IsNaN(mBadgeRect.x) || float.IsInfinity(mBadgeRect.x)
                || float.IsNaN(mBadgeRect.y) || float.IsInfinity(mBadgeRect.y))
            {
                mBadgeRect = new Rect(safe.xMax - capsuleW - S(10f), safe.y + S(56f), capsuleW, capsuleH);
                mBadgeInitialized = true;
                mDraggingBadge = false;
            }
            else
            {
                float rightEdge = mBadgeRect.xMax;
                mBadgeRect.width = capsuleW;
                mBadgeRect.height = capsuleH;
                if (!mDraggingBadge && rightEdge > safe.x + safe.width * 0.5f)
                {
                    mBadgeRect.x = rightEdge - capsuleW;
                }
            }

            mBadgeRect.x = Mathf.Clamp(mBadgeRect.x, safe.x + margin, Mathf.Max(safe.x + margin, safe.xMax - mBadgeRect.width - margin));
            mBadgeRect.y = Mathf.Clamp(mBadgeRect.y, safe.y + margin, Mathf.Max(safe.y + margin, safe.yMax - mBadgeRect.height - margin));

            Event ev = Event.current;
            if (ev != null)
            {
                float dragThresh = S(7f);
                if (ev.type == EventType.MouseDown && ev.button == 0 && mBadgeRect.Contains(ev.mousePosition))
                {
                    mDraggingBadge = true;
                    mBadgeMovedDuringDrag = false;
                    mBadgeDragStart = ev.mousePosition;
                    mBadgeDragOffset = ev.mousePosition - mBadgeRect.position;
                    ev.Use();
                }
                else if (ev.type == EventType.MouseDrag && mDraggingBadge)
                {
                    Vector2 delta = ev.mousePosition - mBadgeDragStart;
                    if (delta.sqrMagnitude >= dragThresh * dragThresh)
                    {
                        mBadgeMovedDuringDrag = true;
                    }
                    // 直接按按下时的相对锚点贴合手指/鼠标绝对位置，彻底消除 ev.delta 在移动端/模拟器上的漂移与不跟手
                    Vector2 nextPos = ev.mousePosition - mBadgeDragOffset;
                    mBadgeRect.x = Mathf.Clamp(nextPos.x, safe.x + margin, Mathf.Max(safe.x + margin, safe.xMax - mBadgeRect.width - margin));
                    mBadgeRect.y = Mathf.Clamp(nextPos.y, safe.y + margin, Mathf.Max(safe.y + margin, safe.yMax - mBadgeRect.height - margin));
                    ev.Use();
                }
                else if (ev.type == EventType.MouseUp && mDraggingBadge)
                {
                    mDraggingBadge = false;
                    if (!mBadgeMovedDuringDrag)
                    {
                        SetOpen(true);
                    }
                    ev.Use();
                }
                else if (ev.type == EventType.Ignore && mDraggingBadge)
                {
                    mDraggingBadge = false;
                }
                else if (ev.type == EventType.Repaint && mDraggingBadge)
                {
                    bool pointerReleased = false;
#if !ENABLE_INPUT_SYSTEM || ENABLE_LEGACY_INPUT_MANAGER
                    if (!mLegacyInputUnavailable)
                    {
                        try
                        {
                            pointerReleased = !Input.GetMouseButton(0) && Input.touchCount == 0;
                        }
                        catch (InvalidOperationException)
                        {
                            mLegacyInputUnavailable = true;
                        }
                    }
#endif
                    if (pointerReleased)
                    {
                        // 仅在已确认为拖拽且指针丢失 MouseUp（如移出模拟器窗口）时自动释放，绝不抢先吞掉轻点点击
                        if (mBadgeMovedDuringDrag)
                        {
                            mDraggingBadge = false;
                        }
                    }
                    else
                    {
                        Vector2 delta = ev.mousePosition - mBadgeDragStart;
                        if (delta.sqrMagnitude >= dragThresh * dragThresh)
                        {
                            mBadgeMovedDuringDrag = true;
                        }
                        Vector2 nextPos = ev.mousePosition - mBadgeDragOffset;
                        mBadgeRect.x = Mathf.Clamp(nextPos.x, safe.x + margin, Mathf.Max(safe.x + margin, safe.xMax - mBadgeRect.width - margin));
                        mBadgeRect.y = Mathf.Clamp(nextPos.y, safe.y + margin, Mathf.Max(safe.y + margin, safe.yMax - mBadgeRect.height - margin));
                    }
                }
            }

            if (ev == null || ev.type == EventType.Repaint)
            {
                RuntimeHudUIKit.DrawFloatingFpsCapsule(mBadgeRect, liveFps, errCount, wrnCount, mScale, mDraggingBadge);
            }
        }

        /// <summary>
        /// 顶栏 + 导航条单贴图合批渲染：预先收集所有按钮框/FPS 胶囊/当前页签高亮/底部分隔线到同一张复用纹理（1 DrawCall），
        /// 再只绘制文字与 0 DrawCall 隐形交互热区，全页签稳定立省 ~10 DrawCalls。
        /// </summary>
        private float DrawHeaderAndNavBatched(Rect panelRect, float startY, float liveFps)
        {
            float pad = S(12f);
            float rowH = S(27f);
            float gap = S(5f);
            float logicalW = panelRect.width / mScale;
            bool ultraNarrow = logicalW < 385f;

            float closeW = S(27f);
            float fontBtnW = S(28f);
            float sizeBtnW = S(48f);
            float opacityBtnW = S(40f);

            float rx = panelRect.xMax - pad - closeW;
            Rect closeRect = new Rect(rx, startY, closeW, rowH);
            Rect fontPlusRect = default, fontMinusRect = default;
            if (!ultraNarrow)
            {
                rx -= (fontBtnW + gap);
                fontPlusRect = new Rect(rx, startY, fontBtnW, rowH);
                rx -= (fontBtnW + gap);
                fontMinusRect = new Rect(rx, startY, fontBtnW, rowH);
            }

            bool isFull = DebugThemePalette.HudHeightMode == DebugHudHeightMode.Fullscreen;
            rx -= (sizeBtnW + gap);
            Rect sizeRect = new Rect(rx, startY, sizeBtnW, rowH);
            rx -= (opacityBtnW + gap);
            Rect opacityRect = new Rect(rx, startY, opacityBtnW, rowH);

            float lx = panelRect.x + pad;
            float leftMax = rx - gap;
            string title = logicalW >= 330f ? (ultraNarrow ? "ZMKit" : "ZMDebugKit") : null;
            float titleW = 0f;
            if (!string.IsNullOrEmpty(title))
            {
                int titlePx = RuntimeHudUIKit.TitleStyle.fontSize;
                if (titlePx != mCachedTitleFontPx)
                {
                    mCachedTitleFontPx = titlePx;
                    mCachedTitleFullW = RuntimeHudUIKit.CalcTextWidth(RuntimeHudUIKit.TitleStyle, "ZMDebugKit");
                    mCachedTitleShortW = RuntimeHudUIKit.CalcTextWidth(RuntimeHudUIKit.TitleStyle, "ZMKit");
                }
                titleW = (ultraNarrow ? mCachedTitleShortW : mCachedTitleFullW) + S(4f);
            }
            bool showTitle = !string.IsNullOrEmpty(title) && (lx + titleW <= leftMax);
            Rect titleRect = showTitle ? new Rect(lx, startY, titleW, rowH) : default;
            if (showTitle) lx += titleW + S(7f);

            string fpsText = RuntimeHudUIKit.GetCachedFpsText(liveFps);
            if (Mathf.Abs(mScale - mCachedHeaderFpsScale) > 0.005f)
            {
                mCachedHeaderFpsScale = mScale;
                mCachedHeaderFpsPillW = RuntimeHudUIKit.MeasurePillWidth("999 FPS", hasDot: true, mScale);
            }
            float fpsPillW = mCachedHeaderFpsPillW;
            bool showFpsPill = lx + fpsPillW <= leftMax;
            float pillH = S(23f);
            Rect fpsPillRect = showFpsPill ? new Rect(lx, startY + (rowH - pillH) * 0.5f, fpsPillW, pillH) : default;

            // 预计算导航条布局（缓存测量 + 窄屏自适应收紧内边距/间距，让 7 个页签完整展示不裁切「设置」）
            float navY = startY + rowH + S(7f);
            float stripH = S(26f);
            float availW = panelRect.width - pad * 2f;
            bool useAscii = RuntimeHudUIKit.UseAsciiLabels;
            string[] labels = useAscii ? TabLabelsEn : TabLabelsZh;

            int snapCount = ExceptionSnapshotManager.Shared.SnapshotCount;
            int errCount = mStore.ErrorBadgeCount;
            int navFontPx = RuntimeHudUIKit.BodyStyle.fontSize;
            int availWInt = Mathf.RoundToInt(availW);
            if (navFontPx != mCachedNavFontPx || availWInt != mCachedNavAvailWInt || errCount != mCachedNavErrCount || snapCount != mCachedNavSnapCount || useAscii != mCachedNavAscii)
            {
                mCachedNavFontPx = navFontPx;
                mCachedNavAvailWInt = availWInt;
                mCachedNavErrCount = errCount;
                mCachedNavSnapCount = snapCount;
                mCachedNavAscii = useAscii;

                float contentSum = 0f;
                for (int i = 0; i < labels.Length; i++)
                {
                    float tw = RuntimeHudUIKit.CalcTextWidth(RuntimeHudUIKit.BodyStyle, labels[i]) + S(2f);
                    mTabTextWidthsScratch[i] = tw;

                    float bw = 0f;
                    string badgeText = null;
                    if (i == (int)ViewerTab.Console && errCount > 0)
                    {
                        badgeText = errCount > 99 ? "99+" : errCount.ToString();
                        bw = Mathf.Max(S(16f), RuntimeHudUIKit.CalcTextWidth(RuntimeHudUIKit.CenterMicroStyle, badgeText) + S(8f));
                    }
                    else if (i == (int)ViewerTab.Snapshots && snapCount > 0)
                    {
                        badgeText = snapCount > 99 ? "99+" : snapCount.ToString();
                        bw = Mathf.Max(S(16f), RuntimeHudUIKit.CalcTextWidth(RuntimeHudUIKit.CenterMicroStyle, badgeText) + S(8f));
                    }
                    mTabBadgeTextsScratch[i] = badgeText;
                    mTabBadgeWidthsScratch[i] = bw;

                    float badgePart = bw > 0f ? (S(4f) + bw) : 0f;
                    contentSum += tw + badgePart;
                }

                float navGap = S(6f);
                float tabPadX = S(10f);
                float idealTotal = contentSum + labels.Length * (tabPadX * 2f) + (labels.Length - 1) * navGap;
                if (idealTotal > availW + 1f)
                {
                    float slack = availW - contentSum;
                    float minNeededSlack = labels.Length * S(6f) + (labels.Length - 1) * S(1.5f);
                    if (slack >= minNeededSlack)
                    {
                        navGap = Mathf.Clamp((slack * 0.14f) / Math.Max(1, labels.Length - 1), S(1.5f), S(6f));
                        tabPadX = Mathf.Clamp((slack - (labels.Length - 1) * navGap) / (labels.Length * 2f), S(3f), S(10f));
                    }
                    else
                    {
                        navGap = S(3f);
                        tabPadX = S(6f);
                    }
                }

                float totalW = 0f;
                for (int i = 0; i < labels.Length; i++)
                {
                    float badgePart = mTabBadgeWidthsScratch[i] > 0f ? (S(4f) + mTabBadgeWidthsScratch[i]) : 0f;
                    mTabWidthsScratch[i] = tabPadX * 2f + mTabTextWidthsScratch[i] + badgePart;
                    totalW += mTabWidthsScratch[i] + (i > 0 ? navGap : 0f);
                }

                mCachedNavGap = navGap;
                mCachedNavTabPadX = tabPadX;
                mCachedNavTotalW = totalW;
                mCachedNavNeedScroll = totalW > availW + 1f;
            }

            float curNavGap = mCachedNavGap;
            float curTabPadX = mCachedNavTabPadX;
            float totalW2 = mCachedNavTotalW;
            bool needNavScroll = mCachedNavNeedScroll;

            Rect stripRect = new Rect(panelRect.x + pad, navY, availW, stripH);
            float dividerY = navY + stripH + S(7f);
            Rect dividerRect = new Rect(panelRect.x + pad, dividerY, availW, 1f);

            // 仅将右上角静态操作按钮组紧密合批烘焙为槽位 0（仅占右半窄条 ~115 KiB，比整宽双行缩小 6 倍）：
            // 动态 FPS 胶囊与当前激活页签改用常驻显存的 4x4 MSAA 九宫贴图直接绘制，切换任意 7 个页签或帧率变色时 0 CPU 重绘、0 Texture2D.Apply 阻塞！
            if (RuntimeHudUIKit.IsRepaintEvent)
            {
                float chromeLeft = opacityRect.x - S(2f);
                float chromeRight = closeRect.xMax + S(2f);
                Rect chromeBounds = new Rect(chromeLeft, startY - S(1f), Mathf.Max(S(32f), chromeRight - chromeLeft), rowH + S(2f));
                RuntimeHudUIKit.BeginTopChromeBatch();
                RuntimeHudUIKit.AddTopChromeItem(closeRect, chromeBounds, RuntimeHudUIKit.ChromeItemKind.ButtonGhost, 9f);
                RuntimeHudUIKit.AddTopChromeItem(closeRect, chromeBounds, RuntimeHudUIKit.ChromeItemKind.CloseIcon, 0f);
                if (!ultraNarrow)
                {
                    RuntimeHudUIKit.AddTopChromeItem(fontPlusRect, chromeBounds, RuntimeHudUIKit.ChromeItemKind.ButtonGhost, 9f);
                    RuntimeHudUIKit.AddTopChromeItem(fontMinusRect, chromeBounds, RuntimeHudUIKit.ChromeItemKind.ButtonGhost, 9f);
                }
                RuntimeHudUIKit.AddTopChromeItem(sizeRect, chromeBounds, RuntimeHudUIKit.ChromeItemKind.ButtonToggledCyan, 9f);
                RuntimeHudUIKit.AddTopChromeItem(opacityRect, chromeBounds, DebugThemePalette.HudOpacityIndex == 0 ? RuntimeHudUIKit.ChromeItemKind.ButtonToggledAmber : RuntimeHudUIKit.ChromeItemKind.ButtonGhost, 9f);
                RuntimeHudUIKit.FlushTopChromeBatch(chromeBounds, mScale);
            }

            // 仅绘制文字与 0 DrawCall 交互点击
            if (GUI.Button(closeRect, GUIContent.none, GUIStyle.none))
            {
                SetOpen(false);
                return dividerY + S(1f);
            }
            if (!ultraNarrow)
            {
                RuntimeHudUIKit.DrawColoredLabel(fontPlusRect, "A+", RuntimeHudUIKit.CenterNormalStyle, DebugThemePalette.TextPrimary);
                if (GUI.Button(fontPlusRect, GUIContent.none, GUIStyle.none)) DebugThemePalette.StepUserUiScale(+1);

                RuntimeHudUIKit.DrawColoredLabel(fontMinusRect, "A-", RuntimeHudUIKit.CenterNormalStyle, DebugThemePalette.TextPrimary);
                if (GUI.Button(fontMinusRect, GUIContent.none, GUIStyle.none)) DebugThemePalette.StepUserUiScale(-1);
            }

            RuntimeHudUIKit.DrawColoredLabel(sizeRect, isFull ? L("大半屏", "Half") : L("全屏", "Full"), RuntimeHudUIKit.CenterNormalStyle, DebugThemePalette.AccentBright);
            if (GUI.Button(sizeRect, GUIContent.none, GUIStyle.none)) DebugThemePalette.ToggleLargeHalfAndFullscreen(persist: true);

            RuntimeHudUIKit.DrawColoredLabel(opacityRect, DebugThemePalette.HudOpacityShortLabel, RuntimeHudUIKit.CenterNormalStyle, DebugThemePalette.HudOpacityIndex == 0 ? DebugThemePalette.AmberText : DebugThemePalette.TextPrimary);
            if (GUI.Button(opacityRect, GUIContent.none, GUIStyle.none)) DebugThemePalette.CycleHudOpacity(persist: true);

            if (showTitle)
            {
                RuntimeHudUIKit.DrawColoredLabel(titleRect, title, RuntimeHudUIKit.TitleStyle, DebugThemePalette.TextPrimary);
            }
            if (showFpsPill && RuntimeHudUIKit.IsRepaintEvent)
            {
                RuntimeHudTone fpsTone = liveFps <= 0.1f
                    ? RuntimeHudTone.Neutral
                    : (liveFps >= 50f ? RuntimeHudTone.Emerald : (liveFps >= 30f ? RuntimeHudTone.Amber : RuntimeHudTone.Crimson));
                int roundedFps = liveFps <= 0.1f ? -1 : Mathf.Clamp(Mathf.RoundToInt(liveFps), 0, 9999);
                if (roundedFps != mCachedHeaderFpsInt || fpsTone != mCachedHeaderFpsTone)
                {
                    mCachedHeaderFpsInt = roundedFps;
                    mCachedHeaderFpsTone = fpsTone;
                    mCachedHeaderFpsRich = "<color=" + RuntimeHudUIKit.GetToneHex(fpsTone) + ">•</color> " + fpsText;
                }
                RuntimeHudUIKit.DrawStatusPillBackground(fpsPillRect, fpsTone);
                RuntimeHudUIKit.DrawColoredLabel(fpsPillRect, mCachedHeaderFpsRich, RuntimeHudUIKit.RichMicroBoldStyle, RuntimeHudUIKit.GetToneText(fpsTone));
            }

            float viewH = needNavScroll ? stripH - S(4f) : stripH;
            Rect viewRect = new Rect(0f, 0f, Mathf.Max(availW, totalW2), viewH);
            if (needNavScroll)
            {
                mTabStripScroll = RuntimeHudUIKit.BeginScrollView(ScrollIdTabs, stripRect, mTabStripScroll, viewRect, mScale, false, false);
            }

            float tx = needNavScroll ? 0f : stripRect.x;
            float ty = needNavScroll ? 0f : stripRect.y;
            float btnH = needNavScroll ? viewH : stripH;
            Color activeTextCol = new Color(0.88f, 0.95f, 1f, 1f);
            Color inactiveTextCol = new Color(0.58f, 0.64f, 0.72f, 1f);

            for (int i = 0; i < labels.Length; i++)
            {
                Rect r = new Rect(tx, ty, mTabWidthsScratch[i], btnH);
                bool active = (int)mCurrentTab == i;
                if (RuntimeHudUIKit.IsRepaintEvent)
                {
                    RuntimeHudUIKit.DrawNavTabBackground(r, active);

                    float labelX = r.x + curTabPadX;
                    RuntimeHudUIKit.DrawColoredLabel(
                        new Rect(labelX, r.y, mTabTextWidthsScratch[i], r.height),
                        labels[i],
                        active ? RuntimeHudUIKit.BoldStyle : RuntimeHudUIKit.BodyStyle,
                        active ? activeTextCol : inactiveTextCol);

                    if (mTabBadgeWidthsScratch[i] > 0f)
                    {
                        float bh = S(15f);
                        float bx = labelX + mTabTextWidthsScratch[i] + S(4f);
                        RuntimeHudTone tone = i == (int)ViewerTab.Console ? RuntimeHudTone.Crimson : RuntimeHudTone.Amber;
                        RuntimeHudUIKit.DrawCapsuleBadge(new Rect(bx, r.y + (r.height - bh) * 0.5f, mTabBadgeWidthsScratch[i], bh), mTabBadgeTextsScratch[i], tone);
                    }
                }

                if (GUI.Button(r, GUIContent.none, GUIStyle.none))
                {
                    ViewerTab nextTab = (ViewerTab)i;
                    if (nextTab != mCurrentTab)
                    {
                        mCurrentTab = nextTab;
                        mSecondaryScroll = Vector2.zero;
                        mPerfBodyScroll = Vector2.zero;
                        RuntimeHudUIKit.ResetDragScrollState();
                        if (nextTab == ViewerTab.Files)
                        {
                            RefreshFilesListAsync();
                        }
                        else if (nextTab == ViewerTab.Watch)
                        {
                            mWatchCacheDirty = true;
                        }
                        else if (nextTab == ViewerTab.Modules)
                        {
                            mModulesCacheDirty = true;
                        }
                        else if (nextTab == ViewerTab.System)
                        {
                            mSysInfoDirty = true;
                        }
                    }
                }

                tx += mTabWidthsScratch[i] + curNavGap;
            }

            if (needNavScroll)
            {
                RuntimeHudUIKit.EndScrollView();
            }

            RuntimeHudUIKit.DrawHorizontalDivider(dividerRect);

            return dividerY + S(1f);
        }

        // ==================== 1. Console（日志）页 ====================

        private void DrawConsoleTab(Rect area)
        {
            float y = area.y;
            float logicalW = area.width / mScale;
            bool wide = Screen.width > Screen.height && logicalW >= 660f;
            bool iconOnly = logicalW < 330f;
            float ctrlH = S(31f);
            float gap = S(5f);

            // 第 1 行：深色磨砂搜索框 + 清晰文字胶囊按钮（折叠 / 跟随 / 清空 / 导出）
            // 第 2 行：全圆角语义计数筛选胶囊 —— 与第 1 行合批为 1 次 GUI.DrawTexture（槽位 1，再省 ~12 DrawCalls）
            string txtCollapse = L("折叠", "Fold");
            string txtFollow = mStore.PauseScroll ? L("暂停", "Hold") : L("跟随", "Live");
            string txtClear = L("清空", "Clr");
            string txtExport;
            if (mExportStatus == DebugExportStatus.Running)
            {
                int pct = Mathf.Clamp((int)(mExportProgress * 100f), 0, 100);
                if (pct != mCachedExportPct)
                {
                    mCachedExportPct = pct;
                    mCachedExportPctText = pct + "%";
                }
                txtExport = mCachedExportPctText;
            }
            else
            {
                txtExport = L("导出", "Exp");
            }

            float btnCollapseW = iconOnly ? S(30f) : S(42f);
            float btnPauseW = iconOnly ? S(30f) : S(42f);
            float btnClearW = iconOnly ? S(30f) : S(40f);
            float btnExportW = mExportStatus == DebugExportStatus.Running ? S(56f) : (iconOnly ? S(30f) : S(44f));
            float actionsTotalW = btnCollapseW + btnPauseW + btnClearW + btnExportW + gap * 4f;

            float searchW = Mathf.Max(S(100f), area.width - actionsTotalW);
            Rect searchRect = new Rect(area.x, y, searchW, ctrlH);
            float bx = area.x + searchW + gap;
            Rect collapseRect = new Rect(bx, y, btnCollapseW, ctrlH); bx += btnCollapseW + gap;
            Rect pauseRect = new Rect(bx, y, btnPauseW, ctrlH); bx += btnPauseW + gap;
            Rect clearRect = new Rect(bx, y, btnClearW, ctrlH); bx += btnClearW + gap;
            Rect exportRect = new Rect(bx, y, btnExportW, ctrlH);

            float filterY = y + ctrlH + S(7f);
            float pillH = S(24f);
            bool allLevelsOn = mStore.Filter.ShowTrace && mStore.Filter.ShowDebug && mStore.Filter.ShowInfo
                               && mStore.Filter.ShowWarning && mStore.Filter.ShowError && mStore.Filter.ShowFatal;

            bool curAscii = RuntimeHudUIKit.UseAsciiLabels;
            if (mStore.StoredCount != mCachedStoredCount || curAscii != mCachedAllAscii)
            {
                mCachedStoredCount = mStore.StoredCount;
                mCachedAllAscii = curAscii;
                mCachedAllLbl = $"{L("全部", "ALL")} {mCachedStoredCount}";
            }
            if (mStore.ErrorBadgeCount != mCachedErrCount)
            {
                mCachedErrCount = mStore.ErrorBadgeCount;
                mCachedErrLbl = $"ERR {mCachedErrCount}";
                string hex = RuntimeHudUIKit.GetToneHex(RuntimeHudTone.Crimson);
                mCachedErrRichOn = "<color=" + hex + ">•</color> " + mCachedErrLbl;
                mCachedErrRichOff = "<color=" + hex + "B8>•</color> " + mCachedErrLbl;
            }
            if (mStore.WarningBadgeCount != mCachedWrnCount)
            {
                mCachedWrnCount = mStore.WarningBadgeCount;
                mCachedWrnLbl = $"WRN {mCachedWrnCount}";
                string hex = RuntimeHudUIKit.GetToneHex(RuntimeHudTone.Amber);
                mCachedWrnRichOn = "<color=" + hex + ">•</color> " + mCachedWrnLbl;
                mCachedWrnRichOff = "<color=" + hex + "B8>•</color> " + mCachedWrnLbl;
            }
            if (mStore.InfoBadgeCount != mCachedInfCount)
            {
                mCachedInfCount = mStore.InfoBadgeCount;
                mCachedInfLbl = $"INF {mCachedInfCount}";
                string hex = RuntimeHudUIKit.GetToneHex(RuntimeHudTone.Cyan);
                mCachedInfRichOn = "<color=" + hex + ">•</color> " + mCachedInfLbl;
                mCachedInfRichOff = "<color=" + hex + "B8>•</color> " + mCachedInfLbl;
            }
            if (mStore.DebugBadgeCount != mCachedDbgCount)
            {
                mCachedDbgCount = mStore.DebugBadgeCount;
                mCachedDbgLbl = $"DBG {mCachedDbgCount}";
                string hex = RuntimeHudUIKit.GetToneHex(RuntimeHudTone.Indigo);
                mCachedDbgRichOn = "<color=" + hex + ">•</color> " + mCachedDbgLbl;
                mCachedDbgRichOff = "<color=" + hex + "B8>•</color> " + mCachedDbgLbl;
            }
            if (mStore.TraceBadgeCount != mCachedTrcCount)
            {
                mCachedTrcCount = mStore.TraceBadgeCount;
                mCachedTrcLbl = $"TRC {mCachedTrcCount}";
                string hex = RuntimeHudUIKit.GetToneHex(RuntimeHudTone.Neutral);
                mCachedTrcRichOn = "<color=" + hex + ">•</color> " + mCachedTrcLbl;
                mCachedTrcRichOff = "<color=" + hex + "B8>•</color> " + mCachedTrcLbl;
            }

            bool hasMod = !string.IsNullOrEmpty(mStore.Filter.ModuleFilter);
            if (!ReferenceEquals(mStore.Filter.ModuleFilter, mCachedPillModFilterRef) || curAscii != mCachedPillModAscii || string.IsNullOrEmpty(mCachedPillModLabel))
            {
                mCachedPillModFilterRef = mStore.Filter.ModuleFilter;
                mCachedPillModAscii = curAscii;
                mCachedPillModLabel = hasMod
                    ? $"{L("模块", "Mod")}:{mStore.Filter.ModuleFilter} ×"
                    : L("模块:全部 ▾", "Mod:All v");
                mCachedPillFontPx = -1; // 强制重新测量模块胶囊宽度
            }
            string lblMod = mCachedPillModLabel;

            // 按数字位数分桶（1/2/3/4位）锁定 6 颗数值筛选胶囊宽度，彻底消除持续打日志时 1MiB 顶栏贴图逐帧 CPU 重绘与 GPU 上传
            int bAll = RuntimeHudUIKit.GetDigitBucket(mCachedStoredCount);
            int bErr = RuntimeHudUIKit.GetDigitBucket(mCachedErrCount);
            int bWrn = RuntimeHudUIKit.GetDigitBucket(mCachedWrnCount);
            int bInf = RuntimeHudUIKit.GetDigitBucket(mCachedInfCount);
            int bDbg = RuntimeHudUIKit.GetDigitBucket(mCachedDbgCount);
            int bTrc = RuntimeHudUIKit.GetDigitBucket(mCachedTrcCount);
            int pillFontPx = RuntimeHudUIKit.CenterMicroStyle.fontSize;
            if (pillFontPx != mCachedPillFontPx
                || bAll != mCachedAllBucket || bErr != mCachedErrBucket || bWrn != mCachedWrnBucket
                || bInf != mCachedInfBucket || bDbg != mCachedDbgBucket || bTrc != mCachedTrcBucket)
            {
                mCachedPillFontPx = pillFontPx;
                mCachedAllBucket = bAll;
                mCachedErrBucket = bErr;
                mCachedWrnBucket = bWrn;
                mCachedInfBucket = bInf;
                mCachedDbgBucket = bDbg;
                mCachedTrcBucket = bTrc;
                mCachedWAll = RuntimeHudUIKit.MeasurePillWidth($"{L("全部", "ALL")} {RuntimeHudUIKit.GetDigitTemplate(bAll)}", hasDot: false, mScale);
                mCachedWErr = RuntimeHudUIKit.MeasurePillWidth("ERR " + RuntimeHudUIKit.GetDigitTemplate(bErr), hasDot: true, mScale);
                mCachedWWrn = RuntimeHudUIKit.MeasurePillWidth("WRN " + RuntimeHudUIKit.GetDigitTemplate(bWrn), hasDot: true, mScale);
                mCachedWInf = RuntimeHudUIKit.MeasurePillWidth("INF " + RuntimeHudUIKit.GetDigitTemplate(bInf), hasDot: true, mScale);
                mCachedWDbg = RuntimeHudUIKit.MeasurePillWidth("DBG " + RuntimeHudUIKit.GetDigitTemplate(bDbg), hasDot: true, mScale);
                mCachedWTrc = RuntimeHudUIKit.MeasurePillWidth("TRC " + RuntimeHudUIKit.GetDigitTemplate(bTrc), hasDot: true, mScale);
                mCachedWMod = RuntimeHudUIKit.MeasurePillWidth(lblMod, hasDot: false, mScale) + S(4f);
            }

            float wAll = mCachedWAll;
            float wErr = mCachedWErr;
            float wWrn = mCachedWWrn;
            float wInf = mCachedWInf;
            float wDbg = mCachedWDbg;
            float wTrc = mCachedWTrc;
            float wMod = mCachedWMod;
            float pillsTotalW = wAll + wErr + wWrn + wInf + wDbg + wTrc + wMod + gap * 6f;
            bool needFilterScroll = pillsTotalW > area.width + 1f;

            bool errOn = !allLevelsOn && (mStore.Filter.ShowError || mStore.Filter.ShowFatal);
            bool wrnOn = !allLevelsOn && mStore.Filter.ShowWarning;
            bool infOn = !allLevelsOn && mStore.Filter.ShowInfo;
            bool dbgOn = !allLevelsOn && mStore.Filter.ShowDebug;
            bool trcOn = !allLevelsOn && mStore.Filter.ShowTrace;

            // 合批烘焙工具栏 +（非滚动时）全部 7 颗筛选胶囊为单张纹理（仅 Repaint 阶段执行，拖拽滚动 0 哈希开销）
            if (RuntimeHudUIKit.IsRepaintEvent)
            {
                bool searchFocused = GUI.GetNameOfFocusedControl() == SearchControlName;
                float chromeBottom = needFilterScroll ? (y + ctrlH + S(2f)) : (filterY + pillH + S(2f));
                Rect consoleChromeBounds = new Rect(area.x - S(1f), y - S(1f), area.width + S(2f), chromeBottom - (y - S(1f)));
                RuntimeHudUIKit.BeginTopChromeBatch();
                RuntimeHudUIKit.AddTopChromeItem(searchRect, consoleChromeBounds, searchFocused ? RuntimeHudUIKit.ChromeItemKind.InputFocused : RuntimeHudUIKit.ChromeItemKind.InputBox, 9f);
                float searchIconSz = S(13.5f);
                RuntimeHudUIKit.AddTopChromeItem(
                    new Rect(searchRect.x + S(9f), searchRect.y + (searchRect.height - searchIconSz) * 0.5f, searchIconSz, searchIconSz),
                    consoleChromeBounds,
                    RuntimeHudUIKit.ChromeItemKind.SearchIcon,
                    0f,
                    searchFocused ? RuntimeHudTone.Cyan : RuntimeHudTone.Neutral);
                RuntimeHudUIKit.AddTopChromeItem(collapseRect, consoleChromeBounds, mStore.Filter.CollapseDuplicates ? RuntimeHudUIKit.ChromeItemKind.ButtonToggledCyan : RuntimeHudUIKit.ChromeItemKind.ButtonGhost, 9f);
                RuntimeHudUIKit.AddTopChromeItem(pauseRect, consoleChromeBounds, mStore.PauseScroll ? RuntimeHudUIKit.ChromeItemKind.ButtonToggledAmber : RuntimeHudUIKit.ChromeItemKind.ButtonGhost, 9f);
                RuntimeHudUIKit.AddTopChromeItem(clearRect, consoleChromeBounds, RuntimeHudUIKit.ChromeItemKind.ButtonGhost, 9f);
                RuntimeHudUIKit.AddTopChromeItem(exportRect, consoleChromeBounds, mExportStatus == DebugExportStatus.Running ? RuntimeHudUIKit.ChromeItemKind.ButtonDangerGhost : RuntimeHudUIKit.ChromeItemKind.ButtonToggledCyan, 9f);

                if (!needFilterScroll)
                {
                    float px = area.x;
                    RuntimeHudUIKit.AddTopChromeItem(new Rect(px, filterY, wAll, pillH), consoleChromeBounds, allLevelsOn ? RuntimeHudUIKit.ChromeItemKind.PillOn : RuntimeHudUIKit.ChromeItemKind.PillOff, 11.5f, RuntimeHudTone.Cyan); px += wAll + gap;
                    RuntimeHudUIKit.AddTopChromeItem(new Rect(px, filterY, wErr, pillH), consoleChromeBounds, errOn ? RuntimeHudUIKit.ChromeItemKind.PillOn : RuntimeHudUIKit.ChromeItemKind.PillOff, 11.5f, RuntimeHudTone.Crimson); px += wErr + gap;
                    RuntimeHudUIKit.AddTopChromeItem(new Rect(px, filterY, wWrn, pillH), consoleChromeBounds, wrnOn ? RuntimeHudUIKit.ChromeItemKind.PillOn : RuntimeHudUIKit.ChromeItemKind.PillOff, 11.5f, RuntimeHudTone.Amber); px += wWrn + gap;
                    RuntimeHudUIKit.AddTopChromeItem(new Rect(px, filterY, wInf, pillH), consoleChromeBounds, infOn ? RuntimeHudUIKit.ChromeItemKind.PillOn : RuntimeHudUIKit.ChromeItemKind.PillOff, 11.5f, RuntimeHudTone.Cyan); px += wInf + gap;
                    RuntimeHudUIKit.AddTopChromeItem(new Rect(px, filterY, wDbg, pillH), consoleChromeBounds, dbgOn ? RuntimeHudUIKit.ChromeItemKind.PillOn : RuntimeHudUIKit.ChromeItemKind.PillOff, 11.5f, RuntimeHudTone.Indigo); px += wDbg + gap;
                    RuntimeHudUIKit.AddTopChromeItem(new Rect(px, filterY, wTrc, pillH), consoleChromeBounds, trcOn ? RuntimeHudUIKit.ChromeItemKind.PillOn : RuntimeHudUIKit.ChromeItemKind.PillOff, 11.5f, RuntimeHudTone.Neutral); px += wTrc + gap;
                    RuntimeHudUIKit.AddTopChromeItem(new Rect(px, filterY, wMod, pillH), consoleChromeBounds, (hasMod || mModulePickerOpen) ? RuntimeHudUIKit.ChromeItemKind.PillOn : RuntimeHudUIKit.ChromeItemKind.PillOff, 11.5f, hasMod ? RuntimeHudTone.Amber : RuntimeHudTone.Neutral);
                }
                RuntimeHudUIKit.FlushTopChromeBatch(consoleChromeBounds, mScale, slotIndex: 1);
            }

            // 仅渲染文字输入与 0 DrawCall 隐形交互热区
            string newKw = RuntimeHudUIKit.DrawSearchFieldInputOnly(
                searchRect,
                mStore.Filter.SearchKeyword,
                SearchControlName,
                L("搜索日志、模块、堆栈...", "Search logs, module, stack..."),
                mScale,
                out bool cleared);
            if (cleared || !string.Equals(newKw, mStore.Filter.SearchKeyword, StringComparison.Ordinal))
            {
                mStore.Filter.SearchKeyword = newKw;
                mSelectedSequenceId = long.MinValue;
                mStore.MarkFilterDirty();
            }

            if (RuntimeHudUIKit.DrawButtonContentAndHit(
                collapseRect,
                iconOnly ? null : txtCollapse,
                mStore.Filter.CollapseDuplicates ? RuntimeHudButtonStyle.ToggledCyan : RuntimeHudButtonStyle.Ghost,
                mScale,
                iconOnly ? (DebugIconId?)DebugIconId.Filter : null))
            {
                mStore.Filter.CollapseDuplicates = !mStore.Filter.CollapseDuplicates;
                mSelectedSequenceId = long.MinValue;
                mStore.MarkFilterDirty();
            }

            if (RuntimeHudUIKit.DrawButtonContentAndHit(
                pauseRect,
                iconOnly ? null : txtFollow,
                mStore.PauseScroll ? RuntimeHudButtonStyle.ToggledAmber : RuntimeHudButtonStyle.Ghost,
                mScale,
                iconOnly ? (DebugIconId?)(mStore.PauseScroll ? DebugIconId.Play : DebugIconId.Pause) : null))
            {
                mStore.PauseScroll = !mStore.PauseScroll;
                if (!mStore.PauseScroll)
                {
                    mScrollToBottomPending = true;
                }
            }

            if (RuntimeHudUIKit.DrawButtonContentAndHit(
                clearRect,
                iconOnly ? null : txtClear,
                RuntimeHudButtonStyle.Ghost,
                mScale,
                iconOnly ? (DebugIconId?)DebugIconId.Trash : null))
            {
                mStore.ClearAll();
                mSelectedSequenceId = long.MinValue;
                mDetailCacheSeqId = long.MinValue;
            }

            if (mExportStatus == DebugExportStatus.Running)
            {
                if (RuntimeHudUIKit.DrawButtonContentAndHit(exportRect, txtExport, RuntimeHudButtonStyle.DangerGhost, mScale))
                {
                    CancelActiveExport();
                }
            }
            else if (RuntimeHudUIKit.DrawButtonContentAndHit(
                exportRect,
                iconOnly ? null : txtExport,
                RuntimeHudButtonStyle.ToggledCyan,
                mScale,
                iconOnly ? (DebugIconId?)DebugIconId.Export : null))
            {
                StartConsoleExport();
            }

            // 第 2 行：筛选胶囊文字与点击热区（非滚动时直接复用上方合批纹理，零额外 DrawCall）
            y = DrawConsoleFilterStrip(
                area, filterY, pillH, gap,
                allLevelsOn, errOn, wrnOn, infOn, dbgOn, trcOn, hasMod, lblMod,
                wAll, wErr, wWrn, wInf, wDbg, wTrc, wMod, pillsTotalW, needFilterScroll);

            if (mModulePickerOpen)
            {
                y = DrawModuleQuickPickerStrip(area, y);
            }

            // 底部 1 行极简状态遥测条（留足行高与上下呼吸边距，杜绝底边裁切或负高度详情区）
            float footerH = S(22f);
            float bodyTop = y;
            float bodyH = Mathf.Max(0f, area.yMax - bodyTop - footerH - S(10f));

            ViewerDisplayRow selectedRow = ResolveSelectedLogRow();
            bool hasDetail = selectedRow != null;
            if (hasDetail && wide && bodyH >= S(60f))
            {
                float listW = Mathf.Floor(area.width * 0.58f);
                float detailW = area.width - listW - S(8f);
                Rect listRect = new Rect(area.x, bodyTop, listW, bodyH);
                Rect detailRect = new Rect(listRect.xMax + S(8f), bodyTop, detailW, bodyH);
                DrawVirtualizedLogCards(listRect);
                // 列表点击可能在本帧取消选中或触发重建，渲染详情前必须重新解析
                ViewerDisplayRow activeRow = ResolveSelectedLogRow();
                if (activeRow != null)
                {
                    DrawSelectedLogDetailCard(detailRect, activeRow);
                }
            }
            else if (hasDetail && bodyH >= S(120f))
            {
                float maxDetailH = Mathf.Max(0f, bodyH - S(56f) - S(8f));
                float detailH = Mathf.Min(Mathf.Clamp(bodyH * 0.34f, S(96f), S(196f)), maxDetailH);
                float listH = Mathf.Max(S(56f), bodyH - detailH - S(8f));
                float actualDetailH = Mathf.Max(0f, bodyH - listH - S(8f));
                Rect listRect = new Rect(area.x, bodyTop, area.width, listH);
                DrawVirtualizedLogCards(listRect);
                if (actualDetailH >= S(56f))
                {
                    ViewerDisplayRow activeRow = ResolveSelectedLogRow();
                    if (activeRow != null)
                    {
                        Rect detailRect = new Rect(area.x, listRect.yMax + S(8f), area.width, actualDetailH);
                        DrawSelectedLogDetailCard(detailRect, activeRow);
                    }
                }
            }
            else if (bodyH > 0f)
            {
                DrawVirtualizedLogCards(new Rect(area.x, bodyTop, area.width, bodyH));
            }

            if (RuntimeHudUIKit.IsRepaintEvent)
            {
                float footerY = area.yMax - footerH + S(2f);
                RuntimeHudUIKit.DrawHorizontalDivider(new Rect(area.x, footerY - S(4f), area.width, 1f));
                string statsLine = GetCachedFooterStatsLine();

                string rightHint = string.IsNullOrEmpty(mExportMessage) ? L("点击日志看堆栈", "Tap log for stack") : string.Empty;
                float hintW = 0f;
                if (!string.IsNullOrEmpty(rightHint))
                {
                    int microPx = RuntimeHudUIKit.MicroStyle.fontSize;
                    if (microPx != mCachedFooterHintFontPx || curAscii != mCachedFooterHintAscii)
                    {
                        mCachedFooterHintFontPx = microPx;
                        mCachedFooterHintAscii = curAscii;
                        mCachedFooterHintW = RuntimeHudUIKit.CalcTextWidth(RuntimeHudUIKit.MicroStyle, rightHint);
                    }
                    hintW = mCachedFooterHintW + S(6f);
                }

                if (hintW > 0f && area.width > hintW + S(160f))
                {
                    RuntimeHudUIKit.DrawColoredLabel(new Rect(area.x, footerY, area.width - hintW - S(8f), footerH), statsLine, RuntimeHudUIKit.MicroStyle, DebugThemePalette.TextMuted);
                    RuntimeHudUIKit.DrawColoredLabel(new Rect(area.xMax - hintW, footerY, hintW, footerH), rightHint, RuntimeHudUIKit.MicroStyle, new Color(0.40f, 0.91f, 0.98f, 0.78f));
                }
                else
                {
                    RuntimeHudUIKit.DrawColoredLabel(new Rect(area.x, footerY, area.width, footerH), statsLine, RuntimeHudUIKit.MicroStyle, DebugThemePalette.TextMuted);
                }
            }
        }

        private ViewerDisplayRow ResolveSelectedLogRow()
        {
            if (mSelectedSequenceId == long.MinValue)
            {
                return null;
            }

            IReadOnlyList<ViewerDisplayRow> rows = mStore.DisplayRows;
            for (int i = rows.Count - 1; i >= 0; i--)
            {
                ViewerDisplayRow row = rows[i];
                if (row != null && row.Record != null && row.Record.SequenceId == mSelectedSequenceId)
                {
                    return row;
                }
            }

            return null;
        }

        private int ResolveSelectedSnapshotIndex(List<ExceptionSnapshotRecord> snapshots)
        {
            if (string.IsNullOrEmpty(mSelectedSnapshotId) || snapshots == null)
            {
                return -1;
            }

            for (int i = snapshots.Count - 1; i >= 0; i--)
            {
                if (string.Equals(snapshots[i].SnapshotId, mSelectedSnapshotId, StringComparison.Ordinal))
                {
                    return i;
                }
            }

            return -1;
        }

        private string GetCachedFooterStatsLine()
        {
            int disp = mStore.DisplayRowCount;
            int stored = mStore.StoredCount;
            int coll = mStore.CollapsedHiddenCount;
            long rate = Debuger.RateLimitSuppressedCount;
            long drop = mStore.TotalDroppedCount;
            bool filtering = mStore.IsFilteringInProgress;
            bool useAscii = RuntimeHudUIKit.UseAsciiLabels;
            string expMsg = mExportMessage;

            if (disp != mCachedStatsDisplay || stored != mCachedStatsStored || coll != mCachedStatsCollapsed
                || rate != mCachedStatsRateLimit || drop != mCachedStatsDropped || filtering != mCachedStatsFiltering
                || useAscii != mCachedStatsAscii
                || !string.Equals(expMsg, mCachedStatsExportMsg, StringComparison.Ordinal))
            {
                mCachedStatsDisplay = disp;
                mCachedStatsStored = stored;
                mCachedStatsCollapsed = coll;
                mCachedStatsRateLimit = rate;
                mCachedStatsDropped = drop;
                mCachedStatsFiltering = filtering;
                mCachedStatsAscii = useAscii;
                mCachedStatsExportMsg = expMsg;

                string line = useAscii
                    ? $"{disp}/{stored} shown · Fold {coll} · Limit {rate} · Drop {drop}"
                    : $"显示 {disp}/{stored} · 折叠 {coll} · 限频 {rate} · 丢弃 {drop}";
                if (filtering) line += L(" · 筛选中...", " · Filtering...");
                if (!string.IsNullOrEmpty(expMsg)) line += " · " + expMsg;
                mCachedStatsLine = line;
            }

            return mCachedStatsLine;
        }

        private float DrawConsoleFilterStrip(
            Rect area, float y, float pillH, float gap,
            bool allLevelsOn, bool errOn, bool wrnOn, bool infOn, bool dbgOn, bool trcOn, bool hasMod, string lblMod,
            float wAll, float wErr, float wWrn, float wInf, float wDbg, float wTrc, float wMod,
            float totalW, bool needScroll)
        {
            float stripH = needScroll ? pillH + S(5f) : pillH;
            Rect stripRect = new Rect(area.x, y, area.width, stripH);

            if (needScroll)
            {
                mFilterStripScroll = RuntimeHudUIKit.BeginScrollView(ScrollIdFilters, stripRect, mFilterStripScroll, new Rect(0f, 0f, totalW, pillH), mScale, false, false);
            }

            float cx = needScroll ? 0f : area.x;
            float cy = needScroll ? 0f : y;

            bool clickAll = needScroll
                ? RuntimeHudUIKit.DrawFilterPill(new Rect(cx, cy, wAll, pillH), mCachedAllLbl, RuntimeHudTone.Cyan, allLevelsOn, showDot: false, mScale)
                : RuntimeHudUIKit.DrawFilterPillLabelAndHit(new Rect(cx, cy, wAll, pillH), mCachedAllLbl, RuntimeHudTone.Cyan, allLevelsOn, showDot: false);
            if (clickAll) SetAllLevels(true);
            cx += wAll + gap;

            bool clickErr = needScroll
                ? RuntimeHudUIKit.DrawPreformattedFilterPill(new Rect(cx, cy, wErr, pillH), errOn ? mCachedErrRichOn : mCachedErrRichOff, RuntimeHudTone.Crimson, errOn)
                : RuntimeHudUIKit.DrawPreformattedPillLabelAndHit(new Rect(cx, cy, wErr, pillH), errOn ? mCachedErrRichOn : mCachedErrRichOff, RuntimeHudTone.Crimson, errOn);
            if (clickErr) ToggleLevelFilterSmart(isErr: true, isWrn: false, isInf: false, isDbg: false, isTrc: false);
            cx += wErr + gap;

            bool clickWrn = needScroll
                ? RuntimeHudUIKit.DrawPreformattedFilterPill(new Rect(cx, cy, wWrn, pillH), wrnOn ? mCachedWrnRichOn : mCachedWrnRichOff, RuntimeHudTone.Amber, wrnOn)
                : RuntimeHudUIKit.DrawPreformattedPillLabelAndHit(new Rect(cx, cy, wWrn, pillH), wrnOn ? mCachedWrnRichOn : mCachedWrnRichOff, RuntimeHudTone.Amber, wrnOn);
            if (clickWrn) ToggleLevelFilterSmart(isErr: false, isWrn: true, isInf: false, isDbg: false, isTrc: false);
            cx += wWrn + gap;

            bool clickInf = needScroll
                ? RuntimeHudUIKit.DrawPreformattedFilterPill(new Rect(cx, cy, wInf, pillH), infOn ? mCachedInfRichOn : mCachedInfRichOff, RuntimeHudTone.Cyan, infOn)
                : RuntimeHudUIKit.DrawPreformattedPillLabelAndHit(new Rect(cx, cy, wInf, pillH), infOn ? mCachedInfRichOn : mCachedInfRichOff, RuntimeHudTone.Cyan, infOn);
            if (clickInf) ToggleLevelFilterSmart(isErr: false, isWrn: false, isInf: true, isDbg: false, isTrc: false);
            cx += wInf + gap;

            bool clickDbg = needScroll
                ? RuntimeHudUIKit.DrawPreformattedFilterPill(new Rect(cx, cy, wDbg, pillH), dbgOn ? mCachedDbgRichOn : mCachedDbgRichOff, RuntimeHudTone.Indigo, dbgOn)
                : RuntimeHudUIKit.DrawPreformattedPillLabelAndHit(new Rect(cx, cy, wDbg, pillH), dbgOn ? mCachedDbgRichOn : mCachedDbgRichOff, RuntimeHudTone.Indigo, dbgOn);
            if (clickDbg) ToggleLevelFilterSmart(isErr: false, isWrn: false, isInf: false, isDbg: true, isTrc: false);
            cx += wDbg + gap;

            bool clickTrc = needScroll
                ? RuntimeHudUIKit.DrawPreformattedFilterPill(new Rect(cx, cy, wTrc, pillH), trcOn ? mCachedTrcRichOn : mCachedTrcRichOff, RuntimeHudTone.Neutral, trcOn)
                : RuntimeHudUIKit.DrawPreformattedPillLabelAndHit(new Rect(cx, cy, wTrc, pillH), trcOn ? mCachedTrcRichOn : mCachedTrcRichOff, RuntimeHudTone.Neutral, trcOn);
            if (clickTrc) ToggleLevelFilterSmart(isErr: false, isWrn: false, isInf: false, isDbg: false, isTrc: true);
            cx += wTrc + gap;

            bool clickMod = needScroll
                ? RuntimeHudUIKit.DrawFilterPill(new Rect(cx, cy, wMod, pillH), lblMod, hasMod ? RuntimeHudTone.Amber : RuntimeHudTone.Neutral, hasMod || mModulePickerOpen, showDot: false, mScale)
                : RuntimeHudUIKit.DrawFilterPillLabelAndHit(new Rect(cx, cy, wMod, pillH), lblMod, hasMod ? RuntimeHudTone.Amber : RuntimeHudTone.Neutral, hasMod || mModulePickerOpen, showDot: false);
            if (clickMod)
            {
                if (hasMod)
                {
                    mStore.Filter.ModuleFilter = string.Empty;
                    mStore.MarkFilterDirty();
                    mModulePickerOpen = false;
                }
                else
                {
                    mModulePickerOpen = !mModulePickerOpen;
                }
            }

            if (needScroll)
            {
                RuntimeHudUIKit.EndScrollView();
            }

            return y + stripH + S(7f);
        }

        private float DrawModuleQuickPickerStrip(Rect area, float y)
        {
            IReadOnlyList<string> modules = mStore.GetKnownModulesCached();
            float barH = S(26f);
            float gap = S(5f);

            if (modules.Count == 0)
            {
                RuntimeHudUIKit.DrawColoredLabel(new Rect(area.x + S(2f), y, area.width, barH), L("暂无带模块标签的日志（通过 Debuger.GetLogger(\"模块\") 输出后显示）", "No module tags yet (use Debuger.GetLogger(\"Mod\"))"), RuntimeHudUIKit.MicroStyle, DebugThemePalette.TextMuted);
                return y + barH + S(4f);
            }

            string allLbl = L("全部模块", "All Modules");
            bool curAscii = RuntimeHudUIKit.UseAsciiLabels;
            int pillPx = RuntimeHudUIKit.CenterMicroStyle.fontSize;
            if (modules.Count != mCachedModPickerCount || pillPx != mCachedModPickerFontPx || curAscii != mCachedModPickerAscii)
            {
                mCachedModPickerCount = modules.Count;
                mCachedModPickerFontPx = pillPx;
                mCachedModPickerAscii = curAscii;
                mCachedModPickerAllW = RuntimeHudUIKit.MeasurePillWidth(allLbl, false, mScale);
                mCachedModPickerWidths.Clear();
                float sum = mCachedModPickerAllW;
                for (int i = 0; i < modules.Count; i++)
                {
                    float w = RuntimeHudUIKit.MeasurePillWidth(modules[i], false, mScale);
                    mCachedModPickerWidths.Add(w);
                    sum += gap + w;
                }
                mCachedModPickerTotalW = sum;
            }

            float totalW = mCachedModPickerTotalW;
            bool needScroll = totalW > area.width + 1f;
            float stripH = needScroll ? barH + S(4f) : barH;
            Rect stripRect = new Rect(area.x, y, area.width, stripH);

            if (needScroll)
            {
                mModuleStripScroll = RuntimeHudUIKit.BeginScrollView(ScrollIdModules, stripRect, mModuleStripScroll, new Rect(0f, 0f, totalW, barH), mScale, false, false);
            }

            float cx = needScroll ? 0f : area.x;
            float cy = needScroll ? 0f : y;

            float allW = mCachedModPickerAllW;
            if (RuntimeHudUIKit.DrawFilterPill(new Rect(cx, cy, allW, S(22f)), allLbl, RuntimeHudTone.Cyan, string.IsNullOrEmpty(mStore.Filter.ModuleFilter), false, mScale))
            {
                mStore.Filter.ModuleFilter = string.Empty;
                mStore.MarkFilterDirty();
                mModulePickerOpen = false;
            }
            cx += allW + gap;

            for (int i = 0; i < modules.Count; i++)
            {
                string mod = modules[i];
                float mw = i < mCachedModPickerWidths.Count ? mCachedModPickerWidths[i] : RuntimeHudUIKit.MeasurePillWidth(mod, false, mScale);
                bool active = string.Equals(mStore.Filter.ModuleFilter, mod, StringComparison.OrdinalIgnoreCase);
                if (RuntimeHudUIKit.DrawFilterPill(new Rect(cx, cy, mw, S(22f)), mod, RuntimeHudTone.Amber, active, false, mScale))
                {
                    mStore.Filter.ModuleFilter = active ? string.Empty : mod;
                    mStore.MarkFilterDirty();
                    mModulePickerOpen = false;
                }
                cx += mw + gap;
            }

            if (needScroll)
            {
                RuntimeHudUIKit.EndScrollView();
            }

            return y + stripH + S(5f);
        }

        private void SetAllLevels(bool on)
        {
            mStore.Filter.ShowTrace = on;
            mStore.Filter.ShowDebug = on;
            mStore.Filter.ShowInfo = on;
            mStore.Filter.ShowWarning = on;
            mStore.Filter.ShowError = on;
            mStore.Filter.ShowFatal = on;
            mSelectedSequenceId = long.MinValue;
            mStore.MarkFilterDirty();
        }

        private void ToggleLevelFilterSmart(bool isErr, bool isWrn, bool isInf, bool isDbg, bool isTrc)
        {
            ViewerFilterState f = mStore.Filter;
            bool allOn = f.ShowTrace && f.ShowDebug && f.ShowInfo && f.ShowWarning && f.ShowError && f.ShowFatal;
            if (allOn)
            {
                f.ShowTrace = isTrc;
                f.ShowDebug = isDbg;
                f.ShowInfo = isInf;
                f.ShowWarning = isWrn;
                f.ShowError = isErr;
                f.ShowFatal = isErr;
            }
            else
            {
                if (isErr) { bool next = !(f.ShowError || f.ShowFatal); f.ShowError = next; f.ShowFatal = next; }
                if (isWrn) f.ShowWarning = !f.ShowWarning;
                if (isInf) f.ShowInfo = !f.ShowInfo;
                if (isDbg) f.ShowDebug = !f.ShowDebug;
                if (isTrc) f.ShowTrace = !f.ShowTrace;

                if (!f.ShowTrace && !f.ShowDebug && !f.ShowInfo && !f.ShowWarning && !f.ShowError && !f.ShowFatal)
                {
                    f.ShowTrace = f.ShowDebug = f.ShowInfo = f.ShowWarning = f.ShowError = f.ShowFatal = true;
                }
            }

            mSelectedSequenceId = long.MinValue;
            mStore.MarkFilterDirty();
        }

        private void DrawVirtualizedLogCards(Rect listRect)
        {
            IReadOnlyList<ViewerDisplayRow> rows = mStore.DisplayRows;
            bool compactLandscape = Screen.width > Screen.height;
            float cardH = compactLandscape ? S(47f) : S(66f);
            float cardGap = compactLandscape ? S(4f) : S(6f);
            float stride = cardH + cardGap;

            float contentHeight = rows.Count > 0 ? rows.Count * stride : listRect.height;
            float maxScrollY = Mathf.Max(0f, contentHeight - listRect.height);

            // 预计算悬浮「定位最新」按钮并在进入 ScrollView 之前优先抢占点击，杜绝点透到底下日志卡片引发双击越界
            bool showJump = mStore.PauseScroll && mStore.UnseenWhilePaused > 0;
            string jumpTxt = null;
            Rect jumpRect = default;
            bool jumpHovered = false;
            if (showJump)
            {
                int unseen = mStore.UnseenWhilePaused;
                bool curAscii = RuntimeHudUIKit.UseAsciiLabels;
                int jumpPx = RuntimeHudUIKit.CenterBoldStyle.fontSize;
                if (unseen != mCachedJumpUnseen || curAscii != mCachedJumpAscii || jumpPx != mCachedJumpFontPx)
                {
                    mCachedJumpUnseen = unseen;
                    mCachedJumpAscii = curAscii;
                    mCachedJumpFontPx = jumpPx;
                    mCachedJumpText = curAscii
                        ? $"v {unseen} new logs · Latest"
                        : $"↓ {unseen} 条新日志 · 定位最新";
                    mCachedJumpTextW = RuntimeHudUIKit.CalcTextWidth(RuntimeHudUIKit.CenterBoldStyle, mCachedJumpText);
                }
                jumpTxt = mCachedJumpText;
                float jumpW = Mathf.Min(listRect.width - S(16f), mCachedJumpTextW + S(24f));
                float jumpH = S(30f);
                jumpRect = new Rect(listRect.xMax - jumpW - S(12f), listRect.yMax - jumpH - S(8f), jumpW, jumpH);

                Event ev = Event.current;
                if (ev != null)
                {
                    jumpHovered = jumpRect.Contains(ev.mousePosition);
                    if (jumpHovered && ev.button == 0)
                    {
                        if (ev.type == EventType.MouseDown)
                        {
                            mStore.JumpToLatest();
                            mScrollToBottomPending = true;
                            mPendingEvictedScrollRows = 0;
                            showJump = false;
                            ev.Use();
                        }
                        else if (ev.type == EventType.MouseUp || ev.type == EventType.MouseDrag)
                        {
                            ev.Use();
                        }
                    }
                }
            }

            if (mPendingEvictedScrollRows > 0)
            {
                if (mStore.PauseScroll)
                {
                    mConsoleScroll.y = Mathf.Max(0f, mConsoleScroll.y - mPendingEvictedScrollRows * stride);
                }
                mPendingEvictedScrollRows = 0;
            }

            if (mScrollToBottomPending)
            {
                mConsoleScroll.y = maxScrollY;
                mScrollToBottomPending = false;
            }

            // 提前夹紧滚动坐标（横竖屏旋转/切全屏/关详情抽屉时防止滚出内容底部出现空白视口，且不误触发自动暂停）
            mConsoleScroll.y = Mathf.Clamp(mConsoleScroll.y, 0f, maxScrollY);

            bool hasVScroll = contentHeight > listRect.height + 1f;
            float sbReserve = hasVScroll ? S(10f) : 0f;
            Rect viewRect = new Rect(0f, 0f, Mathf.Max(20f, listRect.width - sbReserve), Mathf.Max(listRect.height, contentHeight));

            Vector2 prevScroll = mConsoleScroll;
            mConsoleScroll = RuntimeHudUIKit.BeginScrollView(ScrollIdConsole, listRect, mConsoleScroll, viewRect, mScale, false, false);

            if (!mStore.PauseScroll && mConsoleScroll.y < prevScroll.y - 2f && mConsoleScroll.y < maxScrollY - stride)
            {
                mStore.PauseScroll = true;
            }

            if (rows.Count == 0)
            {
                Rect emptyCard = new Rect(0f, S(6f), viewRect.width, S(58f));
                RuntimeHudUIKit.DrawEmptyStateCard(emptyCard, L("暂无匹配的日志条目", "No matching log entries"), mScale);
            }
            else
            {
                int first = Mathf.Max(0, Mathf.FloorToInt(mConsoleScroll.y / stride) - 1);
                int last = Mathf.Min(rows.Count - 1, Mathf.CeilToInt((mConsoleScroll.y + listRect.height) / stride) + 1);
                bool isRepaint = RuntimeHudUIKit.IsRepaintEvent;

                float msgW = viewRect.width - S(30f);
                int layoutKey = 0;
                int lvlFontPx = 0;
                if (isRepaint)
                {
                    int widthBucket = (Mathf.RoundToInt(msgW * 0.25f) << 1) | (compactLandscape ? 1 : 0);
                    int fontPx = RuntimeHudUIKit.CardBodyWrapStyle.fontSize;
                    layoutKey = (widthBucket << 10) ^ fontPx;

                    lvlFontPx = RuntimeHudUIKit.CenterMicroStyle.fontSize;
                    if (lvlFontPx != mCachedLvlTagFontPx)
                    {
                        mCachedLvlTagFontPx = lvlFontPx;
                        mCachedLvlTagW = Mathf.Max(S(28f), RuntimeHudUIKit.CalcTextWidth(RuntimeHudUIKit.CenterMicroStyle, "WRN") + S(10f));
                    }

                    // 三趟分层绘制（不重叠）：Pass 1 卡片背景 -> Pass 2 徽章背景 -> Pass 3 全部字体图集文字（30+ 文字合为 1 DrawCall！）
                    // Pass 1: 全部可见卡片背景
                    for (int i = first; i <= last; i++)
                    {
                        ViewerDisplayRow row = rows[i];
                        LogEventRecord rec = row.Record;
                        Rect cardRect = new Rect(0f, i * stride, viewRect.width, cardH);
                        RuntimeHudTone sevTone = RuntimeHudUIKit.GetLevelTone(rec.Level, rec.UnityLogType);
                        RuntimeHudUIKit.DrawAccentedLogCard(cardRect, sevTone, rec.SequenceId == mSelectedSequenceId);
                    }

                    // Pass 2: 全部可见徽章底框（并按行就地更新重复次数文本宽度缓存，0 每帧字符串分配）
                    float metaOffsetY = compactLandscape ? S(5f) : S(7f);
                    float metaH = compactLandscape ? S(16f) : S(17f);
                    for (int i = first; i <= last; i++)
                    {
                        ViewerDisplayRow row = rows[i];
                        LogEventRecord rec = row.Record;
                        float cardY = i * stride;
                        float metaY = cardY + metaOffsetY;
                        RuntimeHudTone sevTone = RuntimeHudUIKit.GetLevelTone(rec.Level, rec.UnityLogType);

                        RuntimeHudUIKit.DrawToneBadgeBgOnly(new Rect(S(20f), metaY, mCachedLvlTagW, metaH), sevTone);
                        if (row.RepeatCount > 1)
                        {
                            EnsureRowRepeatBadgeCache(row, lvlFontPx);
                            float cntW = Mathf.Max(S(28f), row.CachedRepeatWidth + S(12f));
                            RuntimeHudUIKit.DrawCapsuleBadgeBgOnly(new Rect(viewRect.width - S(10f) - cntW, metaY, cntW, metaH), sevTone);
                        }
                    }

                    // Pass 3: 全部可见文字（全部共用 1 张动态字体图集 -> 合批为 1 DrawCall）
                    float msgOffsetFromMeta = metaH + (compactLandscape ? S(2f) : S(4f));
                    float msgMinH = compactLandscape ? S(20f) : S(26f);
                    float msgBottomPad = compactLandscape ? S(4f) : S(6f);
                    for (int i = first; i <= last; i++)
                    {
                        ViewerDisplayRow row = rows[i];
                        LogEventRecord rec = row.Record;
                        float cardY = i * stride;
                        float innerX = S(20f);
                        float metaY = cardY + metaOffsetY;
                        float rightLimit = viewRect.width - S(10f);
                        RuntimeHudTone sevTone = RuntimeHudUIKit.GetLevelTone(rec.Level, rec.UnityLogType);
                        Color badgeTextCol = RuntimeHudUIKit.GetToneText(sevTone);

                        if (row.RepeatCount > 1)
                        {
                            float cntW = Mathf.Max(S(28f), row.CachedRepeatWidth + S(12f));
                            RuntimeHudUIKit.DrawColoredLabel(new Rect(rightLimit - cntW, metaY, cntW, metaH), row.CachedRepeatText, RuntimeHudUIKit.CenterMicroStyle, badgeTextCol);
                            rightLimit -= (cntW + S(6f));
                        }

                        string lvlTag = DebugThemePalette.GetLevelLabel(rec.Level, rec.UnityLogType);
                        RuntimeHudUIKit.DrawColoredLabel(new Rect(innerX, metaY, mCachedLvlTagW, metaH), lvlTag, RuntimeHudUIKit.CenterMicroStyle, badgeTextCol);
                        float mx = innerX + mCachedLvlTagW + S(6f);

                        if (mx + S(32f) < rightLimit)
                        {
                            string metaRich = GetCachedRowMetaRich(row, rec);
                            RuntimeHudUIKit.DrawColoredLabel(new Rect(mx, metaY, rightLimit - mx, metaH), metaRich, RuntimeHudUIKit.RichMicroStyle, DebugThemePalette.TextSecondary);
                        }

                        float msgY = metaY + msgOffsetFromMeta;
                        float msgH = Mathf.Max(msgMinH, (cardY + cardH) - msgY - msgBottomPad);
                        string previewText = GetCachedRowPreview(row, rec, layoutKey, msgW, msgH);
                        Color msgCol = rec.IsHighPriority
                            ? new Color(1f, 0.85f, 0.85f, 1f)
                            : (rec.Level == LogLevel.Warning ? new Color(1f, 0.93f, 0.76f, 1f) : DebugThemePalette.TextPrimary);
                        RuntimeHudUIKit.DrawColoredLabel(new Rect(innerX, msgY, msgW, msgH), previewText, RuntimeHudUIKit.CardBodyWrapStyle, msgCol);
                    }
                }

                // 点击命中层（0 DrawCall）
                for (int i = first; i <= last; i++)
                {
                    LogEventRecord rec = rows[i].Record;
                    Rect cardRect = new Rect(0f, i * stride, viewRect.width, cardH);
                    bool selected = rec.SequenceId == mSelectedSequenceId;
                    if (GUI.Button(cardRect, GUIContent.none, GUIStyle.none))
                    {
                        mSelectedSequenceId = selected ? long.MinValue : rec.SequenceId;
                        mDetailScroll = Vector2.zero;
                    }
                }
            }

            RuntimeHudUIKit.EndScrollView();

            // 视觉层在 ScrollView 之后绘制，保持悬浮置顶（点击已提前优先拦截）
            if (showJump)
            {
                RuntimeHudUIKit.DrawButtonVisualOnly(jumpRect, jumpTxt, RuntimeHudButtonStyle.PrimaryCyan, mScale, jumpHovered);
            }
        }

        private static void EnsureRowRepeatBadgeCache(ViewerDisplayRow row, int fontPx)
        {
            int clamped = row.RepeatCount > 999 ? 1000 : row.RepeatCount;
            if (row.CachedRepeatCount == clamped && row.CachedRepeatFontPx == fontPx && row.CachedRepeatText != null)
            {
                return;
            }

            row.CachedRepeatCount = clamped;
            row.CachedRepeatFontPx = fontPx;
            row.CachedRepeatText = clamped > 999 ? "×999+" : ("×" + clamped);
            row.CachedRepeatWidth = RuntimeHudUIKit.CalcTextWidth(RuntimeHudUIKit.CenterMicroStyle, row.CachedRepeatText);
        }

        private static string GetCachedRowMetaRich(ViewerDisplayRow row, LogEventRecord rec)
        {
            if (row.CachedMetaSeqId == rec.SequenceId && row.CachedMetaRich != null)
            {
                return row.CachedMetaRich;
            }

            string ts = rec.LocalTime.ToString("HH:mm:ss");
            string meta;
            bool hasMod = !string.IsNullOrEmpty(rec.Module);
            bool hasDev = !string.IsNullOrEmpty(rec.Developer);
            if (hasMod && hasDev)
            {
                meta = $"<color=#CBD5E1><b>{rec.Module}</b></color> · <color=#67E8F9>{rec.Developer}</color> · <color=#7C8CA3>{ts}</color>";
            }
            else if (hasMod)
            {
                meta = $"<color=#CBD5E1><b>{rec.Module}</b></color> · <color=#7C8CA3>{ts}</color>";
            }
            else if (hasDev)
            {
                meta = $"<color=#67E8F9>{rec.Developer}</color> · <color=#7C8CA3>{ts}</color>";
            }
            else
            {
                meta = "<color=#7C8CA3>" + ts + "</color>";
            }

            row.CachedMetaSeqId = rec.SequenceId;
            row.CachedMetaRich = meta;
            return meta;
        }

        private string GetCachedRowPreview(ViewerDisplayRow row, LogEventRecord rec, int layoutKey, float maxWidth, float maxHeight)
        {
            if (row.CachedPreviewSeqId == rec.SequenceId && row.CachedPreviewLayoutKey == layoutKey && row.CachedPreviewText != null)
            {
                return row.CachedPreviewText;
            }

            string formatted = FormatCardTwoLinePreview(rec.RawMessage, maxWidth, maxHeight);
            row.CachedPreviewSeqId = rec.SequenceId;
            row.CachedPreviewLayoutKey = layoutKey;
            row.CachedPreviewText = formatted;
            return formatted;
        }

        private string FormatCardTwoLinePreview(string raw, float maxWidth, float maxHeight)
        {
            if (string.IsNullOrEmpty(raw)) return string.Empty;

            int cap = Math.Min(raw.Length, 260);
            string text = raw.Substring(0, cap).Replace('\r', ' ').Replace('\n', ' ');
            float allowedH = Mathf.Max(maxHeight + 2f, RuntimeHudUIKit.CardBodyWrapStyle.lineHeight + 2f);

            float h = RuntimeHudUIKit.CalcTextHeight(RuntimeHudUIKit.CardBodyWrapStyle, text, maxWidth);
            if (h <= allowedH)
            {
                return raw.Length > cap ? text + "…" : text;
            }

            int lo = 8;
            int hi = text.Length;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) >> 1;
                float mh = RuntimeHudUIKit.CalcTextHeight(RuntimeHudUIKit.CardBodyWrapStyle, text.Substring(0, mid) + "…", maxWidth);
                if (mh <= allowedH)
                {
                    lo = mid;
                }
                else
                {
                    hi = mid - 1;
                }
            }

            return text.Substring(0, Math.Max(1, Math.Min(lo, text.Length))) + "…";
        }

        private void DrawSelectedLogDetailCard(Rect rect, ViewerDisplayRow row)
        {
            LogEventRecord rec = row.Record;
            RuntimeHudTone tone = RuntimeHudUIKit.GetLevelTone(rec.Level, rec.UnityLogType);
            RuntimeHudUIKit.DrawDetailDrawerCard(rect);

            float pad = S(10f);
            float headerH = S(22f);
            float btnCloseW = S(20f);
            bool copiedRecent = Time.unscaledTime < mCopiedFlashUntilTime;
            float btnCopyW = S(copiedRecent ? 56f : 44f);
            float btnCopyH = S(20f);
            float gap = S(6f);

            float y = rect.y + pad;
            if (RuntimeHudUIKit.DrawIconOnlyCloseButton(new Rect(rect.xMax - pad - btnCloseW, y, btnCloseW, headerH), mScale))
            {
                mSelectedSequenceId = long.MinValue;
                return;
            }
            if (RuntimeHudUIKit.DrawCompactCyanButton(
                new Rect(rect.xMax - pad - btnCloseW - gap - btnCopyW, y + (headerH - btnCopyH) * 0.5f, btnCopyW, btnCopyH),
                copiedRecent ? L("已复制", "Copied") : L("复制", "Copy"),
                softToggled: copiedRecent,
                mScale))
            {
                string payload = rec.FormattedMessage + (string.IsNullOrEmpty(rec.StackTrace) ? string.Empty : "\n" + rec.StackTrace);
                RuntimeHudUIKit.CopyToClipboard(payload);
                mCopiedFlashUntilTime = Time.unscaledTime + 1.5f;
            }

            float leftMax = rect.xMax - pad - btnCloseW - gap - btnCopyW - S(8f);
            float mx = rect.x + pad;
            float badgeH = S(17f);

            Rect wellRect = new Rect(rect.x + pad, y + headerH + S(8f), rect.width - pad * 2f, Mathf.Max(S(32f), rect.yMax - (y + headerH + S(8f)) - pad));
            RuntimeHudUIKit.DrawCodeWell(wellRect);

            Rect scrollArea = new Rect(wellRect.x + S(10f), wellRect.y + S(8f), wellRect.width - S(20f), wellRect.height - S(16f));
            int scrollWInt = Mathf.RoundToInt(scrollArea.width);
            int scrollHInt = Mathf.RoundToInt(scrollArea.height);
            int codeFontPx = RuntimeHudUIKit.CodeWrapStyle.fontSize;

            // 缓存详情文本与排版高度：手指滑动触发每帧 3~5 次 MouseDrag 时 0 次 CalcTextHeight、0 次 Trim/字符串分配，彻底根除滑动掉帧到 30 FPS
            if (rec.SequenceId != mDetailCacheSeqId
                || scrollWInt != mDetailCacheWidthInt
                || scrollHInt != mDetailCacheHeightInt
                || codeFontPx != mDetailCacheFontPx)
            {
                mDetailCacheSeqId = rec.SequenceId;
                mDetailCacheWidthInt = scrollWInt;
                mDetailCacheHeightInt = scrollHInt;
                mDetailCacheFontPx = codeFontPx;

                mDetailCachedLvlTag = DebugThemePalette.GetLevelLabel(rec.Level, rec.UnityLogType);
                mDetailCachedLvlW = Mathf.Max(S(28f), RuntimeHudUIKit.CalcTextWidth(RuntimeHudUIKit.CenterMicroStyle, mDetailCachedLvlTag) + S(10f));

                string titleMeta = !string.IsNullOrEmpty(rec.Module)
                    ? $"#{rec.SequenceId} · {rec.Module} · T{rec.ThreadId}"
                    : $"#{rec.SequenceId} · {rec.LocalTime:HH:mm:ss} · T{rec.ThreadId}";
                if (!string.IsNullOrEmpty(rec.Developer)) titleMeta += $" · {rec.Developer}";
                mDetailCachedTitleMeta = titleMeta;

                mDetailCachedRawMsg = RuntimeHudUIKit.ClampForImGuiTextMesh(rec.RawMessage ?? string.Empty, 4000);
                mDetailCachedStack = string.IsNullOrEmpty(rec.StackTrace)
                    ? string.Empty
                    : RuntimeHudUIKit.ClampForImGuiTextMesh(rec.StackTrace.Trim(), 8000);

                float probeW = Mathf.Max(40f, scrollArea.width);
                float msgH = RuntimeHudUIKit.CalcTextHeight(RuntimeHudUIKit.CodeWrapStyle, mDetailCachedRawMsg, probeW);
                float stackGap = string.IsNullOrEmpty(mDetailCachedStack) ? 0f : S(8f);
                float stackH = string.IsNullOrEmpty(mDetailCachedStack) ? 0f : RuntimeHudUIKit.CalcTextHeight(RuntimeHudUIKit.CodeWrapStyle, mDetailCachedStack, probeW);
                float totalH = msgH + stackGap + stackH + S(6f);

                float sbReserve = totalH > scrollArea.height + 1f ? S(10f) : 0f;
                float textW = Mathf.Max(40f, scrollArea.width - sbReserve);
                if (sbReserve > 0f)
                {
                    msgH = RuntimeHudUIKit.CalcTextHeight(RuntimeHudUIKit.CodeWrapStyle, mDetailCachedRawMsg, textW);
                    stackH = string.IsNullOrEmpty(mDetailCachedStack) ? 0f : RuntimeHudUIKit.CalcTextHeight(RuntimeHudUIKit.CodeWrapStyle, mDetailCachedStack, textW);
                    totalH = msgH + stackGap + stackH + S(6f);
                }

                mDetailCachedTextW = textW;
                mDetailCachedMsgH = msgH;
                mDetailCachedStackGap = stackGap;
                mDetailCachedStackH = stackH;
                mDetailCachedTotalH = totalH;
            }

            if (RuntimeHudUIKit.IsRepaintEvent)
            {
                RuntimeHudUIKit.DrawToneBadge(new Rect(mx, y + (headerH - badgeH) * 0.5f, mDetailCachedLvlW, badgeH), mDetailCachedLvlTag, tone);
                mx += mDetailCachedLvlW + S(7f);
                RuntimeHudUIKit.DrawColoredLabel(new Rect(mx, y, Mathf.Max(20f, leftMax - mx), headerH), mDetailCachedTitleMeta, RuntimeHudUIKit.BoldStyle, new Color(0.65f, 0.95f, 0.99f, 1f));
            }

            mDetailScroll = RuntimeHudUIKit.BeginScrollView(ScrollIdDetail, scrollArea, mDetailScroll, new Rect(0f, 0f, mDetailCachedTextW, Mathf.Max(scrollArea.height, mDetailCachedTotalH)), mScale, false, false);
            if (RuntimeHudUIKit.IsRepaintEvent)
            {
                // 上段：亮白清晰正文；下段：沉稳银灰堆栈，无冗余分隔符（与效果图 1:1 一致）
                RuntimeHudUIKit.DrawColoredLabel(new Rect(0f, 0f, mDetailCachedTextW, mDetailCachedMsgH + S(2f)), mDetailCachedRawMsg, RuntimeHudUIKit.CodeWrapStyle, DebugThemePalette.TextPrimary);
                if (!string.IsNullOrEmpty(mDetailCachedStack))
                {
                    RuntimeHudUIKit.DrawColoredLabel(new Rect(0f, mDetailCachedMsgH + mDetailCachedStackGap, mDetailCachedTextW, mDetailCachedStackH + S(4f)), mDetailCachedStack, RuntimeHudUIKit.CodeWrapStyle, new Color(0.56f, 0.63f, 0.74f, 1f));
                }
            }
            RuntimeHudUIKit.EndScrollView();
        }

        // ==================== 2. Performance（性能仪表盘）页 ====================

        private void DrawPerformanceTab(Rect area)
        {
            PerformanceSnapshot snap = PerformanceMonitorService.LatestSnapshot;
            if (snap == null)
            {
                Rect waitCard = new Rect(area.x, area.y, area.width, S(54f));
                RuntimeHudUIKit.DrawEmptyStateCard(waitCard, L("性能采样器正在初始化...", "Initializing performance sampler..."), mScale);
                return;
            }

            bool useAscii = RuntimeHudUIKit.UseAsciiLabels;
            if (!ReferenceEquals(snap, mPerfTabCachedSnap) || useAscii != mPerfTabCachedAscii)
            {
                mPerfTabCachedSnap = snap;
                mPerfTabCachedAscii = useAscii;
                string low1 = snap.IsOnePercentLowReady ? $"1% Low {snap.OnePercentLowFps:F1}" : L("1% Low 采样中", "1% Low warming");
                mPerfTabFpsVal = $"{snap.InstantFps:F1}";
                mPerfTabFpsSub = $"{low1} · {L("均", "Avg")} {snap.AverageFps:F0}";
                mPerfTabFrameVal = $"{snap.FrameTimeMs:F1} ms";
                mPerfTabFrameSub = $"{L("场景", "Scene")} {snap.SceneName}";
                mPerfTabMemVal = (snap.ManagedMemoryBytes / (1024.0 * 1024.0)).ToString("F1") + " MiB";
                mPerfTabMemSub = $"Unity {snap.UnityAllocatedMemory.FormatBytes()}";
                mPerfTabDrawVal = $"{snap.DrawCalls.FormatCount()} DC";
                mPerfTabDrawSub = $"Batch {snap.Batches.FormatCount()} · GC ×{snap.GcCollectionCount}";
                mPerfTabChartHeader = $"{L("帧时间趋势", "Frame Trend")} (GC: {snap.GcAllocInFrame.FormatBytes()})";
            }

            float logicalW = area.width / mScale;
            bool wide = Screen.width > Screen.height && logicalW >= 560f;
            float gap = S(7f);

            int cols = wide ? 4 : 2;
            int rows = wide ? 1 : 2;
            float cardH = S(60f);
            float kpiBlockH = rows * cardH + (rows - 1) * gap + S(8f);
            float chartHeaderH = S(24f);
            float chartH = S(86f);
            float chartCardH = chartHeaderH + chartH + S(18f);
            HeadlessBenchmarkReport benchReport = PerformanceMonitorService.LatestBenchmarkReport;
            float benchCardH = benchReport != null ? S(104f) : S(54f);

            int timingVer = CodeTimingTracker.MutationVersion;
            int metricFontPx = RuntimeHudUIKit.MicroBoldStyle.fontSize;
            float perfNow = Time.unscaledTime;
            if (timingVer != mPerfTabTimingVer && (mPerfTabTimingVer < 0 || perfNow >= mNextPerfTimingRefreshTime))
            {
                mPerfTabTimingVer = timingVer;
                mNextPerfTimingRefreshTime = perfNow + 0.25f; // 4 Hz 节流刷新，避免 Update 内含 Measure 时每帧排序与字符串分配
                mPerfTabTimingMetricFontPx = metricFontPx;
                mPerfTabTimingStats = CodeTimingTracker.GetAllStats();
                mPerfTabTimingNames.Clear();
                mPerfTabTimingMetrics.Clear();
                mPerfTabTimingMetricWidths.Clear();
                for (int i = 0; i < mPerfTabTimingStats.Count; i++)
                {
                    TimingStatSnapshot t = mPerfTabTimingStats[i];
                    string metricStr = $"P95 {t.P95Ms:F1}ms · Avg {t.AverageMs:F1} · ×{t.Count}";
                    mPerfTabTimingNames.Add($"{i + 1}. {t.Name}");
                    mPerfTabTimingMetrics.Add(metricStr);
                    mPerfTabTimingMetricWidths.Add(RuntimeHudUIKit.CalcTextWidth(RuntimeHudUIKit.MicroBoldStyle, metricStr));
                }
            }
            else if (metricFontPx != mPerfTabTimingMetricFontPx)
            {
                mPerfTabTimingMetricFontPx = metricFontPx;
                mPerfTabTimingMetricWidths.Clear();
                for (int i = 0; i < mPerfTabTimingMetrics.Count; i++)
                {
                    mPerfTabTimingMetricWidths.Add(RuntimeHudUIKit.CalcTextWidth(RuntimeHudUIKit.MicroBoldStyle, mPerfTabTimingMetrics[i]));
                }
            }

            List<TimingStatSnapshot> stats = mPerfTabTimingStats;
            float rowH = S(36f);
            float minSlowCardH = S(72f);
            float fixedTopH = kpiBlockH + chartCardH + S(8f) + benchCardH + S(8f);
            bool needOuterScroll = (fixedTopH + minSlowCardH) > area.height + 1f;
            float slowCardH = needOuterScroll
                ? Mathf.Max(minSlowCardH, S(44f) + Math.Max(1, stats.Count) * rowH)
                : Mathf.Max(minSlowCardH, area.height - fixedTopH);
            float totalPerfContentH = fixedTopH + slowCardH;
            float outerSbReserve = needOuterScroll ? S(10f) : 0f;
            float contentW = Mathf.Max(80f, area.width - outerSbReserve);
            float baseX = needOuterScroll ? 0f : area.x;
            float y = needOuterScroll ? 0f : area.y;

            if (needOuterScroll)
            {
                mPerfBodyScroll = RuntimeHudUIKit.BeginScrollView(
                    ScrollIdPerfBody,
                    area,
                    mPerfBodyScroll,
                    new Rect(0f, 0f, contentW, Math.Max(area.height, totalPerfContentH)),
                    mScale,
                    false,
                    false);
            }

            try
            {
                float cardW = (contentW - gap * (cols - 1)) / cols;

                DrawKpiCard(GetGridRect(baseX, y, cardW, cardH, gap, 0, cols),
                    L("实时 FPS", "Live FPS"), mPerfTabFpsVal, mPerfTabFpsSub,
                    RuntimeHudTone.Emerald, RuntimeHudUIKit.GetFpsColor(snap.InstantFps));

                DrawKpiCard(GetGridRect(baseX, y, cardW, cardH, gap, 1, cols),
                    L("帧耗时", "Frame Time"), mPerfTabFrameVal, mPerfTabFrameSub,
                    RuntimeHudTone.Neutral, DebugThemePalette.TextPrimary);

                DrawKpiCard(GetGridRect(baseX, y, cardW, cardH, gap, 2, cols),
                    L("托管 / Unity 内存", "Managed / Unity"), mPerfTabMemVal, mPerfTabMemSub,
                    RuntimeHudTone.Cyan, DebugThemePalette.AccentBright);

                DrawKpiCard(GetGridRect(baseX, y, cardW, cardH, gap, 3, cols),
                    L("渲染批次 / GC", "Draw / GC"), mPerfTabDrawVal, mPerfTabDrawSub,
                    RuntimeHudTone.Amber, DebugThemePalette.AmberText);

                y += kpiBlockH;

                Rect chartCard = new Rect(baseX, y, contentW, chartCardH);
                RuntimeHudUIKit.DrawGlassCard(chartCard, RuntimeHudTone.Neutral);

                float popBtnW = S(104f);
                RuntimeHudUIKit.DrawColoredLabel(
                    new Rect(chartCard.x + S(10f), chartCard.y + S(6f), chartCard.width - popBtnW - S(24f), chartHeaderH),
                    mPerfTabChartHeader,
                    RuntimeHudUIKit.BoldStyle,
                    DebugThemePalette.TextPrimary);

                bool overlayOn = PerformanceOverlay.IsOverlayVisible;
                if (RuntimeHudUIKit.DrawButton(
                    new Rect(chartCard.xMax - popBtnW - S(8f), chartCard.y + S(6f), popBtnW, S(22f)),
                    overlayOn ? L("关闭悬浮监控", "Hide HUD") : L("弹出悬浮监控", "Popout HUD"),
                    overlayOn ? RuntimeHudButtonStyle.ToggledAmber : RuntimeHudButtonStyle.Ghost,
                    mScale))
                {
                    if (overlayOn) Debuger.HidePerformance();
                    else Debuger.ShowPerformance(detailed: false);
                }

                RuntimeHudUIKit.DrawFrameTimeChart(
                    new Rect(chartCard.x + S(8f), chartCard.y + chartHeaderH + S(10f), chartCard.width - S(16f), chartH),
                    mPerfTrendScratch,
                    mScale,
                    showThresholdLabels: true);

                y += chartCardH + S(8f);

                // 无头静默压测录帧卡片（0 HUD DrawCall 干扰，支持定时 60s/360s 或摇一摇/F12 手动结束，跑完自动生成体检报告并可一键推钉钉）
                Rect benchCard = new Rect(baseX, y, contentW, benchCardH);
                RuntimeHudUIKit.DrawGlassCard(benchCard, RuntimeHudTone.Cyan);
                RuntimeHudUIKit.DrawColoredLabel(
                    new Rect(benchCard.x + S(10f), benchCard.y + S(6f), benchCard.width - S(20f), S(18f)),
                    L("无头静默压测（隐藏面板 · 摇一摇/F12 停）", "Headless Bench (Hides UI · Shake/F12)"),
                    RuntimeHudUIKit.BoldStyle,
                    DebugThemePalette.AccentBright);

                float bBtnY = benchCard.y + S(26f);
                float bBtnH = S(22f);
                float bGap = S(6f);
                float bBtnW = Mathf.Min(S(102f), (benchCard.width - S(20f) - bGap * 2f) / 3f);
                if (RuntimeHudUIKit.DrawButton(new Rect(benchCard.x + S(10f), bBtnY, bBtnW, bBtnH), L("开始录 60s", "Rec 60s"), RuntimeHudButtonStyle.Ghost, mScale))
                {
                    CloseBenchmarkReportModal();
                    PerformanceMonitorService.StartHeadlessBenchmark(60f, L("60s 压测", "60s Bench"));
                    return;
                }
                if (RuntimeHudUIKit.DrawButton(new Rect(benchCard.x + S(10f) + bBtnW + bGap, bBtnY, bBtnW, bBtnH), L("开始录 360s", "Rec 360s"), RuntimeHudButtonStyle.Ghost, mScale))
                {
                    CloseBenchmarkReportModal();
                    PerformanceMonitorService.StartHeadlessBenchmark(360f, L("360s 压测", "360s Bench"));
                    return;
                }
                if (RuntimeHudUIKit.DrawButton(new Rect(benchCard.x + S(10f) + (bBtnW + bGap) * 2f, bBtnY, bBtnW, bBtnH), L("手动录帧", "Manual"), RuntimeHudButtonStyle.Ghost, mScale))
                {
                    CloseBenchmarkReportModal();
                    PerformanceMonitorService.StartHeadlessBenchmark(0f, L("手动压测", "Manual Bench"));
                    return;
                }

                if (benchReport != null)
                {
                    float repY = bBtnY + bBtnH + S(5f);
                    float viewW = S(52f);
                    float actW = S(46f);
                    float pushW = S(52f);
                    bool copiedBench = Time.unscaledTime < mBenchCopiedFlashUntilTime;
                    bool actionClicked = false;
                    if (RuntimeHudUIKit.DrawCompactCyanButton(
                        new Rect(benchCard.xMax - pushW - S(8f), repY + S(12f), pushW, S(20f)),
                        mDingTalkSending ? L("推送中", "Send..") : L("推钉钉", "Ding"),
                        softToggled: true,
                        mScale) && !mDingTalkSending)
                    {
                        actionClicked = true;
                        PushMarkdownToDingTalk($"ZMDebugKit 压测报告 ({benchReport.Label})", "### ZMDebugKit 无头压测体检报告\n```text\n" + benchReport.ToFormattedReport() + "\n```");
                    }
                    if (RuntimeHudUIKit.DrawCompactCyanButton(
                        new Rect(benchCard.xMax - pushW - actW - S(12f), repY + S(12f), actW, S(20f)),
                        copiedBench ? L("已复制", "Copied") : L("复制", "Copy"),
                        softToggled: copiedBench,
                        mScale))
                    {
                        actionClicked = true;
                        RuntimeHudUIKit.CopyToClipboard(benchReport.ToFormattedReport(useAscii));
                        mBenchCopiedFlashUntilTime = Time.unscaledTime + 1.5f;
                    }
                    if (RuntimeHudUIKit.DrawCompactCyanButton(
                        new Rect(benchCard.xMax - pushW - actW - viewW - S(16f), repY + S(12f), viewW, S(20f)),
                        L("查看弹窗", "Report"),
                        softToggled: true,
                        mScale))
                    {
                        actionClicked = true;
                        OpenBenchmarkReportModal(benchReport);
                    }

                    float repTextW = Mathf.Max(S(60f), benchCard.width - pushW - actW - viewW - S(34f));
                    if (!ReferenceEquals(benchReport, mPerfTabCachedBenchReport) || useAscii != mPerfTabBenchAscii)
                    {
                        mPerfTabCachedBenchReport = benchReport;
                        mPerfTabBenchAscii = useAscii;
                        mPerfTabBenchLine1 = $"{benchReport.Label} ({benchReport.DurationSeconds:F1}s): Avg {benchReport.AverageFps:F1} · 1%Low {benchReport.OnePercentLowFps:F1} · P95 {benchReport.P95FrameMs:F1}ms";
                        mPerfTabBenchLine2 = useAscii
                            ? $"Pure Batch Avg {benchReport.AveragePureBatches.FormatCount()}/Pk {benchReport.PeakPureBatches.FormatCount()} · Mem {benchReport.StartManagedMiB:F0}->{benchReport.EndManagedMiB:F0}M · GC +{benchReport.GcCollectionsDelta}"
                            : $"纯游戏 Batch 均 {benchReport.AveragePureBatches.FormatCount()}/峰 {benchReport.PeakPureBatches.FormatCount()} · 内存 {benchReport.StartManagedMiB:F0}→{benchReport.EndManagedMiB:F0}M · GC +{benchReport.GcCollectionsDelta}";
                    }
                    string line2 = !string.IsNullOrEmpty(mDingTalkStatusMsg) ? mDingTalkStatusMsg : mPerfTabBenchLine2;
                    Rect summaryHitRect = new Rect(benchCard.x + S(8f), repY, repTextW, S(34f));
                    RuntimeHudUIKit.DrawColoredLabel(new Rect(benchCard.x + S(10f), repY, repTextW, S(16f)), mPerfTabBenchLine1, RuntimeHudUIKit.MicroBoldStyle, DebugThemePalette.TextPrimary);
                    RuntimeHudUIKit.DrawColoredLabel(new Rect(benchCard.x + S(10f), repY + S(17f), repTextW, S(16f)), line2, RuntimeHudUIKit.MicroStyle, DebugThemePalette.TextSecondary);
                    if (!actionClicked && GUI.Button(summaryHitRect, GUIContent.none, GUIStyle.none))
                    {
                        OpenBenchmarkReportModal(benchReport);
                    }
                }

                y += benchCardH + S(8f);

                Rect slowCard = new Rect(baseX, y, contentW, slowCardH);
                RuntimeHudUIKit.DrawGlassCard(slowCard, RuntimeHudTone.Neutral);

                float clearW = S(60f);
                RuntimeHudUIKit.DrawColoredLabel(
                    new Rect(slowCard.x + S(10f), slowCard.y + S(7f), slowCard.width - clearW - S(24f), S(22f)),
                    L("F04 代码耗时排行（按 P95 降序）", "Slow Calls (F04 P95)"),
                    RuntimeHudUIKit.BoldStyle,
                    DebugThemePalette.TextPrimary);
                if (RuntimeHudUIKit.DrawButton(new Rect(slowCard.xMax - clearW - S(8f), slowCard.y + S(6f), clearW, S(22f)), L("清空", "Clear"), RuntimeHudButtonStyle.Ghost, mScale))
                {
                    CodeTimingTracker.Clear();
                    mPerfTabTimingVer = -1;
                    mNextPerfTimingRefreshTime = 0f;
                }

                Rect listArea = new Rect(slowCard.x + S(10f), slowCard.y + S(34f), slowCard.width - S(20f), Mathf.Max(S(30f), slowCard.height - S(42f)));
                float innerContentH = Math.Max(listArea.height, stats.Count * rowH);
                float sbReserve = (!needOuterScroll && innerContentH > listArea.height + 1f) ? S(10f) : 0f;
                float drawW = Mathf.Max(40f, listArea.width - sbReserve);

                if (!needOuterScroll)
                {
                    mSecondaryScroll = RuntimeHudUIKit.BeginScrollView(ScrollIdSecondary, listArea, mSecondaryScroll, new Rect(0f, 0f, drawW, innerContentH), mScale, false, false);
                }

                float rowOriginX = needOuterScroll ? listArea.x : 0f;
                float rowOriginY = needOuterScroll ? listArea.y : 0f;
                if (RuntimeHudUIKit.IsRepaintEvent)
                {
                    if (stats.Count == 0)
                    {
                        RuntimeHudUIKit.DrawColoredLabel(new Rect(rowOriginX, rowOriginY + S(4f), drawW, S(24f)), L("暂无 Debuger.Measure(...) 记录。", "No Debuger.Measure(...) samples yet."), RuntimeHudUIKit.MutedStyle, DebugThemePalette.TextMuted);
                    }
                    else
                    {
                        float maxP95 = 20f;
                        for (int i = 0; i < stats.Count; i++)
                        {
                            if ((float)stats[i].P95Ms > maxP95) maxP95 = (float)stats[i].P95Ms;
                        }

                        int firstIdx = 0;
                        int lastIdx = stats.Count - 1;
                        if (needOuterScroll)
                        {
                            float visTop = mPerfBodyScroll.y - listArea.y;
                            float visBot = visTop + area.height;
                            firstIdx = Mathf.Max(0, Mathf.FloorToInt(visTop / rowH) - 1);
                            lastIdx = Mathf.Min(stats.Count - 1, Mathf.CeilToInt(visBot / rowH) + 1);
                        }
                        else
                        {
                            firstIdx = Mathf.Max(0, Mathf.FloorToInt(mSecondaryScroll.y / rowH) - 1);
                            lastIdx = Mathf.Min(stats.Count - 1, Mathf.CeilToInt((mSecondaryScroll.y + listArea.height) / rowH) + 1);
                        }

                        for (int i = firstIdx; i <= lastIdx; i++)
                        {
                            TimingStatSnapshot t = stats[i];
                            float ry = rowOriginY + i * rowH;
                            string metrics = mPerfTabTimingMetrics[i];
                            float mw = (i < mPerfTabTimingMetricWidths.Count ? mPerfTabTimingMetricWidths[i] : RuntimeHudUIKit.CalcTextWidth(RuntimeHudUIKit.MicroBoldStyle, metrics)) + S(6f);

                            RuntimeHudUIKit.DrawColoredLabel(new Rect(rowOriginX, ry, Mathf.Max(40f, drawW - mw - S(6f)), S(18f)), mPerfTabTimingNames[i], RuntimeHudUIKit.BodyStyle, DebugThemePalette.TextPrimary);
                            Color metricCol = t.P95Ms > 16.7 ? DebugThemePalette.AmberText : DebugThemePalette.AccentBright;
                            RuntimeHudUIKit.DrawColoredLabel(new Rect(rowOriginX + drawW - mw, ry, mw, S(18f)), metrics, RuntimeHudUIKit.MicroBoldStyle, metricCol);

                            Color barCol = t.P95Ms > 33.3 ? DebugThemePalette.SeverityError : (t.P95Ms > 16.7 ? DebugThemePalette.AmberAccent : DebugThemePalette.AccentHover);
                            RuntimeHudUIKit.DrawProgressBar(new Rect(rowOriginX, ry + S(21f), drawW, S(6f)), (float)(t.P95Ms / maxP95), barCol);
                        }
                    }
                }

                if (!needOuterScroll)
                {
                    RuntimeHudUIKit.EndScrollView();
                }
            }
            finally
            {
                if (needOuterScroll)
                {
                    RuntimeHudUIKit.EndScrollView();
                }
            }
        }

        private void DrawKpiCard(Rect rect, string title, string value, string sub, RuntimeHudTone tone, Color valueColor)
        {
            RuntimeHudUIKit.DrawGlassCard(rect, tone);
            float pad = S(9f);
            RuntimeHudUIKit.DrawColoredLabel(new Rect(rect.x + pad, rect.y + S(5f), rect.width - pad * 2f, S(15f)), title, RuntimeHudUIKit.MicroStyle, DebugThemePalette.TextSecondary);
            RuntimeHudUIKit.DrawColoredLabel(new Rect(rect.x + pad, rect.y + S(20f), rect.width - pad * 2f, S(22f)), value, RuntimeHudUIKit.KpiValueStyle, valueColor);
            RuntimeHudUIKit.DrawColoredLabel(new Rect(rect.x + pad, rect.y + S(42f), rect.width - pad * 2f, S(14f)), sub, RuntimeHudUIKit.MicroStyle, DebugThemePalette.TextMuted);
        }

        private static Rect GetGridRect(float startX, float startY, float cellW, float cellH, float gap, int index, int cols)
        {
            int c = index % cols;
            int r = index / cols;
            return new Rect(startX + c * (cellW + gap), startY + r * (cellH + gap), cellW, cellH);
        }

        private void DrawBenchmarkReportModal(Rect safe)
        {
            HeadlessBenchmarkReport report = mBenchModalReport;
            if (report == null)
            {
                mShowBenchReportModal = false;
                return;
            }

            // 1. 全屏暗色半透明遮罩（突出居中体检报告卡片）
            Rect fullScreen = new Rect(0f, 0f, Screen.width, Screen.height);
            if (RuntimeHudUIKit.IsRepaintEvent)
            {
                Color prev = GUI.color;
                GUI.color = new Color(0.01f, 0.02f, 0.06f, 0.72f);
                GUI.DrawTexture(fullScreen, Texture2D.whiteTexture);
                GUI.color = prev;
            }

            bool wide = safe.width > safe.height && (safe.width / mScale) >= 540f;
            float modalW = Mathf.Clamp(safe.width - S(24f), S(272f), wide ? S(640f) : S(520f));
            float modalH = Mathf.Clamp(safe.height - S(32f), S(296f), wide ? S(466f) : S(556f));
            Rect modalRect = new Rect(
                Mathf.Round(safe.x + (safe.width - modalW) * 0.5f),
                Mathf.Round(safe.y + (safe.height - modalH) * 0.5f),
                modalW,
                modalH);

            // 2. 磨砂玻璃模态壳体（带柔和外阴影与青色镜面反光边）
            RuntimeHudUIKit.DrawGlassPanelShell(modalRect, 0.96f, mScale, compactCorners: true, includeOuterShadows: true);

            float pad = S(14f);
            float innerX = modalRect.x + pad;
            float innerW = modalRect.width - pad * 2f;
            float curY = modalRect.y + S(12f);

            bool useAscii = RuntimeHudUIKit.UseAsciiLabels;
            int codeFontPx = RuntimeHudUIKit.CodeWrapStyle.fontSize;
            int microFontPx = RuntimeHudUIKit.CenterMicroStyle.fontSize;

            // 仅在报告实例、语言或字号变化时格式化一次全部 KPI 文本（稳态帧与滑动期间 0 字符串分配）
            if (!ReferenceEquals(report, mBenchModalCachedRef)
                || useAscii != mBenchModalCachedAscii
                || microFontPx != mBenchModalCachedMicroPx)
            {
                mBenchModalCachedRef = report;
                mBenchModalCachedAscii = useAscii;
                mBenchModalCachedMicroPx = microFontPx;
                mBenchModalCachedWidthInt = -1;

                float jank16Pct = report.TotalFrames > 0 ? (report.Jank16Count * 100f / report.TotalFrames) : 0f;
                float jank33Pct = report.TotalFrames > 0 ? (report.Jank33Count * 100f / report.TotalFrames) : 0f;
                float memDelta = report.EndManagedMiB - report.StartManagedMiB;
                string memSign = memDelta >= 0f ? "+" : string.Empty;

                if (report.OnePercentLowFps >= 45f && jank33Pct < 2.0f)
                {
                    mBenchModalGradeTone = RuntimeHudTone.Emerald;
                    mBenchModalGradeText = L("流畅达标", "SMOOTH");
                }
                else if (report.OnePercentLowFps >= 26f && jank33Pct < 8.0f)
                {
                    mBenchModalGradeTone = RuntimeHudTone.Amber;
                    mBenchModalGradeText = L("轻度波动", "MODERATE");
                }
                else
                {
                    mBenchModalGradeTone = RuntimeHudTone.Crimson;
                    mBenchModalGradeText = L("存在卡顿", "JANKY");
                }
                mBenchModalGradeW = Mathf.Max(S(48f), RuntimeHudUIKit.CalcTextWidth(RuntimeHudUIKit.CenterMicroStyle, mBenchModalGradeText) + S(14f));

                mBenchModalTitle = $"{L("无头压测体检报告", "Benchmark Report")} · {report.Label}";
                mBenchModalSub = useAscii
                    ? $"{report.DurationSeconds:F1}s · {report.TotalFrames} frames · Scene {report.SceneName} · 0 HUD DrawCall interference"
                    : $"时长 {report.DurationSeconds:F1}s · 共 {report.TotalFrames} 帧 · 场景 {report.SceneName} · 全程 0 HUD 干扰采样";

                mBenchModalKpiFpsVal = $"{report.AverageFps:F1} FPS";
                mBenchModalKpiFpsSub = $"Min {report.MinFps:F1} FPS · P50 {report.P50FrameMs:F1}ms";

                mBenchModalKpiLowVal = $"{report.OnePercentLowFps:F1} FPS";
                mBenchModalKpiLowSub = $"P95 {report.P95FrameMs:F1}ms · P99 {report.P99FrameMs:F1}ms";

                mBenchModalKpiJankVal = $"{report.Jank33Count} ({jank33Pct:F1}%)";
                mBenchModalKpiJankSub = $">16.7ms: {report.Jank16Count} ({jank16Pct:F1}%)";
                mBenchModalJankColor = jank33Pct >= 5f
                    ? DebugThemePalette.DangerText
                    : (report.Jank33Count > 0 ? DebugThemePalette.AmberText : DebugThemePalette.EmeraldText);

                mBenchModalKpiBatchVal = $"{report.AveragePureBatches.FormatCount()} Batch";
                mBenchModalKpiBatchSub = useAscii
                    ? $"Pk {report.PeakPureBatches.FormatCount()} · DC {report.AveragePureDrawCalls.FormatCount()}/{report.PeakPureDrawCalls.FormatCount()}"
                    : $"峰 {report.PeakPureBatches.FormatCount()} · DC 均 {report.AveragePureDrawCalls.FormatCount()}/峰 {report.PeakPureDrawCalls.FormatCount()}";

                mBenchModalKpiMemVal = $"{memSign}{memDelta:F1} MiB";
                mBenchModalKpiMemSub = useAscii
                    ? $"{report.StartManagedMiB:F1}->{report.EndManagedMiB:F1}M (Pk {report.PeakManagedMiB:F1}M)"
                    : $"{report.StartManagedMiB:F1}→{report.EndManagedMiB:F1}M (峰 {report.PeakManagedMiB:F1}M)";
                mBenchModalMemColor = memDelta >= 10f
                    ? DebugThemePalette.DangerText
                    : (memDelta >= 2f ? DebugThemePalette.AmberText : DebugThemePalette.AccentBright);

                mBenchModalKpiGcVal = $"GC +{report.GcCollectionsDelta}";
                mBenchModalKpiGcSub = $"Unity {report.PeakUnityMemory.FormatBytes()}";

                mBenchModalReportText = report.ToFormattedReport(useAscii);
            }

            // 3. 顶栏：评级徽章 + 标题 + 右上角关闭按钮 + 副标题
            float closeSz = S(26f);
            Rect closeRect = new Rect(modalRect.xMax - pad - closeSz, curY, closeSz, closeSz);
            if (RuntimeHudUIKit.DrawIconOnlyCloseButton(closeRect, mScale))
            {
                CloseBenchmarkReportModal();
                return;
            }

            if (RuntimeHudUIKit.IsRepaintEvent)
            {
                float badgeH = S(19f);
                RuntimeHudUIKit.DrawToneBadge(new Rect(innerX, curY + S(1f), mBenchModalGradeW, badgeH), mBenchModalGradeText, mBenchModalGradeTone);
                float titleX = innerX + mBenchModalGradeW + S(8f);
                float titleMaxW = Mathf.Max(S(60f), closeRect.x - titleX - S(6f));
                RuntimeHudUIKit.DrawColoredLabel(new Rect(titleX, curY - S(1f), titleMaxW, S(22f)), mBenchModalTitle, RuntimeHudUIKit.TitleStyle, DebugThemePalette.TextPrimary);
                RuntimeHudUIKit.DrawColoredLabel(new Rect(innerX, curY + S(23f), innerW - closeSz - S(4f), S(16f)), mBenchModalSub, RuntimeHudUIKit.MicroStyle, DebugThemePalette.TextSecondary);
            }
            curY += S(45f);

            // 4. 核心 6 格 KPI 诊断矩阵（横屏 3×2，竖屏 2×3；极矮窗口自动紧凑卡片高度）
            int cols = wide ? 3 : 2;
            int rows = wide ? 2 : 3;
            float gap = S(6f);
            bool compactModal = (modalH / mScale) < 410f;
            float kpiH = compactModal ? S(50f) : S(58f);
            float kpiW = (innerW - gap * (cols - 1)) / cols;

            if (RuntimeHudUIKit.IsRepaintEvent)
            {
                DrawModalKpiTile(GetGridRect(innerX, curY, kpiW, kpiH, gap, 0, cols),
                    L("平均 / 最低帧率", "Avg / Min FPS"), mBenchModalKpiFpsVal, mBenchModalKpiFpsSub,
                    RuntimeHudTone.Emerald, RuntimeHudUIKit.GetFpsColor(report.AverageFps), compactModal);

                DrawModalKpiTile(GetGridRect(innerX, curY, kpiW, kpiH, gap, 1, cols),
                    L("1% Low 帧率", "1% Low FPS"), mBenchModalKpiLowVal, mBenchModalKpiLowSub,
                    mBenchModalGradeTone, RuntimeHudUIKit.GetFpsColor(report.OnePercentLowFps), compactModal);

                DrawModalKpiTile(GetGridRect(innerX, curY, kpiW, kpiH, gap, 2, cols),
                    L("严重卡顿 (>33.3ms)", "Severe Jank (>33ms)"), mBenchModalKpiJankVal, mBenchModalKpiJankSub,
                    report.Jank33Count > 0 ? RuntimeHudTone.Amber : RuntimeHudTone.Neutral, mBenchModalJankColor, compactModal);

                DrawModalKpiTile(GetGridRect(innerX, curY, kpiW, kpiH, gap, 3, cols),
                    L("纯游戏渲染批次", "Pure Game Batches"), mBenchModalKpiBatchVal, mBenchModalKpiBatchSub,
                    RuntimeHudTone.Cyan, DebugThemePalette.AccentBright, compactModal);

                DrawModalKpiTile(GetGridRect(innerX, curY, kpiW, kpiH, gap, 4, cols),
                    L("托管内存涨跌", "Managed Mem Delta"), mBenchModalKpiMemVal, mBenchModalKpiMemSub,
                    RuntimeHudTone.Neutral, mBenchModalMemColor, compactModal);

                DrawModalKpiTile(GetGridRect(innerX, curY, kpiW, kpiH, gap, 5, cols),
                    L("GC 与原生峰值", "GC & Unity Peak"), mBenchModalKpiGcVal, mBenchModalKpiGcSub,
                    RuntimeHudTone.Indigo, DebugThemePalette.TextPrimary, compactModal);
            }
            curY += rows * kpiH + (rows - 1) * gap + S(8f);

            // 5. 底部操作栏尺寸预留 + 中部完整体检报告滚动区
            float btnH = S(30f);
            bool hasDingStatus = !string.IsNullOrEmpty(mDingTalkStatusMsg);
            float statusH = hasDingStatus ? S(18f) : 0f;
            float bottomY = modalRect.yMax - pad - btnH;
            float wellBottom = bottomY - S(8f) - statusH;
            Rect wellRect = new Rect(innerX, curY, innerW, Mathf.Max(S(52f), wellBottom - curY));
            RuntimeHudUIKit.DrawCodeWell(wellRect);

            Rect scrollArea = new Rect(wellRect.x + S(8f), wellRect.y + S(6f), wellRect.width - S(16f), Mathf.Max(S(36f), wellRect.height - S(12f)));
            float probeW = Mathf.Max(40f, scrollArea.width - S(10f));
            int probeWInt = Mathf.RoundToInt(probeW);
            if (probeWInt != mBenchModalCachedWidthInt || codeFontPx != mBenchModalCachedFontPx)
            {
                mBenchModalCachedWidthInt = probeWInt;
                mBenchModalCachedFontPx = codeFontPx;
                mBenchModalReportHeight = RuntimeHudUIKit.CalcTextHeight(RuntimeHudUIKit.CodeWrapStyle, mBenchModalReportText, probeW) + S(8f);
            }

            float contentH = Mathf.Max(scrollArea.height, mBenchModalReportHeight);
            mBenchModalScroll = RuntimeHudUIKit.BeginScrollView(ScrollIdBenchModal, scrollArea, mBenchModalScroll, new Rect(0f, 0f, probeW, contentH), mScale, false, false);
            if (RuntimeHudUIKit.IsRepaintEvent)
            {
                RuntimeHudUIKit.DrawColoredLabel(new Rect(0f, 0f, probeW, contentH), mBenchModalReportText, RuntimeHudUIKit.CodeWrapStyle, DebugThemePalette.TextPrimary);
            }
            RuntimeHudUIKit.EndScrollView();

            if (hasDingStatus && RuntimeHudUIKit.IsRepaintEvent)
            {
                RuntimeHudUIKit.DrawColoredLabel(
                    new Rect(innerX, wellRect.yMax + S(2f), innerW, statusH),
                    mDingTalkStatusMsg,
                    RuntimeHudUIKit.MicroBoldStyle,
                    DebugThemePalette.AccentBright);
            }

            // 6. 底部三键：复制完整报告 / 推送到钉钉 / 关闭弹窗
            float btnGap = S(8f);
            float btnW = (innerW - btnGap * 2f) / 3f;
            bool copied = Time.unscaledTime < mBenchCopiedFlashUntilTime;

            if (RuntimeHudUIKit.DrawButton(
                new Rect(innerX, bottomY, btnW, btnH),
                copied ? L("已复制报告 ✓", "Copied!") : L("复制完整报告", "Copy Report"),
                copied ? RuntimeHudButtonStyle.PrimaryCyan : RuntimeHudButtonStyle.ToggledCyan,
                mScale))
            {
                RuntimeHudUIKit.CopyToClipboard(mBenchModalReportText);
                mBenchCopiedFlashUntilTime = Time.unscaledTime + 1.5f;
            }

            if (RuntimeHudUIKit.DrawButton(
                new Rect(innerX + btnW + btnGap, bottomY, btnW, btnH),
                mDingTalkSending ? L("正在推送...", "Sending...") : L("推送到钉钉", "Push DingTalk"),
                RuntimeHudButtonStyle.ToggledAmber,
                mScale) && !mDingTalkSending)
            {
                PushMarkdownToDingTalk(
                    $"ZMDebugKit 压测报告 ({report.Label})",
                    "### ZMDebugKit 无头压测体检报告\n```text\n" + report.ToFormattedReport() + "\n```");
            }

            if (RuntimeHudUIKit.DrawButton(
                new Rect(innerX + (btnW + btnGap) * 2f, bottomY, btnW, btnH),
                L("关闭弹窗", "Close"),
                RuntimeHudButtonStyle.Ghost,
                mScale))
            {
                CloseBenchmarkReportModal();
                return;
            }

            // 点击暗色遮罩空白处也可快捷关闭模态弹窗，且吞掉全部指针/滚轮事件避免穿透到下层面板或游戏画面
            Event ev = Event.current;
            if (ev != null)
            {
                if (ev.type == EventType.MouseDown && ev.button == 0 && !modalRect.Contains(ev.mousePosition))
                {
                    CloseBenchmarkReportModal();
                    ev.Use();
                    return;
                }
                if (ev.type == EventType.MouseDown || ev.type == EventType.MouseUp || ev.type == EventType.MouseDrag || ev.type == EventType.ScrollWheel)
                {
                    ev.Use();
                }
            }
        }

        private void DrawModalKpiTile(Rect rect, string title, string value, string sub, RuntimeHudTone tone, Color valueColor, bool compact)
        {
            RuntimeHudUIKit.DrawGlassCard(rect, tone);
            float pad = S(8f);
            float titleY = compact ? S(3f) : S(5f);
            float valY = compact ? S(16f) : S(19f);
            float subY = compact ? S(34f) : S(40f);
            RuntimeHudUIKit.DrawColoredLabel(new Rect(rect.x + pad, rect.y + titleY, rect.width - pad * 2f, S(14f)), title, RuntimeHudUIKit.MicroStyle, DebugThemePalette.TextSecondary);
            RuntimeHudUIKit.DrawColoredLabel(new Rect(rect.x + pad, rect.y + valY, rect.width - pad * 2f, S(21f)), value, RuntimeHudUIKit.KpiValueStyle, valueColor);
            RuntimeHudUIKit.DrawColoredLabel(new Rect(rect.x + pad, rect.y + subY, rect.width - pad * 2f, S(14f)), sub, RuntimeHudUIKit.MicroStyle, DebugThemePalette.TextMuted);
        }

        // ==================== 3. Snapshots（异常快照）页 ====================

        private void DrawSnapshotsTab(Rect area)
        {
            int snapCount = ExceptionSnapshotManager.Shared.SnapshotCount;
            bool diskOn = ExceptionSnapshotManager.Shared.DiskPersistenceEnabled;
            bool useAscii = RuntimeHudUIKit.UseAsciiLabels;
            if (snapCount != mCachedSnapHeaderCount || diskOn != mCachedSnapHeaderDisk || useAscii != mCachedSnapHeaderAscii)
            {
                mCachedSnapHeaderCount = snapCount;
                mCachedSnapHeaderDisk = diskOn;
                mCachedSnapHeaderAscii = useAscii;
                string diskMode = diskOn ? L("磁盘开启", "Disk ON") : L("仅内存", "Mem only");
                mCachedSnapHeaderText = $"{L("异常快照", "Snapshots")} ({snapCount} · {diskMode})";
            }

            float y = area.y;
            float lineH = S(26f);
            float expBtnW = S(96f);

            RuntimeHudUIKit.DrawColoredLabel(
                new Rect(area.x, y, area.width - expBtnW - S(8f), lineH),
                mCachedSnapHeaderText,
                RuntimeHudUIKit.BoldStyle,
                DebugThemePalette.TextPrimary);

            if (snapCount == 0)
            {
                y += lineH + S(5f);
                if (!string.IsNullOrEmpty(mExportMessage))
                {
                    RuntimeHudUIKit.DrawColoredLabel(new Rect(area.x, y, area.width, S(20f)), mExportMessage, RuntimeHudUIKit.MicroStyle, DebugThemePalette.AccentBright);
                    y += S(22f);
                }
                Rect empty = new Rect(area.x, y, area.width, S(58f));
                RuntimeHudUIKit.DrawEmptyStateCard(empty, L("尚未捕获异常快照（触发 Exception / Assert / Fatal 时自动记录）", "No exception snapshots yet."), mScale);
                return;
            }

            ExceptionSnapshotManager.Shared.CopySnapshotsTo(mSnapshotsScratch);
            List<ExceptionSnapshotRecord> snapshots = mSnapshotsScratch;

            int selectedSnapIdx = ResolveSelectedSnapshotIndex(snapshots);
            if (selectedSnapIdx >= 0)
            {
                bool runningExport = mExportStatus == DebugExportStatus.Running;
                string expLbl = runningExport ? L("导出中", "Busy..") : L("导出快照", "Export");
                if (RuntimeHudUIKit.DrawButton(new Rect(area.xMax - expBtnW, y, expBtnW, S(24f)), expLbl, runningExport ? RuntimeHudButtonStyle.Ghost : RuntimeHudButtonStyle.PrimaryCyan, mScale, DebugIconId.Export) && !runningExport)
                {
                    StartSnapshotExport(snapshots[selectedSnapIdx]);
                }
            }
            y += lineH + S(5f);

            if (!string.IsNullOrEmpty(mExportMessage))
            {
                RuntimeHudUIKit.DrawColoredLabel(new Rect(area.x, y, area.width, S(20f)), mExportMessage, RuntimeHudUIKit.MicroStyle, DebugThemePalette.AccentBright);
                y += S(22f);
            }

            float rowH = S(50f);
            float gap = S(6f);
            float stride = rowH + gap;
            bool hasSel = selectedSnapIdx >= 0;
            float availSnapH = Mathf.Max(0f, area.yMax - y);
            float topH = hasSel && availSnapH >= S(126f)
                ? Mathf.Min(Mathf.Clamp(availSnapH * 0.42f, S(80f), S(190f)), Mathf.Max(S(56f), availSnapH - S(60f) - S(6f)))
                : availSnapH;

            Rect topRect = new Rect(area.x, y, area.width, topH);
            float contentH = snapshots.Count * stride;
            float sbReserve = contentH > topH + 1f ? S(10f) : 0f;
            float rowW = topRect.width - sbReserve;
            bool isRepaint = RuntimeHudUIKit.IsRepaintEvent;

            if (isRepaint)
            {
                int widthBucket = Mathf.RoundToInt(Mathf.Max(20f, rowW - S(30f)) * 0.25f);
                int bodyPx = RuntimeHudUIKit.BodyStyle.fontSize;
                if (widthBucket != mSnapRowPreviewWidthBucket || bodyPx != mSnapRowPreviewFontPx)
                {
                    mSnapRowPreviewWidthBucket = widthBucket;
                    mSnapRowPreviewFontPx = bodyPx;
                    mSnapRowPreviewCache.Clear();
                }
            }

            mSecondaryScroll = RuntimeHudUIKit.BeginScrollView(ScrollIdSecondary, topRect, mSecondaryScroll, new Rect(0f, 0f, rowW, Math.Max(topH, contentH)), mScale, false, false);

            for (int i = snapshots.Count - 1; i >= 0; i--)
            {
                ExceptionSnapshotRecord s = snapshots[i];
                int row = snapshots.Count - 1 - i;
                Rect r = new Rect(0f, row * stride, rowW, rowH);
                bool sel = i == selectedSnapIdx;

                if (isRepaint)
                {
                    RuntimeHudUIKit.DrawAccentedLogCard(r, RuntimeHudTone.Crimson, sel);

                    string key = s.SnapshotId ?? string.Empty;
                    int tagFontPx = RuntimeHudUIKit.CenterMicroStyle.fontSize;
                    int ctxCount = s.ContextEvents != null ? s.ContextEvents.Count : 0;
                    if (!mSnapRowPreviewCache.TryGetValue(key, out SnapRowCacheEntry entry))
                    {
                        if (mSnapRowPreviewCache.Count >= 32) mSnapRowPreviewCache.Clear();
                        string tagStr = $"×{s.MergedCount} · Ctx {ctxCount}";
                        entry = new SnapRowCacheEntry
                        {
                            MergedCount = s.MergedCount,
                            CtxCount = ctxCount,
                            TagFontPx = tagFontPx,
                            TagText = tagStr,
                            TagTextWidth = RuntimeHudUIKit.CalcTextWidth(RuntimeHudUIKit.CenterMicroStyle, tagStr),
                            PreviewText = FormatCardTwoLinePreview(s.Message, r.width - S(30f), S(18f))
                        };
                        mSnapRowPreviewCache[key] = entry;
                    }
                    else if (entry.MergedCount != s.MergedCount || entry.CtxCount != ctxCount || entry.TagFontPx != tagFontPx)
                    {
                        entry.MergedCount = s.MergedCount;
                        entry.CtxCount = ctxCount;
                        entry.TagFontPx = tagFontPx;
                        entry.TagText = $"×{s.MergedCount} · Ctx {ctxCount}";
                        entry.TagTextWidth = RuntimeHudUIKit.CalcTextWidth(RuntimeHudUIKit.CenterMicroStyle, entry.TagText);
                        mSnapRowPreviewCache[key] = entry;
                    }

                    float tagW = entry.TagTextWidth + S(12f);
                    RuntimeHudUIKit.DrawCapsuleBadge(new Rect(r.xMax - tagW - S(8f), r.y + S(6f), tagW, S(18f)), entry.TagText, RuntimeHudTone.Amber);

                    RuntimeHudUIKit.DrawColoredLabel(new Rect(r.x + S(20f), r.y + S(6f), r.width - tagW - S(32f), S(18f)), s.ExceptionType, RuntimeHudUIKit.BoldStyle, DebugThemePalette.DangerText);
                    RuntimeHudUIKit.DrawColoredLabel(new Rect(r.x + S(20f), r.y + S(26f), r.width - S(30f), S(18f)), entry.PreviewText, RuntimeHudUIKit.BodyStyle, DebugThemePalette.TextPrimary);
                }

                if (GUI.Button(r, GUIContent.none, GUIStyle.none))
                {
                    mSelectedSnapshotId = sel ? string.Empty : (s.SnapshotId ?? string.Empty);
                    selectedSnapIdx = sel ? -1 : i;
                    mDetailScroll = Vector2.zero;
                }
            }
            RuntimeHudUIKit.EndScrollView();

            float remainSnapDetH = area.yMax - topRect.yMax - S(6f);
            if (selectedSnapIdx >= 0 && selectedSnapIdx < snapshots.Count && remainSnapDetH >= S(56f))
            {
                ExceptionSnapshotRecord sel = snapshots[selectedSnapIdx];
                Rect detRect = new Rect(area.x, topRect.yMax + S(6f), area.width, remainSnapDetH);
                RuntimeHudUIKit.DrawCodeWell(detRect);

                Rect inner = new Rect(detRect.x + S(8f), detRect.y + S(6f), detRect.width - S(16f), detRect.height - S(12f));
                float tw = Mathf.Max(40f, inner.width - S(10f));
                int twInt = Mathf.RoundToInt(tw);
                int codeFontPx = RuntimeHudUIKit.CodeWrapStyle.fontSize;

                if (!string.Equals(sel.SnapshotId, mSnapDetailCacheId, StringComparison.Ordinal)
                    || sel.MergedCount != mSnapDetailCacheMerged
                    || twInt != mSnapDetailCacheWidthInt
                    || codeFontPx != mSnapDetailCacheFontPx)
                {
                    mSnapDetailCacheId = sel.SnapshotId ?? string.Empty;
                    mSnapDetailCacheMerged = sel.MergedCount;
                    mSnapDetailCacheWidthInt = twInt;
                    mSnapDetailCacheFontPx = codeFontPx;

                    mDetailBuilder.Length = 0;
                    mDetailBuilder.AppendLine($"ID: {sel.SnapshotId}  Time: {sel.TimestampUtc}  Merged: x{sel.MergedCount}");
                    mDetailBuilder.AppendLine($"Ver: {sel.AppVersion}  Scene: {sel.SceneName}  Device: {sel.DeviceModel}");
                    mDetailBuilder.AppendLine($"Perf({sel.PerfSampleTimeUtc}): {sel.PerfSummary}");
                    mDetailBuilder.AppendLine($"Trigger: {sel.Message}");
                    if (!string.IsNullOrEmpty(sel.StackTrace)) mDetailBuilder.AppendLine(sel.StackTrace);
                    mDetailBuilder.AppendLine($"\n--- Context ({sel.ContextEvents.Count}) ---");
                    for (int i = 0; i < sel.ContextEvents.Count; i++)
                    {
                        SnapshotEventItem c = sel.ContextEvents[i];
                        mDetailBuilder.AppendLine($"#{c.SequenceId} [{c.Level}] {c.Message}");
                    }

                    mSnapDetailCachedText = RuntimeHudUIKit.ClampForImGuiTextMesh(mDetailBuilder.ToString(), 10000);
                    mSnapDetailCachedTextH = RuntimeHudUIKit.CalcTextHeight(RuntimeHudUIKit.CodeWrapStyle, mSnapDetailCachedText, tw) + S(12f);
                }

                float th = Mathf.Max(inner.height, mSnapDetailCachedTextH);
                mDetailScroll = RuntimeHudUIKit.BeginScrollView(ScrollIdDetail, inner, mDetailScroll, new Rect(0f, 0f, tw, th), mScale, false, false);
                RuntimeHudUIKit.DrawColoredLabel(new Rect(0f, 0f, tw, th), mSnapDetailCachedText, RuntimeHudUIKit.CodeWrapStyle, DebugThemePalette.TextPrimary);
                RuntimeHudUIKit.EndScrollView();
            }
        }

        // ==================== 4. Files（日志文件）页 ====================

        private void DrawFilesTab(Rect area)
        {
            if (!RuntimeHudUIKit.SupportsBackgroundFileThreads)
            {
                DrawWebGlMemoryFilesTab(area);
                return;
            }

            float y = area.y;
            float lineH = S(26f);
            float refBtnW = S(68f);

            bool useAscii = RuntimeHudUIKit.UseAsciiLabels;
            if (string.IsNullOrEmpty(mCachedFilesDirLabel) || useAscii != mCachedFilesDirAscii)
            {
                mCachedFilesDirAscii = useAscii;
                mCachedFilesDirLabel = $"{L("目录", "Dir")}: {GetCachedPersistentDataPath()}";
            }

            RuntimeHudUIKit.DrawColoredLabel(new Rect(area.x, y, area.width - refBtnW - S(8f), lineH), mCachedFilesDirLabel, RuntimeHudUIKit.MicroStyle, DebugThemePalette.TextMuted);
            if (RuntimeHudUIKit.DrawButton(new Rect(area.xMax - refBtnW, y, refBtnW, S(24f)), mFilesScanBusy ? L("扫描中", "Scan..") : L("刷新", "Reload"), RuntimeHudButtonStyle.Ghost, mScale, DebugIconId.Refresh) && !mFilesScanBusy)
            {
                RefreshFilesListAsync();
            }
            y += lineH + S(5f);

            float rowH = S(38f);
            float gap = S(5f);
            float stride = rowH + gap;
            float availFilesH = Mathf.Max(0f, area.yMax - y);
            float listH = Mathf.Max(0f, Mathf.Min(S(172f), availFilesH * 0.44f));
            Rect listRect = new Rect(area.x, y, area.width, listH);

            float contentH = Math.Max(listH, mFileList.Count * stride);
            float sbReserve = contentH > listH + 1f ? S(10f) : 0f;
            mSecondaryScroll = RuntimeHudUIKit.BeginScrollView(ScrollIdSecondary, listRect, mSecondaryScroll, new Rect(0f, 0f, listRect.width - sbReserve, contentH), mScale, false, false);

            if (mFileList.Count == 0)
            {
                Rect empty = new Rect(0f, 0f, listRect.width - sbReserve, S(48f));
                string emptyMsg = mFilesScanBusy
                    ? L("正在后台扫描本地 .log 日志文件...", "Scanning local .log files...")
                    : L("未发现本地 .log 日志文件", "No local .log files found");
                RuntimeHudUIKit.DrawEmptyStateCard(empty, emptyMsg, mScale);
            }
            else
            {
                float btnGap = S(4f);
                float btnW = S(44f);
                float actionsW = btnW * 3f + btnGap * 2f;
                for (int i = 0; i < mFileList.Count; i++)
                {
                    FileListItem item = mFileList[i];
                    Rect r = new Rect(0f, i * stride, listRect.width - sbReserve, rowH);
                    bool selected = string.Equals(mSelectedFileName, item.Name, StringComparison.Ordinal);
                    RuntimeHudUIKit.DrawGlassCard(r, selected ? RuntimeHudTone.Cyan : RuntimeHudTone.Neutral, selected);

                    float textW = Mathf.Max(S(60f), r.width - actionsW - S(20f));
                    RuntimeHudUIKit.DrawColoredLabel(new Rect(r.x + S(10f), r.y + S(4f), textW, S(17f)), item.Name, RuntimeHudUIKit.BoldStyle, DebugThemePalette.TextPrimary);
                    RuntimeHudUIKit.DrawColoredLabel(new Rect(r.x + S(10f), r.y + S(21f), textW, S(14f)), item.Meta, RuntimeHudUIKit.MicroStyle, DebugThemePalette.TextMuted);

                    float btnY = r.y + S(7f);
                    float btnH = r.height - S(14f);
                    float shareX = r.xMax - btnW - S(6f);
                    float analyzeX = shareX - btnGap - btnW;
                    float viewX = analyzeX - btnGap - btnW;

                    bool actionHandled = false;
                    if (RuntimeHudUIKit.DrawButton(new Rect(viewX, btnY, btnW, btnH), L("预览", "View"), selected && !mFilePreviewShowingAnalysis ? RuntimeHudButtonStyle.PrimaryCyan : RuntimeHudButtonStyle.Ghost, mScale))
                    {
                        actionHandled = true;
                        SelectAndPreviewFile(item.Name, item.Path);
                    }

                    if (RuntimeHudUIKit.DrawButton(new Rect(analyzeX, btnY, btnW, btnH), mAsyncFileBusy && selected ? L("...", "...") : L("分析", "Scan"), selected && mFilePreviewShowingAnalysis ? RuntimeHudButtonStyle.ToggledAmber : RuntimeHudButtonStyle.Ghost, mScale) && !mAsyncFileBusy)
                    {
                        actionHandled = true;
                        StartAsyncFileAnalysis(item.Name, item.Path);
                    }

                    if (RuntimeHudUIKit.DrawButton(new Rect(shareX, btnY, btnW, btnH), mAsyncFileBusy && selected ? L("...", "...") : L("分享", "Share"), RuntimeHudButtonStyle.ToggledCyan, mScale) && !mAsyncFileBusy)
                    {
                        actionHandled = true;
                        StartAsyncFileShare(item.Name, item.Path);
                    }

                    // 点击整条卡片任意非按钮区域均可直接选中并预览该日志
                    if (!actionHandled && GUI.Button(r, GUIContent.none, GUIStyle.none))
                    {
                        SelectAndPreviewFile(item.Name, item.Path);
                    }
                }
            }
            RuntimeHudUIKit.EndScrollView();

            float prevTop = listRect.yMax + S(6f);
            Rect prevRect = new Rect(area.x, prevTop, area.width, Mathf.Max(S(64f), area.yMax - prevTop));
            RuntimeHudUIKit.DrawCodeWell(prevRect);

            float barH = !string.IsNullOrEmpty(mSelectedFileName) || !string.IsNullOrEmpty(mFileActionMessage) ? S(24f) : 0f;
            if (barH > 0f)
            {
                float barY = prevRect.y + S(5f);
                float pushW = S(52f);
                float copyW = S(46f);
                float rightOccupied = S(8f);
                bool copiedFlash = Time.unscaledTime < mFileCopiedFlashUntilTime;

                if (!string.IsNullOrEmpty(mSelectedFilePreview))
                {
                    if (RuntimeHudUIKit.DrawCompactCyanButton(
                        new Rect(prevRect.xMax - pushW - S(8f), barY + S(2f), pushW, S(20f)),
                        mDingTalkSending ? L("推送中", "Send..") : L("推钉钉", "Ding"),
                        softToggled: true,
                        mScale) && !mDingTalkSending)
                    {
                        string title = $"ZMDebugKit 日志 ({mSelectedFileName})";
                        string body = $"### {title}\n> 设备: {SystemInfo.deviceModel} · 版本: v{Application.version}\n\n```text\n{mSelectedFilePreview}\n```";
                        PushMarkdownToDingTalk(title, body, updateFileMessage: true);
                    }
                    rightOccupied += pushW + S(5f);

                    if (RuntimeHudUIKit.DrawCompactCyanButton(
                        new Rect(prevRect.xMax - rightOccupied - copyW, barY + S(2f), copyW, S(20f)),
                        copiedFlash ? L("已复制", "Copied") : L("复制", "Copy"),
                        softToggled: copiedFlash,
                        mScale))
                    {
                        RuntimeHudUIKit.CopyToClipboard(mSelectedFilePreview);
                        mFileCopiedFlashUntilTime = Time.unscaledTime + 1.5f;
                    }
                    rightOccupied += copyW + S(8f);
                }

                string barTitle;
                if (!string.IsNullOrEmpty(mFileActionMessage))
                {
                    barTitle = mFileActionMessage;
                }
                else
                {
                    if (!string.Equals(mSelectedFileName, mCachedFileBarName, StringComparison.Ordinal)
                        || mFilePreviewShowingAnalysis != mCachedFileBarAnalysis
                        || useAscii != mCachedFileBarAscii)
                    {
                        mCachedFileBarName = mSelectedFileName;
                        mCachedFileBarAnalysis = mFilePreviewShowingAnalysis;
                        mCachedFileBarAscii = useAscii;
                        mCachedFileBarTitle = mFilePreviewShowingAnalysis
                            ? $"{L("诊断报告", "Analysis")} · {mSelectedFileName}"
                            : $"{L("末尾预览", "Tail Preview")} · {mSelectedFileName}";
                    }
                    barTitle = mCachedFileBarTitle;
                }
                RuntimeHudUIKit.DrawColoredLabel(
                    new Rect(prevRect.x + S(8f), barY, Mathf.Max(24f, prevRect.width - rightOccupied - S(12f)), barH),
                    barTitle,
                    RuntimeHudUIKit.MicroBoldStyle,
                    !string.IsNullOrEmpty(mFileActionMessage) ? DebugThemePalette.AccentBright : DebugThemePalette.TextSecondary);
            }

            string rawContent = string.IsNullOrEmpty(mSelectedFileName)
                ? L("点击上方任意日志行查看末尾预览，或点「分析」异步统计异常 Top5、「分享」直发钉钉/微信。", "Tap any log row to preview, or tap Scan / Share.")
                : mSelectedFilePreview;
            Rect inner = new Rect(prevRect.x + S(8f), prevRect.y + S(6f) + barH, prevRect.width - S(16f), Mathf.Max(S(24f), prevRect.height - S(12f) - barH));
            float tw = Mathf.Max(40f, inner.width - S(10f));
            int twInt = Mathf.RoundToInt(tw);
            int codeFontPx = RuntimeHudUIKit.CodeWrapStyle.fontSize;
            if (!ReferenceEquals(rawContent, mFilePreviewCacheRawRef)
                || !string.Equals(mSelectedFileName, mFilePreviewCacheName, StringComparison.Ordinal)
                || twInt != mFilePreviewCacheWidthInt
                || codeFontPx != mFilePreviewCacheFontPx)
            {
                mFilePreviewCacheRawRef = rawContent;
                mFilePreviewCacheName = mSelectedFileName ?? string.Empty;
                mFilePreviewCacheWidthInt = twInt;
                mFilePreviewCacheFontPx = codeFontPx;
                mFilePreviewCachedText = RuntimeHudUIKit.ClampForImGuiTextMesh(rawContent, 10000);
                mFilePreviewCachedTextH = RuntimeHudUIKit.CalcTextHeight(RuntimeHudUIKit.CodeWrapStyle, mFilePreviewCachedText, tw) + S(12f);
            }

            float th = Mathf.Max(inner.height, mFilePreviewCachedTextH);
            mDetailScroll = RuntimeHudUIKit.BeginScrollView(ScrollIdDetail, inner, mDetailScroll, new Rect(0f, 0f, tw, th), mScale, false, false);
            RuntimeHudUIKit.DrawColoredLabel(new Rect(0f, 0f, tw, th), mFilePreviewCachedText, RuntimeHudUIKit.CodeWrapStyle, DebugThemePalette.TextPrimary);
            RuntimeHudUIKit.EndScrollView();
        }

        private void DrawWebGlMemoryFilesTab(Rect area)
        {
            float y = area.y;
            bool isWx = RuntimeHudUIKit.IsWeChatMiniGameRuntime;
            string envTitle = isWx
                ? L("微信小游戏 · 内存日志沙盒模式", "WeChat MiniGame · In-Memory Sandbox")
                : L("WebGL 浏览器 · 内存日志与下载模式", "WebGL Browser · In-Memory & Download");
            string envDesc = isWx
                ? L("单线程无本地文件线程，支持一键脱敏复制到剪贴板（自动 wx.setClipboardData）及直推钉钉群。", "Single-threaded sandbox: 1-tap sanitized copy (auto wx.setClipboardData) & DingTalk push.")
                : L("单线程无本地文件线程，支持浏览器直接下载脱敏 .log/.json 文件、一键复制与直推钉钉群。", "Single-threaded sandbox: browser .log/.json download, clipboard copy & DingTalk push.");

            Rect headerCard = new Rect(area.x, y, area.width, S(82f));
            RuntimeHudUIKit.DrawGlassCard(headerCard, RuntimeHudTone.Cyan);
            RuntimeHudUIKit.DrawColoredLabel(new Rect(headerCard.x + S(10f), headerCard.y + S(8f), headerCard.width - S(20f), S(20f)), envTitle, RuntimeHudUIKit.BoldStyle, DebugThemePalette.AccentBright);
            RuntimeHudUIKit.DrawColoredLabel(new Rect(headerCard.x + S(10f), headerCard.y + S(29f), headerCard.width - S(20f), S(32f)), envDesc, RuntimeHudUIKit.WrapStyle, DebugThemePalette.TextSecondary);
            int wStored = mStore.StoredCount, wErr = mStore.ErrorBadgeCount, wWrn = mStore.WarningBadgeCount, wInf = mStore.InfoBadgeCount;
            long wDrop = mStore.TotalDroppedCount;
            if (wStored != mCachedWebGlStored || wErr != mCachedWebGlErr || wWrn != mCachedWebGlWrn || wInf != mCachedWebGlInf || wDrop != mCachedWebGlDrop)
            {
                mCachedWebGlStored = wStored;
                mCachedWebGlErr = wErr;
                mCachedWebGlWrn = wWrn;
                mCachedWebGlInf = wInf;
                mCachedWebGlDrop = wDrop;
                mCachedWebGlSummary = $"Buffered {wStored} · ERR {wErr} · WRN {wWrn} · INF {wInf} · Drop {wDrop}";
            }
            RuntimeHudUIKit.DrawColoredLabel(
                new Rect(headerCard.x + S(10f), headerCard.y + S(60f), headerCard.width - S(20f), S(16f)),
                mCachedWebGlSummary,
                RuntimeHudUIKit.MicroStyle,
                DebugThemePalette.TextMuted);
            y += headerCard.height + S(8f);

            float btnH = S(30f);
            float gap = S(6f);
            int snapCount = ExceptionSnapshotManager.Shared.SnapshotCount;
            int btnCount = snapCount > 0 ? 3 : 2;
            float btnW = (area.width - gap * (btnCount - 1)) / btnCount;

            string exportLbl = isWx ? L("复制脱敏日志", "Copy Logs") : L("下载/复制日志", "Download Logs");
            if (RuntimeHudUIKit.DrawButton(new Rect(area.x, y, btnW, btnH), exportLbl, RuntimeHudButtonStyle.PrimaryCyan, mScale, DebugIconId.Export))
            {
                StartConsoleExport();
                mFileActionMessage = mExportMessage;
            }

            if (RuntimeHudUIKit.DrawButton(new Rect(area.x + btnW + gap, y, btnW, btnH), mDingTalkSending ? L("推送中", "Sending..") : L("推钉钉", "Push DingTalk"), RuntimeHudButtonStyle.ToggledAmber, mScale) && !mDingTalkSending)
            {
                List<LogEventRecord> snapRows = mStore.CreateFilteredExportSnapshot();
                string txt = DebugLogExporter.BuildSanitizedLogsText(snapRows, isWx ? "WeChatMiniGame" : "WebGL", Debuger.cfg?.snapshotAndExportFilter, 10 * 1024, out int cnt, out _);
                string title = isWx ? "ZMDebugKit 小游戏日志" : "ZMDebugKit WebGL 日志";
                string body = $"### {title}\n- 条数: `{cnt}` · ERR `{mStore.ErrorBadgeCount}` · WRN `{mStore.WarningBadgeCount}`\n\n```text\n{txt}\n```";
                PushMarkdownToDingTalk(title, body, updateFileMessage: true);
            }

            if (snapCount > 0)
            {
                if (RuntimeHudUIKit.DrawButton(new Rect(area.x + (btnW + gap) * 2f, y, btnW, btnH), L("导出最新快照", "Export Snap"), RuntimeHudButtonStyle.ToggledCyan, mScale))
                {
                    ExceptionSnapshotManager.Shared.CopySnapshotsTo(mSnapshotsScratch);
                    if (mSnapshotsScratch.Count > 0)
                    {
                        StartSnapshotExport(mSnapshotsScratch[mSnapshotsScratch.Count - 1]);
                        mFileActionMessage = mExportMessage;
                    }
                }
            }
            y += btnH + S(8f);

            string status = !string.IsNullOrEmpty(mFileActionMessage) ? mFileActionMessage : mExportMessage;
            if (!string.IsNullOrEmpty(status))
            {
                RuntimeHudUIKit.DrawColoredLabel(new Rect(area.x, y, area.width, S(20f)), status, RuntimeHudUIKit.MicroBoldStyle, DebugThemePalette.AccentBright);
                y += S(22f);
            }

            Rect tipCard = new Rect(area.x, y, area.width, Mathf.Max(S(64f), area.yMax - y));
            RuntimeHudUIKit.DrawCodeWell(tipCard);
            string tipText = isWx
                ? L("微信小游戏接入提示：\n1. 剪贴板复制已内置自动调用 wx.setClipboardData，亦可通过 LogConfig.clipboardCopyHandler 覆写。\n2. 若需显示中文界面，请将项目内置字体传入 LogConfig.viewerFont。\n3. 使用钉钉 Webhook 推送时，请在小游戏后台 request 合法域名加入 oapi.dingtalk.com（或开发工具开启不校验合法域名）。",
                    "WeChat MiniGame Tips:\n1. Clipboard copy auto-calls wx.setClipboardData (or override via LogConfig.clipboardCopyHandler).\n2. Pass a bundled CJK Font to LogConfig.viewerFont for Chinese UI labels.\n3. Whitelist oapi.dingtalk.com in MiniGame request domains for DingTalk push.")
                : L("WebGL 接入提示：\n1. 点击「下载/复制日志」将在浏览器自动下载脱敏 .log 文件并同步写入剪贴板。\n2. 若需显示中文界面，请将项目内置字体传入 LogConfig.viewerFont（未传时自动使用清晰英文避免方框）。\n3. 摇一摇与三指长按 0.65s 在移动浏览器均已支持，桌面浏览器可按 F12 开关面板。",
                    "WebGL Tips:\n1. Tap 'Download Logs' to save a sanitized .log file in browser and copy to clipboard.\n2. Pass a bundled CJK Font to LogConfig.viewerFont for Chinese labels.\n3. 3-finger hold (0.65s) on mobile browser or F12 on desktop toggles the HUD.");
            RuntimeHudUIKit.DrawColoredLabel(new Rect(tipCard.x + S(10f), tipCard.y + S(8f), tipCard.width - S(20f), tipCard.height - S(16f)), tipText, RuntimeHudUIKit.CodeWrapStyle, DebugThemePalette.TextSecondary);
        }

        private void SelectAndPreviewFile(string fileName, string fullPath)
        {
            mSelectedFileName = fileName;
            mSelectedFilePath = fullPath;
            mFilePreviewShowingAnalysis = false;
            mFileActionMessage = string.Empty;
            mDetailScroll = Vector2.zero;
            string emptyLabel = L("（空文件）", "(Empty file)");

            if (!RuntimeHudUIKit.SupportsBackgroundFileThreads)
            {
                mSelectedFilePreview = ReadFileTailSafe(fullPath, emptyLabel);
                return;
            }

            int seq = Interlocked.Increment(ref mFilePreviewReqSeq);
            mSelectedFilePreview = L("正在异步读取日志末尾...", "Loading log tail...");
            Task.Run(() =>
            {
                string tail = ReadFileTailSafe(fullPath, emptyLabel);
                lock (mAsyncFileLock)
                {
                    if (seq >= mPendingPreviewSeq)
                    {
                        mPendingPreviewSeq = seq;
                        mPendingPreviewPath = fullPath;
                        mPendingPreviewText = tail;
                        mPendingPreviewReady = true;
                    }
                }
            });
        }

        private void StartAsyncFileAnalysis(string fileName, string fullPath)
        {
            mSelectedFileName = fileName;
            mSelectedFilePath = fullPath;
            mFilePreviewShowingAnalysis = true;
            mFileActionMessage = L("后台流式分析中...", "Scanning file asynchronously...");
            Func<string, string> sanitizer = Debuger.cfg?.snapshotAndExportFilter;
            bool useAscii = RuntimeHudUIKit.UseAsciiLabels;
            int reqSeq = Interlocked.Increment(ref mFileAnalysisReqSeq);

            if (!RuntimeHudUIKit.SupportsBackgroundFileThreads)
            {
                DebugLogExporter.LogFileAnalysisReport report = DebugLogExporter.AnalyzeLogFile(fullPath, sanitizer);
                string formatted = report.ToFormattedReport();
                mLastAnalyzedPath = fullPath;
                mLastAnalyzedReport = formatted;
                mLastAnalyzedFileLength = report.FileBytes;
                mSelectedFilePreview = formatted;
                mFileActionMessage = useAscii
                    ? $"Scanned: EXC {report.ExceptionCount} · ERR {report.ErrorCount} · WRN {report.WarningCount}"
                    : $"分析完成：EXC {report.ExceptionCount} · ERR {report.ErrorCount} · WRN {report.WarningCount}";
                mDetailScroll = Vector2.zero;
                return;
            }

            mAsyncFileBusy = true;
            Task.Run(() =>
            {
                try
                {
                    DebugLogExporter.LogFileAnalysisReport report = DebugLogExporter.AnalyzeLogFile(fullPath, sanitizer);
                    string formatted = report.ToFormattedReport();
                    string msg = useAscii
                        ? $"Scanned: EXC {report.ExceptionCount} · ERR {report.ErrorCount} · WRN {report.WarningCount}"
                        : $"分析完成：EXC {report.ExceptionCount} · ERR {report.ErrorCount} · WRN {report.WarningCount}";
                    lock (mAsyncFileLock)
                    {
                        if (reqSeq >= mPendingAnalysisSeq)
                        {
                            mPendingAnalysisSeq = reqSeq;
                            mPendingAnalysisPath = fullPath;
                            mPendingAnalysisName = fileName;
                            mPendingAnalysisReport = formatted;
                            mPendingAnalysisMsg = msg;
                            mPendingAnalysisFileLen = report.FileBytes;
                            mPendingAnalysisReady = true;
                        }
                    }
                }
                catch (Exception ex)
                {
                    lock (mAsyncFileLock)
                    {
                        if (reqSeq >= mPendingAnalysisSeq)
                        {
                            mPendingAnalysisSeq = reqSeq;
                            mPendingAnalysisPath = fullPath;
                            mPendingAnalysisName = fileName;
                            mPendingAnalysisReport = $"Analysis failed: {ex.GetType().Name}: {ex.Message}";
                            mPendingAnalysisMsg = useAscii ? "Analysis failed" : $"分析失败: {ex.GetType().Name}";
                            mPendingAnalysisFileLen = -1L;
                            mPendingAnalysisReady = true;
                        }
                    }
                }
                finally
                {
                    mAsyncFileBusy = false;
                }
            });
        }

        private void StartAsyncFileShare(string fileName, string fullPath)
        {
            mSelectedFileName = fileName;
            mSelectedFilePath = fullPath;
            mFileActionMessage = L("正在后台脱敏准备分享文件...", "Preparing sanitized share file...");
            Func<string, string> sanitizer = Debuger.cfg?.snapshotAndExportFilter;
            string exportDir = Path.Combine(GetCachedPersistentDataPath(), "ZMDebugExports");
            string cachedPath = mLastAnalyzedPath;
            string cachedReportSnapshot = mLastAnalyzedReport;
            long cachedLen = mLastAnalyzedFileLength;
            string emptyLabel = L("（空文件）", "(Empty file)");

            if (!RuntimeHudUIKit.SupportsBackgroundFileThreads)
            {
                bool cacheFresh = string.Equals(cachedPath, fullPath, StringComparison.Ordinal)
                    && !string.IsNullOrEmpty(cachedReportSnapshot)
                    && File.Exists(fullPath)
                    && new FileInfo(fullPath).Length == cachedLen;
                string summary = cacheFresh
                    ? cachedReportSnapshot
                    : DebugLogExporter.AnalyzeLogFile(fullPath, sanitizer).ToFormattedReport();
                string tail = ReadFileTailSafe(fullPath, emptyLabel);
                PreparedShareBundle bundle = DebugLogShareBridge.PrepareShareBundle(fullPath, exportDir, summary, tail, sanitizer);
                DebugLogShareBridge.InvokePreparedShareOnMainThread(bundle, out mFileActionMessage);
                return;
            }

            mAsyncFileBusy = true;
            Task.Run(() =>
            {
                try
                {
                    bool cacheFresh = string.Equals(cachedPath, fullPath, StringComparison.Ordinal)
                        && !string.IsNullOrEmpty(cachedReportSnapshot)
                        && File.Exists(fullPath)
                        && new FileInfo(fullPath).Length == cachedLen;
                    string summary = cacheFresh
                        ? cachedReportSnapshot
                        : DebugLogExporter.AnalyzeLogFile(fullPath, sanitizer).ToFormattedReport();
                    string tail = ReadFileTailSafe(fullPath, emptyLabel);
                    PreparedShareBundle bundle = DebugLogShareBridge.PrepareShareBundle(fullPath, exportDir, summary, tail, sanitizer);
                    lock (mAsyncFileLock)
                    {
                        mPendingShareBundle = bundle;
                        mPendingShareReady = true;
                    }
                }
                catch (Exception ex)
                {
                    lock (mAsyncFileLock)
                    {
                        mPendingShareBundle = new PreparedShareBundle
                        {
                            Succeeded = false,
                            ErrorMessage = $"Share prepare failed: {ex.GetType().Name}"
                        };
                        mPendingShareReady = true;
                    }
                }
                finally
                {
                    mAsyncFileBusy = false;
                }
            });
        }

        private void PushMarkdownToDingTalk(string title, string markdownBody, bool updateFileMessage = false)
        {
            string url = !string.IsNullOrEmpty(mDingTalkUrlDraft) ? mDingTalkUrlDraft : (Debuger.cfg?.dingTalkWebhookUrl ?? string.Empty);
            string secret = !string.IsNullOrEmpty(mDingTalkSecretDraft) ? mDingTalkSecretDraft : (Debuger.cfg?.dingTalkSecret ?? string.Empty);
            mDingTalkSending = true;
            mDingTalkStatusMsg = L("正在直推钉钉群...", "Sending to DingTalk...");
            if (updateFileMessage) mFileActionMessage = mDingTalkStatusMsg;

            StartCoroutine(DingTalkWebhookSender.SendMarkdownCoroutine(
                url,
                secret,
                title,
                markdownBody,
                Debuger.cfg?.snapshotAndExportFilter,
                (ok, msg) =>
                {
                    mDingTalkSending = false;
                    mDingTalkStatusMsg = msg;
                    if (updateFileMessage) mFileActionMessage = msg;
                }));
        }

        // ==================== 5. Watch（实时监视）页 ====================

        private void DrawWatchTab(Rect area)
        {
            float lineH = S(24f);
            if (sExtensionSource == null)
            {
                Rect empty = new Rect(area.x, area.y, area.width, S(54f));
                RuntimeHudUIKit.DrawEmptyStateCard(empty, L("未连接 F08 数据监视源", "Watch data source unavailable"), mScale);
                return;
            }

            bool useAscii = RuntimeHudUIKit.UseAsciiLabels;
            float now = Time.unscaledTime;
            if (mWatchCacheDirty || now >= mNextWatchRefreshTime)
            {
                mWatchCacheDirty = false;
                mNextWatchRefreshTime = now + 0.25f;
                mCachedWatchItems = sExtensionSource.GetWatchSnapshots();
                mCachedWatchValues.Clear();
                string pendingText = L("待采样", "Pending");
                for (int i = 0; i < mCachedWatchItems.Count; i++)
                {
                    DebugWatchSnapshot w = mCachedWatchItems[i];
                    mCachedWatchValues.Add(w.HasError ? ("ERR: " + w.ErrorText) : (w.HasSampled ? w.ValueText : pendingText));
                }
            }

            List<DebugWatchSnapshot> items = mCachedWatchItems;
            if (items.Count != mCachedWatchHeaderCount || useAscii != mCachedWatchHeaderAscii)
            {
                mCachedWatchHeaderCount = items.Count;
                mCachedWatchHeaderAscii = useAscii;
                mCachedWatchHeaderText = $"{L("F08 实时监视项", "Live Watches")} ({items.Count} · 4 Hz)";
            }

            RuntimeHudUIKit.DrawColoredLabel(new Rect(area.x, area.y, area.width, lineH), mCachedWatchHeaderText, RuntimeHudUIKit.BoldStyle, DebugThemePalette.TextPrimary);

            Rect listRect = new Rect(area.x, area.y + lineH + S(6f), area.width, Mathf.Max(S(50f), area.height - lineH - S(6f)));
            if (items.Count == 0)
            {
                Rect empty = new Rect(listRect.x, listRect.y, listRect.width, S(56f));
                RuntimeHudUIKit.DrawEmptyStateCard(empty, L("暂无监视项，可使用 Debuger.Watch(\"名称\", () => value, owner: this) 注册。", "No watches registered (use Debuger.Watch(...))."), mScale);
                return;
            }

            float rowH = S(40f);
            float gap = S(6f);
            float stride = rowH + gap;
            float contentH = items.Count * stride;
            float sbReserve = contentH > listRect.height + 1f ? S(10f) : 0f;

            float rowW = listRect.width - sbReserve;
            mSecondaryScroll = RuntimeHudUIKit.BeginScrollView(ScrollIdSecondary, listRect, mSecondaryScroll, new Rect(0f, 0f, rowW, Math.Max(listRect.height, contentH)), mScale, false, false);
            if (RuntimeHudUIKit.IsRepaintEvent)
            {
                int microPx = RuntimeHudUIKit.CenterMicroStyle.fontSize;
                if (mCachedWatchGroupWidths.Count != items.Count || microPx != mCachedWatchGroupFontPx)
                {
                    mCachedWatchGroupFontPx = microPx;
                    mCachedWatchGroupWidths.Clear();
                    for (int i = 0; i < items.Count; i++)
                    {
                        string g = items[i].Group;
                        mCachedWatchGroupWidths.Add(string.IsNullOrEmpty(g) ? 0f : RuntimeHudUIKit.CalcTextWidth(RuntimeHudUIKit.CenterMicroStyle, g));
                    }
                }

                int first = Mathf.Max(0, Mathf.FloorToInt(mSecondaryScroll.y / stride) - 1);
                int last = Mathf.Min(items.Count - 1, Mathf.CeilToInt((mSecondaryScroll.y + listRect.height) / stride) + 1);

                // 三趟分层绘制（不重叠）：卡片底 -> 分组徽章底 -> 全部文字单 DrawCall 合批
                for (int i = first; i <= last; i++)
                {
                    DebugWatchSnapshot w = items[i];
                    RuntimeHudUIKit.DrawGlassCard(new Rect(0f, i * stride, rowW, rowH), w.HasError ? RuntimeHudTone.Crimson : RuntimeHudTone.Neutral);
                }
                for (int i = first; i <= last; i++)
                {
                    DebugWatchSnapshot w = items[i];
                    if (!string.IsNullOrEmpty(w.Group))
                    {
                        float gw = mCachedWatchGroupWidths[i] + S(12f);
                        RuntimeHudUIKit.DrawToneBadgeBgOnly(new Rect(S(10f), i * stride + (rowH - S(18f)) * 0.5f, gw, S(18f)), RuntimeHudTone.Cyan);
                    }
                }
                Color badgeTextCol = RuntimeHudUIKit.GetToneText(RuntimeHudTone.Cyan);
                for (int i = first; i <= last; i++)
                {
                    DebugWatchSnapshot w = items[i];
                    float ry = i * stride;
                    float lx = S(10f);
                    if (!string.IsNullOrEmpty(w.Group))
                    {
                        float gw = mCachedWatchGroupWidths[i] + S(12f);
                        RuntimeHudUIKit.DrawColoredLabel(new Rect(lx, ry + (rowH - S(18f)) * 0.5f, gw, S(18f)), w.Group, RuntimeHudUIKit.CenterMicroStyle, badgeTextCol);
                        lx += gw + S(6f);
                    }

                    float nameW = Mathf.Max(S(60f), rowW * 0.50f - lx);
                    RuntimeHudUIKit.DrawColoredLabel(new Rect(lx, ry, nameW, rowH), w.Name, RuntimeHudUIKit.BodyStyle, DebugThemePalette.TextPrimary);

                    string val = i < mCachedWatchValues.Count ? mCachedWatchValues[i] : string.Empty;
                    Color valCol = w.HasError ? DebugThemePalette.DangerText : DebugThemePalette.AccentBright;
                    RuntimeHudUIKit.DrawColoredLabel(new Rect(rowW * 0.52f, ry, rowW * 0.44f, rowH), val, RuntimeHudUIKit.BoldStyle, valCol);
                }
            }
            RuntimeHudUIKit.EndScrollView();
        }

        // ==================== 6. Modules（业务模块）页 ====================

        private void DrawModulesTab(Rect area)
        {
            float lineH = S(24f);
            if (sExtensionSource == null)
            {
                Rect empty = new Rect(area.x, area.y, area.width, S(54f));
                RuntimeHudUIKit.DrawEmptyStateCard(empty, L("未连接 F08 自定义模块源", "Module data source unavailable"), mScale);
                return;
            }

            bool useAscii = RuntimeHudUIKit.UseAsciiLabels;
            float now = Time.unscaledTime;
            if (mModulesCacheDirty || now >= mNextModulesRefreshTime)
            {
                mModulesCacheDirty = false;
                mNextModulesRefreshTime = now + 0.25f;
                mCachedModuleViews = sExtensionSource.CollectVisibleModuleViews();
                mCachedModuleTitles.Clear();
                mCachedModuleErrors.Clear();
                mCachedModuleRowLabels.Clear();
                for (int i = 0; i < mCachedModuleViews.Count; i++)
                {
                    DebugModuleViewData v = mCachedModuleViews[i];
                    mCachedModuleTitles.Add($"{v.Title}  ({v.ModuleId})  {v.Summary}");
                    mCachedModuleErrors.Add(v.HasError ? ("Error: " + v.ErrorMessage) : string.Empty);
                    if (v.HasError || v.Rows == null || v.Rows.Count == 0)
                    {
                        mCachedModuleRowLabels.Add(Array.Empty<string>());
                    }
                    else
                    {
                        string[] rowLabels = new string[v.Rows.Count];
                        for (int r = 0; r < v.Rows.Count; r++)
                        {
                            DebugModuleRow row = v.Rows[r];
                            rowLabels[r] = string.IsNullOrEmpty(row.Section) ? row.Label : $"[{row.Section}] {row.Label}";
                        }
                        mCachedModuleRowLabels.Add(rowLabels);
                    }
                }
            }

            List<DebugModuleViewData> views = mCachedModuleViews;
            if (views.Count != mCachedModulesHeaderCount || useAscii != mCachedModulesHeaderAscii)
            {
                mCachedModulesHeaderCount = views.Count;
                mCachedModulesHeaderAscii = useAscii;
                mCachedModulesHeaderText = $"{L("F08 自定义调试模块", "Custom Modules")} ({views.Count})";
            }

            RuntimeHudUIKit.DrawColoredLabel(new Rect(area.x, area.y, area.width, lineH), mCachedModulesHeaderText, RuntimeHudUIKit.BoldStyle, DebugThemePalette.TextPrimary);

            Rect listRect = new Rect(area.x, area.y + lineH + S(6f), area.width, Mathf.Max(S(50f), area.height - lineH - S(6f)));
            if (views.Count == 0)
            {
                Rect empty = new Rect(listRect.x, listRect.y, listRect.width, S(56f));
                RuntimeHudUIKit.DrawEmptyStateCard(empty, L("暂无注册模块，可使用 Debuger.RegisterModule(module, owner: this) 注册。", "No custom modules registered."), mScale);
                return;
            }

            float rowH = S(24f);
            float cardHeaderH = S(34f);
            float gap = S(8f);
            float totalH = 0f;
            for (int i = 0; i < views.Count; i++)
            {
                totalH += cardHeaderH + Math.Max(1, views[i].Rows.Count) * rowH + S(12f) + gap;
            }

            float sbReserve = totalH > listRect.height + 1f ? S(10f) : 0f;
            mSecondaryScroll = RuntimeHudUIKit.BeginScrollView(ScrollIdSecondary, listRect, mSecondaryScroll, new Rect(0f, 0f, listRect.width - sbReserve, Math.Max(listRect.height, totalH)), mScale, false, false);

            if (RuntimeHudUIKit.IsRepaintEvent)
            {
                float y = 0f;
                float visTop = mSecondaryScroll.y;
                float visBot = visTop + listRect.height;
                for (int i = 0; i < views.Count; i++)
                {
                    DebugModuleViewData v = views[i];
                    float cardH = cardHeaderH + Math.Max(1, v.Rows.Count) * rowH + S(12f);
                    if (y + cardH < visTop - S(20f) || y > visBot + S(20f))
                    {
                        y += cardH + gap;
                        continue;
                    }

                    Rect card = new Rect(0f, y, listRect.width - sbReserve, cardH);
                    RuntimeHudUIKit.DrawAccentedLogCard(card, v.HasError ? RuntimeHudTone.Crimson : RuntimeHudTone.Cyan, selected: false);

                    string headerTitle = i < mCachedModuleTitles.Count ? mCachedModuleTitles[i] : v.Title;
                    RuntimeHudUIKit.DrawColoredLabel(new Rect(card.x + S(20f), card.y + S(6f), card.width - S(30f), S(22f)), headerTitle, RuntimeHudUIKit.BoldStyle, DebugThemePalette.AccentBright);
                    RuntimeHudUIKit.DrawHorizontalDivider(new Rect(card.x + S(18f), card.y + cardHeaderH - S(2f), card.width - S(28f), 1f));

                    float ry = card.y + cardHeaderH + S(3f);
                    if (v.HasError)
                    {
                        string errTxt = i < mCachedModuleErrors.Count ? mCachedModuleErrors[i] : ("Error: " + v.ErrorMessage);
                        RuntimeHudUIKit.DrawColoredLabel(new Rect(card.x + S(20f), ry, card.width - S(30f), rowH), errTxt, RuntimeHudUIKit.BodyStyle, DebugThemePalette.DangerText);
                    }
                    else
                    {
                        string[] rowLabels = i < mCachedModuleRowLabels.Count ? mCachedModuleRowLabels[i] : null;
                        for (int r = 0; r < v.Rows.Count; r++)
                        {
                            DebugModuleRow row = v.Rows[r];
                            string lbl = (rowLabels != null && r < rowLabels.Length) ? rowLabels[r] : row.Label;
                            RuntimeHudUIKit.DrawColoredLabel(new Rect(card.x + S(20f), ry, card.width * 0.50f, rowH), lbl, RuntimeHudUIKit.MicroStyle, DebugThemePalette.TextSecondary);
                            RuntimeHudUIKit.DrawColoredLabel(new Rect(card.x + card.width * 0.54f, ry, card.width * 0.42f, rowH), row.Value, RuntimeHudUIKit.BoldStyle, DebugThemePalette.GetToneColor(row.Tone));
                            ry += rowH;
                        }
                    }
                    y += cardH + gap;
                }
            }
            RuntimeHudUIKit.EndScrollView();
        }

        // ==================== 7. System（设置与会话）页 ====================

        private static string GetLogLevelDisplayName(LogLevel level)
        {
            switch (level)
            {
                case LogLevel.Trace: return "Trace";
                case LogLevel.Debug: return "Debug";
                case LogLevel.Info: return "Info";
                case LogLevel.Warning: return "Warning";
                case LogLevel.Error: return "Error";
                case LogLevel.Fatal: return "Fatal";
                case LogLevel.Off: return "Off";
                default: return level.ToString();
            }
        }

        private void EnsureSystemInfoCache()
        {
            if (mCachedSysAppVer == null)
            {
                mCachedSysAppVer = Application.version ?? string.Empty;
                mCachedSysDeviceModel = SystemInfo.deviceModel ?? string.Empty;
                mCachedSysMemMb = SystemInfo.systemMemorySize;
            }

            float now = Time.unscaledTime;
            bool needRefresh = mSysInfoDirty || now >= mNextSysInfoRefreshTime;
            if (!needRefresh) return;

            mSysInfoDirty = false;
            mNextSysInfoRefreshTime = now + 1.0f;

            string sceneName = SceneManager.GetActiveScene().name ?? string.Empty;
            LogConfigSource cfgSrc = Debuger.ActiveConfigSource;
            DebugPresetKind presetKind = Debuger.ActivePresetKind;
            int sw = Screen.width;
            int sh = Screen.height;
            int dpi = Mathf.RoundToInt(Screen.dpi);

            if (!string.Equals(sceneName, mCachedSysSceneName, StringComparison.Ordinal)
                || cfgSrc != mCachedSysConfigSrc
                || presetKind != mCachedSysPresetKind
                || string.IsNullOrEmpty(mCachedSysLine1))
            {
                mCachedSysSceneName = sceneName;
                mCachedSysConfigSrc = cfgSrc;
                mCachedSysPresetKind = presetKind;
                string srcLabel = cfgSrc == LogConfigSource.ProjectRuntimeAsset ? $"{cfgSrc} ({presetKind})" : cfgSrc.ToString();
                mCachedSysLine1 = $"v{mCachedSysAppVer} · {sceneName} · {Application.platform} · {srcLabel}";
            }

            if (sw != mCachedSysScreenW || sh != mCachedSysScreenH || dpi != mCachedSysDpi || string.IsNullOrEmpty(mCachedSysLine2))
            {
                mCachedSysScreenW = sw;
                mCachedSysScreenH = sh;
                mCachedSysDpi = dpi;
                mCachedSysLine2 = $"{mCachedSysDeviceModel} · {sw}×{sh} (DPI {dpi}) · {mCachedSysMemMb} MB";
            }
        }

        private void DrawSystemAndSettingsTab(Rect area)
        {
            float btnH = S(28f);
            float gap = S(8f);

            float probeW = Mathf.Max(40f, area.width - S(10f));
            float chipW = S(78f);
            float availRowW = Mathf.Max(chipW, probeW - S(18f));
            int scaleCols = Math.Max(1, Mathf.FloorToInt((availRowW + S(6f)) / (chipW + S(6f))));
            int scaleRows = Mathf.CeilToInt(5f / scaleCols);
            float scaleCardH = S(36f) + scaleRows * (btnH + S(6f)) + S(6f);

            float lvlW = S(68f);
            int lvlCols = Math.Max(1, Mathf.FloorToInt((availRowW + S(6f)) / (lvlW + S(6f))));
            int lvlRows = Mathf.CeilToInt(7f / lvlCols);
            float lvlCardH = S(36f) + lvlRows * (btnH + S(6f)) + S(6f);

            if (!mDingTalkDraftInitialized)
            {
                mDingTalkDraftInitialized = true;
                mDingTalkUrlDraft = Debuger.cfg?.dingTalkWebhookUrl ?? string.Empty;
                mDingTalkSecretDraft = Debuger.cfg?.dingTalkSecret ?? string.Empty;
            }

            EnsureSystemInfoCache();
            bool useAscii = RuntimeHudUIKit.UseAsciiLabels;

            float hudCardH = S(220f);
            float dingCardH = S(144f);
            float contentH = S(70f) + gap + hudCardH + gap + dingCardH + gap + scaleCardH + gap + lvlCardH + gap + S(44f);
            float sbReserve = contentH > area.height + 1f ? S(10f) : 0f;
            float innerW = area.width - sbReserve;

            mSecondaryScroll = RuntimeHudUIKit.BeginScrollView(ScrollIdSecondary, area, mSecondaryScroll, new Rect(0f, 0f, innerW, Math.Max(area.height, contentH)), mScale, false, false);

            float y = 0f;

            Rect infoCard = new Rect(0f, y, innerW, S(70f));
            RuntimeHudUIKit.DrawGlassCard(infoCard, RuntimeHudTone.Neutral);
            RuntimeHudUIKit.DrawColoredLabel(new Rect(S(10f), y + S(7f), innerW - S(20f), S(20f)), L("系统与当前会话信息（仅影响本会话）", "Session & Device Info (Runtime Only)"), RuntimeHudUIKit.BoldStyle, DebugThemePalette.TextPrimary);
            RuntimeHudUIKit.DrawColoredLabel(new Rect(S(10f), y + S(29f), innerW - S(20f), S(18f)), mCachedSysLine1, RuntimeHudUIKit.MicroStyle, DebugThemePalette.TextSecondary);
            RuntimeHudUIKit.DrawColoredLabel(new Rect(S(10f), y + S(47f), innerW - S(20f), S(18f)), mCachedSysLine2, RuntimeHudUIKit.MicroStyle, DebugThemePalette.TextMuted);
            y += infoCard.height + gap;

            Rect hudCard = new Rect(0f, y, innerW, hudCardH);
            RuntimeHudUIKit.DrawGlassCard(hudCard, RuntimeHudTone.Cyan);
            RuntimeHudUIKit.DrawColoredLabel(new Rect(S(10f), y + S(7f), innerW - S(20f), S(20f)), L("磨砂浮窗布局与手势唤出", "HUD Layout & Gestures"), RuntimeHudUIKit.BoldStyle, DebugThemePalette.AccentBright);

            string[] heightLabels = useAscii ? HeightLabelsEn : HeightLabelsZh;
            float hmW = (innerW - S(20f) - S(12f)) / 3f;
            float hy = y + S(33f);
            for (int i = 0; i < HeightModes.Length; i++)
            {
                bool cur = DebugThemePalette.HudHeightMode == HeightModes[i];
                if (RuntimeHudUIKit.DrawButton(new Rect(S(10f) + i * (hmW + S(6f)), hy, hmW, btnH), heightLabels[i], cur ? RuntimeHudButtonStyle.ToggledCyan : RuntimeHudButtonStyle.Ghost, mScale))
                {
                    DebugThemePalette.SetHudHeightMode(HeightModes[i], persist: true);
                }
            }

            float oy = hy + btnH + S(10f);
            RuntimeHudUIKit.DrawColoredLabel(new Rect(S(10f), oy, innerW - S(20f), S(18f)), L("背景不透明度", "Backdrop Opacity"), RuntimeHudUIKit.MicroStyle, DebugThemePalette.TextSecondary);
            float obY = oy + S(20f);
            for (int i = 0; i < DebugThemePalette.HudOpacityLabels.Length; i++)
            {
                bool cur = DebugThemePalette.HudOpacityIndex == i;
                string opLbl = useAscii ? DebugThemePalette.HudOpacityShortLabels[i] : DebugThemePalette.HudOpacityLabels[i];
                if (RuntimeHudUIKit.DrawButton(new Rect(S(10f) + i * (hmW + S(6f)), obY, hmW, btnH), opLbl, cur ? RuntimeHudButtonStyle.ToggledAmber : RuntimeHudButtonStyle.Ghost, mScale))
                {
                    DebugThemePalette.SetHudOpacityIndex(i, persist: true);
                }
            }

            float halfBtnW = (innerW - S(20f) - S(6f)) * 0.5f;
            float gestureY = obY + btnH + S(8f);
            bool shakeOn = IsShakeToToggleEnabled();
            bool showCap = !IsFloatingCapsuleHidden();
            if (RuntimeHudUIKit.DrawButton(
                new Rect(S(10f), gestureY, halfBtnW, btnH),
                shakeOn ? L("摇一摇唤胶囊: 开", "Shake Pill: ON") : L("摇一摇唤胶囊: 关", "Shake Pill: OFF"),
                shakeOn ? RuntimeHudButtonStyle.ToggledCyan : RuntimeHudButtonStyle.Ghost,
                mScale))
            {
                mShakeOverrideSet = true;
                mShakeOverrideValue = !shakeOn;
                if (Debuger.cfg != null) Debuger.cfg.enableShakeToToggle = mShakeOverrideValue;
            }
            if (RuntimeHudUIKit.DrawButton(
                new Rect(S(10f) + halfBtnW + S(6f), gestureY, halfBtnW, btnH),
                showCap ? L("右上角悬浮球: 开", "FPS Pill: ON") : L("右上角悬浮球: 关", "FPS Pill: OFF"),
                showCap ? RuntimeHudButtonStyle.ToggledCyan : RuntimeHudButtonStyle.Ghost,
                mScale))
            {
                SetFloatingCapsuleVisible(!showCap);
            }

            float fpsCapLabelY = gestureY + btnH + S(8f);
            int curTargetFps = Application.targetFrameRate;
            if (curTargetFps != mCachedSysTargetFps || useAscii != mCachedSysTargetFpsAscii)
            {
                mCachedSysTargetFps = curTargetFps;
                mCachedSysTargetFpsAscii = useAscii;
                string curFpsDesc = curTargetFps > 0 ? $"{curTargetFps} FPS" : L("不限", "Uncapped");
                mCachedSysTargetFpsHeader = $"{L("目标帧率上限（测试模拟用）", "Target FPS Cap")}: {curFpsDesc}";
            }
            RuntimeHudUIKit.DrawColoredLabel(
                new Rect(S(10f), fpsCapLabelY, innerW - S(20f), S(18f)),
                mCachedSysTargetFpsHeader,
                RuntimeHudUIKit.MicroStyle,
                DebugThemePalette.TextSecondary);
            float fpsCapBtnY = fpsCapLabelY + S(20f);
            float capBtnW = (innerW - S(20f) - S(6f) * (FpsCaps.Length - 1)) / FpsCaps.Length;
            string[] fpsCapLabels = useAscii ? FpsCapLabelsEn : FpsCapLabelsZh;
            for (int i = 0; i < FpsCaps.Length; i++)
            {
                bool activeCap = FpsCaps[i] > 0 ? curTargetFps == FpsCaps[i] : curTargetFps <= 0;
                if (RuntimeHudUIKit.DrawButton(
                    new Rect(S(10f) + i * (capBtnW + S(6f)), fpsCapBtnY, capBtnW, btnH),
                    fpsCapLabels[i],
                    activeCap ? RuntimeHudButtonStyle.ToggledCyan : RuntimeHudButtonStyle.Ghost,
                    mScale))
                {
                    if (FpsCaps[i] > 0)
                    {
                        QualitySettings.vSyncCount = 0;
                    }
                    Application.targetFrameRate = FpsCaps[i];
                }
            }
            y += hudCard.height + gap;

            // 钉钉群机器人 Webhook 直推配置卡片（仅手动触发外发，全程强制脱敏）
            Rect dingCard = new Rect(0f, y, innerW, dingCardH);
            RuntimeHudUIKit.DrawGlassCard(dingCard, RuntimeHudTone.Amber);
            RuntimeHudUIKit.DrawColoredLabel(new Rect(S(10f), y + S(7f), innerW - S(20f), S(18f)), L("钉钉群机器人 Webhook 直推（可选加签）", "DingTalk Robot Webhook (Optional Sign)"), RuntimeHudUIKit.BoldStyle, DebugThemePalette.AmberText);

            float fieldH = S(26f);
            float urlY = y + S(30f);
            mDingTalkUrlDraft = RuntimeHudUIKit.DrawSearchField(new Rect(S(10f), urlY, innerW - S(20f), fieldH), mDingTalkUrlDraft, "ZMDebugViewer.DingUrl", "https://oapi.dingtalk.com/robot/send?access_token=...", mScale, out _);
            if (Debuger.cfg != null) Debuger.cfg.dingTalkWebhookUrl = mDingTalkUrlDraft;

            float secY = urlY + fieldH + S(6f);
            float testBtnW = S(78f);
            mDingTalkSecretDraft = RuntimeHudUIKit.DrawSearchField(new Rect(S(10f), secY, innerW - S(26f) - testBtnW, fieldH), mDingTalkSecretDraft, "ZMDebugViewer.DingSec", L("可选 SEC 加签密钥...", "Optional SEC secret..."), mScale, out _, isPassword: true);
            if (Debuger.cfg != null) Debuger.cfg.dingTalkSecret = mDingTalkSecretDraft;

            if (RuntimeHudUIKit.DrawButton(new Rect(innerW - S(10f) - testBtnW, secY, testBtnW, fieldH), mDingTalkSending ? L("推送中", "Send..") : L("测试推送", "Test Push"), RuntimeHudButtonStyle.ToggledAmber, mScale) && !mDingTalkSending)
            {
                string testBody = $"### ZMDebugKit 钉钉链路自检\n- 应用版本：`v{mCachedSysAppVer}`\n- 场景：`{mCachedSysSceneName}`\n- 设备：`{mCachedSysDeviceModel}` ({Application.platform})";
                PushMarkdownToDingTalk("ZMDebugKit 连通测试", testBody);
            }

            string dingHint = !string.IsNullOrEmpty(mDingTalkStatusMsg)
                ? mDingTalkStatusMsg
                : L("配置后可在「文件 / 性能」页一键将脱敏报告直推钉钉群（绝不自动上报）。", "Once configured, push sanitized logs or stress reports from Files/Perf tabs.");
            RuntimeHudUIKit.DrawColoredLabel(new Rect(S(10f), secY + fieldH + S(6f), innerW - S(20f), S(32f)), dingHint, RuntimeHudUIKit.MicroWrapStyle, !string.IsNullOrEmpty(mDingTalkStatusMsg) ? DebugThemePalette.AccentBright : DebugThemePalette.TextMuted);
            y += dingCard.height + gap;

            string[] presetLabels = useAscii ? ScalePresetLabelsEn : ScalePresetLabelsZh;
            int userScalePct = Mathf.RoundToInt(DebugThemePalette.UserUiScale * 100f);
            int effScalePct = Mathf.RoundToInt(mScale * 100f);
            int bodyFontPx = RuntimeHudUIKit.BodyStyle.fontSize;
            if (userScalePct != mCachedSysUserScalePct || effScalePct != mCachedSysEffScalePct || bodyFontPx != mCachedSysBodyFontPx || useAscii != mCachedSysScaleAscii)
            {
                mCachedSysUserScalePct = userScalePct;
                mCachedSysEffScalePct = effScalePct;
                mCachedSysBodyFontPx = bodyFontPx;
                mCachedSysScaleAscii = useAscii;
                mCachedSysScaleHeader = $"{L("字号缩放", "UI Scale")}: {DebugThemePalette.UserUiScale:F2}x · {L("实际", "Eff")} {mScale:F2}x ({bodyFontPx}px)";
            }

            Rect scaleCard = new Rect(0f, y, innerW, scaleCardH);
            RuntimeHudUIKit.DrawGlassCard(scaleCard, RuntimeHudTone.Neutral);
            RuntimeHudUIKit.DrawColoredLabel(new Rect(S(10f), y + S(7f), innerW - S(20f), S(20f)), mCachedSysScaleHeader, RuntimeHudUIKit.BoldStyle, DebugThemePalette.TextPrimary);

            float sx = S(10f);
            float sy = y + S(33f);
            for (int i = 0; i < ScalePresets.Length; i++)
            {
                if (sx + chipW > innerW - S(8f))
                {
                    sx = S(10f);
                    sy += btnH + S(6f);
                }
                bool activeScale = Mathf.Abs(DebugThemePalette.UserUiScale - ScalePresets[i]) < 0.04f;
                if (RuntimeHudUIKit.DrawButton(new Rect(sx, sy, chipW, btnH), presetLabels[i], activeScale ? RuntimeHudButtonStyle.ToggledCyan : RuntimeHudButtonStyle.Ghost, mScale))
                {
                    DebugThemePalette.SetUserUiScale(ScalePresets[i], persist: true);
                }
                sx += chipW + S(6f);
            }
            y += scaleCard.height + gap;

            LogLevel curLogLevel = Debuger.GetLogLevel();
            if (curLogLevel != mCachedSysLevel || useAscii != mCachedSysLevelAscii)
            {
                mCachedSysLevel = curLogLevel;
                mCachedSysLevelAscii = useAscii;
                mCachedSysLevelHeader = $"{L("全局最低日志等级", "Global Min Level")}: {GetLogLevelDisplayName(curLogLevel)}";
            }

            Rect lvlCard = new Rect(0f, y, innerW, lvlCardH);
            RuntimeHudUIKit.DrawGlassCard(lvlCard, RuntimeHudTone.Neutral);
            RuntimeHudUIKit.DrawColoredLabel(new Rect(S(10f), y + S(7f), innerW - S(20f), S(20f)), mCachedSysLevelHeader, RuntimeHudUIKit.BoldStyle, DebugThemePalette.TextPrimary);

            float lx = S(10f);
            float ly = y + S(33f);
            for (int i = 0; i < SelectableLogLevels.Length; i++)
            {
                if (lx + lvlW > innerW - S(8f))
                {
                    lx = S(10f);
                    ly += btnH + S(6f);
                }
                bool cur = curLogLevel == SelectableLogLevels[i];
                if (RuntimeHudUIKit.DrawButton(new Rect(lx, ly, lvlW, btnH), SelectableLogLevelNames[i], cur ? RuntimeHudButtonStyle.ToggledCyan : RuntimeHudButtonStyle.Ghost, mScale))
                {
                    Debuger.SetLogLevel(SelectableLogLevels[i]);
                    Debuger.MarkSessionConfigOverridden();
                }
                lx += lvlW + S(6f);
            }
            y += lvlCard.height + gap;

            float actW = Mathf.Min(S(200f), innerW);
            bool overlayVisible = PerformanceOverlay.IsOverlayVisible;
            if (RuntimeHudUIKit.DrawButton(
                new Rect(0f, y, actW, S(32f)),
                overlayVisible ? L("隐藏独立性能浮层", "Hide Perf HUD") : L("弹出独立性能浮层", "Show Perf HUD"),
                overlayVisible ? RuntimeHudButtonStyle.ToggledAmber : RuntimeHudButtonStyle.Ghost,
                mScale,
                DebugIconId.Perf))
            {
                if (overlayVisible) Debuger.HidePerformance();
                else Debuger.ShowPerformance(detailed: false);
            }

            RuntimeHudUIKit.EndScrollView();
        }

        // ==================== 异步/同步导出与文件读取 ====================

        private void StartConsoleExport()
        {
            CancelActiveExport();
            int seq = Interlocked.Increment(ref mExportSeq);
            mExportCts = new CancellationTokenSource();
            mExportStatus = DebugExportStatus.Running;
            mExportProgress = 0f;
            mExportMessage = L("正在导出...", "Exporting...");
            bool useAscii = RuntimeHudUIKit.UseAsciiLabels;

            List<LogEventRecord> snapshot = mStore.CreateFilteredExportSnapshot();
            string exportDir = RuntimeHudUIKit.SupportsBackgroundFileThreads
                ? Path.Combine(GetCachedPersistentDataPath(), "ZMDebugExports")
                : string.Empty;
            Func<string, string> sanitizer = Debuger.cfg?.snapshotAndExportFilter;

            Task<DebugExportResult> exportTask = DebugLogExporter.ExportLogRecordsAsync(
                snapshot,
                exportDir,
                $"Level/Module={mStore.Filter.ModuleFilter}/Keyword={mStore.Filter.SearchKeyword}",
                sanitizer,
                mExportCts.Token,
                p => { if (seq == Volatile.Read(ref mExportSeq)) mExportProgress = p; });

            // WebGL / 微信小游戏单线程下同步完成：绝不通过 ThreadPool 调度 ContinueWith（否则永远卡在 Running）
            if (exportTask.IsCompleted)
            {
                ApplyConsoleExportResult(seq, useAscii, exportTask.IsFaulted
                    ? new DebugExportResult(DebugExportStatus.Failed, null, 0, 0, false, exportTask.Exception?.GetBaseException().Message ?? "Export failed")
                    : exportTask.Result);
                return;
            }

            exportTask.ContinueWith(t =>
            {
                ApplyConsoleExportResult(seq, useAscii, t.IsFaulted
                    ? new DebugExportResult(DebugExportStatus.Failed, null, 0, 0, false, t.Exception?.GetBaseException().Message ?? "Export failed")
                    : t.Result);
            }, TaskContinuationOptions.ExecuteSynchronously);
        }

        private void ApplyConsoleExportResult(int seq, bool useAscii, DebugExportResult res)
        {
            if (seq != Volatile.Read(ref mExportSeq))
            {
                return;
            }

            mExportStatus = res.Status;
            if (res.Status == DebugExportStatus.Succeeded)
            {
                bool downloaded = res.OutputPath != null && res.OutputPath.StartsWith("download://", StringComparison.Ordinal);
                bool copiedOnly = res.OutputPath != null && res.OutputPath.StartsWith("clipboard://", StringComparison.Ordinal);
                if (downloaded)
                {
                    mExportMessage = useAscii ? $"Downloaded & copied {res.ExportedItemCount} logs" : $"已下载并复制 {res.ExportedItemCount} 条日志";
                }
                else if (copiedOnly)
                {
                    mExportMessage = useAscii ? $"Copied {res.ExportedItemCount} sanitized logs" : $"已脱敏复制 {res.ExportedItemCount} 条";
                }
                else
                {
                    mExportMessage = useAscii ? $"Exported {res.ExportedItemCount}: {Path.GetFileName(res.OutputPath)}" : $"已导出 {res.ExportedItemCount} 条: {Path.GetFileName(res.OutputPath)}";
                }
            }
            else
            {
                mExportMessage = $"{(useAscii ? "Export" : "导出")} {res.Status}: {res.ErrorMessage}";
            }
        }

        private void StartSnapshotExport(ExceptionSnapshotRecord snapshot)
        {
            CancelActiveExport();
            int seq = Interlocked.Increment(ref mExportSeq);
            mExportCts = new CancellationTokenSource();
            mExportStatus = DebugExportStatus.Running;
            mExportProgress = 0f;
            mExportMessage = L("正在导出快照...", "Exporting snapshot...");
            bool useAscii = RuntimeHudUIKit.UseAsciiLabels;

            string exportDir = RuntimeHudUIKit.SupportsBackgroundFileThreads
                ? Path.Combine(GetCachedPersistentDataPath(), "ZMDebugExports")
                : string.Empty;
            Func<string, string> sanitizer = Debuger.cfg?.snapshotAndExportFilter;

            Task<DebugExportResult> exportTask = DebugLogExporter.ExportExceptionSnapshotAsync(
                snapshot,
                exportDir,
                sanitizer,
                mExportCts.Token,
                p => { if (seq == Volatile.Read(ref mExportSeq)) mExportProgress = p; });

            if (exportTask.IsCompleted)
            {
                ApplySnapshotExportResult(seq, useAscii, exportTask.IsFaulted
                    ? new DebugExportResult(DebugExportStatus.Failed, null, 0, 0, false, exportTask.Exception?.GetBaseException().Message ?? "Export failed")
                    : exportTask.Result);
                return;
            }

            exportTask.ContinueWith(t =>
            {
                ApplySnapshotExportResult(seq, useAscii, t.IsFaulted
                    ? new DebugExportResult(DebugExportStatus.Failed, null, 0, 0, false, t.Exception?.GetBaseException().Message ?? "Export failed")
                    : t.Result);
            }, TaskContinuationOptions.ExecuteSynchronously);
        }

        private void ApplySnapshotExportResult(int seq, bool useAscii, DebugExportResult res)
        {
            if (seq != Volatile.Read(ref mExportSeq))
            {
                return;
            }

            mExportStatus = res.Status;
            if (res.Status == DebugExportStatus.Succeeded)
            {
                bool downloaded = res.OutputPath != null && res.OutputPath.StartsWith("download://", StringComparison.Ordinal);
                bool copiedOnly = res.OutputPath != null && res.OutputPath.StartsWith("clipboard://", StringComparison.Ordinal);
                if (downloaded)
                {
                    mExportMessage = useAscii ? "Downloaded & copied snapshot JSON" : "已下载并复制快照 JSON";
                }
                else if (copiedOnly)
                {
                    mExportMessage = useAscii ? "Copied snapshot JSON" : "已脱敏复制快照 JSON";
                }
                else
                {
                    mExportMessage = useAscii ? $"Exported: {Path.GetFileName(res.OutputPath)}" : $"快照已导出: {Path.GetFileName(res.OutputPath)}";
                }
            }
            else
            {
                mExportMessage = $"{(useAscii ? "Export" : "导出")} {res.Status}: {res.ErrorMessage}";
            }
        }

        private void CancelActiveExport()
        {
            if (mExportCts != null)
            {
                try { mExportCts.Cancel(); } catch { }
                try { mExportCts.Dispose(); } catch { }
                mExportCts = null;
            }
        }

        private string GetCachedPersistentDataPath()
        {
            if (mCachedPersistentDataPath == null)
            {
                mCachedPersistentDataPath = Application.persistentDataPath ?? string.Empty;
            }
            return mCachedPersistentDataPath;
        }

        private void RefreshFilesListAsync()
        {
            if (!RuntimeHudUIKit.SupportsBackgroundFileThreads)
            {
                mFileList.Clear();
                return;
            }

            string dir = GetCachedPersistentDataPath();
            if (string.IsNullOrEmpty(dir))
            {
                mFileList.Clear();
                return;
            }

            int seq = Interlocked.Increment(ref mFilesScanSeq);
            mFilesScanBusy = true;

            Task.Run(() =>
            {
                List<FileListItem> scanned = new List<FileListItem>();
                try
                {
                    if (Directory.Exists(dir))
                    {
                        string[] files = Directory.GetFiles(dir, "*.log", SearchOption.TopDirectoryOnly);
                        for (int i = 0; i < files.Length; i++)
                        {
                            FileInfo info = new FileInfo(files[i]);
                            DateTime writeTime = info.LastWriteTime;
                            long length = info.Length;
                            scanned.Add(new FileListItem
                            {
                                Name = info.Name,
                                Path = info.FullName,
                                Bytes = length,
                                Time = writeTime,
                                Meta = $"{length / 1024.0:F1} KiB · {writeTime:MM-dd HH:mm}"
                            });
                        }
                        scanned.Sort((a, b) => b.Time.CompareTo(a.Time));
                    }
                }
                catch
                {
                    // 忽略单次目录访问错误
                }

                lock (mAsyncFileLock)
                {
                    if (seq >= mPendingFileListSeq)
                    {
                        mPendingFileListSeq = seq;
                        mPendingFileList = scanned;
                        mPendingFileListReady = true;
                    }
                }

                if (seq == Volatile.Read(ref mFilesScanSeq))
                {
                    mFilesScanBusy = false;
                }
            });
        }

        private static string ReadFileTailSafe(string fullPath, string emptyPlaceholder = "(Empty file)")
        {
            try
            {
                using (FileStream fs = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    int toRead = (int)Math.Min(fs.Length, 8192L);
                    if (toRead <= 0) return emptyPlaceholder;
                    bool truncatedHead = fs.Length > toRead;
                    fs.Seek(fs.Length - toRead, SeekOrigin.Begin);
                    byte[] buf = new byte[toRead];
                    int read = fs.Read(buf, 0, toRead);
                    int offset = 0;
                    if (truncatedHead)
                    {
                        // 若截断点落在多字节 UTF-8 中文字符中间，跳过前导续字节 (10xxxxxx) 避免开头出现乱码
                        int maxSkip = Math.Min(3, read);
                        while (offset < maxSkip && (buf[offset] & 0xC0) == 0x80)
                        {
                            offset++;
                        }
                    }
                    return Encoding.UTF8.GetString(buf, offset, read - offset);
                }
            }
            catch (Exception ex)
            {
                return $"Read failed: {ex.GetType().Name}";
            }
        }

        private static Rect GetGuiSafeArea()
        {
            Rect sa = Screen.safeArea;
            if (sa.width <= 0f || sa.height <= 0f)
            {
                return new Rect(0f, 0f, Screen.width, Screen.height);
            }

            float guiY = Screen.height - (sa.y + sa.height);
            return new Rect(sa.x, guiY, sa.width, sa.height);
        }
    }
}
