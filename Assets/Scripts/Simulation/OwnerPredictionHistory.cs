using System;

namespace Tarsiege.Simulation
{
    /// <summary>
    /// The owner's record of what it predicted and why: one command and one post-tick predicted
    /// state per game tick, for the last <see cref="Capacity"/> ticks.
    ///
    /// <para><b>SIZE IS NOT A CHOICE MADE HERE.</b> <see cref="Capacity"/> is
    /// <see cref="SimulationProtocol.CommandHistoryTicks"/> (128 ticks = 2.13 s at 60 Hz, §C2) and
    /// the replay bound is <see cref="SimulationProtocol.MaxRollbackTicks"/> (16 ticks = 267 ms).
    /// Neither is re-declared here. §C2 opens with "every window, history, and budget derives from
    /// this table. No other document or comment may redefine 'tick'" — a local
    /// <c>const int HistorySize = 128</c> would be exactly that redefinition, would go on agreeing
    /// right up until one of the two was tuned, and would also be an A2-006 protocol atom.</para>
    ///
    /// <para><b>WRAP COMPARISON IS THE LANDED <see cref="TickMath"/>, NOT A LOCAL COPY.</b> The
    /// D-3 proposal carried its own <c>PredictionTickMath</c>; D-1 had meanwhile landed
    /// <see cref="TickMath"/> (PlayerCommand.cs:407-425) for exactly this width and exactly this
    /// purpose. Declaring a third copy would reproduce, on purpose, the defect whose fix is written
    /// into <see cref="SequenceMath"/>'s own header: two copies of a wrap helper mean a fix applied
    /// to one is a fix nobody applied to the other.</para>
    ///
    /// <para><b>WHY THE TWO RINGS ARE ONE TYPE.</b> Reconciliation restores the state captured at
    /// tick T and then re-runs the commands recorded for T+1…N. If the command ring and the state
    /// ring can be advanced independently they can be misaligned by one tick, and a one-tick
    /// misalignment produces a replay that is subtly wrong in a way no assertion downstream will
    /// catch — the state is plausible, converges, and is not the server's. Holding both behind one
    /// <see cref="Append"/> makes the misalignment unrepresentable.</para>
    ///
    /// <para><b>ALLOCATION.</b> Both rings are allocated once at construction and never resized.
    /// <see cref="Append"/>, <see cref="Rewrite"/> and every lookup are allocation-free, as §C15.5
    /// requires of anything on the tick path.</para>
    ///
    /// <para><b>AUTHORITY.</b> This holds *predictions*. Nothing in it is ever sent anywhere: §C15.2
    /// says commands carry input and never displacement, and the predicted state is the client's
    /// own arithmetic, not evidence about the world. The type exposes no serializer for that
    /// reason — there is no method here that could put a predicted position on the wire.</para>
    ///
    /// <para>D-3 milestone M1. <b>Zero protocol atoms</b>: a <c>sealed class</c> is not a governed
    /// struct, it appears in no <c>state_struct</c> row of <c>Tools/boundary/a2/config.tsv</c>, and
    /// this file declares no <c>const</c> and no enum.</para>
    /// </summary>
    public sealed class OwnerPredictionHistory
    {
        readonly struct Slot
        {
            public readonly bool Occupied;
            public readonly uint Tick;
            public readonly PlayerCommand Command;
            public readonly PlayerMovementState PredictedState;

            public Slot(uint tick, in PlayerCommand command, in PlayerMovementState predictedState)
            {
                Occupied = true;
                Tick = tick;
                Command = command;
                PredictedState = predictedState;
            }
        }

        // CLASSIFICATION, §C6. DerivedCache, and the fit is exact rather than a compromise: not
        // captured, not replicated, and the predicted-state half is *recomputed* during replay —
        // which is precisely the DerivedCache row of §C6's table. The command half is an input log
        // discarded on Reset() and re-established from the next baseline. Marking it SimState would
        // be wrong in a costly way: it would invite the next capture-completeness audit to demand
        // an adapter for a client-local buffer that no peer may ever see.
        [SimField(SimFieldClass.DerivedCache)]
        readonly Slot[] _slots;
        [SimField(SimFieldClass.DerivedCache)]
        uint _newestTick;
        [SimField(SimFieldClass.DerivedCache)]
        int _count;
        [SimField(SimFieldClass.DerivedCache)]
        uint _acknowledgedTick;
        [SimField(SimFieldClass.DerivedCache)]
        bool _hasAcknowledged;
        [SimField(SimFieldClass.DerivedCache)]
        long _unackedOverflows;
        [SimField(SimFieldClass.DerivedCache)]
        int _unreportedOverflows;

        public OwnerPredictionHistory()
        {
            _slots = new Slot[SimulationProtocol.CommandHistoryTicks];
        }

        /// <summary>128 ticks (§C2). Read from <see cref="SimulationProtocol"/>, never re-declared.</summary>
        public int Capacity => _slots.Length;

        /// <summary>Occupied slots. Saturates at <see cref="Capacity"/>.</summary>
        public int Count => _count;

        public bool IsEmpty => _count == 0;

        /// <summary>The most recently appended tick. Undefined when <see cref="IsEmpty"/>.</summary>
        public uint NewestTick => _newestTick;

        /// <summary>
        /// The oldest tick still retained. Zero when <see cref="IsEmpty"/> — callers must test
        /// <see cref="IsEmpty"/> first; zero is a legal tick, not a sentinel. Computed rather than
        /// stored, so it cannot disagree with <see cref="Count"/>.
        /// </summary>
        public uint OldestTick =>
            _count == 0 ? 0u : unchecked(_newestTick - (uint)(_count - 1));

        // ── OQ-4: a shut-out client DEGRADES, it never refuses its own owner ──────────────────
        //
        // Two independent full B1 matrices both ABORTED at `impaired-150` with a client shut out of
        // the authoritative simulation: 12 342 `command_stale` against 49 accepted in one run, and
        // in the other BOTH clients (37/12 737 and 384/11 018), commands arriving 13-21 ticks late.
        // The ruled behaviour under a frozen acknowledgement is **drop-oldest + report + a degraded
        // state**, and explicitly NOT a refusal: a client whose acknowledgements have stopped must
        // go on predicting its own avatar, or the shutout becomes total. The residual is recorded
        // as product truth — sustained ~150 ms degrades toward server-authoritative feel by design.

        /// <summary>
        /// The newest tick the server has confirmed for this owner — an
        /// <c>OwnerCorrection.AuthoritativeTick</c>, folded in by the controller.
        ///
        /// <para>Wrap-safe and monotone: an older acknowledgement is ignored rather than moving the
        /// mark backwards, because a reordered correction must not make retained predictions look
        /// un-acked again.</para>
        /// </summary>
        public void Acknowledge(uint tick)
        {
            if (_hasAcknowledged && !TickMath.IsAhead(tick, _acknowledgedTick)) return;
            _acknowledgedTick = tick;
            _hasAcknowledged = true;
        }

        /// <summary>Whether any acknowledgement has ever arrived. See <see cref="IsDegraded"/>.</summary>
        public bool HasAcknowledged => _hasAcknowledged;

        /// <summary>The acknowledged tick. Meaningless unless <see cref="HasAcknowledged"/>.</summary>
        public uint AcknowledgedTick => _acknowledgedTick;

        /// <summary>
        /// Retained ticks strictly newer than <see cref="AcknowledgedTick"/> — the un-acked span.
        /// Zero while nothing has been acknowledged, for the reason <see cref="IsDegraded"/> gives.
        /// </summary>
        public int UnackedTicks => _hasAcknowledged ? CountTicksAfter(_acknowledgedTick) : 0;

        /// <summary>
        /// How many times <see cref="Append"/> has overwritten a prediction the server had not yet
        /// acknowledged. Cumulative for the session; see <see cref="TryTakeOverflowReport"/> for
        /// the drain the emitter uses.
        /// </summary>
        public long UnackedOverflowCount => _unackedOverflows;

        /// <summary>
        /// Drain the un-reported overflows so the caller can emit <b>one</b>
        /// <c>prediction_history_overflow</c> trace event carrying
        /// <see cref="SimDiagnosticCode.PredictionHistoryOverflow"/> — the OQ-4 wiring, landed at
        /// M3 with its registry rows.
        ///
        /// <para><b>A DRAIN RATHER THAN A LEVEL, and the difference is the budget.</b> Under
        /// sustained impairment this fires every tick; an emitter that reported the LEVEL would
        /// re-report the same backlog 60 times a second and make the rate a function of how often
        /// anyone looked. Draining makes <paramref name="dropped"/> a count of predictions lost
        /// since the last report, which integrates to <see cref="UnackedOverflowCount"/> exactly —
        /// asserted by <c>D3OwnerPredictionHistoryTests</c>, because "the parts sum to the whole"
        /// is the one property a drain can silently lose.</para>
        ///
        /// <para>Emitting is the activation bundle's (D-3b) job. What lands here is the seam and
        /// the code; nothing in this assembly may write a trace.</para>
        /// </summary>
        /// <returns><c>false</c> when nothing has been dropped since the last call.</returns>
        public bool TryTakeOverflowReport(out int dropped)
        {
            dropped = _unreportedOverflows;
            _unreportedOverflows = 0;
            return dropped > 0;
        }

        /// <summary>
        /// The owner is predicting further ahead than it can hold: the un-acked span has reached
        /// <see cref="Capacity"/>, so the next append destroys a prediction the server has never
        /// confirmed.
        ///
        /// <para><b>An owner that has never been acknowledged is NOT degraded.</b> Same discipline
        /// as the confirmation frontier's "0 is unusable, not tick zero": before the first
        /// correction arrives, *everything* is un-acked, and calling that state degraded would
        /// report a shutout to every client that has merely just spawned.</para>
        /// </summary>
        public bool IsDegraded => _hasAcknowledged && UnackedTicks >= _slots.Length;

        /// <summary>
        /// Record one predicted tick. The owner calls this once per game tick, after
        /// <c>PlayerMotor.Tick</c> has run the command and before the frame ends.
        ///
        /// <para><b>STRICTLY ONE FORWARD.</b> <paramref name="tick"/> must be
        /// <see cref="NewestTick"/> + 1, or anything at all when empty. A gap would leave a hole the
        /// replay walk cannot cross; a repeat would silently discard a prediction. Both are local
        /// programmer errors, not remote input, so they throw. Remote-driven failures return coded
        /// results instead; see <see cref="TryGetSlot"/> and <see cref="ReconciliationPlanner"/>.
        /// A local hitch that skips ticks must not be papered over by relaxing this: it is resolved
        /// by <see cref="Reset"/> and a fresh baseline, because a client that skipped ticks has no
        /// prediction for them and cannot manufacture one.</para>
        ///
        /// <para><b>OVERWRITING AN UN-ACKED PREDICTION IS NOT AN ERROR</b> (OQ-4). It is
        /// drop-oldest, counted in <see cref="UnackedOverflowCount"/>, and visible as
        /// <see cref="IsDegraded"/>. It is never a refusal.</para>
        /// </summary>
        public void Append(uint tick, in PlayerCommand command, in PlayerMovementState predictedState)
        {
            if (_count > 0)
            {
                int step = TickMath.Distance(tick, _newestTick);
                if (step != 1)
                    throw new InvalidOperationException(
                        $"Owner prediction history is append-once-forward: expected tick " +
                        $"{unchecked(_newestTick + 1)}, got {tick} (step {step}).");
            }

            int index = IndexOf(tick);
            ref readonly Slot evicted = ref _slots[index];
            if (evicted.Occupied && _hasAcknowledged &&
                TickMath.IsAhead(evicted.Tick, _acknowledgedTick))
            {
                _unackedOverflows++;
                _unreportedOverflows++;
            }

            _slots[index] = new Slot(tick, command, predictedState);
            _newestTick = tick;
            if (_count < _slots.Length) _count++;
        }

        /// <summary>
        /// Replace the predicted state recorded for a tick that already exists, leaving its command
        /// untouched.
        ///
        /// <para>This is the replay path and nothing else. Re-running tick T after a correction
        /// produces a *new* prediction for T from the *same* command; the command must not change,
        /// because the command is what the server was sent and re-deriving it would make the replay
        /// a different experiment. Separating this from <see cref="Append"/> is what makes "replay
        /// never invents a command" checkable rather than promised — there is no overload that
        /// takes both a tick that already exists and a command.</para>
        /// </summary>
        /// <returns>
        /// <c>false</c> when the tick is not retained, in which case nothing is written. The caller
        /// escalates: a replay range is validated against <see cref="Contains"/> before it starts,
        /// so a false here means the plan and the history disagree and the correction falls through
        /// to a hard snap.
        /// </returns>
        public bool Rewrite(uint tick, in PlayerMovementState predictedState)
        {
            if (!Contains(tick)) return false;
            int index = IndexOf(tick);
            PlayerCommand recordedCommand = _slots[index].Command;
            _slots[index] = new Slot(tick, recordedCommand, predictedState);
            return true;
        }

        /// <summary>
        /// Whether <paramref name="tick"/> is retained.
        ///
        /// <para>The tag check is load-bearing, not defensive. The ring is indexed by
        /// <c>tick % Capacity</c>, so slot <c>k</c> holds *some* tick congruent to <c>k</c>; without
        /// comparing the stored tick, a lookup 128 ticks stale would return a plausible state from a
        /// previous lap of the ring. That is the failure mode a modulo ring has and a head/tail ring
        /// does not, and it is worth the one comparison.</para>
        /// </summary>
        public bool Contains(uint tick)
        {
            if (_count == 0) return false;
            ref readonly Slot slot = ref _slots[IndexOf(tick)];
            return slot.Occupied && slot.Tick == tick;
        }

        public bool TryGetPredictedState(uint tick, out PlayerMovementState predictedState)
        {
            if (!Contains(tick))
            {
                predictedState = default;
                return false;
            }
            predictedState = _slots[IndexOf(tick)].PredictedState;
            return true;
        }

        public bool TryGetCommand(uint tick, out PlayerCommand command)
        {
            if (!Contains(tick))
            {
                command = default;
                return false;
            }
            command = _slots[IndexOf(tick)].Command;
            return true;
        }

        /// <summary>
        /// Both halves of a retained tick in one lookup, for the replay walk — which needs the
        /// command to re-run and the old predicted state to report divergence against.
        /// </summary>
        public bool TryGetSlot(uint tick, out PlayerCommand command, out PlayerMovementState predictedState)
        {
            if (!Contains(tick))
            {
                command = default;
                predictedState = default;
                return false;
            }
            ref readonly Slot slot = ref _slots[IndexOf(tick)];
            command = slot.Command;
            predictedState = slot.PredictedState;
            return true;
        }

        /// <summary>
        /// The sequence the owner sent for <paramref name="tick"/>, if retained.
        ///
        /// <para>Used to cross-check <c>OwnerCorrection.LastAcceptedSequence</c> against the
        /// client's own tick→sequence mapping. §C16 has the server send both "so the client knows
        /// exactly what to replay from"; if they disagree the client's mapping is wrong, and
        /// replaying from a tick whose sequence the server never saw reproduces the divergence
        /// instead of correcting it. Sequences compare through <see cref="SequenceMath"/>, never a
        /// bare <c>&gt;</c> — they are 16-bit.</para>
        /// </summary>
        public bool TryGetSequence(uint tick, out ushort sequence)
        {
            if (!Contains(tick))
            {
                sequence = 0;
                return false;
            }
            sequence = _slots[IndexOf(tick)].Command.Sequence;
            return true;
        }

        /// <summary>
        /// How many retained ticks are strictly newer than <paramref name="tick"/> — the exact size
        /// of the replay set for a correction at that tick.
        ///
        /// <para>Returns 0 when the tick is the newest or newer, and <see cref="Count"/> when the
        /// tick is older than everything retained. The caller compares this against
        /// <see cref="SimulationProtocol.MaxRollbackTicks"/>; that comparison lives in
        /// <see cref="ReconciliationPlanner"/> rather than here, because the history's job is to
        /// answer questions about what it holds, not to decide policy about them.</para>
        /// </summary>
        public int CountTicksAfter(uint tick)
        {
            if (_count == 0) return 0;
            int distance = TickMath.Distance(_newestTick, tick);
            if (distance <= 0) return 0;
            return distance < _count ? distance : _count;
        }

        /// <summary>
        /// Discard everything, including the acknowledgement mark and the degraded state.
        ///
        /// <para>Called on hard snap, reconnect, respawn and baseline application. §C5 pairs this
        /// with the confirmation frontier: "on reconnect or hard snap, the frontier resets and keys
        /// older than the new baseline are discarded". The two resets are separate objects but must
        /// happen together, and the owner controller is the one place that sequences them.</para>
        ///
        /// <para>Clearing the array rather than only zeroing <see cref="Count"/> is deliberate: a
        /// stale slot whose tag happened to match a future tick would resurrect a pre-snap
        /// prediction 128 ticks later, which is a bug that would present as a single inexplicable
        /// correction long after the event that caused it. <see cref="UnackedOverflowCount"/> is a
        /// cumulative session counter and deliberately survives — it is evidence, not state.</para>
        /// </summary>
        public void Reset()
        {
            Array.Clear(_slots, 0, _slots.Length);
            _newestTick = 0;
            _count = 0;
            _acknowledgedTick = 0;
            _hasAcknowledged = false;
        }

        /// <summary>
        /// Index into the ring. <see cref="Capacity"/> is 128 and 2^32 is an exact multiple of 128,
        /// so the mapping stays continuous across the <c>uint</c> wrap and no special case is needed
        /// there. <c>D3OwnerPredictionHistoryTests.RingIsContinuousAcrossTheUIntWrap</c> asserts it,
        /// because that property is a consequence of the capacity being a power of two and would
        /// silently stop holding if the capacity ever became, say, 120.
        /// </summary>
        int IndexOf(uint tick) => (int)(tick % (uint)_slots.Length);
    }
}
