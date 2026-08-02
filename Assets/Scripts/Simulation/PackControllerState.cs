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
    /// **The C3 restore gap is closed as of schema v3 (C4 item 6).** Deployables spawned through
    /// the bound lifecycle seam carry durable <c>EntityId</c>s derived by
    /// <see cref="SimulationSpawnedEntityIds"/>; the satchel and deployed identities plus the
    /// per-owner <see cref="DeploySequence"/> are captured here, and instances are re-derived
    /// through the backend's resolver on restore. Legacy (unbound) spawns still have no identity
    /// and still fail capture/restore closed — that gate now guards only the not-yet-bound
    /// offline composition instead of every live deployable.
    /// </summary>
    public struct PackControllerState
    {
        public const ushort CurrentSchemaVersion = 3;

        /// <summary>
        /// Fixed capture capacity for concurrently-tracked deployed entities. A pack
        /// definition's <c>maxDeployed</c> must fit inside it; the codec is fixed-size so
        /// the §C6 layout stays arithmetic.
        /// </summary>
        public const int MaxDeployedEntities = 8;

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
        /// Per-owner deploy counter feeding <see cref="SimulationSpawnedEntityIds"/>.
        /// Captured so a replayed deploy re-derives the identical entity id and request
        /// sequence, which is what lets the lifecycle service dedup the re-execution.
        /// </summary>
        [SimField(SimFieldClass.SimState)] public ulong DeploySequence;

        /// <summary>Durable identity of the live satchel, or 0 for none.</summary>
        [SimField(SimFieldClass.SimState)] public ulong SatchelEntity;

        /// <summary>Live deployed-entity count; entries beyond it must be zero.</summary>
        [SimField(SimFieldClass.SimState)] public byte DeployedCount;

        /// <summary>
        /// Oldest-first durable identities of live deployed entities (order is state —
        /// over-cap eviction removes the head). Null is the canonical empty list.
        /// </summary>
        [SimField(SimFieldClass.SimState)] public ulong[] DeployedEntities;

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

            if (DeployedCount > MaxDeployedEntities)
                return StateValidationResult.Invalid("pack.deployed_overflow");
            if (DeployedCount > 0 &&
                (DeployedEntities == null || DeployedEntities.Length < DeployedCount))
                return StateValidationResult.Invalid("pack.deployed_missing");
            for (int i = 0; i < DeployedCount; i++)
            {
                ulong entity = DeployedEntities[i];
                if (entity == 0UL)
                    return StateValidationResult.Invalid("pack.zero_deployed_entity");
                if (entity == SatchelEntity)
                    return StateValidationResult.Invalid("pack.duplicate_deployed_entity");
                for (int j = 0; j < i; j++)
                    if (DeployedEntities[j] == entity)
                        return StateValidationResult.Invalid("pack.duplicate_deployed_entity");
            }

            return StateValidationResult.Valid;
        }

        public void AppendExact(ref StateHashBuilder builder)
        {
            builder.AppendUInt16(TableVersion);
            builder.AppendUInt32(EquippedPack);
            builder.AppendUInt64(CloakBreakUntilTick);
            builder.AppendSingle(EnergyCapBonus);
            builder.AppendByte(PackFlags(this));
            AppendIdentities(ref builder);
        }

        public void AppendDiagnostic(ref StateHashBuilder builder)
        {
            builder.AppendUInt16(TableVersion);
            builder.AppendUInt32(EquippedPack);
            builder.AppendUInt64(CloakBreakUntilTick);
            builder.AppendQuantized(EnergyCapBonus, 0.01f);
            builder.AppendByte(PackFlags(this));
            AppendIdentities(ref builder);
        }

        void AppendIdentities(ref StateHashBuilder builder)
        {
            builder.AppendUInt64(DeploySequence);
            builder.AppendUInt64(SatchelEntity);
            builder.AppendByte(DeployedCount);
            for (int i = 0; i < DeployedCount; i++)
                builder.AppendUInt64(DeployedEntities[i]);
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

        // header + table + pack + cloak + bonus + flags        = 21   (the v2 layout)
        // + deploySequence + satchel + count + 8 id slots      = 81   (schema v3)
        public const int ByteSize = SimStateBytes.HeaderSize + 2 + 4 + 8 + 4 + 1 +
                                    8 + 8 + 1 +
                                    PackControllerState.MaxDeployedEntities * 8; // 102


        public static byte[] Serialize(in PackControllerState state)
        {
            if (state.DeployedCount > PackControllerState.MaxDeployedEntities)
                throw new System.ArgumentException(
                    "Deployed count exceeds the fixed capture capacity.", nameof(state));

            var bytes = new byte[ByteSize];
            int offset = 0;
            SimStateBytes.WriteHeader(bytes, ref offset, PackControllerState.CurrentSchemaVersion);
            SimStateBytes.WriteUInt16(bytes, ref offset, state.TableVersion);
            SimStateBytes.WriteUInt32(bytes, ref offset, state.EquippedPack);
            SimStateBytes.WriteUInt64(bytes, ref offset, state.CloakBreakUntilTick);
            SimStateBytes.WriteSingle(bytes, ref offset, state.EnergyCapBonus);
            SimStateBytes.WriteByte(bytes, ref offset, PackControllerState.PackFlags(state));
            SimStateBytes.WriteUInt64(bytes, ref offset, state.DeploySequence);
            SimStateBytes.WriteUInt64(bytes, ref offset, state.SatchelEntity);
            SimStateBytes.WriteByte(bytes, ref offset, state.DeployedCount);
            for (int i = 0; i < PackControllerState.MaxDeployedEntities; i++)
                SimStateBytes.WriteUInt64(bytes, ref offset,
                    i < state.DeployedCount ? state.DeployedEntities[i] : 0UL);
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

            state.DeploySequence = SimStateBytes.ReadUInt64(bytes, ref offset);
            state.SatchelEntity = SimStateBytes.ReadUInt64(bytes, ref offset);
            state.DeployedCount = SimStateBytes.ReadByte(bytes, ref offset);
            if (state.DeployedCount > PackControllerState.MaxDeployedEntities)
                throw new System.ArgumentException(
                    "Deployed count exceeds the fixed capture capacity.", nameof(bytes));
            state.DeployedEntities = state.DeployedCount > 0
                ? new ulong[state.DeployedCount]
                : null;
            for (int i = 0; i < PackControllerState.MaxDeployedEntities; i++)
            {
                ulong entity = SimStateBytes.ReadUInt64(bytes, ref offset);
                if (i < state.DeployedCount)
                {
                    state.DeployedEntities[i] = entity;
                }
                else if (entity != 0UL)
                {
                    // Non-canonical padding is a corrupt or hand-built payload, not a
                    // shorter list — reject rather than guess.
                    throw new System.ArgumentException(
                        "Deployed-entity padding must be zero.", nameof(bytes));
                }
            }
            return state;
        }
    }
}
