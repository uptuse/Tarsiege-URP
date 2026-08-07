using System;
using NUnit.Framework;
using Tarsiege.Simulation;

namespace Tarsiege.Tests.Simulation
{
    /// <summary>
    /// D-1 — the ingress decoder against adversarial bytes, run on the REAL CODEC.
    ///
    /// <para>There is no test double here and that is the point: a fuzzer against a stand-in
    /// proves the stand-in. Every payload below goes through
    /// <see cref="PlayerCommandPacketCodec.TryDeserialize"/>, the same entry the transport
    /// calls.</para>
    ///
    /// <para>THE CLAIM IS "NO EXCEPTION, AND EVERY REFUSAL IS CODED", and it is a property of
    /// the DESIGN rather than of how carefully the fuzzer picks its bytes: the decoder is total
    /// because range is not its job. A decoder that throws on bad input is a denial-of-service
    /// primitive costing the attacker one malformed packet, which is why the post-R19 state
    /// codecs' throw-on-unknown-schema shape is deliberately NOT copied here.</para>
    ///
    /// <para>The RNG is SEEDED. An unseeded fuzzer that fails once and passes on re-run is not
    /// evidence of anything.</para>
    /// </summary>
    public sealed class PlayerCommandFuzzTests
    {
        const int Iterations = 100_000;
        const int Seed = 20260806;

        [Test]
        public void NoMalformedPayloadThrowsAndEveryRefusalCarriesACode()
        {
            var rng = new Random(Seed);
            var bytes = new byte[PlayerCommandPacketCodec.ByteSize];
            int accepted = 0, refused = 0;

            for (int i = 0; i < Iterations; i++)
            {
                rng.NextBytes(bytes);

                // Half the corpus keeps a valid schema header, so the fuzzer reaches the body
                // checks instead of bouncing off byte 0 a hundred thousand times.
                if ((i & 1) == 0)
                {
                    bytes[0] = (byte)PlayerCommand.CurrentSchemaVersion;
                    bytes[1] = (byte)(PlayerCommand.CurrentSchemaVersion >> 8);
                }

                bool ok;
                SimDiagnosticCode code;
                try
                {
                    ok = PlayerCommandPacketCodec.TryDeserialize(bytes, out _, out code);
                }
                catch (Exception e)
                {
                    Assert.Fail("iteration " + i + " threw " + e.GetType().Name + ": " + e.Message +
                                " — the ingress decoder must be total, or one malformed packet " +
                                "is a denial-of-service primitive");
                    return;
                }

                if (ok) { accepted++; continue; }
                refused++;
                Assert.That(code, Is.Not.EqualTo(SimDiagnosticCode.None),
                            "iteration " + i + " refused with no code — §C13 requires a reason");
                Assert.That(code, Is.Not.EqualTo(SimDiagnosticCode.CommandNonFinite),
                            "CommandNonFinite is UNREACHABLE from a decoded packet: every wire " +
                            "field is an integer and no bit pattern of one is NaN or infinity");
            }

            Assert.That(accepted + refused, Is.EqualTo(Iterations));
            Assert.That(refused, Is.GreaterThan(0), "the corpus must actually exercise refusals");
        }

        /// <summary>
        /// Length fuzz, separately, because the length check is the first arm and a corpus of
        /// exactly-sized buffers never reaches it.
        /// </summary>
        [Test]
        public void EveryPayloadLengthOtherThanTheDeclaredOneIsRefusedByLength()
        {
            for (int length = 0; length <= PlayerCommandPacketCodec.ByteSize * 2; length++)
            {
                if (length == PlayerCommandPacketCodec.ByteSize) continue;
                var bytes = new byte[length];
                Assert.That(
                    PlayerCommandPacketCodec.TryDeserialize(bytes, out _, out SimDiagnosticCode code),
                    Is.False, "length " + length + " must be refused");
                Assert.That(code, Is.EqualTo(SimDiagnosticCode.CommandByteLimit));
            }
        }

        /// <summary>
        /// A structured fuzzer over the SLOT BYTE specifically. It is the second reachable
        /// source of CommandRangeInvalid and the only one an unstructured generator finds
        /// often: 256 values with 9 legal ones.
        /// </summary>
        [Test]
        public void EveryWeaponSlotByteIsEitherLegalOrCodedRange()
        {
            for (int slot = 0; slot <= 255; slot++)
            {
                var command = new PlayerCommand(1, 1, 0, 0, 0, 0, CommandButton.None, (byte)slot);
                SimDiagnosticCode code = command.ValidateFields();
                if (slot <= PlayerCommand.MaxWeaponSlot)
                    Assert.That(code, Is.EqualTo(SimDiagnosticCode.None), "slot " + slot);
                else
                    Assert.That(code, Is.EqualTo(SimDiagnosticCode.CommandRangeInvalid), "slot " + slot);
            }
        }

        /// <summary>
        /// No ACCEPTED payload may dequantize outside its declared range. This is the property
        /// that would fail if the -128 sentinel were clamped rather than rejected.
        /// </summary>
        [Test]
        public void NoAcceptedPayloadDequantizesOutsideItsDeclaredRange()
        {
            var rng = new Random(Seed + 1);
            var bytes = new byte[PlayerCommandPacketCodec.ByteSize];
            int accepted = 0;

            for (int i = 0; i < Iterations / 4; i++)
            {
                rng.NextBytes(bytes);
                bytes[0] = (byte)PlayerCommand.CurrentSchemaVersion;
                bytes[1] = (byte)(PlayerCommand.CurrentSchemaVersion >> 8);
                bytes[2] = 1;    // Count = 1
                for (int b = PlayerCommandPacketCodec.FirstSlotOffset + PlayerCommandCodec.ByteSize;
                     b < bytes.Length; b++)
                    bytes[b] = 0;   // required zero-fill on the three spare slots

                if (!PlayerCommandPacketCodec.TryDeserialize(bytes, out PlayerCommandPacket p, out _))
                    continue;

                accepted++;
                Assert.That(p.C0.MoveXUnit, Is.InRange(-1f, 1f));
                Assert.That(p.C0.MoveYUnit, Is.InRange(-1f, 1f));
                Assert.That(p.C0.MoveXUnit * p.C0.MoveXUnit + p.C0.MoveYUnit * p.C0.MoveYUnit,
                            Is.LessThanOrEqualTo(1.0f));
                Assert.That(p.C0.PitchDegrees, Is.InRange(-89f, 89f));
                Assert.That(p.C0.YawDegrees, Is.InRange(0f, 360f));
                Assert.That(p.C0.WeaponSlot, Is.LessThanOrEqualTo(PlayerCommand.MaxWeaponSlot));
            }

            Assert.That(accepted, Is.GreaterThan(0),
                        "the structured corpus must actually produce accepted packets, or this " +
                        "test is vacuous");
        }
    }
}
