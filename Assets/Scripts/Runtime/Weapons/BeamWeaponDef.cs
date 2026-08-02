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

        /// <summary>World point currently painted by any targeting laser, if any.</summary>
        public static Vector3? PaintedPoint { get; private set; }
        public static event Action<Vector3?> PaintedPointChanged;

        /// <summary>
        /// Domain reload is disabled. A painted point left set from the previous play
        /// session makes the next one open with a laser designation nobody is holding —
        /// mortar turrets and the HUD both read this — and the event keeps last session's
        /// subscribers.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            PaintedPoint = null;
            PaintedPointChanged = null;
        }

        static void SetPainted(Vector3? point)
        {
            PaintedPoint = point;
            PaintedPointChanged?.Invoke(point);
        }

        /// <summary>
        /// One frame of held-beam behaviour. Returns the beam end point in world space
        /// (== ctx.origin when the beam has no energy and is inert).
        /// </summary>
        public Vector3 BeamTick(in FireContext ctx, float dt)
        {
            Vector3 dir = ctx.direction.sqrMagnitude > 1e-6f ? ctx.direction.normalized : Vector3.forward;
            Vector3 end = ctx.origin + dir * range;

            float fraction = 1f;
            if (energyDrainPerSecond > 0f && ctx.energyPool != null)
                fraction = ctx.energyPool.DrainUpTo(energyDrainPerSecond * dt);
            if (fraction <= 0.0001f)
            {
                if (mode == BeamMode.TargetingLaser) SetPainted(null);
                return ctx.origin;
            }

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
                        SetPainted(hit.point);
                    }
                    else
                    {
                        SetPainted(null);
                    }
                    break;
                }
            }
            return end;
        }

        /// <summary>Called by WeaponController when the beam stops (release / weapon switch).</summary>
        public void BeamStop()
        {
            if (mode == BeamMode.TargetingLaser) SetPainted(null);
        }

        bool FindBeamHit(in FireContext ctx, Vector3 dir, out RaycastHit bestHit, out Health health)
        {
            bestHit = default;
            health = null;
            Transform ownerRoot = ctx.owner != null ? ctx.owner.transform.root : null;

            RaycastHit[] hits = Physics.SphereCastAll(ctx.origin, beamRadius, dir, range,
                GameLayers.DamageableMask, QueryTriggerInteraction.Ignore);
            Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));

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
