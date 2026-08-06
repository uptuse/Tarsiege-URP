using NUnit.Framework;
using Tarsiege.Simulation;

namespace Tarsiege.Tests
{
    public sealed class C3StateCodecTests
    {
        [Test]
        public void DefaultConstructionContractsAreExplicit()
        {
            Assert.That(EnergyPoolState.Default.Validate().IsValid, Is.True);
            Assert.That(HealthState.Default.Validate().IsValid, Is.True);
            Assert.That(WeaponControllerState.Default.Validate().IsValid, Is.True);
            Assert.That(AmmoInventoryState.CreateEmpty().Validate().IsValid, Is.True);
            Assert.That(PackControllerState.CreateEmpty().Validate().IsValid, Is.True);
            Assert.That(default(AmmoInventoryState).Validate().Code, Is.EqualTo("ammo.null_slots"));
            Assert.That(default(PackControllerState).Validate().Code, Is.EqualTo("pack.table_version"));
        }

        [Test]
        public void SimDurationUsesCeilingAndSaturatingDeadlines()
        {
            Assert.That(SimDuration.TicksFromSeconds(0.0, 60), Is.Zero);
            Assert.That(SimDuration.TicksFromSeconds(0.001, 60), Is.EqualTo(1));
            Assert.That(SimDuration.TicksFromSeconds(0.2, 60), Is.EqualTo(12));
            Assert.That(
                SimDuration.Deadline(new SimTick(ulong.MaxValue - 1), 2).Value,
                Is.EqualTo(ulong.MaxValue));
            Assert.That(
                SimDuration.HasExpired(new SimTick(12), new SimTick(12)),
                Is.True);
        }

        [Test]
        public void EnergyStateRoundTripsBitExactly()
        {
            var expected = new EnergyPoolState
            {
                Value = 47.25f,
                Capacity = 125f,
                RegenMultiplier = 1.35f,
                RegenBlockedUntilTick = 789UL,
                CurrentTick = 777UL,
                HasStepped = true,
                UnmanagedAccumulatorSeconds = 0.005
            };
            EnergyPoolState actual =
                EnergyPoolStateCodec.Deserialize(EnergyPoolStateCodec.Serialize(expected));
            Assert.That(actual.Validate().IsValid, Is.True);
            Assert.That(ExactHash(actual), Is.EqualTo(ExactHash(expected)));
            Assert.That(EnergyPoolStateCodec.ByteSize, Is.EqualTo(39));
        }

        [Test]
        public void HealthStateRoundTripsBitExactly()
        {
            // C5 schema 2: the death pair rides after the three v1 fields.
            var expected = new HealthState
            {
                Current = 72.5f,
                Team = 2,
                MaxHealthAtCapture = 100f,
                DeathTick = 4242UL,
                DespawnCommitTick = 4300UL
            };
            HealthState actual =
                HealthStateCodec.Deserialize(HealthStateCodec.Serialize(expected));
            Assert.That(actual.Validate().IsValid, Is.True);
            Assert.That(ExactHash(actual), Is.EqualTo(ExactHash(expected)));
            Assert.That(actual.MaxHealthAtCapture, Is.EqualTo(100f));
            Assert.That(actual.DeathTick, Is.EqualTo(4242UL));
            Assert.That(actual.DespawnCommitTick, Is.EqualTo(4300UL));
            Assert.That(HealthStateCodec.ByteSize, Is.EqualTo(27),
                "header 2 + current 4 + team 1 + max 4 + death 8 + commit 8");
            Assert.That(HealthState.CurrentSchemaVersion, Is.EqualTo(2));
        }

        [Test]
        public void WeaponStateRoundTripsBitExactly()
        {
            var expected = new WeaponControllerState
            {
                Slot = 2,
                NextFireTick = 400,
                SpinupSeconds = 0.75f,
                Bloom = 0.125f,
                FireHeld = true,
                TriggerQueued = true,
                LoadoutFingerprint = 0x1122334455667788UL
            };
            WeaponControllerState actual = WeaponControllerStateCodec.Deserialize(
                WeaponControllerStateCodec.Serialize(expected));
            Assert.That(actual.Validate().IsValid, Is.True);
            Assert.That(ExactHash(actual), Is.EqualTo(ExactHash(expected)));
            Assert.That(WeaponControllerStateCodec.ByteSize, Is.EqualTo(31));
        }

        [Test]
        public void AmmoStateRoundTripsWithoutAliasing()
        {
            AmmoTypeIds.ValidateTable();
            var counts = new int[AmmoTypeIds.SlotCount];
            var caps = new int[AmmoTypeIds.SlotCount];
            for (int i = 0; i < counts.Length; i++)
            {
                counts[i] = i + 1;
                caps[i] = (i + 1) * 10;
            }

            AmmoInventoryState expected =
                AmmoInventoryState.Create(counts, caps, 1.5f, 3, 2);
            counts[0] = 999;
            caps[0] = 999;
            Assert.That(expected.Counts[0], Is.EqualTo(1));
            Assert.That(expected.Caps[0], Is.EqualTo(10));

            AmmoInventoryState actual = AmmoInventoryStateCodec.Deserialize(
                AmmoInventoryStateCodec.Serialize(expected));
            Assert.That(actual.Validate().IsValid, Is.True);
            Assert.That(ExactHash(actual), Is.EqualTo(ExactHash(expected)));
            Assert.That(AmmoInventoryStateCodec.ByteSize, Is.EqualTo(72));
        }

        [Test]
        public void PackStateRoundTripsBitExactly()
        {
            PackTypeIds.ValidateTable();
            var expected = PackControllerState.CreateEmpty();
            expected.EquippedPack = PackTypeIds.ShieldPack.Value;
            expected.IsActive = true;
            expected.EnergyCapBonus = 15f;
            expected.ShieldInstalled = true;
            expected.CloakBreakUntilTick = 987UL;

            PackControllerState actual = PackControllerStateCodec.Deserialize(
                PackControllerStateCodec.Serialize(expected));
            Assert.That(actual.Validate().IsValid, Is.True);
            Assert.That(ExactHash(actual), Is.EqualTo(ExactHash(expected)));
            // 102 through schema v3; 367 since C5 milestone 5 added the per-shooter
            // projectile section (sequence 8 + count 1 + 32 id slots). The number is
            // updated here in the same change that moved it, because a size const that
            // no test pins is a size const that can drift.
            Assert.That(PackControllerStateCodec.ByteSize, Is.EqualTo(367));
        }

        [Test]
        public void UnknownSchemaVersionsAreRejectedByEveryCodec()
        {
            AssertSchemaRejected(EnergyPoolStateCodec.Serialize(EnergyPoolState.Default),
                bytes => EnergyPoolStateCodec.Deserialize(bytes));
            AssertSchemaRejected(HealthStateCodec.Serialize(HealthState.Default),
                bytes => HealthStateCodec.Deserialize(bytes));
            AssertSchemaRejected(
                WeaponControllerStateCodec.Serialize(WeaponControllerState.Default),
                bytes => WeaponControllerStateCodec.Deserialize(bytes));
            AssertSchemaRejected(
                AmmoInventoryStateCodec.Serialize(AmmoInventoryState.CreateEmpty()),
                bytes => AmmoInventoryStateCodec.Deserialize(bytes));
            AssertSchemaRejected(
                PackControllerStateCodec.Serialize(PackControllerState.CreateEmpty()),
                bytes => PackControllerStateCodec.Deserialize(bytes));
        }

        [Test]
        public void StableIdentityTablesResolveLegacyTokensWithoutHashingNames()
        {
            Assert.That(
                AmmoTypeIds.TryFromLegacyToken("disc", out StableContentId disc),
                Is.True);
            Assert.That(disc, Is.EqualTo(AmmoTypeIds.Disc));
            Assert.That(AmmoTypeIds.TryFromLegacyToken("Disc", out _), Is.False);
            Assert.That(
                PackTypeIds.TryFromLegacyPackId(
                    "ShieldPack", out StableContentId shield),
                Is.True);
            Assert.That(shield, Is.EqualTo(PackTypeIds.ShieldPack));
            Assert.That(AmmoTypeIds.TableFingerprint(), Is.Not.Zero);
            Assert.That(PackTypeIds.TableFingerprint(), Is.Not.Zero);
        }

        static ulong ExactHash(EnergyPoolState state)
        {
            var builder = new StateHashBuilder();
            state.AppendExact(ref builder);
            return builder.Value;
        }

        static ulong ExactHash(HealthState state)
        {
            var builder = new StateHashBuilder();
            state.AppendExact(ref builder);
            return builder.Value;
        }

        static ulong ExactHash(WeaponControllerState state)
        {
            var builder = new StateHashBuilder();
            state.AppendExact(ref builder);
            return builder.Value;
        }

        static ulong ExactHash(AmmoInventoryState state)
        {
            var builder = new StateHashBuilder();
            state.AppendExact(ref builder);
            return builder.Value;
        }

        static ulong ExactHash(PackControllerState state)
        {
            var builder = new StateHashBuilder();
            state.AppendExact(ref builder);
            return builder.Value;
        }

        static void AssertSchemaRejected(
            byte[] bytes,
            System.Func<byte[], object> deserialize)
        {
            bytes[0] = 0xff;
            bytes[1] = 0xff;
            Assert.Throws<SimStateSchemaException>(() => deserialize(bytes));
        }
    }
}
