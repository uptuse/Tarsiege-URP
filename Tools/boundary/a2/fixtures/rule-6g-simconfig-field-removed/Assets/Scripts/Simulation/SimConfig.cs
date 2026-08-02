// PLANTED: MatchSeed deleted from the §C8 match config, with no version bump. Removing
// a frozen value is the same compatibility break as adding one: a peer that still sends
// it, or still expects it in the hash, is talking to a different protocol.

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
        public readonly IReadOnlyList< int > TuningWeights;

        public SimulationConfig(
            ushort protocolVersion,
            ushort tickRate,
            byte movementSubsteps,
            IReadOnlyList<int> tuningWeights)
        {
            ProtocolVersion = protocolVersion;
            TickRate = tickRate;
            MovementSubsteps = movementSubsteps;
            TuningWeights = tuningWeights;
        }
    }
}
