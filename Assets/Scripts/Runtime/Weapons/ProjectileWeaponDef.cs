using System;
using Tarsiege.Simulation;
using UnityEngine;
using EntityId = Tarsiege.Simulation.EntityId;

namespace Tarsiege
{
    /// <summary>
    /// Data + spawn logic for all projectile weapons (Spinfusor, Blaster, Plasma,
    /// Grenade Launcher, Mortar, Missile Launcher, Hand Grenade).
    /// </summary>
    [CreateAssetMenu(menuName = "Let Gravity Wait/Weapons/Projectile Weapon")]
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
        [Tooltip("When enabled, fuseSeconds begins on the first solid impact instead of launch. " +
                 "Use for heavy ordnance that must bounce before arming.")]
        public bool fuseStartsOnFirstImpact = false;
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

            // C5 milestone 5. With a bound session AND a shooter that owns a projectile
            // collection, the shot becomes simulation state: a derived bit-50 entity, a
            // lifecycle spawn, and an absolute expiry tick. Every other composition —
            // unbound fixtures, turrets, vehicles, the homing missile (F7, not migrated) —
            // falls through to the pre-C5 pooled path below, unchanged.
            if (TryFireBound(ctx, velocity, dir)) return;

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

        /// <summary>
        /// The bound branch. Returns true when the shot became simulation state, false
        /// when this composition has no deterministic path and the caller must take the
        /// legacy one.
        ///
        /// <para><b>NEVER Instantiate OR STEP LEGACY INSIDE A BOUND SESSION</b> — the
        /// established branch discipline. Every condition below is a fact about the
        /// COMPOSITION, not a preference: no shooter entity means nothing to derive
        /// identity from, no projectile owner means nothing to capture the set, an unbound
        /// lifecycle means nothing to spawn through, and a homing weapon is F7's, not
        /// this milestone's. Any one of them false and the legacy path is not a fallback,
        /// it is the only correct path.</para>
        /// </summary>
        bool TryFireBound(in FireContext ctx, Vector3 velocity, Vector3 dir)
        {
            if (ctx.shooterEntity == 0UL || ctx.projectileOwner == null) return false;
            if (!ProjectileCatalog.IsMigrated(this)) return false;
            if (!ctx.projectileOwner.HasBoundProjectileLifecycle) return false;
            if (!WeaponTypeIds.TryFromLegacyWeaponId(weaponId, out StableContentId content))
                return false;

            if (!ctx.projectileOwner.TrySpawnBoundProjectile(
                    content.Value,
                    0,                      // pellet 0: this weapon class fires one body per shot
                    ctx.simTick,
                    ctx.origin,
                    Quaternion.LookRotation(dir),
                    out GameObject instance,
                    out EntityId entity,
                    out ulong launchSequence))
                return true;    // refused BY NAME — a refused shot is not a legacy shot

            var projectile = instance.GetComponent<Projectile>();
            if (projectile == null) projectile = instance.AddComponent<Projectile>();
            projectile.LaunchBound(
                this, ctx, velocity, entity, launchSequence, 0, content.Value,
                ctx.projectileOwner);
            return true;
        }
    }
}
