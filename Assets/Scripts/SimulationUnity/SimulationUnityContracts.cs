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
    }

    public interface ISimRenderInterpolator
    {
        void ApplyRenderAlpha(float alpha);
    }
}
