using System;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Hitscan weapons: Chaingun (auto, spinup, blooming spread), Laser Rifle
    /// (energy-scaled), Shocklance (short range, backstab ×2).
    /// Spread/spinup state lives in WeaponController; current spread arrives via ctx.
    /// </summary>
    [CreateAssetMenu(menuName = "Tarsiege/Weapons/Hitscan Weapon")]
    public class HitscanWeaponDef : WeaponDefinition
    {
        [Header("Hitscan")]
        public float damage = 11f;
        public DamageType damageType = DamageType.Kinetic;
        public float impulseNs = 20f;
        public float range = 1000f;
        public int pelletCount = 1;

        [Header("Auto / spread")]
        public bool automatic = false;
        public float spinupSeconds = 0f;
        [Tooltip("Base spread in degrees.")]
        public float spreadDegrees = 0f;
        [Tooltip("Spread growth (deg/s) while firing is sustained.")]
        public float spreadBloomPerSecond = 0f;
        [Tooltip("Spread recovery (deg/s) while not firing.")]
        public float spreadDecayPerSecond = 4f;
        [Tooltip("Upper clamp for bloomed spread.")]
        public float maxSpreadDegrees = 3f;

        [Header("Laser (energy-scaled)")]
        [Tooltip("Laser: damage = 20 + 0.8 × current energy, drains ALL energy.")]
        public bool energyScaled = false;
        public float minEnergyToFire = 15f;

        [Header("Shocklance")]
        [Tooltip("Double damage when the attacker is in the target's rear 120° arc.")]
        public bool backstab = false;

        [Header("FX")]
        public string tracerFxName = "FX_Tracer";
        public string impactFxName = "FX_Impact";

        public override bool IsAutomatic => automatic;

        /// <summary>Current spread given accumulated bloom (WeaponController owns bloom).</summary>
        public float GetSpread(float bloom)
        {
            float s = spreadDegrees + Mathf.Max(0f, bloom);
            return maxSpreadDegrees > 0f ? Mathf.Min(s, maxSpreadDegrees) : s;
        }

        public override void Fire(in FireContext ctx)
        {
            float dmg = damage;
            if (energyScaled)
            {
                if (ctx.energyPool == null || ctx.energyPool.Value < minEnergyToFire) return;
                dmg = 20f + 0.8f * ctx.energyPool.Value;
                ctx.energyPool.ForceDrain(ctx.energyPool.Value); // drains everything
            }

            int pellets = Mathf.Max(1, pelletCount);
            for (int i = 0; i < pellets; i++)
            {
                Vector3 dir = SampleCone(ctx.direction, ctx.spreadDegrees);
                FireRay(ctx, dir, dmg);
            }
        }

        static Vector3 SampleCone(Vector3 forward, float spreadDeg)
        {
            if (forward.sqrMagnitude < 1e-6f) forward = Vector3.forward;
            forward.Normalize();
            if (spreadDeg <= 0f) return forward;
            Vector2 dev = UnityEngine.Random.insideUnitCircle * Mathf.Tan(spreadDeg * Mathf.Deg2Rad);
            return (Quaternion.LookRotation(forward) * new Vector3(dev.x, dev.y, 1f)).normalized;
        }

        void FireRay(in FireContext ctx, Vector3 dir, float dmg)
        {
            Transform ownerRoot = ctx.owner != null ? ctx.owner.transform.root : null;

            RaycastHit[] hits = Physics.RaycastAll(ctx.origin, dir, range,
                GameLayers.ProjectileHitMask, QueryTriggerInteraction.Ignore);
            Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));

            foreach (var hit in hits)
            {
                if (hit.collider == null) continue;
                if (ownerRoot != null && hit.collider.transform.root == ownerRoot) continue;
                if (hit.collider.gameObject.layer == GameLayers.ForceField &&
                    ForceFieldTeamProbe.IsFriendly(hit.collider, ctx.team)) continue;

                var health = hit.collider.GetComponentInParent<Health>();
                float finalDamage = dmg;
                if (backstab && health != null)
                {
                    Vector3 toAttacker = ctx.origin - health.transform.position;
                    if (Vector3.Angle(-health.transform.forward, toAttacker) < 60f)
                        finalDamage *= 2f;
                }

                Vector3 impulse = dir * impulseNs;
                if (health != null && !FriendlyFire.BlocksDamage(ctx.owner, ctx.team, health))
                {
                    health.ApplyDamage(new DamageInfo
                    {
                        amount = finalDamage,
                        type = damageType,
                        impulse = impulse,
                        hitPoint = hit.point,
                        source = ctx.owner,
                        sourceTeam = ctx.team,
                        selfInflicted = false
                    });
                }

                var receiver = hit.collider.GetComponentInParent<IImpulseReceiver>();
                if (receiver != null)
                {
                    receiver.AddImpulse(impulse, hit.point);
                }
                else
                {
                    var rb = hit.collider.attachedRigidbody;
                    if (rb != null) rb.AddForce(impulse, ForceMode.Impulse);
                }

                SpawnTracer(ctx.origin, hit.point);
                var impact = new ImpactContext(hit.point, hit.normal,
                    dir * Mathf.Max(1f, damage), damage, ctx.team,
                    ImpactPresentation.Classify(hit.collider), hit.collider);
                ImpactPresentation.Spawn(impact, impactFxName);
                return;
            }

            SpawnTracer(ctx.origin, ctx.origin + dir * range);
        }

        void SpawnTracer(Vector3 from, Vector3 to)
        {
            Vector3 delta = to - from;
            float dist = delta.magnitude;
            if (dist < 0.1f) return;
            GameObject go = FxUtil.Spawn(tracerFxName, (from + to) * 0.5f,
                Quaternion.LookRotation(delta / dist), 0.1f);
            if (go != null)
            {
                Vector3 s = go.transform.localScale;
                go.transform.localScale = new Vector3(s.x, s.y, dist);
            }
        }
    }
}
