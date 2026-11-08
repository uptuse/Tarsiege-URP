using System.Collections.Generic;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// PN-lite homing missile: RotateTowards a lead-predicted aim point at
    /// homingTurnRate while accelerating to maxSpeed. 8 s fuel, proximity fuse,
    /// flare-seducible (P=0.8, one roll per flare). Pooled: Launch re-initializes.
    /// </summary>
    public class HomingMissile : MonoBehaviour
    {
        [Tooltip("Set by ProjectileWeaponDef.Fire before Launch.")]
        [System.NonSerialized] public ProjectileWeaponDef def;

        [Tooltip("FX prefab name spawned on detonation.")]
        public string explosionFxName = "FX_Explosion_M";
        public float fuelSeconds = 8f;
        public float proximityRadius = 2.5f;
        public float flareDetonateRadius = 3f;
        public float flareScanRange = 25f;
        public float flareConeDegrees = 45f;
        public float flareSeductionChance = 0.8f;

        Vector3 _velocity;
        TargetableEntity _target;
        Flare _flareTarget;
        GameObject _owner;
        Transform _ownerRoot;
        Team _team;
        float _launchTime;
        bool _detonated;
        TrailRenderer _trail;
        readonly HashSet<Flare> _seducedRolls = new HashSet<Flare>();

        public void Launch(in FireContext ctx, TargetableEntity target)
        {
            _target = target;
            _flareTarget = null;
            _seducedRolls.Clear();
            _owner = ctx.owner;
            _ownerRoot = ctx.owner != null ? ctx.owner.transform.root : null;
            _team = ctx.team;
            _launchTime = Time.time;
            _detonated = false;

            float speed = def != null ? def.muzzleSpeed : 70f;
            float inherit = def != null ? def.inheritFactor : 0f;
            Vector3 dir = ctx.direction.sqrMagnitude > 1e-6f ? ctx.direction.normalized : Vector3.forward;
            _velocity = dir * speed + ctx.shooterVelocity * inherit;

            if (_velocity.sqrMagnitude > 1e-4f)
                transform.rotation = Quaternion.LookRotation(_velocity.normalized);

            if (_trail == null) _trail = GetComponentInChildren<TrailRenderer>();
            if (_trail != null) _trail.Clear();

            ProjectileFlightFx flightFx = GetComponent<ProjectileFlightFx>();
            if (flightFx != null && ctx.HasVisualOrigin)
                flightFx.BeginAtVisualOrigin(ctx.VisualOrigin);
        }

        void Update()
        {
            if (_detonated) return;
            if (def == null)
            {
                ObjectPool.Return(gameObject);
                return;
            }
            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            if (Time.time - _launchTime > fuelSeconds)
            {
                Detonate(transform.position, null);
                return;
            }

            ScanFlares();

            // Steering.
            Vector3 aimPoint = Vector3.zero;
            bool hasAim = false;
            if (_flareTarget != null && _flareTarget.isActiveAndEnabled)
            {
                aimPoint = _flareTarget.transform.position;
                hasAim = true;
            }
            else
            {
                _flareTarget = null;
                if (_target != null && _target.IsAlive)
                {
                    float speedNow = Mathf.Max(_velocity.magnitude, 1f);
                    float eta = Vector3.Distance(transform.position, _target.AimPoint) / speedNow;
                    aimPoint = _target.AimPoint + _target.Velocity * eta;
                    hasAim = true;
                }
            }

            if (hasAim)
            {
                float speedNow = _velocity.magnitude;
                Vector3 desired = (aimPoint - transform.position).normalized * speedNow;
                _velocity = Vector3.RotateTowards(_velocity, desired,
                    def.homingTurnRate * Mathf.Deg2Rad * dt, float.MaxValue);
            }

            float newSpeed = Mathf.Min(_velocity.magnitude + def.homingAccel * dt, def.maxSpeed);
            if (_velocity.sqrMagnitude > 1e-6f)
                _velocity = _velocity.normalized * newSpeed;

            // Sweep move.
            Vector3 prev = transform.position;
            Vector3 next = prev + _velocity * dt;
            bool ignoreOwner = Time.time - _launchTime < 0.15f;
            if (ProjectileSweep.Sweep(prev, next, def.projectileRadius, _ownerRoot,
                    ignoreOwner, _team, out RaycastHit hit))
            {
                Detonate(hit.point, hit.collider);
                return;
            }
            transform.position = next;
            if (_velocity.sqrMagnitude > 1e-4f)
                transform.rotation = Quaternion.LookRotation(_velocity.normalized);

            // Proximity fuses.
            if (_flareTarget != null && _flareTarget.isActiveAndEnabled &&
                Vector3.Distance(transform.position, _flareTarget.transform.position) < flareDetonateRadius)
            {
                Detonate(transform.position, null);
                return;
            }
            if (_flareTarget == null && _target != null && _target.IsAlive &&
                Vector3.Distance(transform.position, _target.AimPoint) < proximityRadius)
            {
                Detonate(transform.position, null);
            }
        }

        void ScanFlares()
        {
            if (_flareTarget != null) return;
            var flares = RegistryOf<Flare>.Items;
            for (int i = 0; i < flares.Count; i++)
            {
                Flare flare = flares[i];
                if (flare == null || !flare.isActiveAndEnabled) continue;
                Vector3 to = flare.transform.position - transform.position;
                if (to.magnitude > flareScanRange) continue;
                if (Vector3.Angle(_velocity, to) > flareConeDegrees) continue;

                if (_seducedRolls.Add(flare)) // one-time roll per flare
                {
                    if (Random.value < flareSeductionChance)
                    {
                        _flareTarget = flare;
                        return;
                    }
                }
            }
        }

        void Detonate(Vector3 point, Collider hitCollider)
        {
            if (_detonated) return;
            _detonated = true;

            float damage = def != null ? def.damage : 110f;
            float splash = def != null ? def.splashRadius : 5f;
            float impulse = def != null ? def.impulseNs : 2000f;
            DamageType type = def != null ? def.damageType : DamageType.Explosive;

            if (splash > 0f)
            {
                Explosion.Apply(point, damage, splash, impulse, type, _team, _owner,
                    def != null ? def.bonusVsStructures : 0f);
            }
            else if (hitCollider != null)
            {
                var health = hitCollider.GetComponentInParent<Health>();
                if (health != null && !FriendlyFire.BlocksDamage(_owner, _team, health))
                {
                    Vector3 vdir = _velocity.sqrMagnitude > 1e-4f ? _velocity.normalized : transform.forward;
                    bool self = _ownerRoot != null && health.transform.root == _ownerRoot;
                    health.ApplyDamage(new DamageInfo
                    {
                        amount = damage,
                        type = type,
                        impulse = vdir * impulse,
                        hitPoint = point,
                        source = _owner,
                        sourceTeam = _team,
                        selfInflicted = self
                    });
                }
            }

            FxUtil.Spawn(explosionFxName, point, Quaternion.identity, 3f);
            ObjectPool.Return(gameObject);
        }
    }
}
