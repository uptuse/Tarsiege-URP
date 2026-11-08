using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Builds and applies a complete macro-scale PBR set for broad, flat architecture
    /// surfaces. One texture field spans roughly 80-110 m instead of visibly repeating
    /// every metre; a low-strength micro normal keeps close-range response without
    /// putting recognizable colour motifs back into the surface.
    /// </summary>
    internal static class PlaneMaterialUpgrade
    {
        const string TextureDir = "Assets/Textures/Architecture/";
        const string AlbedoPath = TextureDir + "plane_macro_albedo.png";
        const string NormalPath = TextureDir + "plane_macro_normal.png";
        const string MaskPath = TextureDir + "plane_macro_mask.png";
        const string MicroNormalPath = "Assets/Textures/Detail/T_MicroSurface_Normal.png";

        [MenuItem("Let Gravity Wait/Pipeline/Upgrade Plane Materials")]
        public static void Run()
        {
            if (!File.Exists(Forge.ToAbsolute(AlbedoPath)))
                throw new InvalidOperationException("Missing authored plane albedo: " + AlbedoPath);

            AssetDatabase.ImportAsset(AlbedoPath, ImportAssetOptions.ForceSynchronousImport);
            BakeCompanionMaps();
            ConfigureImporter(AlbedoPath, normal: false, data: false);
            ConfigureImporter(NormalPath, normal: true, data: false);
            ConfigureImporter(MaskPath, normal: false, data: true);

            Texture2D albedo = AssetDatabase.LoadAssetAtPath<Texture2D>(AlbedoPath);
            Texture2D normal = AssetDatabase.LoadAssetAtPath<Texture2D>(NormalPath);
            Texture2D mask = AssetDatabase.LoadAssetAtPath<Texture2D>(MaskPath);
            Texture2D micro = AssetDatabase.LoadAssetAtPath<Texture2D>(MicroNormalPath);
            if (albedo == null || normal == null || mask == null)
                throw new InvalidOperationException("Plane PBR set did not import cleanly.");

            // Building UVs are authored in metres. These values put a full macro field
            // across 80-110 m, beyond the dimensions of the visible floor planes.
            Upgrade("Assets/Materials/M_Floor.mat", albedo, normal, mask, micro,
                new Color(0.92f, 0.94f, 0.98f), 0.009f, new Vector2(0.17f, 0.41f),
                metallic: 0.32f, smoothness: 0.48f);
            Upgrade("Assets/Materials/M_Interior_Alpha.mat", albedo, normal, mask, micro,
                new Color(0.78f, 0.88f, 1.00f), 0.012f, new Vector2(0.53f, 0.11f),
                metallic: 0.20f, smoothness: 0.42f);
            Upgrade("Assets/Materials/M_Interior_Beta.mat", albedo, normal, mask, micro,
                new Color(1.00f, 0.88f, 0.72f), 0.012f, new Vector2(0.09f, 0.68f),
                metallic: 0.20f, smoothness: 0.42f);
            Upgrade("Assets/Materials/M_Fallback_Floor.mat", albedo, normal, mask, micro,
                Color.white, 0.009f, new Vector2(0.71f, 0.27f),
                metallic: 0.25f, smoothness: 0.40f);

            AssetDatabase.SaveAssets();
            Debug.Log("[PlaneMaterials] Upgraded four broad-surface materials with a " +
                      "macro-scale albedo/normal/metallic-AO-smoothness set.");
        }

        static void Upgrade(string path, Texture2D albedo, Texture2D normal,
            Texture2D mask, Texture2D micro, Color tint, float scale, Vector2 offset,
            float metallic, float smoothness)
        {
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                Debug.LogWarning("[PlaneMaterials] Material not found: " + path);
                return;
            }

            SetTexture(material, "_BaseMap", albedo, scale, offset);
            SetTexture(material, "_MainTex", albedo, scale, offset);
            SetTexture(material, "_BumpMap", normal, scale, offset);
            SetTexture(material, "_MetallicGlossMap", mask, scale, offset);
            SetTexture(material, "_OcclusionMap", mask, scale, offset);

            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", tint);
            if (material.HasProperty("_Color")) material.SetColor("_Color", tint);
            if (material.HasProperty("_Metallic")) material.SetFloat("_Metallic", metallic);
            if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", smoothness);
            if (material.HasProperty("_BumpScale")) material.SetFloat("_BumpScale", 0.55f);
            if (material.HasProperty("_OcclusionStrength"))
                material.SetFloat("_OcclusionStrength", 0.72f);
            if (material.HasProperty("_SmoothnessTextureChannel"))
                material.SetFloat("_SmoothnessTextureChannel", 0f);

            material.EnableKeyword("_NORMALMAP");
            material.EnableKeyword("_METALLICSPECGLOSSMAP");
            material.EnableKeyword("_OCCLUSIONMAP");

            if (micro != null && material.HasProperty("_DetailNormalMap"))
            {
                material.SetTexture("_DetailNormalMap", micro);
                material.SetTextureScale("_DetailNormalMap", new Vector2(6.5f, 6.5f));
                if (material.HasProperty("_DetailNormalMapScale"))
                    material.SetFloat("_DetailNormalMapScale", 0.20f);
                material.EnableKeyword("_DETAIL_MULX2");
            }

            material.enableInstancing = true;
            UrpMaterialCompat.Validate(material);
            EditorUtility.SetDirty(material);
        }

        static void SetTexture(Material material, string property, Texture texture,
            float scale, Vector2 offset)
        {
            if (!material.HasProperty(property)) return;
            material.SetTexture(property, texture);
            material.SetTextureScale(property, new Vector2(scale, scale));
            material.SetTextureOffset(property, offset);
        }

        static void BakeCompanionMaps()
        {
            byte[] sourceBytes = File.ReadAllBytes(Forge.ToAbsolute(AlbedoPath));
            var source = new Texture2D(2, 2, TextureFormat.RGBA32, false, false);
            Texture2D normal = null;
            Texture2D mask = null;
            try
            {
                if (!source.LoadImage(sourceBytes))
                    throw new InvalidOperationException("Could not decode " + AlbedoPath);

                int width = source.width;
                int height = source.height;
                Color32[] pixels = source.GetPixels32();
                var normalPixels = new Color32[pixels.Length];
                var maskPixels = new Color32[pixels.Length];

                // Wide derivative radius keeps the generated normal in the macro band;
                // fine surface response comes from the independent micro normal.
                const int radius = 4;
                const float normalStrength = 2.2f;
                for (int y = 0; y < height; y++)
                {
                    for (int x = 0; x < width; x++)
                    {
                        float left = Luminance(pixels[Index(x - radius, y, width, height)]);
                        float right = Luminance(pixels[Index(x + radius, y, width, height)]);
                        float down = Luminance(pixels[Index(x, y - radius, width, height)]);
                        float up = Luminance(pixels[Index(x, y + radius, width, height)]);
                        Vector3 n = new Vector3((left - right) * normalStrength,
                            (down - up) * normalStrength, 1f).normalized;
                        int index = y * width + x;
                        normalPixels[index] = new Color32(
                            ToByte(n.x * 0.5f + 0.5f),
                            ToByte(n.y * 0.5f + 0.5f),
                            ToByte(n.z * 0.5f + 0.5f), 255);

                        float luma = Luminance(pixels[index]);
                        byte metal = ToByte(Mathf.Lerp(0.80f, 1.00f, luma));
                        byte ao = ToByte(Mathf.Lerp(0.88f, 1.00f, luma));
                        byte smooth = ToByte(Mathf.Lerp(0.72f, 1.00f, luma));
                        maskPixels[index] = new Color32(metal, ao, 0, smooth);
                    }
                }

                normal = new Texture2D(width, height, TextureFormat.RGBA32, false, true);
                normal.SetPixels32(normalPixels);
                normal.Apply(false, false);
                Forge.WritePngAndImport(NormalPath, normal);

                mask = new Texture2D(width, height, TextureFormat.RGBA32, false, true);
                mask.SetPixels32(maskPixels);
                mask.Apply(false, false);
                Forge.WritePngAndImport(MaskPath, mask);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(source);
                if (normal != null) UnityEngine.Object.DestroyImmediate(normal);
                if (mask != null) UnityEngine.Object.DestroyImmediate(mask);
            }
        }

        static int Index(int x, int y, int width, int height)
        {
            x = (x % width + width) % width;
            y = (y % height + height) % height;
            return y * width + x;
        }

        static float Luminance(Color32 color) =>
            (0.2126f * color.r + 0.7152f * color.g + 0.0722f * color.b) / 255f;

        static byte ToByte(float value) =>
            (byte)Mathf.RoundToInt(Mathf.Clamp01(value) * 255f);

        static void ConfigureImporter(string path, bool normal, bool data)
        {
            if (AssetImporter.GetAtPath(path) is not TextureImporter importer) return;
            importer.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
            importer.sRGBTexture = !normal && !data;
            importer.wrapMode = TextureWrapMode.Repeat;
            importer.filterMode = FilterMode.Trilinear;
            importer.mipmapEnabled = true;
            importer.anisoLevel = 8;
            importer.maxTextureSize = 2048;
            importer.compressionQuality = 100;
            importer.textureCompression = normal
                ? TextureImporterCompression.CompressedHQ
                : TextureImporterCompression.Compressed;
            importer.SaveAndReimport();
        }
    }
}
