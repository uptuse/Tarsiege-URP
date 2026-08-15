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
    /// <para><b>A CORRECTION IS ADDRESSED BY SEQUENCE, NEVER BY TICK</b> (ruling OQ-B12bis,
    /// BUNDLE_PLAN §12). Three tick counters exist and none of them maps onto another: the
    /// server's sim tick, the client's command stamp, and the client's own sim tick — which is
    /// what keys <see cref="OwnerPredictionHistory"/>. <c>OwnerCorrection.AuthoritativeTick</c>
    /// is in the FIRST space and stays there, serving only as the opaque monotonic ECHO ANCHOR
    /// it already served as. The addressing key is <c>LastAcceptedSequence</c> (= Q, the
    /// per-tick APPLIED sequence M4's send side publishes), which is §C15/§C16's own wording:
    /// <i>"the last accepted command sequence, so the client knows exactly what to replay
    /// from"</i>. The resolution rule is <b>L* := the NEWEST local entry whose applied sequence
    /// is ≤ Q</b> (<see cref="SequenceMath"/> ordering) — see
    /// <see cref="TryResolveNewestAtOrBefore"/>, which states why ≤ and not =. Everything below
    /// L* is the LANDED tick-keyed machinery, unchanged: it is simply FED a local tick that was
    /// found by sequence instead of one that was read off the wire.</para>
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
        [SimField(SimFieldClass.Presentation)]
        long _overwrittenStagedCommands;

        // ── C-D3-5: the echo rung's anchor ───────────────────────────────────────────────
        [SimField(SimFieldClass.SimState)]
        bool _hasAppliedCorrection;
        [SimField(SimFieldClass.SimState)]
        uint _lastAppliedCorrectionTick;

        /// <summary>
        /// One staged <c>prediction_branch_sample</c> (row 11, BUNDLE_PLAN §18 — the recon
        /// §4.3 instrument). A struct in a pre-allocated ring, so the tick path allocates
        /// nothing (§C15.5). <c>Replayed</c> marks an entry REWRITTEN by a replay this frame:
        /// the sample stream then distinguishes "the branch the forward prediction took" from
        /// "the branch the replay settled on", which is exactly the phase question the storm
        /// rows pose.
        /// </summary>
        readonly struct BranchSample
        {
            public readonly uint Tick;
            public readonly bool Attached;
            public readonly bool Replayed;

            public BranchSample(uint tick, bool attached, bool replayed)
            {
                Tick = tick;
                Attached = attached;
                Replayed = replayed;
            }
        }

        /// <summary>
        /// How many un-drained branch samples are held before the oldest is dropped and
        /// counted. Sized like <see cref="CorrectionReportCapacity"/> and for the same reason:
        /// a frame can span several ticks, and losing a sample silently would put a hole in
        /// the phase stream the analyzer joins against the server's per-tick samples. Drops
        /// are counted in <see cref="DroppedBranchSampleCount"/> so a full ring is visible.
        /// </summary>
        const int BranchSampleCapacity = 32;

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
        readonly BranchSample[] _branchSamples = new BranchSample[BranchSampleCapacity];
        [SimField(SimFieldClass.Presentation)]
        int _branchSampleHead;
        [SimField(SimFieldClass.Presentation)]
        int _branchSampleCount;
        [SimField(SimFieldClass.Presentation)]
        long _droppedBranchSamples;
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
        [SimField(SimFieldClass.Presentation)]
        long _evictedPendingEvents;

        /// <summary>
        /// D-3b row 6b (OQ-B13, BUNDLE_PLAN §13) — the anchored re-record's scratch buffer, and
        /// the ONLY state the ruling needed to add.
        ///
        /// <para><b>Its length IS the rollback contract, composed rather than restated.</b>
        /// <see cref="SimulationProtocol.MaxRollbackTicks"/> is the landed constant every other
        /// depth decision reads (<c>ReconciliationPlanner</c> rung 4, <c>CorrectionPolicy</c>
        /// rung 2); writing <c>16</c> here would be a second, mutable copy of a frozen number,
        /// and the two would agree right up until one was tuned. <b>The value does not move</b> —
        /// row 6b pre-declares ZERO protocol atoms and M5's trap is restated at the site: this is
        /// a Runtime instance field sized by a Simulation const, never a const of its own.</para>
        ///
        /// <para>Pre-allocated because the snap arm is on the tick path and §C15.5 forbids it to
        /// allocate; an instance field rather than a static because the Runtime assembly's
        /// mutable-static budget is a gate.</para>
        /// </summary>
        [SimField(SimFieldClass.TickScratch)]
        readonly PlayerCommand[] _inFlightCommands =
            new PlayerCommand[SimulationProtocol.MaxRollbackTicks];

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

        /// <summary>
        /// Whether THIS avatar is the one bound. The ownership seam asks before it releases: a
        /// session holds one controller and several avatars despawn through it, so an
        /// unconditional <see cref="ReleaseOwner"/> on any despawn would unbind the owner when
        /// a remote proxy left. Reference identity, not Unity's <c>==</c> — a destroyed avatar
        /// must still be recognised as the one that was bound, which is exactly the case a
        /// null-comparing check would get wrong.
        /// </summary>
        public bool IsBoundTo(PlayerAvatar avatar) =>
            _ownerBound && ReferenceEquals(_avatar, avatar);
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

        /// <summary>
        /// Commands handed to <see cref="SubmitCommand"/> that replaced an earlier one before
        /// the tick could consume it — the MIRROR BEAT, counted rather than silent.
        ///
        /// <para>The send cadence and the sim clock are both 60 Hz and are not the same clock,
        /// so a sim tick can span two sends. The staged slot is latest-wins, which means the
        /// overtaken command is SENT but never locally predicted; under the ≤ addressing rule
        /// that is ordinary rather than a hazard (a Q the client never recorded falls through to
        /// the nearest earlier entry and the recorded &gt; Q commands are replayed — §12(3)(ii)).
        /// It is counted anyway, because "the client predicted every command it sent" and "the
        /// client predicted most of them" are different facts and M6's matrix has to be able to
        /// tell them apart. Same pattern as <see cref="SupersededCorrectionCount"/>: instance
        /// state, no new trace event, no new diagnostic code.</para>
        /// </summary>
        public long OverwrittenStagedCommandCount => _overwrittenStagedCommands;
        public long DroppedCorrectionReportCount => _droppedReports;
        public bool HasAppliedCorrection => _hasAppliedCorrection;
        public uint LastAppliedCorrectionTick => _lastAppliedCorrectionTick;

        /// <summary>
        /// The restore tick of the most recent executed plan — <b>computed once</b>, by
        /// <see cref="ReconciliationPlanner.Plan"/>, and the SAME value M5 hands to
        /// <c>CommittedEventLog.EvictPendingAfter</c>. Exposed so
        /// <c>TheRestoreTickPassedToEvictionIsThePlansRestoreTickAndIsComputedOnce</c> can
        /// assert the identity rather than re-derive it, which is OQ-7's whole content.
        /// </summary>
        public bool TryGetLastRestoreTick(out uint restoreTick)
        {
            restoreTick = _lastRestoreTick;
            return _hasLastRestoreTick;
        }

        /// <summary>
        /// D-3b M5 — pending committed events this controller has evicted over rolled-back
        /// ranges (OQ-7 / R27 §3). Instance state on the
        /// <see cref="SupersededCorrectionCount"/> pattern: no new trace event, no new
        /// diagnostic code and no new metric id, because an eviction is the rollback doing
        /// what it was designed to do rather than a condition an operator acts on.
        ///
        /// <para><b>It stays ZERO in every session that composes no event log</b>, which today
        /// is every predicting client — see <see cref="TryResolveSessionEventLog"/>. That is
        /// the honest read-out of "the seam is wired and nothing has lit it up yet", and it is
        /// what <c>D3bEvictionTests.ASessionWithNoEventLogEvictsNothingAndDoesNotThrow</c>
        /// asserts.</para>
        /// </summary>
        public long EvictedPendingEventCount => _evictedPendingEvents;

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

        /// <summary>
        /// Adopts a complete authoritative aggregate. The caller restores that aggregate at
        /// stage 1 before invoking this seam; every prediction frontier is then discarded so
        /// no command or correction captured against the previous baseline can replay over it.
        /// </summary>
        public void ResetForAuthoritativeBaseline()
        {
            if (!_ownerBound)
                throw new InvalidOperationException(
                    "An authoritative owner baseline requires a bound prediction owner.");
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
        /// <see cref="PlayerCommand"/> that goes on the wire, so the sequence the correction is
        /// addressed by is one this owner really authored.
        ///
        /// <para><b>LATEST-WINS, and the overtaken command is COUNTED rather than dropped in
        /// silence</b> — see <see cref="OverwrittenStagedCommandCount"/>. Recording the
        /// overtaken command instead is not available: the history is append-once-forward and
        /// there is exactly one local tick to attribute it to.</para>
        /// </summary>
        public void SubmitCommand(in PlayerCommand command)
        {
            if (_hasStagedCommand) _overwrittenStagedCommands++;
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
                PlayerMovementState closed = _motor.CaptureSimulationState();
                _history.Append(_pendingTick, _pendingCommand, closed);
                // Row 11 (BUNDLE_PLAN §18): stage the branch the forward prediction took for
                // this tick — drained per frame by NetworkPlayerOwnership into
                // prediction_branch_sample, the recon §4.3 instrument.
                StageBranchSample(_pendingTick, closed.Attached, replayed: false);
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

            // ── ADDRESSING, ruling OQ-B12bis (BUNDLE_PLAN §12) ────────────────────────────
            //
            // Q is the correction's LastAcceptedSequence — the sequence of the command the
            // authority APPLIED at the tick it is reporting. L* is the newest LOCAL tick whose
            // recorded command sequence is not newer than Q. `correctionTick` below is L*, in
            // the CLIENT's own sim-tick space, which is the space every line after this one is
            // written in. `correction.AuthoritativeTick` stays in the SERVER's space and is
            // read only where server space is what is meant: the echo anchor and the trace.
            //
            // THE TWO POLICY BOOLEANS ARE RESTATED BY THE SAME RULING:
            //   historyHolds   := an entry with sequence ≤ Q exists in the retained window.
            //                    Not-found is rung 1 (`rollback_history_exhausted`) and is
            //                    honest — even the oldest thing retained is newer than what the
            //                    server says it applied, so there is nothing to restore to.
            //   sequenceMatches:= Q is NOT ahead of this owner's own newest AUTHORED sequence.
            //                    Q ahead means the server claims to have applied a command this
            //                    client never sent, which is accounting corruption and is rung 3
            //                    (`correction_sequence_mismatch`) — its true meaning, restored.
            //                    An owner that has authored nothing cannot check, and
            //                    CorrectionPolicy.Evaluate's own parameter contract is explicit:
            //                    "pass true when the client cannot check — it must not
            //                    manufacture a mismatch it did not observe".
            ushort accepted = correction.LastAcceptedSequence;
            bool historyHolds = TryResolveNewestAtOrBefore(accepted, out uint correctionTick);
            bool sequenceMatches =
                !TryGetNewestAuthoredSequence(out ushort newestAuthored) ||
                !SequenceMath.IsNewer(accepted, newestAuthored);

            // The owner's current predicted tick is the newest one it has RECORDED: the tick
            // now executing has not been simulated yet (this system runs at stage 1, before the
            // movement substeps). An empty history has no meaningful bounds — OldestTick and
            // NewestTick both read 0 — so all three bounds collapse onto one value and the
            // planner escalates, which is the answer its own header describes.
            //
            // A NON-EMPTY history that holds no entry at or before Q is addressed one tick
            // BEFORE its oldest: that is the exact arithmetic statement "the correction names a
            // point strictly older than everything retained", and it is what makes the planner
            // reach rung 2 and answer RollbackHistoryExhausted — the code §12(4) names for this
            // case — instead of this method inventing a plan of its own.
            bool empty = _history.IsEmpty;
            if (!historyHolds)
                correctionTick = empty ? 0u : unchecked(_history.OldestTick - 1u);

            int replayTickCount = _history.CountTicksAfter(correctionTick);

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

            // THE ECHO RUNG IS THE ONE RUNG EXPRESSED IN SERVER TICK SPACE, and §12(4) keeps it
            // there: "Echo: unchanged, anchored on AuthoritativeTick in server space". Rungs 0
            // and 2-5 are arithmetic over the CLIENT's history, so they are expressed in L*'s
            // space. The planner takes ONE tick, so the echo verdict is decided HERE — the only
            // place holding both spaces — and handed to the planner as the pair it already
            // evaluates: rung 1 fires exactly when this owner has already folded in a correction
            // at or after this one's AuthoritativeTick, and rung 0's malformed-input refusal
            // still runs in front of it, where the planner's own ordering contract puts it.
            bool isEcho = _hasAppliedCorrection &&
                !TickMath.IsAhead(correction.AuthoritativeTick, _lastAppliedCorrectionTick);

            ReconciliationPlan plan = ReconciliationPlanner.Plan(
                correctionTick,
                localTick,
                oldest,
                newest,
                replayTickCount,
                isEcho,
                correctionTick);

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
                // The acknowledgement mark is a LOCAL tick — UnackedTicks counts retained ticks
                // after it — so it moves only when the correction really resolved to one.
                if (historyHolds) _history.Acknowledge(correctionTick);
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

                // ── M5: THE EVICTION CALL (OQ-7 / R27 §3) ─────────────────────────────────
                // The phantom-kill-feed mechanism, invoked with THIS value and no other. It is
                // placed BEFORE the restore and the replay deliberately: the replay re-runs the
                // corrected ticks and may RE-RECORD the very events being dropped here, and
                // CommittedEventLog.EvictPendingAfter releases the dedup key with the event so
                // that re-record is accepted rather than suppressed. Evicting after the replay
                // would drop the honest re-recording instead of the mispredicted one.
                EvictPendingEventsAfterRestore(restoreTick, context);

                RestoreAuthoritative(in correction);
                _history.Rewrite(restoreTick, correction.MovementState);
                Replay(restoreTick, newest, context);
                _replays++;
            }
            else
            {
                // ── M5 evicts NOTHING here, and the omission is argued rather than an
                // oversight. A snap's ReconciliationPlan carries RestoreTick = 0 by
                // construction (ReconciliationPlan.Snap), and the struct documents that field
                // as "meaningless unless ShouldReplay" — so EvictPendingAfter(0) would not be
                // "the plan's own value computed once", it would be a SECOND, different
                // computation of the restore point, which is precisely the failure OQ-7 names.
                // It would also evict every pending event in the session, including deaths no
                // rollback discarded: over-eviction silences a real kill feed, the worse of the
                // two failures (EVICTION_NOTE.md).
                //
                // What a snap's correct eviction argument WOULD be — the adopted state's own
                // tick, in the client's log-key space — is a design question BUNDLE_PLAN §3.5
                // did not assign to M5 (it scopes the call to "M3's replay arm"), and it is
                // moot until a client composes an event log at all. REPORTED as owed to
                // whichever bundle gives a predicting client committed-event ingress (D-6).
                //
                // ── ROW 6b / OQ-B13 (BUNDLE_PLAN §13): THE ANCHORED RE-RECORD ─────────────
                // The harvest runs FIRST because Reset destroys what it reads. Everything
                // after it is unchanged; see RerecordInFlight for why the snap survives its
                // own reset.
                int inFlight = HarvestInFlight(accepted);

                RestoreAuthoritative(in correction);

                // §C5 pairs the two resets and they must happen together: after a snap there is
                // nothing replayable to converge from, and a branch-grace window measured
                // across the discontinuity would be measured across something it was never
                // about. The BUDGET tallies survive — see OwnerReconciliationCounters.
                _history.Reset();
                _counters.ResetBranchCounter();
                _hasPendingTick = false;
                _snaps++;

                RerecordInFlight(inFlight, in context);
            }

            // SERVER SPACE, both of them, and deliberately: the echo anchor is compared against
            // the next correction's AuthoritativeTick, and the trace's `tick` is the field a
            // reader correlates with the SERVER's own record of the same correction.
            _hasAppliedCorrection = true;
            _lastAppliedCorrectionTick = correction.AuthoritativeTick;
            if (historyHolds) _history.Acknowledge(correctionTick);

            StageCorrectionReport(
                decision.Kind == CorrectionKind.SoftBlend,
                decision.ErrorMagnitude,
                SimDiagnosticCodes.ToRegisteredCode(decision.Code),
                correction.AuthoritativeTick);
        }

        // ── §12's resolution rule ────────────────────────────────────────────────────────

        /// <summary>
        /// <b>L* := the NEWEST retained local tick whose recorded command sequence is not newer
        /// than <paramref name="sequence"/></b> (ruling OQ-B12bis, BUNDLE_PLAN §12(2)).
        ///
        /// <para><b>WHY ≤ AND NOT =.</b> Two ordinary, routine situations produce a Q that no
        /// single local tick uniquely owns, and an exact match answers both of them wrongly:</para>
        /// <list type="bullet">
        /// <item><description><b>Holds.</b> §C16's hold-last-input arm reuses the previous
        /// <see cref="PlayerCommand"/> unchanged — same stamp AND same sequence — on both sides,
        /// so a run of consecutive entries carries one Q. NEWEST-with-Q is the client's FINAL
        /// Q-application state, which is the right comparison point; any difference arising from
        /// how long each side held Q is GENUINE divergence, measured honestly and answered by the
        /// ladder rather than hidden inside an addressing choice.</description></item>
        /// <item><description><b>The mirror beat.</b> A command can be SENT and never locally
        /// predicted (two sends inside one sim tick — see
        /// <see cref="OverwrittenStagedCommandCount"/>), so the server can apply a Q this history
        /// never recorded. Under ≤ that falls through to the nearest EARLIER entry, adopts the
        /// server's state there and replays exactly the recorded &gt; Q commands, which is the
        /// correct convergence. Under = it would have been a rung-1 hard snap at the clock-beat
        /// frequency — 60 Hz of hard snaps is the momentum regression this project forbids.</description></item>
        /// </list>
        ///
        /// <para>The scan is newest-backward, so the FIRST entry that is not newer than
        /// <paramref name="sequence"/> is by construction the newest such entry, and it stops
        /// there. Worst case is <see cref="OwnerPredictionHistory.Count"/> comparisons; the
        /// expected case is a handful, because Q trails the newest authored sequence by about
        /// one round trip. Allocation-free, as §C15.5 requires of anything on the tick path.</para>
        ///
        /// <para><b>It lives here and not on the history</b> — the ledger permits either. The
        /// history's own <c>CountTicksAfter</c> states the division being followed: <i>"the
        /// history's job is to answer questions about what it holds, not to decide policy about
        /// them"</i>. Which entry a correction ADDRESSES is a §C16 policy, and this type is the
        /// one that executes §C16 policy. Everything the scan needs is already public on the
        /// history (<c>Count</c>, <c>NewestTick</c>, <c>TryGetSequence</c>), so expressing it
        /// here also keeps <c>Assets/Scripts/Simulation/</c> untouched by this milestone, which
        /// is a claim the A2-006 fingerprint can measure rather than one an executor asserts.</para>
        /// </summary>
        bool TryResolveNewestAtOrBefore(ushort sequence, out uint tick)
        {
            tick = 0u;
            int count = _history.Count;
            if (count == 0) return false;

            uint candidate = _history.NewestTick;
            for (int i = 0; i < count; i++, candidate = unchecked(candidate - 1u))
            {
                // The history is contiguous by construction (append-once-forward), so a miss
                // means the ring moved underneath this scan. Stop rather than skip: continuing
                // past a hole could return an entry from a previous lap.
                if (!_history.TryGetSequence(candidate, out ushort recorded)) break;
                if (SequenceMath.IsNewer(recorded, sequence)) continue;
                tick = candidate;
                return true;
            }
            return false;
        }

        /// <summary>
        /// The newest sequence this owner has AUTHORED and recorded, or <c>false</c> when it has
        /// recorded nothing. The upper bound Q is checked against: a Q ahead of it names a
        /// command the client never sent.
        /// </summary>
        bool TryGetNewestAuthoredSequence(out ushort sequence) =>
            _history.TryGetSequence(_history.NewestTick, out sequence);

        // ── M5: the eviction generalization (OQ-7 / R27 §3) ──────────────────────────────

        /// <summary>
        /// Drop every PENDING committed event caused by a tick this rollback discards, and
        /// release its dedup key — <c>CommittedEventLog.EvictPendingAfter</c>, D-pre's landed
        /// phantom-kill-feed mechanism, called for the first time.
        ///
        /// <para><b>ONE LEDGER, AND THE CALL IS SHAPED SO A SECOND ONE IS UNREACHABLE</b>
        /// (R27 §3; <c>EVICTION_NOTE.md</c> rejects a parallel ledger on sight). This
        /// controller accepts no log from anybody: there is no constructor parameter, no
        /// <c>BindEventLog</c> and no setter, because every one of those is a door through
        /// which a caller could hand it a log that is not the session's. It reads the SESSION'S
        /// OWN event sink off the <see cref="SimContext"/> it is already ticking with, and
        /// <c>SimulationSessionCapabilities</c> constructs the router and the commit adapter
        /// from the same <c>CommittedEventLog</c> instance in one constructor — so "the
        /// controller evicts from a different log than the commit adapter drains" is not a bug
        /// this code can express. The restore tick is the OTHER half of the same discipline:
        /// it is the plan's own <c>RestoreTick</c>, computed once, never re-derived here.</para>
        ///
        /// <para><b>OQ-B7 — THE SINGLE-PREDICTOR ASSUMPTION IS PINNED HERE, AND THIS IS THE
        /// SITE THE RULING NAMES.</b> <c>EvictPendingAfter</c> is SESSION-scoped: it drops
        /// pending events for every entity in the log, not only the owner's. The frontier
        /// review ruled that correct — <i>"unscoped is CORRECT while exactly one entity
        /// predicts: on a predicting client, every pending event in a rolled-back range is
        /// owner-sourced, so session-scope and owner-scope coincide"</i> — and refused a
        /// per-entity index, which would be a scoping change to landed C4 structure and a
        /// design act rather than a D-3b edit. The assumption holds by construction of this
        /// type: it binds ONE avatar (<see cref="BindOwner"/> replaces, it does not
        /// accumulate), so a session predicts at most one entity.
        /// <c>D3bEvictionTests.TheSingleOwnerAssumptionThatMakesUnscopedEvictionCorrectIsPinned</c>
        /// asserts that mechanically. <b>THE RE-REVIEW TRIGGER, stated so a later bundle cannot
        /// miss it: ANY SECOND PREDICTED ENTITY — including predicted projectiles — REOPENS
        /// OQ-B7 BEFORE IT LANDS.</b> At that moment one owner's rollback would evict another
        /// entity's pending events, and the answer is a review judgement, not an executor's.
        /// </para>
        ///
        /// <para><b>Why this is a documented no-op today and is landed anyway.</b> No shipping
        /// session that predicts also composes a <c>CommittedEventLog</c>: M2 deliberately
        /// omitted the C4 event block from <c>InstallPredictingOwner</c>, and that omission
        /// stands — this milestone does NOT compose an event block on the client so the call
        /// has something to reach, which would be exactly the false feature M2 refused. The
        /// seam is landed because D-6's baseline/state channel is already assigned the job of
        /// giving a client committed-event ingress (§C15.3), and the alternative is D-6
        /// rediscovering R27 §3 from scratch at the moment the phantom kill feed becomes
        /// reachable. It is not an unreachable branch either: it is exercised end to end by
        /// <c>D3bEvictionTests</c> and <c>D3bEvictionPlayModeTests</c>, which tick this
        /// controller with a session sink over a real log.</para>
        /// </summary>
        void EvictPendingEventsAfterRestore(uint restoreTick, in SimContext context)
        {
            if (!TryResolveSessionEventLog(in context, out CommittedEventLog log)) return;
            _evictedPendingEvents += log.EvictPendingAfter(
                WidenRestoreTick(restoreTick, context.Time.Tick));
        }

        /// <summary>
        /// The session's committed-event log, or <c>false</c> when this session composes none.
        ///
        /// <para>A <c>PredictingOwner</c> session binds through the four-argument
        /// <c>BindSession</c> overload, whose event sink is a <c>C1UnavailableEventSink</c>
        /// placeholder that THROWS on first use (§C9 fail-closed). This is a type test rather
        /// than a call, so it never touches that placeholder: it asks whether the session has a
        /// real router and answers no. A session that carries events answers with the router's
        /// own <c>Log</c>, which is the session's only one.</para>
        /// </summary>
        static bool TryResolveSessionEventLog(in SimContext context, out CommittedEventLog log)
        {
            log = (context.Events as SimulationEventRouter)?.Log;
            return log != null;
        }

        /// <summary>
        /// <b>THE NAMED WIDENING SEAM, with its wrap rule.</b> The restore tick is a
        /// <c>uint</c> — <see cref="OwnerPredictionHistory"/> keys on the truncated local sim
        /// tick — and <c>SimTick.Value</c> is a <c>ulong</c>. An implicit cast would be right
        /// for the first 2³² ticks and silently wrong afterwards, so the high bits are
        /// RECONSTRUCTED from the tick the session is currently executing rather than assumed
        /// to be zero.
        ///
        /// <para>The rule: <paramref name="restoreTick"/> is at most
        /// <c>MaxRollbackTicks</c> behind <paramref name="current"/> (the planner's rung 4
        /// enforces it), so it belongs to <paramref name="current"/>'s own 2³² lap unless its
        /// value is GREATER than the current tick's low half — in which case it wrapped and
        /// belongs to the previous lap.</para>
        ///
        /// <para><b>The one-lap guard, and which way it is allowed to be wrong.</b> Inside the
        /// first lap there is no previous lap to borrow from, so a
        /// <paramref name="restoreTick"/> above the current low half is not a real past tick at
        /// all — it can only arrive from a caller bug. The value is then left in the future,
        /// where <c>EvictPendingAfter</c>'s strictly-after filter evicts LESS. That direction
        /// is chosen deliberately: under-evicting risks a phantom kill-feed line, over-evicting
        /// SILENCES A REAL DEATH, and <c>EVICTION_NOTE.md</c> is explicit that silencing the
        /// real one is the worse of the two.</para>
        /// </summary>
        public static SimTick WidenRestoreTick(uint restoreTick, SimTick current)
        {
            const ulong lap = 1UL << 32;

            ulong now = current.Value;
            uint low = unchecked((uint)now);
            ulong lapBase = now - low;

            if (restoreTick > low && lapBase >= lap) lapBase -= lap;
            return new SimTick(lapBase + restoreTick);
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

                PlayerMovementState replayedState = _motor.CaptureSimulationState();
                _history.Rewrite(tick, replayedState);
                // Row 11 (BUNDLE_PLAN §18): the branch the REPLAY settled on, marked so the
                // sample stream can tell it from the forward prediction it rewrote.
                StageBranchSample(tick, replayedState.Attached, replayed: true);
                _replayedTicks++;
            }
        }

        // ── row 6b: the anchored re-record (OQ-B13, BUNDLE_PLAN §13) ─────────────────────

        /// <summary>
        /// <b>THE IN-FLIGHT SET: every retained command the authority has NOT yet accepted.</b>
        /// Collected into <see cref="_inFlightCommands"/> in oldest→newest order and returned as
        /// a count; nothing is allocated and the history is left untouched, because this runs
        /// BEFORE <c>Reset</c> destroys the thing it is reading.
        ///
        /// <para><b>The membership rule is the addressing rule's complement.</b>
        /// <see cref="TryResolveNewestAtOrBefore"/> answers "which entry does Q address"; this
        /// answers "which entries are newer than Q", which is the same ≤ boundary read from the
        /// other side. Sequences compare through <see cref="SequenceMath"/> and never through a
        /// bare <c>&gt;</c> — they are 16-bit and they wrap, and a bare comparison here would
        /// harvest a lap-old command as if it were in flight.</para>
        ///
        /// <para><b>Why the scan is newest-backward and STOPS at the first accepted entry.</b>
        /// The history is contiguous and its sequences are non-decreasing (§C16's hold arm
        /// repeats one, it never goes backwards), so the newest-most run of unaccepted commands
        /// is exactly the prefix this walk collects; the first entry that is not newer than Q is
        /// the last thing the server confirmed and everything below it is confirmed too. Stopping
        /// there is also what makes the walk O(in-flight) rather than O(Count) on the tick path.</para>
        ///
        /// <para><b>The cap is the ROLLBACK CONTRACT, and it is a bound on honesty rather than a
        /// tuning knob</b> (§13, "bounded honesty at depth"). At most
        /// <see cref="SimulationProtocol.MaxRollbackTicks"/> commands are re-driven — the buffer's
        /// own length — so a client whose acknowledgements have stalled for longer than the
        /// rollback window re-anchors on the newest window it may legally re-run, and corrections
        /// naming older sequences go on exhausting under their own code. That degradation is
        /// OQ-4's ruled server-authoritative behaviour under sustained impairment, MEASURED
        /// rather than masked. The steady-state gap is the measured acknowledgement lag (4-8
        /// ticks, mode 7 — result doc §2), well inside the window.</para>
        /// </summary>
        int HarvestInFlight(ushort accepted)
        {
            int retained = _history.Count;
            if (retained == 0) return 0;

            int window = _inFlightCommands.Length;
            int count = 0;
            uint candidate = _history.NewestTick;

            for (int i = 0; i < retained && count < window;
                 i++, candidate = unchecked(candidate - 1u))
            {
                // A miss means the ring moved underneath this scan, which the contiguity
                // invariant says cannot happen; stopping is the same answer TryResolve gives,
                // and continuing past a hole could harvest an entry from a previous lap.
                if (!_history.TryGetSlot(candidate, out PlayerCommand command, out _)) break;
                if (!SequenceMath.IsNewer(command.Sequence, accepted)) break;
                _inFlightCommands[count++] = command;
            }

            // Collected newest-first; re-driven oldest-first. The order is not cosmetic — the
            // commands are a trajectory, and re-applying them out of order would re-simulate a
            // sequence of inputs this owner never sent.
            for (int head = 0, tail = count - 1; head < tail; head++, tail--)
            {
                PlayerCommand swap = _inFlightCommands[head];
                _inFlightCommands[head] = _inFlightCommands[tail];
                _inFlightCommands[tail] = swap;
            }

            return count;
        }

        /// <summary>
        /// <b>RE-DRIVE THE IN-FLIGHT COMMANDS FROM THE ADOPTED WIRE STATE, AND RECORD WHAT THEY
        /// PRODUCE.</b> Ruling OQ-B13 / BUNDLE_PLAN §13 design (A) — "the exhausted snap becomes
        /// a rollback anchored at the wire state, using the machinery the non-snap arm already
        /// lands".
        ///
        /// <para><b>The defect this exists to dissolve</b> (M6, <c>MULTIPLAYER_D3_B1_RESULT.md</c>
        /// §2, quantified). Pairing the restore with <c>Reset</c> left the oldest retained
        /// sequence equal to the newest authored, while Q trails authorship by the wire+apply lag
        /// (4-8 ticks, never ≤ 0, n = 3 289). OQ-B1's unconditional 60 Hz stream then delivered
        /// the next correction after ONE tick of regrowth, ≤-addressing found nothing, and the
        /// snap reset the history again: a 60 Hz exhausted-snap loop at ~0 m that ONE hard snap
        /// engaged permanently, on every measured condition including clean loopback. Retaining
        /// the in-flight window across the reset makes the next correction resolve its own
        /// sequence EXACTLY, so the ladder answers rung 0 unless the divergence is real. <b>The
        /// loop dissolves by construction, not by tuning</b> — there is no new threshold here and
        /// no rung was re-weighted.</para>
        ///
        /// <para><b>It is the SAME seam <see cref="Replay"/> uses</b>: <c>ApplyCommand</c> then
        /// <c>BeginExternalTick / Tick(dt) × substeps / EndExternalTick</c>, the bracket
        /// <c>PlayerMotorMovementActor</c> and <c>SimMovementSubstepSystem</c> drive between them.
        /// §C15.1's "one integrator" is a claim about exactly this, and a second stepping path
        /// would falsify it silently. It <c>Append</c>s rather than <c>Rewrite</c>s only because
        /// the history it is writing into was just emptied — the command it records is the
        /// HARVESTED one, so a re-record still never invents or revises a command, and the
        /// sequence the next correction addresses rides in that command rather than in the key.
        /// No <see cref="SimContext"/> is constructed for a re-driven tick (ruling OQ-B4), for
        /// the reason <see cref="Replay"/> gives.</para>
        ///
        /// <para><b>THE KEYS END ONE TICK BEFORE THE TICK NOW EXECUTING, and that is plumbing
        /// rather than taste.</b> The controller appends the outcome of tick T-1 at the top of
        /// tick T (step 1) and stages tick T's own prediction at the bottom (step 4), so the very
        /// next append will carry the key <c>T</c>. <see cref="OwnerPredictionHistory.Append"/> is
        /// append-once-forward and THROWS on a gap or a repeat, so the re-records must land on
        /// <c>T-count … T-1</c> for that next append to be contiguous. Ending them at <c>T</c>
        /// instead would double-book the key step 4 is about to produce, and the history would
        /// refuse it — loudly, but one tick later and somewhere else.</para>
        ///
        /// <para><b>What it deliberately does NOT touch.</b> The snap has already happened: the
        /// counters, the <c>_snaps</c> tally, the branch-counter reset and the cleared
        /// <c>_hasPendingTick</c> all stand, and <c>_lastRestoreTick</c> stays unset because a
        /// snap's plan carries no restore tick (the OQ-7 argument at the eviction site is
        /// unchanged, and M5's snap-arm eviction is still scoped out to D-6). The re-driven ticks
        /// ARE counted in <see cref="ReplayedTickCount"/>, because the motor really re-ran them
        /// and that count is what the D-3 matrix reads the replay cost off; leaving them out
        /// would make the fix look free.</para>
        /// </summary>
        void RerecordInFlight(int count, in SimContext context)
        {
            if (count == 0) return;

            float substepSeconds = (float)context.Time.SubstepSeconds;
            int substeps = context.Time.SubstepsPerTick;
            uint key = unchecked((uint)context.Time.Tick.Value - (uint)count);

            for (int i = 0; i < count; i++, key = unchecked(key + 1u))
            {
                ApplyCommand(in _inFlightCommands[i]);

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

                _history.Append(
                    key, _inFlightCommands[i], _motor.CaptureSimulationState());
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

        /// <summary>
        /// Row 11 (BUNDLE_PLAN §18): drop-oldest-and-count, the
        /// <see cref="StageCorrectionReport"/> discipline verbatim — a full ring is a counted
        /// measurement condition, never a throw on the tick path.
        /// </summary>
        void StageBranchSample(uint tick, bool attached, bool replayed)
        {
            if (_branchSampleCount == BranchSampleCapacity)
            {
                _branchSampleHead = (_branchSampleHead + 1) % BranchSampleCapacity;
                _branchSampleCount--;
                _droppedBranchSamples++;
            }

            int index = (_branchSampleHead + _branchSampleCount) % BranchSampleCapacity;
            _branchSamples[index] = new BranchSample(tick, attached, replayed);
            _branchSampleCount++;
        }

        /// <summary>
        /// Take one staged <c>prediction_branch_sample</c> (row 11). Drained by
        /// <c>NetworkPlayerOwnership</c> at its LateUpdate boundary, because
        /// <c>Tarsiege.Runtime</c> is below the assembly the NDJSON trace lives in — the
        /// <see cref="TryTakeCorrectionReport"/> pattern verbatim.
        /// </summary>
        public bool TryTakeBranchSample(out uint tick, out bool attached, out bool replayed)
        {
            if (_branchSampleCount == 0)
            {
                tick = 0u;
                attached = false;
                replayed = false;
                return false;
            }

            BranchSample sample = _branchSamples[_branchSampleHead];
            _branchSampleHead = (_branchSampleHead + 1) % BranchSampleCapacity;
            _branchSampleCount--;

            tick = sample.Tick;
            attached = sample.Attached;
            replayed = sample.Replayed;
            return true;
        }

        /// <summary>Branch samples dropped oldest-first because the ring was full (row 11).</summary>
        public long DroppedBranchSampleCount => _droppedBranchSamples;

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
