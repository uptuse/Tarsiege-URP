using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Base ScriptableObject for all weapon definitions. Concrete behaviour lives in
    /// ProjectileWeaponDef / HitscanWeaponDef / BeamWeaponDef / DeployableWeaponDef.
    /// </summary>
    public class WeaponDefinition : ScriptableObject
    {
        [Header("Identity")]
        public string displayName = "Weapon";
        [Tooltip("Resources asset name, e.g. 'Spinfusor'.")]
        public string weaponId = "";
        [Tooltip("HUD reticle id for this weapon.")]
        public string reticleId = "default";

        [Header("Firing")]
        public float fireInterval = 1f;
        [Tooltip("0 = no energy cost.")]
        public float energyCostPerShot = 0f;

        [Header("Ammo")]
        [Tooltip("Empty string = infinite ammo.")]
        public string ammoType = "";
        public int maxAmmo = 0;
        public int ammoPerShot = 1;

        [Header("Viewmodel")]
        [Tooltip("Viewmodel id resolved by ViewmodelController (e.g. 'tf_weapon_a', " +
                 "'tf_sniper_a', 'weapon_spinfusor', 'weapon_generic'). Empty = " +
                 "fall back to the built-in weaponId mapping; weapons with no " +
                 "viewmodel (grenade/mine/vehicle) stay empty.")]
        public string viewmodelId = "";

        [Header("Feel")]
        [Tooltip("Fraction of shooter velocity inherited by projectiles (the Tribes feel).")]
        public float inheritFactor = 0f;
        public GameObject muzzleFlashPrefab;   // nullable
        public Object fireSound;               // nullable; Presentation casts to AudioClip
        // Round-robin fire variants (base + AudioForge _v1.._v3), wired by AssetForge
        // from fireSound's asset path. Presentation picks one per shot; fireSound stays
        // the canonical clip for loops (beam cue) and anything that wants one file.
        public Object[] fireSoundVariants;     // nullable; Presentation casts entries

        public virtual bool IsAutomatic => false;

        public virtual void Fire(in FireContext ctx) { }
    }
}
