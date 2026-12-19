using BusGame.Utils;
using UnityEngine;

namespace BusGame.Map
{
    /// <summary>
    /// Creates and caches GPU-instanced URP PBR materials and procedural textures
    /// for terrain, asphalt roads, sidewalks, water, parks, and multi-style building facades.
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
        public Material[] BuildingFacadeMaterials { get; private set; }
        public Material RoofMaterial { get; private set; }

        private static Shader FindUrpLitShader()
        {
            return UnityCompat.FindLitShader();
        }

        public MapMaterialLibrary()
        {
            Shader lit = FindUrpLitShader();

            GroundMaterial = CreateInstancedMaterial(lit, new Color(0.24f, 0.25f, 0.23f), 0.1f, 0f);
            RoadMaterial = CreateInstancedMaterial(lit, Color.white, 0.32f, 0f);
            RoadMaterial.mainTexture = GenerateRoadTexture();

            SidewalkMaterial = CreateInstancedMaterial(lit, new Color(0.58f, 0.58f, 0.56f), 0.15f, 0f);
            WaterMaterial = CreateInstancedMaterial(lit, new Color(0.11f, 0.35f, 0.48f), 0.88f, 0.15f);
            ParkMaterial = CreateInstancedMaterial(lit, new Color(0.20f, 0.45f, 0.19f), 0.1f, 0f);
            TreeTrunkMaterial = CreateInstancedMaterial(lit, new Color(0.32f, 0.22f, 0.14f), 0.1f, 0f);
            TreeFoliageMaterial = CreateInstancedMaterial(lit, new Color(0.16f, 0.42f, 0.18f), 0.15f, 0f);
            RoofMaterial = CreateInstancedMaterial(lit, new Color(0.32f, 0.33f, 0.35f), 0.2f, 0f);

            Color[] wallColors =
            {
                new Color(0.76f, 0.74f, 0.70f), // Warm concrete
                new Color(0.68f, 0.52f, 0.44f), // Brick
                new Color(0.62f, 0.70f, 0.78f), // Glass office blue
                new Color(0.78f, 0.76f, 0.65f)  // Sandstone
            };

            BuildingFacadeMaterials = new Material[wallColors.Length];
            for (int i = 0; i < wallColors.Length; i++)
            {
                Material mat = CreateInstancedMaterial(lit, Color.white, i == 2 ? 0.65f : 0.25f, i == 2 ? 0.2f : 0f);
                Texture2D facadeTex = GenerateFacadeTexture(wallColors[i], i == 2);
                mat.mainTexture = facadeTex;
                BuildingFacadeMaterials[i] = mat;
            }
        }

        public void SetRoadWetness(float wetness01)
        {
            if (RoadMaterial != null)
            {
                float smoothness = Mathf.Lerp(0.32f, 0.86f, Mathf.Clamp01(wetness01));
                RoadMaterial.SetFloat("_Smoothness", smoothness);
            }
        }

        public void SetBuildingNightEmission(float nightFactor01)
        {
            if (BuildingFacadeMaterials == null) return;
            Color emit = new Color(1f, 0.86f, 0.58f) * (nightFactor01 * 0.45f);
            for (int i = 0; i < BuildingFacadeMaterials.Length; i++)
            {
                BuildingFacadeMaterials[i].EnableKeyword("_EMISSION");
                BuildingFacadeMaterials[i].SetColor("_EmissionColor", emit);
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

        private static Texture2D GenerateRoadTexture()
        {
            const int w = 128;
            const int h = 128;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, true)
            {
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear
            };
            var pixels = new Color[w * h];
            var rng = new System.Random(42);

            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    float noise = ((float)rng.NextDouble() - 0.5f) * 0.04f;
                    Color c = new Color(0.18f + noise, 0.19f + noise, 0.20f + noise, 1f);

                    // Edge lines
                    if (x == 4 || x == 5 || x == w - 5 || x == w - 6)
                        c = new Color(0.88f, 0.88f, 0.86f, 1f);

                    // Center dashed yellow/white line
                    if ((x == w / 2 - 1 || x == w / 2) && (y % 32) < 18)
                        c = new Color(0.92f, 0.78f, 0.22f, 1f);

                    pixels[y * w + x] = c;
                }
            }
            tex.SetPixels(pixels);
            tex.Apply();
            return tex;
        }

        private static Texture2D GenerateFacadeTexture(Color wallTint, bool glassy)
        {
            const int size = 128;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true)
            {
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear
            };
            var pixels = new Color[size * size];

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    int cellX = x % 32;
                    int cellY = y % 32;
                    bool isWindow = cellX >= 6 && cellX <= 25 && cellY >= 8 && cellY <= 26;

                    if (isWindow)
                    {
                        Color win = glassy
                            ? new Color(0.18f, 0.30f, 0.42f, 1f)
                            : new Color(0.16f, 0.22f, 0.28f, 1f);
                        pixels[y * size + x] = win;
                    }
                    else
                    {
                        pixels[y * size + x] = wallTint;
                    }
                }
            }

            tex.SetPixels(pixels);
            tex.Apply();
            return tex;
        }
    }
}
