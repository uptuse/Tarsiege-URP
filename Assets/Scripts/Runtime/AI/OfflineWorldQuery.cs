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
