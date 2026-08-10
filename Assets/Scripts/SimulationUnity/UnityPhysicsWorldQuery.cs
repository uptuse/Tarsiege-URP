using System;
using Tarsiege.Simulation;
using UnityEngine;

namespace Tarsiege.SimulationUnity
{
    public static class SimVectors
    {
        public static Vector3 ToUnity(in SimVec3 value)
        {
            return new Vector3(value.X, value.Y, value.Z);
        }

        public static SimVec3 ToSim(in Vector3 value)
        {
            return new SimVec3(value.x, value.y, value.z);
        }
    }

    public sealed class UnityPhysicsWorldQuery : ISimWorldQuery
    {
        readonly SimColliderRegistry _registry;
        readonly ISimDiagnostics _diagnostics;
        readonly ushort _quantum;
        readonly SimColliderClassMask _classes;
        readonly int _candidateCapacity;
        readonly RaycastHit[] _physicsHits;
        readonly Collider[] _overlapHits;
        readonly SimQueryHit[] _ordered;

        public UnityPhysicsWorldQuery(
            SimColliderRegistry registry,
            ISimDiagnostics diagnostics,
            in SimulationConfig config,
            SimColliderClassMask classes,
            int candidateCapacity = 256)
        {
            if (registry == null) throw new ArgumentNullException(nameof(registry));
            if (diagnostics == null)
                throw new ArgumentNullException(nameof(diagnostics));
            if (!registry.IsSealed)
                throw new ArgumentException(
                    "Collider registry must be sealed.", nameof(registry));
            if (config.DistanceQuantumMillimetres == 0)
                throw new ArgumentException(
                    "SimulationConfig requires nonzero distance quantum.",
                    nameof(config));
            if (classes == SimColliderClassMask.None ||
                (classes & ~SimColliderClassMask.ServerAll) != 0)
                throw new ArgumentOutOfRangeException(nameof(classes));
            if (candidateCapacity <= 0 || candidateCapacity == int.MaxValue)
                throw new ArgumentOutOfRangeException(nameof(candidateCapacity));

            _registry = registry;
            _diagnostics = diagnostics;
            _quantum = config.DistanceQuantumMillimetres;
            _classes = classes;
            _candidateCapacity = candidateCapacity;
            _physicsHits = new RaycastHit[candidateCapacity + 1];
            _overlapHits = new Collider[candidateCapacity + 1];
            _ordered = new SimQueryHit[candidateCapacity];
        }

        public SimQueryResult Raycast(
            in SimRaycastQuery query,
            SimQueryHit[] results)
        {
            Validate(results);
            int found = Physics.RaycastNonAlloc(
                SimVectors.ToUnity(query.Origin),
                SimVectors.ToUnity(query.Direction),
                _physicsHits,
                query.MaxDistance,
                unchecked((int)query.LayerMask),
                QueryTriggerInteraction.Ignore);
            return Finish(
                found,
                results,
                query.ResultLimit,
                SimQueryMetrics.RaycastOutputOverflow,
                SimInitialOverlapPolicy.Include);
        }

        public SimQueryResult SphereCast(
            in SimSphereCastQuery query,
            SimQueryHit[] results)
        {
            Validate(results);
            int found = Physics.SphereCastNonAlloc(
                SimVectors.ToUnity(query.Origin),
                query.Radius,
                SimVectors.ToUnity(query.Direction),
                _physicsHits,
                query.MaxDistance,
                unchecked((int)query.LayerMask),
                QueryTriggerInteraction.Ignore);
            return Finish(
                found,
                results,
                query.ResultLimit,
                SimQueryMetrics.SphereCastOutputOverflow,
                query.InitialOverlapPolicy);
        }

        /// <summary>
        /// Everything overlapping the sphere, canonically ordered. Containment reports
        /// quantized distance 0 and sorts first; its NORMAL is undefined and callers must
        /// not read it (splash does not need one — the LOS check is a separate raycast
        /// that has a real normal).
        ///
        /// <para>Overflow is select-then-sort via <see cref="SimQueryOrdering.OrderAndCopy"/>,
        /// the same helper the casts use: every candidate is ordered FIRST, then the
        /// canonically smallest k are copied. Truncating what PhysX happened to report
        /// first would make an overflowing blast peer-dependent.</para>
        /// </summary>
        public SimQueryResult OverlapSphere(in SimOverlapSphereQuery query, SimQueryHit[] results)
        {
            Validate(results);
            Array.Clear(results, 0, results.Length);

            int found = Physics.OverlapSphereNonAlloc(
                SimVectors.ToUnity(query.Origin),
                query.Radius,
                _overlapHits,
                unchecked((int)query.LayerMask),
                QueryTriggerInteraction.Ignore);

            if (found > _candidateCapacity)
            {
                _diagnostics.Counter(SimQueryMetrics.SourceCandidateOverflow, 1);
                throw new SimWorldQueryException(
                    "PhysX overlap exceeded candidate capacity " +
                    _candidateCapacity + "; no ordered prefix is valid.");
            }

            Vector3 origin = SimVectors.ToUnity(query.Origin);
            int candidates = 0;
            for (int i = 0; i < found; i++)
            {
                Collider collider = _overlapHits[i];
                if (collider == null) continue;

                // Resolve/filter before asking PhysX for geometry. Terrain and static
                // non-convex mesh colliders commonly overlap explosion spheres but are
                // excluded from damage queries; Collider.ClosestPoint logs an engine
                // error for those collider types even though their result is discarded.
                SimColliderBinding binding = _registry.ResolveOrThrow(collider, _diagnostics);
                if (!Included(binding.ColliderClass)) continue;

                // ClosestPoint returns the origin itself when the origin is INSIDE the
                // collider, so containment falls out as distance 0 without a special case.
                Vector3 closest = SupportsClosestPoint(collider)
                    ? collider.ClosestPoint(origin)
                    : collider.bounds.ClosestPoint(origin);
                float distance = Vector3.Distance(origin, closest);

                _ordered[candidates++] = new SimQueryHit(
                    binding.ColliderId,
                    binding.EntityId,
                    binding.ColliderClass,
                    SimQueryOrdering.QuantizeDistance(distance, _quantum),
                    distance,
                    SimVectors.ToSim(closest),
                    default);
            }

            SimQueryResult outcome = SimQueryOrdering.OrderAndCopy(
                _ordered, candidates, results, query.ResultLimit);
            if (outcome.Overflowed)
                _diagnostics.Counter(SimQueryMetrics.OverlapSphereOutputOverflow, 1);
            return outcome;
        }

        static bool SupportsClosestPoint(Collider collider) =>
            collider is BoxCollider || collider is SphereCollider ||
            collider is CapsuleCollider ||
            (collider is MeshCollider mesh && mesh.convex);

        SimQueryResult Finish(
            int found,
            SimQueryHit[] results,
            ushort limit,
            ushort overflowMetric,
            SimInitialOverlapPolicy initialOverlapPolicy)
        {
            Array.Clear(results, 0, results.Length);
            if (found > _candidateCapacity)
            {
                _diagnostics.Counter(SimQueryMetrics.SourceCandidateOverflow, 1);
                throw new SimWorldQueryException(
                    "PhysX query exceeded candidate capacity " +
                    _candidateCapacity + "; no ordered prefix is valid.");
            }

            int candidates = 0;
            for (int i = 0; i < found; i++)
            {
                SimQueryHit hit = ConvertOrThrow(_physicsHits[i]);
                if (initialOverlapPolicy == SimInitialOverlapPolicy.Exclude &&
                    hit.Distance == 0f)
                    continue;
                if (Included(hit.ColliderClass))
                    _ordered[candidates++] = hit;
            }

            SimQueryResult outcome = SimQueryOrdering.OrderAndCopy(
                _ordered, candidates, results, limit);
            if (outcome.Overflowed)
                _diagnostics.Counter(overflowMetric, 1);
            return outcome;
        }

        SimQueryHit ConvertOrThrow(in RaycastHit raw)
        {
            try
            {
                SimQueryValidation.ValidateFiniteNonNegative(
                    raw.distance, "RaycastHit.distance");
            }
            catch (ArgumentOutOfRangeException exception)
            {
                _diagnostics.Counter(SimQueryMetrics.InvalidHitDistance, 1);
                throw new SimWorldQueryException(
                    "PhysX returned invalid hit distance; no results are valid.",
                    exception);
            }

            SimColliderBinding binding =
                _registry.ResolveOrThrow(raw.collider, _diagnostics);
            return new SimQueryHit(
                binding.ColliderId,
                binding.EntityId,
                binding.ColliderClass,
                SimQueryOrdering.QuantizeDistance(raw.distance, _quantum),
                raw.distance,
                SimVectors.ToSim(raw.point),
                SimVectors.ToSim(raw.normal));
        }

        static void Validate(SimQueryHit[] results)
        {
            if (results == null) throw new ArgumentNullException(nameof(results));
            if (results.Length == 0)
                throw new ArgumentException(
                    "Result buffer must not be empty.", nameof(results));
        }

        bool Included(SimColliderClass value)
        {
            int bit = (int)value - 1;
            return bit >= 0 && bit < 8 &&
                   (_classes & (SimColliderClassMask)(1 << bit)) != 0;
        }
    }
}
