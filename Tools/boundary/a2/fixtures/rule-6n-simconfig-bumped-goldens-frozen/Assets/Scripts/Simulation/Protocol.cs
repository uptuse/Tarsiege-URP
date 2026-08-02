// PLANTED, with rule-6n's SimConfig.cs: a sixth field on the §C8 match config AND the
// version bump that change requires — but the goldens are byte-identical.
//
// This is the other half of the restate-or-bump decision. A bump is a claim that peers
// on either side of it cannot understand each other; the golden file is where the new
// shape is written down. Bumping alone moves a number and records nothing, so the gate
// says so, and it says so twice: the SimulationConfigLayout row still carries the old
// layout, and the golden digest is unchanged across a schema change.

namespace Tarsiege.Simulation
{
    public static class SimulationProtocol
    {
        public const ushort Version = 2;
        public const ushort AuthoritativeTickRate = 60;
        public const ushort CommandHistoryTicks = 128;
    }
}
