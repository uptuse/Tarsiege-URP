using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace Tarsiege.Tests
{
    public class ProjectGunPresentationTests
    {
        const string ArmsPath =
            "Assets/Resources/Prefabs/Character/TerraformerArms_1P.prefab";
        const string BodyPath =
            "Assets/Resources/Prefabs/Character/TerraformerBody_3P.prefab";

        static readonly string[] Ids =
        {
            "gun_spinfusor", "gun_grenade", "gun_plasma", "gun_laser",
            "gun_mortar", "gun_chaingun", "gun_blaster"
        };

        static readonly Dictionary<string, float> Lengths = new Dictionary<string, float>
        {
            { "gun_spinfusor", .85f }, { "gun_grenade", .90f },
            { "gun_plasma", .75f }, { "gun_laser", 1.05f },
            { "gun_mortar", 1.00f }, { "gun_chaingun", 1.00f },
            { "gun_blaster", .55f },
        };

        static readonly Dictionary<string, Vector3> Anchors =
            new Dictionary<string, Vector3>
        {
            { "gun_spinfusor", new Vector3(.147f, -.171f, .120f) },
            { "gun_grenade", new Vector3(.167f, -.216f, .150f) },
            { "gun_plasma", new Vector3(.154f, -.177f, .060f) },
            // Laser: reviewer fine-tune pass. Mortar: reviewer called it the framing
            // outlier ("comes too far out") — anchor offset scaled to 70%.
            { "gun_laser", new Vector3(.123f, -.138f, .145f) },
            { "gun_mortar", new Vector3(.137f, -.187f, .004f) },
            { "gun_chaingun", new Vector3(.141f, -.185f, .080f) },
            { "gun_blaster", new Vector3(.208f, -.196f, .140f) },
        };

        static readonly Dictionary<string, float> Pitches = new Dictionary<string, float>
        {
            { "gun_spinfusor", -18f }, { "gun_grenade", -15.5f },
            { "gun_plasma", -23f }, { "gun_laser", -17f },
            { "gun_mortar", -16.5f }, { "gun_chaingun", -17.5f },
            { "gun_blaster", -18f },
        };

        [Test]
        public void EveryTier_HasExactlyOneNodeAndCompleteAnchorContract()
        {
            ValidatePrefab(ArmsPath, "ViewmodelSocket", "VM_", false);
            ValidatePrefab(BodyPath, "WeaponSocket_R", "W3P_", true);
        }

        [Test]
        public void FirstPersonPrefab_HasThreeIndependentHumanoidRigsAndIkTargets()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(ArmsPath);
            Assert.IsNotNull(prefab);
            Transform[] tiers = DirectTiers(prefab.transform).ToArray();
            Assert.AreEqual(3, tiers.Length);
            Assert.AreEqual(1, tiers.Count(t => t.gameObject.activeSelf));
            var sharedRecipes = new Dictionary<string, FirstPersonWeaponRecipe>();
            foreach (Transform tier in tiers)
            {
                Animator animator = tier.GetComponentInChildren<Animator>(true);
                Assert.IsNotNull(animator, tier.name + " animator");
                Assert.IsNotNull(animator.avatar, tier.name + " avatar");
                Assert.IsTrue(animator.avatar.isHuman, tier.name + " must be humanoid");
                var armPose = animator.GetComponent<FirstPersonArmPresentation>();
                Assert.IsNotNull(armPose, tier.name + " reviewer arm-pose driver");
                Assert.Less(Vector3.Distance(armPose.anchorPosition,
                    new Vector3(.1620f, -.0700f, .1000f)), 1e-5f, tier.name);
                Assert.IsTrue(armPose.weaponOnlyPhase,
                    tier.name + " conservative single-weapon hand-pass mode");
                Assert.IsFalse(armPose.enableFingerCurl,
                    tier.name + " finger posing remains deferred");
                Assert.Less(Quaternion.Angle(armPose.anchorRotation,
                    new Quaternion(-.03489418f, -.01744177f, .00060908f, .99923861f)),
                    .001f, tier.name + " mirrored THREE.XYZ rotation");
                Transform socket = FindDeep(tier, "ViewmodelSocket");
                Transform motionProxy = FindDeep(tier, "ViewmodelMotionProxy");
                Assert.IsNotNull(socket, tier.name + " socket");
                Assert.IsNotNull(motionProxy, tier.name + " authored motion proxy");
                Assert.IsFalse(socket.IsChildOf(motionProxy),
                    tier.name + " socket must be independent of animated hand proxy");
                Assert.IsFalse(socket.IsChildOf(
                    animator.GetBoneTransform(HumanBodyBones.RightHand)),
                    tier.name + " socket must not create an IK feedback loop");
                Assert.IsNotNull(socket.Find("LeftHandIKTarget"), tier.name + " IK target");
                Assert.IsNull(socket.Find("Foregrip"), tier.name + " legacy foregrip");
                foreach (Transform node in socket)
                {
                    WeaponPresentation presentation =
                        node.GetComponent<WeaponPresentation>();
                    if (presentation == null || !node.name.StartsWith("VM_")) continue;
                    Assert.IsNotNull(presentation.firstPersonRecipe,
                        tier.name + " / " + node.name + " recipe");
                    FirstPersonWeaponRecipe expected;
                    if (!sharedRecipes.TryGetValue(node.name, out expected))
                        sharedRecipes[node.name] = presentation.firstPersonRecipe;
                    else Assert.AreSame(expected, presentation.firstPersonRecipe,
                        node.name + " must share one recipe across every armor tier");
                }
            }
            Assert.AreEqual(10, sharedRecipes.Count);
        }

        [Test]
        public void WeaponDefinitions_UseAllSevenLockedIds()
        {
            var ids = Resources.LoadAll<WeaponDefinition>(TarsiegePaths.WeaponDir)
                .Select(def => def.viewmodelId).ToArray();
            foreach (string id in Ids)
                CollectionAssert.Contains(ids, id);
        }

        static void ValidatePrefab(string path, string socketName, string prefix,
                                   bool validateWorldLength)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            Assert.IsNotNull(prefab, path);
            GameObject instance = Object.Instantiate(prefab);
            try
            {
                Transform[] tiers = DirectTiers(instance.transform).ToArray();
                Assert.AreEqual(3, tiers.Length, path);
                foreach (Transform tier in tiers)
                {
                    tier.gameObject.SetActive(true);
                    Transform socket = FindDeep(tier, socketName);
                    Assert.IsNotNull(socket, tier.name + " / " + socketName);
                    Assert.IsNotNull(socket.Find("LeftHandIKTarget"), tier.name);
                    Assert.IsNull(socket.Find(prefix + "gun_sniper"), tier.name);
                    Assert.IsNull(socket.Find(prefix + "weapon_spinfusor"), tier.name);
                    Assert.IsNull(socket.Find(prefix + "weapon_spinfusor_be"), tier.name);

                    foreach (string id in Ids)
                    {
                        Transform[] matches = socket.Cast<Transform>()
                            .Where(t => t.name == prefix + id).ToArray();
                        Assert.AreEqual(1, matches.Length, tier.name + " / " + id);
                        Transform node = matches[0];
                        node.gameObject.SetActive(true);
                        var presentation = node.GetComponent<WeaponPresentation>();
                        Assert.IsNotNull(presentation, node.name);
                        Assert.AreSame(node, presentation.gripR.parent, node.name + " Grip_R");
                        Assert.AreSame(node, presentation.gripL.parent, node.name + " Grip_L");
                        Assert.AreSame(node, presentation.muzzleVisual.parent,
                            node.name + " MuzzleVisual");
                        Assert.Less(presentation.gripR.localPosition.sqrMagnitude, 1e-8f,
                            node.name + " right grip must be origin");
                        Assert.Greater(presentation.gripL.localPosition.z, 0f,
                            node.name + " left grip must be forward");
                        Assert.Greater(presentation.muzzleVisual.localPosition.z,
                            presentation.gripL.localPosition.z,
                            node.name + " muzzle must be ahead of both hands on +Z");
                        Assert.AreEqual(Lengths[id], presentation.canonicalLength, .001f,
                            node.name + " canonical length");
                        if (prefix == "VM_")
                        {
                            bool spinfusorHands = id == "gun_spinfusor";
                            bool grenadeHands = id == "gun_grenade";
                            bool chaingunHands = id == "gun_chaingun";
                            bool blasterHands = id == "gun_blaster";
                            bool expectedHands = spinfusorHands || grenadeHands ||
                                                 chaingunHands || blasterHands;
                            Assert.AreEqual(expectedHands,
                                presentation.firstPersonHandsEnabled,
                                node.name + " hand rollout state");
                            Vector3 expectedRightPosition = spinfusorHands
                                ? new Vector3(.102f, -.030f, .030f)
                                : grenadeHands
                                    ? new Vector3(.225f, -.205f, .160f)
                                : chaingunHands
                                    ? new Vector3(.120f, -.030f, .105f)
                                    : blasterHands
                                        ? new Vector3(.085f, -.025f, -.020f)
                                    : Vector3.zero;
                            Vector3 expectedLeftPosition = spinfusorHands
                                ? new Vector3(-.678f, -.250f, -.448f)
                                : grenadeHands
                                    ? new Vector3(-.217f, 0f, .120f)
                                : chaingunHands
                                    ? new Vector3(-.695f, -.270f, 0f)
                                    : blasterHands
                                        ? new Vector3(.192f, -.485f, .220f)
                                    : Vector3.zero;
                            Vector3 expectedLeftEuler = spinfusorHands
                                ? new Vector3(4f, -209f, -12f)
                                : grenadeHands
                                    ? new Vector3(38f, 162f, 26f)
                                : chaingunHands
                                    ? new Vector3(-278f, 170f, 14f)
                                    : blasterHands
                                        ? new Vector3(4f, 126f, 0f)
                                    : Vector3.zero;
                            Vector3 expectedRightEuler = spinfusorHands
                                ? new Vector3(-14f, 0f, 0f)
                                : grenadeHands
                                    ? new Vector3(-11f, 16f, 353f)
                                    : Vector3.zero;
                            Assert.Less(Vector3.Distance(
                                presentation.firstPersonRightHandPositionOffset,
                                expectedRightPosition), 1e-5f,
                                node.name + " right palm position offset");
                            Assert.Less(Vector3.Distance(
                                presentation.firstPersonRightHandEulerOffset,
                                expectedRightEuler), 1e-5f,
                                node.name + " right wrist rotation offset");
                            Assert.Less(Vector3.Distance(
                                presentation.firstPersonLeftHandPositionOffset,
                                expectedLeftPosition), 1e-5f,
                                node.name + " left palm position offset");
                            Assert.Less(Vector3.Distance(
                                presentation.firstPersonLeftHandEulerOffset,
                                expectedLeftEuler), 1e-5f,
                                node.name + " left wrist rotation offset");
                            Vector3 expectedRightElbow = spinfusorHands
                                ? new Vector3(.255f, 0f, -.090f)
                                : Vector3.zero;
                            Assert.Less(Vector3.Distance(
                                presentation.firstPersonRightElbowHintOffset,
                                expectedRightElbow), 1e-5f,
                                node.name + " right elbow hint offset");
                            Vector3 expectedLeftElbow = spinfusorHands
                                ? new Vector3(-.170f, -.460f, -.500f)
                                : chaingunHands
                                    ? new Vector3(-.135f, 0f, 0f)
                                    : Vector3.zero;
                            Assert.Less(Vector3.Distance(
                                presentation.firstPersonLeftElbowHintOffset,
                                expectedLeftElbow), 1e-5f,
                                node.name + " left elbow hint offset");
                            bool expectedFingerGrip = spinfusorHands || grenadeHands ||
                                                      chaingunHands || blasterHands;
                            Assert.AreEqual(expectedFingerGrip,
                                presentation.firstPersonFingerGripEnabled,
                                node.name + " finger grip rollout state");
                            float expectedRightCurl = grenadeHands || blasterHands
                                ? 72f : 80f;
                            float expectedLeftCurl = grenadeHands || blasterHands
                                ? 58f : 55f;
                            float expectedIndexRatio = grenadeHands || blasterHands
                                ? .55f : .35f;
                            float expectedThumbRatio = grenadeHands || blasterHands
                                ? .5f : .45f;
                            Assert.AreEqual(expectedRightCurl,
                                presentation.firstPersonRightFingerCurl, .001f,
                                node.name + " right finger curl");
                            Assert.AreEqual(expectedLeftCurl,
                                presentation.firstPersonLeftFingerCurl, .001f,
                                node.name + " left finger curl");
                            Assert.AreEqual(expectedIndexRatio,
                                presentation.firstPersonRightIndexCurlRatio, .001f,
                                node.name + " trigger finger ratio");
                            Assert.AreEqual(expectedThumbRatio,
                                presentation.firstPersonThumbCurlRatio, .001f,
                                node.name + " thumb curl ratio");
                            Assert.AreEqual(spinfusorHands || grenadeHands ||
                                            chaingunHands || blasterHands,
                                presentation.firstPersonAnimationEnabled,
                                node.name + " authored animation rollout");
                            Assert.AreEqual(.6f,
                                presentation.firstPersonAnimationPositionWeight, .001f,
                                node.name + " animation position weight");
                            Assert.AreEqual(.7f,
                                presentation.firstPersonAnimationRotationWeight, .001f,
                                node.name + " animation rotation weight");
                            Assert.IsNotNull(presentation.firstPersonRecipe,
                                node.name + " shared first-person recipe");
                            Assert.AreEqual(id,
                                presentation.firstPersonRecipe.viewmodelId,
                                node.name + " recipe id");
                            Assert.IsNotNull(
                                presentation.firstPersonRecipe.animationRecipe,
                                node.name + " animation recipe");
                            Assert.Less(Vector3.Distance(
                                presentation.firstPersonAnchorPosition, Anchors[id]), 1e-5f,
                                node.name + " camera-space anchor");
                            Quaternion expectedRotation;
                            switch (id)
                            {
                                case "gun_spinfusor": expectedRotation = Quaternion.Euler(1.904f, -3.671f, 1.943f); break;
                                case "gun_grenade": expectedRotation = Quaternion.Euler(-5.434f, -5.070f, .589f); break;
                                case "gun_plasma": expectedRotation = Quaternion.Euler(3.313f, -3.401f, -2.792f); break;
                                case "gun_laser": expectedRotation = Quaternion.Euler(2.107f, -1.711f, 1.406f); break;
                                case "gun_mortar": expectedRotation = Quaternion.Euler(-5.193f, 7.986f, -1.456f); break;
                                case "gun_chaingun": expectedRotation = Quaternion.Euler(-1.973f, -4.650f, 4.472f); break;
                                case "gun_blaster": expectedRotation = Quaternion.Euler(-12.738f, 6.610f, 8.587f); break;
                                default: expectedRotation = Quaternion.Euler(Pitches[id], -40f, 0f); break;
                            }
                            Assert.Less(Quaternion.Angle(
                                presentation.firstPersonAnchorRotation,
                                expectedRotation), .05f,
                                node.name + " calibrated camera-space rotation");
                        }
                        Assert.Less(Vector3.Distance(presentation.gripL.position,
                                presentation.gripR.position),
                            presentation.canonicalLength * 1.05f,
                            node.name + " IK target beyond plausible reach");
                        Assert.AreEqual(0,
                            node.GetComponentsInChildren<Camera>(true).Length, node.name);
                        Assert.AreEqual(0,
                            node.GetComponentsInChildren<Light>(true).Length, node.name);
                        Assert.AreEqual(0,
                            node.GetComponentsInChildren<AudioListener>(true).Length, node.name);
                        Assert.AreEqual(0,
                            node.GetComponentsInChildren<Collider>(true).Length, node.name);
                        Assert.AreEqual(0,
                            node.GetComponentsInChildren<Rigidbody>(true).Length, node.name);

                        if (validateWorldLength)
                        {
                            float length = ProjectedRendererLength(node, node.forward);
                            Assert.AreEqual(Lengths[id], length, .035f,
                                tier.name + " / " + id + " world length");
                        }
                        node.gameObject.SetActive(false);
                    }
                }
            }
            finally { Object.DestroyImmediate(instance); }
        }

        [Test]
        public void FirstPersonController_HasDistinctEquipState()
        {
            AnimatorController controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(
                "Assets/Animations/AC_Terraformer_1P.controller");
            Assert.IsNotNull(controller);
            Assert.IsTrue(controller.parameters.Any(p =>
                p.name == "Equip" &&
                p.type == AnimatorControllerParameterType.Trigger));
            AnimatorState equip = controller.layers[0].stateMachine.states
                .Select(s => s.state).FirstOrDefault(s => s.name == "Equip");
            Assert.IsNotNull(equip);
            Assert.IsNotNull(equip.motion);
            Assert.AreEqual("Reload", equip.motion.name);
            Assert.AreEqual(1.25f, equip.speed, .001f);
        }

        [Test]
        public void FirstPersonRecipes_CoverEveryViewmodelAndDefaultToStableGrip()
        {
            string recipeFolder = "Assets/Resources/FirstPerson/Recipes";
            string[] weaponRecipes = AssetDatabase.FindAssets(
                "t:FirstPersonWeaponRecipe", new[] { recipeFolder });
            Assert.AreEqual(10, weaponRecipes.Length,
                "one shared recipe is required for every emitted first-person weapon");
            FirstPersonAnimationRecipe motion =
                AssetDatabase.LoadAssetAtPath<FirstPersonAnimationRecipe>(
                    recipeFolder + "/FP_Animation_StableGrip.asset");
            Assert.IsNotNull(motion);
            Assert.IsFalse(motion.useAuthoredRotation,
                "unmatched Humanoid wrist rotation must be opt-in");
            Assert.IsFalse(motion.releaseSupportHandDuringReload,
                "support-hand reload release must be opt-in");
            Assert.IsFalse(motion.releaseSupportHandDuringEquip,
                "support-hand equip release must be opt-in");

            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(ArmsPath);
            var expectedScales = new Dictionary<string, float>
            {
                { "TIER_Light", .0791488f },
                { "TIER_Medium", .0744000f },
                { "TIER_Heavy", .0630508f },
            };
            foreach (Transform tier in DirectTiers(prefab.transform))
            {
                Transform chaingun = FindDeep(tier, "VM_gun_chaingun");
                WeaponPresentation presentation =
                    chaingun.GetComponent<WeaponPresentation>();
                Assert.AreEqual(expectedScales[tier.name],
                    chaingun.localScale.x, .000001f,
                    tier.name + " compensated Chaingun scale");
                Assert.Less(Vector3.Distance(
                    presentation.firstPersonAnchorPosition,
                    new Vector3(.141f, -.185f, .080f)), .000001f,
                    tier.name + " durable Chaingun anchor");
            }
        }

        [Test]
        public void ApplyingHandRecipe_CannotRevertLiveFramingOrTierScale()
        {
            var go = new GameObject("recipe-section-test");
            var presentation = go.AddComponent<WeaponPresentation>();
            var recipe = ScriptableObject.CreateInstance<FirstPersonWeaponRecipe>();
            try
            {
                presentation.firstPersonAnchorPosition =
                    new Vector3(.31f, -.27f, .19f);
                presentation.firstPersonAnchorRotation =
                    Quaternion.Euler(7f, 11f, -3f);
                presentation.transform.localScale = Vector3.one * .3646f;
                recipe.anchorPosition = new Vector3(-9f, -9f, -9f);
                recipe.anchorRotation = Quaternion.Euler(90f, 90f, 90f);
                recipe.leftPosition = new Vector3(.2f, -.4f, .1f);

                Vector3 framing = presentation.firstPersonAnchorPosition;
                Quaternion rotation = presentation.firstPersonAnchorRotation;
                Vector3 scale = presentation.transform.localScale;
                recipe.ApplyHandsTo(presentation);

                Assert.AreEqual(framing, presentation.firstPersonAnchorPosition);
                Assert.Less(Quaternion.Angle(rotation,
                    presentation.firstPersonAnchorRotation), .001f);
                Assert.AreEqual(scale, presentation.transform.localScale);
                Assert.AreEqual(recipe.leftPosition,
                    presentation.firstPersonLeftHandPositionOffset);
            }
            finally
            {
                Object.DestroyImmediate(go);
                Object.DestroyImmediate(recipe);
            }
        }

        [Test]
        public void HandRecipe_ClampsRunawayElbowHints()
        {
            var go = new GameObject("recipe-elbow-clamp-test");
            var presentation = go.AddComponent<WeaponPresentation>();
            var recipe = ScriptableObject.CreateInstance<FirstPersonWeaponRecipe>();
            try
            {
                recipe.rightElbow = new Vector3(-3.788f, -4.083f, -.065f);
                recipe.leftElbow = new Vector3(.9f, -.8f, .7f);
                recipe.ApplyHandsTo(presentation);

                Assert.AreEqual(new Vector3(-.5f, -.5f, -.065f),
                    presentation.firstPersonRightElbowHintOffset);
                Assert.AreEqual(new Vector3(.5f, -.5f, .5f),
                    presentation.firstPersonLeftElbowHintOffset);
            }
            finally
            {
                Object.DestroyImmediate(go);
                Object.DestroyImmediate(recipe);
            }
        }

        static float ProjectedRendererLength(Transform root, Vector3 axis)
        {
            float min = float.MaxValue, max = float.MinValue;
            foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
                for (int i = 0; i < 8; i++)
                {
                    Vector3 p = new Vector3(
                        (i & 1) == 0 ? renderer.bounds.min.x : renderer.bounds.max.x,
                        (i & 2) == 0 ? renderer.bounds.min.y : renderer.bounds.max.y,
                        (i & 4) == 0 ? renderer.bounds.min.z : renderer.bounds.max.z);
                    float d = Vector3.Dot(p, axis.normalized);
                    min = Mathf.Min(min, d);
                    max = Mathf.Max(max, d);
                }
            return max - min;
        }

        static IEnumerable<Transform> DirectTiers(Transform root)
        {
            foreach (Transform child in root)
                if (child.name.StartsWith("TIER_")) yield return child;
        }

        static Transform FindDeep(Transform root, string name)
        {
            if (root == null) return null;
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == name) return t;
            return null;
        }
    }
}
