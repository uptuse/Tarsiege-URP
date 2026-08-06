using System.Collections.Generic;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Shared splash-damage resolver. Smoothstep falloff on ClosestPoint distance,
    /// LOS occlusion ×0.25, up-biased impulse. Type multipliers and the ×0.5
    /// self-damage rule are applied inside Health.ApplyDamage (do not double-apply);
    /// impulse is always full regardless of self.
    ///
    /// Splash is otherwise team-blind by design — players can and do splash their
    /// own side. The one exception is <see cref="FriendlyFire"/>: an AI shooter's
    /// blast deals no damage to its own team (it still shoves them).
    /// </summary>
    public static class Explosion
    {
        struct Entry
        {
            public Collider collider;
            public Health health;
            public float distance;
        }

        /// <summary>
        /// Deterministic victims in canonical §C6 order (quantized distance, then stable
        /// collider id). The distance handed to the falloff curve is still the float
        /// <c>ClosestPoint</c> distance the legacy path used — the quantized value orders
        /// the set, it does not price the damage.
        /// </summary>
        static IEnumerable<Entry> DeterministicEntries(
            ExplosionSplashSelection selection, Vector3 center)
        {
            foreach (var walked in selection.Walk())
            {
                Collider collider = walked.collider;
                if (collider == null) continue;
                Health health = collider.GetComponentInParent<Health>();
                if (health == null) continue;
                yield return new Entry
                {
                    collider = collider,
                    health = health,
                    distance = Vector3.Distance(center, collider.ClosestPoint(center))
                };
            }
        }

        /// <summary>
        /// The pre-C5 path, unchanged: PhysX overlap, dedupe by Health keeping the nearest
        /// collider, backend enumeration order. Retained for compositions with no bound
        /// session — EditMode fixtures and offline tools — where there is nothing to be
        /// deterministic against. Every ROLE that binds a session takes the other path
        /// (R23 §3: one splash path for offline, listen host and dedicated server alike,
        /// because a networked-only path would fork exactly what the divergence
        /// instruments measure).
        /// </summary>
        static List<Entry> LegacySelection(Vector3 center, float radius)
        {
            var entries = new List<Entry>();
            Collider[] cols = Physics.OverlapSphere(center, radius, GameLayers.DamageableMask,
                QueryTriggerInteraction.Ignore);
            if (cols == null || cols.Length == 0) return entries;

            // Dedupe by Health instance, keeping the closest collider per target.
            var targets = new Dictionary<Health, Entry>();
            foreach (var col in cols)
            {
                if (col == null) continue;
                var health = col.GetComponentInParent<Health>();
                if (health == null) continue;

                float d = Vector3.Distance(center, col.ClosestPoint(center));
                if (!targets.TryGetValue(health, out Entry existing) || d < existing.distance)
                    targets[health] = new Entry { collider = col, health = health, distance = d };
            }

            foreach (var kv in targets) entries.Add(kv.Value);
            return entries;
        }

        public static void Apply(Vector3 center, float damage, float radius, float impulseNs,
            DamageType type, Team team, GameObject source, float bonusVsStructures = 0f,
            bool skipSelf = false)
        {
            if (radius <= 0f) return;

            // C5 milestone 3. With a session bound, victim SELECTION and ORDER come from
            // the deterministic path; with none, the legacy PhysX walk stands. The
            // arithmetic below is shared by both and did not move: falloff, LOS, impulse,
            // damage. Caller-owned per F3 — Apply is re-entrant through Health.Died.
            var selection = new ExplosionSplashSelection();
            bool deterministic = selection.TryAcquire(
                center, radius, unchecked((uint)GameLayers.DamageableMask));

            List<Entry> legacy = deterministic ? null : LegacySelection(center, radius);
            if (!deterministic && legacy.Count == 0)
            {
                // Published on the empty path too: "no victims" and "never ran" must be
                // distinguishable, which is exactly the ambiguity this instrument exists
                // to remove.
                ExplosionDiagnostics.RecordBlast(false, 0, 0, 0);
                return;
            }

            int damaged = 0;
            Transform sourceRoot = source != null ? source.transform.root : null;
            Vector3 losOrigin = center + Vector3.up * 0.1f;
            // Resolved once for the whole blast, not per victim (see FriendlyFire).
            bool aiSource = FriendlyFire.IsAiControlled(source);

            foreach (Entry entry in deterministic
                         ? DeterministicEntries(selection, center)
                         : legacy)
            {
                Health health = entry.health;
                Collider col = entry.collider;
                float d = entry.distance;
                if (health == null || col == null) continue;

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
                if (selfInflicted && skipSelf) continue;

                Vector3 away = targetCenter - center;
                Vector3 dir = away.sqrMagnitude > 1e-4f
                    ? (away.normalized + Vector3.up * 0.35f).normalized
                    : Vector3.up;
                Vector3 impulse = dir * impulseNs * falloff;

                // An AI shooter's blast never damages its own team (impulse still
                // lands, so the physics of the shove are unchanged).
                if (!FriendlyFire.BlocksDamage(aiSource, team, health))
                {
                    damaged++;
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
                }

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

            // SELECTED is the count before falloff, LOS and friendly fire had a say;
            // DAMAGED is after. A detonation with selected == 0 says the query resolved
            // nobody; selected > 0 with damaged == 0 says the arithmetic rejected them.
            ExplosionDiagnostics.RecordBlast(
                deterministic,
                deterministic ? selection.Count : legacy.Count,
                damaged,
                deterministic ? selection.OverflowCount : 0);
        }
    }
}
