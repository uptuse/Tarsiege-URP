// PLANTED VIOLATION (A2-006). CommandHistoryTicks doubled — how far back the server
// keeps client commands, which both peers must agree on — with Version left at 1 and
// the golden vectors untouched.

namespace Tarsiege.Simulation
{
    public static class SimulationProtocol
    {
        public const ushort Version = 1;
        public const ushort AuthoritativeTickRate = 60;
        public const ushort CommandHistoryTicks = 256;
    }
}
