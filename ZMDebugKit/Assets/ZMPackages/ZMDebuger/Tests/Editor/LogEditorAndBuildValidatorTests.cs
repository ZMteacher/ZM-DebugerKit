using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace ZM.DebugerKit.Tests.Editor
{
    public class LogEditorAndBuildValidatorTests
    {
        private Dictionary<BuildTargetGroup, string[]> mOriginalDefines;
        private string mTempAssetFolder;

        [SetUp]
        public void SetUp()
        {
            mOriginalDefines = new Dictionary<BuildTargetGroup, string[]>();
            foreach (BuildTargetGroup group in ScriptingDefineSymbols.ManagedBuildTargetGroups)
            {
                mOriginalDefines[group] = ScriptingDefineSymbols.GetScriptingDefineSymbols(group);
            }

            mTempAssetFolder = "Assets/__ZMDebugKit_TempTests_" + Guid.NewGuid().ToString("N").Substring(0, 8);
            Directory.CreateDirectory(mTempAssetFolder);
            AssetDatabase.Refresh();
        }

        [TearDown]
        public void TearDown()
        {
            foreach (KeyValuePair<BuildTargetGroup, string[]> kv in mOriginalDefines)
            {
                ScriptingDefineSymbols.SetScriptingDefineSymbols(kv.Key, kv.Value);
            }

            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            if (!string.IsNullOrEmpty(mTempAssetFolder) && Directory.Exists(mTempAssetFolder))
            {
                AssetDatabase.DeleteAsset(mTempAssetFolder);
                if (Directory.Exists(mTempAssetFolder))
                {
                    Directory.Delete(mTempAssetFolder, true);
                }
                AssetDatabase.Refresh();
            }
        }

        [Test]
        public void ScriptingDefineSymbols_AddRemove_IdempotentAndPreservesUnrelatedMacros()
        {
            ScriptingDefineSymbols.SetScriptingDefineSymbols(BuildTargetGroup.Standalone, new[] { "CUSTOM_A", "CUSTOM_B" });

            ScriptingDefineSymbols.AddScriptingDefineSymbol(BuildTargetGroup.Standalone, "OPEN_LOG");
            ScriptingDefineSymbols.AddScriptingDefineSymbol(BuildTargetGroup.Standalone, "OPEN_LOG");

            string[] afterAdd = ScriptingDefineSymbols.GetScriptingDefineSymbols(BuildTargetGroup.Standalone);
            Assert.AreEqual(new[] { "CUSTOM_A", "CUSTOM_B", "OPEN_LOG" }, afterAdd);

            ScriptingDefineSymbols.RemoveScriptingDefineSymbol(BuildTargetGroup.Standalone, "OPEN_LOG");
            ScriptingDefineSymbols.RemoveScriptingDefineSymbol(BuildTargetGroup.Standalone, "OPEN_LOG");

            string[] afterRemove = ScriptingDefineSymbols.GetScriptingDefineSymbols(BuildTargetGroup.Standalone);
            Assert.AreEqual(new[] { "CUSTOM_A", "CUSTOM_B" }, afterRemove);
        }

        [Test]
        public void Close_RemovesStrayRuntimePanelsWithUndo_AndPreservesBusinessObjects_WithoutAutoSavingScene()
        {
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            string scenePath = mTempAssetFolder + "/TempScene_Undo.unity";

            // 1. 纯净独立残留的 ZMDebugViewer（未激活也应被安全清理）
            GameObject strayViewer = new GameObject("ZMDebugViewer");
            strayViewer.AddComponent<ZMDebugViewer>();
            strayViewer.SetActive(false);

            // 2. 带额外业务组件的宿主对象（绝不可连带销毁）
            GameObject withExtraComponent = new GameObject("ViewerWithExtraComp");
            withExtraComponent.AddComponent<ZMDebugViewer>();
            withExtraComponent.AddComponent<BoxCollider>();

            // 3. 带子对象的宿主对象（绝不可连带销毁）
            GameObject withChild = new GameObject("ViewerWithChild");
            withChild.AddComponent<ZMDebugViewer>();
            GameObject child = new GameObject("BusinessChild");
            child.transform.SetParent(withChild.transform);

            Assert.IsTrue(EditorSceneManager.SaveScene(scene, scenePath));
            string savedContentBefore = File.ReadAllText(scenePath, Encoding.UTF8);

            LogAssert.ignoreFailingMessages = true;
            try
            {
                LogEditor.CloseLogSystemInScenes(new[] { scene }, updateDefineSymbols: false);
            }
            finally
            {
                LogAssert.ignoreFailingMessages = false;
            }

            Assert.IsTrue(strayViewer == null, "独立残留的 ZMDebugViewer 对象应被安全移除");
            Assert.IsTrue(withExtraComponent != null, "挂有额外业务组件的对象应保留并提示");
            Assert.IsTrue(withChild != null, "带有子对象的宿主应保留并提示");
            Assert.IsTrue(scene.isDirty);
            Assert.AreEqual(savedContentBefore, File.ReadAllText(scenePath, Encoding.UTF8), "关闭菜单不得静默保存场景文件");

            Undo.PerformUndo();
            Assert.AreEqual(3, LogEditor.FindRuntimeDebugPanelsInScene(scene).Count, "Undo 应能恢复被移除的残留面板对象");
        }

        [Test]
        public void MultiSceneClose_OnlyMarksModifiedSceneDirty()
        {
            Scene sceneA = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            string pathA = mTempAssetFolder + "/MultiA.unity";
            Assert.IsTrue(EditorSceneManager.SaveScene(sceneA, pathA));

            Scene sceneB = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            string pathB = mTempAssetFolder + "/MultiB.unity";
            GameObject stray = new GameObject("ZMDebugViewer");
            stray.AddComponent<ZMDebugViewer>();
            SceneManager.MoveGameObjectToScene(stray, sceneB);
            Assert.IsTrue(EditorSceneManager.SaveScene(sceneB, pathB));

            Assert.IsFalse(sceneA.isDirty);
            Assert.IsFalse(sceneB.isDirty);

            LogEditor.CloseLogSystemInScenes(new[] { sceneA, sceneB }, updateDefineSymbols: false);

            Assert.IsFalse(sceneA.isDirty, "未包含残留调试面板的场景 A 不应被标脏");
            Assert.IsTrue(sceneB.isDirty, "移除了残留调试面板的场景 B 应被标脏");
            Assert.AreEqual(0, LogEditor.FindRuntimeDebugPanelsInScene(sceneB).Count);
        }

        [Test]
        public void BuildValidator_DetectsResidualViewerInSecondUnloadedScene_MacroAndBuildInfo()
        {
            // 第 1 个构建场景：干净
            Scene scene1 = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            string scene1Path = mTempAssetFolder + "/BuildScene1_Clean.unity";
            Assert.IsTrue(EditorSceneManager.SaveScene(scene1, scene1Path));

            // 第 2 个构建场景：包含未激活的 ZMDebugViewer，然后卸载（只留第 1 个打开）
            Scene scene2 = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            GameObject inst = new GameObject("HiddenViewerInScene2");
            inst.AddComponent<ZMDebugViewer>();
            inst.SetActive(false);
            SceneManager.MoveGameObjectToScene(inst, scene2);
            string scene2Path = mTempAssetFolder + "/BuildScene2_Residual.unity";
            Assert.IsTrue(EditorSceneManager.SaveScene(scene2, scene2Path));
            EditorSceneManager.CloseScene(scene2, removeScene: true);

            // 模拟残留构建机信息的临时 build_info 文件
            string tempBuildInfo = Path.Combine(Path.GetTempPath(), "zm_build_info_" + Guid.NewGuid().ToString("N"));
            File.WriteAllText(tempBuildInfo, "Build from DEV-PC-007 at 2026-12-22 10:00:00", Encoding.UTF8);

            try
            {
                ScriptingDefineSymbols.AddScriptingDefineSymbol(BuildTargetGroup.Android, LogEditor.OpenLogSymbol);

                // 1. 正式发布检查：应同时发现 OPEN_LOG、第 2 个未打开场景中的未激活 ZMDebugViewer、以及 build_info 残留
                LogBuildValidationResult releaseResult = LogBuildValidator.ValidateBuild(
                    BuildTarget.Android,
                    BuildTargetGroup.Android,
                    new[] { scene1Path, scene2Path },
                    isReleaseBuild: true,
                    buildInfoFilePath: tempBuildInfo);

                Assert.IsTrue(releaseResult.HasErrors);
                Assert.IsTrue(releaseResult.OpenLogEnabled);
                Assert.AreEqual(1, releaseResult.ResidualDebugPanels.Count);
                Assert.AreEqual(scene2Path, releaseResult.ResidualDebugPanels[0].ScenePath);
                Assert.AreEqual("HiddenViewerInScene2", releaseResult.ResidualDebugPanels[0].ObjectPath);
                Assert.IsFalse(releaseResult.ResidualDebugPanels[0].IsActive);
                Assert.IsNotNull(releaseResult.BuildInfoIssue);

                // 2. 普通测试构建（OPEN_LOG 开启）：不阻断、不告警
                LogBuildValidationResult testBuildResult = LogBuildValidator.ValidateBuild(
                    BuildTarget.Android,
                    BuildTargetGroup.Android,
                    new[] { scene1Path, scene2Path },
                    isReleaseBuild: false,
                    buildInfoFilePath: tempBuildInfo);

                Assert.IsFalse(testBuildResult.HasErrors);
                Assert.IsFalse(testBuildResult.HasWarnings);

                // 3. 普通构建（OPEN_LOG 关闭，但面板仍在）：给出明确告警但不阻断
                ScriptingDefineSymbols.RemoveScriptingDefineSymbol(BuildTargetGroup.Android, LogEditor.OpenLogSymbol);
                LogBuildValidationResult mismatchResult = LogBuildValidator.ValidateBuild(
                    BuildTarget.Android,
                    BuildTargetGroup.Android,
                    new[] { scene1Path, scene2Path },
                    isReleaseBuild: false,
                    buildInfoFilePath: tempBuildInfo);

                Assert.IsFalse(mismatchResult.HasErrors);
                Assert.IsTrue(mismatchResult.HasWarnings);
                StringAssert.Contains(scene2Path, mismatchResult.FormatReport());
            }
            finally
            {
                if (File.Exists(tempBuildInfo))
                {
                    File.Delete(tempBuildInfo);
                }
            }
        }

        [Test]
        public void BuildValidator_HandlesActualCustomScenesNestedPrefabsUnverifiableAssetsAndExtraDefines()
        {
            // 场景 A：干净；场景 B：通过两层嵌套 Prefab 包含未激活 ZMDebugViewer
            Scene cleanScene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            string cleanScenePath = mTempAssetFolder + "/CustomCleanScene.unity";
            Assert.IsTrue(EditorSceneManager.SaveScene(cleanScene, cleanScenePath));

            GameObject innerRoot = new GameObject("InnerNestedWrapper");
            GameObject viewerChild = new GameObject("EmbeddedViewer");
            viewerChild.AddComponent<ZMDebugViewer>();
            viewerChild.SetActive(false);
            viewerChild.transform.SetParent(innerRoot.transform);
            string innerPrefabPath = mTempAssetFolder + "/InnerNested.prefab";
            GameObject innerPrefab = PrefabUtility.SaveAsPrefabAsset(innerRoot, innerPrefabPath);
            UnityEngine.Object.DestroyImmediate(innerRoot);

            GameObject outerRoot = new GameObject("OuterNestedWrapper");
            GameObject innerInst = (GameObject)PrefabUtility.InstantiatePrefab(innerPrefab);
            innerInst.transform.SetParent(outerRoot.transform);
            string outerPrefabPath = mTempAssetFolder + "/OuterNested.prefab";
            GameObject outerPrefab = PrefabUtility.SaveAsPrefabAsset(outerRoot, outerPrefabPath);
            UnityEngine.Object.DestroyImmediate(outerRoot);

            Scene nestedScene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            PrefabUtility.InstantiatePrefab(outerPrefab, nestedScene);
            string nestedScenePath = mTempAssetFolder + "/CustomNestedScene.unity";
            Assert.IsTrue(EditorSceneManager.SaveScene(nestedScene, nestedScenePath));

            // 卸载 nestedScene，回到 cleanScene
            EditorSceneManager.OpenScene(cleanScenePath, OpenSceneMode.Single);

            ScriptingDefineSymbols.RemoveScriptingDefineSymbol(BuildTargetGroup.Standalone, LogEditor.OpenLogSymbol);
            string cleanBuildInfo = Path.Combine(Path.GetTempPath(), "zm_clean_bi_" + Guid.NewGuid().ToString("N"));
            File.WriteAllText(cleanBuildInfo, string.Empty, Encoding.UTF8);

            // 1. 仅传入实际干净构建场景 -> 检查通过
            LogBuildValidationResult cleanOnly = LogBuildValidator.ValidateReleaseBuild(
                BuildTarget.StandaloneWindows64,
                new[] { cleanScenePath },
                cleanBuildInfo);
            Assert.IsFalse(cleanOnly.HasErrors);
            Assert.IsFalse(cleanOnly.HasUnverifiableAssets);

            // 2. 传入两层嵌套 Prefab 场景 -> 离线检查必须检出并阻断正式发布
            LogBuildValidationResult nestedResult = LogBuildValidator.ValidateReleaseBuild(
                BuildTarget.StandaloneWindows64,
                new[] { cleanScenePath, nestedScenePath },
                cleanBuildInfo);
            Assert.IsTrue(nestedResult.HasErrors);
            Assert.AreEqual(1, nestedResult.ResidualDebugPanels.Count);
            Assert.AreEqual(nestedScenePath, nestedResult.ResidualDebugPanels[0].ScenePath);

            // 3. 额外自定义宏 extraScriptingDefines 含 OPEN_LOG -> 应合并识别并阻断
            LogBuildValidationResult extraMacroResult = LogBuildValidator.ValidateReleaseBuild(
                BuildTarget.StandaloneWindows64,
                new[] { cleanScenePath },
                cleanBuildInfo,
                extraScriptingDefines: new[] { "OPEN_LOG" });
            Assert.IsTrue(extraMacroResult.HasErrors);
            Assert.IsTrue(extraMacroResult.OpenLogEnabled);

            // 4. 无法读取/不存在场景 -> 明确标记为 UnverifiableAssets 并在正式发布下阻断
            string missingScenePath = mTempAssetFolder + "/DoesNotExist.unity";
            LogBuildValidationResult unverifiableResult = LogBuildValidator.ValidateReleaseBuild(
                BuildTarget.StandaloneWindows64,
                new[] { missingScenePath },
                cleanBuildInfo);
            Assert.IsTrue(unverifiableResult.HasErrors);
            Assert.IsTrue(unverifiableResult.HasUnverifiableAssets);

            // 5. OnProcessScene 非构建回调（report == null）必须直接跳过不抛异常
            LogBuildValidator validator = new LogBuildValidator();
            Assert.DoesNotThrow(() => validator.OnProcessScene(EditorSceneManager.GetActiveScene(), null));

            // 6. OnPreprocessBuild 仅检查平台宏与 build_info
            LogBuildValidationResult platformOnly = LogBuildValidator.ValidatePlatformAndBuildInfo(
                BuildTarget.StandaloneWindows64,
                BuildTargetGroup.Standalone,
                isReleaseBuild: true,
                buildInfoFilePath: cleanBuildInfo,
                extraScriptingDefines: null);
            Assert.IsFalse(platformOnly.HasErrors);

            // 7. ValidateBuildPlayerOptions 组合验证
            BuildPlayerOptions onlyExtraOpenLog = new BuildPlayerOptions
            {
                target = BuildTarget.StandaloneWindows64,
                scenes = new[] { cleanScenePath },
                extraScriptingDefines = new[] { "OPEN_LOG" }
            };
            LogBuildValidationResult testWithExtraLog = LogBuildValidator.ValidateBuildPlayerOptions(onlyExtraOpenLog, buildInfoFilePath: cleanBuildInfo);
            Assert.IsFalse(testWithExtraLog.IsReleaseBuild);
            Assert.IsTrue(testWithExtraLog.OpenLogEnabled);
            Assert.IsFalse(testWithExtraLog.HasErrors, "普通测试包通过 extraScriptingDefines 开日志应允许通过");

            BuildPlayerOptions onlyExtraRelease = new BuildPlayerOptions
            {
                target = BuildTarget.StandaloneWindows64,
                scenes = new[] { cleanScenePath },
                extraScriptingDefines = new[] { LogBuildValidator.ReleaseBuildDefineSymbol }
            };
            LogBuildValidationResult cleanExtraRelease = LogBuildValidator.ValidateBuildPlayerOptions(onlyExtraRelease, buildInfoFilePath: cleanBuildInfo);
            Assert.IsTrue(cleanExtraRelease.IsReleaseBuild);
            Assert.IsFalse(cleanExtraRelease.HasErrors, "干净场景 + 仅额外宏声明正式发布应通过");

            BuildPlayerOptions bothExtraDefines = new BuildPlayerOptions
            {
                target = BuildTarget.StandaloneWindows64,
                scenes = new[] { cleanScenePath },
                extraScriptingDefines = new[] { LogBuildValidator.ReleaseBuildDefineSymbol, "OPEN_LOG" }
            };
            LogBuildValidationResult conflictExtraRelease = LogBuildValidator.ValidateBuildPlayerOptions(bothExtraDefines, buildInfoFilePath: cleanBuildInfo);
            Assert.IsTrue(conflictExtraRelease.IsReleaseBuild);
            Assert.IsTrue(conflictExtraRelease.HasErrors, "正式发布同时存在额外宏 OPEN_LOG 必须阻断");

            BuildPlayerOptions nestedExtraRelease = new BuildPlayerOptions
            {
                target = BuildTarget.StandaloneWindows64,
                scenes = new[] { cleanScenePath, nestedScenePath },
                extraScriptingDefines = new[] { LogBuildValidator.ReleaseBuildDefineSymbol }
            };
            LogBuildValidationResult nestedReleaseRes = LogBuildValidator.ValidateBuildPlayerOptions(nestedExtraRelease, buildInfoFilePath: cleanBuildInfo);
            Assert.IsTrue(nestedReleaseRes.HasErrors, "实际第二场景残留嵌套调试面板在正式发布必须阻断");

            // 8. ExecuteBuildWithValidation / IsBuildSucceeded / ThrowIfBuildNotSucceeded
            bool executorCalledOnPrecheckFail = false;
            Assert.Throws<UnityEditor.Build.BuildFailedException>(() =>
            {
                LogBuildValidator.ExecuteBuildWithValidation(
                    bothExtraDefines,
                    explicitReleaseOverride: true,
                    _ =>
                    {
                        executorCalledOnPrecheckFail = true;
                        return null;
                    },
                    out _,
                    buildInfoFilePath: cleanBuildInfo);
            });
            Assert.IsFalse(executorCalledOnPrecheckFail, "预检失败时不得进入真实 BuildPipeline");

            LogAssert.ignoreFailingMessages = true;
            try
            {
                UnityEditor.Build.Reporting.BuildReport nullReport = LogBuildValidator.ExecuteBuildWithValidation(
                    onlyExtraRelease,
                    explicitReleaseOverride: true,
                    _ => null,
                    out bool succeededOnNull,
                    buildInfoFilePath: cleanBuildInfo);
                Assert.IsNull(nullReport);
                Assert.IsFalse(succeededOnNull, "无 BuildReport 时不得判为构建成功");
                Assert.Throws<UnityEditor.Build.BuildFailedException>(() => LogBuildValidator.ThrowIfBuildNotSucceeded(null));
            }
            finally
            {
                LogAssert.ignoreFailingMessages = false;
            }

            if (File.Exists(cleanBuildInfo))
            {
                File.Delete(cleanBuildInfo);
            }
        }
    }
}
