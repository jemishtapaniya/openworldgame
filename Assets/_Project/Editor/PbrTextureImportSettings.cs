using UnityEditor;
using UnityEngine;

namespace BusGame.Editor
{
    /// <summary>
    /// Automatically applies mobile-friendly Android ASTC_6x6 texture compression, mipmaps,
    /// trilinear filtering, and proper NormalMap / Linear settings to any CC0 PBR textures
    /// placed under Assets/_Project/Resources/PBR/.
    /// </summary>
    public class PbrTextureImportSettings : AssetPostprocessor
    {
        private void OnPreprocessTexture()
        {
            if (!assetPath.Contains("Assets/_Project/Resources/PBR/")) return;

            TextureImporter importer = (TextureImporter)assetImporter;
            string lower = assetPath.ToLowerInvariant();

            bool isNormal = lower.Contains("_normal") || lower.Contains("_nor") || lower.Contains("_nrm");
            bool isDataMap = lower.Contains("_rough") || lower.Contains("_metal") || lower.Contains("_ao") || lower.Contains("_disp");

            importer.textureType = isNormal ? TextureImporterType.NormalMap : TextureImporterType.Default;
            importer.sRGBTexture = !isNormal && !isDataMap;
            importer.mipmapEnabled = true;
            importer.filterMode = FilterMode.Trilinear;
            importer.anisoLevel = 4;
            importer.wrapMode = TextureWrapMode.Repeat;
            importer.maxTextureSize = 512;

            var android = importer.GetPlatformTextureSettings("Android");
            android.overridden = true;
            android.maxTextureSize = 512;
            android.format = TextureImporterFormat.ASTC_6x6;
            android.compressionQuality = 60;
            importer.SetPlatformTextureSettings(android);
        }
    }
}
