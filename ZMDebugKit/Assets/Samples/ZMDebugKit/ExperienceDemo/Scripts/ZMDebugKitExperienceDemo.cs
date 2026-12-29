using System;
using UnityEngine;
using ZM.DebugerKit;

namespace ZM.DebugerKit.Samples
{
    /// <summary>
    /// ZMDebugKit 八项核心功能端到端体验脚本：
    /// 挂载到任意场景物体运行即可体验 F01–F08 全流程（顶部轻量化琥珀磨砂触发条，绝不与下方 72% 磨砂日志面板重叠）。
    /// </summary>
    public sealed class ZMDebugKitExperienceDemo : MonoBehaviour
    {
        [Header("体验设置")]
        public bool enableModernViewerOnStart = true;
        public bool enableExceptionSnapshotsOnStart = true;
        public bool showDemoControlPanel = true;

        private readonly BattleDebugModule mBattleModule = new BattleDebugModule();
        private ModuleLogger mNetworkLogger;
        private ModuleLogger mBattleLogger;

        private IDisposable mHpWatch;
        private IDisposable mGoldWatch;
        private IDisposable mRetryWatch;
        private IDisposable mBattleModuleHandle;

        private int mPlayerHp = 100;
        private int mPlayerGold = 520;
        private int mReconnectCount;
        private bool mMenuExpanded;

        // 轻量现代玻璃风 Demo 顶部胶囊样式（纯零依赖自绘，避免 2009 灰按钮穿帮）
        private Texture2D mAmberPillTex;
        private Texture2D mDarkPillTex;
        private Texture2D mMenuBgTex;
        private GUIStyle mAmberBtnStyle;
        private GUIStyle mDarkBtnStyle;
        private GUIStyle mMenuBoxStyle;
        private float mLastScale = -1f;

        private void Awake()
        {
            // 纯手动 Rect 绘制，关闭 GUILayout 省去每帧 Layout 阶段与 GUILayout 内部 GC
            useGUILayout = false;

            // 项目默认 60 FPS（Android 上 Unity 默认未设 targetFrameRate 时会锁 30 FPS）
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 60;

            // 若场景已挂载 LogSystem 或开启「免挂自动初始化」，100% 遵循「ZM/DebugKit/调试工具中心」配置（不覆盖纯净模式、钉钉、字号、浮层等设置）；
            // 仅当未挂载 LogSystem 且未生成项目配置资产时，才使用体验场景内置兜底配置初始化。
            if (!Debuger.IsInitialized)
            {
                Debuger.InitLog();
                if (Debuger.ActiveConfigSource == LogConfigSource.BuiltInDefault)
                {
                    Debuger.InitLog(new LogConfig
                    {
                        openLog = true,
                        logSave = true,
                        showFPS = true,
                        enableDuplicateErrorSummary = true,
                        enableExceptionSnapshots = enableExceptionSnapshotsOnStart,
                        panelMode = enableModernViewerOnStart ? DebugPanelMode.ModernViewer : DebugPanelMode.Disabled,
                        logFileFilter = SanitizeDemoSecret,
                        snapshotAndExportFilter = SanitizeDemoSecret
                    });
                }
            }

            try
            {
                Debuger.RegisterDeveloper("客户端示例", LogColor.Cyan);
            }
            catch (InvalidOperationException)
            {
                // 若调试工具中心已在 Editor Play Mode 预注册 Cyan 通道，跳过冲突避免中断示例初始化
            }
            mNetworkLogger = Debuger.GetLogger("Network");
            mBattleLogger = Debuger.GetLogger("Battle");

            Debuger.Log("ZMDebugKit 体验场景初始化完成");
            Debuger.LogGreen("资源加载完成");
        }

        private void OnEnable()
        {
#if OPEN_LOG
            mHpWatch = Debuger.Watch(D("玩家血量", "Player HP"), () => mPlayerHp, owner: this, group: D("角色", "Hero"));
            mGoldWatch = Debuger.Watch(D("当前金币", "Gold"), () => mPlayerGold, owner: this, group: D("角色", "Hero"));
            mRetryWatch = Debuger.Watch(D("重连次数", "Reconnects"), () => mReconnectCount, owner: this, group: D("网络", "Network"));
            mBattleModuleHandle = Debuger.RegisterModule(mBattleModule, owner: this);
#endif
        }

        private void OnDisable()
        {
            mHpWatch?.Dispose();
            mGoldWatch?.Dispose();
            mRetryWatch?.Dispose();
            mBattleModuleHandle?.Dispose();
        }

        private void OnDestroy()
        {
            DestroyTex(ref mAmberPillTex);
            DestroyTex(ref mDarkPillTex);
            DestroyTex(ref mMenuBgTex);
        }

        private static bool UseAsciiDemoLabels
        {
            get
            {
#if UNITY_WEBGL && !UNITY_EDITOR
                return Debuger.cfg == null || Debuger.cfg.viewerFont == null;
#else
                return false;
#endif
            }
        }

        private static string D(string zh, string en) => UseAsciiDemoLabels ? en : zh;

        private void EnsureDemoStyles(float scale)
        {
            if (mAmberPillTex == null)
            {
                mAmberPillTex = BuildRoundedTex(32, 10f, new Color(0.96f, 0.62f, 0.04f, 0.24f), new Color(0.98f, 0.75f, 0.14f, 0.65f), 1.3f);
                mDarkPillTex = BuildRoundedTex(32, 10f, new Color(0.06f, 0.10f, 0.17f, 0.84f), new Color(1f, 1f, 1f, 0.16f), 1.2f);
                mMenuBgTex = BuildRoundedTex(36, 12f, new Color(0.06f, 0.09f, 0.15f, 0.92f), new Color(0.13f, 0.83f, 0.93f, 0.42f), 1.3f);

                mAmberBtnStyle = new GUIStyle(GUIStyle.none)
                {
                    alignment = TextAnchor.MiddleCenter,
                    fontStyle = FontStyle.Bold,
                    border = new RectOffset(11, 11, 11, 11),
                    normal = { background = mAmberPillTex, textColor = new Color(0.99f, 0.85f, 0.48f, 1f) }
                };
                mDarkBtnStyle = new GUIStyle(GUIStyle.none)
                {
                    alignment = TextAnchor.MiddleCenter,
                    fontStyle = FontStyle.Normal,
                    border = new RectOffset(11, 11, 11, 11),
                    normal = { background = mDarkPillTex, textColor = new Color(0.92f, 0.95f, 0.98f, 1f) }
                };
                mMenuBoxStyle = new GUIStyle(GUIStyle.none)
                {
                    border = new RectOffset(13, 13, 13, 13),
                    normal = { background = mMenuBgTex }
                };
            }

            Font customFont = Debuger.cfg != null ? Debuger.cfg.viewerFont : null;
            if (mAmberBtnStyle.font != customFont)
            {
                mAmberBtnStyle.font = customFont;
                mDarkBtnStyle.font = customFont;
            }

            if (Mathf.Abs(mLastScale - scale) > 0.01f)
            {
                mLastScale = scale;
                int sz = Mathf.Clamp(Mathf.RoundToInt(12.5f * scale), 12, 34);
                mAmberBtnStyle.fontSize = sz;
                mDarkBtnStyle.fontSize = sz;
            }
        }

        private void OnGUI()
        {
            if (!showDemoControlPanel) return;

            GUI.depth = 10;
            float shortSide = Mathf.Min(Screen.width, Screen.height);
            float scale = Mathf.Clamp(shortSide / 680f, 1.0f, 2.2f);
            EnsureDemoStyles(scale);

            Rect safe = Screen.safeArea;
            if (safe.width <= 0f || safe.height <= 0f)
            {
                safe = new Rect(0f, 0f, Screen.width, Screen.height);
            }
            float topY = Screen.height - (safe.y + safe.height) + 12f * scale;

            // 顶部右侧紧凑磨砂触发胶囊（避开左上角 LV42 血蓝条与下方 72% 大半屏浮窗，1:1 还原效果图布局）
            float pillH = 32f * scale;
            float triggerW = 112f * scale;
            float menuW = 86f * scale;
            float gap = 6f * scale;
            float rightX = safe.xMax - 12f * scale - menuW - gap - triggerW;
            float leftX = Mathf.Max(safe.x + 12f * scale, rightX);

            if (GUI.Button(new Rect(leftX, topY, triggerW, pillH), D("+ 模拟触发日志", "+ Emit Logs"), mAmberBtnStyle))
            {
                RunQuickShowcaseBurst();
            }

            if (GUI.Button(new Rect(leftX + triggerW + gap, topY, menuW, pillH), mMenuExpanded ? D("演示菜单 ▲", "Demo ^") : D("演示菜单 ▾", "Demo v"), mDarkBtnStyle))
            {
                mMenuExpanded = !mMenuExpanded;
            }

            if (!mMenuExpanded)
            {
                return;
            }

            float btnH = 29f * scale;
            float itemGap = 5f * scale;
            float pad = 8f * scale;
            float panelW = Mathf.Min(236f * scale, Mathf.Max(120f, safe.width - 24f * scale));
            float panelH = pad * 2f + (btnH + itemGap) * 6f - itemGap;
            float menuX = Mathf.Max(safe.x + 12f * scale, safe.xMax - 12f * scale - panelW);
            Rect menuRect = new Rect(menuX, topY + pillH + 6f * scale, panelW, panelH);

            GUI.Box(menuRect, GUIContent.none, mMenuBoxStyle);

            float y = menuRect.y + pad;
            float w = menuRect.width - pad * 2f;
            float x = menuRect.x + pad;

            if (GUI.Button(new Rect(x, y, w, btnH), D("1. 触发模块日志 + 限频", "1. Module Logs + RateLimit"), mDarkBtnStyle))
            {
                RunModuleAndRateLimitDemo();
            }
            y += btnH + itemGap;

            if (GUI.Button(new Rect(x, y, w, btnH), D("2. 触发耗时统计 (含慢调用)", "2. Code Timing + Slow Call"), mDarkBtnStyle))
            {
                RunTimingDemo();
            }
            y += btnH + itemGap;

            bool perfVisible = Debuger.IsPerformanceOverlayVisible;
            if (GUI.Button(new Rect(x, y, w, btnH), perfVisible ? D("3. 隐藏独立性能浮层", "3. Hide Perf Overlay") : D("3. 弹出独立性能浮层", "3. Show Perf Overlay"), mDarkBtnStyle))
            {
                if (perfVisible) Debuger.HidePerformance();
                else Debuger.ShowPerformance(detailed: false);
            }
            y += btnH + itemGap;

            if (GUI.Button(new Rect(x, y, w, btnH), D("4. 触发合成异常快照", "4. Trigger Exception Snap"), mDarkBtnStyle))
            {
                TriggerSyntheticExceptionDemo();
            }
            y += btnH + itemGap;

            if (GUI.Button(new Rect(x, y, w, btnH), D("5. 开关磨砂调试面板 (F12)", "5. Toggle Debug HUD (F12)"), mDarkBtnStyle))
            {
                Debuger.ToggleViewer();
            }
            y += btnH + itemGap;

            if (GUI.Button(new Rect(x, y, w, btnH), D("6. 更新玩家属性与战斗数据", "6. Update Watch & Module"), mDarkBtnStyle))
            {
                UpdateDemoGameData();
            }
        }

        private void RunQuickShowcaseBurst()
        {
            UpdateDemoGameData();
            RunModuleAndRateLimitDemo();
            RunTimingDemo();
        }

        private void UpdateDemoGameData()
        {
            mPlayerHp = Math.Max(0, mPlayerHp - 7);
            mPlayerGold += 35;
            mBattleModule.CurrentWave++;
            mBattleModule.AliveEnemies = 8 + (mBattleModule.CurrentWave % 15);
            mBattleModule.TeamDps += 180.5f;
            mBattleModule.NetworkRttMs = 25 + (mBattleModule.CurrentWave * 19) % 150;
        }

        private void RunModuleAndRateLimitDemo()
        {
            mReconnectCount++;
            mBattleModule.ReconnectAttempts = mReconnectCount;

            mNetworkLogger.Info("准备连接游戏服");
            mNetworkLogger.Warning($"心跳包 RTT 偏高：第 {mReconnectCount} 次连接超时，已触发重传退避");
            mBattleLogger.Log("战斗状态同步完成 (Phase=Wave_" + mBattleModule.CurrentWave + ")");
            Debuger.LogCyan("彩色开发者日志示例 token=SECRET_DEMO_123");

            Debuger.LogOnce("全局首次登录完成（多次点击仅输出一次）");
            Debuger.LogInterval(2f, "正在保持心跳连接（2 秒最多一次）");
            Debuger.LogLimited(3, "弱网提示（单会话最多输出 3 次）");
        }

        private void RunTimingDemo()
        {
            using (Debuger.Measure("Battle.SyncEntities", 5f))
            {
                double acc = 0;
                for (int i = 0; i < 200000; i++) acc += Math.Sqrt(i);
                if (acc < 0) Debuger.Log(acc);
            }

            using (Debuger.Measure("Net.DecodeSnapshot"))
            {
                int sum = 0;
                for (int i = 0; i < 1000; i++) sum += i;
                if (sum < 0) Debuger.Log(sum);
            }
        }

        private void TriggerSyntheticExceptionDemo()
        {
#if OPEN_LOG
            mNetworkLogger.Warning("异常前上下文：收到非法战斗协议 token=SECRET_DEMO_999");
            Debug.LogException(new InvalidOperationException("ZMDebugKit 合成演示异常：测试 F06 异常现场快照与 F07 脱敏导出"));
#endif
        }

        private static string SanitizeDemoSecret(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            return text.Replace("SECRET_DEMO_123", "***").Replace("SECRET_DEMO_999", "***");
        }

        private static void DestroyTex(ref Texture2D tex)
        {
            if (tex != null)
            {
                Destroy(tex);
                tex = null;
            }
        }

        private static Texture2D BuildRoundedTex(int size, float radius, Color fill, Color border, float borderW)
        {
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    bool inOuter = InRounded(x + 0.5f, y + 0.5f, size, radius, 0f);
                    if (!inOuter) { tex.SetPixel(x, y, Color.clear); continue; }
                    bool inInner = InRounded(x + 0.5f, y + 0.5f, size, radius, borderW);
                    tex.SetPixel(x, y, inInner ? fill : border);
                }
            }
            tex.Apply(false, true);
            return tex;
        }

        private static bool InRounded(float x, float y, float size, float r, float inset)
        {
            float l = inset, t = inset, ri = size - inset, b = size - inset;
            if (x < l || x > ri || y < t || y > b) return false;
            float ir = Mathf.Max(0f, r - inset);
            float cx = Mathf.Clamp(x, l + ir, ri - ir);
            float cy = Mathf.Clamp(y, t + ir, b - ir);
            float dx = x - cx, dy = y - cy;
            return dx * dx + dy * dy <= ir * ir;
        }
    }
}
