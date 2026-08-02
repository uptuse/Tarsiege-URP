// PROPOSED — target path: Assets/Scripts/Simulation/SimTickScope.cs
// Owner: C4 (new file, no existing owner). Not compiled; see README.proposed.md.
//
// This is the signal behind the GameEvents guard the C4 file table asks for:
//
//   "GameEvents.cs — add a [Obsolete]-style guard, or an assert, that raising from
//    inside a tick throws in Editor builds; simulation must record instead."
//
// A guard needs something to read. GameEvents is a static in Tarsiege.Runtime; the host
// that knows a tick is running is in Tarsiege.Simulation.Unity; and those two assemblies
// cannot see each other in either direction that would help. Tarsiege.Simulation is
// below both, so the flag lives here and both sides can reach it.
//
// A STATIC MUTABLE IN THE SIMULATION ASSEMBLY, ARGUED RATHER THAN SNUCK IN. §C4 says
// simulation never reads global singletons, and this is a global. The distinction being
// relied on: no simulation system reads it, and no branch of any tick depends on it. It
// is written by the host at the tick boundary and read only by a guard in presentation,
// so it can never influence a simulation result — remove it entirely and every hash,
// every capture and every replay is byte-identical. That is the property that makes it a
// diagnostic rather than state. It is classified TickScratch, which is exactly what it
// is: valid within one tick, cleared at the boundary.
//
// The alternative — routing the flag through SimContext — does not work, because the
// thing being guarded is a STATIC bus with no context in hand. If it had a context, it
// would not need guarding.
//
// NO [RuntimeInitializeOnLoadMethod]. Tarsiege.Simulation sets noEngineReferences: true,
// so the attribute is unavailable here. With domain reload disabled a leftover `true`
// would survive into the next play session and make every GameEvents raise throw. The
// host calls ResetStatics() at startup; Assets/Tests/EditMode/StaticResetTests.cs is
// where that obligation gets a test, and README.proposed.md § "Files to modify" says so.

namespace Tarsiege.Simulation
{
    /// <summary>
    /// Marks the window during which a simulation tick is executing, so presentation-side
    /// static buses can refuse to be raised from inside one (§C5: "Simulation never calls
    /// the static <c>GameEvents</c> bus. It records domain events").
    /// </summary>
    public static class SimTickScope
    {
        [SimField(SimFieldClass.TickScratch)]
        static bool _insideTick;
        [SimField(SimFieldClass.TickScratch)]
        static int _depth;
        [SimField(SimFieldClass.TickScratch)]
        static int _commitWindowDepth;

        /// <summary>True while a tick is executing on this peer.</summary>
        public static bool IsInsideTick => _insideTick;

        /// <summary>
        /// True while the §C3 <c>CommitConfirmedEffects</c> stage is translating (§C5
        /// layers 2b/3). That stage is BY DESIGN the sanctioned crossing from confirmed
        /// simulation events to presentation — "a commit adapter translates confirmed
        /// events into VFX, audio, UI" — so the <c>GameEvents</c> guard must permit it
        /// while still refusing every layer 1/2a raise earlier in the tick. Only the
        /// commit adapter and the local-cue pump open this window.
        /// </summary>
        public static bool IsCommitWindowOpen => _commitWindowDepth > 0;

        /// <summary>
        /// Nesting depth. Exposed because a depth above 1 is itself a defect worth seeing —
        /// the §C3 pipeline runs once per tick and nothing re-enters it.
        /// </summary>
        public static int Depth => _depth;

        /// <summary>
        /// Called by the host at startup. Not an attribute, and not optional: see the file
        /// header on why domain reload makes this a real hazard rather than tidiness.
        /// </summary>
        public static void ResetStatics()
        {
            _insideTick = false;
            _depth = 0;
            _commitWindowDepth = 0;
        }

        /// <summary>
        /// <c>using (SimTickScope.Enter()) { pipeline.Tick(context); }</c>
        ///
        /// Restores the previous value rather than clearing, so an exception escaping a
        /// tick cannot leave the scope stuck open — a stuck-open scope would make every
        /// legitimate presentation raise throw for the rest of the session, turning one
        /// bug into a dead HUD.
        /// </summary>
        public static Scope Enter() => new Scope(true);

        /// <summary>
        /// <c>using (SimTickScope.EnterCommitWindow()) { handler.TryApply(...); }</c>
        /// Restores the previous depth on dispose for the same stuck-open reason as
        /// <see cref="Enter"/>.
        /// </summary>
        public static CommitWindow EnterCommitWindow() => new CommitWindow(true);

        public readonly struct CommitWindow : System.IDisposable
        {
            readonly int _previousDepth;

            internal CommitWindow(bool open)
            {
                _previousDepth = _commitWindowDepth;
                _commitWindowDepth = open ? _previousDepth + 1 : _previousDepth;
            }

            public void Dispose()
            {
                _commitWindowDepth = _previousDepth;
            }
        }

        public readonly struct Scope : System.IDisposable
        {
            readonly bool _previous;
            readonly int _previousDepth;

            internal Scope(bool inside)
            {
                _previous = _insideTick;
                _previousDepth = _depth;
                _insideTick = inside;
                _depth = _previousDepth + 1;
            }

            public void Dispose()
            {
                _insideTick = _previous;
                _depth = _previousDepth;
            }
        }
    }
}
