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

            bool detected = SensorNetwork.Detects(myTeam, t) ||
                            (dist < DirectSightRange && (!t.IsCloaked || t.FiredRecently));
            if (!detected) return false;

            return HasLineOfSight(sensorPos, t, aim, dist);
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
