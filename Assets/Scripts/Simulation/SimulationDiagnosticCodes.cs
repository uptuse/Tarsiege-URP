using System;

namespace Tarsiege.Simulation
{
    /// <summary>
    /// The machine-readable vocabulary every rejection, correction and cancel uses (§C13).
    ///
    /// <para><b>Numeric values are protocol-visible. Append-only; never renumber.</b> The
    /// precedent is <see cref="SimStage"/> in <c>SimulationPipeline.cs</c>, and it is the same
    /// rule for the same reason: an archived trace carries the number, so reusing one
    /// silently reclassifies history. A2-004 fails a duplicated value and A2-006 fails any
    /// change to this list without a version bump.</para>
    ///
    /// <para><b><see cref="None"/> = 0 is deliberate.</b> <c>default(SimDiagnosticCode)</c> is
    /// 0 whether or not a member claims it — leaving 0 unnamed does not make it unreachable,
    /// it only makes it unnamed. A validation result must be able to say "accepted, no code"
    /// without inventing a sentinel, so the zero is named and the uniqueness test reads
    /// "unique, and only None is zero".</para>
    ///
    /// <para><b>The enum is the in-process handle; the STRING is the protocol identity.</b>
    /// The canonical strings live in <c>Tools/boundary/a2/reason-codes.tsv</c>, where a code
    /// is retired and never reused, and every archived B1 trace already carries them.
    /// The member names here and the registered codes do not agree textually
    /// (<c>CommandSenderMismatch</c> ↔ <c>sender_mismatch</c>) and that disagreement is
    /// resolved in the only direction that costs nothing: THE REGISTERED STRING WINS, the
    /// member keeps its name, and <see cref="SimDiagnosticCodes"/> is what makes the pairing
    /// checkable instead of remembered.</para>
    ///
    /// <para>Members without a registered string are NOT an oversight — see
    /// <see cref="SimDiagnosticCodes.TryGetRegisteredCode"/>, which documents each one and is
    /// covered by a test that fails when a new member arrives with no decision recorded.</para>
    /// </summary>
    public enum SimDiagnosticCode : ushort
    {
        /// <summary>No diagnostic. "Accepted, nothing to report."</summary>
        None = 0,

        // --- command (§C13) -------------------------------------------------------------
        CommandMissing = 1,
        CommandDuplicate = 2,
        CommandStale = 3,
        CommandFuture = 4,
        CommandRateExcessive = 5,
        CommandByteLimit = 6,
        CommandRangeInvalid = 7,
        CommandSenderMismatch = 8,
        CommandNonFinite = 9,

        // --- state hash, by component (§C6/§C13) ----------------------------------------
        StateHashMismatchByComponent = 10,

        // --- correction thresholds (§C13) -----------------------------------------------
        PositionThreshold = 11,
        VelocityThreshold = 12,
        AttachmentThreshold = 13,

        // --- compatibility (§C8/§C13) ---------------------------------------------------
        ContentHashMismatch = 14,
        ProtocolVersionMismatch = 15,

        // --- predicted artifacts (§C5/§C13) ---------------------------------------------
        PredictedArtifactMergeTimeout = 16,
        PredictedArtifactCancelled = 17,

        // --- event dedup (§C5/§C13) -----------------------------------------------------
        EventDuplicateSuppressed = 18,

        // --- baselines and recovery (§C16) ----------------------------------------------
        BaselineMissing = 19,
        BaselineInvalid = 20,
        BaselineRecoveryRateExceeded = 21,

        // --- relevance, overrun, rollback, admission, ordering --------------------------
        RelevanceTransition = 22,
        ServerTickOverrun = 23,
        RollbackDepthExceeded = 24,
        LateJoinNotReady = 25,
        DespawnOrderingViolation = 26,

        /// <summary>
        /// The ingress queue overflowed and dropped a command. Distinct from
        /// <see cref="CommandRateExcessive"/> on purpose and not as a nicety: a rate
        /// rejection is a CLIENT that sent too much, a queue overflow is a SERVER that fell
        /// behind draining, and the two have opposite remediations. Appended at 27 rather
        /// than inserted next to its category, because the numbering is append-only.
        /// </summary>
        CommandQueueOverflow = 27,

        // --- owner prediction (§C16), appended by D-3 M3. Three members, all of them a
        //     DISTINCT OPERATOR ACTION — which is the bar OQ-6 set, and the reason the set is
        //     three rather than the six it was capped at.

        /// <summary>
        /// The client's tick→sequence mapping disagrees with the server's
        /// <c>OwnerCorrection.LastAcceptedSequence</c>.
        ///
        /// <para>Distinct from every rollback code because the remediation is different in kind:
        /// nothing about the window is wrong, the two peers simply do not mean the same thing by
        /// "this tick", so replaying from it would REPRODUCE the divergence rather than remove it.
        /// A run carrying these is a run with a command-accounting bug, not a latency problem.</para>
        /// </summary>
        CorrectionSequenceMismatch = 28,

        /// <summary>
        /// The correction names a tick the owner's prediction history no longer holds.
        ///
        /// <para>OQ-5's split, and the split is the whole content: this and
        /// <see cref="RollbackDepthExceeded"/> were one code, and one code meant one counter for
        /// two opposite operator actions — <b>grow the history</b> (this) versus <b>reduce the
        /// correction latency</b> (that). A counter that means either means neither.</para>
        /// </summary>
        RollbackHistoryExhausted = 29,

        /// <summary>
        /// The owner's prediction history overwrote a prediction the server had not yet
        /// acknowledged (OQ-4).
        ///
        /// <para>NOT a refusal and not an error: the ruled behaviour under a frozen acknowledgement
        /// is drop-oldest + report + a degraded state, because a client whose acknowledgements have
        /// stopped must go on predicting its own avatar or the shutout becomes total. This code is
        /// what makes the drop countable; the rate is the health signal, and a sustained rate is
        /// the impaired-150 condition, which is product truth rather than a defect.</para>
        /// </summary>
        PredictionHistoryOverflow = 30
    }

    /// <summary>
    /// The bridge between <see cref="SimDiagnosticCode"/> (the in-process handle) and the
    /// canonical reason string registered in <c>Tools/boundary/a2/reason-codes.tsv</c> (the
    /// protocol identity). Without it a refusal has two independent vocabularies and nothing
    /// holds them together.
    ///
    /// <para><b>Explicit switches, not a dictionary or an attribute</b>, for §C-contract
    /// reasons rather than taste: §C9 forbids dictionary ENUMERATION ORDER from reaching a
    /// hash, and a static dictionary here is exactly what a closure test would enumerate; a
    /// switch has no order to leak. It also allocates nothing, so it is callable from the
    /// transport callback where §C16 permits validate/parse/enqueue and nothing that could
    /// pause.</para>
    ///
    /// <para><b>No const strings.</b> The literals sit inside the switch arms deliberately:
    /// a <c>const string</c> in this assembly is a protocol SURFACE ATOM, so declaring
    /// nineteen of them would spend the bundle's whole budget on aliases for rows that are
    /// already permanent in the registry. The binding is proved by a test that reads
    /// <c>reason-codes.tsv</c>, not by a second copy of the string.</para>
    ///
    /// <para>This type supersedes the <c>CommandReasonCodes</c> sketched in
    /// <c>docs/proposed/phase-d-ingress/CommandDiagnosticCodes.cs.proposed</c>: that file
    /// scoped the map to the command category and assigned it to D-1, but the connect-side
    /// refusal needs the same map today, and two partial maps for one vocabulary is the
    /// defect the map exists to prevent. D-1 consumes this rather than declaring its own.</para>
    /// </summary>
    public static class SimDiagnosticCodes
    {
        /// <summary>
        /// The canonical registered string for <paramref name="code"/>, or <c>false</c> when
        /// the code has no 1:1 registered string TODAY. Three distinct reasons for that, all
        /// deliberate and none of them "forgotten":
        ///
        /// <list type="bullet">
        /// <item><description><see cref="SimDiagnosticCode.None"/> is not a rejection and has
        /// no wire name.</description></item>
        /// <item><description><see cref="SimDiagnosticCode.RelevanceTransition"/> and
        /// <see cref="SimDiagnosticCode.ServerTickOverrun"/> are ONE member against SEVERAL
        /// registered codes each (promoted/demoted/evicted/hysteresis_held; shed/refused/
        /// aborted). A function cannot pick, and folding four relevance outcomes into one
        /// string would destroy exactly the distinction E7's gate measures.</description></item>
        /// <item><description><b>Nothing remains reserved here.</b> This bullet used to hold
        /// the despawn-ordering member, against the rule that a code is registered only by
        /// the bundle that builds its rejection path and can therefore choose a severity and
        /// an owning emitter. D-6 discharged it for the baselines, D-7 for the late-join
        /// deadline, D-3 for the rollback members — and D-8 has now discharged it for
        /// <see cref="SimDiagnosticCode.DespawnOrderingViolation"/>: the authoritative egress
        /// reports the code through <c>ISimDiagnostics</c> before it throws, so the refusal
        /// is countable instead of being visible only as a stack trace. The throw is
        /// unchanged; what changed is that the condition now has a name a trace can carry.
        /// Every future member arrives here with the same obligation.</description></item>
        /// </list>
        /// </summary>
        public static bool TryGetRegisteredCode(SimDiagnosticCode code, out string registered)
        {
            switch (code)
            {
                // --- command. The first three are `emitted` today by
                // Networking/Players/NetworkPlayerOwnership.cs; the rest are `planned`.
                case SimDiagnosticCode.CommandMissing: registered = "command_missing"; return true;
                case SimDiagnosticCode.CommandDuplicate: registered = "command_duplicate"; return true;
                case SimDiagnosticCode.CommandStale: registered = "command_stale"; return true;
                case SimDiagnosticCode.CommandFuture: registered = "command_future"; return true;
                case SimDiagnosticCode.CommandRateExcessive: registered = "command_rate_excessive"; return true;
                case SimDiagnosticCode.CommandByteLimit: registered = "command_byte_limit"; return true;
                case SimDiagnosticCode.CommandRangeInvalid: registered = "range"; return true;
                case SimDiagnosticCode.CommandSenderMismatch: registered = "sender_mismatch"; return true;
                case SimDiagnosticCode.CommandNonFinite: registered = "non_finite"; return true;
                case SimDiagnosticCode.CommandQueueOverflow: registered = "command_queue_overflow"; return true;

                // --- state hash, corrections, compatibility.
                case SimDiagnosticCode.StateHashMismatchByComponent: registered = "state_hash_component_mismatch"; return true;
                case SimDiagnosticCode.PositionThreshold: registered = "correction_position_threshold"; return true;
                case SimDiagnosticCode.VelocityThreshold: registered = "correction_velocity_threshold"; return true;
                case SimDiagnosticCode.AttachmentThreshold: registered = "correction_attachment_threshold"; return true;
                case SimDiagnosticCode.ContentHashMismatch: registered = "content_hash_mismatch"; return true;
                case SimDiagnosticCode.ProtocolVersionMismatch: registered = "protocol_version_mismatch"; return true;

                // --- predicted artifacts. The member names and the registered codes were
                // written by different documents and read across at a slight angle; the
                // registry's note text is the tie-break, and it pairs them this way.
                case SimDiagnosticCode.PredictedArtifactMergeTimeout: registered = "predicted_artifact_merge_failed"; return true;
                case SimDiagnosticCode.PredictedArtifactCancelled: registered = "predicted_artifact_cancel_timeout"; return true;

                // --- event dedup.
                
                
                // --- baselines and bounded recovery. D-6 owns these emitters.
                case SimDiagnosticCode.BaselineMissing: registered = "baseline_missing"; return true;
                case SimDiagnosticCode.BaselineInvalid: registered = "baseline_invalid"; return true;
                case SimDiagnosticCode.BaselineRecoveryRateExceeded: registered = "baseline_recovery_rate_exceeded"; return true;

                // --- admission. D-7 emits this only at the authoritative tick deadline,
                //     before any player object exists for the joining client.
                case SimDiagnosticCode.LateJoinNotReady: registered = "late_join_not_ready"; return true;

                // --- entity lifecycle ordering. D-8 owns this emitter, and the spelling is
                // the one the tree already writes: Networking/Simulation/
                // PooledEntityLifecycleBackend.cs has composed `despawn_ordering_violation:`
                // into its rejection strings since the guard landed. The registered code is
                // that prefix, not a new synonym — a second spelling for one condition is
                // the drift this map exists to prevent.
                case SimDiagnosticCode.DespawnOrderingViolation: registered = "despawn_ordering_violation"; return true;
case SimDiagnosticCode.EventDuplicateSuppressed: registered = "event_duplicate_suppressed"; return true;

                // --- owner prediction. D-3 M3 registers these, and it registers
                // `RollbackDepthExceeded` with them: the unmapped note below names D-3 as the
                // bundle that decides the rollback code's severity and owning emitter, and this
                // is that bundle. Leaving it unmapped while its own ladder emits it would be a
                // refusal that cannot be written into a trace.
                case SimDiagnosticCode.RollbackDepthExceeded: registered = "rollback_depth_exceeded"; return true;
                case SimDiagnosticCode.RollbackHistoryExhausted: registered = "rollback_history_exhausted"; return true;
                case SimDiagnosticCode.CorrectionSequenceMismatch: registered = "correction_sequence_mismatch"; return true;
                case SimDiagnosticCode.PredictionHistoryOverflow: registered = "prediction_unacked_overflow"; return true;

                default:
                    registered = null;
                    return false;
            }
        }

        /// <summary>
        /// The canonical registered string, or a throw. A caller asking for the wire name of
        /// a code that has none has a bug, and a fallback string would hide it inside a trace
        /// that then looks well-formed.
        /// </summary>
        public static string ToRegisteredCode(SimDiagnosticCode code)
        {
            if (!TryGetRegisteredCode(code, out string registered))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(code), code,
                    "No 1:1 §C13 reason code is registered for this diagnostic code.");
            }

            return registered;
        }

        /// <summary>
        /// True when <paramref name="code"/> belongs to §C13's command category — the set the
        /// ingress path may emit, and the set a command queue asserts it never leaves.
        /// </summary>
        public static bool IsCommandCategory(SimDiagnosticCode code)
        {
            switch (code)
            {
                case SimDiagnosticCode.CommandMissing:
                case SimDiagnosticCode.CommandDuplicate:
                case SimDiagnosticCode.CommandStale:
                case SimDiagnosticCode.CommandFuture:
                case SimDiagnosticCode.CommandRateExcessive:
                case SimDiagnosticCode.CommandByteLimit:
                case SimDiagnosticCode.CommandRangeInvalid:
                case SimDiagnosticCode.CommandSenderMismatch:
                case SimDiagnosticCode.CommandNonFinite:
                case SimDiagnosticCode.CommandQueueOverflow:
                    return true;
                default:
                    return false;
            }
        }
    }
}
