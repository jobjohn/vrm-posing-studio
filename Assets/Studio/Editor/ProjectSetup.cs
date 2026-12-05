using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace PosingStudio.EditorTools
{
    /// <summary>
    /// プロジェクトの初期設定とビルドをバッチモードから実行するためのエディタ拡張。
    ///   Unity.exe -batchmode -quit -projectPath . -executeMethod PosingStudio.EditorTools.ProjectSetup.Setup
    ///   Unity.exe -batchmode -quit -projectPath . -executeMethod PosingStudio.EditorTools.ProjectSetup.Build
    /// </summary>
    public static class ProjectSetup
    {
        const string ScenePath = "Assets/Studio/Scenes/Main.unity";
        const string PipelinePath = "Assets/Settings/PC_RPAsset.asset";
        const string BuildPath = "Build/VRoidPosingStudio.exe";

        // 実行時に Shader.Find で読まれるシェーダー。ビルドに必ず含める
        static readonly string[] AlwaysIncludedShaders =
        {
            "VRM10/Universal Render Pipeline/MToon10",
            "Universal Render Pipeline/Lit",
            "Universal Render Pipeline/Unlit",
            "UniGLTF/UniUnlit",
        };

        [MenuItem("Posing Studio/Setup Project")]
        public static void Setup()
        {
            SetupPipeline();
            SetupShaders();
            SetupPlayer();
            SetupScene();
            AssetDatabase.SaveAssets();
            Debug.Log("[PosingStudio] Setup finished");
        }

        static void SetupPipeline()
        {
            var asset = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(PipelinePath);
            if (asset == null)
            {
                Debug.LogError("[PosingStudio] URP asset not found: " + PipelinePath);
                return;
            }
            asset.msaaSampleCount = 4;
            asset.supportsHDR = true;
            asset.shadowDistance = 20f;
            asset.shadowCascadeCount = 2;
            asset.mainLightShadowmapResolution = 4096;
            EditorUtility.SetDirty(asset);

            GraphicsSettings.defaultRenderPipeline = asset;
            var current = QualitySettings.GetQualityLevel();
            for (var i = 0; i < QualitySettings.names.Length; i++)
            {
                QualitySettings.SetQualityLevel(i, false);
                QualitySettings.renderPipeline = asset;
            }
            QualitySettings.SetQualityLevel(current, false);
        }

        static void SetupShaders()
        {
            var graphics = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/GraphicsSettings.asset").FirstOrDefault();
            if (graphics == null) return;
            var so = new SerializedObject(graphics);
            var list = so.FindProperty("m_AlwaysIncludedShaders");
            var existing = new HashSet<Shader>();
            for (var i = 0; i < list.arraySize; i++)
            {
                if (list.GetArrayElementAtIndex(i).objectReferenceValue is Shader s) existing.Add(s);
            }
            foreach (var name in AlwaysIncludedShaders)
            {
                var shader = Shader.Find(name);
                if (shader == null)
                {
                    Debug.LogWarning("[PosingStudio] Shader not found: " + name);
                    continue;
                }
                if (existing.Contains(shader)) continue;
                list.InsertArrayElementAtIndex(list.arraySize);
                list.GetArrayElementAtIndex(list.arraySize - 1).objectReferenceValue = shader;
            }
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        static void SetupPlayer()
        {
            PlayerSettings.companyName = "PosingStudio";
            PlayerSettings.productName = "VRoid Posing Studio";
            PlayerSettings.colorSpace = ColorSpace.Linear;
            PlayerSettings.runInBackground = true;
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.defaultScreenWidth = 1600;
            PlayerSettings.defaultScreenHeight = 900;
            PlayerSettings.resizableWindow = true;
            PlayerSettings.visibleInBackground = true;
            PlayerSettings.SetScriptingBackend(UnityEditor.Build.NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x);
            PlayerSettings.SetApiCompatibilityLevel(UnityEditor.Build.NamedBuildTarget.Standalone, ApiCompatibilityLevel.NET_Standard);

            // 新しい Input System のみを使う
            var playerSettings = Unsupported.GetSerializedAssetInterfaceSingleton("PlayerSettings");
            var so = new SerializedObject(playerSettings);
            var input = so.FindProperty("activeInputHandler");
            if (input != null)
            {
                input.intValue = 1;
                so.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        static void SetupScene()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ScenePath));
            if (!File.Exists(ScenePath))
            {
                // 中身はすべて StudioApp が実行時に組み立てる
                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                EditorSceneManager.SaveScene(scene, ScenePath);
            }
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
        }

        [MenuItem("Posing Studio/Build Windows Player")]
        public static void Build()
        {
            Setup();
            var options = new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = BuildPath,
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.None,
            };
            var report = BuildPipeline.BuildPlayer(options);
            Debug.Log($"[PosingStudio] Build result: {report.summary.result} ({report.summary.totalErrors} errors) -> {BuildPath}");
            if (Application.isBatchMode && report.summary.result != BuildResult.Succeeded)
            {
                EditorApplication.Exit(1);
            }
        }
    }
}
