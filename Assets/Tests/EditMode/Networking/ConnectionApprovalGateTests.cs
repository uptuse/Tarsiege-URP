using NUnit.Framework;
using Tarsiege.Networking;
using Tarsiege.Simulation;

namespace Tarsiege.Tests.Networking
{
    /// <summary>
    /// Step 4-minimal: connection approval on PROTOCOL VERSION.
    ///
    /// <para>The property worth pinning is not "matching versions are approved" — it is
    /// that every OTHER path is a NAMED refusal. An approval gate that accepts by default
    /// on anything it cannot parse is a hole shaped exactly like the check it pretends to
    /// be, so the malformed cases carry as much weight here as the mismatch case.</para>
    ///
    /// <para>Content-hash comparison is deliberately absent and its absence is asserted:
    /// the manifest hash is not §C8-complete (collider shape, board item 7; map spawn
    /// seed, item 8; player fields, step 5), and rejecting on it would refuse compatible
    /// clients.</para>
    /// </summary>
    [TestFixture]
    public sealed class ConnectionApprovalGateTests
    {
        [Test]
        public void TheLocalPayloadCarriesTheLiveProtocolVersion()
        {
            byte[] payload = ConnectionApprovalGate.BuildLocalPayload();

            Assert.That(payload.Length, Is.EqualTo(ConnectionApprovalGate.PayloadBytes));
            Assert.That(
                (ushort)(payload[0] | (payload[1] << 8)),
                Is.EqualTo(SimulationProtocol.Version),
                "the payload must claim the version this build actually speaks");
        }

        [Test]
        public void AMatchingVersionIsApprovedAndCarriesNoReasonCode()
        {
            ApprovalDecision decision =
                ConnectionApprovalGate.Decide(ConnectionApprovalGate.BuildLocalPayload());

            Assert.That(decision.Approved, Is.True);
            Assert.That(decision.ReasonCode, Is.Empty);
        }

        [Test]
        public void ADifferingVersionIsRejectedWithTheRegisteredCode()
        {
            ApprovalDecision older = ConnectionApprovalGate.Decide(
                ConnectionApprovalGate.BuildPayload(3), 4);
            ApprovalDecision newer = ConnectionApprovalGate.Decide(
                ConnectionApprovalGate.BuildPayload(5), 4);

            Assert.That(older.Approved, Is.False);
            Assert.That(newer.Approved, Is.False);
            Assert.That(older.ReasonCode, Is.EqualTo("protocol_version_mismatch"));
            Assert.That(newer.ReasonCode, Is.EqualTo("protocol_version_mismatch"));
            Assert.That(
                ConnectionApprovalGate.ProtocolVersionMismatch,
                Is.EqualTo("protocol_version_mismatch"),
                "the constant must equal the row in reason-codes.tsv verbatim");
        }

        [Test]
        public void AnAbsentOrMisSizedPayloadFailsClosedWithItsOwnCode()
        {
            var cases = new[]
            {
                null,
                new byte[0],
                new byte[] { 4 },
                new byte[] { 4, 0, 0 }
            };

            foreach (byte[] payload in cases)
            {
                ApprovalDecision decision = ConnectionApprovalGate.Decide(payload, 4);
                Assert.That(decision.Approved, Is.False,
                    "an unreadable payload must never be approved by default");
                Assert.That(decision.ReasonCode,
                    Is.EqualTo("approval_payload_malformed"),
                    "a malformed payload is its own operator problem, not a version war");
            }
        }

        [Test]
        public void TheHashSeamIsReservedButNotYetCompared()
        {
            // The version lives at offset 0 and stays there; the hash will be APPENDED.
            Assert.That(ConnectionApprovalGate.VersionOffset, Is.Zero);
            Assert.That(ConnectionApprovalGate.HashOffset,
                Is.EqualTo(ConnectionApprovalGate.PayloadBytes),
                "the hash goes after the version, so adding it extends the payload " +
                "instead of reshaping it");

            // Today a hash-carrying payload is refused for its LENGTH, not its content —
            // which is the honest answer while the hash is not §C8-complete.
            var withHash = new byte[ConnectionApprovalGate.HashOffset + 32];
            byte[] version = ConnectionApprovalGate.BuildLocalPayload();
            withHash[0] = version[0];
            withHash[1] = version[1];

            ApprovalDecision decision = ConnectionApprovalGate.Decide(withHash);
            Assert.That(decision.Approved, Is.False);
            Assert.That(decision.ReasonCode,
                Is.EqualTo("approval_payload_malformed"),
                "until the hash lands, a longer payload is not silently tolerated");
        }

        [Test]
        public void ARejectionCannotBeConstructedWithoutACode()
        {
            // The type has no public constructor: a rejection always arrives through
            // Reject(code), so "refused with an inline explanation nobody can aggregate"
            // is unrepresentable rather than merely discouraged.
            Assert.That(ApprovalDecision.Approve().ReasonCode, Is.Empty);
            Assert.That(ApprovalDecision.Reject("x").Approved, Is.False);
            Assert.That(
                typeof(ApprovalDecision).GetConstructors().Length, Is.Zero,
                "ApprovalDecision must expose no public constructor");
        }
    }
}
