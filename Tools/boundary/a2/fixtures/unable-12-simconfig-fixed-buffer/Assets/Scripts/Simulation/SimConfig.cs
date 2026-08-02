// BROKEN INPUT: `public fixed byte Reserved[8];`.
// scan-cs.awk treats `fixed` as a modifier, then finds a declarator name of `Reserved[8]`
// that is not an identifier, and returns without a record — eight bytes of the frozen
// config, invisible. The layout scanner reaches the same declarator, cannot name it, and
// refuses instead of dropping it.

using System.Collections.Generic;

namespace Tarsiege.Simulation
{
    public unsafe readonly struct SimulationConfig
    {
        public const ushort LayoutVersion = 1;

        public readonly ushort ProtocolVersion;
        public readonly ushort TickRate;
        public fixed byte Reserved[8];
        [SimField(SimFieldClass.SimConfig)] public readonly byte MovementSubsteps;
        public readonly ulong MatchSeed;
        public readonly IReadOnlyList< int > TuningWeights;

        public SimulationConfig(ulong matchSeed, IReadOnlyList<int> tuningWeights)
        {
            ProtocolVersion = 1;
            TickRate = 60;
            MovementSubsteps = 2;
            MatchSeed = matchSeed;
            TuningWeights = tuningWeights;
        }
    }
}
