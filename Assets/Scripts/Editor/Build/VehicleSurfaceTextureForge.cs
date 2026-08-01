using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Converts the authored vehicle surface sources into a repeat-safe PBR set.
    /// Keeping this as a forge step means normals and packed masks are reproducible
    /// instead of being opaque one-off exports.
    /// </summary>
    internal static class VehicleSurfaceTextureForge
    {
        const string Dir = "Assets/Textures/Vehicles/Authored/";
        const int OutputSize = 512;
        const int SeamFeather = 8;

        internal static void Run()
        {
            Bake("vehicle_tribal_hull", normalStrength: 7.5f,
                metallic: 0.72f, smoothness: 0.38f,
                grade: new Color(0.88f, 0.98f, 1.08f, 1f), albedoGain: 1.15f,
                reliefSourceName: "vehicle_tribal_hull_relief");
            Bake("vehicle_tribal_engine", normalStrength: 9.0f,
                metallic: 0.92f, smoothness: 0.31f,
                grade: new Color(0.76f, 0.82f, 0.88f, 1f), albedoGain: 1.35f,
                reliefSourceName: null);

            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            ConfigureImporters("vehicle_tribal_hull");
            ConfigureImporters("vehicle_tribal_engine");
            AssetDatabase.SaveAssets();
        }

        static void Bake(string name, float normalStrength, float metallic,
            float smoothness, Color grade, float albedoGain,
            string reliefSourceName)
        {
            string sourcePath = Dir + name + "_source.png";
            string sourceAbsolute = Forge.ToAbsolute(sourcePath);
            if (!File.Exists(sourceAbsolute))
                throw new InvalidOperationException(
                    "[VehicleSurfaceTextureForge] Missing source: " + sourcePath);

            var source = new Texture2D(2, 2, TextureFormat.RGBA32, false, false);
            if (!source.LoadImage(File.ReadAllBytes(sourceAbsolute), false))
                throw new InvalidOperationException(
                    "[VehicleSurfaceTextureForge] Could not decode: " + sourcePath);

            Color[] albedo = Resample(source, OutputSize);
            UnityEngine.Object.DestroyImmediate(source);
            MakeSeamless(albedo, OutputSize, SeamFeather);
            Grade(albedo, grade, albedoGain);

            Color[] relief = albedo;
            if (!string.IsNullOrEmpty(reliefSourceName))
            {
                string reliefPath = Dir + reliefSourceName + "_source.png";
                var reliefTexture = new Texture2D(2, 2, TextureFormat.RGBA32,
                    false, false);
                if (!reliefTexture.LoadImage(
                    File.ReadAllBytes(Forge.ToAbsolute(reliefPath)), false))
                    throw new InvalidOperationException(
                        "[VehicleSurfaceTextureForge] Could not decode: " + reliefPath);
                relief = Resample(reliefTexture, OutputSize);
                UnityEngine.Object.DestroyImmediate(reliefTexture);
                MakeSeamless(relief, OutputSize, SeamFeather);
            }

            float[] height = HeightFromAlbedo(relief);
            Color[] normal = BakeNormal(height, OutputSize, normalStrength);
            Color[] mask = BakeMask(albedo, height, metallic, smoothness);

            WritePng(name + "_albedo.png", albedo, linear: false);
            WritePng(name + "_normal.png", normal, linear: true);
            WritePng(name + "_mask.png", mask, linear: true);
        }

        static Color[] Resample(Texture2D source, int size)
        {
            var result = new Color[size * size];
            Color32[] sourcePixels = source.GetPixels32();
            int sourceWidth = source.width;
            int sourceHeight = source.height;
            for (int y = 0; y < size; y++)
            {
                int sourceY = Mathf.Min(
                    Mathf.FloorToInt((y + 0.5f) * sourceHeight / size),
                    sourceHeight - 1);
                for (int x = 0; x < size; x++)
                {
                    int sourceX = Mathf.Min(
                        Mathf.FloorToInt((x + 0.5f) * sourceWidth / size),
                        sourceWidth - 1);
                    result[y * size + x] = sourcePixels[sourceY * sourceWidth + sourceX];
                }
            }
            return result;
        }

        static void MakeSeamless(Color[] pixels, int size, int feather)
        {
            // Average corresponding edge samples and ease toward the untouched field.
            // The outermost pairs become identical, guaranteeing repeat-safe borders.
            for (int y = 0; y < size; y++)
            {
                for (int i = 0; i < feather; i++)
                {
                    float weight = EdgeWeight(i, feather);
                    int left = y * size + i;
                    int right = y * size + (size - 1 - i);
                    Color average = (pixels[left] + pixels[right]) * 0.5f;
                    pixels[left] = Color.Lerp(pixels[left], average, weight);
                    pixels[right] = Color.Lerp(pixels[right], average, weight);
                }
            }

            for (int x = 0; x < size; x++)
            {
                for (int i = 0; i < feather; i++)
                {
                    float weight = EdgeWeight(i, feather);
                    int bottom = i * size + x;
                    int top = (size - 1 - i) * size + x;
                    Color average = (pixels[bottom] + pixels[top]) * 0.5f;
                    pixels[bottom] = Color.Lerp(pixels[bottom], average, weight);
                    pixels[top] = Color.Lerp(pixels[top], average, weight);
                }
            }
        }

        static float EdgeWeight(int index, int feather)
        {
            float t = index / Mathf.Max(feather - 1f, 1f);
            float eased = 0.5f + 0.5f * Mathf.Cos(t * Mathf.PI);
            return eased * eased;
        }

        static void Grade(Color[] pixels, Color grade, float gain)
        {
            for (int i = 0; i < pixels.Length; i++)
            {
                Color c = pixels[i];
                float luminance = c.r * 0.2126f + c.g * 0.7152f + c.b * 0.0722f;
                // Slightly compress the generated scan's baked value range so Unity
                // lighting owns the highlights while the panel design remains legible.
                c.r = Mathf.Lerp(luminance, c.r, 0.82f) * grade.r * gain;
                c.g = Mathf.Lerp(luminance, c.g, 0.82f) * grade.g * gain;
                c.b = Mathf.Lerp(luminance, c.b, 0.82f) * grade.b * gain;
                pixels[i] = new Color(
                    Mathf.Clamp01(c.r), Mathf.Clamp01(c.g), Mathf.Clamp01(c.b), 1f);
            }
        }

        static float[] HeightFromAlbedo(Color[] albedo)
        {
            var height = new float[albedo.Length];
            for (int i = 0; i < albedo.Length; i++)
            {
                Color c = albedo[i];
                float luminance = c.r * 0.2126f + c.g * 0.7152f + c.b * 0.0722f;
                height[i] = Mathf.Pow(Mathf.Clamp01(luminance), 1.25f);
            }
            return height;
        }

        static Color[] BakeNormal(float[] height, int size, float strength)
        {
            var result = new Color[height.Length];
            for (int y = 0; y < size; y++)
            {
                int ym = (y - 1 + size) % size;
                int yp = (y + 1) % size;
                for (int x = 0; x < size; x++)
                {
                    int xm = (x - 1 + size) % size;
                    int xp = (x + 1) % size;
                    float dx = height[y * size + xp] - height[y * size + xm];
                    float dy = height[yp * size + x] - height[ym * size + x];
                    Vector3 n = new Vector3(-dx * strength, -dy * strength, 1f).normalized;
                    result[y * size + x] =
                        new Color(n.x * 0.5f + 0.5f, n.y * 0.5f + 0.5f,
                            n.z * 0.5f + 0.5f, 1f);
                }
            }
            return result;
        }

        static Color[] BakeMask(Color[] albedo, float[] height,
            float metallic, float smoothness)
        {
            var result = new Color[height.Length];
            for (int i = 0; i < height.Length; i++)
            {
                float h = height[i];
                float ao = Mathf.Lerp(0.42f, 1f, Mathf.SmoothStep(0.08f, 0.52f, h));
                Color c = albedo[i];
                float max = Mathf.Max(c.r, Mathf.Max(c.g, c.b));
                float min = Mathf.Min(c.r, Mathf.Min(c.g, c.b));
                // Colored hull panels are painted/dielectric; neutral silver and
                // charcoal panels expose more metal. This makes the palette variation
                // survive lighting instead of turning every panel into dark chrome.
                float neutral = 1f - Mathf.Clamp01((max - min) * 3.5f);
                float metal = Mathf.Lerp(0.24f, metallic, neutral);
                metal = Mathf.Clamp01(metal + (h - 0.5f) * 0.08f);
                float gloss = Mathf.Clamp01(smoothness + (h - 0.5f) * 0.16f);
                result[i] = new Color(metal, ao, 0f, gloss);
            }
            return result;
        }

        static void WritePng(string fileName, Color[] pixels, bool linear)
        {
            var texture = new Texture2D(OutputSize, OutputSize,
                TextureFormat.RGBA32, false, linear);
            texture.SetPixels(pixels);
            texture.Apply(false, false);
            File.WriteAllBytes(Forge.ToAbsolute(Dir + fileName), texture.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(texture);
        }

        static void ConfigureImporters(string name)
        {
            Configure(Dir + name + "_albedo.png", TextureImporterType.Default, true);
            Configure(Dir + name + "_normal.png", TextureImporterType.NormalMap, false);
            Configure(Dir + name + "_mask.png", TextureImporterType.Default, false);
        }

        static void Configure(string path, TextureImporterType type, bool srgb)
        {
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null) return;
            importer.textureType = type;
            importer.sRGBTexture = srgb;
            importer.wrapMode = TextureWrapMode.Repeat;
            importer.mipmapEnabled = true;
            importer.maxTextureSize = OutputSize;
            importer.textureCompression = TextureImporterCompression.CompressedHQ;
            importer.SaveAndReimport();
        }
    }
}
