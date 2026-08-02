// The fixture's §C8 match config lives alone in this file, the way SimulationProtocol
// lives alone in Protocol.cs, so the rule-6f..6m overlays can replace it — and only it
// — and plant exactly one layout mutation each without perturbing anything else.
//
// It is deliberately shaped to exercise the three things the canonicaliser has to get
// right, and nothing else:
//
//   * `const` and `static` are NOT layout. Neither is per-instance state, so neither is
//     in the struct §C8 freezes at match start. LayoutVersion still reaches the surface
//     through the constants section, which is where a compile-time constant belongs.
//   * a [SimField] classification IS layout when one is present. MovementSubsteps
//     carries one and its neighbours do not, so rule-6j can move the classification
//     alone and nothing else. The full `SimFieldAttribute` spelling and whitespace
//     around the enum qualification are deliberate: both normalise to the same
//     SimFieldClass.SimConfig token as the short spelling.
//   * a type is normalised before it is hashed. `IReadOnlyList< int >` is written with
//     that spacing on purpose: it must canonicalise to `IReadOnlyList<int>`, so
//     reformatting a declaration is not a protocol change. IReadOnlyList is also an
//     immutable holder, so it matches nothing in mutable-containers.tsv and A2-002
//     stays out of these fixtures.

using System.Collections.Generic;

namespace Tarsiege.Simulation
{
    public readonly struct SimulationConfig
    {
        public const ushort LayoutVersion = 1;
        public static readonly ushort DefaultTickRate = 60;

        public readonly ushort ProtocolVersion;
        public readonly ushort TickRate;
        [SimFieldAttribute( SimFieldClass . SimConfig )] public readonly byte MovementSubsteps;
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
