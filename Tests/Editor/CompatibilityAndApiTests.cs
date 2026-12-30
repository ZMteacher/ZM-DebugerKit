using System;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace ZM.DebugerKit.Tests.Editor
{
    public class CompatibilityAndApiTests
    {
        private LogConfig mPreviousConfig;

        [SetUp]
        public void SetUp()
        {
            mPreviousConfig = Debuger.cfg;
            Debuger.cfg = new LogConfig();
            DeveloperLogRegistry.ClearDeveloper();
        }

        [TearDown]
        public void TearDown()
        {
            DeveloperLogRegistry.ClearDeveloper();
            Debuger.cfg = mPreviousConfig ?? new LogConfig();
        }

        [Test]
        public void LogConfig_DefaultValues_MatchBackwardCompatibilityContract()
        {
            LogConfig cfg = new LogConfig();
            Assert.IsTrue(cfg.openLog);
            Assert.AreEqual("###", cfg.logHeadFix);
            Assert.IsTrue(cfg.openTime);
            Assert.IsTrue(cfg.showThreadID);
            Assert.IsTrue(cfg.logSave);
            Assert.IsTrue(cfg.showFPS);
            Assert.IsTrue(cfg.showColorName);
            Assert.IsTrue(cfg.logFileSavePath.EndsWith("/"));
            Assert.IsTrue(cfg.logFileName.EndsWith(".log"));

            Assert.AreEqual(LogConfig.DefaultMaxQueueCount, cfg.maxQueueCount);
            Assert.AreEqual(LogConfig.DefaultMaxQueueBytes, cfg.maxQueueBytes);
            Assert.AreEqual(LogConfig.DefaultMaxSingleLogBytes, cfg.maxSingleLogBytes);
            Assert.AreEqual(LogConfig.DefaultMaxFileSizeBytes, cfg.maxFileSizeBytes);
            Assert.AreEqual(LogConfig.DefaultMaxManagedFileCount, cfg.maxManagedFileCount);
            Assert.AreEqual(LogConfig.DefaultMaxFileRetentionDays, cfg.maxFileRetentionDays);
            Assert.AreEqual(LogConfig.DefaultShutdownFlushTimeoutMs, cfg.shutdownFlushTimeoutMs);
            Assert.IsNull(cfg.logFileFilter);
        }

        [Test]
        public void CombineMessage_TwoStrings_ConcatenatesWithoutFormattingCollision()
        {
            string combined = Debuger.CombineMessage("网络", new object[] { "连接成功" });
            Assert.AreEqual("网络连接成功", combined);

            string withNumbers = Debuger.CombineMessage("玩家ID=", new object[] { 10086 });
            Assert.AreEqual("玩家ID=10086", withNumbers);

            Assert.AreEqual("null", Debuger.CombineMessage(null, null));
            Assert.AreEqual("prefix", Debuger.CombineMessage("prefix", new object[] { null }));
        }

        [Test]
        public void Debuger_DoesNotHaveTwoStringOverloadStealingParams()
        {
            MethodInfo twoStringLog = typeof(Debuger).GetMethod("Log", new[] { typeof(string), typeof(string) });
            MethodInfo twoStringWarn = typeof(Debuger).GetMethod("LogWarning", new[] { typeof(string), typeof(string) });
            MethodInfo twoStringErr = typeof(Debuger).GetMethod("LogError", new[] { typeof(string), typeof(string) });

            Assert.IsNull(twoStringLog);
            Assert.IsNull(twoStringWarn);
            Assert.IsNull(twoStringErr);
        }

        [Test]
        public void ConditionalAttributes_PresentOnInitLogAndAllPublicLogs_AndAbsentOnDelegateCompatibleApis()
        {
            string[] expectedConditionalMethods =
            {
                nameof(Debuger.InitLog),
                nameof(Debuger.Log),
                nameof(Debuger.LogWarning),
                nameof(Debuger.LogError),
                nameof(Debuger.LogGreen),
                nameof(Debuger.LogYellow),
                nameof(Debuger.LogOrange),
                nameof(Debuger.LogRed),
                nameof(Debuger.LogBlue),
                nameof(Debuger.LogMagenta),
                nameof(Debuger.LogCyan),
            };

            foreach (string methodName in expectedConditionalMethods)
            {
                MethodInfo[] overloads = typeof(Debuger)
                    .GetMethods(BindingFlags.Public | BindingFlags.Static)
                    .Where(m => m.Name == methodName)
                    .ToArray();

                Assert.IsNotEmpty(overloads, $"Expected public static method Debuger.{methodName}");
                foreach (MethodInfo method in overloads)
                {
                    ConditionalAttribute attr = method.GetCustomAttribute<ConditionalAttribute>();
                    Assert.IsNotNull(attr, $"Debuger.{methodName}({string.Join(",", method.GetParameters().Select(p => p.ParameterType.Name))}) must carry [Conditional(\"OPEN_LOG\")]");
                    Assert.AreEqual("OPEN_LOG", attr.ConditionString);
                }
            }

            // RegisterDeveloper 与 ProtoBuffConvert.ToJson 必须保留可委托绑定能力（不得带 ConditionalAttribute）
            MethodInfo registerMethod = typeof(Debuger).GetMethod(nameof(Debuger.RegisterDeveloper), BindingFlags.Public | BindingFlags.Static);
            Assert.IsNotNull(registerMethod);
            Assert.IsNull(registerMethod.GetCustomAttribute<ConditionalAttribute>());

            MethodInfo toJsonMethod = typeof(ProtoBuffConvert).GetMethod(nameof(ProtoBuffConvert.ToJson), BindingFlags.Public | BindingFlags.Static);
            Assert.IsNotNull(toJsonMethod);
            Assert.IsNull(toJsonMethod.GetCustomAttribute<ConditionalAttribute>());
        }

        [Test]
        public void LegacyDelegateBindings_CompileAndExecuteCorrectly()
        {
            // 直接方法组委托绑定（不使用 lambda 掩盖 CS1618）
            Action<string, LogColor> registerDelegate = Debuger.RegisterDeveloper;
            Action<SampleSerializablePayload> printDelegate = ProtoBuffConvert.ToJson<SampleSerializablePayload>;

            Assert.IsNotNull(registerDelegate);
            Assert.IsNotNull(printDelegate);

            registerDelegate("LegacyDev", LogColor.Cyan);

            int serializedCount = 0;
            SampleSerializablePayload payload = new SampleSerializablePayload(() => serializedCount++);
            Debuger.cfg = new LogConfig { openLog = false };
            printDelegate(payload);

#if OPEN_LOG
            Assert.AreEqual("LegacyDev", DeveloperLogRegistry.GetDeveloper(LogColor.Cyan));
#else
            Assert.IsNull(DeveloperLogRegistry.GetDeveloper(LogColor.Cyan));
#endif
            Assert.AreEqual(0, serializedCount, "openLog=false 或 OPEN_LOG 关闭时不应执行序列化。");
        }

        [Test]
        public void GenerateLog_FormattingAndColorHex_AreAccurate()
        {
            Debuger.cfg = new LogConfig
            {
                logHeadFix = "###",
                openTime = false,
                showThreadID = false,
                showColorName = true
            };

            DeveloperLogRegistry.Register("[铸梦]", LogColor.Cyan);
            string formatted = Debuger.GenerateLog("登录成功", LogColor.Cyan);
            Assert.AreEqual("### [铸梦] 铸梦 登录成功", formatted);

            DeveloperLogRegistry.Register("铸梦", LogColor.Orange);
            Debuger.cfg.showThreadID = true;
            string orangeWithThread = Debuger.GenerateLog("初始化成功", LogColor.Orange);
            Assert.IsTrue(orangeWithThread.Contains(": 铸梦 初始化成功"), orangeWithThread);
            Assert.IsFalse(orangeWithThread.Contains(": Orange"), orangeWithThread);

            Debuger.cfg.showThreadID = false;
            string unmappedGreen = Debuger.GenerateLog("普通绿色", LogColor.Green);
            Assert.AreEqual("### Green 普通绿色", unmappedGreen);

            string darkBlue = Debuger.GetUnityColor("hello", LogColor.Darkblue);
            Assert.AreEqual("<color=#00008B>hello</color>", darkBlue);
        }

        [Test]
        public void RuntimeOpenLogFalse_SuppressesDebugerAndProtoBuffConvert()
        {
            Debuger.cfg = new LogConfig { openLog = false };

            int serializationHits = 0;
            SampleSerializablePayload payload = new SampleSerializablePayload(() => serializationHits++);

            LogAssert.NoUnexpectedReceived();
            Debuger.Log("should not print");
            Debuger.LogWarning("should not warn");
            Debuger.LogError("should not error");
            Debuger.LogCyan("should not cyan");
            ProtoBuffConvert.ToJson(payload);

            Assert.AreEqual(0, serializationHits, "openLog=false 时 ProtoBuffConvert.ToJson 不应执行序列化。");
        }

        [Test]
        public void ProtoBuffConvert_ZeroDependencyJson_HandlesNestedObjectsCollectionsUnityMathCyclesAndErrors()
        {
            SampleProtoDto dto = new SampleProtoDto
            {
                Uid = 10086,
                Name = "铸梦\"Test\"\nLine2",
                Active = true,
                Color = LogColor.Cyan,
                Score = 99.5f,
                Payload = new byte[] { 1, 2, 3 },
                Tags = new System.Collections.Generic.List<string> { "alpha", "beta" },
                Meta = new System.Collections.Generic.Dictionary<string, int> { { "lv", 42 } },
                Position = new UnityEngine.Vector3(1f, 2f, 3f),
                SecretField = "must_not_appear"
            };
            dto.Self = dto;

            string json = ProtoBuffConvert.SerializeIndented(dto);

            Assert.IsTrue(json.Contains("\"Uid\": 10086"), json);
            Assert.IsTrue(json.Contains("\"Name\": \"铸梦\\\"Test\\\"\\nLine2\""), json);
            Assert.IsTrue(json.Contains("\"Active\": true"), json);
            Assert.IsTrue(json.Contains("\"Color\": \"Cyan\""), json);
            Assert.IsTrue(json.Contains("\"Payload\": \"AQID\""), json);
            Assert.IsTrue(json.Contains("\"alpha\""), json);
            Assert.IsTrue(json.Contains("\"lv\": 42"), json);
            Assert.IsTrue(json.Contains("\"x\": 1"), json);
            Assert.IsTrue(json.Contains("\"z\": 3"), json);
            Assert.IsFalse(json.Contains("normalized"), "Vector3 不应展开 normalized 造成深层递归: " + json);
            Assert.IsTrue(json.Contains("\"Self\": \"<circular reference>\""), json);
            Assert.IsTrue(json.Contains("\"ThrowingProp\": \"<error: InvalidOperationException>\""), json);
            Assert.IsFalse(json.Contains("must_not_appear"), "[NonSerialized] 字段不应被输出: " + json);
            Assert.AreEqual("null", ProtoBuffConvert.SerializeIndented(null));
        }

        [Test]
        public void LogSystem_FollowsControlCenterByDefault_SupportsAutoEnvRoutingAndSanitizer()
        {
            GameObject go = new GameObject("LogSystemTest");
            ZMDebugKitRuntimeSettings settings = ScriptableObject.CreateInstance<ZMDebugKitRuntimeSettings>();
            try
            {
                LogSystem sys = go.AddComponent<LogSystem>();

                // 1. 默认跟随「调试工具中心」单一配置源（不再与调试中心重叠字段）
                Assert.AreEqual(LogSystemLaunchMode.FollowControlCenter, sys.launchMode);
                Assert.IsNull(sys.BuildOverrideLogConfig());

                // 2. 可选单场景临时覆写（开发 / 测试 / 纯净隐藏）
                sys.launchMode = LogSystemLaunchMode.ForceTesting;
                LogConfig qa = sys.BuildOverrideLogConfig();
                Assert.AreEqual(LogLevel.Debug, qa.minLogLevel);
                Assert.IsTrue(qa.enableExceptionSnapshots);
                Assert.IsTrue(qa.snapshotIncludeError);
                Assert.IsNotNull(qa.logFileFilter);
                Assert.IsNotNull(qa.snapshotAndExportFilter);

                sys.launchMode = LogSystemLaunchMode.ForcePureStealth;
                LogConfig stealth = sys.BuildOverrideLogConfig();
                Assert.IsTrue(stealth.hideFloatingFpsCapsule);
                Assert.IsTrue(stealth.enableShakeToToggle);

                // 3. 调试工具中心「按构建环境自动匹配预设」：同一份资产同时维护 Editor / DevBuild / Release 三套环境档案
                settings.environmentRouting = DebugEnvironmentRoutingMode.AutoByBuildEnvironment;
                settings.ResetAllProfilesToDefault();
                settings.enableShakeToToggle = true;
                settings.viewerFontScale = 0.8f;

                LogConfig editorCfg = settings.ToSafeLogConfigForEnvironment(RuntimeBuildEnvironment.Editor, out DebugPresetKind editorKind);
                Assert.AreEqual(DebugPresetKind.Development, editorKind);
                Assert.IsTrue(editorCfg.openLog);
                Assert.AreEqual(LogLevel.Trace, editorCfg.minLogLevel);
                Assert.AreEqual(DebugPanelMode.ModernViewer, editorCfg.panelMode);
                Assert.IsNotNull(editorCfg.logFileFilter);

                LogConfig devBuildCfg = settings.ToSafeLogConfigForEnvironment(RuntimeBuildEnvironment.DevelopmentPlayer, out DebugPresetKind devBuildKind);
                Assert.AreEqual(DebugPresetKind.Testing, devBuildKind);
                Assert.IsTrue(devBuildCfg.openLog);
                Assert.AreEqual(LogLevel.Debug, devBuildCfg.minLogLevel);
                Assert.IsTrue(devBuildCfg.enableExceptionSnapshots);
                Assert.IsTrue(devBuildCfg.enableDuplicateErrorSummary);
                Assert.IsNotNull(devBuildCfg.snapshotAndExportFilter);

                LogConfig releaseCfg = settings.ToSafeLogConfigForEnvironment(RuntimeBuildEnvironment.ReleasePlayer, out DebugPresetKind releaseKind);
                Assert.AreEqual(DebugPresetKind.Release, releaseKind);
                Assert.IsFalse(releaseCfg.openLog);
                Assert.AreEqual(LogLevel.Off, releaseCfg.minLogLevel);
                Assert.AreEqual(DebugPanelMode.Disabled, releaseCfg.panelMode);
                Assert.IsFalse(settings.HasReleaseBlockingDebugFlags(out _), "自动环境模式下只要 Release 档案干净，开发/测试档案开启调试绝不误阻断正式发布");

                // 3.5 三套环境档案严格隔离：开发预设全开 -> 切正式预设全关 -> 切回开发预设，所有基础开关与格式互不串扰
                settings.SelectEditingPreset(DebugPresetKind.Development);
                settings.openLog = true;
                settings.openTime = true;
                settings.showThreadID = true;
                settings.showColorName = true;
                settings.showFPS = true;
                settings.logHeadFix = "[DEV]";
                settings.enableShakeToToggle = true;
                settings.SyncActiveProfileFromTopLevel();

                settings.SelectEditingPreset(DebugPresetKind.Release);
                settings.openLog = false;
                settings.openTime = false;
                settings.showThreadID = false;
                settings.showColorName = false;
                settings.showFPS = false;
                settings.logHeadFix = "[REL]";
                settings.enableShakeToToggle = false;
                settings.SyncActiveProfileFromTopLevel();

                settings.SelectEditingPreset(DebugPresetKind.Development);
                Assert.IsTrue(settings.openLog);
                Assert.IsTrue(settings.openTime);
                Assert.IsTrue(settings.showThreadID);
                Assert.IsTrue(settings.showColorName);
                Assert.IsTrue(settings.showFPS);
                Assert.AreEqual("[DEV]", settings.logHeadFix);
                Assert.IsTrue(settings.enableShakeToToggle);

                settings.SelectEditingPreset(DebugPresetKind.Release);
                Assert.IsFalse(settings.openLog);
                Assert.IsFalse(settings.openTime);
                Assert.IsFalse(settings.showThreadID);
                Assert.IsFalse(settings.showColorName);
                Assert.IsFalse(settings.showFPS);
                Assert.AreEqual("[REL]", settings.logHeadFix);
                Assert.IsFalse(settings.enableShakeToToggle);

                // 4. 内置纯 C# 脱敏回调验证
                string sanitized = LogSystem.SanitizeSensitiveContent("login token=abc123&password=MyPwd999 secret:SEC_TEST");
                Assert.IsFalse(sanitized.Contains("abc123"), sanitized);
                Assert.IsFalse(sanitized.Contains("MyPwd999"), sanitized);
                Assert.IsFalse(sanitized.Contains("SEC_TEST"), sanitized);
                Assert.IsTrue(sanitized.Contains("token=***"), sanitized);
                Assert.IsTrue(sanitized.Contains("password=***"), sanitized);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(settings);
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void RuntimeSettings_EdgeCases_QaRouting_V2Migration_ResetValidation_AndModuleReset()
        {
            // 1. 构建环境识别：商业项目常见「非 Development（正式性能 IL2CPP）+ 开启 OPEN_LOG」QA 包应命中 DevelopmentPlayer(测试预设)而非静默静音
            Assert.AreEqual(
                RuntimeBuildEnvironment.Editor,
                ZMDebugKitRuntimeSettings.DetectBuildEnvironment(isEditor: true, isDevBuild: false, openLogDefined: true, savedPresetKind: DebugPresetKind.Release));
            Assert.AreEqual(
                RuntimeBuildEnvironment.DevelopmentPlayer,
                ZMDebugKitRuntimeSettings.DetectBuildEnvironment(isEditor: false, isDevBuild: true, openLogDefined: true, savedPresetKind: DebugPresetKind.Release));
            Assert.AreEqual(
                RuntimeBuildEnvironment.DevelopmentPlayer,
                ZMDebugKitRuntimeSettings.DetectBuildEnvironment(isEditor: false, isDevBuild: false, openLogDefined: true, savedPresetKind: DebugPresetKind.Testing),
                "非 Development 但开启 OPEN_LOG 且未切正式预设的 QA 包必须命中 Testing 而非 Release");
            Assert.AreEqual(
                RuntimeBuildEnvironment.ReleasePlayer,
                ZMDebugKitRuntimeSettings.DetectBuildEnvironment(isEditor: false, isDevBuild: false, openLogDefined: true, savedPresetKind: DebugPresetKind.Release));
            Assert.AreEqual(
                RuntimeBuildEnvironment.ReleasePlayer,
                ZMDebugKitRuntimeSettings.DetectBuildEnvironment(isEditor: false, isDevBuild: false, openLogDefined: false, savedPresetKind: DebugPresetKind.Testing));

            ZMDebugKitRuntimeSettings settings = ScriptableObject.CreateInstance<ZMDebugKitRuntimeSettings>();
            try
            {
                // 2. v2 -> v3 迁移：若旧资产停留在 Release 且旧顶层 openTime=true，不得污染 releaseProfile.openTime
                settings.schemaVersion = 2;
                settings.profilesInitialized = true;
                settings.presetKind = DebugPresetKind.Release;
                settings.openTime = true;
                settings.showThreadID = true;
                settings.developmentProfile = EnvironmentPresetProfile.CreateDefault(DebugPresetKind.Development);
                settings.testingProfile = EnvironmentPresetProfile.CreateDefault(DebugPresetKind.Testing);
                settings.releaseProfile = EnvironmentPresetProfile.CreateDefault(DebugPresetKind.Release);
                settings.EnsureProfilesInitialized();
                Assert.AreEqual(ZMDebugKitRuntimeSettings.CurrentSchemaVersion, settings.schemaVersion);
                Assert.IsFalse(settings.releaseProfile.openTime, "v2->v3 迁移不应把旧顶层 openTime=true 覆写进 releaseProfile");
                Assert.IsFalse(settings.releaseProfile.showThreadID);

                // 3. AutoByBuildEnvironment 下 Validate 必须校验全部 3 套档案（即使当前停留在其他档案）
                settings.environmentRouting = DebugEnvironmentRoutingMode.AutoByBuildEnvironment;
                settings.ResetAllProfilesToDefault();
                settings.duplicateSummaryWindowSeconds = -3f;
                settings.SelectEditingPreset(DebugPresetKind.Testing);
                Assert.IsFalse(settings.Validate(out System.Collections.Generic.List<string> multiIssues), "非当前活跃档案存在非法窗口值时 Validate 必须拦截");
                Assert.IsTrue(multiIssues.Exists(m => m.Contains("开发预设")));

                // 4. ResetAllProfilesToDefault 必须同时还原受损的落盘限额与 autoInitializeOnStartup
                settings.autoInitializeOnStartup = true;
                settings.maxQueueCount = -99;
                settings.maxFileSizeBytes = 10;
                settings.ResetAllProfilesToDefault();
                Assert.IsFalse(settings.autoInitializeOnStartup);
                Assert.AreEqual(LogConfig.DefaultMaxQueueCount, settings.maxQueueCount);
                Assert.AreEqual(LogConfig.DefaultMaxFileSizeBytes, settings.maxFileSizeBytes);
                Assert.IsTrue(settings.Validate(out _), "恢复默认后 Validate 应全部通过");

                // 5. ApplyModuleSettingsToRegistry 在关闭独立阈值覆写后必须清除旧覆写
                settings.modules.Clear();
                settings.modules.Add(new ModuleConfigEntry { moduleName = "Battle", enabled = true, overrideMinLevel = true, minLevel = LogLevel.Error });
                settings.ApplyModuleSettingsToRegistry();
                Assert.AreEqual(LogLevel.Error, LogFilterRegistry.GetModuleMinLevel("Battle"));

                settings.modules[0].overrideMinLevel = false;
                settings.ApplyModuleSettingsToRegistry();
                Assert.IsNull(LogFilterRegistry.GetModuleMinLevel("Battle"), "关闭模块独立阈值后应恢复跟随全局 (null)");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(settings);
            }
        }

        [Test]
        public void Round2_ProtoBuffMathStructs_BoundedQueue_Formatter_RateLimitAndReleaseSecrets()
        {
            // 1. ProtoBuffConvert: Matrix4x4/Plane/Bounds/Ray/Vector2Int/Vector3Int/RectInt 不递归爆炸，跳过 private getter，异常枚举安全收敛，超长字符串/字节数组保合法 JSON
            Round2ProtoDto r2Dto = new Round2ProtoDto
            {
                Mat = Matrix4x4.identity,
                Pl = new Plane(new Vector3(0, 1, 0), 2f),
                Bd = new Bounds(new Vector3(1, 2, 3), new Vector3(4, 5, 6)),
                R = new Ray(new Vector3(0, 0, 0), new Vector3(0, 0, 1)),
                V2I = new Vector2Int(7, 8),
                V3I = new Vector3Int(1, 2, 3),
                RI = new RectInt(10, 20, 30, 40),
                ThrowingSeq = new ThrowingEnumerable(),
                HugeText = new string('Z', 200000),
                HugeBytes = new byte[100000]
            };
            r2Dto.SetPrivateGetterProp("secret_private");
            string r2Json = ProtoBuffConvert.SerializeIndented(r2Dto);
            Assert.IsTrue(r2Json.Contains("\"m00\": 1"), "Matrix4x4 应展开 16 分量");
            Assert.IsFalse(r2Json.Contains("inverse"), "Matrix4x4 不得展开 inverse/transpose 导致指数递归");
            Assert.IsFalse(r2Json.Contains("secret_private"), "private getter 属性不应被序列化");
            Assert.IsTrue(r2Json.Contains("<error: InvalidOperationException>"), "异常 IEnumerable 应收敛为错误占位符");
            Assert.LessOrEqual(r2Json.Length, 132 * 1024, "超长负载必须受 MaxOutputChars (128 KiB) 约束");
            Assert.IsTrue(r2Json.Contains("}\n/* ... [TRUNCATED] */"), "超长截断后仍应先闭合 JSON 根对象再附截断提示");

            // 2. BoundedLogQueue: 当高优日志即便清空全部普通日志也装不下时，绝不白白淘汰普通日志
            BoundedLogQueue queue = new BoundedLogQueue(maxQueueCount: 10, maxQueueBytes: 256);
            Assert.IsTrue(queue.TryEnqueue(new LogData { log = "normal_1", type = LogType.Log }, 100));
            Assert.IsTrue(queue.TryEnqueue(new LogData { log = "normal_2", type = LogType.Log }, 100));
            Assert.IsFalse(queue.TryEnqueue(new LogData { log = "huge_err", type = LogType.Error }, 300));
            Assert.AreEqual(2, queue.QueuedCount, "无法装入高优日志时不得无故清空已有普通日志");

            // 3. LogEntryFormatter: int.MaxValue 预算无溢出，小预算严格控长，Emoji 代理对不被劈开
            LogEntryFormatter bigFormatter = new LogEntryFormatter(int.MaxValue, null, null);
            LogData bigPrep = bigFormatter.PrepareBoundedEntry(new LogData { log = "hello", trace = "stack", type = LogType.Log }, out _);
            Assert.AreEqual("hello", bigPrep.log);

            LogEntryFormatter smallFormatter = new LogEntryFormatter(128, null, null);
            LogData smallPrep = smallFormatter.PrepareBoundedEntry(
                new LogData { log = "前缀🚀🔥测试" + new string('X', 200), trace = "stack", type = LogType.Error },
                out int smallEstBytes);
            Assert.LessOrEqual(smallEstBytes, 128);
            for (int i = 0; i < smallPrep.log.Length; i++)
            {
                if (char.IsHighSurrogate(smallPrep.log[i]))
                {
                    Assert.IsTrue(i + 1 < smallPrep.log.Length && char.IsLowSurrogate(smallPrep.log[i + 1]), "截断不得拆散 UTF-16 代理对");
                }
            }

            // 4. Debuger.LogLimited(3, ..., LogLevel.Error) 在 enableDuplicateErrorSummary=true 时必须完整输出 3 次
            Debuger.ResetSessionState();
            Debuger.cfg = new LogConfig { openLog = true, enableDuplicateErrorSummary = true, duplicateSummaryWindowSeconds = 60f };
            int errorHits = 0;
            Action<LogEventRecord> sub = rec =>
            {
                if (rec.RawMessage != null && rec.RawMessage.Contains("r2_limited_err"))
                {
                    errorHits++;
                }
            };
            LogEventHub.Subscribe(sub);
            bool prevIgnore = LogAssert.ignoreFailingMessages;
            LogAssert.ignoreFailingMessages = true;
            try
            {
                for (int i = 0; i < 6; i++)
                {
                    Debuger.LogLimited(3, "r2_limited_err", LogLevel.Error);
                }
            }
            finally
            {
                LogAssert.ignoreFailingMessages = prevIgnore;
                LogEventHub.Unsubscribe(sub);
            }
            Assert.AreEqual(3, errorHits, "显式限频的 Error 日志不应被重复错误汇总吞掉");

            // 5. RuntimeSettings: 正式包禁止固化钉钉 Webhook/Secret，ApplyPreset(Release) 自动清空
            ZMDebugKitRuntimeSettings settings = ScriptableObject.CreateInstance<ZMDebugKitRuntimeSettings>();
            try
            {
                settings.environmentRouting = DebugEnvironmentRoutingMode.AutoByBuildEnvironment;
                settings.ResetAllProfilesToDefault();
                settings.dingTalkWebhookUrl = "https://oapi.dingtalk.com/robot/send?access_token=leak";
                settings.dingTalkSecret = "SEC_LEAK";
                Assert.IsTrue(settings.HasReleaseBlockingDebugFlags(out System.Collections.Generic.List<string> secretReasons));
                Assert.GreaterOrEqual(secretReasons.Count, 2);

                LogConfig relCfg = settings.ToSafeLogConfigForEnvironment(RuntimeBuildEnvironment.ReleasePlayer, out _);
                Assert.AreEqual(string.Empty, relCfg.dingTalkWebhookUrl);
                Assert.AreEqual(string.Empty, relCfg.dingTalkSecret);

                settings.ApplyPreset(DebugPresetKind.Release);
                Assert.AreEqual(string.Empty, settings.dingTalkWebhookUrl);
                Assert.AreEqual(string.Empty, settings.dingTalkSecret);
                Assert.IsFalse(settings.HasReleaseBlockingDebugFlags(out _));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(settings);
            }

            // 6. DeveloperLogRegistry 拒绝未定义枚举颜色值
            Assert.Throws<ArgumentException>(() => DeveloperLogRegistry.Register("BadColorDev", (LogColor)999));
        }

        [Test]
        public void Round3_ZeroAllocHotPaths_SanitizerRegexBypass_ProtoCache_AndTimestampOffMainThread()
        {
            // 1. LogFilterRegistry.NormalizeModuleName 对已规范模块名零分配原引用直返
            string cleanModule = "Network";
            Assert.AreSame(cleanModule, LogFilterRegistry.NormalizeModuleName(cleanModule), "标准模块名必须零分配直接返回原字符串引用");
            Assert.AreEqual("BattleCore", LogFilterRegistry.NormalizeModuleName("  [Battle\nCore]  "));

            // 2. 内置脱敏器对 99.9% 无敏感关键词日志/堆栈零正则零分配直返，且严密封堵 JSON 引号与 Authorization Bearer 令牌
            string normalLine = "Battle wave=4 monsterCount=12 elapsed=15.4ms\nat Game.BattleSystem.Tick()";
            Assert.AreSame(normalLine, ZMDebugKitRuntimeSettings.SanitizeSensitiveContent(normalLine), "普通日志应跳过 Regex 直接原引用返回");

            string jsonSecret = "{\"token\": \"eyJhbGciOiJIUzI1NiJ9\", \"password\": \"MyPass#2026\"}";
            string sanitizedJson = ZMDebugKitRuntimeSettings.SanitizeSensitiveContent(jsonSecret);
            Assert.IsFalse(sanitizedJson.Contains("eyJhbGciOiJIUzI1NiJ9"), "JSON 双引号格式 token 必须被脱敏");
            Assert.IsFalse(sanitizedJson.Contains("MyPass#2026"), "JSON 双引号格式 password 必须被脱敏");

            string bearerHeader = "HTTP 401 Authorization: Bearer eyJ12345.abcde67890.sigXYZ";
            string sanitizedBearer = ZMDebugKitRuntimeSettings.SanitizeSensitiveContent(bearerHeader);
            Assert.IsFalse(sanitizedBearer.Contains("eyJ12345"), "Authorization: Bearer JWT 令牌必须被脱敏");

            // 3. ProtoBuffConvert 反射元数据缓存与非装箱 Unity 数学结构体连续序列化一致性
            SampleProtoDto dto = new SampleProtoDto
            {
                Uid = 10086,
                Name = "CachedHero",
                Active = true,
                Color = LogColor.Cyan,
                Score = 99.5f,
                Position = new Vector3(1.5f, 2.25f, -3f)
            };
            string firstJson = ProtoBuffConvert.SerializeIndented(dto);
            string secondJson = ProtoBuffConvert.SerializeIndented(dto);
            Assert.AreEqual(firstJson, secondJson, "元数据缓存首次构建与二次命中输出必须完全一致");
            Assert.IsTrue(secondJson.Contains("\"Uid\": 10086"));
            Assert.IsTrue(secondJson.Contains("\"y\": 2.25"));

            // 4. 主线程卸载时间戳至后台：PrepareBoundedEntry 未超限时原对象直返，FormatEntry 精确拼出本地时间戳
            LogEntryFormatter fmt = new LogEntryFormatter(64 * 1024, null, null);
            DateTime fixedLocal = new DateTime(2026, 12, 28, 9, 5, 6, 78, DateTimeKind.Local);
            LogData rawItem = new LogData
            {
                log = "### 09:05:06-078 battle ready",
                trace = "at Battle.Start()",
                type = LogType.Log,
                timestampLocalTicks = fixedLocal.Ticks
            };
            LogData boundedItem = fmt.PrepareBoundedEntry(rawItem, out _);
            Assert.AreSame(rawItem, boundedItem, "未超限日志不得重复 new LogData");
            string formattedEntry = fmt.FormatLogEntry(boundedItem);
            Assert.IsTrue(formattedEntry.Contains("Log >>> 2026-12-28 09:05:06.078 ### 09:05:06-078 battle ready"),
                "后台线程应精确还原 yyyy-MM-dd HH:mm:ss.fff 时间戳前缀: " + formattedEntry);

            // 5. Debuger.Watch<T> 泛型强类型采样：值未变化时不重复格式化，值变化后立即更新，且超长 UTF-16 代理对安全截断
            int hp = 120;
            using (IDisposable watchHandle = Debuger.Watch<int>("HeroHP", () => hp, group: "Battle", intervalSeconds: 0.05f))
            {
                DebugExtensionManager.Shared.SampleVisibleWatches(10.0, DateTime.UtcNow);
                System.Collections.Generic.List<DebugWatchSnapshot> snaps1 = DebugExtensionManager.Shared.GetWatchSnapshots();
                Assert.AreEqual(1, snaps1.Count);
                Assert.AreEqual("120", snaps1[0].ValueText);
                string firstRef = snaps1[0].ValueText;

                // 值未变时再次采样应复用原 ValueText 引用（零 ToString 分配）
                DebugExtensionManager.Shared.SampleVisibleWatches(11.0, DateTime.UtcNow);
                System.Collections.Generic.List<DebugWatchSnapshot> snaps2 = DebugExtensionManager.Shared.GetWatchSnapshots();
                Assert.AreSame(firstRef, snaps2[0].ValueText, "泛型 Watch 值未变化时必须复用缓存字符串，零 GC 分配");

                // 值变化后应刷新为新字符串
                hp = 85;
                DebugExtensionManager.Shared.SampleVisibleWatches(12.0, DateTime.UtcNow);
                snaps2 = DebugExtensionManager.Shared.GetWatchSnapshots();
                Assert.AreEqual("85", snaps2[0].ValueText);
            }

            string emojiPayload = new string('E', 511) + "🚀🔥";
            using (IDisposable emojiWatch = Debuger.Watch<string>("EmojiWatch", () => emojiPayload, intervalSeconds: 0.05f))
            {
                DebugExtensionManager.Shared.SampleVisibleWatches(20.0, DateTime.UtcNow);
                System.Collections.Generic.List<DebugWatchSnapshot> emojiSnaps = DebugExtensionManager.Shared.GetWatchSnapshots();
                Assert.AreEqual(1, emojiSnaps.Count);
                string val = emojiSnaps[0].ValueText;
                for (int i = 0; i < val.Length; i++)
                {
                    if (char.IsHighSurrogate(val[i]))
                    {
                        Assert.IsTrue(i + 1 < val.Length && char.IsLowSurrogate(val[i + 1]), "Watch 文本截断不得拆散 UTF-16 代理对");
                    }
                }
            }
        }

        private sealed class ThrowingEnumerable : System.Collections.IEnumerable
        {
            public System.Collections.IEnumerator GetEnumerator() => throw new InvalidOperationException("iter_boom");
        }

        private sealed class Round2ProtoDto
        {
            public Matrix4x4 Mat { get; set; }
            public Plane Pl { get; set; }
            public Bounds Bd { get; set; }
            public Ray R { get; set; }
            public Vector2Int V2I { get; set; }
            public Vector3Int V3I { get; set; }
            public RectInt RI { get; set; }
            public System.Collections.IEnumerable ThrowingSeq { get; set; }
            public string HugeText { get; set; }
            public byte[] HugeBytes { get; set; }
            public string PrivateGetterProp { private get; set; }
            public void SetPrivateGetterProp(string v) => PrivateGetterProp = v;
        }

        private sealed class SampleProtoDto
        {
            public long Uid { get; set; }
            public string Name { get; set; }
            public bool Active { get; set; }
            public LogColor Color { get; set; }
            public float Score;
            public byte[] Payload { get; set; }
            public System.Collections.Generic.List<string> Tags { get; set; }
            public System.Collections.Generic.Dictionary<string, int> Meta { get; set; }
            public UnityEngine.Vector3 Position { get; set; }
            public SampleProtoDto Self { get; set; }
            [NonSerialized] public string SecretField;
            public string ThrowingProp => throw new InvalidOperationException("boom");
        }

        private sealed class SampleSerializablePayload
        {
            private readonly Action mOnRead;

            public SampleSerializablePayload(Action onRead)
            {
                mOnRead = onRead;
            }

            public string Value
            {
                get
                {
                    mOnRead?.Invoke();
                    return "ok";
                }
            }
        }
    }
}
