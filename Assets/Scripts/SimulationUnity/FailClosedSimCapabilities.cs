using System;
using System.Collections.Generic;
using Tarsiege.Simulation;

namespace Tarsiege.SimulationUnity
{
    /// <summary>
    /// Explicit C1 guards for capabilities delivered by later C bundles. They fail closed:
    /// a system cannot accidentally treat an uninstalled world/lifecycle/event bridge as
    /// a plausible empty world or a successful no-op.
    /// </summary>
    public sealed class C1UnavailableWorldQuery : ISimWorldQuery
    {
        public SimQueryResult Raycast(in SimRaycastQuery query, SimQueryHit[] results) =>
            throw new InvalidOperationException("ISimWorldQuery is unavailable until Phase C2 is bound.");
        public SimQueryResult SphereCast(in SimSphereCastQuery query, SimQueryHit[] results) =>
            throw new InvalidOperationException("ISimWorldQuery is unavailable until Phase C2 is bound.");
        /// <summary>
        /// Refuses like its siblings. A fail-closed seam that silently started answering
        /// would be its own bug, so the conformance suite pins the REFUSAL rather than
        /// exempting this implementation.
        /// </summary>
        public SimQueryResult OverlapSphere(in SimOverlapSphereQuery query, SimQueryHit[] results) =>
            throw new InvalidOperationException("ISimWorldQuery is unavailable until Phase C2 is bound.");
    }

    public sealed class C1UnavailableEntityLifecycle : IEntityLifecycle
    {
        public EntityLifecycleResult Apply(in EntityLifecycleRequest request) =>
            throw new InvalidOperationException("IEntityLifecycle is unavailable until Phase C4 is bound.");
    }

    public sealed class C1UnavailableMutationSink : ISimMutationSink
    {
        public void ComponentMutated(EntityId entity, ComponentTypeId component) =>
            throw new InvalidOperationException("ISimMutationSink has no production C1 consumer.");
    }

    public sealed class C1UnavailableEventSink : ISimEventSink
    {
        public void Emit(in SimulationEvent simulationEvent) =>
            throw new InvalidOperationException("ISimEventSink is unavailable until Phase C4 is bound.");
    }

    /// <summary>Deterministic in-memory diagnostics used by tests, never as a live fallback.</summary>
    public sealed class CountingSimDiagnostics : ISimDiagnostics
    {
        readonly Dictionary<ushort, long> _counters = new Dictionary<ushort, long>();

        public long TraceCount { get; private set; }

        public void Counter(ushort metricId, long delta)
        {
            _counters.TryGetValue(metricId, out long current);
            _counters[metricId] = current + delta;
        }

        public void Trace(ushort traceId, EntityId entity, long value) => TraceCount++;

        public long Total(ushort metricId)
        {
            _counters.TryGetValue(metricId, out long current);
            return current;
        }
    }
}
