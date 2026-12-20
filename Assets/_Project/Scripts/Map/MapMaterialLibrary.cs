using BusGame.Utils;
using UnityEngine;

namespace BusGame.Map
{
    /// <summary>
    /// Creates and caches GPU-instanced URP PBR materials with crisp 256x256 procedural textures
    /// for asphalt roads, paved sidewalks, grass parks, reflective water, rooftops, and
    /// 4 distinct architectural building facades (with warm night-lit window emission).
    /// </summary>
    public class MapMaterialLibrary
    {
        public Material GroundMaterial { get; private set; }
        public Material RoadMaterial { get; private set; }
        public Material SidewalkMaterial { get; private set; }
        public Material WaterMaterial { get; private set; }
        public Material ParkMaterial { get; private set; }
        public Material TreeTrunkMaterial { get; private set; }
        public Material TreeFoliageMaterial { get; private set; }
        public Material StreetPoleMaterial { get; private set; }
        public Material StreetLampMaterial { get; private set; }
        public Material[] BuildingFacadeMaterials { get; private set; }
        public Material RoofMaterial { get; private set; }

        private static Shader FindUrpLitShader() => UnityCompat.FindLitShader();

        public MapMaterialLibrary()
        {
            Shader lit = FindUrpLitShader();

            GroundMaterial = CreateInstancedMaterial(lit, new Color(0.26f, 0.27f, 0.23f), 0.08f, 0f);
            GroundMaterial.mainTexture = GenerateGroundTexture();

            RoadMaterial = CreateInstancedMaterial(lit, Color.white, 0.42f, 0f);
            RoadMaterial.mainTexture = GenerateRoadTexture();
            if (RoadMaterial.HasProperty("_BumpMap"))
            {
                RoadMaterial.EnableKeyword("_NORMALMAP");
                RoadMaterial.SetTexture("_BumpMap", GenerateAsphaltNormalMap());
                if (RoadMaterial.HasProperty("_BumpScale")) RoadMaterial.SetFloat("_BumpScale", 0.55f);
            }

            SidewalkMaterial = CreateInstancedMaterial(lit, Color.white, 0.16f, 0f);
            SidewalkMaterial.mainTexture = GenerateSidewalkTexture();

            WaterMaterial = CreateInstancedMaterial(lit, new Color(0.06f, 0.28f, 0.42f), 0.94f, 0.25f);
            ParkMaterial = CreateInstancedMaterial(lit, Color.white, 0.10f, 0f);
            ParkMaterial.mainTexture = GenerateGrassTexture();

            TreeTrunkMaterial = CreateInstancedMaterial(lit, new Color(0.29f, 0.21f, 0.14f), 0.08f, 0f);
            TreeFoliageMaterial = CreateInstancedMaterial(lit, new Color(0.16f, 0.34f, 0.15f), 0.12f, 0f);

            StreetPoleMaterial = CreateInstancedMaterial(lit, new Color(0.24f, 0.26f, 0.29f), 0.6f, 0.72f);
            StreetLampMaterial = CreateInstancedMaterial(lit, new Color(1f, 0.94f, 0.78f), 0.85f, 0f);

            RoofMaterial = CreateInstancedMaterial(lit, new Color(0.32f, 0.33f, 0.35f), 0.16f, 0f);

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
                mat.mainTexture = GenerateFacadeTexture(wallColors[i], i == 2, seed: 100 + i * 31);
                BuildingFacadeMaterials[i] = mat;
            }
        }

        public void SetRoadWetness(float wetness01)
        {
            if (RoadMaterial != null && RoadMaterial.HasProperty("_Smoothness"))
            {
                RoadMaterial.SetFloat("_Smoothness", Mathf.Lerp(0.38f, 0.90f, Mathf.Clamp01(wetness01)));
            }
        }

        public void SetBuildingNightEmission(float nightFactor01)
        {
            if (BuildingFacadeMaterials != null)
            {
                Color emit = new Color(1f, 0.86f, 0.56f) * (nightFactor01 * 0.52f);
                for (int i = 0; i < BuildingFacadeMaterials.Length; i++)
                {
                    BuildingFacadeMaterials[i].EnableKeyword("_EMISSION");
                    if (BuildingFacadeMaterials[i].HasProperty("_EmissionColor"))
                        BuildingFacadeMaterials[i].SetColor("_EmissionColor", emit);
                }
            }

            if (StreetLampMaterial != null)
            {
                StreetLampMaterial.EnableKeyword("_EMISSION");
                if (StreetLampMaterial.HasProperty("_EmissionColor"))
                    StreetLampMaterial.SetColor("_EmissionColor", new Color(1f, 0.92f, 0.70f) * (0.4f + nightFactor01 * 2.8f));
            }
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
            const int w = 512;
            const int h = 512;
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
                    float macroPatch = Mathf.Sin(x * 0.045f) * Mathf.Cos(y * 0.032f) * 0.015f;
                    float leftLane = Mathf.Exp(-Mathf.Pow((x - w * 0.28f) / 36f, 2f)) * 0.04f;
                    float rightLane = Mathf.Exp(-Mathf.Pow((x - w * 0.72f) / 36f, 2f)) * 0.04f;
                    float baseV = 0.145f + fineGrain + macroPatch - leftLane - rightLane;
                    Color c = new Color(baseV, baseV + 0.004f, baseV + 0.010f, 1f);

                    // Crisp weathered white shoulder lines
                    if ((x >= 16 && x <= 25) || (x >= w - 26 && x <= w - 17))
                        c = new Color(0.84f, 0.84f, 0.81f, 1f) * (0.94f + fineGrain);

                    // Double dashed yellow/amber centerline divider
                    if ((x >= w / 2 - 7 && x <= w / 2 - 2) || (x >= w / 2 + 2 && x <= w / 2 + 7))
                    {
                        if ((y % 128) < 70)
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

        private static Texture2D GenerateFacadeTexture(Color wallTint, bool glassy, int seed)
        {
            const int size = 256;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true)
            {
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear
            };
            var px = new Color[size * size];
            var rng = new System.Random(seed);

            bool[,] litWindow = new bool[4, 4];
            for (int r = 0; r < 4; r++)
                for (int c = 0; c < 4; c++)
                    litWindow[r, c] = rng.NextDouble() < 0.32;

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

                    if (isWindow)
                    {
                        float grad = Mathf.Lerp(0.75f, 1.15f, (cellY - 14f) / 38f);
                        bool lit = litWindow[row, col];
                        Color win = glassy
                            ? new Color(0.16f * grad, 0.32f * grad, 0.48f * grad, 1f)
                            : (lit
                                ? new Color(0.55f, 0.48f, 0.34f, 1f)
                                : new Color(0.14f * grad, 0.21f * grad, 0.30f * grad, 1f));
                        // Vertical window mullion
                        if (cellX == 31 || cellX == 32) win *= 0.65f;
                        px[y * size + x] = win;
                    }
                    else if (isFrame)
                    {
                        px[y * size + x] = wallTint * 0.72f;
                    }
                    else if (slabBand)
                    {
                        px[y * size + x] = wallTint * 0.86f;
                    }
                    else
                    {
                        px[y * size + x] = wallTint;
                    }
                }
            }

            tex.SetPixels(px);
            tex.Apply();
            return tex;
        }
    }
}
