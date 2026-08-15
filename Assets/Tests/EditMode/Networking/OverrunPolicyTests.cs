using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Tarsiege.Networking;
using Tarsiege.Simulation;
using UnityEngine;

namespace Tarsiege.Tests.Networking
{
    public sealed class OverrunPolicyTests
    {
        [Test]
        public void OverrunTerminalActionsOccurShedThenRefuseThenAbort()
        {
            var policy = new ServerOverrunTerminalPolicy(
                refuseAdmissionAtOverrunTick: 2,
                abortAtOverrunTick: 3);

            ServerOverrunDecision shed = policy.ObserveCompletedLogicalTick(
                new SimTick(100), overranBudget: true);
            ServerOverrunDecision refuse = policy.ObserveCompletedLogicalTick(
                new SimTick(101), overranBudget: true);
            ServerOverrunDecision abort = policy.ObserveCompletedLogicalTick(
                new SimTick(102), overranBudget: true);

            Assert.That(shed.Action, Is.EqualTo(ServerOverrunAction.ShedNonessentialWork));
            Assert.That(shed.NonessentialWorkEnabled, Is.False);
            Assert.That(shed.AdmissionsAllowed, Is.True,
                "the first action sheds; it may not collapse refusal into the same step");
            Assert.That(refuse.Action, Is.EqualTo(ServerOverrunAction.RefuseAdmissions));
            Assert.That(refuse.AdmissionsAllowed, Is.False);
            Assert.That(refuse.ShouldAbortMatch, Is.False,
                "refusal must be observable before abort");
            Assert.That(abort.Action, Is.EqualTo(ServerOverrunAction.AbortMatch));
            Assert.That(abort.ShouldAbortMatch, Is.True);
        }

        [Test]
        public void EveryTransitionUsesExistingDiagnosticAndItsRegisteredReasonCode()
        {
            var policy = new ServerOverrunTerminalPolicy(2, 3);
            ServerOverrunDecision[] decisions =
            {
                policy.ObserveCompletedLogicalTick(new SimTick(1), true),
                policy.ObserveCompletedLogicalTick(new SimTick(2), true),
                policy.ObserveCompletedLogicalTick(new SimTick(3), true)
            };

            string[] expectedReasons =
            {
                ServerOverrunTerminalPolicy.ShedReasonCode,
                ServerOverrunTerminalPolicy.RefusedAdmissionReasonCode,
                ServerOverrunTerminalPolicy.MatchAbortedReasonCode
            };
            Assert.That(decisions.Select(decision => decision.ReasonCode),
                Is.EqualTo(expectedReasons));
            Assert.That(decisions.All(decision =>
                decision.DiagnosticCode == SimDiagnosticCode.ServerTickOverrun), Is.True);

            string root = Path.GetDirectoryName(Application.dataPath) ?? ".";
            string registry = File.ReadAllText(
                Path.Combine(root, "Tools/boundary/a2/reason-codes.tsv"));
            foreach (string reason in expectedReasons)
                Assert.That(registry, Does.Contain(reason + "\toverrun\t"),
                    reason + " must remain registered before production wiring emits it");
        }

        [Test]
        public void HealthyTicksDoNotSpendBudget_AndDegradationLatches()
        {
            var policy = new ServerOverrunTerminalPolicy(3, 5);

            ServerOverrunDecision healthy = policy.ObserveCompletedLogicalTick(
                new SimTick(10), false);
            ServerOverrunDecision shed = policy.ObserveCompletedLogicalTick(
                new SimTick(11), true);
            ServerOverrunDecision recoveredTick = policy.ObserveCompletedLogicalTick(
                new SimTick(12), false);

            Assert.That(healthy.State, Is.EqualTo(ServerOverrunState.Healthy));
            Assert.That(healthy.DiagnosticCode, Is.EqualTo(SimDiagnosticCode.None));
            Assert.That(healthy.ReasonCode, Is.Empty);
            Assert.That(shed.ObservedOverrunTicks, Is.EqualTo(1));
            Assert.That(recoveredTick.ObservedOverrunTicks, Is.EqualTo(1));
            Assert.That(recoveredTick.State,
                Is.EqualTo(ServerOverrunState.NonessentialWorkShed));
            Assert.That(recoveredTick.EmittedAction, Is.False);
            Assert.That(policy.NonessentialWorkEnabled, Is.False,
                "the same match must not silently re-enable telemetry/replay after shedding");
        }

        [Test]
        public void LogicalTicksMustBeContiguous_AndRejectedGapDoesNotMutatePolicy()
        {
            var policy = new ServerOverrunTerminalPolicy(2, 3);
            policy.ObserveCompletedLogicalTick(new SimTick(50), true);

            InvalidOperationException gap = Assert.Throws<InvalidOperationException>(() =>
                policy.ObserveCompletedLogicalTick(new SimTick(52), true));
            Assert.That(gap.Message, Does.Contain("expected 51"));
            Assert.That(policy.ObservedOverrunTicks, Is.EqualTo(1));
            Assert.That(policy.State, Is.EqualTo(ServerOverrunState.NonessentialWorkShed));

            ServerOverrunDecision next = policy.ObserveCompletedLogicalTick(
                new SimTick(51), true);
            Assert.That(next.Action, Is.EqualTo(ServerOverrunAction.RefuseAdmissions));
        }

        [Test]
        public void LogicalTickSequenceIsWrapSafe()
        {
            var policy = new ServerOverrunTerminalPolicy(2, 3);

            policy.ObserveCompletedLogicalTick(new SimTick(ulong.MaxValue), false);
            ServerOverrunDecision wrapped = policy.ObserveCompletedLogicalTick(
                new SimTick(0), true);

            Assert.That(wrapped.CompletedTick.Value, Is.Zero);
            Assert.That(wrapped.Action,
                Is.EqualTo(ServerOverrunAction.ShedNonessentialWork));
        }

        [Test]
        public void TerminalStateIsIdempotentAndNeverRequestsLogicalTickSkipping()
        {
            var policy = new ServerOverrunTerminalPolicy(2, 3);
            var completed = new List<ulong>();
            for (ulong tick = 1; tick <= 5; tick++)
            {
                ServerOverrunDecision decision = policy.ObserveCompletedLogicalTick(
                    new SimTick(tick), true);
                completed.Add(decision.CompletedTick.Value);
            }

            Assert.That(completed, Is.EqualTo(new ulong[] { 1, 2, 3, 4, 5 }),
                "the API consumes one completed logical tick at a time and has no skip output");
            Assert.That(policy.State, Is.EqualTo(ServerOverrunState.MatchAborted));
            Assert.That(policy.ObservedOverrunTicks, Is.EqualTo(3),
                "observations after terminal abort are idempotent");
        }

        [Test]
        public void ConstructorCannotConfigureACollapsedOrUnboundedOrder()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new ServerOverrunTerminalPolicy(1, 3));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new ServerOverrunTerminalPolicy(2, 2));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new ServerOverrunTerminalPolicy(3, 2));
        }
    










}
}
