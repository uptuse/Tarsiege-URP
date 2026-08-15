using Tarsiege.Simulation;

namespace Tarsiege.Networking
{
    /// <summary>
    /// Exact NGO connection-approval codec and decision policy. The live v12 payload is
    /// always 34 bytes: little-endian protocol version followed by ContentHash256 A/B/C/D.
    /// This type stays free of NGO types; NetworkSessionController owns the callback wiring.
    /// </summary>
    public static class ConnectionApprovalGate
    {
        public const string ProtocolVersionMismatch = "protocol_version_mismatch";
        public const string ApprovalPayloadMalformed = "approval_payload_malformed";

        public const int VersionOffset = 0;
        public const int HashOffset = 2;
        public const int PayloadBytes = HashOffset + 32;

        public static byte[] BuildLocalPayload(ContentHash256 contentHash) =>
            BuildPayload(SimulationProtocol.Version, contentHash);

        public static byte[] BuildPayload(ushort version, ContentHash256 contentHash)
        {
            var payload = new byte[PayloadBytes];
            payload[VersionOffset] = (byte)(version & 0xFF);
            payload[VersionOffset + 1] = (byte)((version >> 8) & 0xFF);
            WriteULong(payload, HashOffset, contentHash.A);
            WriteULong(payload, HashOffset + 8, contentHash.B);
            WriteULong(payload, HashOffset + 16, contentHash.C);
            WriteULong(payload, HashOffset + 24, contentHash.D);
            return payload;
        }

        public static ApprovalDecision Decide(
            byte[] payload, ContentHash256 localContentHash) =>
            Decide(payload, SimulationProtocol.Version, localContentHash);

        public static ApprovalDecision Decide(
            byte[] payload, ushort localVersion, ContentHash256 localContentHash)
        {
            if (payload == null || payload.Length != PayloadBytes)
                return ApprovalDecision.Reject(ApprovalPayloadMalformed);

            ushort claimedVersion = (ushort)(
                payload[VersionOffset] | (payload[VersionOffset + 1] << 8));
            if (claimedVersion != localVersion)
                return ApprovalDecision.Reject(SimDiagnosticCode.ProtocolVersionMismatch);

            var claimedHash = new ContentHash256(
                ReadULong(payload, HashOffset),
                ReadULong(payload, HashOffset + 8),
                ReadULong(payload, HashOffset + 16),
                ReadULong(payload, HashOffset + 24));
            if (claimedHash.A != localContentHash.A ||
                claimedHash.B != localContentHash.B ||
                claimedHash.C != localContentHash.C ||
                claimedHash.D != localContentHash.D)
                return ApprovalDecision.Reject(SimDiagnosticCode.ContentHashMismatch);

            return ApprovalDecision.Approve();
        }

        static void WriteULong(byte[] payload, int offset, ulong value)
        {
            for (int i = 0; i < 8; i++)
                payload[offset + i] = (byte)(value >> (i * 8));
        }

        static ulong ReadULong(byte[] payload, int offset)
        {
            ulong value = 0UL;
            for (int i = 0; i < 8; i++)
                value |= (ulong)payload[offset + i] << (i * 8);
            return value;
        }
    }

    public readonly struct ApprovalDecision
    {
        public readonly bool Approved;
        public readonly string ReasonCode;
        public readonly SimDiagnosticCode Code;

        ApprovalDecision(bool approved, string reasonCode, SimDiagnosticCode code)
        {
            Approved = approved;
            ReasonCode = reasonCode;
            Code = code;
        }

        public static ApprovalDecision Approve() =>
            new ApprovalDecision(true, string.Empty, SimDiagnosticCode.None);

        public static ApprovalDecision Reject(SimDiagnosticCode code) =>
            new ApprovalDecision(false, SimDiagnosticCodes.ToRegisteredCode(code), code);

        public static ApprovalDecision Reject(string reasonCode) =>
            new ApprovalDecision(false, reasonCode, SimDiagnosticCode.None);
    }
}
