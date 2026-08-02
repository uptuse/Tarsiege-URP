using System;

namespace Tarsiege.Simulation
{
    /// <summary>
    /// Append-only protocol IDs for weapon definitions. Runtime state and hashes contain
    /// only these IDs; the string table is a one-time bridge for existing authored assets.
    /// </summary>
    public static class WeaponTypeIds
    {
        public const ushort TableVersion = 1;

        [SimField(SimFieldClass.SimConfig)]
        static readonly StableContentId[] Ordered =
        {
            new StableContentId(4001), // Blaster
            new StableContentId(4002), // Chaingun
            new StableContentId(4003), // ClampShot
            new StableContentId(4004), // Elf
            new StableContentId(4005), // GrenadeLauncher
            new StableContentId(4006), // HandGrenade
            new StableContentId(4007), // HavocBomb
            new StableContentId(4008), // LaserRifle
            new StableContentId(4009), // Mine
            new StableContentId(4010), // MissileLauncher
            new StableContentId(4011), // Mortar
            new StableContentId(4012), // Plasma
            new StableContentId(4013), // RepairTool
            new StableContentId(4014), // Shocklance
            new StableContentId(4015), // Spinfusor
            new StableContentId(4016), // SpinfusorBE
            new StableContentId(4017), // TargetingLaser
            new StableContentId(4018), // TurretAAShot
            new StableContentId(4019), // TurretMissile
            new StableContentId(4020), // TurretMortarShot
            new StableContentId(4021), // TurretPlasmaShot
            new StableContentId(4022)  // VehicleBlaster
        };

        [SimField(SimFieldClass.SimConfig)]
        static readonly string[] LegacyWeaponIds =
        {
            "Blaster", "Chaingun", "ClampShot", "Elf", "GrenadeLauncher",
            "HandGrenade", "HavocBomb", "LaserRifle", "Mine", "MissileLauncher",
            "Mortar", "Plasma", "RepairTool", "Shocklance", "Spinfusor",
            "SpinfusorBE", "TargetingLaser", "TurretAAShot", "TurretMissile",
            "TurretMortarShot", "TurretPlasmaShot", "VehicleBlaster"
        };

        public static int Count => Ordered.Length;

        public static bool TryFromLegacyWeaponId(string weaponId, out StableContentId id)
        {
            for (int i = 0; i < LegacyWeaponIds.Length; i++)
            {
                if (string.Equals(LegacyWeaponIds[i], weaponId, StringComparison.Ordinal))
                {
                    id = Ordered[i];
                    return true;
                }
            }

            id = default;
            return false;
        }

        public static bool IsRegistered(StableContentId id)
        {
            for (int i = 0; i < Ordered.Length; i++)
                if (Ordered[i].Equals(id)) return true;
            return false;
        }

        public static ulong TableFingerprint()
        {
            var builder = new StateHashBuilder();
            builder.AppendUInt16(TableVersion);
            builder.AppendUInt32((uint)Ordered.Length);
            for (int i = 0; i < Ordered.Length; i++)
                builder.AppendUInt32(Ordered[i].Value);
            return builder.Value;
        }

        public static void ValidateTable()
        {
            if (Ordered.Length != LegacyWeaponIds.Length)
                throw new InvalidOperationException(
                    "WeaponTypeIds ID and legacy-token tables have different lengths.");

            for (int i = 1; i < Ordered.Length; i++)
                if (Ordered[i].Value <= Ordered[i - 1].Value)
                    throw new InvalidOperationException(
                        $"WeaponTypeIds entry {i} is not strictly ascending.");
        }
    }
}
