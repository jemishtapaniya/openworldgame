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

        /// <summary>
        /// Converts imported FBX Standard materials to active URP/Lit shader while preserving
        /// colors and textures so FBX assets never render pink/magenta in URP.
        /// </summary>
        public static void UpgradeMaterialsToUrp(GameObject root)
        {
            if (root == null) return;
            Shader lit = FindLitShader();
            if (lit == null) return;

            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
            for (int r = 0; r < renderers.Length; r++)
            {
                Renderer rend = renderers[r];
                if (rend == null) continue;
                Material[] mats = rend.sharedMaterials;
                bool changed = false;
                for (int i = 0; i < mats.Length; i++)
                {
                    Material old = mats[i];
                    if (old == null) continue;
                    if (old.shader != null && old.shader.name.Contains("Universal Render Pipeline")) continue;

                    Color col = old.HasProperty("_BaseColor") ? old.GetColor("_BaseColor")
                              : (old.HasProperty("_Color") ? old.color : Color.white);
                    Texture tex = old.HasProperty("_BaseMap") ? old.GetTexture("_BaseMap")
                                : (old.HasProperty("_MainTex") ? old.mainTexture : null);

                    Material upgraded = CreateSafeMaterial(lit);
                    upgraded.enableInstancing = true;
                    if (upgraded.HasProperty("_BaseColor")) upgraded.SetColor("_BaseColor", col);
                    upgraded.color = col;
                    if (tex != null)
                    {
                        if (upgraded.HasProperty("_BaseMap")) upgraded.SetTexture("_BaseMap", tex);
                        upgraded.mainTexture = tex;
                    }
                    if (upgraded.HasProperty("_Smoothness")) upgraded.SetFloat("_Smoothness", 0.55f);
                    mats[i] = upgraded;
                    changed = true;
                }
                if (changed) rend.sharedMaterials = mats;
            }
        }

        /// <summary>
        /// Instantiates an FBX model from Resources, upgrades its materials to URP, removes stray
        /// colliders, scales it to real-world meters, and seats its base squarely on local Y = 0.
        /// </summary>
        public static GameObject InstantiateNormalizedModel(string resourcePath, Transform parent, float targetSizeMeters, bool matchHeight = false)
        {
            GameObject prefab = Resources.Load<GameObject>(resourcePath);
            if (prefab == null) return null;

            GameObject instance = Object.Instantiate(prefab, parent, false);
            instance.name = prefab.name + "_FBX";
            instance.transform.localPosition = Vector3.zero;
            instance.transform.localRotation = Quaternion.identity;

            Collider[] cols = instance.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < cols.Length; i++) Object.Destroy(cols[i]);

            UpgradeMaterialsToUrp(instance);

            Renderer[] rends = instance.GetComponentsInChildren<Renderer>(true);
            if (rends.Length > 0)
            {
                Bounds b = rends[0].bounds;
                for (int i = 1; i < rends.Length; i++) b.Encapsulate(rends[i].bounds);

                float currentSize = matchHeight ? b.size.y : Mathf.Max(b.size.x, b.size.z);
                if (currentSize > 0.001f)
                {
                    float scaleFactor = targetSizeMeters / currentSize;
                    instance.transform.localScale *= scaleFactor;

                    // Re-measure to seat bottom flush on Y = 0 and align forward along +Z
                    b = rends[0].bounds;
                    for (int i = 1; i < rends.Length; i++) b.Encapsulate(rends[i].bounds);
                    if (!matchHeight && b.size.x > b.size.z * 1.3f)
                    {
                        instance.transform.localRotation = Quaternion.Euler(0f, 90f, 0f);
                        b = rends[0].bounds;
                        for (int i = 1; i < rends.Length; i++) b.Encapsulate(rends[i].bounds);
                    }

                    Vector3 worldBottomOffset = new Vector3(0f, parent.position.y - b.min.y, 0f);
                    instance.transform.position += worldBottomOffset;
                }
            }

            return instance;
        }
    }
}
