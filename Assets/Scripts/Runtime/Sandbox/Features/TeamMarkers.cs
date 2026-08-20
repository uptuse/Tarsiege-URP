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
            HudScreen hud = UIRouter.Instance != null ? UIRouter.Instance.Hud : null;
            if (hud == null) return;

            _frame.Clear();
            PlayerAvatar avatar = LocalPlayerContext.Avatar;
            if (avatar == null)
            {
                hud.SetTeamMarkers(_frame);
                return;
            }

            Vector3 origin = avatar.transform.position;
            float fadeSpan = Mathf.Max(1f, range - fadeStart);
            CarryableFlag enemyFlag = CarryableFlag.For(MatchCore.Opponent(avatar.team));
            TargetableEntity friendlyCarrier = enemyFlag != null &&
                enemyFlag.State == FlagCarryState.Carried ? enemyFlag.Carrier : null;

            var items = RegistryOf<TargetableEntity>.Items;
            for (int i = 0; i < items.Count; i++)
            {
                TargetableEntity target = items[i];
                if (target == null || !target.IsAlive || target.team == Team.Neutral ||
                    target == avatar.targetable || !IsMobileUnit(target)) continue;

                bool friendly = target.team == avatar.team;
                bool isCarrier = friendly && target == friendlyCarrier;
                float distance = Vector3.Distance(origin, target.transform.position);
                bool sensed = !friendly && SensorNetwork.Detects(avatar.team, target);
                bool nearby = !friendly && distance <= 75f;

                // Only the friendly flag carrier and actionable hostile contacts.
                if (friendly && !isCarrier) continue;
                if (!friendly && !nearby && !sensed) continue;
                if (!friendly && target.IsCloaked && !sensed) continue;
                if (distance > range && !sensed && !isCarrier) continue;

                float alpha = distance <= fadeStart ? 1f :
                    1f - (distance - fadeStart) / fadeSpan;
                _frame.Add(new HudScreen.TeamMarkerInfo
                {
                    worldPos = target.AimPoint + Vector3.up * headClearance,
                    target = target,
                    friendly = friendly,
                    flagCarrier = isCarrier,
                    alpha = Mathf.Clamp01(alpha),
                    distance = distance,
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
