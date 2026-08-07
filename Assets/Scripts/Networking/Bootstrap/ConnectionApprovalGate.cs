using Tarsiege.Simulation;

namespace Tarsiege.Networking
{
    /// <summary>
    /// The decision half of NGO connection approval, kept free of NGO types so it is
    /// testable without a live session — the wiring half lives in
    /// <see cref="NetworkSessionController"/>.
    ///
    /// <para><b>Scope: PROTOCOL VERSION ONLY (step 4-minimal).</b> §C8's approval check
    /// is version AND content hash; only the version half is implemented here, because
    /// the manifest hash is not yet §C8-complete — collider shape is excluded (board
    /// acceptance item 7) and the map spawn seed question is open (item 8), and step 5's
    /// player-field audit has not landed. Rejecting a peer on an incomplete hash would
    /// refuse compatible clients, which is worse than not checking it yet.</para>
    ///
    /// <para><b>The seam for the hash is the payload layout itself.</b> The version
    /// occupies bytes 0..1 and will keep occupying bytes 0..1: when the hash lands it is
    /// APPENDED at offset <see cref="HashOffset"/> and <see cref="PayloadBytes"/> grows to
    /// 34. Nothing about the existing field moves, so adding the hash is an extension, not
    /// a reshape. The length is checked exactly rather than loosely on purpose — a peer
    /// whose payload length differs necessarily disagrees about the protocol, and any
    /// change to this payload is itself a protocol change that spends a version, so
    /// "accept a longer payload and ignore the tail" would be forgiving exactly where the
    /// contract is strict.</para>
    /// </summary>
    public static class ConnectionApprovalGate
    {
        /// <summary>
        /// §C13 code, registered in Tools/boundary/a2/reason-codes.tsv. Kept as a named
        /// constant, but no longer the SOURCE of the string a refusal carries: the refusal
        /// names <see cref="SimDiagnosticCode.ProtocolVersionMismatch"/> and the string is
        /// derived from the registry map, so this constant is now an assertion target rather
        /// than a second place the spelling lives.
        /// </summary>
        public const string ProtocolVersionMismatch = "protocol_version_mismatch";

        /// <summary>
        /// §C13 code, registered in Tools/boundary/a2/reason-codes.tsv. This one has NO
        /// <see cref="SimDiagnosticCode"/> member: D-0's enum is exactly the list its bundle
        /// was licensed to add, and inventing an extra member is a protocol act. The refusal
        /// therefore still carries the registered string with
        /// <see cref="SimDiagnosticCode.None"/> as its code, which is the honest
        /// representation of "registered reason, no typed diagnostic yet" — and the bundle
        /// that needs the typed form appends the member and spends its own version.
        /// </summary>
        public const string ApprovalPayloadMalformed = "approval_payload_malformed";

        /// <summary>Little-endian <c>ushort</c> at offset 0. Never moves.</summary>
        public const int VersionOffset = 0;

        /// <summary>Where the §C8 content hash goes when it is complete. Not read today.</summary>
        public const int HashOffset = 2;

        /// <summary>Exact size of the approval payload at this protocol version.</summary>
        public const int PayloadBytes = 2;

        /// <summary>What this peer sends. Server and client build it identically.</summary>
        public static byte[] BuildLocalPayload() => BuildPayload(SimulationProtocol.Version);

        /// <summary>Test seam: build a payload claiming an arbitrary version.</summary>
        public static byte[] BuildPayload(ushort version)
        {
            var payload = new byte[PayloadBytes];
            payload[VersionOffset] = (byte)(version & 0xFF);
            payload[VersionOffset + 1] = (byte)((version >> 8) & 0xFF);
            return payload;
        }

        /// <summary>
        /// The whole decision. Fails closed on every gap: a null, short, long or
        /// otherwise unreadable payload is REJECTED with its own code rather than being
        /// treated as "probably fine" — an approval path that accepts by default is a
        /// hole shaped exactly like the check it is pretending to be.
        /// </summary>
        public static ApprovalDecision Decide(byte[] payload) =>
            Decide(payload, SimulationProtocol.Version);

        /// <summary>Test seam: decide against an explicit local version.</summary>
        public static ApprovalDecision Decide(byte[] payload, ushort localVersion)
        {
            if (payload == null || payload.Length != PayloadBytes)
                return ApprovalDecision.Reject(ApprovalPayloadMalformed);

            ushort claimed = (ushort)(
                payload[VersionOffset] | (payload[VersionOffset + 1] << 8));
            if (claimed != localVersion)
                return ApprovalDecision.Reject(SimDiagnosticCode.ProtocolVersionMismatch);

            // NEXT: once the manifest hash is §C8-complete, compare bytes
            // HashOffset..HashOffset+31 here, rejecting with content_hash_mismatch (already
            // registered, deliberately still `planned`). Do not add it before the hash
            // covers collider shape and the map spawn seed question is settled.
            return ApprovalDecision.Approve();
        }
    }

    /// <summary>
    /// An approval outcome. A rejection always carries a registered §C13 reason code —
    /// there is no constructor that produces a rejection without one, so "rejected with
    /// an inline explanation nobody can aggregate" is not a state this type can reach.
    /// </summary>
    public readonly struct ApprovalDecision
    {
        public readonly bool Approved;
        public readonly string ReasonCode;

        /// <summary>
        /// The typed diagnostic behind <see cref="ReasonCode"/>, or
        /// <see cref="SimDiagnosticCode.None"/> when the registered code has no
        /// <see cref="SimDiagnosticCode"/> member yet. Never <c>None</c> on a rejection whose
        /// code IS typed — the string is derived from the code in that case, so a decision
        /// cannot carry a reason and a diagnostic that disagree.
        /// </summary>
        public readonly SimDiagnosticCode Code;

        ApprovalDecision(bool approved, string reasonCode, SimDiagnosticCode code)
        {
            Approved = approved;
            ReasonCode = reasonCode;
            Code = code;
        }

        public static ApprovalDecision Approve() =>
            new ApprovalDecision(true, string.Empty, SimDiagnosticCode.None);

        /// <summary>Refuse with a typed code; the wire string comes from the registry map.</summary>
        public static ApprovalDecision Reject(SimDiagnosticCode code) =>
            new ApprovalDecision(false, SimDiagnosticCodes.ToRegisteredCode(code), code);

        /// <summary>
        /// Refuse with a registered string that has no typed member yet. Kept, rather than
        /// forced through the enum, because forcing it would mean adding an unlicensed enum
        /// member — a protocol atom — to avoid an awkward-looking signature.
        /// </summary>
        public static ApprovalDecision Reject(string reasonCode) =>
            new ApprovalDecision(false, reasonCode, SimDiagnosticCode.None);
    }
}
