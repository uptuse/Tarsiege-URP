using System;
using Tarsiege.Simulation;
using Tarsiege.SimulationUnity;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Offline single-player ISimWorldQuery over raw Physics casts. The stable-ID
    /// world (SimColliderRegistry + canonical manifest) is not buildable for the
    /// shipping scene yet, so this deliberately trades identity for availability:
    /// ColliderId is a synthetic nonzero value derived from the Unity instance ID,
    /// EntityId is default, and ColliderClass is StaticLevel. Consumers that only
    /// need geometry (GroundProbe, PlayerMotor ground sampling) are correct;
    /// anything that resolves identity must not run against this implementation.
    /// Replaced wholesale by UnityPhysicsWorldQuery when a session binds.
    /// </summary>
    public sealed class OfflineWorldQuery : ISimWorldQuery
    {
        const int ScratchCapacity = 32;

        readonly RaycastHit[] _scratch = new RaycastHit[ScratchCapacity];
        readonly Collider[] _overlapScratch = new Collider[ScratchCapacity];
        readonly SimQueryHit[] _orderedScratch = new SimQueryHit[ScratchCapacity];

        /// <summary>
        /// 1 mm — the same quantum SimulationConfig's default carries. This class predates
        /// a bound session and has no SimulationConfig to read, which is exactly the
        /// identity-for-availability trade the class comment describes. It is a local
        /// constant in Runtime, NOT in the Simulation assembly, so it does not enter the
        /// A2-006 surface.
        /// </summary>
        const ushort OfflineQuantumMillimetres = 1;

        public SimQueryResult Raycast(in SimRaycastQuery query, SimQueryHit[] results)
        {
            if (results == null || results.Length == 0)
                throw new ArgumentException("A non-empty result buffer is required.",
                    nameof(results));

            int hitCount = Physics.RaycastNonAlloc(
                SimVectors.ToUnity(query.Origin),
                SimVectors.ToUnity(query.Direction),
                _scratch,
                query.MaxDistance,
                unchecked((int)query.LayerMask),
                QueryTriggerInteraction.Ignore);

            return CopySorted(hitCount, query.ResultLimit, results, excludeOverlap: false);
        }

        public SimQueryResult SphereCast(in SimSphereCastQuery query, SimQueryHit[] results)
        {
            if (results == null || results.Length == 0)
                throw new ArgumentException("A non-empty result buffer is required.",
                    nameof(results));

            int hitCount = Physics.SphereCastNonAlloc(
                SimVectors.ToUnity(query.Origin),
                query.Radius,
                SimVectors.ToUnity(query.Direction),
                _scratch,
                query.MaxDistance,
                unchecked((int)query.LayerMask),
                QueryTriggerInteraction.Ignore);

            bool exclude = query.InitialOverlapPolicy == SimInitialOverlapPolicy.Exclude;
            return CopySorted(hitCount, query.ResultLimit, results, exclude);
        }

        /// <summary>
        /// Overlap over raw Physics, with the same identity caveat this whole class
        /// carries: synthetic collider ids, default entity ids. Ordering, containment and
        /// select-then-sort overflow are the SHARED behaviour — the conformance suite runs
        /// the same fixtures here as against the session implementation, which is what
        /// stops the offline sandbox and a live match disagreeing about a blast.
        /// </summary>
        public SimQueryResult OverlapSphere(in SimOverlapSphereQuery query, SimQueryHit[] results)
        {
            if (results == null || results.Length == 0)
                throw new ArgumentException("A non-empty result buffer is required.",
                    nameof(results));

            Vector3 origin = SimVectors.ToUnity(query.Origin);
            int found = Physics.OverlapSphereNonAlloc(
                origin,
                query.Radius,
                _overlapScratch,
                unchecked((int)query.LayerMask),
                QueryTriggerInteraction.Ignore);

            int candidates = 0;
            for (int i = 0; i < found && candidates < _orderedScratch.Length; i++)
            {
                Collider collider = _overlapScratch[i];
                if (collider == null) continue;

                // ClosestPoint returns the origin when the origin is inside, so a
                // containing collider is distance 0 with no special case.
                Vector3 closest = collider.ClosestPoint(origin);
                float distance = Vector3.Distance(origin, closest);

                uint syntheticId = unchecked((uint)UnityEngine.EntityId.ToULong(
                    collider.GetEntityId()));
                if (syntheticId == 0) syntheticId = 1;

                _orderedScratch[candidates++] = new SimQueryHit(
                    new StableColliderId(syntheticId),
                    default,
                    SimColliderClass.StaticLevel,
                    SimQueryOrdering.QuantizeDistance(distance, OfflineQuantumMillimetres),
                    distance,
                    SimVectors.ToSim(closest),
                    default);
            }

            return SimQueryOrdering.OrderAndCopy(
                _orderedScratch, candidates, results, query.ResultLimit);
        }

        SimQueryResult CopySorted(
            int hitCount, ushort resultLimit, SimQueryHit[] results, bool excludeOverlap)
        {
            // Unity's NonAlloc casts return hits unordered; nearest-first is part of
            // the ISimWorldQuery contract (GroundProbe reads results[0]).
            Array.Sort(_scratch, 0, hitCount,
                RaycastHitDistanceComparer.Instance);

            int capacity = Math.Min(resultLimit, (ushort)results.Length);
            int written = 0;
            bool overflowed = false;

            for (int i = 0; i < hitCount; i++)
            {
                RaycastHit hit = _scratch[i];
                // An initially-overlapping sphere cast reports distance 0 and a
                // zero point; Exclude means the caller wants only real sweeps.
                if (excludeOverlap && hit.distance <= 0f && hit.point == Vector3.zero)
                    continue;
                if (hit.collider == null) continue;

                if (written >= capacity)
                {
                    overflowed = true;
                    break;
                }

                uint syntheticId = unchecked((uint)UnityEngine.EntityId.ToULong(
                    hit.collider.GetEntityId()));
                if (syntheticId == 0) syntheticId = 1;

                results[written++] = new SimQueryHit(
                    new StableColliderId(syntheticId),
                    default,
                    SimColliderClass.StaticLevel,
                    (uint)(hit.distance * 1000f),
                    hit.distance,
                    SimVectors.ToSim(hit.point),
                    SimVectors.ToSim(hit.normal));
            }

            return new SimQueryResult(written, overflowed);
        }

        sealed class RaycastHitDistanceComparer : System.Collections.Generic.IComparer<RaycastHit>
        {
            public static readonly RaycastHitDistanceComparer Instance = new();
            public int Compare(RaycastHit a, RaycastHit b) => a.distance.CompareTo(b.distance);
        }
    }
}
