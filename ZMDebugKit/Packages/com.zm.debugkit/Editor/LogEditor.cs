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
* Modify: 移除旧版 Reporter 预制体依赖，全面切换为自研零依赖磨砂玻璃面板 ZMDebugViewer 与 LogSystem 一键预设组件
-------------------------------------------------------------------*/
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ZM.DebugerKit
{
    public class LogEditor
    {
        internal const string OpenLogSymbol = "OPEN_LOG";

        [MenuItem("ZM/DebugKit/打开日志系统", priority = 40)]
        public static void LoadReport()
        {
            OpenLogSystemInScene(EditorSceneManager.GetActiveScene(), updateDefineSymbols: true);
        }

        [MenuItem("ZM/DebugKit/关闭日志系统", priority = 41)]
        public static void CloseReport()
        {
            CloseLogSystemInLoadedScenes(updateDefineSymbols: true);
        }

        internal static bool OpenLogSystemInScene(Scene targetScene, bool updateDefineSymbols)
        {
            if (updateDefineSymbols)
            {
                ScriptingDefineSymbols.AddScriptingDefineSymbol(OpenLogSymbol);
                Debug.Log("[ZMDebugKit] 已为 Standalone / Android / iOS / WebGL 平台启用 OPEN_LOG 宏。请在启动场景挂载 LogSystem 预设组件或调用 Debuger.InitLog() 启动现代磨砂调试面板（ZMDebugViewer）。");
            }

            return true;
        }

        internal static void CloseLogSystemInLoadedScenes(bool updateDefineSymbols)
        {
            List<Scene> loadedScenes = new List<Scene>();
            int sceneCount = SceneManager.sceneCount;
            for (int i = 0; i < sceneCount; i++)
            {
                Scene scene = SceneManager.GetSceneAt(i);
                if (scene.IsValid() && scene.isLoaded)
                {
                    loadedScenes.Add(scene);
                }
            }

            CloseLogSystemInScenes(loadedScenes, updateDefineSymbols);
        }

        internal static void CloseLogSystemInScenes(IEnumerable<Scene> targetScenes, bool updateDefineSymbols)
        {
            if (updateDefineSymbols)
            {
                ScriptingDefineSymbols.RemoveScriptingDefineSymbol(OpenLogSymbol);
            }

            int removedCount = 0;
            int preservedCount = 0;

            if (targetScenes != null)
            {
                int undoGroup = Undo.GetCurrentGroup();
                Undo.SetCurrentGroupName("Close ZMDebugKit Log System");

                foreach (Scene scene in targetScenes)
                {
                    if (!scene.IsValid() || !scene.isLoaded)
                    {
                        continue;
                    }

                    List<MonoBehaviour> panels = FindRuntimeDebugPanelsInScene(scene);
                    bool sceneModified = false;

                    foreach (MonoBehaviour panel in panels)
                    {
                        if (panel == null)
                        {
                            continue;
                        }

                        GameObject go = panel.gameObject;
                        string hierarchyPath = GetHierarchyPath(go.transform);
                        string sceneLabel = GetSceneLabel(scene);

                        if (CanSafelyRemoveRuntimePanelObject(go, out string preserveReason))
                        {
                            Undo.DestroyObjectImmediate(go);
                            sceneModified = true;
                            removedCount++;
                        }
                        else
                        {
                            preservedCount++;
                            Debug.LogWarning(
                                $"[ZMDebugKit] 关闭日志系统时保留了场景 \"{sceneLabel}\" 中的对象 \"{hierarchyPath}\"（原因：{preserveReason}）。如需移除请手动确认并删除。");
                        }
                    }

                    if (sceneModified)
                    {
                        EditorSceneManager.MarkSceneDirty(scene);
                    }
                }

                Undo.CollapseUndoOperations(undoGroup);
            }

            if (removedCount > 0)
            {
                Debug.Log($"[ZMDebugKit] 已移除 OPEN_LOG 宏，并清理了已加载场景中 {removedCount} 个残留的调试面板对象（支持 Ctrl+Z 撤销场景改动，请按需手动保存场景）。注意：项目级平台宏 OPEN_LOG 的移除不会随场景 Undo 自动恢复。");
            }
            else if (preservedCount == 0 && updateDefineSymbols)
            {
                Debug.Log("[ZMDebugKit] 已移除 OPEN_LOG 宏（当前已加载场景中未发现残留调试面板对象）。");
            }
        }

        internal static List<MonoBehaviour> FindRuntimeDebugPanelsInScene(Scene scene)
        {
            List<MonoBehaviour> results = new List<MonoBehaviour>();
            if (!scene.IsValid() || !scene.isLoaded)
            {
                return results;
            }

            GameObject[] roots = scene.GetRootGameObjects();
            foreach (GameObject root in roots)
            {
                ZMDebugViewer[] viewers = root.GetComponentsInChildren<ZMDebugViewer>(true);
                if (viewers != null && viewers.Length > 0)
                {
                    results.AddRange(viewers);
                }

                PerformanceOverlay[] overlays = root.GetComponentsInChildren<PerformanceOverlay>(true);
                if (overlays != null && overlays.Length > 0)
                {
                    results.AddRange(overlays);
                }

                FrameRateDisplay[] fpsDisplays = root.GetComponentsInChildren<FrameRateDisplay>(true);
                if (fpsDisplays != null && fpsDisplays.Length > 0)
                {
                    results.AddRange(fpsDisplays);
                }
            }

            return results;
        }

        internal static bool CanSafelyRemoveRuntimePanelObject(GameObject candidate, out string preserveReason)
        {
            if (candidate == null)
            {
                preserveReason = "对象为空";
                return false;
            }

            if (candidate.transform.parent != null)
            {
                preserveReason = "该对象嵌套在父级业务对象内部";
                return false;
            }

            if (candidate.transform.childCount > 0)
            {
                preserveReason = $"包含 {candidate.transform.childCount} 个子对象";
                return false;
            }

            Component[] components = candidate.GetComponents<Component>();
            List<string> extraComponents = null;
            foreach (Component component in components)
            {
                if (component == null)
                {
                    if (extraComponents == null) extraComponents = new List<string>();
                    extraComponents.Add("MissingScript");
                    continue;
                }

                if (!(component is Transform
                    || component is ZMDebugViewer
                    || component is PerformanceOverlay
                    || component is FrameRateDisplay))
                {
                    if (extraComponents == null) extraComponents = new List<string>();
                    extraComponents.Add(component.GetType().Name);
                }
            }

            if (extraComponents != null && extraComponents.Count > 0)
            {
                preserveReason = $"挂载了额外组件（{string.Join(", ", extraComponents)}）";
                return false;
            }

            preserveReason = null;
            return true;
        }

        internal static string GetHierarchyPath(Transform transform)
        {
            if (transform == null)
            {
                return string.Empty;
            }

            Stack<string> segments = new Stack<string>();
            Transform current = transform;
            while (current != null)
            {
                segments.Push(current.name);
                current = current.parent;
            }

            return string.Join("/", segments);
        }

        private static string GetSceneLabel(Scene scene)
        {
            return string.IsNullOrEmpty(scene.path) ? scene.name : scene.path;
        }
    }
}
