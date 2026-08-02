// PLANTED VIOLATION (A2-002). _corrections is `readonly`, and every tick pushes into
// it. `readonly` pins the reference; the list keeps mutating behind it, so this is
// simulation state with no §C6 classification — the exact field the old rule waved
// through because it saw a keyword instead of a type.
using System.Collections.Generic;

namespace Tarsiege.Simulation
{
    public sealed class PendingCorrections
    {
        readonly List<int> _corrections = new List<int>();

        public void Note(int tick) => _corrections.Add(tick);
        public int Count => _corrections.Count;
    }
}
