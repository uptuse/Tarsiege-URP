using UnityEditor;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Deterministic import policy for generated character armor maps. Control
    /// atlases are linear data; preview paint sheets remain sRGB; the shared
    /// micro-normal is imported as a tiling normal map.
    /// </summary>
    sealed class ArmorTextureImport : AssetPostprocessor
    {
        const string Root = "Assets/Textures/Character/";

void OnPreprocessTexture()
        {
            bool inCharacterTextures =
                assetPath.StartsWith(Root, System.StringComparison.Ordinal) ||
                assetPath.StartsWith(
                    "Assets/Resources/Textures/Character/TeamArmor/",
                    System.StringComparison.Ordinal);
            if (!inCharacterTextures)
                return;

            var importer = (TextureImporter)assetImporter;
            importer.mipmapEnabled = true;
            importer.textureCompression = TextureImporterCompression.CompressedHQ;
            importer.wrapMode = UnityEngine.TextureWrapMode.Clamp;
            importer.maxTextureSize = 4096;

            if (assetPath.EndsWith("_ArmorControl.png",
                    System.StringComparison.Ordinal) ||
                assetPath.EndsWith("_RoughMetAO.png",
                    System.StringComparison.Ordinal) ||
                assetPath.EndsWith("_Emissive.png",
                    System.StringComparison.Ordinal))
            {
                importer.textureType = TextureImporterType.Default;
                importer.sRGBTexture = false;
                importer.alphaSource = TextureImporterAlphaSource.FromInput;
            }
            else if (assetPath.EndsWith("_NormalGL.png",
                         System.StringComparison.Ordinal))
            {
                importer.textureType = TextureImporterType.NormalMap;
                importer.sRGBTexture = false;
            }
            else if (assetPath.EndsWith("_MicroNormal.png",
                         System.StringComparison.Ordinal))
            {
                importer.textureType = TextureImporterType.NormalMap;
                importer.sRGBTexture = false;
                importer.wrapMode = UnityEngine.TextureWrapMode.Repeat;
                importer.maxTextureSize = 512;
            }
            else if (assetPath.EndsWith("Paint.png",
                         System.StringComparison.Ordinal))
            {
                importer.textureType = TextureImporterType.Default;
                importer.sRGBTexture = true;
            }
        }
    }
}
