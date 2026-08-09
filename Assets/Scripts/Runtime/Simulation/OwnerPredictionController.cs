using System;
using Tarsiege.Simulation;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// D-3b M3 — THE OWNER'S PREDICTION PATH. The simulation half of the split §C16 forces:
    /// this type holds the history, the depth-1 correction slot, the rollback and the replay,
    /// and it carries <see cref="IOwnerPredictionPath"/> so the §C11 host-never-predicts guard
    /// can refuse it by name in any session that HAS authority.
    ///
    /// <para><b>OWNERSHIP, STATED HERE IN THE SAME WORDS AS THE PLAN</b> (BUNDLE_PLAN §7 —
    /// "this paragraph is to be restated at the head of <c>OwnerPredictionController.cs</c>…
    /// a contradiction between two files is only prevented by each file naming the other as
    /// the owner"):</para>
    /// <list type="bullet">
    /// <item><description><b>Is this correction a soft blend, a hard snap, or nothing?</b> —
    /// <see cref="CorrectionPolicy.Evaluate"/> owns it (escalate, never strand). This
    /// controller calls it and OBEYS.</description></item>
    /// <item><description><b>What tick do we restore to, how many ticks replay, is it an
    /// echo?</b> — <see cref="ReconciliationPlanner.Plan"/> owns it (arithmetic, not
    /// judgement). This controller calls it and OBEYS.</description></item>
    /// <item><description><b>Does the owner keep predicting when acknowledgements stop?</b> —
    /// <see cref="OwnerPredictionHistory"/> owns it (OQ-4: drop-oldest + report + degraded,
    /// never refuse). This controller REPORTS it.</description></item>
    /// <item><description><b>When does state actually move, and what is written to the
    /// trace?</b> — THIS TYPE.</description></item>
    /// </list>
    ///
    /// <para><b>IT CONTAINS NO THRESHOLD OF ITS OWN</b> (condition C-D3-4). Every number it
    /// compares against arrives in <see cref="BindOwner"/> as a
    /// <see cref="CorrectionThresholds"/> value; there is no <c>if (magnitude &gt; …)</c>
    /// anywhere below, and <c>D3bOwnerPredictionControllerTests.TheControllerContainsNoThresholdOfItsOwn</c>
    /// asserts that reflectively rather than on trust. The grace window and the thresholds are
    /// D-3 MATRIX PARAMETERS and belong in <c>docs/MULTIPLAYER_D3_PREREGISTRATION.md</c> (M6) —
    /// which is exactly why <see cref="CorrectionThresholds"/> ships no default and why this
    /// type refuses to invent one.</para>
    ///
    /// <para><b>THE TICK SHAPE, and why one stage hook is enough.</b> The hook is
    /// <see cref="SimStage.AcceptAndValidateCommands"/> (= 1) at
    /// <see cref="OrderWithinStage"/> -1, so it runs BEFORE <c>SimCommandIngestSystem</c>
    /// (order 0) — §C16: <i>"an incoming owner correction enters a reconciliation queue,
    /// consumed at `accept commands`"</i>, and a tick that consumes a correction must replay
    /// before it ingests this tick's command. At stage 1 of tick T the controller:</para>
    /// <list type="number">
    /// <item><description>APPENDS the outcome of tick T-1 — the motor has not moved since that
    /// tick's <c>EndExternalTick</c> (render interpolation writes the transform, never
    /// <c>_simPosition</c>, and <see cref="PlayerMotor.CaptureSimulationState"/> reads the
    /// latter), so capturing here IS capturing "after the tick";</description></item>
    /// <item><description>consumes AT MOST ONE correction from the depth-1 slot;</description></item>
    /// <item><description>drains the history's overflow report;</description></item>
    /// <item><description>applies this tick's command and stages it, so stages 3-4 predict it
    /// through the SAME <see cref="PlayerMotor"/> §C15.1 names.</description></item>
    /// </list>
    /// <para>A second hook in a later stage was the obvious alternative and is worse: two
    /// systems mean two registrations, two ids and two chances for a future composition to
    /// register one and forget the other — and the guard's whole value is that there is ONE
    /// door.</para>
    ///
    /// <para><b>THE QUEUE IS A DEPTH-1 LATEST-WINS SLOT</b> (ruling OQ-B6, §C16's
    /// "replaceable state" reading). A newer correction SUPERSEDES an unprocessed older one;
    /// the superseded count is instance state (<see cref="SupersededCorrectionCount"/>) on the
    /// <c>UnackedOverflowCount</c> pattern — no new trace event and no new diagnostic code,
    /// because the D-3 code set is FROZEN at three members. A superseded correction is NOT an
    /// echo: the echo rung anchors on the last APPLIED correction tick
    /// (<see cref="_lastAppliedCorrectionTick"/>), which supersession does not disturb.</para>
    ///
    /// <para><b>A RESTORE IS WHOLESALE ADOPTION OF THE SERVER'S STATE</b> (ruling OQ-B5),
    /// <c>SimulationTick</c> included — see <see cref="RestoreAuthoritative"/>, which states
    /// the ruling and its standing prohibition at the site.</para>
    ///
    /// <para><b>REPLAY RE-APPLIES COMMANDS, NEVER STATES.</b> The history holds both; the
    /// replay walk reads the COMMAND and re-runs the motor, then <c>Rewrite</c>s the corrected
    /// state. Replaying stored states would make prediction a playback and would make §C15.1's
    /// "one integrator" a lie.</para>
    ///
    /// <para><b>Zero protocol atoms.</b> A <c>sealed class</c> in <c>Tarsiege.Runtime</c>, an
    /// <see cref="ISimSystem"/> registration and a staged trace report are none of them A2-006
    /// surface — the surface is rooted at <c>Assets/Scripts/Simulation/</c>. Nothing in this
    /// milestone modifies a file under that root, and the M0 fingerprint is re-measured
    /// byte-identically rather than assumed.</para>
    ///
    /// <para><b>It writes no trace itself.</b> <c>Tarsiege.Runtime</c> sits below
    /// <c>Tarsiege.Networking</c>, where the NDJSON trace lives, so the two events this
    /// milestone first emits — <c>correction_applied</c> and
    /// <c>prediction_history_overflow</c> — are STAGED here and drained by
    /// <c>NetworkPlayerOwnership</c>. That is the landed pattern
    /// (<c>PlayerAvatarCommandApplier.TryTakeMissingReport</c> →
    /// <c>ReportMissingCommands</c>), and it is a drain rather than a level for the reason the
    /// history's own drain gives: a level re-reported every frame makes the rate a function of
    /// how often anyone looked.</para>
    /// </summary>
    public sealed class OwnerPredictionController : ISimSystem, IOwnerPredictionPath
    {
        /// <summary>
        /// One staged <c>correction_applied</c>. A struct in a pre-allocated ring, so the tick
        /// path allocates nothing (§C15.5).
        /// </summary>
        readonly struct CorrectionReport
        {
            public readonly bool Blend;
            public readonly float Magnitude;
            public readonly string Reason;
            public readonly uint Tick;

            public CorrectionReport(bool blend, float magnitude, string reason, uint tick)
            {
                Blend = blend;
                Magnitude = magnitude;
                Reason = reason;
                Tick = tick;
            }
        }

        /// <summary>
        /// How many un-drained <c>correction_applied</c> reports are held before the oldest is
        /// dropped and counted. A frame can span several ticks, so a single slot would lose
        /// events — and the RATE of this event is precisely what the D-3 budgets measure, so
        /// losing one is a measurement error rather than a cosmetic one. 32 is two orders of
        /// magnitude above the budgeted rate (&lt; 2/s soft) and above
        /// <c>PlayerMotor.maxTicksPerFrame</c>; drops are counted in
        /// <see cref="DroppedCorrectionReportCount"/> so a full ring is visible rather than
        /// silent.
        /// </summary>
        const int CorrectionReportCapacity = 32;

        [SimField(SimFieldClass.SimConfig)]
        readonly uint _stableSystemId;

        [SimField(SimFieldClass.DerivedCache)]
        readonly OwnerPredictionHistory _history = new OwnerPredictionHistory();

        [SimField(SimFieldClass.DerivedCache)]
        readonly OwnerReconciliationCounters _counters = new OwnerReconciliationCounters();

        // ── the owner binding ────────────────────────────────────────────────────────────
        [SimField(SimFieldClass.SimConfig)]
        PlayerAvatar _avatar;
        [SimField(SimFieldClass.SimConfig)]
        PlayerMotor _motor;
        [SimField(SimFieldClass.SimConfig)]
        CorrectionThresholds _thresholds;
        [SimField(SimFieldClass.SimConfig)]
        int _branchDisagreementGraceTicks;
        [SimField(SimFieldClass.SimState)]
        bool _ownerBound;

        // ── §C16's depth-1 latest-wins slot (OQ-B6) ──────────────────────────────────────
        [SimField(SimFieldClass.SimState)]
        OwnerCorrection _slot;
        [SimField(SimFieldClass.SimState)]
        bool _slotOccupied;
        [SimField(SimFieldClass.Presentation)]
        long _supersededCorrections;

        // ── the tick the motor has produced but the history has not recorded yet ─────────
        [SimField(SimFieldClass.SimState)]
        bool _hasPendingTick;
        [SimField(SimFieldClass.SimState)]
        uint _pendingTick;
        [SimField(SimFieldClass.SimState)]
        PlayerCommand _pendingCommand;

        // ── the owner's own input for the tick about to run ──────────────────────────────
        [SimField(SimFieldClass.SimState)]
        PlayerCommand _stagedCommand;
        [SimField(SimFieldClass.SimState)]
        bool _hasStagedCommand;
        [SimField(SimFieldClass.SimState)]
        bool _hasLastCommand;
        [SimField(SimFieldClass.Presentation)]
        long _heldCommandTicks;

        // ── C-D3-5: the echo rung's anchor ───────────────────────────────────────────────
        [SimField(SimFieldClass.SimState)]
        bool _hasAppliedCorrection;
        [SimField(SimFieldClass.SimState)]
        uint _lastAppliedCorrectionTick;

        // ── staged trace reports ─────────────────────────────────────────────────────────
        [SimField(SimFieldClass.Presentation)]
        readonly CorrectionReport[] _reports = new CorrectionReport[CorrectionReportCapacity];
        [SimField(SimFieldClass.Presentation)]
        int _reportHead;
        [SimField(SimFieldClass.Presentation)]
        int _reportCount;
        [SimField(SimFieldClass.Presentation)]
        long _droppedReports;
        [SimField(SimFieldClass.Presentation)]
        int _pendingOverflowDropped;
        [SimField(SimFieldClass.Presentation)]
        uint _pendingOverflowNewestTick;
        [SimField(SimFieldClass.Presentation)]
        int _pendingOverflowUnackedTicks;

        [SimField(SimFieldClass.Presentation)]
        long _predictedTicks;
        [SimField(SimFieldClass.Presentation)]
        long _replayedTicks;
        [SimField(SimFieldClass.Presentation)]
        long _replays;
        [SimField(SimFieldClass.Presentation)]
        long _snaps;
        [SimField(SimFieldClass.Presentation)]
        bool _hasLastRestoreTick;
        [SimField(SimFieldClass.Presentation)]
        uint _lastRestoreTick;

        public OwnerPredictionController(uint stableSystemId)
        {
            if (stableSystemId == 0)
                throw new ArgumentOutOfRangeException(nameof(stableSystemId));
            _stableSystemId = stableSystemId;
        }

        public uint StableSystemId => _stableSystemId;

        /// <summary>
        /// §C16: <i>"an incoming owner correction enters a reconciliation queue, consumed at
        /// `accept commands`"</i>. Stage 1, and not by preference.
        /// </summary>
        public SimStage Stage => SimStage.AcceptAndValidateCommands;

        /// <summary>
        /// Before <c>SimCommandIngestSystem</c> (order 0), so a tick that consumes a correction
        /// rolls back and replays BEFORE it ingests this tick's command. The ordering is data
        /// the sealed pipeline sorts on, not a call-site position.
        /// </summary>
        public short OrderWithinStage => -1;

        // ── read-only surface for tests, gates and the trace drain ───────────────────────

        public bool IsOwnerBound => _ownerBound;
        public OwnerPredictionHistory History => _history;
        public OwnerReconciliationCounters Counters => _counters;

        /// <summary>
        /// Corrections replaced in the depth-1 slot before they were ever processed (OQ-B6).
        /// Instance state on the <c>UnackedOverflowCount</c> pattern: counted, never traced as
        /// its own event and never given a diagnostic code — the D-3 code set is frozen at
        /// three members and a superseded correction is not a condition an operator acts on,
        /// it is the queue doing what it was ruled to do.
        /// </summary>
        public long SupersededCorrectionCount => _supersededCorrections;

        /// <summary>Corrections waiting in the slot: 0 or 1, by construction.</summary>
        public int PendingCorrectionCount => _slotOccupied ? 1 : 0;

        public long PredictedTickCount => _predictedTicks;
        public long ReplayedTickCount => _replayedTicks;
        public long ReplayCount => _replays;
        public long SnapCount => _snaps;
        public long HeldCommandTickCount => _heldCommandTicks;
        public long DroppedCorrectionReportCount => _droppedReports;
        public bool HasAppliedCorrection => _hasAppliedCorrection;
        public uint LastAppliedCorrectionTick => _lastAppliedCorrectionTick;

        /// <summary>
        /// The restore tick of the most recent executed plan — <b>computed once</b>, by
        /// <see cref="ReconciliationPlanner.Plan"/>, and the SAME value M5 will hand to
        /// <c>CommittedEventLog.EvictPendingAfter</c>. Exposed so
        /// <c>TheRestoreTickPassedToEvictionIsThePlansRestoreTickAndIsComputedOnce</c> can
        /// assert the identity rather than re-derive it, which is OQ-7's whole content.
        /// </summary>
        public bool TryGetLastRestoreTick(out uint restoreTick)
        {
            restoreTick = _lastRestoreTick;
            return _hasLastRestoreTick;
        }

        // ── binding ──────────────────────────────────────────────────────────────────────

        /// <summary>
        /// Bind the owner's own avatar and the client-local correction policy.
        ///
        /// <para><b>Registration and binding are deliberately separate.</b> The registration
        /// seam is only open between <c>BindSession</c> and the first <c>Update</c> —
        /// <c>SimPipeline</c> seals on the host's first <c>Advance</c> — but the owner's avatar
        /// does not exist until NGO spawns it, many frames later. So the composition registers
        /// this system with no owner (its <see cref="Tick"/> is a no-op until one arrives) and
        /// the ownership seam binds it when the avatar appears. Registering late instead is not
        /// available: the pipeline refuses it.</para>
        ///
        /// <para>The thresholds and the grace window are the CALLER'S, for the reason
        /// <see cref="CorrectionThresholds"/> ships no default: they are D-3 matrix parameters
        /// and a default written into a type would be a threshold nobody preregistered.</para>
        /// </summary>
        public void BindOwner(
            PlayerAvatar avatar,
            in CorrectionThresholds thresholds,
            int branchDisagreementGraceTicks)
        {
            if (avatar == null) throw new ArgumentNullException(nameof(avatar));
            if (avatar.motor == null)
                throw new ArgumentException(
                    "An owner avatar with no PlayerMotor cannot be predicted: §C15.1 confines " +
                    "prediction to the motor's own integrator.",
                    nameof(avatar));
            if (branchDisagreementGraceTicks < 0)
                throw new ArgumentOutOfRangeException(nameof(branchDisagreementGraceTicks));

            StateValidationResult validation = thresholds.Validate();
            if (!validation.IsValid)
                throw new ArgumentException(
                    "Invalid correction thresholds: " + validation.Code, nameof(thresholds));

            _avatar = avatar;
            _motor = avatar.motor;
            _thresholds = thresholds;
            _branchDisagreementGraceTicks = branchDisagreementGraceTicks;
            _ownerBound = true;

            ResetPrediction();
        }

        /// <summary>
        /// Drop the owner. The history and the branch counter reset with it (§C5 pairs the two);
        /// the BUDGET tallies deliberately survive, because they are the numbers the D-3 matrix
        /// divides by run duration and zeroing them on a respawn would make the rates
        /// structurally incapable of exceeding their own budgets.
        /// </summary>
        public void ReleaseOwner()
        {
            _avatar = null;
            _motor = null;
            _ownerBound = false;
            ResetPrediction();
        }

        void ResetPrediction()
        {
            _history.Reset();
            _counters.ResetBranchCounter();
            _slotOccupied = false;
            _hasPendingTick = false;
            _hasStagedCommand = false;
            _hasLastCommand = false;
            _hasAppliedCorrection = false;
            _lastAppliedCorrectionTick = 0u;
        }

        // ── §C16 ingress: the transport's only reach into this type ──────────────────────

        /// <summary>
        /// The depth-1 latest-wins slot (OQ-B6). Called from the transport callback, which
        /// validates, parses and enqueues — and does nothing else. Applying anything here is
        /// what §C16 forbids and what M1's guard exists to make impossible to do accidentally.
        ///
        /// <para>A newer correction REPLACES an unprocessed older one and the replacement is
        /// counted. "Newer" is decided by <see cref="TickMath"/>, never by a bare comparison:
        /// the tick is a 32-bit wrapping counter, and a reordered arrival must not evict the
        /// correction that supersedes it.</para>
        /// </summary>
        public void EnqueueCorrection(in OwnerCorrection correction)
        {
            if (_slotOccupied)
            {
                if (!TickMath.IsAhead(correction.AuthoritativeTick, _slot.AuthoritativeTick))
                    return;                        // the resident is the newer one; keep it
                _supersededCorrections++;
            }

            _slot = correction;
            _slotOccupied = true;
        }

        /// <summary>
        /// The owner's own input for the tick about to run — the SAME
        /// <see cref="PlayerCommand"/> that goes on the wire, so the tick→sequence mapping the
        /// correction is cross-checked against is the one the server actually saw.
        /// </summary>
        public void SubmitCommand(in PlayerCommand command)
        {
            _stagedCommand = command;
            _hasStagedCommand = true;
        }

        // ── the tick ─────────────────────────────────────────────────────────────────────

        public void Tick(in SimContext context)
        {
            if (context.Stage != Stage)
                throw new InvalidOperationException(
                    "The owner prediction controller received the wrong pipeline stage.");
            if (!_ownerBound || _motor == null || _avatar == null) return;

            uint tick = unchecked((uint)context.Time.Tick.Value);

            // 1 — close the previous predicted tick. The motor has not moved since that tick's
            //     EndExternalTick, so this capture IS "after the tick" (see the type's note).
            if (_hasPendingTick)
            {
                _history.Append(_pendingTick, _pendingCommand, _motor.CaptureSimulationState());
                _hasPendingTick = false;
                _predictedTicks++;
            }

            // 2 — §C16 ingress consumption: AT MOST ONE correction, and it is the newest one
            //     that arrived, because the slot is depth-1 latest-wins.
            if (_slotOccupied)
            {
                OwnerCorrection correction = _slot;
                _slotOccupied = false;
                Reconcile(in correction, context);
            }

            // 3 — OQ-4's drain. After the append, which is the only thing that can overflow.
            if (_history.TryTakeOverflowReport(out int dropped))
            {
                _pendingOverflowDropped += dropped;
                _pendingOverflowNewestTick = _history.NewestTick;
                _pendingOverflowUnackedTicks = _history.UnackedTicks;
            }

            // 4 — forward prediction. The command is applied through the SAME seam the
            //     authority's applier uses (PlayerAvatar.SetExternalInput), so movement
            //     substeps 1 and 2 predict this tick with the owner's own input.
            if (!_hasStagedCommand)
            {
                // §C16's hold-last-input arm, client side. The sim clock and the send cadence
                // are both 60 Hz but are not the same clock, so a tick can arrive with no fresh
                // command. Holding keeps the history CONTIGUOUS, which OwnerPredictionHistory
                // requires by construction (append-once-forward): a gap is unrepresentable
                // there and would resolve only by discarding the history.
                if (!_hasLastCommand) return;
                _heldCommandTicks++;
                _stagedCommand = _pendingCommand;
            }

            ApplyCommand(in _stagedCommand);
            _pendingTick = tick;
            _pendingCommand = _stagedCommand;
            _hasPendingTick = true;
            _hasLastCommand = true;
            _hasStagedCommand = false;
        }

        // ── reconciliation ───────────────────────────────────────────────────────────────

        void Reconcile(in OwnerCorrection correction, in SimContext context)
        {
            uint correctionTick = correction.AuthoritativeTick;
            ComponentTypeId component = PlayerMotorStateAdapter.StableComponentType;

            // 0 — REFUSAL, and it is the only path that touches nothing. The codec already
            //     validated (OwnerCorrectionCodec.TryDeserialize → OwnerCorrectionParseResult),
            //     and this is the assertion that the validated state really is restorable:
            //     PlayerMotor.RestoreSimulationState THROWS on an invalid state, a throw from
            //     the correction path would latch a fatal, and a latched fatal is never fixed
            //     by catching. If a validated state can still fail Validate() that is a defect
            //     in the codec — reported, not absorbed here.
            StateValidationResult authoritative = correction.MovementState.Validate();
            if (!authoritative.IsValid)
            {
                _counters.Observe(
                    CorrectionPolicy.Refuse(SimDiagnosticCode.CommandRangeInvalid, component));
                return;
            }

            bool historyHolds = _history.Contains(correctionTick);

            // "Pass true when the client cannot check — it must not manufacture a mismatch it
            // did not observe" (CorrectionPolicy.Evaluate's own parameter contract).
            bool sequenceMatches =
                !_history.TryGetSequence(correctionTick, out ushort recorded) ||
                recorded == correction.LastAcceptedSequence;

            int replayTickCount = _history.CountTicksAfter(correctionTick);

            // The owner's current predicted tick is the newest one it has RECORDED: the tick
            // now executing has not been simulated yet (this system runs at stage 1, before the
            // movement substeps). An empty history has no meaningful bounds — OldestTick and
            // NewestTick both read 0 — so the correction's own tick is passed instead and the
            // planner escalates, which is the answer its own header describes.
            bool empty = _history.IsEmpty;
            uint localTick = empty ? correctionTick : _history.NewestTick;
            uint oldest = empty ? correctionTick : _history.OldestTick;
            uint newest = empty ? correctionTick : _history.NewestTick;

            // The predicted state to measure against: the one recorded for the authoritative
            // tick, or — when the history no longer holds it — the motor's own live state,
            // which is the only prediction that still exists. The ladder's first rung snaps on
            // the missing history either way; measuring against live state keeps the reported
            // magnitude a real number rather than a default struct.
            if (!_history.TryGetPredictedState(correctionTick, out PlayerMovementState predicted))
                predicted = _motor.CaptureSimulationState();

            MovementDivergence divergence =
                MovementDivergence.Measure(correction.MovementState, predicted);

            // The branch counter is advanced BEFORE the ladder runs — rung 4 compares the count
            // INCLUDING this correction against the grace window, so a grace of 0 must snap on
            // the first disagreement.
            int consecutiveBranchTicks =
                _counters.ObserveBranchState(divergence.AnyBranchDisagreement);

            CorrectionDecision decision = CorrectionPolicy.Evaluate(
                divergence,
                _thresholds,
                historyHolds,
                sequenceMatches,
                replayTickCount,
                _branchDisagreementGraceTicks,
                consecutiveBranchTicks,
                component);
            _counters.Observe(decision);

            ReconciliationPlan plan = ReconciliationPlanner.Plan(
                correctionTick,
                localTick,
                oldest,
                newest,
                replayTickCount,
                _hasAppliedCorrection,
                _lastAppliedCorrectionTick);

            // A REFUSAL is not a correction: emit nothing, count nothing as a correction, and
            // DO NOT touch the motor. Folding it into the correction rate would let a peer
            // spamming garbage blow the "< 2/s" budget without ever moving the avatar.
            if (plan.IsRefusal) return;

            // STATE MOVES ONLY IF THE POLICY SAYS SO. CorrectionKind.None means "the divergence
            // is inside the declared band, keep the prediction" — a decision rather than the
            // absence of one — and it is also how an ECHO arrives here: §C2 redundancy restates
            // a correction this controller already folded in, so the ladder measures it against
            // a history slot this controller REWROTE to authority and answers None. Emitting
            // for either would inflate exactly the rate the D-3 budgets measure.
            if (!decision.RequiresRestore)
            {
                _history.Acknowledge(correctionTick);
                return;
            }

            if (!plan.ShouldSnap)
            {
                // The restore tick is COMPUTED ONCE, by the planner, and this is the value M5
                // hands to CommittedEventLog.EvictPendingAfter — OQ-7's whole content. Two
                // computations of it is the failure that OQ-7 names.
                //
                // A plan that is neither a snap nor a replay while the POLICY asked for a
                // restore means "there is nothing retained after this tick to re-run" — the
                // planner's rung 5. It is still a restore of ZERO replayed ticks, never a
                // decline: escalate, never strand. Declining here would leave an owner whose
                // corrections all name its newest tick diverged permanently, since the
                // replayable count would stay 0 forever.
                uint restoreTick = plan.ShouldReplay ? plan.RestoreTick : correctionTick;
                _lastRestoreTick = restoreTick;
                _hasLastRestoreTick = true;

                // ── M5 SEAM, left open on purpose ─────────────────────────────────────────
                // CommittedEventLog.EvictPendingAfter(new SimTick(restoreTick)) belongs HERE,
                // with THIS value and no other. It is M5's call (FINGERPRINT_LEDGER row 5) and
                // M3 does not make it: the client session composes no CommittedEventLog today
                // (the C4 event block is deliberately absent from InstallPredictingOwner), so
                // an eviction call here would be a call into a capability that does not exist.
                // OQ-B7's single-predictor assumption is PINNED at that call, not at this one.

                RestoreAuthoritative(in correction);
                _history.Rewrite(restoreTick, correction.MovementState);
                Replay(restoreTick, newest, context);
                _replays++;
            }
            else
            {
                RestoreAuthoritative(in correction);

                // §C5 pairs the two resets and they must happen together: after a snap there is
                // nothing replayable to converge from, and a branch-grace window measured
                // across the discontinuity would be measured across something it was never
                // about. The BUDGET tallies survive — see OwnerReconciliationCounters.
                _history.Reset();
                _counters.ResetBranchCounter();
                _hasPendingTick = false;
                _snaps++;
            }

            _hasAppliedCorrection = true;
            _lastAppliedCorrectionTick = correctionTick;
            _history.Acknowledge(correctionTick);

            StageCorrectionReport(
                decision.Kind == CorrectionKind.SoftBlend,
                decision.ErrorMagnitude,
                SimDiagnosticCodes.ToRegisteredCode(decision.Code),
                correctionTick);
        }

        /// <summary>
        /// Adopt the server's <see cref="PlayerMovementState"/> WHOLESALE — ruling OQ-B5.
        ///
        /// <para>The state carries <c>SimulationTick</c>, the motor's per-process counter, and
        /// the correction DEFINES it: replay advances it deterministically from there, and that
        /// is what makes post-correction state self-reproducible. Re-deriving it locally would
        /// leave the owner's counter and its own restored state disagreeing about which tick
        /// produced which position.</para>
        ///
        /// <para><b>CROSS-PEER DIGEST COMPARISON REMAINS FORBIDDEN, and this site is exactly
        /// where someone would be tempted.</b> OQ-2 ruled <c>SimulationTick</c> stays inside
        /// both <c>AppendExact</c> and <c>AppendDiagnostic</c>, so two peers that spawned on
        /// different frames produce different digests for identical physical state —
        /// permanently. Adopting the server's counter here does NOT make the two comparable and
        /// must not be read as making them so; §C10 is unchanged.</para>
        /// </summary>
        void RestoreAuthoritative(in OwnerCorrection correction)
        {
            _motor.RestoreSimulationState(correction.MovementState);
        }

        /// <summary>
        /// Re-run every retained tick strictly after <paramref name="restoreTick"/> through the
        /// SAME motor path a live tick uses — the bracket
        /// <c>BeginExternalTick / Tick(dt) × substeps / EndExternalTick</c> that
        /// <c>PlayerMotorMovementActor</c> and <c>SimMovementSubstepSystem</c> drive between
        /// them. §C15.1's "one integrator" is a claim about this, and a second stepping path
        /// would falsify it silently.
        ///
        /// <para><b>No <see cref="SimContext"/> is constructed for a replayed tick</b> (ruling
        /// OQ-B4). The session's <c>SimulationExecutionMode</c> is fixed for its lifetime and
        /// stays so; the replay does not re-enter the pipeline, so there is nothing here for
        /// <c>context.IsReplay</c> to gate and no second <c>SimContextFactory</c> is needed.
        /// The systems that DO gate on <c>IsReplay</c> — <c>DamageEgressSystems</c>,
        /// <c>CommitAdapterSystem</c> — are Server-authority mechanisms that a predicting
        /// client does not compose at all. Any change to the
        /// <see cref="SimulationExecutionMode"/> enum or to <c>SimContext</c>'s capability set
        /// would be a STOP, not an atom to spend.</para>
        /// </summary>
        void Replay(uint restoreTick, uint newestTick, in SimContext context)
        {
            float substepSeconds = (float)context.Time.SubstepSeconds;
            int substeps = context.Time.SubstepsPerTick;

            for (uint tick = unchecked(restoreTick + 1u);
                 !TickMath.IsAhead(tick, newestTick);
                 tick = unchecked(tick + 1u))
            {
                if (!_history.TryGetSlot(tick, out PlayerCommand command, out _))
                {
                    // The plan and the history disagree. Rewrite's own contract says the caller
                    // escalates rather than papering over it; the range was validated by
                    // CountTicksAfter before the plan was made, so reaching here means the
                    // history moved underneath the plan and the honest answer is to stop
                    // replaying rather than to invent a command.
                    break;
                }

                ApplyCommand(in command);

                _motor.BeginExternalTick();
                try
                {
                    for (int substep = 0; substep < substeps; substep++)
                        _motor.Tick(substepSeconds);
                }
                finally
                {
                    _motor.EndExternalTick();
                }

                _history.Rewrite(tick, _motor.CaptureSimulationState());
                _replayedTicks++;
            }
        }

        /// <summary>
        /// The command → input seam, and it is the authority's seam rather than a second one:
        /// <c>PlayerAvatarCommandApplier.ApplyCommand</c> calls exactly this method with
        /// exactly these values. LEVELS, never edges — the edge is derived on the far side from
        /// consecutive applications.
        /// </summary>
        void ApplyCommand(in PlayerCommand command)
        {
            _avatar.SetExternalInput(
                new Vector2(command.MoveXUnit, command.MoveYUnit),
                command.IsHeld(CommandButton.Jet),
                command.IsHeld(CommandButton.Ski),
                command.IsHeld(CommandButton.Fire),
                command.YawDegrees,
                command.PitchDegrees);
        }

        // ── the trace drains ─────────────────────────────────────────────────────────────

        void StageCorrectionReport(bool blend, float magnitude, string reason, uint tick)
        {
            if (_reportCount == CorrectionReportCapacity)
            {
                _reportHead = (_reportHead + 1) % CorrectionReportCapacity;
                _reportCount--;
                _droppedReports++;
            }

            int index = (_reportHead + _reportCount) % CorrectionReportCapacity;
            _reports[index] = new CorrectionReport(blend, magnitude, reason, tick);
            _reportCount++;
        }

        /// <summary>
        /// Take one staged <c>correction_applied</c>. Drained by <c>NetworkPlayerOwnership</c>
        /// at its tick boundary, because <c>Tarsiege.Runtime</c> is below the assembly the
        /// NDJSON trace lives in.
        ///
        /// <para>Emitted ONLY when state actually MOVED: an echo is a no-op, a refusal is not a
        /// correction, and a divergence inside the band is a kept prediction. Getting that
        /// wrong inflates exactly the number the D-3 budgets measure.</para>
        /// </summary>
        public bool TryTakeCorrectionReport(
            out bool blend, out float magnitude, out string reason, out uint tick)
        {
            if (_reportCount == 0)
            {
                blend = false;
                magnitude = 0f;
                reason = string.Empty;
                tick = 0u;
                return false;
            }

            CorrectionReport report = _reports[_reportHead];
            _reportHead = (_reportHead + 1) % CorrectionReportCapacity;
            _reportCount--;

            blend = report.Blend;
            magnitude = report.Magnitude;
            reason = report.Reason;
            tick = report.Tick;
            return true;
        }

        /// <summary>
        /// Take the accumulated <c>prediction_history_overflow</c> report (OQ-4).
        ///
        /// <para>A DRAIN rather than a level, for the reason
        /// <see cref="OwnerPredictionHistory.TryTakeOverflowReport"/> gives: under sustained
        /// impairment this fires every tick, and reporting the level would re-report the same
        /// backlog and make the rate a function of how often anyone looked.
        /// <paramref name="dropped"/> integrates to
        /// <see cref="OwnerPredictionHistory.UnackedOverflowCount"/> exactly.
        /// <paramref name="unackedTicks"/> is the live span, which is what makes the DEGRADED
        /// state legible — the span equals the history's capacity.</para>
        /// </summary>
        public bool TryTakeOverflowReport(
            out int dropped, out uint newestTick, out int unackedTicks)
        {
            dropped = _pendingOverflowDropped;
            newestTick = _pendingOverflowNewestTick;
            unackedTicks = _pendingOverflowUnackedTicks;
            if (dropped <= 0) return false;

            _pendingOverflowDropped = 0;
            return true;
        }
    }
}
