using NUnit.Framework;
using Tarsiege.Networking;
using Tarsiege.Simulation;

namespace Tarsiege.Tests.Networking
{
    [TestFixture]
    public sealed class LateJoinAdmissionTests
    {
        [Test]
        public void ClientIsInactiveUntilAllThreeAcknowledgements()
        {
            var admission = new LateJoinAdmission(4, 20UL);
            admission.Begin(7UL, Tick(100));

            Assert.That(admission.IsActivatable(7UL), Is.False);
            admission.Acknowledge(7UL, LateJoinAcknowledgement.SceneReady, Tick(101));
            Assert.That(admission.IsActivatable(7UL), Is.False);
            admission.Acknowledge(7UL, LateJoinAcknowledgement.ContentCompatible, Tick(102));
            Assert.That(admission.IsActivatable(7UL), Is.False);

            LateJoinAdmissionDecision ready = admission.Acknowledge(
                7UL, LateJoinAcknowledgement.BaselineApplied, Tick(103));

            Assert.That(ready.IsActivatable, Is.True);
            Assert.That(ready.Activated, Is.False,
                "readiness must not perform the activation side effect");
            Assert.That(admission.BlockingReason(7UL), Is.EqualTo(SimDiagnosticCode.None));
        }

        [TestCase(
            LateJoinAcknowledgement.ContentCompatible | LateJoinAcknowledgement.BaselineApplied,
            LateJoinAcknowledgement.SceneReady)]
        [TestCase(
            LateJoinAcknowledgement.SceneReady | LateJoinAcknowledgement.BaselineApplied,
            LateJoinAcknowledgement.ContentCompatible)]
        [TestCase(
            LateJoinAcknowledgement.SceneReady | LateJoinAcknowledgement.ContentCompatible,
            LateJoinAcknowledgement.BaselineApplied)]
        public void EachMissingAcknowledgement_ReportsLateJoinNotReadyWithItsFlag(
            LateJoinAcknowledgement present,
            LateJoinAcknowledgement missing)
        {
            var admission = new LateJoinAdmission(1, 20UL);
            admission.Begin(9UL, Tick(10));
            LateJoinAdmissionDecision decision =
                admission.Acknowledge(9UL, present, Tick(11));

            Assert.That(decision.IsActivatable, Is.False);
            Assert.That(decision.Code, Is.EqualTo(SimDiagnosticCode.LateJoinNotReady));
            Assert.That(decision.Missing, Is.EqualTo(missing));
            Assert.That(admission.BlockingReason(9UL),
                Is.EqualTo(SimDiagnosticCode.LateJoinNotReady));
        }

        [Test]
        public void AcknowledgementTimeout_DisconnectsWithACode()
        {
            var admission = new LateJoinAdmission(2, 5UL);
            admission.Begin(11UL, Tick(30));
            admission.Acknowledge(
                11UL, LateJoinAcknowledgement.SceneReady, Tick(34));

            LateJoinAdmissionDecision before = admission.Evaluate(11UL, Tick(34));
            LateJoinAdmissionDecision atDeadline = admission.Evaluate(11UL, Tick(35));
            LateJoinAdmissionDecision repeated = admission.Evaluate(11UL, Tick(100));

            Assert.That(before.ShouldDisconnect, Is.False);
            Assert.That(atDeadline.ShouldDisconnect, Is.True);
            Assert.That(atDeadline.Code, Is.EqualTo(SimDiagnosticCode.LateJoinNotReady));
            Assert.That(atDeadline.Missing,
                Is.EqualTo(
                    LateJoinAcknowledgement.ContentCompatible |
                    LateJoinAcknowledgement.BaselineApplied));
            Assert.That(repeated.ShouldDisconnect, Is.True,
                "timeout is latched so a delayed duplicate acknowledgement cannot revive the join");
        }

        [Test]
        public void ActivationIsIdempotent()
        {
            var admission = new LateJoinAdmission(1, 10UL);
            admission.Begin(13UL, Tick(1));
            admission.Acknowledge(13UL, LateJoinAcknowledgement.All, Tick(2));

            LateJoinAdmissionDecision first = admission.Activate(13UL, Tick(2));
            LateJoinAdmissionDecision duplicate = admission.Activate(13UL, Tick(9));

            Assert.That(first.Activated, Is.True);
            Assert.That(duplicate.Activated, Is.True);
            Assert.That(first.Code, Is.EqualTo(SimDiagnosticCode.None));
            Assert.That(duplicate.Code, Is.EqualTo(SimDiagnosticCode.None));
            Assert.That(admission.Count, Is.EqualTo(1));
        }

        [Test]
        public void DuplicateAcknowledgementsAndBeginDoNotResetStateOrDeadline()
        {
            var admission = new LateJoinAdmission(1, 5UL);
            admission.Begin(17UL, Tick(40));
            admission.Acknowledge(
                17UL, LateJoinAcknowledgement.SceneReady, Tick(41));
            admission.Acknowledge(
                17UL, LateJoinAcknowledgement.SceneReady, Tick(42));
            admission.Begin(17UL, Tick(43));

            Assert.That(admission.MissingAcknowledgements(17UL),
                Is.EqualTo(
                    LateJoinAcknowledgement.ContentCompatible |
                    LateJoinAcknowledgement.BaselineApplied));
            Assert.That(admission.Evaluate(17UL, Tick(45)).ShouldDisconnect, Is.True,
                "duplicate begin must not extend the original timeout");
            Assert.That(admission.Count, Is.EqualTo(1));
        }

        [Test]
        public void FixedCapacityRefusesOverflowAndReleasedSlotsAreReusable()
        {
            var admission = new LateJoinAdmission(2, 10UL);
            Assert.That(admission.Begin(1UL, Tick(0)).KnownClient, Is.True);
            Assert.That(admission.Begin(2UL, Tick(0)).KnownClient, Is.True);

            LateJoinAdmissionDecision overflow = admission.Begin(3UL, Tick(0));
            Assert.That(overflow.KnownClient, Is.False);
            Assert.That(overflow.Code, Is.EqualTo(SimDiagnosticCode.LateJoinNotReady));
            Assert.That(overflow.CapacityExhausted, Is.True);
            Assert.That(overflow.ShouldDisconnect, Is.True,
                "a client that can never be admitted must be refused, not parked");
            Assert.That(admission.Count, Is.EqualTo(2));

            Assert.That(admission.Remove(1UL), Is.True);
            Assert.That(admission.Remove(1UL), Is.False);
            Assert.That(admission.Begin(3UL, Tick(1)).KnownClient, Is.True);
            Assert.That(admission.Count, Is.EqualTo(2));
        }

        /// <summary>
        /// THE >64 STALL, PINNED. Before this, an unadmitted client's Evaluate was the
        /// same value as "handshake not begun yet": a hold with no deadline, because the
        /// 10-second timeout lives on a slot that was never allocated. The controller
        /// therefore held such a client connected, bodiless and silent forever. The two
        /// cases must now be distinguishable, and only the unadmittable one refuses.
        /// </summary>
        [Test]
        public void UnknownClientEvaluatesAsAHoldWithRoomAndARefusalWhenFull()
        {
            var admission = new LateJoinAdmission(1, 10UL);

            LateJoinAdmissionDecision notBegun = admission.Evaluate(99UL, Tick(0));
            Assert.That(notBegun.ShouldDisconnect, Is.False);
            Assert.That(notBegun.CapacityExhausted, Is.False);

            Assert.That(admission.Begin(1UL, Tick(0)).KnownClient, Is.True);

            LateJoinAdmissionDecision unadmittable = admission.Evaluate(99UL, Tick(0));
            Assert.That(unadmittable.KnownClient, Is.False);
            Assert.That(unadmittable.CapacityExhausted, Is.True);
            Assert.That(unadmittable.ShouldDisconnect, Is.True);
            Assert.That(unadmittable.Code,
                Is.EqualTo(SimDiagnosticCode.LateJoinNotReady),
                "the refusal reuses the registered reason code; the protocol is frozen");

            // The refusal must not be permanent state: freeing a slot restores the
            // ordinary hold, so a disconnecting player still makes room for the next.
            Assert.That(admission.Remove(1UL), Is.True);
            Assert.That(admission.Evaluate(99UL, Tick(0)).CapacityExhausted, Is.False);
        }

        [Test]
        public void CapacityRefusalDoesNotDisturbAdmittedClients()
        {
            var admission = new LateJoinAdmission(1, 10UL);
            admission.Begin(5UL, Tick(0));
            admission.Acknowledge(5UL, LateJoinAcknowledgement.SceneReady, Tick(1));
            admission.Acknowledge(5UL, LateJoinAcknowledgement.ContentCompatible, Tick(1));
            admission.Acknowledge(5UL, LateJoinAcknowledgement.BaselineApplied, Tick(1));

            Assert.That(admission.Evaluate(6UL, Tick(1)).CapacityExhausted, Is.True);

            LateJoinAdmissionDecision admitted = admission.Evaluate(5UL, Tick(1));
            Assert.That(admitted.IsActivatable, Is.True);
            Assert.That(admitted.ShouldDisconnect, Is.False);
            Assert.That(admitted.CapacityExhausted, Is.False);
        }

        [Test]
        public void ExecutionMapApiRequiresAllFlagsAndIsIdempotent()
        {
            var admission = new LateJoinAdmission(1, 10UL);

            admission.Acknowledge(21UL, LateJoinAcknowledgement.SceneReady);
            admission.Acknowledge(21UL, LateJoinAcknowledgement.SceneReady);
            Assert.That(admission.IsActivatable(21UL), Is.False);
            Assert.That(admission.BlockingReason(21UL),
                Is.EqualTo(SimDiagnosticCode.LateJoinNotReady));

            admission.Acknowledge(
                21UL,
                LateJoinAcknowledgement.ContentCompatible |
                LateJoinAcknowledgement.BaselineApplied);
            Assert.That(admission.IsActivatable(21UL), Is.True);
            Assert.That(admission.BlockingReason(21UL), Is.EqualTo(SimDiagnosticCode.None));
        }

        [Test]
        public void InvalidAcknowledgementBitsFailClosed()
        {
            var admission = new LateJoinAdmission();

            Assert.Throws<System.ArgumentOutOfRangeException>(() =>
                admission.Acknowledge(1UL, LateJoinAcknowledgement.None, Tick(0)));
            Assert.Throws<System.ArgumentOutOfRangeException>(() =>
                admission.Acknowledge(
                    1UL, (LateJoinAcknowledgement)8, Tick(0)));
            Assert.That(admission.Count, Is.Zero);
        }

        [Test]
        public void DeadlineDiagnosticHasTheRegisteredDisconnectReason()
        {
            Assert.That(
                SimDiagnosticCodes.ToRegisteredCode(
                    SimDiagnosticCode.LateJoinNotReady),
                Is.EqualTo("late_join_not_ready"));
        }

        static SimTick Tick(ulong value) => new SimTick(value);
    }
}
