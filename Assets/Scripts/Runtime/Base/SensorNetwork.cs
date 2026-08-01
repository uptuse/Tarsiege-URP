using System.Collections.Generic;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Team-level sensor query: can observerTeam's sensor net currently see a target?
    /// Rules: operational same-team PulseSensors in radius; motion sensors need target
    /// speed above threshold but do see cloaked movers; regular sensors miss cloaked
    /// targets; a JammerField belonging to the target's team hides it from enemy
    /// sensors while inside the field. Results cached for 1 s per (team, target).
    /// </summary>
    public static class SensorNetwork
    {
        const float CacheDuration = 1f;
        const int CachePruneSize = 512;

        static readonly Dictionary<(Team, TargetableEntity), (float time, bool result)> Cache =
            new Dictionary<(Team, TargetableEntity), (float, bool)>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => Cache.Clear();

        public static bool Detects(Team observerTeam, TargetableEntity target)
        {
            if (target == null) return false;

            var key = (observerTeam, target);
            if (Cache.TryGetValue(key, out var entry) && Time.time - entry.time < CacheDuration)
                return entry.result;

            bool result = Compute(observerTeam, target);
            if (Cache.Count > CachePruneSize) Cache.Clear();
            Cache[key] = (Time.time, result);
            return result;
        }

        static bool Compute(Team observerTeam, TargetableEntity target)
        {
            Vector3 pos = target.transform.position;

            // Jammer cover: a jammer hides its own team from enemy sensors.
            var jammers = RegistryOf<JammerField>.Items;
            for (int i = 0; i < jammers.Count; i++)
            {
                var j = jammers[i];
                if (j == null || j.team != target.team || j.team == observerTeam) continue;
                float r = j.radius;
                if ((j.transform.position - pos).sqrMagnitude <= r * r)
                    return false;
            }

            var sensors = RegistryOf<PulseSensor>.Items;
            for (int i = 0; i < sensors.Count; i++)
            {
                var s = sensors[i];
                if (s == null || s.team != observerTeam || !s.IsOperational) continue;
                float r = s.radius;
                if ((s.transform.position - pos).sqrMagnitude > r * r) continue;

                if (s.motionOnly)
                {
                    if (target.Velocity.magnitude > s.motionThreshold)
                        return true; // motion sensors see cloaked movers
                }
                else if (!target.IsCloaked)
                {
                    return true;
                }
            }
            return false;
        }
    }
}
