using System;

namespace Tarsiege.Simulation
{
    /// <summary>
    /// The mutable ammo state of one <c>AmmoInventory</c>, as two fixed-length arrays indexed by
    /// <see cref="AmmoTypeIds"/> slot.
    ///
    /// **Why caps are captured and not treated as configuration.** `RegisterCap`
    /// (AmmoInventory.cs:26-33) raises a cap and never lowers it: `if (!_caps.TryGetValue(...) ||
    /// maxAmmo > existing)`. Equip a mortar, then swap to a loadout without one, and the mortar cap
    /// survives the swap. The cap table is therefore a function of every loadout this avatar has
    /// ever held, in order — accumulated history, not per-match configuration, and not recoverable
    /// from the current loadout. Whether that ratchet is intended is a gameplay question (raised in
    /// ../AMMO_STABLE_ID_MIGRATION.md §6); until it is answered, capturing it is the only choice
    /// that survives a rollback.
    ///
    /// **Why fixed-length and not length-prefixed.** §C6 requires a fixed, generated order, and a
    /// fixed layout makes `ByteSize` a compile-time constant, which is what lets the golden-vector
    /// test detect a table change. The cost is explicit and wanted: adding an ammo type changes
    /// `ByteSize`, so it cannot be done without a schema bump.
    /// </summary>
    public struct AmmoInventoryState
    {
        public const ushort CurrentSchemaVersion = 1;

        /// <summary>Per-slot carried rounds, indexed by <see cref="AmmoTypeIds"/> slot.</summary>
        [SimField(SimFieldClass.SimState)] public int[] Counts;

        /// <summary>Per-slot registered base cap (before <see cref="CapMultiplier"/>).</summary>
        [SimField(SimFieldClass.SimState)] public int[] Caps;

        /// <summary>
        /// Written by `PackController.ApplyPassive` (PackController.cs:116) and reset by `Unequip`
        /// (:88). Runtime-mutated, so `SimState` — the same argument as `EnergyPool.capacity`.
        /// </summary>
        [SimField(SimFieldClass.SimState)] public float CapMultiplier;

        [SimField(SimFieldClass.SimState)] public int Grenades;
        [SimField(SimFieldClass.SimState)] public int Mines;

        /// <summary>
        /// <see cref="AmmoTypeIds.TableVersion"/> at capture time, so a capture taken by a build
        /// with a different ammo table is rejected rather than reinterpreted slot-wise.
        /// </summary>
        [SimField(SimFieldClass.SimConfig)] public ushort TableVersion;

        /// <summary>
        /// Default construction is **INVALID**: <see cref="Counts"/> and <see cref="Caps"/> are
        /// null, and a null slot array is not "an empty inventory", it is an inventory that cannot
        /// be indexed. §C6 requires the behaviour to be defined; defined here means "rejected, use
        /// <see cref="CreateEmpty"/>". This is the only C3 record that rejects its own default, and
        /// it does so for the same reason <c>GroundProbeState</c> does — the zero value is not a
        /// state the live component can hold.
        /// </summary>
        public static AmmoInventoryState CreateEmpty() =>
            new AmmoInventoryState
            {
                Counts = new int[AmmoTypeIds.SlotCount],
                Caps = new int[AmmoTypeIds.SlotCount],
                CapMultiplier = 1f,
                Grenades = 0,
                Mines = 0,
                TableVersion = AmmoTypeIds.TableVersion
            };

        /// <summary>
        /// Copies the caller's arrays. A struct holding a reference is an aliasing hazard: without
        /// this, a captured state and the live component would share one array and the "capture"
        /// would track every subsequent mutation, which makes T1 pass and T2 fail for reasons no
        /// one would find quickly.
        /// </summary>
        public static AmmoInventoryState Create(
            int[] counts, int[] caps, float capMultiplier, int grenades, int mines)
        {
            if (counts == null) throw new ArgumentNullException(nameof(counts));
            if (caps == null) throw new ArgumentNullException(nameof(caps));
            if (counts.Length != AmmoTypeIds.SlotCount)
                throw new ArgumentException(
                    $"Expected {AmmoTypeIds.SlotCount} count slots, got {counts.Length}.", nameof(counts));
            if (caps.Length != AmmoTypeIds.SlotCount)
                throw new ArgumentException(
                    $"Expected {AmmoTypeIds.SlotCount} cap slots, got {caps.Length}.", nameof(caps));

            var state = new AmmoInventoryState
            {
                Counts = new int[AmmoTypeIds.SlotCount],
                Caps = new int[AmmoTypeIds.SlotCount],
                CapMultiplier = capMultiplier,
                Grenades = grenades,
                Mines = mines,
                TableVersion = AmmoTypeIds.TableVersion
            };
            Array.Copy(counts, state.Counts, AmmoTypeIds.SlotCount);
            Array.Copy(caps, state.Caps, AmmoTypeIds.SlotCount);
            return state;
        }

        public StateValidationResult Validate()
        {
            if (Counts == null || Caps == null)
                return StateValidationResult.Invalid("ammo.null_slots");
            if (Counts.Length != AmmoTypeIds.SlotCount || Caps.Length != AmmoTypeIds.SlotCount)
                return StateValidationResult.Invalid("ammo.slot_count");
            if (TableVersion != AmmoTypeIds.TableVersion)
                return StateValidationResult.Invalid("ammo.table_version");
            if (!SimStateBytes.IsFinite(CapMultiplier) || CapMultiplier < 0f)
                return StateValidationResult.Invalid("ammo.cap_multiplier");
            if (Grenades < 0 || Mines < 0)
                return StateValidationResult.Invalid("ammo.negative_carried");

            for (int i = 0; i < Counts.Length; i++)
            {
                if (Counts[i] < 0) return StateValidationResult.Invalid("ammo.negative_count");
                if (Caps[i] < 0) return StateValidationResult.Invalid("ammo.negative_cap");
            }

            // Count > Cap is NOT rejected: `Add` clamps to the effective cap, but a cap raised by
            // the Ammo pack and then dropped by `Unequip` (PackController.cs:88) leaves a live
            // inventory over its base cap until the next pickup.
            return StateValidationResult.Valid;
        }

        public void AppendExact(ref StateHashBuilder builder)
        {
            builder.AppendUInt16(TableVersion);
            AppendSlots(ref builder);
            builder.AppendSingle(CapMultiplier);
            builder.AppendInt32(Grenades);
            builder.AppendInt32(Mines);
        }

        public void AppendDiagnostic(ref StateHashBuilder builder)
        {
            // Ammo is integral. There is no band to quantize into: one round is one round, and a
            // digest that cannot tell 11 rounds from 12 cannot diagnose a duplicated shot.
            builder.AppendUInt16(TableVersion);
            AppendSlots(ref builder);
            builder.AppendQuantized(CapMultiplier, 0.001f);
            builder.AppendInt32(Grenades);
            builder.AppendInt32(Mines);
        }

        void AppendSlots(ref StateHashBuilder builder)
        {
            int slots = Counts?.Length ?? 0;
            builder.AppendUInt32((uint)slots);
            for (int i = 0; i < slots; i++)
            {
                builder.AppendUInt32(AmmoTypeIds.AtSlot(i).Value);
                builder.AppendInt32(Counts[i]);
                builder.AppendInt32(Caps[i]);
            }
        }
    }

    public static class AmmoInventoryStateCodec
    {
        public const string ComponentName = "AmmoInventory";

        /// <summary>
        /// header + table version + counts + caps + capMultiplier + grenades + mines.
        /// With <see cref="AmmoTypeIds.SlotCount"/> == 7 this is 2 + 2 + 28 + 28 + 4 + 4 + 4 = 72.
        /// It is deliberately NOT a literal: adding an ammo type must move it, and the golden-vector
        /// test in SchemaVersionTests pins the current number so the move cannot be silent.
        /// </summary>
        public static int ByteSize =>
            SimStateBytes.HeaderSize + 2 + AmmoTypeIds.SlotCount * 4 * 2 + 4 + 4 + 4;

        public static byte[] Serialize(in AmmoInventoryState state)
        {
            StateValidationResult validation = state.Validate();
            if (!validation.IsValid)
                throw new InvalidOperationException(
                    $"Refusing to serialize invalid ammo state: {validation.Code}");

            int size = ByteSize;
            var bytes = new byte[size];
            int offset = 0;
            SimStateBytes.WriteHeader(bytes, ref offset, AmmoInventoryState.CurrentSchemaVersion);
            SimStateBytes.WriteUInt16(bytes, ref offset, state.TableVersion);
            for (int i = 0; i < AmmoTypeIds.SlotCount; i++)
                SimStateBytes.WriteInt32(bytes, ref offset, state.Counts[i]);
            for (int i = 0; i < AmmoTypeIds.SlotCount; i++)
                SimStateBytes.WriteInt32(bytes, ref offset, state.Caps[i]);
            SimStateBytes.WriteSingle(bytes, ref offset, state.CapMultiplier);
            SimStateBytes.WriteInt32(bytes, ref offset, state.Grenades);
            SimStateBytes.WriteInt32(bytes, ref offset, state.Mines);
            SimStateBytes.RequireWritten(offset, size, ComponentName);
            return bytes;
        }

        public static AmmoInventoryState Deserialize(ReadOnlySpan<byte> bytes)
        {
            SimStateBytes.RequireLength(bytes, ByteSize, ComponentName);
            int offset = 0;
            SimStateBytes.ReadHeader(
                bytes, ref offset, AmmoInventoryState.CurrentSchemaVersion, ComponentName);

            ushort tableVersion = SimStateBytes.ReadUInt16(bytes, ref offset);
            if (tableVersion != AmmoTypeIds.TableVersion)
                throw new SimStateSchemaException(
                    ComponentName + ".AmmoTable", AmmoTypeIds.TableVersion, tableVersion);

            var counts = new int[AmmoTypeIds.SlotCount];
            var caps = new int[AmmoTypeIds.SlotCount];
            for (int i = 0; i < counts.Length; i++)
                counts[i] = SimStateBytes.ReadInt32(bytes, ref offset);
            for (int i = 0; i < caps.Length; i++)
                caps[i] = SimStateBytes.ReadInt32(bytes, ref offset);

            float capMultiplier = SimStateBytes.ReadSingle(bytes, ref offset);
            int grenades = SimStateBytes.ReadInt32(bytes, ref offset);
            int mines = SimStateBytes.ReadInt32(bytes, ref offset);
            return AmmoInventoryState.Create(counts, caps, capMultiplier, grenades, mines);
        }
    }
}
