using System;
using System.Collections.Generic;
using NUnit.Framework;
using Tarsiege.Networking;
using Tarsiege.Simulation;

namespace Tarsiege.Tests.Networking
{
    public sealed class E8OverrunRuntimeTests
    {
        sealed class Termination : IAuthoritativeMatchTermination
        {
            public int Calls;
            public bool TryAbort(
                SimTick completedTick,
                string reasonCode,
                out MatchAbortReceipt receipt)
            {
                Calls++;
                receipt = new MatchAbortReceipt(
                    completedTick, reasonCode, matchWasActive: true, matchEnded: true);
                return true;
            }
        }

        sealed class Sink : IServerOverrunActionSink
        {
            public readonly List<ServerOverrunDecision> Decisions =
                new List<ServerOverrunDecision>();
            public readonly List<int> Backlogs = new List<int>();
            public void Record(
                in ServerOverrunDecision decision,
                int backlogTicks,
                ulong sessionGeneration)
            {
                Decisions.Add(decision);
                Backlogs.Add(backlogTicks);
            }
        }

        [Test]
        public void RuntimeConfirmsShedThenRefuseThenReasonBearingAbort()
        {
            var termination = new Termination();
            var sink = new Sink();
            var runtime = new ServerOverrunRuntime(
                sessionGeneration: 7,
                refuseAdmissionAtOverrunTick:
                    NetworkSessionController.RefuseAdmissionAtOverrunObservation,
                abortAtOverrunTick:
                    NetworkSessionController.AbortAtOverrunObservation,
                new NoNonessentialServerWork(),
                termination,
                sink);

            runtime.OnAuthoritativeCompletedTick(
                new SimTick(100), 38,
                SimulationAuthority.Server, SimulationExecutionMode.Live, 7);
            Assert.That(runtime.State, Is.EqualTo(ServerOverrunState.NonessentialWorkShed));
            Assert.That(runtime.AdmissionsAllowed, Is.True);
            Assert.That(runtime.ShutdownRequested, Is.False);

            runtime.OnAuthoritativeCompletedTick(
                new SimTick(101), 12,
                SimulationAuthority.Server, SimulationExecutionMode.Live, 7);
            Assert.That(runtime.State, Is.EqualTo(ServerOverrunState.AdmissionsRefused));
            Assert.That(runtime.AdmissionsAllowed, Is.False);
            Assert.That(runtime.ShutdownRequested, Is.False);

            runtime.OnAuthoritativeCompletedTick(
                new SimTick(102), 1,
                SimulationAuthority.Server, SimulationExecutionMode.Live, 7);
            Assert.That(runtime.State, Is.EqualTo(ServerOverrunState.MatchAborted));
            Assert.That(runtime.ShutdownRequested, Is.True);
            Assert.That(runtime.AbortReceipt.MatchEnded, Is.True);
            Assert.That(runtime.AbortReceipt.ReasonCode,
                Is.EqualTo(ServerOverrunTerminalPolicy.MatchAbortedReasonCode));
            Assert.That(termination.Calls, Is.EqualTo(1));

            Assert.That(sink.Decisions.ConvertAll(d => d.Action), Is.EqualTo(new[]
            {
                ServerOverrunAction.ShedNonessentialWork,
                ServerOverrunAction.RefuseAdmissions,
                ServerOverrunAction.AbortMatch
            }));
            Assert.That(sink.Backlogs, Is.EqualTo(new[] { 38, 12, 1 }));
        }

        [Test]
        public void RuntimeRejectsStaleGenerationAndNonServerSources()
        {
            var runtime = new ServerOverrunRuntime(
                9, 2, 3,
                new NoNonessentialServerWork(),
                new Termination(),
                new Sink());

            Assert.Throws<InvalidOperationException>(() =>
                runtime.OnAuthoritativeCompletedTick(
                    new SimTick(1), 1,
                    SimulationAuthority.Server, SimulationExecutionMode.Live, 8));
            Assert.Throws<InvalidOperationException>(() =>
                runtime.OnAuthoritativeCompletedTick(
                    new SimTick(1), 1,
                    SimulationAuthority.PredictingOwner,
                    SimulationExecutionMode.Prediction, 9));
            Assert.That(runtime.State, Is.EqualTo(ServerOverrunState.Healthy));
        }

        [Test]
        public void ProductionBudgetIsShortestNonCollapsedZeroToleranceLadder()
        {
            Assert.That(
                NetworkSessionController.RefuseAdmissionAtOverrunObservation,
                Is.EqualTo(2UL));
            Assert.That(
                NetworkSessionController.AbortAtOverrunObservation,
                Is.EqualTo(3UL));
        }

        [Test]
        public void ExplicitAbsentWorkReceiptIsCompleteAndIdempotent()
        {
            var control = new NoNonessentialServerWork();
            Assert.That(control.TryShed(
                new SimTick(5),
                ServerOverrunTerminalPolicy.ShedReasonCode,
                out NonessentialWorkShedReceipt first), Is.True);
            Assert.That(first.Complete, Is.True);
            Assert.That(control.TryShed(
                new SimTick(6),
                ServerOverrunTerminalPolicy.ShedReasonCode,
                out NonessentialWorkShedReceipt second), Is.True);
            Assert.That(second.CompletedTick, Is.EqualTo(first.CompletedTick));
            Assert.That(second.ReasonCode, Is.EqualTo(first.ReasonCode));
        }
    }
}
