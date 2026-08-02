// PLANTED: ProtocolVersion and TickRate swapped. Nothing is added, nothing is removed,
// no type and no name changes — the multiset of fields is identical to the valid tree.
//
// This is the discriminating layout fixture. §C8 says the content hash is built from
// "stable IDs and normalized protocol values, IN A FIXED ORDER and byte format", so
// order is layout, which is why the simconfig section is emitted in declaration order
// and never sorted. If the canonicaliser sorted its fields — the way the constant and
// enum sections legitimately do — this overlay would be byte-identical to the baseline
// and A2-006 would stay silent while the wire format changed underneath it.

using System.Collections.Generic;

namespace Tarsiege.Simulation
{
    public readonly struct SimulationConfig
    {
        public const ushort LayoutVersion = 1;
        public static readonly ushort DefaultTickRate = 60;

        public readonly ushort TickRate;
        public readonly ushort ProtocolVersion;
        [SimField(SimFieldClass.SimConfig)] public readonly byte MovementSubsteps;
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
