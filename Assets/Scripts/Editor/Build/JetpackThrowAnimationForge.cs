using System;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    internal static class JetpackThrowAnimationForge
    {
        const string SourcePath = "Assets/ThirdParty/FPSSample/Anim/TP/Clips/Locomotion--Grenade.anim.fbx";
        const string ClipPath = "Assets/Animations/JetpackThrow.anim";
        const string MaskPath = "Assets/Animations/Mask_JetpackThrow.mask";
        const string Controller3PPath = "Assets/Animations/AC_Terraformer_3P.controller";
        const string Controller1PPath = "Assets/Animations/AC_Terraformer_1P.controller";
        const string PlayerPrefabPath = "Assets/Resources/Prefabs/Player/Player.prefab";
        const string LayerName = "Jetpack Action";
        const int SampleRate = 60;

        [MenuItem("Let Gravity Wait/Frame Flight/Forge Character Throw Animation")]
        internal static void Run()
        {
            AnimationClip source = AssetDatabase.LoadAllAssetsAtPath(SourcePath)
                .OfType<AnimationClip>()
                .FirstOrDefault(c => !c.name.StartsWith("__preview__", StringComparison.Ordinal));
            if (source == null)
                throw new InvalidOperationException("Missing humanoid source clip: " + SourcePath);

            AnimationClip clip = BuildClip(source);
            AvatarMask mask = BuildMask();
            PatchController(Controller3PPath, clip, mask);
            PatchController(Controller1PPath, clip, mask);
            PatchPlayerPrefab();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[JetpackThrow] Authored clip, body/arms mask, Animator layers, and Player binding.");
        }

static AnimationClip BuildClip(AnimationClip source)
        {
            if (AssetDatabase.LoadAssetAtPath<AnimationClip>(ClipPath) != null)
                AssetDatabase.DeleteAsset(ClipPath);

            var clip = new AnimationClip
            {
                name = "JetpackThrow",
                frameRate = SampleRate,
                wrapMode = WrapMode.Clamp,
                legacy = false
            };
            float duration = JetpackThrowAction.AuthoredDuration;

            foreach (EditorCurveBinding binding in AnimationUtility.GetCurveBindings(source))
            {
                AnimationCurve sourceCurve = AnimationUtility.GetEditorCurve(source, binding);
                if (sourceCurve == null) continue;
                AnimationUtility.SetEditorCurve(
                    clip, binding,
                    ResampleCurve(sourceCurve, source.length, duration, binding.propertyName));
            }

            foreach (EditorCurveBinding binding in
                     AnimationUtility.GetObjectReferenceCurveBindings(source))
            {
                ObjectReferenceKeyframe[] keys =
                    AnimationUtility.GetObjectReferenceCurve(source, binding);
                if (keys == null) continue;
                for (int i = 0; i < keys.Length; i++)
                {
                    float n = source.length > 0f ? keys[i].time / source.length : 0f;
                    keys[i].time = NewTimeForSourceNormalized(n) * duration;
                }
                AnimationUtility.SetObjectReferenceCurve(clip, binding, keys);
            }

            var settings = AnimationUtility.GetAnimationClipSettings(clip);
            settings.loopTime = false;
            settings.loopBlend = false;
            settings.keepOriginalPositionY = true;
            settings.keepOriginalPositionXZ = true;
            settings.keepOriginalOrientation = true;
            settings.stopTime = duration;
            AnimationUtility.SetAnimationClipSettings(clip, settings);
            clip.EnsureQuaternionContinuity();
            AssetDatabase.CreateAsset(clip, ClipPath);
            EditorUtility.SetDirty(clip);
            AssetDatabase.SaveAssetIfDirty(clip);
            return clip;
        }

        static AnimationCurve ResampleCurve(
            AnimationCurve source, float sourceLength, float duration, string property)
        {
            int frames = Mathf.CeilToInt(duration * SampleRate);
            var keys = new Keyframe[frames + 1];
            for (int frame = 0; frame <= frames; frame++)
            {
                float n = frame / (float)frames;
                float sourceN = SourceNormalizedForNewTime(n);
                float value = source.Evaluate(sourceN * sourceLength);
                keys[frame] = new Keyframe(
                    n * duration, value + MuscleOffset(property, n));
            }

            var curve = new AnimationCurve(keys)
            {
                preWrapMode = WrapMode.Clamp,
                postWrapMode = WrapMode.Clamp
            };
            for (int i = 0; i < curve.length; i++) curve.SmoothTangents(i, 0f);
            return curve;
        }

        static float SourceNormalizedForNewTime(float n)
        {
            if (n <= 0.16f) return 0f;
            if (n <= 0.72f)
                return Mathf.Lerp(0f, 0.90f, Smooth01((n - 0.16f) / 0.56f));
            return Mathf.Lerp(0.90f, 1f, Smooth01((n - 0.72f) / 0.28f));
        }

        static float NewTimeForSourceNormalized(float n)
        {
            if (n <= 0f) return 0f;
            if (n <= 0.90f)
                return 0.16f + 0.56f * Mathf.InverseLerp(0f, 0.90f, n);
            return 0.72f + 0.28f * Mathf.InverseLerp(0.90f, 1f, n);
        }

        static float MuscleOffset(string property, float n)
        {
            float reach = Pulse(n, 0.22f, 0.20f);
            float pull = Pulse(n, 0.39f, 0.16f);
            float slam = Pulse(n, 0.57f, 0.20f);
            float recoil = Pulse(n, 0.73f, 0.14f);

            switch (property)
            {
                case "Spine Front-Back": return reach * -0.12f + slam * 0.25f + recoil * -0.08f;
                case "Spine Twist Left-Right": return reach * -0.24f + pull * 0.12f + slam * 0.20f;
                case "Chest Front-Back": return reach * -0.16f + slam * 0.34f + recoil * -0.12f;
                case "Chest Twist Left-Right": return reach * -0.28f + pull * 0.16f + slam * 0.24f;
                case "UpperChest Front-Back": return reach * -0.22f + slam * 0.42f + recoil * -0.15f;
                case "UpperChest Twist Left-Right": return reach * -0.34f + pull * 0.20f + slam * 0.28f;

                case "Left Shoulder Down-Up": return reach * 0.25f - slam * 0.12f;
                case "Left Shoulder Front-Back": return reach * 0.55f - slam * 0.30f;
                case "Left Arm Down-Up": return reach * 0.42f + pull * 0.16f - slam * 0.52f;
                case "Left Arm Front-Back": return reach * 0.72f - pull * 0.28f - slam * 0.62f;
                case "Left Arm Twist In-Out": return reach * -0.32f + slam * 0.34f;
                case "Left Forearm Stretch": return reach * -0.30f + pull * 0.30f + slam * 0.52f;
                case "Left Forearm Twist In-Out": return reach * -0.24f + slam * 0.22f;
                case "Left Hand Down-Up": return reach * 0.18f - slam * 0.22f;
                case "Left Hand In-Out": return reach * -0.20f + slam * 0.18f;

                case "Right Shoulder Down-Up": return reach * 0.28f - slam * 0.16f;
                case "Right Shoulder Front-Back": return reach * -0.48f + slam * 0.24f;
                case "Right Arm Down-Up": return reach * 0.76f + pull * 0.20f - slam * 0.64f;
                case "Right Arm Front-Back": return reach * 0.82f - pull * 0.32f - slam * 0.72f;
                case "Right Arm Twist In-Out": return reach * -0.48f + pull * 0.18f + slam * 0.42f;
                case "Right Forearm Stretch": return reach * -0.20f + pull * 0.40f + slam * 0.66f;
                case "Right Forearm Twist In-Out": return reach * -0.28f + slam * 0.30f;
                case "Right Hand Down-Up": return reach * 0.24f - slam * 0.28f;
                case "Right Hand In-Out": return reach * -0.26f + slam * 0.22f;
            }
            return 0f;
        }

        static float Pulse(float n, float center, float halfWidth)
        {
            float t = 1f - Mathf.Clamp01(Mathf.Abs(n - center) / halfWidth);
            return Smooth01(t);
        }

        static float Smooth01(float t)
        {
            t = Mathf.Clamp01(t);
            return t * t * (3f - 2f * t);
        }

        static AvatarMask BuildMask()
        {
            if (AssetDatabase.LoadAssetAtPath<AvatarMask>(MaskPath) != null)
                AssetDatabase.DeleteAsset(MaskPath);
            var mask = new AvatarMask { name = "Mask_JetpackThrow" };
            for (AvatarMaskBodyPart part = AvatarMaskBodyPart.Root;
                 part < AvatarMaskBodyPart.LastBodyPart; part++)
                mask.SetHumanoidBodyPartActive(part, false);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.Body, true);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.Head, true);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.LeftArm, true);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.RightArm, true);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.LeftFingers, true);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.RightFingers, true);
            AssetDatabase.CreateAsset(mask, MaskPath);
            return mask;
        }

        static void PatchController(string path, AnimationClip clip, AvatarMask mask)
        {
            AnimatorController controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(path);
            if (controller == null)
                throw new InvalidOperationException("Missing AnimatorController: " + path);
            if (!controller.parameters.Any(p => p.name == JetpackThrowAction.TriggerName))
                controller.AddParameter(
                    JetpackThrowAction.TriggerName,
                    AnimatorControllerParameterType.Trigger);

            for (int i = controller.layers.Length - 1; i >= 0; i--)
                if (controller.layers[i].name == LayerName) controller.RemoveLayer(i);

            controller.AddLayer(LayerName);
            AnimatorControllerLayer[] layers = controller.layers;
            int index = layers.Length - 1;
            layers[index].avatarMask = mask;
            layers[index].defaultWeight = 1f;
            layers[index].blendingMode = AnimatorLayerBlendingMode.Override;
            layers[index].iKPass = true;
            controller.layers = layers;

            AnimatorStateMachine sm = controller.layers[index].stateMachine;
            AnimatorState empty = sm.AddState("Empty");
            empty.writeDefaultValues = false;
            sm.defaultState = empty;

            AnimatorState action = sm.AddState(JetpackThrowAction.TriggerName);
            action.motion = clip;
            action.speed = 1f;
            action.writeDefaultValues = false;

            AnimatorStateTransition enter = sm.AddAnyStateTransition(action);
            enter.hasExitTime = false;
            enter.duration = 0.035f;
            enter.canTransitionToSelf = false;
            enter.AddCondition(
                AnimatorConditionMode.If, 0f, JetpackThrowAction.TriggerName);

            AnimatorStateTransition exit = action.AddTransition(empty);
            exit.hasExitTime = true;
            exit.exitTime = 0.92f;
            exit.duration = 0.08f;
            exit.canTransitionToSelf = false;
            EditorUtility.SetDirty(controller);
        }

        static void PatchPlayerPrefab()
        {
            GameObject root = PrefabUtility.LoadPrefabContents(PlayerPrefabPath);
            try
            {
                if (root.GetComponent<JetpackThrowAction>() == null)
                    root.AddComponent<JetpackThrowAction>();
                PrefabUtility.SaveAsPrefabAsset(root, PlayerPrefabPath);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }
    }
}