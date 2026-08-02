using System;

namespace Tarsiege.Simulation
{
    /// <summary>
    /// Behaviours a pack can carry. Replaces the <c>IdHas(Current, "Repair")</c> substring probes
    /// with a declared, hashable property of the content ID.
    ///
    /// Flags rather than an enum because the probes are independent — nothing in the current code
    /// prevents a pack from being both a jammer and a deployable, and the substring test would
    /// happily report both.
    /// </summary>
    [Flags]
    public enum PackBehaviour : byte
    {
        None = 0,
        Repair = 1 << 0,
        Jammer = 1 << 1,
        Cloak = 1 << 2,
        Satchel = 1 << 3
    }

    /// <summary>
    /// The registered pack table. Same rules as <see cref="AmmoTypeIds"/>: ascending IDs, never
    /// reused, table version serialized with any capture that references it.
    ///
    /// Unlike ammo, pack IDs are NOT a fixed-length array in any capture — a capture stores one
    /// equipped pack ID, so adding a pack does not change any ByteSize. Adding a pack does change
    /// the §C8 content hash (a new gameplay definition), and that is all.
    /// </summary>
    public static class PackTypeIds
    {
        public const ushort TableVersion = 1;

        /// <summary>Reserved: "no pack equipped". <see cref="StableContentId"/> forbids zero.</summary>
        public const uint None = 0;

        public static readonly StableContentId EnergyPack = new StableContentId(2001);
        public static readonly StableContentId ShieldPack = new StableContentId(2002);
        public static readonly StableContentId AmmoPack = new StableContentId(2003);
        public static readonly StableContentId RepairPack = new StableContentId(2004);
        public static readonly StableContentId JammerPack = new StableContentId(2005);
        public static readonly StableContentId CloakPack = new StableContentId(2006);
        public static readonly StableContentId DeployInvStation = new StableContentId(2007);
        public static readonly StableContentId DeployTurret = new StableContentId(2008);
        public static readonly StableContentId DeployPulseSensor = new StableContentId(2009);
        public static readonly StableContentId DeployMotionSensor = new StableContentId(2010);
        public static readonly StableContentId SatchelPack = new StableContentId(2011);

        [SimField(SimFieldClass.SimConfig)]
        public static readonly uint[] RetiredIds = Array.Empty<uint>();

        [SimField(SimFieldClass.SimConfig)]
        static readonly StableContentId[] Ordered =
        {
            EnergyPack, ShieldPack, AmmoPack,
            RepairPack, JammerPack, CloakPack,
            DeployInvStation, DeployTurret, DeployPulseSensor, DeployMotionSensor, SatchelPack
        };

        /// <summary>
        /// Parallel to <see cref="Ordered"/>. These are the behaviours <c>IdHas</c> infers today,
        /// transcribed from AssetForge.cs:655-679 — the authoritative list of what exists.
        /// </summary>
        [SimField(SimFieldClass.SimConfig)]
        static readonly PackBehaviour[] Behaviours =
        {
            PackBehaviour.None,      // EnergyPack       — passive, EnergyBoost
            PackBehaviour.None,      // ShieldPack       — passive, Shield
            PackBehaviour.None,      // AmmoPack         — passive, AmmoBoost
            PackBehaviour.Repair,    // RepairPack       — IdHas(…, "Repair")
            PackBehaviour.Jammer,    // JammerPack       — IdHas(…, "Jammer")
            PackBehaviour.Cloak,     // CloakPack        — IdHas(…, "Cloak")
            PackBehaviour.None,      // DeployInvStation
            PackBehaviour.None,      // DeployTurret
            PackBehaviour.None,      // DeployPulseSensor
            PackBehaviour.None,      // DeployMotionSensor
            PackBehaviour.Satchel    // SatchelPack      — IdHas(…, "Satchel")
        };

        /// <summary>Migration bridge only — see <see cref="AmmoTypeIds.TryFromLegacyToken"/>.</summary>
        [SimField(SimFieldClass.SimConfig)]
        static readonly string[] LegacyPackIds =
        {
            "EnergyPack", "ShieldPack", "AmmoPack",
            "RepairPack", "JammerPack", "CloakPack",
            "DeployInvStation", "DeployTurret", "DeployPulseSensor", "DeployMotionSensor",
            "SatchelPack"
        };

        public static int Count => Ordered.Length;

        public static PackBehaviour BehaviourOf(StableContentId pack)
        {
            int index = IndexOf(pack);
            return index < 0 ? PackBehaviour.None : Behaviours[index];
        }

        public static bool IsRegistered(StableContentId pack) => IndexOf(pack) >= 0;

        public static bool TryFromLegacyPackId(string packId, out StableContentId id)
        {
            for (int i = 0; i < LegacyPackIds.Length; i++)
            {
                if (string.Equals(LegacyPackIds[i], packId, StringComparison.Ordinal))
                {
                    id = Ordered[i];
                    return true;
                }
            }
            id = default;
            return false;
        }

        public static ulong TableFingerprint()
        {
            var builder = new StateHashBuilder();
            builder.AppendUInt16(TableVersion);
            builder.AppendUInt32((uint)Ordered.Length);
            for (int i = 0; i < Ordered.Length; i++)
            {
                builder.AppendUInt32(Ordered[i].Value);
                builder.AppendByte((byte)Behaviours[i]);
            }
            return builder.Value;
        }

        public static void ValidateTable()
        {
            if (Behaviours.Length != Ordered.Length || LegacyPackIds.Length != Ordered.Length)
                throw new InvalidOperationException(
                    "PackTypeIds ID, behaviour and legacy-token tables have different lengths.");

            for (int i = 1; i < Ordered.Length; i++)
                if (Ordered[i].Value <= Ordered[i - 1].Value)
                    throw new InvalidOperationException(
                        $"PackTypeIds entry {i} (ID {Ordered[i].Value}) does not exceed entry " +
                        $"{i - 1} (ID {Ordered[i - 1].Value}).");

            for (int i = 0; i < Ordered.Length; i++)
                for (int r = 0; r < RetiredIds.Length; r++)
                    if (Ordered[i].Value == RetiredIds[r])
                        throw new InvalidOperationException(
                            $"PackTypeIds re-issued retired ID {RetiredIds[r]}.");
        }

        static int IndexOf(StableContentId pack)
        {
            for (int i = 0; i < Ordered.Length; i++)
                if (Ordered[i].Equals(pack)) return i;
            return -1;
        }
    }
}
