using System.Collections.Generic;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Friend/foe overhead markers: every mobile TargetableEntity (infantry, ground
    /// vehicles, flyers — incl. patrol Shrikes — and the companion drone; never static
    /// base structures or deployables) within range gets a small screen-space triangle
    /// above its head — green for the player's team (Alpha), red for hostiles (Beta).
    /// Ticks in LateUpdate (after movement) and pushes the frame's marker set into
    /// HudScreen via UIRouter.Instance.Hud.SetTeamMarkers; the HUD does the projection,
    /// pooling and off-screen culling. Cloaked hostiles are not revealed.
    /// </summary>
    public class TeamMarkers : MonoBehaviour
    {
        [Tooltip("Markers appear inside this range (m).")]
        public float range = 200f;
        [Tooltip("Full opacity up to here (m); linear fade out to 'range'.")]
        public float fadeStart = 120f;
        [Tooltip("Extra lift above the entity's aim point so the triangle floats over the head.")]
        public float headClearance = 0.85f;

        readonly List<HudScreen.TeamMarkerInfo> _frame =
            new List<HudScreen.TeamMarkerInfo>(32);

        void LateUpdate()
        {
            var hud = UIRouter.Instance != null ? UIRouter.Instance.Hud : null;
            if (hud == null) return;

            _frame.Clear();
            // Items[0] is registration order, not "me". With a single local avatar it happened
            // to be right; the moment a session has more than one PlayerAvatar (any networked
            // match, or bots that register) it silently became a REMOTE player — so both the
            // marker origin and, worse, the team compared against on line 51 belonged to
            // someone else. LocalPlayerContext is the canonical accessor (MusicDirector and
            // the respawn path already use it) and falls back to nothing rather than to a guess.
            var avatar = LocalPlayerContext.Avatar;
            if (avatar == null)
            {
                hud.SetTeamMarkers(_frame);
                return;
            }

            Vector3 origin = avatar.transform.position;
            float fadeSpan = Mathf.Max(1f, range - fadeStart);
            var items = RegistryOf<TargetableEntity>.Items;
            for (int i = 0; i < items.Count; i++)
            {
                var t = items[i];
                if (t == null || !t.IsAlive || t.team == Team.Neutral) continue;
                if (t == avatar.targetable) continue;          // never mark self
                if (!IsMobileUnit(t)) continue;                // no static base objects

                bool friendly = t.team == avatar.team;
                if (!friendly && t.IsCloaked) continue;        // don't reveal cloak

                float dist = Vector3.Distance(origin, t.transform.position);
                if (dist > range) continue;

                _frame.Add(new HudScreen.TeamMarkerInfo
                {
                    worldPos = t.AimPoint + Vector3.up * headClearance,
                    friendly = friendly,
                    alpha = dist <= fadeStart ? 1f : 1f - (dist - fadeStart) / fadeSpan,
                });
            }
            hud.SetTeamMarkers(_frame);
        }

        void OnDisable()
        {
            var hud = UIRouter.Instance != null ? UIRouter.Instance.Hud : null;
            if (hud != null) hud.SetTeamMarkers(null);
        }

        /// <summary>
        /// Characters / vehicles / drones only. Deployable covers both the companion
        /// drone and static gear (mines, remote turrets, sensors), so that kind is
        /// narrowed to actual CompanionDrone bodies. BaseStructure is always static.
        /// </summary>
        static bool IsMobileUnit(TargetableEntity t)
        {
            switch (t.kind)
            {
                case TargetKind.Infantry:
                case TargetKind.GroundVehicle:
                case TargetKind.Flyer:
                    return true;
                case TargetKind.Deployable:
                    return t.GetComponent<CompanionDrone>() != null;
                default:
                    return false;
            }
        }
    }
}
