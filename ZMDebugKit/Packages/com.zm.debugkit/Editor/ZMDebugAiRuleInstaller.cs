using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace ZM.DebugerKit
{
    /// <summary>
    /// UPM 包导入 / 版本升级时的无损 AI 规范与 Skills 自动同步器：
    /// - 首次导入或包版本升级时，自动将包内 AI~/ 下的双 Skills (.agents/skills/zmdebugkit*) 与 AGENTS.md 受管区块无损同步至宿主工程根目录；
    /// - 若宿主已有 AGENTS.md，仅在末尾追加或原地更新受管区块（<!-- ZMDEBUGKIT-AI-RULES:BEGIN/END -->），绝不覆盖宿主原有内容；
    /// - 同版本仅自动执行一次（记录于 ProjectSettings/ZMDebugKitEditorSettings.json），且在 Application.isBatchMode (Jenkins/CI) 与本 SDK 自身开发仓中自动跳过。
    /// </summary>
    [InitializeOnLoad]
    public static class ZMDebugAiRuleInstaller
    {
        public const string ManagedBeginMarker = "<!-- ZMDEBUGKIT-AI-RULES:BEGIN -->";
        public const string ManagedEndMarker = "<!-- ZMDEBUGKIT-AI-RULES:END -->";
        private const string DefaultCreatedHeader = "# Project AI Coding Rules (`AGENTS.md`)";
        private const string FallbackPackageVersion = "1.6.0";
        private const string InstallerScriptGuid = "9c4e72a1d85b46f0a31e8c72b904df61";
        private static readonly Regex VersionRegex = new Regex("\"version\"\\s*:\\s*\"([^\"]+)\"", RegexOptions.Compiled);
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        private static bool sStartupPollPending;

        static ZMDebugAiRuleInstaller()
        {
            ScheduleAutoSyncPoll();
            UnityEditor.PackageManager.Events.registeredPackages -= OnPackagesRegistered;
            UnityEditor.PackageManager.Events.registeredPackages += OnPackagesRegistered;
        }

        private static void OnPackagesRegistered(UnityEditor.PackageManager.PackageRegistrationEventArgs args)
        {
            ScheduleAutoSyncPoll();
        }

        private static void ScheduleAutoSyncPoll()
        {
            if (Application.isBatchMode || sStartupPollPending)
            {
                return;
            }

            sStartupPollPending = true;
            EditorApplication.update -= PollStartupAutoSync;
            EditorApplication.update += PollStartupAutoSync;
        }

        private static void PollStartupAutoSync()
        {
            if (Application.isBatchMode)
            {
                sStartupPollPending = false;
                EditorApplication.update -= PollStartupAutoSync;
                return;
            }

            // 等待脚本编译或 AssetDatabase 导入完成后再执行，避免首次启动早期包路径尚未就绪被直接跳过
            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                return;
            }

            sStartupPollPending = false;
            EditorApplication.update -= PollStartupAutoSync;

            try
            {
                TryAutoSyncOnStartup();
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[ZMDebugKit] 自动同步 AI 规范时跳过异常：{ex.Message}");
            }
        }

        private static void TryAutoSyncOnStartup()
        {
            if (Application.isBatchMode)
            {
                return;
            }

            string unityProjectRoot = GetUnityProjectRoot();
            if (string.IsNullOrEmpty(unityProjectRoot) || IsSelfSdkDevelopmentRepository(unityProjectRoot))
            {
                return;
            }

            ZMDebugKitEditorSettings settings = ZMDebugKitEditorSettings.LoadOrDefault();
            if (!settings.autoSyncAiRulesOnImport)
            {
                return;
            }

            string pkgRoot = ResolvePackageRootDirectory();
            if (string.IsNullOrEmpty(pkgRoot))
            {
                return;
            }

            string aiBundleDir = Path.Combine(pkgRoot, "AI~");
            if (!Directory.Exists(aiBundleDir))
            {
                return;
            }

            string syncFingerprint = BuildPackageSyncFingerprint(pkgRoot);
            if (string.Equals(settings.lastSyncedAiRulesVersion, syncFingerprint, StringComparison.Ordinal))
            {
                return;
            }

            string targetWorkspace = ResolveTargetWorkspaceRoot(unityProjectRoot);
            if (SyncAiAssetsToWorkspace(targetWorkspace, pkgRoot, out _))
            {
                settings.lastSyncedAiRulesVersion = syncFingerprint;
                settings.Save();
                Debug.Log($"[ZMDebugKit] 已自动将 AI 编程规范 (AGENTS.md) 与双 Skills 无损同步至工程根目录：{targetWorkspace}（可在 ZM/DebugKit/调试工具中心 管理或关闭自动同步）。");
            }
        }

        /// <summary>
        /// 立即将包内 AI 规范与双 Skills 无损同步到当前工程根目录。
        /// </summary>
        public static bool SyncToCurrentProject(out string message)
        {
            string unityProjectRoot = GetUnityProjectRoot();
            if (string.IsNullOrEmpty(unityProjectRoot))
            {
                message = "无法解析当前 Unity 工程根目录。";
                return false;
            }

            if (IsSelfSdkDevelopmentRepository(unityProjectRoot))
            {
                message = "当前为 ZMDebugKit SDK 自身开发仓库，根目录已维护源版 AGENTS.md 与 .agents/skills/，无需重复覆盖。";
                return true;
            }

            string pkgRoot = ResolvePackageRootDirectory();
            if (string.IsNullOrEmpty(pkgRoot))
            {
                message = "未定位到 com.zm.debugkit 包目录（请检查包安装状态）。";
                return false;
            }

            string targetWorkspace = ResolveTargetWorkspaceRoot(unityProjectRoot);
            bool ok = SyncAiAssetsToWorkspace(targetWorkspace, pkgRoot, out message);
            if (ok)
            {
                ZMDebugKitEditorSettings settings = ZMDebugKitEditorSettings.LoadOrDefault();
                settings.lastSyncedAiRulesVersion = BuildPackageSyncFingerprint(pkgRoot);
                settings.Save();
            }
            return ok;
        }

        /// <summary>
        /// 从当前工程根目录无损移除 ZMDebugKit 注入的 AI 规范区块与专属 Skills（绝不误删宿主自有规则与其他 Skills）。
        /// </summary>
        public static bool RemoveFromCurrentProject(out string message)
        {
            string unityProjectRoot = GetUnityProjectRoot();
            if (string.IsNullOrEmpty(unityProjectRoot))
            {
                message = "无法解析当前 Unity 工程根目录。";
                return false;
            }

            if (IsSelfSdkDevelopmentRepository(unityProjectRoot))
            {
                message = "当前为 ZMDebugKit SDK 自身开发仓库，已跳过移除源仓库的 AGENTS.md 与 Skills。";
                return false;
            }

            string targetWorkspace = ResolveTargetWorkspaceRoot(unityProjectRoot);
            return RemoveAiAssetsFromWorkspace(targetWorkspace, out message);
        }

        internal static bool HasInjectedAiAssetsInCurrentProject(out string targetWorkspace)
        {
            string unityProjectRoot = GetUnityProjectRoot();
            targetWorkspace = ResolveTargetWorkspaceRoot(unityProjectRoot);
            if (string.IsNullOrEmpty(targetWorkspace))
            {
                return false;
            }

            string skillPath = Path.Combine(targetWorkspace, ".agents", "skills", "zmdebugkit", "SKILL.md");
            if (File.Exists(skillPath))
            {
                return true;
            }

            string agentsPath = Path.Combine(targetWorkspace, "AGENTS.md");
            if (File.Exists(agentsPath))
            {
                try
                {
                    string text = File.ReadAllText(agentsPath, Encoding.UTF8);
                    return text.IndexOf(ManagedBeginMarker, StringComparison.Ordinal) >= 0
                        || IsSelfSdkDevelopmentRepository(unityProjectRoot);
                }
                catch
                {
                    return false;
                }
            }

            return false;
        }

        internal static bool SyncAiAssetsToWorkspace(string workspaceRoot, string packageRoot, out string message)
        {
            if (string.IsNullOrWhiteSpace(workspaceRoot) || string.IsNullOrWhiteSpace(packageRoot))
            {
                message = "工作区路径或包路径为空。";
                return false;
            }

            string aiRoot = Path.Combine(packageRoot, "AI~");
            string hostAgentsTemplatePath = Path.Combine(aiRoot, "HOST_AGENTS_SECTION.md");
            string skillsSrcDir = Path.Combine(aiRoot, "skills");
            if (!File.Exists(hostAgentsTemplatePath) || !Directory.Exists(skillsSrcDir))
            {
                message = $"包内缺少 AI~ 模板资产：{aiRoot}";
                return false;
            }

            try
            {
                Directory.CreateDirectory(workspaceRoot);

                // 1. 同步专属命名空间 Skills (.agents/skills/zmdebugkit 与 .agents/skills/zmdebugkit-log-diagnose)
                string targetSkillsRoot = Path.Combine(workspaceRoot, ".agents", "skills");
                CopyDirectoryFiltered(
                    Path.Combine(skillsSrcDir, "zmdebugkit"),
                    Path.Combine(targetSkillsRoot, "zmdebugkit"));
                CopyDirectoryFiltered(
                    Path.Combine(skillsSrcDir, "zmdebugkit-log-diagnose"),
                    Path.Combine(targetSkillsRoot, "zmdebugkit-log-diagnose"));

                string usageGuideSrc = Path.Combine(aiRoot, "AI_USAGE_GUIDE.md");
                if (File.Exists(usageGuideSrc))
                {
                    WriteFileIfChanged(
                        Path.Combine(targetSkillsRoot, "zmdebugkit", "AI_USAGE_GUIDE.md"),
                        File.ReadAllText(usageGuideSrc, Encoding.UTF8));
                }

                // 2. 无损合并 AGENTS.md 受管区块
                string sectionBody = File.ReadAllText(hostAgentsTemplatePath, Encoding.UTF8);
                string agentsPath = Path.Combine(workspaceRoot, "AGENTS.md");
                string existingAgents = File.Exists(agentsPath) ? File.ReadAllText(agentsPath, Encoding.UTF8) : null;
                string mergedAgents = MergeAgentsMarkdown(existingAgents, sectionBody);
                WriteFileIfChanged(agentsPath, mergedAgents);

                message = $"已无损同步 AGENTS.md 与 .agents/skills/zmdebugkit* 至：{workspaceRoot}";
                return true;
            }
            catch (Exception ex)
            {
                message = $"同步 AI 规范失败：{ex.GetType().Name}: {ex.Message}";
                return false;
            }
        }

        internal static bool RemoveAiAssetsFromWorkspace(string workspaceRoot, out string message)
        {
            if (string.IsNullOrWhiteSpace(workspaceRoot) || !Directory.Exists(workspaceRoot))
            {
                message = "目标工作区目录不存在。";
                return false;
            }

            try
            {
                string skillsRoot = Path.Combine(workspaceRoot, ".agents", "skills");
                string skillA = Path.Combine(skillsRoot, "zmdebugkit");
                string skillB = Path.Combine(skillsRoot, "zmdebugkit-log-diagnose");
                if (Directory.Exists(skillA)) Directory.Delete(skillA, recursive: true);
                if (Directory.Exists(skillB)) Directory.Delete(skillB, recursive: true);

                TryDeleteDirectoryIfEmpty(skillsRoot);
                TryDeleteDirectoryIfEmpty(Path.Combine(workspaceRoot, ".agents"));

                string agentsPath = Path.Combine(workspaceRoot, "AGENTS.md");
                if (File.Exists(agentsPath))
                {
                    string existing = File.ReadAllText(agentsPath, Encoding.UTF8);
                    string stripped = StripManagedAgentsMarkdown(existing, out bool shouldDeleteFile);
                    if (shouldDeleteFile)
                    {
                        File.Delete(agentsPath);
                    }
                    else if (!string.Equals(existing, stripped, StringComparison.Ordinal))
                    {
                        File.WriteAllText(agentsPath, stripped, Utf8NoBom);
                    }
                }

                message = $"已从 {workspaceRoot} 移除 ZMDebugKit 注入的 AI 规范区块与专属 Skills（宿主原有规则已完整保留）。";
                return true;
            }
            catch (Exception ex)
            {
                message = $"移除 AI 规范失败：{ex.GetType().Name}: {ex.Message}";
                return false;
            }
        }

        internal static string MergeAgentsMarkdown(string existingContent, string managedSectionBody)
        {
            string cleanSection = NormalizeLineEndings(managedSectionBody ?? string.Empty).Trim();
            string managedBlock =
                ManagedBeginMarker + "\n" +
                "## ZMDebugKit Unity Logging & Diagnostics Rules\n\n" +
                cleanSection + "\n" +
                ManagedEndMarker;

            if (string.IsNullOrWhiteSpace(existingContent))
            {
                return DefaultCreatedHeader + "\n\n" + managedBlock + "\n";
            }

            string normalizedExisting = NormalizeLineEndings(existingContent);
            int beginIdx = normalizedExisting.IndexOf(ManagedBeginMarker, StringComparison.Ordinal);
            int endIdx = beginIdx >= 0
                ? normalizedExisting.IndexOf(ManagedEndMarker, beginIdx + ManagedBeginMarker.Length, StringComparison.Ordinal)
                : -1;

            if (beginIdx >= 0 && endIdx > beginIdx)
            {
                string prefix = normalizedExisting.Substring(0, beginIdx);
                string suffix = normalizedExisting.Substring(endIdx + ManagedEndMarker.Length);
                return prefix + managedBlock + suffix;
            }

            string trimmedEnd = normalizedExisting.TrimEnd('\r', '\n');
            return trimmedEnd + "\n\n" + managedBlock + "\n";
        }

        internal static string StripManagedAgentsMarkdown(string existingContent, out bool shouldDeleteFile)
        {
            if (string.IsNullOrWhiteSpace(existingContent))
            {
                shouldDeleteFile = true;
                return string.Empty;
            }

            string normalized = NormalizeLineEndings(existingContent);
            int beginIdx = normalized.IndexOf(ManagedBeginMarker, StringComparison.Ordinal);
            int endIdx = beginIdx >= 0
                ? normalized.IndexOf(ManagedEndMarker, beginIdx + ManagedBeginMarker.Length, StringComparison.Ordinal)
                : -1;

            if (beginIdx < 0 || endIdx <= beginIdx)
            {
                shouldDeleteFile = false;
                return existingContent;
            }

            string prefix = normalized.Substring(0, beginIdx).TrimEnd('\r', '\n');
            string suffix = normalized.Substring(endIdx + ManagedEndMarker.Length).TrimStart('\r', '\n');
            string combined = string.IsNullOrEmpty(prefix)
                ? suffix
                : (string.IsNullOrEmpty(suffix) ? prefix : (prefix + "\n\n" + suffix));

            string trimmed = combined.Trim();
            if (string.IsNullOrEmpty(trimmed) || string.Equals(trimmed, DefaultCreatedHeader, StringComparison.Ordinal))
            {
                shouldDeleteFile = true;
                return string.Empty;
            }

            shouldDeleteFile = false;
            return combined.TrimEnd('\r', '\n') + "\n";
        }

        internal static string ResolveTargetWorkspaceRoot(string unityProjectRoot)
        {
            // 始终直接写入当前宿主 Unity 工程根目录（与 Assets / Packages / ProjectSettings 同级），
            // 避免因父级系统目录存在 .git 或全局 .agents 目录而误写入父目录导致工程根看不到文件。
            return string.IsNullOrWhiteSpace(unityProjectRoot) ? string.Empty : Path.GetFullPath(unityProjectRoot);
        }

        internal static bool IsSelfSdkDevelopmentRepository(string unityProjectRoot)
        {
            if (string.IsNullOrWhiteSpace(unityProjectRoot))
            {
                return false;
            }

            try
            {
                DirectoryInfo parent = Directory.GetParent(Path.GetFullPath(unityProjectRoot));
                if (parent == null)
                {
                    return false;
                }

                return File.Exists(Path.Combine(parent.FullName, "scripts", "sync_upm_branch.ps1"))
                    && File.Exists(Path.Combine(unityProjectRoot, "Packages", "com.zm.debugkit", "package.json"));
            }
            catch
            {
                return false;
            }
        }

        private static string GetUnityProjectRoot()
        {
            string dataPath = Application.dataPath;
            if (string.IsNullOrWhiteSpace(dataPath))
            {
                return string.Empty;
            }

            string parent = Path.GetDirectoryName(dataPath);
            return string.IsNullOrEmpty(parent) ? string.Empty : Path.GetFullPath(parent);
        }

        private static string BuildPackageSyncFingerprint(string packageRoot)
        {
            string ver = ReadPackageVersion(packageRoot);
            string dirName = string.IsNullOrEmpty(packageRoot)
                ? string.Empty
                : Path.GetFileName(packageRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            return string.IsNullOrEmpty(dirName) ? ver : (ver + ":" + dirName);
        }

        private static string ResolvePackageRootDirectory([CallerFilePath] string callerFilePath = null)
        {
            // 1. 优先通过编译期源文件物理路径定位（Library/PackageCache/com.zm.debugkit@<hash>/Editor/ZMDebugAiRuleInstaller.cs）
            // 零异步依赖，即使在 Unity 启动首帧 PackageManager 尚未完成注册时也能 100% 精准命中
            if (!string.IsNullOrWhiteSpace(callerFilePath))
            {
                try
                {
                    string fullScript = Path.GetFullPath(callerFilePath);
                    DirectoryInfo editorDir = Directory.GetParent(fullScript);
                    DirectoryInfo pkgDir = editorDir != null ? editorDir.Parent : null;
                    if (pkgDir != null && Directory.Exists(Path.Combine(pkgDir.FullName, "AI~")))
                    {
                        return pkgDir.FullName;
                    }
                }
                catch
                {
                    // 继续回退其他定位策略
                }
            }

            // 2. 通过自身脚本 GUID 定位
            try
            {
                string assetPath = AssetDatabase.GUIDToAssetPath(InstallerScriptGuid);
                if (!string.IsNullOrEmpty(assetPath))
                {
                    string fullByAsset = Path.GetFullPath(assetPath);
                    DirectoryInfo editorDir = Directory.GetParent(fullByAsset);
                    DirectoryInfo pkgDir = editorDir != null ? editorDir.Parent : null;
                    if (pkgDir != null && Directory.Exists(Path.Combine(pkgDir.FullName, "AI~")))
                    {
                        return pkgDir.FullName;
                    }
                }
            }
            catch
            {
                // 继续回退
            }

            // 3. 通过 PackageInfo 定位
            try
            {
                UnityEditor.PackageManager.PackageInfo info =
                    UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(ZMDebugAiRuleInstaller).Assembly);
                if (info != null
                    && !string.IsNullOrEmpty(info.resolvedPath)
                    && Directory.Exists(Path.Combine(info.resolvedPath, "AI~")))
                {
                    return info.resolvedPath;
                }
            }
            catch
            {
                // 离线单测或旧版环境回退路径扫描
            }

            // 4. 扫描工程内 Packages/ 与 Library/PackageCache/
            string unityRoot = GetUnityProjectRoot();
            if (!string.IsNullOrEmpty(unityRoot))
            {
                string embedded = Path.Combine(unityRoot, "Packages", "com.zm.debugkit");
                if (Directory.Exists(Path.Combine(embedded, "AI~")))
                {
                    return embedded;
                }

                string packageCacheDir = Path.Combine(unityRoot, "Library", "PackageCache");
                if (Directory.Exists(packageCacheDir))
                {
                    string[] dirs = Directory.GetDirectories(packageCacheDir, "com.zm.debugkit*");
                    for (int i = 0; i < dirs.Length; i++)
                    {
                        if (Directory.Exists(Path.Combine(dirs[i], "AI~")))
                        {
                            return dirs[i];
                        }
                    }
                }
            }

            return null;
        }

        private static string ReadPackageVersion(string packageRoot)
        {
            try
            {
                string manifestPath = Path.Combine(packageRoot, "package.json");
                if (File.Exists(manifestPath))
                {
                    string json = File.ReadAllText(manifestPath, Encoding.UTF8);
                    Match m = VersionRegex.Match(json);
                    if (m.Success && !string.IsNullOrWhiteSpace(m.Groups[1].Value))
                    {
                        return m.Groups[1].Value.Trim();
                    }
                }
            }
            catch
            {
                // 回退默认版本字符串
            }

            return FallbackPackageVersion;
        }

        private static void CopyDirectoryFiltered(string srcDir, string dstDir)
        {
            if (!Directory.Exists(srcDir))
            {
                return;
            }

            Directory.CreateDirectory(dstDir);
            string[] files = Directory.GetFiles(srcDir);
            for (int i = 0; i < files.Length; i++)
            {
                string file = files[i];
                string name = Path.GetFileName(file);
                if (string.IsNullOrEmpty(name) || name.EndsWith(".meta", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string content = File.ReadAllText(file, Encoding.UTF8);
                WriteFileIfChanged(Path.Combine(dstDir, name), NormalizeLineEndings(content));
            }

            string[] subDirs = Directory.GetDirectories(srcDir);
            for (int i = 0; i < subDirs.Length; i++)
            {
                string subName = Path.GetFileName(subDirs[i]);
                if (!string.IsNullOrEmpty(subName))
                {
                    CopyDirectoryFiltered(subDirs[i], Path.Combine(dstDir, subName));
                }
            }
        }

        private static void WriteFileIfChanged(string fullPath, string content)
        {
            string dir = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            if (File.Exists(fullPath))
            {
                string current = File.ReadAllText(fullPath, Encoding.UTF8);
                if (string.Equals(NormalizeLineEndings(current), NormalizeLineEndings(content), StringComparison.Ordinal))
                {
                    return;
                }
            }

            File.WriteAllText(fullPath, content, Utf8NoBom);
        }

        private static void TryDeleteDirectoryIfEmpty(string dirPath)
        {
            if (!Directory.Exists(dirPath))
            {
                return;
            }

            if (Directory.GetFiles(dirPath).Length == 0 && Directory.GetDirectories(dirPath).Length == 0)
            {
                Directory.Delete(dirPath, recursive: false);
            }
        }

        private static string NormalizeLineEndings(string input)
        {
            return string.IsNullOrEmpty(input) ? string.Empty : input.Replace("\r\n", "\n").Replace('\r', '\n');
        }
    }
}
