using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ZM.DebugerKit
{
    /// <summary>
    /// 场景中检测到的运行时调试面板残留项（ZMDebugViewer / PerformanceOverlay）。
    /// </summary>
    public sealed class DebugPanelSceneFinding
    {
        public string ScenePath { get; }
        public string ObjectPath { get; }
        public bool IsActive { get; }
        public bool IsPrefabInstance { get; }

        public DebugPanelSceneFinding(string scenePath, string objectPath, bool isActive, bool isPrefabInstance)
        {
            ScenePath = scenePath ?? string.Empty;
            ObjectPath = objectPath ?? string.Empty;
            IsActive = isActive;
            IsPrefabInstance = isPrefabInstance;
        }
    }

    /// <summary>
    /// 离线检查阶段无法读取或无法解析的资源项（绝不静默报告为安全）。
    /// </summary>
    public sealed class UnverifiableAssetFinding
    {
        public string AssetPath { get; }
        public string Reason { get; }

        public UnverifiableAssetFinding(string assetPath, string reason)
        {
            AssetPath = assetPath ?? string.Empty;
            Reason = reason ?? string.Empty;
        }
    }

    internal sealed class OfflineSceneInspectionResult
    {
        public readonly List<DebugPanelSceneFinding> Findings = new List<DebugPanelSceneFinding>();
        public readonly List<UnverifiableAssetFinding> Unverifiable = new List<UnverifiableAssetFinding>();
    }

    /// <summary>
    /// 构建前日志与调试残留只读检查结果。
    /// </summary>
    public sealed class LogBuildValidationResult
    {
        public BuildTarget Target { get; }
        public BuildTargetGroup TargetGroup { get; }
        public bool IsReleaseBuild { get; }
        public bool OpenLogEnabled { get; }
        public IReadOnlyList<DebugPanelSceneFinding> ResidualDebugPanels => mResidualDebugPanels;
        public IReadOnlyList<UnverifiableAssetFinding> UnverifiableAssets => mUnverifiableAssets;
        public string BuildInfoIssue { get; internal set; }
        public string RuntimeSettingsIssue { get; internal set; }
        public IReadOnlyList<string> Errors => mErrors;
        public IReadOnlyList<string> Warnings => mWarnings;
        public bool HasErrors => mErrors.Count > 0;
        public bool HasWarnings => mWarnings.Count > 0;
        public bool HasUnverifiableAssets => mUnverifiableAssets.Count > 0;

        internal readonly List<DebugPanelSceneFinding> mResidualDebugPanels = new List<DebugPanelSceneFinding>();
        internal readonly List<UnverifiableAssetFinding> mUnverifiableAssets = new List<UnverifiableAssetFinding>();
        internal readonly List<string> mErrors = new List<string>();
        internal readonly List<string> mWarnings = new List<string>();

        internal LogBuildValidationResult(BuildTarget target, BuildTargetGroup targetGroup, bool isReleaseBuild, bool openLogEnabled)
        {
            Target = target;
            TargetGroup = targetGroup;
            IsReleaseBuild = isReleaseBuild;
            OpenLogEnabled = openLogEnabled;
        }

        public string FormatReport()
        {
            StringBuilder sb = new StringBuilder();
            string statusSummary = HasErrors
                ? "存在阻断项"
                : (HasUnverifiableAssets ? "存在无法检查的资源" : (HasWarnings ? "存在告警" : "检查通过"));

            sb.AppendLine($"[ZMDebugKit] 构建检查报告（状态：{statusSummary}，目标平台：{Target} / {TargetGroup}，模式：{(IsReleaseBuild ? "正式发布" : "常规构建")}，OPEN_LOG：{(OpenLogEnabled ? "已开启" : "已关闭")}）");

            if (mErrors.Count > 0)
            {
                sb.AppendLine("错误（阻断正式发布）：");
                foreach (string error in mErrors)
                {
                    sb.AppendLine($"  - {error}");
                }
            }

            if (mWarnings.Count > 0)
            {
                sb.AppendLine("告警：");
                foreach (string warning in mWarnings)
                {
                    sb.AppendLine($"  - {warning}");
                }
            }

            if (mErrors.Count == 0 && mWarnings.Count == 0)
            {
                sb.AppendLine("  未发现日志宏、运行时调试面板、build_info 残留或不可检查资源。");
            }

            return sb.ToString().TrimEnd();
        }
    }

    /// <summary>
    /// 构建期只读检查器：
    /// 1. 在真正 Player 构建中，IPreprocessBuildWithReport 仅检查平台级宏与 build_info，
    ///    IProcessSceneWithReport 按实际进入本次构建的场景逐一检查运行时调试面板组件（ZMDebugViewer / PerformanceOverlay，含未激活子节点与嵌套 Prefab），
    ///    不会仅因未参与构建的 EditorBuildSettings 默认场景而误阻断自定义构建。
    /// 2. 提供只读离线预检菜单与 ValidateReleaseBuild API（支持自定义场景列表与额外宏），
    ///    区分“检查通过 / 存在残留 / 无法检查”三种结果。
    /// 绝不自动保存用户场景，也绝不静默修改平台宏。
    /// </summary>
    public sealed class LogBuildValidator : IPreprocessBuildWithReport, IProcessSceneWithReport
    {
        /// <summary>
        /// CI / 打包脚本可通过设置环境变量 ZM_DEBUGKIT_RELEASE_BUILD=1（或 true）触发严格的正式发布阻断检查。
        /// </summary>
        public const string ReleaseBuildEnvVar = "ZM_DEBUGKIT_RELEASE_BUILD";

        /// <summary>
        /// 也可在目标平台脚本宏（或 extraScriptingDefines）中定义 ZM_RELEASE_BUILD 显式标记正式发布构建。
        /// </summary>
        public const string ReleaseBuildDefineSymbol = "ZM_RELEASE_BUILD";

        private static readonly Regex DocumentHeaderRegex = new Regex(@"^--- !u!(\d+) &(-?\d+)([ \t]+stripped)?", RegexOptions.Multiline | RegexOptions.Compiled);
        private static readonly Regex LegacyPrefabAssetRegex = new Regex(@"^\s+m_IsPrefabAsset:\s*1\b", RegexOptions.Multiline | RegexOptions.Compiled);
        private static readonly Regex NullFileIdOnlyRegex = new Regex(@"^\{\s*fileID:\s*0\s*\}$", RegexOptions.Compiled);
        private static readonly Regex GameObjectNameRegex = new Regex(@"^\s+m_Name:\s*(.*)$", RegexOptions.Multiline | RegexOptions.Compiled);
        private static readonly Regex GameObjectActiveRegex = new Regex(@"^\s+m_IsActive:\s*(\d+)", RegexOptions.Multiline | RegexOptions.Compiled);
        // 严格限定在当前 {...} 字段花括号内部匹配，禁止跨字段或跨文档误取 GUID
        private static readonly Regex GameObjectRefRegex = new Regex(@"m_GameObject:\s*\{[^\{\}]*?fileID:\s*(-?\d+)[^\{\}]*?\}", RegexOptions.Compiled);
        private static readonly Regex FatherRefRegex = new Regex(@"m_Father:\s*\{[^\{\}]*?fileID:\s*(-?\d+)[^\{\}]*?\}", RegexOptions.Compiled);
        private static readonly Regex ScriptFieldStartRegex = new Regex(@"(?:^|\n)[ \t]*(m_Script:)", RegexOptions.Compiled);
        private static readonly Regex ScriptBlockRegex = new Regex(@"m_Script:\s*(\{[^\{\}]*\})", RegexOptions.Compiled);
        private static readonly Regex SourcePrefabFieldStartRegex = new Regex(@"(?:^|\n)[ \t]*(m_SourcePrefab:)", RegexOptions.Compiled);
        private static readonly Regex SourcePrefabBlockRegex = new Regex(@"m_SourcePrefab:\s*(\{[^\{\}]*\})", RegexOptions.Compiled);
        private static readonly Regex GuidValueRegex = new Regex(@"\bguid:\s*([0-9a-fA-F]+)\b", RegexOptions.Compiled);
        private static readonly Regex ModificationEntryRegex = new Regex(
            @"propertyPath:\s*([^\r\n]+)[\r\n]+\s*value:\s*([^\r\n]*)",
            RegexOptions.Compiled);

        public int callbackOrder => 0;

        [MenuItem("ZM/DebugKit/检查发布构建配置", priority = 80)]
        public static void ValidateCurrentTargetReleaseMenu()
        {
            BuildTarget target = EditorUserBuildSettings.activeBuildTarget;
            LogBuildValidationResult result = ValidateReleaseBuild(target);
            string report = result.FormatReport();
            if (result.HasErrors)
            {
                Debug.LogError(report);
            }
            else if (result.HasWarnings)
            {
                Debug.LogWarning(report);
            }
            else
            {
                Debug.Log(report);
            }
        }

        /// <summary>
        /// Player 构建预处理：仅检查平台级宏与 build_info；实际场景检查交由 OnProcessScene 按真实打包场景执行。
        /// </summary>
        public void OnPreprocessBuild(BuildReport report)
        {
            if (report == null)
            {
                return;
            }

            BuildTarget target = report.summary.platform;
            BuildTargetGroup targetGroup = report.summary.platformGroup;
            bool isExplicitRelease = IsExplicitReleaseBuild(targetGroup, extraScriptingDefines: null);

            LogBuildValidationResult result = ValidatePlatformAndBuildInfo(
                target,
                targetGroup,
                isExplicitRelease,
                GetDefaultBuildInfoPath(),
                extraScriptingDefines: null);

            if (result.HasErrors)
            {
                throw new BuildFailedException(result.FormatReport());
            }

            if (result.HasWarnings)
            {
                Debug.LogWarning(result.FormatReport());
            }
        }

        /// <summary>
        /// Player 构建场景处理回调：只读检查每个实际进入本次构建的场景（含未激活子节点与嵌套 Prefab）。
        /// 非 Player 构建回调（report == null，例如编辑器进入播放模式）直接跳过。
        /// </summary>
        public void OnProcessScene(Scene scene, BuildReport report)
        {
            if (report == null || !scene.IsValid() || !scene.isLoaded)
            {
                return;
            }

            BuildTarget target = report.summary.platform;
            BuildTargetGroup targetGroup = report.summary.platformGroup;
            bool isExplicitRelease = IsExplicitReleaseBuild(targetGroup, extraScriptingDefines: null);

            LogBuildValidationResult sceneResult = ValidateLiveSceneForBuild(
                scene,
                target,
                targetGroup,
                isExplicitRelease,
                extraScriptingDefines: null);

            if (sceneResult.HasErrors)
            {
                throw new BuildFailedException(sceneResult.FormatReport());
            }

            if (sceneResult.HasWarnings)
            {
                Debug.LogWarning(sceneResult.FormatReport());
            }
        }

        /// <summary>
        /// 使用同一份 BuildPlayerOptions（实际场景、目标平台和 extraScriptingDefines）执行只读发布/常规预检。
        /// 合并识别目标平台宏与 extraScriptingDefines 中的 OPEN_LOG 与 ZM_RELEASE_BUILD，并保留环境变量 ZM_DEBUGKIT_RELEASE_BUILD=1；
        /// 不修改全局 PlayerSettings。
        /// </summary>
        public static LogBuildValidationResult ValidateBuildPlayerOptions(
            BuildPlayerOptions options,
            bool? explicitReleaseOverride = null,
            string buildInfoFilePath = null)
        {
            BuildTarget target = options.target;
            BuildTargetGroup targetGroup = BuildPipeline.GetBuildTargetGroup(target);
            string[] extraDefines = options.extraScriptingDefines;
            bool isReleaseBuild = explicitReleaseOverride ?? IsExplicitReleaseBuild(targetGroup, extraDefines);
            IEnumerable<string> scenes = options.scenes ?? Array.Empty<string>();
            string buildInfoPath = buildInfoFilePath ?? GetDefaultBuildInfoPath();

            return ValidateBuild(target, targetGroup, scenes, isReleaseBuild, buildInfoPath, extraDefines);
        }

        /// <summary>
        /// 自定义打包脚本/CI 推荐统一入口：基于同一份 BuildPlayerOptions 先完成实际场景与额外宏预检，
        /// 若存在阻断错误直接抛出 BuildFailedException；无阻断时再调用 BuildPipeline.BuildPlayer 并返回 BuildReport。
        /// 注意：返回 BuildReport 后会记录非 Succeeded 状态告警/错误；CI 入口可配合 ThrowIfBuildNotSucceeded(report) 或检查 IsBuildSucceeded(report) 传递非成功退出码。
        /// </summary>
        public static BuildReport BuildPlayerWithValidation(BuildPlayerOptions options, bool? explicitReleaseOverride = null)
        {
            return ExecuteBuildWithValidation(options, explicitReleaseOverride, BuildPipeline.BuildPlayer, out _);
        }

        /// <summary>
        /// 判定 BuildReport 是否明确成功（仅 report != null 且 summary.result == BuildResult.Succeeded 返回 true）。
        /// </summary>
        public static bool IsBuildSucceeded(BuildReport report, out string failureSummary)
        {
            if (report == null)
            {
                failureSummary = "[ZMDebugKit] 构建未返回有效的 BuildReport，无法确认构建成功。";
                return false;
            }

            BuildResult result = report.summary.result;
            if (result == BuildResult.Succeeded)
            {
                failureSummary = null;
                return true;
            }

            failureSummary =
                $"[ZMDebugKit] Player 构建未成功（结果：{result}，平台：{report.summary.platform}，错误数：{report.summary.totalErrors}，输出路径：{report.summary.outputPath}）。";
            return false;
        }

        /// <summary>
        /// 供 CI / 自定义打包脚本在收到 BuildReport 后显式中止失败、取消、未知或空报告的构建。
        /// </summary>
        public static void ThrowIfBuildNotSucceeded(BuildReport report)
        {
            if (!IsBuildSucceeded(report, out string failureSummary))
            {
                throw new BuildFailedException(failureSummary);
            }
        }

        internal static BuildReport ExecuteBuildWithValidation(
            BuildPlayerOptions options,
            bool? explicitReleaseOverride,
            Func<BuildPlayerOptions, BuildReport> buildExecutor,
            out bool buildSucceeded,
            string buildInfoFilePath = null)
        {
            buildSucceeded = false;
            LogBuildValidationResult precheck = ValidateBuildPlayerOptions(options, explicitReleaseOverride, buildInfoFilePath);
            if (precheck.HasErrors)
            {
                throw new BuildFailedException(precheck.FormatReport());
            }

            if (precheck.HasWarnings)
            {
                Debug.LogWarning(precheck.FormatReport());
            }

            if (buildExecutor == null)
            {
                throw new ArgumentNullException(nameof(buildExecutor));
            }

            BuildReport report = buildExecutor(options);
            if (!IsBuildSucceeded(report, out string failureSummary))
            {
                Debug.LogError(failureSummary);
                buildSucceeded = false;
            }
            else
            {
                buildSucceeded = true;
            }

            return report;
        }

        /// <summary>
        /// 显式执行正式发布只读检查（可供编辑器菜单、自定义打包脚本或 CI 调用）。
        /// 注意：该方法只返回检查结果对象，CI 或自定义打包脚本须检查 result.HasErrors 并在存在错误时中止构建。
        /// </summary>
        public static LogBuildValidationResult ValidateReleaseBuild(
            BuildTarget target,
            IEnumerable<string> scenePaths = null,
            string buildInfoFilePath = null,
            IEnumerable<string> extraScriptingDefines = null)
        {
            BuildTargetGroup targetGroup = BuildPipeline.GetBuildTargetGroup(target);
            IEnumerable<string> scenes = scenePaths ?? GetEnabledBuildScenePaths();
            string buildInfoPath = buildInfoFilePath ?? GetDefaultBuildInfoPath();
            return ValidateBuild(target, targetGroup, scenes, isReleaseBuild: true, buildInfoPath, extraScriptingDefines);
        }

        /// <summary>
        /// 只读检查指定目标平台、场景列表、build_info 文件及可选自定义宏。
        /// </summary>
        public static LogBuildValidationResult ValidateBuild(
            BuildTarget target,
            BuildTargetGroup targetGroup,
            IEnumerable<string> scenePaths,
            bool isReleaseBuild,
            string buildInfoFilePath = null,
            IEnumerable<string> extraScriptingDefines = null)
        {
            bool openLogEnabled = HasEffectiveSymbol(targetGroup, LogEditor.OpenLogSymbol, extraScriptingDefines);
            LogBuildValidationResult result = new LogBuildValidationResult(target, targetGroup, isReleaseBuild, openLogEnabled);

            HashSet<string> panelScriptGuids = FindDebugPanelScriptGuids();
            Dictionary<string, PrefabInspectionState> prefabCache = new Dictionary<string, PrefabInspectionState>(StringComparer.OrdinalIgnoreCase);

            if (scenePaths != null)
            {
                foreach (string scenePath in scenePaths)
                {
                    if (string.IsNullOrWhiteSpace(scenePath))
                    {
                        continue;
                    }

                    OfflineSceneInspectionResult sceneInspection = InspectSceneReadOnly(
                        scenePath,
                        panelScriptGuids,
                        prefabCache);

                    if (sceneInspection.Findings.Count > 0)
                    {
                        result.mResidualDebugPanels.AddRange(sceneInspection.Findings);
                    }

                    if (sceneInspection.Unverifiable.Count > 0)
                    {
                        result.mUnverifiableAssets.AddRange(sceneInspection.Unverifiable);
                    }
                }
            }

            string buildInfoIssue = InspectBuildInfoFile(buildInfoFilePath ?? GetDefaultBuildInfoPath());
            result.BuildInfoIssue = buildInfoIssue;
            result.RuntimeSettingsIssue = InspectRuntimeSettingsAsset();

            PopulateMessages(result);
            return result;
        }

        internal static LogBuildValidationResult ValidatePlatformAndBuildInfo(
            BuildTarget target,
            BuildTargetGroup targetGroup,
            bool isReleaseBuild,
            string buildInfoFilePath,
            IEnumerable<string> extraScriptingDefines)
        {
            bool openLogEnabled = HasEffectiveSymbol(targetGroup, LogEditor.OpenLogSymbol, extraScriptingDefines);
            LogBuildValidationResult result = new LogBuildValidationResult(target, targetGroup, isReleaseBuild, openLogEnabled);
            result.BuildInfoIssue = InspectBuildInfoFile(buildInfoFilePath ?? GetDefaultBuildInfoPath());
            result.RuntimeSettingsIssue = InspectRuntimeSettingsAsset();
            PopulateMessages(result);
            return result;
        }

        internal static LogBuildValidationResult ValidateLiveSceneForBuild(
            Scene scene,
            BuildTarget target,
            BuildTargetGroup targetGroup,
            bool isReleaseBuild,
            IEnumerable<string> extraScriptingDefines)
        {
            bool openLogEnabled = HasEffectiveSymbol(targetGroup, LogEditor.OpenLogSymbol, extraScriptingDefines);
            LogBuildValidationResult result = new LogBuildValidationResult(target, targetGroup, isReleaseBuild, openLogEnabled);

            string sceneLabel = string.IsNullOrEmpty(scene.path) ? scene.name : scene.path;
            List<DebugPanelSceneFinding> findings = InspectLoadedScene(scene, sceneLabel);
            result.mResidualDebugPanels.AddRange(findings);

            if (isReleaseBuild)
            {
                foreach (DebugPanelSceneFinding finding in findings)
                {
                    result.mErrors.Add(FormatPanelError(finding));
                }
            }
            else if (!openLogEnabled && findings.Count > 0)
            {
                foreach (DebugPanelSceneFinding finding in findings)
                {
                    result.mWarnings.Add(FormatPanelWarning(target, targetGroup, finding));
                }
            }

            return result;
        }

        internal static bool IsExplicitReleaseBuild(BuildTargetGroup targetGroup, IEnumerable<string> extraScriptingDefines = null)
        {
            string envValue = Environment.GetEnvironmentVariable(ReleaseBuildEnvVar);
            if (!string.IsNullOrWhiteSpace(envValue))
            {
                string trimmed = envValue.Trim();
                if (string.Equals(trimmed, "1", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(trimmed, "true", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(trimmed, "yes", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return HasEffectiveSymbol(targetGroup, ReleaseBuildDefineSymbol, extraScriptingDefines);
        }

        internal static bool HasEffectiveSymbol(BuildTargetGroup targetGroup, string symbol, IEnumerable<string> extraScriptingDefines)
        {
            if (ScriptingDefineSymbols.HasScriptingDefineSymbol(targetGroup, symbol))
            {
                return true;
            }

            if (extraScriptingDefines != null)
            {
                foreach (string extra in extraScriptingDefines)
                {
                    if (!string.IsNullOrWhiteSpace(extra)
                        && string.Equals(extra.Trim(), symbol, StringComparison.Ordinal))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        internal static string[] GetEnabledBuildScenePaths()
        {
            EditorBuildSettingsScene[] scenes = EditorBuildSettings.scenes;
            List<string> enabled = new List<string>();
            if (scenes != null)
            {
                foreach (EditorBuildSettingsScene scene in scenes)
                {
                    if (scene != null && scene.enabled && !string.IsNullOrEmpty(scene.path))
                    {
                        enabled.Add(scene.path);
                    }
                }
            }

            return enabled.ToArray();
        }

        internal static string GetDefaultBuildInfoPath()
        {
            return Path.Combine(Application.dataPath, "StreamingAssets", "build_info");
        }

        internal static string InspectBuildInfoFile(string fullPath)
        {
            if (string.IsNullOrWhiteSpace(fullPath) || !File.Exists(fullPath))
            {
                return null;
            }

            try
            {
                string content = File.ReadAllText(fullPath, Encoding.UTF8);
                if (string.IsNullOrWhiteSpace(content))
                {
                    return null;
                }

                string trimmed = content.Trim();
                if (trimmed.IndexOf("Build from", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return $"检测到残留构建机信息文件 \"{fullPath}\"（内容包含构建主机名/时间戳）。修复方式：清空或移除该文件中的构建机信息后再执行正式发布。";
                }

                return null;
            }
            catch (Exception ex)
            {
                return $"无法读取 \"{fullPath}\"（{ex.GetType().Name}: {ex.Message}），正式发布前需确认无构建机信息残留。";
            }
        }

        private static void PopulateMessages(LogBuildValidationResult result)
        {
            if (result.IsReleaseBuild)
            {
                if (result.OpenLogEnabled)
                {
                    result.mErrors.Add(
                        $"平台 {result.Target}（{result.TargetGroup}）仍启用了脚本宏 {LogEditor.OpenLogSymbol}。修复方式：执行菜单 ZM/DebugKit/关闭日志系统 或在 PlayerSettings / 打包脚本宏中移除 {LogEditor.OpenLogSymbol}。");
                }

                foreach (DebugPanelSceneFinding finding in result.mResidualDebugPanels)
                {
                    result.mErrors.Add(FormatPanelError(finding));
                }

                foreach (UnverifiableAssetFinding unverifiable in result.mUnverifiableAssets)
                {
                    result.mErrors.Add(
                        $"无法检查资源 \"{unverifiable.AssetPath}\"（原因：{unverifiable.Reason}）。正式发布模式下不可将无法检查的资源视为安全，请确认资源可读、为文本序列化格式或在 Unity Player 构建中通过实时场景检查。");
                }

                if (!string.IsNullOrEmpty(result.BuildInfoIssue))
                {
                    result.mErrors.Add(result.BuildInfoIssue);
                }

                if (!string.IsNullOrEmpty(result.RuntimeSettingsIssue))
                {
                    result.mErrors.Add(result.RuntimeSettingsIssue);
                }
            }
            else
            {
                if (!result.OpenLogEnabled && !string.IsNullOrEmpty(result.RuntimeSettingsIssue))
                {
                    result.mWarnings.Add(result.RuntimeSettingsIssue);
                }

                // 普通构建保留测试包开日志能力；宏关闭但面板仍残留时明确告警。
                if (!result.OpenLogEnabled && result.mResidualDebugPanels.Count > 0)
                {
                    foreach (DebugPanelSceneFinding finding in result.mResidualDebugPanels)
                    {
                        result.mWarnings.Add(FormatPanelWarning(result.Target, result.TargetGroup, finding));
                    }
                }

                foreach (UnverifiableAssetFinding unverifiable in result.mUnverifiableAssets)
                {
                    result.mWarnings.Add(
                        $"离线预检无法检查资源 \"{unverifiable.AssetPath}\"（原因：{unverifiable.Reason}），请人工复核或以实际 Player 构建结果为准。");
                }
            }
        }

        private static string FormatPanelError(DebugPanelSceneFinding finding)
        {
            string stateText = finding.IsActive ? "激活" : "未激活";
            string kindText = finding.IsPrefabInstance ? "Prefab 实例" : "场景内脚本对象";
            return $"构建场景 \"{finding.ScenePath}\" 中残留运行时调试面板（路径：{finding.ObjectPath}，状态：{stateText}，类型：{kindText}）。修复方式：打开该场景移除残留调试面板组件（可执行 ZM/DebugKit/关闭日志系统，或手动核对移除）并保存场景。";
        }

        private static string FormatPanelWarning(BuildTarget target, BuildTargetGroup targetGroup, DebugPanelSceneFinding finding)
        {
            string stateText = finding.IsActive ? "激活" : "未激活";
            return $"平台 {target}（{targetGroup}）已关闭 {LogEditor.OpenLogSymbol}，但构建场景 \"{finding.ScenePath}\" 中仍存在调试面板组件（路径：{finding.ObjectPath}，状态：{stateText}）。如不需要运行时调试面板，请打开该场景移除并保存。";
        }

        private static OfflineSceneInspectionResult InspectSceneReadOnly(
            string scenePath,
            HashSet<string> panelScriptGuids,
            Dictionary<string, PrefabInspectionState> prefabCache)
        {
            // 若该场景当前已在编辑器中加载，直接只读遍历内存对象（基于真实组件类型，100% 准确）
            Scene loadedScene = SceneManager.GetSceneByPath(scenePath);
            if (loadedScene.IsValid() && loadedScene.isLoaded)
            {
                OfflineSceneInspectionResult liveResult = new OfflineSceneInspectionResult();
                liveResult.Findings.AddRange(InspectLoadedScene(loadedScene, scenePath));
                return liveResult;
            }

            string projectRoot = Path.GetDirectoryName(Application.dataPath) ?? string.Empty;
            string fullScenePath = ResolveUnityAssetFullPath(scenePath, projectRoot);

            return InspectSceneFileOffline(
                scenePath,
                fullScenePath,
                panelScriptGuids,
                guid => ResolvePrefabFullPathFromAssetDatabase(guid, projectRoot),
                prefabCache);
        }

        internal static List<DebugPanelSceneFinding> InspectLoadedScene(Scene scene, string scenePath)
        {
            List<DebugPanelSceneFinding> findings = new List<DebugPanelSceneFinding>();

            // 检测运行时自研面板 ZMDebugViewer 与性能浮层 PerformanceOverlay 在场景中的残留
            GameObject[] roots = scene.GetRootGameObjects();
            for (int r = 0; r < roots.Length; r++)
            {
                ZMDebugViewer[] viewers = roots[r].GetComponentsInChildren<ZMDebugViewer>(true);
                for (int i = 0; i < viewers.Length; i++)
                {
                    GameObject go = viewers[i].gameObject;
                    findings.Add(new DebugPanelSceneFinding(
                        scenePath,
                        LogEditor.GetHierarchyPath(go.transform) + " [ZMDebugViewer]",
                        go.activeInHierarchy,
                        PrefabUtility.IsPartOfPrefabInstance(go)));
                }

                PerformanceOverlay[] overlays = roots[r].GetComponentsInChildren<PerformanceOverlay>(true);
                for (int i = 0; i < overlays.Length; i++)
                {
                    GameObject go = overlays[i].gameObject;
                    findings.Add(new DebugPanelSceneFinding(
                        scenePath,
                        LogEditor.GetHierarchyPath(go.transform) + " [PerformanceOverlay]",
                        go.activeInHierarchy,
                        PrefabUtility.IsPartOfPrefabInstance(go)));
                }

                FrameRateDisplay[] fpsDisplays = roots[r].GetComponentsInChildren<FrameRateDisplay>(true);
                for (int i = 0; i < fpsDisplays.Length; i++)
                {
                    GameObject go = fpsDisplays[i].gameObject;
                    findings.Add(new DebugPanelSceneFinding(
                        scenePath,
                        LogEditor.GetHierarchyPath(go.transform) + " [FrameRateDisplay]",
                        go.activeInHierarchy,
                        PrefabUtility.IsPartOfPrefabInstance(go)));
                }
            }

            return findings;
        }

        internal static string InspectRuntimeSettingsAsset()
        {
            try
            {
                HashSet<string> candidatePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                candidatePaths.Add(ZMDebugKitRuntimeSettings.DefaultAssetPath);

                string[] guids = AssetDatabase.FindAssets("t:ZMDebugKitRuntimeSettings");
                if (guids != null)
                {
                    for (int i = 0; i < guids.Length; i++)
                    {
                        string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                        if (!string.IsNullOrEmpty(path)
                            && path.Replace('\\', '/').IndexOf("/Resources/", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            candidatePaths.Add(path);
                        }
                    }
                }

                string projectRoot = Path.GetDirectoryName(Application.dataPath) ?? string.Empty;
                List<string> issues = new List<string>();

                foreach (string assetPath in candidatePaths)
                {
                    ZMDebugKitRuntimeSettings asset = AssetDatabase.LoadAssetAtPath<ZMDebugKitRuntimeSettings>(assetPath);
                    if (asset == null)
                    {
                        // 文件实际存在于磁盘但无法加载（YAML 损坏/脚本丢失），必须 fail-closed 阻断发布
                        string fullPath = ResolveUnityAssetFullPath(assetPath, projectRoot);
                        if (!string.IsNullOrEmpty(fullPath) && File.Exists(fullPath))
                        {
                            issues.Add($"运行时配置资产 \"{assetPath}\" 存在但无法加载（疑似 YAML 损坏或脚本 GUID 缺失），正式发布前请修复或移除该资产。");
                        }
                        continue;
                    }

                    if (asset.HasReleaseBlockingDebugFlags(out List<string> reasons))
                    {
                        issues.Add($"检测到运行时配置资产 \"{assetPath}\" 仍开启调试选项或固化密钥（{string.Join(", ", reasons)}）。修复方式：在 ZM/DebugKit/调试工具中心 切换并保存正式预设，或移除该配置资产后再发布。");
                    }
                }

                return issues.Count > 0 ? string.Join(" ", issues) : null;
            }
            catch (Exception ex)
            {
                return $"无法检查运行时配置资产（{ex.GetType().Name}: {ex.Message}），正式发布前需确认 Resources 下无调试开关或密钥残留。";
            }
        }

        internal enum PrefabInspectionState
        {
            Clean,
            ContainsDebugPanel,
            Unverifiable
        }

        internal static OfflineSceneInspectionResult InspectSceneFileOffline(
            string sceneDisplayPath,
            string fullScenePath,
            HashSet<string> panelScriptGuids,
            Func<string, string> prefabGuidToFullPath,
            Dictionary<string, PrefabInspectionState> prefabCache = null)
        {
            OfflineSceneInspectionResult result = new OfflineSceneInspectionResult();
            prefabCache = prefabCache ?? new Dictionary<string, PrefabInspectionState>(StringComparer.OrdinalIgnoreCase);

            if (panelScriptGuids == null || panelScriptGuids.Count == 0)
            {
                result.Unverifiable.Add(new UnverifiableAssetFinding(sceneDisplayPath, "无法解析框架调试面板（ZMDebugViewer / PerformanceOverlay）脚本 GUID"));
                return result;
            }

            if (string.IsNullOrWhiteSpace(fullScenePath) || !File.Exists(fullScenePath))
            {
                result.Unverifiable.Add(new UnverifiableAssetFinding(sceneDisplayPath, "场景文件不存在"));
                return result;
            }

            string rawContent;
            try
            {
                rawContent = ReadYamlAssetTextOrReport(fullScenePath, out string readFailureReason);
                if (rawContent == null)
                {
                    result.Unverifiable.Add(new UnverifiableAssetFinding(sceneDisplayPath, readFailureReason));
                    return result;
                }
            }
            catch (Exception ex)
            {
                result.Unverifiable.Add(new UnverifiableAssetFinding(sceneDisplayPath, $"读取场景文件失败（{ex.GetType().Name}）"));
                return result;
            }

            Dictionary<long, ParsedGameObject> gameObjects = new Dictionary<long, ParsedGameObject>();
            Dictionary<long, ParsedTransform> transformsById = new Dictionary<long, ParsedTransform>();
            Dictionary<long, long> transformIdByGameObjectId = new Dictionary<long, long>();
            List<long> panelGameObjectIds = new List<long>();

            MatchCollection headers = DocumentHeaderRegex.Matches(rawContent);
            if (headers.Count == 0)
            {
                result.Unverifiable.Add(new UnverifiableAssetFinding(sceneDisplayPath, "YAML 文件仅包含头部或缺少有效文档块（疑似截断或损坏）"));
                return result;
            }

            for (int i = 0; i < headers.Count; i++)
            {
                Match header = headers[i];
                int start = header.Index + header.Length;
                int end = (i + 1 < headers.Count) ? headers[i + 1].Index : rawContent.Length;
                string block = rawContent.Substring(start, end - start);

                int.TryParse(header.Groups[1].Value, out int classId);
                long.TryParse(header.Groups[2].Value, out long fileId);
                bool isStripped = header.Groups[3].Success;

                if (isStripped && (classId == 114 || classId == 1001))
                {
                    continue;
                }

                if (classId == 1)
                {
                    ParsedGameObject go = new ParsedGameObject();
                    Match nameMatch = GameObjectNameRegex.Match(block);
                    if (nameMatch.Success)
                    {
                        go.Name = nameMatch.Groups[1].Value.Trim();
                    }

                    Match activeMatch = GameObjectActiveRegex.Match(block);
                    if (activeMatch.Success)
                    {
                        go.IsActive = activeMatch.Groups[1].Value != "0";
                    }

                    gameObjects[fileId] = go;
                }
                else if (classId == 4 || classId == 224)
                {
                    ParsedTransform tr = new ParsedTransform();
                    Match goRef = GameObjectRefRegex.Match(block);
                    if (goRef.Success)
                    {
                        long.TryParse(goRef.Groups[1].Value, out tr.GameObjectId);
                    }

                    Match fatherRef = FatherRefRegex.Match(block);
                    if (fatherRef.Success)
                    {
                        long.TryParse(fatherRef.Groups[1].Value, out tr.FatherTransformId);
                    }

                    transformsById[fileId] = tr;
                    if (tr.GameObjectId != 0)
                    {
                        transformIdByGameObjectId[tr.GameObjectId] = fileId;
                    }
                }
                else if (classId == 114)
                {
                    if (!TryExtractFieldGuidStrict(block, ScriptFieldStartRegex, ScriptBlockRegex, requireGuid: false, out string scriptGuid, out string scriptErr))
                    {
                        result.Unverifiable.Add(new UnverifiableAssetFinding(
                            sceneDisplayPath,
                            $"MonoBehaviour(&{fileId}) 的 m_Script 字段异常（{scriptErr}）"));
                        continue;
                    }

                    if (!string.IsNullOrEmpty(scriptGuid)
                        && panelScriptGuids.Contains(scriptGuid))
                    {
                        Match goRef = GameObjectRefRegex.Match(block);
                        if (goRef.Success && long.TryParse(goRef.Groups[1].Value, out long goId) && goId != 0)
                        {
                            panelGameObjectIds.Add(goId);
                        }
                        else
                        {
                            result.Unverifiable.Add(new UnverifiableAssetFinding(
                                sceneDisplayPath,
                                $"检测到调试面板脚本引用（MonoBehaviour &{fileId}），但缺少完整 m_GameObject 绑定"));
                        }
                    }
                }
                else if (classId == 1001)
                {
                    if (IsLegacyPrefabRootHeader(block))
                    {
                        continue;
                    }

                    if (!TryExtractFieldGuidStrict(block, SourcePrefabFieldStartRegex, SourcePrefabBlockRegex, requireGuid: true, out string prefabGuid, out string prefabFieldErr))
                    {
                        result.Unverifiable.Add(new UnverifiableAssetFinding(
                            sceneDisplayPath,
                            $"PrefabInstance(&{fileId}) 缺少完整 m_SourcePrefab GUID（{prefabFieldErr}）"));
                        continue;
                    }

                    PrefabInspectionState prefabState = InspectPrefabGuidRecursive(
                        prefabGuid,
                        panelScriptGuids,
                        prefabGuidToFullPath,
                        prefabCache,
                        new HashSet<string>(StringComparer.OrdinalIgnoreCase),
                        out string unverifiableReason);

                    if (prefabState == PrefabInspectionState.ContainsDebugPanel)
                    {
                        string overrideName = null;
                        bool? overrideActive = null;
                        MatchCollection mods = ModificationEntryRegex.Matches(block);
                        foreach (Match mod in mods)
                        {
                            string prop = mod.Groups[1].Value.Trim();
                            string val = mod.Groups[2].Value.Trim();
                            if (string.Equals(prop, "m_Name", StringComparison.Ordinal) && !string.IsNullOrEmpty(val))
                            {
                                overrideName = val;
                            }
                            else if (string.Equals(prop, "m_IsActive", StringComparison.Ordinal))
                            {
                                overrideActive = val != "0";
                            }
                        }

                        string prefabFullPath = prefabGuidToFullPath?.Invoke(prefabGuid);
                        string defaultName = !string.IsNullOrEmpty(prefabFullPath)
                            ? Path.GetFileNameWithoutExtension(prefabFullPath)
                            : "DebugPanel";
                        string objectName = !string.IsNullOrEmpty(overrideName) ? overrideName : defaultName;
                        bool isActive = overrideActive ?? true;

                        result.Findings.Add(new DebugPanelSceneFinding(sceneDisplayPath, objectName, isActive, isPrefabInstance: true));
                    }
                    else if (prefabState == PrefabInspectionState.Unverifiable)
                    {
                        result.Unverifiable.Add(new UnverifiableAssetFinding(
                            $"{sceneDisplayPath} -> Prefab({prefabGuid})",
                            unverifiableReason ?? "嵌套 Prefab 无法读取或非 YAML 文本格式"));
                    }
                }
            }

            foreach (long goId in panelGameObjectIds)
            {
                string hierarchyPath = BuildYamlHierarchyPath(goId, gameObjects, transformsById, transformIdByGameObjectId, out bool isActiveInHierarchy);
                result.Findings.Add(new DebugPanelSceneFinding(sceneDisplayPath, hierarchyPath, isActiveInHierarchy, isPrefabInstance: false));
            }

            return result;
        }

        private static PrefabInspectionState InspectPrefabGuidRecursive(
            string prefabGuid,
            HashSet<string> panelScriptGuids,
            Func<string, string> prefabGuidToFullPath,
            Dictionary<string, PrefabInspectionState> cache,
            HashSet<string> visiting,
            out string unverifiableReason)
        {
            unverifiableReason = null;
            if (string.IsNullOrEmpty(prefabGuid))
            {
                return PrefabInspectionState.Clean;
            }

            if (cache.TryGetValue(prefabGuid, out PrefabInspectionState cached))
            {
                if (cached == PrefabInspectionState.Unverifiable)
                {
                    unverifiableReason = "关联 Prefab 无法读取或为不支持的二进制格式";
                }
                return cached;
            }

            if (!visiting.Add(prefabGuid))
            {
                return PrefabInspectionState.Clean;
            }

            PrefabInspectionState state = PrefabInspectionState.Clean;
            try
            {
                string fullPath = prefabGuidToFullPath?.Invoke(prefabGuid);
                if (string.IsNullOrEmpty(fullPath))
                {
                    // GUID 对应的资源未找到或非本地 Prefab 资产，保守标记为无法检查
                    unverifiableReason = $"无法定位 GUID 为 {prefabGuid} 的 Prefab 资源路径";
                    state = PrefabInspectionState.Unverifiable;
                }
                else if (!File.Exists(fullPath))
                {
                    unverifiableReason = $"Prefab 文件不存在：{fullPath}";
                    state = PrefabInspectionState.Unverifiable;
                }
                else if (!fullPath.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase))
                {
                    // 模型导入资源（如 .fbx/.obj/.glb 等）产生的 PrefabInstance 不含 MonoBehaviour 序列化数据，跳过 YAML 扫描
                    state = PrefabInspectionState.Clean;
                }
                else
                {
                    string content = ReadYamlAssetTextOrReport(fullPath, out string readFailure);
                    if (content == null)
                    {
                        unverifiableReason = $"{readFailure}（{Path.GetFileName(fullPath)}）";
                        state = PrefabInspectionState.Unverifiable;
                    }
                    else
                    {
                        MatchCollection prefabDocs = DocumentHeaderRegex.Matches(content);
                        if (prefabDocs.Count == 0)
                        {
                            state = PrefabInspectionState.Unverifiable;
                            unverifiableReason = $"Prefab 文件仅含头部或缺少文档块（{Path.GetFileName(fullPath)}）";
                        }
                        else
                        {
                            for (int d = 0; d < prefabDocs.Count; d++)
                            {
                                Match docHeader = prefabDocs[d];
                                int dStart = docHeader.Index + docHeader.Length;
                                int dEnd = (d + 1 < prefabDocs.Count) ? prefabDocs[d + 1].Index : content.Length;
                                string docBlock = content.Substring(dStart, dEnd - dStart);
                                int.TryParse(docHeader.Groups[1].Value, out int docClassId);
                                bool docIsStripped = docHeader.Groups[3].Success;
                                if (docIsStripped && (docClassId == 114 || docClassId == 1001))
                                {
                                    continue;
                                }

                                if (docClassId == 114)
                                {
                                    if (!TryExtractFieldGuidStrict(docBlock, ScriptFieldStartRegex, ScriptBlockRegex, requireGuid: false, out string scriptGuid, out string scriptErr))
                                    {
                                        state = PrefabInspectionState.Unverifiable;
                                        unverifiableReason = $"Prefab 中 m_Script 字段异常（{Path.GetFileName(fullPath)}：{scriptErr}）";
                                        continue;
                                    }

                                    if (!string.IsNullOrEmpty(scriptGuid)
                                        && panelScriptGuids.Contains(scriptGuid))
                                    {
                                        state = PrefabInspectionState.ContainsDebugPanel;
                                        break;
                                    }
                                }
                                else if (docClassId == 1001)
                                {
                                    if (IsLegacyPrefabRootHeader(docBlock))
                                    {
                                        continue;
                                    }

                                    if (!TryExtractFieldGuidStrict(docBlock, SourcePrefabFieldStartRegex, SourcePrefabBlockRegex, requireGuid: true, out string nestedGuid, out string nestedErr))
                                    {
                                        state = PrefabInspectionState.Unverifiable;
                                        unverifiableReason = $"嵌套 Prefab 引用字段截断或损坏（{Path.GetFileName(fullPath)}：{nestedErr}）";
                                        continue;
                                    }

                                    if (string.Equals(nestedGuid, prefabGuid, StringComparison.OrdinalIgnoreCase))
                                    {
                                        continue;
                                    }

                                    PrefabInspectionState childState = InspectPrefabGuidRecursive(
                                        nestedGuid,
                                        panelScriptGuids,
                                        prefabGuidToFullPath,
                                        cache,
                                        visiting,
                                        out string childReason);

                                    if (childState == PrefabInspectionState.ContainsDebugPanel)
                                    {
                                        state = PrefabInspectionState.ContainsDebugPanel;
                                        break;
                                    }

                                    if (childState == PrefabInspectionState.Unverifiable)
                                    {
                                        state = PrefabInspectionState.Unverifiable;
                                        unverifiableReason = childReason;
                                    }
                                }
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                state = PrefabInspectionState.Unverifiable;
                unverifiableReason = $"解析 Prefab 失败（{ex.GetType().Name}）";
            }
            finally
            {
                visiting.Remove(prefabGuid);
            }

            cache[prefabGuid] = state;
            return state;
        }

        /// <summary>
        /// 严格在单个 {...} 字段花括号内提取 32 位 hex GUID，识别截断、缺闭括号、不完整 GUID 及缺必要字段。
        /// </summary>
        private static bool TryExtractFieldGuidStrict(
            string block,
            Regex fieldStartRegex,
            Regex fieldBracesRegex,
            bool requireGuid,
            out string guid,
            out string errorReason)
        {
            guid = null;
            errorReason = null;

            Match startMatch = fieldStartRegex.Match(block);
            if (!startMatch.Success)
            {
                if (requireGuid)
                {
                    errorReason = "缺少必要引用字段";
                    return false;
                }
                return true;
            }

            int fieldStartIndex = startMatch.Groups[1].Index;
            Match braceMatch = fieldBracesRegex.Match(block, fieldStartIndex);
            if (!braceMatch.Success || braceMatch.Index != fieldStartIndex)
            {
                errorReason = "字段引用未闭合或被截断";
                return false;
            }

            string braceContent = braceMatch.Groups[1].Value;
            Match guidMatch = GuidValueRegex.Match(braceContent);
            if (!guidMatch.Success)
            {
                // 对于 m_Script: {fileID: 0}（Missing Script）属于无 GUID，若 requireGuid=true（如 m_SourcePrefab）则不可验证
                if (requireGuid)
                {
                    errorReason = "引用字段缺少 guid 属性";
                    return false;
                }

                if (braceContent.IndexOf("guid:", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    errorReason = "guid 字段为空或被截断";
                    return false;
                }

                return true;
            }

            string rawGuid = guidMatch.Groups[1].Value;
            if (rawGuid.Length != 32)
            {
                errorReason = $"GUID 长度不完整（实际 {rawGuid.Length} 位，应为 32 位十六进制）";
                return false;
            }

            guid = rawGuid;
            return true;
        }

        private static string ReadYamlAssetTextOrReport(string fullPath, out string failureReason)
        {
            failureReason = null;
            byte[] headerBytes = new byte[128];
            int readCount;
            using (FileStream fs = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                readCount = fs.Read(headerBytes, 0, headerBytes.Length);
            }

            if (readCount == 0)
            {
                failureReason = "资源文件为空，无法确认内容";
                return null;
            }

            for (int i = 0; i < readCount; i++)
            {
                if (headerBytes[i] == 0)
                {
                    failureReason = "非文本 YAML 序列化格式（疑似二进制资产），离线扫描无法解析";
                    return null;
                }
            }

            string headerPreview = Encoding.UTF8.GetString(headerBytes, 0, readCount).TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
            if (!headerPreview.StartsWith("%YAML", StringComparison.Ordinal))
            {
                failureReason = "缺少 %YAML 文件头，非支持的 Unity 文本资产格式";
                return null;
            }

            return File.ReadAllText(fullPath, Encoding.UTF8);
        }

        private static bool IsLegacyPrefabRootHeader(string block)
        {
            if (string.IsNullOrEmpty(block) || !LegacyPrefabAssetRegex.IsMatch(block))
            {
                return false;
            }

            Match sourceMatch = SourcePrefabBlockRegex.Match(block);
            return sourceMatch.Success && NullFileIdOnlyRegex.IsMatch(sourceMatch.Groups[1].Value.Trim());
        }

        private static string ResolveUnityAssetFullPath(string assetPath, string projectRoot)
        {
            if (string.IsNullOrWhiteSpace(assetPath))
            {
                return null;
            }

            if (Path.IsPathRooted(assetPath))
            {
                return assetPath;
            }

            if (assetPath.StartsWith("Packages/", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    UnityEditor.PackageManager.PackageInfo pkgInfo = UnityEditor.PackageManager.PackageInfo.FindForAssetPath(assetPath);
                    if (pkgInfo != null && !string.IsNullOrEmpty(pkgInfo.resolvedPath))
                    {
                        string prefix = pkgInfo.assetPath;
                        if (!string.IsNullOrEmpty(prefix) && assetPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                        {
                            string relative = assetPath.Substring(prefix.Length).TrimStart('/', '\\');
                            return string.IsNullOrEmpty(relative)
                                ? pkgInfo.resolvedPath
                                : Path.GetFullPath(Path.Combine(pkgInfo.resolvedPath, relative));
                        }
                    }
                }
                catch
                {
                    // 离线环境回退至项目根目录拼接
                }
            }

            return Path.GetFullPath(Path.Combine(projectRoot, assetPath));
        }

        private static string ResolvePrefabFullPathFromAssetDatabase(string guid, string projectRoot)
        {
            string assetPath = AssetDatabase.GUIDToAssetPath(guid);
            if (string.IsNullOrEmpty(assetPath))
            {
                return null;
            }

            return ResolveUnityAssetFullPath(assetPath, projectRoot);
        }

        private sealed class ParsedGameObject
        {
            public string Name = "GameObject";
            public bool IsActive = true;
        }

        private sealed class ParsedTransform
        {
            public long GameObjectId;
            public long FatherTransformId;
        }

        private static string BuildYamlHierarchyPath(
            long goId,
            Dictionary<long, ParsedGameObject> gameObjects,
            Dictionary<long, ParsedTransform> transformsById,
            Dictionary<long, long> transformIdByGameObjectId,
            out bool isActiveInHierarchy)
        {
            isActiveInHierarchy = true;
            Stack<string> segments = new Stack<string>();
            HashSet<long> visited = new HashSet<long>();

            long currentGoId = goId;
            while (currentGoId != 0 && visited.Add(currentGoId))
            {
                if (gameObjects.TryGetValue(currentGoId, out ParsedGameObject go))
                {
                    segments.Push(string.IsNullOrEmpty(go.Name) ? "DebugPanel" : go.Name);
                    if (!go.IsActive)
                    {
                        isActiveInHierarchy = false;
                    }
                }
                else
                {
                    segments.Push("DebugPanel");
                }

                if (!transformIdByGameObjectId.TryGetValue(currentGoId, out long transformId)
                    || !transformsById.TryGetValue(transformId, out ParsedTransform transform)
                    || transform.FatherTransformId == 0
                    || !transformsById.TryGetValue(transform.FatherTransformId, out ParsedTransform parentTransform))
                {
                    break;
                }

                currentGoId = parentTransform.GameObjectId;
            }

            return segments.Count > 0 ? string.Join("/", segments) : "DebugPanel";
        }

        private static HashSet<string> sCachedPanelScriptGuids;
        private static readonly string[] PanelScriptQueries =
        {
            "ZMDebugViewer t:MonoScript",
            "PerformanceOverlay t:MonoScript",
            "FrameRateDisplay t:MonoScript"
        };

        private static HashSet<string> FindDebugPanelScriptGuids()
        {
            if (sCachedPanelScriptGuids != null && sCachedPanelScriptGuids.Count >= 3)
            {
                return sCachedPanelScriptGuids;
            }

            HashSet<string> guids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int q = 0; q < PanelScriptQueries.Length; q++)
            {
                CollectMatchingPanelScriptGuids(AssetDatabase.FindAssets(PanelScriptQueries[q]), guids);
            }

            // 极端自定义重命名场景兜底：仅当定向检索不足 3 个脚本时再执行全量扫描
            if (guids.Count < 3)
            {
                CollectMatchingPanelScriptGuids(AssetDatabase.FindAssets("t:MonoScript"), guids);
            }

            if (guids.Count >= 3)
            {
                sCachedPanelScriptGuids = guids;
            }

            return guids;
        }

        private static void CollectMatchingPanelScriptGuids(string[] candidateGuids, HashSet<string> targetSet)
        {
            if (candidateGuids == null)
            {
                return;
            }

            for (int i = 0; i < candidateGuids.Length; i++)
            {
                string guid = candidateGuids[i];
                if (string.IsNullOrEmpty(guid) || targetSet.Contains(guid))
                {
                    continue;
                }

                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (string.IsNullOrEmpty(path))
                {
                    continue;
                }

                MonoScript script = AssetDatabase.LoadAssetAtPath<MonoScript>(path);
                if (script != null)
                {
                    Type scriptType = script.GetClass();
                    if (scriptType == typeof(ZMDebugViewer)
                        || scriptType == typeof(PerformanceOverlay)
                        || scriptType == typeof(FrameRateDisplay))
                    {
                        targetSet.Add(guid);
                    }
                }
            }
        }
    }
}
