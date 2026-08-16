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

        /// <summary>
        /// E8's original tight ladder, expressed as an ADR-0010 window: consecutive overruns
        /// shed, refuse, then abort on observations 1, 2 and 3. Windowed and lifetime counting
        /// agree exactly while overruns are adjacent, which is why the ladder tests below did not
        /// have to change their shape — only their configuration.
        /// </summary>
        static ServerOverrunRuntime Runtime(
            ulong sessionGeneration,
            IServerNonessentialWorkControl work,
            IAuthoritativeMatchTermination termination,
            IServerOverrunActionSink sink,
            ulong windowTicks = 16UL,
            ulong shedAt = 1UL,
            ulong refuseAt = 2UL,
            ulong reopenAt = 0UL,
            ulong abortAt = 3UL) =>
            new ServerOverrunRuntime(
                sessionGeneration, windowTicks, shedAt, refuseAt, reopenAt, abortAt,
                work, termination, sink);

        [Test]
        public void RuntimeConfirmsShedThenRefuseThenReasonBearingAbort()
        {
            var termination = new Termination();
            var sink = new Sink();
            ServerOverrunRuntime runtime = Runtime(
                7, new NoNonessentialServerWork(), termination, sink);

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
            ServerOverrunRuntime runtime = Runtime(
                9, new NoNonessentialServerWork(), new Termination(), new Sink());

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

        static ServerOverrunRuntime ProductionRuntime(
            ulong sessionGeneration,
            IServerNonessentialWorkControl work,
            IAuthoritativeMatchTermination termination,
            IServerOverrunActionSink sink) =>
            new ServerOverrunRuntime(
                sessionGeneration,
                NetworkSessionController.OverrunWindowTicks,
                NetworkSessionController.ShedAtWindowedOverruns,
                NetworkSessionController.RefuseAdmissionAtWindowedOverruns,
                NetworkSessionController.ReopenAdmissionAtWindowedOverruns,
                NetworkSessionController.AbortAtWindowedOverruns,
                work, termination, sink);

        static void Drive(
            ServerOverrunRuntime runtime, ref ulong tick, int ticks, int backlogTicks)
        {
            for (int i = 0; i < ticks; i++)
                runtime.OnAuthoritativeCompletedTick(
                    new SimTick(tick++), backlogTicks,
                    SimulationAuthority.Server, SimulationExecutionMode.Live, 7);
        }

        /// <summary>
        /// The D-9 native matrix regression (run 31896113150): a 2-tick startup backlog escalated
        /// to RefuseAdmissions at overrun_count 2, 2.4 s after server start, and the server was
        /// still refusing clients 5.8 s later — for the rest of its life. Replaces
        /// <c>ProductionBudgetIsShortestNonCollapsedZeroToleranceLadder</c>, whose whole assertion
        /// was the 2/3 lifetime budget ADR-0010 removed.
        /// </summary>
        [Test]
        public void ProductionLadderSurvivesTheD9StartupBacklogAndStillAdmits()
        {
            var termination = new Termination();
            var sink = new Sink();
            ServerOverrunRuntime runtime = ProductionRuntime(
                7, new NoNonessentialServerWork(), termination, sink);

            ulong tick = 1;
            Drive(runtime, ref tick, 1, backlogTicks: 10);
            Drive(runtime, ref tick, 1, backlogTicks: 2);

            Assert.That(runtime.AdmissionsAllowed, Is.True,
                "two adjacent startup overruns may not close a community server");
            Assert.That(runtime.State, Is.EqualTo(ServerOverrunState.Healthy),
                "two overruns are below the production shed threshold");

            Drive(runtime, ref tick, 600, backlogTicks: 0);

            Assert.That(runtime.WindowedOverrunTicks, Is.Zero);
            Assert.That(runtime.AdmissionsAllowed, Is.True);
            Assert.That(runtime.ShutdownRequested, Is.False);
            Assert.That(termination.Calls, Is.Zero);
            Assert.That(sink.Decisions, Is.Empty,
                "no rung fired at all on a server that hiccuped twice and recovered");
        }

        [Test]
        public void ProductionLadderStillAbortsUnderSustainedOverload()
        {
            var termination = new Termination();
            var sink = new Sink();
            ServerOverrunRuntime runtime = ProductionRuntime(
                7, new NoNonessentialServerWork(), termination, sink);

            ulong tick = 1;
            Drive(
                runtime, ref tick,
                (int)NetworkSessionController.AbortAtWindowedOverruns,
                backlogTicks: 4);

            Assert.That(sink.Decisions.ConvertAll(d => d.Action), Is.EqualTo(new[]
            {
                ServerOverrunAction.ShedNonessentialWork,
                ServerOverrunAction.RefuseAdmissions,
                ServerOverrunAction.AbortMatch
            }));
            Assert.That(sink.Decisions.ConvertAll(d => d.CompletedTick.Value), Is.EqualTo(new[]
            {
                NetworkSessionController.ShedAtWindowedOverruns,
                NetworkSessionController.RefuseAdmissionAtWindowedOverruns,
                NetworkSessionController.AbortAtWindowedOverruns
            }));
            Assert.That(runtime.ShutdownRequested, Is.True);
            Assert.That(termination.Calls, Is.EqualTo(1));
        }

        [Test]
        public void RuntimeReopensAdmissionsWithoutUnsheddingNonessentialWork()
        {
            var termination = new Termination();
            var sink = new Sink();
            ServerOverrunRuntime runtime = Runtime(
                7, new NoNonessentialServerWork(), termination, sink,
                windowTicks: 8, shedAt: 1, refuseAt: 2, reopenAt: 0, abortAt: 8);

            ulong tick = 1;
            Drive(runtime, ref tick, 2, backlogTicks: 5);
            Assert.That(runtime.AdmissionsAllowed, Is.False);

            Drive(runtime, ref tick, 8, backlogTicks: 0);

            Assert.That(runtime.AdmissionsAllowed, Is.True,
                "the window drained, so a recovered server admits again (ADR-0010)");
            Assert.That(runtime.State,
                Is.EqualTo(ServerOverrunState.NonessentialWorkShed),
                "telemetry/replay stay shed; only admissions come back");
            Assert.That(runtime.ShutdownRequested, Is.False);
            Assert.That(termination.Calls, Is.Zero);
            Assert.That(sink.Decisions.ConvertAll(d => d.Action), Is.EqualTo(new[]
            {
                ServerOverrunAction.ShedNonessentialWork,
                ServerOverrunAction.RefuseAdmissions,
                ServerOverrunAction.ReopenAdmissions
            }));
            Assert.That(sink.Decisions[2].ReasonCode, Is.EqualTo(
                ServerOverrunTerminalPolicy.ReopenedAdmissionReasonCode));
            Assert.That(sink.Decisions[2].ObservedOverrunTicks, Is.EqualTo(2),
                "the lifetime count still reports what the server has been through");
            Assert.That(sink.Decisions[2].WindowedOverrunTicks, Is.Zero,
                "and the windowed count is what reopened the door");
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
