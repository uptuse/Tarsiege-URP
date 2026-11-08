using UnityEngine;

namespace Tarsiege
{
    public enum TargetPreference
    {
        Any,
        PreferFlyers,
        PreferVehicles,
        VehiclesOnly
    }

    /// <summary>
    /// Data for one base-turret barrel type (AA / Plasma / Mortar / Missile).
    /// Shared yaw/pitch mount behaviour lives in BaseTurret; targeting in TurretBrain.
    /// </summary>
    [CreateAssetMenu(menuName = "Let Gravity Wait/Sentry Barrel Definition")]
    public class TurretBarrelDef : ScriptableObject
    {
        [Header("Identity")]
        public string displayName = "Sentry Barrel";
        public string barrelId = "AABarrel";

        [Header("Firing")]
        public ProjectileWeaponDef projectile;
        public float range = 250f;
        public float fireInterval = 1.2f;
        public float energyPerShot = 8f;

        [Header("Traverse")]
        public float traverseYawSpeed = 120f;  // deg/s
        public float pitchSpeed = 80f;         // deg/s
        public float minPitch = -15f;          // deg (elevation)
        public float maxPitch = 85f;
        public float aimToleranceDegrees = 3f;

        [Header("Targeting")]
        public TargetPreference preference = TargetPreference.Any;
        public float preferenceMultiplier = 3f;
        [Tooltip("Mortar-style indirect fire: aim via low ballistic arc.")]
        public bool useBallisticArc = false;
        [Tooltip("Targets closer than this are ignored (mortar dead zone).")]
        public float minRange = 0f;
    }
}
