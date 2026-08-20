using System;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>Assigns a deliberate moving assembly and motion scale to every gun.</summary>
    internal static class LockedWeaponMotionForge
    {
        internal static void Apply(string weaponId, Transform weaponNode, Transform model)
        {
            Transform primary = null;
            Transform secondary = null;
            WeaponMechanicalAnimator.MotionProfile profile = default;
            float duration = .35f;
            float period = 1.8f;
            float idleMove = .008f;
            float idleTurn = 6f;
            float recoil = .08f;
            float idleSpin = 35f;
            float firingSpin = 900f;

            switch (weaponId)
            {
                case "gun_spinfusor":
                    profile = WeaponMechanicalAnimator.MotionProfile.DiscLauncher;
                    primary = Find(model, "DiscProjectile");
                    secondary = Find(model, "DiscTopRailRecoil");
                    duration = .72f; period = 2.2f; idleMove = .005f;
                    idleTurn = 4f; recoil = .105f; idleSpin = 105f; firingSpin = 1280f;
                    break;
                case "gun_grenade":
                    // The imported MGL is a single authored mesh. Earlier builds added a
                    // second procedural drum and breech on top of it; those were the stray
                    // shapes visible in-game. Keep the donor silhouette intact and animate
                    // only a restrained whole-weapon recoil.
                    profile = WeaponMechanicalAnimator.MotionProfile.Blaster;
                    primary = model;
                    secondary = EnsureMarker(weaponNode);
                    duration = .56f; period = 2.15f; idleMove = .0035f;
                    idleTurn = 1.2f; recoil = .095f; idleSpin = 0f; firingSpin = 0f;
                    break;
                case "gun_blaster":
                    profile = WeaponMechanicalAnimator.MotionProfile.Blaster;
                    primary = model;
                    secondary = EnsureMarker(weaponNode);
                    duration = .28f; period = 1.25f; idleMove = .0032f;
                    idleTurn = 1.1f; recoil = .082f; idleSpin = 0f; firingSpin = 0f;
                    break;
                case "gun_plasma":
                    profile = WeaponMechanicalAnimator.MotionProfile.Plasma;
                    primary = Find(model, "NurbsPath");
                    secondary = Find(model, "NurbsPath.001");
                    duration = .34f; period = 1.15f; idleMove = .008f;
                    idleTurn = 5f; recoil = .09f; idleSpin = 55f; firingSpin = 980f;
                    break;
                case "gun_chaingun":
                    profile = WeaponMechanicalAnimator.MotionProfile.Blaster;
                    primary = model;
                    secondary = EnsureMarker(weaponNode);
                    duration = .24f; period = 1.1f; idleMove = .0011f;
                    idleTurn = .7f; recoil = .055f; idleSpin = 0f; firingSpin = 0f;
                    break;
                case "gun_targeting":
                    profile = WeaponMechanicalAnimator.MotionProfile.TargetingLaser;
                    primary = Find(model, "Cylinder.004");
                    secondary = Find(model, "Cylinder.005");
                    duration = .24f; period = 1.35f; idleMove = .011f;
                    idleTurn = 7f; recoil = .06f; idleSpin = 65f; firingSpin = 920f;
                    break;
                case "gun_mortar":
                    // As with the grenade launcher, the donor is a complete authored
                    // single-mesh weapon. Do not bolt primitive sleeves/vents onto it.
                    profile = WeaponMechanicalAnimator.MotionProfile.Blaster;
                    primary = model;
                    secondary = EnsureMarker(weaponNode);
                    duration = .68f; period = 2.8f; idleMove = .0030f;
                    idleTurn = .85f; recoil = .125f; idleSpin = 0f; firingSpin = 0f;
                    break;
                case "gun_laser":
                    profile = WeaponMechanicalAnimator.MotionProfile.Blaster;
                    primary = model;
                    secondary = EnsureMarker(weaponNode);
                    duration = .40f; period = 1.55f; idleMove = .0031f;
                    idleTurn = 1.0f; recoil = .085f; idleSpin = 0f; firingSpin = 0f;
                    break;
                case "gun_repair":
                    profile = WeaponMechanicalAnimator.MotionProfile.RepairGun;
                    primary = Find(model, "Cylinder.004");
                    secondary = Find(model, "Cylinder.005");
                    duration = .32f; period = 1.1f; idleMove = .012f;
                    idleTurn = 8f; recoil = .085f; idleSpin = 86f; firingSpin = 960f;
                    break;
                default:
                    return;
            }

            if (primary == null || secondary == null)
            {
                Debug.LogWarning($"[WeaponMotion] {weaponId}: moving assembly missing " +
                    $"({primary?.name ?? "primary"}, {secondary?.name ?? "secondary"})");
                return;
            }

            WeaponMechanicalAnimator animator =
                weaponNode.gameObject.AddComponent<WeaponMechanicalAnimator>();
            animator.Configure(weaponId, profile, primary, secondary, duration, period,
                idleMove, idleTurn, recoil, idleSpin, firingSpin);
            if (weaponId != "gun_spinfusor" && weaponId != "gun_grenade" &&
                weaponId != "gun_chaingun" && weaponId != "gun_mortar" &&
                weaponId != "gun_laser" && weaponId != "gun_blaster")
                LockedWeaponMaterialForge.ApplyMotionContrast(weaponId, primary, secondary);
            Debug.Log($"[WeaponMotion] {weaponId}: {profile} / {primary.name} + {secondary.name}");
        }

        static Transform Find(Transform root, string exactName)
        {
            foreach (Transform candidate in root.GetComponentsInChildren<Transform>(true))
                if (candidate.name.Equals(exactName, StringComparison.Ordinal))
                    return candidate;
            return null;
        }

        static Transform EnsureMarker(Transform weaponNode)
        {
            Transform marker = weaponNode.Find("MotionMarker");
            if (marker != null) return marker;
            var go = new GameObject("MotionMarker");
            go.transform.SetParent(weaponNode, false);
            return go.transform;
        }
    }
}
