using System;
using NUnit.Framework;
using Tarsiege.Simulation;

namespace Tarsiege.Tests.Simulation
{
    /// <summary>
    /// D-3 M1 — <see cref="OwnerPredictionHistory"/>.
    ///
    /// <para>Two properties carry most of the weight. <b>The ring's tag check</b>: a modulo ring
    /// returns a plausible state from a previous lap unless the stored tick is compared, and a
    /// plausible-but-wrong prediction is precisely the failure nothing downstream catches.
    /// <b>OQ-4's degradation</b>: under sustained ~150 ms both B1 matrices measured a client shut
    /// out of the authoritative simulation, and the ruled behaviour is drop-oldest + report +
    /// degraded — <b>never</b> a refusal of the owner's own input.</para>
    /// </summary>
    [TestFixture]
    public class D3OwnerPredictionHistoryTests
    {
        static PlayerCommand Command(uint tick, ushort sequence) =>
            new PlayerCommand(tick, sequence, 0, 0, 0, 0, CommandButton.None, 0);

        static PlayerMovementState State(float x)
        {
            var s = default(PlayerMovementState);
            s.Position = new SimVec3(x, 0f, 0f);
            return s;
        }

        static void Fill(OwnerPredictionHistory history, uint firstTick, int count)
        {
            for (int i = 0; i < count; i++)
            {
                uint t = unchecked(firstTick + (uint)i);
                history.Append(t, Command(t, (ushort)i), State(i));
            }
        }

        [Test]
        public void CapacityIsTheProtocolConstantAndIsNotRedeclared()
        {
            var history = new OwnerPredictionHistory();
            Assert.AreEqual((int)SimulationProtocol.CommandHistoryTicks, history.Capacity,
                "§C2 owns the history size; a local constant would agree until one of them was tuned");
            Assert.AreEqual(0, history.Capacity & (history.Capacity - 1),
                "the ring's continuity across the uint wrap depends on a power-of-two capacity");
        }

        [Test]
        public void EmptyHistoryReportsEmptyRatherThanTickZero()
        {
            var history = new OwnerPredictionHistory();
            Assert.IsTrue(history.IsEmpty);
            Assert.AreEqual(0, history.Count);
            Assert.IsFalse(history.Contains(0u), "tick 0 is a legal tick, not a sentinel for empty");
            Assert.AreEqual(0, history.CountTicksAfter(0u));
        }

        [Test]
        public void AppendThenLookupRoundTripsBothHalves()
        {
            var history = new OwnerPredictionHistory();
            Fill(history, 100u, 10);

            Assert.AreEqual(10, history.Count);
            Assert.AreEqual(109u, history.NewestTick);
            Assert.AreEqual(100u, history.OldestTick);

            Assert.IsTrue(history.TryGetSlot(105u, out PlayerCommand command, out PlayerMovementState state));
            Assert.AreEqual(105u, command.Tick);
            Assert.AreEqual((ushort)5, command.Sequence);
            Assert.AreEqual(5f, state.Position.X);

            Assert.IsTrue(history.TryGetSequence(105u, out ushort sequence));
            Assert.AreEqual((ushort)5, sequence);

            Assert.IsFalse(history.TryGetSlot(99u, out _, out _));
            Assert.IsFalse(history.TryGetSlot(110u, out _, out _));
        }

        [Test]
        public void AppendIsStrictlyOneForwardAndThrowsOnGapOrRepeat()
        {
            var history = new OwnerPredictionHistory();
            history.Append(50u, Command(50u, 1), State(0f));

            Assert.Throws<InvalidOperationException>(
                () => history.Append(52u, Command(52u, 2), State(0f)),
                "a gap would leave a hole the replay walk cannot cross");
            Assert.Throws<InvalidOperationException>(
                () => history.Append(50u, Command(50u, 2), State(0f)),
                "a repeat would silently discard a prediction");
        }

        [Test]
        public void RewriteReplacesTheStateAndNeverTheCommand()
        {
            var history = new OwnerPredictionHistory();
            Fill(history, 10u, 4);

            Assert.IsTrue(history.Rewrite(12u, State(99f)));
            Assert.IsTrue(history.TryGetSlot(12u, out PlayerCommand command, out PlayerMovementState state));
            Assert.AreEqual(99f, state.Position.X, "the replayed prediction must be recorded");
            Assert.AreEqual((ushort)2, command.Sequence,
                "the command is what the server was sent; re-deriving it would make the replay a different experiment");

            Assert.IsFalse(history.Rewrite(9u, State(1f)), "a tick that is not retained is not rewritten");
        }

        /// <summary>
        /// The failure mode a modulo ring has and a head/tail ring does not: without comparing the
        /// stored tick, a lookup one full lap stale returns a plausible state from the previous lap.
        /// </summary>
        [Test]
        public void ContainsRejectsAStaleSlotFromThePreviousLapOfTheRing()
        {
            var history = new OwnerPredictionHistory();
            int capacity = history.Capacity;
            Fill(history, 0u, capacity + 5);

            Assert.IsTrue(history.Contains((uint)capacity));
            Assert.IsFalse(history.Contains(0u),
                "tick 0 shares a slot with tick Capacity and must not resolve after being lapped");
            Assert.IsFalse(history.TryGetPredictedState(4u, out _));
            Assert.AreEqual(capacity, history.Count, "the ring saturates at Capacity, it does not grow");
        }

        [Test]
        public void RingIsContinuousAcrossTheUIntWrap()
        {
            var history = new OwnerPredictionHistory();
            uint start = uint.MaxValue - 4u;
            Fill(history, start, 10);

            Assert.AreEqual(4u, history.NewestTick, "the newest tick wrapped past uint.MaxValue");
            Assert.AreEqual(start, history.OldestTick);
            for (int i = 0; i < 10; i++)
                Assert.IsTrue(history.Contains(unchecked(start + (uint)i)),
                    "every tick appended across the wrap must still resolve");
            Assert.AreEqual(5, history.CountTicksAfter(uint.MaxValue),
                "the replay-set size must be computed wrap-safely, through TickMath");
        }

        [Test]
        public void CountTicksAfterIsTheReplaySetSize()
        {
            var history = new OwnerPredictionHistory();
            Fill(history, 200u, 20);

            Assert.AreEqual(0, history.CountTicksAfter(219u), "the newest tick has nothing after it");
            Assert.AreEqual(0, history.CountTicksAfter(300u), "a tick ahead of the history replays nothing");
            Assert.AreEqual(5, history.CountTicksAfter(214u));
            Assert.AreEqual(history.Count, history.CountTicksAfter(1u),
                "a tick older than everything retained saturates at Count, never above it");
        }

        [Test]
        public void ResetClearsTheSlotsThemselvesAndTheAcknowledgement()
        {
            var history = new OwnerPredictionHistory();
            Fill(history, 0u, 40);
            history.Acknowledge(20u);
            history.Reset();

            Assert.IsTrue(history.IsEmpty);
            Assert.IsFalse(history.HasAcknowledged);
            Assert.IsFalse(history.IsDegraded);

            // A stale slot surviving Reset would resurrect a pre-snap prediction one full lap
            // later, presenting as a single inexplicable correction long after its cause.
            uint lapped = (uint)history.Capacity + 10u;
            Fill(history, lapped, 3);
            Assert.IsFalse(history.Contains(10u), "a pre-reset slot must not resolve after the ring laps");
        }

        // ── OQ-4 ─────────────────────────────────────────────────────────────────────────────

        [Test]
        public void AnOwnerThatHasNeverBeenAcknowledgedIsNotDegraded()
        {
            var history = new OwnerPredictionHistory();
            Fill(history, 0u, history.Capacity * 2);

            Assert.IsFalse(history.HasAcknowledged);
            Assert.IsFalse(history.IsDegraded,
                "before the first correction everything is un-acked; calling that degraded would " +
                "report a shutout for every client that has merely just spawned");
            Assert.AreEqual(0, history.UnackedTicks);
            Assert.AreEqual(0L, history.UnackedOverflowCount);
        }

        [Test]
        public void AFrozenAcknowledgementDegradesAndReportsButNeverRefuses()
        {
            var history = new OwnerPredictionHistory();
            history.Append(0u, Command(0u, 0), State(0f));
            history.Acknowledge(0u);

            int capacity = history.Capacity;
            Assert.DoesNotThrow(() =>
            {
                for (uint t = 1u; t <= (uint)(capacity * 2); t++)
                    history.Append(t, Command(t, (ushort)t), State(t));
            }, "a shut-out client must go on predicting its own avatar — the ring never refuses its owner");

            Assert.IsTrue(history.IsDegraded, "the un-acked span has reached Capacity");
            Assert.AreEqual(capacity, history.UnackedTicks);
            Assert.Greater(history.UnackedOverflowCount, 0L,
                "dropping an un-acked prediction must be counted, not silent");
            Assert.AreEqual(capacity, history.Count, "drop-oldest: the ring does not grow");
        }

        [Test]
        public void AcknowledgementCatchingUpClearsTheDegradedState()
        {
            var history = new OwnerPredictionHistory();
            history.Append(0u, Command(0u, 0), State(0f));
            history.Acknowledge(0u);
            for (uint t = 1u; t <= (uint)(history.Capacity + 20); t++)
                history.Append(t, Command(t, (ushort)t), State(t));

            Assert.IsTrue(history.IsDegraded);
            long overflowsWhileFrozen = history.UnackedOverflowCount;

            history.Acknowledge(history.NewestTick);
            Assert.IsFalse(history.IsDegraded, "degradation is a live state, not a latch");
            Assert.AreEqual(0, history.UnackedTicks);
            Assert.AreEqual(overflowsWhileFrozen, history.UnackedOverflowCount,
                "the overflow tally is cumulative evidence and does not un-count itself");
        }

        /// <summary>
        /// M3's OQ-4 wiring. The drain is a DELTA, not a level: under sustained impairment an
        /// emitter reporting the level would re-report the same backlog 60 times a second and make
        /// the rate a function of how often anyone looked. "The parts sum to the whole" is the one
        /// property a drain can silently lose, so it is the property asserted.
        /// </summary>
        [Test]
        public void TheOverflowReportDrainsAndItsPartsSumToTheCumulativeTotal()
        {
            var history = new OwnerPredictionHistory();
            history.Append(0u, Command(0u, 0), State(0f));
            history.Acknowledge(0u);

            Assert.IsFalse(history.TryTakeOverflowReport(out int none),
                           "nothing dropped yet, so there is nothing to report");
            Assert.AreEqual(0, none);

            long summed = 0;
            for (uint t = 1u; t <= (uint)(history.Capacity * 2); t++)
            {
                history.Append(t, Command(t, (ushort)t), State(t));
                if (t % 16u == 0u && history.TryTakeOverflowReport(out int dropped))
                {
                    Assert.Greater(dropped, 0, "a true report must carry a positive count");
                    summed += dropped;
                }
            }
            if (history.TryTakeOverflowReport(out int tail)) summed += tail;

            Assert.AreEqual(history.UnackedOverflowCount, summed,
                            "the drained deltas must integrate to the cumulative counter exactly");
            Assert.IsFalse(history.TryTakeOverflowReport(out _),
                           "a drained report does not re-report itself");
        }

        [Test]
        public void TheOverflowCodeIsTheAppendedMemberAndItsRegisteredString()
        {
            Assert.AreEqual(30, (int)SimDiagnosticCode.PredictionHistoryOverflow);
            Assert.AreEqual("prediction_unacked_overflow",
                            SimDiagnosticCodes.ToRegisteredCode(SimDiagnosticCode.PredictionHistoryOverflow));
        }

        [Test]
        public void AcknowledgeIsMonotoneAndWrapSafe()
        {
            var history = new OwnerPredictionHistory();
            Fill(history, 0u, 30);

            history.Acknowledge(20u);
            history.Acknowledge(10u);
            Assert.AreEqual(20u, history.AcknowledgedTick,
                "a reordered correction must not make retained predictions look un-acked again");

            history.Acknowledge(25u);
            Assert.AreEqual(25u, history.AcknowledgedTick);
        }
    }
}
