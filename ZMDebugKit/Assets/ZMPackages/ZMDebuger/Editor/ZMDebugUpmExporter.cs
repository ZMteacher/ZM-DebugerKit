using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace ZM.DebugerKit
{
    /// <summary>
    /// Unity Package Manager (UPM) 一键校验与标准 .tgz 离线安装包导出工具。
    /// 导出的 .tgz 采用标准 npm/UPM 根前缀 package/，可直接在任意 Unity 工程中通过
    /// Package Manager -> + -> Add package from tarball... 离线安装。
    /// </summary>
    public static class ZMDebugUpmExporter
    {
        public const string PackageName = "com.zm.debugkit";
        private static readonly Regex NameRegex = new Regex("\"name\"\\s*:\\s*\"([^\"]+)\"", RegexOptions.Compiled);
        private static readonly Regex VersionRegex = new Regex("\"version\"\\s*:\\s*\"([^\"]+)\"", RegexOptions.Compiled);
        private static readonly Regex GuidRegex = new Regex("^guid:\\s*([0-9a-fA-F]+)", RegexOptions.Multiline | RegexOptions.Compiled);

        [MenuItem("ZMLog/导出 UPM 安装包 (.tgz)", priority = 90)]
        public static void ExportUpmTarballMenu()
        {
            ExportUpmTarballInternal(interactive: true, out _);
        }

        /// <summary>
        /// 供 CI / 命令行批处理调用：
        /// Unity.exe -batchmode -quit -projectPath ... -executeMethod ZM.DebugerKit.ZMDebugUpmExporter.ExportUpmTarballBatch
        /// </summary>
        public static void ExportUpmTarballBatch()
        {
            bool ok = ExportUpmTarballInternal(interactive: false, out _);
            EditorApplication.Exit(ok ? 0 : 1);
        }

        internal static bool ExportUpmTarballInternal(bool interactive, out string outputTgzPath)
        {
            outputTgzPath = null;
            string stagingRoot = null;
            try
            {
                string pkgRoot = ResolvePackageDirectory();
                if (string.IsNullOrEmpty(pkgRoot))
                {
                    string err = "未找到包含 com.zm.debugkit 的 package.json 目录。";
                    Debug.LogError("[ZMDebugKit] " + err);
                    if (interactive) EditorUtility.DisplayDialog("ZMDebugKit · UPM 导出失败", err, "确定");
                    return false;
                }

                string manifestJson = File.ReadAllText(Path.Combine(pkgRoot, "package.json"));
                string pkgName = ExtractJsonString(manifestJson, NameRegex) ?? PackageName;
                string pkgVersion = ExtractJsonString(manifestJson, VersionRegex) ?? "1.0.0";

                if (!ValidatePackageIntegrity(pkgRoot, out List<string> issues))
                {
                    string summary = "UPM 打包前完整性校验未通过：\n- " + string.Join("\n- ", issues);
                    Debug.LogError("[ZMDebugKit] " + summary);
                    if (interactive) EditorUtility.DisplayDialog("ZMDebugKit · UPM 校验失败", summary, "确定");
                    return false;
                }

                string projectRoot = Directory.GetParent(Application.dataPath).FullName;
                string outDir = Path.Combine(projectRoot, "Builds");
                Directory.CreateDirectory(outDir);
                string fileName = $"{pkgName}-{pkgVersion}.tgz";
                outputTgzPath = Path.Combine(outDir, fileName);
                if (File.Exists(outputTgzPath))
                {
                    File.Delete(outputTgzPath);
                }

                stagingRoot = Path.Combine(Path.GetTempPath(), "zmdebugkit_upm_" + Guid.NewGuid().ToString("N").Substring(0, 8));
                string stagePackageDir = Path.Combine(stagingRoot, "package");
                CopyPackageTree(pkgRoot, stagePackageDir);

                if (!RunTarCreateGzip(stagingRoot, outputTgzPath, out string tarError))
                {
                    string err = "调用系统 tar 打包 .tgz 失败：" + tarError;
                    Debug.LogError("[ZMDebugKit] " + err);
                    if (interactive) EditorUtility.DisplayDialog("ZMDebugKit · UPM 导出失败", err, "确定");
                    return false;
                }

                long sizeBytes = new FileInfo(outputTgzPath).Length;
                string okMsg = $"UPM 安装包导出成功！\n包名：{pkgName}@{pkgVersion}\n路径：{outputTgzPath}\n大小：{sizeBytes / 1024.0:F1} KiB\n\n可在任意 Unity 工程中通过 Package Manager -> + -> Add package from tarball... 安装。";
                Debug.Log("[ZMDebugKit] " + okMsg);
                if (interactive)
                {
                    EditorUtility.RevealInFinder(outputTgzPath);
                    EditorUtility.DisplayDialog("ZMDebugKit · UPM 导出成功", okMsg, "太棒了");
                }
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                if (interactive) EditorUtility.DisplayDialog("ZMDebugKit · UPM 导出异常", $"{ex.GetType().Name}: {ex.Message}", "确定");
                return false;
            }
            finally
            {
                if (!string.IsNullOrEmpty(stagingRoot) && Directory.Exists(stagingRoot))
                {
                    try { Directory.Delete(stagingRoot, recursive: true); } catch { }
                }
            }
        }

        internal static bool ValidatePackageIntegrity(string pkgRoot, out List<string> issues)
        {
            issues = new List<string>();
            if (string.IsNullOrEmpty(pkgRoot) || !Directory.Exists(pkgRoot))
            {
                issues.Add("包根目录不存在");
                return false;
            }

            string[] requiredFiles = { "package.json", "README.md", "CHANGELOG.md", "LICENSE.md", "Runtime/ZM.DebugerKit.asmdef", "Editor/ZM.DebugerKit.Editor.asmdef" };
            for (int i = 0; i < requiredFiles.Length; i++)
            {
                string full = Path.Combine(pkgRoot, requiredFiles[i]);
                if (!File.Exists(full))
                {
                    issues.Add("缺少必需文件: " + requiredFiles[i]);
                }
            }

            HashSet<string> seenGuids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            ValidateDirectoryMetaRecursive(pkgRoot, pkgRoot, inHiddenTildeSubtree: false, seenGuids, issues);
            return issues.Count == 0;
        }

        private static void ValidateDirectoryMetaRecursive(string root, string dir, bool inHiddenTildeSubtree, HashSet<string> seenGuids, List<string> issues)
        {
            foreach (string file in Directory.GetFiles(dir))
            {
                string name = Path.GetFileName(file);
                if (IsIgnoredPackEntry(name)) continue;

                if (name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                {
                    issues.Add("检测到第三方托管 DLL（违反零 DLL 约束）: " + MakeRelative(root, file));
                }

                if (name.EndsWith(".meta", StringComparison.OrdinalIgnoreCase))
                {
                    if (!inHiddenTildeSubtree)
                    {
                        Match m = GuidRegex.Match(File.ReadAllText(file));
                        if (m.Success)
                        {
                            string g = m.Groups[1].Value;
                            if (!seenGuids.Add(g))
                            {
                                issues.Add($"检测到重复 GUID ({g}): {MakeRelative(root, file)}");
                            }
                        }
                    }
                    continue;
                }

                if (!inHiddenTildeSubtree && !File.Exists(file + ".meta"))
                {
                    issues.Add("缺少 .meta 文件: " + MakeRelative(root, file));
                }
            }

            foreach (string subDir in Directory.GetDirectories(dir))
            {
                string name = Path.GetFileName(subDir);
                if (IsIgnoredPackEntry(name)) continue;

                bool isHidden = inHiddenTildeSubtree || name.EndsWith("~", StringComparison.Ordinal);
                if (!isHidden && !File.Exists(subDir + ".meta"))
                {
                    issues.Add("缺少目录 .meta 文件: " + MakeRelative(root, subDir));
                }

                ValidateDirectoryMetaRecursive(root, subDir, isHidden, seenGuids, issues);
            }
        }

        private static void CopyPackageTree(string srcDir, string dstDir)
        {
            Directory.CreateDirectory(dstDir);
            foreach (string file in Directory.GetFiles(srcDir))
            {
                string name = Path.GetFileName(file);
                if (IsIgnoredPackEntry(name)) continue;
                File.Copy(file, Path.Combine(dstDir, name), overwrite: true);
            }

            foreach (string subDir in Directory.GetDirectories(srcDir))
            {
                string name = Path.GetFileName(subDir);
                if (IsIgnoredPackEntry(name)) continue;
                CopyPackageTree(subDir, Path.Combine(dstDir, name));
            }
        }

        private static bool RunTarCreateGzip(string stagingRoot, string outputTgzPath, out string error)
        {
            error = string.Empty;
            string stagedTgzPath = Path.Combine(stagingRoot, "package.tgz");
            if (File.Exists(stagedTgzPath))
            {
                File.Delete(stagedTgzPath);
            }

            // 在 stagingRoot 工作目录下使用纯 ASCII 相对文件名调用 tar，避免 Git-for-Windows GNU tar 将 "D:\..." 盘符冒号误判为远程主机或非 ASCII 路径失败
            ProcessStartInfo psi = new ProcessStartInfo
            {
                FileName = "tar",
                WorkingDirectory = stagingRoot,
                Arguments = "-czf package.tgz package",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true
            };

            using (Process proc = Process.Start(psi))
            {
                if (proc == null)
                {
                    error = "无法启动 tar 进程";
                    return false;
                }

                string stderr = proc.StandardError.ReadToEnd();
                proc.WaitForExit();
                if (proc.ExitCode != 0 || !File.Exists(stagedTgzPath))
                {
                    error = $"exit={proc.ExitCode}, stderr={stderr}";
                    return false;
                }
            }

            string outDir = Path.GetDirectoryName(outputTgzPath);
            if (!string.IsNullOrEmpty(outDir))
            {
                Directory.CreateDirectory(outDir);
            }
            if (File.Exists(outputTgzPath))
            {
                File.Delete(outputTgzPath);
            }
            File.Move(stagedTgzPath, outputTgzPath);
            return true;
        }

        private static string ResolvePackageDirectory()
        {
            string direct = Path.GetFullPath(Path.Combine(Application.dataPath, "ZMPackages", "ZMDebuger"));
            if (File.Exists(Path.Combine(direct, "package.json")))
            {
                return direct;
            }

            string embedded = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Packages", PackageName));
            if (File.Exists(Path.Combine(embedded, "package.json")))
            {
                return embedded;
            }

            try
            {
                string[] guids = AssetDatabase.FindAssets("ZM.DebugerKit t:AssemblyDefinitionAsset");
                for (int i = 0; i < guids.Length; i++)
                {
                    string assetPath = AssetDatabase.GUIDToAssetPath(guids[i]);
                    if (!string.IsNullOrEmpty(assetPath) && assetPath.EndsWith("/Runtime/ZM.DebugerKit.asmdef", StringComparison.OrdinalIgnoreCase))
                    {
                        if (assetPath.StartsWith("Packages/", StringComparison.OrdinalIgnoreCase))
                        {
                            UnityEditor.PackageManager.PackageInfo pkgInfo = UnityEditor.PackageManager.PackageInfo.FindForAssetPath(assetPath);
                            if (pkgInfo != null
                                && !string.IsNullOrEmpty(pkgInfo.resolvedPath)
                                && File.Exists(Path.Combine(pkgInfo.resolvedPath, "package.json")))
                            {
                                return pkgInfo.resolvedPath;
                            }
                        }

                        string fullAsmdef = Path.GetFullPath(assetPath);
                        string candidateRoot = Directory.GetParent(Directory.GetParent(fullAsmdef).FullName).FullName;
                        if (File.Exists(Path.Combine(candidateRoot, "package.json")))
                        {
                            return candidateRoot;
                        }
                    }
                }
            }
            catch
            {
                // 忽略离线环境
            }

            return null;
        }

        private static bool IsIgnoredPackEntry(string name)
        {
            return string.IsNullOrEmpty(name)
                || name.StartsWith(".", StringComparison.Ordinal)
                || string.Equals(name, "Thumbs.db", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "desktop.ini", StringComparison.OrdinalIgnoreCase);
        }

        private static string ExtractJsonString(string json, Regex regex)
        {
            Match m = regex.Match(json ?? string.Empty);
            return m.Success ? m.Groups[1].Value.Trim() : null;
        }

        private static string MakeRelative(string root, string full)
        {
            string normRoot = root.TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
            return full.StartsWith(normRoot, StringComparison.OrdinalIgnoreCase)
                ? full.Substring(normRoot.Length).Replace('\\', '/')
                : full;
        }
    }
}
