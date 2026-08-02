// PLANTED: a sixth instance field appended to the §C8 match config, with no version
// bump. This is the exact move docs/MULTIPLAYER_B2_D_EXECUTION_MAP.md §6.3 recorded as
// free — "adding a §C8-relevant field to it moves no fingerprint and needs no version
// bump" — because the surface did not contain SimulationConfig. It must not be free.

using System.Collections.Generic;

namespace Tarsiege.Simulation
{
    public readonly struct SimulationConfig
    {
        public const ushort LayoutVersion = 1;
        public static readonly ushort DefaultTickRate = 60;

        public readonly ushort ProtocolVersion;
        public readonly ushort TickRate;
        [SimField(SimFieldClass.SimConfig)] public readonly byte MovementSubsteps;
        public readonly ulong MatchSeed;
        public readonly IReadOnlyList< int > TuningWeights;
        public readonly float GravityScale;

        public SimulationConfig(
            ushort protocolVersion,
            ushort tickRate,
            byte movementSubsteps,
            ulong matchSeed,
            IReadOnlyList<int> tuningWeights,
            float gravityScale)
        {
            ProtocolVersion = protocolVersion;
            TickRate = tickRate;
            MovementSubsteps = movementSubsteps;
            MatchSeed = matchSeed;
            TuningWeights = tuningWeights;
            GravityScale = gravityScale;
        }
    }
}
