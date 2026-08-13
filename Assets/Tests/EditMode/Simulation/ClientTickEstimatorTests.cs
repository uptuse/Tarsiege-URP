using System;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Tarsiege.Simulation;

namespace Tarsiege.Tests.Simulation
{
    /// <summary>
    /// D-2's stamper.
    ///
    /// <para>THE CLAIMS ARE NOT THE ONES THE PROPOSAL PLANNED TO MAKE. The D-2 proposal argued
    /// this type from D-1's 456 <c>command_future</c> rejections read as accumulating drift; the
    /// re-derivation in <c>docs/proposed/phase-d-2/BUNDLE_PLAN.md</c> §3 showed those 456 came
    /// from a latched simulation host in a 0.97 s window and that the client's stamp is flat to
    /// ±0.5 ticks over 55 s. So there is no drift fixture here, because there is no measured
    /// drift. What is tested is what the type is now argued to do: <b>convert an authority-side
    /// tick DISCONTINUITY from a step into a ramp</b>, and never revise a stamp it has issued.</para>
    /// </summary>
    public sealed class ClientTickEstimatorTests
    {
        const ushort TickRate = 60;

        static ClientTickEstimator New() => new ClientTickEstimator(TickRate);

        [Test]
        public void AZeroTickRateIsRefused() =>
            Assert.Throws<ArgumentOutOfRangeException>(() => new ClientTickEstimator(0));

        /// <summary>
        /// The first observation SEEDS. Slewing to it one tick at a time would reject every
        /// command until the estimate arrived, which is the one thing D-1's rebase bridge got
        /// right and this type must not lose.
        /// </summary>
        [Test]
        public void TheFirstObservationSeedsRatherThanSlews()
        {
            ClientTickEstimator estimator = New();
            Assert.That(estimator.IsSeeded, Is.False);

            uint stamp = estimator.EstimateSendTick(10_000u, 0d);

            Assert.That(estimator.IsSeeded, Is.True);
            Assert.That(stamp, Is.EqualTo(10_001u), "seed = observed + lead(0) + 1");
            Assert.That(estimator.LastSlewTicks, Is.Zero, "a seed is not a slew");
        }

        [Test]
        public void TheLeadIsHalfTheRoundTripRoundedUpPlusOne()
        {
            // 100 ms RTT at 60 Hz = 3 ticks one way exactly; ceiling keeps it 3, +1 boundary.
            Assert.That(New().EstimateSendTick(1000u, 0.100d), Is.EqualTo(1004u));
            // 110 ms = 3.3 ticks one way; ceiling is 4, because UNDER-shooting loses the input
            // to a stale rejection while over-shooting merely waits a tick in the ring.
            Assert.That(New().EstimateSendTick(1000u, 0.110d), Is.EqualTo(1005u));
        }

        [Test]
        public void ANonFiniteOrNegativeRttContributesZeroLeadRatherThanThrowing()
        {
            Assert.That(New().EstimateSendTick(500u, double.NaN), Is.EqualTo(501u));
            Assert.That(New().EstimateSendTick(500u, double.PositiveInfinity), Is.EqualTo(501u));
            Assert.That(New().EstimateSendTick(500u, -1d), Is.EqualTo(501u));
        }

        [Test]
        public void AnAbsurdRttCannotOverflowTheLeadCast()
        {
            // Capped at one second of ticks. The clamp exists because casting an out-of-range
            // double to int is unspecified in an unchecked context.
            Assert.That(New().EstimateSendTick(0u, 1e18d), Is.EqualTo(TickRate + 1u));
        }

        /// <summary>
        /// SLEW, NEVER JUMP — in BOTH directions, which the rebase bridge cannot do at all.
        /// </summary>
        [Test]
        public void TheEstimateMovesByAtMostOneTickPerUpdateInEitherDirection()
        {
            ClientTickEstimator estimator = New();
            estimator.EstimateSendTick(1000u, 0d);           // seeded at 1001

            // A 100-tick step UP is absorbed one tick at a time.
            for (int i = 1; i <= 10; i++)
            {
                uint stamp = estimator.EstimateSendTick(1100u, 0d);
                Assert.That(stamp, Is.EqualTo((uint)(1001 + i)), "update " + i);
                Assert.That(estimator.LastSlewTicks,
                    Is.EqualTo(ClientTickEstimator.MaxSlewTicksPerUpdate));
            }

            // And a step DOWN, symmetrically. A one-sided corrector would fix one failure and
            // create its mirror image.
            for (int i = 1; i <= 10; i++)
            {
                uint stamp = estimator.EstimateSendTick(900u, 0d);
                Assert.That(stamp, Is.EqualTo((uint)(1011 - i)), "down-update " + i);
                Assert.That(estimator.LastSlewTicks,
                    Is.EqualTo(-ClientTickEstimator.MaxSlewTicksPerUpdate));
            }
        }

        [Test]
        public void TheSlewIsWrapSafeAcrossTheUintBoundary()
        {
            ClientTickEstimator estimator = New();
            estimator.EstimateSendTick(uint.MaxValue - 1u, 0d);   // seed = MaxValue
            uint stamp = estimator.EstimateSendTick(uint.MaxValue, 0d); // target wraps to 0
            Assert.That(stamp, Is.EqualTo(0u), "the estimate must wrap, not saturate");
        }

        [Test]
        public void AdvanceOneTickIsNotAnObservationAndIssuesNoStamp()
        {
            ClientTickEstimator estimator = New();
            Assert.That(estimator.AdvanceOneTick(), Is.Zero, "unseeded, it says nothing");

            estimator.EstimateSendTick(100u, 0d);
            long issued = estimator.StampsIssued;

            Assert.That(estimator.AdvanceOneTick(), Is.EqualTo(102u));
            Assert.That(estimator.StampsIssued, Is.EqualTo(issued),
                "nothing was sent, so nothing was stamped");
            Assert.That(estimator.LastSlewTicks, Is.Zero, "time passing is not a slew");
        }

        // ────────────────────────────────────────────────────────────────────────────────────
        // C-D2-2 — THE ESTIMATOR NEVER RESTAMPS A QUEUED OR SENT COMMAND.
        // ────────────────────────────────────────────────────────────────────────────────────

        /// <summary>
        /// The contract, asserted STRUCTURALLY. D-3's reconciliation replays the client history
        /// ring, which is keyed by the stamps ACTUALLY SENT; a stamp revised after the fact
        /// replays against a tick the server never saw the command at. The guarantee is not
        /// discipline — it is that this type has no channel to a command at all.
        /// </summary>
        [Test]
        public void TheEstimatorNeverRestampsACommandItAlreadyProduced()
        {
            MethodInfo[] methods = typeof(ClientTickEstimator)
                .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static)
                .Where(m => m.DeclaringType == typeof(ClientTickEstimator))
                .ToArray();
            Assert.That(methods, Is.Not.Empty, "reflection found no surface to check");

            foreach (MethodInfo method in methods)
            {
                foreach (Type parameter in method.GetParameters().Select(p => p.ParameterType))
                    AssertNotACommandChannel(parameter, method.Name + " parameter");
                AssertNotACommandChannel(method.ReturnType, method.Name + " return");
            }

            foreach (FieldInfo field in typeof(ClientTickEstimator)
                         .GetFields(BindingFlags.NonPublic | BindingFlags.Instance))
                AssertNotACommandChannel(field.FieldType, "field " + field.Name);
        }

        static void AssertNotACommandChannel(Type type, string what)
        {
            Type probe = type.IsByRef || type.IsArray ? type.GetElementType() : type;
            Assert.That(probe, Is.Not.Null);
            Assert.That(probe.IsArray, Is.False, what + " is an array — a ring is a restamp channel");
            Assert.That(
                probe == typeof(PlayerCommand) || probe == typeof(SimPlayerCommand),
                Is.False,
                what + " touches a command type; the estimator moves only the NEXT send " +
                "(D-2 condition C-D2-2)");
        }

        /// <summary>
        /// The behavioural half: stamps already issued are values, and no later observation —
        /// however violent — changes any of them.
        /// </summary>
        [Test]
        public void StampsAlreadyIssuedAreUnaffectedByEveryLaterObservation()
        {
            ClientTickEstimator estimator = New();
            var issued = new uint[8];
            for (int i = 0; i < issued.Length; i++)
                issued[i] = estimator.EstimateSendTick((uint)(1000 + i), 0.05d);

            var snapshot = (uint[])issued.Clone();

            for (int i = 0; i < 500; i++)
                estimator.EstimateSendTick(i % 2 == 0 ? 50_000u : 10u, 0.4d);

            Assert.That(issued, Is.EqualTo(snapshot),
                "an already-issued stamp moved; D-3's history replay would be replaying a tick " +
                "the server never saw this command at");
        }

        // ────────────────────────────────────────────────────────────────────────────────────
        // PREREGISTERED CLAUSE P2 (BUNDLE_PLAN.md §4bis) — the clause the design exists for.
        // ────────────────────────────────────────────────────────────────────────────────────

        /// <summary>
        /// <b>P2, deterministically.</b> An authority stall of 30 ticks is injected against both
        /// stampers and the resulting window-rejection RUN is compared.
        ///
        /// <para>The D-1 bridge is a free-running counter the server rebases once: while the
        /// authority is frozen the client's stamp keeps advancing, so the rejection run lasts the
        /// whole stall plus the window, and — as measured at
        /// <c>Artifacts/d-1-b1-switch/runs/clean-20-01</c> — it never recovers if the freeze is
        /// permanent. The estimator observes the frozen tick and slews DOWN toward it, so its run
        /// is bounded by how far it had run ahead, not by how long the stall lasts.</para>
        ///
        /// <para>Pass is COMPARATIVE and pre-registered as such: the estimator's run must be
        /// strictly shorter. It is deliberately not a threshold, because a threshold on this
        /// quantity would be a number nobody can derive.</para>
        /// </summary>
        [Test]
        public void P2_ABoundedSlewSurvivesAnAuthorityStallThatTheRebaseBridgeDoesNot()
        {
            const int stallTicks = 30;
            const int observeTicks = 240;
            CommandAcceptanceWindow window = CommandAcceptanceWindow.Default;

            // The authority: advances at 60 Hz, then FREEZES for stallTicks, then resumes.
            uint AuthorityTickAt(int step) =>
                (uint)(step < 60 ? step
                     : step < 60 + stallTicks ? 60
                     : step - stallTicks);

            int bridgeRejections = 0;
            int estimatorRejections = 0;

            // (a) THE D-1 BRIDGE. The client stamps its own free-running counter; the server
            //     rebases once on first contact and never slews.
            uint tickBase = 0u;
            bool rebased = false;
            for (int step = 0; step < observeTicks; step++)
            {
                uint authority = AuthorityTickAt(step);
                uint clientStamp = (uint)step;                    // never corrected
                if (!rebased) { rebased = true; tickBase = unchecked(authority - clientStamp); }
                uint serverInClientSpace = unchecked(authority - tickBase);
                if (!TickWindow.IsWithin(serverInClientSpace, clientStamp, window, out _))
                    bridgeRejections++;
            }

            // (b) THE ESTIMATOR. Same authority, same steps, bounded slew.
            ClientTickEstimator estimator = New();
            for (int step = 0; step < observeTicks; step++)
            {
                uint authority = AuthorityTickAt(step);
                uint stamp = estimator.EstimateSendTick(authority, 0d);
                if (!TickWindow.IsWithin(authority, stamp, window, out _))
                    estimatorRejections++;
            }

            Assert.That(bridgeRejections, Is.GreaterThan(0),
                "the fixture must actually reproduce the fault it claims to fix");
            Assert.That(estimatorRejections, Is.LessThan(bridgeRejections),
                $"P2 FAILED: bridge {bridgeRejections} rejections, estimator " +
                $"{estimatorRejections}. Bounded slew is supposed to convert a step into a ramp; " +
                "if it does not, the honest reading is that a stall needs an explicit re-seed, " +
                "and MaxSlewTicksPerUpdate is NOT raised to make this pass (BUNDLE_PLAN §4bis).");
        }

        /// <summary>
        /// P1's deterministic half: on a healthy 60 Hz authority the estimator introduces NO
        /// rejections at all. The live half runs on clean-20; this is the part that can fail in
        /// CI rather than in a two-process run.
        /// </summary>
        [Test]
        public void P1_OnASteadyAuthorityTheEstimatorIntroducesNoWindowRejections()
        {
            CommandAcceptanceWindow window = CommandAcceptanceWindow.Default;
            ClientTickEstimator estimator = New();
            int rejected = 0;

            for (int step = 0; step < 3600; step++)   // one minute at 60 Hz
            {
                uint authority = (uint)step;
                uint stamp = estimator.EstimateSendTick(authority, 0.020d);
                if (!TickWindow.IsWithin(authority, stamp, window, out _)) rejected++;
            }

            Assert.That(rejected, Is.Zero,
                "P1: the estimator must not introduce rejections on a clean link");
        }

        // ------------------------------------------ row 12 (BUNDLE_PLAN §19): the paired call

        /// <summary>
        /// D-11b's fix, pinned at the SEQUENCE level: with <see cref="ClientTickEstimator
        /// .AdvanceOneTick"/> driven once per send before <c>EstimateSendTick</c> — the API's
        /// own documented intent — "time passed" is free and the ±1 slew budget is spent on
        /// ERROR only. Row 11 measured the alternative: against a target advancing 1 tick per
        /// send, <c>EstimateSendTick</c> alone is permanently slew-saturated (slew +1 on
        /// 3,281 of 3,282 mints) and a connect-burst deficit FREEZES for the run. This pin
        /// drives both regimes and both deficit directions; the type itself is unchanged by
        /// row 12, so every pin above stands untouched.
        /// </summary>
        [Test]
        public void ThePairedAdvanceThenEstimateSequenceConvergesADeficitTheLoneCallCannot()
        {
            // The saturation, reproduced (row 11's measured shape): a 5-tick deficit against
            // an advancing target NEVER closes under the lone call — every update slews +1
            // and the deficit is carried forever.
            ClientTickEstimator saturated = New();
            uint authority = 1000u;
            saturated.EstimateSendTick(authority, 0d);          // seeds at authority + 1
            for (int i = 0; i < 5; i++)
            {
                authority += 2;                                  // a burst: target outruns slew
                saturated.EstimateSendTick(authority, 0d);
            }
            int frozenDeficit = TickMath.Distance(
                unchecked(authority + 1u), saturated.LastIssuedTick);
            Assert.That(frozenDeficit, Is.EqualTo(5),
                "fixture: the burst must plant a 5-tick deficit");
            for (int i = 0; i < 20; i++)
            {
                authority += 1;                                  // steady 1-tick-per-send
                saturated.EstimateSendTick(authority, 0d);
                Assert.That(saturated.LastSlewTicks, Is.EqualTo(1),
                    "the lone call is slew-saturated on every tracking update");
            }
            Assert.That(TickMath.Distance(
                    unchecked(authority + 1u), saturated.LastIssuedTick),
                Is.EqualTo(5),
                "row 11's defect: the deficit is FROZEN — zero net convergence capacity");

            // The paired sequence closes the same deficit at exactly 1 tick per call, then
            // settles with slew 0 — the saturation signature dead.
            ClientTickEstimator paired = New();
            authority = 1000u;
            paired.AdvanceOneTick();                             // pre-seed no-op
            paired.EstimateSendTick(authority, 0d);
            for (int i = 0; i < 5; i++)
            {
                // +3 per call: the paired sequence tracks up to 2/call (advance + slew), so
                // this burst plants 1 tick of deficit per call — a +2 burst would be fully
                // tracked and plant nothing.
                authority += 3;
                paired.AdvanceOneTick();
                paired.EstimateSendTick(authority, 0d);
            }
            int deficit = TickMath.Distance(
                unchecked(authority + 1u), paired.LastIssuedTick);
            Assert.That(deficit, Is.EqualTo(5), "fixture: a 5-tick deficit exists to close");
            for (int i = 0; i < 20; i++)
            {
                authority += 1;
                paired.AdvanceOneTick();
                paired.EstimateSendTick(authority, 0d);
                int remaining = TickMath.Distance(
                    unchecked(authority + 1u), paired.LastIssuedTick);
                Assert.That(remaining, Is.EqualTo(Math.Max(0, deficit - 1 - i)),
                    "the paired sequence closes the deficit at exactly 1 tick per call");
            }
            Assert.That(paired.LastSlewTicks, Is.Zero,
                "steady state under the paired sequence is slew 0 — the saturation " +
                "signature row 11 measured (slew +1 on 3,281/3,282 mints) is dead");

            // The OVERSHOOT direction converges too: an estimate ABOVE the target closes at
            // 1 net tick per call (advance +1, slew −1, target +1).
            ClientTickEstimator overshoot = New();
            overshoot.EstimateSendTick(2000u, 0d);               // seeded at 2001
            uint low = 1990u;                                    // authority stepped DOWN 10
            for (int i = 1; i <= 12; i++)
            {
                low += 1;
                overshoot.AdvanceOneTick();
                overshoot.EstimateSendTick(low, 0d);
            }
            Assert.That(TickMath.Distance(
                    unchecked(low + 1u), overshoot.LastIssuedTick),
                Is.LessThanOrEqualTo(0),
                "an overshoot must not persist under the paired sequence");
        }
    }
}
