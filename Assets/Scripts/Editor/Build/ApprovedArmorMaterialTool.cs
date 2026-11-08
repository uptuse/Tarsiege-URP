using System;
using System.Globalization;
using System.Linq;
using System.IO;

using UnityEditor;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Repairs the approved armor material contract without changing authored colour.
    /// Painted ceramic: metallic 0-.15, smoothness .30-.55.
    /// Exposed metal: metallic .75-1, smoothness .25-.60.
    /// Team wear, dirt and paint roughness remain owned by ArtDirectionProfile.
    /// </summary>
    internal static class ApprovedArmorMaterialTool
    {
        const string ApprovedRoot = "Assets/Materials/Character/Approved";
        const string BreakerPath =
            ApprovedRoot + "/Heavy/M_Breaker_Heavy_Armor.mat";
        const string RoamerRoot = ApprovedRoot + "/Medium";

[MenuItem("Let Gravity Wait/Armor/Fix Approved Armor Materials")]
        internal static void FixApprovedArmorMaterials()
        {
            Material breaker = RequiredMaterial(BreakerPath);
            breaker.globalIlluminationFlags =
                MaterialGlobalIlluminationFlags.RealtimeEmissive;
            if (breaker.HasProperty("_EmissionColor"))
                breaker.SetColor("_EmissionColor", Color.black);
            Finish(breaker);

            Material head = CreateOrUpdateMediumHeadPbr();
            Shader mediumLivery = Shader.Find("Tarsiege/Character/MediumLivery");
            if (mediumLivery == null)
                throw new InvalidOperationException(
                    "Production Medium livery shader is unavailable.");
            Texture2D mediumSurface = RequiredTexture(
                "Assets/Resources/Textures/Character/RoamerMediumApproved/" +
                "T_Roamer_Medium_SurfaceDetail.png");
            Texture2D mediumNormal = RequiredTexture(
                "Assets/Resources/Textures/Character/RoamerMediumApproved/" +
                "T_Roamer_Medium_SurfaceNormal.png");
            Material[] roamerMaterials = FindMaterials(RoamerRoot);
            if (roamerMaterials.Length != 7)
                throw new InvalidOperationException(
                    "Expected 7 approved Roamer materials, found " +
                    roamerMaterials.Length + ".");
            foreach (Material material in roamerMaterials)
            {
                if (material == head) continue;
                bool line = material.name == "M_Roamer_Medium_Line";
                if (!line)
                {
                    material.shader = mediumLivery;
                    material.SetTexture("_BaseMap", mediumSurface);
                    material.SetTexture("_BumpMap", mediumNormal);
                    material.SetFloat("_BumpScale", .58f);
                    material.SetFloat("_GlossMapScale", 1f);
                }
                if (material.HasProperty("_MetallicGlossMap"))
                    material.SetTexture("_MetallicGlossMap", null);
                if (material.HasProperty("_Metallic"))
                    material.SetFloat("_Metallic", .13f);
                if (material.HasProperty("_Smoothness"))
                    material.SetFloat("_Smoothness", .28f);
                Finish(material);
            }

            Material[] allMaterials = FindMaterials(ApprovedRoot);
            if (allMaterials.Length != 48)
                throw new InvalidOperationException(
                    "Expected 48 approved armor materials, found " +
                    allMaterials.Length + ".");
            foreach (Material material in allMaterials)
            {
                if (material.name == "M_Kite_Light_ReviewFloor") continue;
                if (material.HasProperty("_GlossMapScale"))
                    material.SetFloat("_GlossMapScale", 1f);
                Finish(material);
            }

            WireMediumHeadPbr(head);
            WireMicroDetail();
            AssetDatabase.SaveAssets();
            Debug.Log("[ApprovedArmor] Shipped Gale Vanguard / Forge Warden " +
                      "Medium materials and isolated faction head atlases.");
        }

        static Material[] FindMaterials(string root)
        {
            return AssetDatabase.FindAssets("t:Material", new[] { root })
                .Select(AssetDatabase.GUIDToAssetPath)
                .Select(AssetDatabase.LoadAssetAtPath<Material>)
                .Where(material => material != null)
                .OrderBy(material => material.name, StringComparer.Ordinal)
                .ToArray();
        }

        static Material RequiredMaterial(string path)
        {
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
                throw new InvalidOperationException("Missing approved material: " + path);
            return material;
        }

static Texture2D RequiredTexture(string path)
        {
            Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (texture == null)
                throw new InvalidOperationException("Missing approved texture: " + path);
            return texture;
        }

static void ConfigureMediumHeadTexture(
            string path, bool linear, bool normalMap, bool highQuality)
        {
            if (AssetImporter.GetAtPath(path) is not TextureImporter importer)
                throw new InvalidOperationException(
                    "Missing Medium head texture importer: " + path);
            importer.textureType = normalMap
                ? TextureImporterType.NormalMap
                : TextureImporterType.Default;
            importer.sRGBTexture = !linear;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.filterMode = FilterMode.Trilinear;
            importer.mipmapEnabled = true;
            importer.anisoLevel = 8;
            importer.maxTextureSize = 2048;
            importer.alphaIsTransparency = false;
            importer.textureCompression = highQuality
                ? TextureImporterCompression.CompressedHQ
                : TextureImporterCompression.Compressed;
            importer.compressionQuality = 100;
            importer.SaveAndReimport();
        }

static Material CreateOrUpdateMediumHeadPbr()
        {
            const string textureRoot =
                "Assets/Resources/Textures/Character/RoamerMediumApproved/";
            string[] colorTextures =
            {
                "T_Roamer_Medium_Head_Gale_BaseColor.png",
                "T_Roamer_Medium_Head_Forge_BaseColor.png",
                "T_Roamer_Medium_Head_Gale_Emissive.png",
                "T_Roamer_Medium_Head_Forge_Emissive.png"
            };
            string[] linearTextures =
            {
                "T_Roamer_Medium_Head_Gale_MetallicSmoothness.png",
                "T_Roamer_Medium_Head_Forge_MetallicSmoothness.png",
                "T_Roamer_Medium_Head_AO.png"
            };
            foreach (string name in colorTextures)
                ConfigureMediumHeadTexture(
                    textureRoot + name, false, false, false);
            foreach (string name in linearTextures)
                ConfigureMediumHeadTexture(
                    textureRoot + name, true, false, true);
            ConfigureMediumHeadTexture(
                textureRoot + "T_Roamer_Medium_Head_NormalGL.png",
                true, true, true);

            const string materialPath =
                "Assets/Materials/Character/Approved/Medium/" +
                "M_Roamer_Medium_Head.mat";
            Material material = AssetDatabase.LoadAssetAtPath<Material>(
                materialPath);
            if (material == null)
            {
                Shader shader = Shader.Find("Universal Render Pipeline/Lit");
                if (shader == null)
                    throw new InvalidOperationException(
                        "URP Lit shader is unavailable.");
                material = new Material(shader)
                    { name = "M_Roamer_Medium_Head" };
                AssetDatabase.CreateAsset(material, materialPath);
            }

            material.SetColor("_BaseColor", Color.white);
            material.SetTexture("_BaseMap", RequiredTexture(
                textureRoot + "T_Roamer_Medium_Head_Gale_BaseColor.png"));
            material.SetTexture("_BumpMap", RequiredTexture(
                textureRoot + "T_Roamer_Medium_Head_NormalGL.png"));
            material.SetFloat("_BumpScale", 1f);
            material.SetTexture("_MetallicGlossMap", RequiredTexture(
                textureRoot +
                "T_Roamer_Medium_Head_Gale_MetallicSmoothness.png"));
            material.SetFloat("_Metallic", 1f);
            material.SetFloat("_Smoothness", 1f);
            material.SetFloat("_GlossMapScale", 1f);
            material.SetTexture("_OcclusionMap", RequiredTexture(
                textureRoot + "T_Roamer_Medium_Head_AO.png"));
            material.SetFloat("_OcclusionStrength", 1f);
            material.SetTexture("_EmissionMap", RequiredTexture(
                textureRoot + "T_Roamer_Medium_Head_Gale_Emissive.png"));
            material.SetColor("_EmissionColor", Color.black);
            material.globalIlluminationFlags =
                MaterialGlobalIlluminationFlags.RealtimeEmissive;

            Texture2D micro = RequiredTexture(
                "Assets/Textures/Character/T_ArmorPaint_MicroNormal.png");
            material.SetTexture("_DetailNormalMap", micro);
            material.SetTextureScale(
                "_DetailNormalMap", new Vector2(7f, 7f));
            material.SetTextureOffset("_DetailNormalMap", Vector2.zero);
            material.SetFloat("_DetailNormalMapScale", .32f);
            material.EnableKeyword("_DETAIL_MULX2");
            Finish(material);
            return material;
        }




static void WireMediumHeadPbr(Material head)
        {
            const string prefabPath =
                "Assets/Resources/Prefabs/Character/Approved/Medium/" +
                "PF_Roamer_Medium_Runtime_v1.prefab";
            Material secondary = RequiredMaterial(
                RoamerRoot + "/M_Roamer_Medium_Secondary.mat");
            GameObject root = PrefabUtility.LoadPrefabContents(prefabPath);
            try
            {
                SkinnedMeshRenderer helmet = root
                    .GetComponentsInChildren<SkinnedMeshRenderer>(true)
                    .Single(renderer => renderer.name == "MEDIUM_BaseBody");
                if (helmet.sharedMesh == null ||
                    helmet.sharedMesh.subMeshCount != 2 ||
                    helmet.sharedMesh.GetIndexCount(0) != 3960 ||
                    helmet.sharedMesh.GetIndexCount(1) != 40614)
                    throw new InvalidOperationException(
                        "Medium head/body submesh contract changed.");

                helmet.sharedMaterials = new[] { head, secondary };
                foreach (string name in new[]
                         {
                             "MEDIUM_MediumFang_CentralKeel",
                             "MEDIUM_MediumFang_Intake_L",
                             "MEDIUM_MediumFang_Intake_R"
                         })
                {
                    SkinnedMeshRenderer mouth = root
                        .GetComponentsInChildren<SkinnedMeshRenderer>(true)
                        .Single(renderer => renderer.name == name);
                    if (mouth.sharedMesh == null ||
                        mouth.sharedMesh.subMeshCount != 1)
                        throw new InvalidOperationException(
                            "Medium mouth renderer was not consolidated: " + name);
                    mouth.sharedMaterials = new[] { head };
                    EditorUtility.SetDirty(mouth);
                }

                EditorUtility.SetDirty(helmet);
                PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }


        static void Finish(Material material)
        {
            if (material.shader != null && material.shader.name ==
                "Tarsiege/Character/MediumLivery")
            {
                material.EnableKeyword("_DETAIL_MULX2");
                EditorUtility.SetDirty(material);
                return;
            }
            UnityEditor.BaseShaderGUI.SetMaterialKeywords(
                material,
                UnityEditor.Rendering.Universal.ShaderGUI.LitGUI.SetMaterialKeywords);
            EditorUtility.SetDirty(material);
        }

        [MenuItem("Let Gravity Wait/Armor/Lock + Export Arctic vs Ember Palette")]
        internal static void LockAndExportArcticVsEmberPalette()
        {
            // ArtDirection.asset is forge output. Rebuild it from the locked field
            // initializers before exporting the exact palette consumed by PIL tools.
            AestheticForge.Run();
            AssetDatabase.SaveAssets();

            ArtDirectionProfile profile = AssetDatabase.LoadAssetAtPath<ArtDirectionProfile>(
                "Assets/Resources/Data/Presentation/ArtDirection.asset");
            if (profile == null)
                throw new InvalidOperationException("Missing forged ArtDirection profile.");

            const string relative =
                "Artifacts/review/armor-materials-20260826/livery-palette.json";
            string absolute = Path.Combine(Forge.ProjectRoot, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(absolute));
            string json = "{\n" +
                "  \"scheme\": \"A_arctic_vs_ember\",\n" +
                "  \"owner_tweak\": \"stronger green and orange splashes\",\n" +
                "  \"gale\": " + TeamJson(
                    profile.alphaArmorBase, profile.alphaArmorFrame,
                    profile.alphaArmorTeamPanel, profile.alphaArmorAccent,
                    profile.alphaArmorEmissive, profile.fieldMaintainedWear,
                    profile.fieldMaintainedDirt, profile.armorPaintRoughness) + ",\n" +
                "  \"forge\": " + TeamJson(
                    profile.betaArmorBase, profile.betaArmorFrame,
                    profile.betaArmorTeamPanel, profile.betaArmorAccent,
                    profile.betaArmorEmissive, profile.forgeCalibratedWear,
                    profile.forgeCalibratedDirt, profile.forgePaintRoughness) + "\n" +
                "}\n";
            File.WriteAllText(absolute, json);
            Debug.Log("[ApprovedArmor] Locked Arctic vs Ember and exported " + relative);
        }

        static string TeamJson(Color baseColor, Color frame, Color panel,
            Color accent, Color emissive, float wear, float dirt,
            float paintRoughness)
        {
            return "{\"base\":" + ColorJson(baseColor) +
                   ",\"frame\":" + ColorJson(frame) +
                   ",\"panel\":" + ColorJson(panel) +
                   ",\"accent\":" + ColorJson(accent) +
                   ",\"emissive\":" + ColorJson(emissive) +
                   ",\"wear\":" + Number(wear) +
                   ",\"dirt\":" + Number(dirt) +
                   ",\"paintRoughness\":" + Number(paintRoughness) + "}";
        }

        static string ColorJson(Color color)
        {
            return "[" + Number(color.r) + "," + Number(color.g) + "," +
                   Number(color.b) + "]";
        }

        static string Number(float value) =>
            value.ToString("0.######", CultureInfo.InvariantCulture);
    

static void WireMicroDetail()
        {
            const string microPath =
                "Assets/Textures/Character/T_ArmorPaint_MicroNormal.png";
            Texture2D micro = AssetDatabase.LoadAssetAtPath<Texture2D>(microPath);
            if (micro == null)
                throw new InvalidOperationException("Missing micro normal: " + microPath);

            foreach (Material material in FindMaterials(ApprovedRoot))
            {
                bool variant = material.name.EndsWith(
                                   "_Gale", StringComparison.OrdinalIgnoreCase) ||
                               material.name.EndsWith(
                                   "_Forge", StringComparison.OrdinalIgnoreCase);
                bool excluded = variant ||
                                material.name == "M_Kite_Light_ReviewFloor" ||
                                material.name.IndexOf(
                                    "Helmet_Visor",
                                    StringComparison.OrdinalIgnoreCase) >= 0;
                if (excluded) continue;

                float tiling;
                float strength;
                if (material.name.StartsWith(
                        "M_Kite_Light_", StringComparison.OrdinalIgnoreCase))
                {
                    tiling = 8f;
                    strength = .28f;
                }
                else if (material.name.StartsWith(
                             "M_Roamer_Medium_",
                             StringComparison.OrdinalIgnoreCase))
                {
                    tiling = 7f;
                    strength = .32f;
                }
                else
                {
                    tiling = 6f;
                    strength = .30f;
                }

                material.SetTexture("_DetailNormalMap", micro);
                material.SetTextureScale(
                    "_DetailNormalMap", new Vector2(tiling, tiling));
                material.SetTextureOffset("_DetailNormalMap", Vector2.zero);
                material.SetFloat("_DetailNormalMapScale", strength);
                // URP 17.5's public two-argument finisher omits the internal
                // LitDetailGUI pass, so seed its sole local keyword first.
                material.EnableKeyword("_DETAIL_MULX2");
                Finish(material);
            }
        }


static void ConfigureMaskImporter(string path)
        {
            if (AssetImporter.GetAtPath(path) is not TextureImporter importer)
                throw new InvalidOperationException(
                    "Missing texture importer for " + path);
            importer.textureType = TextureImporterType.Default;
            importer.sRGBTexture = false;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.filterMode = FilterMode.Trilinear;
            importer.mipmapEnabled = true;
            importer.anisoLevel = 8;
            importer.maxTextureSize = 2048;
            importer.textureCompression = TextureImporterCompression.CompressedHQ;
            importer.compressionQuality = 100;
            importer.SaveAndReimport();
        }


static Texture2D LoadPng(string path)
        {
            string absolute = Forge.ToAbsolute(path);
            if (!File.Exists(absolute))
                throw new InvalidOperationException("Missing texture: " + path);
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
            if (!texture.LoadImage(File.ReadAllBytes(absolute), false))
            {
                UnityEngine.Object.DestroyImmediate(texture);
                throw new InvalidOperationException("Could not decode texture: " + path);
            }
            return texture;
        }


static void PackMetallicSmoothness(
            string metallicPath, string roughnessPath, string outputPath)
        {
            Texture2D metallic = LoadPng(metallicPath);
            Texture2D roughness = LoadPng(roughnessPath);
            Texture2D packed = null;
            try
            {
                if (metallic.width != roughness.width ||
                    metallic.height != roughness.height)
                    throw new InvalidOperationException(
                        "Kite helmet metallic/roughness dimensions do not match.");

                Color32[] metalPixels = metallic.GetPixels32();
                Color32[] roughPixels = roughness.GetPixels32();
                var packedPixels = new Color32[metalPixels.Length];
                for (int i = 0; i < packedPixels.Length; i++)
                {
                    byte metal = metalPixels[i].r;
                    byte smooth = (byte)(255 - roughPixels[i].r);
                    packedPixels[i] = new Color32(metal, metal, metal, smooth);
                }

                packed = new Texture2D(metallic.width, metallic.height,
                    TextureFormat.RGBA32, false, true);
                packed.SetPixels32(packedPixels);
                packed.Apply(false, false);
                string absolute = Forge.ToAbsolute(outputPath);
                Directory.CreateDirectory(Path.GetDirectoryName(absolute));
                File.WriteAllBytes(absolute, packed.EncodeToPNG());
                AssetDatabase.ImportAsset(
                    outputPath, ImportAssetOptions.ForceSynchronousImport);
                ConfigureMaskImporter(outputPath);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(metallic);
                UnityEngine.Object.DestroyImmediate(roughness);
                if (packed != null) UnityEngine.Object.DestroyImmediate(packed);
            }
        }


 [MenuItem("Let Gravity Wait/Armor/Pack + Wire Kite Masks")]
        internal static void PackAndWireKiteMasks()
        {
            const string textureRoot =
                "Assets/Resources/Textures/Character/KiteLightApproved/";
            const string metallicPath =
                textureRoot + "T_Kite_Light_Helmet_Metallic.png";
            const string roughnessPath =
                textureRoot + "T_Kite_Light_Helmet_Roughness.png";
            const string packedPath =
                textureRoot + "T_Kite_Light_Helmet_MetallicSmoothness.png";

            PackMetallicSmoothness(metallicPath, roughnessPath, packedPath);
            Texture2D packed = AssetDatabase.LoadAssetAtPath<Texture2D>(packedPath);
            if (packed == null)
                throw new InvalidOperationException(
                    "Packed Kite helmet mask did not import: " + packedPath);

            foreach (string role in new[]
                     { "Crown", "Face", "Lower", "Snout", "Temple" })
            {
                Material material = RequiredMaterial(
                    ApprovedRoot + "/Light/M_Kite_Light_Helmet_" + role + ".mat");
                material.SetTexture("_MetallicGlossMap", packed);
                material.SetFloat("_Smoothness", 1f);
                material.SetFloat("_GlossMapScale", 1f);
                Finish(material);
            }

            Material line = RequiredMaterial(
                RoamerRoot + "/M_Roamer_Medium_Line.mat");
            line.globalIlluminationFlags =
                MaterialGlobalIlluminationFlags.RealtimeEmissive;
            line.SetColor("_EmissionColor", Color.black);
            Finish(line);

            WireMicroDetail();
            AssetDatabase.SaveAssets();
            Debug.Log("[ApprovedArmor] Packed and wired the Kite helmet mask, " +
                      "enabled Roamer line emission, and unified armor micro detail.");
        }
}
}
