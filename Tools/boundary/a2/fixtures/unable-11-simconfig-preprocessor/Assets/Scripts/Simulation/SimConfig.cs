// BROKEN INPUT: a field of the §C8 match config behind #if UNITY_EDITOR.
// This gate ignores preprocessor directives and analyses every region, which is the
// conservative direction for every other rule — more code scanned. For a LAYOUT it is
// not conservative at all: the surface would claim a field the shipping player does not
// have, so the editor and the player would disagree about the config a client is
// rejected for mismatching. Neither reading is safe, so the layout is refused.

using System.Collections.Generic;

namespace Tarsiege.Simulation
{
    public readonly struct SimulationConfig
    {
        public const ushort LayoutVersion = 1;

        public readonly ushort ProtocolVersion;
        public readonly ushort TickRate;
#if UNITY_EDITOR
        public readonly ushort DebugTickRate;
#endif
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
