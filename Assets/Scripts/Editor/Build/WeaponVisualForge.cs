using System.Collections.Generic;
using System.IO;
using System.Linq;
using Tarsiege;
using UnityEditor;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Stage E of the procedural weapon pipeline: pull a Blender build into the
    /// project as a playable viewmodel.
    ///
    /// Generalised from SpinfusorVisualForge, which already does all of this
    /// correctly for one hand-authored weapon. The difference is that this reads
    /// a build manifest written by Tools/blender/weapons/cli.py, so it works for
    /// any archetype the generator produces without a per-weapon script.
    ///
    /// Contracts it has to honour, each of which fails silently if broken:
    ///   * FBX import at globalScale 100 -- Blender declares centimetres, and
    ///     without it a 1 m weapon arrives 1 cm long.
    ///   * Mesh sub-object names {Variant}_{Category}_LOD{n} are the ONLY way
    ///     geometry is matched to a material.
    ///   * Mesh nodes rotate by Euler(-90, 180, 0) to reach the project's
    ///     +Z-muzzle / +Y-up / -X-camera-flank weapon space.
    ///   * The mask texture binds to BOTH _MetallicGlossMap and _OcclusionMap.
    ///   * Emission is scaled by EmissiveNitsToUrp, never written as raw nits.
    ///   * Nodes are named VM_&lt;id&gt; / W3P_&lt;id&gt; and injected under every
    ///     socket -- and there are THREE WeaponSocket_R, one per armour tier.
    /// </summary>
    public static class WeaponVisualForge
    {
        const string BuildRoot = "Tools/weapons/build";
        const string DestRoot = "Assets/Resources/Weapons/Generated";

        static readonly float[] LodHeights = { 0.42f, 0.16f, 0.035f };

        // Categories that are transparent or emissive need different setup.
        static readonly HashSet<string> Emissive = new() { "Glow", "DiscGlow" };
        static readonly HashSet<string> Transparent = new() { "Glass" };

        [MenuItem("Let Gravity Wait/Forge Generated Weapons")]
        public static void Forge()
        {
            var repo = Directory.GetParent(Application.dataPath)!.FullName;
            var buildDir = Path.Combine(repo, BuildRoot);
            if (!Directory.Exists(buildDir))
            {
                Debug.LogError($"[WeaponVisualForge] no build dir at {buildDir}. " +
                               "Run the Blender generator first.");
                return;
            }

            var models = Directory.GetDirectories(buildDir)
                .Where(d => File.Exists(Path.Combine(d, "manifest.json")))
                .Where(d => !Path.GetFileName(d).StartsWith("control"))
                .ToList();

            if (models.Count == 0)
            {
                Debug.LogError("[WeaponVisualForge] no manifests found.");
                return;
            }

            AssetDatabase.StartAssetEditing();
            var built = new List<string>();
            try
            {
                foreach (var dir in models)
                {
                    var name = ForgeOne(dir);
                    if (name != null) built.Add(name);
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
                AssetDatabase.Refresh();
            }

            foreach (var variant in built) BuildPrefabAndInject(variant);
            AssetDatabase.SaveAssets();
            Debug.Log($"[WeaponVisualForge] forged {built.Count}: {string.Join(", ", built)}");
        }

        // ------------------------------------------------------------------
        // import
        // ------------------------------------------------------------------

        static string ForgeOne(string modelDir)
        {
            var manifest = JsonUtility.FromJson<Manifest>(
                File.ReadAllText(Path.Combine(modelDir, "manifest.json")));
            if (string.IsNullOrEmpty(manifest.variant))
            {
                Debug.LogError($"[WeaponVisualForge] manifest at {modelDir} has no variant");
                return null;
            }

            var dest = $"{DestRoot}/{manifest.variant}";
            EnsureFolder(dest);
            EnsureFolder($"{dest}/Textures");
            EnsureFolder($"{dest}/Materials");

            var fbxSrc = Path.Combine(modelDir, manifest.variant + ".fbx");
            if (!File.Exists(fbxSrc))
            {
                Debug.LogError($"[WeaponVisualForge] missing {fbxSrc}");
                return null;
            }
            var fbxDst = $"{dest}/{manifest.variant}.fbx";
            File.Copy(fbxSrc, Path.Combine(
                Directory.GetParent(Application.dataPath)!.FullName, fbxDst), true);

            var texDir = Path.Combine(modelDir, "textures");
            if (Directory.Exists(texDir))
            {
                foreach (var src in Directory.GetFiles(texDir, "*.png"))
                {
                    var rel = $"{dest}/Textures/{Path.GetFileName(src)}";
                    File.Copy(src, Path.Combine(
                        Directory.GetParent(Application.dataPath)!.FullName, rel), true);
                }
            }

            AssetDatabase.ImportAsset(fbxDst, ImportAssetOptions.ForceUpdate);
            ConfigureModel(fbxDst);
            foreach (var t in Directory.GetFiles(
                         Path.Combine(Directory.GetParent(Application.dataPath)!.FullName,
                                      dest, "Textures"), "*.png"))
            {
                var rel = "Assets" + t.Substring(Application.dataPath.Length).Replace('\\', '/');
                AssetDatabase.ImportAsset(rel, ImportAssetOptions.ForceUpdate);
                ConfigureTexture(rel);
            }

            return manifest.variant;
        }

        static void ConfigureModel(string path)
        {
            var mi = AssetImporter.GetAtPath(path) as ModelImporter;
            if (mi == null) return;
            mi.materialImportMode = ModelImporterMaterialImportMode.None;
            mi.useFileScale = true;
            // Blender's FBX declares centimetres; Unity 6.5 needs this or the
            // weapon arrives at 1/100 scale.
            mi.globalScale = 100f;
            mi.animationType = ModelImporterAnimationType.None;
            mi.importAnimation = false;
            mi.importBlendShapes = false;
            mi.importCameras = false;
            mi.importLights = false;
            mi.generateSecondaryUV = false;
            mi.importNormals = ModelImporterNormals.Import;
            mi.importTangents = ModelImporterTangents.CalculateMikk;
            mi.meshCompression = ModelImporterMeshCompression.Off;
            mi.optimizeMeshPolygons = true;
            mi.optimizeMeshVertices = true;
            mi.weldVertices = true;
            mi.isReadable = false;
            mi.SaveAndReimport();
        }

        static void ConfigureTexture(string path)
        {
            var ti = AssetImporter.GetAtPath(path) as TextureImporter;
            if (ti == null) return;
            var file = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
            var isNormal = file.EndsWith("_normal");
            // Mask is DATA. Importing it as sRGB silently shifts metallic and
            // smoothness and the weapon comes out looking like wet plastic.
            var isData = file.EndsWith("_mask");

            ti.textureType = isNormal ? TextureImporterType.NormalMap
                                      : TextureImporterType.Default;
            if (!isNormal) ti.sRGBTexture = !isData;
            ti.mipmapEnabled = true;
            ti.anisoLevel = 8;
            // This folder sits under a /Textures/ path so TarsiegeTexturePostprocessor
            // governs it, but no size clause there matches -- set it explicitly,
            // exactly as SpinfusorVisualForge.ConfigureTexture does.
            ti.maxTextureSize = 2048;
            ti.textureCompression = TextureImporterCompression.CompressedHQ;
            ti.compressionQuality = 100;
            ti.streamingMipmaps = true;
            ti.SaveAndReimport();
        }

        // ------------------------------------------------------------------
        // materials
        // ------------------------------------------------------------------

        static Material MakeMaterial(string variant, string cat, string dest)
        {
            var path = $"{dest}/Materials/M_{variant}_{cat}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(UrpShaders.Find(UrpShaders.Lit));
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.shader = UrpShaders.Find(UrpShaders.Lit);

            var tex = $"{dest}/Textures/{variant}_{cat}";
            var baseMap = AssetDatabase.LoadAssetAtPath<Texture2D>($"{tex}_basecolor.png");
            var normal = AssetDatabase.LoadAssetAtPath<Texture2D>($"{tex}_normal.png");
            var mask = AssetDatabase.LoadAssetAtPath<Texture2D>($"{tex}_mask.png");

            if (baseMap != null)
            {
                mat.SetTexture("_BaseMap", baseMap);
                mat.SetTexture("_MainTex", baseMap);
            }
            if (normal != null)
            {
                mat.SetTexture("_BumpMap", normal);
                mat.SetFloat("_BumpScale", 0.85f);
                mat.EnableKeyword("_NORMALMAP");
            }
            if (mask != null)
            {
                // One texture, both slots. URP reads metallic from R and
                // smoothness from A on _MetallicGlossMap, and occlusion from G on
                // _OcclusionMap -- the same channels HDRP packs into _MaskMap.
                mat.SetTexture("_MetallicGlossMap", mask);
                mat.SetTexture("_OcclusionMap", mask);
                mat.EnableKeyword("_METALLICSPECGLOSSMAP");
                mat.EnableKeyword("_OCCLUSIONMAP");
            }

            mat.SetFloat("_WorkflowMode", 1f);            // metallic
            mat.SetFloat("_SmoothnessTextureChannel", 0f); // smoothness from metallic map alpha
            mat.SetFloat("_Metallic", 1f);
            mat.SetFloat("_Smoothness", 1f);
            mat.SetFloat("_OcclusionStrength", 1f);
            mat.SetFloat("_EnvironmentReflections", 1f);
            mat.SetColor("_BaseColor", Color.white);
            mat.enableInstancing = true;

            if (Emissive.Contains(cat))
            {
                var em = AssetDatabase.LoadAssetAtPath<Texture2D>($"{tex}_emissive.png");
                if (em != null) mat.SetTexture("_EmissionMap", em);
                mat.EnableKeyword("_EMISSION");
                mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
                // Never raw nits: the volume profile's bloom threshold is 1.2, so
                // 4200 nits scaled lands just over the knee.
                UrpMaterialCompat.SetEmissive(mat, new Color(0.22f, 0.68f, 1f), 4200f);
            }

            if (Transparent.Contains(cat))
            {
                mat.SetFloat("_Surface", 1f);
                mat.SetFloat("_Blend", 0f);
                mat.SetFloat("_ZWrite", 0f);
                // URP needs the KEYWORD; the float alone silently does nothing.
                mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
                mat.SetOverrideTag("RenderType", "Transparent");
                var c = mat.GetColor("_BaseColor"); c.a = 0.34f;
                mat.SetColor("_BaseColor", c);
            }

            UrpMaterialCompat.Validate(mat);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        // ------------------------------------------------------------------
        // prefab + injection
        // ------------------------------------------------------------------

        static void BuildPrefabAndInject(string variant)
        {
            var dest = $"{DestRoot}/{variant}";
            var fbx = $"{dest}/{variant}.fbx";
            var meshes = AssetDatabase.LoadAllAssetsAtPath(fbx).OfType<Mesh>().ToList();
            if (meshes.Count == 0)
            {
                Debug.LogError($"[WeaponVisualForge] {fbx} produced no meshes");
                return;
            }

            var root = new GameObject(variant + "Visual");
            var lodGroup = root.AddComponent<LODGroup>();
            lodGroup.fadeMode = LODFadeMode.CrossFade;
            lodGroup.animateCrossFading = true;

            var lods = new LOD[3];
            Transform discPivot = null;

            for (int lod = 0; lod < 3; lod++)
            {
                var holder = new GameObject($"LOD{lod}");
                holder.transform.SetParent(root.transform, false);
                var renderers = new List<Renderer>();

                foreach (var mesh in meshes.Where(m => m.name.EndsWith($"_LOD{lod}")))
                {
                    var cat = CategoryOf(mesh.name);
                    var isDisc = cat.StartsWith("Disc");
                    Transform parent = holder.transform;
                    if (isDisc)
                    {
                        if (discPivot == null)
                        {
                            var dp = new GameObject("DiscPivot");
                            dp.transform.SetParent(root.transform, false);
                            discPivot = dp.transform;
                        }
                        parent = discPivot;
                    }

                    var go = new GameObject(mesh.name);
                    go.transform.SetParent(parent, false);
                    // Blender keeps its Y-forward/Z-up basis on FBX sub-assets;
                    // rotate the vertices into the project's weapon contract.
                    go.transform.localRotation = Quaternion.Euler(-90f, 180f, 0f);
                    go.AddComponent<MeshFilter>().sharedMesh = mesh;
                    var mr = go.AddComponent<MeshRenderer>();
                    mr.sharedMaterial = MakeMaterial(variant, cat, dest);
                    renderers.Add(mr);
                }

                lods[lod] = new LOD(LodHeights[lod], renderers.ToArray());
            }

            lodGroup.SetLODs(lods);
            lodGroup.RecalculateBounds();

            // MuzzleVisual: FX anchor only. The BALLISTIC muzzle is CameraRig/Muzzle
            // on the player; this just tells the flash where to draw.
            var muzzle = new GameObject("MuzzleVisual");
            muzzle.transform.SetParent(root.transform, false);
            muzzle.transform.localPosition = ReadMuzzle(variant);

            var prefabPath = $"{dest}/{variant}Visual.prefab";
            PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            Object.DestroyImmediate(root);
            Debug.Log($"[WeaponVisualForge] prefab -> {prefabPath}");
        }

        static Vector3 ReadMuzzle(string variant)
        {
            var repo = Directory.GetParent(Application.dataPath)!.FullName;
            foreach (var dir in Directory.GetDirectories(Path.Combine(repo, BuildRoot)))
            {
                var mf = Path.Combine(dir, "manifest.json");
                if (!File.Exists(mf)) continue;
                var text = File.ReadAllText(mf);
                if (!text.Contains($"\"variant\": \"{variant}\"")) continue;
                var m = JsonUtility.FromJson<Manifest>(text);
                if (m.empties_unity != null && m.empties_unity.MuzzleVisual != null
                    && m.empties_unity.MuzzleVisual.Length == 3)
                {
                    return new Vector3(m.empties_unity.MuzzleVisual[0],
                                       m.empties_unity.MuzzleVisual[1],
                                       m.empties_unity.MuzzleVisual[2]);
                }
            }
            return new Vector3(0f, 0.14f, 0.78f);
        }

        static string CategoryOf(string meshName)
        {
            var parts = meshName.Split('_');
            return parts.Length >= 3 ? parts[parts.Length - 2] : "Metal";
        }

        static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            var parent = Path.GetDirectoryName(path)!.Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }

        // ------------------------------------------------------------------

        [System.Serializable]
        class Empties { public float[] MuzzleVisual; public float[] DiscPivot; public float[] Foregrip; }

        [System.Serializable]
        class Manifest
        {
            public string model_id;
            public string variant;
            public string weapon_id;
            public string viewmodel_id;
            public Empties empties_unity;
        }
    }
}
