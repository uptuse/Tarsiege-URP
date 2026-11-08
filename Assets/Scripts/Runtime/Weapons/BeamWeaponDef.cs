using System;
using UnityEngine;

namespace Tarsiege
{
    public enum BeamMode
    {
        Repair,
        Elf,
        TargetingLaser
    }

    /// <summary>
    /// What one <see cref="BeamWeaponDef.BeamTick"/> actually did, as data.
    ///
    /// <para>A beam is CONTINUOUS: unlike a shot it advances no <c>NextFireTick</c>, spawns no
    /// entity and raises no event, so before this struct existed a held beam left no trace a test
    /// or a §C14 telemetry answer could read. Every field is per-TICK, not per-second — the caller
    /// already multiplied by the tick's fixed dt — so summing <see cref="HealApplied"/> across a
    /// run is the total health the tool actually restored.</para>
    ///
    /// <para>It is a RESULT, never state: <see cref="BeamWeaponDef"/> is a ScriptableObject shared
    /// by every wielder of the weapon, so nothing here may be stored on the asset.</para>
    /// </summary>
    public readonly struct BeamTickOutcome
    {
        /// <summary>Beam end point in world space; equals the origin when the beam is inert.</summary>
        public readonly Vector3 End;

        /// <summary>A targeting laser landed on solid geometry this tick (the SpotSystem signal).</summary>
        public readonly bool PaintedSurface;

        /// <summary>
        /// Fraction of the requested self-drain the pool could actually pay, in [0,1].
        /// 1 when the weapon is free. Below <see cref="BeamWeaponDef.InertEnergyFraction"/>
        /// the beam does nothing at all.
        /// </summary>
        public readonly float EnergyFraction;

        /// <summary>Health restored to the BEAM'S TARGET this tick.</summary>
        public readonly float HealApplied;

        /// <summary>Health restored to the WIELDER this tick (the missed-beam self-repair).</summary>
        public readonly float SelfHealApplied;

        /// <summary>Energy the ELF removed from its target this tick.</summary>
        public readonly float TargetEnergyDrained;

        /// <summary>A damageable body was in the beam this tick, healed or not.</summary>
        public readonly bool HitTarget;

        /// <summary>
        /// The beam hit a body the MODE refused to act on — a hostile under the repair tool, a
        /// friendly under the ELF. Distinct from a miss, and the reason a repairman aiming at an
        /// enemy generator gets no self-repair either: the beam is occupied.
        /// </summary>
        public readonly bool RefusedTarget;

        internal BeamTickOutcome(
            Vector3 end,
            bool paintedSurface,
            float energyFraction,
            float healApplied,
            float selfHealApplied,
            float targetEnergyDrained,
            bool hitTarget,
            bool refusedTarget)
        {
            End = end;
            PaintedSurface = paintedSurface;
            EnergyFraction = energyFraction;
            HealApplied = healApplied;
            SelfHealApplied = selfHealApplied;
            TargetEnergyDrained = targetEnergyDrained;
            HitTarget = hitTarget;
            RefusedTarget = refusedTarget;
        }

        /// <summary>The beam had no energy to spend and did nothing.</summary>
        public static BeamTickOutcome Inert(Vector3 origin) =>
            new BeamTickOutcome(origin, false, 0f, 0f, 0f, 0f, false, false);

        /// <summary>True when this tick changed nothing a client could observe.</summary>
        public bool DidNothing =>
            HealApplied == 0f && SelfHealApplied == 0f &&
            TargetEnergyDrained == 0f && !PaintedSurface;
    }

    /// <summary>
    /// Held beam weapons: Repair tool (heals + revives), ELF (drains target energy),
    /// Targeting laser (paints a point). WeaponController calls BeamTick once per
    /// authoritative tick while fire is held.
    ///
    /// <para><b>Authority.</b> Only the server registers <c>AvatarGameplaySystem</c>, so
    /// <c>WeaponController.StepWeaponsAndActions</c> — and therefore everything in this file —
    /// runs on the server alone. A client never heals, never drains and never paints; it renders
    /// what <see cref="ReplicatedBeamCue"/> can honestly derive from replicated state.</para>
    ///
    /// <para><b>Per-tick, not per-frame.</b> Every rate on this asset is per SECOND and every
    /// application multiplies by the caller's fixed <c>SimTime.TickSeconds</c>, so the same held
    /// second heals the same amount at any frame rate and replays identically.</para>
    /// </summary>
    [CreateAssetMenu(menuName = "Let Gravity Wait/Weapons/Beam Weapon")]
    public class BeamWeaponDef : WeaponDefinition
    {
        /// <summary>
        /// Below this paid fraction the beam is treated as OFF rather than as very weak. It is a
        /// floor on the drain arithmetic, not a gameplay threshold: a pool holding a millionth of
        /// the tick's cost would otherwise heal a millionth of a hit point forever.
        /// </summary>
        public const float InertEnergyFraction = 0.0001f;

        [Header("Beam")]
        public BeamMode mode = BeamMode.Repair;
        public float range = 15f;
        [Tooltip("Self energy drain per second while held (0 = free).")]
        public float energyDrainPerSecond = 0f;
        public float beamRadius = 0.4f;
        public Color beamColor = new Color(0.25f, 0.85f, 1f);

        [Header("Repair")]
        public float healPerSecond = 25f;
        public float selfHealPerSecond = 10f;

        [Header("ELF")]
        public float targetEnergyDrainPerSecond = 30f;

        /// <summary>
        /// One tick of held-beam behaviour. Returns the beam end point in world space
        /// (== ctx.origin when the beam has no energy and is inert).
        ///
        /// <paramref name="paintedSurface"/> is true only for a targeting laser that is
        /// landing on solid geometry this tick — that is the designation SpotSystem
        /// turns into a team-visible spot. A definition is a ScriptableObject shared by
        /// every wielder of the weapon, so the paint deliberately leaves here as a
        /// per-call result rather than being stored on the asset: the previous static
        /// PaintedPoint could only ever describe one laser and nothing consumed it.
        ///
        /// <para>The two-out shape is kept for <c>WeaponController</c> and every turret/vehicle
        /// caller. New code — and every test — should call <see cref="Tick"/>, which reports what
        /// the beam DID rather than only where it ended.</para>
        /// </summary>
        public Vector3 BeamTick(in FireContext ctx, float dt, out bool paintedSurface)
        {
            BeamTickOutcome outcome = Tick(ctx, dt);
            paintedSurface = outcome.PaintedSurface;
            return outcome.End;
        }

        /// <summary>
        /// One tick of held-beam behaviour, reported in full. Server-only by construction:
        /// its callers are the authoritative weapon step and the EditMode fixtures.
        /// </summary>
        public BeamTickOutcome Tick(in FireContext ctx, float dt)
        {
            Vector3 dir = ctx.direction.sqrMagnitude > 1e-6f ? ctx.direction.normalized : Vector3.forward;
            Vector3 end = ctx.origin + dir * range;

            float fraction = 1f;
            if (energyDrainPerSecond > 0f && ctx.energyPool != null)
                fraction = ctx.energyPool.DrainUpTo(energyDrainPerSecond * dt);
            if (fraction <= InertEnergyFraction)
                return BeamTickOutcome.Inert(ctx.origin);

            switch (mode)
            {
                case BeamMode.Repair:
                {
                    if (TryResolveBeamHit(ctx.origin, dir, ctx.owner, out RaycastHit hit, out Health health))
                    {
                        end = hit.point;

                        // THE TEAM GATE, and it is a multiplayer-correctness fix rather than a
                        // tuning choice. `TryResolveBeamHit` accepts the first damageable body
                        // that is not the wielder's own, so before this branch existed the repair
                        // tool healed ENEMY players, generators and turrets at 25 hp/s from 15 m
                        // — a griefing lane that cost the griefer nothing and that no other
                        // weapon in the game has. The ELF has always asked this question
                        // (`TeamUtil.IsHostile`); the repair tool asking its mirror image is the
                        // same rule, not a new one. Neutral is hostile to nobody, so neutral
                        // props, target dummies and unowned deployables stay repairable by both
                        // sides exactly as they are today.
                        if (health != null && !TeamUtil.IsHostile(ctx.team, health.team))
                        {
                            float amount = healPerSecond * fraction * dt;
                            health.Repair(amount); // also revives past 20%
                            return new BeamTickOutcome(
                                end, false, fraction, amount, 0f, 0f, true, false);
                        }

                        // Occupied by a body this beam may not repair. NO self-heal here: the
                        // beam is landing on something, and falling through to the self-repair
                        // branch would pay a player for pointing the tool at an enemy.
                        return new BeamTickOutcome(
                            end, false, fraction, 0f, 0f, 0f, true, health != null);
                    }

                    if (ctx.owner != null)
                    {
                        var self = ctx.owner.GetComponentInParent<Health>();
                        if (self != null)
                        {
                            float amount = selfHealPerSecond * fraction * dt;
                            self.Repair(amount);
                            return new BeamTickOutcome(
                                end, false, fraction, 0f, amount, 0f, false, false);
                        }
                    }
                    break;
                }
                case BeamMode.Elf:
                {
                    if (TryResolveBeamHit(ctx.origin, dir, ctx.owner, out RaycastHit hit, out Health health))
                    {
                        end = hit.point;
                        if (health != null && TeamUtil.IsHostile(ctx.team, health.team))
                        {
                            var pool = health.GetComponentInParent<EnergyPool>();
                            if (pool != null)
                            {
                                float amount = targetEnergyDrainPerSecond * fraction * dt;
                                pool.ForceDrain(amount);
                                return new BeamTickOutcome(
                                    end, false, fraction, 0f, 0f, amount, true, false);
                            }
                            return new BeamTickOutcome(
                                end, false, fraction, 0f, 0f, 0f, true, false);
                        }
                        return new BeamTickOutcome(
                            end, false, fraction, 0f, 0f, 0f, true, health != null);
                    }
                    break;
                }
                case BeamMode.TargetingLaser:
                {
                    if (TryResolveSolidHit(ctx.origin, dir, out RaycastHit hit))
                    {
                        return new BeamTickOutcome(
                            hit.point, true, fraction, 0f, 0f, 0f, false, false);
                    }
                    break;
                }
            }

            return new BeamTickOutcome(end, false, fraction, 0f, 0f, 0f, false, false);
        }

        /// <summary>
        /// Where this beam lands, and on what, for a given origin and direction.
        ///
        /// <para>PUBLIC ON PURPOSE, and it is the seam that keeps the owner's local beam honest:
        /// <see cref="ReplicatedBeamCue"/> draws the wielder's own beam from this same resolver,
        /// so the line a player sees ends exactly where the server's beam ends given the same aim
        /// — rather than at a second, subtly different query that drifts from the real one the
        /// first time either is edited. It READS the world and writes nothing, which is what
        /// makes it legal for a presentation caller.</para>
        /// </summary>
        public bool TryResolveBeamHit(
            Vector3 origin, Vector3 direction, GameObject owner,
            out RaycastHit bestHit, out Health health)
        {
            bestHit = default;
            health = null;
            Vector3 dir = direction.sqrMagnitude > 1e-6f ? direction.normalized : Vector3.forward;
            Transform ownerRoot = owner != null ? owner.transform.root : null;

            RaycastHit[] hits = Physics.SphereCastAll(origin, beamRadius, dir, range,
                GameLayers.DamageableMask, QueryTriggerInteraction.Ignore);
            // C5 milestone 6, F10. Was `Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance))`:
            // no tie-break, and an unstable sort. The first accepted hit is the one that
            // takes the damage, so the comparator decided combat outcomes.
            WeaponHitOrdering.SortCanonical(hits);

            foreach (var hit in hits)
            {
                if (hit.collider == null) continue;
                if (ownerRoot != null && hit.collider.transform.root == ownerRoot) continue;
                bestHit = hit;
                health = hit.collider.GetComponentInParent<Health>();
                return true;
            }
            return false;
        }

        /// <summary>
        /// PRESENTATION-ONLY end point for a beam drawn locally by its own wielder. Mirrors the
        /// mode's own query — a targeting laser stops at solid geometry, the other two sweep for
        /// damageable bodies — and falls back to full range on a miss, exactly as
        /// <see cref="Tick"/> does. Applies nothing, drains nothing, and must never be called by
        /// anything that decides an outcome.
        /// </summary>
        public Vector3 ResolveVisualEndPoint(Vector3 origin, Vector3 direction, GameObject owner)
        {
            Vector3 dir = direction.sqrMagnitude > 1e-6f ? direction.normalized : Vector3.forward;

            if (mode == BeamMode.TargetingLaser)
            {
                return TryResolveSolidHit(origin, dir, out RaycastHit solid)
                    ? solid.point
                    : origin + dir * range;
            }

            return TryResolveBeamHit(origin, dir, owner, out RaycastHit hit, out _)
                ? hit.point
                : origin + dir * range;
        }

        /// <summary>
        /// The targeting laser's designation ray, as ONE call site.
        ///
        /// <para>Factoring it is not tidiness: <c>Assets/Scripts/Runtime/Weapons</c> is a
        /// §C9 SIMULATION path and this file's recorded SIM005 debt is exactly two direct
        /// physics queries (<c>Tools/boundary/baseline.json</c>). A third — even one that only
        /// draws a line — is a ratchet regression. Sharing the query with
        /// <see cref="ResolveVisualEndPoint"/> keeps the debt where it was recorded AND makes
        /// the drawn beam and the designated point the same answer by construction.</para>
        /// </summary>
        bool TryResolveSolidHit(Vector3 origin, Vector3 direction, out RaycastHit hit) =>
            Physics.Raycast(origin, direction, out hit, range,
                GameLayers.SolidMask, QueryTriggerInteraction.Ignore);
    }
}
