using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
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
            { "gun_spinfusor", new Vector3(.162f, -.171f, .080f) },
            { "gun_grenade", new Vector3(.292f, -.211f, .080f) },
            { "gun_plasma", new Vector3(.224f, -.242f, .090f) },
            { "gun_laser", new Vector3(.313f, -.248f, .090f) },
            { "gun_mortar", new Vector3(.330f, -.257f, .090f) },
            { "gun_chaingun", new Vector3(.341f, -.2595f, .070f) },
            { "gun_blaster", new Vector3(.168f, -.196f, .140f) },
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
                    tier.name + " must hide provisional hands during Phase 1");
                Assert.Less(Quaternion.Angle(armPose.anchorRotation,
                    new Quaternion(-.03489418f, -.01744177f, .00060908f, .99923861f)),
                    .001f, tier.name + " mirrored THREE.XYZ rotation");
                Transform socket = FindDeep(tier, "ViewmodelSocket");
                Assert.IsNotNull(socket, tier.name + " socket");
                Assert.IsNotNull(socket.Find("LeftHandIKTarget"), tier.name + " IK target");
                Assert.IsNull(socket.Find("Foregrip"), tier.name + " legacy foregrip");
            }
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
                            Assert.Less(Vector3.Distance(
                                presentation.firstPersonAnchorPosition, Anchors[id]), 1e-5f,
                                node.name + " camera-space anchor");
                            Quaternion expectedRotation = id == "gun_spinfusor"
                                ? Quaternion.Euler(1.904f, 3.329f, 1.943f)
                                : Quaternion.Euler(Pitches[id], -40f, 0f);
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
