// BROKEN INPUT: `public readonly ushort ProtocolVersion, TickRate;`.
// scan-cs.awk does not split declarators — it records the LAST one and marks the record
// MULTI — so the layout would silently lose ProtocolVersion and renumber everything
// after it. A layout that is missing a field is not a shorter layout, it is a wrong one.

using System.Collections.Generic;

namespace Tarsiege.Simulation
{
    public readonly struct SimulationConfig
    {
        public const ushort LayoutVersion = 1;

        public readonly ushort ProtocolVersion, TickRate;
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
