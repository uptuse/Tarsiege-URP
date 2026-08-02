using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Shared target validity rules for turrets and other AI: alive + hostile + in
    /// range + (sensor-detected OR close direct sight) + clear line of sight.
    /// </summary>
    public static class TargetFilter
    {
        /// <summary>Direct-sight fallback range when the sensor net misses a target.</summary>
        public const float DirectSightRange = 60f;

        public static bool IsValidTarget(Team myTeam, Vector3 sensorPos, TargetableEntity t, float maxRange)
        {
            if (t == null || !t.IsAlive) return false;
            if (!TeamUtil.IsHostile(myTeam, t.team)) return false;

            Vector3 aim = t.AimPoint;
            float dist = Vector3.Distance(sensorPos, aim);
            if (dist > maxRange) return false;

            // Un-cloaked hostiles are engageable anywhere inside range + LOS.
            // (The old rule needed sensor coverage beyond 60 m, so a silent
            // raider could walk to the walls untouched and only drew fire after
            // shooting.) Cloak still means something: a cloaked target needs
            // the sensor net (motion sensors see cloaked movers) or a
            // close-range cloak break (FiredRecently) before it is valid.
            bool detected = !t.IsCloaked ||
                            SensorNetwork.Detects(myTeam, t) ||
                            (dist < DirectSightRange && t.FiredRecently);
            if (!detected) return false;

            return HasLineOfSight(sensorPos, t, aim, dist);
        }

        /// <summary>
        /// Hold-fire guard: true when a living same-team entity (teammate,
        /// vehicle, structure, deployable) stands in the fire corridor between
        /// origin and the aim point. Friendly fire is real in this game
        /// (Health.ApplyDamage has no team gate), so AI triggers run this
        /// before committing a shot. Entities in the last 15% of the line never
        /// screen it — damage there lands on the enemy anyway, and end-to-end
        /// screening mutes whole teams in 16v16 brawls. selfRoot exempts the
        /// shooter's own hierarchy.
        /// </summary>
        public static bool FriendlyInFireLane(Team myTeam, Transform selfRoot,
            Vector3 origin, Vector3 aimPoint)
        {
            Vector3 line = aimPoint - origin;
            float len = line.magnitude;
            if (len < 8f) return false; // point-blank duels are their own problem
            Vector3 dir = line / len;

            var items = RegistryOf<TargetableEntity>.Items;
            for (int i = 0; i < items.Count; i++)
            {
                var t = items[i];
                if (t == null || t.team != myTeam || !t.IsAlive) continue;
                if (selfRoot != null && t.transform.root == selfRoot) continue;

                Vector3 to = t.AimPoint - origin;
                float along = Vector3.Dot(to, dir);
                if (along < 2f || along > len * 0.85f) continue;

                // Infantry hitbox vs the wider silhouette of vehicles/structures.
                float radius = t.kind == TargetKind.Infantry ? 1.2f : 3f;
                if ((to - dir * along).sqrMagnitude < radius * radius) return true;
            }
            return false;
        }

        static bool HasLineOfSight(Vector3 from, TargetableEntity t, Vector3 aim, float dist)
        {
            Vector3 delta = aim - from;
            if (delta.sqrMagnitude < 1e-4f) return true;
            Vector3 dir = delta / dist;

            // Step slightly forward so the shooter's own geometry doesn't block the ray.
            const float skin = 1f;
            float castDist = dist - skin;
            if (castDist <= 0f) return true;

            if (Physics.Raycast(from + dir * skin, dir, out RaycastHit hit, castDist,
                    GameLayers.LosBlockMask, QueryTriggerInteraction.Ignore))
            {
                // Hitting the target itself (e.g. a base structure) still counts as visible.
                return hit.collider.transform.root == t.transform.root;
            }
            return true;
        }
    }
}
