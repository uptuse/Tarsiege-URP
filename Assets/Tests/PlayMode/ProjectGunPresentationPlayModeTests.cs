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
            { "gun_spinfusor", new Vector3(.147f, -.171f, .120f) },
            { "gun_grenade", new Vector3(.167f, -.216f, .150f) },
            { "gun_plasma", new Vector3(.154f, -.177f, .060f) },
            { "gun_laser", new Vector3(.123f, -.138f, .145f) },
            { "gun_mortar", new Vector3(.137f, -.187f, .004f) },
            { "gun_chaingun", new Vector3(.141f, -.185f, .080f) },
            { "gun_blaster", new Vector3(.208f, -.196f, .140f) },
        };

        static readonly Dictionary<string, Quaternion> Rotations =
            new Dictionary<string, Quaternion>
        {
            { "gun_spinfusor", Quaternion.Euler(1.904f, -3.671f, 1.943f) },
            { "gun_grenade", Quaternion.Euler(-5.434f, -5.070f, .589f) },
            { "gun_plasma", Quaternion.Euler(3.313f, -3.401f, -2.792f) },
            { "gun_laser", Quaternion.Euler(2.107f, -1.711f, 1.406f) },
            { "gun_mortar", Quaternion.Euler(-5.193f, 7.986f, -1.456f) },
            { "gun_chaingun", Quaternion.Euler(-1.973f, -4.650f, 4.472f) },
            { "gun_blaster", Quaternion.Euler(-12.738f, 6.610f, 8.587f) },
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
                Assert.AreEqual("TIER_Light", fpTier.name,
                    armor + " uses the shared Light first-person arm rig");
                Assert.AreEqual("TIER_Heavy", tpTier.name,
                    armor + " uses the shared Heavy/Breaker third-person body");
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
                    yield return null;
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
                    FirstPersonArmPresentation phase =
                        fpAnimator.GetComponent<FirstPersonArmPresentation>();
                    Assert.IsNotNull(phase, armor + " / " + id + " Phase 1 driver");
                    Transform cameraRig = FindDeep(_player.transform, "CameraRig");
                    Vector3 socketCamera = cameraRig.InverseTransformPoint(
                        viewmodels.viewmodelSocket.position);
                    Vector3 expectedSocket = Anchors[id] + Rotations[id] *
                        phase.CurrentAnimationPositionDelta;
                    Assert.Less(Vector3.Distance(socketCamera, expectedSocket), .002f,
                        armor + " / " + id + " camera-space anchor");
                    Transform tpRight = tpAnimator.GetBoneTransform(HumanBodyBones.RightHand);
                    Transform tpLeft = tpAnimator.GetBoneTransform(HumanBodyBones.LeftHand);
                    Transform tpUpper = tpAnimator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
                    Transform tpLower = tpAnimator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
                    Assert.IsTrue(phase.weaponOnlyPhase,
                        armor + " / " + id + " conservative hand-pass mode");
                    Assert.IsTrue(phase.WeaponSocketDecoupled,
                        armor + " / " + id + " independent weapon socket");
                    bool expectedHandPass = id == "gun_spinfusor" ||
                        id == "gun_grenade" || id == "gun_chaingun" ||
                        id == "gun_blaster";
                    Assert.AreEqual(expectedHandPass, fpp.firstPersonHandsEnabled,
                        armor + " / " + id + " serialized hand rollout");
                    Assert.AreEqual(id == "gun_grenade" ||
                                    id == "gun_chaingun" ||
                                    id == "gun_blaster",
                        fpp.firstPersonFingerGripEnabled,
                        armor + " / " + id + " finger grip rollout");
                    bool handPass = fpp.firstPersonHandsEnabled;
                    Transform fpRight =
                        fpAnimator.GetBoneTransform(HumanBodyBones.RightHand);
                    Transform fpLeft =
                        fpAnimator.GetBoneTransform(HumanBodyBones.LeftHand);
                    foreach (SkinnedMeshRenderer renderer in
                             fpTier.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                        if (!renderer.transform.IsChildOf(viewmodels.viewmodelSocket))
                            Assert.AreEqual(handPass, renderer.enabled,
                                armor + " / " + id + " arm mesh " + renderer.name);
                    if (handPass)
                    {
                        Vector3 expectedRight = viewmodels.viewmodelSocket.position +
                            viewmodels.viewmodelSocket.rotation *
                            fpp.firstPersonRightHandPositionOffset;
                        Vector3 expectedLeft = fpp.gripL.TransformPoint(
                            fpp.firstPersonLeftHandPositionOffset);
                        Assert.Less(Vector3.Distance(fpRight.position, expectedRight),
                            .003f, armor + " / " + id + " 1P right wrist");
                        Assert.Less(Vector3.Distance(fpLeft.position, expectedLeft),
                            .004f, armor + " / " + id + " 1P left wrist");
                    }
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
        public IEnumerator WeaponOnlyPhase_PinsAnchorsAndShowsApprovedHandsAcrossAllTiers()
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
                    yield return null;

                    Transform tier = ActiveTier(FindDeep(_player.transform, "FirstPersonRig"));
                    Animator animator = tier.GetComponentInChildren<Animator>(true);
                    FirstPersonArmPresentation driver =
                        animator.GetComponent<FirstPersonArmPresentation>();
                    Assert.IsNotNull(driver,
                        armor + " / " + defs[i].viewmodelId + " Phase 1 driver");
                    Assert.IsTrue(driver.weaponOnlyPhase,
                        armor + " / " + defs[i].viewmodelId +
                        " conservative hand-pass mode");
                    Vector3 socketCamera = cameraRig.InverseTransformPoint(
                        viewmodels.viewmodelSocket.position);
                    Vector3 expectedSocket = Anchors[defs[i].viewmodelId] +
                        Rotations[defs[i].viewmodelId] *
                        driver.CurrentAnimationPositionDelta;
                    Assert.Less(Vector3.Distance(socketCamera,
                        expectedSocket), .003f,
                        armor + " / " + defs[i].viewmodelId + " anchor position");
                    Quaternion socketCameraRotation = Quaternion.Inverse(cameraRig.rotation) *
                                                      viewmodels.viewmodelSocket.rotation;
                    Quaternion expectedRotation = Rotations[defs[i].viewmodelId] *
                        driver.CurrentAnimationRotationDelta;
                    Assert.Less(Quaternion.Angle(socketCameraRotation, expectedRotation), .1f,
                        armor + " / " + defs[i].viewmodelId + " anchor rotation");
                    Transform fpNode = viewmodels.viewmodelSocket.Find(
                        "VM_" + defs[i].viewmodelId);
                    WeaponPresentation fpp = fpNode.GetComponent<WeaponPresentation>();
                    bool expectedHandPass = defs[i].viewmodelId == "gun_spinfusor" ||
                                            defs[i].viewmodelId == "gun_grenade" ||
                                            defs[i].viewmodelId == "gun_chaingun" ||
                                            defs[i].viewmodelId == "gun_blaster";
                    Assert.AreEqual(expectedHandPass, fpp.firstPersonHandsEnabled,
                        armor + " / " + defs[i].viewmodelId +
                        " serialized hand rollout");
                    bool handPass = fpp.firstPersonHandsEnabled;
                    foreach (SkinnedMeshRenderer renderer in
                             tier.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                        if (!renderer.transform.IsChildOf(viewmodels.viewmodelSocket))
                            Assert.AreEqual(handPass, renderer.enabled,
                                armor + " / " + defs[i].viewmodelId + " arm mesh " +
                                renderer.name);

                    if (handPass)
                    {
                        Vector3 baselineScale = fpNode.localScale;
                        Vector3 baselineRightPosition =
                            fpp.firstPersonRightHandPositionOffset;
                        Vector3 baselineRightEuler =
                            fpp.firstPersonRightHandEulerOffset;
                        fpp.firstPersonRightHandPositionOffset =
                            new Vector3(.015f, .005f, -.01f);
                        fpp.firstPersonRightHandEulerOffset =
                            new Vector3(4f, -6f, 3f);
                        driver.ApplyNow(true);

                        Vector3 tunedSocketCamera = cameraRig.InverseTransformPoint(
                            viewmodels.viewmodelSocket.position);
                        Assert.Less(Vector3.Distance(tunedSocketCamera,
                            Anchors[defs[i].viewmodelId]), .003f,
                            armor + " right-hand panel moved weapon position");
                        Quaternion tunedSocketRotation =
                            Quaternion.Inverse(cameraRig.rotation) *
                            viewmodels.viewmodelSocket.rotation;
                        Assert.Less(Quaternion.Angle(tunedSocketRotation,
                            expectedRotation), .1f,
                            armor + " right-hand panel moved weapon rotation");
                        Assert.Less(Vector3.Distance(fpNode.localScale, baselineScale),
                            1e-7f, armor + " right-hand panel moved weapon scale");

                        Transform rightHand =
                            animator.GetBoneTransform(HumanBodyBones.RightHand);
                        Vector3 expectedRightHand = viewmodels.viewmodelSocket.position +
                            viewmodels.viewmodelSocket.rotation *
                            fpp.firstPersonRightHandPositionOffset;
                        Assert.Less(Vector3.Distance(
                            rightHand.position, expectedRightHand), .003f,
                            armor + " right-hand panel target");

                        if (fpp.firstPersonFingerGripEnabled)
                        {
                            Transform index = animator.GetBoneTransform(
                                HumanBodyBones.RightIndexProximal);
                            Quaternion once = index.localRotation;
                            for (int repeat = 0; repeat < 10; repeat++)
                                driver.ApplyNow(true);
                            Assert.Less(Quaternion.Angle(
                                once, index.localRotation), .01f,
                                armor + " finger grip accumulated across solves");
                        }

                        fpp.firstPersonRightHandPositionOffset =
                            baselineRightPosition;
                        fpp.firstPersonRightHandEulerOffset = baselineRightEuler;
                        driver.ApplyNow(true);
                    }
                }
            }
        }

        [UnityTest]
        public IEnumerator Chaingun_FullAnimationStackMovesWeaponArmsAndGripTogether()
        {
            WeaponController weapons = _player.GetComponent<WeaponController>();
            ViewmodelController viewmodels = _player.GetComponent<ViewmodelController>();
            PlayerAnimationDriver animation =
                _player.GetComponent<PlayerAnimationDriver>();
            WeaponDefinition chaingun = Resources
                .LoadAll<WeaponDefinition>(TarsiegePaths.WeaponDir)
                .First(d => d.viewmodelId == "gun_chaingun");
            weapons.SetLoadout(new List<WeaponDefinition> { chaingun });
            yield return null;

            Transform tier = ActiveTier(FindDeep(_player.transform, "FirstPersonRig"));
            Animator animator = tier.GetComponentInChildren<Animator>(true);
            FirstPersonArmPresentation driver =
                animator.GetComponent<FirstPersonArmPresentation>();
            WeaponPresentation presentation = viewmodels.viewmodelSocket
                .Find("VM_gun_chaingun").GetComponent<WeaponPresentation>();

            int timeout = 240;
            while (!driver.AnimationReferenceReady && timeout-- > 0)
                yield return null;
            Assert.IsTrue(driver.AnimationReferenceReady,
                "idle reference never became ready");
            Assert.IsTrue(driver.WeaponSocketDecoupled);

            Vector3 idleA = driver.CurrentAnimationPositionDelta;
            yield return new WaitForSeconds(.12f);
            Vector3 idleB = driver.CurrentAnimationPositionDelta;
            Assert.Greater(Vector3.Distance(idleA, idleB), .00005f,
                "idle breathing must move the complete gun/hand stack");

            PlayerMotor motor = _player.GetComponent<PlayerMotor>();
            motor.SetVelocity(_player.transform.forward * 14f);
            yield return new WaitForSeconds(.12f);
            Transform stableForearm = animator.GetBoneTransform(
                HumanBodyBones.LeftLowerArm);
            Quaternion movingForearmA = stableForearm.localRotation;
            yield return new WaitForSeconds(.15f);
            Quaternion movingForearmB = stableForearm.localRotation;
            Assert.Less(Quaternion.Angle(movingForearmA, movingForearmB), .25f,
                "movement animation reintroduced support-forearm roll");
            AssertHandsTrackGrips(animator, viewmodels, presentation,
                "movement");
            motor.SetVelocity(Vector3.zero);

            animation.PlayReloadAnimation();
            timeout = 180;
            while (!animator.GetCurrentAnimatorStateInfo(0).IsName("Reload") &&
                   timeout-- > 0) yield return null;
            Assert.Greater(timeout, 0, "Reload state did not start");
            while (animator.GetCurrentAnimatorStateInfo(0).normalizedTime < .38f &&
                   timeout-- > 0) yield return null;

            Assert.Greater(driver.CurrentAnimationPositionDelta.magnitude, .02f,
                "reload needs a visible weapon arc");
            Assert.Greater(Quaternion.Angle(Quaternion.identity,
                driver.CurrentAnimationRotationDelta), 4f,
                "reload needs visible weapon rotation");
            Assert.Greater(driver.CurrentLeftHandGripWeight, .99f,
                "unmatched authored reload must not override the saved grip pose");
            AssertHandsTrackGrips(animator, viewmodels, presentation, "reload");

            timeout = 240;
            while (!animator.GetCurrentAnimatorStateInfo(0).IsName("Locomotion") &&
                   timeout-- > 0) yield return null;
            Assert.Greater(timeout, 0, "Reload did not return to Locomotion");
            yield return null;
            Assert.Greater(driver.CurrentLeftHandGripWeight, .99f,
                "support hand did not re-grip");
            AssertHandsTrackGrips(animator, viewmodels, presentation, "post-reload");

            animation.PlayFireAnimation();
            timeout = 90;
            while (!animator.GetCurrentAnimatorStateInfo(0).IsName("Shoot") &&
                   timeout-- > 0) yield return null;
            Assert.Greater(timeout, 0, "Shoot state did not start");
            while (animator.GetCurrentAnimatorStateInfo(0).normalizedTime < .18f &&
                   timeout-- > 0) yield return null;
            Assert.Greater(driver.CurrentAnimationPositionDelta.magnitude, .012f,
                "fire needs visible recoil");
            AssertHandsTrackGrips(animator, viewmodels, presentation, "fire");

            animation.PlayEquipAnimation();
            timeout = 90;
            while (!animator.GetCurrentAnimatorStateInfo(0).IsName("Equip") &&
                   timeout-- > 0) yield return null;
            Assert.Greater(timeout, 0, "Equip state did not start");
            while (animator.GetCurrentAnimatorStateInfo(0).normalizedTime < .18f &&
                   timeout-- > 0) yield return null;
            Assert.Greater(driver.CurrentLeftHandGripWeight, .99f,
                "equip must keep the saved support-hand grip authoritative");
            AssertHandsTrackGrips(animator, viewmodels, presentation, "equip");
        }

        static void AssertRightHandTracksSocket(Animator animator,
            ViewmodelController viewmodels, WeaponPresentation presentation,
            string phase)
        {
            Transform right = animator.GetBoneTransform(HumanBodyBones.RightHand);
            Vector3 target = viewmodels.viewmodelSocket.position +
                viewmodels.viewmodelSocket.rotation *
                presentation.firstPersonRightHandPositionOffset;
            Assert.Less(Vector3.Distance(right.position, target), .003f,
                phase + " right hand separated from weapon");
        }

        static void AssertHandsTrackGrips(Animator animator,
            ViewmodelController viewmodels, WeaponPresentation presentation,
            string phase)
        {
            AssertRightHandTracksSocket(animator, viewmodels, presentation, phase);
            Transform left = animator.GetBoneTransform(HumanBodyBones.LeftHand);
            Vector3 target = presentation.gripL.TransformPoint(
                presentation.firstPersonLeftHandPositionOffset);
            Assert.Less(Vector3.Distance(left.position, target), .004f,
                phase + " left hand separated from weapon");
            Quaternion targetRotation = presentation.gripL.rotation *
                Quaternion.Euler(presentation.firstPersonLeftHandEulerOffset);
            Assert.Less(Quaternion.Angle(left.rotation, targetRotation), .15f,
                phase + " left wrist rotation was overridden by animation");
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
