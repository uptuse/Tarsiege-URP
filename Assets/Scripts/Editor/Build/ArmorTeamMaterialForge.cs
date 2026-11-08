using System.IO;
using UnityEditor;
using UnityEngine;

namespace Tarsiege.EditorTools
{
    /// <summary>
    /// Authors the three armor silhouettes' faction albedos without touching any PBR
    /// support map. The source textures already separate protective shells, inset
    /// panels, and mechanics by value. We remap those authored roles to the shared
    /// armor-family grammar while retaining every baked scratch, bevel shade, grime
    /// pass, and panel-edge variation.
    /// </summary>
    public static class ArmorTeamMaterialForge
    {
        const string Source =
            "Assets/ThirdParty/SciFiTrooper/Textures/T_SciFiTrooperV3_top_a.png";
        const string TacticalSource =
            "Assets/FaxLab3D/SciFiRobotCharactersPack/Textures/" +
            "T_Tactical_BaseColor_NeutralPaint.png";
        const string ExterminatorSource =
            "Assets/FaxLab3D/SciFiRobotCharactersPack/Textures/" +
            "T_Exterminator_BaseColor_NeutralPaint.png";
        const string HunterSource =
            "Assets/FaxLab3D/SciFiRobotCharactersPack/Textures/" +
            "T_Hunter_BaseColor_NeutralPaint.png";
        const string OutputDir =
            "Assets/Resources/Textures/Character/TeamArmor";

        [MenuItem("Tools/Tarsiege/Armor/Forge Team Armor Materials")]
        public static void Forge()
        {
            EnsureFolders();
            Texture2D source = LoadSource(Source);
            try
            {
                WriteVariant(source, "T_Trooper_Top_GalePaint.png",
                    new Color32(7, 61, 42, 255),
                    new Color32(102, 158, 120, 255),
                    new Color32(135, 184, 92, 255));
                WriteVariant(source, "T_Trooper_Top_ForgePaint.png",
                    new Color32(81, 35, 20, 255),
                    new Color32(196, 120, 61, 255),
                    new Color32(242, 107, 31, 255));
            }
            finally
            {
                Object.DestroyImmediate(source);
            }

            WriteRobotVariants(HunterSource, "T_Hunter_BaseColor");
            WriteRobotVariants(TacticalSource, "T_Tactical_BaseColor");
            WriteRobotVariants(ExterminatorSource, "T_Exterminator_BaseColor");

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[ArmorTeamMaterialForge] Authored Hunter, Kite, Roamer and " +
                      "Breaker Gale/Forge albedos; normal, metal/AO/smoothness, " +
                      "control and emissive maps remain unchanged.");
        }

        static void WriteRobotVariants(string sourcePath, string outputStem)
        {
            Texture2D source = LoadSource(sourcePath);
            try
            {
                WriteRobotVariant(source, outputStem + "_GalePaint.png",
                    new Color32(116, 151, 132, 255));
                WriteRobotVariant(source, outputStem + "_ForgePaint.png",
                    new Color32(204, 145, 92, 255));
            }
            finally
            {
                Object.DestroyImmediate(source);
            }
        }

        static Texture2D LoadSource(string assetPath)
        {
            string absolute = Path.GetFullPath(assetPath);
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false, false);
            if (!ImageConversion.LoadImage(texture, File.ReadAllBytes(absolute), false))
                throw new InvalidDataException("Could not decode " + assetPath);
            texture.name = Path.GetFileNameWithoutExtension(assetPath);
            return texture;
        }

        static void WriteVariant(
            Texture2D source,
            string fileName,
            Color32 primary,
            Color32 ceramic,
            Color32 marking)
        {
            Color32[] pixels = source.GetPixels32();
            for (int i = 0; i < pixels.Length; i++)
                pixels[i] = Recolor(pixels[i], primary, ceramic, marking);

            var output = new Texture2D(
                source.width, source.height, TextureFormat.RGBA32, false, false);
            output.SetPixels32(pixels);
            output.Apply(false, false);
            string path = OutputDir + "/" + fileName;
            File.WriteAllBytes(Path.GetFullPath(path), output.EncodeToPNG());
            Object.DestroyImmediate(output);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);

            if (AssetImporter.GetAtPath(path) is TextureImporter importer)
            {
                importer.sRGBTexture = true;
                importer.textureType = TextureImporterType.Default;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.mipmapEnabled = true;
                importer.maxTextureSize = 4096;
                importer.textureCompression = TextureImporterCompression.CompressedHQ;
                importer.SaveAndReimport();
            }
        }

        static void WriteRobotVariant(
            Texture2D source,
            string fileName,
            Color32 ceramic)
        {
            Color32[] pixels = source.GetPixels32();
            for (int i = 0; i < pixels.Length; i++)
            {
                Color32 pixel = pixels[i];
                float luminance =
                    (54f * pixel.r + 183f * pixel.g + 19f * pixel.b) / 256f;
                if (luminance >= 118f)
                {
                    // The vendor's white value islands are the large protective shell.
                    // Tint those consistently with Kite; scratches remain because the
                    // original luminance still drives the local shade multiplier.
                    pixels[i] = Shade(ceramic, Mathf.Clamp(
                        0.66f + (luminance - 118f) / 220f, 0.62f, 1.12f));
                }
                else
                {
                    // Understructure remains neutral graphite. The existing RG control
                    // atlas supplies team-coloured insets and service markings above it.
                    byte g = (byte)Mathf.Clamp(
                        Mathf.RoundToInt(luminance * 0.82f + 5f), 4, 104);
                    pixels[i] = new Color32(
                        (byte)(g * 0.88f), (byte)(g * 0.94f), g, pixel.a);
                }
            }

            var output = new Texture2D(
                source.width, source.height, TextureFormat.RGBA32, false, false);
            output.SetPixels32(pixels);
            output.Apply(false, false);
            string path = OutputDir + "/" + fileName;
            File.WriteAllBytes(Path.GetFullPath(path), output.EncodeToPNG());
            Object.DestroyImmediate(output);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);

            if (AssetImporter.GetAtPath(path) is TextureImporter importer)
            {
                importer.sRGBTexture = true;
                importer.textureType = TextureImporterType.Default;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.mipmapEnabled = true;
                importer.maxTextureSize = 4096;
                importer.textureCompression = TextureImporterCompression.CompressedHQ;
                importer.SaveAndReimport();
            }
        }

        static Color32 Recolor(
            Color32 source,
            Color32 primary,
            Color32 ceramic,
            Color32 marking)
        {
            int maximum = Mathf.Max(source.r, Mathf.Max(source.g, source.b));
            int minimum = Mathf.Min(source.r, Mathf.Min(source.g, source.b));
            float luminance = (54f * source.r + 183f * source.g + 19f * source.b) / 256f;
            bool yellowService = source.r > 120 && source.g > 70 && source.b < 100 &&
                                 source.r > source.g * 1.12f;

            if (yellowService)
                return Shade(marking, Mathf.Clamp(0.54f + luminance / 270f, 0.68f, 1.15f));

            // Neutral source plates are intentionally grouped by their authored value,
            // not by UV-space noise: >=88 is the protective ceramic shell, 62-87 the
            // inset field-painted panel, and the lower values are joints/mechanics.
            // A small chroma guard prevents colored wear pixels from being flattened.
            bool neutral = maximum - minimum < 30;
            if (neutral && luminance >= 88f)
                return Shade(ceramic, Mathf.Clamp(0.78f + (luminance - 96f) / 220f,
                    0.62f, 1.14f));
            if (neutral && luminance >= 62f)
                return Shade(primary, Mathf.Clamp(0.82f + (luminance - 74f) / 180f,
                    0.66f, 1.12f));

            // Mechanics retain the source value structure, cooled toward graphite.
            byte g = (byte)Mathf.Clamp(Mathf.RoundToInt(luminance * 0.72f + 11f), 5, 82);
            return new Color32((byte)(g * 0.88f), (byte)(g * 0.94f), g, source.a);
        }

        static Color32 Shade(Color32 color, float shade)
        {
            return new Color32(
                (byte)Mathf.Clamp(Mathf.RoundToInt(color.r * shade), 0, 255),
                (byte)Mathf.Clamp(Mathf.RoundToInt(color.g * shade), 0, 255),
                (byte)Mathf.Clamp(Mathf.RoundToInt(color.b * shade), 0, 255),
                255);
        }

        static void EnsureFolders()
        {
            EnsureFolder("Assets", "Resources");
            EnsureFolder("Assets/Resources", "Textures");
            EnsureFolder("Assets/Resources/Textures", "Character");
            EnsureFolder("Assets/Resources/Textures/Character", "TeamArmor");
        }

        static void EnsureFolder(string parent, string child)
        {
            string path = parent + "/" + child;
            if (!AssetDatabase.IsValidFolder(path))
                AssetDatabase.CreateFolder(parent, child);
        }
    }
}
