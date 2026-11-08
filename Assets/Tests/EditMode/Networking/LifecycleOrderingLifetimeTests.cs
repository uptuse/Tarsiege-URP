using NUnit.Framework;
using Tarsiege.Networking;
using Tarsiege.Simulation;
using Tarsiege.SimulationUnity;

namespace Tarsiege.Tests.Networking
{
    /// <summary>
    /// D-8 over a SESSION rather than over one entity.
    ///
    /// <para><c>LifecycleOrderingTests.CapacityIsFixedAndFailsClosed</c> pinned that the
    /// table is fixed and refuses when full, and that is still true and still tested. What
    /// nothing asked was how many identities may pass through a fixed table over a match.
    /// The answer was "capacity, ever" — a slot was taken on begin and released by nothing,
    /// so a dedicated server counted down from 2048 the moment it booted and then refused
    /// EVERY new identity, including a joining player's avatar, which latched the host fatal
    /// for the whole match. Every projectile a turret or a player fires is a distinct
    /// <c>EntityId</c>, so the countdown ran at the servers's total rate of fire and nothing
    /// logged it: only the refusals after zero were ever visible.</para>
    ///
    /// <para>These tests use only the surface that existed before the fix, deliberately, so
    /// they compile against the unfixed policy and fail as ASSERTIONS rather than as a
    /// build error.</para>
    /// </summary>
    [TestFixture]
    public sealed class LifecycleOrderingLifetimeTests
    {
        /// <summary>
        /// THE ONE THIS BUG NEEDED. Far more identities than the table can hold, each one
        /// begun and carried through the full declared chain, on a table of eight.
        ///
        /// <para>Against the unfixed policy this goes red on the NINTH identity, at
        /// <c>TryBegin</c>, with <c>DespawnOrderingViolation</c> — eight completed lives had
        /// consumed all eight slots and none of them was ever coming back.</para>
        /// </summary>
        [Test]
        public void ManyMoreLifetimesThanCapacityAllComplete()
        {
            const int capacity = 8;
            const int lifetimes = 5000;
            var policy = new LifecycleOrderingPolicy(capacity);

            for (int i = 1; i <= lifetimes; i++)
            {
                var entity = new EntityId((ulong)i);
                Assert.That(policy.TryBegin(entity, out SimDiagnosticCode code), Is.True,
                    $"identity {i} of {lifetimes} was refused with {code}: a table of " +
                    $"{capacity} bounds how many lives run AT ONCE, not how many a session " +
                    "may ever run");
                Assert.That(policy.TryEmitFinalState(entity, out _), Is.True);
                Assert.That(policy.TryEmitCommittedEffects(entity, out _), Is.True);
                Assert.That(policy.TryEmitDespawn(entity, out _), Is.True);
            }
        }

        /// <summary>
        /// Reclaim takes the LEAST-RECENTLY-COMPLETED generation, so the memory a table
        /// under pressure gives up is the oldest one it holds.
        /// </summary>
        [Test]
        public void ReclaimEvictsTheOldestCompletedGenerationFirst()
        {
            var policy = new LifecycleOrderingPolicy(2);
            var first = new EntityId(1);
            var second = new EntityId(2);
            var third = new EntityId(3);

            Complete(policy, first);
            Complete(policy, second);

            Assert.That(policy.TryBegin(third, out SimDiagnosticCode code), Is.True,
                $"a table holding only COMPLETED generations must have room: {code}");

            Assert.That(policy.TryGet(first, out _, out _), Is.False,
                "the oldest completed generation is the one given up");
            Assert.That(policy.TryGet(second, out uint secondGeneration,
                out LifecycleOrdinal secondLast), Is.True,
                "the newer completed generation is kept");
            Assert.That(secondGeneration, Is.EqualTo(1U));
            Assert.That(secondLast, Is.EqualTo(LifecycleOrdinal.Despawn));
            Assert.That(policy.TryGet(third, out _, out LifecycleOrdinal thirdLast), Is.True);
            Assert.That((byte)thirdLast, Is.Zero);
        }

        /// <summary>
        /// A LIVE generation is never the victim, at any pressure — which is what keeps
        /// reclaim from being a hole in the guard. The live identity here sits through two
        /// evictions and still refuses an out-of-order emission afterwards.
        /// </summary>
        [Test]
        public void ALiveGenerationIsNeverReclaimedAndStillRefusesAGap()
        {
            var policy = new LifecycleOrderingPolicy(2);
            var live = new EntityId(11);

            Assert.That(policy.TryBegin(live, out _), Is.True);
            Complete(policy, new EntityId(12));

            Assert.That(policy.TryBegin(new EntityId(13), out _), Is.True);
            Complete(policy, new EntityId(13));
            Assert.That(policy.TryBegin(new EntityId(14), out _), Is.True);

            Assert.That(policy.TryGet(live, out uint generation, out LifecycleOrdinal last),
                Is.True, "an unfinished generation survives every reclaim");
            Assert.That(generation, Is.EqualTo(1U));
            Assert.That((byte)last, Is.Zero);

            Assert.That(policy.TryEmitDespawn(live, out SimDiagnosticCode code), Is.False,
                "reclaim must not have loosened the chain for the identity it kept");
            Assert.That(code, Is.EqualTo(SimDiagnosticCode.DespawnOrderingViolation));
            Assert.That(policy.TryEmitFinalState(live, out _), Is.True);
        }

        /// <summary>
        /// GENUINE exhaustion — every slot holding a generation that has not finished —
        /// still fails closed, and the refusal clears the moment one of them completes.
        /// The first half of this passes against the unfixed policy too; that is the point,
        /// the fail-closed half is not what changed.
        /// </summary>
        [Test]
        public void ConcurrentExhaustionStillFailsClosed()
        {
            var policy = new LifecycleOrderingPolicy(2);
            var a = new EntityId(21);
            var b = new EntityId(22);
            var c = new EntityId(23);

            Assert.That(policy.TryBegin(a, out _), Is.True);
            Assert.That(policy.TryBegin(b, out _), Is.True);
            Assert.That(policy.TryBegin(c, out SimDiagnosticCode code), Is.False,
                "two unfinished lives fill a table of two");
            Assert.That(code, Is.EqualTo(SimDiagnosticCode.DespawnOrderingViolation));

            Assert.That(policy.TryEmitFinalState(a, out _), Is.True);
            Assert.That(policy.TryEmitCommittedEffects(a, out _), Is.True);
            Assert.That(policy.TryEmitDespawn(a, out _), Is.True);

            Assert.That(policy.TryBegin(c, out SimDiagnosticCode after), Is.True,
                $"one completed life is one slot back: {after}");
        }

        /// <summary>
        /// THE ID-REUSE HALF. A retained slot still refuses a generation older than the one
        /// it remembers, refuses that generation's late emissions, and — once the identity
        /// has been reused at a newer generation — refuses the previous generation's events
        /// outright. Reclaim churn all around it changes none of that, because the reused
        /// identity is LIVE and therefore not reclaimable.
        /// </summary>
        [Test]
        public void AStaleGenerationCannotRideARetainedSlot()
        {
            var policy = new LifecycleOrderingPolicy(8);
            var entity = new EntityId(42);

            Assert.That(policy.TryBegin(entity, 5U, out _), Is.True);
            Assert.That(policy.TryEmit(entity, 5U, LifecycleOrdinal.FinalState, out _), Is.True);
            Assert.That(policy.TryEmit(entity, 5U, LifecycleOrdinal.CommittedEffects, out _),
                Is.True);
            Assert.That(policy.TryEmit(entity, 5U, LifecycleOrdinal.Despawn, out _), Is.True);

            Assert.That(policy.TryBegin(entity, 3U, out SimDiagnosticCode older), Is.False,
                "a completed slot is not an open door: reuse must be wrap-safely NEWER");
            Assert.That(older, Is.EqualTo(SimDiagnosticCode.DespawnOrderingViolation));
            Assert.That(policy.TryEmit(entity, 3U, LifecycleOrdinal.FinalState, out _), Is.False);

            Assert.That(policy.TryBegin(entity, 6U, out _), Is.True);
            Assert.That(policy.TryEmit(entity, 5U, LifecycleOrdinal.FinalState,
                out SimDiagnosticCode stale), Is.False,
                "the previous generation's late event must not be applied to the new one");
            Assert.That(stale, Is.EqualTo(SimDiagnosticCode.DespawnOrderingViolation));

            // Enough churn to force reclaim many times over on a table of eight.
            for (int i = 100; i < 160; i++)
                Complete(policy, new EntityId((ulong)i));

            Assert.That(policy.TryGet(entity, out uint generation, out _), Is.True,
                "the live reused identity is never reclaimed");
            Assert.That(generation, Is.EqualTo(6U));
            Assert.That(policy.TryBegin(entity, 4U, out SimDiagnosticCode afterChurn), Is.False,
                "churn must not have laundered a stale generation into acceptance");
            Assert.That(afterChurn, Is.EqualTo(SimDiagnosticCode.DespawnOrderingViolation));
        }

        /// <summary>
        /// A completed generation stays READABLE while its slot is retained, and this is a
        /// regression guard rather than a new claim: <c>SimulationDamageEgress</c> exposes
        /// it as <c>HasCompletedDespawn</c>, and <c>CommittedDespawnExecutionSystem</c> uses
        /// that as the latch that stops it re-authorizing a removal it already performed.
        /// The naive shape of this fix — free the slot the instant Despawn lands — would
        /// pass every other test in this file and turn that latch permanently false, which
        /// re-fires <c>RequireDespawn</c> on a slot that no longer exists and latches the
        /// host fatal. Green before the fix and after it, on purpose.
        /// </summary>
        [Test]
        public void ACompletedGenerationStaysReadableForTheDespawnLatch()
        {
            var policy = new LifecycleOrderingPolicy(8);
            var egress = new SimulationDamageEgress(null, policy);
            var entity = new EntityId(71);

            Complete(policy, entity);

            Assert.That(egress.HasCompletedDespawn(entity), Is.True,
                "reclaim retains the completed generation; it does not erase it on arrival");
            Assert.That(policy.TryGetCurrent(entity, out uint generation, out byte ordinal),
                Is.True);
            Assert.That(generation, Is.EqualTo(1U));
            Assert.That(ordinal, Is.EqualTo((byte)LifecycleOrdinal.Despawn));
        }

        /// <summary>
        /// Idempotent repeat of the final ordinal survives other identities completing
        /// around it, as long as the table is not under pressure. Green before and after.
        /// </summary>
        [Test]
        public void RepeatedDespawnStaysIdempotentWhileTheSlotIsRetained()
        {
            var policy = new LifecycleOrderingPolicy(8);
            var entity = new EntityId(81);

            Complete(policy, entity);
            for (int i = 90; i < 94; i++)
                Complete(policy, new EntityId((ulong)i));

            Assert.That(policy.TryEmit(entity, 1U, LifecycleOrdinal.Despawn,
                out SimDiagnosticCode code), Is.True);
            Assert.That(code, Is.EqualTo(SimDiagnosticCode.None));
            Assert.That(policy.TryGetCurrent(entity, out _, out byte ordinal), Is.True);
            Assert.That(ordinal, Is.EqualTo((byte)LifecycleOrdinal.Despawn));
        }

        /// <summary>
        /// One identity through the whole declared chain, via the production overloads.
        /// Duplicated locally rather than shared with <c>LifecycleOrderingTests</c>: the
        /// Tests contract has no base class and inventing one mid-task is worse than four
        /// repeated lines.
        /// </summary>
        static void Complete(LifecycleOrderingPolicy policy, EntityId entity)
        {
            policy.TryBegin(entity, out _);
            policy.TryEmitFinalState(entity, out _);
            policy.TryEmitCommittedEffects(entity, out _);
            policy.TryEmitDespawn(entity, out _);
        }
    }
}
