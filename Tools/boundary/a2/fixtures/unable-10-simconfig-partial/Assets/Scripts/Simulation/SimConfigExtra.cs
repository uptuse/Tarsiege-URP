// The other half. See SimConfig.cs.

using System.Collections.Generic;

namespace Tarsiege.Simulation
{
    public readonly partial struct SimulationConfig
    {
        [SimField(SimFieldClass.SimConfig)] public readonly byte MovementSubsteps;
        public readonly ulong MatchSeed;
        public readonly IReadOnlyList< int > TuningWeights;
    }
}
