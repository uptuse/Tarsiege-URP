using UnityEngine;
using UnityEngine.UIElements;

namespace Tarsiege
{
    /// <summary>
    /// Optional generated HUD art. Every application is a silent no-op when an asset is
    /// absent, preserving the procedural HUD as the canonical fallback.
    /// </summary>
    public enum HudArtRole
    {
        None = 0,
        TraversalFrame,
        PlayerStatusFrame,
        WeaponFrame,
        MinimapFrame,
        CompassFrame,
        ObjectiveFrame,
        FeedFrame,
        AlertRedFrame,
        AlertAmberFrame,
        ReticleDefault,
        ReticlePrecision,
        ReticleProjectile,
        ReticleChaingun,
        ReticleSniper,
        ReticleMissile,
        ReticleMissileLocked,
        ReticleBeam,
        ReticleMortar,
        ReticleGrenade,
        ReticleRepair,
        HitMarker,
    }

    public static class HudArtLibrary
    {
        const string Root = "UI/HUD2026/";

        public static bool TryGet(HudArtRole role, out Texture2D texture)
        {
            texture = null;
            string key = ResourceName(role);
            if (string.IsNullOrEmpty(key)) return false;
            texture = Resources.Load<Texture2D>(Root + key);
            return texture != null;
        }

        /// <summary>Apply a full-size image with contain scaling, used by reticles and overlays.</summary>
        public static bool ApplyImage(VisualElement element, HudArtRole role)
        {
            if (element == null || !TryGet(role, out Texture2D texture)) return false;
            element.style.backgroundImage = new StyleBackground(texture);
            element.style.backgroundSize = new BackgroundSize(BackgroundSizeType.Contain);
            element.style.backgroundRepeat =
                new BackgroundRepeat(Repeat.NoRepeat, Repeat.NoRepeat);
            element.style.backgroundPositionX =
                new BackgroundPosition(BackgroundPositionKeyword.Center);
            element.style.backgroundPositionY =
                new BackgroundPosition(BackgroundPositionKeyword.Center);
            element.style.unityBackgroundImageTintColor = Color.white;
            return true;
        }

        /// <summary>
        /// Apply stretchable panel chrome. Slice order is left, right, top, bottom.
        /// Existing procedural styling is left untouched when the texture is absent.
        /// </summary>
        public static bool ApplyFrame(VisualElement element, HudArtRole role, Vector4 slice)
        {
            if (element == null || !TryGet(role, out Texture2D texture)) return false;
            element.style.backgroundImage = new StyleBackground(texture);
            element.style.backgroundSize = new BackgroundSize(
                Length.Percent(100f), Length.Percent(100f));
            element.style.backgroundRepeat =
                new BackgroundRepeat(Repeat.NoRepeat, Repeat.NoRepeat);
            element.style.unityBackgroundImageTintColor = Color.white;
            element.style.unitySliceLeft = Mathf.RoundToInt(slice.x);
            element.style.unitySliceRight = Mathf.RoundToInt(slice.y);
            element.style.unitySliceTop = Mathf.RoundToInt(slice.z);
            element.style.unitySliceBottom = Mathf.RoundToInt(slice.w);
            element.style.backgroundColor = Color.clear;
            Styles.Border(element, 0f, Color.clear, 0f);
            return true;
        }

        public static HudArtRole ReticleRole(string id, bool locked)
        {
            switch (id)
            {
                case "disc": return HudArtRole.ReticleProjectile;
                case "chain": return HudArtRole.ReticleChaingun;
                case "sniper": return HudArtRole.ReticleSniper;
                case "missile":
                    return locked ? HudArtRole.ReticleMissileLocked : HudArtRole.ReticleMissile;
                case "beam": return HudArtRole.ReticleBeam;
                default: return HudArtRole.ReticleDefault;
            }
        }

        static string ResourceName(HudArtRole role)
        {
            switch (role)
            {
                case HudArtRole.TraversalFrame: return "Frame_Traversal";
                case HudArtRole.PlayerStatusFrame: return "Frame_PlayerStatus";
                case HudArtRole.WeaponFrame: return "Frame_Weapon";
                case HudArtRole.MinimapFrame: return "Frame_Minimap";
                case HudArtRole.CompassFrame: return "Frame_Compass";
                case HudArtRole.ObjectiveFrame: return "Frame_Objective";
                case HudArtRole.FeedFrame: return "Frame_Feed";
                case HudArtRole.AlertRedFrame: return "Frame_AlertRed";
                case HudArtRole.AlertAmberFrame: return "Frame_AlertAmber";
                case HudArtRole.ReticleDefault: return "Reticle_Default";
                case HudArtRole.ReticlePrecision: return "Reticle_Precision";
                case HudArtRole.ReticleProjectile: return "Reticle_Projectile";
                case HudArtRole.ReticleChaingun: return "Reticle_Chaingun";
                case HudArtRole.ReticleSniper: return "Reticle_Sniper";
                case HudArtRole.ReticleMissile: return "Reticle_Missile";
                case HudArtRole.ReticleMissileLocked: return "Reticle_MissileLocked";
                case HudArtRole.ReticleBeam: return "Reticle_Beam";
                case HudArtRole.ReticleMortar: return "Reticle_Mortar";
                case HudArtRole.ReticleGrenade: return "Reticle_Grenade";
                case HudArtRole.ReticleRepair: return "Reticle_Repair";
                case HudArtRole.HitMarker: return "HitMarker";
                default: return null;
            }
        }
    }
}
