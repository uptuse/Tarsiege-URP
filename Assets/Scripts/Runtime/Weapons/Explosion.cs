using System.Collections.Generic;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Shared splash-damage resolver. Smoothstep falloff on ClosestPoint distance,
    /// LOS occlusion ×0.25, up-biased impulse. Type multipliers and the ×0.5
    /// self-damage rule are applied inside Health.ApplyDamage (do not double-apply);
    /// impulse is always full regardless of self.
    /// </summary>
    public static class Explosion
    {
        struct Entry
        {
            public Collider collider;
            public float distance;
        }

        public static void Apply(Vector3 center, float damage, float radius, float impulseNs,
            DamageType type, Team team, GameObject source, float bonusVsStructures = 0f)
        {
            if (radius <= 0f) return;

            Collider[] cols = Physics.OverlapSphere(center, radius, GameLayers.DamageableMask,
                QueryTriggerInteraction.Ignore);
            if (cols == null || cols.Length == 0) return;

            // Dedupe by Health instance, keeping the closest collider per target.
            var targets = new Dictionary<Health, Entry>();
            foreach (var col in cols)
            {
                if (col == null) continue;
                var health = col.GetComponentInParent<Health>();
                if (health == null) continue;

                float d = Vector3.Distance(center, col.ClosestPoint(center));
                if (!targets.TryGetValue(health, out Entry existing) || d < existing.distance)
                    targets[health] = new Entry { collider = col, distance = d };
            }

            Transform sourceRoot = source != null ? source.transform.root : null;
            Vector3 losOrigin = center + Vector3.up * 0.1f;

            foreach (var kv in targets)
            {
                Health health = kv.Key;
                Collider col = kv.Value.collider;
                float d = kv.Value.distance;

                float falloff = 1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(d / radius));
                if (falloff <= 0f) continue;

                Vector3 targetCenter = col.bounds.center;

                // LOS occlusion (ignore the target's own geometry blocking the ray).
                if (Physics.Linecast(losOrigin, targetCenter, out RaycastHit losHit,
                        GameLayers.LosBlockMask, QueryTriggerInteraction.Ignore) &&
                    losHit.collider != null &&
                    losHit.collider.transform.root != health.transform.root)
                {
                    falloff *= 0.25f;
                }

                bool selfInflicted = sourceRoot != null && health.transform.root == sourceRoot;

                Vector3 away = targetCenter - center;
                Vector3 dir = away.sqrMagnitude > 1e-4f
                    ? (away.normalized + Vector3.up * 0.35f).normalized
                    : Vector3.up;
                Vector3 impulse = dir * impulseNs * falloff;

                health.ApplyDamage(new DamageInfo
                {
                    amount = damage * falloff,
                    type = type,
                    impulse = impulse,
                    hitPoint = targetCenter,
                    source = source,
                    sourceTeam = team,
                    selfInflicted = selfInflicted,
                    bonusVsStructures = bonusVsStructures
                });

                // Primary impulse path; DamageInfo.impulse covers Health-routed receivers.
                var receiver = col.GetComponentInParent<IImpulseReceiver>();
                if (receiver != null)
                {
                    receiver.AddImpulse(impulse, center);
                }
                else
                {
                    var rb = col.attachedRigidbody;
                    if (rb != null) rb.AddForce(impulse, ForceMode.Impulse);
                }
            }
        }
    }
}
