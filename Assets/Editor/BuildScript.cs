using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Sectoroid.EditorTools
{
    /// <summary>Batch entry point: makes the one scene if it is missing, then builds the Windows player.</summary>
    public static class BuildScript
    {
        const string ScenePath = "Assets/Scenes/Main.unity";
        const string OutPath = "Build/Windows/Sectoroid.exe";

        [MenuItem("Sectoroid/Build Windows")]
        public static void BuildWindows()
        {
            EnsurePipeline();
            EnsureScene();
            PlayerSettings.companyName = "MindAttic";
            PlayerSettings.productName = "Sectoroid";
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.defaultScreenWidth = 1280;
            PlayerSettings.defaultScreenHeight = 720;
            PlayerSettings.resizableWindow = true;
            PlayerSettings.runInBackground = true;

            var options = new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = OutPath,
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.None
            };
            BuildReport report = BuildPipeline.BuildPlayer(options);
            Debug.Log("[Sectoroid] build " + report.summary.result + " -> " + OutPath + " (" + report.summary.totalSize + " bytes)");
            if (Application.isBatchMode)
                EditorApplication.Exit(report.summary.result == BuildResult.Succeeded ? 0 : 1);
        }

        const string PipelinePath = "Assets/Settings/SectoroidURP.asset";
        const string RendererPath = "Assets/Settings/SectoroidURP_Renderer.asset";
        const string PostProcessDataPath = "Packages/com.unity.render-pipelines.universal/Runtime/Data/PostProcessData.asset";

        /// <summary>
        /// Unity 7 has no built-in render pipeline: with no pipeline asset assigned, cameras (and the IMGUI
        /// overlay the game draws through) render nothing and the window stays black. Make a URP asset and
        /// assign it to Graphics and every quality level.
        /// </summary>
        [MenuItem("Sectoroid/Ensure Render Pipeline")]
        public static void EnsurePipeline()
        {
            var asset = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(PipelinePath);
            if (asset == null)
            {
                Directory.CreateDirectory("Assets/Settings");
                var data = ScriptableObject.CreateInstance<UniversalRendererData>();
                AssetDatabase.CreateAsset(data, RendererPath);
                asset = UniversalRenderPipelineAsset.Create(data);
                AssetDatabase.CreateAsset(asset, PipelinePath);
            }
            // Without post-process data URP turns post-processing off, and Modern mode's bloom never runs.
            var renderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(RendererPath);
            if (renderer != null && renderer.postProcessData == null)
            {
                renderer.postProcessData = AssetDatabase.LoadAssetAtPath<PostProcessData>(PostProcessDataPath);
                if (renderer.postProcessData == null) Debug.LogError("[Sectoroid] URP PostProcessData not found at " + PostProcessDataPath);
                EditorUtility.SetDirty(renderer);
            }
            GraphicsSettings.defaultRenderPipeline = asset;
            int current = QualitySettings.GetQualityLevel();
            for (int i = 0; i < QualitySettings.names.Length; i++)
            {
                QualitySettings.SetQualityLevel(i, false);
                QualitySettings.renderPipeline = asset;
            }
            QualitySettings.SetQualityLevel(current, false);
            AssetDatabase.SaveAssets();
            Debug.Log("[Sectoroid] render pipeline: " + PipelinePath);
        }

        /// <summary>Batch entry: assign the pipeline, then quit.</summary>
        public static void EnsurePipelineAndExit()
        {
            EnsurePipeline();
            EnsureScene();
            AssetDatabase.SaveAssets();
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }

        static void EnsureScene()
        {
            if (!File.Exists(ScenePath))
            {
                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                var cam = new GameObject("Camera") { tag = "MainCamera" };
                Camera c = cam.AddComponent<Camera>();
                c.orthographic = true;
                c.clearFlags = CameraClearFlags.SolidColor;
                c.backgroundColor = Color.black;
                cam.AddComponent<AudioListener>();
                new GameObject("Sectoroid").AddComponent<SectoroidGameManager>();
                Directory.CreateDirectory("Assets/Scenes");
                EditorSceneManager.SaveScene(scene, ScenePath);
            }
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
        }
    }
}
