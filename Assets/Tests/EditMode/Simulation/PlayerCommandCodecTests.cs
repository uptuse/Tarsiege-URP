using System;
using System.IO;
using NUnit.Framework;
using Tarsiege.Simulation;

namespace Tarsiege.Tests.Simulation
{
    /// <summary>
    /// D-1 — the wire command's codec, asserted against its DECLARED constants rather than
    /// against itself.
    ///
    /// <para>The A2-006 gate checks that a size const is a literal and that the packed field
    /// widths add up to it. Neither of those reads a byte the codec wrote. These tests close
    /// the other half: that the literal equals the arithmetic its own comment claims, that the
    /// TSV row and the const agree (a size declared in two places is a size that can disagree),
    /// and that the byte layout is the one the golden vectors were produced from.</para>
    /// </summary>
    public sealed class PlayerCommandCodecTests
    {
        [Test]
        public void ByteSizeIsTheSumOfItsDeclaredParts()
        {
            // 4 (Tick) + 2 (Sequence) + 1 + 1 (move) + 2 (Yaw) + 2 (Pitch) + 1 + 1 = 14.
            Assert.That(PlayerCommandCodec.ByteSize, Is.EqualTo(4 + 2 + 1 + 1 + 2 + 2 + 1 + 1));
        }

        [Test]
        public void PacketByteSizeIsTheSumOfItsDeclaredParts()
        {
            // 2 (schema header) + 3 (Count + two scenario bytes) + 4 * 14 = 61.
            Assert.That(
                PlayerCommandPacketCodec.ByteSize,
                Is.EqualTo(SimStateBytes.HeaderSize + 3 +
                           PlayerCommandPacket.MaxCommands * PlayerCommandCodec.ByteSize));
            Assert.That(
                PlayerCommandPacketCodec.FirstSlotOffset,
                Is.EqualTo(SimStateBytes.HeaderSize + 3));
        }

        /// <summary>
        /// The size is declared in TWO places by necessity — the literal const and
        /// codec-sizes.tsv — because the gate compares the struct's packed field widths against
        /// the const and needs a row per field TYPE. Duplication the rule creates and cannot
        /// avoid is duplication that has to be pinned.
        /// </summary>
        [Test]
        public void TheCodecSizesTableAgreesWithTheLiteralConsts()
        {
            string root = Path.GetDirectoryName(UnityEngine.Application.dataPath) ?? ".";
            string path = Path.Combine(root, "Tools/boundary/a2/codec-sizes.tsv");
            Assert.That(File.Exists(path), Is.True, "codec-sizes.tsv is missing: " + path);

            int commandRow = -1, packetMessageRow = -1, buttonRow = -1;
            foreach (string line in File.ReadAllLines(path))
            {
                if (line.Length == 0 || line[0] == '#') continue;
                string[] c = line.Split('\t');
                if (c.Length < 2) continue;
                if (c[0] == "PlayerCommand") commandRow = int.Parse(c[1]);
                if (c[0] == "PlayerCommandPacketMessage") packetMessageRow = int.Parse(c[1]);
                if (c[0] == "CommandButton") buttonRow = int.Parse(c[1]);
            }

            Assert.That(commandRow, Is.EqualTo(PlayerCommandCodec.ByteSize),
                "codec-sizes.tsv PlayerCommand disagrees with PlayerCommandCodec.ByteSize");
            Assert.That(packetMessageRow, Is.EqualTo(PlayerCommandPacketCodec.ByteSize),
                "codec-sizes.tsv PlayerCommandPacketMessage disagrees with the packet codec");
            Assert.That(buttonRow, Is.EqualTo(1), "CommandButton is one byte");
        }

        [Test]
        public void EveryWireFieldSurvivesARoundTrip()
        {
            var command = new PlayerCommand(
                0xDEAD_BEEFu, 0xBEEF, -12, 34, 0xC0DE, -1234,
                CommandButton.Jet | CommandButton.Fire | CommandButton.Interact, 5);

            PlayerCommand back = PlayerCommandCodec.Deserialize(PlayerCommandCodec.Serialize(command));

            Assert.That(back, Is.EqualTo(command));
            Assert.That(back.Tick, Is.EqualTo(0xDEAD_BEEFu));
            Assert.That(back.Sequence, Is.EqualTo((ushort)0xBEEF));
            Assert.That(back.MoveX, Is.EqualTo((sbyte)-12));
            Assert.That(back.MoveY, Is.EqualTo((sbyte)34));
            Assert.That(back.Yaw, Is.EqualTo((ushort)0xC0DE));
            Assert.That(back.Pitch, Is.EqualTo((short)-1234));
            Assert.That(back.Buttons,
                        Is.EqualTo(CommandButton.Jet | CommandButton.Fire |
                                   CommandButton.Interact));
            Assert.That(back.WeaponSlot, Is.EqualTo((byte)5));
        }

        /// <summary>
        /// Little-endian, field order = wire order. Asserted on the BYTES, because the
        /// round-trip above passes for any codec that is internally consistent and wrong — the
        /// exact gap C5's golden fixture was built to close for the state structs.
        /// </summary>
        [Test]
        public void TheByteLayoutIsLittleEndianInDeclarationOrder()
        {
            byte[] bytes = PlayerCommandCodec.Serialize(
                new PlayerCommand(0x04030201u, 0x0605, 0x07, 0x08, 0x0A09, 0x0C0B,
                                  CommandButton.Ski, 0x0E));

            Assert.That(bytes, Is.EqualTo(new byte[]
            {
                0x01, 0x02, 0x03, 0x04,   // Tick
                0x05, 0x06,               // Sequence
                0x07,                     // MoveX
                0x08,                     // MoveY
                0x09, 0x0A,               // Yaw
                0x0B, 0x0C,               // Pitch
                0x02,                     // Buttons = Ski
                0x0E                      // WeaponSlot
            }));
        }

        [Test]
        public void QuantizationConstantsAreExactInBinary32()
        {
            // The whole reason pitch was redefined to 1/256: 1f/364f has no exact decimal, so a
            // literal would have been a DIFFERENT number and an expression would have put
            // arithmetic rather than an answer into the A2-006 surface.
            Assert.That(PlayerCommand.PitchDegreesPerUnit, Is.EqualTo(1f / 256f));
            Assert.That(PlayerCommand.YawDegreesPerUnit, Is.EqualTo(360f / 65536f));
            Assert.That(PlayerCommand.MaxPitchUnits, Is.EqualTo((short)(89 * 256)));
            Assert.That(PlayerCommand.MaxPitchUnits * PlayerCommand.PitchDegreesPerUnit,
                        Is.EqualTo(89f));
        }

        [Test]
        public void EveryUshortIsALegalYawAndYawHasNoRejectionPath()
        {
            for (int yaw = 0; yaw <= 0xFFFF; yaw += 337)
            {
                var command = new PlayerCommand(0, 0, 0, 0, (ushort)yaw, 0, CommandButton.None, 0);
                Assert.That(command.ValidateFields(), Is.EqualTo(SimDiagnosticCode.None),
                    "yaw " + yaw + " must be legal by construction");
                Assert.That(command.YawDegrees, Is.GreaterThanOrEqualTo(0f).And.LessThan(360f));
            }
        }

        [Test]
        public void TheAsymmetricSbyteSentinelIsRejectedRatherThanClamped()
        {
            // Clamping -128 to -127 would make two distinct wire values decode identically,
            // which defeats any byte-level dedup a later bundle wants to add.
            Assert.That(
                new PlayerCommand(0, 0, sbyte.MinValue, 0, 0, 0, CommandButton.None, 0).ValidateFields(),
                Is.EqualTo(SimDiagnosticCode.CommandRangeInvalid));
            Assert.That(
                new PlayerCommand(0, 0, 0, sbyte.MinValue, 0, 0, CommandButton.None, 0).ValidateFields(),
                Is.EqualTo(SimDiagnosticCode.CommandRangeInvalid));
        }

        [Test]
        public void AnUndefinedButtonBitIsRejectedNotMasked()
        {
            // 0x80 is the ONE bit v13 leaves undefined; 0x08 became CommandButton.Pack, so
            // this test would otherwise have started asserting that a legal command is
            // rejected — the pin follows the mask, not the bit.
            var command = new PlayerCommand(0, 0, 0, 0, 0, 0, (CommandButton)0x80, 0);
            Assert.That(command.ValidateFields(), Is.EqualTo(SimDiagnosticCode.CommandRangeInvalid));
        }

        [Test]
        public void AWeaponSlotAboveTheDeclaredMaximumIsRejected()
        {
            Assert.That(
                new PlayerCommand(0, 0, 0, 0, 0, 0, CommandButton.None,
                                  PlayerCommand.MaxWeaponSlot).ValidateFields(),
                Is.EqualTo(SimDiagnosticCode.None));
            Assert.That(
                new PlayerCommand(0, 0, 0, 0, 0, 0, CommandButton.None,
                                  (byte)(PlayerCommand.MaxWeaponSlot + 1)).ValidateFields(),
                Is.EqualTo(SimDiagnosticCode.CommandRangeInvalid));
        }

        [Test]
        public void APacketRoundTripsAndSpareSlotsAreZeroFilled()
        {
            var packet = new PlayerCommandPacket(
                2, 3, 1,
                new PlayerCommand(11, 11, 1, 2, 3, 4, CommandButton.Fire, 2),
                new PlayerCommand(10, 10, 1, 2, 3, 4, CommandButton.None, 1),
                default, default);

            byte[] bytes = PlayerCommandPacketCodec.Serialize(packet);
            Assert.That(bytes.Length, Is.EqualTo(PlayerCommandPacketCodec.ByteSize));

            for (int i = 2; i < PlayerCommandPacket.MaxCommands; i++)
                for (int b = 0; b < PlayerCommandCodec.ByteSize; b++)
                    Assert.That(
                        bytes[PlayerCommandPacketCodec.FirstSlotOffset +
                              i * PlayerCommandCodec.ByteSize + b],
                        Is.EqualTo(0),
                        "spare slot " + i + " byte " + b + " must be zero-filled");

            Assert.That(
                PlayerCommandPacketCodec.TryDeserialize(
                    bytes, out PlayerCommandPacket back, out SimDiagnosticCode code),
                Is.True);
            Assert.That(code, Is.EqualTo(SimDiagnosticCode.None));
            Assert.That(back.Count, Is.EqualTo((byte)2));
            Assert.That(back.ScenarioPhase, Is.EqualTo((byte)3));
            Assert.That(back.C0, Is.EqualTo(packet.C0));
            Assert.That(back.C1, Is.EqualTo(packet.C1));
        }

        [Test]
        public void TheCheckOrderIsDeterministicAcrossMultipleViolations()
        {
            // A payload that is malformed in several ways must always report the SAME code, or
            // the same packet produces different diagnoses on different builds and the code
            // stops being evidence. Length is checked first, then the header.
            var tooShort = new byte[PlayerCommandPacketCodec.ByteSize - 1];
            Assert.That(
                PlayerCommandPacketCodec.TryDeserialize(tooShort, out _, out SimDiagnosticCode a),
                Is.False);
            Assert.That(a, Is.EqualTo(SimDiagnosticCode.CommandByteLimit));

            byte[] badSchema = PlayerCommandPacketCodec.Serialize(
                new PlayerCommandPacket(1, 0, 0, default, default, default, default));
            badSchema[0] = 0x7F;   // wrong schema version AND a Count-legal body
            Assert.That(
                PlayerCommandPacketCodec.TryDeserialize(badSchema, out _, out SimDiagnosticCode b),
                Is.False);
            Assert.That(b, Is.EqualTo(SimDiagnosticCode.CommandByteLimit));
        }

        [Test]
        public void ANonZeroSpareSlotIsRejected()
        {
            byte[] bytes = PlayerCommandPacketCodec.Serialize(
                new PlayerCommandPacket(1, 0, 0,
                    new PlayerCommand(1, 1, 0, 0, 0, 0, CommandButton.None, 0),
                    default, default, default));
            bytes[PlayerCommandPacketCodec.FirstSlotOffset + PlayerCommandCodec.ByteSize] = 1;

            Assert.That(
                PlayerCommandPacketCodec.TryDeserialize(bytes, out _, out SimDiagnosticCode code),
                Is.False);
            Assert.That(code, Is.EqualTo(SimDiagnosticCode.CommandRangeInvalid));
        }

        [Test]
        public void SequencesInsideAPacketMustStrictlyDecrease()
        {
            // An equal pair inside one packet would let the same command be counted once as
            // accepted and once as duplicate depending on slot order.
            byte[] bytes = PlayerCommandPacketCodec.Serialize(
                new PlayerCommandPacket(2, 0, 0,
                    new PlayerCommand(5, 5, 0, 0, 0, 0, CommandButton.None, 0),
                    new PlayerCommand(6, 5, 0, 0, 0, 0, CommandButton.None, 0),
                    default, default));

            Assert.That(
                PlayerCommandPacketCodec.TryDeserialize(bytes, out _, out SimDiagnosticCode code),
                Is.False);
            Assert.That(code, Is.EqualTo(SimDiagnosticCode.CommandDuplicate));
        }

        [Test]
        public void SequenceMathIsWrapSafeAtTheUshortBoundary()
        {
            // The defect the narrowing would otherwise have introduced silently: C# promotes
            // both ushort operands to int before subtracting, so the old
            // `unchecked((int)(a - b)) > 0` idiom makes 65535 permanently newer than 0.
            Assert.That(SequenceMath.IsNewer(0, 65535), Is.True, "0 is newer than 65535 across the wrap");
            Assert.That(SequenceMath.IsNewer(65535, 0), Is.False);
            Assert.That(SequenceMath.IsNewer(5, 5), Is.False, "a duplicate is not progress");
            Assert.That(SequenceMath.Distance(3, 65534), Is.EqualTo(5));
            Assert.That(unchecked((int)((ushort)0 - (ushort)65535)) > 0, Is.False,
                "the naive idiom is wrong at this width — this is what SequenceMath replaces");
        }

        [Test]
        public void TickMathIsWrapSafeAtTheUintBoundary()
        {
            Assert.That(TickMath.IsAhead(2u, 0xFFFF_FFFEu), Is.True);
            Assert.That(TickMath.Distance(2u, 0xFFFF_FFFEu), Is.EqualTo(4));
            Assert.That(TickMath.IsBehind(0xFFFF_FFFEu, 2u), Is.True);
        }

        [Test]
        public void RepeatingAHeldLevelSynthesizesNoPressedEdge()
        {
            // §C16's sharpest rule, discharged by the REPRESENTATION rather than by convention:
            // an enum of levels makes `x & ~x == 0` arithmetic, so there is no code path that
            // repeats a command AND synthesizes an edge.
            CommandButton held = CommandButton.Fire | CommandButton.Jet;
            Assert.That(ButtonEdges.Pressed(held, held), Is.EqualTo(CommandButton.None));
            Assert.That(ButtonEdges.Pressed(held, CommandButton.None), Is.EqualTo(held));
            Assert.That(ButtonEdges.Released(CommandButton.None, held), Is.EqualTo(held));
            Assert.That(ButtonEdges.Pressed((CommandButton)0xFF, CommandButton.None),
                        Is.EqualTo(CommandButton.DefinedMask),
                        "an undefined bit can never appear in a derived edge");
        }
    }
}
