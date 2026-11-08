using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Tarsiege.Tests
{
    /// <summary>
    /// The shared-body policy: choosing Light/Medium/Heavy at an inventory station
    /// keeps the approved Heavy/Breaker body while changing gameplay numbers. Drives the
    /// real forged Player prefab so the whole chain is exercised — ApplyLoadout ->
    /// PlayerMotor.ApplyArmor -> ArmorChanged -> ArmorVisualController.SwapTierModel
    /// -> animator/viewmodel/renderer re-resolve.
    /// </summary>
    public class ArmorTierTests
    {
        GameObject _ground;
        GameObject _player;
        PlayerAvatar _avatar;

        static readonly string[] Tiers = { "Light", "Medium", "Heavy" };

        [SetUp]
        public void SetUp()
        {
            Time.captureDeltaTime = 1f / 60f;

            _ground = GameObject.CreatePrimitive(PrimitiveType.Cube);
            _ground.name = "TestGround";
            _ground.transform.localScale = new Vector3(200f, 1f, 200f);
            _ground.transform.position = Vector3.zero;
            _ground.layer = GameLayers.Terrain;

            var prefab = Resources.Load<GameObject>("Prefabs/Player/Player");
            Assert.IsNotNull(prefab, "Player prefab missing — run ForgePrefabs.");
            _player = Object.Instantiate(prefab, new Vector3(0f, 2f, 0f), Quaternion.identity);
            _avatar = _player.GetComponent<PlayerAvatar>();
            Assert.IsNotNull(_avatar, "Player prefab has no PlayerAvatar.");

            // The forged prefab carries a GroundProbe but nothing binds it outside a
            // session (RespawnManager / SimulationHostBootstrap do that at runtime), and
            // the probe is fail-closed — unbound, every motor tick throws.
            var probe = _player.GetComponent<GroundProbe>();
            if (probe != null) probe.BindWorldQuery(new OfflineWorldQuery());
        }

        [TearDown]
        public void TearDown()
        {
            Time.captureDeltaTime = 0f;
            if (_player != null) Object.Destroy(_player);
            if (_ground != null) Object.Destroy(_ground);
        }

        static Transform BodyRoot(GameObject player)
        {
            foreach (var t in player.GetComponentsInChildren<Transform>(true))
                if (t.name == "ThirdPersonBody") return t;
            return null;
        }

        static Transform ActiveTier(GameObject player)
        {
            Transform body = BodyRoot(player);
            if (body == null) return null;
            foreach (Transform t in body)
                if (t.name.StartsWith("TIER_") && t.gameObject.activeSelf) return t;
            return null;
        }

        static Transform ActiveFirstPersonTier(GameObject player)
        {
            Transform root = null;
            foreach (var t in player.GetComponentsInChildren<Transform>(true))
                if (t.name == "FirstPersonRig") { root = t; break; }
            if (root == null) return null;
            foreach (Transform t in root)
                if (t.name.StartsWith("TIER_") && t.gameObject.activeSelf) return t;
            return null;
        }

        [UnityTest]
        public IEnumerator BodyPrefab_HasAllThreeTiers_ExactlyOneActive()
        {
            yield return null;

            Transform body = BodyRoot(_player);
            Assert.IsNotNull(body, "ThirdPersonBody not found under the Player prefab.");

            int total = 0, active = 0;
            foreach (Transform t in body)
                if (t.name.StartsWith("TIER_")) { total++; if (t.gameObject.activeSelf) active++; }

            Assert.AreEqual(3, total, "expected TIER_Light/Medium/Heavy under ThirdPersonBody");
            Assert.AreEqual(1, active, "exactly one tier body may be active at a time");
        }

[UnityTest]
                public IEnumerator ApplyLoadout_SwapsTierBody_AndReResolvesAnimator()
        {
            yield return null;

            foreach (string tier in Tiers)
            {
                var loadout = new Loadout { armor = tier };
                _avatar.ApplyLoadout(loadout);
                yield return null;

                Transform active = ActiveTier(_player);
                Assert.IsNotNull(active, "no tier active after applying " + tier);
                Assert.AreEqual("TIER_Heavy", active.name,
                    tier + " must reuse the approved Heavy/Breaker third-person body");

                Transform firstPerson = ActiveFirstPersonTier(_player);
                Assert.IsNotNull(firstPerson,
                    "no first-person tier active after applying " + tier);
                Assert.AreEqual("TIER_Light", firstPerson.name,
                    tier + " must reuse the approved Light first-person arms");

                // Exactly one, still.
                int activeCount = 0;
                foreach (Transform t in BodyRoot(_player))
                    if (t.name.StartsWith("TIER_") && t.gameObject.activeSelf) activeCount++;
                Assert.AreEqual(1, activeCount, "more than one tier active after " + tier);

                // The animation driver must be bound to the body that is on screen,
                // not to whichever tier sorts first in the hierarchy.
                var driver = _player.GetComponent<PlayerAnimationDriver>();
                Assert.IsNotNull(driver.thirdPersonAnimator,
                    "3P animator unresolved after " + tier);
                Assert.IsTrue(driver.thirdPersonAnimator.transform.IsChildOf(active),
                    "3P animator is bound outside the active tier after " + tier);
                Assert.IsNotNull(driver.firstPersonAnimator,
                    "1P animator unresolved after " + tier);
                Assert.IsTrue(driver.firstPersonAnimator.transform.IsChildOf(firstPerson),
                    "1P animator is not bound to the shared Light tier after " + tier);

                // The 3P weapon socket must live under the active tier too, or the
                // weapon renders on a hidden body.
                var vmc = _player.GetComponent<ViewmodelController>();
                Assert.IsNotNull(vmc.weaponSocket3P,
                    "3P weapon socket unresolved after " + tier);
                Assert.IsTrue(vmc.weaponSocket3P.IsChildOf(active),
                    "3P weapon socket is bound outside the active tier after " + tier);
                Assert.IsNotNull(vmc.viewmodelSocket,
                    "1P weapon socket unresolved after " + tier);
                Assert.IsTrue(vmc.viewmodelSocket.IsChildOf(firstPerson),
                    "1P weapon socket is not bound to the shared Light tier after " + tier);

                // The jetpack follows the visible presentation skeleton, even when
                // gameplay armor uses a different tier under the shared-body policy.
                var jetpack = _player.GetComponent<JetpackVisualController>();
                Assert.IsNotNull(jetpack,
                    "Player prefab has no JetpackVisualController.");
                Assert.IsTrue(jetpack.JetpackRoot.gameObject.activeInHierarchy,
                    "jetpack is hidden after applying " + tier);
                Assert.IsTrue(jetpack.JetpackRoot.IsChildOf(active),
                    "jetpack mounted to an inactive gameplay-tier body after applying " +
                    tier);
            }
        }

        /// <summary>
        /// Team colour must be a runtime value, not a baked material — so that
        /// changing the palette never needs a re-forge and a team that does not exist
        /// yet still works. Checks the paint lands on every tier, including the two
        /// that are switched off, and that it tracks the team rather than the asset.
        /// </summary>
        [UnityTest]
        public IEnumerator TeamPaint_AppliesToAllTiers_AndFollowsTeam()
        {
            yield return null;

            var avc = _player.GetComponent<ArmorVisualController>();
            Assert.IsNotNull(avc, "Player prefab has no ArmorVisualController.");
            int paintId = Shader.PropertyToID("_PaintColor");
            int secondaryId = Shader.PropertyToID("_SecondaryPaintColor");
            int markingId = Shader.PropertyToID("_MarkingColor");
            int controlId = Shader.PropertyToID("_ArmorControl");
            
            int baseColorMapId = Shader.PropertyToID("_BaseColorMap");
            int normalId = Shader.PropertyToID("_Normal");
            int baseMapId = Shader.PropertyToID("_BaseMap");
            int bumpMapId = Shader.PropertyToID("_BumpMap");
            int metallicMapId = Shader.PropertyToID("_MetallicGlossMap");
            int occlusionMapId = Shader.PropertyToID("_OcclusionMap");

            foreach (Team team in new[] { Team.Alpha, Team.Beta })
            {
                _avatar.team = team;
                avc.ApplyTeamPaint();
                yield return null;

                ArtDirectionProfile profile = Resources.Load<ArtDirectionProfile>(
                    "Data/Presentation/ArtDirection");
                Color want = profile.ArmorPrimary(team);
                Color wantSecondary = profile.ArmorSecondary(team);
                Color wantMarking = profile.ArmorMarking(team);
                int checkedMaterialSlots = 0;
                int checkedPanelSlots = 0;
                var mpb = new MaterialPropertyBlock();

                foreach (Transform tier in BodyRoot(_player))
                {
                    if (!tier.name.StartsWith("TIER_")) continue;
                    foreach (var r in tier.GetComponentsInChildren<Renderer>(true))
                    {
                        // Weapons keep their own materials.
                        bool underSocket = false;
                        for (Transform p = r.transform; p != null; p = p.parent)
                            if (p.name == "WeaponSocket_R") { underSocket = true; break; }
                        if (underSocket) continue;

                        Assert.IsTrue(r.HasPropertyBlock(),
                            "no property block on " + r.name + " for " + team);
                        for (int materialIndex = 0;
                             materialIndex < r.sharedMaterials.Length;
                             materialIndex++)
                        {
                            Material material = r.sharedMaterials[materialIndex];
                            bool hunterPanel = material != null &&
                                material.name.IndexOf("Hunter_Panel",
                                    System.StringComparison.OrdinalIgnoreCase) >= 0;
                            if (hunterPanel)
                            {
                                mpb.Clear();
                                r.GetPropertyBlock(mpb, materialIndex);
                                string faction = team == Team.Alpha ? "Gale" : "Forge";
                                Assert.AreEqual("T_Hunter_Panels_" + faction + "_BaseColor",
                                    mpb.GetTexture(baseMapId)?.name,
                                    "wrong Hunter panel base map on " + r.name);
                                Assert.AreEqual("T_Hunter_Panels_" + faction + "_NormalGL",
                                    mpb.GetTexture(bumpMapId)?.name,
                                    "wrong Hunter panel normal on " + r.name);
                                Assert.AreEqual(
                                    "T_Hunter_Panels_" + faction + "_MetallicSmoothness",
                                    mpb.GetTexture(metallicMapId)?.name,
                                    "wrong Hunter panel metallic/smoothness on " + r.name);
                                Assert.AreEqual("T_Hunter_Panels_" + faction + "_Occlusion",
                                    mpb.GetTexture(occlusionMapId)?.name,
                                    "wrong Hunter panel occlusion on " + r.name);
                                checkedPanelSlots++;
                                continue;
                            }
                            if (material == null || !material.HasProperty(paintId))
                                continue;

                            mpb.Clear();
                            r.GetPropertyBlock(mpb, materialIndex);
                            Color got = mpb.GetColor(paintId);
                            Color gotSecondary = mpb.GetColor(secondaryId);
                            Color gotMarking = mpb.GetColor(markingId);
                            Assert.AreEqual(want.r, got.r, 0.001f,
                                "paint R on " + r.name + " / " + team);
                            Assert.AreEqual(want.g, got.g, 0.001f,
                                "paint G on " + r.name + " / " + team);
                            Assert.AreEqual(want.b, got.b, 0.001f,
                                "paint B on " + r.name + " / " + team);
                            Assert.AreEqual(wantSecondary.r, gotSecondary.r, 0.001f,
                                "secondary R on " + r.name + " / " + team);
                            Assert.AreEqual(wantSecondary.g, gotSecondary.g, 0.001f,
                                "secondary G on " + r.name + " / " + team);
                            Assert.AreEqual(wantSecondary.b, gotSecondary.b, 0.001f,
                                "secondary B on " + r.name + " / " + team);
                            Assert.AreEqual(wantMarking.r, gotMarking.r, 0.001f,
                                "marking R on " + r.name + " / " + team);
                            Assert.IsNotNull(mpb.GetTexture(controlId),
                                "armor control missing on " + r.name + " slot " +
                                materialIndex);

                            bool hunterBodySlot = tier.name == "TIER_Light" &&
                                material.name.IndexOf(
                                    "Hunter_Donor",
                                    System.StringComparison.OrdinalIgnoreCase) < 0;
                            if (hunterBodySlot)
                            {
                                string faction = team == Team.Alpha ? "Gale" : "Forge";
                                Assert.AreEqual(
                                    "T_Hunter_ArmorControl_" + faction,
                                    mpb.GetTexture(controlId).name,
                                    "wrong Hunter team control map on " + r.name);
                                Assert.IsNotNull(mpb.GetTexture(baseColorMapId),
                                    "Hunter team base paint missing on " + r.name);
                                Assert.AreEqual(
                                    "T_Hunter_BaseColor_" + faction +
                                    "Paint_AuthoredV2",
                                    mpb.GetTexture(baseColorMapId).name,
                                    "wrong Hunter team base paint on " + r.name);

                                Assert.IsNotNull(mpb.GetTexture(normalId),
                                    "Hunter tattoo normal missing on " + r.name);
                                Assert.AreEqual(
                                    "T_Hunter_NormalGL_" + faction + "Tattoo",
                                    mpb.GetTexture(normalId).name,
                                    "wrong Hunter team tattoo normal on " + r.name);
                            }
                            bool hunterDonorSlot =
                                tier.name == "TIER_Light" &&
                                material.name.IndexOf(
                                    "Hunter_Donor",
                                    System.StringComparison.OrdinalIgnoreCase) >= 0;
                            if (hunterDonorSlot)
                            {
                                string faction = team == Team.Alpha ? "Gale" : "Forge";
                                Assert.AreEqual(
                                    "T_TacticalHunter_" + faction + "_ArmorControl",
                                    mpb.GetTexture(controlId)?.name,
                                    "wrong Hunter-family donor control on " + r.name);
                                Assert.AreEqual(
                                    "T_TacticalHunter_BaseColor_" + faction + "Paint",
                                    mpb.GetTexture(baseColorMapId)?.name,
                                    "wrong Hunter-family donor base paint on " + r.name);
                                Assert.AreEqual(
                                    "T_TacticalHunter_" + faction + "_NormalGL",
                                    mpb.GetTexture(normalId)?.name,
                                    "wrong Hunter-family donor normal on " + r.name);
                            }
                            checkedMaterialSlots++;
                        }
                    }
                }
                Assert.Greater(checkedMaterialSlots, 0,
                    "no body material slots painted for " + team);
                // The approved 14:36 PBR-gate rollback uses the original continuous
                // Hunter shell and therefore has no separate retopology-panel slots.
                // If a future Light asset introduces authored panel renderers, the
                // assertions above still validate every one that is present.
            }
        }

        [UnityTest]
        public IEnumerator ApplyLoadout_MovesCameraRigToArmorEyeHeight()
        {
            yield return null;

            foreach (string tier in Tiers)
            {
                var armor = Resources.Load<ArmorDefinition>(TarsiegePaths.ArmorDir + tier);
                Assert.IsNotNull(armor, "armor asset missing: " + tier);

                _avatar.ApplyLoadout(new Loadout { armor = tier });
                yield return null;

                Assert.AreEqual(armor.eyeHeight, _avatar.cameraRig.localPosition.y, 0.001f,
                    "camera rig not at the armor's eye height for " + tier);
            }
        }
    }
}
