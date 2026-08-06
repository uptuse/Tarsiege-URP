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
    /// Held beam weapons: Repair tool (heals + revives), ELF (drains target energy),
    /// Targeting laser (paints a point). WeaponController calls BeamTick each frame
    /// while fire is held and draws the beam with its own LineRenderer.
    /// </summary>
    [CreateAssetMenu(menuName = "Tarsiege/Weapons/Beam Weapon")]
    public class BeamWeaponDef : WeaponDefinition
    {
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
        /// One frame of held-beam behaviour. Returns the beam end point in world space
        /// (== ctx.origin when the beam has no energy and is inert).
        ///
        /// <paramref name="paintedSurface"/> is true only for a targeting laser that is
        /// landing on solid geometry this frame — that is the designation SpotSystem
        /// turns into a team-visible spot. A definition is a ScriptableObject shared by
        /// every wielder of the weapon, so the paint deliberately leaves here as a
        /// per-call result rather than being stored on the asset: the previous static
        /// PaintedPoint could only ever describe one laser and nothing consumed it.
        /// </summary>
        public Vector3 BeamTick(in FireContext ctx, float dt, out bool paintedSurface)
        {
            paintedSurface = false;
            Vector3 dir = ctx.direction.sqrMagnitude > 1e-6f ? ctx.direction.normalized : Vector3.forward;
            Vector3 end = ctx.origin + dir * range;

            float fraction = 1f;
            if (energyDrainPerSecond > 0f && ctx.energyPool != null)
                fraction = ctx.energyPool.DrainUpTo(energyDrainPerSecond * dt);
            if (fraction <= 0.0001f)
                return ctx.origin;

            switch (mode)
            {
                case BeamMode.Repair:
                {
                    if (FindBeamHit(ctx, dir, out RaycastHit hit, out Health health))
                    {
                        end = hit.point;
                        if (health != null)
                            health.Repair(healPerSecond * fraction * dt); // also revives past 20%
                    }
                    else if (ctx.owner != null)
                    {
                        var self = ctx.owner.GetComponentInParent<Health>();
                        if (self != null) self.Repair(selfHealPerSecond * fraction * dt);
                    }
                    break;
                }
                case BeamMode.Elf:
                {
                    if (FindBeamHit(ctx, dir, out RaycastHit hit, out Health health))
                    {
                        end = hit.point;
                        if (health != null && TeamUtil.IsHostile(ctx.team, health.team))
                        {
                            var pool = health.GetComponentInParent<EnergyPool>();
                            if (pool != null)
                                pool.ForceDrain(targetEnergyDrainPerSecond * fraction * dt);
                        }
                    }
                    break;
                }
                case BeamMode.TargetingLaser:
                {
                    if (Physics.Raycast(ctx.origin, dir, out RaycastHit hit, range,
                            GameLayers.SolidMask, QueryTriggerInteraction.Ignore))
                    {
                        end = hit.point;
                        paintedSurface = true;
                    }
                    break;
                }
            }
            return end;
        }

        bool FindBeamHit(in FireContext ctx, Vector3 dir, out RaycastHit bestHit, out Health health)
        {
            bestHit = default;
            health = null;
            Transform ownerRoot = ctx.owner != null ? ctx.owner.transform.root : null;

            RaycastHit[] hits = Physics.SphereCastAll(ctx.origin, beamRadius, dir, range,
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
    }
}
