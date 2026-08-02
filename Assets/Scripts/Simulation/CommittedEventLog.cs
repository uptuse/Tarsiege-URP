// PROPOSED — target path: Assets/Scripts/Simulation/CommittedEventLog.cs
// Owner: C4 (new file, no existing owner). Not compiled; see README.proposed.md.
//
// Pure C#. Lives in Tarsiege.Simulation, whose asmdef sets noEngineReferences: true, so
// nothing here may touch UnityEngine — including [RuntimeInitializeOnLoadMethod], which
// is why static reset is the host's job rather than an attribute (see SimTickScope).
//
// A2-001 runs at ZERO TOLERANCE over this directory, and A2-002 requires a §C6
// classification on every mutable field. Both are satisfied below; the classification
// choice for the log's own state is a judgement, and § "Why Presentation, not SimState"
// argues it rather than asserting it.
//
// THE ONE-SENTENCE VERSION: an event becomes eligible to commit when the confirmation
// frontier reaches its tick, commits at most once per key, and its key is remembered for
// exactly the rollback window plus the retransmission window — after which it is
// forgotten, because a dedup structure that never forgets is a memory leak with a
// two-hour fuse.
//
// D-4 COMPATIBILITY. docs/MULTIPLAYER_B2_D_EXECUTION_MAP.md D-4 stage 1 specifies the
// same mechanism under the name CommittedEventLedger, with the API
//   bool TryCommit(in SimulationEvent, SimTick acknowledgedFrontier)
//   void Trim(SimTick frontier)
//   void ResetToBaseline(SimTick baseline)
//   int RetainedKeyCount { get; }
// All four are present below, with those exact signatures, so reconciling the two
// execution maps is a rename and not a rewrite. README.proposed.md § "The protocol lane
// conflict" covers the rest of the overlap.

using System;

namespace Tarsiege.Simulation
{
    /// <summary>
    /// What the log did with an event. Every value is a §C13 machine-readable outcome;
    /// none of them is "false".
    /// </summary>
    public enum CommittedEventDecision : byte
    {
        /// <summary>Accepted and queued; commits when the frontier reaches its tick.</summary>
        Pending = 1,
        /// <summary>Key already seen with the same type and payload. At-most-once did its job.</summary>
        DuplicateSuppressed = 2,
        /// <summary>Not a layer 3 event. Layers 1, 2a and 2b do not belong here.</summary>
        RejectedWrongLayer = 3,
        /// <summary>Untagged, zero, or unknown-stream action slot; or a zero event type.</summary>
        RejectedInvalidKey = 4,
        /// <summary>Older than the retained window, or older than the post-reconnect baseline.</summary>
        RejectedStale = 5,
        /// <summary>Further ahead of the local tick than a correct peer can be.</summary>
        RejectedFuture = 6,
        /// <summary>
        /// Same key, different event type or payload. NOT a duplicate — see
        /// <see cref="CommittedEventLog"/> § "Why a conflict is not a duplicate".
        /// </summary>
        RejectedKeyConflict = 7,
        /// <summary>A declared capacity was reached. The peer is outside its §C11 budget.</summary>
        RejectedCapacity = 8
    }

    /// <summary>The decision plus the reason code and the key it applies to.</summary>
    public readonly struct CommittedEventOutcome
    {
        public readonly CommittedEventDecision Decision;
        public readonly string Code;
        public readonly SimulationEventKey Key;

        public CommittedEventOutcome(CommittedEventDecision decision, string code, in SimulationEventKey key)
        {
            Decision = decision;
            Code = code ?? string.Empty;
            Key = key;
        }

        public bool Accepted => Decision == CommittedEventDecision.Pending;
    }

    /// <summary>
    /// The bounded committed-event log: dedup on <see cref="SimulationEventKey"/>,
    /// eligibility at the confirmation frontier, trimming behind it, and a hard reset on
    /// reconnect or hard snap.
    ///
    /// <para><b>Why Presentation, not SimState.</b> Every mutable field below is
    /// classified <see cref="SimFieldClass.Presentation"/>, and that is deliberate rather
    /// than lazy. §C6 classifies a field by what capture/restore must do with it, and
    /// this state must survive a restore untouched: if the log were captured and restored,
    /// a rollback would restore the pre-event log, the replayed tick would re-record the
    /// same event as if it were new, and the kill feed would fire twice — the exact defect
    /// at-most-once exists to prevent. It is not <c>SimState</c>, and it is not
    /// <c>TickScratch</c> either, because it deliberately outlives the tick.
    /// <c>Presentation</c> is defensible on §C6's own definition — "never affects
    /// simulation" is true of layer 3 by construction, since a committed effect that fed
    /// back into simulation state would not be layer 3 — and it produces the right
    /// capture/restore/replicate answers (no, no, no). It is still a slightly awkward fit
    /// for state that lives inside <c>Tarsiege.Simulation</c>, and README.proposed.md
    /// § "Open questions" asks whether §C6 should grow a sixth class rather than leaving
    /// the next reader to re-derive this paragraph. A proposal should not widen a frozen
    /// design table on its own initiative.</para>
    ///
    /// <para><b>Why a conflict is not a duplicate.</b> Under this proposal's resolution of
    /// the §C5 ordinal ambiguity, ordinals are allocated per action across ALL event
    /// types (see <see cref="EventOrdinalAllocator"/>), so two events sharing a key while
    /// differing in type cannot arise from correct code. Treating that as a duplicate
    /// would silently drop one; treating it as a fresh event would let a corrupt or
    /// hostile stream fabricate a kill-feed line. It is rejected and named instead. That
    /// choice costs a possible missing event in exchange for no possible fabricated one,
    /// and it is a one-line policy change with a test either way — recorded in
    /// README.proposed.md § "Decisions", not buried here.</para>
    /// </summary>
    public sealed class CommittedEventLog
    {
        struct KeyEntry
        {
            [SimField(SimFieldClass.Presentation)] public ulong Source;
            [SimField(SimFieldClass.Presentation)] public ulong ActionSequence;
            [SimField(SimFieldClass.Presentation)] public ushort Ordinal;
            [SimField(SimFieldClass.Presentation)] public ushort EventType;
            [SimField(SimFieldClass.Presentation)] public ulong PayloadDigest;
        }

        struct TickBucket
        {
            [SimField(SimFieldClass.Presentation)] public SimTick Tick;
            [SimField(SimFieldClass.Presentation)] public bool Occupied;
            [SimField(SimFieldClass.Presentation)] public int Count;
            [SimField(SimFieldClass.Presentation)] public KeyEntry[] Entries;
        }

        [SimField(SimFieldClass.Presentation)]
        readonly TickBucket[] _buckets;
        [SimField(SimFieldClass.Presentation)]
        readonly SimulationEvent[] _pending;
        [SimField(SimFieldClass.Presentation)]
        readonly SimulationEvent[] _ready;
        [SimField(SimFieldClass.Presentation)]
        readonly int[] _promotionScratch;
        [SimField(SimFieldClass.Presentation)]
        readonly bool[] _promotionConsumed;
        [SimField(SimFieldClass.Presentation)]
        readonly ISimDiagnostics _diagnostics;

        [SimField(SimFieldClass.Presentation)]
        int _pendingCount;
        [SimField(SimFieldClass.Presentation)]
        int _readyHead;
        [SimField(SimFieldClass.Presentation)]
        int _readyCount;
        [SimField(SimFieldClass.Presentation)]
        int _retainedKeyCount;
        [SimField(SimFieldClass.Presentation)]
        SimTick _frontier;
        [SimField(SimFieldClass.Presentation)]
        SimTick _baseline;

        /// <param name="diagnostics">
        /// §C13 sink. Optional so unit tests can construct the log bare, but production
        /// wiring always supplies one — every counter below is a diagnosis someone will
        /// need at 60 Hz, and "netcode feels bad" is what its absence looks like.
        /// </param>
        /// <param name="reliableRetransmitTicks">
        /// Override for <see cref="CommittedEventProtocol.ReliableRetransmitTicks"/>. D-4
        /// wants this tunable per match rather than frozen; the window, the dedup ring
        /// size and <see cref="MaxRetainedKeys"/> are all derived from it here, so a
        /// retune cannot leave the bound and the window disagreeing.
        /// </param>
        public CommittedEventLog(
            ISimDiagnostics diagnostics = null,
            ushort reliableRetransmitTicks = CommittedEventProtocol.ReliableRetransmitTicks)
        {
            if (reliableRetransmitTicks == 0)
                throw new ArgumentOutOfRangeException(nameof(reliableRetransmitTicks));

            _diagnostics = diagnostics;

            RetentionTicks = CommittedEventProtocol.RollbackRetentionTicks + reliableRetransmitTicks;
            KeyWindowTicks = RetentionTicks + CommittedEventProtocol.FutureAcceptanceTicks;
            MaxRetainedKeys = KeyWindowTicks * CommittedEventProtocol.MaxCommittedEventsPerTick;

            _buckets = new TickBucket[KeyWindowTicks];
            for (int i = 0; i < _buckets.Length; i++)
                _buckets[i].Entries = new KeyEntry[CommittedEventProtocol.MaxCommittedEventsPerTick];

            _pending = new SimulationEvent[CommittedEventProtocol.MaxPendingEvents];
            _ready = new SimulationEvent[CommittedEventProtocol.MaxReadyEvents];
            _promotionScratch = new int[CommittedEventProtocol.MaxPendingEvents];
            _promotionConsumed = new bool[CommittedEventProtocol.MaxPendingEvents];
        }

        /// <summary>Rollback window + retransmission window, in ticks (§C5).</summary>
        public int RetentionTicks { get; }

        /// <summary>Retention plus the future-acceptance window. Sizes the dedup ring.</summary>
        public int KeyWindowTicks { get; }

        /// <summary>
        /// The bound the frontier test asserts. Derived — window × per-tick budget — never
        /// chosen, exactly as D-4 requires ("the bound is derived from §C2, not chosen").
        /// </summary>
        public int MaxRetainedKeys { get; }

        /// <summary>Last authoritative tick acknowledged by this peer (§C5).</summary>
        public SimTick Frontier => _frontier;

        /// <summary>Tick of the most recent baseline. Keys older than this are gone.</summary>
        public SimTick Baseline => _baseline;

        public int RetainedKeyCount => _retainedKeyCount;
        public int PendingCount => _pendingCount;
        public int ReadyCount => _readyCount;

        // ------------------------------------------------------------------ recording

        /// <summary>
        /// Validate, deduplicate and queue one layer 3 event.
        ///
        /// <para><b>Nothing commits here.</b> Every accepted event lands in the pending
        /// queue regardless of its tick, and only <see cref="Promote"/> moves it to the
        /// ready queue. One data path means one ordering rule, and it is what makes the
        /// next paragraph true.</para>
        ///
        /// <para><b>Why replay cannot commit, structurally.</b> A rollback replays from
        /// the last confirmed state forward, so every replayed tick is strictly AHEAD of
        /// the confirmation frontier. Ahead of the frontier is exactly the condition
        /// <see cref="Promote"/> refuses to promote on. So "never during replay" (§C5
        /// layer 3) falls out of the frontier gate rather than needing a mode flag to
        /// enforce it — and <paramref name="executionMode"/> is used only to detect the
        /// contradiction: a replayed tick at or behind the frontier means something
        /// replayed already-confirmed history, which is a bug worth naming rather than
        /// absorbing.</para>
        /// </summary>
        public CommittedEventOutcome Record(
            in SimulationEvent simulationEvent,
            SimTick currentTick,
            SimulationExecutionMode executionMode)
        {
            SimulationEventKey key = simulationEvent.Key;

            if (simulationEvent.Layer != SimulationEffectLayer.CommittedEffect)
                return Reject(CommittedEventDecision.RejectedWrongLayer, SimulationEventCodes.WrongLayer, key);

            // SimulationEvent's constructor rejects a zero type, but `default(SimulationEvent)`
            // bypasses every constructor in the language. The receiving end revalidates.
            if (simulationEvent.EventType == 0)
                return Reject(CommittedEventDecision.RejectedInvalidKey, SimulationEventCodes.ZeroEventType, key);

            if (key.Source.Value == 0UL)
                return Reject(CommittedEventDecision.RejectedInvalidKey, "event.zero_source", key);

            if (!SimulationEventKeys.Validate(key, out _, out string keyCode))
                return Reject(CommittedEventDecision.RejectedInvalidKey, keyCode, key);

            if (key.Tick < _baseline)
                return Reject(CommittedEventDecision.RejectedStale, SimulationEventCodes.StaleBeforeBaseline, key);

            if (key.Tick.Value + (ulong)RetentionTicks < currentTick.Value)
                return Reject(CommittedEventDecision.RejectedStale, SimulationEventCodes.OutsideRetentionWindow, key);

            if (key.Tick.Value > currentTick.Value + CommittedEventProtocol.FutureAcceptanceTicks)
                return Reject(CommittedEventDecision.RejectedFuture, SimulationEventCodes.BeyondFutureWindow, key);

            if (executionMode == SimulationExecutionMode.Replay && key.Tick <= _frontier)
            {
                // Replaying confirmed history. Suppress rather than accept: the frontier
                // is supposed to make this unreachable, and an unreachable branch that
                // silently starts executing is how at-most-once dies.
                Count(SimulationEventMetrics.ReplaySuppressions, 1);
                return Reject(CommittedEventDecision.RejectedStale, "event.replay_behind_frontier", key);
            }

            // Capacity is checked BEFORE the key is registered. Registering first and then
            // failing to queue would suppress every future retransmission of an event that
            // never committed — a permanently lost kill feed, produced by a transient
            // overflow.
            if (_pendingCount >= _pending.Length)
                return Reject(CommittedEventDecision.RejectedCapacity, SimulationEventCodes.PendingCapacityExceeded, key);

            ulong digest = PayloadDigest(simulationEvent);
            CommittedEventOutcome registration = TryRegisterKey(key, simulationEvent.EventType, digest);
            if (!registration.Accepted) return registration;

            _pending[_pendingCount++] = simulationEvent;
            Count(SimulationEventMetrics.EventsRecorded, 1);
            return new CommittedEventOutcome(CommittedEventDecision.Pending, string.Empty, key);
        }

        CommittedEventOutcome TryRegisterKey(in SimulationEventKey key, ushort eventType, ulong digest)
        {
            ref TickBucket bucket = ref _buckets[(int)(key.Tick.Value % (ulong)_buckets.Length)];

            if (bucket.Occupied && bucket.Tick != key.Tick)
            {
                // The window checks above make a live-tick collision impossible: the ring
                // is exactly as long as the span of ticks a key may address. If this ever
                // fires, the ring and the window have drifted apart — name it loudly
                // rather than quietly evicting a key that is still needed.
                if (bucket.Tick.Value + (ulong)RetentionTicks >= key.Tick.Value &&
                    bucket.Tick.Value <= key.Tick.Value + CommittedEventProtocol.FutureAcceptanceTicks)
                {
                    Count(SimulationEventMetrics.KeyConflicts, 1);
                    return new CommittedEventOutcome(
                        CommittedEventDecision.RejectedKeyConflict,
                        SimulationEventCodes.BucketWindowConflict,
                        key);
                }

                ReclaimBucket(ref bucket);
            }

            if (!bucket.Occupied)
            {
                bucket.Occupied = true;
                bucket.Tick = key.Tick;
                bucket.Count = 0;
            }

            for (int i = 0; i < bucket.Count; i++)
            {
                ref KeyEntry entry = ref bucket.Entries[i];
                if (entry.Source != key.Source.Value ||
                    entry.ActionSequence != key.ActionSequence ||
                    entry.Ordinal != key.PerActionOrdinal)
                    continue;

                if (entry.EventType != eventType)
                {
                    Count(SimulationEventMetrics.KeyConflicts, 1);
                    return new CommittedEventOutcome(
                        CommittedEventDecision.RejectedKeyConflict,
                        SimulationEventCodes.KeyTypeConflict,
                        key);
                }

                if (entry.PayloadDigest != digest)
                {
                    Count(SimulationEventMetrics.KeyConflicts, 1);
                    return new CommittedEventOutcome(
                        CommittedEventDecision.RejectedKeyConflict,
                        SimulationEventCodes.KeyPayloadConflict,
                        key);
                }

                // The retransmission and replay case. This is the mechanism working, not
                // an error: §C5's "at-most-once locally, under replay AND retransmission".
                Count(SimulationEventMetrics.DuplicatesSuppressed, 1);
                return new CommittedEventOutcome(
                    CommittedEventDecision.DuplicateSuppressed,
                    SimulationEventCodes.DuplicateSuppressed,
                    key);
            }

            if (bucket.Count >= bucket.Entries.Length)
            {
                Count(SimulationEventMetrics.EventsRejected, 1);
                return new CommittedEventOutcome(
                    CommittedEventDecision.RejectedCapacity,
                    SimulationEventCodes.PerTickCapacityExceeded,
                    key);
            }

            bucket.Entries[bucket.Count].Source = key.Source.Value;
            bucket.Entries[bucket.Count].ActionSequence = key.ActionSequence;
            bucket.Entries[bucket.Count].Ordinal = key.PerActionOrdinal;
            bucket.Entries[bucket.Count].EventType = eventType;
            bucket.Entries[bucket.Count].PayloadDigest = digest;
            bucket.Count++;
            _retainedKeyCount++;

            return new CommittedEventOutcome(CommittedEventDecision.Pending, string.Empty, key);
        }

        // ------------------------------------------------------------------- frontier

        /// <summary>
        /// Move the confirmation frontier to the last authoritative tick this peer has
        /// acknowledged, trim behind it, and promote everything that just became
        /// eligible. Returns the number promoted.
        ///
        /// The frontier is monotonic. A lower value is ignored and counted — retreating it
        /// would un-commit history, and the only legitimate way backwards is
        /// <see cref="ResetToBaseline"/>, which says so in its name.
        /// </summary>
        public int AdvanceFrontier(SimTick acknowledgedTick)
        {
            if (acknowledgedTick < _frontier)
            {
                Count(SimulationEventMetrics.EventsRejected, 1);
                return 0;
            }

            _frontier = acknowledgedTick;
            Trim(_frontier);
            return Promote();
        }

        /// <summary>
        /// Release keys that are older than the retention window. D-4 API shape.
        ///
        /// A full ring scan (<see cref="KeyWindowTicks"/> slots) rather than an amortised
        /// eviction, because <see cref="RetainedKeyCount"/> has to be honest the instant
        /// the frontier moves — the C4 bound test reads it right after — and 160
        /// iterations at 60 Hz is not a budget anyone will notice.
        /// </summary>
        public void Trim(SimTick frontier)
        {
            for (int i = 0; i < _buckets.Length; i++)
            {
                ref TickBucket bucket = ref _buckets[i];
                if (!bucket.Occupied) continue;
                if (bucket.Tick.Value + (ulong)RetentionTicks >= frontier.Value) continue;
                ReclaimBucket(ref bucket);
            }
        }

        /// <summary>
        /// Reconnect or hard snap. §C5, verbatim: "the frontier resets and keys older than
        /// the new baseline are discarded."
        ///
        /// Pending and ready events are dropped whole. They belong to a session that no
        /// longer exists, and committing them after a snap would narrate a world the
        /// player never sees. Keys at or after the baseline are RETAINED — a retransmit
        /// crossing the reconnect is still a duplicate, and dropping those keys is how a
        /// reconnect produces a doubled kill feed.
        /// </summary>
        public void ResetToBaseline(SimTick baseline)
        {
            for (int i = 0; i < _buckets.Length; i++)
            {
                ref TickBucket bucket = ref _buckets[i];
                if (!bucket.Occupied) continue;
                if (bucket.Tick.Value >= baseline.Value) continue;
                ReclaimBucket(ref bucket);
            }

            _pendingCount = 0;
            _readyHead = 0;
            _readyCount = 0;
            _baseline = baseline;
            _frontier = baseline;
            Count(SimulationEventMetrics.FrontierResets, 1);
        }

        /// <summary>
        /// Move every pending event whose tick has been confirmed onto the ready queue, in
        /// canonical key order.
        ///
        /// Called by <see cref="AdvanceFrontier"/>, and separately by the commit adapter
        /// each tick so that an event arriving after its tick was already acknowledged
        /// does not wait for the frontier to move again.
        /// </summary>
        public int Promote()
        {
            int eligible = 0;
            for (int i = 0; i < _pendingCount; i++)
            {
                _promotionConsumed[i] = false;
                if (_pending[i].Key.Tick > _frontier) continue;
                _promotionScratch[eligible++] = i;
            }

            if (eligible == 0) return 0;

            // Insertion sort over the eligible indices. Bounded by MaxPendingEvents and
            // typically a handful; a total-order comparator makes stability irrelevant.
            for (int i = 1; i < eligible; i++)
            {
                int current = _promotionScratch[i];
                int j = i - 1;
                while (j >= 0 &&
                       SimulationEventKeys.Compare(_pending[_promotionScratch[j]].Key, _pending[current].Key) > 0)
                {
                    _promotionScratch[j + 1] = _promotionScratch[j];
                    j--;
                }
                _promotionScratch[j + 1] = current;
            }

            int promoted = 0;
            for (int i = 0; i < eligible; i++)
            {
                if (_readyCount >= _ready.Length)
                {
                    // Leave the rest pending. Dropping a confirmed event to make room is
                    // the one thing this structure must never do.
                    Count(SimulationEventMetrics.EventsRejected, 1);
                    break;
                }

                int index = _promotionScratch[i];
                _ready[(_readyHead + _readyCount) % _ready.Length] = _pending[index];
                _readyCount++;
                _promotionConsumed[index] = true;
                promoted++;
            }

            if (promoted > 0)
            {
                // Single pass, order preserving: a partially promoted batch leaves the
                // remainder in the same relative order, so the next Promote sees the same
                // sequence it would have seen had the ready queue been larger.
                int write = 0;
                for (int read = 0; read < _pendingCount; read++)
                {
                    if (_promotionConsumed[read]) continue;
                    _pending[write++] = _pending[read];
                }

                for (int i = write; i < _pendingCount; i++) _pending[i] = default;
                _pendingCount = write;
            }

            Count(SimulationEventMetrics.EventsCommitted, promoted);
            return promoted;
        }

        // ---------------------------------------------------------------------- drain

        /// <summary>
        /// Take the next confirmed event, in canonical order. The commit adapter is the
        /// only caller; §C5 allows exactly one translator from confirmed event to
        /// presentation.
        /// </summary>
        public bool TryDequeueCommitted(out SimulationEvent simulationEvent)
        {
            if (_readyCount == 0)
            {
                simulationEvent = default;
                return false;
            }

            simulationEvent = _ready[_readyHead];
            _ready[_readyHead] = default;
            _readyHead = (_readyHead + 1) % _ready.Length;
            _readyCount--;
            return true;
        }

        /// <summary>
        /// D-4's stated API shape: record at the acknowledged frontier and report whether
        /// this call is the one that made the event committable. A convenience over
        /// <see cref="Record"/> + <see cref="AdvanceFrontier"/>, kept so the two execution
        /// maps' contracts are satisfied by one type.
        /// </summary>
        public bool TryCommit(in SimulationEvent simulationEvent, SimTick acknowledgedFrontier)
        {
            AdvanceFrontier(acknowledgedFrontier);
            CommittedEventOutcome outcome = Record(simulationEvent, acknowledgedFrontier, SimulationExecutionMode.Live);
            if (!outcome.Accepted) return false;

            Promote();
            return simulationEvent.Key.Tick <= _frontier;
        }

        // ----------------------------------------------------------------- internals

        void ReclaimBucket(ref TickBucket bucket)
        {
            _retainedKeyCount -= bucket.Count;
            Count(SimulationEventMetrics.KeysTrimmed, bucket.Count);
            bucket.Count = 0;
            bucket.Occupied = false;
            bucket.Tick = default;
        }

        CommittedEventOutcome Reject(CommittedEventDecision decision, string code, in SimulationEventKey key)
        {
            Count(SimulationEventMetrics.EventsRejected, 1);
            return new CommittedEventOutcome(decision, code, key);
        }

        void Count(ushort metric, long delta)
        {
            if (delta == 0) return;
            _diagnostics?.Counter(metric, delta);
        }

        /// <summary>
        /// FNV-1a over the payload, via the same builder the state hashes use. Its only
        /// job is to distinguish "the same event, resent" from "a different event wearing
        /// the same key" — it is not a security check, and a payload conflict is reported
        /// rather than trusted either way.
        /// </summary>
        static ulong PayloadDigest(in SimulationEvent simulationEvent)
        {
            var builder = new StateHashBuilder();
            builder.AppendUInt16(simulationEvent.EventType);
            ReadOnlySpan<byte> payload = simulationEvent.Payload.Span;
            builder.AppendUInt32((uint)payload.Length);
            builder.AppendBytes(payload);
            return builder.Value;
        }
    }
}
