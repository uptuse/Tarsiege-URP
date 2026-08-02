// BROKEN INPUT: `public readonly (ushort, ushort) Bounds;`.
// try_field() in scan-cs.awk rejects any declarator containing parentheses and returns
// without emitting a record, so this field exists on the wire and does not exist in the
// surface — the precise shape of the hole A2-006 is being widened to close. The layout
// scanner sees a parenthesised declarator that is not a method declaration and refuses.

using System.Collections.Generic;

namespace Tarsiege.Simulation
{
    public readonly struct SimulationConfig
    {
        public const ushort LayoutVersion = 1;

        public readonly ushort ProtocolVersion;
        public readonly ushort TickRate;
        public readonly (ushort, ushort) Bounds;
        [SimField(SimFieldClass.SimConfig)] public readonly byte MovementSubsteps;
        public readonly ulong MatchSeed;
        public readonly IReadOnlyList< int > TuningWeights;

        public SimulationConfig(ulong matchSeed, IReadOnlyList<int> tuningWeights)
        {
            ProtocolVersion = 1;
            TickRate = 60;
            Bounds = (1, 2);
            MovementSubsteps = 2;
            MatchSeed = matchSeed;
            TuningWeights = tuningWeights;
        }
    }
}
