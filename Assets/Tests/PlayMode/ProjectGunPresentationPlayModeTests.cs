using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Tarsiege.Tests
{
    public class ProjectGunPresentationPlayModeTests
    {
        static readonly string[] WeaponIds =
        {
            "Spinfusor", "GrenadeLauncher", "Plasma", "LaserRifle",
            "Mortar", "Chaingun", "Blaster"
        };

        static readonly Dictionary<string, Vector3> Anchors =
            new Dictionary<string, Vector3>
        {
            { "gun_spinfusor", new Vector3(.267f, -.221f, .080f) },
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

        GameObject _player;
        GameObject _ground;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _ground = GameObject.CreatePrimitive(PrimitiveType.Cube);
            _ground.transform.localScale = new Vector3(100f, 1f, 100f);
            _ground.layer = GameLayers.Terrain;
            GameObject prefab = Resources.Load<GameObject>("Prefabs/Player/Player");
            Assert.IsNotNull(prefab);
            _player = Object.Instantiate(prefab, new Vector3(0f, 2f, 0f), Quaternion.identity);
            GroundProbe probe = _player.GetComponent<GroundProbe>();
            if (probe != null) probe.BindWorldQuery(new OfflineWorldQuery());
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (_player != null) Object.Destroy(_player);
            if (_ground != null) Object.Destroy(_ground);
            yield return null;
        }

        [UnityTest]
        public IEnumerator EveryArmorAndWeapon_RebindsBothSocketsAndGripTargets()
        {
            PlayerAvatar avatar = _player.GetComponent<PlayerAvatar>();
            WeaponController weapons = _player.GetComponent<WeaponController>();
            ViewmodelController viewmodels = _player.GetComponent<ViewmodelController>();
            PlayerAnimationDriver animation = _player.GetComponent<PlayerAnimationDriver>();
            var all = Resources.LoadAll<WeaponDefinition>(TarsiegePaths.WeaponDir);
            var defs = WeaponIds.Select(id => all.FirstOrDefault(d => d.weaponId == id)).ToList();
            Assert.IsFalse(defs.Any(d => d == null), "one or more Project Gun defs are missing");
            weapons.SetLoadout(defs);
            yield return null;

            foreach (string armor in new[] { "Light", "Medium", "Heavy" })
            {
                avatar.ApplyLoadout(new Loadout { armor = armor });
                yield return null;
                Transform fpTier = ActiveTier(FindDeep(_player.transform, "FirstPersonRig"));
                Transform tpTier = ActiveTier(FindDeep(_player.transform, "ThirdPersonBody"));
                Assert.AreEqual("TIER_" + armor, fpTier.name);
                Assert.AreEqual("TIER_" + armor, tpTier.name);
                Assert.IsTrue(viewmodels.viewmodelSocket.IsChildOf(fpTier));
                Assert.IsTrue(viewmodels.weaponSocket3P.IsChildOf(tpTier));
                Assert.IsTrue(animation.firstPersonAnimator.transform.IsChildOf(fpTier));
                Assert.IsTrue(animation.thirdPersonAnimator.transform.IsChildOf(tpTier));

                // ApplyLoadout owns only two gameplay slots; install the seven-gun
                // acceptance loadout again after every armor swap.
                weapons.SetLoadout(defs);
                yield return null;
                for (int i = 0; i < defs.Count; i++)
                {
                    if (i > 0) weapons.SelectSlot(i);
                    yield return null;
                    yield return new WaitForEndOfFrame();
                    string id = defs[i].viewmodelId;
                    Transform fp = viewmodels.viewmodelSocket.Find("VM_" + id);
                    Transform tp = viewmodels.weaponSocket3P.Find("W3P_" + id);
                    Assert.IsNotNull(fp, armor + " / " + id + " 1P");
                    Assert.IsNotNull(tp, armor + " / " + id + " 3P");
                    Assert.IsTrue(fp.gameObject.activeSelf, armor + " / " + id + " 1P active");
                    Assert.IsTrue(tp.gameObject.activeSelf, armor + " / " + id + " 3P active");
                    var fpp = fp.GetComponent<WeaponPresentation>();
                    var tpp = tp.GetComponent<WeaponPresentation>();
                    Assert.AreSame(fpp.muzzleVisual, viewmodels.MuzzleVisual);
                    Assert.Less(Vector3.Distance(
                        viewmodels.viewmodelSocket.Find("LeftHandIKTarget").position,
                        fpp.gripL.position), .002f, armor + " / " + id + " 1P IK");
                    Assert.Less(Vector3.Distance(
                        viewmodels.weaponSocket3P.Find("LeftHandIKTarget").position,
                        tpp.gripL.position), .002f, armor + " / " + id + " 3P IK");
                    Assert.Greater(Vector3.Dot(fpp.muzzleVisual.position - fpp.gripR.position,
                        fp.forward), 0f, armor + " / " + id + " forward axis");

                    Animator fpAnimator = fpTier.GetComponentInChildren<Animator>(true);
                    Animator tpAnimator = tpTier.GetComponentInChildren<Animator>(true);
                    Transform cameraRig = FindDeep(_player.transform, "CameraRig");
                    Vector3 socketCamera = cameraRig.InverseTransformPoint(
                        viewmodels.viewmodelSocket.position);
                    Assert.Less(Vector3.Distance(socketCamera, Anchors[id]), .002f,
                        armor + " / " + id + " camera-space anchor");
                    Transform tpRight = tpAnimator.GetBoneTransform(HumanBodyBones.RightHand);
                    Transform tpLeft = tpAnimator.GetBoneTransform(HumanBodyBones.LeftHand);
                    Transform tpUpper = tpAnimator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
                    Transform tpLower = tpAnimator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
                    FirstPersonArmPresentation phase =
                        fpAnimator.GetComponent<FirstPersonArmPresentation>();
                    Assert.IsNotNull(phase, armor + " / " + id + " Phase 1 driver");
                    Assert.IsTrue(phase.weaponOnlyPhase,
                        armor + " / " + id + " must not run provisional hand posing");
                    foreach (SkinnedMeshRenderer renderer in
                             fpTier.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                        if (!renderer.transform.IsChildOf(viewmodels.viewmodelSocket))
                            Assert.IsFalse(renderer.enabled,
                                armor + " / " + id + " arm mesh " + renderer.name);
                    Assert.Less(Vector3.Distance(tpRight.position, tpp.gripR.position), .06f,
                        armor + " / " + id + " 3P right wrist");
                    Assert.Less(Vector3.Distance(tpLeft.position, tpp.gripL.position), .16f,
                        armor + " / " + id + " 3P left wrist; reach=" +
                        Vector3.Distance(tpUpper.position, tpp.gripL.position).ToString("F3") +
                        " span=" + (Vector3.Distance(tpUpper.position, tpLower.position) +
                        Vector3.Distance(tpLower.position, tpLeft.position)).ToString("F3"));
                }
            }
        }

        [UnityTest]
        public IEnumerator WeaponOnlyPhase_PinsAnchorAndHidesArmsAcrossAllTiersAndWeapons()
        {
            PlayerAvatar avatar = _player.GetComponent<PlayerAvatar>();
            WeaponController weapons = _player.GetComponent<WeaponController>();
            ViewmodelController viewmodels = _player.GetComponent<ViewmodelController>();
            var all = Resources.LoadAll<WeaponDefinition>(TarsiegePaths.WeaponDir);
            var defs = WeaponIds.Select(id => all.FirstOrDefault(d => d.weaponId == id)).ToList();
            Assert.IsFalse(defs.Any(d => d == null), "one or more Project Gun defs are missing");
            Transform cameraRig = FindDeep(_player.transform, "CameraRig");
            foreach (string armor in new[] { "Light", "Medium", "Heavy" })
            {
                avatar.ApplyLoadout(new Loadout { armor = armor });
                yield return null;
                weapons.SetLoadout(defs);
                yield return null;

                for (int i = 0; i < defs.Count; i++)
                {
                    if (i > 0) weapons.SelectSlot(i);
                    yield return null;
                    yield return new WaitForEndOfFrame();

                    Transform tier = ActiveTier(FindDeep(_player.transform, "FirstPersonRig"));
                    Animator animator = tier.GetComponentInChildren<Animator>(true);
                    FirstPersonArmPresentation driver =
                        animator.GetComponent<FirstPersonArmPresentation>();
                    Assert.IsNotNull(driver,
                        armor + " / " + defs[i].viewmodelId + " Phase 1 driver");
                    Assert.IsTrue(driver.weaponOnlyPhase,
                        armor + " / " + defs[i].viewmodelId + " weapon-only mode");
                    Vector3 socketCamera = cameraRig.InverseTransformPoint(
                        viewmodels.viewmodelSocket.position);
                    Assert.Less(Vector3.Distance(socketCamera,
                        Anchors[defs[i].viewmodelId]), .003f,
                        armor + " / " + defs[i].viewmodelId + " anchor position");
                    Quaternion socketCameraRotation = Quaternion.Inverse(cameraRig.rotation) *
                                                      viewmodels.viewmodelSocket.rotation;
                    Quaternion expectedRotation = Quaternion.Euler(
                        Pitches[defs[i].viewmodelId], -40f, 0f);
                    Assert.Less(Quaternion.Angle(socketCameraRotation, expectedRotation), .1f,
                        armor + " / " + defs[i].viewmodelId + " anchor rotation");

                    foreach (SkinnedMeshRenderer renderer in
                             tier.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                        if (!renderer.transform.IsChildOf(viewmodels.viewmodelSocket))
                            Assert.IsFalse(renderer.enabled,
                                armor + " / " + defs[i].viewmodelId + " arm mesh " +
                                renderer.name);
                }
            }
        }

        static Transform ActiveTier(Transform root)
        {
            foreach (Transform child in root)
                if (child.name.StartsWith("TIER_") && child.gameObject.activeSelf) return child;
            return null;
        }

        static Transform FindDeep(Transform root, string name)
        {
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == name) return t;
            return null;
        }
    }
}
