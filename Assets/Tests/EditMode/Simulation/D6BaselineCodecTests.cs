using System;
using NUnit.Framework;
using Tarsiege.Simulation;

namespace Tarsiege.Tests
{
    public sealed class D6BaselineCodecTests
    {
        static byte[] Components()
        {
            byte[][] parts =
            {
                PlayerMovementStateCodec.Serialize(default),
                GroundProbeStateCodec.Serialize(default),
                EnergyPoolStateCodec.Serialize(EnergyPoolState.Default),
                HealthStateCodec.Serialize(HealthState.Default),
                WeaponControllerStateCodec.Serialize(WeaponControllerState.Default),
                AmmoInventoryStateCodec.Serialize(AmmoInventoryState.CreateEmpty()),
                PackControllerStateCodec.Serialize(PackControllerState.CreateEmpty())
            };
            var body = new byte[AvatarBaselineComponentLayout.FullPayloadSize];
            int offset = 0;
            foreach (byte[] part in parts)
            {
                Buffer.BlockCopy(part, 0, body, offset, part.Length);
                offset += part.Length;
            }
            Assert.That(offset, Is.EqualTo(body.Length));
            return body;
        }

        static AvatarBaselineFull Full()
        {
            return new AvatarBaselineFull
            {
                EntityId = 42,
                AuthoritativeTick = 500,
                Generation = 3,
                LayoutFingerprint = 0x1122334455667788UL,
                ArmourManifestContentId = 1001,
                WeaponCount = 2,
                Weapon0 = 2001,
                Weapon1 = 2002,
                Weapon2 = 0,
                Weapon3 = 0,
                HeadingDegrees = 123f,
                ComponentMask = 0x7f,
                ComponentPayloads = Components()
            };
        }

        [Test]
        public void FullEnvelopeByteSizeIsDeclaredParts()
        {
            int sum = 0;
            for (int i = 0; i < AvatarBaselineComponentLayout.ComponentCount; i++)
                sum += AvatarBaselineComponentLayout.SizeAt(i);
            Assert.That(sum, Is.EqualTo(615));
            Assert.That(AvatarBaselineFullCodec.ByteSize,
                // v13 adds 2 bytes of quantized aim pitch between heading and the mask.
                Is.EqualTo(2 + 8 + 4 + 4 + 8 + 4 + 1 + 16 + 4 + 2 + 1 + sum));
        }

        [Test]
        public void FullRoundTripsWithCanonicalConfiguration()
        {
            AvatarBaselineFull expected = Full();
            byte[] bytes = AvatarBaselineFullCodec.Serialize(expected);
            Assert.That(AvatarBaselineFullCodec.TryDeserialize(
                bytes, out AvatarBaselineFull actual, out SimDiagnosticCode code), Is.True);
            Assert.That(code, Is.EqualTo(SimDiagnosticCode.None));
            Assert.That(actual.EntityId, Is.EqualTo(expected.EntityId));
            Assert.That(actual.Generation, Is.EqualTo(expected.Generation));
            Assert.That(actual.WeaponCount, Is.EqualTo(2));
            Assert.That(actual.Weapon0, Is.EqualTo(2001));
            Assert.That(actual.Weapon1, Is.EqualTo(2002));
            Assert.That(actual.HeadingDegrees, Is.EqualTo(123f));
            Assert.That(actual.ComponentPayloads, Is.EqualTo(expected.ComponentPayloads));
        }

        [Test]
        public void FullRejectsNonCanonicalWeaponZeroFill()
        {
            AvatarBaselineFull full = Full();
            full.Weapon3 = 9;
            Assert.That(full.Validate().Code, Is.EqualTo("baseline.weapon_zero_fill"));
            Assert.Throws<InvalidOperationException>(
                () => AvatarBaselineFullCodec.Serialize(full));
        }

        [Test]
        public void FullRejectsSeventhComponentBeforeReturningARecord()
        {
            byte[] bytes = AvatarBaselineFullCodec.Serialize(Full());
            // Pack table version sits in its two-byte header at the start of component 6.
            int packOffset = AvatarBaselineFullCodec.ByteSize -
                             PackControllerStateCodec.ByteSize;
            bytes[packOffset] = 0;
            bytes[packOffset + 1] = 0;
            Assert.DoesNotThrow(() =>
                AvatarBaselineFullCodec.TryDeserialize(
                    bytes, out _, out SimDiagnosticCode _));
            Assert.That(AvatarBaselineFullCodec.TryDeserialize(
                bytes, out AvatarBaselineFull refused, out SimDiagnosticCode code), Is.False);
            Assert.That(code, Is.EqualTo(SimDiagnosticCode.BaselineInvalid));
            Assert.That(refused.ComponentPayloads, Is.Null);
        }

        [Test]
        public void FullRejectsLengthAndSchemaWithoutThrowing()
        {
            byte[] valid = AvatarBaselineFullCodec.Serialize(Full());
            byte[] shortBytes = new byte[valid.Length - 1];
            Buffer.BlockCopy(valid, 0, shortBytes, 0, shortBytes.Length);
            valid[0] = 99;
            Assert.That(AvatarBaselineFullCodec.TryDeserialize(
                shortBytes, out _, out _), Is.False);
            Assert.That(AvatarBaselineFullCodec.TryDeserialize(
                valid, out _, out _), Is.False);
        }

        [Test]
        public void MovementOnlyDeltaHasExactSparseLengthAndRoundTrips()
        {
            byte[] all = Components();
            byte[] movement = new byte[PlayerMovementStateCodec.ByteSize];
            Buffer.BlockCopy(all, 0, movement, 0, movement.Length);
            var delta = new AvatarStateDelta
            {
                EntityId = 42,
                AuthoritativeTick = 501,
                Generation = 3,
                BaselineTick = 500,
                LayoutFingerprint = 0x1122334455667788UL,
                ComponentMask = 1,
                PayloadLength = (ushort)movement.Length,
                ComponentPayloads = movement
            };
            byte[] bytes = AvatarStateDeltaCodec.Serialize(delta);
            // 39 = the v13 fixed part (37 before the aim-pitch field).
            Assert.That(bytes.Length, Is.EqualTo(39 + movement.Length));
            Assert.That(AvatarStateDeltaCodec.TryDeserialize(
                bytes, out AvatarStateDelta actual, out SimDiagnosticCode code), Is.True);
            Assert.That(code, Is.EqualTo(SimDiagnosticCode.None));
            Assert.That(actual.ComponentMask, Is.EqualTo(1));
            Assert.That(actual.ComponentPayloads, Is.EqualTo(movement));
        }

        [Test]
        public void AllComponentDeltaReachesButNeverExceedsMaximum()
        {
            byte[] body = Components();
            var delta = new AvatarStateDelta
            {
                EntityId = 42,
                AuthoritativeTick = 501,
                Generation = 3,
                BaselineTick = 500,
                LayoutFingerprint = 9,
                ComponentMask = 0x7f,
                PayloadLength = (ushort)body.Length,
                ComponentPayloads = body
            };
            byte[] bytes = AvatarStateDeltaCodec.Serialize(delta);
            Assert.That(bytes.Length, Is.EqualTo(AvatarStateDeltaCodec.MaxByteSize));
            Assert.That(AvatarStateDeltaCodec.TryDeserialize(
                bytes, out _, out _), Is.True);
        }

        [Test]
        public void SparseDeltaRejectsMaskLengthMismatch()
        {
            byte[] movement = PlayerMovementStateCodec.Serialize(default);
            var delta = new AvatarStateDelta
            {
                EntityId = 42,
                Generation = 1,
                LayoutFingerprint = 2,
                ComponentMask = 3,
                PayloadLength = (ushort)movement.Length,
                ComponentPayloads = movement
            };
            Assert.That(delta.Validate().Code, Is.EqualTo("baseline.component_payload"));
        }

        [TestCase(BaselineControlOperation.RequestFull)]
        [TestCase(BaselineControlOperation.AppliedAck)]
        public void ControlOperationsRoundTrip(BaselineControlOperation operation)
        {
            var expected = new BaselineControl
            {
                Operation = operation,
                EntityId = 42,
                Generation = 3,
                BaselineTick = 500
            };
            byte[] bytes = BaselineControlCodec.Serialize(expected);
            Assert.That(bytes.Length, Is.EqualTo(BaselineControlCodec.ByteSize));
            Assert.That(BaselineControlCodec.TryDeserialize(
                bytes, out BaselineControl actual, out SimDiagnosticCode code), Is.True);
            Assert.That(code, Is.EqualTo(SimDiagnosticCode.None));
            Assert.That(actual.Operation, Is.EqualTo(operation));
            Assert.That(actual.EntityId, Is.EqualTo(42));
        }

        [Test]
        public void ControlRejectsUndefinedOperation()
        {
            var invalid = new BaselineControl
            {
                Operation = (BaselineControlOperation)3,
                EntityId = 42,
                Generation = 1
            };
            Assert.That(invalid.Validate().Code, Is.EqualTo("baseline.control_operation"));
        }
    }
}
