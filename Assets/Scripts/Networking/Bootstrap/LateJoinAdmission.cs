using System;
using Tarsiege.Simulation;

namespace Tarsiege.Networking
{
    /// <summary>
    /// Server-observed facts that must all be true before a late joiner becomes active.
    /// Values are bit flags and intentionally live outside the protocol surface: the
    /// acknowledgements arrive through already-owned bootstrap paths.
    /// </summary>
    [Flags]
    public enum LateJoinAcknowledgement : byte
    {
        None = 0,
        SceneReady = 1,
        ContentCompatible = 2,
        BaselineApplied = 4,
        All = SceneReady | ContentCompatible | BaselineApplied
    }

    /// <summary>
    /// Pure admission result. A caller disconnects only when
    /// <see cref="ShouldDisconnect"/> is true; an ordinary incomplete handshake is a
    /// coded hold, not a disconnect.
    /// </summary>
    public readonly struct LateJoinAdmissionDecision
    {
        public readonly bool KnownClient;
        public readonly bool IsActivatable;
        public readonly bool Activated;
        public readonly bool ShouldDisconnect;
        public readonly LateJoinAcknowledgement Missing;
        public readonly SimDiagnosticCode Code;

        /// <summary>
        /// The admission table had no free slot, so this client can NEVER become known
        /// and no acknowledgement deadline will ever run for it. Distinguishing this
        /// from an ordinary "not begun yet" hold is the whole point of the field: they
        /// were previously the same value, and the difference is a permanent stall
        /// versus a normal handshake in progress.
        /// </summary>
        public readonly bool CapacityExhausted;

        LateJoinAdmissionDecision(
            bool knownClient,
            bool isActivatable,
            bool activated,
            bool shouldDisconnect,
            LateJoinAcknowledgement missing,
            SimDiagnosticCode code,
            bool capacityExhausted = false)
        {
            KnownClient = knownClient;
            IsActivatable = isActivatable;
            Activated = activated;
            ShouldDisconnect = shouldDisconnect;
            Missing = missing;
            Code = code;
            CapacityExhausted = capacityExhausted;
        }

        internal static LateJoinAdmissionDecision Hold(
            bool knownClient,
            LateJoinAcknowledgement missing) =>
            new LateJoinAdmissionDecision(
                knownClient,
                false,
                false,
                false,
                missing,
                SimDiagnosticCode.LateJoinNotReady);

        /// <summary>
        /// THE CAPACITY REFUSAL. Fail-closed: a client that cannot be admitted is
        /// disconnected with the already-registered <c>late_join_not_ready</c> reason
        /// rather than parked forever. It reuses that reason code deliberately — the
        /// protocol surface is frozen and this needs no new code to be correct; what it
        /// needed was to happen at all.
        /// </summary>
        internal static LateJoinAdmissionDecision CapacityRefused() =>
            new LateJoinAdmissionDecision(
                false,
                false,
                false,
                true,
                LateJoinAcknowledgement.All,
                SimDiagnosticCode.LateJoinNotReady,
                true);

        internal static LateJoinAdmissionDecision Ready() =>
            new LateJoinAdmissionDecision(
                true,
                true,
                false,
                false,
                LateJoinAcknowledgement.None,
                SimDiagnosticCode.None);

        internal static LateJoinAdmissionDecision Active() =>
            new LateJoinAdmissionDecision(
                true,
                true,
                true,
                false,
                LateJoinAcknowledgement.None,
                SimDiagnosticCode.None);

        internal static LateJoinAdmissionDecision Disconnect(
            LateJoinAcknowledgement missing) =>
            new LateJoinAdmissionDecision(
                true,
                false,
                false,
                true,
                missing,
                SimDiagnosticCode.LateJoinNotReady);
    }

    /// <summary>
    /// Fixed-capacity, tick-driven late-join admission state. It owns no NGO objects and
    /// reads no wall clock, so connection callbacks can feed it and a controller can act
    /// on its decisions without making admission timing frame-rate dependent.
    /// </summary>
    public sealed class LateJoinAdmission
    {
        public const int DefaultClientCapacity = 64;
        public const ulong DefaultAcknowledgementTimeoutTicks =
            SimulationProtocol.AuthoritativeTickRate * 10UL;

        struct Slot
        {
            public bool Occupied;
            public ulong ClientId;
            public SimTick BeganAt;
            public LateJoinAcknowledgement Acknowledged;
            public bool Activated;
            public bool TimedOut;
        }

        readonly Slot[] _slots;
        readonly ulong _acknowledgementTimeoutTicks;
        int _count;

        public LateJoinAdmission(
            int clientCapacity = DefaultClientCapacity,
            ulong acknowledgementTimeoutTicks = DefaultAcknowledgementTimeoutTicks)
        {
            if (clientCapacity <= 0)
                throw new ArgumentOutOfRangeException(nameof(clientCapacity));
            if (acknowledgementTimeoutTicks == 0UL)
                throw new ArgumentOutOfRangeException(nameof(acknowledgementTimeoutTicks));

            _slots = new Slot[clientCapacity];
            _acknowledgementTimeoutTicks = acknowledgementTimeoutTicks;
        }

        public int ClientCapacity => _slots.Length;
        public int Count => _count;
        public ulong AcknowledgementTimeoutTicks => _acknowledgementTimeoutTicks;

        /// <summary>
        /// Starts a handshake. Repeating it for the same client never resets its deadline
        /// or acknowledgements. Capacity exhaustion is a coded refusal.
        /// </summary>
        public LateJoinAdmissionDecision Begin(ulong clientId, SimTick now)
        {
            int existing = Find(clientId);
            if (existing >= 0) return Evaluate(existing, now);

            int free = FindFree();
            if (free < 0)
                return LateJoinAdmissionDecision.CapacityRefused();

            _slots[free].Occupied = true;
            _slots[free].ClientId = clientId;
            _slots[free].BeganAt = now;
            _slots[free].Acknowledged = LateJoinAcknowledgement.None;
            _slots[free].Activated = false;
            _slots[free].TimedOut = false;
            _count++;
            return LateJoinAdmissionDecision.Hold(
                true, LateJoinAcknowledgement.All);
        }

        /// <summary>
        /// Tick-aware acknowledgement path for production wiring. Acknowledging the same
        /// bit more than once is a no-op. Invalid or combined-with-unknown bits are refused
        /// by argument validation rather than silently stored.
        /// </summary>
        public LateJoinAdmissionDecision Acknowledge(
            ulong clientId,
            LateJoinAcknowledgement acknowledgement,
            SimTick now)
        {
            ValidateAcknowledgement(acknowledgement);

            int index = Find(clientId);
            if (index < 0)
            {
                LateJoinAdmissionDecision began = Begin(clientId, now);
                if (!began.KnownClient) return began;
                index = Find(clientId);
            }

            LateJoinAdmissionDecision before = Evaluate(index, now);
            if (before.ShouldDisconnect || before.Activated) return before;

            _slots[index].Acknowledged |= acknowledgement;
            return Evaluate(index, now);
        }

        /// <summary>
        /// Execution-map API. It is useful for deterministic callers that already called
        /// <see cref="Begin"/> and enforce timeout from their own tick loop. An unknown
        /// client is begun at tick zero for backwards-compatible pure-policy use; shipping
        /// controller wiring should use the tick-aware overload above.
        /// </summary>
        public void Acknowledge(
            ulong clientId,
            LateJoinAcknowledgement acknowledgement)
        {
            ValidateAcknowledgement(acknowledgement);
            int index = Find(clientId);
            if (index < 0)
            {
                LateJoinAdmissionDecision began = Begin(clientId, new SimTick(0UL));
                if (!began.KnownClient)
                    throw new InvalidOperationException(
                        "Late-join admission capacity is exhausted.");
                index = Find(clientId);
            }

            if (!_slots[index].TimedOut)
                _slots[index].Acknowledged |= acknowledgement;
        }

        /// <summary>
        /// True only after all three independent acknowledgements and before timeout.
        /// Activation itself is explicit through <see cref="Activate"/>.
        /// </summary>
        public bool IsActivatable(ulong clientId)
        {
            int index = Find(clientId);
            return index >= 0 &&
                   !_slots[index].TimedOut &&
                   HasAll(_slots[index].Acknowledged);
        }

        public SimDiagnosticCode BlockingReason(ulong clientId) =>
            IsActivatable(clientId)
                ? SimDiagnosticCode.None
                : SimDiagnosticCode.LateJoinNotReady;

        public LateJoinAcknowledgement MissingAcknowledgements(ulong clientId)
        {
            int index = Find(clientId);
            return index < 0
                ? LateJoinAcknowledgement.All
                : Missing(_slots[index].Acknowledged);
        }

        /// <summary>
        /// Polls the handshake at a simulation tick. An incomplete handshake times out at
        /// exactly BeganAt + timeout; once all flags are present, later activation is not
        /// invalidated merely because the controller processed it on a later tick.
        /// </summary>
        public LateJoinAdmissionDecision Evaluate(ulong clientId, SimTick now)
        {
            int index = Find(clientId);
            if (index >= 0) return Evaluate(index, now);

            // An unknown client with a free slot is simply not begun yet — an ordinary
            // hold. An unknown client with NO free slot can never be begun, so its
            // handshake has no deadline and the old hold parked it forever, connected
            // and bodiless, with nothing emitted. That is the >64 stall; name it.
            return FindFree() < 0
                ? LateJoinAdmissionDecision.CapacityRefused()
                : LateJoinAdmissionDecision.Hold(
                    false, LateJoinAcknowledgement.All);
        }

        /// <summary>
        /// Attempts the one-way inactive-to-active transition. Repeats after success return
        /// the same active decision, so a duplicated transport callback cannot activate a
        /// client twice.
        /// </summary>
        public LateJoinAdmissionDecision Activate(ulong clientId, SimTick now)
        {
            int index = Find(clientId);
            if (index < 0)
                return LateJoinAdmissionDecision.Hold(
                    false, LateJoinAcknowledgement.All);

            LateJoinAdmissionDecision decision = Evaluate(index, now);
            if (!decision.IsActivatable || decision.ShouldDisconnect)
                return decision;

            _slots[index].Activated = true;
            return LateJoinAdmissionDecision.Active();
        }

        /// <summary>Releases one fixed slot when its connection ends. Idempotent.</summary>
        public bool Remove(ulong clientId)
        {
            int index = Find(clientId);
            if (index < 0) return false;
            _slots[index] = default;
            _count--;
            return true;
        }

        LateJoinAdmissionDecision Evaluate(int index, SimTick now)
        {
            ref Slot slot = ref _slots[index];
            if (slot.Activated) return LateJoinAdmissionDecision.Active();
            if (slot.TimedOut)
                return LateJoinAdmissionDecision.Disconnect(
                    Missing(slot.Acknowledged));

            if (HasAll(slot.Acknowledged))
                return LateJoinAdmissionDecision.Ready();

            if (HasElapsed(slot.BeganAt, now, _acknowledgementTimeoutTicks))
            {
                slot.TimedOut = true;
                return LateJoinAdmissionDecision.Disconnect(
                    Missing(slot.Acknowledged));
            }

            return LateJoinAdmissionDecision.Hold(
                true, Missing(slot.Acknowledged));
        }

        int Find(ulong clientId)
        {
            for (int i = 0; i < _slots.Length; i++)
                if (_slots[i].Occupied && _slots[i].ClientId == clientId)
                    return i;
            return -1;
        }

        int FindFree()
        {
            for (int i = 0; i < _slots.Length; i++)
                if (!_slots[i].Occupied)
                    return i;
            return -1;
        }

        static bool HasAll(LateJoinAcknowledgement value) =>
            (value & LateJoinAcknowledgement.All) == LateJoinAcknowledgement.All;

        static LateJoinAcknowledgement Missing(LateJoinAcknowledgement value) =>
            LateJoinAcknowledgement.All & ~value;

        static bool HasElapsed(SimTick beganAt, SimTick now, ulong timeoutTicks) =>
            now.Value >= beganAt.Value && now.Value - beganAt.Value >= timeoutTicks;

        static void ValidateAcknowledgement(LateJoinAcknowledgement acknowledgement)
        {
            if (acknowledgement == LateJoinAcknowledgement.None ||
                (acknowledgement & ~LateJoinAcknowledgement.All) != 0)
                throw new ArgumentOutOfRangeException(nameof(acknowledgement));
        }
    }
}
