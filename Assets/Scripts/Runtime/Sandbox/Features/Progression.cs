using System;
using UnityEngine;

namespace Tarsiege
{
    public enum UnlockId
    {
        SkiTrailCyan,    // L2
        ArmorTints,      // L3
        ExtraPresetSlot, // L4
        SkiTrailGold,    // L5
        DroneSkins       // L6
    }

    /// <summary>
    /// Pure progression math (EditMode-testable): Level(xp) = floor(sqrt(xp/100)) + 1,
    /// so the cumulative threshold for level n is 100·(n−1)², plus the unlock table.
    /// </summary>
    public static class Progression
    {
        public static int Level(int xp)
        {
            if (xp <= 0) return 1;
            return Mathf.FloorToInt(Mathf.Sqrt(xp / 100f)) + 1;
        }

        /// <summary>Total XP required to reach the given level (level 1 = 0).</summary>
        public static int XpForLevel(int level)
        {
            int n = Math.Max(1, level) - 1;
            return 100 * n * n;
        }

        public static int RequiredLevel(UnlockId unlock) => unlock switch
        {
            UnlockId.SkiTrailCyan => 2,
            UnlockId.ArmorTints => 3,
            UnlockId.ExtraPresetSlot => 4,
            UnlockId.SkiTrailGold => 5,
            UnlockId.DroneSkins => 6,
            _ => int.MaxValue
        };

        public static bool IsUnlocked(UnlockId unlock, int level) =>
            level >= RequiredLevel(unlock);
    }
}
