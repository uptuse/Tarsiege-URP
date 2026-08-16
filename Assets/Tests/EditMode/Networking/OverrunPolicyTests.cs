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
    /// <summary>
    /// §C2's ordered terminal ladder, on ADR-0010's windowed-decay trigger. The ladder itself is
    /// unchanged — shed, then refuse, then abort, one rung per completed tick — but the budget is
    /// now spent inside a sliding window of completed logical ticks, so overruns that age out stop
    /// counting and a recovered server reopens admissions.
    /// </summary>
    public sealed class OverrunPolicyTests
    {
        /// <summary>
        /// A deliberately tiny ladder, so a test can spell out every tick. It reproduces E8's
        /// original tight ladder for *consecutive* overruns: observation 1 sheds, 2 refuses,
        /// 3 aborts. What ADR-0010 changed is what happens when they are not consecutive.
        /// </summary>
        static ServerOverrunTerminalPolicy Ladder(
            ulong windowTicks = 16UL,
            ulong shedAt = 1UL,
            ulong refuseAt = 2UL,
            ulong reopenAt = 0UL,
            ulong abortAt = 3UL) =>
            new ServerOverrunTerminalPolicy(
                windowTicks, shedAt, refuseAt, reopenAt, abortAt);

        /// <summary>
        /// Feeds contiguous completed ticks and logs every emitted transition as
        /// "&lt;tick&gt; &lt;action&gt;", which is also what a failure message should read like.
        /// </summary>
        static ServerOverrunDecision Drive(
            ServerOverrunTerminalPolicy policy,
            ref ulong tick,
            int ticks,
            bool overranBudget,
            List<string> log = null)
        {
            ServerOverrunDecision decision = default;
            for (int i = 0; i < ticks; i++)
            {
                decision = policy.ObserveCompletedLogicalTick(
                    new SimTick(tick), overranBudget);
                if (log != null && decision.EmittedAction)
                    log.Add(tick + " " + decision.Action);
                tick++;
            }

            return decision;
        }

        [Test]
        public void OverrunTerminalActionsOccurShedThenRefuseThenAbort()
        {
            ServerOverrunTerminalPolicy policy = Ladder();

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
            Assert.That(abort.WindowedOverrunTicks, Is.EqualTo(3),
                "consecutive overruns are the case where windowed and lifetime counting agree");
        }

        [Test]
        public void EveryTransitionUsesExistingDiagnosticAndItsRegisteredReasonCode()
        {
            // window 8 so the two ladder overruns age out inside the test, giving a reopen.
            ServerOverrunTerminalPolicy policy = Ladder(windowTicks: 8, abortAt: 8);
            ulong tick = 1;
            var decisions = new List<ServerOverrunDecision>
            {
                policy.ObserveCompletedLogicalTick(new SimTick(tick++), true),
                policy.ObserveCompletedLogicalTick(new SimTick(tick++), true)
            };
            for (int i = 0; i < 8; i++)
            {
                ServerOverrunDecision clean =
                    policy.ObserveCompletedLogicalTick(new SimTick(tick++), false);
                if (clean.EmittedAction) decisions.Add(clean);
            }

            string[] expectedReasons =
            {
                ServerOverrunTerminalPolicy.ShedReasonCode,
                ServerOverrunTerminalPolicy.RefusedAdmissionReasonCode,
                ServerOverrunTerminalPolicy.ReopenedAdmissionReasonCode
            };
            Assert.That(decisions.Select(decision => decision.ReasonCode),
                Is.EqualTo(expectedReasons));
            Assert.That(decisions.All(decision =>
                decision.DiagnosticCode == SimDiagnosticCode.ServerTickOverrun), Is.True,
                "SimDiagnosticCode is frozen Simulation surface; every rung including the " +
                "reopen reports under ServerTickOverrun");

            string root = Path.GetDirectoryName(Application.dataPath) ?? ".";
            string registry = File.ReadAllText(
                Path.Combine(root, "Tools/boundary/a2/reason-codes.tsv"));
            string[] allCodes =
            {
                ServerOverrunTerminalPolicy.ShedReasonCode,
                ServerOverrunTerminalPolicy.RefusedAdmissionReasonCode,
                ServerOverrunTerminalPolicy.ReopenedAdmissionReasonCode,
                ServerOverrunTerminalPolicy.MatchAbortedReasonCode
            };
            foreach (string reason in allCodes)
                Assert.That(registry, Does.Contain(reason + "\toverrun\t"),
                    reason + " must remain registered before production wiring emits it");
        }

        /// <summary>
        /// Was <c>HealthyTicksDoNotSpendBudget_AndDegradationLatches</c>. ADR-0010 removed the
        /// lifetime latch from <i>admissions</i>, not from shedding: the shed rung is still the
        /// floor for the rest of the match, because restarting a replay recording mid-match is a
        /// different design act. The half of that test that asserted a never-decaying count is
        /// now asserted in reverse — the windowed count does decay, the lifetime count does not.
        /// </summary>
        [Test]
        public void HealthyTicksDoNotSpendBudget_AndTheShedRungIsStillTheFloor()
        {
            ServerOverrunTerminalPolicy policy =
                Ladder(windowTicks: 4, shedAt: 1, refuseAt: 2, reopenAt: 0, abortAt: 4);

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

            ulong tick = 13;
            var log = new List<string>();
            Drive(policy, ref tick, 12, overranBudget: false, log: log);

            Assert.That(log, Is.Empty,
                "a fully drained window may not emit a transition out of the shed floor");
            Assert.That(policy.WindowedOverrunTicks, Is.Zero,
                "the window decays to clean");
            Assert.That(policy.ObservedOverrunTicks, Is.EqualTo(1),
                "the lifetime count is evidence and never decays");
            Assert.That(policy.State,
                Is.EqualTo(ServerOverrunState.NonessentialWorkShed));
            Assert.That(policy.NonessentialWorkEnabled, Is.False,
                "the same match must not silently re-enable telemetry/replay after shedding");
        }

        /// <summary>ADR-0010 (a): a startup burst below the window threshold never closes the door.</summary>
        [Test]
        public void StartupBurstBelowTheWindowThresholdNeverClosesAdmissions()
        {
            var policy = new ServerOverrunTerminalPolicy(
                NetworkSessionController.OverrunWindowTicks,
                NetworkSessionController.ShedAtWindowedOverruns,
                NetworkSessionController.RefuseAdmissionAtWindowedOverruns,
                NetworkSessionController.ReopenAdmissionAtWindowedOverruns,
                NetworkSessionController.AbortAtWindowedOverruns);

            ulong tick = 1;
            var log = new List<string>();

            // The D-9 shape, then some: a ten-tick startup backlog rather than the two ticks
            // that permanently closed run 31896113150's server.
            Drive(policy, ref tick, 10, overranBudget: true, log: log);
            Assert.That(policy.State, Is.EqualTo(ServerOverrunState.NonessentialWorkShed));
            Assert.That(policy.AdmissionsAllowed, Is.True,
                "a startup burst must not refuse late joiners");

            for (ulong i = 0; i < NetworkSessionController.OverrunWindowTicks; i++)
            {
                ServerOverrunDecision decision = policy.ObserveCompletedLogicalTick(
                    new SimTick(tick++), false);
                Assert.That(decision.AdmissionsAllowed, Is.True,
                    "admissions stayed open through recovery");
            }

            Assert.That(log.Count, Is.EqualTo(1), "only the shed rung fired: " +
                string.Join(", ", log));
            Assert.That(policy.WindowedOverrunTicks, Is.Zero);
            Assert.That(policy.ObservedOverrunTicks, Is.EqualTo(10));
        }

        /// <summary>ADR-0010 (b): a transient refusal exits once the window drains.</summary>
        [Test]
        public void RefusalExitsWhenTheOverrunsAgeOutOfTheWindow()
        {
            const ulong window = 8UL;
            ServerOverrunTerminalPolicy policy =
                Ladder(windowTicks: window, refuseAt: 2, reopenAt: 0, abortAt: 8);

            ulong tick = 1;
            var log = new List<string>();
            Drive(policy, ref tick, 2, overranBudget: true, log: log);
            Assert.That(policy.State, Is.EqualTo(ServerOverrunState.AdmissionsRefused));
            Assert.That(policy.AdmissionsAllowed, Is.False);

            // The last overrun was tick 2, and reopenAt is zero, so the window is clean exactly
            // one window after it — the recovery latency is bounded by the window, by design.
            Drive(policy, ref tick, 16, overranBudget: false, log: log);

            Assert.That(log, Is.EqualTo(new[]
            {
                "1 " + ServerOverrunAction.ShedNonessentialWork,
                "2 " + ServerOverrunAction.RefuseAdmissions,
                (2UL + window) + " " + ServerOverrunAction.ReopenAdmissions
            }));
            Assert.That(policy.State,
                Is.EqualTo(ServerOverrunState.NonessentialWorkShed),
                "reopening returns to the shed floor, never to Healthy");
            Assert.That(policy.AdmissionsAllowed, Is.True);
        }

        [Test]
        public void AReopenedServerRefusesAgainWhenOverloadReturns()
        {
            ServerOverrunTerminalPolicy policy =
                Ladder(windowTicks: 8, refuseAt: 2, reopenAt: 0, abortAt: 8);

            ulong tick = 1;
            var log = new List<string>();
            Drive(policy, ref tick, 2, overranBudget: true, log: log);
            Drive(policy, ref tick, 8, overranBudget: false, log: log);
            Assert.That(policy.AdmissionsAllowed, Is.True);

            Drive(policy, ref tick, 2, overranBudget: true, log: log);

            Assert.That(policy.State, Is.EqualTo(ServerOverrunState.AdmissionsRefused));
            Assert.That(log.Last(), Is.EqualTo("12 " + ServerOverrunAction.RefuseAdmissions),
                "the ladder re-arms; decay is not amnesty for a server that is still sick");
        }

        /// <summary>ADR-0010 (c): sustained overload still walks the whole ladder, on the live config.</summary>
        [Test]
        public void SustainedOverloadWalksTheFullLadderAtProductionThresholds()
        {
            var policy = new ServerOverrunTerminalPolicy(
                NetworkSessionController.OverrunWindowTicks,
                NetworkSessionController.ShedAtWindowedOverruns,
                NetworkSessionController.RefuseAdmissionAtWindowedOverruns,
                NetworkSessionController.ReopenAdmissionAtWindowedOverruns,
                NetworkSessionController.AbortAtWindowedOverruns);

            ulong tick = 1;
            var log = new List<string>();
            Drive(
                policy,
                ref tick,
                (int)NetworkSessionController.AbortAtWindowedOverruns + 60,
                overranBudget: true,
                log: log);

            // Every tick overran from tick 1, so the windowed count equals the tick number and
            // each rung fires on exactly the tick that names its threshold.
            Assert.That(log, Is.EqualTo(new[]
            {
                NetworkSessionController.ShedAtWindowedOverruns + " " +
                    ServerOverrunAction.ShedNonessentialWork,
                NetworkSessionController.RefuseAdmissionAtWindowedOverruns + " " +
                    ServerOverrunAction.RefuseAdmissions,
                NetworkSessionController.AbortAtWindowedOverruns + " " +
                    ServerOverrunAction.AbortMatch
            }));
            Assert.That(policy.ShouldAbortMatch, Is.True);
        }

        [Test]
        public void AnAbortedMatchNeverReopensNoMatterHowCleanTheWindowGets()
        {
            ServerOverrunTerminalPolicy policy =
                Ladder(windowTicks: 8, refuseAt: 2, reopenAt: 0, abortAt: 3);

            ulong tick = 1;
            var log = new List<string>();
            Drive(policy, ref tick, 3, overranBudget: true, log: log);
            Assert.That(policy.State, Is.EqualTo(ServerOverrunState.MatchAborted));

            Drive(policy, ref tick, 32, overranBudget: false, log: log);

            Assert.That(log.Count, Is.EqualTo(3), "no rung fired after abort: " +
                string.Join(", ", log));
            Assert.That(policy.State, Is.EqualTo(ServerOverrunState.MatchAborted));
            Assert.That(policy.AdmissionsAllowed, Is.False);
            Assert.That(policy.ObservedOverrunTicks, Is.EqualTo(3),
                "accounting stops at the terminal state, so later ticks are idempotent");
            Assert.That(policy.WindowedOverrunTicks, Is.EqualTo(3),
                "the window is frozen with the match, not drained after it");
        }

        /// <summary>ADR-0010 (d): the same tick sequence always escalates on the same ticks.</summary>
        [Test]
        public void TheSameTickSequenceProducesTheSameEscalationTicks()
        {
            bool[] pattern = OverrunPattern(1800, seed: 0x5EED5EEDUL);

            var first = new List<string>();
            var second = new List<string>();
            var offset = new List<string>();
            Replay(pattern, 1UL, first);
            Replay(pattern, 1UL, second);
            Replay(pattern, 1_000_000UL, offset);

            Assert.That(first, Is.Not.Empty,
                "the fixture must actually drive the ladder or it proves nothing");
            Assert.That(second, Is.EqualTo(first),
                "two policies fed the same completed-tick sequence must agree exactly");
            Assert.That(
                offset.Select(entry => entry.Split(' ')[1]),
                Is.EqualTo(first.Select(entry => entry.Split(' ')[1])),
                "the window travels with observations, not with the tick counter's value");
        }

        static void Replay(bool[] pattern, ulong startTick, List<string> log)
        {
            ServerOverrunTerminalPolicy policy =
                Ladder(windowTicks: 600, shedAt: 6, refuseAt: 150, reopenAt: 30, abortAt: 300);
            ulong tick = startTick;
            for (int i = 0; i < pattern.Length; i++)
            {
                ServerOverrunDecision decision =
                    policy.ObserveCompletedLogicalTick(new SimTick(tick), pattern[i]);
                if (decision.EmittedAction)
                    log.Add((tick - startTick) + " " + decision.Action);
                tick++;
            }
        }

        /// <summary>A fixed integer LCG: a bursty-but-reproducible overrun tape, no float, no clock.</summary>
        static bool[] OverrunPattern(int length, ulong seed)
        {
            var pattern = new bool[length];
            ulong state = seed;
            unchecked
            {
                for (int i = 0; i < length; i++)
                {
                    state = state * 6364136223846793005UL + 1442695040888963407UL;
                    // Overload arrives in the middle third, hard enough to walk the ladder.
                    bool overloaded = i >= length / 3 && i < 2 * length / 3;
                    ulong roll = (state >> 33) & 7UL;
                    pattern[i] = overloaded ? roll != 0UL : roll == 0UL;
                }
            }

            return pattern;
        }

        [Test]
        public void LogicalTicksMustBeContiguous_AndRejectedGapDoesNotMutatePolicy()
        {
            ServerOverrunTerminalPolicy policy = Ladder();
            policy.ObserveCompletedLogicalTick(new SimTick(50), true);

            InvalidOperationException gap = Assert.Throws<InvalidOperationException>(() =>
                policy.ObserveCompletedLogicalTick(new SimTick(52), true));
            Assert.That(gap.Message, Does.Contain("expected 51"));
            Assert.That(policy.ObservedOverrunTicks, Is.EqualTo(1));
            Assert.That(policy.WindowedOverrunTicks, Is.EqualTo(1),
                "a rejected observation may not slide the window either");
            Assert.That(policy.State, Is.EqualTo(ServerOverrunState.NonessentialWorkShed));

            ServerOverrunDecision next = policy.ObserveCompletedLogicalTick(
                new SimTick(51), true);
            Assert.That(next.Action, Is.EqualTo(ServerOverrunAction.RefuseAdmissions));
        }

        [Test]
        public void LogicalTickSequenceIsWrapSafe()
        {
            ServerOverrunTerminalPolicy policy = Ladder();

            policy.ObserveCompletedLogicalTick(new SimTick(ulong.MaxValue), false);
            ServerOverrunDecision wrapped = policy.ObserveCompletedLogicalTick(
                new SimTick(0), true);

            Assert.That(wrapped.CompletedTick.Value, Is.Zero);
            Assert.That(wrapped.Action,
                Is.EqualTo(ServerOverrunAction.ShedNonessentialWork));
            Assert.That(wrapped.WindowedOverrunTicks, Is.EqualTo(1));
        }

        [Test]
        public void TerminalStateIsIdempotentAndNeverRequestsLogicalTickSkipping()
        {
            ServerOverrunTerminalPolicy policy = Ladder();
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
            // shed must cost at least one observation
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new ServerOverrunTerminalPolicy(16, 0, 2, 0, 3));
            // refusal may not collapse into the shed rung
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new ServerOverrunTerminalPolicy(16, 2, 2, 0, 3));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new ServerOverrunTerminalPolicy(16, 3, 2, 0, 4));
            // abort may not collapse into, or precede, refusal
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new ServerOverrunTerminalPolicy(16, 1, 2, 0, 2));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new ServerOverrunTerminalPolicy(16, 1, 3, 0, 2));
            // reopen must sit strictly below refusal or the ladder flaps
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new ServerOverrunTerminalPolicy(16, 1, 2, 2, 3));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new ServerOverrunTerminalPolicy(16, 1, 2, 3, 4));
            // a window shorter than the abort threshold could never reach it
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new ServerOverrunTerminalPolicy(2, 1, 2, 0, 3));
            // and an unbounded window is an unbounded allocation
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new ServerOverrunTerminalPolicy(
                    ServerOverrunTerminalPolicy.MaxWindowTicks + 1, 1, 2, 0, 3));
        }

        [Test]
        public void ProductionLadderIsWindowedAndLeavesRoomForStartupNoise()
        {
            Assert.That(NetworkSessionController.OverrunWindowTicks, Is.EqualTo(600UL),
                "10 s at the 60 Hz authoritative tick (ADR-0003)");
            Assert.That(NetworkSessionController.ShedAtWindowedOverruns, Is.EqualTo(6UL));
            Assert.That(
                NetworkSessionController.RefuseAdmissionAtWindowedOverruns,
                Is.EqualTo(150UL));
            Assert.That(
                NetworkSessionController.ReopenAdmissionAtWindowedOverruns,
                Is.EqualTo(30UL));
            Assert.That(NetworkSessionController.AbortAtWindowedOverruns, Is.EqualTo(300UL));

            Assert.That(
                NetworkSessionController.RefuseAdmissionAtWindowedOverruns,
                Is.GreaterThan(NetworkSessionController.ShedAtWindowedOverruns * 10UL),
                "refusal must sit well above startup noise inside one window (ADR-0010)");
            Assert.That(
                NetworkSessionController.ReopenAdmissionAtWindowedOverruns,
                Is.LessThan(NetworkSessionController.RefuseAdmissionAtWindowedOverruns / 2UL),
                "the hysteresis gap must be wide enough that recovery is not a flap");
        }
    }
}
