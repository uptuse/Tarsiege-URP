using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Brings downloaded base structures into the game as prefabs: the Sci-Fi Shield
    /// Generator (replacing the procedural generator_core), the Repeater Radio Tower,
    /// and the four turret part groups split out of the rocket/machine-gun turret rig.
    ///
    /// This forge only IMPORTS. Fitting the results onto the gameplay prefabs is
    /// BaseVisualForge's job, chained from PrefabForge.Run — keeping the two apart is
    /// what lets the expensive FBX reimport stay a manual step while the cheap visual
    /// swap re-applies on every prefab re-forge.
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

        // ---- turret rig ---------------------------------------------------------------
        // One FBX carries TWO complete turrets, each a Blender armature: "main tower 1" is
        // the twin machine gun (treasury = breech, trunk = barrel) and "main tower 2" is the
        // twin rocket launcher (rocket launcher = tube, cap = tip). Both share an identical
        // mount and tower, so the mount/yoke groups are taken from rig 1 only — the rig-2
        // copies are the same geometry under ".001" names and would double every renderer.
        const string TurretSlug = "rocket-turret-and-machine-gun-turret-rig-free";
        const string GunRig = "main tower 1";
        const string RocketRig = "main tower 2";

        /// <summary>
        /// One emitted part-group prefab: which rig subtree it comes from, which mesh nodes
        /// belong to it, and which of those is the far tip (used to derive "forward", since
        /// bounds alone cannot say which end of a barrel the projectile leaves from).
        /// </summary>
        sealed class TurretGroup
        {
            public string name;      // emitted prefab name under Dest/Turrets
            public string rig;       // GunRig or RocketRig
            public string[] parts;   // mesh-node name prefixes, ".001" arm suffix tolerated
            public string tip;       // prefix of the far-end part, or null = no facing
        }

        static readonly TurretGroup[] TurretGroups =
        {
            new TurretGroup { name = "TurretMount", rig = GunRig,
                parts = new[] { "main", "leg ", "bundle " } },
            new TurretGroup { name = "TurretYoke", rig = GunRig,
                parts = new[] { "tower" } },
            new TurretGroup { name = "TurretGun", rig = GunRig,
                parts = new[] { "treasury", "trunk" }, tip = "trunk" },
            new TurretGroup { name = "TurretRocket", rig = RocketRig,
                parts = new[] { "rocket launcher", "cap " }, tip = "cap " },
        };

        [MenuItem("Let Gravity Wait/Structures/Forge Station Structures")]
        internal static void RunFromMenu()
        {
            Run();
            AssetDatabase.SaveAssets();
        }

        internal static void Run()
        {
            ForgeShieldGenerator();
            ForgeRadioTower();
            ForgeTurretRigs();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
        }

        /// <summary>
        /// Import only what is missing. BaseVisualForge calls this from the PrefabForge
        /// chain, which runs many times an hour; a full FBX reimport there would cost
        /// minutes per run for output that never changes. Absent staging is not an error —
        /// the caller degrades to the procedural art.
        /// </summary>
        internal static void EnsureBuilt()
        {
            bool missing = AssetDatabase.LoadAssetAtPath<GameObject>(
                               Dest + "/ShieldGenerator/ShieldGenerator.prefab") == null;
            foreach (TurretGroup g in TurretGroups)
                missing |= AssetDatabase.LoadAssetAtPath<GameObject>(
                               Dest + "/Turrets/" + g.name + ".prefab") == null;
            if (missing) Run();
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

            // The download arrives on its side. Which side is not worth guessing at: the
            // model's own part names state the answer — the frame is the floor pad and
            // InnerRotator is what TopRotator drives — so "up" is the frame-to-inner-rotator
            // vector, snapped to the nearest axis. A wrapper carries the correction because
            // BaseVisualForge sets the art root's local rotation when it fits the prefab,
            // which would otherwise overwrite it.
            var wrapper = new GameObject("ShieldGenerator");
            root.name = "Model";
            root.transform.SetParent(wrapper.transform, false);
            root.transform.localRotation = Upright(root, "Frame", "InnerRotator", "Rotator");

            // The download ships a rotor animation. A generator that stands still reads as
            // scenery; this one is a live machine, so the clip is looped and bound here
            // rather than left for a runtime component to discover.
            AnimationClip clip = AssetDatabase.LoadAllAssetsAtPath(asset)
                .OfType<AnimationClip>()
                .FirstOrDefault(c => c != null && !c.name.StartsWith("__preview__"));
            if (clip == null)
                Debug.LogWarning("[BaseStructure] shield generator has no animation clip — " +
                                 "the rotors will stand still.");
            else
            {
                var ctrl = UnityEditor.Animations.AnimatorController
                    .CreateAnimatorControllerAtPathWithClip(dir + "/ShieldGenerator.controller", clip);
                // The clip's curve paths are relative to the imported model root, so the
                // Animator has to sit there and not on the wrapper above it.
                // Not ??: a missing component compares equal to null through Unity's
                // overloaded operator but is not a null reference, so ?? never fires.
                var an = root.GetComponent<Animator>();
                if (an == null) an = root.AddComponent<Animator>();
                an.runtimeAnimatorController = ctrl;
                an.applyRootMotion = false;
                // Rotors that stop when the generator leaves frame and resume out of phase
                // read as a hitch; it is one clip on four objects.
                an.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                Debug.Log("[BaseStructure] generator animator bound to '" + clip.name +
                          "' (" + clip.length.ToString("F2") + "s, loop " + clip.isLooping + ")");
            }

            string prefab = dir + "/ShieldGenerator.prefab";
            PrefabUtility.SaveAsPrefabAsset(wrapper, prefab);
            Object.DestroyImmediate(wrapper);
            Debug.Log("[BaseStructure] OK " + prefab + " (coil renderers lit: " + lit + ")");
        }

        /// <summary>
        /// Rotation that stands a model up, derived from its rotor rather than from part
        /// offsets. A rotor is a disc: its bounds are wide on two axes and thin on the
        /// third, and that thin axis IS the spin axis, which on an upright generator points
        /// at the sky. Part offsets were tried first and got this wrong — the frame encloses
        /// the whole machine, so frame-to-rotator reported +Y for a model lying on its side.
        ///
        /// The disc normal has no sign, so <paramref name="bottom"/> and
        /// <paramref name="top"/> break the tie: whichever of the two candidate rotations
        /// leaves the top part higher than the bottom one wins. Identity (with a warning)
        /// when the parts are missing — a leaning generator beats a forge that throws
        /// mid-chain.
        /// </summary>
        static Quaternion Upright(GameObject go, string bottom, string top, string disc)
        {
            Renderer b = null, t = null;
            Bounds? rotor = null;
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            {
                if (b == null && r.name.Contains(bottom)) b = r;
                if (t == null && r.name.Contains(top)) t = r;
                if (r.name.Contains(disc))
                    rotor = rotor.HasValue ? Encapsulated(rotor.Value, r.bounds) : r.bounds;
                Debug.Log("[BaseStructure] part " + r.name + " centre " +
                          r.bounds.center.ToString("F2") + " size " + r.bounds.size.ToString("F2"));
            }
            if (rotor == null || b == null || t == null)
            {
                Debug.LogWarning("[BaseStructure] " + go.name + ": cannot find '" + disc +
                                 "'/'" + bottom + "'/'" + top + "' to derive up — left as authored.");
                return Quaternion.identity;
            }

            Vector3 size = rotor.Value.size;
            Vector3 axis = size.x <= size.y && size.x <= size.z ? Vector3.right
                         : size.y <= size.z ? Vector3.up : Vector3.forward;

            Vector3 stack = t.bounds.center - b.bounds.center;
            Quaternion up = Quaternion.FromToRotation(axis, Vector3.up);
            Quaternion down = Quaternion.FromToRotation(-axis, Vector3.up);
            Quaternion pick = (up * stack).y >= (down * stack).y ? up : down;

            Debug.Log("[BaseStructure] " + go.name + ": rotor bounds " + size.ToString("F2") +
                      " -> spin axis " + axis + ", stacking " + stack.ToString("F2") +
                      " -> rotation " + pick.eulerAngles.ToString("F0"));
            return pick;
        }

        static Bounds Encapsulated(Bounds a, Bounds b) { a.Encapsulate(b); return a; }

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

        // ======================================================================= turrets

        /// <summary>
        /// Split the two-turret FBX into the four part groups the gameplay rig needs.
        ///
        /// The rig is imported with animationType None on purpose: the turret's traverse is
        /// driven by BaseTurret against the forged yaw/pitch pivots, so the artist's IK bones
        /// and baked animation are dead weight that would fight it. Whatever survives as a
        /// SkinnedMeshRenderer is baked to a static mesh at bind pose here, so the emitted
        /// prefabs are plain MeshFilter/MeshRenderer parts with no skeleton at all.
        /// </summary>
        static void ForgeTurretRigs()
        {
            string fbx = FindModel(TurretSlug, "rocket turret and machine gun turret.fbx");
            if (fbx == null) return;

            string dir = Dest + "/Turrets";
            string asset = Import(fbx, dir, TurretSlug, scale: 1f, importAnimation: false,
                                  readable: true);
            if (asset == null) return;

            var src = AssetDatabase.LoadAssetAtPath<GameObject>(asset);
            if (src == null)
            {
                Debug.LogError("[BaseStructure] turret rig imported to nothing: " + asset);
                return;
            }

            var hull = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/M_HullAlpha.mat");
            if (hull == null)
                Debug.LogWarning("[BaseStructure] M_HullAlpha missing — turret parts stay unlit. " +
                                 "Run ForgeMaterials first.");

            var rig = (GameObject)PrefabUtility.InstantiatePrefab(src);
            try
            {
                foreach (TurretGroup g in TurretGroups) ForgeTurretGroup(rig, g, dir, hull);
            }
            finally { Object.DestroyImmediate(rig); }
        }

        static void ForgeTurretGroup(GameObject rig, TurretGroup g, string dir, Material hull)
        {
            Transform rigRoot = FindChild(rig.transform, g.rig);
            if (rigRoot == null)
            {
                Debug.LogWarning("[BaseStructure] turret rig subtree '" + g.rig + "' not found — " +
                                 g.name + " skipped. Check the FBX node names.");
                return;
            }

            var parts = new List<Renderer>();
            var tips = new List<Renderer>();
            foreach (var r in rigRoot.GetComponentsInChildren<Renderer>(true))
            {
                if (!Matches(r.name, g.parts)) continue;
                parts.Add(r);
                if (g.tip != null && StripArmSuffix(r.name).StartsWith(g.tip)) tips.Add(r);
            }
            if (parts.Count == 0)
            {
                Debug.LogWarning("[BaseStructure] no meshes matched " + g.name + " (" +
                                 string.Join("/", g.parts) + ") — skipped.");
                return;
            }

            var root = new GameObject(g.name);
            // Facing: rotate the group so the tip sits on +Z, because BaseTurret fires along
            // muzzle.forward and SceneForge places every barrel expecting +Z. Bounds cannot
            // supply the SIGN of that axis — a barrel and its own mirror image share bounds —
            // so it comes from the part the artist put at the far end of the bone chain.
            float yaw = 0f;
            if (tips.Count > 0)
            {
                Vector3 to = Center(tips) - Center(parts);
                var flat = new Vector3(to.x, 0f, to.z);
                if (flat.sqrMagnitude > 1e-4f)
                {
                    float raw = -Mathf.Atan2(flat.x, flat.z) * Mathf.Rad2Deg;
                    // Snapped to the nearest quarter turn. The rig is axis-aligned in Blender;
                    // the raw angle is off by a few degrees only because a twin mount's two
                    // arms are not perfectly symmetric about the tower, and honouring that
                    // skew would leave every barrel firing visibly beside its own muzzle.
                    yaw = Mathf.Round(raw / 90f) * 90f;
                    if (Mathf.Abs(Mathf.DeltaAngle(raw, yaw)) > 20f)
                        Debug.LogWarning("[BaseStructure] " + g.name + ": facing " +
                                         raw.ToString("F0") + "° is far from an axis; snapped to " +
                                         yaw.ToString("F0") + "°. Check the group's part list.");
                }
                else
                    Debug.LogWarning("[BaseStructure] " + g.name + ": tip and body share a centre, " +
                                     "facing left as authored.");
            }
            root.transform.rotation = Quaternion.Euler(0f, yaw, 0f);

            foreach (Renderer r in parts) CopyPart(r, root.transform, hull, dir, g.name);

            // Re-centre on the group's own bounds so BaseVisualForge can align it against the
            // procedural mesh it replaces by centre alone. Without this every fit would inherit
            // the artist's world offset inside the FBX.
            Bounds b = RenderBounds(root);
            Vector3 offset = root.transform.position - b.center;
            foreach (Transform c in root.transform) c.position += offset;

            string prefab = dir + "/" + g.name + ".prefab";
            PrefabUtility.SaveAsPrefabAsset(root, prefab);
            Object.DestroyImmediate(root);
            Debug.Log("[BaseStructure] OK " + prefab + " (" + parts.Count + " parts, size " +
                      b.size.ToString("F2") + ", yaw " + yaw.ToString("F0") + "°)");
        }

        /// <summary>
        /// Clone one imported renderer as a static part under <paramref name="parent"/>,
        /// preserving its world pose. Skinned parts are baked at bind pose; their baked mesh
        /// is saved next to the prefab because a runtime Mesh created in the editor does not
        /// survive the prefab save.
        /// </summary>
        static void CopyPart(Renderer r, Transform parent, Material hull, string dir, string group)
        {
            Mesh mesh = null;
            if (r is SkinnedMeshRenderer smr)
            {
                mesh = new Mesh { name = group + "_" + SafeName(r.name) };
                smr.BakeMesh(mesh, true);
                mesh = Forge.CreateAsset(mesh, dir + "/Baked/" + mesh.name + ".asset");
            }
            else
            {
                var mf = r.GetComponent<MeshFilter>();
                mesh = mf != null ? mf.sharedMesh : null;
            }
            if (mesh == null) return;

            var go = new GameObject(SafeName(r.name));
            go.transform.SetParent(parent, false);
            go.transform.SetPositionAndRotation(r.transform.position, r.transform.rotation);
            go.transform.localScale = r.transform.lossyScale;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            if (hull != null)
            {
                var mats = new Material[Mathf.Max(1, mesh.subMeshCount)];
                for (int i = 0; i < mats.Length; i++) mats[i] = hull;
                mr.sharedMaterials = mats;
            }
        }

        static bool Matches(string nodeName, string[] prefixes)
        {
            string n = StripArmSuffix(nodeName);
            foreach (string p in prefixes)
                if (n.StartsWith(p, System.StringComparison.Ordinal)) return true;
            return false;
        }

        /// <summary>"cap 1.001" -> "cap 1": Blender's duplicate suffix, not part identity.</summary>
        static string StripArmSuffix(string name) =>
            name.EndsWith(".001", System.StringComparison.Ordinal)
                ? name.Substring(0, name.Length - 4) : name;

        /// <summary>The artist's names carry '/' ("bundle 1/3"), which is illegal in a path.</summary>
        static string SafeName(string name) => name.Replace('/', '-');

        static Transform FindChild(Transform root, string childName)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == childName) return t;
            return null;
        }

        static Vector3 Center(List<Renderer> rs)
        {
            Bounds b = rs[0].bounds;
            for (int i = 1; i < rs.Count; i++) b.Encapsulate(rs[i].bounds);
            return b.center;
        }

        internal static Bounds RenderBounds(GameObject go)
        {
            var rs = go.GetComponentsInChildren<Renderer>(true);
            if (rs.Length == 0) return new Bounds(go.transform.position, Vector3.zero);
            Bounds b = rs[0].bounds;
            for (int i = 1; i < rs.Length; i++) b.Encapsulate(rs[i].bounds);
            return b;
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
        static string Import(string fbx, string dir, string slug, float scale, bool importAnimation,
                             bool readable = false)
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
                // SkinnedMeshRenderer.BakeMesh reads vertex data back, which needs the
                // read/write flag on the imported mesh.
                mi.isReadable = readable;
                mi.importAnimation = importAnimation;
                mi.animationType = importAnimation ? ModelImporterAnimationType.Generic
                                                   : ModelImporterAnimationType.None;
                mi.SaveAndReimport();

                // Loop flags live on the clip, not the Animator: a non-looping clip plays
                // once and the rotors stop. defaultClipAnimations only reads back after the
                // reimport above, hence the second SaveAndReimport.
                if (importAnimation)
                {
                    ModelImporterClipAnimation[] clips = mi.defaultClipAnimations;
                    if (clips.Length > 0)
                    {
                        foreach (var c in clips) c.loopTime = true;
                        mi.clipAnimations = clips;
                        mi.SaveAndReimport();
                    }
                    else Debug.LogWarning("[BaseStructure] " + assetPath +
                                          " declares no animation clips to loop.");
                }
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
