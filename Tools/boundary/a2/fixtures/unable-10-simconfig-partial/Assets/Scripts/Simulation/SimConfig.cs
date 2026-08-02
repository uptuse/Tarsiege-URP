// BROKEN INPUT: the §C8 match config split across two partial declarations.
// Half of the fields live in SimConfigExtra.cs. C# does not define which half the
// compiler lays out first, so "declaration order" stops being a property of any one
// file — and the surface would pin whichever order this gate happened to read.

using System.Collections.Generic;

namespace Tarsiege.Simulation
{
    public readonly partial struct SimulationConfig
    {
        public const ushort LayoutVersion = 1;

        public readonly ushort ProtocolVersion;
        public readonly ushort TickRate;
    }
}
