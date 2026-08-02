// BROKEN INPUT: the §C8 match config renamed out from under protocol_config_type.
// The surface is defined to carry a SimulationConfig section; a tree that declares no
// such type does not get a shorter surface, it gets a refusal. Printing a fingerprint
// here would print the fingerprint of a surface with a section silently missing, at
// exactly the moment somebody is about to paste it into protocol-history.tsv.

using System.Collections.Generic;

namespace Tarsiege.Simulation
{
    public readonly struct MatchConfig
    {
        public readonly ushort ProtocolVersion;
        public readonly ushort TickRate;

        public MatchConfig(ushort protocolVersion, ushort tickRate)
        {
            ProtocolVersion = protocolVersion;
            TickRate = tickRate;
        }
    }
}
