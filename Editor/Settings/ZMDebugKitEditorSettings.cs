using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace ZM.DebugerKit
{
    [Serializable]
    internal sealed class DeveloperMappingEntry
    {
        public string tag = string.Empty;
        public LogColor color = LogColor.Cyan;
    }

    /// <summary>
    /// F01 编辑器专属配置（保存在 ProjectSettings/ZMDebugKitEditorSettings.json，永不打入 Player 正式包）。
    /// 缺失或损坏时自动安全回退，绝不阻塞项目打开。
    /// </summary>
    [Serializable]
    internal sealed class ZMDebugKitEditorSettings
    {
        internal const int CurrentSchemaVersion = 2;
        internal const string RelativeSettingsPath = "ProjectSettings/ZMDebugKitEditorSettings.json";

        public int schemaVersion = CurrentSchemaVersion;
        public DebugPresetKind lastSelectedPreset = DebugPresetKind.Development;
        public bool autoSyncAiRulesOnImport = true;
        public string lastSyncedAiRulesVersion = string.Empty;
        public List<DeveloperMappingEntry> developers = new List<DeveloperMappingEntry>();

        internal static string GetDefaultFullPath()
        {
            string projectRoot = Path.GetDirectoryName(Application.dataPath) ?? string.Empty;
            return Path.GetFullPath(Path.Combine(projectRoot, RelativeSettingsPath));
        }

        internal static ZMDebugKitEditorSettings LoadOrDefault(string fullPath = null)
        {
            string path = string.IsNullOrEmpty(fullPath) ? GetDefaultFullPath() : fullPath;
            if (!File.Exists(path))
            {
                return new ZMDebugKitEditorSettings();
            }

            try
            {
                string json = File.ReadAllText(path, Encoding.UTF8);
                if (string.IsNullOrWhiteSpace(json))
                {
                    return new ZMDebugKitEditorSettings();
                }

                ZMDebugKitEditorSettings loaded = JsonUtility.FromJson<ZMDebugKitEditorSettings>(json);
                if (loaded == null || loaded.schemaVersion <= 0)
                {
                    return new ZMDebugKitEditorSettings();
                }

                if (loaded.schemaVersion < 2)
                {
                    loaded.autoSyncAiRulesOnImport = true;
                    loaded.schemaVersion = CurrentSchemaVersion;
                }
                loaded.developers = loaded.developers ?? new List<DeveloperMappingEntry>();
                return loaded;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[ZMDebugKit] 编辑器配置文件已损坏或无法解析，已安全回退默认值（{ex.GetType().Name}）。");
                return new ZMDebugKitEditorSettings();
            }
        }

        internal bool Save(string fullPath = null)
        {
            string path = string.IsNullOrEmpty(fullPath) ? GetDefaultFullPath() : fullPath;
            try
            {
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                schemaVersion = CurrentSchemaVersion;
                string json = JsonUtility.ToJson(this, true);
                File.WriteAllText(path, json, new UTF8Encoding(false));
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogError($"[ZMDebugKit] 保存编辑器配置失败：{ex.Message}");
                return false;
            }
        }

        internal List<string> ValidateDeveloperMappings()
        {
            List<string> issues = new List<string>();
            if (developers == null)
            {
                return issues;
            }

            Dictionary<LogColor, string> seenColors = new Dictionary<LogColor, string>();
            for (int i = 0; i < developers.Count; i++)
            {
                DeveloperMappingEntry entry = developers[i];
                if (entry == null)
                {
                    continue;
                }

                if (entry.color == LogColor.None)
                {
                    issues.Add($"第 {i + 1} 行：开发者 \"{entry.tag}\" 未选择有效颜色通道（不能为 None）。");
                    continue;
                }

                string normalized;
                try
                {
                    normalized = DeveloperLogRegistry.NormalizeTag(entry.tag);
                }
                catch (Exception ex)
                {
                    issues.Add($"第 {i + 1} 行：{ex.Message}");
                    continue;
                }

                if (seenColors.TryGetValue(entry.color, out string owner) && !string.Equals(owner, normalized, StringComparison.Ordinal))
                {
                    issues.Add($"第 {i + 1} 行：颜色通道 {entry.color} 冲突（已被 [{owner}] 占用，无法再分配给 [{normalized}]）。");
                }
                else
                {
                    seenColors[entry.color] = normalized;
                }
            }

            return issues;
        }

        internal void ApplyDevelopersToRegistry()
        {
            if (developers == null)
            {
                return;
            }

            for (int i = 0; i < developers.Count; i++)
            {
                DeveloperMappingEntry entry = developers[i];
                if (entry == null || string.IsNullOrWhiteSpace(entry.tag) || entry.color == LogColor.None)
                {
                    continue;
                }

                try
                {
                    Debuger.RegisterDeveloper(entry.tag, entry.color);
                }
                catch
                {
                    // 忽略编辑器侧配置中的非法项，避免阻断 Play Mode
                }
            }
        }
    }

    /// <summary>
    /// 在 Unity 编辑器进入 Play Mode 时自动应用调试工具中心「开发者与颜色」通道配置，且永不打入 Player 正式包。
    /// </summary>
    [InitializeOnLoad]
    internal static class ZMDebugKitEditorDeveloperBootstrap
    {
        static ZMDebugKitEditorDeveloperBootstrap()
        {
            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
        }

        private static void OnPlayModeStateChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.ExitingPlayMode)
            {
                // 退出 Play Mode 时主动释放运行时 HideAndDontSave 纹理缓存，避免反复进出 Play Mode 累积 GPU 纹理泄漏
                RuntimeHudUIKit.DisposeResources(immediate: true);
                DebugVectorIconLibrary.DisposeCache(immediate: true);
                DebugThemePalette.DisposeCachedTextures(immediate: true);
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterAssembliesLoaded)]
        private static void OnAfterAssembliesLoadedInEditor()
        {
            ApplyConfiguredDevelopers();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSplashScreen)]
        private static void OnBeforeSplashScreenInEditor()
        {
            // 兼容开启 Enter Play Mode Options（关闭 Reload Domain）的场景：SubsystemRegistration 清空会话后再次幂等注入开发者映射
            ApplyConfiguredDevelopers();
        }

        private static void ApplyConfiguredDevelopers()
        {
            ZMDebugKitEditorSettings settings = ZMDebugKitEditorSettings.LoadOrDefault();
            settings.ApplyDevelopersToRegistry();
        }
    }
}
