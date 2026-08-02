// PLANTED: TickRate widened from ushort to uint. Same name, same position, same
// classification, two more bytes on the wire and a different canonical encoding — the
// change most likely to be made as "just a tuning headroom fix" and least likely to be
// noticed by a gate that only counts fields.

using System.Collections.Generic;

namespace Tarsiege.Simulation
{
    public readonly struct SimulationConfig
    {
        public const ushort LayoutVersion = 1;
        public static readonly ushort DefaultTickRate = 60;

        public readonly ushort ProtocolVersion;
        public readonly uint TickRate;
        [SimField(SimFieldClass.SimConfig)] public readonly byte MovementSubsteps;
        public readonly ulong MatchSeed;
        public readonly IReadOnlyList< int > TuningWeights;

        public SimulationConfig(
            ushort protocolVersion,
            uint tickRate,
            byte movementSubsteps,
            ulong matchSeed,
            IReadOnlyList<int> tuningWeights)
        {
            ProtocolVersion = protocolVersion;
            TickRate = tickRate;
            MovementSubsteps = movementSubsteps;
            MatchSeed = matchSeed;
            TuningWeights = tuningWeights;
        }
    }
}
