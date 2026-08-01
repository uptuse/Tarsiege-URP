using UnityEngine;

namespace Tarsiege
{
    /// <summary>Fixed layer indices, mirrored by ProjectConfigurator (editor).</summary>
    public static class GameLayers
    {
        public const int Player = 6;
        public const int Vehicle = 7;
        public const int Projectile = 8;
        public const int BaseObject = 9;
        public const int Deployable = 10;
        public const int Terrain = 11;
        public const int ForceField = 12;
        public const int Sensor = 13;
        public const int Interactable = 14;
        public const int SkyObject = 15;

        public static readonly int SolidMask =
            (1 << 0) | (1 << Player) | (1 << Vehicle) | (1 << BaseObject) |
            (1 << Deployable) | (1 << Terrain) | (1 << ForceField);

        /// <summary>What projectiles sweep against (force fields filtered by team in code).</summary>
        public static readonly int ProjectileHitMask = SolidMask;

        /// <summary>Line-of-sight blockers for AI / splash occlusion.</summary>
        public static readonly int LosBlockMask = (1 << 0) | (1 << Terrain) | (1 << BaseObject);

        /// <summary>Ground for character controllers and deployable placement.</summary>
        public static readonly int GroundMask = (1 << 0) | (1 << Terrain) | (1 << BaseObject) | (1 << Deployable);

        public static readonly int InteractMask = (1 << Interactable);

        public static readonly int DamageableMask =
            (1 << Player) | (1 << Vehicle) | (1 << BaseObject) | (1 << Deployable);
    }
}
