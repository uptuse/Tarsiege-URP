using UnityEngine;

namespace Tarsiege
{
    /// <summary>Team check for force-field pass-through: same team = friendly = pass.</summary>
    public static class ForceFieldTeamProbe
    {
        public static bool IsFriendly(Collider col, Team team)
        {
            if (col == null) return false;
            var health = col.GetComponentInParent<Health>();
            return health != null && health.team == team;
        }
    }

    /// <summary>
    /// Swept spherecast shared by Projectile and HomingMissile. Passes through the
    /// owner root (while ignoreOwner) and friendly force fields.
    /// </summary>
    public static class ProjectileSweep
    {
        public static bool Sweep(Vector3 from, Vector3 to, float radius, Transform ownerRoot,
            bool ignoreOwner, Team team, out RaycastHit hit)
        {
            hit = default;
            Vector3 delta = to - from;
            float dist = delta.magnitude;
            if (dist < 1e-5f) return false;
            Vector3 dir = delta / dist;

            Vector3 origin = from;
            float remaining = dist;
            for (int i = 0; i < 4 && remaining > 0f; i++)
            {
                if (!Physics.SphereCast(origin, radius, dir, out RaycastHit h, remaining,
                        GameLayers.ProjectileHitMask, QueryTriggerInteraction.Ignore))
                    return false;

                bool passThrough = false;
                if (ignoreOwner && ownerRoot != null && h.collider.transform.root == ownerRoot)
                    passThrough = true;
                else if (h.collider.gameObject.layer == GameLayers.ForceField &&
                         ForceFieldTeamProbe.IsFriendly(h.collider, team))
                    passThrough = true;

                if (!passThrough)
                {
                    hit = h;
                    return true;
                }

                float advance = h.distance + radius + 0.05f;
                origin += dir * advance;
                remaining -= advance;
            }
            return false;
        }
    }

    /// <summary>
    /// Manually integrated projectile: pos += v·dt, v.y −= g·dt, swept SphereCast
    /// collision, bounce/fuse/sticky rules, splash or direct damage on detonation.
    /// Pooled: Launch() fully re-initializes.
    /// </summary>
    public class Projectile : MonoBehaviour
    {
        [Tooltip("FX prefab name under Resources FX dir spawned on detonation.")]
        public string explosionFxName = "FX_Explosion_M";

        ProjectileWeaponDef _def;
        Vector3 _velocity;
        GameObject _owner;
        Transform _ownerRoot;
        Team _team;
        int _bouncesLeft;
        float _launchTime;
        float _fuseAt;      // <0 = no fuse
        float _dieAt;
        bool _resting;
        bool _detonated;
        TrailRenderer _trail;

        public Vector3 Velocity => _velocity;

        public void Launch(ProjectileWeaponDef def, in FireContext ctx, Vector3 velocity)
        {
            _def = def;
            _velocity = velocity;
            _owner = ctx.owner;
            _ownerRoot = ctx.owner != null ? ctx.owner.transform.root : null;
            _team = ctx.team;
            _bouncesLeft = def != null ? def.bounces : 0;
            _launchTime = Time.time;
            _fuseAt = def != null && def.fuseSeconds > 0f ? Time.time + def.fuseSeconds : -1f;
            float life = def != null && def.lifetime > 0f ? def.lifetime : 8f;
            _dieAt = Time.time + life;
            _resting = false;
            _detonated = false;

            if (_velocity.sqrMagnitude > 1e-4f)
                transform.rotation = Quaternion.LookRotation(_velocity.normalized);

            if (_trail == null) _trail = GetComponentInChildren<TrailRenderer>();
            if (_trail != null) _trail.Clear();
        }

        void Update()
        {
            if (_def == null || _detonated) return;
            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            if (_fuseAt > 0f && Time.time >= _fuseAt)
            {
                Detonate(transform.position, null, Vector3.up);
                return;
            }
            if (Time.time >= _dieAt)
            {
                Detonate(transform.position, null, Vector3.up);
                return;
            }
            if (_resting) return;

            _velocity.y -= _def.projectileGravity * dt;

            Vector3 prev = transform.position;
            Vector3 next = prev + _velocity * dt;
            bool ignoreOwner = Time.time - _launchTime < 0.15f;

            if (ProjectileSweep.Sweep(prev, next, _def.projectileRadius, _ownerRoot,
                    ignoreOwner, _team, out RaycastHit hit))
            {
                OnImpact(hit);
            }
            else
            {
                transform.position = next;
                if (_velocity.sqrMagnitude > 1e-4f)
                    transform.rotation = Quaternion.LookRotation(_velocity.normalized);
            }
        }

        void OnImpact(RaycastHit hit)
        {
            if (_def.sticky)
            {
                Rest(hit);
                return;
            }

            if (_def.fuseSeconds > 0f)
            {
                // Timed projectiles never impact-detonate: bounce while allowed, else rest.
                if (_bouncesLeft > 0) Bounce(hit);
                else Rest(hit);
                return;
            }

            bool damageable = hit.collider.GetComponentInParent<Health>() != null;
            if (damageable || _bouncesLeft <= 0)
                Detonate(hit.point, hit.collider, hit.normal);
            else
                Bounce(hit);
        }

        void Bounce(RaycastHit hit)
        {
            _bouncesLeft--;
            _velocity = Vector3.Reflect(_velocity, hit.normal) * _def.bounciness;
            transform.position = hit.point + hit.normal * (_def.projectileRadius + 0.02f);
        }

        void Rest(RaycastHit hit)
        {
            _resting = true;
            _velocity = Vector3.zero;
            transform.position = hit.point + hit.normal * _def.projectileRadius;
        }

        void Detonate(Vector3 point, Collider hitCollider, Vector3 normal)
        {
            if (_detonated) return;
            _detonated = true;

            if (_def.splashRadius > 0f)
            {
                Explosion.Apply(point + normal * 0.05f, _def.damage, _def.splashRadius,
                    _def.impulseNs, _def.damageType, _team, _owner, _def.bonusVsStructures);
            }
            else if (hitCollider != null)
            {
                Vector3 vdir = _velocity.sqrMagnitude > 1e-4f ? _velocity.normalized : transform.forward;
                Vector3 impulse = vdir * _def.impulseNs;

                var health = hitCollider.GetComponentInParent<Health>();
                if (health != null && !FriendlyFire.BlocksDamage(_owner, _team, health))
                {
                    bool self = _ownerRoot != null && health.transform.root == _ownerRoot;
                    health.ApplyDamage(new DamageInfo
                    {
                        amount = _def.damage,
                        type = _def.damageType,
                        impulse = impulse,
                        hitPoint = point,
                        source = _owner,
                        sourceTeam = _team,
                        selfInflicted = self,
                        bonusVsStructures = _def.bonusVsStructures
                    });
                }

                var receiver = hitCollider.GetComponentInParent<IImpulseReceiver>();
                if (receiver != null)
                {
                    receiver.AddImpulse(impulse, point);
                }
                else
                {
                    var rb = hitCollider.attachedRigidbody;
                    if (rb != null) rb.AddForce(impulse, ForceMode.Impulse);
                }
            }

            var impact = new ImpactContext(point, normal, _velocity,
                _def != null ? Mathf.Max(_def.damage, _def.impulseNs * 0.05f) : 0f,
                _team, ImpactPresentation.Classify(hitCollider), hitCollider);
            ImpactPresentation.Spawn(impact, explosionFxName);
            ObjectPool.Return(gameObject);
        }
    }
}
