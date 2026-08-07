using NUnit.Framework;
using Tarsiege.Simulation;
using EntityId = Tarsiege.Simulation.EntityId;

namespace Tarsiege.Tests
{
    /// <summary>
    /// D-pre — the phantom-kill-feed eviction mechanism (charter §2, §5 precondition 1).
    ///
    /// <para>The defect, from the tree rather than from memory: <c>Promote</c> is purely
    /// time-gated, the log is deliberately not captured/restored, and no eviction API
    /// existed — so a rollback that discarded a predicted death left the
    /// <c>ObjectDestroyed</c> it had already recorded sitting pending, and the frontier
    /// passing its tick promoted it. The kill feed fired for a death that did not happen.
    /// Latent while the only authority is a server that never predicts; live the moment
    /// D-3 lands prediction, which is why it is built now.</para>
    ///
    /// <para>The argued design is in <c>docs/proposed/phase-d-pre/EVICTION_NOTE.md</c>.
    /// What matters here is that the fixture asserts BOTH halves — see
    /// <see cref="ALegitimateReRecordAfterEvictionStillPromotes"/>, which is the assertion
    /// that fails against the naive implementation that drops the pending event but leaves
    /// its dedup key registered.</para>
    /// </summary>
    public sealed class DPreCommittedEventEvictionTests
    {
        static SimulationEvent Event(ulong source, ulong tick, ulong sequence, ushort ordinal)
        {
            SimulationEventKey key = SimulationEventKeys.Create(
                new EntityId(source),
                new SimTick(tick),
                SimulationEventStream.ServerAuthoritative,
                sequence,
                ordinal);
            return new SimulationEvent(
                key,
                SimulationEventType.ObjectDestroyed,
                SimulationEffectLayer.CommittedEffect,
                new byte[] { 1, 2, 3, 4 });
        }

        static CommittedEventLog Log() => new CommittedEventLog();

        [Test]
        public void AMispredictedEventEvictedOverARolledBackRangeNEVERPromotes()
        {
            CommittedEventLog log = Log();

            // Three deaths recorded ahead of the frontier — the predicting peer's optimism.
            for (ulong tick = 11UL; tick <= 13UL; tick++)
                Assert.That(
                    log.Record(Event(100UL + tick, tick, tick, 0), new SimTick(13UL),
                        SimulationExecutionMode.Live).Accepted,
                    Is.True, "tick " + tick + " must be accepted before it can be evicted");

            Assert.That(log.PendingCount, Is.EqualTo(3),
                "a zero pending count would make every assertion below vacuous");
            int keysBefore = log.RetainedKeyCount;
            Assert.That(keysBefore, Is.GreaterThanOrEqualTo(3));

            // The rollback restores to tick 10: everything after it never happened.
            int evicted = log.EvictPendingAfter(new SimTick(10UL));

            Assert.That(evicted, Is.EqualTo(3));
            Assert.That(log.PendingCount, Is.Zero);
            Assert.That(log.RetainedKeyCount, Is.EqualTo(keysBefore - 3),
                "the KEY must be released with the event, not only the queue entry");

            // THE PHANTOM-KILL-FEED ASSERTION. The frontier now sweeps well past every
            // evicted tick — the exact condition that used to promote them.
            log.AdvanceFrontier(new SimTick(40UL));
            log.Promote();

            Assert.That(log.ReadyCount, Is.Zero,
                "a mispredicted death must never reach the commit adapter");
            Assert.That(log.TryDequeueCommitted(out _), Is.False,
                "and the drain must yield nothing at all");
        }

        /// <summary>
        /// THE ASSERTION THAT FAILS AGAINST THE NAIVE IMPLEMENTATION. Dropping the pending
        /// event but leaving its dedup key registered makes the corrected replay's
        /// re-recorded event look like a retransmission: suppressed as a duplicate, never
        /// promoted. The mispredicted line would be "fixed" by silencing the real one — no
        /// error, no counter, one missing kill.
        /// </summary>
        [Test]
        public void ALegitimateReRecordAfterEvictionStillPromotes()
        {
            CommittedEventLog log = Log();
            SimulationEvent death = Event(777UL, 12UL, 12UL, 0);

            Assert.That(
                log.Record(death, new SimTick(12UL), SimulationExecutionMode.Live).Accepted,
                Is.True);
            Assert.That(log.EvictPendingAfter(new SimTick(10UL)), Is.EqualTo(1));

            // The replay re-runs the corrected tick and produces the SAME event — same key,
            // same type, same payload. It must be accepted, not suppressed.
            CommittedEventOutcome again =
                log.Record(death, new SimTick(12UL), SimulationExecutionMode.Live);

            Assert.That(again.Decision, Is.Not.EqualTo(CommittedEventDecision.DuplicateSuppressed),
                "the evicted key was not released, so the corrected replay was silenced");
            Assert.That(again.Accepted, Is.True, again.Code);

            log.AdvanceFrontier(new SimTick(12UL));
            Assert.That(log.ReadyCount, Is.EqualTo(1));
            Assert.That(log.TryDequeueCommitted(out SimulationEvent drained), Is.True);
            Assert.That(drained.Key, Is.EqualTo(death.Key));
            Assert.That(log.TryDequeueCommitted(out _), Is.False, "exactly once, not twice");
        }

        [Test]
        public void EvictionSparesEventsAtOrBeforeTheRestoreTick()
        {
            CommittedEventLog log = Log();
            SimulationEvent kept = Event(1UL, 10UL, 10UL, 0);      // AT the restore tick
            SimulationEvent older = Event(2UL, 9UL, 9UL, 0);       // before it
            SimulationEvent dropped = Event(3UL, 11UL, 11UL, 0);   // after it

            foreach (SimulationEvent e in new[] { older, kept, dropped })
                Assert.That(log.Record(e, new SimTick(11UL), SimulationExecutionMode.Live).Accepted,
                    Is.True);

            // STRICTLY after: an event keyed AT the restore tick was caused by a tick the
            // rollback KEEPS, so evicting it would drop a death that really happened.
            Assert.That(log.EvictPendingAfter(new SimTick(10UL)), Is.EqualTo(1));
            Assert.That(log.PendingCount, Is.EqualTo(2));

            log.AdvanceFrontier(new SimTick(30UL));
            log.Promote();
            Assert.That(log.ReadyCount, Is.EqualTo(2));

            var drainedKeys = new System.Collections.Generic.List<SimulationEventKey>();
            while (log.TryDequeueCommitted(out SimulationEvent e)) drainedKeys.Add(e.Key);
            // Contains(item) rather than Does.Contain: NUnit's constraint resolves to the
            // STRING overload for a list of structs and will not compile.
            Assert.That(drainedKeys.Contains(older.Key), Is.True, "the pre-restore death stands");
            Assert.That(drainedKeys.Contains(kept.Key), Is.True, "and so does the one AT the restore tick");
            Assert.That(drainedKeys.Contains(dropped.Key), Is.False, "the rolled-back one must not");
        }

        [Test]
        public void EvictionLeavesAlreadyPromotedEventsAlone()
        {
            CommittedEventLog log = Log();
            SimulationEvent committed = Event(5UL, 8UL, 8UL, 0);
            Assert.That(log.Record(committed, new SimTick(8UL), SimulationExecutionMode.Live).Accepted,
                Is.True);

            log.AdvanceFrontier(new SimTick(8UL));
            Assert.That(log.ReadyCount, Is.EqualTo(1), "it must be READY before this test means anything");

            // A rollback can never target a tick before the frontier — the invariant
            // DeathCommitment.CanCommitDespawn rests on — so this call is defensive. It must
            // not un-commit history: that is ResetToBaseline's job, and it says so in its name.
            Assert.That(log.EvictPendingAfter(new SimTick(1UL)), Is.Zero);
            Assert.That(log.ReadyCount, Is.EqualTo(1));
            Assert.That(log.TryDequeueCommitted(out _), Is.True);
        }

        [Test]
        public void EvictingNothingIsCheapAndHonest()
        {
            CommittedEventLog log = Log();
            Assert.That(log.EvictPendingAfter(new SimTick(100UL)), Is.Zero);
            Assert.That(log.PendingCount, Is.Zero);
            Assert.That(log.RetainedKeyCount, Is.Zero);
            Assert.That(log.Frontier.Value, Is.Zero, "eviction must not move the frontier");
        }
    }
}
