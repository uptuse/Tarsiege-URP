using System;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Data + spawn logic for all projectile weapons (Spinfusor, Blaster, Plasma,
    /// Grenade Launcher, Mortar, Missile Launcher, Hand Grenade).
    /// </summary>
    [CreateAssetMenu(menuName = "Tarsiege/Weapons/Projectile Weapon")]
    public class ProjectileWeaponDef : WeaponDefinition
    {
        [Header("Projectile")]
        public float damage = 90f;
        public float splashRadius = 0f;
        public float impulseNs = 0f;
        public float muzzleSpeed = 80f;
        [Tooltip("0 = no gravity, 20 = ballistic.")]
        public float projectileGravity = 0f;
        public float lifetime = 8f;
        public int bounces = 0;
        public float bounciness = 1f;
        [Tooltip("0 = impact detonation; >0 = timed fuse from launch.")]
        public float fuseSeconds = 0f;
        public float projectileRadius = 0.15f;
        public bool sticky = false;
        public DamageType damageType = DamageType.Explosive;
        [Tooltip("Extra fractional damage vs BaseObject structures (0 = none, 2 = triple). " +
                 "Siege tuning knob: leaves anti-infantry damage untouched.")]
        public float bonusVsStructures = 0f;
        [Tooltip("Prefab name under Resources/" + "Prefabs/Projectiles/")]
        public string projectilePrefabName = "";
        [Tooltip("Refires at fireInterval while held.")]
        public bool automatic = false;

        [Header("Homing (Missile Launcher)")]
        public bool homing = false;
        public float homingTurnRate = 90f;   // deg/s
        public float homingAccel = 40f;      // m/s²
        public float maxSpeed = 110f;

        [NonSerialized] GameObject _prefab;
        [NonSerialized] bool _prefabLoaded;
        [NonSerialized] bool _warnedMissing;

        public override bool IsAutomatic => automatic;

        GameObject LoadPrefab()
        {
            if (!_prefabLoaded)
            {
                _prefab = Resources.Load<GameObject>(TarsiegePaths.ProjectilePrefabDir + projectilePrefabName);
                _prefabLoaded = true;
            }
            return _prefab;
        }

        public override void Fire(in FireContext ctx)
        {
            GameObject prefab = LoadPrefab();
            if (prefab == null)
            {
                if (!_warnedMissing)
                {
                    _warnedMissing = true;
                    Debug.LogWarning($"[{name}] Missing projectile prefab " +
                        $"'{TarsiegePaths.ProjectilePrefabDir}{projectilePrefabName}'");
                }
                return;
            }

            Vector3 dir = ctx.direction.sqrMagnitude > 1e-6f ? ctx.direction.normalized : Vector3.forward;
            // THE Tribes line: projectiles inherit shooter velocity.
            Vector3 velocity = dir * muzzleSpeed + ctx.shooterVelocity * inheritFactor;

            GameObject go = ObjectPool.Rent(prefab, ctx.origin, Quaternion.LookRotation(dir));
            if (go == null) return;

            if (homing && ctx.lockTarget != null)
            {
                var missile = go.GetComponent<HomingMissile>();
                if (missile == null) missile = go.AddComponent<HomingMissile>();
                missile.def = this;
                missile.Launch(ctx, ctx.lockTarget);
            }
            else
            {
                var projectile = go.GetComponent<Projectile>();
                if (projectile == null) projectile = go.AddComponent<Projectile>();
                projectile.Launch(this, ctx, velocity);
            }
        }
    }
}
