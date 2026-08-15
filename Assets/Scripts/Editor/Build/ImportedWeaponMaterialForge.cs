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

        internal static bool Apply(string weaponId, GameObject model)
        {
            if (weaponId == "gun_spinfusor")
            {
                // This model's Blender-authored materials are the approved palette.
                // Keep the imported assignments instead of applying the generic family paint.
                return true;
            }

            if (weaponId == "gun_grenade")
            {
                // The Milkor source is color/material authored and contains no image maps.
                return true;
            }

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
            Texture2D baseMap = AssetDatabase.LoadAssetAtPath<Texture2D>(root + "Image_0.png");
            if (baseMap == null) return false;

            Material material = LoadOrCreateAt(
                ReplacementMaterialRoot + "M_" + materialName + ".mat");
            material.SetTexture("_BaseMap", baseMap);
            material.SetColor("_BaseColor", Color.white);
            material.SetFloat("_Metallic", 0f);
            material.SetFloat("_Smoothness", .42f);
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
            Material material = LoadOrCreate("M_PlasmaRifle_Body");
            material.SetTexture("_BaseMap", Texture("gun_BaseColor.png"));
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
