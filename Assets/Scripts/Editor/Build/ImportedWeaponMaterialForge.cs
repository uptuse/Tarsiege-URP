using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Preserves the authored PBR look of the two downloaded weapon swaps. The glTF
    /// source arrives fully wired by glTFast; the FBX ships loose textures, so its URP
    /// materials and packed channel maps are rebuilt deterministically by the forge.
    /// </summary>
    internal static class ImportedWeaponMaterialForge
    {
        const string PlasmaRifleRoot =
            "Assets/Content/Weapons/LockedModels/Swaps/PlasmaRifle/PlasmaRifle/plasma-rifle/";
        const string TextureRoot = PlasmaRifleRoot + "textures/";
        const string MaterialRoot = PlasmaRifleRoot + "materials/";
        const string ReplacementRoot =
            "Assets/Content/Weapons/LockedModels/Replacements/";
        const string ReplacementMaterialRoot = ReplacementRoot + "Materials/";
        static readonly Dictionary<string, Texture2D> AuthoredBaseCache = new();
        internal static bool Apply(string weaponId, GameObject model)
        {
            // These donors have no useful image-map material language. Their named
            // renderer/material parts receive an explicitly authored finish layout.
            if (weaponId == "gun_spinfusor" || weaponId == "gun_grenade")
                return false;

            if (weaponId == "gun_chaingun")
                return ApplyReplacementPbr(model, "HeavyAssaultRifle",
                    "heavy-assault-rifle", true);
            if (weaponId == "gun_mortar")
                return ApplyReplacementPbr(model, "CybertronCannon",
                    "cybertron-cannon", false);
            if (weaponId == "gun_laser")
                return ApplyReplacementPbr(model, "NemesisSniperRifle",
                    "nemesis-sniper-rifle", true);

            if (weaponId != "gun_blaster") return false;

            Material body = BuildBodyMaterial();
            Material sight = BuildSightMaterial();
            foreach (Renderer renderer in model.GetComponentsInChildren<Renderer>(true))
            {
                Material replacement = renderer.name == "Object017" ? sight : body;
                Material[] slots = renderer.sharedMaterials;
                for (int i = 0; i < slots.Length; i++) slots[i] = replacement;
                renderer.sharedMaterials = slots;
            }
            return true;
        }

        static bool ApplyReplacementPbr(GameObject model, string materialName,
                                        string textureFolder, bool hasPackedMaps)
        {
            string root = ReplacementRoot + "Textures/" + textureFolder + "/";
            string sourceBasePath = root + "Image_0.png";
            Texture2D baseMap = AssetDatabase.LoadAssetAtPath<Texture2D>(sourceBasePath);
            if (baseMap == null) return false;

            Material material = LoadOrCreateAt(
                ReplacementMaterialRoot + "M_" + materialName + ".mat");
            bool preserveAuthored = materialName == "HeavyAssaultRifle";
            if (!preserveAuthored)
                baseMap = BakeAuthoredBaseMap(sourceBasePath,
                    root + "AuthoredBaseColor.png", materialName);
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null)
                throw new System.InvalidOperationException("Missing weapon PBR shader");
            material.shader = shader;
            material.SetTexture("_BaseMap", baseMap);
            material.SetColor("_BaseColor", Color.white);
            material.SetFloat("_Metallic", 0f);
            material.SetFloat("_Smoothness", .42f);
            material.SetTexture("_MetallicGlossMap", null);
            material.SetTexture("_BumpMap", null);
            material.DisableKeyword("_METALLICSPECGLOSSMAP");
            material.DisableKeyword("_NORMALMAP");
            if (hasPackedMaps)
            {
                string ormPath = root + "Image_1.png";
                string normalPath = root + "Image_2.png";
                Texture2D metallicSmoothness = PackGltfMetallicSmoothness(ormPath,
                    root + "MetallicSmoothness.png");
                material.SetTexture("_MetallicGlossMap", metallicSmoothness);
                material.SetFloat("_Metallic", 1f);
                material.SetFloat("_Smoothness", 1f);
                material.EnableKeyword("_METALLICSPECGLOSSMAP");
                Texture2D normal = AssetDatabase.LoadAssetAtPath<Texture2D>(normalPath);
                ConfigureNormalMap(normalPath);
                material.SetTexture("_BumpMap", normal);
                material.SetFloat("_BumpScale", 1f);
                material.EnableKeyword("_NORMALMAP");
            }
            if (materialName == "NemesisSniperRifle")
            {
                // Its packed map marks nearly the entire shell as polished metal.
                // Keep the authored microdetail and relative breakup, but make the
                // broad khaki panels read as coated weapon ceramic rather than chrome.
                material.SetFloat("_Metallic", .14f);
                material.SetFloat("_Smoothness", .48f);
            }
            ConfigureOpaque(material);
            EditorUtility.SetDirty(material);

            foreach (Renderer renderer in model.GetComponentsInChildren<Renderer>(true))
            {
                Material[] slots = renderer.sharedMaterials;
                for (int i = 0; i < slots.Length; i++) slots[i] = material;
                renderer.sharedMaterials = slots;
            }
            return true;
        }

        /// <summary>
        /// Bakes the shared arsenal palette into the donor's own UV-authored albedo.
        /// This preserves mirrored islands, receiver panels, warning rails, wear and
        /// decals; no runtime shader chooses colours and no spatial noise creates the
        /// layout. The three mappings below are intentionally weapon-specific.
        /// </summary>
        static Texture2D BakeAuthoredBaseMap(string sourcePath, string outputPath,
                                             string materialName)
        {
            if (AuthoredBaseCache.TryGetValue(outputPath, out Texture2D cached) &&
                cached != null)
                return cached;

            Texture2D source = ReadableCopy(sourcePath);
            Color[] pixels = source.GetPixels();
            for (int i = 0; i < pixels.Length; i++)
            {
                Color authored = pixels[i].gamma;
                Color result = authored;
                if (materialName == "CybertronCannon")
                {
                    if (IsBlueEquipmentPaint(authored))
                        result = RecolourPreservingValue(authored,
                            new Color(.29f, .33f, .28f), .82f);
                    else if (Saturation(authored) < .13f && Luma(authored) > .38f)
                        result = Color.Lerp(authored,
                            RecolourPreservingValue(authored,
                                new Color(.57f, .50f, .40f), .76f), .72f);
                }
                else if (materialName == "NemesisSniperRifle")
                {
                    result = ApplyPaintRegion(result, authored,
                        new Color32(0x99, 0x99, 0x7C, 0xFF),
                        new Color(.53f, .45f, .33f), .12f, .70f, .95f, .55f);
                    result = ApplyPaintRegion(result, authored,
                        new Color32(0x78, 0x1E, 0x1D, 0xFF),
                        new Color(.62f, .36f, .075f), .095f, .48f, .82f, .64f);
                    if (IsRedServicePaint(authored))
                        result = Color.Lerp(result,
                            RecolourPreservingValue(authored,
                                new Color(.62f, .36f, .075f), .64f), .88f);
                }
                else // Plasma rifle body
                {
                    result = ApplyPaintRegion(result, authored,
                        new Color32(0xA8, 0xA1, 0x97, 0xFF),
                        new Color(.57f, .50f, .40f), .055f, .52f, .44f, .82f);
                    result = ApplyPaintRegion(result, authored,
                        new Color32(0x76, 0x19, 0x1D, 0xFF),
                        new Color(.62f, .36f, .075f), .10f, .48f, .72f, .70f);
                    if (IsRedServicePaint(authored))
                        result = Color.Lerp(result,
                            RecolourPreservingValue(authored,
                                new Color(.62f, .36f, .075f), .70f), .80f);
                }
                result.a = authored.a;
                pixels[i] = result;
            }

            var baked = new Texture2D(source.width, source.height,
                TextureFormat.RGBA32, false, false);
            baked.SetPixels(pixels);
            baked.Apply(false, false);
            File.WriteAllBytes(Path.GetFullPath(outputPath), baked.EncodeToPNG());
            Object.DestroyImmediate(source);
            Object.DestroyImmediate(baked);
            AssetDatabase.ImportAsset(outputPath, ImportAssetOptions.ForceSynchronousImport);
            if (AssetImporter.GetAtPath(outputPath) is TextureImporter importer)
            {
                importer.sRGBTexture = true;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.mipmapEnabled = true;
                importer.textureCompression = TextureImporterCompression.CompressedHQ;
                importer.SaveAndReimport();
            }
            Texture2D loadedBaked = AssetDatabase.LoadAssetAtPath<Texture2D>(outputPath);
            AuthoredBaseCache[outputPath] = loadedBaked;
            return loadedBaked;
        }

        static Color ApplyPaintRegion(Color current, Color authored, Color key,
                                      Color target, float chromaTolerance,
                                      float lumaTolerance, float strength,
                                      float luminancePreservation)
        {
            Vector3 sourceChroma = Chroma(authored);
            Vector3 keyChroma = Chroma(key);
            float chromaDistance = Vector3.Distance(sourceChroma, keyChroma);
            float chroma = 1f - Mathf.SmoothStep(chromaTolerance,
                chromaTolerance * 1.75f, chromaDistance);
            float valueDistance = Mathf.Abs(Luma(authored) - Luma(key));
            float value = 1f - Mathf.SmoothStep(lumaTolerance,
                lumaTolerance * 1.45f, valueDistance);
            float mask = Mathf.Clamp01(chroma * value * strength);

            float sourceLuma = Mathf.Max(Luma(authored), .002f);
            float targetLuma = Mathf.Max(Luma(target), .002f);
            Color valueMatched = target * (sourceLuma / targetLuma);
            valueMatched.r = Mathf.Clamp01(valueMatched.r);
            valueMatched.g = Mathf.Clamp01(valueMatched.g);
            valueMatched.b = Mathf.Clamp01(valueMatched.b);
            Color recoloured = Color.Lerp(target, valueMatched, luminancePreservation);
            recoloured.a = current.a;
            return Color.Lerp(current, recoloured, mask);
        }

        static float Luma(Color color) =>
            color.r * .2126f + color.g * .7152f + color.b * .0722f;

        static float Saturation(Color color)
        {
            float high = Mathf.Max(color.r, Mathf.Max(color.g, color.b));
            float low = Mathf.Min(color.r, Mathf.Min(color.g, color.b));
            return high > .001f ? (high - low) / high : 0f;
        }

        static bool IsBlueEquipmentPaint(Color color) =>
            color.b > .16f && color.b > color.r * 1.14f &&
            color.b > color.g * 1.045f && Saturation(color) > .14f;

        static bool IsRedServicePaint(Color color) =>
            color.r > .12f && color.r > color.g * 1.26f &&
            color.r > color.b * 1.16f;

        static Color RecolourPreservingValue(Color source, Color target,
                                             float luminancePreservation)
        {
            float sourceLuma = Mathf.Max(Luma(source), .002f);
            float targetLuma = Mathf.Max(Luma(target), .002f);
            Color matched = target * (sourceLuma / targetLuma);
            matched.r = Mathf.Clamp01(matched.r);
            matched.g = Mathf.Clamp01(matched.g);
            matched.b = Mathf.Clamp01(matched.b);
            matched.a = source.a;
            Color result = Color.Lerp(target, matched, luminancePreservation);
            result.a = source.a;
            return result;
        }

        static Vector3 Chroma(Color color)
        {
            float total = Mathf.Max(color.r + color.g + color.b, .001f);
            return new Vector3(color.r / total, color.g / total, color.b / total);
        }

        static Texture2D PackGltfMetallicSmoothness(string ormPath, string output)
        {
            Texture2D existing = AssetDatabase.LoadAssetAtPath<Texture2D>(output);
            if (existing != null) return existing;
            Texture2D orm = ReadableCopy(ormPath);
            Color[] pixels = orm.GetPixels();
            for (int i = 0; i < pixels.Length; i++)
                pixels[i] = new Color(pixels[i].b, 0f, 0f, 1f - pixels[i].g);
            var packed = new Texture2D(orm.width, orm.height, TextureFormat.RGBA32,
                false, true);
            packed.SetPixels(pixels);
            packed.Apply();
            File.WriteAllBytes(Path.GetFullPath(output), packed.EncodeToPNG());
            Object.DestroyImmediate(orm);
            Object.DestroyImmediate(packed);
            AssetDatabase.ImportAsset(output, ImportAssetOptions.ForceSynchronousImport);
            TextureImporter importer = AssetImporter.GetAtPath(output) as TextureImporter;
            if (importer != null)
            {
                importer.sRGBTexture = false;
                importer.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(output);
        }

        static void ConfigureNormalMap(string path)
        {
            TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer != null && importer.textureType != TextureImporterType.NormalMap)
            {
                importer.textureType = TextureImporterType.NormalMap;
                importer.sRGBTexture = false;
                importer.SaveAndReimport();
            }
        }

        static Material BuildBodyMaterial()
        {
            Texture2D metallicSmoothness = PackMetallicSmoothness();
            Texture2D authoredBase = BakeAuthoredBaseMap(
                TextureRoot + "gun_BaseColor.png",
                TextureRoot + "gun_AuthoredBaseColor.png", "PlasmaRifleBody");
            Material material = LoadOrCreate("M_PlasmaRifle_Body");
            Shader pbrShader = Shader.Find("Universal Render Pipeline/Lit");
            if (pbrShader == null)
                throw new System.InvalidOperationException(
                    "Missing Universal Render Pipeline/Lit shader");
            material.shader = pbrShader;
            material.SetTexture("_BaseMap", authoredBase);
            material.SetColor("_BaseColor", Color.white);
            material.SetTexture("_BumpMap", Texture("gun_Normal.png"));
            material.SetFloat("_BumpScale", 1f);
            material.EnableKeyword("_NORMALMAP");
            material.SetTexture("_MetallicGlossMap", metallicSmoothness);
            material.SetFloat("_Metallic", 1f);
            material.SetFloat("_Smoothness", 1f);
            material.EnableKeyword("_METALLICSPECGLOSSMAP");
            material.SetTexture("_OcclusionMap", Texture("gun_AmbientOcclusion.png"));
            material.SetFloat("_OcclusionStrength", 1f);
            material.EnableKeyword("_OCCLUSIONMAP");
            SetEmission(material, Texture("gun_Emissive.png"), 1.35f);
            ConfigureOpaque(material);
            EditorUtility.SetDirty(material);
            return material;
        }

        static Material BuildSightMaterial()
        {
            Texture2D baseOpacity = PackSightBaseOpacity();
            Material material = LoadOrCreate("M_PlasmaRifle_Sight");
            material.shader = Shader.Find("Universal Render Pipeline/Lit");
            material.SetTexture("_BaseMap", baseOpacity);
            material.SetColor("_BaseColor", Color.white);
            SetEmission(material, Texture("sight_Emissive.png"), 2f);
            material.SetFloat("_Metallic", 0f);
            material.SetFloat("_Smoothness", .82f);
            ConfigureTransparent(material);
            EditorUtility.SetDirty(material);
            return material;
        }

        static Material LoadOrCreate(string name)
        {
            EnsureFolder(MaterialRoot.TrimEnd('/'));
            string path = MaterialRoot + name + ".mat";
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material != null) return material;
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            material = new Material(shader) { name = name };
            AssetDatabase.CreateAsset(material, path);
            return material;
        }

        static Material LoadOrCreateAt(string path)
        {
            EnsureFolder(Path.GetDirectoryName(path).Replace('\\', '/'));
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material != null) return material;
            material = new Material(Shader.Find("Universal Render Pipeline/Lit"))
            {
                name = Path.GetFileNameWithoutExtension(path)
            };
            AssetDatabase.CreateAsset(material, path);
            return material;
        }

        static void SetEmission(Material material, Texture texture, float intensity)
        {
            material.SetTexture("_EmissionMap", texture);
            material.SetColor("_EmissionColor", Color.white * intensity);
            material.EnableKeyword("_EMISSION");
            material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
        }

        static void ConfigureOpaque(Material material)
        {
            material.SetFloat("_Surface", 0f);
            material.SetFloat("_ZWrite", 1f);
            material.SetFloat("_Cull", (float)CullMode.Back);
            material.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
            material.renderQueue = (int)RenderQueue.Geometry;
        }

        static void ConfigureTransparent(Material material)
        {
            material.SetFloat("_Surface", 1f);
            material.SetFloat("_Blend", 0f);
            material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            material.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            material.SetFloat("_ZWrite", 0f);
            material.SetFloat("_Cull", (float)CullMode.Off);
            material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            material.renderQueue = (int)RenderQueue.Transparent;
        }

        static Texture2D PackMetallicSmoothness()
        {
            string output = TextureRoot + "gun_MetallicSmoothness.png";
            EnsureLinear(output);
            EnsurePacked(output, TextureRoot + "gun_Metallic.png",
                TextureRoot + "gun_Roughness.png", false, true);
            return AssetDatabase.LoadAssetAtPath<Texture2D>(output);
        }

        static Texture2D PackSightBaseOpacity()
        {
            string output = TextureRoot + "sight_BaseColorOpacity.png";
            EnsurePacked(output, TextureRoot + "sight_BaseColor.png",
                TextureRoot + "sight_Opacity.png", true, false);
            return AssetDatabase.LoadAssetAtPath<Texture2D>(output);
        }

        static void EnsureLinear(string path)
        {
            TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer != null && importer.sRGBTexture)
            {
                importer.sRGBTexture = false;
                importer.SaveAndReimport();
            }
        }

        // RGB comes from `colourPath`. Alpha is either opacity or inverse roughness,
        // matching the channel layout expected by URP/Lit.
        static void EnsurePacked(string output, string colourPath, string alphaPath,
                                 bool directAlpha, bool linear)
        {
            if (AssetDatabase.LoadAssetAtPath<Texture2D>(output) != null) return;
            Texture2D colour = ReadableCopy(colourPath);
            Texture2D alpha = ReadableCopy(alphaPath);
            int width = colour.width;
            int height = colour.height;
            var packed = new Texture2D(width, height, TextureFormat.RGBA32, false, false);
            Color[] colourPixels = colour.GetPixels();
            Color[] alphaPixels = alpha.GetPixels();
            for (int i = 0; i < colourPixels.Length; i++)
            {
                int ax = (i % width) * alpha.width / width;
                int ay = (i / width) * alpha.height / height;
                float channel = alphaPixels[ay * alpha.width + ax].grayscale;
                colourPixels[i].a = directAlpha ? channel : 1f - channel;
            }
            packed.SetPixels(colourPixels);
            packed.Apply();
            File.WriteAllBytes(Path.GetFullPath(output), packed.EncodeToPNG());
            Object.DestroyImmediate(colour);
            Object.DestroyImmediate(alpha);
            Object.DestroyImmediate(packed);
            AssetDatabase.ImportAsset(output, ImportAssetOptions.ForceSynchronousImport);
            TextureImporter importer = AssetImporter.GetAtPath(output) as TextureImporter;
            if (importer != null && importer.sRGBTexture == linear)
            {
                importer.sRGBTexture = !linear;
                importer.SaveAndReimport();
            }
        }

        static Texture2D ReadableCopy(string path)
        {
            Texture2D source = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            RenderTexture temporary = RenderTexture.GetTemporary(source.width, source.height, 0,
                RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            Graphics.Blit(source, temporary);
            RenderTexture previous = RenderTexture.active;
            RenderTexture.active = temporary;
            var copy = new Texture2D(source.width, source.height, TextureFormat.RGBA32,
                false, true);
            copy.ReadPixels(new Rect(0f, 0f, source.width, source.height), 0, 0);
            copy.Apply();
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(temporary);
            return copy;
        }

        static Texture2D Texture(string file) =>
            AssetDatabase.LoadAssetAtPath<Texture2D>(TextureRoot + file);

        static void EnsureFolder(string path)
        {
            string[] parts = path.Split('/');
            string current = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = current + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next))
                    AssetDatabase.CreateFolder(current, parts[i]);
                current = next;
            }
        }
    }
}
