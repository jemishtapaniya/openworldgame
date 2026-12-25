using BusGame.Utils;
using UnityEngine;

namespace BusGame.Map
{
    /// <summary>
    /// Creates and caches GPU-instanced URP PBR materials with crisp procedural textures
    /// for asphalt roads, paved sidewalks, grass parks, reflective water, rooftops,
    /// building plinths, dead-end barricades, night light glow pools, and 4 architectural facades.
    /// </summary>
    public class MapMaterialLibrary
    {
        public Material GroundMaterial { get; private set; }
        public Material RoadMaterial { get; private set; }
        public Material JunctionAsphaltMaterial { get; private set; }
        public Material SidewalkMaterial { get; private set; }
        public Material WaterMaterial { get; private set; }
        public Material ParkMaterial { get; private set; }
        public Material TreeTrunkMaterial { get; private set; }
        public Material TreeFoliageMaterial { get; private set; }
        public Material StreetPoleMaterial { get; private set; }
        public Material StreetLampMaterial { get; private set; }
        public Material StreetLightPoolMaterial { get; private set; }
        public Material StreetLampHaloMaterial { get; private set; }
        public Material BarricadeMaterial { get; private set; }
        public Material BarricadeBeaconMaterial { get; private set; }
        public Material BuildingPlinthMaterial { get; private set; }
        public Material BuildingParapetMaterial { get; private set; }
        public Material BridgeConcreteMaterial { get; private set; }
        public Material BridgeShadowMaterial { get; private set; }
        public Material BridgeDrainMaterial { get; private set; }
        public Material[] BuildingFacadeMaterials { get; private set; }
        public Material RoofMaterial { get; private set; }
        public Material PropMetalMaterial { get; private set; }
        public Material PropWoodMaterial { get; private set; }
        public Material BusStopCanopyMaterial { get; private set; }
        public Material ShopAwningMaterialA { get; private set; }
        public Material ShopAwningMaterialB { get; private set; }
        public Material ShopGlassMaterial { get; private set; }
        public Material TreeFoliageLightMaterial { get; private set; }

        private static Shader FindUrpLitShader() => UnityCompat.FindLitShader();

        public MapMaterialLibrary()
        {
            Shader lit = FindUrpLitShader();

            GroundMaterial = CreateInstancedMaterial(lit, Color.white, 0.08f, 0f);
            GroundMaterial.mainTexture = LoadPbrOrFallback("PBR/ground_albedo", GenerateGroundTexture);
            TryAttachNormalMap(GroundMaterial, "PBR/ground_normal", 0.35f);

            RoadMaterial = CreateInstancedMaterial(lit, Color.white, 0.42f, 0f);
            RoadMaterial.mainTexture = LoadPbrOrFallback("PBR/asphalt_albedo", GenerateRoadTexture);
            if (RoadMaterial.HasProperty("_BumpMap"))
            {
                RoadMaterial.EnableKeyword("_NORMALMAP");
                RoadMaterial.SetTexture("_BumpMap", LoadPbrOrFallback("PBR/asphalt_normal", GenerateAsphaltNormalMap));
                if (RoadMaterial.HasProperty("_BumpScale")) RoadMaterial.SetFloat("_BumpScale", 0.60f);
            }

            // Plain unmarked tarmac for intersection aprons so lane dashes never overlap awkwardly
            JunctionAsphaltMaterial = CreateInstancedMaterial(lit, Color.white, 0.42f, 0f);
            JunctionAsphaltMaterial.mainTexture = GeneratePlainAsphaltTexture();

            SidewalkMaterial = CreateInstancedMaterial(lit, Color.white, 0.22f, 0f);
            SidewalkMaterial.mainTexture = LoadPbrOrFallback("PBR/sidewalk_albedo", GenerateSidewalkTexture);
            TryAttachNormalMap(SidewalkMaterial, "PBR/sidewalk_normal", 0.45f);

            PropMetalMaterial = CreateInstancedMaterial(lit, new Color(0.22f, 0.25f, 0.29f), 0.72f, 0.80f);
            PropWoodMaterial = CreateInstancedMaterial(lit, new Color(0.42f, 0.26f, 0.14f), 0.22f, 0f);
            BusStopCanopyMaterial = CreateInstancedMaterial(lit, new Color(0.12f, 0.38f, 0.66f), 0.56f, 0.24f);
            ShopAwningMaterialA = CreateInstancedMaterial(lit, new Color(0.76f, 0.24f, 0.18f), 0.18f, 0f);
            ShopAwningMaterialB = CreateInstancedMaterial(lit, new Color(0.14f, 0.46f, 0.42f), 0.18f, 0f);
            ShopGlassMaterial = CreateInstancedMaterial(lit, new Color(0.18f, 0.28f, 0.36f), 0.88f, 0.18f);
            TreeFoliageLightMaterial = CreateInstancedMaterial(lit, new Color(0.22f, 0.42f, 0.18f), 0.14f, 0f);

            WaterMaterial = CreateInstancedMaterial(lit, new Color(0.06f, 0.28f, 0.42f), 0.94f, 0.25f);
            ParkMaterial = CreateInstancedMaterial(lit, Color.white, 0.10f, 0f);
            ParkMaterial.mainTexture = GenerateGrassTexture();

            TreeTrunkMaterial = CreateInstancedMaterial(lit, new Color(0.29f, 0.21f, 0.14f), 0.08f, 0f);
            TreeFoliageMaterial = CreateInstancedMaterial(lit, new Color(0.16f, 0.34f, 0.15f), 0.12f, 0f);

            StreetPoleMaterial = CreateInstancedMaterial(lit, new Color(0.22f, 0.25f, 0.29f), 0.65f, 0.78f);
            StreetLampMaterial = CreateInstancedMaterial(lit, new Color(0.90f, 0.91f, 0.92f), 0.92f, 0.05f);

            Texture2D radialGlow = GenerateRadialGlowTexture();
            StreetLightPoolMaterial = CreateTransparentGlowMaterial(new Color(1f, 0.85f, 0.50f, 0f), radialGlow);
            StreetLampHaloMaterial = CreateTransparentGlowMaterial(new Color(1f, 0.92f, 0.68f, 0f), radialGlow);

            BarricadeMaterial = CreateInstancedMaterial(lit, Color.white, 0.25f, 0f);
            BarricadeMaterial.mainTexture = GenerateBarricadeStripeTexture();

            BarricadeBeaconMaterial = CreateInstancedMaterial(lit, new Color(1f, 0.35f, 0.05f), 0.85f, 0f);
            BarricadeBeaconMaterial.EnableKeyword("_EMISSION");
            if (BarricadeBeaconMaterial.HasProperty("_EmissionColor"))
                BarricadeBeaconMaterial.SetColor("_EmissionColor", new Color(1f, 0.32f, 0.04f) * 3.0f);

            BuildingPlinthMaterial = CreateInstancedMaterial(lit, new Color(0.26f, 0.27f, 0.29f), 0.20f, 0.05f);
            BuildingParapetMaterial = CreateInstancedMaterial(lit, new Color(0.56f, 0.55f, 0.52f), 0.18f, 0f);
            RoofMaterial = CreateInstancedMaterial(lit, new Color(0.32f, 0.33f, 0.35f), 0.16f, 0f);

            // Weathered poured architectural concrete PBR material for bridges (decks, girders, barriers, piers, caps)
            BridgeConcreteMaterial = CreateInstancedMaterial(lit, Color.white, 0.24f, 0.04f);
            BridgeConcreteMaterial.mainTexture = LoadPbrOrFallback("PBR/concrete_albedo", GenerateBridgeConcreteTexture);
            if (BridgeConcreteMaterial.HasProperty("_BumpMap"))
            {
                BridgeConcreteMaterial.EnableKeyword("_NORMALMAP");
                BridgeConcreteMaterial.SetTexture("_BumpMap", LoadPbrOrFallback("PBR/concrete_normal", GenerateConcreteNormalMap));
                if (BridgeConcreteMaterial.HasProperty("_BumpScale")) BridgeConcreteMaterial.SetFloat("_BumpScale", 0.55f);
            }

            BridgeDrainMaterial = CreateInstancedMaterial(lit, new Color(0.14f, 0.15f, 0.17f), 0.52f, 0.82f);

            // Soft translucent dark contact shadow strip placed under elevated bridge decks (cheap mobile depth!)
            BridgeShadowMaterial = CreateDarkShadowMaterial(new Color(0.02f, 0.03f, 0.05f, 0.38f));

            Color[] wallColors =
            {
                new Color(0.76f, 0.74f, 0.70f), // Muted architectural concrete
                new Color(0.60f, 0.40f, 0.33f), // Weathered terracotta brick
                new Color(0.54f, 0.63f, 0.72f), // Tinted reflective curtain-wall glass
                new Color(0.72f, 0.67f, 0.57f)  // Warm muted limestone
            };

            BuildingFacadeMaterials = new Material[wallColors.Length];
            for (int i = 0; i < wallColors.Length; i++)
            {
                Material mat = CreateInstancedMaterial(lit, Color.white, i == 2 ? 0.72f : 0.26f, i == 2 ? 0.25f : 0f);
                mat.mainTexture = GenerateFacadeTexture(wallColors[i], i == 2, seed: 100 + i * 31, out Texture2D emitTex);
                if (mat.HasProperty("_EmissionMap")) mat.SetTexture("_EmissionMap", emitTex);
                mat.EnableKeyword("_EMISSION");
                if (mat.HasProperty("_EmissionColor")) mat.SetColor("_EmissionColor", Color.black);
                BuildingFacadeMaterials[i] = mat;
            }
        }

        public void SetRoadWetness(float wetness01)
        {
            float smoothness = Mathf.Lerp(0.42f, 0.90f, Mathf.Clamp01(wetness01));
            if (RoadMaterial != null && RoadMaterial.HasProperty("_Smoothness"))
                RoadMaterial.SetFloat("_Smoothness", smoothness);
            if (JunctionAsphaltMaterial != null && JunctionAsphaltMaterial.HasProperty("_Smoothness"))
                JunctionAsphaltMaterial.SetFloat("_Smoothness", smoothness);
        }

        private static float SmoothRange(float edge0, float edge1, float x)
        {
            float t = Mathf.Clamp01((x - edge0) / Mathf.Max(0.0001f, edge1 - edge0));
            return t * t * (3f - 2f * t);
        }

        public void SetBuildingNightEmission(float nightFactor01)
        {
            if (BuildingFacadeMaterials != null)
            {
                // Multiplies against _EmissionMap so ONLY lit window panes glow warmly at night!
                float winStrength = SmoothRange(0.18f, 0.82f, nightFactor01) * 1.95f;
                Color emit = Color.white * winStrength;
                for (int i = 0; i < BuildingFacadeMaterials.Length; i++)
                {
                    BuildingFacadeMaterials[i].EnableKeyword("_EMISSION");
                    if (BuildingFacadeMaterials[i].HasProperty("_EmissionColor"))
                        BuildingFacadeMaterials[i].SetColor("_EmissionColor", emit);
                }
            }

            // Smooth dusk-to-sunrise ramp shared across ALL tiles & newly loaded chunks (0 in bright day -> 1 at dusk/night!)
            float lampFade = SmoothRange(0.12f, 0.56f, nightFactor01);

            if (StreetLampMaterial != null)
            {
                Color lampBase = Color.Lerp(new Color(0.88f, 0.90f, 0.92f), new Color(1f, 0.96f, 0.82f), lampFade);
                if (StreetLampMaterial.HasProperty("_BaseColor")) StreetLampMaterial.SetColor("_BaseColor", lampBase);
                StreetLampMaterial.color = lampBase;
                StreetLampMaterial.EnableKeyword("_EMISSION");
                if (StreetLampMaterial.HasProperty("_EmissionColor"))
                    StreetLampMaterial.SetColor("_EmissionColor", new Color(1f, 0.88f, 0.56f) * (lampFade * 6.5f));
            }

            if (StreetLightPoolMaterial != null)
            {
                Color poolCol = new Color(1f, 0.85f, 0.50f, lampFade * 0.44f);
                if (StreetLightPoolMaterial.HasProperty("_BaseColor")) StreetLightPoolMaterial.SetColor("_BaseColor", poolCol);
                StreetLightPoolMaterial.color = poolCol;
            }

            if (StreetLampHaloMaterial != null)
            {
                Color haloCol = new Color(1f, 0.92f, 0.68f, lampFade * 0.72f);
                if (StreetLampHaloMaterial.HasProperty("_BaseColor")) StreetLampHaloMaterial.SetColor("_BaseColor", haloCol);
                StreetLampHaloMaterial.color = haloCol;
            }
        }

        private static Texture2D LoadPbrOrFallback(string resourcePath, System.Func<Texture2D> fallback)
        {
            Texture2D tex = Resources.Load<Texture2D>(resourcePath);
            if (tex != null) return tex;
            return fallback();
        }

        private static void TryAttachNormalMap(Material mat, string resourcePath, float scale)
        {
            if (mat == null || !mat.HasProperty("_BumpMap")) return;
            Texture2D normal = Resources.Load<Texture2D>(resourcePath);
            if (normal == null) return;
            mat.EnableKeyword("_NORMALMAP");
            mat.SetTexture("_BumpMap", normal);
            if (mat.HasProperty("_BumpScale")) mat.SetFloat("_BumpScale", scale);
        }

        private static Material CreateInstancedMaterial(Shader shader, Color color, float smoothness, float metallic)
        {
            Material mat = UnityCompat.CreateSafeMaterial(shader);
            mat.enableInstancing = true;
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
            mat.color = color;
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", metallic);
            return mat;
        }

        private static Material CreateTransparentGlowMaterial(Color tint, Texture2D tex)
        {
            Shader s = UnityCompat.FindParticleShader();
            Material mat = UnityCompat.CreateSafeMaterial(s);
            mat.mainTexture = tex;
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", tint);
            mat.color = tint;
            if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
            if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", 2f); // Additive blend
            if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 0f);
            if (mat.HasProperty("_Cull")) mat.SetInt("_Cull", (int)UnityEngine.Rendering.CullMode.Off);
            if (mat.HasProperty("_SrcBlend")) mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            if (mat.HasProperty("_DstBlend")) mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.One);
            mat.SetOverrideTag("RenderType", "Transparent");
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent + 2;
            return mat;
        }

        private static Material CreateDarkShadowMaterial(Color tint)
        {
            Shader s = UnityCompat.FindParticleShader();
            Material mat = UnityCompat.CreateSafeMaterial(s);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", tint);
            mat.color = tint;
            if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
            if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", 0f); // Alpha blend
            if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 0f);
            if (mat.HasProperty("_Cull")) mat.SetInt("_Cull", (int)UnityEngine.Rendering.CullMode.Off);
            if (mat.HasProperty("_SrcBlend")) mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            if (mat.HasProperty("_DstBlend")) mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            mat.SetOverrideTag("RenderType", "Transparent");
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            return mat;
        }

        private static Texture2D GenerateBridgeConcreteTexture()
        {
            const int s = 256;
            var tex = new Texture2D(s, s, TextureFormat.RGBA32, true)
            {
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear
            };
            var px = new Color[s * s];
            var rng = new System.Random(421);
            for (int y = 0; y < s; y++)
            {
                bool horizSeam = (y % 64) == 0 || (y % 64) == 1;
                for (int x = 0; x < s; x++)
                {
                    bool vertSeam = (x % 128) == 0;
                    float noise = ((float)rng.NextDouble() - 0.5f) * 0.08f;
                    // Subtle vertical rainwater streak weathering
                    float streak = Mathf.Sin(x * 0.17f) * 0.015f + Mathf.Sin(x * 0.53f) * 0.01f;
                    float baseV = 0.56f + noise + (y < 90 ? streak : 0f);
                    if (horizSeam || vertSeam) baseV -= 0.10f;
                    baseV = Mathf.Clamp(baseV, 0.25f, 0.80f);
                    px[y * s + x] = new Color(baseV, baseV * 0.995f, baseV * 0.97f, 1f);
                }
            }
            tex.SetPixels(px);
            tex.Apply();
            return tex;
        }

        private static Texture2D GenerateConcreteNormalMap()
        {
            const int s = 128;
            var tex = new Texture2D(s, s, TextureFormat.RGBA32, true, true)
            {
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear
            };
            var px = new Color[s * s];
            var rng = new System.Random(422);
            for (int y = 0; y < s; y++)
            {
                float seamNy = (y % 32) == 0 ? 0.36f : 0.5f;
                for (int x = 0; x < s; x++)
                {
                    float nx = 0.5f + ((float)rng.NextDouble() - 0.5f) * 0.16f;
                    float ny = seamNy + ((float)rng.NextDouble() - 0.5f) * 0.16f;
                    px[y * s + x] = new Color(nx, ny, 1f, 1f);
                }
            }
            tex.SetPixels(px);
            tex.Apply();
            return tex;
        }

        private static Texture2D GenerateRadialGlowTexture()
        {
            const int s = 64;
            var tex = new Texture2D(s, s, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            var px = new Color[s * s];
            float c = (s - 1) * 0.5f;
            for (int y = 0; y < s; y++)
            {
                for (int x = 0; x < s; x++)
                {
                    float d = Mathf.Sqrt((x - c) * (x - c) + (y - c) * (y - c)) / c;
                    float a = Mathf.Clamp01(1f - d);
                    a = a * a;
                    px[y * s + x] = new Color(1f, 0.90f, 0.62f, a);
                }
            }
            tex.SetPixels(px);
            tex.Apply();
            return tex;
        }

        private static Texture2D GenerateBarricadeStripeTexture()
        {
            const int w = 128, h = 64;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, true)
            {
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear
            };
            var px = new Color[w * h];
            Color orange = new Color(0.95f, 0.36f, 0.05f, 1f);
            Color white = new Color(0.92f, 0.92f, 0.90f, 1f);
            Color concrete = new Color(0.50f, 0.51f, 0.52f, 1f);

            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    if (y < 22)
                        px[y * w + x] = concrete;
                    else
                    {
                        bool stripe = ((x + y) / 20) % 2 == 0;
                        px[y * w + x] = stripe ? orange : white;
                    }
                }
            }
            tex.SetPixels(px);
            tex.Apply();
            return tex;
        }

        private static Texture2D GeneratePlainAsphaltTexture()
        {
            const int s = 128;
            var tex = new Texture2D(s, s, TextureFormat.RGBA32, true)
            {
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear
            };
            var px = new Color[s * s];
            var rng = new System.Random(155);
            for (int i = 0; i < px.Length; i++)
            {
                float g = ((float)rng.NextDouble() - 0.5f) * 0.05f;
                float v = 0.145f + g;
                px[i] = new Color(v, v + 0.004f, v + 0.010f, 1f);
            }
            tex.SetPixels(px);
            tex.Apply();
            return tex;
        }

        private static Texture2D GenerateAsphaltNormalMap()
        {
            const int s = 128;
            var tex = new Texture2D(s, s, TextureFormat.RGBA32, true, true)
            {
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear
            };
            var px = new Color[s * s];
            var rng = new System.Random(2026);
            for (int i = 0; i < px.Length; i++)
            {
                float nx = 0.5f + ((float)rng.NextDouble() - 0.5f) * 0.28f;
                float ny = 0.5f + ((float)rng.NextDouble() - 0.5f) * 0.28f;
                px[i] = new Color(nx, ny, 1.0f, 1.0f);
            }
            tex.SetPixels(px);
            tex.Apply();
            return tex;
        }

        private static Texture2D GenerateRoadTexture()
        {
            const int w = 256;
            const int h = 256;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, true)
            {
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear
            };
            var px = new Color[w * h];
            var rng = new System.Random(42);

            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    float fineGrain = ((float)rng.NextDouble() - 0.5f) * 0.06f;
                    float macroPatch = Mathf.Sin(x * 0.09f) * Mathf.Cos(y * 0.064f) * 0.015f;
                    float leftLane = Mathf.Exp(-Mathf.Pow((x - w * 0.28f) / 18f, 2f)) * 0.04f;
                    float rightLane = Mathf.Exp(-Mathf.Pow((x - w * 0.72f) / 18f, 2f)) * 0.04f;
                    float baseV = 0.145f + fineGrain + macroPatch - leftLane - rightLane;
                    Color c = new Color(baseV, baseV + 0.004f, baseV + 0.010f, 1f);

                    // Crisp weathered white shoulder lines
                    if ((x >= 8 && x <= 12) || (x >= w - 13 && x <= w - 9))
                        c = new Color(0.84f, 0.84f, 0.81f, 1f) * (0.94f + fineGrain);

                    // Double dashed yellow/amber centerline divider
                    if ((x >= w / 2 - 4 && x <= w / 2 - 1) || (x >= w / 2 + 1 && x <= w / 2 + 4))
                    {
                        if ((y % 64) < 35)
                            c = new Color(0.88f, 0.70f, 0.18f, 1f) * (0.95f + fineGrain);
                    }

                    px[y * w + x] = c;
                }
            }
            tex.SetPixels(px);
            tex.Apply();
            return tex;
        }

        private static Texture2D GenerateSidewalkTexture()
        {
            const int s = 128;
            var tex = new Texture2D(s, s, TextureFormat.RGBA32, true)
            {
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear
            };
            var px = new Color[s * s];
            var rng = new System.Random(19);
            for (int y = 0; y < s; y++)
            {
                for (int x = 0; x < s; x++)
                {
                    bool grout = (x % 32 == 0) || (y % 32 == 0);
                    float n = ((float)rng.NextDouble() - 0.5f) * 0.04f;
                    px[y * s + x] = grout
                        ? new Color(0.45f, 0.44f, 0.42f, 1f)
                        : new Color(0.70f + n, 0.69f + n, 0.66f + n, 1f);
                }
            }
            tex.SetPixels(px);
            tex.Apply();
            return tex;
        }

        private static Texture2D GenerateGrassTexture()
        {
            const int s = 128;
            var tex = new Texture2D(s, s, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Repeat };
            var px = new Color[s * s];
            var rng = new System.Random(73);
            for (int i = 0; i < px.Length; i++)
            {
                float n = ((float)rng.NextDouble() - 0.5f) * 0.07f;
                px[i] = new Color(0.18f + n * 0.4f, 0.34f + n, 0.16f + n * 0.4f, 1f);
            }
            tex.SetPixels(px);
            tex.Apply();
            return tex;
        }

        private static Texture2D GenerateGroundTexture()
        {
            const int s = 128;
            var tex = new Texture2D(s, s, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Repeat };
            var px = new Color[s * s];
            var rng = new System.Random(101);
            for (int i = 0; i < px.Length; i++)
            {
                float n = ((float)rng.NextDouble() - 0.5f) * 0.05f;
                px[i] = new Color(0.30f + n, 0.33f + n, 0.27f + n, 1f);
            }
            tex.SetPixels(px);
            tex.Apply();
            return tex;
        }

        private static Texture2D GenerateFacadeTexture(Color wallTint, bool glassy, int seed, out Texture2D emissionMap)
        {
            const int size = 256;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true)
            {
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear
            };
            emissionMap = new Texture2D(size, size, TextureFormat.RGBA32, true)
            {
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear
            };
            var px = new Color[size * size];
            var em = new Color[size * size];
            var rng = new System.Random(seed);

            bool[,] litWindow = new bool[4, 4];
            Color[,] litTint = new Color[4, 4];
            for (int r = 0; r < 4; r++)
            {
                for (int c = 0; c < 4; c++)
                {
                    litWindow[r, c] = rng.NextDouble() < 0.42;
                    // Mix cozy warm amber interiors with a few soft cool office lights
                    litTint[r, c] = rng.NextDouble() < 0.78
                        ? new Color(1.0f, 0.80f, 0.44f, 1f)
                        : new Color(0.82f, 0.90f, 1.0f, 1f);
                }
            }

            for (int y = 0; y < size; y++)
            {
                int row = y / 64;
                int cellY = y % 64;
                bool slabBand = cellY < 6 || cellY > 59;

                for (int x = 0; x < size; x++)
                {
                    int col = x / 64;
                    int cellX = x % 64;
                    bool isWindow = cellX >= 10 && cellX <= 53 && cellY >= 14 && cellY <= 52;
                    bool isFrame = cellX >= 8 && cellX <= 55 && cellY >= 12 && cellY <= 54 && !isWindow;
                    bool mullion = cellX == 31 || cellX == 32;

                    if (isWindow)
                    {
                        float grad = Mathf.Lerp(0.75f, 1.15f, (cellY - 14f) / 38f);
                        bool lit = litWindow[row, col];
                        Color win = glassy
                            ? new Color(0.16f * grad, 0.32f * grad, 0.48f * grad, 1f)
                            : new Color(0.14f * grad, 0.20f * grad, 0.28f * grad, 1f);
                        if (mullion) win *= 0.65f;
                        px[y * size + x] = win;
                        em[y * size + x] = (lit && !mullion) ? litTint[row, col] * Mathf.Lerp(0.78f, 1.05f, (cellY - 14f) / 38f) : Color.black;
                    }
                    else if (isFrame)
                    {
                        px[y * size + x] = wallTint * 0.72f;
                        em[y * size + x] = Color.black;
                    }
                    else if (slabBand)
                    {
                        px[y * size + x] = wallTint * 0.86f;
                        em[y * size + x] = Color.black;
                    }
                    else
                    {
                        px[y * size + x] = wallTint;
                        em[y * size + x] = Color.black;
                    }
                }
            }

            tex.SetPixels(px);
            tex.Apply();
            emissionMap.SetPixels(em);
            emissionMap.Apply();
            return tex;
        }
    }
}
