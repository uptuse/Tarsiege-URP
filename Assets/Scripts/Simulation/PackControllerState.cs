namespace Tarsiege.Simulation
{
    /// <summary>
    /// The mutable state of one <c>PackController</c>.
    ///
    /// <see cref="EnergyCapBonus"/> and <see cref="ShieldInstalled"/> look like bookkeeping and are
    /// load-bearing. `Unequip` (PackController.cs:70-87) subtracts `_energyCapBonus` from the pool's
    /// capacity and clears `Health.damageModifier` based on `_shieldInstalled`. A rollback that
    /// restores energy and health but not these two produces an avatar that loses 15 capacity per
    /// unequip, or keeps absorbing 65% of incoming damage with no pack equipped.
    ///
    /// <see cref="EquippedPack"/> is a <c>StableContentId</c> raw value, not a <c>StableContentId</c>,
    /// because zero is the "no pack" case and <c>StableContentId</c>'s constructor rejects zero
    /// (SimulationPrimitives.cs:123). Use <see cref="TryGetEquippedPack"/>.
    ///
    /// **Declared C3 restore gap — `_satchel` and `_deployed`.** Both are `GameObject` references to
    /// spawned entities, classified `SimState` (they are authoritative: the satchel's existence is
    /// the difference between "deploy" and "detonate" on the next press, PackController.cs:149-153),
    /// and both are UNCAPTURABLE in C3 because entity identity does not exist until C4 assigns
    /// `EntityId`. They are on the declared deferral list in
    /// tests/RestoreCompletenessTests.cs.proposed, which asserts that each entry is still
    /// SimState-classified and still absent — so the gap cannot rot into a forgotten hole, and
    /// closing it is a visible line-deletion in C4.
    /// </summary>
    public struct PackControllerState
    {
        public const ushort CurrentSchemaVersion = 2;

        /// <summary>Equipped pack's stable content ID, or 0 for "none equipped".</summary>
        [SimField(SimFieldClass.SimState)] public uint EquippedPack;

        [SimField(SimFieldClass.SimState)] public bool IsActive;

        /// <summary>Tick deadline for the authoritative post-fire cloak break; zero means clear.</summary>
        [SimField(SimFieldClass.SimState)] public ulong CloakBreakUntilTick;

        /// <summary>
        /// Capacity added to the shared pool by an EnergyBoost pack, so `Unequip` can remove
        /// exactly what it added.
        /// </summary>
        [SimField(SimFieldClass.SimState)] public float EnergyCapBonus;

        /// <summary>
        /// Whether this controller installed the shield damage modifier on the sibling `Health`.
        /// Restoring it re-installs or removes `Health.damageModifier`, which is why that delegate
        /// field is `DerivedCache` rather than a capture gap: this bit is its authoritative source.
        ///
        /// The re-install happens in <c>PackControllerStateAdapter.Restore</c> and writes a field
        /// <c>HealthStateAdapter.Restore</c> never touches, so the two are order-independent —
        /// §C3's "registration order is irrelevant" holds without a hidden dependency on
        /// ComponentTypeId 4 restoring before 7.
        /// </summary>
        [SimField(SimFieldClass.SimState)] public bool ShieldInstalled;

        /// <summary><see cref="PackTypeIds.TableVersion"/> at capture time.</summary>
        [SimField(SimFieldClass.SimConfig)] public ushort TableVersion;

        /// <summary>
        /// Default construction is VALID and means "no pack equipped, inactive, no bonus, no
        /// shield" — precisely the state of a `PackController` that has never had `Equip` called,
        /// which is the state every avatar holds between `Awake` and loadout application.
        /// The table version is the one exception: <see cref="CreateEmpty"/> stamps it, and
        /// <see cref="Validate"/> rejects a zero, so a default-constructed struct that is never
        /// stamped fails rather than serializing a table version of 0.
        /// </summary>
        public static PackControllerState CreateEmpty() =>
            new PackControllerState { TableVersion = PackTypeIds.TableVersion };

        public bool TryGetEquippedPack(out StableContentId pack)
        {
            if (EquippedPack == PackTypeIds.None)
            {
                pack = default;
                return false;
            }
            pack = new StableContentId(EquippedPack);
            return true;
        }

        public StateValidationResult Validate()
        {
            if (TableVersion != PackTypeIds.TableVersion)
                return StateValidationResult.Invalid("pack.table_version");
            if (!SimStateBytes.IsFinite(EnergyCapBonus))
                return StateValidationResult.Invalid("pack.non_finite_bonus");
            if (EnergyCapBonus < 0f)
                return StateValidationResult.Invalid("pack.negative_bonus");
            if (EquippedPack != PackTypeIds.None &&
                !PackTypeIds.IsRegistered(new StableContentId(EquippedPack)))
                return StateValidationResult.Invalid("pack.unregistered_pack");
            if (IsActive && EquippedPack == PackTypeIds.None)
                return StateValidationResult.Invalid("pack.active_without_pack");

            return StateValidationResult.Valid;
        }

        public void AppendExact(ref StateHashBuilder builder)
        {
            builder.AppendUInt16(TableVersion);
            builder.AppendUInt32(EquippedPack);
            builder.AppendUInt64(CloakBreakUntilTick);
            builder.AppendSingle(EnergyCapBonus);
            builder.AppendByte(PackFlags(this));
        }

        public void AppendDiagnostic(ref StateHashBuilder builder)
        {
            builder.AppendUInt16(TableVersion);
            builder.AppendUInt32(EquippedPack);
            builder.AppendUInt64(CloakBreakUntilTick);
            builder.AppendQuantized(EnergyCapBonus, 0.01f);
            builder.AppendByte(PackFlags(this));
        }

        internal static byte PackFlags(in PackControllerState state)
        {
            byte flags = 0;
            if (state.IsActive) flags |= 1 << 0;
            if (state.ShieldInstalled) flags |= 1 << 1;
            return flags;
        }

        internal static void UnpackFlags(byte flags, ref PackControllerState state)
        {
            state.IsActive = (flags & (1 << 0)) != 0;
            state.ShieldInstalled = (flags & (1 << 1)) != 0;
        }
    }

    public static class PackControllerStateCodec
    {
        public const string ComponentName = "PackController";
        public const int ByteSize = SimStateBytes.HeaderSize + 2 + 4 + 8 + 4 + 1; // 21


        public static byte[] Serialize(in PackControllerState state)
        {
            var bytes = new byte[ByteSize];
            int offset = 0;
            SimStateBytes.WriteHeader(bytes, ref offset, PackControllerState.CurrentSchemaVersion);
            SimStateBytes.WriteUInt16(bytes, ref offset, state.TableVersion);
            SimStateBytes.WriteUInt32(bytes, ref offset, state.EquippedPack);
            SimStateBytes.WriteUInt64(bytes, ref offset, state.CloakBreakUntilTick);
            SimStateBytes.WriteSingle(bytes, ref offset, state.EnergyCapBonus);
            SimStateBytes.WriteByte(bytes, ref offset, PackControllerState.PackFlags(state));
            SimStateBytes.RequireWritten(offset, ByteSize, ComponentName);
            return bytes;
        }

        public static PackControllerState Deserialize(System.ReadOnlySpan<byte> bytes)
        {
            SimStateBytes.RequireLength(bytes, ByteSize, ComponentName);
            int offset = 0;
            SimStateBytes.ReadHeader(
                bytes, ref offset, PackControllerState.CurrentSchemaVersion, ComponentName);

            ushort tableVersion = SimStateBytes.ReadUInt16(bytes, ref offset);
            if (tableVersion != PackTypeIds.TableVersion)
                throw new SimStateSchemaException(
                    ComponentName + ".PackTable", PackTypeIds.TableVersion, tableVersion);

            var state = new PackControllerState
            {
                TableVersion = tableVersion,
                EquippedPack = SimStateBytes.ReadUInt32(bytes, ref offset),
                CloakBreakUntilTick = SimStateBytes.ReadUInt64(bytes, ref offset),
                EnergyCapBonus = SimStateBytes.ReadSingle(bytes, ref offset)
            };
            PackControllerState.UnpackFlags(SimStateBytes.ReadByte(bytes, ref offset), ref state);
            return state;
        }
    }
}
