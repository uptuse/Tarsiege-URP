using Tarsiege.Simulation;
using Tarsiege.SimulationUnity;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// The canonical §C6 order for a turret's target choice — <c>WeaponHitOrdering</c>'s
    /// shape, one system over.
    ///
    /// <para><b>The defect this closes.</b> <see cref="TurretBrain"/> picked its target by
    /// walking <c>RegistryOf&lt;TargetableEntity&gt;.Items</c> and keeping the first
    /// candidate whose score strictly beat the running best. That registry is in ENABLE
    /// ORDER — the order objects happened to wake up in — so two peers holding identical
    /// world state could walk the same candidates in different sequences, and any tie or
    /// near-tie in the score resolved to whichever one woke first. A turret is a
    /// long-lived shooter facing a crowd, so near-ties are its normal case, not its edge
    /// case: two raiders at the same range, or a flyer and a vehicle both carrying the
    /// same preference multiplier. The result was a target choice that was a function of
    /// scene-load and respawn history rather than of the world.</para>
    ///
    /// <para><b>The order.</b> Highest QUANTIZED score first, then lowest quantized
    /// distance, then lowest stable key. It is a total order, so its maximum is unique and
    /// an argmax by pairwise comparison — which is what <see cref="TurretBrain"/> does —
    /// gives the same answer for any input sequence. That property is the whole point:
    /// nothing has to sort, and nothing has to allocate a candidate list inside a 4 Hz
    /// think that runs on every turret on the map.</para>
    ///
    /// <para><b>Why the SCORE is quantized too, and distance is not enough.</b> The score
    /// is a float built from a division and up to two multiplications
    /// (<c>1 - dist/range</c>, times a preference multiplier, times a dummy penalty).
    /// Comparing raw floats makes the last mantissa bit a tiebreaker, and that bit is a
    /// function of the arithmetic order the compiler and the platform chose — the same
    /// class of nondeterminism the raw distance comparison had. Quantizing to
    /// <see cref="ScoreBuckets"/> buckets means two candidates within one ten-thousandth
    /// of a score unit are declared EQUAL and fall through to the distance and identity
    /// tie-breaks, which are the two keys §C6 actually names.</para>
    ///
    /// <para><b>The stable key, and where it honestly is not stable.</b>
    /// <see cref="TargetableEntity"/> carries no entity id and no ordinal of its own — the
    /// only identity a target has is the one its COLLIDERS carry in
    /// <c>SimColliderRegistry</c>, so the key is the lowest bound <c>EntityId</c> among the
    /// candidate's colliders. Every peer derives those ids from scene keys and lifecycle
    /// entities rather than from load order, so that key is canonical. When no session is
    /// bound, or when a candidate has no registered collider, there is NO canonical key
    /// available and the fallback is the local instance id, offset above the entity-id
    /// space so a mixed comparison can never interleave the two. That fallback is a total
    /// order and a stable one WITHIN a peer, and it is deliberately not called canonical:
    /// an unbound composition has no peer to agree with, and a bound composition that
    /// reaches it has a registration gap that should be fixed at the registration, not
    /// papered over here. <c>TurretTargetOrderingTests</c> pins both branches.</para>
    /// </summary>
    public static class TurretTargetOrdering
    {
        /// <summary>
        /// Score buckets per unit. A turret score is nominally in [0, 1] before preference
        /// multipliers, so 10 000 buckets resolve differences of 0.01 % and collapse
        /// everything finer onto the distance tie-break.
        /// </summary>
        public const int ScoreBuckets = 10000;

        /// <summary>
        /// Bit 55. Entity ids live in the bit 48/49/50 namespaces, so an instance-id
        /// fallback offset to bit 55 sorts strictly after every real id and can never be
        /// mistaken for one.
        /// </summary>
        public const ulong UnboundKeyBase = 1UL << 55;

        /// <summary>
        /// Quantizes a raw score. Non-positive and non-finite scores collapse to 0, which
        /// is also the value <see cref="TurretBrain"/> treats as "not a candidate" — a
        /// target at exactly maximum range scores zero and is not engaged, exactly as
        /// before this ordering existed.
        /// </summary>
        public static uint QuantizeScore(float score)
        {
            if (!(score > 0f)) return 0u;
            if (float.IsInfinity(score) || float.IsNaN(score)) return uint.MaxValue;
            double bucket = System.Math.Floor((double)score * ScoreBuckets);
            if (bucket > uint.MaxValue) return uint.MaxValue;
            return (uint)bucket;
        }

        /// <summary>
        /// Quantizes a distance through the session's own quantum, or millimetres when no
        /// session is bound. A second quantum would be a second determinism surface, which
        /// is the mistake <c>WeaponHitOrdering</c> avoids by reading the same one.
        /// </summary>
        public static uint QuantizeDistance(float distanceMetres, ushort quantum)
        {
            // NaN/Infinity first: NaN fails every comparison, so the not-positive guard
            // below would otherwise swallow it into 0 — sorting a corrupt aim point
            // NEAREST instead of last, the exact inversion this clamp exists to prevent.
            if (float.IsInfinity(distanceMetres) || float.IsNaN(distanceMetres))
                return uint.MaxValue;
            if (!(distanceMetres > 0f)) return 0u;
            return SimQueryOrdering.QuantizeDistance(distanceMetres, quantum);
        }

        /// <summary>The session's distance quantum, or 1 mm when none is bound.</summary>
        public static ushort SessionQuantum()
        {
            SimulationHostBootstrap host = SimulationHostBootstrap.Instance;
            if (host == null || host.ColliderRegistryOrNull == null) return 1;
            ushort quantum = host.DistanceQuantum;
            return quantum == 0 ? (ushort)1 : quantum;
        }

        /// <summary>
        /// The canonical identity key for one candidate: the lowest bound
        /// <c>EntityId</c> among its colliders, or an offset instance id when nothing is
        /// registered. See the class remarks for why the fallback is not canonical.
        /// </summary>
        public static ulong StableKey(TargetableEntity candidate)
        {
            if (candidate == null) return ulong.MaxValue;

            SimulationHostBootstrap host = SimulationHostBootstrap.Instance;
            SimColliderRegistry registry =
                host != null ? host.ColliderRegistryOrNull : null;
            if (registry != null)
            {
                Collider[] colliders =
                    candidate.GetComponentsInChildren<Collider>(true);
                ulong best = ulong.MaxValue;
                bool found = false;
                for (int i = 0; i < colliders.Length; i++)
                {
                    Collider collider = colliders[i];
                    if (collider == null) continue;
                    if (!registry.TryResolveBinding(
                            collider, out SimColliderBinding binding)) continue;
                    ulong value = binding.EntityId.Value;
                    if (value == 0UL) continue;
                    // The MINIMUM, not the first: which collider comes first is a
                    // hierarchy fact, and while GetComponentsInChildren is deterministic
                    // for one prefab it is not a promise across an armour swap that
                    // reparents a hitbox. All colliders of one entity carry the same
                    // EntityId anyway, so the minimum is that id in every non-degenerate
                    // case and a stable choice in every degenerate one.
                    if (!found || value < best) { best = value; found = true; }
                }
                if (found) return best;
            }

            return UnboundKeyBase +
                UnityEngine.EntityId.ToULong(candidate.GetEntityId());
        }

        /// <summary>
        /// True when the left triple strictly precedes the right one: higher score first,
        /// then lower distance, then lower key. A strict total order, so an argmax built
        /// on it is independent of the sequence the candidates arrive in.
        /// </summary>
        public static bool Beats(
            uint score, uint distance, ulong key,
            uint bestScore, uint bestDistance, ulong bestKey)
        {
            if (score != bestScore) return score > bestScore;
            if (distance != bestDistance) return distance < bestDistance;
            return key < bestKey;
        }
    }
}
