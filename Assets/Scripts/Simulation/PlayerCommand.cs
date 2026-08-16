using System;

namespace Tarsiege.Simulation
{
    /// <summary>
    /// Button state as a LEVEL, never as an edge. This distinction carries §C16's sharpest
    /// rule structurally instead of by convention.
    ///
    /// <para>§C16: "Held input may be repeated for a missing command only under an explicit
    /// bounded rule. Pressed edges are never synthesized and never repeated — a re-sent edge
    /// fires a second shot." An enum whose bits mean "fire was pressed this tick" makes that
    /// rule a thing every call site must remember. An enum whose bits mean "fire is down"
    /// makes it arithmetic: the edge is <c>current &amp; ~previous</c>, so repeating a held
    /// command necessarily yields <c>x &amp; ~x == 0</c> edges. There is no code path that
    /// repeats a command AND synthesizes an edge, because the representation cannot express
    /// one.</para>
    ///
    /// <para>MEMBERS ARE PLAIN INTEGERS, NOT SHIFTS, AND THAT IS A GATE REQUIREMENT RATHER
    /// THAN A STYLE. The A2 scanner prints the TEXT after <c>=</c> and only computes a value
    /// when that text is a plain integer (Tools/boundary/a2/lib/scan-cs.awk). Written as
    /// <c>1 &lt;&lt; 0</c> and <c>Jet | Ski | Fire</c> the values are never normalised, so
    /// A2-004's duplicate-value check cannot see a collision between DefinedMask and a future
    /// <c>= 7</c> member. The shift form is a readability preference; the duplicate-value gate
    /// is a protocol guarantee.</para>
    ///
    /// <para>Values are protocol-visible. Append-only; never renumber — the same rule
    /// <see cref="SimStage"/> and <see cref="SimDiagnosticCode"/> state, for the same reason:
    /// an archived trace carries the number.</para>
    /// </summary>
    [Flags]
    public enum CommandButton : byte
    {
        None = 0,

        /// <summary>Jet is held. 1 &lt;&lt; 0, written as a plain integer.</summary>
        Jet = 1,

        /// <summary>Ski is held. 1 &lt;&lt; 1.</summary>
        Ski = 2,

        /// <summary>Fire is held. 1 &lt;&lt; 2.</summary>
        Fire = 4,

        /// <summary>
        /// Pack ability is held. 1 &lt;&lt; 3. NEW AT v13.
        ///
        /// <para>A LEVEL, exactly like <see cref="Fire"/>, and the discipline matters more here
        /// than anywhere else in this enum because the consumer is a TOGGLE:
        /// <c>PackController.ToggleActive</c> flips cloak/jammer on and off and detonates a
        /// satchel. A bit meaning "pack was pressed" would toggle four times per press under
        /// §C2's current + previous 3 redundancy, and again on every held-fill tick §C16's
        /// missing-command policy serves — a cloak that strobes at 60 Hz. As a level, the edge is
        /// <c>current &amp; ~previous</c>, a repeat yields <c>x &amp; ~x == 0</c>, and a held
        /// button cannot machine-gun the toggle by arithmetic rather than by a guard.</para>
        /// </summary>
        Pack = 8,

        /// <summary>Grenade throw is held. 1 &lt;&lt; 4. NEW AT v13; see <see cref="Pack"/>.</summary>
        Grenade = 16,

        /// <summary>Mine drop is held. 1 &lt;&lt; 5. NEW AT v13; see <see cref="Pack"/>.</summary>
        Mine = 32,

        /// <summary>
        /// Interact (station, vehicle seat, deployable) is held. 1 &lt;&lt; 6. NEW AT v13.
        ///
        /// <para>The bit carries the INTENT only. What the server does with it is
        /// <c>InteractionProbe.TryInteract</c> — the same seam the local input path uses — and
        /// which loadout a station refits to has no wire representation in v13 and is named in
        /// the preregistration as deliberately out of scope.</para>
        /// </summary>
        Interact = 64,

        /// <summary>
        /// Every bit this protocol version defines — Jet | Ski | Fire | Pack | Grenade | Mine |
        /// Interact, i.e. bits 0..6. A packet with a bit outside this mask is REJECTED, not
        /// masked-and-accepted.
        ///
        /// <para>WIDENED 7 -&gt; 127 AT v13, and bit 7 (128) stays undefined on purpose: it is the
        /// one remaining bit of this byte, and leaving it outside the mask keeps
        /// <c>ValidateFields</c>'s undefined-bit branch REACHABLE, which is what the codec fuzz
        /// gate asserts against. A mask of 255 would make that branch dead and the gate
        /// vacuous.</para>
        ///
        /// <para>Rejecting is the right call and it is worth being explicit about why, because
        /// "ignore unknown bits" is the usual forward-compatibility instinct. §C8 already
        /// rejects a mismatched peer at connection approval on protocol version — and that
        /// path is landed and typed (<c>ConnectionApprovalGate.Decide</c> returns
        /// <see cref="SimDiagnosticCode.ProtocolVersionMismatch"/>) — so a correctly-versioned
        /// client CANNOT be the source of an unknown bit; only a corrupted or hostile one can.
        /// Masking would convert a detectable protocol violation into a silently different
        /// input, which is the class of bug §C13 exists to make diagnosable.</para>
        /// </summary>
        DefinedMask = 127
    }

    /// <summary>
    /// Derives edges from two consecutive LEVEL samples. The only sanctioned way to ask
    /// "was fire pressed this tick".
    ///
    /// <para>THE SERVER DERIVES EDGES FROM CONSECUTIVE ACCEPTED COMMANDS AND NOTHING
    /// SYNTHESIZES ONE. The drain holds the previous accepted level per entity and calls
    /// <see cref="Pressed"/> once; there is no other producer of an edge in the ingress path.
    /// A repeated level therefore yields zero pressed bits by arithmetic rather than by a
    /// masking step someone could omit.</para>
    /// </summary>
    public static class ButtonEdges
    {
        /// <summary>Bits that went 0 -&gt; 1 between <paramref name="previous"/> and <paramref name="current"/>.</summary>
        public static CommandButton Pressed(CommandButton current, CommandButton previous) =>
            (CommandButton)((byte)current & ~(byte)previous & (byte)CommandButton.DefinedMask);

        /// <summary>Bits that went 1 -&gt; 0.</summary>
        public static CommandButton Released(CommandButton current, CommandButton previous) =>
            (CommandButton)((byte)previous & ~(byte)current & (byte)CommandButton.DefinedMask);
    }

    /// <summary>
    /// One tick of owner intent. §C16: "carrying quantized input and action intent — never
    /// displacement, never hit results (§C15.2)."
    ///
    /// <para>EVERY FIELD IS AN INTEGER, AND THAT IS THE POINT. The pre-D-1 RPC took
    /// <c>float moveX, float moveY, float yaw, float pitch</c> and had to check
    /// <c>!Finite(...)</c> on all four before it could check anything else — a NaN compares
    /// false against every bound, so an unguarded range test admits it. Quantizing on the
    /// client removes the failure mode rather than guarding it: no bit pattern of an sbyte,
    /// ushort or short is NaN or infinity, so <see cref="SimDiagnosticCode.CommandNonFinite"/>
    /// is UNREACHABLE from a decoded packet. That consequence is recorded rather than
    /// discovered: the fuzz gate must not read "every registered code is reachable".</para>
    ///
    /// <para>Field order IS the wire order and is protocol-visible; the config.tsv layout
    /// clause governs the list.</para>
    /// </summary>
    public readonly struct PlayerCommand : IEquatable<PlayerCommand>
    {
        /// <summary>
        /// Schema version for the PACKET header, not for this struct — one header per packet,
        /// never one per command. Four headers per packet would be 8 bytes of pure repetition
        /// at 60 Hz (480 B/s per client) describing four copies of a layout that cannot differ
        /// inside one packet.
        /// </summary>
        public const ushort CurrentSchemaVersion = 1;

        // --------------------------------------------------------------- quantization

        /// <summary>
        /// Move axes are sbyte. 127 is full deflection; -128 is REJECTED.
        ///
        /// <para>sbyte spans [-128, 127], which is asymmetric, so -128 has no legitimate
        /// meaning under a symmetric [-1, 1] input range. Clamping it to -127 would be the
        /// quiet choice and the wrong one: it makes two distinct wire values decode
        /// identically, which breaks the "re-delivering an accepted command changes no state"
        /// property — a client could flip between two encodings of the same command and defeat
        /// any byte-level dedup a later bundle wants to add.</para>
        /// </summary>
        public const sbyte MoveUnit = 127;

        /// <summary>
        /// Degrees per yaw unit. Yaw is a ushort over the full turn: 0 -&gt; 0°, 65536 would be
        /// 360°. EVERY bit pattern is a valid yaw, so yaw has no rejection path at all.
        ///
        /// <para>DERIVATION: 360 / 65536 = 45 / 8192 = 45 × 2^-13 = <b>0.0054931640625</b>,
        /// which is EXACT in binary32 (a 6-bit significand times a power of two). Resolution
        /// is ~0.0055°, far below aim precision at any range.</para>
        ///
        /// <para>A LITERAL, NOT <c>360f / 65536f</c>. The A2-006 surface prints the const's
        /// TEXT, so an expression pins the ARITHMETIC and not the ANSWER — the same defect
        /// that lets <c>WeaponControllerStateCodec.ByteSize</c> hide a real width change behind
        /// a byte-identical surface line. The derivation lives in this comment, where a
        /// reviewer checks it and it cannot disable the gate that checks it.</para>
        /// </summary>
        public const float YawDegreesPerUnit = 0.0054931640625f;

        /// <summary>
        /// Degrees per pitch unit. Pitch is a short in units of <b>1/256°</b>.
        ///
        /// <para>DERIVATION: 1 / 256 = 2^-8 = <b>0.00390625</b>, EXACT in binary32. The legal
        /// band ±89° is then ±<see cref="MaxPitchUnits"/> = ±22784, comfortably inside short's
        /// ±32767.</para>
        ///
        /// <para>WHY 1/256 AND NOT 1/364. The first draft used 1/364° to fill the short's range
        /// (±89° -&gt; ±32396), but 1/364 has no exact decimal expansion, so writing it as a
        /// literal would have been a DIFFERENT NUMBER and writing it as <c>1f / 364f</c> would
        /// have put an expression in the surface. 1/256 removes the dilemma rather than trading
        /// one defect for the other. The cost is resolution: 0.0039° per step against a 178°
        /// band, two orders of magnitude below aim precision.</para>
        ///
        /// <para>Unlike yaw, pitch CAN be out of range, because the legal band is genuinely
        /// narrower than the field. Widening the field to make every value legal would mean a
        /// pitch encoding that cannot express the clamp — so this one keeps an explicit bounded
        /// check and a code, and the fuzzer has something real to find.</para>
        /// </summary>
        public const float PitchDegreesPerUnit = 0.00390625f;

        /// <summary>±89° in pitch units. 89 × 256 = 22784.</summary>
        public const short MaxPitchUnits = 22784;

        /// <summary>
        /// Highest legal value of <see cref="WeaponSlot"/>.
        ///
        /// <para><b>PROPOSED-UNMEASURED.</b> 8 is headroom, not a measurement: the default kit
        /// is three (<c>Loadout.weapons</c>) and <c>WeaponController</c>'s slot list is an
        /// unbounded <c>List&lt;WeaponDefinition&gt;</c>. Nothing observed says 8.</para>
        ///
        /// <para>A WIRE FIELD CANNOT INHERIT AN UNBOUNDED CAPACITY, which is why this constant
        /// exists rather than deferring to the loadout: the validator must reject an
        /// out-of-range slot without asking a Runtime type how many slots this player has (§C1
        /// forbids the dependency, and the answer is per-player state the ingress path
        /// deliberately does not read). The SERVER still refuses a slot this player does not
        /// own; that refusal is a gameplay outcome at the tick boundary, not an ingress
        /// rejection.</para>
        /// </summary>
        public const byte MaxWeaponSlot = 8;

        // --------------------------------------------------------------------- fields

        /// <summary>
        /// The AUTHORITATIVE tick this input belongs to, per §C2's single definition of "tick"
        /// (ADR-0003). Explicit per command rather than derived from a packet-level tick minus
        /// the slot index: that derivation is only sound while the last four SENT commands
        /// occupy four CONSECUTIVE ticks, which is exactly what a stalled client breaks.
        ///
        /// <para>uint, not <c>SimTick</c>: 8 bytes per copy is not worth 2^64 ticks, and uint at
        /// 60 Hz wraps after ~2.3 years of continuous match time. Wrap is handled, not assumed
        /// away — see <see cref="TickMath"/>.</para>
        /// </summary>
        [SimField(SimFieldClass.SimState)]
        public readonly uint Tick;

        /// <summary>
        /// Per-client send counter, ushort, wraps every 65536 commands (~18 minutes at 60 Hz).
        /// Wrap is a first-class case, not an edge case — see <see cref="SequenceMath"/>.
        /// </summary>
        [SimField(SimFieldClass.SimState)]
        public readonly ushort Sequence;

        /// <summary>Stick X, quantized. [-127, 127]; -128 is rejected.</summary>
        [SimField(SimFieldClass.SimState)]
        public readonly sbyte MoveX;

        /// <summary>Stick Y, quantized. [-127, 127]; -128 is rejected.</summary>
        [SimField(SimFieldClass.SimState)]
        public readonly sbyte MoveY;

        /// <summary>Yaw over the full turn. Every ushort is legal.</summary>
        [SimField(SimFieldClass.SimState)]
        public readonly ushort Yaw;

        /// <summary>Pitch in 1/256°, bounded by <see cref="MaxPitchUnits"/>.</summary>
        [SimField(SimFieldClass.SimState)]
        public readonly short Pitch;

        /// <summary>Action LEVELS. Never an edge — see <see cref="CommandButton"/>.</summary>
        [SimField(SimFieldClass.SimState)]
        public readonly CommandButton Buttons;

        /// <summary>
        /// WEAPON-SWITCH INTENT, and it is a LEVEL for the same reason the buttons are.
        ///
        /// <para>0 means "no weapon selected" — the pre-spawn and no-kit state, and the value a
        /// zero-filled spare packet slot decodes to. 1..<see cref="MaxWeaponSlot"/> name the
        /// slot the owner WANTS active, indexed from 1 so that 0 stays unambiguous. Anything
        /// above <see cref="MaxWeaponSlot"/> is <see cref="SimDiagnosticCode.CommandRangeInvalid"/>.</para>
        ///
        /// <para>ABSOLUTE SLOT, NEVER "NEXT WEAPON", and this is the whole design.
        /// <c>WeaponController.Cycle(int dir)</c> is the shape the local input path uses, and
        /// it is an EDGE: two deliveries of one "cycle forward" advance two slots. §C16's rule
        /// that a re-sent edge fires a second shot applies verbatim to a re-sent cycle, and
        /// §C2's redundancy sends every command four times — so a cycle-shaped intent is wrong
        /// three times out of four by construction. An absolute slot is idempotent: the same
        /// command delivered four times asserts the same desired slot four times, and
        /// <c>SelectSlot(index)</c> is already the landed API that takes it. The local client
        /// keeps <c>Cycle</c> as an INPUT gesture and resolves it to an absolute slot before
        /// the command is built.</para>
        ///
        /// <para>A byte per command rather than three bits packed into <see cref="Buttons"/>:
        /// the packing saves 4 bytes per packet and costs a field that means two things, which
        /// is how a mask bug ships.</para>
        ///
        /// <para>PER COMMAND, NOT PER PACKET, because the intent belongs to a TICK — D-3
        /// replays a mispredicted stretch and must re-assert the switch at the tick it
        /// happened, not at the tick the packet arrived.</para>
        /// </summary>
        [SimField(SimFieldClass.SimState)]
        public readonly byte WeaponSlot;

        public PlayerCommand(
            uint tick, ushort sequence, sbyte moveX, sbyte moveY,
            ushort yaw, short pitch, CommandButton buttons, byte weaponSlot)
        {
            Tick = tick;
            Sequence = sequence;
            MoveX = moveX;
            MoveY = moveY;
            Yaw = yaw;
            Pitch = pitch;
            Buttons = buttons;
            WeaponSlot = weaponSlot;
        }

        // ----------------------------------------------------------------- validation

        /// <summary>
        /// Field-range validation ONLY — no window, no dedup, no rate. Those need per-client
        /// history and live in <see cref="PlayerCommandValidator"/>; this is the part that is a
        /// pure function of the bytes and can be asserted by the codec fuzzer without any
        /// context at all.
        ///
        /// <para>Returns <see cref="SimDiagnosticCode.None"/> when every field is inside its
        /// declared range. CHECK ORDER IS FIXED AND DOCUMENTED, because §C13's promise is a
        /// DETERMINISTIC reason: a payload violating two rules must always report the same one,
        /// or the same malformed packet produces different diagnoses on different builds and
        /// the code stops being evidence.</para>
        /// </summary>
        public SimDiagnosticCode ValidateFields()
        {
            // 1. Move axes: the asymmetric sentinel first, because the magnitude test below
            //    would otherwise square -128 and read as merely over-long.
            if (MoveX == sbyte.MinValue || MoveY == sbyte.MinValue)
                return SimDiagnosticCode.CommandRangeInvalid;

            // 2. Stick magnitude, exact integer arithmetic. int is wide enough: the maximum
            //    is 127*127 + 127*127 = 32258.
            int magnitudeSquared = MoveX * MoveX + MoveY * MoveY;
            if (magnitudeSquared > MoveUnit * MoveUnit)
                return SimDiagnosticCode.CommandRangeInvalid;

            // 3. Pitch band. Symmetric, so one comparison each way.
            if (Pitch > MaxPitchUnits || Pitch < -MaxPitchUnits)
                return SimDiagnosticCode.CommandRangeInvalid;

            // 4. Undefined button bits. Rejected, never masked — see CommandButton.DefinedMask.
            if (((byte)Buttons & ~(byte)CommandButton.DefinedMask) != 0)
                return SimDiagnosticCode.CommandRangeInvalid;

            // 5. Weapon slot. This is the SECOND reachable source of CommandRangeInvalid from a
            //    decoded packet, and it matters to the fuzz gate: before D-1 the only reachable
            //    range failures were move and pitch, both of which a structured generator hits
            //    constantly. A slot byte is uniform over 256 values with 9 legal ones, so an
            //    unstructured fuzzer finds this branch and nothing else.
            if (WeaponSlot > MaxWeaponSlot)
                return SimDiagnosticCode.CommandRangeInvalid;

            // Yaw is deliberately absent: every ushort is a legal yaw by construction.
            return SimDiagnosticCode.None;
        }

        // -------------------------------------------------------------- dequantization

        /// <summary>
        /// Move X in [-1, 1]. Only valid after <see cref="ValidateFields"/> returns None — on
        /// an unvalidated -128 this returns -1.0079, which is exactly the out-of-range
        /// acceptance the fuzz gate forbids.
        /// </summary>
        public float MoveXUnit => MoveX / (float)MoveUnit;

        /// <summary>Move Y in [-1, 1]. Same precondition as <see cref="MoveXUnit"/>.</summary>
        public float MoveYUnit => MoveY / (float)MoveUnit;

        /// <summary>Yaw in [0, 360). Total — no precondition, no failure mode.</summary>
        public float YawDegrees => Yaw * YawDegreesPerUnit;

        /// <summary>Pitch in [-89, 89]. Precondition: <see cref="ValidateFields"/> returned None.</summary>
        public float PitchDegrees => Pitch * PitchDegreesPerUnit;

        /// <summary>True when <see cref="Buttons"/> carries the given level bit.</summary>
        public bool IsHeld(CommandButton button) => ((byte)Buttons & (byte)button) != 0;

        // --------------------------------------------------------------------- equality

        // Value equality over every wire field. "Re-delivering an accepted command changes no
        // state" and "a packet carrying current + 3 previous accepts each exactly once" are
        // both stated in terms of command identity, so identity is defined here rather than
        // left to reference semantics.

        public bool Equals(PlayerCommand other) =>
            Tick == other.Tick &&
            Sequence == other.Sequence &&
            MoveX == other.MoveX &&
            MoveY == other.MoveY &&
            Yaw == other.Yaw &&
            Pitch == other.Pitch &&
            Buttons == other.Buttons &&
            WeaponSlot == other.WeaponSlot;

        public override bool Equals(object obj) => obj is PlayerCommand other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = (int)Tick;
                hash = hash * 397 ^ Sequence;
                hash = hash * 397 ^ (MoveX << 8 | (byte)MoveY);
                hash = hash * 397 ^ Yaw;
                hash = hash * 397 ^ Pitch;
                hash = hash * 397 ^ (byte)Buttons;
                return hash * 397 ^ WeaponSlot;
            }
        }

        public static bool operator ==(PlayerCommand left, PlayerCommand right) => left.Equals(right);
        public static bool operator !=(PlayerCommand left, PlayerCommand right) => !left.Equals(right);

        public override string ToString() =>
            $"t{Tick} #{Sequence} move({MoveX},{MoveY}) yaw{Yaw} pitch{Pitch} " +
            $"btn{(byte)Buttons:x2} slot{WeaponSlot}";
    }

    /// <summary>
    /// 16-bit wrap comparison for <see cref="PlayerCommand.Sequence"/>.
    ///
    /// <para>REPLACES, AND IS NOT MERELY TIDIER THAN, the two identical copies of
    /// <c>unchecked((int)(candidate - baseline)) &gt; 0</c> that D-1 deletes. That expression is
    /// CORRECT for uint operands — uint subtraction wraps at 2^32 and the cast reinterprets the
    /// top half as negative, the standard idiom. The substantive problem is not that it was
    /// wrong but that it SILENTLY STOPS BEING RIGHT when Sequence narrows to ushort, which is
    /// precisely what D-1 does: C# promotes both ushort operands to int before subtracting, so
    /// the difference never wraps and 65535 is permanently newer than 0. The same six
    /// characters, the same test suite, a different meaning — and two copies of it, so a fix
    /// applied to one is a fix nobody applied to the other. Hence a named type with the width in
    /// its contract, and the deletion of both copies in the same change.</para>
    /// </summary>
    public static class SequenceMath
    {
        /// <summary>
        /// Signed distance from <paramref name="baseline"/> to <paramref name="candidate"/>, in
        /// [-32768, 32767]. Positive means newer. Meaningful only while the true gap is under
        /// 32768 — beyond that, wrap is genuinely ambiguous and no comparison can recover it;
        /// <see cref="PlayerCommandValidator"/> is what guarantees the gap stays small.
        /// </summary>
        public static int Distance(ushort candidate, ushort baseline) =>
            unchecked((short)(candidate - baseline));

        /// <summary>Strictly newer. Equal sequences are NOT newer — a duplicate is not progress.</summary>
        public static bool IsNewer(ushort candidate, ushort baseline) =>
            Distance(candidate, baseline) > 0;

        /// <summary>Strictly older.</summary>
        public static bool IsOlder(ushort candidate, ushort baseline) =>
            Distance(candidate, baseline) < 0;
    }

    /// <summary>
    /// 32-bit wrap comparison for <see cref="PlayerCommand.Tick"/>. Same shape as
    /// <see cref="SequenceMath"/> at a different width, and separate from it on purpose: a
    /// helper generic over width would take the width as an argument, and passing the wrong one
    /// is the exact defect both types exist to prevent.
    /// </summary>
    public static class TickMath
    {
        /// <summary>
        /// Signed distance from <paramref name="baseline"/> to <paramref name="candidate"/>.
        /// Positive means ahead. Wrap-safe while the true gap is under 2^31 ticks (~1.1 years at
        /// 60 Hz), which the acceptance window bounds to a handful.
        /// </summary>
        public static int Distance(uint candidate, uint baseline) =>
            unchecked((int)(candidate - baseline));

        public static bool IsAhead(uint candidate, uint baseline) => Distance(candidate, baseline) > 0;
        public static bool IsBehind(uint candidate, uint baseline) => Distance(candidate, baseline) < 0;
    }

    /// <summary>
    /// Canonical little-endian codec for one <see cref="PlayerCommand"/>.
    ///
    /// <para>POST-R19 SHAPE: <see cref="ByteSize"/> is a LITERAL, and the header framing is
    /// declared once — on the packet, not here.</para>
    ///
    /// <para>WHY THE LITERAL MATTERS AND IS NOT PEDANTRY. The A2-006 surface prints the const's
    /// TEXT, not its value: the landed surface carries
    /// <c>const WeaponControllerStateCodec.ByteSize=SimStateBytes.HeaderSize + 4 + 8 + 4 + 4 + 1
    /// + 8</c>. That pins the arithmetic and not the answer, so changing
    /// <c>SimStateBytes.HeaderSize</c> would move every expression-sized codec's real width
    /// while leaving those surface lines byte-identical. A literal cannot do that, and the gate
    /// refuses a non-literal by name.</para>
    /// </summary>
    public static class PlayerCommandCodec
    {
        /// <summary>Component name for every error message, per the landed codec shape.</summary>
        public const string ComponentName = "PlayerCommand";

        /// <summary>
        /// 14 = 4 (Tick) + 2 (Sequence) + 1 (MoveX) + 1 (MoveY) + 2 (Yaw) + 2 (Pitch)
        ///      + 1 (Buttons) + 1 (WeaponSlot).
        ///
        /// <para>A LITERAL. The arithmetic lives in this comment, where it is checkable by eye
        /// and cannot disable the gate that checks it, and it is asserted by
        /// <c>PlayerCommandCodecTests.ByteSizeIsTheSumOfItsDeclaredParts</c>. NO per-command
        /// schema header — the header is the packet's, once.</para>
        /// </summary>
        public const int ByteSize = 14;

        /// <summary>Allocation-free write. Preferred; the array overload wraps this one.</summary>
        public static void Serialize(in PlayerCommand command, Span<byte> destination)
        {
            if (destination.Length < ByteSize)
                throw new ArgumentException(
                    $"{ComponentName} needs {ByteSize} bytes.", nameof(destination));

            int offset = 0;
            WriteUInt32(destination, ref offset, command.Tick);
            WriteUInt16(destination, ref offset, command.Sequence);
            destination[offset++] = unchecked((byte)command.MoveX);
            destination[offset++] = unchecked((byte)command.MoveY);
            WriteUInt16(destination, ref offset, command.Yaw);
            WriteUInt16(destination, ref offset, unchecked((ushort)command.Pitch));
            destination[offset++] = (byte)command.Buttons;
            destination[offset++] = command.WeaponSlot;

            if (offset != ByteSize)
                throw new InvalidOperationException(
                    $"{ComponentName} codec wrote {offset}, expected {ByteSize} bytes.");
        }

        /// <summary>Array-returning form, matching the landed state codecs.</summary>
        public static byte[] Serialize(in PlayerCommand command)
        {
            var bytes = new byte[ByteSize];
            Serialize(command, bytes);
            return bytes;
        }

        /// <summary>
        /// Total decode: EVERY 14-byte sequence produces a PlayerCommand and none throws.
        ///
        /// <para>THIS IS THE ONE PLACE THE POST-R19 STATE-CODEC SHAPE IS DELIBERATELY NOT
        /// COPIED. <c>SimStateBytes.ReadHeader</c> throws on an unknown version and its own
        /// comment gives the reason: "a caller that can ignore an unknown schema will". That
        /// reasoning is right for a SAVE/RESTORE path, whose input is this build's own bytes. It
        /// is wrong for an INGRESS path, whose input is chosen by a remote peer: a decoder that
        /// throws on bad input is a denial-of-service primitive costing the attacker one
        /// malformed packet. So range is not the decoder's job — it is
        /// <see cref="PlayerCommand.ValidateFields"/>'s — and the packet header check returns a
        /// CODE rather than throwing. The fuzz gate's "zero exceptions over 100 000 malformed
        /// payloads" is a property of this split, not of how carefully the fuzzer chooses its
        /// bytes.</para>
        /// </summary>
        public static PlayerCommand Deserialize(ReadOnlySpan<byte> bytes)
        {
            if (bytes.Length < ByteSize)
                throw new ArgumentException($"{ComponentName} needs {ByteSize} bytes.", nameof(bytes));

            int offset = 0;
            uint tick = ReadUInt32(bytes, ref offset);
            ushort sequence = ReadUInt16(bytes, ref offset);
            sbyte moveX = unchecked((sbyte)bytes[offset++]);
            sbyte moveY = unchecked((sbyte)bytes[offset++]);
            ushort yaw = ReadUInt16(bytes, ref offset);
            short pitch = unchecked((short)ReadUInt16(bytes, ref offset));
            var buttons = (CommandButton)bytes[offset++];
            byte weaponSlot = bytes[offset++];

            return new PlayerCommand(tick, sequence, moveX, moveY, yaw, pitch, buttons, weaponSlot);
        }

        internal static void WriteUInt16(Span<byte> bytes, ref int offset, ushort value)
        {
            bytes[offset++] = (byte)value;
            bytes[offset++] = (byte)(value >> 8);
        }

        internal static void WriteUInt32(Span<byte> bytes, ref int offset, uint value)
        {
            bytes[offset++] = (byte)value;
            bytes[offset++] = (byte)(value >> 8);
            bytes[offset++] = (byte)(value >> 16);
            bytes[offset++] = (byte)(value >> 24);
        }

        internal static ushort ReadUInt16(ReadOnlySpan<byte> bytes, ref int offset)
        {
            ushort value = (ushort)(bytes[offset] | bytes[offset + 1] << 8);
            offset += 2;
            return value;
        }

        internal static uint ReadUInt32(ReadOnlySpan<byte> bytes, ref int offset)
        {
            uint value = (uint)(bytes[offset] |
                                bytes[offset + 1] << 8 |
                                bytes[offset + 2] << 16 |
                                bytes[offset + 3] << 24);
            offset += 4;
            return value;
        }
    }

    /// <summary>
    /// One RPC payload: §C2's "current + previous 3" redundancy, plus the two B1 evidence bytes
    /// the RPC already carried.
    ///
    /// <para>FIXED SIZE, ALWAYS. Four command slots are always present on the wire even when
    /// <see cref="Count"/> is 1, and slots at or past Count MUST be all-zero. This costs up to
    /// 42 bytes on a client's first three packets of a session and buys three properties a
    /// length-prefixed variable payload cannot have:</para>
    /// <list type="bullet">
    /// <item>BOUNDED BY CONSTRUCTION. There is no length field for a hostile client to inflate,
    /// so "bounded memory" is a property of the type rather than of a check somebody has to keep
    /// correct. The parser reads 61 bytes or rejects.</item>
    /// <item>EXACT FOR THE GATE. A2-007 sizes an RPC from codec-sizes.tsv, which maps a type to
    /// a FIXED byte count. A <c>byte[]</c> parameter has no fixed size and therefore no honest
    /// row. A fixed struct has exactly one.</item>
    /// <item>ONE CANONICAL ENCODING PER PACKET. §C8's canonical-serialization rule is that the
    /// hash is built from normalized protocol values in a fixed order and byte format. Required
    /// zero-fill is what makes that true of a partially-occupied packet: without it, two byte
    /// strings decode to the same three commands and disagree about the hash, and the spare
    /// bytes are a free covert channel.</item>
    /// </list>
    ///
    /// <para>The struct is unmanaged, but it is serialized THROUGH THE CODEC BELOW rather than
    /// by Netcode's default unmanaged-struct path, which writes the C# memory layout including
    /// whatever padding the runtime chooses — platform-dependent bytes inside a §C8-hashed
    /// message. The <c>INetworkSerializable</c> implementation belongs in the Networking
    /// assembly (A2-001 forbids Unity.Netcode here).</para>
    /// </summary>
    public readonly struct PlayerCommandPacket
    {
        /// <summary>
        /// §C2, "command packet redundancy: current + previous 3". The 4 is the timebase
        /// table's, not this file's; <c>CommandAcceptanceLimits.MaxRedundantCopies</c> may
        /// declare a SMALLER accepted count at runtime but can never exceed this, because this
        /// is the wire's shape.
        /// </summary>
        public const int MaxCommands = 4;

        /// <summary>Occupied slots, 1..<see cref="MaxCommands"/>.</summary>
        [SimField(SimFieldClass.SimState)]
        public readonly byte Count;

        /// <summary>
        /// B1 evidence metadata, carried per packet rather than per command because that is what
        /// it describes. Retired wholesale when E4 replaces B1ScenarioCoordinator with the load
        /// driver; bandwidth-budget.tsv already says message_type 3 goes at the same time.
        /// </summary>
        [SimField(SimFieldClass.SimState)]
        public readonly byte ScenarioPhase;

        /// <summary>B1 evidence metadata. See <see cref="ScenarioPhase"/>.</summary>
        [SimField(SimFieldClass.SimState)]
        public readonly byte ScenarioClientIndex;

        /// <summary>Newest. C0 is the current tick.</summary>
        [SimField(SimFieldClass.SimState)]
        public readonly PlayerCommand C0;

        /// <summary>One tick older than <see cref="C0"/>, or the zero command past Count.</summary>
        [SimField(SimFieldClass.SimState)]
        public readonly PlayerCommand C1;

        /// <summary>Older still.</summary>
        [SimField(SimFieldClass.SimState)]
        public readonly PlayerCommand C2;

        /// <summary>Oldest.</summary>
        [SimField(SimFieldClass.SimState)]
        public readonly PlayerCommand C3;

        public PlayerCommandPacket(
            byte count, byte scenarioPhase, byte scenarioClientIndex,
            in PlayerCommand c0, in PlayerCommand c1, in PlayerCommand c2, in PlayerCommand c3)
        {
            Count = count;
            ScenarioPhase = scenarioPhase;
            ScenarioClientIndex = scenarioClientIndex;
            C0 = c0;
            C1 = c1;
            C2 = c2;
            C3 = c3;
        }

        /// <summary>
        /// Indexed access, newest-first. Four named fields rather than an array because
        /// Tarsiege.Simulation is compiled with <c>allowUnsafeCode: false</c>, so a fixed-size
        /// buffer is unavailable and a <c>PlayerCommand[]</c> field would put a heap allocation
        /// and a nullable reference inside a struct that must stay copyable and allocation-free
        /// on the transport path.
        /// </summary>
        public PlayerCommand this[int index]
        {
            get
            {
                switch (index)
                {
                    case 0: return C0;
                    case 1: return C1;
                    case 2: return C2;
                    case 3: return C3;
                    default: throw new ArgumentOutOfRangeException(nameof(index));
                }
            }
        }
    }

    /// <summary>
    /// Canonical codec and STRUCTURAL validator for <see cref="PlayerCommandPacket"/>.
    ///
    /// <para>HEADER FRAMING IS DECLARED HERE AND NOWHERE ELSE (post-R19 discipline): two bytes
    /// of <see cref="PlayerCommand.CurrentSchemaVersion"/> at offset 0, once per packet, in
    /// <c>SimStateBytes.WriteHeader</c>'s layout but CHECKED WITHOUT ITS THROW. The config.tsv
    /// state_struct row for this type therefore declares framing <c>header</c>.</para>
    ///
    /// <para>"Structural" is a deliberate boundary: everything here is a pure function of the 61
    /// bytes and needs no per-client history, no server tick and no config. Everything that does
    /// — window, dedup, rate — is <see cref="PlayerCommandValidator"/>. Keeping the split sharp
    /// is what lets the fuzzer assert "no payload throws and every rejection is coded" without
    /// constructing a session.</para>
    /// </summary>
    public static class PlayerCommandPacketCodec
    {
        /// <summary>Component name for every error message, per the landed codec shape.</summary>
        public const string ComponentName = "PlayerCommandPacket";

        /// <summary>
        /// 61 = 2 (schema header) + 1 (Count) + 1 (ScenarioPhase) + 1 (ScenarioClientIndex)
        ///      + 4 × 14 (four PlayerCommand slots).
        ///
        /// <para>LITERAL, not <c>SimStateBytes.HeaderSize + 3 + MaxCommands * ByteSize</c>: the
        /// surface would then pin the arithmetic instead of the answer. The arithmetic is stated
        /// in this comment and asserted by
        /// <c>PlayerCommandCodecTests.PacketByteSizeIsTheSumOfItsDeclaredParts</c>.</para>
        /// </summary>
        public const int ByteSize = 61;

        /// <summary>Offset of the first command slot. 2 (header) + 3 (packet fields).</summary>
        public const int FirstSlotOffset = 5;

        public static void Serialize(in PlayerCommandPacket packet, Span<byte> destination)
        {
            if (destination.Length < ByteSize)
                throw new ArgumentException(
                    $"{ComponentName} needs {ByteSize} bytes.", nameof(destination));

            int offset = 0;
            PlayerCommandCodec.WriteUInt16(destination, ref offset, PlayerCommand.CurrentSchemaVersion);
            destination[offset++] = packet.Count;
            destination[offset++] = packet.ScenarioPhase;
            destination[offset++] = packet.ScenarioClientIndex;

            for (int i = 0; i < PlayerCommandPacket.MaxCommands; i++)
            {
                // Slots past Count are written as the zero command, satisfying the zero-fill
                // rule the decoder enforces. The caller cannot forget to do this because the
                // caller never sees the spare slots.
                PlayerCommand slot = i < packet.Count ? packet[i] : default;
                PlayerCommandCodec.Serialize(slot, destination.Slice(offset, PlayerCommandCodec.ByteSize));
                offset += PlayerCommandCodec.ByteSize;
            }

            if (offset != ByteSize)
                throw new InvalidOperationException(
                    $"{ComponentName} codec wrote {offset}, expected {ByteSize} bytes.");
        }

        public static byte[] Serialize(in PlayerCommandPacket packet)
        {
            var bytes = new byte[ByteSize];
            Serialize(packet, bytes);
            return bytes;
        }

        /// <summary>
        /// Decodes and structurally validates. NEVER THROWS for any input of any length, and
        /// never allocates. Returns false with a code set; <paramref name="packet"/> is
        /// <c>default</c> on failure and must not be read.
        ///
        /// <para>CHECK ORDER IS PART OF THE CONTRACT (§C13 determinism). Cheapest and most
        /// structural first, so a packet that is malformed in several ways always reports the
        /// same code:</para>
        /// <list type="number">
        /// <item>length                                  -&gt; CommandByteLimit</item>
        /// <item>schema header                           -&gt; CommandByteLimit</item>
        /// <item>Count in 1..4                           -&gt; CommandRangeInvalid</item>
        /// <item>spare-slot zeros                        -&gt; CommandRangeInvalid</item>
        /// <item>per-command range, newest slot first    -&gt; CommandRangeInvalid</item>
        /// <item>strict newest-first sequence ordering   -&gt; CommandDuplicate</item>
        /// </list>
        /// </summary>
        public static bool TryDeserialize(
            ReadOnlySpan<byte> bytes, out PlayerCommandPacket packet, out SimDiagnosticCode code)
        {
            packet = default;

            // 1. Exact length. Not "at least": a longer payload than the schema declares is a
            //    peer that does not share this protocol version, and §C8 handles that at
            //    approval rather than by tolerating the excess here.
            if (bytes.Length != ByteSize)
            {
                code = SimDiagnosticCode.CommandByteLimit;
                return false;
            }

            // 2. Schema header. CommandByteLimit rather than a new code, DELIBERATELY
            //    CONFLATED: from the server's side a wrong schema version and a wrong number of
            //    bytes for the layout the peer thinks it has are the same peer disagreement,
            //    and the §C13 registry is append-only — a distinct code is cheap to add later
            //    and impossible to remove. A trace reader seeing CommandByteLimit should read
            //    it as "the envelope did not match", not strictly as "the length was wrong".
            int offset = 0;
            ushort schema = PlayerCommandCodec.ReadUInt16(bytes, ref offset);
            if (schema != PlayerCommand.CurrentSchemaVersion)
            {
                code = SimDiagnosticCode.CommandByteLimit;
                return false;
            }

            byte count = bytes[offset++];
            byte scenarioPhase = bytes[offset++];
            byte scenarioClientIndex = bytes[offset++];

            // 3. Occupancy.
            if (count == 0 || count > PlayerCommandPacket.MaxCommands)
            {
                code = SimDiagnosticCode.CommandRangeInvalid;
                return false;
            }

            // 4. Spare slots must be exactly zero. Checked on the RAW BYTES rather than on a
            //    decoded command, so "zero" means one byte string and not "any encoding that
            //    happens to decode to a default struct".
            for (int i = count; i < PlayerCommandPacket.MaxCommands; i++)
            {
                int start = FirstSlotOffset + i * PlayerCommandCodec.ByteSize;
                for (int b = 0; b < PlayerCommandCodec.ByteSize; b++)
                {
                    if (bytes[start + b] != 0)
                    {
                        code = SimDiagnosticCode.CommandRangeInvalid;
                        return false;
                    }
                }
            }

            PlayerCommand c0 = default, c1 = default, c2 = default, c3 = default;
            for (int i = 0; i < count; i++)
            {
                ReadOnlySpan<byte> slot = bytes.Slice(
                    FirstSlotOffset + i * PlayerCommandCodec.ByteSize, PlayerCommandCodec.ByteSize);
                PlayerCommand command = PlayerCommandCodec.Deserialize(slot);

                // 5. Field ranges, newest slot first, so the reported code belongs to the
                //    command the server would otherwise have acted on soonest.
                SimDiagnosticCode fieldCode = command.ValidateFields();
                if (fieldCode != SimDiagnosticCode.None)
                {
                    code = fieldCode;
                    return false;
                }

                switch (i)
                {
                    case 0: c0 = command; break;
                    case 1: c1 = command; break;
                    case 2: c2 = command; break;
                    default: c3 = command; break;
                }
            }

            // 6. Strictly decreasing sequence, newest first.
            //
            //    This is an ABUSE bound, not tidiness. Without it a client packs four arbitrary
            //    sequences into one packet and probes the validator's dedup window at four times
            //    the packet rate — and, worse, an equal pair inside one packet would let the
            //    same command be counted once as accepted and once as duplicate depending on
            //    slot order, which breaks idempotence. Redundancy means "the last N I sent", and
            //    the last N I sent are strictly decreasing.
            //
            //    Coded CommandDuplicate rather than CommandRangeInvalid because the failure is
            //    about sequence relationships, which is what a reader of that code is looking
            //    for.
            for (int i = 1; i < count; i++)
            {
                PlayerCommand newer = i == 1 ? c0 : (i == 2 ? c1 : c2);
                PlayerCommand older = i == 1 ? c1 : (i == 2 ? c2 : c3);
                if (!SequenceMath.IsOlder(older.Sequence, newer.Sequence))
                {
                    code = SimDiagnosticCode.CommandDuplicate;
                    return false;
                }
            }

            packet = new PlayerCommandPacket(
                count, scenarioPhase, scenarioClientIndex, c0, c1, c2, c3);
            code = SimDiagnosticCode.None;
            return true;
        }
    }
}
