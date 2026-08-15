using NUnit.Framework;
using Tarsiege.Networking;
using Tarsiege.Simulation;

namespace Tarsiege.Tests.Networking
{
    [TestFixture]
    public sealed class LifecycleOrderingTests
    {
        static readonly EntityId Entity = new EntityId(42);

        [Test]
        public void FinalStatePrecedesCommittedEffectsWhichPrecedeDespawn()
        {
            var policy = new LifecycleOrderingPolicy();
            Assert.That(policy.TryBegin(Entity, 1, out _), Is.True);
            Assert.That(policy.TryEmit(Entity, 1, LifecycleOrdinal.FinalState, out _), Is.True);
            Assert.That(policy.TryEmit(Entity, 1, LifecycleOrdinal.CommittedEffects, out _), Is.True);
            Assert.That(policy.TryEmit(Entity, 1, LifecycleOrdinal.Despawn, out _), Is.True);
            Assert.That(policy.TryGet(Entity, out _, out LifecycleOrdinal last), Is.True);
            Assert.That(last, Is.EqualTo(LifecycleOrdinal.Despawn));
        }

        [TestCase(LifecycleOrdinal.CommittedEffects)]
        [TestCase(LifecycleOrdinal.Despawn)]
        public void OutOfOrderEmissionIsRejectedWithACode(LifecycleOrdinal first)
        {
            var policy = new LifecycleOrderingPolicy();
            policy.TryBegin(Entity, 1, out _);
            Assert.That(policy.TryEmit(Entity, 1, first, out SimDiagnosticCode code), Is.False);
            Assert.That(code, Is.EqualTo(SimDiagnosticCode.DespawnOrderingViolation));
            Assert.That(policy.TryGet(Entity, out _, out LifecycleOrdinal last), Is.True);
            Assert.That((byte)last, Is.Zero, "a refusal must not silently advance or reorder");
        }

        [Test]
        public void RepeatedStagesAndDespawnAreIdempotent()
        {
            var policy = Complete();
            Assert.That(policy.TryEmit(Entity, 1, LifecycleOrdinal.Despawn, out var code), Is.True);
            Assert.That(code, Is.EqualTo(SimDiagnosticCode.None));
        }

        [Test]
        public void PooledRespawnKeepsIdentityAndStartsANewerGeneration()
        {
            var policy = Complete();
            Assert.That(policy.TryBegin(Entity, 2, out _), Is.True);
            Assert.That(policy.TryGet(Entity, out uint generation, out LifecycleOrdinal last), Is.True);
            Assert.That(generation, Is.EqualTo(2));
            Assert.That((byte)last, Is.Zero);
            Assert.That(policy.TryEmit(Entity, 2, LifecycleOrdinal.FinalState, out _), Is.True);
        }

        [Test]
        public void RespawnBeforeCommittedDespawnIsRejected()
        {
            var policy = new LifecycleOrderingPolicy();
            policy.TryBegin(Entity, 1, out _);
            policy.TryEmit(Entity, 1, LifecycleOrdinal.FinalState, out _);
            Assert.That(policy.TryBegin(Entity, 2, out SimDiagnosticCode code), Is.False);
            Assert.That(code, Is.EqualTo(SimDiagnosticCode.DespawnOrderingViolation));
        }

        [Test]
        public void WrongGenerationCannotAdvanceTheActiveSequence()
        {
            var policy = new LifecycleOrderingPolicy();
            policy.TryBegin(Entity, 7, out _);
            Assert.That(policy.TryEmit(Entity, 8, LifecycleOrdinal.FinalState,
                out SimDiagnosticCode code), Is.False);
            Assert.That(code, Is.EqualTo(SimDiagnosticCode.DespawnOrderingViolation));
        }

        [Test]
        public void CapacityIsFixedAndFailsClosed()
        {
            var policy = new LifecycleOrderingPolicy(1);
            Assert.That(policy.TryBegin(Entity, 1, out _), Is.True);
            Assert.That(policy.TryBegin(new EntityId(43), 1, out SimDiagnosticCode code), Is.False);
            Assert.That(code, Is.EqualTo(SimDiagnosticCode.DespawnOrderingViolation));
            Assert.That(policy.Capacity, Is.EqualTo(1));
        }

        [Test]
        public void EnumValuesAreAppendOnlyContractValues()
        {
            Assert.That((byte)LifecycleOrdinal.FinalState, Is.EqualTo(1));
            Assert.That((byte)LifecycleOrdinal.CommittedEffects, Is.EqualTo(2));
            Assert.That((byte)LifecycleOrdinal.Despawn, Is.EqualTo(3));
        }


        [Test]
        public void ProductionOverloadsAdvanceCurrentGenerationAndReuseAfterDespawn()
        {
            var policy = new LifecycleOrderingPolicy();
            Assert.That(policy.TryBegin(Entity, out _), Is.True);
            Assert.That(policy.TryEmitFinalState(Entity, out _), Is.True);
            Assert.That(policy.TryEmitCommittedEffects(Entity, out _), Is.True);
            Assert.That(policy.TryEmitDespawn(Entity, out _), Is.True);
            Assert.That(
                policy.TryGetCurrent(Entity, out uint firstGeneration, out byte firstOrdinal),
                Is.True);
            Assert.That(firstGeneration, Is.EqualTo(1U));
            Assert.That(firstOrdinal, Is.EqualTo((byte)LifecycleOrdinal.Despawn));

            Assert.That(policy.TryBegin(Entity, out _), Is.True);
            Assert.That(
                policy.TryGetCurrent(Entity, out uint secondGeneration, out byte secondOrdinal),
                Is.True);
            Assert.That(secondGeneration, Is.EqualTo(2U));
            Assert.That(secondOrdinal, Is.Zero);
        }

        [Test]
        public void ProductionOverloadsRefuseSkippingFinalState()
        {
            var policy = new LifecycleOrderingPolicy();
            Assert.That(policy.TryBegin(Entity, out _), Is.True);
            Assert.That(
                policy.TryEmitCommittedEffects(
                    Entity, out SimDiagnosticCode code),
                Is.False);
            Assert.That(code, Is.EqualTo(SimDiagnosticCode.DespawnOrderingViolation));
        }

        static LifecycleOrderingPolicy Complete()
        {
            var policy = new LifecycleOrderingPolicy();
            policy.TryBegin(Entity, 1, out _);
            policy.TryEmit(Entity, 1, LifecycleOrdinal.FinalState, out _);
            policy.TryEmit(Entity, 1, LifecycleOrdinal.CommittedEffects, out _);
            policy.TryEmit(Entity, 1, LifecycleOrdinal.Despawn, out _);
            return policy;
        }
    }
}
