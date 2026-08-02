// PROPOSED — target path: Assets/Scripts/Simulation/SimulationEventRouter.cs
// Owner: C4 (new file, no existing owner). Not compiled; see README.proposed.md.
//
// WHY THIS FILE EXISTS AND THE C4 FILE TABLE DOES NOT LIST IT.
//
// ISimEventSink is `void Emit(in SimulationEvent)` — one method, no tick, no mode, no
// return. It is already defined in SimulationCapabilities.cs and SimContext holds it, so
// C4 may not change its shape. But the committed-event log needs three things Emit does
// not carry: the current tick (to size the staleness window), the execution mode (to
// name a replay that has run behind the frontier), and somewhere to put the outcome.
//
// It also needs a router at all, because Emit receives ALL FOUR §C5 layers through one
// method while the four have nothing in common downstream: layer 1 is not an event and
// must not be here, layer 2a is consumed by the lifecycle service in
// Tarsiege.Simulation.Unity, layer 2b by presentation in Tarsiege.Runtime, and layer 3 by
// the committed log in this assembly. Simulation cannot reference either of the other
// two, so it cannot push; it buffers, and they pull.
//
// That is the whole design: one sink, four layers, three bounded queues and one log,
// with the assembly direction (§C1) intact in every direction.

using System;

namespace Tarsiege.Simulation
{
    /// <summary>
    /// The <see cref="ISimEventSink"/> implementation the host installs on
    /// <see cref="SimContext"/>. Classifies by §C5 layer, allocates ordinals, and holds
    /// the bounded queues the other two assemblies drain.
    /// </summary>
    public sealed class SimulationEventRouter : ISimEventSink
    {
        [SimField(SimFieldClass.Presentation)]
        readonly CommittedEventLog _log;
        [SimField(SimFieldClass.TickScratch)]
        readonly EventOrdinalAllocator _ordinals = new EventOrdinalAllocator();
        [SimField(SimFieldClass.Presentation)]
        readonly SimulationEvent[] _artifacts = new SimulationEvent[CommittedEventProtocol.MaxPredictedArtifacts];
        [SimField(SimFieldClass.Presentation)]
        readonly SimulationEvent[] _cues = new SimulationEvent[CommittedEventProtocol.MaxReadyEvents];
        [SimField(SimFieldClass.Presentation)]
        readonly ISimDiagnostics _diagnostics;

        [SimField(SimFieldClass.Presentation)]
        int _artifactHead;
        [SimField(SimFieldClass.Presentation)]
        int _artifactCount;
        [SimField(SimFieldClass.Presentation)]
        int _cueHead;
        [SimField(SimFieldClass.Presentation)]
        int _cueCount;
        [SimField(SimFieldClass.TickScratch)]
        SimTick _tick;
        [SimField(SimFieldClass.TickScratch)]
        SimulationExecutionMode _mode;
        [SimField(SimFieldClass.TickScratch)]
        CommittedEventOutcome _lastOutcome;

        public SimulationEventRouter(CommittedEventLog log, ISimDiagnostics diagnostics = null)
        {
            _log = log ?? throw new ArgumentNullException(nameof(log));
            _diagnostics = diagnostics;
            _mode = SimulationExecutionMode.Live;
        }

        public CommittedEventLog Log => _log;

        /// <summary>Outcome of the most recent <see cref="Emit"/>. For tests and diagnostics only.</summary>
        public CommittedEventOutcome LastOutcome => _lastOutcome;

        public int PendingArtifactCount => _artifactCount;
        public int PendingCueCount => _cueCount;

        /// <summary>
        /// Called by the host once per tick, before any system runs — INCLUDING on replayed
        /// ticks. Clearing the ordinal allocator on a replayed tick is what makes the
        /// replay reproduce identical keys, which is what lets the log recognise replayed
        /// events as duplicates. Skipping it "because it is only a replay" breaks
        /// at-most-once in a way no test of the log alone would catch.
        /// </summary>
        public void BeginTick(in SimContext context)
        {
            _tick = context.Time.Tick;
            _mode = context.ExecutionMode;
            _ordinals.BeginTick(_tick);
        }

        /// <summary>
        /// Allocate the next key for an action in the current tick. Emitters call this
        /// rather than constructing a key by hand — a hand-rolled ordinal is exactly the
        /// per-type-counter mistake the §C5 ambiguity invites.
        /// </summary>
        public bool TryAllocateKey(
            EntityId source,
            ActionStreamId action,
            out SimulationEventKey key,
            out string code)
        {
            key = default;
            if (!_ordinals.TryNext(source, action, out ushort ordinal, out code))
            {
                _diagnostics?.Counter(SimulationEventMetrics.EventsRejected, 1);
                return false;
            }

            key = SimulationEventKeys.Create(source, _tick, action, ordinal);
            return true;
        }

        public void Emit(in SimulationEvent simulationEvent)
        {
            switch (simulationEvent.Layer)
            {
                case SimulationEffectLayer.CommittedEffect:
                    _lastOutcome = _log.Record(simulationEvent, _tick, _mode);
                    return;

                case SimulationEffectLayer.ReversiblePredictedArtifact:
                    Enqueue(_artifacts, ref _artifactHead, ref _artifactCount, simulationEvent, "event.artifact_queue_full");
                    return;

                case SimulationEffectLayer.SpeculativeLocalCue:
                    // §C5: a cue is never replayed during rollback. Dropping it here rather
                    // than at the presentation end means a replayed tick costs nothing and
                    // no cue key is consumed by a pass that must not have played one.
                    if (_mode == SimulationExecutionMode.Replay)
                    {
                        _diagnostics?.Counter(SimulationEventMetrics.CuesSuppressed, 1);
                        _lastOutcome = new CommittedEventOutcome(
                            CommittedEventDecision.RejectedStale,
                            "event.cue_suppressed_on_replay",
                            simulationEvent.Key);
                        return;
                    }

                    Enqueue(_cues, ref _cueHead, ref _cueCount, simulationEvent, "event.cue_queue_full");
                    return;

                case SimulationEffectLayer.DeterministicMutation:
                default:
                    // Layer 1 is a mutation, not an event. Something recorded state change
                    // as a message; that is a design error at the call site, and naming it
                    // is more useful than a queue that quietly grows.
                    _diagnostics?.Counter(SimulationEventMetrics.EventsRejected, 1);
                    _lastOutcome = new CommittedEventOutcome(
                        CommittedEventDecision.RejectedWrongLayer,
                        SimulationEventCodes.WrongLayer,
                        simulationEvent.Key);
                    return;
            }
        }

        /// <summary>Drained by the entity lifecycle service (layer 2a).</summary>
        public bool TryDequeueArtifact(out SimulationEvent simulationEvent) =>
            Dequeue(_artifacts, ref _artifactHead, ref _artifactCount, out simulationEvent);

        /// <summary>Drained by presentation (layer 2b).</summary>
        public bool TryDequeueCue(out SimulationEvent simulationEvent) =>
            Dequeue(_cues, ref _cueHead, ref _cueCount, out simulationEvent);

        /// <summary>
        /// Reconnect or hard snap. Drops both speculative queues and resets the log's
        /// frontier; the queues hold requests about a world the peer no longer has.
        /// </summary>
        public void ResetToBaseline(SimTick baseline)
        {
            _artifactHead = 0;
            _artifactCount = 0;
            _cueHead = 0;
            _cueCount = 0;
            _log.ResetToBaseline(baseline);
        }

        /// <summary>
        /// Overflow drops the NEWEST, not the oldest, and says so.
        ///
        /// For layer 2a that is the recoverable direction: a dropped predicted spawn means
        /// this shot is not predicted, and the authoritative version still arrives and
        /// spawns normally. Evicting an older artifact instead would orphan an instance
        /// that something already holds a PredictionId for. For layer 2b the loss is
        /// cosmetic by definition. Neither is silent.
        /// </summary>
        void Enqueue(
            SimulationEvent[] queue,
            ref int head,
            ref int count,
            in SimulationEvent simulationEvent,
            string code)
        {
            if (count >= queue.Length)
            {
                _diagnostics?.Counter(SimulationEventMetrics.EventsRejected, 1);
                _lastOutcome = new CommittedEventOutcome(
                    CommittedEventDecision.RejectedCapacity,
                    code,
                    simulationEvent.Key);
                return;
            }

            queue[(head + count) % queue.Length] = simulationEvent;
            count++;
            _lastOutcome = new CommittedEventOutcome(
                CommittedEventDecision.Pending,
                string.Empty,
                simulationEvent.Key);
        }

        static bool Dequeue(SimulationEvent[] queue, ref int head, ref int count, out SimulationEvent simulationEvent)
        {
            if (count == 0)
            {
                simulationEvent = default;
                return false;
            }

            simulationEvent = queue[head];
            queue[head] = default;
            head = (head + 1) % queue.Length;
            count--;
            return true;
        }
    }
}
