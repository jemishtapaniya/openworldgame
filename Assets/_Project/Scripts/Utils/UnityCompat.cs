using UnityEngine;
using UnityEngine.Rendering;

namespace BusGame.Utils
{
    /// <summary>
    /// Compatibility helpers spanning Unity 2022 LTS and Unity 6 (6000.x) APIs.
    /// </summary>
    public static class UnityCompat
    {
        public static T FindFirstObject<T>() where T : Object
        {
#if UNITY_2023_1_OR_NEWER
            return Object.FindFirstObjectByType<T>();
#else
            return Object.FindObjectOfType<T>();
#endif
        }

        public static T[] FindAllObjects<T>() where T : Object
        {
#if UNITY_2023_1_OR_NEWER
            return Object.FindObjectsByType<T>(FindObjectsSortMode.None);
#else
            return Object.FindObjectsOfType<T>();
#endif
        }

        public static Vector3 GetVelocity(Rigidbody rb)
        {
#if UNITY_6000_0_OR_NEWER
            return rb.linearVelocity;
#else
            return rb.velocity;
#endif
        }

        public static void SetVelocity(Rigidbody rb, Vector3 value)
        {
#if UNITY_6000_0_OR_NEWER
            rb.linearVelocity = value;
#else
            rb.velocity = value;
#endif
        }

        public static void SetDrag(Rigidbody rb, float linearDrag, float angularDrag)
        {
#if UNITY_6000_0_OR_NEWER
            rb.linearDamping = linearDrag;
            rb.angularDamping = angularDrag;
#else
            rb.drag = linearDrag;
            rb.angularDrag = angularDrag;
#endif
        }

        /// <summary>
        /// Safely resolves a URP/Standard Lit shader on Android IL2CPP builds without returning null
        /// even when shader stripping is active.
        /// </summary>
        public static Shader FindLitShader()
        {
            if (GraphicsSettings.currentRenderPipeline != null &&
                GraphicsSettings.currentRenderPipeline.defaultMaterial != null &&
                GraphicsSettings.currentRenderPipeline.defaultMaterial.shader != null)
            {
                return GraphicsSettings.currentRenderPipeline.defaultMaterial.shader;
            }

            string[] candidates =
            {
                "Universal Render Pipeline/Lit",
                "Universal Render Pipeline/Simple Lit",
                "Standard",
                "Sprites/Default",
                "UI/Default"
            };

            for (int i = 0; i < candidates.Length; i++)
            {
                Shader s = Shader.Find(candidates[i]);
                if (s != null) return s;
            }

            return null;
        }

        public static Shader FindParticleShader()
        {
            string[] candidates =
            {
                "Universal Render Pipeline/Particles/Unlit",
                "Particles/Standard Unlit",
                "Sprites/Default"
            };
            for (int i = 0; i < candidates.Length; i++)
            {
                Shader s = Shader.Find(candidates[i]);
                if (s != null) return s;
            }
            return FindLitShader();
        }

        public static Material CreateSafeMaterial(Shader preferredShader = null)
        {
            Shader s = preferredShader != null ? preferredShader : FindLitShader();
            if (s != null)
            {
                return new Material(s);
            }

            if (GraphicsSettings.currentRenderPipeline != null &&
                GraphicsSettings.currentRenderPipeline.defaultMaterial != null)
            {
                return new Material(GraphicsSettings.currentRenderPipeline.defaultMaterial);
            }

            return new Material(Shader.Find("Hidden/Internal-Colored"));
        }

        public static Material CreateSafeLitMaterial(Color color, float smoothness = 0.25f, float metallic = 0f, bool instancing = true)
        {
            Material m = CreateSafeMaterial(FindLitShader());
            m.enableInstancing = instancing;
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
            m.color = color;
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smoothness);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metallic);
            return m;
        }
    }
}
