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
                    profile = WeaponMechanicalAnimator.MotionProfile.Blaster;
                    primary = model;
                    secondary = EnsureMarker(weaponNode);
                    duration = .56f; period = 1.65f; idleMove = .009f;
                    idleTurn = 9f; recoil = .135f; idleSpin = 0f; firingSpin = 0f;
                    break;
                case "gun_blaster":
                    profile = WeaponMechanicalAnimator.MotionProfile.Blaster;
                    // The replacement plasma rifle exposes the body and sight as two
                    // render nodes. Recoil the complete model so neither part detaches.
                    primary = model;
                    secondary = Find(model, "Object017");
                    duration = .28f; period = 1.25f; idleMove = .009f;
                    idleTurn = 7f; recoil = .078f; idleSpin = 0f; firingSpin = 0f;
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
                    duration = .24f; period = 1.1f; idleMove = .005f;
                    idleTurn = 4f; recoil = .05f; idleSpin = 42f; firingSpin = 1560f;
                    break;
                case "gun_targeting":
                    profile = WeaponMechanicalAnimator.MotionProfile.TargetingLaser;
                    primary = Find(model, "Cylinder.004");
                    secondary = Find(model, "Cylinder.005");
                    duration = .24f; period = 1.35f; idleMove = .011f;
                    idleTurn = 7f; recoil = .06f; idleSpin = 65f; firingSpin = 920f;
                    break;
                case "gun_mortar":
                    profile = WeaponMechanicalAnimator.MotionProfile.Blaster;
                    primary = model;
                    secondary = EnsureMarker(weaponNode);
                    duration = .68f; period = 2f; idleMove = .009f;
                    idleTurn = 5f; recoil = .155f; idleSpin = 14f; firingSpin = 620f;
                    break;
                case "gun_laser":
                    profile = WeaponMechanicalAnimator.MotionProfile.Blaster;
                    primary = model;
                    secondary = EnsureMarker(weaponNode);
                    duration = .40f; period = 1.55f; idleMove = .009f;
                    idleTurn = 6f; recoil = .115f; idleSpin = 24f; firingSpin = 760f;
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
            // Downloaded replacements use their authored material sets. Motion contrast
            // must not repaint their animated geometry.
            if (weaponId != "gun_spinfusor" && weaponId != "gun_grenade" &&
                weaponId != "gun_chaingun" && weaponId != "gun_mortar" &&
                weaponId != "gun_laser" && weaponId != "gun_blaster")
                LockedWeaponMaterialForge.ApplyMotionContrast(weaponId, primary, secondary);
            Debug.Log($"[WeaponMotion] {weaponId}: {primary.name} + {secondary.name}");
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
