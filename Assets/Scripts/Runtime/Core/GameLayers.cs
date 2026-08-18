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
        /// <summary>Curved interior ski surfaces (base complex + glue gauntlet).
        /// Runtime constant only — deliberately OUTSIDE the A2-006 surface
        /// (precedent: OfflineWorldQuery's local quantum constant).</summary>
        public const int InteriorSkiable = 16;

        public static readonly int SolidMask =
            (1 << 0) | (1 << Player) | (1 << Vehicle) | (1 << BaseObject) |
            (1 << Deployable) | (1 << Terrain) | (1 << ForceField);

        /// <summary>What projectiles sweep against (force fields filtered by team in code).</summary>
        public static readonly int ProjectileHitMask = SolidMask;

        /// <summary>Line-of-sight blockers for AI / splash occlusion.</summary>
        public static readonly int LosBlockMask = (1 << 0) | (1 << Terrain) | (1 << BaseObject);

        /// <summary>Ground for character controllers and deployable placement.</summary>
        // InteriorSkiable joins GroundMask: the layer is empty in every shipped
        // scene, so all existing query results are bit-identical.
        public static readonly int GroundMask = (1 << 0) | (1 << Terrain) | (1 << BaseObject)
            | (1 << Deployable) | (1 << InteriorSkiable);

        /// <summary>The glue probe's mask: interior ski surfaces only.</summary>
        public static readonly int InteriorSkiMask = (1 << InteriorSkiable);

        public static readonly int InteractMask = (1 << Interactable);

        public static readonly int DamageableMask =
            (1 << Player) | (1 << Vehicle) | (1 << BaseObject) | (1 << Deployable);
    }
}
