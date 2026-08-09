using System;

namespace Tarsiege.Simulation
{
    /// <summary>
    /// What the server sends the owning client so it can reconcile: the authoritative tick,
    /// the last command sequence the server accepted, and the authoritative movement state
    /// at that tick.
    ///
    /// <para>§C16 fixes the first two: "Owner correction carries the authoritative tick and the
    /// last accepted command sequence, so the client knows exactly what to replay from."
    /// They answer different questions and both are needed. The <i>tick</i> says which of the
    /// client's predicted states to throw away and re-derive. The <i>sequence</i> says which of
    /// the client's commands the server has actually consumed, which is how the client checks
    /// that its own tick-to-sequence mapping still matches the server's — if it does not,
    /// replaying from that tick reproduces the divergence rather than correcting it.</para>
    ///
    /// <para><b>MECHANISM ONLY — D-3a (BUNDLE_PLAN §7.1).</b> Nothing in this build predicts, and
    /// nothing applies a correction. This type is constructed by tests and by nothing else; the
    /// transport that carries it (<c>NetworkPlayerOwnership.OwnerCorrectionRpc</c>) records
    /// evidence and applies nothing, because the controller that would apply it is D-3b. Landing
    /// the payload without the controller is deliberate: it is what lets the wire format be
    /// reviewed, golden-pinned and version-bumped on its own instead of arriving inside a
    /// behavioural change.</para>
    ///
    /// <para><b>DELIVERY IS RELIABLE.</b> The pre-declared message row is the reviewed decision
    /// (FINGERPRINT_LEDGER row 5). The §C16 "replaceable state" argument for Unreliable is
    /// recorded and NOT followed here: it is a measurement question, and D-3b — the bundle that
    /// actually sends these — is where a measured case may revisit it. Until then, a correction
    /// the owner never receives is an owner left wrong, and the escalate-never-strand ladder
    /// (§7.2) assumes the correction arrives.</para>
    ///
    /// <para><b>DIRECTION IS SERVER -> OWNER, AND ONLY THAT.</b> There is no reverse constructor,
    /// no client-side producer, and no field a client could fill. §C15.2 keeps displacement off
    /// the upstream path; the way to keep it off is to have no type that carries it upstream.</para>
    ///
    /// <para><b>WHAT IS DELIBERATELY ABSENT: the server's DiagnosticStateDigest.</b> Including it
    /// would let the client report <c>StateHashMismatchByComponent</c> directly, which §C13 wants.
    /// It is left out because the digest cannot currently be compared across peers at all:
    /// <c>PlayerMovementState.SimulationTick</c> is a per-process counter and it is inside both
    /// <c>AppendExact</c> and <c>AppendDiagnostic</c>, so two peers that spawned on different
    /// frames produce different digests for identical physical state, permanently. A diagnostic
    /// that always fires is a diagnostic nobody reads. Adding it afterwards is a schema bump,
    /// which is the correct cost.</para>
    /// </summary>
    public readonly struct OwnerCorrection
    {
        public const ushort CurrentSchemaVersion = 1;

        /// <summary>
        /// The server tick <see cref="MovementState"/> is the state <i>after</i>. The client
        /// restores to this tick and replays every command it holds for later ticks.
        ///
        /// <para>32-bit, matching <c>PlayerCommand.Tick</c>. A <c>ulong</c> here and a
        /// <c>uint</c> there would put a narrowing conversion on the reconciliation path — the
        /// one place a silently truncated tick restores the wrong state.</para>
        /// </summary>
        [SimField(SimFieldClass.SimState)]
        public readonly uint AuthoritativeTick;

        /// <summary>
        /// The sequence of the command the authority APPLIED at
        /// <see cref="AuthoritativeTick"/> — a per-tick pairing, not a high-water mark. 16-bit
        /// and wrap-compared through D-1's <c>SequenceMath</c>, never with a bare <c>&gt;</c>.
        ///
        /// <para><b>THE DOC LINE THIS REPLACES SAID "the highest command sequence the server had
        /// accepted", AND THE SENDER MEASURED IT WRONG.</b> The newest-ACCEPTED sequence runs
        /// ahead of the applied one under §C2's four-command redundancy and a future acceptance
        /// window, so publishing it drove the consumer's ladder into a permanent rung-3 hard
        /// snap. D-3b M4 moved the seam to <c>PlayerAvatarCommandApplier</c>'s per-entity applied
        /// sequence; this line follows it. §C15's wording is the binding one — <i>"the last
        /// accepted command sequence, so the client knows exactly what to replay from"</i> — and
        /// "what to replay from" is a per-tick pairing. A held tick (§C16 hold-last-input) serves
        /// a fill carrying the same sequence it holds, so a run of held ticks legitimately
        /// reports one sequence.</para>
        ///
        /// <para><b>IT IS THE ADDRESSING KEY, AND THE TICK IS NOT</b> (ruling OQ-B12bis,
        /// <c>docs/proposed/phase-d-activation/BUNDLE_PLAN.md</c> §12). The owner resolves the
        /// NEWEST local history entry whose applied sequence is ≤ this value and reconciles
        /// there; <see cref="AuthoritativeTick"/> is consumed only as the opaque monotonic echo
        /// anchor, because the server's tick space and the owner's are unrelated counters.
        /// Because a run of held ticks shares one sequence, the rule is ≤ and not =.</para>
        /// </summary>
        [SimField(SimFieldClass.SimState)]
        public readonly ushort LastAcceptedSequence;

        /// <summary>Authoritative movement state at <see cref="AuthoritativeTick"/>.</summary>
        [SimField(SimFieldClass.SimState)]
        public readonly PlayerMovementState MovementState;

        public OwnerCorrection(
            uint authoritativeTick,
            ushort lastAcceptedSequence,
            in PlayerMovementState movementState)
        {
            AuthoritativeTick = authoritativeTick;
            LastAcceptedSequence = lastAcceptedSequence;
            MovementState = movementState;
        }
    }

    /// <summary>
    /// The outcome of parsing a correction off the wire.
    ///
    /// <para>Parsing returns a coded result rather than throwing because this runs on the ingress
    /// path, where the input is remote and untrusted. Ground rule G3: no bundle returns a bare
    /// <c>false</c>. §C16 permits exactly three things in a transport callback — validate, parse,
    /// enqueue — and this type is the "validate" half's answer.</para>
    ///
    /// <para>Plain result struct: no consts, no schema of its own, nothing on the protocol
    /// surface. It describes a parse, and a parse is not a message.</para>
    /// </summary>
    public readonly struct OwnerCorrectionParseResult
    {
        public readonly bool Accepted;
        public readonly OwnerCorrection Correction;

        /// <summary>
        /// Set on rejection. Every rejection here reports
        /// <see cref="SimDiagnosticCode.CommandRangeInvalid"/>, which is already
        /// <c>ReconciliationPlanner</c>'s malformed-input code (ReconciliationPlan.cs:187) and
        /// already carries "this input was not a correction" as its meaning.
        ///
        /// <para>A <c>CorrectionPayloadInvalid</c> member was proposed and REFUSED: OQ-6 fixed
        /// D-3's diagnostic-code set at three members at M3, and a fourth would be an
        /// unpre-declared protocol atom bought for a condition an existing code already names.
        /// The counter stays honest because <see cref="ValidationCode"/> distinguishes the
        /// causes.</para>
        /// </summary>
        public readonly SimDiagnosticCode Code;

        /// <summary>
        /// On rejection, the dotted validation code that says WHICH check failed — the byte
        /// length, the schema header, or whatever <c>PlayerMovementState.Validate</c> refused
        /// (e.g. <c>movement.non_finite_vector</c>). Carried because the
        /// <see cref="SimDiagnosticCode"/> says the payload was invalid and this says what made
        /// it so, and §C6 is explicit that diagnostics report the typed error and not merely that
        /// something differed.
        /// </summary>
        public readonly string ValidationCode;

        OwnerCorrectionParseResult(
            bool accepted,
            in OwnerCorrection correction,
            SimDiagnosticCode code,
            string validationCode)
        {
            Accepted = accepted;
            Correction = correction;
            Code = code;
            ValidationCode = validationCode ?? string.Empty;
        }

        public static OwnerCorrectionParseResult Ok(in OwnerCorrection correction) =>
            new OwnerCorrectionParseResult(true, correction, SimDiagnosticCode.None, string.Empty);

        public static OwnerCorrectionParseResult Rejected(SimDiagnosticCode code, string validationCode) =>
            new OwnerCorrectionParseResult(false, default, code, validationCode);
    }

    /// <summary>
    /// Canonical little-endian wire form of an <see cref="OwnerCorrection"/>.
    ///
    /// <code>
    ///   offset  size  field
    ///   0        2    SimStateBytes schema header       (declared framing: `header`)
    ///   2        4    AuthoritativeTick     (uint32)
    ///   6        2    LastAcceptedSequence  (uint16)
    ///   8       77    PlayerMovementStateCodec payload
    ///   ----------------------------------------------
    ///                 85 = ByteSize
    /// </code>
    ///
    /// <para><b>FRAMED, AND THE FRAMING IS DECLARED RATHER THAN INHERITED.</b> Every top-level
    /// payload in <c>Tools/boundary/a2/config.tsv</c> is <c>header</c> — <c>HealthState</c>,
    /// <c>PackControllerState</c>, <c>ProjectileState</c>, <c>PlayerCommandPacket</c> — and the
    /// only two <c>none</c> rows (<c>PlayerMovementState</c>, <c>PlayerCommand</c>) are structs
    /// nested INSIDE a framed container. A correction is top-level, so it is framed, and the
    /// milestone's <c>state_struct</c> row says so out loud:</para>
    /// <code>state_struct  OwnerCorrection  OwnerCorrectionCodec  ByteSize  header</code>
    ///
    /// <para><b>NO ComponentName CONST, DELIBERATELY.</b> The other codecs carry one. The A2-006
    /// surface prints every <c>const</c> under <c>Assets/Scripts/Simulation</c>, so a convenience
    /// const here would be a protocol atom nobody pre-declared — the exact trap this milestone's
    /// ledger row names. The two component strings below are literals for that reason and no
    /// other.</para>
    /// </summary>
    public static class OwnerCorrectionCodec
    {
        /// <summary>
        /// 85 = 2 (schema header) + 4 (AuthoritativeTick) + 2 (LastAcceptedSequence)
        ///      + 77 (PlayerMovementState).
        ///
        /// <para>A LITERAL, and R19 is the reason. The A2-006 surface prints the const's TEXT, not
        /// its value, so <c>SimStateBytes.HeaderSize + 6 + PlayerMovementStateCodec.ByteSize</c>
        /// would re-value itself the moment an operand moved while leaving the surface line
        /// byte-identical: the const that exists to PIN the wire size would instead TRACK it, and
        /// the packed-size cross-check would lose the thing it compares against. That is measured
        /// history rather than theory — <c>HealthState</c> shipped an expression in C5 milestone
        /// 1a and went ungoverned for four milestones — and the gate refuses a non-literal by
        /// name.</para>
        ///
        /// <para>The derivation lives in this comment and in
        /// <c>D3OwnerCorrectionCodecTests.ByteSizeIsTheSumOfItsDeclaredParts</c>, never in the
        /// initializer, so a movement-state widening fails loudly here instead of silently
        /// re-sizing the wire. (<c>SimStateBytes.HeaderSize</c> = 2, SimStateBytes.cs:38;
        /// <c>PlayerMovementStateCodec.ByteSize</c> = 77, PlayerMovementState.cs:106.)</para>
        /// </summary>
        public const int ByteSize = 85;

        public static byte[] Serialize(in OwnerCorrection correction)
        {
            var bytes = new byte[ByteSize];
            int offset = 0;
            SimStateBytes.WriteHeader(bytes, ref offset, OwnerCorrection.CurrentSchemaVersion);
            SimStateBytes.WriteUInt32(bytes, ref offset, correction.AuthoritativeTick);
            SimStateBytes.WriteUInt16(bytes, ref offset, correction.LastAcceptedSequence);

            byte[] state = PlayerMovementStateCodec.Serialize(correction.MovementState);
            state.CopyTo(bytes, offset);
            offset += state.Length;

            SimStateBytes.RequireWritten(offset, ByteSize, "OwnerCorrection");
            return bytes;
        }

        /// <summary>
        /// Parse and validate. Never throws on a malformed payload; never returns a state that has
        /// not passed <c>PlayerMovementState.Validate</c>.
        ///
        /// <para>The validate-before-accept ordering is the point.
        /// <c>PlayerMotor.RestoreSimulationState</c> throws on an invalid state, and it throws
        /// <i>after</i> deciding to restore — so a correction carrying a NaN would take the
        /// exception path from inside the movement tick. Validating here means the bad payload is
        /// a counted, coded rejection at the edge instead of an exception in the middle.</para>
        ///
        /// <para><b>THREE CHECKS, IN THIS ORDER, AND THE SCHEMA HEADER IS ONE OF THEM.</b> The
        /// proposal this file was reviewed from read the tick from offset 0 and sliced the
        /// movement payload at 6 — it never skipped the two header bytes its own
        /// <see cref="Serialize"/> wrote, and it never validated the schema version at all. Every
        /// field would have come back shifted by two, and the golden vector emitted from that
        /// codec would have frozen the defect into the blessed file at the version bump. Length,
        /// then schema, then fields.</para>
        ///
        /// <para><c>SimStateBytes.ReadHeader</c> throws rather than returning a bool, deliberately,
        /// so that a caller who could ignore an unknown schema cannot. This is the one caller for
        /// which throwing would be wrong — an exception raised on a transport callback is a
        /// denial-of-service primitive, which is what §C16's ingress discipline exists to avoid —
        /// so the throw is caught HERE and converted into the coded, counted rejection. That is a
        /// conversion, not a suppression: the result carries <c>correction.schema_version</c> and
        /// <c>Accepted</c> is false.</para>
        /// </summary>
        public static OwnerCorrectionParseResult TryDeserialize(ReadOnlySpan<byte> bytes)
        {
            if (bytes.Length != ByteSize)
                return OwnerCorrectionParseResult.Rejected(
                    SimDiagnosticCode.CommandRangeInvalid, "correction.byte_length");

            int offset = 0;
            try
            {
                SimStateBytes.ReadHeader(
                    bytes, ref offset, OwnerCorrection.CurrentSchemaVersion, "OwnerCorrection");
            }
            catch (SimStateSchemaException)
            {
                return OwnerCorrectionParseResult.Rejected(
                    SimDiagnosticCode.CommandRangeInvalid, "correction.schema_version");
            }

            uint authoritativeTick = SimStateBytes.ReadUInt32(bytes, ref offset);
            ushort lastAcceptedSequence = SimStateBytes.ReadUInt16(bytes, ref offset);

            PlayerMovementState state = PlayerMovementStateCodec.Deserialize(
                bytes.Slice(offset, PlayerMovementStateCodec.ByteSize));

            StateValidationResult validation = state.Validate();
            if (!validation.IsValid)
                return OwnerCorrectionParseResult.Rejected(
                    SimDiagnosticCode.CommandRangeInvalid, validation.Code);

            return OwnerCorrectionParseResult.Ok(
                new OwnerCorrection(authoritativeTick, lastAcceptedSequence, state));
        }
    }
}
