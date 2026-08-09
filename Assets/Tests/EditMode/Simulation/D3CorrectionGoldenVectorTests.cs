using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Tarsiege.Simulation;
using UnityEngine;

namespace Tarsiege.Tests.Simulation
{
    /// <summary>
    /// D-3 M5 — the POST-APPEND ROUND-TRIP OBLIGATION for the two owner-correction golden vectors,
    /// which the amended apply-script template requires of any bump that appends vectors.
    ///
    /// <para>It reads the BLESSED file, not the generator's candidate under
    /// <c>Artifacts/protocol-goldens/</c>: testing the candidate would prove the encoder agrees
    /// with itself. And it asserts FIELDS and OFFSETS, not only a re-encode — round-tripping
    /// bytes → struct → bytes passes for a codec that is internally consistent and wrong, which is
    /// the precise defect the reviewed proposal carried (tick read from offset 0, movement sliced
    /// at 6, schema header never checked). A blessed vector produced by that codec would have
    /// frozen it.</para>
    ///
    /// <para>BEFORE THE OPERATOR APPENDS, THIS FIXTURE IGNORES ITSELF BY NAME. The v10 rows are
    /// staged at M6, not appended by M5; a fixture that quietly passed on an empty row set would
    /// be the zero-count false green this project has already been burned by. Ignored is visible
    /// in the report and is not a pass.</para>
    /// </summary>
    public sealed class D3CorrectionGoldenVectorTests
    {
        const string GoldenPath = "Tools/boundary/a2/golden/protocol-vectors.tsv";

        static Dictionary<string, byte[]> s_vectors;

        [OneTimeSetUp]
        public void LoadGoldens()
        {
            string root = Path.GetDirectoryName(Application.dataPath) ?? ".";
            string path = Path.Combine(root, GoldenPath);
            Assert.That(File.Exists(path), Is.True, "the blessed golden file is missing: " + path);

            s_vectors = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            foreach (string line in File.ReadAllLines(path))
            {
                if (line.Length == 0 || line[0] == '#') continue;
                string[] columns = line.Split('\t');
                if (columns.Length < 3) continue;
                if (columns[1] != "OwnerCorrection") continue;
                s_vectors[columns[0]] = FromHex(columns[2]);
            }
        }

        [SetUp]
        public void SkipUntilTheOperatorHasAppended()
        {
            if (s_vectors.Count == 0)
                Assert.Ignore(
                    "v10 golden vectors are STAGED, NOT APPENDED — D-3 M6's " +
                    "Tools/session/apply-v10-history.sh has not been run. This fixture becomes " +
                    "live the moment the operator appends; it does not pass on an empty row set.");

            Assert.That(s_vectors.Count, Is.EqualTo(2),
                "expected the two D-3 owner-correction golden rows, found " + s_vectors.Count);
        }

        static byte[] FromHex(string hex)
        {
            var bytes = new byte[hex.Length / 2];
            for (int i = 0; i < bytes.Length; i++)
                bytes[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
            return bytes;
        }

        static byte[] Vector(string id)
        {
            Assert.That(s_vectors.ContainsKey(id), Is.True, "no golden row '" + id + "'");
            return s_vectors[id];
        }

        [Test]
        public void EveryVectorIsExactlyItsCodecByteSize()
        {
            Assert.That(Vector("correction-default").Length,
                        Is.EqualTo(OwnerCorrectionCodec.ByteSize));
            Assert.That(Vector("correction-extremes").Length,
                        Is.EqualTo(OwnerCorrectionCodec.ByteSize));
        }

        [Test]
        public void TheBlessedVectorsCarryTheSchemaHeaderAtOffsetZero()
        {
            foreach (string id in new[] { "correction-default", "correction-extremes" })
            {
                byte[] blessed = Vector(id);
                Assert.That(blessed[0], Is.EqualTo((byte)OwnerCorrection.CurrentSchemaVersion),
                    id + ": the framed payload opens with its schema version");
                Assert.That(blessed[1], Is.EqualTo((byte)0), id + ": schema version high byte");
            }
        }

        [Test]
        public void TheDefaultCorrectionDecodesToTheZeroState()
        {
            OwnerCorrectionParseResult parsed =
                OwnerCorrectionCodec.TryDeserialize(Vector("correction-default"));

            Assert.That(parsed.Accepted, Is.True, parsed.ValidationCode);
            Assert.That(parsed.Correction.AuthoritativeTick, Is.EqualTo(0u));
            Assert.That(parsed.Correction.LastAcceptedSequence, Is.EqualTo((ushort)0));
            Assert.That(parsed.Correction.MovementState.SimulationTick, Is.EqualTo(0L));
            Assert.That(parsed.Correction.MovementState.WasGrounded, Is.False);
        }

        [Test]
        public void TheExtremesCorrectionCarriesEveryBoundaryField()
        {
            OwnerCorrectionParseResult parsed =
                OwnerCorrectionCodec.TryDeserialize(Vector("correction-extremes"));

            Assert.That(parsed.Accepted, Is.True, parsed.ValidationCode);
            Assert.That(parsed.Correction.AuthoritativeTick, Is.EqualTo(0xFFFF_FFFEu),
                        "one below the uint wrap");
            Assert.That(parsed.Correction.LastAcceptedSequence, Is.EqualTo((ushort)0xFFFE),
                        "one below the ushort wrap");

            PlayerMovementState movement = parsed.Correction.MovementState;
            Assert.That(movement.Position.X, Is.EqualTo(-1250.5f),
                        "a sign-blind encoder loses this");
            Assert.That(movement.Velocity.Z, Is.EqualTo(65.5f));
            Assert.That(movement.Acceleration.Y, Is.EqualTo(-9.81f));
            Assert.That(movement.SimulationTick, Is.EqualTo(1234567890123L),
                        "well past 32 bits");
            Assert.That(movement.DiveRamp, Is.EqualTo(1f));
            Assert.That(movement.LastLandingQuality, Is.EqualTo(0f),
                        "opposite end of its range from DiveRamp — a swapped pair is visible");
            Assert.That(movement.WasGrounded, Is.True);
            Assert.That(movement.Skiing, Is.True);
            Assert.That(movement.Jetting, Is.True);
            Assert.That(movement.Diving, Is.True);
            Assert.That(movement.Attached, Is.True);
        }

        /// <summary>
        /// The nested payload inside a blessed vector is byte-identical to what the movement codec
        /// writes standalone — the property that makes codec-sizes.tsv's <c>PlayerMovementState
        /// 77</c> row a fact about the wire rather than a coincidence.
        /// </summary>
        [Test]
        public void TheBlessedVectorsReEncodeToThemselves()
        {
            foreach (string id in new[] { "correction-default", "correction-extremes" })
            {
                byte[] blessed = Vector(id);
                OwnerCorrectionParseResult parsed = OwnerCorrectionCodec.TryDeserialize(blessed);
                Assert.That(parsed.Accepted, Is.True, id + ": " + parsed.ValidationCode);

                byte[] again = OwnerCorrectionCodec.Serialize(parsed.Correction);
                Assert.That(again, Is.EqualTo(blessed), id + ": re-encode differs from the golden");
            }
        }
    }
}
