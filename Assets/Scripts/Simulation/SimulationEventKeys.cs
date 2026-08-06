// LANDED — C4 checkpoint (committed lifecycle + event machinery). Owner: C4.
// This file IS compiled and its constants ARE part of the frozen §C8 protocol surface:
// every `const` below appears in `check-simulation-boundary.sh --print-surface`, and
// changing one requires a SimulationProtocol.Version bump plus human-blessed goldens.
//
// It carried a "PROPOSED — not compiled" header until 2026-08-06. That header was true
// when the file was drafted and false from the moment it landed, and the project contract
// tells the next editor to read exactly these first lines before touching a file — so a
// stale header here is not untidiness, it is a booby trap. Corrected in place; the design
// argument below is unchanged and still the reason the file is shaped this way.
//
// This file is the correction to the two ambiguities the C4 bundle names in its
// failure-mode list, and it is deliberately additive: SimulationEventKey itself
// (SimulationCapabilities.cs:140) is NOT redesigned. The execution map says the key is
// "already defined, do not redesign", so the tuple keeps its four members and their
// widths. What changes is that the ActionSequence slot stops being an untyped ulong
// with a comment attached and becomes a tagged value with a validator.
//
// AMBIGUITY 1 — the server action stream. §C5: "Server-originated, projectile, and
// environmental events have no player actionSequence and use a server action stream in
// that slot." Nothing encoded WHICH stream a sequence came from, so two failures were
// available at once:
//
//   a) server events fall back to actionSequence 0 and every server event from one
//      source in one tick collapses to one key — C4 failure mode (d), verbatim;
//   b) worse and quieter: server sequence 7 and player sequence 7, same source, same
//      tick, same ordinal, produce the same key while being different events. One is
//      suppressed as a duplicate. A missing kill feed line with no error anywhere.
//
//   (b) is the reason a "reject zero" rule alone is not the fix. The slot is a union
//   with no discriminant; giving it one is.
//
// AMBIGUITY 2 — the event type. SimulationEvent.EventType is not part of the key, and
// §C5 describes the ordinal as distinguishing "two same-type events in one tick". Read
// as "the ordinal is allocated per type", a Damage#0 and a Death#0 from one source in
// one tick collide and one is silently dropped. The correction is to fix the ordinal's
// ALLOCATION SCOPE instead of widening the key: one counter per
// (source, tick, action stream, sequence), across all event types. §C5's sentence stays
// true — two same-type events do get distinct ordinals — because every event in one
// action gets a distinct ordinal. EventType stays out of the key, and the log treats
// "same key, different type" as a conflict to report rather than a duplicate to
// suppress (see CommittedEventLog).
//
// Both corrections move the §C8 protocol surface (new consts and a new protocol-visible
// enum under Assets/Scripts/Simulation), so both require the version migration recorded
// in README.proposed.md § "Version migration". That is the point: the ambiguity cannot
// be corrected quietly, and A2-006 is what stops it being corrected quietly.
//
// CROSS-MAP CONFLICT — READ BEFORE APPLYING. docs/MULTIPLAYER_B2_D_EXECUTION_MAP.md §5
// makes the protocol surface a single-writer token and reserves slot 4 (version 4 → 5)
// for bundle D-4, whose "open defect this bundle must decide" is these same two
// ambiguities, in the same words. Two bundles cannot both correct them, and two lane
// actions for one change is a scheduling defect rather than extra safety. This proposal
// takes the position that C4 delivers D-4 stage 1 and holds the lane token first,
// because Phase C runs before Phase D and D-4 stage 2 is already blocked on the Phase C
// commit adapter. That is a decision for a human to ratify, not for a proposal to
// assume: README.proposed.md § "The protocol lane conflict" states it, prices the
// alternative, and lists the exact document edits either choice needs. Nothing here is
// applied until that section is answered.

using System;

namespace Tarsiege.Simulation
{
    /// <summary>
    /// Which sequence space the <c>ActionSequence</c> slot of a
    /// <see cref="SimulationEventKey"/> is counting in.
    ///
    /// Numeric values are protocol-visible. Append-only; never renumber. Zero is
    /// reserved and is never a valid tag — an all-zero ActionSequence slot is exactly
    /// the "every server event is one key" defect this enum exists to make
    /// unrepresentable, so it must not become expressible again by accident.
    /// </summary>
    public enum SimulationEventStream : byte
    {
        /// <summary>Caused by an accepted <c>PlayerCommand</c>; the sequence is that command's.</summary>
        PlayerAction = 1,
        /// <summary>Server decision with no player command behind it — match rules, objectives, admin.</summary>
        ServerAuthoritative = 2,
        /// <summary>Owned by a projectile after launch; the launching command's identity is already spent.</summary>
        Projectile = 3,
        /// <summary>World events with no actor: hazards, timers, destructible settling.</summary>
        Environment = 4
    }

    /// <summary>
    /// Stable event type IDs. Protocol-visible, append-only, never renumbered; zero is
    /// reserved and <see cref="SimulationEvent"/> already rejects it.
    ///
    /// C4 declares the set; C5 is the bundle that starts recording them (the map is
    /// explicit that one bundle may not both build a mechanism and migrate its callers).
    /// A translator for every value below ships in the C4 commit adapter, so the C5
    /// migration is a change of who emits, not a change of what happens next.
    /// </summary>
    public static class SimulationEventType
    {
        public const ushort DamageDealt = 1;
        public const ushort ObjectDestroyed = 2;
        public const ushort EntityDespawned = 3;
        public const ushort ScoreAwarded = 4;
        public const ushort ObjectiveStateChanged = 5;
    }

    /// <summary>
    /// The §C5 layer policy, in one place, so §C8 freezes it as one thing.
    ///
    /// Every window here is derived from the §C2 timebase or from a declared budget, and
    /// §C2 is the only document allowed to define "tick". Nothing below re-derives it.
    /// </summary>
    public static class CommittedEventProtocol
    {
        /// <summary>
        /// Schema version of the event key ENCODING, separate from
        /// <see cref="SimulationProtocol.Version"/> so a later key change is
        /// distinguishable from an unrelated protocol change in the history file.
        /// Version 1 was the untagged ActionSequence slot; version 2 is the tagged one.
        /// </summary>
        public const ushort EventKeySchemaVersion = 2;

        /// <summary>§C2 max rollback depth. A key must outlive any tick that can be replayed.</summary>
        public const ushort RollbackRetentionTicks = SimulationProtocol.MaxRollbackTicks;

        /// <summary>
        /// DEFAULT for how long a reliable event may keep being retransmitted before the
        /// sender gives up. §C2 does not name this window, so C4 declares it and §C8
        /// freezes it: both peers must agree, or the receiver trims a key the sender is
        /// still resending and the kill feed doubles.
        ///
        /// 128 ticks (2.13 s) is <see cref="SimulationProtocol.CommandHistoryTicks"/>
        /// deliberately — one number for "how far back the session can still be talking
        /// about", rather than two that drift apart.
        ///
        /// D-4 in the B2/D map wants this value "carried on SimulationConfig" so that
        /// retuning it is lane-free. <see cref="CommittedEventLog"/> therefore accepts an
        /// override and derives its own window and bound from it — the const is the
        /// default, not the only value the code can hold. Note that the SimulationConfig
        /// route is no longer lane-free anyway: the second restatement in
        /// Tools/boundary/a2/protocol-history.tsv put that struct's field layout into the
        /// surface, so ADDING a field to it now moves the fingerprint too. Setting an
        /// existing field's value is still lane-free; growing the struct is not.
        /// </summary>
        public const ushort ReliableRetransmitTicks = SimulationProtocol.CommandHistoryTicks;

        /// <summary>§C5: "retained for the rollback window plus the reliable-event retransmission window."</summary>
        public const ushort RetentionTicks = RollbackRetentionTicks + ReliableRetransmitTicks;

        /// <summary>
        /// How far ahead of the local tick an incoming event key may sit. A correct peer
        /// is never more than a rollback window ahead; beyond that the key is rejected by
        /// name rather than parked in a structure a hostile peer could grow.
        /// </summary>
        public const ushort FutureAcceptanceTicks = RollbackRetentionTicks;

        /// <summary>Total span of ticks a key can legitimately address. Sizes the dedup ring.</summary>
        public const ushort KeyWindowTicks = RetentionTicks + FutureAcceptanceTicks;

        /// <summary>
        /// Declared per-tick committed-event budget across all sources. §C11 makes "max
        /// events per second" a per-entity policy field; this is the aggregate ceiling
        /// the receiver enforces so that a peer exceeding its declared budget is a named
        /// rejection instead of unbounded receiver memory.
        /// </summary>
        public const ushort MaxCommittedEventsPerTick = 64;

        /// <summary>
        /// The bound the C4 frontier test asserts. Failure mode (a) in the execution map
        /// is that trimming is tested for happening rather than for bounding, so this
        /// number exists to be asserted against, not merely to be documented.
        /// </summary>
        public const int MaxRetainedKeys = KeyWindowTicks * MaxCommittedEventsPerTick;

        /// <summary>Events recorded but not yet eligible to commit.</summary>
        public const ushort MaxPendingEvents = 1024;

        /// <summary>Events promoted and waiting for the commit adapter to drain them.</summary>
        public const ushort MaxReadyEvents = 256;

        /// <summary>
        /// Per-action ordinal budget. Well below <see cref="OrdinalCeiling"/> on purpose:
        /// the budget is what a correct system stays inside, the ceiling is what stops a
        /// broken one from wrapping.
        /// </summary>
        public const ushort MaxOrdinalPerAction = 256;

        /// <summary>
        /// Hard ordinal ceiling. Allocation SATURATES here and fails by name; it never
        /// wraps to zero. C4 failure mode (c) is that two events 65 536 apart in one tick
        /// collide — they cannot, because the 65 536th allocation does not succeed.
        /// </summary>
        public const ushort OrdinalCeiling = ushort.MaxValue;

        /// <summary>Distinct (source, action) pairs that may emit events within one tick.</summary>
        public const ushort MaxActionsPerTick = 256;

        /// <summary>
        /// Layer 2a merge/cancel deadline, in ticks — never seconds (the execution map is
        /// explicit). 60 ticks is 1 s at the §C2 authoritative rate: comfortably past any
        /// RTT the §C2 interpolation delay and 16-tick rollback window are sized for, and
        /// short enough that a cancelled prediction does not linger visibly.
        /// </summary>
        public const ushort PredictedArtifactTimeoutTicks = 60;

        /// <summary>Concurrent unmerged predicted artifacts one peer may hold.</summary>
        public const ushort MaxPredictedArtifacts = 256;

        /// <summary>
        /// How long a layer 2b cue key is remembered. Retiring a key re-arms the cue,
        /// which is safe only because action sequences are monotonic and never revisited:
        /// after this window the same key cannot be generated again. See
        /// <c>LocalCuePolicy</c>, which states that argument where it is relied on.
        /// </summary>
        public const ushort LocalCueRetentionTicks = RetentionTicks;

        /// <summary>Concurrent remembered cue keys.</summary>
        public const ushort MaxLocalCueKeys = 512;

        /// <summary>Spawn/despawn journal depth for late join and replay.</summary>
        public const ushort MaxLifecycleJournalEntries = 2048;

        /// <summary>Lifecycle request sequences remembered for idempotence.</summary>
        public const ushort MaxLifecycleRequestHistory = 1024;
    }

    /// <summary>
    /// §C13 machine-readable reason codes. Every rejection, suppression and cancellation
    /// in the C4 mechanism names itself with one of these; none of them is a bare bool.
    /// Strings rather than an enum because <see cref="EntityLifecycleResult.RejectionCode"/>
    /// is already <c>string</c> and two vocabularies for the same job is worse than one
    /// that allocates nothing (these are interned literals).
    /// </summary>
    public static class SimulationEventCodes
    {
        public const string WrongLayer = "event.wrong_layer";
        public const string ZeroActionSequence = "event.zero_action_sequence";
        public const string UnknownStream = "event.unknown_stream";
        public const string ZeroStreamSequence = "event.zero_stream_sequence";
        public const string ZeroEventType = "event.zero_type";
        public const string StaleBeforeBaseline = "event.stale_before_baseline";
        public const string OutsideRetentionWindow = "event.outside_retention_window";
        public const string BeyondFutureWindow = "event.beyond_future_window";
        public const string DuplicateSuppressed = "event.duplicate_suppressed";
        public const string KeyTypeConflict = "event.key_type_conflict";
        public const string KeyPayloadConflict = "event.key_payload_conflict";
        public const string PerTickCapacityExceeded = "event.per_tick_capacity_exceeded";
        public const string PendingCapacityExceeded = "event.pending_capacity_exceeded";
        public const string ReadyCapacityExceeded = "event.ready_capacity_exceeded";
        public const string OrdinalsPerActionExceeded = "event.ordinals_per_action_exceeded";
        public const string OrdinalSaturated = "event.ordinal_saturated";
        public const string ActionsPerTickExceeded = "event.actions_per_tick_exceeded";
        public const string BucketWindowConflict = "event.bucket_window_conflict";
        public const string MigrationStreamUnknown = "event.migration_stream_unknown";
    }

    /// <summary>
    /// §C13 metric IDs for the C4 mechanism. Protocol-visible, append-only.
    /// </summary>
    public static class SimulationEventMetrics
    {
        public const ushort EventsRecorded = 4001;
        public const ushort EventsCommitted = 4002;
        public const ushort DuplicatesSuppressed = 4003;
        public const ushort KeyConflicts = 4004;
        public const ushort EventsRejected = 4005;
        public const ushort KeysTrimmed = 4006;
        public const ushort FrontierResets = 4007;
        public const ushort ReplaySuppressions = 4008;
        public const ushort ArtifactsMerged = 4009;
        public const ushort ArtifactsCancelled = 4010;
        public const ushort ArtifactsTimedOut = 4011;
        public const ushort ArtifactsEvicted = 4012;
        public const ushort CuesPlayed = 4013;
        public const ushort CuesSuppressed = 4014;
        public const ushort CuesUncorrectable = 4015;
        public const ushort LifecycleDuplicates = 4016;
        public const ushort LifecycleRejections = 4017;
        public const ushort LifecycleJournalOverflow = 4018;
        public const ushort CommitUnknownEventType = 4019;
    }

    /// <summary>
    /// The tagged value that occupies the <c>ActionSequence</c> slot of a
    /// <see cref="SimulationEventKey"/>: an 8-bit <see cref="SimulationEventStream"/> tag
    /// in the high byte and a 56-bit sequence below it.
    ///
    /// 56 bits is 7.2e16 sequences. At the §C2 command rate of 60 Hz that is 38 million
    /// years, so the sequence is treated as non-wrapping and nothing here implements wrap
    /// comparison. §C16 requires wrap rules for <c>tick</c> and <c>sequence</c> on the
    /// COMMAND path, where the width is chosen for bandwidth; this is the event key,
    /// where the width is chosen to make wrap impossible. Recording the difference
    /// matters, because "sequence" meaning two things is how the two get conflated.
    ///
    /// The packing is not a micro-optimisation. Keeping the slot 64 bits wide is what
    /// lets the fix be additive: <see cref="SimulationEventKey"/> keeps its four members
    /// and their widths, and the wire encoding keeps its 26-byte shape.
    /// </summary>
    public readonly struct ActionStreamId : IEquatable<ActionStreamId>, IComparable<ActionStreamId>
    {
        public const int StreamShift = 56;
        public const ulong SequenceMask = (1UL << StreamShift) - 1UL;
        public const ulong MaxSequence = SequenceMask;

        /// <summary>The value that goes into <c>SimulationEventKey.ActionSequence</c>.</summary>
        public readonly ulong Packed;

        public ActionStreamId(SimulationEventStream stream, ulong sequence)
        {
            if (!IsDefinedStream(stream))
                throw new ArgumentOutOfRangeException(nameof(stream), SimulationEventCodes.UnknownStream);
            if (sequence == 0UL)
                throw new ArgumentOutOfRangeException(nameof(sequence), SimulationEventCodes.ZeroStreamSequence);
            if (sequence > MaxSequence)
                throw new ArgumentOutOfRangeException(nameof(sequence), "Stream sequence exceeds 56 bits.");

            Packed = ((ulong)stream << StreamShift) | sequence;
        }

        ActionStreamId(ulong packed) => Packed = packed;

        public SimulationEventStream Stream => (SimulationEventStream)(byte)(Packed >> StreamShift);
        public ulong Sequence => Packed & SequenceMask;

        /// <summary>
        /// Parse without throwing — the ingress path (§C16: "network callbacks only
        /// validate, parse, and enqueue") needs a non-throwing reject for hostile input.
        /// </summary>
        public static bool TryFromPacked(ulong packed, out ActionStreamId id, out string code)
        {
            id = default;
            if (packed == 0UL)
            {
                code = SimulationEventCodes.ZeroActionSequence;
                return false;
            }

            var stream = (SimulationEventStream)(byte)(packed >> StreamShift);
            if (!IsDefinedStream(stream))
            {
                code = SimulationEventCodes.UnknownStream;
                return false;
            }

            if ((packed & SequenceMask) == 0UL)
            {
                code = SimulationEventCodes.ZeroStreamSequence;
                return false;
            }

            id = new ActionStreamId(packed);
            code = string.Empty;
            return true;
        }

        /// <summary>
        /// Switch rather than <c>Enum.IsDefined</c>: this runs per event, and
        /// <c>Enum.IsDefined</c> boxes. <c>EntityPolicy.ValidateEnum</c> uses the
        /// reflective form because it runs once per entity at authoring time; the
        /// difference is deliberate, not an inconsistency.
        /// </summary>
        public static bool IsDefinedStream(SimulationEventStream stream)
        {
            switch (stream)
            {
                case SimulationEventStream.PlayerAction:
                case SimulationEventStream.ServerAuthoritative:
                case SimulationEventStream.Projectile:
                case SimulationEventStream.Environment:
                    return true;
                default:
                    return false;
            }
        }

        public int CompareTo(ActionStreamId other) => Packed.CompareTo(other.Packed);
        public bool Equals(ActionStreamId other) => Packed == other.Packed;
        public override bool Equals(object obj) => obj is ActionStreamId other && Equals(other);
        public override int GetHashCode() => unchecked((int)Packed ^ (int)(Packed >> 32));
        public override string ToString() => $"{Stream}:{Sequence}";
    }

    /// <summary>
    /// The sanctioned way to build and check a <see cref="SimulationEventKey"/>.
    ///
    /// The raw four-argument constructor stays public and stays as it is — the execution
    /// map forbids redesigning the key, and a proposal that quietly narrows an existing
    /// public constructor is exactly the kind of change that passes review by not being
    /// noticed. README.proposed.md § "The optional constructor patch" gives the four-line
    /// diff that makes the raw constructor reject an untagged slot as well; the mechanism
    /// below does not depend on that patch landing, because
    /// <see cref="CommittedEventLog"/> validates every key it is handed regardless of how
    /// it was built. Defence in depth on the receiving side is the part that has to be
    /// true; the constructor patch only moves the failure earlier.
    /// </summary>
    public static class SimulationEventKeys
    {
        public static SimulationEventKey Create(
            EntityId source,
            SimTick tick,
            ActionStreamId action,
            ushort perActionOrdinal) =>
            new SimulationEventKey(source, tick, action.Packed, perActionOrdinal);

        public static SimulationEventKey Create(
            EntityId source,
            SimTick tick,
            SimulationEventStream stream,
            ulong sequence,
            ushort perActionOrdinal) =>
            Create(source, tick, new ActionStreamId(stream, sequence), perActionOrdinal);

        /// <summary>
        /// True when the key's ActionSequence slot carries a defined stream tag and a
        /// nonzero sequence. This is the rule C4 failure mode (d) asks for, generalised:
        /// rejecting zero is necessary but not sufficient, because an untagged nonzero
        /// sequence still collides across streams.
        /// </summary>
        public static bool Validate(in SimulationEventKey key, out ActionStreamId action, out string code) =>
            ActionStreamId.TryFromPacked(key.ActionSequence, out action, out code);

        public static bool TryGetStream(in SimulationEventKey key, out SimulationEventStream stream)
        {
            if (ActionStreamId.TryFromPacked(key.ActionSequence, out ActionStreamId action, out _))
            {
                stream = action.Stream;
                return true;
            }

            stream = default;
            return false;
        }

        /// <summary>
        /// Total order over keys. Used for the commit drain order, so two peers draining
        /// the same set of confirmed events produce the same sequence of kill-feed lines.
        ///
        /// Entity-major after tick, because a reader of the feed sees one entity's events
        /// together. Any total order would satisfy determinism; this one also reads well,
        /// and §C16 requires despawn ordering to be DEFINED rather than merely stable.
        /// </summary>
        public static int Compare(in SimulationEventKey left, in SimulationEventKey right)
        {
            int tick = left.Tick.CompareTo(right.Tick);
            if (tick != 0) return tick;

            int source = left.Source.CompareTo(right.Source);
            if (source != 0) return source;

            int action = left.ActionSequence.CompareTo(right.ActionSequence);
            if (action != 0) return action;

            return left.PerActionOrdinal.CompareTo(right.PerActionOrdinal);
        }
    }

    /// <summary>
    /// Allocates <c>perActionOrdinal</c>, and is the mechanism behind ambiguity 2.
    ///
    /// One counter per (source, tick, action stream, sequence) — NOT per event type. Two
    /// events of different types in one action therefore get 0 and 1, not 0 and 0, and
    /// the key stays unique without EventType joining it. If ordinals were allocated per
    /// type, "did you remember to key your counter by type?" would be a thing an author
    /// could get wrong once, in a bundle no one re-reads, producing a kill feed that
    /// drops exactly the deaths that coincide with a damage event.
    ///
    /// Scope is one tick: <see cref="BeginTick"/> clears it. That is also what makes
    /// replay reproduce identical ordinals — the same systems run in the same pipeline
    /// order over a cleared allocator, so tick N's ordinals are the same on the replay as
    /// on the live pass, so the replayed events carry the same keys, so the log
    /// recognises them as duplicates. Ordinal determinism is load-bearing for
    /// at-most-once, not a tidiness property.
    /// </summary>
    public sealed class EventOrdinalAllocator
    {
        struct Slot
        {
            [SimField(SimFieldClass.TickScratch)] public ulong Source;
            [SimField(SimFieldClass.TickScratch)] public ulong Action;
            [SimField(SimFieldClass.TickScratch)] public ushort Next;
        }

        [SimField(SimFieldClass.TickScratch)]
        readonly Slot[] _slots = new Slot[CommittedEventProtocol.MaxActionsPerTick];
        [SimField(SimFieldClass.TickScratch)]
        int _count;
        [SimField(SimFieldClass.TickScratch)]
        SimTick _tick;

        public SimTick Tick => _tick;
        public int ActiveActions => _count;

        /// <summary>Clears the allocator for a new tick. Must be called on replayed ticks too.</summary>
        public void BeginTick(SimTick tick)
        {
            _tick = tick;
            _count = 0;
        }

        public bool TryNext(EntityId source, ActionStreamId action, out ushort ordinal, out string code)
        {
            for (int i = 0; i < _count; i++)
            {
                if (_slots[i].Source != source.Value || _slots[i].Action != action.Packed) continue;

                ushort next = _slots[i].Next;
                if (next >= CommittedEventProtocol.OrdinalCeiling)
                {
                    // Saturate. Never `unchecked(next + 1)` — that is the wrap C4 failure
                    // mode (c) describes, and it produces a collision with the action's
                    // own first event rather than an error.
                    ordinal = 0;
                    code = SimulationEventCodes.OrdinalSaturated;
                    return false;
                }

                if (next >= CommittedEventProtocol.MaxOrdinalPerAction)
                {
                    ordinal = 0;
                    code = SimulationEventCodes.OrdinalsPerActionExceeded;
                    return false;
                }

                _slots[i].Next = (ushort)(next + 1);
                ordinal = next;
                code = string.Empty;
                return true;
            }

            if (_count >= _slots.Length)
            {
                ordinal = 0;
                code = SimulationEventCodes.ActionsPerTickExceeded;
                return false;
            }

            _slots[_count].Source = source.Value;
            _slots[_count].Action = action.Packed;
            _slots[_count].Next = 1;
            _count++;

            ordinal = 0;
            code = string.Empty;
            return true;
        }
    }

    /// <summary>
    /// Canonical byte encoding of a <see cref="SimulationEventKey"/>, little-endian,
    /// in declaration order. 26 bytes, fixed.
    ///
    /// This exists so the §C8 golden vectors can hold real rows for the key rather than a
    /// byte touched to keep A2-006 quiet. README.proposed.md § "Version migration" gives
    /// the two rows and their derivation; <c>EventKeyCodecTests</c> executes the codec
    /// against them, which is the check the movement vectors' own header concedes they
    /// do not yet have.
    /// </summary>
    public static class SimulationEventKeyCodec
    {
        public const int ByteSize = 26;

        public static void Write(in SimulationEventKey key, Span<byte> destination)
        {
            if (destination.Length < ByteSize)
                throw new ArgumentException("Destination is shorter than SimulationEventKeyCodec.ByteSize.", nameof(destination));

            WriteUInt64(destination, 0, key.Source.Value);
            WriteUInt64(destination, 8, key.Tick.Value);
            WriteUInt64(destination, 16, key.ActionSequence);
            destination[24] = (byte)key.PerActionOrdinal;
            destination[25] = (byte)(key.PerActionOrdinal >> 8);
        }

        public static byte[] ToBytes(in SimulationEventKey key)
        {
            var buffer = new byte[ByteSize];
            Write(key, buffer);
            return buffer;
        }

        /// <summary>
        /// Non-throwing decode with validation, for the §C16 ingress path. A key that
        /// decodes structurally but carries an untagged stream slot is rejected here, so
        /// a malformed or hostile peer cannot reach the dedup structure at all.
        /// </summary>
        public static bool TryRead(ReadOnlySpan<byte> source, out SimulationEventKey key, out string code)
        {
            key = default;

            if (source.Length < ByteSize)
            {
                code = "event.key_truncated";
                return false;
            }

            ulong entity = ReadUInt64(source, 0);
            if (entity == 0UL)
            {
                code = "event.zero_source";
                return false;
            }

            ulong action = ReadUInt64(source, 16);
            if (!ActionStreamId.TryFromPacked(action, out _, out code)) return false;

            ushort ordinal = (ushort)(source[24] | (source[25] << 8));
            key = new SimulationEventKey(new EntityId(entity), new SimTick(ReadUInt64(source, 8)), action, ordinal);
            code = string.Empty;
            return true;
        }

        static void WriteUInt64(Span<byte> destination, int offset, ulong value)
        {
            for (int i = 0; i < 8; i++) destination[offset + i] = (byte)(value >> (i * 8));
        }

        static ulong ReadUInt64(ReadOnlySpan<byte> source, int offset)
        {
            ulong value = 0UL;
            for (int i = 0; i < 8; i++) value |= (ulong)source[offset + i] << (i * 8);
            return value;
        }
    }

    /// <summary>
    /// Upgrades a protocol-version-1 event key to version 2.
    ///
    /// WHAT THIS IS NOT: a wire compatibility shim. §C8 rejects a peer whose protocol
    /// version differs at connection approval, so a v1 peer never exchanges events with a
    /// v2 peer and there is no mixed-version traffic to translate. Building a dual-stack
    /// decoder would be inventing a compatibility requirement the design explicitly does
    /// not have, and every branch of it would be dead and untested.
    ///
    /// WHAT IT IS FOR: artefacts recorded at v1 that outlive the version — NDJSON traces
    /// from <c>NetworkTraceRecorder</c>, captured replays, evidence bundles. Those are
    /// read offline by tools, and they do exist today.
    ///
    /// The upgrade cannot be inferred from the bytes: a v1 ActionSequence slot has no tag
    /// and the value alone does not say which stream produced it. So the caller supplies
    /// the stream from the artefact's own context (the recorder knows whether it was
    /// writing a player action or a server decision), and an upgrade with no context
    /// FAILS BY NAME instead of guessing PlayerAction. Guessing would silently re-create
    /// the exact collision this file exists to remove, in the one place nobody would look
    /// for it.
    /// </summary>
    public static class SimulationEventKeyMigration
    {
        public const ushort FromSchemaVersion = 1;
        public const ushort ToSchemaVersion = CommittedEventProtocol.EventKeySchemaVersion;

        /// <summary>
        /// True when <paramref name="legacyActionSequence"/> is a v1 slot value that can
        /// be expressed as a v2 sequence: nonzero, and inside 56 bits. A v1 value with
        /// its top 8 bits set cannot be upgraded without losing information, and is
        /// reported rather than truncated.
        /// </summary>
        public static bool TryUpgrade(
            ulong legacyActionSequence,
            SimulationEventStream stream,
            out ActionStreamId upgraded,
            out string code)
        {
            upgraded = default;

            if (!ActionStreamId.IsDefinedStream(stream))
            {
                code = SimulationEventCodes.MigrationStreamUnknown;
                return false;
            }

            if (legacyActionSequence == 0UL)
            {
                // A v1 artefact CAN contain this — it is precisely the defect being
                // corrected. Report it; do not invent a sequence.
                code = SimulationEventCodes.ZeroActionSequence;
                return false;
            }

            if (legacyActionSequence > ActionStreamId.MaxSequence)
            {
                code = "event.migration_sequence_overflow";
                return false;
            }

            upgraded = new ActionStreamId(stream, legacyActionSequence);
            code = string.Empty;
            return true;
        }

        public static bool TryUpgradeKey(
            in SimulationEventKey legacyKey,
            SimulationEventStream stream,
            out SimulationEventKey upgraded,
            out string code)
        {
            upgraded = default;
            if (!TryUpgrade(legacyKey.ActionSequence, stream, out ActionStreamId action, out code)) return false;

            upgraded = SimulationEventKeys.Create(
                legacyKey.Source,
                legacyKey.Tick,
                action,
                legacyKey.PerActionOrdinal);
            return true;
        }
    }
}
