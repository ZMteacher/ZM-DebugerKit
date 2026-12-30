/*------------------------------------------------------------------
*
* Title: 毕业级日志系统
*
* Description: 支持本地文件写入、自定义颜色日志、FPS实时显示、手机日志运行时查看、日志代码编译剔除、ProtoBuff转Json、日志重定向
*
* Author: https://github.com/ZMteacher/ZMDebugKit-Unity 铸梦
*
* Date: 2023.8.13
*
* Modify:
-------------------------------------------------------------------*/
using System;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.Callbacks;
using UnityEditorInternal;
using UnityEngine;

namespace ZM.DebugerKit
{
    /// <summary>
    /// Unity Log 重定向：在编辑器 Console 中双击 ZMDebuger 日志时跳过封装层，定位到业务代码行。
    /// </summary>
    public class LogRedirection
    {
        private const int MaxRegexMatch = 32;
        private static readonly Regex StackFrameRegex = new Regex(@"\(at\s+(.+?):(\d+)\)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly string[] WrapperRelativeSuffixes = new[]
        {
            "Runtime/LogSystem/Debuger.cs",
            "Runtime/LogSystem/Debuger.LogApi.cs",
            "Runtime/LogSystem/Debuger.Modules.cs",
            "Runtime/LogSystem/Debuger.RateLimit.cs",
            "Runtime/LogSystem/LogEventHub.cs",
            "Runtime/LogSystem/Filtering/ModuleLogger.cs",
            "Runtime/LogSystem/Filtering/LogRateLimiter.cs",
            "Runtime/Diagnostics/Debuger.Measure.cs",
            "Runtime/Diagnostics/CodeTimingTracker.cs",
            "Runtime/Extensions/Debuger.Extensions.cs",
            "Runtime/Extensions/DebugExtensionManager.cs",
            "Runtime/ToolKit/ProtoBuffConvert.cs",
        };

        private static string sCachedPackageRoot;
        private static bool sPackageRootResolved;
        private static bool sConsoleReflectionResolved;
        private static FieldInfo sConsoleWindowField;
        private static FieldInfo sActiveTextField;

        [OnOpenAsset(0)]
        private static bool OnOpenAsset(int instance, int line)
        {
            try
            {
                // 先检查被打开资源是否为 ZMDebugKit 框架封装脚本：
                // 1) 用户在 Project 窗口双击任意普通脚本/预制体/场景时 0 反射、立即放行；
                // 2) 用户在 Console 详情区点击具体业务行链接时立即放行；
                // 3) 用户双击编辑器底部状态栏（此时 focusedWindow 可能不是 ConsoleWindow）仍可从 ms_ConsoleWindow 读取 m_ActiveText 精准跳转业务行！
#pragma warning disable CS0618
                string openedAssetPath = NormalizePath(AssetDatabase.GetAssetPath(instance));
#pragma warning restore CS0618
                string packageRoot = ResolvePackageRoot();
                string normalizedRoot = NormalizePackageRoot(packageRoot);
                if (string.IsNullOrEmpty(openedAssetPath) || !IsFrameworkWrapperScript(openedAssetPath, normalizedRoot))
                {
                    return false;
                }

                string stackTrace = GetStackTrace(allowUnfocusedConsole: true);
                if (string.IsNullOrEmpty(stackTrace))
                {
                    return false;
                }

                if (!TryResolveBusinessFrame(stackTrace, packageRoot, out string relativePath, out int targetLine))
                {
                    return false;
                }

                string fullPath = ResolveFullPath(relativePath);
                if (!string.IsNullOrEmpty(fullPath) && File.Exists(fullPath))
                {
                    return InternalEditorUtility.OpenFileAtLineExternal(fullPath, targetLine);
                }

                // 兼容本地 file: UPM 包等不在 projectRoot 下的 Packages/ 路径
                UnityEngine.Object targetAsset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(relativePath);
                if (targetAsset != null)
                {
                    return AssetDatabase.OpenAsset(targetAsset, targetLine);
                }

                return false;
            }
            catch
            {
                // 反射或解析失败时交还 Unity 默认打开流程
                return false;
            }
        }

        internal static bool TryResolveBusinessFrame(string stackTrace, string packageRootAssetPath, out string relativeAssetPath, out int targetLine)
        {
            relativeAssetPath = null;
            targetLine = 0;

            if (string.IsNullOrEmpty(stackTrace))
            {
                return false;
            }

            if (!IsFrameworkLogStackTrace(stackTrace))
            {
                return false;
            }

            Match match = StackFrameRegex.Match(stackTrace);
            if (!match.Success)
            {
                return false;
            }

            string normalizedRoot = NormalizePackageRoot(packageRootAssetPath);

            bool seenFrameworkWrapperFrame = false;
            for (int i = 0; i < MaxRegexMatch && match.Success; i++, match = match.NextMatch())
            {
                string rawPath = match.Groups[1].Value.Trim();
                if (string.IsNullOrEmpty(rawPath))
                {
                    continue;
                }

                string normalizedPath = NormalizePath(rawPath);
                if (IsFrameworkWrapperScript(normalizedPath, normalizedRoot))
                {
                    seenFrameworkWrapperFrame = true;
                    continue;
                }

                // 忽略日志正文里恰好包含 "(at xxx:12)" 的伪帧，只从命中框架封装帧之后的真实调用栈解析业务行
                if (!seenFrameworkWrapperFrame)
                {
                    continue;
                }

                if (!int.TryParse(match.Groups[2].Value, out int parsedLine) || parsedLine <= 0)
                {
                    continue;
                }

                relativeAssetPath = normalizedPath;
                targetLine = parsedLine;
                return true;
            }

            return false;
        }

        private static string NormalizePackageRoot(string packageRootAssetPath)
        {
            string normalizedRoot = NormalizePath(packageRootAssetPath);
            if (!string.IsNullOrEmpty(normalizedRoot) && !normalizedRoot.EndsWith("/", StringComparison.Ordinal))
            {
                normalizedRoot += "/";
            }
            return normalizedRoot;
        }

        internal static bool IsFrameworkLogStackTrace(string stackTrace)
        {
            return stackTrace.IndexOf("Debuger:", StringComparison.Ordinal) >= 0
                   || stackTrace.IndexOf("ZM.DebugerKit.LogEventHub:", StringComparison.Ordinal) >= 0
                   || stackTrace.IndexOf("ZM.DebugerKit.ModuleLogger:", StringComparison.Ordinal) >= 0
                   || stackTrace.IndexOf("ModuleLogger:", StringComparison.Ordinal) >= 0
                   || stackTrace.IndexOf("ZM.DebugerKit.LogMeasureScope:", StringComparison.Ordinal) >= 0
                   || stackTrace.IndexOf("ZM.DebugerKit.CodeTimingTracker:", StringComparison.Ordinal) >= 0
                   || stackTrace.IndexOf("ZM.DebugerKit.DebugExtensionManager:", StringComparison.Ordinal) >= 0
                   || stackTrace.IndexOf("ZM.DebugerKit.ProtoBuffConvert:", StringComparison.Ordinal) >= 0
                   || stackTrace.IndexOf("ProtoBuffConvert:", StringComparison.Ordinal) >= 0;
        }

        internal static bool IsFrameworkWrapperScript(string normalizedPath, string normalizedPackageRoot)
        {
            if (string.IsNullOrEmpty(normalizedPath))
            {
                return false;
            }

            if (!string.IsNullOrEmpty(normalizedPackageRoot))
            {
                foreach (string suffix in WrapperRelativeSuffixes)
                {
                    string exactPath = normalizedPackageRoot + suffix;
                    if (string.Equals(normalizedPath, exactPath, StringComparison.OrdinalIgnoreCase)
                        || normalizedPath.EndsWith("/" + exactPath, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }

            foreach (string suffix in WrapperRelativeSuffixes)
            {
                if (string.Equals(normalizedPath, suffix, StringComparison.OrdinalIgnoreCase)
                    || normalizedPath.EndsWith("/" + suffix, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        internal static string ResolveFullPath(string relativeAssetPath)
        {
            if (string.IsNullOrEmpty(relativeAssetPath))
            {
                return null;
            }

            if (Path.IsPathRooted(relativeAssetPath))
            {
                return Path.GetFullPath(relativeAssetPath);
            }

            if (relativeAssetPath.StartsWith("Packages/", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    UnityEditor.PackageManager.PackageInfo pkgInfo = UnityEditor.PackageManager.PackageInfo.FindForAssetPath(relativeAssetPath);
                    if (pkgInfo != null && !string.IsNullOrEmpty(pkgInfo.resolvedPath) && !string.IsNullOrEmpty(pkgInfo.assetPath))
                    {
                        string subPath = relativeAssetPath.Length > pkgInfo.assetPath.Length
                            ? relativeAssetPath.Substring(pkgInfo.assetPath.Length).TrimStart('/', '\\')
                            : string.Empty;
                        return Path.GetFullPath(Path.Combine(pkgInfo.resolvedPath, subPath.Replace('/', Path.DirectorySeparatorChar)));
                    }
                }
                catch
                {
                    // 离线单测场景无 PackageManager 时回退下方 projectRoot 拼接
                }
            }

            string projectRoot = Path.GetDirectoryName(Application.dataPath);
            if (string.IsNullOrEmpty(projectRoot))
            {
                return null;
            }

            string platformRelative = relativeAssetPath.Replace('/', Path.DirectorySeparatorChar);
            return Path.GetFullPath(Path.Combine(projectRoot, platformRelative));
        }

        internal static string NormalizePath(string path)
        {
            return string.IsNullOrEmpty(path) ? string.Empty : path.Trim().Replace('\\', '/');
        }

        private static string ResolvePackageRoot()
        {
            if (sPackageRootResolved)
            {
                return sCachedPackageRoot;
            }

            sPackageRootResolved = true;
            try
            {
                string[] guids = AssetDatabase.FindAssets("Debuger.LogApi t:MonoScript");
                foreach (string guid in guids)
                {
                    string assetPath = NormalizePath(AssetDatabase.GUIDToAssetPath(guid));
                    const string marker = "/Runtime/LogSystem/Debuger.LogApi.cs";
                    int index = assetPath.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
                    if (index > 0)
                    {
                        sCachedPackageRoot = assetPath.Substring(0, index);
                        break;
                    }
                }
            }
            catch
            {
                sCachedPackageRoot = null;
            }

            return sCachedPackageRoot;
        }

        private static string GetStackTrace(bool allowUnfocusedConsole)
        {
            if (!sConsoleReflectionResolved)
            {
                sConsoleReflectionResolved = true;
                Assembly unityEditorAssembly = Assembly.GetAssembly(typeof(EditorWindow));
                Type consoleWindowType = unityEditorAssembly?.GetType("UnityEditor.ConsoleWindow");
                if (consoleWindowType != null)
                {
                    sConsoleWindowField = consoleWindowType.GetField(
                        "ms_ConsoleWindow",
                        BindingFlags.Static | BindingFlags.NonPublic);
                    sActiveTextField = consoleWindowType.GetField(
                        "m_ActiveText",
                        BindingFlags.Instance | BindingFlags.NonPublic);
                }
            }

            if (sConsoleWindowField == null || sActiveTextField == null)
            {
                return null;
            }

            object consoleWindowInstance = sConsoleWindowField.GetValue(null);
            if (consoleWindowInstance == null)
            {
                return null;
            }

            if (!allowUnfocusedConsole && !ReferenceEquals(EditorWindow.focusedWindow, consoleWindowInstance))
            {
                return null;
            }

            return sActiveTextField.GetValue(consoleWindowInstance) as string;
        }
    }
}
