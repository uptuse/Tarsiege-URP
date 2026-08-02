using System;
using Tarsiege.Simulation;

namespace Tarsiege
{
    /// <summary>
    /// C4 checkpoint item 4: the bounded layer-2b pump. Drains the router's speculative
    /// cue queue through the at-most-once <see cref="LocalCuePolicy"/> at
    /// <see cref="SimStage.CommitConfirmedEffects"/> order −1 — strictly before the
    /// commit adapter translates layer 3 — so a tick's speculative cues can never be
    /// reordered around its committed effects.
    ///
    /// <para>Predicted-artifact (layer 2a) pumping is deliberately absent: its payload
    /// protocol is C5 work, and inventing it here is exactly what the checkpoint list
    /// defers. The router's artifact queue keeps its lifecycle-service drain seam.</para>
    ///
    /// <para>A cue failure is never fatal. §C5 defines layer 2b loss as cosmetic by
    /// construction, so every non-played outcome is counted through §C13 metrics rather
    /// than thrown — the opposite policy from the commit adapter one order later, whose
    /// layer-3 losses are unacceptable.</para>
    /// </summary>
    public sealed class LocalCuePumpSystem : ISimSystem
    {
        public const uint SystemId = 29;

        [SimField(SimFieldClass.Presentation)]
        readonly SimulationEventRouter _router;
        [SimField(SimFieldClass.Presentation)]
        readonly LocalCuePolicy _cues;
        [SimField(SimFieldClass.SimConfig)]
        readonly int _maxCuesPerTick;

        public uint StableSystemId => SystemId;
        public SimStage Stage => SimStage.CommitConfirmedEffects;
        public short OrderWithinStage => -1;

        /// <summary>Dequeues performed on the most recent live tick. Diagnostics/tests only.</summary>
        public int LastDrainCount { get; private set; }

        public LocalCuePumpSystem(SimulationEventRouter router, LocalCuePolicy cues)
        {
            _router = router ?? throw new ArgumentNullException(nameof(router));
            _cues = cues ?? throw new ArgumentNullException(nameof(cues));

            // Derived, never chosen (§C11): one full queue per tick. A sink that emits
            // new cues while playing cannot extend the drain past the queue's own
            // capacity, so the pump terminates even against a re-entrant sink.
            _maxCuesPerTick = CommittedEventProtocol.MaxReadyEvents;
        }

        public void Tick(in SimContext context)
        {
            // §C5: cues are never replayed. The router already refuses cue enqueues on a
            // replayed tick; skipping the drain too means a cue recorded live and not yet
            // pumped survives an interleaved rollback and still plays — once — on the
            // next live tick, instead of being consumed by a pass that must not play it.
            if (context.IsReplay) return;

            LastDrainCount = 0;
            // The commit window sanctions presentation raises (§C5 layer 2b) for the
            // sink, exactly as the commit adapter does one order later for layer 3.
            using (SimTickScope.EnterCommitWindow())
            {
                while (LastDrainCount < _maxCuesPerTick &&
                       _router.TryDequeueCue(out SimulationEvent cue))
                {
                    LastDrainCount++;
                    LocalCueOutcome outcome = _cues.TryPlay(
                        cue, context.Time.Tick, context.ExecutionMode);
                    switch (outcome.Decision)
                    {
                        case LocalCueDecision.Played:
                            context.Diagnostics.Counter(SimulationEventMetrics.CuesPlayed, 1);
                            break;
                        case LocalCueDecision.SinkFailedConsumed:
                            context.Diagnostics.Counter(SimulationEventMetrics.CuesUncorrectable, 1);
                            break;
                        default:
                            context.Diagnostics.Counter(SimulationEventMetrics.CuesSuppressed, 1);
                            break;
                    }
                }
            }
        }
    }
}
