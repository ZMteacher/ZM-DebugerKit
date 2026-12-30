using System;
using System.IO;
using System.Text;
using UnityEditor;

namespace ZM.DebugerKit
{
    /// <summary>
    /// Android 7+ (API 24+) 原生分享完整 .log 文件到钉钉/微信的一键 FileProvider 清单配置工具。
    /// 使用零外部 AndroidX 依赖的内置 com.zm.debugkit.ZMDebugKitFileProvider，离线打包绝不引发启动崩溃，也不破坏宿主原有 AndroidManifest。
    /// </summary>
    public static class ZMDebugAndroidShareSetup
    {
        private const string AndroidPluginsDir = "Assets/Plugins/Android";
        private const string ManifestPath = "Assets/Plugins/Android/AndroidManifest.xml";
        internal const string ProviderAuthoritySuffix = ".zmdebugkit.fileprovider";
        internal const string ProviderClassName = "com.zm.debugkit.ZMDebugKitFileProvider";

        [MenuItem("ZM/DebugKit/配置 Android 日志分享 (一键生成 FileProvider)", priority = 60)]
        public static void SetupAndroidFileProvider()
        {
            try
            {
                bool alreadyConfigured = EnsureAndroidFileProviderManifest();
                AssetDatabase.Refresh();

                string summary = alreadyConfigured
                    ? "AndroidManifest.xml 中已存在 zmdebugkit.fileprovider 声明，未重复写入。"
                    : $"已生成/无损更新：{ManifestPath}\n（使用零 AndroidX 依赖的内置 {ProviderClassName}）\n\n重新打 Android 包后，在「文件」页点击「分享」即可直接附带完整 .log 文件发送到钉钉/微信。";
                EditorUtility.DisplayDialog("ZMDebugKit · Android 分享配置完成", summary, "知道了");
            }
            catch (Exception ex)
            {
                EditorUtility.DisplayDialog("ZMDebugKit · 配置失败", $"{ex.GetType().Name}: {ex.Message}", "确定");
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
