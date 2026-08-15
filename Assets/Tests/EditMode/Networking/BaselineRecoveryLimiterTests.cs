using System.Collections.Generic;
using NUnit.Framework;
using Tarsiege.Networking;
using Tarsiege.Simulation;

namespace Tarsiege.Tests.Networking
{
    public sealed class BaselineRecoveryLimiterTests
    {
        sealed class Authority : IBaselineRecoveryAuthority
        {
            readonly Dictionary<string, uint> _observed = new Dictionary<string, uint>();

            public void Observe(ulong clientId, EntityId entityId, uint generation) =>
                _observed[Key(clientId, entityId)] = generation;

            public bool TryGetObservedGeneration(
                ulong clientId,
                EntityId entityId,
                out uint generation) =>
                _observed.TryGetValue(Key(clientId, entityId), out generation);

            static string Key(ulong clientId, EntityId entityId) =>
                clientId + ":" + entityId.Value;
        }

        static readonly EntityId First = new EntityId(101);
        static readonly EntityId Second = new EntityId(102);
        static readonly EntityId Third = new EntityId(103);

        [Test]
        public void RecoveryRequests_AreRateLimitedAndCoalesced_WithACode()
        {
            var authority = new Authority();
            authority.Observe(7, First, 1);
            authority.Observe(7, Second, 1);
            authority.Observe(7, Third, 1);
            var limiter = new BaselineRecoveryLimiter(2, authority);

            BaselineRecoveryResult first = limiter.TryAdmit(7, First, 1, 500);
            BaselineRecoveryResult duplicate = limiter.TryAdmit(7, First, 1, 501);
            BaselineRecoveryResult second = limiter.TryAdmit(7, Second, 1, 502);
            BaselineRecoveryResult third = limiter.TryAdmit(7, Third, 1, 503);

            Assert.That(first.Accepted, Is.True);
            Assert.That(first.ShouldSendFull, Is.True);
            Assert.That(duplicate.Accepted, Is.True);
            Assert.That(duplicate.Coalesced, Is.True);
            Assert.That(duplicate.ShouldSendFull, Is.False);
            Assert.That(second.ShouldSendFull, Is.True);
            Assert.That(third.Accepted, Is.False);
            Assert.That(third.ShouldSendFull, Is.False);
            Assert.That(third.Code, Is.EqualTo(SimDiagnosticCode.BaselineRecoveryRateExceeded));
        }

        [Test]
        public void NewWindowResetsBudget_AtExactlyTheInjectedTickCount()
        {
            var authority = new Authority();
            authority.Observe(7, First, 1);
            authority.Observe(7, Second, 1);
            var limiter = new BaselineRecoveryLimiter(
                1, authority, maxRequestsPerWindow: 1, windowTicks: 5);

            Assert.That(limiter.TryAdmit(7, First, 1, 100).ShouldSendFull, Is.True);
            Assert.That(limiter.TryAdmit(7, Second, 1, 104).Code,
                Is.EqualTo(SimDiagnosticCode.BaselineRecoveryRateExceeded));
            Assert.That(limiter.TryAdmit(7, Second, 1, 105).ShouldSendFull, Is.True);
        }

        [Test]
        public void UnknownNonObserverAndGenerationMismatch_AreInvalidAndConsumeNoBudget()
        {
            var authority = new Authority();
            authority.Observe(7, First, 4);
            var limiter = new BaselineRecoveryLimiter(
                1, authority, maxRequestsPerWindow: 1, windowTicks: 120);

            Assert.That(limiter.TryAdmit(8, First, 4, 10).Code,
                Is.EqualTo(SimDiagnosticCode.BaselineInvalid));
            Assert.That(limiter.TryAdmit(7, Second, 4, 10).Code,
                Is.EqualTo(SimDiagnosticCode.BaselineInvalid));
            Assert.That(limiter.TryAdmit(7, First, 3, 10).Code,
                Is.EqualTo(SimDiagnosticCode.BaselineInvalid));
            Assert.That(limiter.TryAdmit(7, First, 4, 10).ShouldSendFull, Is.True,
                "invalid requests must not allocate a client slot or spend its window budget");
        }

        [Test]
        public void ClientSlotsAreFixed_AndExhaustionHasRateExceededCode()
        {
            var authority = new Authority();
            authority.Observe(7, First, 1);
            authority.Observe(8, First, 1);
            var limiter = new BaselineRecoveryLimiter(1, authority);

            Assert.That(limiter.TryAdmit(7, First, 1, 1).ShouldSendFull, Is.True);
            BaselineRecoveryResult full = limiter.TryAdmit(8, First, 1, 1);
            Assert.That(full.Accepted, Is.False);
            Assert.That(full.Code, Is.EqualTo(SimDiagnosticCode.BaselineRecoveryRateExceeded));
        }

        [Test]
        public void TickWindowIsWrapSafe_AndBackwardOrAmbiguousTimeCannotMutateIt()
        {
            var authority = new Authority();
            authority.Observe(7, First, 1);
            authority.Observe(7, Second, 1);
            var limiter = new BaselineRecoveryLimiter(
                1, authority, maxRequestsPerWindow: 1, windowTicks: 120);

            uint start = uint.MaxValue - 10;
            Assert.That(limiter.TryAdmit(7, First, 1, start).ShouldSendFull, Is.True);
            Assert.That(limiter.TryAdmit(7, Second, 1, start - 1).Code,
                Is.EqualTo(SimDiagnosticCode.BaselineInvalid));
            Assert.That(limiter.TryAdmit(7, Second, 1, start + 0x80000000u).Code,
                Is.EqualTo(SimDiagnosticCode.BaselineInvalid));
            Assert.That(limiter.TryAdmit(7, Second, 1, 109).ShouldSendFull, Is.True,
                "uint.MaxValue-10 plus 120 ticks wraps to 109");
        }
    }
}
