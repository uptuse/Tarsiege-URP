using System;
using System.IO;
using NUnit.Framework;
using Tarsiege;
using Tarsiege.Networking;
using Tarsiege.Simulation;
using Unity.Collections;
using Unity.Netcode;

namespace Tarsiege.Tests
{
    /// <summary>
    /// The seam every other baseline test skipped: <c>StateDeltaMessage.NetworkSerialize</c>,
    /// the hand-rolled reader that frames the codec bytes over an NGO
    /// <c>BufferSerializer</c>. The codec's own golden round-trips stayed green through the
    /// v13 bump while THIS layer rejected 100% of live deltas (30/s, every client) because
    /// its fixed header size was a literal that silently went stale. A message-level
    /// round-trip is the only test shape that can catch that class of drift.
    /// </summary>
    [TestFixture]
    public sealed class BaselineMessageWireTests
    {
        static byte[] Vector(string name)
        {
            string root = Path.GetDirectoryName(UnityEngine.Application.dataPath) ?? ".";
            string path = Path.Combine(root, "Tools", "boundary", "a2", "golden",
                "protocol-vectors.tsv");
            foreach (string line in File.ReadAllLines(path))
            {
                if (line.Length == 0 || line[0] == '#') continue;
                string[] columns = line.Split('	');
                if (columns.Length < 3 || columns[0] != name) continue;
                string hex = columns[2].Trim();
                var bytes = new byte[hex.Length / 2];
                for (int i = 0; i < bytes.Length; i++)
                    bytes[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
                return bytes;
            }
            throw new InvalidOperationException("golden vector not found: " + name);
        }

        static AvatarStateDelta GoldenDelta(string vectorName)
        {
            Assert.That(AvatarStateDeltaCodec.TryDeserialize(
                    Vector(vectorName), out AvatarStateDelta delta, out SimDiagnosticCode code),
                Is.True, "golden vector must decode at the codec layer: " + code);
            return delta;
        }

        static StateDeltaMessage RoundTrip(in StateDeltaMessage outgoing)
        {
            var writer = new FastBufferWriter(
                AvatarStateDeltaCodec.MaxByteSize + 64, Allocator.Temp);
            try
            {
                writer.WriteNetworkSerializable(outgoing);
                using var reader = new FastBufferReader(writer, Allocator.Temp);
                reader.ReadNetworkSerializable(out StateDeltaMessage incoming);
                return incoming;
            }
            finally
            {
                writer.Dispose();
            }
        }

        [Test]
        public void ASparseMovementDeltaSurvivesTheNetworkSerializeSeam()
        {
            var outgoing = new StateDeltaMessage { Delta = GoldenDelta("baseline-delta-movement") };
            StateDeltaMessage incoming = RoundTrip(outgoing);

            byte[] sent = AvatarStateDeltaCodec.Serialize(outgoing.Delta);
            byte[] got = incoming.DebugReceivedBytes ?? Array.Empty<byte>();
            if (incoming.DecodeCode != SimDiagnosticCode.None)
            {
                int firstDiff = -1;
                for (int i = 0; i < Math.Min(sent.Length, got.Length); i++)
                    if (sent[i] != got[i]) { firstDiff = i; break; }
                Assert.Fail(
                    $"seam rejected a golden-valid sparse delta. sent={sent.Length}B " +
                    $"received={got.Length}B firstDiff@{firstDiff} " +
                    $"sent[0..8]={BitConverter.ToString(sent, 0, Math.Min(8, sent.Length))} " +
                    $"got[0..8]={(got.Length >= 8 ? BitConverter.ToString(got, 0, 8) : "short")}");
            }
            Assert.That(incoming.Delta.AuthoritativeTick,
                Is.EqualTo(outgoing.Delta.AuthoritativeTick));
            Assert.That(incoming.Delta.PitchUnits, Is.EqualTo(outgoing.Delta.PitchUnits),
                "v13's header field must survive the seam");
            Assert.That(incoming.Delta.ComponentMask, Is.EqualTo(outgoing.Delta.ComponentMask));
            Assert.That(incoming.Delta.PayloadLength, Is.EqualTo(outgoing.Delta.PayloadLength));
        }

        [Test]
        public void AFullMaskDeltaSurvivesTheNetworkSerializeSeam()
        {
            var outgoing = new StateDeltaMessage { Delta = GoldenDelta("baseline-delta-all") };
            StateDeltaMessage incoming = RoundTrip(outgoing);

            Assert.That(incoming.DecodeCode, Is.EqualTo(SimDiagnosticCode.None));
            Assert.That(incoming.Delta.PayloadLength,
                Is.EqualTo((ushort)AvatarBaselineComponentLayout.FullPayloadSize));
        }

        /// <summary>
        /// The strongest statement the seam can make: what the reader reconstructed re-encodes
        /// to the same bytes the writer put on the wire. A field-by-field assertion can miss a
        /// shifted or clobbered region that happens not to land on the fields it checks — which
        /// is exactly how the v13 payload-offset defect hid.
        /// </summary>
        static void AssertSeamIsByteIdentical(byte[] sent, byte[] reencoded, string what)
        {
            Assert.That(reencoded.Length, Is.EqualTo(sent.Length), what + ": length changed");
            for (int i = 0; i < sent.Length; i++)
                if (sent[i] != reencoded[i])
                    Assert.Fail($"{what}: byte {i} differs, sent=0x{sent[i]:X2} " +
                                $"got=0x{reencoded[i]:X2}");
        }

        [Test]
        public void ASparseDeltaReEncodesByteIdenticallyAcrossTheSeam()
        {
            var outgoing = new StateDeltaMessage { Delta = GoldenDelta("baseline-delta-movement") };
            StateDeltaMessage incoming = RoundTrip(outgoing);

            Assert.That(incoming.DecodeCode, Is.EqualTo(SimDiagnosticCode.None));
            AssertSeamIsByteIdentical(
                AvatarStateDeltaCodec.Serialize(outgoing.Delta),
                AvatarStateDeltaCodec.Serialize(incoming.Delta),
                "sparse delta");
        }

        // The two fixed-size siblings ride the SAME hand-rolled per-byte BufferSerializer idiom
        // as the delta. They have no payload-length indirection, so no offset can go stale the
        // way the delta's did — but "likely safe" is not a test, and these are the cheapest
        // possible guards against the next layout bump landing in only one of the three readers.

        [Test]
        public void TheFullBaselineMessageSurvivesTheNetworkSerializeSeam()
        {
            byte[] vector = Vector("baseline-full-minimum");
            Assert.That(AvatarBaselineFullCodec.TryDeserialize(
                    vector, out AvatarBaselineFull baseline, out SimDiagnosticCode code),
                Is.True, "golden vector must decode at the codec layer: " + code);

            var writer = new FastBufferWriter(
                AvatarBaselineFullCodec.ByteSize + 64, Allocator.Temp);
            BaselineFullMessage incoming;
            try
            {
                writer.WriteNetworkSerializable(new BaselineFullMessage { Baseline = baseline });
                using var reader = new FastBufferReader(writer, Allocator.Temp);
                reader.ReadNetworkSerializable(out incoming);
            }
            finally
            {
                writer.Dispose();
            }

            Assert.That(incoming.DecodeCode, Is.EqualTo(SimDiagnosticCode.None));
            Assert.That(incoming.Baseline.PitchUnits, Is.EqualTo(baseline.PitchUnits),
                "v13's header field must survive the seam");
            AssertSeamIsByteIdentical(
                vector, AvatarBaselineFullCodec.Serialize(incoming.Baseline), "baseline full");
        }

        [Test]
        public void TheBaselineControlMessageSurvivesTheNetworkSerializeSeam()
        {
            byte[] vector = Vector("baseline-control-request");
            Assert.That(BaselineControlCodec.TryDeserialize(
                    vector, out BaselineControl control, out SimDiagnosticCode code),
                Is.True, "golden vector must decode at the codec layer: " + code);

            var writer = new FastBufferWriter(
                BaselineControlCodec.ByteSize + 64, Allocator.Temp);
            BaselineControlMessage incoming;
            try
            {
                writer.WriteNetworkSerializable(new BaselineControlMessage { Control = control });
                using var reader = new FastBufferReader(writer, Allocator.Temp);
                reader.ReadNetworkSerializable(out incoming);
            }
            finally
            {
                writer.Dispose();
            }

            Assert.That(incoming.DecodeCode, Is.EqualTo(SimDiagnosticCode.None));
            Assert.That(incoming.Control.Operation, Is.EqualTo(control.Operation));
            AssertSeamIsByteIdentical(
                vector, BaselineControlCodec.Serialize(incoming.Control), "baseline control");
        }
    }
}
