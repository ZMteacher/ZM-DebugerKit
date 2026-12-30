using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace ZM.DebugerKit
{
    /// <summary>
    /// 商业项目 CI / Jenkins 自动化打包动态控制接口：
    /// - 代码调用：在构建管线（BuildPipeline.BuildPlayer）前一键切换 Development / Testing / Release 预设或独立开关 OPEN_LOG 宏
    /// - 命令行调用：支持 Unity -batchmode -executeMethod ZM.DebugerKit.ZMDebugKitBuildController.CliApplyPreset 及配套快捷入口
    /// - 幂等更新：若目标平台的 OPEN_LOG 宏已处于目标状态则不触发无意义重编译
    /// </summary>
    public static class ZMDebugKitBuildController
    {
        public const string EnvPreset = "ZM_DEBUGKIT_PRESET";
        public const string EnvOpenLog = "ZM_DEBUGKIT_OPEN_LOG";
        public const string EnvTarget = "ZM_DEBUGKIT_TARGET";
        public const string EnvRouting = "ZM_DEBUGKIT_ROUTING";
        public const string EnvAutoInit = "ZM_DEBUGKIT_AUTO_INIT";
        public const string EnvDingTalkUrl = "ZM_DEBUGKIT_DINGTALK_URL";
        public const string EnvDingTalkSecret = "ZM_DEBUGKIT_DINGTALK_SECRET";

        private static readonly BuildTargetGroup[] AllCiManagedGroups =
        {
            BuildTargetGroup.Standalone,
            BuildTargetGroup.Android,
            BuildTargetGroup.iOS,
            BuildTargetGroup.WebGL
        };

        /// <summary>
        /// 动态开关 OPEN_LOG 编译宏（幂等，无变化不触碰 PlayerSettings）。
        /// targetGroup 为 null 时同步更新 Standalone / Android / iOS / WebGL 及当前活动平台。
        /// </summary>
        /// <returns>本次调用是否实际变更了任意平台的脚本宏。</returns>
        public static bool SetOpenLogEnabled(bool enabled, BuildTargetGroup? targetGroup = null)
        {
            List<BuildTargetGroup> groups = ResolveTargetGroups(targetGroup);
            bool anyChanged = false;

            for (int i = 0; i < groups.Count; i++)
            {
                BuildTargetGroup group = groups[i];
                bool current = ScriptingDefineSymbols.HasScriptingDefineSymbol(group, LogEditor.OpenLogSymbol);
                if (current == enabled)
                {
                    continue;
                }

                if (enabled)
                {
                    ScriptingDefineSymbols.AddScriptingDefineSymbol(group, LogEditor.OpenLogSymbol);
                }
                else
                {
                    ScriptingDefineSymbols.RemoveScriptingDefineSymbol(group, LogEditor.OpenLogSymbol);
                }

                anyChanged = true;
            }

            if (anyChanged)
            {
                AssetDatabase.SaveAssets();
            }

            return anyChanged;
        }

        /// <summary>
        /// 一键切换调试预设（并可选持久化 Resources/ZMDebugKitRuntimeSettings.asset 与同步 OPEN_LOG 宏）。
        /// </summary>
        public static void ApplyPreset(
            DebugPresetKind preset,
            BuildTargetGroup? targetGroup = null,
            bool saveRuntimeAsset = true,
            bool updateOpenLogMacro = true,
            DebugEnvironmentRoutingMode? routingOverride = null,
            bool? autoInitializeOverride = null,
            string dingTalkWebhookUrl = null,
            string dingTalkSecret = null)
        {
            if (saveRuntimeAsset)
            {
                ZMDebugKitRuntimeSettings asset = LoadOrCreateRuntimeSettingsAsset();
                asset.EnsureProfilesInitialized();

                if (routingOverride.HasValue)
                {
                    asset.environmentRouting = routingOverride.Value;
                }
                if (autoInitializeOverride.HasValue)
                {
                    asset.autoInitializeOnStartup = autoInitializeOverride.Value;
                }

                asset.SelectEditingPreset(preset);
                if (preset == DebugPresetKind.Release)
                {
                    // 确保 Release 档案始终处于干净安全态，且严禁将 CI 环境变量中的钉钉 Webhook/密钥固化进正式包 Resources 资产
                    asset.ApplyPreset(DebugPresetKind.Release);
                    asset.dingTalkWebhookUrl = string.Empty;
                    asset.dingTalkSecret = string.Empty;
                }
                else
                {
                    if (dingTalkWebhookUrl != null)
                    {
                        asset.dingTalkWebhookUrl = dingTalkWebhookUrl.Trim();
                    }
                    if (dingTalkSecret != null)
                    {
                        asset.dingTalkSecret = dingTalkSecret.Trim();
                    }
                }

                asset.SyncActiveProfileFromTopLevel();
                asset.schemaVersion = ZMDebugKitRuntimeSettings.CurrentSchemaVersion;
                EditorUtility.SetDirty(asset);
                AssetDatabase.SaveAssets();

                ZMDebugKitEditorSettings editorSettings = ZMDebugKitEditorSettings.LoadOrDefault();
                editorSettings.lastSelectedPreset = preset;
                editorSettings.Save();
            }

            bool macroChanged = false;
            if (updateOpenLogMacro)
            {
                bool wantOpenLog = preset != DebugPresetKind.Release;
                macroChanged = SetOpenLogEnabled(wantOpenLog, targetGroup);
            }

            Debug.Log(
                $"[ZMDebugKit][CI] 已应用预设 {preset}（targetGroup={(targetGroup.HasValue ? targetGroup.Value.ToString() : "All")}, " +
                $"saveAsset={saveRuntimeAsset}, updateMacro={updateOpenLogMacro}, macroChanged={macroChanged}）。");
        }

        /// <summary>
        /// 快捷切换为开发预设（开启 OPEN_LOG，Trace + 磨砂面板 + 本地落盘）。
        /// </summary>
        public static void SwitchToDevelopment(BuildTargetGroup? targetGroup = null, bool saveRuntimeAsset = true)
        {
            ApplyPreset(DebugPresetKind.Development, targetGroup, saveRuntimeAsset, updateOpenLogMacro: true);
        }

        /// <summary>
        /// 快捷切换为测试预设（开启 OPEN_LOG，Debug + 错误汇总 + 异常快照 + 内置脱敏）。
        /// </summary>
        public static void SwitchToTesting(BuildTargetGroup? targetGroup = null, bool saveRuntimeAsset = true)
        {
            ApplyPreset(DebugPresetKind.Testing, targetGroup, saveRuntimeAsset, updateOpenLogMacro: true);
        }

        /// <summary>
        /// 快捷切换为正式发布预设（移除 OPEN_LOG，关闭日志与调试面板）。
        /// </summary>
        public static void SwitchToRelease(BuildTargetGroup? targetGroup = null, bool saveRuntimeAsset = true)
        {
            ApplyPreset(DebugPresetKind.Release, targetGroup, saveRuntimeAsset, updateOpenLogMacro: true);
        }

        /// <summary>
        /// Jenkins 打包管线一站式配置入口：在调用 BuildPipeline.BuildPlayer 前调用本方法。
        /// 钉钉密钥建议由 Jenkins 凭据环境变量注入，切勿硬编码进代码库。
        /// </summary>
        public static void ConfigureForJenkinsBuild(
            DebugPresetKind preset,
            BuildTarget target,
            bool autoRouteByEnvironment = true,
            bool? autoInitializeOnStartup = null,
            bool? openLogOverride = null,
            string dingTalkWebhookUrl = null,
            string dingTalkSecret = null)
        {
            BuildTargetGroup group = BuildPipeline.GetBuildTargetGroup(target);
            ApplyPreset(
                preset,
                targetGroup: group,
                saveRuntimeAsset: true,
                updateOpenLogMacro: !openLogOverride.HasValue,
                routingOverride: autoRouteByEnvironment
                    ? DebugEnvironmentRoutingMode.AutoByBuildEnvironment
                    : DebugEnvironmentRoutingMode.FixedPreset,
                autoInitializeOverride: autoInitializeOnStartup,
                dingTalkWebhookUrl: dingTalkWebhookUrl,
                dingTalkSecret: dingTalkSecret);

            if (openLogOverride.HasValue)
            {
                SetOpenLogEnabled(openLogOverride.Value, group);
            }
        }

        // ==================== Jenkins / Unity CLI -executeMethod 入口 ====================

        /// <summary>
        /// 命令行通用入口：
        /// Unity.exe -batchmode -quit -projectPath ... -executeMethod ZM.DebugerKit.ZMDebugKitBuildController.CliApplyPreset
        ///   -zmDebugPreset=Development|Testing|Release
        ///   [-zmDebugTarget=Android|iOS|Standalone|WebGL|All]
        ///   [-zmDebugOpenLog=true|false]
        ///   [-zmDebugRouting=Auto|Fixed]
        ///   [-zmDebugAutoInit=true|false]
        /// 同名配置也可通过环境变量 ZM_DEBUGKIT_PRESET / ZM_DEBUGKIT_OPEN_LOG / ZM_DEBUGKIT_TARGET 等传入。
        /// </summary>
        public static void CliApplyPreset()
        {
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                string presetRaw = GetArgOrEnv(args, "-zmDebugPreset", EnvPreset);
                string openLogRaw = GetArgOrEnv(args, "-zmDebugOpenLog", EnvOpenLog);
                string targetRaw = GetArgOrEnv(args, "-zmDebugTarget", EnvTarget);
                string routingRaw = GetArgOrEnv(args, "-zmDebugRouting", EnvRouting);
                string autoInitRaw = GetArgOrEnv(args, "-zmDebugAutoInit", EnvAutoInit);
                string dingUrl = GetArgOrEnv(args, "-zmDebugDingTalkUrl", EnvDingTalkUrl);
                string dingSec = GetArgOrEnv(args, "-zmDebugDingTalkSecret", EnvDingTalkSecret);

                if (!TryParseTargetGroup(targetRaw, out BuildTargetGroup? targetGroup))
                {
                    Debug.LogError($"[ZMDebugKit][CI] 无法识别的目标平台参数：{targetRaw}（支持 Android / iOS / Standalone / WebGL / All）。");
                    ExitIfBatchMode(1);
                    return;
                }

                DebugEnvironmentRoutingMode? routing = null;
                if (!string.IsNullOrWhiteSpace(routingRaw))
                {
                    if (TryParseRoutingMode(routingRaw, out DebugEnvironmentRoutingMode parsedRouting))
                    {
                        routing = parsedRouting;
                    }
                    else
                    {
                        Debug.LogError($"[ZMDebugKit][CI] 无法识别的路由策略参数：{routingRaw}（支持 Auto / Fixed）。");
                        ExitIfBatchMode(1);
                        return;
                    }
                }

                bool? autoInit = null;
                if (!string.IsNullOrWhiteSpace(autoInitRaw))
                {
                    if (TryParseBool(autoInitRaw, out bool parsedAuto))
                    {
                        autoInit = parsedAuto;
                    }
                    else
                    {
                        Debug.LogError($"[ZMDebugKit][CI] 无法识别的自动初始化参数：{autoInitRaw}（支持 true / false / 1 / 0）。");
                        ExitIfBatchMode(1);
                        return;
                    }
                }

                bool? explicitOpenLog = null;
                if (!string.IsNullOrWhiteSpace(openLogRaw))
                {
                    if (TryParseBool(openLogRaw, out bool parsedOpenLog))
                    {
                        explicitOpenLog = parsedOpenLog;
                    }
                    else
                    {
                        Debug.LogError($"[ZMDebugKit][CI] 无法识别的 OPEN_LOG 开关参数：{openLogRaw}（支持 true / false / 1 / 0）。");
                        ExitIfBatchMode(1);
                        return;
                    }
                }

                if (!string.IsNullOrWhiteSpace(presetRaw))
                {
                    if (!TryParsePreset(presetRaw, out DebugPresetKind preset))
                    {
                        Debug.LogError($"[ZMDebugKit][CI] 无法识别的预设参数：{presetRaw}（支持 Development / Testing / Release）。");
                        ExitIfBatchMode(1);
                        return;
                    }

                    ApplyPreset(
                        preset,
                        targetGroup,
                        saveRuntimeAsset: true,
                        updateOpenLogMacro: !explicitOpenLog.HasValue,
                        routingOverride: routing,
                        autoInitializeOverride: autoInit,
                        dingTalkWebhookUrl: dingUrl,
                        dingTalkSecret: dingSec);
                }
                else if (routing.HasValue || autoInit.HasValue || dingUrl != null || dingSec != null)
                {
                    ZMDebugKitRuntimeSettings asset = LoadOrCreateRuntimeSettingsAsset();
                    asset.EnsureProfilesInitialized();
                    if (routing.HasValue) asset.environmentRouting = routing.Value;
                    if (autoInit.HasValue) asset.autoInitializeOnStartup = autoInit.Value;
                    if (asset.presetKind == DebugPresetKind.Release)
                    {
                        asset.dingTalkWebhookUrl = string.Empty;
                        asset.dingTalkSecret = string.Empty;
                    }
                    else
                    {
                        if (dingUrl != null) asset.dingTalkWebhookUrl = dingUrl.Trim();
                        if (dingSec != null) asset.dingTalkSecret = dingSec.Trim();
                    }
                    asset.schemaVersion = ZMDebugKitRuntimeSettings.CurrentSchemaVersion;
                    EditorUtility.SetDirty(asset);
                    AssetDatabase.SaveAssets();
                }
                else if (!explicitOpenLog.HasValue)
                {
                    Debug.LogError("[ZMDebugKit][CI] CliApplyPreset 未收到任何有效配置参数（请检查 -zmDebugPreset / -zmDebugOpenLog 等参数拼写或 ZM_DEBUGKIT_* 环境变量）。");
                    ExitIfBatchMode(1);
                    return;
                }

                if (explicitOpenLog.HasValue)
                {
                    SetOpenLogEnabled(explicitOpenLog.Value, targetGroup);
                }

                ExitIfBatchMode(0);
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                ExitIfBatchMode(1);
            }
        }

        public static void CliSwitchToDevelopment()
        {
            RunCliAction(() => SwitchToDevelopment(targetGroup: null, saveRuntimeAsset: true));
        }

        public static void CliSwitchToTesting()
        {
            RunCliAction(() => SwitchToTesting(targetGroup: null, saveRuntimeAsset: true));
        }

        public static void CliSwitchToRelease()
        {
            RunCliAction(() => SwitchToRelease(targetGroup: null, saveRuntimeAsset: true));
        }

        public static void CliEnableOpenLog()
        {
            RunCliAction(() => SetOpenLogEnabled(true, targetGroup: null));
        }

        public static void CliDisableOpenLog()
        {
            RunCliAction(() => SetOpenLogEnabled(false, targetGroup: null));
        }

        private static void RunCliAction(Action action)
        {
            try
            {
                action?.Invoke();
                ExitIfBatchMode(0);
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                ExitIfBatchMode(1);
            }
        }

        // ==================== 纯逻辑参数解析（便于单测与 CI 校验） ====================

        internal static bool TryParsePreset(string raw, out DebugPresetKind preset)
        {
            preset = DebugPresetKind.Development;
            if (string.IsNullOrWhiteSpace(raw)) return false;

            string token = raw.Trim();
            if (token.Equals("dev", StringComparison.OrdinalIgnoreCase)
                || token.Equals("development", StringComparison.OrdinalIgnoreCase)
                || token.Equals("debug", StringComparison.OrdinalIgnoreCase))
            {
                preset = DebugPresetKind.Development;
                return true;
            }

            if (token.Equals("test", StringComparison.OrdinalIgnoreCase)
                || token.Equals("testing", StringComparison.OrdinalIgnoreCase)
                || token.Equals("qa", StringComparison.OrdinalIgnoreCase))
            {
                preset = DebugPresetKind.Testing;
                return true;
            }

            if (token.Equals("release", StringComparison.OrdinalIgnoreCase)
                || token.Equals("prod", StringComparison.OrdinalIgnoreCase)
                || token.Equals("production", StringComparison.OrdinalIgnoreCase)
                || token.Equals("off", StringComparison.OrdinalIgnoreCase))
            {
                preset = DebugPresetKind.Release;
                return true;
            }

            return false;
        }

        internal static bool TryParseRoutingMode(string raw, out DebugEnvironmentRoutingMode mode)
        {
            mode = DebugEnvironmentRoutingMode.AutoByBuildEnvironment;
            if (string.IsNullOrWhiteSpace(raw)) return false;

            string token = raw.Trim();
            if (token.Equals("auto", StringComparison.OrdinalIgnoreCase)
                || token.Equals("autobybuildenvironment", StringComparison.OrdinalIgnoreCase))
            {
                mode = DebugEnvironmentRoutingMode.AutoByBuildEnvironment;
                return true;
            }

            if (token.Equals("fixed", StringComparison.OrdinalIgnoreCase)
                || token.Equals("fixedpreset", StringComparison.OrdinalIgnoreCase))
            {
                mode = DebugEnvironmentRoutingMode.FixedPreset;
                return true;
            }

            return false;
        }

        internal static bool TryParseBool(string raw, out bool value)
        {
            value = false;
            if (string.IsNullOrWhiteSpace(raw)) return false;

            string token = raw.Trim();
            if (token == "1" || token.Equals("true", StringComparison.OrdinalIgnoreCase) || token.Equals("on", StringComparison.OrdinalIgnoreCase) || token.Equals("yes", StringComparison.OrdinalIgnoreCase))
            {
                value = true;
                return true;
            }

            if (token == "0" || token.Equals("false", StringComparison.OrdinalIgnoreCase) || token.Equals("off", StringComparison.OrdinalIgnoreCase) || token.Equals("no", StringComparison.OrdinalIgnoreCase))
            {
                value = false;
                return true;
            }

            return false;
        }

        internal static bool TryParseTargetGroup(string raw, out BuildTargetGroup? group)
        {
            group = null;
            if (string.IsNullOrWhiteSpace(raw)) return true;

            string token = raw.Trim();
            if (token.Equals("all", StringComparison.OrdinalIgnoreCase))
            {
                group = null;
                return true;
            }
            if (token.Equals("android", StringComparison.OrdinalIgnoreCase))
            {
                group = BuildTargetGroup.Android;
                return true;
            }
            if (token.Equals("ios", StringComparison.OrdinalIgnoreCase) || token.Equals("iphone", StringComparison.OrdinalIgnoreCase))
            {
                group = BuildTargetGroup.iOS;
                return true;
            }
            if (token.Equals("standalone", StringComparison.OrdinalIgnoreCase) || token.Equals("windows", StringComparison.OrdinalIgnoreCase) || token.Equals("osx", StringComparison.OrdinalIgnoreCase) || token.Equals("pc", StringComparison.OrdinalIgnoreCase))
            {
                group = BuildTargetGroup.Standalone;
                return true;
            }
            if (token.Equals("webgl", StringComparison.OrdinalIgnoreCase) || token.Equals("wechat", StringComparison.OrdinalIgnoreCase) || token.Equals("wx", StringComparison.OrdinalIgnoreCase))
            {
                group = BuildTargetGroup.WebGL;
                return true;
            }

            return false;
        }

        internal static string GetArgOrEnv(string[] args, string flagName, string envName)
        {
            if (args != null && !string.IsNullOrEmpty(flagName))
            {
                string prefix = flagName + "=";
                for (int i = 0; i < args.Length; i++)
                {
                    string arg = args[i];
                    if (string.IsNullOrEmpty(arg)) continue;

                    if (arg.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    {
                        return arg.Substring(prefix.Length);
                    }

                    if (arg.Equals(flagName, StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                    {
                        string nextToken = args[i + 1];
                        if (!string.IsNullOrEmpty(nextToken) && !nextToken.StartsWith("-", StringComparison.Ordinal))
                        {
                            return nextToken;
                        }
                    }
                }
            }

            return string.IsNullOrEmpty(envName) ? null : Environment.GetEnvironmentVariable(envName);
        }

        private static List<BuildTargetGroup> ResolveTargetGroups(BuildTargetGroup? targetGroup)
        {
            List<BuildTargetGroup> result = new List<BuildTargetGroup>(5);
            if (targetGroup.HasValue)
            {
                if (targetGroup.Value != BuildTargetGroup.Unknown)
                {
                    result.Add(targetGroup.Value);
                }
                return result;
            }

            for (int i = 0; i < AllCiManagedGroups.Length; i++)
            {
                result.Add(AllCiManagedGroups[i]);
            }

            BuildTargetGroup active = BuildPipeline.GetBuildTargetGroup(EditorUserBuildSettings.activeBuildTarget);
            if (active != BuildTargetGroup.Unknown && !result.Contains(active))
            {
                result.Add(active);
            }

            return result;
        }

        private static ZMDebugKitRuntimeSettings LoadOrCreateRuntimeSettingsAsset()
        {
            ZMDebugKitRuntimeSettings asset = AssetDatabase.LoadAssetAtPath<ZMDebugKitRuntimeSettings>(ZMDebugKitRuntimeSettings.DefaultAssetPath);
            if (asset != null)
            {
                return asset;
            }

            string dir = Path.GetDirectoryName(ZMDebugKitRuntimeSettings.DefaultAssetPath)?.Replace('\\', '/');
            if (!string.IsNullOrEmpty(dir) && !AssetDatabase.IsValidFolder(dir))
            {
                EnsureAssetFolder(dir);
            }

            asset = ScriptableObject.CreateInstance<ZMDebugKitRuntimeSettings>();
            asset.environmentRouting = DebugEnvironmentRoutingMode.AutoByBuildEnvironment;
            asset.ResetAllProfilesToDefault();
            AssetDatabase.CreateAsset(asset, ZMDebugKitRuntimeSettings.DefaultAssetPath);
            return asset;
        }

        private static void EnsureAssetFolder(string folderPath)
        {
            if (AssetDatabase.IsValidFolder(folderPath)) return;
            string parent = Path.GetDirectoryName(folderPath)?.Replace('\\', '/');
            string leaf = Path.GetFileName(folderPath);
            if (!string.IsNullOrEmpty(parent) && !AssetDatabase.IsValidFolder(parent))
            {
                EnsureAssetFolder(parent);
            }
            if (!string.IsNullOrEmpty(parent) && !string.IsNullOrEmpty(leaf))
            {
                AssetDatabase.CreateFolder(parent, leaf);
            }
        }

        private static void ExitIfBatchMode(int exitCode)
        {
            if (Application.isBatchMode)
            {
                EditorApplication.Exit(exitCode);
            }
        }
    }
}
