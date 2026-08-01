using System.IO;
using UnityEditor;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Import rules for the character content.
    ///
    /// Assets/ThirdParty/SciFiTrooper/ (the model the player actually wears):
    ///  - SK_SciFiTrooperManV3.fbx -> Humanoid, CreateFromThisModel, readable
    ///    (ArmsMeshForge slices the arms out of the skinned meshes for the 1P rig).
    ///
    /// Assets/ThirdParty/FPSSample/ (kept purely as the animation + weapon source,
    /// laid out by CharacterFetch):
    ///  - Models/Terraformer/Terraformer_A.fbx  -> Humanoid, CreateFromThisModel.
    ///    Its avatar is the retarget SOURCE for every clip; the model itself is no
    ///    longer rendered.
    ///  - Anim/TP/Clips/*.fbx and Anim/FP/Clips/*.fbx -> Humanoid, CopyFromOther
    ///    (avatar of Terraformer_A). Both clip sets are authored on the same
    ///    Terraformer skeleton, so both retarget onto the Trooper avatar; the FP
    ///    set used to be Generic back when the 1P rig was the Terraformer's own
    ///    arms FBX. If the avatar is not imported yet the setting is left for
    ///    CharacterForge's re-import pass (order-safe).
    ///  - Models/Terraformer/*--FirstPerson.fbx and Models/Weapons/*.fbx -> Generic.
    /// Loop flags for Idle/Run/Sprint/InAir clips are configured here when take info
    /// is available and re-verified by CharacterForge.
    /// Embedded materials are kept (ImportStandard, no extraction) so CharacterForge
    /// can map material slots by name onto rebuilt HDRP/Lit materials.
    /// </summary>
    public class TarsiegeCharacterPostprocessor : AssetPostprocessor
    {
        void OnPreprocessModel()
        {
            string path = assetPath.Replace('\\', '/');
            if (path.StartsWith(TrooperPaths.Root))
            {
                PreprocessTrooper(path);
                return;
            }
            if (!path.StartsWith(CharacterPaths.Root)) return;

            var importer = (ModelImporter)assetImporter;
            importer.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
            importer.materialLocation = ModelImporterMaterialLocation.InPrefab;
            importer.isReadable = false;

            if (path == CharacterPaths.CharacterFbx)
            {
                importer.animationType = ModelImporterAnimationType.Human;
                importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            }
            else if (path.StartsWith(CharacterPaths.TpClipDir) ||
                     path.StartsWith(CharacterPaths.FpClipDir))
            {
                if (IsWeaponCompanion(path))
                {
                    // FPSSample authors the character/arms and the gun as two
                    // synchronized FBXs. The *_Weapon files target the generic
                    // Terraformer_Weapon_A transform hierarchy, not a humanoid.
                    importer.animationType = ModelImporterAnimationType.Generic;
                    importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
                    importer.importAnimation = true;
                    ApplyGenericClipFlags(importer, path);
                }
                else
                {
                    importer.animationType = ModelImporterAnimationType.Human;
                    var avatar = LoadCharacterAvatar();
                    if (avatar != null)
                    {
                        importer.avatarSetup = ModelImporterAvatarSetup.CopyFromOther;
                        importer.sourceAvatar = avatar;
                    }
                    // else: main model not imported yet — CharacterForge re-import fixes it.
                    ApplyClipFlags(importer, path);
                }
            }
            else
            {
                // Terraformer 1P arms rig, menu/basic models, weapon models: Generic.
                importer.animationType = ModelImporterAnimationType.Generic;
            }
        }

        /// <summary>
        /// The Trooper FBX: humanoid so the FPSSample clips retarget onto it, and
        /// readable so ArmsMeshForge can slice arm-only meshes off its skinned
        /// meshes. No scale factor — the rig already lands at Terraformer stature
        /// (see TrooperPaths).
        /// </summary>
        void PreprocessTrooper(string path)
        {
            var importer = (ModelImporter)assetImporter;
            importer.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
            importer.materialLocation = ModelImporterMaterialLocation.InPrefab;

            if (path != TrooperPaths.CharacterFbx)
            {
                importer.animationType = ModelImporterAnimationType.Generic;
                importer.isReadable = false;
                return;
            }

            importer.isReadable = true;
            importer.animationType = ModelImporterAnimationType.Human;
            importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            importer.importAnimation = false;   // the FBX ships no clips
            importer.optimizeGameObjects = false; // bones stay as transforms (sockets/IK)
        }

        internal static Avatar LoadTrooperAvatar()
        {
            foreach (Object o in AssetDatabase.LoadAllAssetsAtPath(TrooperPaths.CharacterFbx))
                if (o is Avatar a && a.isValid)
                    return a;
            return null;
        }

        internal static Avatar LoadCharacterAvatar()
        {
            foreach (Object o in AssetDatabase.LoadAllAssetsAtPath(CharacterPaths.CharacterFbx))
                if (o is Avatar a && a.isValid)
                    return a;
            return null;
        }

        /// <summary>
        /// Per-clip settings: loop flags for cycles, and root-transform baking for
        /// every clip. Uses default take info when available; a no-op on the very
        /// first import pass (no takes yet) — CharacterForge.ReimportPass re-applies
        /// it deterministically.
        ///
        /// ROOT BAKING is the important one, and it is not cosmetic. Left off, Unity
        /// EXTRACTS a clip's root transform as root motion instead of baking it into
        /// the pose. Both of our animators run applyRootMotion = false — position is
        /// PlayerMotor's job — so that extracted motion is thrown away every frame.
        /// The FPSSample first-person clips do not survive that: they deliberately
        /// translate the whole skeleton (Idle keys Hips at -0.57 m and pushes the head
        /// ~0.28 m forward) so the character's eyes land on the rig origin, which is
        /// where the camera sits. Discard it and the arms render behind the lens — all
        /// renderers enabled, nothing on screen.
        ///
        /// Worse, it is invisible to any editor-side check: AnimationMode.
        /// SampleAnimationClip APPLIES the root transform, so a pose sampled in the
        /// editor does not match the pose the game renders. Anything calibrated
        /// against a sampled pose — the 1P eye alignment, the weapon grip rotation —
        /// silently calibrates against a pose that never ships. Baking makes the
        /// authored pose, the sampled pose and the runtime pose the same thing.
        ///
        /// POSITION and ORIENTATION need OPPOSITE reference frames, and conflating them
        /// is what put the 3P body 75 deg off. Position is measured "Based Upon:
        /// Original" (keepOriginalPosition*) precisely so the authored translation above
        /// survives. Rotation must NOT be: the FPSSample TP clips carry an authored
        /// RootQ of roughly (yaw +75, pitch +29, roll +27), so measuring rotation from
        /// Original bakes that whole rotation into the pose permanently. The body then
        /// stands turned to its right, hunched face-down, no matter where the root or
        /// the camera point — which reads in game as "the model faces the wrong way and
        /// spins with the mouse instead of the camera orbiting it", and as Heavy
        /// "looking down" (Heavy's bind pose already leans 22 deg, so it lands worst).
        /// Rotation is therefore measured from Body Orientation
        /// (keepOriginalOrientation = false), which normalises the pose upright and
        /// facing +Z and leaves facing entirely to PlayerAvatar's yaw on the root.
        ///
        /// ...but only for the TP clips. The FP set stays on Original deliberately. The
        /// 1P rig is not a character in the world, it is a viewmodel whose torso is never
        /// rendered, and its placement is CALIBRATED against the baked pose:
        /// CharacterForge does `arms.localPosition -= headPos` with headPos read from a
        /// sampled Idle, so the arms' authored orientation is baked into a number that
        /// is already committed to the arms prefab. Measured as it stands, the 1P arms
        /// land 0.47 m in front of the eye and read correctly. Flipping FP to Body
        /// Orientation would move the head reference and invalidate that offset, so it
        /// needs the flip and a CharacterForge re-run (batchmode) landing together —
        /// not a lone import-flag change. Split by clip dir so the code states which set
        /// is on which reference instead of leaving the next FP reimport to discover it.
        /// </summary>
        internal static bool ApplyClipFlags(ModelImporter importer, string path)
        {
            // The 3P body is posed in the world and must face where the root faces; the
            // 1P viewmodel is placed against a calibrated offset. See the summary.
            bool bakeRotationFromBodyOrientation = path.StartsWith(CharacterPaths.TpClipDir);

            ModelImporterClipAnimation[] clips = importer.clipAnimations;
            if (clips == null || clips.Length == 0) clips = importer.defaultClipAnimations;
            if (clips == null || clips.Length == 0) return false;

            bool shouldLoop = ShouldLoop(Path.GetFileNameWithoutExtension(path));
            bool changed = false;

            foreach (var clip in clips)
            {
                if (shouldLoop && !clip.loopTime) { clip.loopTime = true; changed = true; }

                // "Bake Into Pose" for position and rotation.
                if (!clip.lockRootPositionXZ) { clip.lockRootPositionXZ = true; changed = true; }
                if (!clip.lockRootHeightY) { clip.lockRootHeightY = true; changed = true; }
                if (!clip.lockRootRotation) { clip.lockRootRotation = true; changed = true; }

                // POSITION: "Based Upon: Original" — keeps the authored translation the
                // animator was built around instead of re-centring it.
                if (!clip.keepOriginalPositionXZ) { clip.keepOriginalPositionXZ = true; changed = true; }
                if (!clip.keepOriginalPositionY) { clip.keepOriginalPositionY = true; changed = true; }

                // ROTATION: TP -> "Based Upon: Body Orientation", cancelling the source
                // clip's authored root rotation so the pose is upright and faces +Z
                // (Original here is what turned the 3P body 75 deg right). FP -> Original.
                if (clip.keepOriginalOrientation == bakeRotationFromBodyOrientation)
                {
                    clip.keepOriginalOrientation = !bakeRotationFromBodyOrientation;
                    changed = true;
                }
            }

            if (changed) importer.clipAnimations = clips;
            return changed;
        }

        internal static bool ShouldLoop(string fileName)
        {
            string f = fileName.ToLowerInvariant();
            if (f.Contains("land") || f.Contains("standtojump") || f.Contains("hardland") ||
                f.Contains("sprint_to_run") || f.Contains("start_run_stop"))
                return false;
            return f.Contains("idle") || f.Contains("run") || f.Contains("sprint") ||
                   f.Contains("inair") || f.Contains("banking");
        }

        internal static bool IsWeaponCompanion(string path)
        {
            string file = Path.GetFileNameWithoutExtension(path);
            return file.EndsWith("_Weapon.anim", System.StringComparison.OrdinalIgnoreCase) ||
                   file.EndsWith("--Grenade_Goo.anim", System.StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Generic weapon clips do not use humanoid root-motion baking, but their
        /// cycle flags must mirror the paired character clip.
        /// </summary>
        internal static bool ApplyGenericClipFlags(ModelImporter importer, string path)
        {
            ModelImporterClipAnimation[] clips = importer.clipAnimations;
            if (clips == null || clips.Length == 0) clips = importer.defaultClipAnimations;
            if (clips == null || clips.Length == 0) return false;

            bool shouldLoop = ShouldLoop(Path.GetFileNameWithoutExtension(path));
            bool changed = false;
            foreach (var clip in clips)
            {
                if (clip.loopTime == shouldLoop) continue;
                clip.loopTime = shouldLoop;
                changed = true;
            }
            if (changed) importer.clipAnimations = clips;
            return changed;
        }
    }
}
