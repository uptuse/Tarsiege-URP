using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Brings downloaded base structures into the game as prefabs: the Sci-Fi Shield
    /// Generator (replacing the procedural generator_core) and the Repeater Radio Tower.
    ///
    /// Why a prefab per structure instead of a MeshForge mesh + ArchitectureForge Prop:
    /// the Prop path takes ONE mesh and ONE material, which would weld the generator into
    /// a single renderer. The whole point of this asset is that it arrives as 12 separately
    /// named parts — ShieldPlates, MetalRings, Inner/OuterRotator, the two coil sets — so a
    /// damage model can detach them in a meaningful order and a repair can reattach them.
    /// Collapsing that to one mesh throws away the only thing that makes it worth importing.
    ///
    /// The copper glow is a SECOND material rather than an emission map, because the
    /// download ships exactly one texture set for the entire model: BaseColor / Metallic /
    /// Normal / Roughness. There is no per-part emissive channel to author into, so the two
    /// coil renderers get their own material variant instead.
    ///
    /// Run: Tarsiege/Structures/Forge Base Structures  (or Pipeline.ForgeBaseStructures)
    /// </summary>
    internal static class BaseStructureForge
    {
        const string Staging = "ThirdPartyStaging/Weapons";
        const string Dest = "Assets/Resources/Structures";

        // Emission is deliberately well under the bloom knee. The volume profile thresholds
        // at 1.2 and EmissiveNitsToUrp is 1/4000, so 2400 nits scales to 0.6 — the coils
        // read as warm and self-lit without ever blooming. "Very gently" is a number here,
        // not a vibe: anything past ~4800 starts throwing a glare halo in dark interiors.
        const float CoilNits = 2400f;
        static readonly Color CoilColor = new Color(0.92f, 0.44f, 0.16f);

        /// <summary>Part names that get the emissive variant. Matches the artist's own naming.</summary>
        static readonly string[] CoilParts = { "SmallCopperCoils", "LargeCopperCoils" };

        [MenuItem("Tarsiege/Structures/Forge Base Structures")]
        internal static void RunFromMenu()
        {
            Run();
            AssetDatabase.SaveAssets();
        }

        internal static void Run()
        {
            ForgeShieldGenerator();
            ForgeRadioTower();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
        }

        // ====================================================================== generator

        static void ForgeShieldGenerator()
        {
            const string slug = "sci-fi-shield-generator";
            string fbx = FindModel(slug, "ShieldGeneratorAnimated.fbx");
            if (fbx == null) return;

            string dir = Dest + "/ShieldGenerator";
            string asset = Import(fbx, dir, slug, scale: 1f, importAnimation: true);
            if (asset == null) return;

            Material body = BuildMaterial(dir, "M_ShieldGenerator", slug, "ShieldGenerator");
            Material coils = BuildMaterial(dir, "M_ShieldGenerator_Coils", slug, "ShieldGenerator");
            UrpMaterialCompat.SetEmissive(coils, CoilColor, CoilNits);

            var src = AssetDatabase.LoadAssetAtPath<GameObject>(asset);
            if (src == null)
            {
                Debug.LogError("[BaseStructure] shield generator imported to nothing: " + asset);
                return;
            }

            var root = (GameObject)PrefabUtility.InstantiatePrefab(src);
            root.name = "ShieldGenerator";

            int lit = 0;
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                bool isCoil = CoilParts.Any(c => r.gameObject.name.Contains(c));
                var mats = new Material[r.sharedMaterials.Length];
                for (int i = 0; i < mats.Length; i++) mats[i] = isCoil ? coils : body;
                r.sharedMaterials = mats;
                if (isCoil) lit++;
            }

            if (lit == 0)
                Debug.LogWarning("[BaseStructure] no coil renderers matched " +
                                 string.Join("/", CoilParts) + " — the glow will not appear. " +
                                 "Check the part names in the imported FBX.");

            string prefab = dir + "/ShieldGenerator.prefab";
            PrefabUtility.SaveAsPrefabAsset(root, prefab);
            Object.DestroyImmediate(root);
            Debug.Log("[BaseStructure] OK " + prefab + " (coil renderers lit: " + lit + ")");
        }

        // ========================================================================== tower

        static void ForgeRadioTower()
        {
            const string slug = "repeater-radio-tower-updated";
            string fbx = FindModel(slug, "RelayTower.FBX");
            if (fbx == null) return;

            string dir = Dest + "/RelayTower";
            string asset = Import(fbx, dir, slug, scale: 1f, importAnimation: false);
            if (asset == null) return;

            // The tower ships a texture set per part (antA/antB/bolts/box/floor/...), so one
            // material cannot serve it. Left on the imported materials until a proper
            // per-set pass exists; the geometry is the point here, and MaterialForge owns
            // the look pass for everything else in the project.
            var src = AssetDatabase.LoadAssetAtPath<GameObject>(asset);
            if (src == null) return;

            var root = (GameObject)PrefabUtility.InstantiatePrefab(src);
            root.name = "RelayTower";
            string prefab = dir + "/RelayTower.prefab";
            PrefabUtility.SaveAsPrefabAsset(root, prefab);
            Object.DestroyImmediate(root);
            Debug.Log("[BaseStructure] OK " + prefab);
        }

        // ======================================================================= plumbing

        /// <summary>Locate the model inside a staged download, preferring an exact filename.</summary>
        static string FindModel(string slug, string preferred)
        {
            string root = Path.Combine(Forge.ProjectRoot, Staging, slug);
            if (!Directory.Exists(root))
            {
                Debug.LogWarning("[BaseStructure] not staged: " + root);
                return null;
            }
            var all = Directory.GetFiles(root, "*.*", SearchOption.AllDirectories)
                .Where(f => !f.Contains("__MACOSX"))
                .Where(f => f.EndsWith(".fbx", System.StringComparison.OrdinalIgnoreCase))
                .ToArray();
            string hit = all.FirstOrDefault(f => Path.GetFileName(f)
                             .Equals(preferred, System.StringComparison.OrdinalIgnoreCase))
                      ?? all.OrderBy(f => f.Length).FirstOrDefault();
            if (hit == null) Debug.LogWarning("[BaseStructure] no FBX under " + root);
            return hit;
        }

        /// <summary>Copy the FBX plus its textures into Assets/ and configure the importer.</summary>
        static string Import(string fbx, string dir, string slug, float scale, bool importAnimation)
        {
            Forge.EnsureFolder(dir);
            Forge.EnsureFolder(dir + "/Textures");

            string assetPath = dir + "/" + Path.GetFileName(fbx);
            File.Copy(fbx, Forge.ToAbsolute(assetPath), true);

            string texSrc = Path.Combine(Forge.ProjectRoot, Staging, slug, "textures");
            if (Directory.Exists(texSrc))
            {
                foreach (string t in Directory.GetFiles(texSrc))
                {
                    string ext = Path.GetExtension(t).ToLowerInvariant();
                    if (ext != ".png" && ext != ".jpg" && ext != ".jpeg" && ext != ".tga") continue;
                    File.Copy(t, Forge.ToAbsolute(dir + "/Textures/" + Path.GetFileName(t)), true);
                }
            }

            AssetDatabase.Refresh();

            if (AssetImporter.GetAtPath(assetPath) is ModelImporter mi)
            {
                mi.useFileScale = true;
                mi.globalScale = scale;
                mi.importCameras = false;
                mi.importLights = false;
                mi.importNormals = ModelImporterNormals.Import;
                mi.importTangents = ModelImporterTangents.CalculateMikk;
                // Materials come from BuildMaterial so they land on URP/Lit with the project's
                // conventions; the FBX's own Standard-shader materials would need upgrading.
                mi.materialImportMode = ModelImporterMaterialImportMode.None;
                mi.importAnimation = importAnimation;
                mi.animationType = importAnimation ? ModelImporterAnimationType.Generic
                                                   : ModelImporterAnimationType.None;
                mi.SaveAndReimport();
            }
            return assetPath;
        }

        /// <summary>URP/Lit from a downloaded BaseColor/Normal/Metallic/Roughness set.</summary>
        static Material BuildMaterial(string dir, string name, string slug, string texPrefix)
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            var mat = new Material(shader) { name = name };

            Texture2D Tex(string suffix)
            {
                foreach (string ext in new[] { ".png", ".jpg", ".jpeg" })
                {
                    var t = AssetDatabase.LoadAssetAtPath<Texture2D>(
                        dir + "/Textures/" + texPrefix + "_" + suffix + ext);
                    if (t != null) return t;
                }
                return null;
            }

            var bc = Tex("BaseColor");
            if (bc != null) mat.SetTexture("_BaseMap", bc);

            var nrm = Tex("Normal");
            if (nrm != null)
            {
                MarkNormalMap(dir + "/Textures/" + texPrefix + "_Normal.png");
                mat.SetTexture("_BumpMap", nrm);
                mat.EnableKeyword("_NORMALMAP");
            }

            // URP/Lit reads smoothness from the metallic map's ALPHA, not a separate
            // roughness texture. The download has them as two files, so the roughness map
            // cannot simply be plugged in — it is left unbound and smoothness driven by a
            // scalar until a channel-packing pass exists. Binding it to _MetallicGlossMap
            // would tint the metal mask and read as wrong metalness, which is worse.
            var met = Tex("Metallic");
            if (met != null)
            {
                mat.SetTexture("_MetallicGlossMap", met);
                mat.EnableKeyword("_METALLICSPECGLOSSMAP");
            }
            mat.SetFloat("_Smoothness", 0.45f);
            mat.SetColor("_BaseColor", Color.white);
            mat.enableInstancing = true;

            return Forge.CreateAsset(mat, dir + "/" + name + ".mat");
        }

        static void MarkNormalMap(string path)
        {
            if (AssetImporter.GetAtPath(path) is TextureImporter ti &&
                ti.textureType != TextureImporterType.NormalMap)
            {
                ti.textureType = TextureImporterType.NormalMap;
                ti.SaveAndReimport();
            }
        }
    }
}
