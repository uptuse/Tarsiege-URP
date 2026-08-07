using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Tarsiege.Simulation;
using UnityEngine;

namespace Tarsiege.Tests.Simulation
{
    /// <summary>
    /// D-1 — the POST-APPEND ROUND-TRIP OBLIGATION for the two command golden vectors, which
    /// the amended apply-script template requires of any bump that appends vectors.
    ///
    /// <para>It reads the BLESSED file, not the generator's candidate under
    /// <c>Artifacts/protocol-goldens/</c>: testing the candidate would prove the encoder agrees
    /// with itself. And it asserts FIELDS, not only a re-encode — round-tripping bytes → struct
    /// → bytes passes for a codec that is internally consistent and wrong, which is the gap the
    /// C5 fixture was built to close for the state structs.</para>
    ///
    /// <para>BEFORE THE OPERATOR APPENDS, THIS FIXTURE IGNORES ITSELF BY NAME. The v8 rows are
    /// staged, not appended; a fixture that quietly passed on an empty row set would be the
    /// zero-count false green this project has already been burned by. Ignored is visible in the
    /// report and is not a pass.</para>
    /// </summary>
    public sealed class D1CommandGoldenVectorTests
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
                if (columns[1] != "PlayerCommand" && columns[1] != "PlayerCommandPacket") continue;
                s_vectors[columns[0]] = FromHex(columns[2]);
            }
        }

        [SetUp]
        public void SkipUntilTheOperatorHasAppended()
        {
            if (s_vectors.Count == 0)
                Assert.Ignore(
                    "v8 golden vectors are STAGED, NOT APPENDED — Tools/session/apply-v8-history.sh " +
                    "has not been run. This fixture becomes live the moment the operator appends; " +
                    "it does not pass on an empty row set.");

            Assert.That(s_vectors.Count, Is.EqualTo(4),
                "expected the four D-1 command golden rows, found " + s_vectors.Count);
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
            Assert.That(Vector("command-default").Length, Is.EqualTo(PlayerCommandCodec.ByteSize));
            Assert.That(Vector("command-extremes").Length, Is.EqualTo(PlayerCommandCodec.ByteSize));
            Assert.That(Vector("commandpacket-single").Length,
                        Is.EqualTo(PlayerCommandPacketCodec.ByteSize));
            Assert.That(Vector("commandpacket-full").Length,
                        Is.EqualTo(PlayerCommandPacketCodec.ByteSize));
        }

        /// <summary>
        /// The re-encode dispatches on LENGTH, and 14 and 61 must not collide with the C5
        /// sizes (27, 65, 367) or a codec would mis-dispatch silently. Asserted rather than
        /// assumed, because it is a live trap for D-3.
        /// </summary>
        [Test]
        public void TheNewCodecSizesDoNotCollideWithTheExistingOnes()
        {
            var sizes = new List<int>
            {
                HealthStateCodec.ByteSize,
                ProjectileStateCodec.ByteSize,
                PackControllerStateCodec.ByteSize,
                PlayerCommandCodec.ByteSize,
                PlayerCommandPacketCodec.ByteSize
            };
            var seen = new HashSet<int>();
            foreach (int size in sizes)
                Assert.That(seen.Add(size), Is.True,
                    "byte size " + size + " is shared by two codecs — a length-dispatching " +
                    "round-trip loop would mis-decode one of them silently");
        }

        [Test]
        public void TheDefaultCommandDecodesToTheZeroState()
        {
            PlayerCommand command = PlayerCommandCodec.Deserialize(Vector("command-default"));
            Assert.That(command, Is.EqualTo(default(PlayerCommand)));
            Assert.That(command.WeaponSlot, Is.Zero, "0 is the no-intent value a spare slot decodes to");
        }

        [Test]
        public void TheExtremesCommandCarriesEveryBoundaryField()
        {
            PlayerCommand command = PlayerCommandCodec.Deserialize(Vector("command-extremes"));
            Assert.That(command.Tick, Is.EqualTo(0xFFFF_FFFEu), "one below the uint wrap");
            Assert.That(command.Sequence, Is.EqualTo((ushort)0xFFFE), "one below the ushort wrap");
            Assert.That(command.MoveX, Is.EqualTo(PlayerCommand.MoveUnit));
            Assert.That(command.MoveY, Is.EqualTo((sbyte)(-PlayerCommand.MoveUnit)),
                        "opposite signs on the two axes — a sign-blind encoder loses this");
            Assert.That(command.Yaw, Is.EqualTo((ushort)0xFFFF));
            Assert.That(command.Pitch, Is.EqualTo((short)(-PlayerCommand.MaxPitchUnits)));
            Assert.That(command.Buttons, Is.EqualTo(CommandButton.DefinedMask));
            Assert.That(command.WeaponSlot, Is.EqualTo(PlayerCommand.MaxWeaponSlot));
        }

        [Test]
        public void ThePartiallyOccupiedPacketDecodesAndItsSpareSlotsAreZero()
        {
            byte[] blessed = Vector("commandpacket-single");
            Assert.That(
                PlayerCommandPacketCodec.TryDeserialize(
                    blessed, out PlayerCommandPacket packet, out SimDiagnosticCode code),
                Is.True, "the blessed single-command packet must decode");
            Assert.That(code, Is.EqualTo(SimDiagnosticCode.None));
            Assert.That(packet.Count, Is.EqualTo((byte)1));
            for (int i = 1; i < PlayerCommandPacket.MaxCommands; i++)
                for (int b = 0; b < PlayerCommandCodec.ByteSize; b++)
                    Assert.That(
                        blessed[PlayerCommandPacketCodec.FirstSlotOffset +
                                i * PlayerCommandCodec.ByteSize + b],
                        Is.EqualTo(0), "spare slot " + i + " must be zero-filled");
        }

        [Test]
        public void TheFullPacketCarriesAStrictlyDecreasingBurstAndAChangingWeaponIntent()
        {
            Assert.That(
                PlayerCommandPacketCodec.TryDeserialize(
                    Vector("commandpacket-full"), out PlayerCommandPacket packet, out _),
                Is.True);
            Assert.That(packet.Count, Is.EqualTo((byte)PlayerCommandPacket.MaxCommands));
            for (int i = 1; i < packet.Count; i++)
                Assert.That(
                    SequenceMath.IsOlder(packet[i].Sequence, packet[i - 1].Sequence), Is.True,
                    "slot " + i + " must be strictly older than slot " + (i - 1));
            Assert.That(packet.C0.WeaponSlot, Is.EqualTo((byte)3));
            Assert.That(packet.C3.WeaponSlot, Is.EqualTo((byte)2),
                        "the burst carries a weapon intent that CHANGES across it");
        }

        [Test]
        public void ReEncodingEveryGoldenReproducesTheBlessedBytes()
        {
            foreach (KeyValuePair<string, byte[]> pair in s_vectors)
            {
                byte[] blessed = pair.Value;
                byte[] again;
                if (blessed.Length == PlayerCommandCodec.ByteSize)
                {
                    again = PlayerCommandCodec.Serialize(PlayerCommandCodec.Deserialize(blessed));
                }
                else
                {
                    Assert.That(
                        PlayerCommandPacketCodec.TryDeserialize(
                            blessed, out PlayerCommandPacket packet, out _),
                        Is.True, pair.Key + " must decode before it can be re-encoded");
                    again = PlayerCommandPacketCodec.Serialize(packet);
                }

                Assert.That(again, Is.EqualTo(blessed),
                    pair.Key + ": decode->encode did not reproduce the blessed bytes");
            }
        }
    }
}
