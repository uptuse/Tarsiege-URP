using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Imports the Blender-authored hard-surface Spinfusors, builds their HDRP
    /// material families, and assembles canonical Resources prefabs shared by
    /// CharacterForge, the Blood Eagle self-heal, tests and hero-shot tools.
    /// Gameplay data deliberately stays in AssetForge/BloodEagleForge.
    /// </summary>
    internal static class SpinfusorVisualForge
    {
        internal enum Variant { Alpha, BloodEagle }

        internal const string Root = "Assets/Resources/Weapons/Spinfusors/";
        const string TextureRoot = Root + "Textures/";
        const string ScannedTextureRoot = TextureRoot + "Scanned/";
        const string MaterialRoot = Root + "Materials/";
        const string ArmsPrefab =
            "Assets/Resources/Prefabs/Character/TerraformerArms_1P.prefab";
        const string BodyPrefab =
            "Assets/Resources/Prefabs/Character/TerraformerBody_3P.prefab";
        static readonly string[] StaticCategories =
            { "Paint", "Secondary", "Accent", "Metal", "Polymer", "Glow", "Glass" };
        static readonly string[] DiscCategories =
            { "DiscPaint", "DiscMetal", "DiscGlow" };

        [MenuItem("Let Gravity Wait/Weapons/Forge Disc Launchers")]
        public static void RunMenu() => Run();

        internal static void Run()
        {
            ConfigureImports();
            BuildVariant(Variant.Alpha);
            BuildVariant(Variant.BloodEagle);
            InjectExistingCharacterPrefabs();
            AssetDatabase.SaveAssets();
            Debug.Log("[SpinfusorVisualForge] Canonical Alpha and Blood Eagle visuals built.");
        }

        internal static GameObject Instantiate(Variant variant, string nodeName)
        {
            string path = PrefabPath(variant);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null)
            {
                Run();
                prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            }
            if (prefab == null)
                throw new InvalidOperationException("Missing canonical Spinfusor prefab: " + path);
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            go.name = nodeName;
            go.SetActive(false);
            return go;
        }

        internal static string PrefabPath(Variant variant) =>
            Root + (variant == Variant.Alpha
                ? "SpinfusorAlphaVisual.prefab"
                : "SpinfusorBloodEagleVisual.prefab");

        /// <summary>
        /// Refreshes both variants under every existing 1P/3P weapon socket. This
        /// makes the visual forge useful on its own and restores Blood Eagle after
        /// CharacterForge delete-and-recreates the character prefabs.
        /// </summary>
        internal static void InjectExistingCharacterPrefabs()
        {
            InjectPrefab(ArmsPrefab, "ViewmodelSocket", "VM_", firstPerson: true);
            InjectPrefab(BodyPrefab, "WeaponSocket_R", "W3P_", firstPerson: false);
        }

        static void InjectPrefab(string prefabPath, string socketName, string nodePrefix,
                                 bool firstPerson)
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath) == null) return;
            var root = PrefabUtility.LoadPrefabContents(prefabPath);
            try
            {
                var sockets = new List<Transform>();
                foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                    if (t.name == socketName) sockets.Add(t);

                foreach (Transform socket in sockets)
                {
                    foreach (Variant variant in Enum.GetValues(typeof(Variant)))
                    {
                        string id = variant == Variant.Alpha
                            ? "weapon_spinfusor"
                            : "weapon_spinfusor_be";
                        string nodeName = nodePrefix + id;
                        Transform old = socket.Find(nodeName);
                        if (old != null) UnityEngine.Object.DestroyImmediate(old.gameObject);

                        GameObject vm = Instantiate(variant, nodeName);
                        vm.transform.SetParent(socket, false);
                        vm.transform.localPosition = Vector3.zero;
                        vm.transform.localRotation = Quaternion.identity;
                        if (firstPerson)
                            foreach (Renderer renderer in vm.GetComponentsInChildren<Renderer>(true))
                                renderer.shadowCastingMode = ShadowCastingMode.Off;
                        vm.SetActive(false);
                    }
                }
                PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        static string Prefix(Variant variant) =>
            variant == Variant.Alpha ? "Alpha" : "BloodEagle";

        static string ModelPath(Variant variant) =>
            Root + "Spinfusor_" + Prefix(variant) + ".fbx";

        static string TextureSlug(Variant variant) =>
            variant == Variant.Alpha ? "alpha_spinfusor" : "be_spinfusor";

        static string TextureFolder(Variant variant) =>
            TextureRoot + (variant == Variant.Alpha ? "Alpha/" : "BloodEagle/");

        static void ConfigureImports()
        {
            foreach (Variant variant in Enum.GetValues(typeof(Variant)))
            {
                string modelPath = ModelPath(variant);
                // The deterministic Blender generator overwrites FBXs in place.
                // Force the model artifact to rebuild even when Unity's watcher
                // coalesces the external timestamp change during a script reload.
                AssetDatabase.ImportAsset(modelPath, ImportAssetOptions.ForceUpdate);
                if (AssetImporter.GetAtPath(modelPath) is ModelImporter model)
                {
                    bool dirty = model.materialImportMode != ModelImporterMaterialImportMode.None ||
                                 model.animationType != ModelImporterAnimationType.None ||
                                 model.importAnimation || model.isReadable ||
                                 model.meshCompression != ModelImporterMeshCompression.Off ||
                                 !Mathf.Approximately(model.globalScale, 100f);
                    model.materialImportMode = ModelImporterMaterialImportMode.None;
                    model.useFileScale = true;
                    // Blender's FBX declares centimetres. Unity 6.5 currently imports
                    // those authored metre dimensions at 0.01 without this explicit
                    // compensation (a 1.7 m weapon otherwise arrives as 1.7 cm).
                    model.globalScale = 100f;
                    model.animationType = ModelImporterAnimationType.None;
                    model.importAnimation = false;
                    model.importBlendShapes = false;
                    model.importCameras = false;
                    model.importLights = false;
                    model.generateSecondaryUV = false;
                    model.importNormals = ModelImporterNormals.Import;
                    model.importTangents = ModelImporterTangents.CalculateMikk;
                    model.meshCompression = ModelImporterMeshCompression.Off;
                    model.optimizeMeshPolygons = true;
                    model.optimizeMeshVertices = true;
                    model.weldVertices = true;
                    model.isReadable = false;
                    if (dirty) model.SaveAndReimport();
                }

                ConfigureTexture(variant, "basecolor", false, true);
                ConfigureTexture(variant, "normal", true, false);
                ConfigureTexture(variant, "mask", false, false);
                ConfigureTexture(variant, "emissive", false, true);
            }
            foreach (string family in new[] { "GunPaint", "GunMetal", "GunPolymer" })
            {
                ConfigureScannedTexture(family, "basecolor", false, true);
                ConfigureScannedTexture(family, "normal", true, false);
                ConfigureScannedTexture(family, "mask", false, false);
            }
        }

        static void ConfigureScannedTexture(string family, string suffix,
                                            bool normal, bool srgb)
        {
            string path = ScannedTextureRoot + family + "/" + family + "_" + suffix + ".png";
            if (!(AssetImporter.GetAtPath(path) is TextureImporter ti)) return;
            bool dirty = ti.textureType != (normal
                             ? TextureImporterType.NormalMap
                             : TextureImporterType.Default) ||
                         ti.sRGBTexture != srgb || ti.maxTextureSize != 2048;
            ti.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
            ti.sRGBTexture = srgb;
            ti.mipmapEnabled = true;
            ti.streamingMipmaps = true;
            ti.maxTextureSize = 2048;
            ti.textureCompression = TextureImporterCompression.CompressedHQ;
            if (dirty) ti.SaveAndReimport();
        }

        static void ConfigureTexture(Variant variant, string suffix, bool normal, bool srgb)
        {
            string path = TextureFolder(variant) + TextureSlug(variant) + "_" + suffix + ".png";
            if (!(AssetImporter.GetAtPath(path) is TextureImporter ti)) return;
            bool dirty = ti.textureType != (normal
                             ? TextureImporterType.NormalMap
                             : TextureImporterType.Default) ||
                         ti.sRGBTexture != srgb || ti.maxTextureSize != 4096;
            ti.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
            ti.sRGBTexture = srgb;
            ti.mipmapEnabled = true;
            ti.streamingMipmaps = true;
            ti.maxTextureSize = 4096;
            ti.textureCompression = TextureImporterCompression.CompressedHQ;
            if (dirty) ti.SaveAndReimport();
        }

        static void BuildVariant(Variant variant)
        {
            var materials = BuildMaterials(variant);
            var meshes = LoadMeshes(ModelPath(variant));
            string prefix = Prefix(variant);

            var root = new GameObject(prefix + "SpinfusorVisual");
            try
            {
                var discPivot = new GameObject("DiscPivot");
                discPivot.transform.SetParent(root.transform, false);
                discPivot.transform.localPosition = variant == Variant.Alpha
                    ? new Vector3(0f, 0.165f, 0.065f)
                    : new Vector3(0f, 0.165f, 0.065f);
                discPivot.transform.localEulerAngles = new Vector3(-10f, 0f, 0f);
                if (variant == Variant.Alpha) discPivot.AddComponent<SpinfusorDisc>();
                else discPivot.AddComponent<BEDiscCradle>();

                var renderersByLod = new List<Renderer>[3]
                    { new List<Renderer>(), new List<Renderer>(), new List<Renderer>() };
                for (int lod = 0; lod < 3; lod++)
                {
                    var lodRoot = new GameObject("LOD" + lod);
                    lodRoot.transform.SetParent(root.transform, false);
                    foreach (string category in StaticCategories)
                    {
                        string meshName = prefix + "_" + category + "_LOD" + lod;
                        AddRenderer(lodRoot.transform, meshName, meshes, materials[category],
                                    renderersByLod[lod]);
                    }
                    foreach (string category in DiscCategories)
                    {
                        string meshName = prefix + "_" + category + "_LOD" + lod;
                        string materialCategory = category == "DiscPaint" ? "Paint"
                                                : category == "DiscMetal" ? "Metal" : "Glow";
                        AddRenderer(discPivot.transform, meshName, meshes,
                                    materials[materialCategory], renderersByLod[lod]);
                    }
                }

                var muzzle = new GameObject("MuzzleVisual");
                muzzle.transform.SetParent(root.transform, false);
                muzzle.transform.localPosition = variant == Variant.Alpha
                    ? new Vector3(0f, 0.135f, 0.77f)
                    : new Vector3(0f, 0.185f, 0.72f);

                var group = root.AddComponent<LODGroup>();
                group.fadeMode = LODFadeMode.CrossFade;
                group.animateCrossFading = true;
                group.SetLODs(new[]
                {
                    new LOD(0.42f, renderersByLod[0].ToArray()),
                    new LOD(0.16f, renderersByLod[1].ToArray()),
                    new LOD(0.035f, renderersByLod[2].ToArray()),
                });
                group.RecalculateBounds();

                Forge.EnsureFolder(Root.TrimEnd('/'));
                PrefabUtility.SaveAsPrefabAsset(root, PrefabPath(variant));
                Forge.Ok(PrefabPath(variant));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        static Dictionary<string, Mesh> LoadMeshes(string modelPath)
        {
            var result = new Dictionary<string, Mesh>(StringComparer.Ordinal);
            foreach (UnityEngine.Object asset in AssetDatabase.LoadAllAssetsAtPath(modelPath))
                if (asset is Mesh mesh) result[mesh.name] = mesh;
            return result;
        }

        static void AddRenderer(Transform parent, string meshName,
                                Dictionary<string, Mesh> meshes, Material material,
                                List<Renderer> lodRenderers)
        {
            if (!meshes.TryGetValue(meshName, out Mesh mesh))
            {
                Debug.LogWarning("[SpinfusorVisualForge] FBX mesh missing: " + meshName);
                return;
            }
            var go = new GameObject(meshName);
            go.transform.SetParent(parent, false);
            // FBX keeps Blender's Y-forward/Z-up mesh basis on sub-assets. Rotate
            // those vertices into the project's +Z-forward/+Y-up weapon contract.
            go.transform.localRotation = Quaternion.Euler(-90f, 180f, 0f);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.On;
            renderer.receiveShadows = true;
            lodRenderers.Add(renderer);
        }

        static Dictionary<string, Material> BuildMaterials(Variant variant)
        {
            var result = new Dictionary<string, Material>();
            foreach (string category in StaticCategories)
            {
                string name = "M_SF_" + Prefix(variant) + "_" + category;
                Material mat = CreateMaterial(variant, category, name);
                Forge.CreateAsset(mat, MaterialRoot + name + ".mat");
                result[category] = AssetDatabase.LoadAssetAtPath<Material>(
                    MaterialRoot + name + ".mat");
            }
            return result;
        }

        static Material CreateMaterial(Variant variant, string category, string name)
        {
            Shader shader = UrpShaders.Find(UrpShaders.Lit);
            if (shader == null) throw new InvalidOperationException("URP Lit shader missing — is URP active?");
            var mat = new Material(shader) { name = name, enableInstancing = true };

            Color color;
            float metallic, smoothness;
            if (variant == Variant.Alpha)
            {
                switch (category)
                {
                    case "Paint": color = new Color(0.93f, 0.95f, 0.98f); metallic = 0.06f; smoothness = 0.50f; break;
                    case "Secondary": color = new Color(0.045f, 0.075f, 0.12f); metallic = 0.22f; smoothness = 0.42f; break;
                    case "Accent": color = new Color(0.67f, 0.52f, 0.19f); metallic = 0.82f; smoothness = 0.61f; break;
                    case "Metal": color = new Color(0.36f, 0.41f, 0.46f); metallic = 1f; smoothness = 0.64f; break;
                    case "Polymer": color = new Color(0.028f, 0.034f, 0.042f); metallic = 0f; smoothness = 0.28f; break;
                    case "Glass": color = new Color(0.05f, 0.55f, 0.72f, 0.32f); metallic = 0.05f; smoothness = 0.88f; break;
                    default: color = new Color(0.05f, 0.95f, 1f); metallic = 0f; smoothness = 0.35f; break;
                }
            }
            else
            {
                switch (category)
                {
                    case "Paint": color = new Color(0.34f, 0.028f, 0.024f); metallic = 0.10f; smoothness = 0.43f; break;
                    case "Secondary": color = new Color(0.045f, 0.048f, 0.055f); metallic = 0.65f; smoothness = 0.38f; break;
                    case "Accent": color = new Color(0.18f, 0.025f, 0.018f); metallic = 0.72f; smoothness = 0.52f; break;
                    case "Metal": color = new Color(0.32f, 0.30f, 0.29f); metallic = 1f; smoothness = 0.58f; break;
                    case "Polymer": color = new Color(0.018f, 0.018f, 0.021f); metallic = 0f; smoothness = 0.24f; break;
                    case "Glass": color = new Color(0.42f, 0.10f, 0.035f, 0.34f); metallic = 0.04f; smoothness = 0.86f; break;
                    default: color = new Color(1f, 0.14f, 0.045f); metallic = 0f; smoothness = 0.32f; break;
                }
            }

            mat.SetColor("_BaseColor", color);
            mat.SetFloat("_Metallic", metallic);
            mat.SetFloat("_Smoothness", smoothness);

            string surfaceFamily = category == "Metal" || category == "Accent" ? "GunMetal"
                                 : category == "Polymer" ? "GunPolymer"
                                 : "GunPaint";
            Texture2D baseColor = category == "Glass" || category == "Glow"
                ? LoadTexture(variant, "basecolor")
                : LoadScannedTexture(surfaceFamily, "basecolor");
            Texture2D normal = category == "Glass" || category == "Glow"
                ? LoadTexture(variant, "normal")
                : LoadScannedTexture(surfaceFamily, "normal");
            Texture2D mask = LoadScannedTexture(surfaceFamily, "mask");
            if (baseColor != null) mat.SetTexture("_BaseMap", baseColor);
            if (category != "Glass" && category != "Glow")
            {
                float tiling = category == "Polymer" ? 10f : 7f;
                mat.SetTextureScale("_BaseMap", new Vector2(tiling, tiling));
                mat.SetTextureScale("_BumpMap", new Vector2(tiling, tiling));
                mat.SetTextureScale("_MetallicGlossMap", new Vector2(tiling, tiling));
            }
            if (normal != null)
            {
                mat.SetTexture("_BumpMap", normal);
                mat.SetFloat("_BumpScale", category == "Glass" || category == "Glow" ? 0.15f
                                      : category == "Paint" || category == "Secondary" ? 0.30f
                                      : category == "Polymer" ? 0.25f : 0.45f);
                mat.EnableKeyword("_NORMALMAP");
            }
            if (mask != null && category != "Glass" && category != "Glow")
            {
                mat.SetTexture("_MetallicGlossMap", mask);
                mat.EnableKeyword("_METALLICSPECGLOSSMAP");
                if (mat.HasProperty("_OcclusionMap")) mat.SetTexture("_OcclusionMap", mask);
                mat.EnableKeyword("_OCCLUSIONMAP");
                if (mat.HasProperty("_SmoothnessTextureChannel"))
                    mat.SetFloat("_SmoothnessTextureChannel", 0f);
            }

            if (category == "Glow")
            {
                Texture2D emission = LoadTexture(variant, "emissive");
                Color glow = variant == Variant.Alpha
                    ? new Color(0.02f, 0.78f, 1f)
                    : new Color(1f, 0.09f, 0.025f);
                mat.SetColor("_BaseColor", Color.black);
                if (emission != null && mat.HasProperty("_EmissionMap"))
                    mat.SetTexture("_EmissionMap", emission);
                // 4200 nits raw would clamp to white; scale into URP's arbitrary HDR range.
                UrpMaterialCompat.SetEmissive(mat, glow, 4200f);
            }
            else if (category == "Glass")
            {
                mat.SetFloat("_Surface", 1f);
                mat.SetFloat("_Blend", 0f);
                mat.SetFloat("_ZWrite", 0f);
                mat.renderQueue = (int)RenderQueue.Transparent;
                mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            }

            // HDRP's geometric specular AA has no URP equivalent; URP relies on the mip chain
            // plus post AA instead, so there is nothing to set here.
            try { UrpMaterialCompat.Validate(mat); }
            catch (Exception e) { Debug.LogWarning("[SpinfusorVisualForge] Validate " + name + ": " + e.Message); }
            return mat;
        }

        static Texture2D LoadTexture(Variant variant, string suffix) =>
            AssetDatabase.LoadAssetAtPath<Texture2D>(
                TextureFolder(variant) + TextureSlug(variant) + "_" + suffix + ".png");

        static Texture2D LoadScannedTexture(string family, string suffix) =>
            AssetDatabase.LoadAssetAtPath<Texture2D>(
                ScannedTextureRoot + family + "/" + family + "_" + suffix + ".png");
    }
}
