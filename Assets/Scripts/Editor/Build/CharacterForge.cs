using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.Animations.Rigging;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Pipeline step ForgeCharacter. The player wears the Sci-Fi Trooper Man v3 model
    /// (Assets/ThirdParty/SciFiTrooper/); the FPSSample Terraformer content laid down
    /// by CharacterFetch stays on as the animation and weapon source only — its
    /// humanoid avatar is what every clip retargets FROM. Produces:
    ///  1. Re-import pass — Terraformer avatar + humanoid/loop settings on the TP and
    ///     FP clip FBXes, fixing any whose postprocessor pass ran before that avatar
    ///     existed (copyAvatar ordering safety net), and the Trooper's own humanoid
    ///     import (the avatar every clip retargets TO).
    ///  2. HDRP/Lit materials rebuilt from the bundled source textures — the Trooper's
    ///     two-map set for the character, the Terraformer's for the weapons (FPSSample
    ///     ships HDRP 4.x materials, unusable in HDRP 17).
    ///  3. AnimatorControllers built entirely in code: AC_Terraformer_1P (Speed blend
    ///     Idle/Run/Sprint + InAir + Shoot/Reload triggers) and AC_Terraformer_3P
    ///     (8-way freeform locomotion, air states, upper-body Aim layer driven by
    ///     motion-time AimPitch01, Shoot/Reload/Die) + code-built upper-body AvatarMask.
    ///  4. Character visual prefabs under Resources/Prefabs/Character/:
    ///     TerraformerBody_3P (materials, Animator, WeaponSocket_R with all 3P weapon
    ///     variants pre-instantiated, TwoBoneIK left hand -> Foregrip) and
    ///     TerraformerArms_1P (the SAME model sliced down to its arms by ArmsMeshForge,
    ///     on the full skeleton so the FP clips still drive it, + ViewmodelSocket with
    ///     all viewmodels pre-instantiated + MuzzleVisual markers).
    /// Prefab asset names keep their Terraformer_* spelling: PrefabForge, SmokeRunner,
    /// BloodEagleForge and the runtime controllers all address them by that path.
    /// Degrades gracefully: if either FBX is missing, logs a warning and returns —
    /// the player keeps the capsule body.
    /// </summary>
    internal static class CharacterForge
    {
        const string MatDir = "Assets/Materials/Character/";
        const string AnimDir = "Assets/Animations/";
        const string PrefabDir = "Assets/Resources/Prefabs/Character/";
        internal const string BodyPrefabPath = PrefabDir + "TerraformerBody_3P.prefab";
        internal const string ArmsPrefabPath = PrefabDir + "TerraformerArms_1P.prefab";

        /// <summary>Armor tier -> robot-pack character. Tier names must match the
        /// ArmorDefinition ASSET names under Resources/Data/Armors (Light/Medium/Heavy),
        /// because ArmorVisualController targets "TIER_" + def.name at runtime.
        /// Chosen by measured shoulder width: Hunter 0.684 / Tactical 0.761 /
        /// Exterminator 1.046, against a common ~1.82 m height.</summary>
        internal struct BodyTier
        {
            public readonly string Tier;
            public readonly string Character;

            /// <summary>
            /// Optional Assets/-relative FBX that replaces the vendor model, for
            /// bodies we have reworked. Keeping the derived mesh outside
            /// Assets/FaxLab3D/ leaves the pack pristine, so re-importing or
            /// updating it never silently reverts our work. Materials still resolve
            /// from Character, so the reworked model keeps the pack's textures.
            /// </summary>
            public readonly string FbxOverride;

            /// <summary>
            /// Uniform scale on the tier root, so the three bodies actually rank
            /// Light &lt; Medium &lt; Heavy on screen.
            ///
            /// They do not out of the box: measured raw, Exterminator is 1.818 m
            /// against Tactical's 1.829 — the HEAVY is shorter than the MEDIUM. The
            /// ratio comes from ArmorDefinition's own capsule heights (1.9 / 2.0 /
            /// 2.2), which is the number the gameplay already uses, so the silhouette
            /// and the collision agree instead of drifting apart.
            /// </summary>
            public readonly float VisualScale;

            public BodyTier(string tier, string character, string fbxOverride = null,
                            float visualScale = 1f)
            {
                Tier = tier;
                Character = character;
                FbxOverride = fbxOverride;
                VisualScale = visualScale;
            }

            public string FbxPath =>
                string.IsNullOrEmpty(FbxOverride) ? RobotPaths.Fbx(Character) : FbxOverride;
        }

        const string DerivedModelDir = "Assets/Meshes/Character/";

        static string ApprovedBodyPrefab(string tier) =>
            PrefabDir + "Approved/" + tier + "/PF_" +
            (tier == "Light" ? "Kite_Light" :
             tier == "Medium" ? "Roamer_Medium" : "Breaker_Heavy") +
            "_Runtime_v1.prefab";

        static float ApprovedBodyLocalScale(string tier) => tier switch
        {
            "Medium" => 1.026f,
            "Heavy" => .902f,
            _ => 1f,
        };

        internal static readonly BodyTier[] BodyTiers =
        {
            // Approved pelvis-parity derivative: conformal mint yoke, continuous
            // undersuit crotch, and a low-profile graphite belt. The PBR gate
            // remains intact as the rollback asset.
            new BodyTier("Light",  "Hunter",
                DerivedModelDir + "SK_Kite_Roamer80_SurfaceAuthoredV11.fbx", 1.000f),
            // Gate-0 torso derivative: retains Tactical's complete body and atlas,
            // adding paintable abdomen segmentation plus jetpack-safe scapular
            // plates.  The source pack remains the one-click rollback asset.
            new BodyTier("Medium", "Tactical",
                DerivedModelDir + "Candidates/SK_Tactical_MediumTorsoV1.fbx", 1.000f),
            // 1.818 m raw -> 2.145 m: about 17% taller than Medium, with the
            // Exterminator's much broader native frame making the visual jump
            // intentionally stronger. It still fits Heavy's 2.2 m capsule.
            new BodyTier("Heavy",  "Exterminator", null, 1.180f),
        };

        [MenuItem("Let Gravity Wait/Pipeline/Forge Character")]
        internal static void Run()
        {
            var charModel = AssetDatabase.LoadAssetAtPath<GameObject>(CharacterPaths.CharacterFbx);
            if (charModel == null)
            {
                Debug.LogWarning("[Forge] ForgeCharacter: " + CharacterPaths.CharacterFbx +
                                 " not found (FetchCharacter skipped or failed) — no retarget " +
                                 "source avatar, character visuals skipped, capsule body stays.");
                return;
            }

            Avatar sourceAvatar = EnsureCharacterImport();
            ReimportPass(sourceAvatar);
            ReimportTexturePass();

            BuildMaterials();
            AvatarMask mask = BuildUpperBodyMask();
            AnimatorController ac1p = Build1PController();
            AnimatorController ac3p = Build3PController(mask);
            AnimatorController weapon1p = Build1PWeaponController();
            AnimatorController weapon3p = Build3PWeaponController();

            Avatar trooper = EnsureTrooperImport();
            if (trooper == null)
            {
                Debug.LogWarning("[Forge] ForgeCharacter: no humanoid avatar for " +
                                 TrooperPaths.CharacterFbx + " — materials and controllers " +
                                 "built, character prefabs skipped, capsule body stays.");
                return;
            }

            BuildArmsPrefab(ac1p, weapon1p, trooper);
            BuildBodyPrefab(ac3p, weapon3p, trooper);
            // The arms/body prefabs were just delete-recreated, so the locked models
            // have to be re-injected here or they last exactly until the next forge.
            LockedGunForge.Run();
            JetpackThrowAnimationForge.Run();


            AssetDatabase.SaveAssets();
            Debug.Log("[Forge] ForgeCharacter: materials, controllers and character prefabs built.");
        }

        /// <summary>
        /// Adds the production ski blend to an already-forged 3P controller without
        /// delete-recreating that controller. The targeted jetpack forge uses this so
        /// its GUID, character prefab references and unrelated character assets remain
        /// untouched. A later full ForgeCharacter rebuild produces the same state via
        /// Build3PController below.
        /// </summary>
        internal static void PatchSkiAnimationController()
        {
            string path = AnimDir + "AC_Terraformer_3P.controller";
            AnimatorController ac = AssetDatabase.LoadAssetAtPath<AnimatorController>(path);
            if (ac == null)
                throw new InvalidOperationException(
                    "[Forge] Missing " + path + " — run ForgeCharacter first.");

            if (!ac.parameters.Any(p => p.name == "Skiing"))
                ac.AddParameter("Skiing", AnimatorControllerParameterType.Bool);
            if (!ac.parameters.Any(p => p.name == "SkiSpeed01"))
                ac.AddParameter("SkiSpeed01", AnimatorControllerParameterType.Float);

            AnimatorStateMachine sm = ac.layers[0].stateMachine;
            AnimatorState loco = FindState(sm, "Locomotion");
            AnimatorState inAir = FindState(sm, "InAir");
            AnimatorState land = FindState(sm, "Land");
            AnimatorState ski = FindState(sm, "Ski");
            if (loco == null || inAir == null || land == null)
                throw new InvalidOperationException(
                    "[Forge] 3P controller is missing Locomotion/InAir/Land states.");

            if (ski == null)
            {
                ski = sm.AddState("Ski");
                var skiTree = new BlendTree
                {
                    name = "SkiBlend",
                    blendType = BlendTreeType.Simple1D,
                    blendParameter = "SkiSpeed01",
                    useAutomaticThresholds = false,
                };
                AssetDatabase.AddObjectToAsset(skiTree, ac);
                skiTree.AddChild(LoadClip(CharacterPaths.TpClipDir, "Jump--InAir"), 0f);
                skiTree.AddChild(
                    LoadClip(CharacterPaths.TpClipDir, "Jump--InAir_Sprint"), 1f);
                ski.motion = skiTree;

                foreach (AnimatorState source in new[] { loco, inAir, land })
                {
                    AnimatorStateTransition toSki = source.AddTransition(ski);
                    toSki.hasExitTime = false;
                    toSki.duration = 0.12f;
                    toSki.AddCondition(AnimatorConditionMode.If, 0f, "Skiing");
                }

                AnimatorStateTransition skiGround = ski.AddTransition(loco);
                skiGround.hasExitTime = false;
                skiGround.duration = 0.16f;
                skiGround.AddCondition(AnimatorConditionMode.IfNot, 0f, "Skiing");
                skiGround.AddCondition(AnimatorConditionMode.If, 0f, "Grounded");
                AnimatorStateTransition skiAir = ski.AddTransition(inAir);
                skiAir.hasExitTime = false;
                skiAir.duration = 0.12f;
                skiAir.AddCondition(AnimatorConditionMode.IfNot, 0f, "Skiing");
                skiAir.AddCondition(AnimatorConditionMode.IfNot, 0f, "Grounded");
            }

            EditorUtility.SetDirty(ac);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            Debug.Log("[Forge] Patched dedicated Ski blend into " + path + ".");
        }

        static AnimatorState FindState(AnimatorStateMachine machine, string stateName)
        {
            foreach (ChildAnimatorState child in machine.states)
                if (child.state != null && child.state.name == stateName)
                    return child.state;
            return null;
        }

        // ============================================================== import fixes

        static Avatar EnsureCharacterImport()
        {
            var mi = (ModelImporter)AssetImporter.GetAtPath(CharacterPaths.CharacterFbx);
            if (mi.animationType != ModelImporterAnimationType.Human ||
                mi.avatarSetup != ModelImporterAvatarSetup.CreateFromThisModel)
            {
                mi.animationType = ModelImporterAnimationType.Human;
                mi.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
                mi.SaveAndReimport();
            }

            Avatar avatar = TarsiegeCharacterPostprocessor.LoadCharacterAvatar();
            if (avatar == null)
                throw new InvalidOperationException(
                    "[Forge] ForgeCharacter: no valid humanoid Avatar in " +
                    CharacterPaths.CharacterFbx + " — humanoid import failed.");
            return avatar;
        }

        /// <summary>
        /// Forces the Trooper FBX to the humanoid/readable import the rest of this
        /// forge assumes, then hands back its avatar (null if the rig would not map —
        /// Run degrades to the capsule body rather than shipping a T-posed player).
        /// </summary>
        static Avatar EnsureTrooperImport()
        {
            var mi = AssetImporter.GetAtPath(TrooperPaths.CharacterFbx) as ModelImporter;
            if (mi == null)
            {
                Debug.LogWarning("[Forge] ForgeCharacter: " + TrooperPaths.CharacterFbx +
                                 " not found.");
                return null;
            }

            // Same ordering hazard as the clips: the FBX may well have been imported
            // before TarsiegeCharacterPostprocessor compiled, leaving it Generic.
            if (mi.animationType != ModelImporterAnimationType.Human ||
                mi.avatarSetup != ModelImporterAvatarSetup.CreateFromThisModel ||
                !mi.isReadable)
            {
                mi.animationType = ModelImporterAnimationType.Human;
                mi.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
                mi.isReadable = true;             // ArmsMeshForge slices the arms out
                mi.optimizeGameObjects = false;   // bones stay addressable as transforms
                mi.SaveAndReimport();
            }

            Avatar avatar = TarsiegeCharacterPostprocessor.LoadTrooperAvatar();
            if (avatar == null)
                Debug.LogWarning("[Forge] ForgeCharacter: humanoid auto-mapping failed for " +
                                 TrooperPaths.CharacterFbx + " — check the model's Rig tab " +
                                 "for unmapped required bones.");
            return avatar;
        }

        /// <summary>
        /// Same contract as EnsureTrooperImport, for the robot-pack tier bodies. The
        /// humanoid flip is not cosmetic: PlayerAnimationDriver.ResolveAnimators
        /// rejects any Animator whose avatar is not isHuman, so a Generic robot would
        /// silently never drive. Returns null if the rig will not map — callers fall
        /// back to the Trooper for that tier rather than shipping a T-pose.
        /// </summary>
        internal static Avatar EnsureRobotImport(string fbxPath)
        {
            var mi = AssetImporter.GetAtPath(fbxPath) as ModelImporter;
            if (mi == null)
            {
                Debug.LogWarning("[Forge] Robot FBX not found: " + fbxPath +
                                 " (import the FaxLab3D pack).");
                return null;
            }

            if (mi.animationType != ModelImporterAnimationType.Human ||
                mi.avatarSetup != ModelImporterAvatarSetup.CreateFromThisModel ||
                !mi.isReadable || mi.optimizeGameObjects || mi.importAnimation)
            {
                mi.animationType = ModelImporterAnimationType.Human;
                mi.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
                mi.isReadable = true;             // keeps ArmsMeshForge an option later
                mi.optimizeGameObjects = false;   // WeaponSocket_R parents to a bone transform
                mi.importAnimation = false;       // poses ship in separate ANM_*.fbx
                mi.SaveAndReimport();
            }

            foreach (var o in AssetDatabase.LoadAllAssetsAtPath(fbxPath))
            {
                var a = o as Avatar;
                if (a != null && a.isValid && a.isHuman) return a;
            }
            Debug.LogWarning("[Forge] Humanoid auto-mapping failed for " + fbxPath +
                             " — check the model's Rig tab for unmapped required bones.");
            return null;
        }

        /// <summary>
        /// Gate for the tier work: reports whether each robot body will map to a
        /// humanoid avatar, and what its renderers are called, WITHOUT building
        /// anything. Run and read the log before wiring the tier bodies.
        /// </summary>
        internal static void CheckRobots()
        {
            foreach (var t in BodyTiers)
            {
                string fbx = t.FbxPath;
                Avatar a = EnsureRobotImport(fbx);
                var go = AssetDatabase.LoadAssetAtPath<GameObject>(fbx);
                int bones = 0, lodGroups = 0;
                var names = new List<string>();
                if (go != null)
                {
                    bones = go.GetComponentsInChildren<Transform>(true).Length;
                    lodGroups = go.GetComponentsInChildren<LODGroup>(true).Length;
                    foreach (var smr in go.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                        names.Add(smr.name);
                }
                Debug.Log("[Forge] Robot " + t.Tier + " = " + t.Character +
                          ": isHuman=" + (a != null) +
                          " transforms=" + bones +
                          " lodGroups=" + lodGroups +
                          " renderers=[" + string.Join(", ", names.ToArray()) + "]");
            }
        }

        /// <summary>
        /// Order-safety net: clips imported before the Terraformer avatar existed have
        /// no sourceAvatar; fix + re-verify loop flags on every clip FBX. Both clip
        /// sets are humanoid — the FP set too, since the 1P rig is now the Trooper's
        /// own arms and the FP clips have to retarget onto it like the TP ones do.
        /// </summary>
        static void ReimportPass(Avatar avatar)
        {
            foreach (string dir in new[] { CharacterPaths.TpClipDir, CharacterPaths.FpClipDir })
            {
                foreach (string path in ClipPaths(dir))
                {
                    var mi = AssetImporter.GetAtPath(path) as ModelImporter;
                    if (mi == null) continue;
                    bool dirty = false;
                    if (TarsiegeCharacterPostprocessor.IsWeaponCompanion(path))
                    {
                        if (mi.animationType != ModelImporterAnimationType.Generic)
                        {
                            mi.animationType = ModelImporterAnimationType.Generic;
                            mi.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
                            dirty = true;
                        }
                        if (!mi.importAnimation)
                        {
                            mi.importAnimation = true;
                            dirty = true;
                        }
                        dirty |= TarsiegeCharacterPostprocessor.ApplyGenericClipFlags(mi, path);
                    }
                    else
                    {
                        if (mi.animationType != ModelImporterAnimationType.Human)
                        {
                            mi.animationType = ModelImporterAnimationType.Human;
                            dirty = true;
                        }
                        if (mi.sourceAvatar == null)
                        {
                            mi.avatarSetup = ModelImporterAvatarSetup.CopyFromOther;
                            mi.sourceAvatar = avatar;
                            dirty = true;
                        }
                        dirty |= TarsiegeCharacterPostprocessor.ApplyClipFlags(mi, path);
                    }
                    if (dirty) mi.SaveAndReimport();
                }
            }
        }

        /// <summary>
        /// The same ordering safety net the clips get, for the character texture sets —
        /// see ReimportTextures for why the import rules cannot be trusted to have
        /// applied on their own. Materials are built from these textures immediately
        /// below, so the rules have to hold before BuildMaterials runs.
        /// </summary>
        static void ReimportTexturePass()
        {
            ReimportTextures.Sweep(
                new[]
                {
                    TrooperPaths.TexDir,
                    CharacterPaths.CharTexDir,
                    CharacterPaths.WeaponTexDir,
                    // The robot pack ships 4096 source PNGs with a maxTextureSize:2048
                    // cap in its own .meta. A postprocessor only ever sees files
                    // imported after it compiled, so without this sweep the pack stays
                    // at half resolution forever.
                    RobotPaths.Root + "Textures/",
                },
                "character");
        }

        static IEnumerable<string> ClipPaths(string assetDir)
        {
            string abs = Forge.ToAbsolute(assetDir);
            if (!Directory.Exists(abs)) yield break;
            var files = Directory.GetFiles(abs, "*.fbx").ToList();
            files.Sort(StringComparer.Ordinal);
            foreach (string f in files)
                yield return assetDir + Path.GetFileName(f);
        }

        // ================================================================= materials

        static void BuildMaterials()
        {
            string wt = CharacterPaths.WeaponTexDir + "Terraformer_Weapon_A_";
            string tt = TrooperPaths.TexPrefix;

            // ---- the player's actual skin: the Trooper's two-map split. Its "_RGBA"
            // packs metal/AO/smoothness in the same channel order HDRP's mask map
            // wants, so it plugs straight in. The emissive maps are small panel
            // lights rather than the Terraformer's full-body glow, so they run at a
            // fraction of its intensity.
            CharLit("M_Trooper_Top", tt + "top_a", tt + "top_n",
                tt + "top_RGBA", tt + "top_emissive", emissiveIntensity: 90f);
            CharLit("M_Trooper_Bottom", tt + "bottom_a", tt + "bottom_n",
                tt + "bottom_RGBA", tt + "bottom_emissive", emissiveIntensity: 90f);
            MatchRobotFinish("M_Trooper_Top");
            MatchRobotFinish("M_Trooper_Bottom");

            // ---- neutral Trooper body materials: same PBR as the 1P arms but with
            // a grey albedo tint that kills the hero colors and drops the Trooper
            // into the robot pack's neutral-paint family. Team colour comes from
            // ApplyTeamPaint's _BaseColor path at runtime.
            CharLit("M_Trooper_Body_Top", tt + "top_a", tt + "top_n",
                tt + "top_RGBA", tt + "top_emissive", emissiveIntensity: 60f);
            CharLit("M_Trooper_Body_Bottom", tt + "bottom_a", tt + "bottom_n",
                tt + "bottom_RGBA", tt + "bottom_emissive", emissiveIntensity: 60f);
            MatchRobotFinish("M_Trooper_Body_Top");
            MatchRobotFinish("M_Trooper_Body_Bottom");
            NeutralizeTrooperBody("M_Trooper_Body_Top");
            NeutralizeTrooperBody("M_Trooper_Body_Bottom");

            // ---- the Terraformer set. Only its four M_TF_Weapon* materials are built
            // now — they still dress the FPSSample weapon models on both sockets. The
            // Terraformer's own character materials (Body/Head/Helmet/Backpack/Hair/
            // Eye/Teeth/Arms) are gone: the Terraformer stopped being rendered when the
            // Trooper took over, and its FBX stays in the project only as the retarget
            // source, which needs no materials.
            CharLit("M_TF_Weapon", wt + "BaseColor_A", wt + "Normals",
                wt + "MaskMap", null);
            CharLit("M_TF_Weapon_Container", wt + "Container_A_BaseColor_A",
                wt + "Container_A_Normals", wt + "Container_A_MaskMap", null);
            CharLit("M_TF_Weapon_Glass", wt + "Glass_A_BaseColor_A",
                wt + "Glass_A_Normals", wt + "Glass_A_MaskMap", null,
                transparent: true);
            CharLit("M_TF_Weapon_Liquids", wt + "Liquids_A_BaseColor_A",
                wt + "Liquids_A_Normals", wt + "Liquids_A_MaskMap", null);
        }

        /// <summary>
        /// Pulls a Trooper material into the robot pack's finish. The Trooper ships
        /// glossy near-chrome; the robots are satin industrial, and that gloss gap is
        /// the loudest thing separating the LIGHT tier from the other two.
        ///
        /// Done as a smoothness REMAP rather than a flat value so the mask map's
        /// authored variation survives — a flat smoothness would erase the panel-to-
        /// panel contrast that makes the armour read as panels at all.
        /// </summary>
        static void MatchRobotFinish(string matName)
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>(MatDir + matName + ".mat");
            if (mat == null) return;
            // Robot pack sits roughly 0.25-0.55 smoothness; compress into that band.
            mat.SetFloat("_SmoothnessRemapMin", 0.10f);
            mat.SetFloat("_SmoothnessRemapMax", 0.55f);
            mat.SetFloat("_MetallicRemapMin", 0.00f);
            mat.SetFloat("_MetallicRemapMax", 0.85f);
            mat.SetFloat("_CoatMask", 0f);
            EditorUtility.SetDirty(mat);
        }

        /// <summary>
        /// Desaturates and grey-shifts a Trooper body material so its albedo sits
        /// in the same neutral-paint band as the robot pack. The hero colors are
        /// the single loudest thing that makes the Trooper look out of family.
        /// </summary>
        static void NeutralizeTrooperBody(string matName)
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>(MatDir + matName + ".mat");
            if (mat == null) return;
            mat.SetColor("_BaseColor", new Color(0.62f, 0.62f, 0.64f));
            EditorUtility.SetDirty(mat);
        }

        /// <summary>Load a fetched texture by extensionless base path (.png/.tif/.tiff).</summary>
        static Texture2D FindTex(string basePath)
        {
            if (basePath == null) return null;
            foreach (string ext in new[] { ".png", ".tif", ".tiff" })
            {
                var t = AssetDatabase.LoadAssetAtPath<Texture2D>(basePath + ext);
                if (t != null) return t;
            }
            return null;
        }

        static void CharLit(string name, string albedoPath, string normalPath, string maskPath,
                            string emissivePath, bool transparent = false, bool alphaClip = false,
                            float emissiveIntensity = 400f)
        {
            Shader lit = UrpShaders.Find(UrpShaders.Lit);
            if (lit == null)
                throw new InvalidOperationException("URP Lit shader not found — is URP active?");
            var mat = new Material(lit) { name = name };
            mat.SetColor("_BaseColor", Color.white);
            mat.SetFloat("_Metallic", 0.0f);
            mat.SetFloat("_Smoothness", 0.5f);

            var albedo = FindTex(albedoPath);
            if (albedo != null) mat.SetTexture("_BaseMap", albedo);
            else Debug.LogWarning("[Forge] " + name + ": albedo missing (" + albedoPath +
                                  ") — solid grey fallback.");
            if (albedo == null) mat.SetColor("_BaseColor", new Color(0.5f, 0.5f, 0.52f));

            var normal = FindTex(normalPath);
            if (normal != null)
            {
                mat.SetTexture("_BumpMap", normal);
                mat.SetFloat("_BumpScale", 1f);
                mat.EnableKeyword("_NORMALMAP");
            }

            // Both sets ship HDRP-packed mask maps (R metal, G AO, B detail,
            // A smoothness) — assign directly, no channel rebake needed. The Trooper's
            // "_RGBA" arrives as Standard's MetallicGloss + Occlusion pair, which is
            // the same R/G/A layout.
            var mask = FindTex(maskPath);
            if (mask != null)
            {
                mat.SetTexture("_MetallicGlossMap", mask);
                mat.EnableKeyword("_METALLICSPECGLOSSMAP");
                // The mask also carries AO in G, which URP reads from a separate slot.
                if (mat.HasProperty("_OcclusionMap")) mat.SetTexture("_OcclusionMap", mask);
                mat.EnableKeyword("_OCCLUSIONMAP");
                // URP takes smoothness from albedo alpha by default; the mask carries it in alpha.
                if (mat.HasProperty("_SmoothnessTextureChannel"))
                    mat.SetFloat("_SmoothnessTextureChannel", 0f);
                // HDRP's _Metallic/_SmoothnessRemap* ranges have no URP equivalent — URP reads the
                // map channels directly, so there is no remap to pin open.
            }

            var emissive = FindTex(emissivePath);
            if (emissive != null)
            {
                if (mat.HasProperty("_EmissionMap")) mat.SetTexture("_EmissionMap", emissive);
                // Nits must be scaled: URP has no exposure stage to divide them back out, so the
                // raw 400 this was passing read as flat white.
                UrpMaterialCompat.SetEmissive(mat, Color.white, emissiveIntensity);
            }

            if (alphaClip)
            {
                UrpMaterialCompat.SetAlphaClip(mat, 0.35f);
                mat.SetFloat("_Cull", 0f); // double-sided; URP has no normal-mode option
            }

            if (transparent)
            {
                mat.SetFloat("_Surface", 1f);
                if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", 0f);
                mat.SetFloat("_Smoothness", 0.9f);
                mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            }

            MaterialForge.Validate(mat);
            Forge.CreateAsset(mat, MatDir + name + ".mat");
        }

        /// <summary>
        /// Rebuilt-material lookup for an imported FBX material slot name. Only the
        /// weapon models go through here (the character is mapped by
        /// AssignTrooperMaterials) — everything else falls back to the base weapon
        /// material rather than nothing.
        /// </summary>
        static Material MapMaterial(string slotName)
        {
            string n = (slotName ?? "").ToLowerInvariant();
            string mat;
            if (n.Contains("glass")) mat = "M_TF_Weapon_Glass";
            else if (n.Contains("container")) mat = "M_TF_Weapon_Container";
            else if (n.Contains("liquid")) mat = "M_TF_Weapon_Liquids";
            else mat = "M_TF_Weapon";
            return AssetDatabase.LoadAssetAtPath<Material>(MatDir + mat + ".mat");
        }

        static void AssignMaterials(GameObject root)
        {
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                Material[] mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    Material mapped = MapMaterial(mats[i] != null ? mats[i].name : r.name);
                    if (mapped != null) mats[i] = mapped;
                }
                r.sharedMaterials = mats;
            }
        }

        /// <summary>
        /// The Trooper FBX ships exactly two generically-named slots — "03 - Default"
        /// covers the upper body (torso, arms, head) and "02 - Default" the lower
        /// (legs, boots) — matching its top_*/bottom_* texture pair.
        /// </summary>
        static void AssignTrooperMaterials(GameObject root)
        {
            var top = AssetDatabase.LoadAssetAtPath<Material>(MatDir + "M_Trooper_Top.mat");
            var bottom = AssetDatabase.LoadAssetAtPath<Material>(MatDir + "M_Trooper_Bottom.mat");
            if (top == null || bottom == null)
            {
                Debug.LogWarning("[Forge] ForgeCharacter: Trooper materials missing — " +
                                 "model keeps its imported (non-HDRP) materials.");
                return;
            }

            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                Material[] mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    string slot = mats[i] != null ? mats[i].name : "";
                    mats[i] = slot.Contains(TrooperPaths.BottomSlot) ? bottom : top;
                }
                r.sharedMaterials = mats;
            }
        }

        static void AssignTrooperBodyMaterials(GameObject root)
        {
            var top = AssetDatabase.LoadAssetAtPath<Material>(
                MatDir + "M_Trooper_Body_Top.mat");
            var bottom = AssetDatabase.LoadAssetAtPath<Material>(
                MatDir + "M_Trooper_Body_Bottom.mat");
            if (top == null || bottom == null)
            {
                Debug.LogWarning("[Forge] ForgeCharacter: Trooper body materials missing — " +
                                 "falling back to 1P materials.");
                AssignTrooperMaterials(root);
                return;
            }

            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                Material[] mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    string slot = mats[i] != null ? mats[i].name : "";
                    mats[i] = slot.Contains(TrooperPaths.BottomSlot) ? bottom : top;
                }
                r.sharedMaterials = mats;
            }
        }

        // ==================================================================== clips

        static AnimationClip LoadClip(string dir, string baseName)
        {
            string path = dir + baseName + ".anim.fbx";
            AnimationClip found = null;
            foreach (UnityEngine.Object o in AssetDatabase.LoadAllAssetsAtPath(path))
                if (o is AnimationClip c && !c.name.StartsWith("__preview__"))
                {
                    found = c;
                    break;
                }
            if (found == null)
            {
                string listing = string.Join(", ",
                    ClipPaths(dir).Select(Path.GetFileNameWithoutExtension));
                throw new InvalidOperationException(
                    "[Forge] ForgeCharacter: clip '" + baseName + "' not found at " + path +
                    ". Clips present in " + dir + ": [" + listing + "]");
            }
            return found;
        }

        // ============================================================== avatar mask

        /// <summary>
        /// Mask for the Aim layer: head, arms and fingers — deliberately NOT Body.
        ///
        /// Body (spine/chest) used to be in here, and it cost more than it bought. The
        /// Aim layer is an Override at weight 1, so masking Body in replaces the
        /// locomotion torso outright with the AimDownToUp clip's torso — and that clip
        /// keeps its torso CONSTANT across the whole sweep (measured: spine identical at
        /// AimPitch01 = 0, 0.5 and 1). So it contributed no aim response at all, just a
        /// fixed +19 deg yaw twist to the character's right and +9 deg of forward hunch
        /// on every frame, on top of whatever locomotion wanted. That twist is the
        /// residue of the "body faces right, not forward" bug that the clip root-rotation
        /// fix (see TarsiegeCharacterPostprocessor.ApplyClipFlags) addressed the bulk of.
        ///
        /// Cost of dropping it: the Shoot/Reload override states on this layer no longer
        /// move the torso, only the arms and head. That is a fair trade for a body that
        /// squares up to where the player is actually aiming.
        /// </summary>
        static AvatarMask BuildUpperBodyMask()
        {
            var mask = new AvatarMask { name = "Mask_UpperBody" };
            for (var part = AvatarMaskBodyPart.Root; part < AvatarMaskBodyPart.LastBodyPart; part++)
                mask.SetHumanoidBodyPartActive(part, false);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.Head, true);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.LeftArm, true);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.RightArm, true);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.LeftFingers, true);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.RightFingers, true);
            return Forge.CreateAsset(mask, AnimDir + "Mask_UpperBody.mask");
        }

        // ======================================================== animator builders

        static AnimatorController NewController(string assetPath)
        {
            string dir = Path.GetDirectoryName(assetPath)?.Replace('\\', '/');
            Forge.EnsureFolder(dir);
            if (AssetDatabase.LoadAssetAtPath<AnimatorController>(assetPath) != null)
                AssetDatabase.DeleteAsset(assetPath);
            return AnimatorController.CreateAnimatorControllerAtPath(assetPath);
        }

        /// <summary>1P arms: Speed 1D locomotion, InAir, Shoot/Reload trigger overrides.</summary>
        static AnimatorController Build1PController()
        {
            string fp = CharacterPaths.FpClipDir;
            var ac = NewController(AnimDir + "AC_Terraformer_1P.controller");
            ac.AddParameter("Speed", AnimatorControllerParameterType.Float);
            ac.AddParameter("Grounded", AnimatorControllerParameterType.Bool);
            ac.AddParameter("Shoot", AnimatorControllerParameterType.Trigger);
            ac.AddParameter("Reload", AnimatorControllerParameterType.Trigger);
            ac.AddParameter("Equip", AnimatorControllerParameterType.Trigger);

            AnimatorStateMachine sm = ac.layers[0].stateMachine;

            AnimatorState loco = ac.CreateBlendTreeInController("Locomotion", out BlendTree tree, 0);
            tree.blendType = BlendTreeType.Simple1D;
            tree.blendParameter = "Speed";
            tree.useAutomaticThresholds = false;
            tree.AddChild(LoadClip(fp, "Firstperson--Idle"), 0f);
            tree.AddChild(LoadClip(fp, "Firstperson--Run"), 7f);
            tree.AddChild(LoadClip(fp, "Firstperson--Sprint"), 14f);
            sm.defaultState = loco;

            AnimatorState inAir = sm.AddState("InAir");
            inAir.motion = LoadClip(fp, "Firstperson--InAir");

            AnimatorStateTransition toAir = loco.AddTransition(inAir);
            toAir.hasExitTime = false;
            toAir.duration = 0.12f;
            toAir.AddCondition(AnimatorConditionMode.IfNot, 0f, "Grounded");

            AnimatorStateTransition toLoco = inAir.AddTransition(loco);
            toLoco.hasExitTime = false;
            toLoco.duration = 0.15f;
            toLoco.AddCondition(AnimatorConditionMode.If, 0f, "Grounded");

            AddTriggerOverride(sm, loco, "Shoot", LoadClip(fp, "Firstperson--Shoot"), 0.02f);
            AddTriggerOverride(sm, loco, "Reload", LoadClip(fp, "Firstperson--Reload"), 0.05f);
            AddTriggerOverride(sm, loco, "Equip", LoadClip(fp, "Firstperson--Reload"), 0.04f);
            return ac;
        }

        /// <summary>
        /// Generic Terraformer weapon rig paired with the 1P humanoid clips. It receives
        /// the same parameters and triggers as AC_Terraformer_1P.
        /// </summary>
        static AnimatorController Build1PWeaponController()
        {
            string fp = CharacterPaths.FpClipDir;
            var ac = NewController(AnimDir + "AC_Terraformer_Weapon_1P.controller");
            ac.AddParameter("Speed", AnimatorControllerParameterType.Float);
            ac.AddParameter("Grounded", AnimatorControllerParameterType.Bool);
            ac.AddParameter("Shoot", AnimatorControllerParameterType.Trigger);
            ac.AddParameter("Reload", AnimatorControllerParameterType.Trigger);
            ac.AddParameter("Equip", AnimatorControllerParameterType.Trigger);

            AnimatorStateMachine sm = ac.layers[0].stateMachine;
            AnimatorState loco = ac.CreateBlendTreeInController(
                "Locomotion", out BlendTree tree, 0);
            tree.blendType = BlendTreeType.Simple1D;
            tree.blendParameter = "Speed";
            tree.useAutomaticThresholds = false;
            tree.AddChild(LoadClip(fp, "Firstperson--Idle_Weapon"), 0f);
            tree.AddChild(LoadClip(fp, "Firstperson--Run_Weapon"), 7f);
            tree.AddChild(LoadClip(fp, "Firstperson--Sprint_Weapon"), 14f);
            sm.defaultState = loco;

            AnimatorState inAir = sm.AddState("InAir");
            inAir.motion = LoadClip(fp, "Firstperson--InAir_Weapon");
            AnimatorStateTransition toAir = loco.AddTransition(inAir);
            toAir.hasExitTime = false;
            toAir.duration = 0.12f;
            toAir.AddCondition(AnimatorConditionMode.IfNot, 0f, "Grounded");
            AnimatorStateTransition toLoco = inAir.AddTransition(loco);
            toLoco.hasExitTime = false;
            toLoco.duration = 0.15f;
            toLoco.AddCondition(AnimatorConditionMode.If, 0f, "Grounded");

            AddTriggerOverride(sm, loco, "Shoot",
                LoadClip(fp, "Firstperson--Shoot_Weapon"), 0.02f);
            AddTriggerOverride(sm, loco, "Reload",
                LoadClip(fp, "Firstperson--Reload_Weapon"), 0.05f);
            AddTriggerOverride(sm, loco, "Equip",
                LoadClip(fp, "Firstperson--Reload_Weapon"), 0.04f);
            return ac;
        }

        /// <summary>
        /// The TP source set only supplies a reload companion for the ordinary rifle.
        /// The default state intentionally has no motion: hand parenting owns the held
        /// weapon transform until a supported companion action plays.
        /// </summary>
        static AnimatorController Build3PWeaponController()
        {
            string tp = CharacterPaths.TpClipDir;
            var ac = NewController(AnimDir + "AC_Terraformer_Weapon_3P.controller");
            ac.AddParameter("Reload", AnimatorControllerParameterType.Trigger);
            AnimatorStateMachine sm = ac.layers[0].stateMachine;
            AnimatorState held = sm.AddState("Held");
            sm.defaultState = held;
            AddTriggerOverride(sm, held, "Reload",
                LoadClip(tp, "Stand--Reload_Weapon"), 0.05f);
            return ac;
        }

        /// <summary>
        /// 3P body: 8-way freeform locomotion over VelX/VelZ (+ sprint ring N/NE/NW),
        /// dedicated low/high-speed Ski blend, InAir/Land on Grounded/Jetting, Die,
        /// and an upper-body Aim layer whose
        /// default state samples the AimDownToUp sweep by normalized time (AimPitch01)
        /// with Shoot/Reload trigger overrides.
        /// </summary>
        static AnimatorController Build3PController(AvatarMask mask)
        {
            string tp = CharacterPaths.TpClipDir;
            var ac = NewController(AnimDir + "AC_Terraformer_3P.controller");
            ac.AddParameter("VelX", AnimatorControllerParameterType.Float);
            ac.AddParameter("VelZ", AnimatorControllerParameterType.Float);
            ac.AddParameter("Grounded", AnimatorControllerParameterType.Bool);
            ac.AddParameter("Jetting", AnimatorControllerParameterType.Bool);
            ac.AddParameter("Skiing", AnimatorControllerParameterType.Bool);
            ac.AddParameter("SkiSpeed01", AnimatorControllerParameterType.Float);
            ac.AddParameter("AimPitch01", AnimatorControllerParameterType.Float);
            ac.AddParameter("Shoot", AnimatorControllerParameterType.Trigger);
            ac.AddParameter("Reload", AnimatorControllerParameterType.Trigger);
            ac.AddParameter("Die", AnimatorControllerParameterType.Trigger);

            // ---- base layer
            AnimatorStateMachine sm = ac.layers[0].stateMachine;

            AnimatorState loco = ac.CreateBlendTreeInController("Locomotion", out BlendTree tree, 0);
            tree.blendType = BlendTreeType.FreeformDirectional2D;
            tree.blendParameter = "VelX";
            tree.blendParameterY = "VelZ";
            tree.AddChild(LoadClip(tp, "Stand--Idle"), Vector2.zero);
            const float run = 5f, diag = 3.54f, sprint = 10f, sdiag = 7.07f;
            tree.AddChild(LoadClip(tp, "Locomotion--Run_N"), new Vector2(0f, run));
            tree.AddChild(LoadClip(tp, "Locomotion--Run_NE"), new Vector2(diag, diag));
            tree.AddChild(LoadClip(tp, "Locomotion--Run_E"), new Vector2(run, 0f));
            tree.AddChild(LoadClip(tp, "Locomotion--Run_SE"), new Vector2(diag, -diag));
            tree.AddChild(LoadClip(tp, "Locomotion--Run_S"), new Vector2(0f, -run));
            tree.AddChild(LoadClip(tp, "Locomotion--Run_SW"), new Vector2(-diag, -diag));
            tree.AddChild(LoadClip(tp, "Locomotion--Run_W"), new Vector2(-run, 0f));
            tree.AddChild(LoadClip(tp, "Locomotion--Run_NW"), new Vector2(-diag, diag));
            tree.AddChild(LoadClip(tp, "Locomotion--Sprint_N"), new Vector2(0f, sprint));
            tree.AddChild(LoadClip(tp, "Locomotion--Sprint_NE"), new Vector2(sdiag, sdiag));
            tree.AddChild(LoadClip(tp, "Locomotion--Sprint_NW"), new Vector2(-sdiag, sdiag));
            sm.defaultState = loco;

            AnimatorState inAir = sm.AddState("InAir");
            inAir.motion = LoadClip(tp, "Jump--InAir");
            AnimatorState land = sm.AddState("Land");
            land.motion = LoadClip(tp, "Jump--LandToStand");

            // Skiing is a grounded traversal pose, not generic falling. Blend the
            // compact in-air silhouette into its more aggressive sprint variant as
            // speed builds, then retain the procedural downhill/carve lean at runtime.
            AnimatorState ski = ac.CreateBlendTreeInController(
                "Ski", out BlendTree skiTree, 0);
            skiTree.blendType = BlendTreeType.Simple1D;
            skiTree.blendParameter = "SkiSpeed01";
            skiTree.useAutomaticThresholds = false;
            skiTree.AddChild(LoadClip(tp, "Jump--InAir"), 0f);
            skiTree.AddChild(LoadClip(tp, "Jump--InAir_Sprint"), 1f);

            foreach (AnimatorState source in new[] { loco, inAir, land })
            {
                AnimatorStateTransition toSki = source.AddTransition(ski);
                toSki.hasExitTime = false;
                toSki.duration = 0.12f;
                toSki.AddCondition(AnimatorConditionMode.If, 0f, "Skiing");
            }

            AnimatorStateTransition skiGround = ski.AddTransition(loco);
            skiGround.hasExitTime = false;
            skiGround.duration = 0.16f;
            skiGround.AddCondition(AnimatorConditionMode.IfNot, 0f, "Skiing");
            skiGround.AddCondition(AnimatorConditionMode.If, 0f, "Grounded");
            AnimatorStateTransition skiAir = ski.AddTransition(inAir);
            skiAir.hasExitTime = false;
            skiAir.duration = 0.12f;
            skiAir.AddCondition(AnimatorConditionMode.IfNot, 0f, "Skiing");
            skiAir.AddCondition(AnimatorConditionMode.IfNot, 0f, "Grounded");

            AnimatorStateTransition toAirG = loco.AddTransition(inAir);
            toAirG.hasExitTime = false;
            toAirG.duration = 0.15f;
            toAirG.AddCondition(AnimatorConditionMode.IfNot, 0f, "Grounded");
            AnimatorStateTransition toAirJ = loco.AddTransition(inAir);
            toAirJ.hasExitTime = false;
            toAirJ.duration = 0.15f;
            toAirJ.AddCondition(AnimatorConditionMode.If, 0f, "Jetting");

            AnimatorStateTransition toLand = inAir.AddTransition(land);
            toLand.hasExitTime = false;
            toLand.duration = 0.1f;
            toLand.AddCondition(AnimatorConditionMode.If, 0f, "Grounded");
            toLand.AddCondition(AnimatorConditionMode.IfNot, 0f, "Jetting");

            AnimatorStateTransition landDone = land.AddTransition(loco);
            landDone.hasExitTime = true;
            landDone.exitTime = 0.6f;
            landDone.duration = 0.2f;
            // Re-launch (jet) during the landing anim goes straight back to air.
            AnimatorStateTransition landAir = land.AddTransition(inAir);
            landAir.hasExitTime = false;
            landAir.duration = 0.1f;
            landAir.AddCondition(AnimatorConditionMode.IfNot, 0f, "Grounded");

            AnimatorState death = sm.AddState("Death");
            death.motion = LoadClip(tp, "Stand--Death_N");
            AnimatorStateTransition toDeath = sm.AddAnyStateTransition(death);
            toDeath.hasExitTime = false;
            toDeath.duration = 0.05f;
            toDeath.AddCondition(AnimatorConditionMode.If, 0f, "Die");

            // ---- upper-body Aim layer
            ac.AddLayer("Aim");
            AnimatorControllerLayer[] layers = ac.layers;
            layers[1].avatarMask = mask;
            layers[1].defaultWeight = 1f;
            layers[1].blendingMode = AnimatorLayerBlendingMode.Override;
            ac.layers = layers;

            AnimatorStateMachine asm = layers[1].stateMachine;
            AnimatorState aim = asm.AddState("AimSweep");
            aim.motion = LoadClip(tp, "Locomotion--AimDownToUp");
            aim.timeParameterActive = true;   // motion time driven by normalized pitch
            aim.timeParameter = "AimPitch01";
            asm.defaultState = aim;

            AddTriggerOverride(asm, aim, "Shoot", LoadClip(tp, "Stand--Shoot"), 0.02f);
            AddTriggerOverride(asm, aim, "Reload", LoadClip(tp, "Stand--Reload"), 0.05f);
            return ac;
        }

        /// <summary>AnyState-trigger override state that exits back to home.</summary>
        static void AddTriggerOverride(AnimatorStateMachine sm, AnimatorState home,
                                       string trigger, AnimationClip clip, float enterDuration)
        {
            AnimatorState state = sm.AddState(trigger);
            state.motion = clip;
            AnimatorStateTransition enter = sm.AddAnyStateTransition(state);
            enter.hasExitTime = false;
            enter.duration = enterDuration;
            enter.canTransitionToSelf = false;
            enter.AddCondition(AnimatorConditionMode.If, 0f, trigger);
            AnimatorStateTransition exit = state.AddTransition(home);
            exit.hasExitTime = true;
            exit.exitTime = 0.9f;
            exit.duration = 0.1f;
        }

        // ================================================================== prefabs

        /// <summary>
        /// TerraformerArms_1P: the Trooper's own arms + Animator(AC_1P) + ViewmodelSocket
        /// with every viewmodel pre-instantiated (toggled by ViewmodelController) and
        /// MuzzleVisual markers. The arms are the full Trooper model — full skeleton, so
        /// the humanoid FP clips drive it exactly as they drive the 3P body — with every
        /// skinned mesh sliced down to its arm triangles by ArmsMeshForge, which is what
        /// keeps a torso and a pair of legs out of the camera. A motion proxy hangs off
        /// the right hand while an independent ViewmodelSocket carries the weapon; the
        /// runtime maps authored motion onto the approved camera-space anchor, then
        /// solves both arms back to the moving grips without an IK feedback loop. Wave-2
        /// PrefabForge instantiates this under CameraRig as "FirstPersonRig" at local
        /// (0, -0.12, 0.10). Renderers cast no shadows.
        /// </summary>
        static void BuildArmsPrefab(AnimatorController ac1p,
                                    AnimatorController weapon1p, Avatar trooper)
        {
            var root = new GameObject("FirstPersonRig");
            try
            {
                foreach (BodyTier tier in BodyTiers)
                {
                    var tierRoot = new GameObject("TIER_" + tier.Tier);
                    tierRoot.transform.SetParent(root.transform, false);
                    string fbx = tier.FbxPath;
                    if (AssetDatabase.LoadAssetAtPath<GameObject>(fbx) == null)
                        fbx = tier.Character == "Trooper"
                            ? TrooperPaths.CharacterFbx
                            : RobotPaths.Fbx(tier.Character);
                    Avatar avatar = tier.Character == "Trooper"
                        ? trooper
                        : EnsureRobotImport(fbx);
                    if (avatar == null)
                    {
                        fbx = TrooperPaths.CharacterFbx;
                        avatar = trooper;
                    }
                    BuildArmsTier(tierRoot.transform, tier, fbx, avatar, ac1p, weapon1p);
                    if (!Mathf.Approximately(tier.VisualScale, 1f))
                        tierRoot.transform.localScale = Vector3.one * tier.VisualScale;
                    // All armor classes currently share the approved Light 1P rig.
                    // ArmorVisualController preserves this policy at runtime; making
                    // Light the prefab default also avoids a one-frame Medium bind.
                    tierRoot.SetActive(tier.Tier == "Light");
                }

                foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

                SavePrefab(root, ArmsPrefabPath);
            }
            finally
            {
                if (root != null) UnityEngine.Object.DestroyImmediate(root);
            }
        }

        static void BuildArmsTier(Transform tierRoot, BodyTier tier, string fbx, Avatar avatar,
                                  AnimatorController ac1p, AnimatorController weapon1p)
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(fbx);
            if (model == null) return;
            var arms = (GameObject)PrefabUtility.InstantiatePrefab(model);
            arms.name = "Arms";
            arms.transform.SetParent(tierRoot, false);
            var animator = arms.GetComponentInChildren<Animator>();
            if (animator == null) animator = arms.AddComponent<Animator>();
            animator.avatar = avatar;
            animator.runtimeAnimatorController = ac1p;
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            if (tier.Character == "Trooper") AssignTrooperMaterials(arms);
            else AssignRobotMaterials(arms, tier.Character, "Base");

            int drawn = ArmsMeshForge.SliceInPlace(arms, animator,
                "arms_" + tier.Tier.ToLowerInvariant(),
                includeUpperArms: false);
            if (drawn == 0)
                Debug.LogWarning("[Forge] ForgeCharacter: " + tier.Tier +
                                 " 1P arm slice kept no geometry.");
            AlignArmsToCamera(arms, animator);

            Transform rightHand = animator.GetBoneTransform(HumanBodyBones.RightHand);
            var motionProxy = new GameObject("ViewmodelMotionProxy");
            motionProxy.transform.SetParent(
                rightHand != null ? rightHand : arms.transform, false);
            if (rightHand != null)
                motionProxy.transform.localRotation = CalibrateGripRotation(
                    arms, animator, FirstPersonArmPose);

            var socket = new GameObject("ViewmodelSocket");
            socket.transform.SetParent(arms.transform, false);

            AddModelViewmodel(socket, "VM_tf_weapon_a", CharacterPaths.WeaponA1P,
                active: true, muzzleLocal: new Vector3(0f, 0.05f, 0.8f), controller: weapon1p);
            AddModelViewmodel(socket, "VM_tf_sniper_a", CharacterPaths.Sniper1P,
                active: false, muzzleLocal: new Vector3(0f, 0.05f, 1.0f));
            AddMeshViewmodel(socket, "VM_weapon_generic", "weapon_generic",
                Vector3.zero, new Vector3(0f, 0f, 0.55f));
            AddForegripIK(animator.gameObject, animator, socket.transform,
                FirstPersonArmPose);
        }

        /// <summary>
        /// Sits the 1P rig so the camera ends up where the animator actually puts the
        /// head. FPSSample's FP clips cheat the whole skeleton downward (the Idle key
        /// drops Hips to -0.57 m) so the Terraformer's eyes landed on the rig origin,
        /// which is where the camera is. Retargeting those clips onto the Trooper moves
        /// that landing spot by however much the two skeletons disagree, so instead of
        /// hard-coding a replacement offset we sample the pose we actually get and slide
        /// the arms until the head bone is back at the origin. PrefabForge's mount
        /// offset — 0.12 m down, 0.10 m forward — then reads as exactly what it is: the
        /// step from the head bone at the base of the skull out to the eyes.
        /// Non-fatal: if sampling is unavailable the rig keeps the raw retargeted
        /// placement, which is within a few centimetres anyway.
        /// </summary>
        static void AlignArmsToCamera(GameObject arms, Animator animator)
        {
            Transform head = animator.GetBoneTransform(HumanBodyBones.Head);
            if (head == null)
            {
                Debug.LogWarning("[Forge] ForgeCharacter: no head bone on the 1P rig — " +
                                 "arms left at the raw retargeted height.");
                return;
            }

            AnimationClip idle;
            try
            {
                idle = LoadClip(CharacterPaths.FpClipDir, "Firstperson--Idle");
            }
            catch (InvalidOperationException e)
            {
                Debug.LogWarning("[Forge] ForgeCharacter: 1P idle clip unavailable for eye " +
                                 "alignment (" + e.Message + ") — arms left unaligned.");
                return;
            }

            Vector3 headPos;
            try
            {
                AnimationMode.StartAnimationMode();
                AnimationMode.BeginSampling();
                AnimationMode.SampleAnimationClip(arms, idle, 0f);
                AnimationMode.EndSampling();
                headPos = head.position;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Forge] ForgeCharacter: could not sample the 1P idle pose (" +
                                 e.Message + ") — arms left unaligned.");
                return;
            }
            finally
            {
                if (AnimationMode.InAnimationMode()) AnimationMode.StopAnimationMode();
            }

            // The rig root is the camera and sits at the world origin during the build,
            // so cancelling the head's world offset puts the head on the camera.
            arms.transform.localPosition -= headPos;
            Debug.Log("[Forge] ForgeCharacter: 1P arms aligned by " +
                      arms.transform.localPosition.ToString("F3") + " (head -> camera).");
        }

        /// <summary>
        /// Which clip actually poses a rig's arms, and at what point in it. This is the
        /// reference every socket/IK calibration below is measured against, and getting
        /// it wrong is silent — the numbers all look plausible, the weapon just sits at
        /// the wrong angle in game.
        ///
        /// The 3P entry is the subtle one. AC_Terraformer_3P puts an "Aim" layer over
        /// the base locomotion layer at weight 1, Override, masked to the upper body —
        /// so the arms do NOT come from Stand--Idle, they come from the aim sweep, held
        /// at whatever normalized time AimPitch01 selects. Level aim is the middle of
        /// that sweep. Calibrating against Stand--Idle instead lands the weapon 76° out.
        /// </summary>
        readonly struct ArmPose
        {
            public readonly string Dir, Clip;
            public readonly float NormalizedTime;
            public ArmPose(string dir, string clip, float t) { Dir = dir; Clip = clip; NormalizedTime = t; }
        }

        /// <summary>1P arms: one layer, locomotion blend tree, Speed 0 => the idle clip.</summary>
        static ArmPose FirstPersonArmPose =>
            new ArmPose(CharacterPaths.FpClipDir, "Firstperson--Idle", 0f);

        /// <summary>3P body: the Aim layer overrides the arms; 0.5 == looking level.</summary>
        static ArmPose ThirdPersonArmPose =>
            new ArmPose(CharacterPaths.TpClipDir, "Locomotion--AimDownToUp", 0.5f);

        /// <summary>
        /// Orients the weapon socket by calibration rather than by guesswork: pose the
        /// body the way the animator will actually hold it, then rotate the socket so
        /// the weapon it carries points where the character is aiming.
        ///
        /// The Terraformer shipped a purpose-built Right_Hand_Attach bone with the
        /// weapon's own axes baked into it, so the socket could just mount at identity.
        /// This Unreal-mannequin rig has no attach bone and runs X down the arm instead
        /// of Z, and no tidy rule recovers the difference — a basis built from the
        /// wrist/knuckle/thumb directions, which sounds rig-independent, lands 72° out.
        /// Measuring the pose the weapon is actually held in sidesteps all of that and
        /// re-derives itself if the rig is ever swapped again.
        ///
        /// Returns identity (weapon on the hand's raw axes) if the pose cannot be
        /// sampled — visibly wrong, but nothing else depends on it.
        /// </summary>
        static Quaternion CalibrateGripRotation(GameObject aimReference, Animator animator,
                                                ArmPose pose)
        {
            string clipDir = pose.Dir, clipName = pose.Clip;
            Transform hand = animator.GetBoneTransform(HumanBodyBones.RightHand);
            if (hand == null) return Quaternion.identity;

            AnimationClip idle;
            try
            {
                idle = LoadClip(clipDir, clipName);
            }
            catch (InvalidOperationException e)
            {
                Debug.LogWarning("[Forge] ForgeCharacter: idle clip '" + clipName + "' unavailable " +
                                 "for grip calibration (" + e.Message + ") — weapon mounted unrotated.");
                return Quaternion.identity;
            }

            Quaternion handRot;
            try
            {
                AnimationMode.StartAnimationMode();
                AnimationMode.BeginSampling();
                AnimationMode.SampleAnimationClip(animator.gameObject, idle,
                    idle.length * pose.NormalizedTime);
                AnimationMode.EndSampling();
                handRot = hand.rotation;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Forge] ForgeCharacter: could not sample '" + clipName +
                                 "' (" + e.Message + ") — weapon mounted unrotated.");
                return Quaternion.identity;
            }
            finally
            {
                if (AnimationMode.InAnimationMode()) AnimationMode.StopAnimationMode();
            }

            // Everything is built at the origin unrotated, so "where the shot goes" is
            // simply +Z — the character's facing for the 3P body, the camera's for the
            // 1P rig. Neutral pitch on purpose: the Aim layer owns elevation, and baking
            // a tilt in here would fight it.
            Quaternion aimed = Quaternion.LookRotation(aimReference.transform.forward,
                                                       aimReference.transform.up);
            return Quaternion.Inverse(handRot) * aimed;
        }

        /// <summary>Grip position in hand space — the weapon origin sits in the palm.</summary>
        static readonly Vector3 GripLocalPos = Vector3.zero;

        /// <summary>Foregrip target along the weapon, measured from the grip.</summary>
        /// <summary>
        /// Pins the off hand to the weapon's foregrip with a two-bone IK chain
        /// (animation.rigging), on both the 3P body and the 1P arms.
        ///
        /// The FPSSample clips pose both hands around the rifle THEY were authored for,
        /// and nothing guarantees our weapon lands on that grip — the spinfusor is a
        /// different shape, and the whole pose has been through a retarget besides. On
        /// the 3P body that just looks slightly off; in 1P it is the difference between
        /// a left forearm crossing the middle of the screen holding nothing and a hand
        /// on the weapon. IK closes the gap without touching the clips.
        ///
        /// The RigBuilder goes on the Animator's OWN GameObject: it carries
        /// [RequireComponent(typeof(Animator))], so putting it on a parent mints a
        /// second, avatar-less Animator there — and that stray component sits first in
        /// the hierarchy, so every GetComponentInChildren&lt;Animator&gt; lookup
        /// (PrefabForge wiring PlayerAnimationDriver, ScreenshotTool posing a still)
        /// binds to an Animator that can never play anything.
        /// </summary>
        static void AddForegripIK(GameObject rigged, Animator animator, Transform weaponSocket,
                                  ArmPose pose)
        {
            string clipDir = pose.Dir, clipName = pose.Clip;
            Transform upper = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm) ??
                              FindDeep(rigged.transform, "upperarm_l");
            Transform lower = animator.GetBoneTransform(HumanBodyBones.LeftLowerArm) ??
                              FindDeep(rigged.transform, "lowerarm_l");
            Transform hand = animator.GetBoneTransform(HumanBodyBones.LeftHand) ??
                             FindDeep(rigged.transform, "hand_l");

            var foregrip = new GameObject("LeftHandIKTarget");
            foregrip.transform.SetParent(weaponSocket, false);

            if (upper == null || lower == null || hand == null)
            {
                Debug.LogWarning("[Forge] ForgeCharacter: left arm bones not resolved on '" +
                                 rigged.name + "' — TwoBoneIK skipped.");
                return;
            }

            var rigBuilder = rigged.AddComponent<RigBuilder>();
            var rigGo = new GameObject("CharacterRig");
            rigGo.transform.SetParent(rigged.transform, false);
            var rig = rigGo.AddComponent<Rig>();

            var ikGo = new GameObject("LeftHandIK");
            ikGo.transform.SetParent(rigGo.transform, false);
            var ik = ikGo.AddComponent<TwoBoneIKConstraint>();
            var data = ik.data;
            data.root = upper;
            data.mid = lower;
            data.tip = hand;
            data.target = foregrip.transform;

            var hint = new GameObject("IK_Hint_LeftElbow");
            hint.transform.SetParent(rigGo.transform, false);
            data.hint = hint.transform;
            data.targetPositionWeight = 1f;
            data.targetRotationWeight = 1f;
            data.hintWeight = 1f;
            ik.data = data;

            rigBuilder.layers.Add(new RigLayer(rig, true));

            // Elbow hint and reach check both have to be read in the POSE, not in the
            // bind pose the model is sitting in right now: bind pose holds the arms out
            // sideways, which puts the left shoulder a metre from a socket on the right
            // hand and makes any reach number meaningless. A target genuinely beyond the
            // arm's span would leave the chain permanently straight and straining, which
            // reads worse than no IK at all — so it is worth knowing.
            float span = Vector3.Distance(upper.position, lower.position) +
                         Vector3.Distance(lower.position, hand.position);
            float reach = span * 2f;   // pessimistic until measured
            Vector3 hintWorld = lower.position +
                                rigged.transform.rotation * new Vector3(-0.25f, -0.15f, -0.25f);
            bool sampled = false;

            AnimationClip idle = null;
            try { idle = LoadClip(clipDir, clipName); }
            catch (InvalidOperationException) { /* reported below */ }

            if (idle != null)
            {
                try
                {
                    AnimationMode.StartAnimationMode();
                    AnimationMode.BeginSampling();
                    AnimationMode.SampleAnimationClip(animator.gameObject, idle,
                        idle.length * pose.NormalizedTime);
                    AnimationMode.EndSampling();
                    span = Vector3.Distance(upper.position, lower.position) +
                           Vector3.Distance(lower.position, hand.position);
                    reach = Vector3.Distance(upper.position, foregrip.transform.position);
                    hintWorld = lower.position +
                                rigged.transform.rotation * new Vector3(-0.25f, -0.15f, -0.25f);
                    sampled = true;
                }
                catch (Exception) { /* reported below */ }
                finally
                {
                    if (AnimationMode.InAnimationMode()) AnimationMode.StopAnimationMode();
                }
            }

            hint.transform.position = hintWorld;

            if (!sampled)
                Debug.LogWarning("[Forge] ForgeCharacter: " + rigged.name + " foregrip IK set up " +
                                 "without a posed reach check ('" + clipName + "' unavailable).");
            else
                Debug.Log("[Forge] ForgeCharacter: " + rigged.name + " foregrip IK — arm span " +
                          span.ToString("F3") + " m, target at " + reach.ToString("F3") + " m" +
                          (reach > span ? "  (OUT OF REACH — foregrip will strain)" : ""));
        }

        /// <summary>
        /// TerraformerBody_3P: the full Trooper model + Animator(AC_3P), rebuilt
        /// materials, WeaponSocket_R (on the right hand, oriented by GripRotation)
        /// carrying every 3P weapon variant pre-instantiated + a Foregrip target, and a
        /// TwoBoneIK left-hand rig. Wave-2 PrefabForge instantiates this on the Player
        /// root as "ThirdPersonBody".
        /// </summary>
        /// <summary>
        /// Builds one armor tier's body under <paramref name="tierRoot"/>: model, its
        /// own Animator on the shared 3P controller, materials, WeaponSocket_R with
        /// every 3P weapon variant pre-instantiated, and the off-hand foregrip IK.
        ///
        /// Everything in here re-derives itself per model — CalibrateGripRotation
        /// samples THIS model's animator, and AddForegripIK resolves bones through
        /// GetBoneTransform — so each tier gets a correct grip and IK for free rather
        /// than inheriting the Trooper's numbers.
        /// </summary>
        static void BuildTierUnder(Transform tierRoot, string fbxPath, Avatar avatar,
            AnimatorController ac3p, AnimatorController weapon3p,
            string modelName, Action<GameObject> assignMaterials)
        {
                var charModel = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
                var body = (GameObject)PrefabUtility.InstantiatePrefab(charModel);
                body.name = modelName;
                body.transform.SetParent(tierRoot, false);

                var animator = body.GetComponentInChildren<Animator>();
                if (animator == null) animator = body.AddComponent<Animator>();
                animator.avatar = avatar;
                animator.runtimeAnimatorController = ac3p;
                animator.applyRootMotion = false;
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate; // shadow-only mode
                assignMaterials(body);

                Transform rightHand = animator.GetBoneTransform(HumanBodyBones.RightHand) ??
                                      FindDeep(body.transform, "hand_r");
                Transform socketParent = rightHand != null ? rightHand : body.transform;
                if (rightHand == null)
                    Debug.LogWarning("[Forge] ForgeCharacter: right hand bone not found — " +
                                     "WeaponSocket_R parented to model root.");

                var socket = new GameObject("WeaponSocket_R");
                socket.transform.SetParent(socketParent, false);
                if (rightHand != null)
                {
                    socket.transform.localRotation = CalibrateGripRotation(
                        body, animator, ThirdPersonArmPose);
                    socket.transform.localPosition = GripLocalPos;
                }

                AddModelViewmodel(socket, "W3P_tf_weapon_a", CharacterPaths.WeaponA3P,
                    active: true, muzzleLocal: new Vector3(0f, 0.05f, 0.8f),
                    controller: weapon3p);
                AddModelViewmodel(socket, "W3P_tf_sniper_a", CharacterPaths.Sniper3P,
                    active: false, muzzleLocal: new Vector3(0f, 0.05f, 1.0f));
                AddMeshViewmodel(socket, "W3P_weapon_generic", "weapon_generic",
                    Vector3.zero, new Vector3(0f, 0f, 0.55f));

                AddForegripIK(animator.gameObject, animator, socket.transform,
                    ThirdPersonArmPose);
        }

        /// <summary>
        /// Installs the approved armor prefab while rebuilding the gameplay-facing
        /// weapon socket and foregrip rig that used to live inside the superseded
        /// vendor body. Keeping this in CharacterForge prevents a later pipeline run
        /// from silently restoring Hunter/Tactical/Exterminator as the production 3P
        /// bodies.
        /// </summary>
        static bool BuildApprovedTierUnder(Transform tierRoot, BodyTier tier,
            AnimatorController ac3p, AnimatorController weapon3p)
        {
            string prefabPath = ApprovedBodyPrefab(tier.Tier);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefab == null) return false;

            var body = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            body.name = tier.Tier == "Light" ? "KiteLightApproved" :
                        tier.Tier == "Medium" ? "RoamerMediumApproved" :
                        "BreakerHeavyApproved";
            body.transform.SetParent(tierRoot, false);
            body.transform.localScale = Vector3.one * ApprovedBodyLocalScale(tier.Tier);

            var animator = body.GetComponentInChildren<Animator>();
            if (animator == null) animator = body.AddComponent<Animator>();
            animator.runtimeAnimatorController = ac3p;
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            if (animator.avatar == null || !animator.avatar.isValid || !animator.avatar.isHuman)
                throw new InvalidOperationException(
                    "[Forge] Approved " + tier.Tier + " body needs a valid Humanoid avatar: " +
                    prefabPath);

            Transform rightHand = animator.GetBoneTransform(HumanBodyBones.RightHand) ??
                                  FindDeep(body.transform, "hand.r") ??
                                  FindDeep(body.transform, "hand_r");
            Transform socketParent = rightHand != null ? rightHand : body.transform;
            if (rightHand == null)
                Debug.LogWarning("[Forge] Approved " + tier.Tier +
                                 " body has no right hand — weapon socket uses model root.");

            var socket = new GameObject("WeaponSocket_R");
            socket.transform.SetParent(socketParent, false);
            if (rightHand != null)
            {
                socket.transform.localRotation = CalibrateGripRotation(
                    body, animator, ThirdPersonArmPose);
                socket.transform.localPosition = GripLocalPos;
            }

            AddModelViewmodel(socket, "W3P_tf_weapon_a", CharacterPaths.WeaponA3P,
                active: true, muzzleLocal: new Vector3(0f, 0.05f, 0.8f),
                controller: weapon3p);
            AddModelViewmodel(socket, "W3P_tf_sniper_a", CharacterPaths.Sniper3P,
                active: false, muzzleLocal: new Vector3(0f, 0.05f, 1.0f));
            AddMeshViewmodel(socket, "W3P_weapon_generic", "weapon_generic",
                Vector3.zero, new Vector3(0f, 0f, 0.55f));
            AddForegripIK(animator.gameObject, animator, socket.transform,
                ThirdPersonArmPose);
            return true;
        }

        /// <summary>
        /// One body prefab holding all three armor tiers as TIER_&lt;Light|Medium|Heavy&gt;
        /// children, exactly one active. ArmorVisualController activates
        /// "TIER_" + ArmorDefinition.name at runtime, so the child names must track the
        /// asset names under Resources/Data/Armors.
        ///
        /// A tier whose robot rig will not map to a humanoid avatar falls back to the
        /// Trooper: three tier roots always exist, so the runtime swap can never dead
        /// end, and the failure is obvious in game and in the log.
        /// </summary>
        static void BuildBodyPrefab(AnimatorController ac3p,
                                    AnimatorController weapon3p, Avatar trooper)
        {
            var root = new GameObject("ThirdPersonBody");
            try
            {
                foreach (BodyTier t in BodyTiers)
                {
                    var tierRoot = new GameObject("TIER_" + t.Tier);
                    tierRoot.transform.SetParent(root.transform, false);

                    if (BuildApprovedTierUnder(tierRoot.transform, t, ac3p, weapon3p))
                    {
                        if (!Mathf.Approximately(t.VisualScale, 1f))
                            tierRoot.transform.localScale = Vector3.one * t.VisualScale;
                        tierRoot.SetActive(t.Tier == "Medium");
                        continue;
                    }

                    string ch = t.Character;
                    string fbx = t.FbxPath;
                    if (AssetDatabase.LoadAssetAtPath<GameObject>(fbx) == null &&
                        fbx != RobotPaths.Fbx(ch))
                    {
                        Debug.LogWarning("[Forge] Tier " + t.Tier + ": derived model " + fbx +
                                         " not found — using the vendor " + ch + ".");
                        fbx = RobotPaths.Fbx(ch);
                    }
                    Avatar robot = EnsureRobotImport(fbx);
                    if (robot != null)
                    {
                        // Neutral base material on purpose: team colour is applied at
                        // runtime as _PaintColor/_EmissiveColor, so baking a faction
                        // material in here would just be a second, staler source of
                        // truth. See TeamUtil.BodyPaintColor.
                        if (ch == "Trooper")
                            BuildTierUnder(tierRoot.transform, fbx, robot, ac3p, weapon3p, ch,
                                AssignTrooperBodyMaterials);
                        else
                            BuildTierUnder(tierRoot.transform, fbx, robot, ac3p, weapon3p, ch,
                                go => AssignRobotMaterials(go, ch, "Base"));
                    }
                    else
                    {
                        Debug.LogWarning("[Forge] Tier " + t.Tier + " (" + ch +
                                         ") has no humanoid avatar — falling back to the Trooper.");
                        BuildTierUnder(tierRoot.transform, TrooperPaths.CharacterFbx, trooper,
                            ac3p, weapon3p, "Trooper", AssignTrooperBodyMaterials);
                    }

                    // Uniform scale also scales WeaponSocket_R and therefore the 3P
                    // weapon. On the heavy that reads as a bigger gun in bigger hands,
                    // which is the right direction; if it ever looks wrong the fix is
                    // to counter-scale the socket rather than drop the body scale.
                    if (!Mathf.Approximately(t.VisualScale, 1f))
                        tierRoot.transform.localScale = Vector3.one * t.VisualScale;

                    // Medium is Loadout.armor's default, so it is what a fresh spawn wears.
                    tierRoot.SetActive(t.Tier == "Medium");
                }

                ArmorKitForge.Attach(root);

                SavePrefab(root, BodyPrefabPath);
            }
            finally
            {
                if (root != null) UnityEngine.Object.DestroyImmediate(root);
            }
        }

        const string ArmorShaderPath =
            "Assets/Shaders/Character/SG_TarsiegeRobotArmor.shadergraph";
        const string ArmorTextureDir = "Assets/Textures/Character/";

        static Material BrightBodyMaterial(string character)
        {
            string matPath = "Assets/Materials/Character/M_" + character + "_Body.mat";
            var existing = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            var src = AssetDatabase.LoadAssetAtPath<Material>(RobotPaths.Mat(character, "Base"));
            if (src == null) return null;

            var armorShader = AssetDatabase.LoadAssetAtPath<Shader>(ArmorShaderPath);
            if (armorShader == null)
                throw new InvalidOperationException(
                    "[Forge] Missing Tarsiege armor shader: " + ArmorShaderPath);

            var mat = existing != null ? existing : new Material(src);
            if (existing == null)
                AssetDatabase.CreateAsset(mat, matPath);

            // Keep every vendor PBR input from the source material, but use its
            // color-managed neutral-paint albedo instead of the former destructive
            // 2.6x albedo bake. Team colours remain runtime MPB parameters.
            mat.shader = armorShader;
            CopyRobotPbrInputs(src, mat);
            mat.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(
                RobotPaths.Root + "Textures/T_" + character +
                "_BaseColor_NeutralPaint.png"));
            mat.SetColor("_BaseColor", Color.white);
            mat.SetTexture("_ArmorControl", AssetDatabase.LoadAssetAtPath<Texture2D>(
                ArmorTextureDir + "T_" + character + "_ArmorControl.png"));
            mat.SetColor("_PaintColor", new Color(0.69f, 0.69f, 0.69f));
            mat.SetColor("_SecondaryPaintColor", new Color(0.42f, 0.44f, 0.45f));
            mat.SetColor("_MarkingColor", new Color(0.72f, 0.74f, 0.74f));
            mat.SetFloat("_PaintMetallic", 0.08f);
            mat.SetFloat("_PaintRoughness", 0.58f);
            mat.SetFloat("_WearAmount", 0.32f);
            mat.SetFloat("_DirtAmount", 0.26f);
            mat.SetFloat("_UseTextureForPaint", 0f);
            mat.SetFloat("_PaintTextureTiling", 1f);
            EditorUtility.SetDirty(mat);
            Forge.Ok(matPath + " (neutral PBR + two-tone armor controls)");
            return mat;
        }

        static void CopyRobotPbrInputs(Material source, Material destination)
        {
            string[] textures =
            {
                "_Normal", "_RoughMetAO", "_PaintMask", "_PaintTexture", "_Emissive"
            };
            foreach (string property in textures)
                if (source.HasProperty(property) && destination.HasProperty(property))
                    destination.SetTexture(property, source.GetTexture(property));

            if (source.HasProperty("_EmissiveStrength") &&
                destination.HasProperty("_EmissiveStrength"))
                destination.SetFloat(
                    "_EmissiveStrength", source.GetFloat("_EmissiveStrength"));
        }

static Material HunterDonorMaterial()
        {
            const string matPath = "Assets/Materials/Character/M_Hunter_Donor.mat";
            const string family =
                "Assets/Resources/Textures/Character/TeamArmor/";
            var existing = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            var src = BrightBodyMaterial("Tactical");
            if (src == null) return null;

            var mat = existing != null ? existing : new Material(src);
            if (existing == null)
                AssetDatabase.CreateAsset(mat, matPath);
            mat.CopyPropertiesFromMaterial(src);
            mat.shader = src.shader;
            mat.SetTexture("_BaseColorMap", AssetDatabase.LoadAssetAtPath<Texture2D>(
                family + "T_TacticalHunter_BaseColor_GalePaint.png"));
            mat.SetTexture("_ArmorControl", AssetDatabase.LoadAssetAtPath<Texture2D>(
                family + "T_TacticalHunter_Gale_ArmorControl.png"));
            mat.SetTexture("_Normal", AssetDatabase.LoadAssetAtPath<Texture2D>(
                family + "T_TacticalHunter_Gale_NormalGL.png"));
            mat.SetTexture("_RoughMetAO", AssetDatabase.LoadAssetAtPath<Texture2D>(
                family + "T_TacticalHunter_RoughMetAO.png"));
            mat.SetTexture("_Emissive", AssetDatabase.LoadAssetAtPath<Texture2D>(
                family + "T_TacticalHunter_Emissive.png"));
            EditorUtility.SetDirty(mat);
            Forge.Ok(matPath +
                " (Tactical UV donor re-authored in Hunter material language)");
            return mat;
        }

        static Material HunterBeltMaterial()
        {
            const string matPath = "Assets/Materials/Character/M_Hunter_Belt.mat";
            var existing = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null)
            {
                Debug.LogWarning("[Forge] URP/Lit missing for Hunter belt material.");
                return existing;
            }

            Material mat = existing != null ? existing : new Material(shader);
            if (existing == null)
                AssetDatabase.CreateAsset(mat, matPath);
            mat.shader = shader;
            mat.SetColor("_BaseColor", new Color(.055f, .075f, .085f, 1f));
            mat.SetFloat("_Metallic", .42f);
            mat.SetFloat("_Smoothness", .48f);
            EditorUtility.SetDirty(mat);
            Forge.Ok(matPath + " (Hunter seamless graphite waist belt)");
            return mat;
        }

        static Material HunterPanelMaterial()
        {
            const string matPath = "Assets/Materials/Character/M_Hunter_Panel.mat";
            const string textureRoot =
                "Assets/Resources/Textures/Character/TeamArmor/T_Hunter_Panels_";
            var existing = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null)
            {
                Debug.LogWarning("[Forge] URP/Lit missing for Hunter panel material.");
                return existing;
            }

            Material mat = existing != null ? existing : new Material(shader);
            if (existing == null)
                AssetDatabase.CreateAsset(mat, matPath);
            mat.name = "M_Hunter_Panel";
            mat.shader = shader;
            mat.SetColor("_BaseColor", Color.white);
            mat.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(
                textureRoot + "Gale_BaseColor.png"));
            mat.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>(
                textureRoot + "Gale_NormalGL.png"));
            mat.SetTexture("_MetallicGlossMap", AssetDatabase.LoadAssetAtPath<Texture2D>(
                textureRoot + "Gale_MetallicSmoothness.png"));
            mat.SetTexture("_OcclusionMap", AssetDatabase.LoadAssetAtPath<Texture2D>(
                textureRoot + "Gale_Occlusion.png"));
            mat.SetFloat("_BumpScale", 1f);
            mat.SetFloat("_OcclusionStrength", 1f);
            mat.SetFloat("_Metallic", .08f);
            mat.SetFloat("_Smoothness", .38f);
            mat.EnableKeyword("_NORMALMAP");
            mat.EnableKeyword("_METALLICSPECGLOSSMAP");
            mat.EnableKeyword("_OCCLUSIONMAP");
            EditorUtility.SetDirty(mat);
            Forge.Ok(matPath + " (Hunter authored conformal-panel PBR)");
            return mat;
        }

        static Material HunterShoulderPanelMaterial()
        {
            const string matPath =
                "Assets/Materials/Character/M_Hunter_ShoulderPanel.mat";
            const string textureRoot =
                "Assets/Resources/Textures/Character/TeamArmor/T_Hunter_Panels_";
            var existing = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null)
            {
                Debug.LogWarning(
                    "[Forge] URP/Lit missing for Hunter shoulder panel material.");
                return existing;
            }

            Material mat = existing != null ? existing : new Material(shader);
            if (existing == null)
                AssetDatabase.CreateAsset(mat, matPath);
            mat.name = "M_Hunter_ShoulderPanel";
            mat.shader = shader;
            mat.SetColor("_BaseColor", Color.white);
            mat.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(
                textureRoot + "Gale_BaseColor.png"));
            // The shoulder UVs wrap a doubly-curved shell.  Applying the planar
            // panel tangent-space normal atlas rotates light into the wrong team
            // hue, so this material uses the production mesh normals instead.
            mat.SetTexture("_BumpMap", null);
            mat.SetTexture("_MetallicGlossMap",
                AssetDatabase.LoadAssetAtPath<Texture2D>(
                    textureRoot + "Gale_MetallicSmoothness.png"));
            mat.SetTexture("_OcclusionMap", AssetDatabase.LoadAssetAtPath<Texture2D>(
                textureRoot + "Gale_Occlusion.png"));
            mat.SetFloat("_OcclusionStrength", 1f);
            mat.SetFloat("_Metallic", .08f);
            mat.SetFloat("_Smoothness", .38f);
            mat.DisableKeyword("_NORMALMAP");
            mat.EnableKeyword("_METALLICSPECGLOSSMAP");
            mat.EnableKeyword("_OCCLUSIONMAP");
            EditorUtility.SetDirty(mat);
            Forge.Ok(matPath + " (curved Hunter shoulder-panel PBR)");
            return mat;
        }

        static Material HunterSeamMaterial()
        {
            const string matPath = "Assets/Materials/Character/M_Hunter_Seam.mat";
            var existing = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null)
            {
                Debug.LogWarning("[Forge] URP/Lit missing for Hunter seam material.");
                return existing;
            }

            Material mat = existing != null ? existing : new Material(shader);
            if (existing == null)
                AssetDatabase.CreateAsset(mat, matPath);
            mat.name = "M_Hunter_Seam";
            mat.shader = shader;
            mat.SetColor("_BaseColor", new Color(.022f, .030f, .036f, 1f));
            mat.SetFloat("_Metallic", .18f);
            mat.SetFloat("_Smoothness", .27f);
            EditorUtility.SetDirty(mat);
            Forge.Ok(matPath + " (Hunter recessed flexure seams)");
            return mat;
        }

        static void AssignRobotMaterials(GameObject root, string character, string color)
        {
            Material mat = color == "Base" ? BrightBodyMaterial(character) : null;
            if (mat == null)
                mat = AssetDatabase.LoadAssetAtPath<Material>(RobotPaths.Mat(character, color));
            if (mat == null)
            {
                Debug.LogWarning("[Forge] Robot material missing: " +
                                 RobotPaths.Mat(character, color) +
                                 " — keeping the imported materials.");
                return;
            }
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    bool hunterBelt = character == "Hunter" &&
                        mats[i] != null &&
                        mats[i].name.IndexOf("HunterBelt",
                            StringComparison.OrdinalIgnoreCase) >= 0;
                    bool hunterPanel = character == "Hunter" &&
                        mats[i] != null &&
                        mats[i].name.IndexOf("HunterPanel",
                            StringComparison.OrdinalIgnoreCase) >= 0;
                    bool hunterShoulderPanel = character == "Hunter" &&
                        mats[i] != null &&
                        mats[i].name.IndexOf("HunterShoulderPanel",
                            StringComparison.OrdinalIgnoreCase) >= 0;
                    bool hunterSeam = character == "Hunter" &&
                        mats[i] != null &&
                        mats[i].name.IndexOf("HunterSeam",
                            StringComparison.OrdinalIgnoreCase) >= 0;
                    // Tactical glove/boot geometry keeps Tactical UVs. Preserve
                    // that atlas rather than sampling unrelated Hunter texels.
                    bool hunterDonor = character == "Hunter" &&
                        mats[i] != null &&
                        mats[i].name.IndexOf("HunterDonor",
                            StringComparison.OrdinalIgnoreCase) >= 0;
                    mats[i] = hunterBelt
                        ? (HunterBeltMaterial() ?? mat)
                        : hunterShoulderPanel
                        ? (HunterShoulderPanelMaterial() ?? mat)
                        : hunterPanel
                        ? (HunterPanelMaterial() ?? mat)
                        : hunterSeam
                        ? (HunterSeamMaterial() ?? mat)
                        : hunterDonor
                        ? (HunterDonorMaterial() ?? mat)
                        : mat;
                }
                r.sharedMaterials = mats;
            }
        }

        static void AddModelViewmodel(GameObject socket, string childName, string fbxPath,
                                      bool active, Vector3 muzzleLocal,
                                      AnimatorController controller = null)
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
            GameObject vm;
            if (model != null)
            {
                vm = (GameObject)PrefabUtility.InstantiatePrefab(model);
                vm.name = childName;
                vm.transform.SetParent(socket.transform, false);
                AssignMaterials(vm);
                if (controller != null)
                {
                    var animator = vm.GetComponentInChildren<Animator>();
                    if (animator == null) animator = vm.AddComponent<Animator>();
                    animator.runtimeAnimatorController = controller;
                    animator.applyRootMotion = false;
                    animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                }
            }
            else
            {
                Debug.LogWarning("[Forge] ForgeCharacter: weapon model missing: " + fbxPath);
                vm = new GameObject(childName);
                vm.transform.SetParent(socket.transform, false);
            }
            var muzzle = new GameObject("MuzzleVisual");
            muzzle.transform.SetParent(vm.transform, false);
            muzzle.transform.localPosition = muzzleLocal;
            vm.SetActive(active);
        }

        /// <summary>
        /// One renderer of a multi-part viewmodel. MeshBuilder emits a single submesh,
        /// so a multi-material weapon is a set of part meshes under a shared root.
        /// Parent names an earlier part to nest under (null = the viewmodel root), which
        /// is how the disc stripes ride along with the spinning disc.
        /// </summary>
        readonly struct VmPart
        {
            public readonly string Node, Mesh, Mat, Parent;
            public readonly Vector3 Pos, Euler;

            public VmPart(string node, string mesh, string mat, Vector3 pos = default,
                          Vector3 euler = default, string parent = null)
            {
                Node = node; Mesh = mesh; Mat = mat; Pos = pos; Euler = euler; Parent = parent;
            }
        }

        /// <summary>
        /// Multi-material viewmodel: one child renderer per part under a shared root,
        /// same activate/deactivate contract as AddMeshViewmodel (ViewmodelController
        /// toggles the root only). spinNode, if set, names the part that gets a
        /// SpinfusorDisc component.
        /// </summary>
        static void AddPartsViewmodel(GameObject socket, string childName, VmPart[] parts,
                                      Vector3 localPos, Vector3 muzzleLocal, string spinNode = null)
        {
            var vm = new GameObject(childName);
            vm.transform.SetParent(socket.transform, false);
            vm.transform.localPosition = localPos;

            var nodes = new Dictionary<string, GameObject>();
            foreach (VmPart part in parts)
            {
                var mesh = AssetDatabase.LoadAssetAtPath<Mesh>("Assets/Meshes/" + part.Mesh + ".asset");
                if (mesh == null)
                {
                    Debug.LogWarning("[Forge] ForgeCharacter: procedural mesh missing: " + part.Mesh +
                                     " (run ForgeMeshes first) — part skipped.");
                    continue;
                }

                Transform parent = vm.transform;
                if (part.Parent != null && nodes.TryGetValue(part.Parent, out GameObject p))
                    parent = p.transform;

                var go = new GameObject(part.Node);
                go.transform.SetParent(parent, false);
                go.transform.localPosition = part.Pos;
                go.transform.localEulerAngles = part.Euler;
                go.AddComponent<MeshFilter>().sharedMesh = mesh;

                var mat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/" + part.Mat + ".mat");
                var mr = go.AddComponent<MeshRenderer>();
                if (mat != null) mr.sharedMaterial = mat;
                else Debug.LogWarning("[Forge] ForgeCharacter: material missing: " + part.Mat);

                if (part.Node == spinNode) go.AddComponent<SpinfusorDisc>();
                nodes[part.Node] = go;
            }

            var muzzleGo = new GameObject("MuzzleVisual");
            muzzleGo.transform.SetParent(vm.transform, false);
            muzzleGo.transform.localPosition = muzzleLocal;
            vm.SetActive(false);
        }

        /// <summary>
        /// Embeds the canonical Blender-authored Spinfusor under a hand socket.
        /// The visual prefab owns its LODs, material split, loaded-disc pivot and
        /// muzzle marker; CharacterForge only preserves the VM_/W3P_ naming contract.
        /// </summary>
        static void AddCanonicalSpinfusor(GameObject socket, string childName,
                                          SpinfusorVisualForge.Variant variant)
        {
            try
            {
                GameObject vm = SpinfusorVisualForge.Instantiate(variant, childName);
                vm.transform.SetParent(socket.transform, false);
                vm.transform.localPosition = Vector3.zero;
                vm.transform.localRotation = Quaternion.identity;
                vm.SetActive(false);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Forge] ForgeCharacter: canonical Spinfusor unavailable (" +
                                 e.Message + "); using legacy procedural fallback.");
                AddPartsViewmodel(socket, childName, SpinfusorParts(), Vector3.zero,
                    new Vector3(0f, 0.06f, 0.64f), spinNode: "Disc");
            }
        }

        /// <summary>The Spinfusor's part list — shared by the 1P and 3P sockets.</summary>
        static VmPart[] SpinfusorParts() => new[]
        {
            new VmPart("Body", "weapon_spinfusor", "M_BE_Body"),
            new VmPart("Armor", "weapon_spinfusor_red", "M_BE_Red"),
            new VmPart("Steel", "weapon_spinfusor_steel", "M_BE_Steel"),
            new VmPart("Glow", "weapon_spinfusor_glow", "M_BE_Glow"),
            new VmPart("Screen", "weapon_spinfusor_screen", "M_BE_Screen"),
            new VmPart("Disc", "weapon_spinfusor_disc", "M_BE_Red",
                       MeshForge.SpinfusorDiscPos, MeshForge.SpinfusorDiscEuler),
            new VmPart("DiscStripes", "weapon_spinfusor_disc_stripes", "M_BE_Steel",
                       parent: "Disc"),
        };

        static void AddMeshViewmodel(GameObject socket, string childName, string meshName,
                                     Vector3 localPos, Vector3 muzzleLocal)
        {
            var vm = new GameObject(childName);
            vm.transform.SetParent(socket.transform, false);
            vm.transform.localPosition = localPos;

            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>("Assets/Meshes/" + meshName + ".asset");
            var mat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/M_Dark.mat");
            if (mesh != null)
            {
                vm.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = vm.AddComponent<MeshRenderer>();
                if (mat != null) mr.sharedMaterial = mat;
            }
            else
            {
                Debug.LogWarning("[Forge] ForgeCharacter: procedural mesh missing: " + meshName +
                                 " (run ForgeMeshes first) — empty viewmodel node kept.");
            }

            var muzzle = new GameObject("MuzzleVisual");
            muzzle.transform.SetParent(vm.transform, false);
            muzzle.transform.localPosition = muzzleLocal;
            vm.SetActive(false);
        }

        static Transform FindDeep(Transform t, string childName)
        {
            if (t.name == childName) return t;
            for (int i = 0; i < t.childCount; i++)
            {
                Transform found = FindDeep(t.GetChild(i), childName);
                if (found != null) return found;
            }
            return null;
        }

        static void SavePrefab(GameObject root, string assetPath)
        {
            string dir = Path.GetDirectoryName(assetPath)?.Replace('\\', '/');
            Forge.EnsureFolder(dir);
            // Save in place so Unity preserves the prefab GUID and all nested references.
            PrefabUtility.SaveAsPrefabAsset(root, assetPath);
            Forge.Ok(assetPath);
        }
    }
}
