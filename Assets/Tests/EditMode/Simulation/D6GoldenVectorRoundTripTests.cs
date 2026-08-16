using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Tarsiege.Simulation;
using UnityEngine;

namespace Tarsiege.Tests.Simulation
{
    /// <summary>
    /// D-6 post-freeze obligation. Reads only the operator-blessed vectors and ignores itself
    /// visibly until v11 lands; a missing row set can never report green.
    /// </summary>
    public sealed class D6GoldenVectorRoundTripTests
    {
        const string GoldenPath = "Tools/boundary/a2/golden/protocol-vectors.tsv";
        static Dictionary<string, byte[]> s_vectors;

        [OneTimeSetUp]
        public void LoadGoldens()
        {
            string root = Path.GetDirectoryName(Application.dataPath) ?? ".";
            string path = Path.Combine(root, GoldenPath);
            Assert.That(File.Exists(path), Is.True, "blessed golden file missing");
            s_vectors = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            foreach (string line in File.ReadAllLines(path))
            {
                if (line.Length == 0 || line[0] == '#') continue;
                string[] columns = line.Split('	');
                if (columns.Length < 3) continue;
                if (columns[1] != "AvatarBaselineFull" &&
                    columns[1] != "AvatarStateDelta" &&
                    columns[1] != "AvatarStateDeltaSparse" &&
                    columns[1] != "BaselineControl")
                    continue;
                s_vectors[columns[0]] = FromHex(columns[2]);
            }
        }

        [SetUp]
        public void SkipUntilOperatorFreeze()
        {
            if (s_vectors.Count == 0)
                Assert.Ignore(
                    "v11 D-6 vectors are staged, not blessed; run the operator-owned " +
                    "Tools/session/apply-v11-history.sh transaction.");
            Assert.That(s_vectors.Count, Is.EqualTo(6),
                "the D-6 frozen set is exactly six state vectors");
        }

        [Test]
        public void FrozenLengthsMatchTheReviewedCodecs()
        {
            Assert.That(Vector("baseline-full-minimum").Length,
                Is.EqualTo(AvatarBaselineFullCodec.ByteSize));
            Assert.That(Vector("baseline-full-four-weapon-extremes").Length,
                Is.EqualTo(AvatarBaselineFullCodec.ByteSize));
            Assert.That(Vector("baseline-delta-movement").Length,
                Is.EqualTo(39 + PlayerMovementStateCodec.ByteSize));
            Assert.That(Vector("baseline-delta-all").Length,
                Is.EqualTo(AvatarStateDeltaCodec.MaxByteSize));
            Assert.That(Vector("baseline-control-request").Length,
                Is.EqualTo(BaselineControlCodec.ByteSize));
            Assert.That(Vector("baseline-control-applied-ack").Length,
                Is.EqualTo(BaselineControlCodec.ByteSize));
        }

        [Test]
        public void MinimumFullCarriesTheCanonicalZeroFill()
        {
            Assert.That(AvatarBaselineFullCodec.TryDeserialize(
                Vector("baseline-full-minimum"),
                out AvatarBaselineFull value,
                out SimDiagnosticCode code), Is.True);
            Assert.That(code, Is.EqualTo(SimDiagnosticCode.None));
            Assert.That(value.EntityId, Is.EqualTo(1UL));
            Assert.That(value.Generation, Is.EqualTo(1U));
            Assert.That(value.WeaponCount, Is.Zero);
            Assert.That(value.Weapon0 | value.Weapon1 | value.Weapon2 | value.Weapon3,
                Is.Zero);
            Assert.That(value.HeadingDegrees, Is.Zero);
            // v13: the blessed minimum pins LEVEL aim, which is also the value a decoder
            // blind to the new two-byte field would produce — so this assertion is carried
            // by its neighbours (the extremes vector pins a non-zero one).
            Assert.That(value.PitchUnits, Is.Zero);
            Assert.That(value.ComponentMask, Is.EqualTo((byte)0x7f));
        }

        [Test]
        public void ExtremeFullCarriesFourOrderedWeaponFieldsAndHeading()
        {
            Assert.That(AvatarBaselineFullCodec.TryDeserialize(
                Vector("baseline-full-four-weapon-extremes"),
                out AvatarBaselineFull value,
                out _), Is.True);
            Assert.That(value.EntityId, Is.EqualTo(ulong.MaxValue - 1UL));
            Assert.That(value.AuthoritativeTick, Is.EqualTo(uint.MaxValue - 1U));
            Assert.That(value.Generation, Is.EqualTo(uint.MaxValue - 1U));
            Assert.That(value.WeaponCount, Is.EqualTo((byte)4));
            Assert.That(value.Weapon0, Is.EqualTo(1U));
            Assert.That(value.Weapon1, Is.EqualTo(2U));
            Assert.That(value.Weapon2, Is.EqualTo(uint.MaxValue - 1U));
            Assert.That(value.Weapon3, Is.EqualTo(uint.MaxValue));
            Assert.That(value.HeadingDegrees, Is.EqualTo(359f));
            // v13: the largest POSITIVE legal aim pitch, opposite in sign to the delta
            // vectors' extreme, so a sign-blind or swapped field cannot pass both.
            Assert.That(value.PitchUnits, Is.EqualTo(PlayerCommand.MaxPitchUnits));
        }

        [Test]
        public void SparseAndFullDeltasCarryTheirExactMasks()
        {
            Assert.That(AvatarStateDeltaCodec.TryDeserialize(
                Vector("baseline-delta-movement"),
                out AvatarStateDelta movement,
                out _), Is.True);
            Assert.That(movement.ComponentMask, Is.EqualTo((byte)0x01));
            Assert.That(movement.PitchUnits,
                Is.EqualTo((short)(-PlayerCommand.MaxPitchUnits)),
                "v13: the most NEGATIVE legal aim pitch rides outside the component mask");
            Assert.That(movement.PayloadLength,
                Is.EqualTo((ushort)PlayerMovementStateCodec.ByteSize));

            Assert.That(AvatarStateDeltaCodec.TryDeserialize(
                Vector("baseline-delta-all"),
                out AvatarStateDelta all,
                out _), Is.True);
            Assert.That(all.ComponentMask, Is.EqualTo((byte)0x7f));
            Assert.That(all.PayloadLength,
                Is.EqualTo((ushort)AvatarBaselineComponentLayout.FullPayloadSize));
        }

        [Test]
        public void BothControlOperationsRemainDistinct()
        {
            Assert.That(BaselineControlCodec.TryDeserialize(
                Vector("baseline-control-request"),
                out BaselineControl request,
                out _), Is.True);
            Assert.That(BaselineControlCodec.TryDeserialize(
                Vector("baseline-control-applied-ack"),
                out BaselineControl ack,
                out _), Is.True);
            Assert.That(request.Operation,
                Is.EqualTo(BaselineControlOperation.RequestFull));
            Assert.That(ack.Operation,
                Is.EqualTo(BaselineControlOperation.AppliedAck));
            Assert.That(request.EntityId, Is.EqualTo(ack.EntityId));
            Assert.That(request.Generation, Is.EqualTo(ack.Generation));
            Assert.That(request.BaselineTick, Is.EqualTo(ack.BaselineTick));
        }

        [Test]
        public void EveryBlessedVectorReEncodesByteIdentically()
        {
            foreach (KeyValuePair<string, byte[]> pair in s_vectors)
            {
                byte[] again;
                if (pair.Key.StartsWith("baseline-full-", StringComparison.Ordinal))
                {
                    Assert.That(AvatarBaselineFullCodec.TryDeserialize(
                        pair.Value, out AvatarBaselineFull value, out _), Is.True);
                    again = AvatarBaselineFullCodec.Serialize(value);
                }
                else if (pair.Key.StartsWith("baseline-delta-", StringComparison.Ordinal))
                {
                    Assert.That(AvatarStateDeltaCodec.TryDeserialize(
                        pair.Value, out AvatarStateDelta value, out _), Is.True);
                    again = AvatarStateDeltaCodec.Serialize(value);
                }
                else
                {
                    Assert.That(BaselineControlCodec.TryDeserialize(
                        pair.Value, out BaselineControl value, out _), Is.True);
                    again = BaselineControlCodec.Serialize(value);
                }
                Assert.That(again, Is.EqualTo(pair.Value), pair.Key);
            }
        }

        static byte[] Vector(string id)
        {
            Assert.That(s_vectors.ContainsKey(id), Is.True, "missing golden " + id);
            return s_vectors[id];
        }

        static byte[] FromHex(string hex)
        {
            var bytes = new byte[hex.Length / 2];
            for (int i = 0; i < bytes.Length; i++)
                bytes[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
            return bytes;
        }
    }
}