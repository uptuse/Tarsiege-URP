using System;
using Tarsiege.Simulation;
using Tarsiege.SimulationUnity;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// C5 milestone 6 — F10. The canonical §C6 order for a raycast/spherecast hit array,
    /// replacing `Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance))` in
    /// <c>HitscanWeaponDef</c> and <c>BeamWeaponDef</c>.
    ///
    /// <para><b>The defect, in two halves.</b> The old comparator had <b>no tie-break</b>, so
    /// two hits at equal distance were ordered by whatever the sort did; and
    /// <see cref="Array.Sort(Array, Comparison{T})"/> is introsort, which is <b>unstable</b>,
    /// so even "first seen wins" was not guaranteed and the order for equal keys could differ
    /// between array lengths on the same machine. Both files then <c>return</c> on the first
    /// accepted hit — so the sort decides who takes the damage. That is a live
    /// nondeterminism in shipping combat, and the baseline never flagged it (SIM005 flags the
    /// cast, not the sort).</para>
    ///
    /// <para><b>The order.</b> §C6 verbatim: <b>quantized distance, then
    /// <c>StableColliderId</c></b>. The quantum is the session's own
    /// (<c>SimulationHostBootstrap.DistanceQuantum</c>) — a second quantum would be a second
    /// determinism surface, which is the mistake milestone 3 avoided by reading the same one.
    /// </para>
    ///
    /// <para><b>Unbound compositions.</b> With no session there is no registry to ask for a
    /// stable id, so the fallback tie-break is the collider's instance id. That is a total
    /// order and a stable one, and it is deliberately NOT called canonical: an unbound
    /// composition has no peer to agree with. The branch is the same discipline milestone 3
    /// and milestone 5 use — the deterministic path when a session is bound, the legacy shape
    /// when none is.</para>
    ///
    /// <para>An insertion sort, not <c>Array.Sort</c>: the arrays are a handful of hits, the
    /// algorithm is stable by construction, and the comparator is a total order so stability
    /// is belt-and-braces rather than load-bearing.</para>
    /// </summary>
    public static class WeaponHitOrdering
    {
        public static void SortCanonical(RaycastHit[] hits)
        {
            if (hits == null || hits.Length < 2) return;

            SimulationHostBootstrap host = SimulationHostBootstrap.Instance;
            SimColliderRegistry registry = host != null ? host.ColliderRegistryOrNull : null;
            ushort quantum = registry != null ? host.DistanceQuantum : (ushort)1;

            for (int i = 1; i < hits.Length; i++)
            {
                RaycastHit current = hits[i];
                uint currentDistance = Quantize(current.distance, quantum);
                ulong currentTie = TieBreak(current.collider, registry);

                int j = i - 1;
                while (j >= 0)
                {
                    RaycastHit candidate = hits[j];
                    uint candidateDistance = Quantize(candidate.distance, quantum);
                    if (candidateDistance < currentDistance) break;
                    if (candidateDistance == currentDistance &&
                        TieBreak(candidate.collider, registry) <= currentTie) break;

                    hits[j + 1] = candidate;
                    j--;
                }
                hits[j + 1] = current;
            }
        }

        static uint Quantize(float distance, ushort quantum)
        {
            // A cast can report a negative or non-finite distance for a degenerate hit, and
            // SimQueryOrdering refuses those by name. Clamping here rather than throwing:
            // the ordering's job is to be total, and a weapon must not latch the host fatal
            // because PhysX produced an odd number.
            if (!(distance > 0f)) return 0u;
            if (float.IsInfinity(distance) || float.IsNaN(distance)) return uint.MaxValue;
            return SimQueryOrdering.QuantizeDistance(distance, quantum);
        }

        static ulong TieBreak(Collider collider, SimColliderRegistry registry)
        {
            if (collider == null) return ulong.MaxValue;
            if (registry != null &&
                registry.TryResolveBinding(collider, out SimColliderBinding binding))
                return binding.ColliderId.Value;

            // Unbound: not canonical, and not pretending to be. Offset above the stable-id
            // space so a mixed array can never interleave a real id with an instance id.
            return 0x1_0000_0000UL + UnityEngine.EntityId.ToULong(collider.GetEntityId());
        }
    }
}
