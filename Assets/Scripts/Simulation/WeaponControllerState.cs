using System;

namespace Tarsiege.Simulation
{
    /// <summary>
    /// The mutable firing state of one <c>WeaponController</c>.
    ///
    /// <see cref="LoadoutFingerprint"/> exists because <see cref="Slot"/> is an INDEX, and an index
    /// is only meaningful against the list it indexes. `SetLoadout` (WeaponController.cs:122-140)
    /// can rebuild `_slots` entirely — from an inventory station, a vehicle seat, a respawn — and a
    /// restore that writes `Slot = 2` into a two-weapon loadout either throws or, worse, selects a
    /// different weapon than the one that was captured. The fingerprint turns "restored the wrong
    /// weapon" into a validation failure. It is captured, hashed, and compared on restore; it is
    /// never written back, because the loadout is not this component's state to restore.
    /// </summary>
    public struct WeaponControllerState
    {
        public const ushort CurrentSchemaVersion = 1;

        /// <summary>Bloom is a spread angle in degrees; 0.001° is far below any aim-relevant band.</summary>
        public const float BloomDiagnosticQuantum = 0.001f;

        /// <summary>Spinup is seconds; 1 ms is a sixteenth of a tick.</summary>
        public const float SpinupDiagnosticQuantum = 0.001f;

        [SimField(SimFieldClass.SimState)] public int Slot;

        /// <summary>
        /// Tick at which the next shot is permitted. Replaces `_nextFireTime`
        /// (WeaponController.cs:32, set at :236, read at :233 — two of the file's three SIM001
        /// findings). Zero means "may fire now".
        /// </summary>
        [SimField(SimFieldClass.SimState)] public ulong NextFireTick;

        /// <summary>Accumulated chaingun spinup, in seconds. Integrated with the tick's fixed dt.</summary>
        [SimField(SimFieldClass.SimState)] public float SpinupSeconds;

        /// <summary>Accumulated spread bloom, in degrees above the weapon's base spread.</summary>
        [SimField(SimFieldClass.SimState)] public float Bloom;

        /// <summary>Held-trigger state. A held value, so §C2 applies it to both movement substeps.</summary>
        [SimField(SimFieldClass.SimState)] public bool FireHeld;

        /// <summary>
        /// The pressed EDGE latch. §C2: "A pressed/action edge is consumed **once**, at a named
        /// pipeline stage — never once per substep." That stage is `WeaponsAndActions`.
        ///
        /// This is the single most rollback-sensitive bit in the component: it is set on the
        /// press (`SetFireHeld`, :161) and cleared by the shot (:237). A capture that omits it
        /// re-fires a semi-automatic weapon on every replay of the tick that pressed the trigger —
        /// which is a duplicate shot, not a cosmetic drift, and is exactly the class of bug the
        /// §4.1 T2 restore-then-replay test is shaped to catch.
        /// </summary>
        [SimField(SimFieldClass.SimState)] public bool TriggerQueued;

        /// <summary>
        /// Digest of the equipped slot list. See the class remarks. Zero means "no loadout".
        /// </summary>
        [SimField(SimFieldClass.SimConfig)] public ulong LoadoutFingerprint;

        /// <summary>
        /// Default construction is VALID and means "slot 0, no loadout, idle, may fire now".
        /// That is the exact state a freshly-Awake WeaponController holds before `SetLoadout`
        /// (`_slot = 0` and `Current` returns null because `_slots` is empty), so the zero value is
        /// reachable rather than nominal.
        /// </summary>
        public static WeaponControllerState Default => default;

        public StateValidationResult Validate()
        {
            if (!SimStateBytes.IsFinite(SpinupSeconds) || !SimStateBytes.IsFinite(Bloom))
                return StateValidationResult.Invalid("weapon.non_finite");
            if (Slot < 0) return StateValidationResult.Invalid("weapon.negative_slot");
            if (SpinupSeconds < 0f) return StateValidationResult.Invalid("weapon.negative_spinup");
            if (Bloom < 0f) return StateValidationResult.Invalid("weapon.negative_bloom");

            // TriggerQueued without FireHeld is NOT rejected. `SetFireHeld(false)` clears both
            // (:163), but the shot at :237 clears only the latch, so (held, unqueued) is the normal
            // post-shot state and (unheld, queued) is unreachable — asserting the second would be
            // asserting an implementation detail of a method C3 is rewriting.
            return StateValidationResult.Valid;
        }

        public void AppendExact(ref StateHashBuilder builder)
        {
            builder.AppendInt32(Slot);
            builder.AppendUInt64(NextFireTick);
            builder.AppendSingle(SpinupSeconds);
            builder.AppendSingle(Bloom);
            builder.AppendByte(PackFlags(this));
            builder.AppendUInt64(LoadoutFingerprint);
        }

        public void AppendDiagnostic(ref StateHashBuilder builder)
        {
            builder.AppendInt32(Slot);
            builder.AppendUInt64(NextFireTick);
            builder.AppendQuantized(SpinupSeconds, SpinupDiagnosticQuantum);
            builder.AppendQuantized(Bloom, BloomDiagnosticQuantum);
            builder.AppendByte(PackFlags(this));
            builder.AppendUInt64(LoadoutFingerprint);
        }

        internal static byte PackFlags(in WeaponControllerState state)
        {
            byte flags = 0;
            if (state.FireHeld) flags |= 1 << 0;
            if (state.TriggerQueued) flags |= 1 << 1;
            return flags;
        }

        internal static void UnpackFlags(byte flags, ref WeaponControllerState state)
        {
            state.FireHeld = (flags & (1 << 0)) != 0;
            state.TriggerQueued = (flags & (1 << 1)) != 0;
        }

        /// <summary>
        /// Canonical digest of an equipped loadout, built from stable weapon content IDs in slot
        /// order. Callers pass IDs, never names — §C8 forbids a name in a hash, and
        /// `WeaponDefinition.weaponId` is a Resources asset name.
        /// </summary>
        public static ulong ComputeLoadoutFingerprint(ReadOnlySpan<uint> weaponContentIds)
        {
            if (weaponContentIds.Length == 0) return 0UL;
            var builder = new StateHashBuilder();
            builder.AppendUInt32((uint)weaponContentIds.Length);
            for (int i = 0; i < weaponContentIds.Length; i++)
                builder.AppendUInt32(weaponContentIds[i]);
            return builder.Value;
        }
    }

    public static class WeaponControllerStateCodec
    {
        public const string ComponentName = "WeaponController";
        public const int ByteSize = SimStateBytes.HeaderSize + 4 + 8 + 4 + 4 + 1 + 8; // 31

        public static byte[] Serialize(in WeaponControllerState state)
        {
            var bytes = new byte[ByteSize];
            int offset = 0;
            SimStateBytes.WriteHeader(bytes, ref offset, WeaponControllerState.CurrentSchemaVersion);
            SimStateBytes.WriteInt32(bytes, ref offset, state.Slot);
            SimStateBytes.WriteUInt64(bytes, ref offset, state.NextFireTick);
            SimStateBytes.WriteSingle(bytes, ref offset, state.SpinupSeconds);
            SimStateBytes.WriteSingle(bytes, ref offset, state.Bloom);
            SimStateBytes.WriteByte(bytes, ref offset, WeaponControllerState.PackFlags(state));
            SimStateBytes.WriteUInt64(bytes, ref offset, state.LoadoutFingerprint);
            SimStateBytes.RequireWritten(offset, ByteSize, ComponentName);
            return bytes;
        }

        public static WeaponControllerState Deserialize(ReadOnlySpan<byte> bytes)
        {
            SimStateBytes.RequireLength(bytes, ByteSize, ComponentName);
            int offset = 0;
            SimStateBytes.ReadHeader(
                bytes, ref offset, WeaponControllerState.CurrentSchemaVersion, ComponentName);

            var state = new WeaponControllerState
            {
                Slot = SimStateBytes.ReadInt32(bytes, ref offset),
                NextFireTick = SimStateBytes.ReadUInt64(bytes, ref offset),
                SpinupSeconds = SimStateBytes.ReadSingle(bytes, ref offset),
                Bloom = SimStateBytes.ReadSingle(bytes, ref offset)
            };
            WeaponControllerState.UnpackFlags(SimStateBytes.ReadByte(bytes, ref offset), ref state);
            state.LoadoutFingerprint = SimStateBytes.ReadUInt64(bytes, ref offset);
            return state;
        }
    }
}
