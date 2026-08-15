using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Tarsiege.Tests
{
    public class WeaponMechanicalAnimationTests
    {
        const string ArmsPath =
            "Assets/Resources/Prefabs/Character/TerraformerArms_1P.prefab";
        const string BodyPath =
            "Assets/Resources/Prefabs/Character/TerraformerBody_3P.prefab";

        static readonly string[] Ids =
        {
            "gun_spinfusor", "gun_grenade", "gun_blaster", "gun_plasma",
            "gun_chaingun", "gun_targeting", "gun_mortar", "gun_laser",
            "gun_repair",
        };

        /// <summary>
        /// Weapons that are DELIBERATELY still when not firing. Reviewer ruling on the
        /// blaster: "Blaster animation makes no sense. Kill it. It's waving back and
        /// forth." It has no moving assembly to sell, so it holds position and only
        /// responds to the shot. Firing motion is still required of it below — this
        /// exempts idle motion ONLY, and only for the ids listed here, so a weapon that
        /// goes accidentally inert still fails.
        ///
        /// gun_plasma joins for a different reason: "animate those [barrels] when
        /// firing". Its barrels are smooth cylinders whose long axis is the rotation
        /// axis, so axial spin is invisible by construction — the motion had to become
        /// opposed longitudinal travel, which only exists during a shot. Idle plasma is
        /// therefore still ON PURPOSE, not inert.
        /// </summary>
        static readonly HashSet<string> NoIdleMotion = new() { "gun_blaster", "gun_plasma" };

        static readonly Dictionary<string, WeaponMechanicalAnimator.MotionProfile> Profiles =
            new()
            {
                { "gun_spinfusor", WeaponMechanicalAnimator.MotionProfile.DiscLauncher },
                { "gun_grenade", WeaponMechanicalAnimator.MotionProfile.GrenadeLauncher },
                { "gun_blaster", WeaponMechanicalAnimator.MotionProfile.Blaster },
                { "gun_plasma", WeaponMechanicalAnimator.MotionProfile.Plasma },
                { "gun_chaingun", WeaponMechanicalAnimator.MotionProfile.Chaingun },
                { "gun_targeting", WeaponMechanicalAnimator.MotionProfile.TargetingLaser },
                { "gun_mortar", WeaponMechanicalAnimator.MotionProfile.Mortar },
                { "gun_laser", WeaponMechanicalAnimator.MotionProfile.LaserRifle },
                { "gun_repair", WeaponMechanicalAnimator.MotionProfile.RepairGun },
            };

        static readonly Dictionary<string, string[]> MovingPalette = new()
        {
            { "gun_spinfusor", new[] { "M_WF_DiscOrange", "M_WF_Copper" } },
            { "gun_grenade", new[] { "M_WF_AccentOchre", "M_WF_Copper", "M_WF_HeatMetal" } },
            { "gun_blaster", new[] { "M_WF_Copper", "M_WF_AccentOchre", "M_WF_Ceramic" } },
            { "gun_plasma", new[] { "M_WF_GlowCyan", "M_WF_Copper" } },
            { "gun_chaingun", new[] { "M_WF_HeatMetal", "M_WF_Copper", "M_WF_AccentOchre" } },
            { "gun_targeting", new[] { "M_WF_GlowTarget" } },
            { "gun_mortar", new[] { "M_WF_FieldOlive", "M_WF_HeatMetal", "M_WF_Copper" } },
            { "gun_laser", new[] { "M_WF_Copper", "M_WF_GlowCyan", "M_WF_AccentOchre" } },
            { "gun_repair", new[] { "M_WF_GlowRepair" } },
        };

        [Test]
        public void AllNineWeapons_HaveAuthoredMotionInEveryFirstAndThirdPersonTier()
        {
            ValidatePrefabContract(ArmsPath, "VM_");
            ValidatePrefabContract(BodyPath, "W3P_");
        }

        [Test]
        public void EveryWeapon_HasLargeDistinctIdleAndFiringPoseChanges()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(ArmsPath);
            GameObject instance = Object.Instantiate(prefab);
            try
            {
                foreach (string id in Ids)
                {
                    WeaponMechanicalAnimator motion = instance
                        .GetComponentsInChildren<WeaponMechanicalAnimator>(true)
                        .First(m => m.name == "VM_" + id);
                    motion.ResetPose();
                    PoseSnapshot rest = Snapshot(motion);

                    motion.PreviewPose(motion.idlePeriod * .25f, -1f);
                    float idleDelta = Delta(rest, Snapshot(motion));
                    if (NoIdleMotion.Contains(id))
                        Assert.Less(idleDelta, 3f,
                            id + " is on the deliberate no-idle list and must stay still " +
                            "until fired");
                    else
                        Assert.Greater(idleDelta, 3f,
                            id + " idle motion must visibly change translation, rotation or scale");

                    motion.ResetPose();
                    rest = Snapshot(motion);
                    motion.PreviewPose(0f, .16f);
                    float firingDelta = Delta(rest, Snapshot(motion));
                    Assert.Greater(firingDelta, 8f,
                        id + " firing motion must be substantially larger than a micro-animation");
                    Assert.Greater(firingDelta, idleDelta * 1.15f,
                        id + " firing silhouette must read more strongly than idle");
                    motion.ResetPose();
                }
            }
            finally
            {
                Object.DestroyImmediate(instance);
            }
        }

        [Test]
        public void FiringEvent_RoutesFromPresentationToMechanicalDriver()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(ArmsPath);
            GameObject instance = Object.Instantiate(prefab);
            try
            {
                foreach (string id in Ids)
                {
                    WeaponMechanicalAnimator motion = instance
                        .GetComponentsInChildren<WeaponMechanicalAnimator>(true)
                        .First(m => m.name == "VM_" + id);
                    Assert.IsFalse(motion.IsFiring, id);
                    motion.GetComponent<WeaponPresentation>().NotifyFired();
                    Assert.IsTrue(motion.IsFiring, id);
                }
            }
            finally
            {
                Object.DestroyImmediate(instance);
            }
        }

        [Test]
        public void MovingAssemblies_UseHighContrastFamilyMaterials()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(ArmsPath);
            foreach (string id in Ids)
            {
                WeaponMechanicalAnimator motion = prefab
                    .GetComponentsInChildren<WeaponMechanicalAnimator>(true)
                    .First(m => m.name == "VM_" + id);
                HashSet<string> materials = motion.primaryPart
                    .GetComponentsInChildren<Renderer>(true)
                    .Concat(motion.secondaryPart.GetComponentsInChildren<Renderer>(true))
                    .SelectMany(r => r.sharedMaterials)
                    .Where(m => m != null).Select(m => m.name).ToHashSet();
                Assert.IsTrue(MovingPalette[id].Any(materials.Contains),
                    id + " moving parts lack their authored contrast/function material: " +
                    string.Join(", ", materials));
                Assert.IsFalse(materials.All(m => m == "M_WF_Graphite" ||
                                                  m == "M_WF_PanelNavy"),
                    id + " moving assembly is hidden in dark shell materials");
            }
        }

        static void ValidatePrefabContract(string path, string prefix)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            Assert.IsNotNull(prefab, path);
            foreach (string id in Ids)
            {
                WeaponMechanicalAnimator[] drivers = prefab
                    .GetComponentsInChildren<WeaponMechanicalAnimator>(true)
                    .Where(m => m.name == prefix + id).ToArray();
                Assert.AreEqual(3, drivers.Length, path + " / " + id);
                foreach (WeaponMechanicalAnimator driver in drivers)
                {
                    Assert.AreEqual(id, driver.weaponId, driver.name);
                    Assert.AreEqual(Profiles[id], driver.profile, driver.name);
                    Assert.IsTrue(driver.HasReadableContract, driver.name);
                    Assert.IsNotNull(driver.primaryPart, driver.name);
                    Assert.IsNotNull(driver.secondaryPart, driver.name);
                    Assert.AreNotSame(driver.primaryPart, driver.secondaryPart, driver.name);
                    Assert.IsTrue(driver.primaryPart.IsChildOf(driver.transform), driver.name);
                    Assert.IsTrue(driver.secondaryPart.IsChildOf(driver.transform), driver.name);
                }
            }
        }

        readonly struct PoseSnapshot
        {
            public readonly Vector3 primaryPosition;
            public readonly Quaternion primaryRotation;
            public readonly Vector3 primaryScale;
            public readonly Vector3 secondaryPosition;
            public readonly Quaternion secondaryRotation;
            public readonly Vector3 secondaryScale;

            public PoseSnapshot(WeaponMechanicalAnimator motion)
            {
                primaryPosition = motion.primaryPart.position;
                primaryRotation = motion.primaryPart.rotation;
                primaryScale = motion.primaryPart.lossyScale;
                secondaryPosition = motion.secondaryPart.position;
                secondaryRotation = motion.secondaryPart.rotation;
                secondaryScale = motion.secondaryPart.lossyScale;
            }
        }

        static PoseSnapshot Snapshot(WeaponMechanicalAnimator motion) => new(motion);

        static float Delta(PoseSnapshot a, PoseSnapshot b) =>
            Vector3.Distance(a.primaryPosition, b.primaryPosition) * 180f +
            Quaternion.Angle(a.primaryRotation, b.primaryRotation) +
            Vector3.Distance(a.primaryScale, b.primaryScale) * 80f +
            Vector3.Distance(a.secondaryPosition, b.secondaryPosition) * 180f +
            Quaternion.Angle(a.secondaryRotation, b.secondaryRotation) +
            Vector3.Distance(a.secondaryScale, b.secondaryScale) * 80f;
    }
}
