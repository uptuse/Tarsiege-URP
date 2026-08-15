using NUnit.Framework;
using Tarsiege.Networking;
using Tarsiege.Simulation;

namespace Tarsiege.Tests.Networking
{
    public sealed class BaselineStoreTests
    {
        static readonly int[] Sizes = { 2, 1, 3, 2, 1, 2, 3 };
        static readonly EntityId Entity = new EntityId(41);

        static byte[][] Components(byte seed = 10)
        {
            var payloads = new byte[Sizes.Length][];
            for (int component = 0; component < payloads.Length; component++)
            {
                payloads[component] = new byte[Sizes[component]];
                for (int i = 0; i < payloads[component].Length; i++)
                    payloads[component][i] = (byte)(seed + component * 7 + i);
            }
            return payloads;
        }

        static EntityBaselineFullData Full(
            uint generation = 1,
            uint tick = 100,
            byte seed = 10,
            ulong layout = 0x1234UL,
            EntityId? entity = null) =>
            new EntityBaselineFullData(
                entity ?? Entity, generation, tick, layout, 7001,
                new uint[] { 101, 102 }, Components(seed));

        static EntityBaselineDeltaData Delta(
            uint tick,
            uint baselineTick = 100,
            uint generation = 1,
            ulong layout = 0x1234UL,
            byte mask = 0x04,
            byte[][] payloads = null,
            EntityId? entity = null) =>
            new EntityBaselineDeltaData(
                entity ?? Entity, generation, tick, baselineTick, layout, mask,
                payloads ?? new[] { new byte[] { 90, 91, 92 } });

        [Test]
        public void DeltaBeforeSpawn_IsRejectedWithBaselineMissing()
        {
            var store = new EntityBaselineStore(2, Sizes);

            EntityBaselineStageResult result = store.TryStageDelta(Delta(101), 101);

            Assert.That(result.Accepted, Is.False);
            Assert.That(result.Published, Is.False);
            Assert.That(result.Code, Is.EqualTo(SimDiagnosticCode.BaselineMissing));
            Assert.That(store.TryGet(Entity, out _), Is.False);
        }

        [Test]
        public void FullThenSparseDelta_MergesCompleteSnapshotAtomically()
        {
            var store = new EntityBaselineStore(2, Sizes);
            byte[][] original = Components();
            Assert.That(store.TryStageFull(Full()).Published, Is.True);

            EntityBaselineStageResult result = store.TryStageDelta(
                Delta(101, mask: 0x12, payloads: new[]
                {
                    new byte[] { 80 },
                    new byte[] { 81 }
                }), 101);

            Assert.That(result.Published, Is.True);
            Assert.That(result.Code, Is.EqualTo(SimDiagnosticCode.None));
            Assert.That(store.TryGet(Entity, out EntityBaselineSnapshot snapshot), Is.True);
            Assert.That(snapshot.FullBaselineTick, Is.EqualTo(100));
            Assert.That(snapshot.LastStateTick, Is.EqualTo(101));
            Assert.That(snapshot.GetComponentPayload(0), Is.EqualTo(original[0]));
            Assert.That(snapshot.GetComponentPayload(1), Is.EqualTo(new byte[] { 80 }));
            Assert.That(snapshot.GetComponentPayload(4), Is.EqualTo(new byte[] { 81 }));
            Assert.That(snapshot.GetComponentPayload(6), Is.EqualTo(original[6]));
        }

        [Test]
        public void RejectedDelta_LeavesEveryStoredByteAndMetadataUnchanged()
        {
            var store = new EntityBaselineStore(1, Sizes);
            store.TryStageFull(Full());
            store.TryGet(Entity, out EntityBaselineSnapshot before);

            var cases = new[]
            {
                Delta(101, generation: 2),
                Delta(101, baselineTick: 99),
                Delta(101, layout: 0x9999UL),
                Delta(101, mask: 0x80, payloads: new[] { new byte[] { 1 } }),
                Delta(101, mask: 0x04, payloads: new[] { new byte[] { 1 } }),
                Delta(102)
            };

            for (int i = 0; i < cases.Length; i++)
            {
                uint latestAllowedTick = i == cases.Length - 1 ? 101u : 101u;
                EntityBaselineStageResult rejected =
                    store.TryStageDelta(cases[i], latestAllowedTick);
                Assert.That(rejected.Accepted, Is.False, "case " + i);
                Assert.That(rejected.Code, Is.EqualTo(SimDiagnosticCode.BaselineInvalid),
                    "case " + i);
            }

            store.TryGet(Entity, out EntityBaselineSnapshot after);
            AssertSnapshotsEqual(before, after);
        }

        [Test]
        public void BaselineApplicationAndDeltaRepeat_AreIdempotent()
        {
            var store = new EntityBaselineStore(1, Sizes);
            EntityBaselineFullData full = Full();

            Assert.That(store.TryStageFull(full).Published, Is.True);
            EntityBaselineStageResult repeatedFull = store.TryStageFull(full);
            Assert.That(repeatedFull.Idempotent, Is.True);

            EntityBaselineDeltaData delta = Delta(101);
            Assert.That(store.TryStageDelta(delta, 101).Published, Is.True);
            EntityBaselineStageResult repeatedDelta = store.TryStageDelta(delta, 101);
            Assert.That(repeatedDelta.Idempotent, Is.True);
            Assert.That(store.TryGet(Entity, out EntityBaselineSnapshot snapshot), Is.True);
            Assert.That(snapshot.LastStateTick, Is.EqualTo(101));
        }

        [Test]
        public void SameTickDifferentBytesAndStaleOrAmbiguousTicks_AreRejected()
        {
            var store = new EntityBaselineStore(1, Sizes);
            store.TryStageFull(Full(tick: uint.MaxValue - 1));
            Assert.That(store.TryStageDelta(
                Delta(uint.MaxValue, baselineTick: uint.MaxValue - 1), uint.MaxValue).Published,
                Is.True);

            Assert.That(store.TryStageDelta(
                Delta(uint.MaxValue, baselineTick: uint.MaxValue - 1,
                    payloads: new[] { new byte[] { 1, 2, 3 } }), uint.MaxValue).Code,
                Is.EqualTo(SimDiagnosticCode.BaselineInvalid));
            Assert.That(store.TryStageDelta(
                Delta(uint.MaxValue - 1, baselineTick: uint.MaxValue - 1), uint.MaxValue).Code,
                Is.EqualTo(SimDiagnosticCode.BaselineInvalid));
            Assert.That(store.TryStageDelta(
                Delta(0x7fffffff, baselineTick: uint.MaxValue - 1), 0x7fffffff).Code,
                Is.EqualTo(SimDiagnosticCode.BaselineInvalid));
        }

        [Test]
        public void FutureDelta_IsRejectedBeforePublish()
        {
            var store = new EntityBaselineStore(1, Sizes);
            store.TryStageFull(Full());

            EntityBaselineStageResult result = store.TryStageDelta(Delta(102), 101);

            Assert.That(result.Code, Is.EqualTo(SimDiagnosticCode.BaselineInvalid));
            store.TryGet(Entity, out EntityBaselineSnapshot snapshot);
            Assert.That(snapshot.LastStateTick, Is.EqualTo(100));
        }

        [Test]
        public void NewerGenerationOrFullTickWins_OlderAndConflictingRepeatsReject()
        {
            var store = new EntityBaselineStore(1, Sizes);
            Assert.That(store.TryStageFull(Full()).Published, Is.True);
            Assert.That(store.TryStageFull(Full(tick: 99)).Accepted, Is.False);
            Assert.That(store.TryStageFull(Full(seed: 11)).Accepted, Is.False);
            Assert.That(store.TryStageFull(Full(tick: 102)).Published, Is.True);
            Assert.That(store.TryStageFull(Full(generation: 2, tick: 1, seed: 20)).Published, Is.True);
            Assert.That(store.TryStageFull(Full(generation: 1, tick: 103)).Accepted, Is.False);

            store.TryGet(Entity, out EntityBaselineSnapshot snapshot);
            Assert.That(snapshot.Generation, Is.EqualTo(2));
            Assert.That(snapshot.FullBaselineTick, Is.EqualTo(1));
            Assert.That(snapshot.GetComponentPayload(0), Is.EqualTo(new byte[] { 20, 21 }));
        }

        [Test]
        public void StoreCapacityIsFixed_AndIngressArraysCannotMutatePublishedBytes()
        {
            var store = new EntityBaselineStore(1, Sizes);
            byte[][] payloads = Components();
            uint[] weapons = { 101, 102 };
            var full = new EntityBaselineFullData(
                Entity, 1, 100, 0x1234, 7001, weapons, payloads);
            Assert.That(store.TryStageFull(full).Published, Is.True);

            payloads[0][0] = 255;
            weapons[0] = 999;
            store.TryGet(Entity, out EntityBaselineSnapshot firstRead);
            byte[] exposed = firstRead.GetComponentPayload(0);
            exposed[0] = 254;
            store.TryGet(Entity, out EntityBaselineSnapshot secondRead);
            Assert.That(secondRead.GetComponentPayload(0), Is.EqualTo(new byte[] { 10, 11 }));
            Assert.That(secondRead.GetWeaponContentId(0), Is.EqualTo(101));

            EntityBaselineStageResult overflow = store.TryStageFull(
                Full(entity: new EntityId(42)));
            Assert.That(overflow.Accepted, Is.False);
            Assert.That(overflow.Code, Is.EqualTo(SimDiagnosticCode.BaselineInvalid));
        }

        [Test]
        public void SparseDeltaRequiresExactSelectedPayloadCountAndCanonicalLengths()
        {
            var store = new EntityBaselineStore(1, Sizes);
            store.TryStageFull(Full());

            Assert.That(store.TryStageDelta(
                Delta(101, mask: 0x05, payloads: new[] { new byte[] { 1, 2 } }), 101).Accepted,
                Is.False);
            Assert.That(store.TryStageDelta(
                Delta(101, mask: 0x05, payloads: new[]
                {
                    new byte[] { 1, 2 }, new byte[] { 3, 4 }
                }), 101).Accepted, Is.False);
            Assert.That(store.TryStageDelta(
                Delta(101, mask: 0x05, payloads: new[]
                {
                    new byte[] { 1, 2 }, new byte[] { 3, 4, 5 }
                }), 101).Published, Is.True);
        }

        static void AssertSnapshotsEqual(EntityBaselineSnapshot expected, EntityBaselineSnapshot actual)
        {
            Assert.That(actual.EntityId, Is.EqualTo(expected.EntityId));
            Assert.That(actual.Generation, Is.EqualTo(expected.Generation));
            Assert.That(actual.FullBaselineTick, Is.EqualTo(expected.FullBaselineTick));
            Assert.That(actual.LastStateTick, Is.EqualTo(expected.LastStateTick));
            Assert.That(actual.LayoutFingerprint, Is.EqualTo(expected.LayoutFingerprint));
            Assert.That(actual.ArmourContentId, Is.EqualTo(expected.ArmourContentId));
            Assert.That(actual.WeaponCount, Is.EqualTo(expected.WeaponCount));
            for (int i = 0; i < expected.WeaponCount; i++)
                Assert.That(actual.GetWeaponContentId(i), Is.EqualTo(expected.GetWeaponContentId(i)));
            Assert.That(actual.ComponentCount, Is.EqualTo(expected.ComponentCount));
            for (int i = 0; i < expected.ComponentCount; i++)
                Assert.That(actual.GetComponentPayload(i), Is.EqualTo(expected.GetComponentPayload(i)));
        }
    }
}
