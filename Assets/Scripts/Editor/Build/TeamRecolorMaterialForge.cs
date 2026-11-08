using System;
using UnityEditor;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Converts the four shipped vehicle hull materials to keyed team recolouring.
    /// Source albedo/PBR maps remain the source of surface truth; only selected
    /// authored paint colours move to the Gale/Forge palette at runtime.
    /// </summary>
    internal static class TeamRecolorMaterialForge
    {
        sealed class Hull
        {
            public string label;
            public string material;
            public string albedo;
            public string normal;
            public string metallic;
            public string roughness;
            public string occlusion;
            public string emission;
            public Color32 keyA;
            public Color32 keyB;
            public float toleranceA;
            public float toleranceB;
            public float lumaA;
            public float lumaB;
            public float strengthA;
            public float strengthB;
            public float targetA;
            public float targetB;
            public float metallicValue;
            public float smoothness;
        }

        static readonly Hull[] Hulls =
        {
            new Hull
            {
                label = "Dart / Shrike",
                material = "Assets/SF_Fighter/Materials/SciFi_Fighters-Fleet.mat",
                albedo = "Assets/SF_Fighter/Textures/SF_Fighter-Albedo.tif",
                normal = "Assets/SF_Fighter/Textures/SF_Fighter-Normal.tif",
                emission = "Assets/SF_Fighter/Textures/SF_Fighter-Glow.tif",
                keyA = new Color32(0xA8, 0x6B, 0x05, 0xFF),
                keyB = new Color32(0x4C, 0x4E, 0x50, 0xFF),
                toleranceA = .085f, toleranceB = .022f,
                lumaA = .48f, lumaB = .28f,
                strengthA = 1f, strengthB = .34f,
                targetA = 2f, targetB = 0f,
                metallicValue = .18f, smoothness = .52f,
            },
            new Hull
            {
                label = "Kestrel / Sparrow",
                material = "Assets/Sparrow_Fighter/Meshes/Materials/Sparrow_blue.mat",
                albedo = "Assets/Sparrow_Fighter/Textures/Sparrow_blue.tif",
                normal = "Assets/Sparrow_Fighter/Textures/Sparrow_normal.tif",
                metallic = "Assets/Sparrow_Fighter/Textures/Sparrow_metallic.tif",
                roughness = "Assets/Sparrow_Fighter/Textures/Sparrow_roughness.tif",
                occlusion = "Assets/Sparrow_Fighter/Textures/Sparrow_AO.tif",
                emission = "Assets/Sparrow_Fighter/Textures/Sparrow_emissive.tif",
                keyA = new Color32(0x08, 0x83, 0xA2, 0xFF),
                keyB = new Color32(0xE1, 0x61, 0x04, 0xFF),
                toleranceA = .095f, toleranceB = .075f,
                lumaA = .60f, lumaB = .48f,
                strengthA = .92f, strengthB = 1f,
                targetA = 0f, targetB = 2f,
                metallicValue = 1f, smoothness = .88f,
            },
            new Hull
            {
                label = "Rook / Havoc",
                material = "Assets/F3_Corvette/Meshes/Materials/F3_Grey.mat",
                albedo = "Assets/F3_Corvette/Textures/F3_Grey.tif",
                normal = "Assets/F3_Corvette/Textures/F3_normal.tif",
                metallic = "Assets/F3_Corvette/Textures/F3_metallic.tif",
                roughness = "Assets/F3_Corvette/Textures/F3_roughness.tif",
                occlusion = "Assets/F3_Corvette/Textures/F3_AO.tif",
                emission = "Assets/F3_Corvette/Textures/F3_glow.tif",
                keyA = new Color32(0x31, 0x33, 0x35, 0xFF),
                keyB = new Color32(0xA9, 0x45, 0x10, 0xFF),
                toleranceA = .035f, toleranceB = .075f,
                lumaA = .30f, lumaB = .44f,
                strengthA = .62f, strengthB = 1f,
                targetA = 0f, targetB = 2f,
                metallicValue = 1f, smoothness = .84f,
            },
            new Hull
            {
                label = "Caravan R-35",
                material = "Assets/R35/Meshes/Materials/R35.mat",
                albedo = "Assets/R35/Textures/R35_Diffuse1.tif",
                normal = "Assets/R35/Textures/R35_Normal.tif",
                metallic = "Assets/R35/Textures/R35_Metallic.tif",
                roughness = "Assets/R35/Textures/R35_Roughness.tif",
                emission = "Assets/R35/Textures/R35_Glow.tif",
                keyA = new Color32(0xA8, 0x50, 0x09, 0xFF),
                keyB = new Color32(0x51, 0x53, 0x52, 0xFF),
                toleranceA = .075f, toleranceB = .024f,
                lumaA = .50f, lumaB = .30f,
                strengthA = 1f, strengthB = .38f,
                targetA = 2f, targetB = 0f,
                metallicValue = 1f, smoothness = .86f,
            },
        };

        [MenuItem("Let Gravity Wait/Presentation/Forge Team Recolour Materials")]
        internal static void Run()
        {
            Shader shader = Shader.Find("Tarsiege/TeamRecolor");
            if (shader == null)
                throw new InvalidOperationException("Missing Tarsiege/TeamRecolor");

            foreach (Hull hull in Hulls)
                Configure(hull, shader);
            SyncArmorPalette();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            Debug.Log("[TeamRecolor] Preserved authored PBR maps and keyed faction paint " +
                      "for all four vehicle hulls; synchronized Gale/Forge armor palette.");
        }

        static void Configure(Hull hull, Shader shader)
        {
            Material material = AssetDatabase.LoadAssetAtPath<Material>(hull.material);
            if (material == null)
                throw new InvalidOperationException("Missing hull material: " + hull.material);

            material.shader = shader;
            material.SetTexture("_BaseMap", Texture(hull.albedo));
            material.SetTexture("_BumpMap", Texture(hull.normal));
            material.SetTexture("_MetallicGlossMap", OptionalTexture(hull.metallic));
            material.SetTexture("_RoughnessMap", OptionalTexture(hull.roughness));
            material.SetTexture("_OcclusionMap", OptionalTexture(hull.occlusion));
            material.SetTexture("_EmissionMap", OptionalTexture(hull.emission));
            material.SetColor("_BaseColor", Color.white);
            material.SetColor("_EmissionColor", Color.white * 1.15f);
            material.SetFloat("_BumpScale", 1f);
            material.SetFloat("_Metallic", hull.metallicValue);
            material.SetFloat("_Smoothness", hull.smoothness);
            material.SetFloat("_OcclusionStrength", string.IsNullOrEmpty(hull.occlusion) ? 0f : 1f);
            material.SetFloat("_UseSeparateRoughness",
                string.IsNullOrEmpty(hull.roughness) ? 0f : 1f);
            material.SetColor("_TeamPrimary", TeamUtil.BodyPaintColor(Team.Alpha));
            material.SetColor("_TeamSecondary", TeamUtil.BodySecondaryPaintColor(Team.Alpha));
            material.SetColor("_TeamAccent", TeamUtil.AccentColor(Team.Alpha));
            material.SetColor("_KeyA", hull.keyA);
            material.SetColor("_KeyB", hull.keyB);
            material.SetFloat("_KeyATolerance", hull.toleranceA);
            material.SetFloat("_KeyBTolerance", hull.toleranceB);
            material.SetFloat("_KeyALumaTolerance", hull.lumaA);
            material.SetFloat("_KeyBLumaTolerance", hull.lumaB);
            material.SetFloat("_KeyAStrength", hull.strengthA);
            material.SetFloat("_KeyBStrength", hull.strengthB);
            material.SetFloat("_KeyATarget", hull.targetA);
            material.SetFloat("_KeyBTarget", hull.targetB);
            material.SetFloat("_LuminancePreservation", .84f);
            material.enableInstancing = true;
            EditorUtility.SetDirty(material);
            Debug.Log("[TeamRecolor] " + hull.label + " <- " + hull.material);
        }

        static void SyncArmorPalette()
        {
            ArtDirectionProfile profile = AssetDatabase.LoadAssetAtPath<ArtDirectionProfile>(
                "Assets/Resources/Data/Presentation/ArtDirection.asset");
            if (profile == null)
                throw new InvalidOperationException("Missing ArtDirection profile");
            ArtDirectionProfile defaults = ScriptableObject.CreateInstance<ArtDirectionProfile>();
            profile.alphaArmorPrimary = defaults.alphaArmorPrimary;
            profile.alphaArmorSecondary = defaults.alphaArmorSecondary;
            profile.alphaArmorMarking = defaults.alphaArmorMarking;
            profile.alphaArmorEmissive = defaults.alphaArmorEmissive;
            profile.betaArmorPrimary = defaults.betaArmorPrimary;
            profile.betaArmorSecondary = defaults.betaArmorSecondary;
            profile.betaArmorMarking = defaults.betaArmorMarking;
            profile.betaArmorEmissive = defaults.betaArmorEmissive;
            profile.fieldMaintainedWear = defaults.fieldMaintainedWear;
            profile.fieldMaintainedDirt = defaults.fieldMaintainedDirt;
            profile.armorPaintRoughness = defaults.armorPaintRoughness;
            profile.forgeCalibratedWear = defaults.forgeCalibratedWear;
            profile.forgeCalibratedDirt = defaults.forgeCalibratedDirt;
            profile.forgePaintRoughness = defaults.forgePaintRoughness;
            UnityEngine.Object.DestroyImmediate(defaults);
            EditorUtility.SetDirty(profile);
        }

        static Texture2D Texture(string path)
        {
            Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (texture == null)
                throw new InvalidOperationException("Missing texture: " + path);
            return texture;
        }

        static Texture2D OptionalTexture(string path) =>
            string.IsNullOrEmpty(path) ? null : Texture(path);
    }
}
