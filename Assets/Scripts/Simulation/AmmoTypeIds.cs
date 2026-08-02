using System;

namespace Tarsiege.Simulation
{
    /// <summary>
    /// The registered ammo-type table. Slot order is ascending <see cref="StableContentId"/>, which
    /// is the fixed order <see cref="AmmoInventoryState"/> serializes in.
    ///
    /// **This table is protocol surface.** Adding or removing an entry changes
    /// <see cref="SlotCount"/>, therefore <c>AmmoInventoryStateCodec.ByteSize</c>, therefore the
    /// capture layout — so it requires a <see cref="TableVersion"/> bump, an
    /// <c>AmmoInventoryState.CurrentSchemaVersion</c> bump, a golden-vector update, and it changes
    /// the §C8 <c>SimulationContentHash</c>. That cost is the point: an ammo type is a gameplay
    /// definition, and two peers disagreeing about how many exist must fail the handshake rather
    /// than misread each other's slots.
    ///
    /// IDs are hand-assigned and never reused. A retired type keeps its ID reserved (see
    /// <see cref="RetiredIds"/>) so an old capture can never be reinterpreted as a live type.
    /// </summary>
    public static class AmmoTypeIds
    {
        /// <summary>Bumped whenever the slot set changes. Serialized into every ammo capture.</summary>
        public const ushort TableVersion = 1;

        // 1000-block: ammo types. Weapons are 2000 (PackTypeIds), armor 3000, and so on — the
        // block layout is documented in ../README.md §"Stable ID blocks".
        public static readonly StableContentId Disc = new StableContentId(1001);
        public static readonly StableContentId Bullet = new StableContentId(1002);
        public static readonly StableContentId Plasma = new StableContentId(1003);
        public static readonly StableContentId Grenade = new StableContentId(1004);
        public static readonly StableContentId Mortar = new StableContentId(1005);
        public static readonly StableContentId Missile = new StableContentId(1006);
        public static readonly StableContentId DiscBloodEagle = new StableContentId(1007);

        /// <summary>
        /// IDs that were once live and must never be re-issued. Empty today; the constant exists so
        /// that removing a type has an obvious correct move.
        /// </summary>
        [SimField(SimFieldClass.SimConfig)]
        public static readonly uint[] RetiredIds = Array.Empty<uint>();

        /// <summary>Ascending by ID. Index into this array IS the serialization slot.</summary>
        [SimField(SimFieldClass.SimConfig)]
        static readonly StableContentId[] Ordered =
        {
            Disc,            // slot 0 — 1001
            Bullet,          // slot 1 — 1002
            Plasma,          // slot 2 — 1003
            Grenade,         // slot 3 — 1004
            Mortar,          // slot 4 — 1005
            Missile,         // slot 5 — 1006
            DiscBloodEagle   // slot 6 — 1007
        };

        /// <summary>
        /// Legacy authored token → ID. **Migration bridge only** (AMMO_STABLE_ID_MIGRATION.md
        /// phases 1-3); phase 4 deletes it along with `WeaponDefinition.ammoType`. Nothing inside a
        /// tick may call it — it is an authoring/import-time lookup, and the whole point of G8 is
        /// that the string never reaches the simulation.
        ///
        /// The empty token is deliberately absent: `ammoType == ""` means "infinite ammo, no slot",
        /// which <see cref="TryFromLegacyToken"/> reports as false rather than as slot zero.
        /// </summary>
        [SimField(SimFieldClass.SimConfig)]
        static readonly string[] LegacyTokens =
        {
            "disc",      // → Disc
            "bullet",    // → Bullet
            "plasma",    // → Plasma
            "grenade",   // → Grenade
            "mortar",    // → Mortar
            "missile",   // → Missile
            "disc_be"    // → DiscBloodEagle (BEDiscCradle.AmmoType)
        };

        public static int SlotCount => Ordered.Length;

        public static StableContentId AtSlot(int slot)
        {
            if (slot < 0 || slot >= Ordered.Length)
                throw new ArgumentOutOfRangeException(nameof(slot));
            return Ordered[slot];
        }

        /// <summary>Serialization slot for an ID, or -1 if this build does not know the ID.</summary>
        public static int SlotOf(StableContentId id)
        {
            for (int i = 0; i < Ordered.Length; i++)
                if (Ordered[i].Equals(id)) return i;
            return -1;
        }

        public static bool IsRegistered(StableContentId id) => SlotOf(id) >= 0;

        /// <summary>
        /// Authoring-time bridge. Ordinal comparison, never culture-sensitive: `ToLower()` on a
        /// Turkish locale maps 'I' to 'ı' and would silently repartition the table.
        /// </summary>
        public static bool TryFromLegacyToken(string token, out StableContentId id)
        {
            for (int i = 0; i < LegacyTokens.Length; i++)
            {
                if (string.Equals(LegacyTokens[i], token, StringComparison.Ordinal))
                {
                    id = Ordered[i];
                    return true;
                }
            }
            id = default;
            return false;
        }

        /// <summary>
        /// Canonical digest of the table, for the §C8 content manifest and for
        /// <c>SchemaVersionTests</c>. Built from the table version and the ordered IDs — never from
        /// the legacy token strings, because §C8 forbids a name from reaching a hash.
        /// </summary>
        public static ulong TableFingerprint()
        {
            var builder = new StateHashBuilder();
            builder.AppendUInt16(TableVersion);
            builder.AppendUInt32((uint)Ordered.Length);
            for (int i = 0; i < Ordered.Length; i++)
                builder.AppendUInt32(Ordered[i].Value);
            return builder.Value;
        }

        /// <summary>
        /// Fails fast on a table that is not strictly ascending or contains a retired ID. Called by
        /// <c>AvatarStateAdapterSet.Build</c> and by <c>SchemaVersionTests</c>: an out-of-order
        /// table produces captures whose slots do not mean what the next build thinks they mean,
        /// and nothing else in the system would notice.
        /// </summary>
        public static void ValidateTable()
        {
            for (int i = 1; i < Ordered.Length; i++)
                if (Ordered[i].Value <= Ordered[i - 1].Value)
                    throw new InvalidOperationException(
                        $"AmmoTypeIds slot {i} (ID {Ordered[i].Value}) does not exceed slot " +
                        $"{i - 1} (ID {Ordered[i - 1].Value}); slot order is the wire order.");

            for (int i = 0; i < Ordered.Length; i++)
                for (int r = 0; r < RetiredIds.Length; r++)
                    if (Ordered[i].Value == RetiredIds[r])
                        throw new InvalidOperationException(
                            $"AmmoTypeIds re-issued retired ID {RetiredIds[r]}.");

            if (LegacyTokens.Length != Ordered.Length)
                throw new InvalidOperationException(
                    $"AmmoTypeIds has {Ordered.Length} IDs but {LegacyTokens.Length} legacy tokens.");
        }
    }
}
