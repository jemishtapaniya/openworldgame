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
            EnsureShaderKeepMaterials();
            EnsureMainScene();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[SceneSetupTool] Main.unity and URP pipeline configured.");
        }

        /// <summary>
        /// Saves lightweight material assets in Resources/ShaderKeep so Unity includes URP/Lit
        /// and Particles/Unlit without adding them to m_AlwaysIncludedShaders (which explodes
        /// shader variant compilation to 6+ hours on CI).
        /// </summary>
        public static void EnsureShaderKeepMaterials()
        {
            string resDir = "Assets/_Project/Resources/ShaderKeep";
            if (!Directory.Exists(resDir)) Directory.CreateDirectory(resDir);

            CreateKeepMaterial(resDir + "/Keep_URP_Lit.mat", "Universal Render Pipeline/Lit", new Color(0.8f, 0.8f, 0.8f), transparent: false);
            CreateKeepMaterial(resDir + "/Keep_URP_Lit_Transparent.mat", "Universal Render Pipeline/Lit", new Color(0.2f, 0.3f, 0.35f, 0.4f), transparent: true);
            CreateKeepMaterial(resDir + "/Keep_URP_Particles.mat", "Universal Render Pipeline/Particles/Unlit", new Color(0.8f, 0.85f, 0.95f, 0.5f), transparent: true);
            CreateKeepMaterial(resDir + "/Keep_Skybox_Procedural.mat", "Skybox/Procedural", Color.white, transparent: false);
        }

        private static void CreateKeepMaterial(string assetPath, string shaderName, Color color, bool transparent)
        {
            if (AssetDatabase.LoadAssetAtPath<Material>(assetPath) != null) return;
            Shader sh = Shader.Find(shaderName);
            if (sh == null) return;

            Material m = new Material(sh);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
            m.color = color;
            m.enableInstancing = true;
            if (transparent && m.HasProperty("_Surface"))
            {
                m.SetFloat("_Surface", 1f);
                m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            }
            AssetDatabase.CreateAsset(m, assetPath);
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

            // Enable per-pixel additional lights (up to 8) so headlights, brake lights,
            // indicators, and night streetlights actually illuminate the asphalt road on Android.
            SerializedObject urpSo = new SerializedObject(urp);
            var addMode = urpSo.FindProperty("m_AdditionalLightsRenderingMode");
            if (addMode != null) addMode.intValue = 1; // PerPixel
            var addLimit = urpSo.FindProperty("m_AdditionalLightsPerObjectLimit");
            if (addLimit != null) addLimit.intValue = 8;
            var mainShadows = urpSo.FindProperty("m_MainLightShadowsSupported");
            if (mainShadows != null) mainShadows.boolValue = true;
            urpSo.ApplyModifiedPropertiesWithoutUndo();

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
