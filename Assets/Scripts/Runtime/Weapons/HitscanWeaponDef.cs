using System;
using UnityEngine;
using Tarsiege.Simulation;
using EntityId = Tarsiege.Simulation.EntityId;

namespace Tarsiege
{
    /// <summary>
    /// Hitscan weapons: Chaingun (auto, spinup, blooming spread), Laser Rifle
    /// (energy-scaled), Shocklance (short range, backstab ×2).
    /// Spread/spinup state lives in WeaponController; current spread arrives via ctx.
    /// </summary>
    [CreateAssetMenu(menuName = "Let Gravity Wait/Weapons/Hitscan Weapon")]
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
                // Every pellet of one burst draws from the SAME stream, sequentially —
                // pellet i is NextUInt call i of one action, not i independent streams.
                // That is what makes the whole burst reproducible from one
                // (entity, action) pair, which is what a correction has to replay.
                Vector3 dir = SampleCone(ctx, ctx.direction, ctx.spreadDegrees);
                FireRay(ctx, dir, dmg);
            }
        }

        /// <summary>
        /// C5 milestone 6 — the RNG STREAM REASSIGNMENT (§C7), and the reason the v6 history
        /// row has to say so in words.
        ///
        /// <para>Spread used to come from <c>UnityEngine.Random.insideUnitCircle</c>: a
        /// process-global stream shared with every presentation system in the tree, unseeded
        /// from the match, and unreachable by capture or replay. It now comes from
        /// <see cref="RngStream.WeaponSpread"/> keyed on
        /// <c>(matchSeed, shooterEntity, action)</c>. <b>Nothing about the ALGORITHM moved</b>
        /// — <c>DeterministicRng.AlgorithmVersion</c> stays 1 — so the fingerprint cannot show
        /// this, and the history note is the only place a reader learns that a v5 client and a
        /// v6 client compute different combat outcomes.</para>
        ///
        /// <para><b>The action is the EXECUTING TICK, not the command sequence</b>, and that is
        /// a deviation from MIGRATION_PLAN §2.5 worth naming. The plan says
        /// <c>(match, shooterEntity, commandSequence)</c>; a <c>WeaponDefinition</c> never sees
        /// a command sequence — <c>FireContext</c> is built by <c>WeaponController</c>, which is
        /// downstream of the applier — and inventing a counter would be a second sequence space
        /// to keep in step. The tick is already stamped on the context, is identical on every
        /// peer resolving the same tick, and re-derives itself on a replayed tick, which is the
        /// property the key actually needs.</para>
        ///
        /// <para>With no bound stream (<c>ctx.rng == null</c>: a turret, a vehicle, an offline
        /// bot, a test harness) the legacy global stands. That is the same branch discipline as
        /// the projectile and splash paths, not an oversight — and it is why
        /// <c>UnityEngine.Random.state</c> must be asserted UNTOUCHED on the bound path: a
        /// migration that leaves one <c>Random.value</c> behind keeps the two coupled.</para>
        /// </summary>
        static Vector3 SampleCone(in FireContext ctx, Vector3 forward, float spreadDeg)
        {
            if (forward.sqrMagnitude < 1e-6f) forward = Vector3.forward;
            forward.Normalize();
            if (spreadDeg <= 0f) return forward;

            Vector2 dev = ctx.rng != null && ctx.shooterEntity != 0UL
                ? DeterministicUnitCircle(ctx)
                : UnityEngine.Random.insideUnitCircle;
            dev *= Mathf.Tan(spreadDeg * Mathf.Deg2Rad);
            return (Quaternion.LookRotation(forward) * new Vector3(dev.x, dev.y, 1f)).normalized;
        }

        /// <summary>
        /// A uniform point in the unit disc from two draws of the seeded stream. Rejection
        /// sampling would consume a data-dependent number of draws and desynchronise two peers
        /// that disagree by one float; the radius-sqrt mapping consumes exactly two, always.
        /// </summary>
        static Vector2 DeterministicUnitCircle(in FireContext ctx)
        {
            var entity = new EntityId(ctx.shooterEntity);
            double angle = Unit(ctx.rng.NextUInt(
                RngStream.WeaponSpread, entity, ctx.simTick)) * 2d * Math.PI;
            double radius = Math.Sqrt(Unit(ctx.rng.NextUInt(
                RngStream.WeaponSpread, entity, ctx.simTick)));
            return new Vector2(
                (float)(Math.Cos(angle) * radius), (float)(Math.Sin(angle) * radius));
        }

        static double Unit(uint value) => value / 4294967296d;

        void FireRay(in FireContext ctx, Vector3 dir, float dmg)
        {
            Transform ownerRoot = ctx.owner != null ? ctx.owner.transform.root : null;

            RaycastHit[] hits = Physics.RaycastAll(ctx.origin, dir, range,
                GameLayers.ProjectileHitMask, QueryTriggerInteraction.Ignore);
            // C5 milestone 6, F10. See WeaponHitOrdering: the old comparator had no
            // tie-break and Array.Sort is unstable, and this loop returns on the first
            // accepted hit — so the sort chose who took the damage.
            WeaponHitOrdering.SortCanonical(hits);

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

                SpawnTracer(ctx.VisualOrigin, hit.point);
                var impact = new ImpactContext(hit.point, hit.normal,
                    dir * Mathf.Max(1f, damage), damage, ctx.team,
                    ImpactPresentation.Classify(hit.collider), hit.collider);
                ImpactPresentation.Spawn(impact, impactFxName);
                return;
            }

            SpawnTracer(ctx.VisualOrigin, ctx.origin + dir * range);
        }

        /// <summary>
        /// The streak, drawn by whichever peer resolved the shot.
        ///
        /// <para>The implementation moved to <see cref="TracerPresentation"/> so the CLIENT-side
        /// replicated cue can draw the same one. It has to be shared rather than copied: only the
        /// server runs this method in a real match, so on a dedicated server this call site draws
        /// for nobody and <c>ReplicatedWeaponFireCue</c> is where the tracer a player actually
        /// sees comes from. Two implementations would mean the streak everyone sees and the streak
        /// nobody sees could drift apart unnoticed.</para>
        /// </summary>
        void SpawnTracer(Vector3 from, Vector3 to) =>
            TracerPresentation.Spawn(from, to, tracerFxName);
    }
}
