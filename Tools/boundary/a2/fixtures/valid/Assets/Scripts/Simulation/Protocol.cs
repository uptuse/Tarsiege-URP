// The fixture's protocol constants live alone in this file so that
// rule-6-protocol-surface-drift can replace it — and only it — to plant a schema
// change with no version bump.

namespace Tarsiege.Simulation
{
    public static class SimulationProtocol
    {
        public const ushort Version = 1;
        public const ushort AuthoritativeTickRate = 60;
        public const ushort CommandHistoryTicks = 128;
    }
}
