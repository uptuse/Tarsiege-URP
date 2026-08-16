using Tarsiege.Simulation;

namespace Tarsiege.SimulationUnity
{
    public static class SimMetrics
    {
        public const ushort TickOverrunBacklogTicks = 1;
        public const ushort CommandsDroppedOldest = 2;
        public const ushort CommandsDuplicate = 3;
        public const ushort TicksCompleted = 4;

        public const ushort CommandsDiscardedByReset = 6;
        public const ushort FatalTickExceptions = 5;

        /// <summary>
        /// D-8. Lifecycle-ordering refusals the authoritative egress reported before it
        /// threw. It is a COUNT of a fail-closed condition, not a tolerance: the throw is
        /// unchanged, and this exists so "the session died of an ordering violation" is a
        /// number an operator can read instead of a stack trace someone has to find.
        ///
        /// <para>These ids live in <c>Tarsiege.SimulationUnity</c> and NOT in
        /// <c>Assets/Scripts/Simulation</c>, which is why appending one costs no protocol
        /// version: A2-006's surface is rooted at the Simulation assembly (config.tsv
        /// <c>sim_root</c>), so a metric id is a runtime instrument rather than a wire
        /// atom. Verified by fingerprint before and after, not assumed.</para>
        /// </summary>
        public const ushort LifecycleOrderingViolations = 7;
    }

    public interface ISimRenderInterpolator
    {
        void ApplyRenderAlpha(float alpha);
    }
}
