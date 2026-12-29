using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace ZM.DebugerKit
{
    /// <summary>
    /// Android 7+ (API 24+) 原生分享完整 .log 文件到钉钉/微信的一键 FileProvider 配置与 Demo APK 一键构建工具。
    /// 使用零外部 AndroidX 依赖的内置 com.zm.debugkit.ZMDebugKitFileProvider，离线打包绝不引发启动崩溃，也不破坏宿主原有 AndroidManifest。
    /// </summary>
    public static class ZMDebugAndroidShareSetup
    {
        private const string AndroidPluginsDir = "Assets/Plugins/Android";
        private const string ManifestPath = "Assets/Plugins/Android/AndroidManifest.xml";
        private static readonly string[] PreferredDemoScenePaths =
        {
            "Assets/Samples/ZMDebugKit/ExperienceDemo/Demo.unity",
            "Assets/ZMPackages/ZMDebuger/Samples/Demo.unity"
        };
        internal const string ProviderAuthoritySuffix = ".zmdebugkit.fileprovider";
        internal const string ProviderClassName = "com.zm.debugkit.ZMDebugKitFileProvider";

        [MenuItem("ZMLog/配置 Android 日志分享 (一键生成 FileProvider)")]
        public static void SetupAndroidFileProvider()
        {
            try
            {
                bool alreadyConfigured = EnsureAndroidFileProviderManifest();
                AssetDatabase.Refresh();

                string summary = alreadyConfigured
                    ? $"AndroidManifest.xml 中已存在 zmdebugkit.fileprovider 声明，未重复写入。"
                    : $"已生成/无损更新：{ManifestPath}\n（使用零 AndroidX 依赖的内置 {ProviderClassName}）\n\n重新打 Android 包后，在「文件」页点击「分享」即可直接附带完整 .log 文件发送到钉钉/微信。";
                EditorUtility.DisplayDialog("ZMDebugKit · Android 分享配置完成", summary, "知道了");
            }
            catch (Exception ex)
            {
                EditorUtility.DisplayDialog("ZMDebugKit · 配置失败", $"{ex.GetType().Name}: {ex.Message}", "确定");
            }
        }

        [MenuItem("ZMLog/一键打 Demo 体验 APK (Android)")]
        public static void BuildDemoAndroidApkMenu()
        {
            BuildDemoAndroidApkInternal(interactive: true);
        }

        /// <summary>
        /// 供 CLI 批处理调用：Unity.exe -batchmode -quit -projectPath ... -executeMethod ZM.DebugerKit.ZMDebugAndroidShareSetup.BuildDemoAndroidApkBatch
        /// </summary>
        public static void BuildDemoAndroidApkBatch()
        {
            bool ok = BuildDemoAndroidApkInternal(interactive: false);
            EditorApplication.Exit(ok ? 0 : 1);
        }

        /// <summary>
        /// 供 CLI 批处理验证 WebGL / 微信小游戏真实 IL2CPP + Emscripten + .jslib 链接构建。
        /// </summary>
        public static void BuildDemoWebGlBatch()
        {
            bool savedWebGlSettings = false;
            bool origHadOpenLog = false;
            WebGLCompressionFormat origCompression = WebGLCompressionFormat.Disabled;
            try
            {
                string demoScenePath = ResolveDemoScenePath();
                if (string.IsNullOrEmpty(demoScenePath))
                {
                    Debug.LogError("[ZMDebugKit] 未找到 Demo.unity 体验场景（请先在 Package Manager 中导入 Experience Demo 示例）。");
                    EditorApplication.Exit(1);
                    return;
                }

                if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.WebGL)
                {
                    EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.WebGL, BuildTarget.WebGL);
                }

                origHadOpenLog = ScriptingDefineSymbols.HasScriptingDefineSymbol(BuildTargetGroup.WebGL, LogEditor.OpenLogSymbol);
                origCompression = PlayerSettings.WebGL.compressionFormat;
                savedWebGlSettings = true;

                ScriptingDefineSymbols.AddScriptingDefineSymbol(BuildTargetGroup.WebGL, LogEditor.OpenLogSymbol);
                PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Disabled;

                string projectRoot = Directory.GetParent(Application.dataPath).FullName;
                string outDir = Path.Combine(projectRoot, "Builds", "WebGL_Verify");
                Directory.CreateDirectory(outDir);

                BuildPlayerOptions opts = new BuildPlayerOptions
                {
                    scenes = new[] { demoScenePath },
                    locationPathName = outDir,
                    target = BuildTarget.WebGL,
                    targetGroup = BuildTargetGroup.WebGL,
                    options = BuildOptions.None
                };

                BuildReport report = BuildPipeline.BuildPlayer(opts);
                if (report.summary.result == BuildResult.Succeeded)
                {
                    Debug.Log($"[ZMDebugKit] WebGL 验证构建成功！目录：{outDir}，耗时：{report.summary.totalTime.TotalSeconds:F1}s");
                    EditorApplication.Exit(0);
                    return;
                }

                Debug.LogError($"[ZMDebugKit] WebGL 构建失败：{report.summary.result}（错误数：{report.summary.totalErrors}）");
                EditorApplication.Exit(1);
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                EditorApplication.Exit(1);
            }
            finally
            {
                if (savedWebGlSettings)
                {
                    PlayerSettings.WebGL.compressionFormat = origCompression;
                    if (!origHadOpenLog)
                    {
                        ScriptingDefineSymbols.RemoveScriptingDefineSymbol(BuildTargetGroup.WebGL, LogEditor.OpenLogSymbol);
                    }
                    AssetDatabase.SaveAssets();
                }
            }
        }

        private static bool EnsureAndroidFileProviderManifest()
        {
            Directory.CreateDirectory(AndroidPluginsDir);
            string existingManifest = File.Exists(ManifestPath) ? File.ReadAllText(ManifestPath, Encoding.UTF8) : null;
            string mergedManifest = MergeAndroidManifestWithFileProvider(existingManifest, out bool alreadyConfigured);
            if (!alreadyConfigured || !string.Equals(existingManifest, mergedManifest, StringComparison.Ordinal))
            {
                File.WriteAllText(ManifestPath, mergedManifest, new UTF8Encoding(false));
            }
            return alreadyConfigured;
        }

        private static bool BuildDemoAndroidApkInternal(bool interactive)
        {
            bool hasSavedToolPrefs = false;
            bool origJdkEmb = true, origSdkEmb = true, origNdkEmb = true, origGradleEmb = true;
            bool hasSavedPlayerSettings = false;
            string origPkgId = null;
            string origProductName = null;
            UIOrientation origOrientation = UIOrientation.AutoRotation;
            AndroidSdkVersions origMinSdk = AndroidSdkVersions.AndroidApiLevel22;
            AndroidSdkVersions origTargetSdk = AndroidSdkVersions.AndroidApiLevelAuto;
            ScriptingImplementation origBackend = ScriptingImplementation.IL2CPP;
            AndroidArchitecture origArch = AndroidArchitecture.ARM64;
            Il2CppCompilerConfiguration origIl2CppCfg = Il2CppCompilerConfiguration.Debug;
            bool origHadOpenLog = true;
            try
            {
                string demoScenePath = ResolveDemoScenePath();
                if (string.IsNullOrEmpty(demoScenePath))
                {
                    string err = "未找到 Demo.unity 体验场景；若通过 UPM 安装，请先在 Package Manager -> ZMDebugKit -> Samples 点击 Import 导入 Experience Demo。";
                    Debug.LogError("[ZMDebugKit] " + err);
                    if (interactive) EditorUtility.DisplayDialog("ZMDebugKit · 打包失败", err, "确定");
                    return false;
                }

                // 若当前本机同时装有 Unity 6 等导致 External Tools 指向了不兼容的 JDK/SDK，且当前 Unity 自带嵌入式 Android 工具链，
                // 则仅在本次构建期间临时启用嵌入式 JDK/SDK/NDK/Gradle，并在 finally 中原样还原，绝不污染用户全局偏好。
                if (HasEmbeddedAndroidToolchain())
                {
                    origJdkEmb = EditorPrefs.GetBool("JdkUseEmbedded", true);
                    origSdkEmb = EditorPrefs.GetBool("SdkUseEmbedded", true);
                    origNdkEmb = EditorPrefs.GetBool("NdkUseEmbedded", true);
                    origGradleEmb = EditorPrefs.GetBool("GradleUseEmbedded", true);
                    if (!origJdkEmb || !origSdkEmb || !origNdkEmb || !origGradleEmb)
                    {
                        hasSavedToolPrefs = true;
                        EditorPrefs.SetBool("JdkUseEmbedded", true);
                        EditorPrefs.SetBool("SdkUseEmbedded", true);
                        EditorPrefs.SetBool("NdkUseEmbedded", true);
                        EditorPrefs.SetBool("GradleUseEmbedded", true);
                        Debug.Log("[ZMDebugKit] 检测到外部 Android 工具链配置不匹配，已临时切换至当前 Unity 嵌入式 OpenJDK/SDK/NDK/Gradle 构建。");
                    }
                }

                // 1. 注入零依赖 Android FileProvider 清单（确保手机端可直接将 .log 分享到钉钉/微信）
                EnsureAndroidFileProviderManifest();
                AssetDatabase.Refresh();

                // 2. 切至 Android 平台并配置 64+32 位兼容性与 OPEN_LOG 宏
                if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android)
                {
                    EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.Android, BuildTarget.Android);
                }

                origPkgId = PlayerSettings.GetApplicationIdentifier(BuildTargetGroup.Android);
                origProductName = PlayerSettings.productName;
                origOrientation = PlayerSettings.defaultInterfaceOrientation;
                origMinSdk = PlayerSettings.Android.minSdkVersion;
                origTargetSdk = PlayerSettings.Android.targetSdkVersion;
                origBackend = PlayerSettings.GetScriptingBackend(BuildTargetGroup.Android);
                origArch = PlayerSettings.Android.targetArchitectures;
                origIl2CppCfg = PlayerSettings.GetIl2CppCompilerConfiguration(BuildTargetGroup.Android);
                origHadOpenLog = ScriptingDefineSymbols.HasScriptingDefineSymbol(BuildTargetGroup.Android, LogEditor.OpenLogSymbol);
                hasSavedPlayerSettings = true;

                if (string.IsNullOrWhiteSpace(origPkgId) || origPkgId.IndexOf("2DProject", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    PlayerSettings.SetApplicationIdentifier(BuildTargetGroup.Android, "com.zmdebugkit.demo");
                }
                PlayerSettings.productName = "ZMDebugKit";
                PlayerSettings.defaultInterfaceOrientation = UIOrientation.AutoRotation;
                PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel22;
                PlayerSettings.Android.targetSdkVersion = AndroidSdkVersions.AndroidApiLevelAuto;
                PlayerSettings.SetScriptingBackend(BuildTargetGroup.Android, ScriptingImplementation.IL2CPP);
                PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
                PlayerSettings.SetIl2CppCompilerConfiguration(BuildTargetGroup.Android, Il2CppCompilerConfiguration.Debug);

                ScriptingDefineSymbols.AddScriptingDefineSymbol(BuildTargetGroup.Android, LogEditor.OpenLogSymbol);

                string projectRoot = Directory.GetParent(Application.dataPath).FullName;
                string buildDir = Path.Combine(projectRoot, "Builds");
                Directory.CreateDirectory(buildDir);
                string apkPath = Path.Combine(buildDir, "ZMDebugKit_Demo.apk");

                BuildPlayerOptions options = new BuildPlayerOptions
                {
                    scenes = new[] { demoScenePath },
                    locationPathName = apkPath,
                    target = BuildTarget.Android,
                    targetGroup = BuildTargetGroup.Android,
                    // 开启 Development 让手机端 ProfilerRecorder 可采集真实 DrawCall / Batch 并在异常快照中输出完整行号
                    options = BuildOptions.Development
                };

                BuildReport report = BuildPipeline.BuildPlayer(options);
                if (report.summary.result == BuildResult.Succeeded)
                {
                    string okMsg = $"APK 构建成功！\n路径：{apkPath}\n体积：{report.summary.totalSize / (1024.0 * 1024.0):F2} MiB\n耗时：{report.summary.totalTime.TotalSeconds:F1}s";
                    Debug.Log("[ZMDebugKit] " + okMsg);
                    if (interactive)
                    {
                        EditorUtility.RevealInFinder(apkPath);
                        EditorUtility.DisplayDialog("ZMDebugKit · APK 构建成功", okMsg, "太棒了");
                    }
                    return true;
                }

                string failMsg = $"APK 构建结果：{report.summary.result}（错误数：{report.summary.totalErrors}），请查看 Console 日志。";
                Debug.LogError("[ZMDebugKit] " + failMsg);
                if (interactive) EditorUtility.DisplayDialog("ZMDebugKit · APK 构建失败", failMsg, "确定");
                return false;
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                if (interactive) EditorUtility.DisplayDialog("ZMDebugKit · APK 构建异常", $"{ex.GetType().Name}: {ex.Message}", "确定");
                return false;
            }
            finally
            {
                if (hasSavedPlayerSettings)
                {
                    if (!string.IsNullOrWhiteSpace(origPkgId))
                    {
                        PlayerSettings.SetApplicationIdentifier(BuildTargetGroup.Android, origPkgId);
                    }
                    PlayerSettings.productName = origProductName;
                    PlayerSettings.defaultInterfaceOrientation = origOrientation;
                    PlayerSettings.Android.minSdkVersion = origMinSdk;
                    PlayerSettings.Android.targetSdkVersion = origTargetSdk;
                    PlayerSettings.SetScriptingBackend(BuildTargetGroup.Android, origBackend);
                    PlayerSettings.Android.targetArchitectures = origArch;
                    PlayerSettings.SetIl2CppCompilerConfiguration(BuildTargetGroup.Android, origIl2CppCfg);
                    if (!origHadOpenLog)
                    {
                        ScriptingDefineSymbols.RemoveScriptingDefineSymbol(BuildTargetGroup.Android, LogEditor.OpenLogSymbol);
                    }
                    AssetDatabase.SaveAssets();
                }

                if (hasSavedToolPrefs)
                {
                    EditorPrefs.SetBool("JdkUseEmbedded", origJdkEmb);
                    EditorPrefs.SetBool("SdkUseEmbedded", origSdkEmb);
                    EditorPrefs.SetBool("NdkUseEmbedded", origNdkEmb);
                    EditorPrefs.SetBool("GradleUseEmbedded", origGradleEmb);
                }
            }
        }

        private static string ResolveDemoScenePath()
        {
            for (int i = 0; i < PreferredDemoScenePaths.Length; i++)
            {
                if (File.Exists(PreferredDemoScenePaths[i]))
                {
                    return PreferredDemoScenePaths[i];
                }
            }

            try
            {
                string[] guids = AssetDatabase.FindAssets("Demo t:Scene");
                for (int i = 0; i < guids.Length; i++)
                {
                    string assetPath = AssetDatabase.GUIDToAssetPath(guids[i]);
                    if (!string.IsNullOrEmpty(assetPath)
                        && (assetPath.IndexOf("ZMDebugKit", StringComparison.OrdinalIgnoreCase) >= 0
                            || assetPath.IndexOf("ZMDebuger", StringComparison.OrdinalIgnoreCase) >= 0))
                    {
                        return assetPath;
                    }
                }
            }
            catch
            {
                // 离线单测场景下无 AssetDatabase
            }

            return null;
        }

        private static bool HasEmbeddedAndroidToolchain()
        {
            try
            {
                string editorContents = EditorApplication.applicationContentsPath;
                if (string.IsNullOrEmpty(editorContents)) return false;
                string androidDir = Path.Combine(editorContents, "PlaybackEngines", "AndroidPlayer");
                return Directory.Exists(Path.Combine(androidDir, "OpenJDK"))
                    && Directory.Exists(Path.Combine(androidDir, "SDK"))
                    && Directory.Exists(Path.Combine(androidDir, "NDK"));
            }
            catch
            {
                return false;
            }
        }

        internal static string GenerateFilePathsXml()
        {
            return
                "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n" +
                "<paths xmlns:android=\"http://schemas.android.com/apk/res/android\">\n" +
                "    <!-- ZMDebugKit: 供宿主若改用 androidx.core.content.FileProvider 时的路径声明 -->\n" +
                "    <external-files-path name=\"zmdebugkit_external_logs\" path=\".\" />\n" +
                "    <files-path name=\"zmdebugkit_internal_logs\" path=\".\" />\n" +
                "    <cache-path name=\"zmdebugkit_cache_logs\" path=\".\" />\n" +
                "</paths>\n";
        }

        internal static string MergeAndroidManifestWithFileProvider(string existingManifestXml, out bool alreadyConfigured)
        {
            const string defaultActivitySnippet =
                "        <activity\n" +
                "            android:name=\"com.unity3d.player.UnityPlayerActivity\"\n" +
                "            android:exported=\"true\"\n" +
                "            android:configChanges=\"mcc|mnc|locale|touchscreen|keyboard|keyboardHidden|navigation|orientation|screenLayout|uiMode|screenSize|smallestScreenSize|fontScale|layoutDirection|density\"\n" +
                "            android:theme=\"@style/UnityThemeSelector\">\n" +
                "            <intent-filter>\n" +
                "                <action android:name=\"android.intent.action.MAIN\" />\n" +
                "                <category android:name=\"android.intent.category.LAUNCHER\" />\n" +
                "            </intent-filter>\n" +
                "            <meta-data android:name=\"unityplayer.UnityActivity\" android:value=\"true\" />\n" +
                "        </activity>\n";

            const string providerSnippet =
                "        <!-- ZMDebugKit: 零 AndroidX 依赖的只读日志文件分享 Provider -->\n" +
                "        <provider\n" +
                "            android:name=\"com.zm.debugkit.ZMDebugKitFileProvider\"\n" +
                "            android:authorities=\"${applicationId}.zmdebugkit.fileprovider\"\n" +
                "            android:exported=\"false\"\n" +
                "            android:grantUriPermissions=\"true\" />\n";

            if (string.IsNullOrWhiteSpace(existingManifestXml))
            {
                alreadyConfigured = false;
                return
                    "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n" +
                    "<manifest\n" +
                    "    xmlns:android=\"http://schemas.android.com/apk/res/android\"\n" +
                    "    xmlns:tools=\"http://schemas.android.com/tools\">\n" +
                    "    <application>\n" +
                    defaultActivitySnippet +
                    providerSnippet +
                    "    </application>\n" +
                    "</manifest>\n";
            }

            bool hasProvider = existingManifestXml.IndexOf(ProviderAuthoritySuffix, StringComparison.OrdinalIgnoreCase) >= 0;
            bool hasAnyActivity = existingManifestXml.IndexOf("<activity", StringComparison.OrdinalIgnoreCase) >= 0
                || existingManifestXml.IndexOf("android.intent.action.MAIN", StringComparison.OrdinalIgnoreCase) >= 0;
            if (hasProvider && hasAnyActivity)
            {
                alreadyConfigured = true;
                return existingManifestXml;
            }

            // 宿主已声明任意 <activity>（含自定义 Activity 或 Unity 6 GameActivity）时绝不重复注入默认 Activity；
            // 仅当历史残缺主清单完全缺失 <activity> 时自愈补全带 android:exported="true" 的默认入口，防止安装后桌面无图标
            alreadyConfigured = false;
            string result = existingManifestXml;
            string toInsert = (hasAnyActivity ? string.Empty : defaultActivitySnippet)
                            + (hasProvider ? string.Empty : providerSnippet);

            int closeAppIdx = result.LastIndexOf("</application>", StringComparison.OrdinalIgnoreCase);
            if (closeAppIdx >= 0)
            {
                return result.Insert(closeAppIdx, "\n" + toInsert);
            }

            int closeManifestIdx = result.LastIndexOf("</manifest>", StringComparison.OrdinalIgnoreCase);
            if (closeManifestIdx >= 0)
            {
                return result.Insert(closeManifestIdx, "\n    <application>\n" + toInsert + "    </application>\n");
            }

            return result + "\n<!-- 请将以下节点放入 <application> 节点内 -->\n" + toInsert;
        }
    }
}
