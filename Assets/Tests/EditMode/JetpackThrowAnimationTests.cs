using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace Tarsiege.Tests
{
    public sealed class JetpackThrowAnimationTests
    {
        const string ClipPath = "Assets/Animations/JetpackThrow.anim";
        const string MaskPath = "Assets/Animations/Mask_JetpackThrow.mask";
        const string Controller3PPath = "Assets/Animations/AC_Terraformer_3P.controller";
        const string Controller1PPath = "Assets/Animations/AC_Terraformer_1P.controller";

        [Test]
        public void ThrowClipIsFastDenseAndNonLooping()
        {
            AnimationClip clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(ClipPath);
            Assert.IsNotNull(clip);
            Assert.That(clip.length, Is.EqualTo(JetpackThrowAction.AuthoredDuration).Within(0.001f));
            Assert.IsFalse(clip.isLooping);
            Assert.That(AnimationUtility.GetCurveBindings(clip).Length, Is.GreaterThanOrEqualTo(120));
        }

        [Test]
        public void ThrowMaskPreservesEveryMovementBase()
        {
            AvatarMask mask = AssetDatabase.LoadAssetAtPath<AvatarMask>(MaskPath);
            Assert.IsNotNull(mask);
            Assert.IsFalse(mask.GetHumanoidBodyPartActive(AvatarMaskBodyPart.Root));
            Assert.IsFalse(mask.GetHumanoidBodyPartActive(AvatarMaskBodyPart.LeftLeg));
            Assert.IsFalse(mask.GetHumanoidBodyPartActive(AvatarMaskBodyPart.RightLeg));
            Assert.IsTrue(mask.GetHumanoidBodyPartActive(AvatarMaskBodyPart.Body));
            Assert.IsTrue(mask.GetHumanoidBodyPartActive(AvatarMaskBodyPart.LeftArm));
            Assert.IsTrue(mask.GetHumanoidBodyPartActive(AvatarMaskBodyPart.RightArm));

            AnimatorController controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(Controller3PPath);
            string[] baseStates = controller.layers[0].stateMachine.states
                .Select(child => child.state.name).ToArray();
            CollectionAssert.IsSubsetOf(
                new[] { "Locomotion", "InAir", "Ski" }, baseStates,
                "Stationary/running, airborne jetpack/dive, and ski bases must remain available.");
        }

        [TestCase(Controller3PPath)]
        [TestCase(Controller1PPath)]
        public void ThrowLayerIsTopmostTriggeredOverrideWithIk(string path)
        {
            AnimatorController controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(path);
            Assert.IsNotNull(controller);
            Assert.IsTrue(controller.parameters.Any(parameter =>
                parameter.name == JetpackThrowAction.TriggerName &&
                parameter.type == AnimatorControllerParameterType.Trigger));

            AnimatorControllerLayer layer = controller.layers.Last();
            Assert.AreEqual("Jetpack Action", layer.name);
            Assert.AreEqual(AnimatorLayerBlendingMode.Override, layer.blendingMode);
            Assert.AreEqual(1f, layer.defaultWeight);
            Assert.IsTrue(layer.iKPass);
            Assert.AreSame(AssetDatabase.LoadAssetAtPath<AvatarMask>(MaskPath), layer.avatarMask);
            Assert.IsTrue(layer.stateMachine.states.Any(child =>
                child.state.name == "JetpackThrow" &&
                child.state.motion == AssetDatabase.LoadAssetAtPath<AnimationClip>(ClipPath)));
        }

        [Test]
        public void PlayerPrefabOwnsThrowCoordinator()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/Resources/Prefabs/Player/Player.prefab");
            Assert.IsNotNull(prefab);
            Assert.IsNotNull(prefab.GetComponent<JetpackThrowAction>());
            Assert.IsNotNull(prefab.GetComponent<JetpackVisualController>());
        }
    }
}
