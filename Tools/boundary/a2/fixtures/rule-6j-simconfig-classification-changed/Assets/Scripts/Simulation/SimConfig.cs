// PLANTED: MovementSubsteps reclassified SimConfig -> SimState. Nothing about the bytes
// changes; what changes is the §C6 claim about the field — from "frozen at match start"
// to "per-tick simulation state", which is a claim the state hash and the rollback path
// both read. A2-002 stays silent because the field is still classified with a real
// SimFieldClass value, which is exactly why A2-006 has to carry the classification: a
// silent reclassification of a frozen value is a compatibility change nobody sees.

using System.Collections.Generic;

namespace Tarsiege.Simulation
{
    public readonly struct SimulationConfig
    {
        public const ushort LayoutVersion = 1;
        public static readonly ushort DefaultTickRate = 60;

        public readonly ushort ProtocolVersion;
        public readonly ushort TickRate;
        [SimField(SimFieldClass.SimState)] public readonly byte MovementSubsteps;
        public readonly ulong MatchSeed;
        public readonly IReadOnlyList< int > TuningWeights;

        public SimulationConfig(
            ushort protocolVersion,
            ushort tickRate,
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
