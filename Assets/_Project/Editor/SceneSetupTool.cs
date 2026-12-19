using System.IO;
using BusGame.Core;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace BusGame.Editor
{
    /// <summary>
    /// Editor utility that creates the URP pipeline assets, Main.unity scene,
    /// and configures EditorBuildSettings automatically.
    /// </summary>
    public static class SceneSetupTool
    {
        public const string MainScenePath = "Assets/_Project/Scenes/Main.unity";
        public const string UrpAssetPath = "Assets/_Project/Settings/URP_BusGame.asset";

        [MenuItem("BusGame/Setup Scene & URP Settings")]
        public static void SetupProjectSceneAndUrp()
        {
            EnsureFolders();
            EnsureUrpAsset();
            EnsureAlwaysIncludedShaders();
            EnsureMainScene();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[SceneSetupTool] Main.unity and URP pipeline configured.");
        }

        public static void EnsureAlwaysIncludedShaders()
        {
            string[] shaderNames =
            {
                "Universal Render Pipeline/Lit",
                "Universal Render Pipeline/Simple Lit",
                "Universal Render Pipeline/Particles/Unlit",
                "Skybox/Procedural",
                "Sprites/Default",
                "UI/Default"
            };

            Object[] graphicsAssets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/GraphicsSettings.asset");
            if (graphicsAssets == null || graphicsAssets.Length == 0) return;

            SerializedObject gs = new SerializedObject(graphicsAssets[0]);
            SerializedProperty list = gs.FindProperty("m_AlwaysIncludedShaders");
            if (list == null) return;

            for (int i = 0; i < shaderNames.Length; i++)
            {
                Shader sh = Shader.Find(shaderNames[i]);
                if (sh == null) continue;

                bool exists = false;
                for (int j = 0; j < list.arraySize; j++)
                {
                    if (list.GetArrayElementAtIndex(j).objectReferenceValue == sh)
                    {
                        exists = true;
                        break;
                    }
                }
                if (!exists)
                {
                    int idx = list.arraySize;
                    list.InsertArrayElementAtIndex(idx);
                    list.GetArrayElementAtIndex(idx).objectReferenceValue = sh;
                }
            }

            gs.ApplyModifiedProperties();
        }

        public static void EnsureFolders()
        {
            string[] dirs =
            {
                "Assets/_Project/Prefabs",
                "Assets/_Project/Materials",
                "Assets/_Project/Models",
                "Assets/_Project/Audio",
                "Assets/_Project/Scenes",
                "Assets/_Project/Settings",
                "Builds"
            };
            for (int i = 0; i < dirs.Length; i++)
            {
                if (!Directory.Exists(dirs[i])) Directory.CreateDirectory(dirs[i]);
            }
        }

        public static void EnsureUrpAsset()
        {
            UniversalRenderPipelineAsset urp = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(UrpAssetPath);
            if (urp == null)
            {
                var rendererData = ScriptableObject.CreateInstance<UniversalRendererData>();
                AssetDatabase.CreateAsset(rendererData, "Assets/_Project/Settings/URP_Renderer.asset");

                urp = UniversalRenderPipelineAsset.Create(rendererData);
                urp.supportsHDR = true;
                urp.msaaSampleCount = 2;
                urp.renderScale = 0.92f;
                urp.shadowDistance = 75f;
                urp.shadowCascadeCount = 2;
                AssetDatabase.CreateAsset(urp, UrpAssetPath);
            }

            GraphicsSettings.defaultRenderPipeline = urp;
            QualitySettings.renderPipeline = urp;
        }

        public static void EnsureMainScene()
        {
            if (!File.Exists(MainScenePath))
            {
                Scene scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
                GameObject bootstrap = new GameObject("GameBootstrapper");
                bootstrap.AddComponent<GameBootstrapper>();
                EditorSceneManager.SaveScene(scene, MainScenePath);
            }

            EditorBuildSettings.scenes = new[]
            {
                new EditorBuildSettingsScene(MainScenePath, true)
            };
        }
    }
}
