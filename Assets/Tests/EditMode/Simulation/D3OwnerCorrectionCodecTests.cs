using System;
using System.IO;
using NUnit.Framework;
using Tarsiege.Simulation;

namespace Tarsiege.Tests.Simulation
{
    /// <summary>
    /// D-3 M5 — the owner correction's codec, asserted against its DECLARED constants rather than
    /// against itself.
    ///
    /// <para>The A2-006 gate checks that a size const is a literal and that the packed field widths
    /// add up to it. Neither of those reads a byte the codec wrote. These tests close the other
    /// half: that the literal equals the arithmetic its own comment claims, that the two
    /// codec-sizes.tsv rows this milestone added agree with the consts they duplicate, that the
    /// byte layout is the one the golden vectors were produced from, and that the three ingress
    /// rejections are coded rather than thrown.</para>
    ///
    /// <para><b>THE LAYOUT ASSERTIONS ARE NOT PEDANTRY.</b> The proposal this codec was landed from
    /// read the tick from offset 0 and sliced the movement payload at 6 — it never skipped the two
    /// header bytes its own <c>Serialize</c> wrote. A serialize/deserialize round-trip through that
    /// codec still PASSES field-for-field if the reader and writer share the mistake; only reading
    /// the bytes at named offsets catches it. That is why
    /// <see cref="TheHeaderIsAtZeroAndTheTickAtTwo"/> exists as a separate test from the round
    /// trip.</para>
    /// </summary>
    public sealed class D3OwnerCorrectionCodecTests
    {
        [Test]
        public void ByteSizeIsTheSumOfItsDeclaredParts()
        {
            // 2 (schema header) + 4 (AuthoritativeTick) + 2 (LastAcceptedSequence)
            //   + 77 (PlayerMovementState) = 85.
            Assert.That(OwnerCorrectionCodec.ByteSize, Is.EqualTo(85),
                "the literal must stay 85 — the pre-declared atom is the number, not the sum");
            Assert.That(
                OwnerCorrectionCodec.ByteSize,
                Is.EqualTo(SimStateBytes.HeaderSize + 4 + 2 + PlayerMovementStateCodec.ByteSize),
                "the literal must equal the derivation in its own comment; a movement-state " +
                "widening has to fail HERE rather than silently re-size the wire");
        }

        [Test]
        public void SerializeProducesExactlyByteSizeBytes()
        {
            Assert.That(OwnerCorrectionCodec.Serialize(default).Length,
                Is.EqualTo(OwnerCorrectionCodec.ByteSize));
            Assert.That(OwnerCorrectionCodec.Serialize(Populated()).Length,
                Is.EqualTo(OwnerCorrectionCodec.ByteSize));
        }

        /// <summary>
        /// The size is declared in TWO places by necessity — the literal const and
        /// codec-sizes.tsv — because A2-006 sizes a governed struct's fields by looking each
        /// field's TYPE up in that table. Duplication the rule creates and cannot avoid is
        /// duplication that has to be pinned.
        ///
        /// <para>The <c>PlayerMovementState</c> row is the load-bearing one (C-D3-1). Without it,
        /// <c>OwnerCorrection[3]</c> has no declared size, the packed-size cross-check cannot be
        /// computed, and the layout clause STOPS GOVERNING the struct rather than refusing loudly
        /// — the D-1 §4.4 hard-stop class, and the same shape that let <c>HealthState</c> go
        /// ungoverned for four C5 milestones.</para>
        /// </summary>
        [Test]
        public void TheCodecSizesTableAgreesWithTheLiteralConsts()
        {
            string root = Path.GetDirectoryName(UnityEngine.Application.dataPath) ?? ".";
            string path = Path.Combine(root, "Tools/boundary/a2/codec-sizes.tsv");
            Assert.That(File.Exists(path), Is.True, "codec-sizes.tsv is missing: " + path);

            int movementRow = -1, correctionMessageRow = -1;
            foreach (string line in File.ReadAllLines(path))
            {
                if (line.Length == 0 || line[0] == '#') continue;
                string[] c = line.Split('\t');
                if (c.Length < 2) continue;
                if (c[0] == "PlayerMovementState") movementRow = int.Parse(c[1]);
                if (c[0] == "OwnerCorrectionMessage") correctionMessageRow = int.Parse(c[1]);
            }

            Assert.That(movementRow, Is.EqualTo(PlayerMovementStateCodec.ByteSize),
                "codec-sizes.tsv PlayerMovementState disagrees with PlayerMovementStateCodec" +
                ".ByteSize — without an agreeing row, A2-006 cannot size OwnerCorrection[3] and " +
                "silently stops governing the struct (C-D3-1)");
            Assert.That(correctionMessageRow, Is.EqualTo(OwnerCorrectionCodec.ByteSize),
                "codec-sizes.tsv OwnerCorrectionMessage disagrees with OwnerCorrectionCodec" +
                ".ByteSize — A2-007's wire_size bills the RPC parameter from this row");
        }

        [Test]
        public void TheHeaderIsAtZeroAndTheTickAtTwo()
        {
            byte[] bytes = OwnerCorrectionCodec.Serialize(
                new OwnerCorrection(0x0A0B0C0Du, 0x0102, default));

            Assert.That(bytes[0], Is.EqualTo((byte)OwnerCorrection.CurrentSchemaVersion),
                "schema version, little-endian low byte, at offset 0");
            Assert.That(bytes[1], Is.EqualTo((byte)0), "schema version high byte at offset 1");

            Assert.That(bytes[2], Is.EqualTo((byte)0x0D), "tick byte 0 at offset 2, not offset 0");
            Assert.That(bytes[3], Is.EqualTo((byte)0x0C));
            Assert.That(bytes[4], Is.EqualTo((byte)0x0B));
            Assert.That(bytes[5], Is.EqualTo((byte)0x0A));

            Assert.That(bytes[6], Is.EqualTo((byte)0x02), "sequence byte 0 at offset 6");
            Assert.That(bytes[7], Is.EqualTo((byte)0x01));
        }

        /// <summary>
        /// The nested payload is byte-identical to what the movement codec writes standalone. This
        /// is what makes the codec-sizes row's 77 a fact about the wire rather than a number two
        /// files happen to share.
        /// </summary>
        [Test]
        public void TheMovementPayloadStartsAtEightAndIsTheMovementCodecsOwnBytes()
        {
            PlayerMovementState movement = PopulatedMovement();
            byte[] bytes = OwnerCorrectionCodec.Serialize(new OwnerCorrection(9u, 9, movement));
            byte[] standalone = PlayerMovementStateCodec.Serialize(movement);

            Assert.That(standalone.Length, Is.EqualTo(PlayerMovementStateCodec.ByteSize));
            for (int i = 0; i < standalone.Length; i++)
                Assert.That(bytes[SimStateBytes.HeaderSize + 6 + i], Is.EqualTo(standalone[i]),
                    "nested movement byte " + i + " differs from the standalone encoding");
        }

        [Test]
        public void EveryWireFieldSurvivesARoundTrip()
        {
            var correction = new OwnerCorrection(0xDEAD_BEEFu, 0xBEEF, PopulatedMovement());

            OwnerCorrectionParseResult parsed =
                OwnerCorrectionCodec.TryDeserialize(OwnerCorrectionCodec.Serialize(correction));

            Assert.That(parsed.Accepted, Is.True, parsed.ValidationCode);
            Assert.That(parsed.Code, Is.EqualTo(SimDiagnosticCode.None));
            Assert.That(parsed.ValidationCode, Is.EqualTo(string.Empty));

            Assert.That(parsed.Correction.AuthoritativeTick, Is.EqualTo(0xDEAD_BEEFu));
            Assert.That(parsed.Correction.LastAcceptedSequence, Is.EqualTo((ushort)0xBEEF));

            PlayerMovementState back = parsed.Correction.MovementState;
            PlayerMovementState expected = PopulatedMovement();
            Assert.That(back.Position.X, Is.EqualTo(expected.Position.X));
            Assert.That(back.Position.Y, Is.EqualTo(expected.Position.Y));
            Assert.That(back.Position.Z, Is.EqualTo(expected.Position.Z));
            Assert.That(back.PreviousPosition.Z, Is.EqualTo(expected.PreviousPosition.Z));
            Assert.That(back.Velocity.X, Is.EqualTo(expected.Velocity.X));
            Assert.That(back.Acceleration.Y, Is.EqualTo(expected.Acceleration.Y));
            Assert.That(back.SimulationTick, Is.EqualTo(expected.SimulationTick));
            Assert.That(back.DiveRamp, Is.EqualTo(expected.DiveRamp));
            Assert.That(back.GroundExemptTimer, Is.EqualTo(expected.GroundExemptTimer));
            Assert.That(back.SkiExitTimer, Is.EqualTo(expected.SkiExitTimer));
            Assert.That(back.ReattachTimer, Is.EqualTo(expected.ReattachTimer));
            Assert.That(back.LastLandingQuality, Is.EqualTo(expected.LastLandingQuality));
            Assert.That(back.WasGrounded, Is.True);
            Assert.That(back.Skiing, Is.True);
            Assert.That(back.Jetting, Is.True);
            Assert.That(back.Diving, Is.True);
            Assert.That(back.Attached, Is.True);
        }

        [Test]
        public void TheTickAndSequenceExtremesSurvive()
        {
            foreach (uint tick in new[] { 0u, 1u, 0x8000_0000u, 0xFFFF_FFFEu, uint.MaxValue })
            foreach (ushort sequence in new ushort[] { 0, 1, 0x8000, 0xFFFE, ushort.MaxValue })
            {
                OwnerCorrectionParseResult parsed = OwnerCorrectionCodec.TryDeserialize(
                    OwnerCorrectionCodec.Serialize(new OwnerCorrection(tick, sequence, default)));

                Assert.That(parsed.Accepted, Is.True, "tick " + tick + " sequence " + sequence);
                Assert.That(parsed.Correction.AuthoritativeTick, Is.EqualTo(tick));
                Assert.That(parsed.Correction.LastAcceptedSequence, Is.EqualTo(sequence));
            }
        }

        [Test]
        public void ADefaultCorrectionRoundTrips()
        {
            OwnerCorrectionParseResult parsed =
                OwnerCorrectionCodec.TryDeserialize(OwnerCorrectionCodec.Serialize(default));

            Assert.That(parsed.Accepted, Is.True, parsed.ValidationCode);
            Assert.That(parsed.Correction.AuthoritativeTick, Is.EqualTo(0u));
            Assert.That(parsed.Correction.LastAcceptedSequence, Is.EqualTo((ushort)0));
            Assert.That(parsed.Correction.MovementState.SimulationTick, Is.EqualTo(0L));
        }

        /// <summary>
        /// A short (or long) buffer is a coded rejection, not an exception. This runs on the
        /// ingress path: throwing on a remote peer's bytes is a denial-of-service primitive.
        /// </summary>
        [Test]
        public void AWrongLengthBufferIsRejectedWithACode()
        {
            foreach (int length in new[] { 0, 1, OwnerCorrectionCodec.ByteSize - 1,
                                           OwnerCorrectionCodec.ByteSize + 1 })
            {
                OwnerCorrectionParseResult parsed =
                    OwnerCorrectionCodec.TryDeserialize(new byte[length]);

                Assert.That(parsed.Accepted, Is.False, "length " + length + " must be refused");
                Assert.That(parsed.Code, Is.EqualTo(SimDiagnosticCode.CommandRangeInvalid),
                    "OQ-6 fixed D-3's code set at M3; malformed input reuses the planner's code");
                Assert.That(parsed.ValidationCode, Is.EqualTo("correction.byte_length"));
            }
        }

        /// <summary>
        /// The schema header is VALIDATED, not merely skipped. Without this, a peer on a different
        /// schema would have every field decoded at the right offsets and the wrong meaning —
        /// which is exactly what <c>SimStateBytes.ReadHeader</c> exists to prevent, and what the
        /// reviewed proposal omitted.
        /// </summary>
        [Test]
        public void AWrongSchemaHeaderIsRejectedWithACodeRatherThanThrowing()
        {
            foreach (ushort wrong in new ushort[] { 0, 2, 0xFFFF })
            {
                byte[] bytes = OwnerCorrectionCodec.Serialize(Populated());
                bytes[0] = (byte)wrong;
                bytes[1] = (byte)(wrong >> 8);

                OwnerCorrectionParseResult parsed = OwnerCorrectionCodec.TryDeserialize(bytes);

                Assert.That(parsed.Accepted, Is.False, "schema " + wrong + " must be refused");
                Assert.That(parsed.Code, Is.EqualTo(SimDiagnosticCode.CommandRangeInvalid));
                Assert.That(parsed.ValidationCode, Is.EqualTo("correction.schema_version"));
            }
        }

        /// <summary>
        /// Field validation happens BEFORE acceptance, and it reports the typed cause. A NaN that
        /// reached <c>PlayerMotor.RestoreSimulationState</c> would throw from inside the movement
        /// tick; here it is a counted rejection at the edge.
        /// </summary>
        [Test]
        public void ANonFiniteMovementStateIsRejectedWithItsOwnValidationCode()
        {
            PlayerMovementState movement = PopulatedMovement();
            movement.Velocity = new SimVec3(float.NaN, 0f, 0f);

            OwnerCorrectionParseResult parsed = OwnerCorrectionCodec.TryDeserialize(
                OwnerCorrectionCodec.Serialize(new OwnerCorrection(5u, 5, movement)));

            Assert.That(parsed.Accepted, Is.False);
            Assert.That(parsed.Code, Is.EqualTo(SimDiagnosticCode.CommandRangeInvalid));
            Assert.That(parsed.ValidationCode, Is.EqualTo("movement.non_finite_vector"),
                "the SimDiagnosticCode says the payload was invalid; the validation code says " +
                "which field made it so (§C6)");
        }

        [Test]
        public void ARejectedParseCarriesNoCorrection()
        {
            OwnerCorrectionParseResult parsed = OwnerCorrectionCodec.TryDeserialize(new byte[3]);

            Assert.That(parsed.Accepted, Is.False);
            Assert.That(parsed.Correction.AuthoritativeTick, Is.EqualTo(0u));
            Assert.That(parsed.Correction.LastAcceptedSequence, Is.EqualTo((ushort)0));
        }

        [Test]
        public void TheProtocolMessageRowDeclaresEnoughRoomForThePayload()
        {
            string root = Path.GetDirectoryName(UnityEngine.Application.dataPath) ?? ".";
            string path = Path.Combine(root, "Tools/boundary/a2/protocol-messages.tsv");
            Assert.That(File.Exists(path), Is.True, "protocol-messages.tsv is missing: " + path);

            int max = -1;
            string delivery = null;
            foreach (string line in File.ReadAllLines(path))
            {
                if (line.Length == 0 || line[0] == '#') continue;
                string[] c = line.Split('\t');
                if (c.Length < 4) continue;
                if (c[1] != "NetworkPlayerOwnership.OwnerCorrectionRpc") continue;
                max = int.Parse(c[2]);
                delivery = c[3];
            }

            Assert.That(max, Is.GreaterThan(0), "the OwnerCorrectionRpc row is missing");
            // 48 = rpc_framing_allowance_bytes, Tools/boundary/a2/config.tsv. The pre-declared
            // 128 could not hold 85 + 48 = 133; this test is the arithmetic that caught it.
            Assert.That(max, Is.GreaterThanOrEqualTo(OwnerCorrectionCodec.ByteSize + 48),
                "max_size_bytes must cover the payload plus the framing allowance");
            Assert.That(delivery, Is.EqualTo("Reliable"),
                "the pre-declared ledger row is the reviewed delivery decision");
        }

        /// <summary>
        /// 85 must not collide with any other governed codec's size, or a length-dispatching
        /// round-trip loop — which the M6 apply script's post-append check is — would mis-decode
        /// one of them silently. D-1 asserted this for 14 and 61; this is the same live trap for
        /// 85, and it runs NOW rather than waiting for the goldens, because the collision would be
        /// discovered by the very script the assertion protects.
        /// </summary>
        [Test]
        public void TheNewCodecSizeDoesNotCollideWithTheExistingOnes()
        {
            int[] sizes =
            {
                HealthStateCodec.ByteSize,
                ProjectileStateCodec.ByteSize,
                PackControllerStateCodec.ByteSize,
                PlayerCommandCodec.ByteSize,
                PlayerCommandPacketCodec.ByteSize,
                PlayerMovementStateCodec.ByteSize,
                OwnerCorrectionCodec.ByteSize
            };
            var seen = new System.Collections.Generic.HashSet<int>();
            foreach (int size in sizes)
                Assert.That(seen.Add(size), Is.True,
                    "byte size " + size + " is shared by two codecs — a length-dispatching " +
                    "round-trip loop would mis-decode one of them silently");
        }

        static OwnerCorrection Populated() =>
            new OwnerCorrection(0x1234_5678u, 0x9ABC, PopulatedMovement());

        static PlayerMovementState PopulatedMovement()
        {
            var movement = default(PlayerMovementState);
            movement.Position = new SimVec3(-1250.5f, 396.842f, -0.007f);
            movement.PreviousPosition = new SimVec3(-1249.25f, 396.5f, -0.006f);
            movement.Velocity = new SimVec3(-65.5f, 0f, 65.5f);
            movement.Acceleration = new SimVec3(0f, -9.81f, -0.25f);
            movement.SimulationTick = 1234567890123L;
            movement.DiveRamp = 1f;
            movement.GroundExemptTimer = 0.125f;
            movement.SkiExitTimer = 0.25f;
            movement.ReattachTimer = 0.5f;
            movement.LastLandingQuality = 0f;
            movement.WasGrounded = true;
            movement.Skiing = true;
            movement.Jetting = true;
            movement.Diving = true;
            movement.Attached = true;
            return movement;
        }
    }
}
