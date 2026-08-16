using System.Reflection;
using NUnit.Framework;
using Tarsiege.Networking;
using Tarsiege.Simulation;
using UnityEngine;

namespace Tarsiege.Tests.Networking
{
    /// <summary>
    /// PROTOCOL v13 — the two atoms, asserted where they can actually fail.
    ///
    /// <para><b>Atom 1, the action-pulse channel.</b> Before v13 a dedicated server could not be
    /// told to toggle a pack, throw a grenade, drop a mine or use a station: <c>CommandButton</c>
    /// carried Jet|Ski|Fire and nothing else, so those four actions existed only on the local
    /// input path and were unreachable over the wire. The four new bits are LEVELS, and the
    /// tests below are chosen for the one way that discipline is usually lost — a button held
    /// down, or a command re-sent under §C2 redundancy, driving the toggle more than once.</para>
    ///
    /// <para><b>Atom 2, quantized aim pitch in the replicated avatar state.</b> The baseline
    /// carried <c>HeadingDegrees</c> only, so every remote proxy aimed at the horizon. These
    /// tests pin the field's presence, its bounds, its round trip and its exact byte cost; they
    /// deliberately assert NOTHING about consumption, which this bump does not wire.</para>
    /// </summary>
    public sealed class V13LaunchBumpTests
    {
        static readonly Tarsiege.Simulation.EntityId Owner =
            new Tarsiege.Simulation.EntityId(0x0004_0000_0000_0013UL);

        static SimPlayerCommand Convert(in PlayerCommand command, uint simTick)
        {
            MethodInfo mapper = typeof(PlayerCommandIngress).GetMethod(
                "ToSimCommand", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(mapper, Is.Not.Null);
            return (SimPlayerCommand)mapper.Invoke(null, new object[] { Owner, command, simTick });
        }

        static PlayerCommand Wire(uint tick, ushort sequence, CommandButton buttons) =>
            new PlayerCommand(tick, sequence, 0, 0, 0, 0, buttons, 0);

        // ───────────────────────────── Atom 1: ingress validation ─────────────────────────────

        /// <summary>
        /// Every bit inside the widened mask is admitted, and the ONE bit outside it is still
        /// rejected. Both halves matter: a mask that accepted everything would make
        /// <c>ValidateFields</c>'s undefined-bit branch dead code and the codec fuzz gate
        /// vacuous, and a mask that rejected the new bits would make the channel unusable.
        /// </summary>
        [Test]
        public void TheWidenedButtonMaskAdmitsTheFourActionBitsAndStillRejectsTheUndefinedOne()
        {
            Assert.That((byte)CommandButton.DefinedMask, Is.EqualTo(127),
                "v13 defines bits 0..6; bit 7 is the reserved one that keeps the rejection " +
                "branch reachable");

            for (int bit = 0; bit < 7; bit++)
                Assert.That(
                    Wire(1, 1, (CommandButton)(1 << bit)).ValidateFields(),
                    Is.EqualTo(SimDiagnosticCode.None),
                    "bit " + bit + " is inside DefinedMask and must validate");

            Assert.That(Wire(1, 1, CommandButton.DefinedMask).ValidateFields(),
                Is.EqualTo(SimDiagnosticCode.None),
                "all seven levels held at once is a legal command, not a suspicious one");

            Assert.That(Wire(1, 1, (CommandButton)0x80).ValidateFields(),
                Is.EqualTo(SimDiagnosticCode.CommandRangeInvalid),
                "the reserved bit is REJECTED, never masked-and-accepted");
            Assert.That(Wire(1, 1, (CommandButton)0xFF).ValidateFields(),
                Is.EqualTo(SimDiagnosticCode.CommandRangeInvalid));
        }

        /// <summary>
        /// The new bits add no bytes and no new rejection path: the whole channel rides in the
        /// existing <c>Buttons</c> byte. This is the claim that makes Atom 1 free on the wire,
        /// and it is worth pinning because the obvious alternative — a second byte, or a
        /// count-prefixed action list — would have been an unbounded ingress surface.
        /// </summary>
        [Test]
        public void TheActionChannelCostsZeroWireBytesAndAddsNoUnboundedField()
        {
            Assert.That(PlayerCommandCodec.ByteSize, Is.EqualTo(14));
            Assert.That(PlayerCommandPacketCodec.ByteSize, Is.EqualTo(61));

            byte[] bytes = PlayerCommandCodec.Serialize(
                Wire(9, 9, CommandButton.DefinedMask));
            Assert.That(bytes.Length, Is.EqualTo(14));
            Assert.That(bytes[12], Is.EqualTo(127), "the seven levels are one byte at offset 12");

            PlayerCommand back = PlayerCommandCodec.Deserialize(bytes);
            Assert.That(back.Buttons, Is.EqualTo(CommandButton.DefinedMask));
        }

        /// <summary>The wire-to-sim fan-out reaches all four new levels independently.</summary>
        [Test]
        public void TheIngressConversionFansTheFourActionLevelsOutIndependently()
        {
            SimPlayerCommand only = Convert(Wire(1, 1, CommandButton.Grenade), 1u);
            Assert.That(only.GrenadeHeld, Is.True);
            Assert.That(only.PackHeld, Is.False);
            Assert.That(only.MineHeld, Is.False);
            Assert.That(only.InteractHeld, Is.False);

            SimPlayerCommand all = Convert(Wire(1, 1, CommandButton.DefinedMask), 1u);
            Assert.That(all.Buttons, Is.EqualTo(CommandButton.DefinedMask),
                "re-assembling the levels must be the exact inverse of the fan-out");
        }

        // ───────────────────────────── Atom 1: the edge discipline ────────────────────────────

        /// <summary>
        /// THE MACHINE-GUN TEST. A held level, re-asserted for many consecutive ticks — which is
        /// what §C2's current + previous 3 redundancy and a player leaning on the key both
        /// produce — must yield exactly ONE press edge. The arithmetic is
        /// <c>current &amp; ~previous</c>; this pins the property at the level the applier
        /// consumes it, so a future edit that swapped in "is the bit set" fails here rather than
        /// in a playtest with a strobing cloak.
        /// </summary>
        [Test]
        public void AHeldActionLevelProducesExactlyOnePressEdge()
        {
            CommandButton previous = CommandButton.None;
            int presses = 0;
            for (int tick = 0; tick < 30; tick++)
            {
                CommandButton current = CommandButton.Pack;
                if ((ButtonEdges.Pressed(current, previous) & CommandButton.Pack) != 0) presses++;
                previous = current;
            }
            Assert.That(presses, Is.EqualTo(1),
                "thirty ticks of a held pack level is one press, not thirty");

            // Release and press again: a second, genuine press.
            Assert.That(ButtonEdges.Pressed(CommandButton.None, previous) & CommandButton.Pack,
                Is.EqualTo(CommandButton.None), "a release is not a press");
            previous = CommandButton.None;
            Assert.That(ButtonEdges.Pressed(CommandButton.Pack, previous) & CommandButton.Pack,
                Is.EqualTo(CommandButton.Pack));
        }

        /// <summary>
        /// §C16's missing-command policy must not manufacture an action. The HOLD arm repeats
        /// the previous level (pressed edge = 0 by arithmetic) and the ZERO arm releases it
        /// (pressed edge = 0 because a release is not a press), so neither arm can toggle a pack
        /// on a dropped packet. Both arms are asserted, because the failure modes differ: a hold
        /// that zeroed would re-press on recovery, and a zero arm that held would leave an action
        /// asserted forever.
        /// </summary>
        [Test]
        public void NeitherMissingCommandArmCanManufactureAnActionPress()
        {
            var held = new SimPlayerCommand(
                Owner, 100u, 55, 0f, 0f, 0f, 0f, false, false, false,
                packHeld: true, grenadeHeld: true, mineHeld: false, interactHeld: false,
                weaponSlot: 1);

            var holdArm = new MissingCommandResolver(MissingCommandPolicy.HoldLastInput, 6);
            holdArm.Observe(held);
            SimPlayerCommand holdFill = holdArm.ResolveMissing(Owner, 101u, out _, out _);
            Assert.That(holdFill.PackHeld, Is.True, "the hold arm REPEATS the action levels");
            Assert.That(holdFill.GrenadeHeld, Is.True);
            Assert.That(ButtonEdges.Pressed(holdFill.Buttons, held.Buttons),
                Is.EqualTo(CommandButton.None),
                "repeating a level yields x & ~x == 0 presses");

            var zeroArm = new MissingCommandResolver(MissingCommandPolicy.ZeroInput, 6);
            zeroArm.Observe(held);
            SimPlayerCommand zeroFill = zeroArm.ResolveMissing(Owner, 101u, out _, out _);
            Assert.That(zeroFill.PackHeld, Is.False, "the zero arm RELEASES the action levels");
            Assert.That(zeroFill.GrenadeHeld, Is.False);
            Assert.That(ButtonEdges.Pressed(zeroFill.Buttons, held.Buttons),
                Is.EqualTo(CommandButton.None),
                "releasing is not pressing");
        }

        /// <summary>
        /// THE WHOLE CHAIN, SERVER-SIDE: applier -> avatar -> PackController. A four-tick held
        /// burst toggles the pack ONCE, and a release-then-press toggles it once more. This is
        /// the test that would have caught a level treated as an edge anywhere between
        /// <c>ApplyCommand</c> and <c>ToggleActive</c>, including in the avatar seam.
        /// </summary>
        [Test]
        public void AHeldPackLevelTogglesTheAuthoritativePackExactlyOnce()
        {
            var applier = new PlayerAvatarCommandApplier();
            var go = new GameObject("V13PackEdge");
            PackDefinition definition = ScriptableObject.CreateInstance<PackDefinition>();
            try
            {
                // ShieldPack is registered and carries NO behaviour flags, so ToggleActive
                // exercises the toggle itself rather than cloak/jammer presentation.
                definition.packId = "ShieldPack";
                definition.kind = PackKind.ActiveToggle;
                definition.passiveEffect = PassiveEffect.None;

                PlayerAvatar avatar = go.AddComponent<PlayerAvatar>();
                PackController packs = go.AddComponent<PackController>();
                avatar.packs = packs;
                packs.Equip(definition);
                Assert.That(packs.IsActive, Is.False);
                Assert.That(applier.Register(Owner, avatar), Is.True);

                for (uint tick = 1; tick <= 4; tick++)
                {
                    applier.BeginApplyTick(tick);
                    applier.ApplyCommand(new SimPlayerCommand(
                        Owner, tick, (ushort)tick, 0f, 0f, 0f, 0f, false, false, false,
                        packHeld: true, grenadeHeld: false, mineHeld: false,
                        interactHeld: false, weaponSlot: 0));
                    applier.EndApplyTick(tick);
                }

                Assert.That(packs.IsActive, Is.True,
                    "four ticks of a held pack level is ONE toggle");
                Assert.That(applier.PackEdgeCount, Is.EqualTo(1),
                    "and the authority counted exactly one honoured press");

                // Release, then press again — the second genuine press toggles it back.
                applier.BeginApplyTick(5u);
                applier.ApplyCommand(new SimPlayerCommand(
                    Owner, 5u, 5, 0f, 0f, 0f, 0f, false, false, false,
                    false, false, false, false, 0));
                applier.EndApplyTick(5u);
                Assert.That(packs.IsActive, Is.True, "a release toggles nothing");
                Assert.That(applier.PackEdgeCount, Is.EqualTo(1));

                applier.BeginApplyTick(6u);
                applier.ApplyCommand(new SimPlayerCommand(
                    Owner, 6u, 6, 0f, 0f, 0f, 0f, false, false, false,
                    packHeld: true, grenadeHeld: false, mineHeld: false,
                    interactHeld: false, weaponSlot: 0));
                applier.EndApplyTick(6u);
                Assert.That(packs.IsActive, Is.False, "the second press toggles it off");
                Assert.That(applier.PackEdgeCount, Is.EqualTo(2));
            }
            finally
            {
                Object.DestroyImmediate(go);
                Object.DestroyImmediate(definition);
            }
        }

        /// <summary>
        /// A held action across MISSING ticks still toggles once. The applier records the level
        /// on the fill path too, so the hold arm's repeat cannot re-press and the zero arm's
        /// release cannot re-arm one either — the case a latch that only updated on applied
        /// commands would get wrong, and the reason the fill path writes the level at all.
        /// </summary>
        [Test]
        public void AHeldPackLevelSurvivingMissingTicksStillTogglesOnce()
        {
            var applier = new PlayerAvatarCommandApplier();
            var go = new GameObject("V13PackEdgeAcrossFills");
            PackDefinition definition = ScriptableObject.CreateInstance<PackDefinition>();
            try
            {
                definition.packId = "ShieldPack";
                definition.kind = PackKind.ActiveToggle;
                PlayerAvatar avatar = go.AddComponent<PlayerAvatar>();
                PackController packs = go.AddComponent<PackController>();
                avatar.packs = packs;
                packs.Equip(definition);
                Assert.That(applier.Register(Owner, avatar), Is.True);

                applier.BeginApplyTick(1u);
                applier.ApplyCommand(new SimPlayerCommand(
                    Owner, 1u, 1, 0f, 0f, 0f, 0f, false, false, false,
                    packHeld: true, grenadeHeld: false, mineHeld: false,
                    interactHeld: false, weaponSlot: 0));
                applier.EndApplyTick(1u);
                Assert.That(packs.IsActive, Is.True);

                // Three ticks with nothing to apply: the hold arm serves the same levels.
                for (uint tick = 2; tick <= 4; tick++)
                {
                    applier.BeginApplyTick(tick);
                    applier.EndApplyTick(tick);
                }

                // The real command returns, still held.
                applier.BeginApplyTick(5u);
                applier.ApplyCommand(new SimPlayerCommand(
                    Owner, 5u, 2, 0f, 0f, 0f, 0f, false, false, false,
                    packHeld: true, grenadeHeld: false, mineHeld: false,
                    interactHeld: false, weaponSlot: 0));
                applier.EndApplyTick(5u);

                Assert.That(applier.PackEdgeCount, Is.EqualTo(1),
                    "a held level that spans a stalled link is still one press");
                Assert.That(packs.IsActive, Is.True);
            }
            finally
            {
                Object.DestroyImmediate(go);
                Object.DestroyImmediate(definition);
            }
        }

        // ─────────────────────────── Atom 2: quantized aim pitch ──────────────────────────────

        /// <summary>
        /// The field exists on both replicated shapes, and its byte cost is exactly the two
        /// bytes the preregistration claims. Pinning the sizes here is what makes the claim
        /// falsifiable: a float would still round-trip and would cost twice as much.
        /// </summary>
        [Test]
        public void TheAimPitchFieldCostsExactlyTwoBytesOnBothReplicatedShapes()
        {
            Assert.That(AvatarBaselineFullCodec.ByteSize, Is.EqualTo(669),
                "667 + 2 bytes of quantized aim pitch");
            Assert.That(AvatarStateDeltaCodec.MaxByteSize, Is.EqualTo(654),
                "652 + 2 bytes of quantized aim pitch");
        }

        /// <summary>
        /// Round trip through the real codecs at the extremes a sign-blind or width-blind
        /// encoder loses, including the exact degree value the units are supposed to mean.
        /// </summary>
        [Test]
        public void AimPitchRoundTripsThroughBothCodecsAtItsExtremes()
        {
            foreach (short units in new short[]
                     { 0, 1, -1, 256, -256, PlayerCommand.MaxPitchUnits,
                       (short)(-PlayerCommand.MaxPitchUnits) })
            {
                AvatarBaselineFull full = BaselineFull(units);
                Assert.That(
                    AvatarBaselineFullCodec.TryDeserialize(
                        AvatarBaselineFullCodec.Serialize(full),
                        out AvatarBaselineFull decodedFull, out _),
                    Is.True, "full baseline must round trip at " + units);
                Assert.That(decodedFull.PitchUnits, Is.EqualTo(units));

                AvatarStateDelta delta = Delta(units);
                Assert.That(
                    AvatarStateDeltaCodec.TryDeserialize(
                        AvatarStateDeltaCodec.Serialize(delta),
                        out AvatarStateDelta decodedDelta, out _),
                    Is.True, "delta must round trip at " + units);
                Assert.That(decodedDelta.PitchUnits, Is.EqualTo(units));
            }

            Assert.That(BaselineFull(256).PitchDegrees, Is.EqualTo(1f).Within(1e-6f),
                "256 units is exactly one degree, the same convention PlayerCommand uses");
            Assert.That(
                BaselineFull(PlayerCommand.MaxPitchUnits).PitchDegrees,
                Is.EqualTo(89f).Within(1e-4f));
        }

        /// <summary>
        /// A snapshot outside the legal band is REJECTED rather than clamped, matching how
        /// every other field of these structs behaves: a clamped snapshot is a silently
        /// different state, and the decode path must not admit one.
        /// </summary>
        [Test]
        public void AnOutOfBandAimPitchIsRejectedRatherThanClamped()
        {
            AvatarBaselineFull full = BaselineFull((short)(PlayerCommand.MaxPitchUnits + 1));
            Assert.That(full.Validate().IsValid, Is.False);
            Assert.That(full.Validate().Code, Is.EqualTo("baseline.pitch_range"));

            AvatarStateDelta delta = Delta((short)(-PlayerCommand.MaxPitchUnits - 1));
            Assert.That(delta.Validate().IsValid, Is.False);
            Assert.That(delta.Validate().Code, Is.EqualTo("baseline.pitch_range"));

            // And the decoder refuses the bytes rather than returning a clamped struct.
            var bytes = new byte[AvatarBaselineFullCodec.ByteSize];
            byte[] legal = AvatarBaselineFullCodec.Serialize(BaselineFull(0));
            System.Array.Copy(legal, bytes, legal.Length);
            bytes[51] = 0xFF;
            bytes[52] = 0x7F;   // short.MaxValue, far outside the band
            Assert.That(
                AvatarBaselineFullCodec.TryDeserialize(bytes, out _, out _), Is.False);
        }

        static AvatarBaselineFull BaselineFull(short pitchUnits) =>
            new AvatarBaselineFull
            {
                EntityId = 1UL,
                AuthoritativeTick = 7U,
                Generation = 1U,
                LayoutFingerprint = 1UL,
                ArmourManifestContentId = 1U,
                WeaponCount = 0,
                HeadingDegrees = 90f,
                PitchUnits = pitchUnits,
                ComponentMask = 0x7f,
                ComponentPayloads = FullComponents()
            };

        static AvatarStateDelta Delta(short pitchUnits)
        {
            byte[] movement = PlayerMovementStateCodec.Serialize(default);
            return new AvatarStateDelta
            {
                EntityId = 1UL,
                AuthoritativeTick = 7U,
                Generation = 1U,
                BaselineTick = 6U,
                LayoutFingerprint = 1UL,
                HeadingDegrees = 90f,
                PitchUnits = pitchUnits,
                ComponentMask = 0x01,
                PayloadLength = (ushort)movement.Length,
                ComponentPayloads = movement
            };
        }

        static byte[] FullComponents()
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
            var payload = new byte[AvatarBaselineComponentLayout.FullPayloadSize];
            int offset = 0;
            for (int i = 0; i < parts.Length; i++)
            {
                System.Buffer.BlockCopy(parts[i], 0, payload, offset, parts[i].Length);
                offset += parts[i].Length;
            }
            return payload;
        }
    }
}
