using NUnit.Framework;
using Tarsiege.Networking;
using Tarsiege.Simulation;

namespace Tarsiege.Tests.Networking
{
    [TestFixture]
    public sealed class ConnectionApprovalGateTests
    {
        static readonly ContentHash256 LocalHash = new ContentHash256(1UL, 2UL, 3UL, 4UL);

        [Test]
        public void LocalPayloadIsTheExactLiveVersionAndHashContract()
        {
            byte[] payload = ConnectionApprovalGate.BuildLocalPayload(LocalHash);

            Assert.That(payload.Length, Is.EqualTo(34));
            Assert.That(ConnectionApprovalGate.PayloadBytes, Is.EqualTo(34));
            Assert.That((ushort)(payload[0] | (payload[1] << 8)),
                Is.EqualTo(SimulationProtocol.Version));
            Assert.That(ConnectionApprovalGate.Decide(payload, LocalHash).Approved, Is.True);
        }

        [Test]
        public void ExactSentinelPinsLittleEndianVersionAndAllFourHashWords()
        {
            var hash = new ContentHash256(
                0x0807060504030201UL, 0x100f0e0d0c0b0a09UL,
                0x1817161514131211UL, 0x201f1e1d1c1b1a19UL);
            byte[] payload = ConnectionApprovalGate.BuildPayload(0x1234, hash);

            Assert.That(payload.Length, Is.EqualTo(34));
            Assert.That(payload[0], Is.EqualTo(0x34));
            Assert.That(payload[1], Is.EqualTo(0x12));
            for (int i = 0; i < 32; i++)
                Assert.That(payload[ConnectionApprovalGate.HashOffset + i],
                    Is.EqualTo((byte)(i + 1)), "hash byte " + i);
        }

        [Test]
        public void EveryWrongLengthFailsClosedAsMalformed()
        {
            byte[][] cases = { null, new byte[0], new byte[2], new byte[33], new byte[35] };
            for (int i = 0; i < cases.Length; i++)
            {
                ApprovalDecision decision = ConnectionApprovalGate.Decide(cases[i], LocalHash);
                Assert.That(decision.Approved, Is.False);
                Assert.That(decision.ReasonCode,
                    Is.EqualTo(ConnectionApprovalGate.ApprovalPayloadMalformed));
            }
        }

        [Test]
        public void VersionMismatchPrecedesContentMismatch()
        {
            ApprovalDecision decision = ConnectionApprovalGate.Decide(
                ConnectionApprovalGate.BuildPayload(10, new ContentHash256(5, 6, 7, 8)),
                11, LocalHash);

            Assert.That(decision.Approved, Is.False);
            Assert.That(decision.Code, Is.EqualTo(SimDiagnosticCode.ProtocolVersionMismatch));
            Assert.That(decision.ReasonCode,
                Is.EqualTo(ConnectionApprovalGate.ProtocolVersionMismatch));
        }

        [Test]
        public void EveryHashWordParticipatesInApproval()
        {
            var mismatches = new[]
            {
                new ContentHash256(9, 2, 3, 4),
                new ContentHash256(1, 9, 3, 4),
                new ContentHash256(1, 2, 9, 4),
                new ContentHash256(1, 2, 3, 9),
            };
            foreach (ContentHash256 claimed in mismatches)
            {
                ApprovalDecision decision = ConnectionApprovalGate.Decide(
                    ConnectionApprovalGate.BuildPayload(12, claimed), 12, LocalHash);
                Assert.That(decision.Approved, Is.False);
                Assert.That(decision.Code, Is.EqualTo(SimDiagnosticCode.ContentHashMismatch));
                Assert.That(decision.ReasonCode, Is.EqualTo("content_hash_mismatch"));
            }
        }

        [Test]
        public void VersionOnlyShapeCannotEnterTheLiveOverload()
        {
            byte[] legacy = { 12, 0 };
            Assert.That(ConnectionApprovalGate.Decide(legacy, LocalHash).Approved, Is.False);
            Assert.That(ConnectionApprovalGate.Decide(legacy, LocalHash).ReasonCode,
                Is.EqualTo(ConnectionApprovalGate.ApprovalPayloadMalformed));
        }

        [Test]
        public void RejectionCannotBeConstructedWithoutARegisteredReason()
        {
            ApprovalDecision decision =
                ApprovalDecision.Reject(SimDiagnosticCode.ContentHashMismatch);
            Assert.That(decision.Approved, Is.False);
            Assert.That(decision.ReasonCode, Is.EqualTo("content_hash_mismatch"));
            Assert.That(decision.Code, Is.EqualTo(SimDiagnosticCode.ContentHashMismatch));
            Assert.That(typeof(ApprovalDecision).GetConstructors().Length, Is.Zero);
        }
    }
}
