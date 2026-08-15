using System;
using System.Linq;
using NUnit.Framework;
using Tarsiege.Networking.Identity;

namespace Tarsiege.Tests.Networking
{
    public sealed class IdentityApprovalTests
    {
        sealed class Validator : IIdentityTokenValidator
        {
            public int Calls;
            public IdentityTokenDecision Decision =
                IdentityTokenDecision.Approve("acct:one");

            public IdentityTokenDecision Validate(string token)
            {
                Calls++;
                return Decision;
            }
        }

        sealed class Standing : IIdentityStanding
        {
            public int Calls;
            public bool Banned;

            public bool IsBanned(string verifiedSubject)
            {
                Calls++;
                return Banned;
            }
        }

        [Test]
        public void SlotsFollowArrivalOrderNotSubjectValue()
        {
            var first = new MatchSlotTable("match.1", 4);
            var second = new MatchSlotTable("match.1", 4);
            Assert.That(first.TryAdmit("zeta", out MatchSlot a0, out _), Is.True);
            Assert.That(first.TryAdmit("alpha", out MatchSlot a1, out _), Is.True);
            Assert.That(second.TryAdmit("alpha", out MatchSlot b0, out _), Is.True);
            Assert.That(second.TryAdmit("zeta", out MatchSlot b1, out _), Is.True);
            Assert.That(a0.Index, Is.EqualTo(b0.Index));
            Assert.That(a1.Index, Is.EqualTo(b1.Index));
            Assert.That(a0.Wire, Is.EqualTo("slot.match.1.0"));
        }

        [Test]
        public void ReconnectResumesReservedSlot()
        {
            long now = 10;
            var table = new MatchSlotTable("m", 2, () => now, 100);
            Assert.That(table.TryAdmit("acct", out MatchSlot first, out _), Is.True);
            table.Release(first);
            now = 99;
            Assert.That(table.TryAdmit("acct", out MatchSlot resumed, out _), Is.True);
            Assert.That(resumed, Is.EqualTo(first));
            Assert.That(table.Count, Is.EqualTo(1));
        }

        [Test]
        public void ExpiredReservationFreesCapacity()
        {
            long now = 10;
            var table = new MatchSlotTable("m", 1, () => now, 100);
            table.TryAdmit("old", out MatchSlot slot, out _);
            table.Release(slot);
            now = 110;
            Assert.That(table.ExpireReservations(), Is.EqualTo(1));
            Assert.That(table.TryAdmit("new", out MatchSlot replacement, out _), Is.True);
            Assert.That(replacement.Index, Is.Zero);
        }

        [Test]
        public void CloseScrubsAndRejectsFurtherAdmission()
        {
            var table = new MatchSlotTable("m", 1);
            table.TryAdmit("account-secret", out _, out _);
            table.Close();
            Assert.That(table.Count, Is.Zero);
            Assert.That(table.Closed, Is.True);
            var error = Assert.Throws<InvalidOperationException>(
                () => table.TryAdmit("again", out _, out _));
            Assert.That(error.Message, Does.Contain(IdentityApprovalReasons.SlotTableClosed));
        }

        [Test]
        public void ProtocolMismatchDoesNotValidateOrAllocate()
        {
            var validator = new Validator();
            var table = new MatchSlotTable("m", 2);
            var evaluator = new IdentityApprovalEvaluator(
                10, validator, null, table, () => 1);
            IdentityApprovalDecision result =
                evaluator.Evaluate(new IdentityApprovalRequest(9, "token"));
            Assert.That(result.Approved, Is.False);
            Assert.That(result.ClientReason,
                Is.EqualTo(IdentityApprovalReasons.RejectProtocolMismatch));
            Assert.That(validator.Calls, Is.Zero);
            Assert.That(table.Count, Is.Zero);
        }

        [Test]
        public void TokenFailureDoesNotCheckStandingOrAllocate()
        {
            var validator = new Validator
            {
                Decision = IdentityTokenDecision.Reject("IDENTITY_TOKEN_TAG_INVALID")
            };
            var standing = new Standing();
            var table = new MatchSlotTable("m", 2);
            var evaluator = new IdentityApprovalEvaluator(
                10, validator, standing, table, () => 1);
            IdentityApprovalDecision result =
                evaluator.Evaluate(new IdentityApprovalRequest(10, "forged"));
            Assert.That(result.Approved, Is.False);
            Assert.That(result.ClientReason,
                Is.EqualTo(IdentityApprovalReasons.RejectUnauthorized));
            Assert.That(standing.Calls, Is.Zero);
            Assert.That(table.Count, Is.Zero);
        }

        [Test]
        public void BanCheckRunsAfterVerificationAndBeforeAllocation()
        {
            var validator = new Validator();
            var standing = new Standing { Banned = true };
            var table = new MatchSlotTable("m", 2);
            var evaluator = new IdentityApprovalEvaluator(
                10, validator, standing, table, () => 1);
            IdentityApprovalDecision result =
                evaluator.Evaluate(new IdentityApprovalRequest(10, "valid"));
            Assert.That(result.Approved, Is.False);
            Assert.That(result.AuditReason,
                Is.EqualTo(IdentityApprovalReasons.AccountBanned));
            Assert.That(result.ClientReason,
                Is.EqualTo(IdentityApprovalReasons.RejectUnauthorized));
            Assert.That(result.AuthoritySubject, Is.EqualTo("acct:one"));
            Assert.That(table.Count, Is.Zero);
        }

        [Test]
        public void ApprovalProducesOnlyOpaqueSimulationTicket()
        {
            var table = new MatchSlotTable("match.42", 2);
            var evaluator = new IdentityApprovalEvaluator(
                10, new Validator(), new Standing(), table, () => 1700000000000);
            IdentityApprovalDecision result =
                evaluator.Evaluate(new IdentityApprovalRequest(10, "valid"));
            Assert.That(result.Approved, Is.True);
            Assert.That(result.Ticket.Slot, Is.EqualTo("slot.match.42.0"));
            Assert.That(result.Ticket.MatchId, Is.EqualTo("match.42"));
            Assert.That(result.Ticket.AdmittedAtMs, Is.EqualTo(1700000000000));
            CollectionAssert.AreEquivalent(
                new[] { "Slot", "MatchId", "AdmittedAtMs" },
                typeof(SimulationJoinTicket).GetProperties().Select(p => p.Name));
            Assert.That(typeof(SimulationJoinTicket).GetProperties()
                .Any(p => p.Name.IndexOf("account", StringComparison.OrdinalIgnoreCase) >= 0 ||
                          p.Name.IndexOf("subject", StringComparison.OrdinalIgnoreCase) >= 0 ||
                          p.Name.IndexOf("token", StringComparison.OrdinalIgnoreCase) >= 0),
                Is.False);
        }

        [Test]
        public void CapacityFailureIsCoarseAndSideEffectFree()
        {
            var table = new MatchSlotTable("m", 1);
            var first = new IdentityApprovalEvaluator(
                10, new Validator(), null, table, () => 1);
            Assert.That(first.Evaluate(
                new IdentityApprovalRequest(10, "one")).Approved, Is.True);
            var secondValidator = new Validator
            {
                Decision = IdentityTokenDecision.Approve("acct:two")
            };
            var second = new IdentityApprovalEvaluator(
                10, secondValidator, null, table, () => 2);
            IdentityApprovalDecision result =
                second.Evaluate(new IdentityApprovalRequest(10, "two"));
            Assert.That(result.Approved, Is.False);
            Assert.That(result.ClientReason,
                Is.EqualTo(IdentityApprovalReasons.RejectServerFull));
            Assert.That(table.Count, Is.EqualTo(1));
        }

        [TestCase("IDENTITY_TOKEN_TAG_INVALID")]
        [TestCase("IDENTITY_TOKEN_REVOKED")]
        [TestCase("IDENTITY_ACCOUNT_BANNED")]
        public void SensitiveFailuresCollapseToOneClientReason(string auditReason)
        {
            Assert.That(IdentityApprovalReasons.ToClient(auditReason),
                Is.EqualTo(IdentityApprovalReasons.RejectUnauthorized));
        }

        [Test]
        public void ExpiredTokenAloneRequestsReauthentication()
        {
            Assert.That(IdentityApprovalReasons.ToClient("IDENTITY_TOKEN_EXPIRED"),
                Is.EqualTo(IdentityApprovalReasons.RejectReauthenticate));
        }
    }
}
