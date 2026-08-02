using UnityEngine;

namespace Tarsiege
{
    public enum DamageType
    {
        Kinetic,
        Explosive,
        Energy,
        Plasma
    }

    public struct DamageInfo
    {
        public float amount;
        public DamageType type;
        /// <summary>Impulse in N·s. Receivers divide by their own mass to get ΔV.</summary>
        public Vector3 impulse;
        public Vector3 hitPoint;
        public GameObject source;
        public Team sourceTeam;
        public bool selfInflicted;
        /// <summary>
        /// Extra fractional damage vs <see cref="HealthCategory.BaseObject"/> targets
        /// (0 = none, 1 = double, 2 = triple). Applied in Health.ApplyDamage on top of
        /// the category type multiplier; other categories are unaffected. Siege
        /// weapons (Mortar) set this via ProjectileWeaponDef.bonusVsStructures.
        /// </summary>
        public float bonusVsStructures;
    }
}
