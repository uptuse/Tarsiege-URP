using System.Collections.Generic;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Friend/foe overhead markers: every mobile TargetableEntity (infantry, ground
    /// vehicles, flyers — incl. patrol Shrikes — and the companion drone; never static
    /// base structures or deployables) that matters gets a small screen-space chevron
    /// above its head — green for the player's team, hostile red for the other side.
    /// Ticks in LateUpdate (after movement) and pushes the frame's marker set into
    /// HudScreen via UIRouter.Instance.Hud.SetTeamMarkers; the HUD does the projection,
    /// pooling and off-screen culling.
    ///
    /// Hostiles: any hostile in the camera's line of sight is marked out to
    /// <see cref="hostileRange"/> — the 2026-09 playtest could not find enemies past the
    /// old 75 m close bubble at all, on a dark palette with deliberately dark faction
    /// paint. Inside <see cref="nearbyRange"/>, or while the sensor net holds the contact,
    /// the marker is unconditional (unchanged behaviour). Line of sight is a raycast from
    /// the camera against GameLayers.LosBlockMask, so a marker never reveals an enemy
    /// behind terrain or a wall; the sensor net stays the only through-wall reveal.
    /// Cloaked hostiles are not revealed. Friendlies show only the flag carrier.
    /// </summary>
    public class TeamMarkers : MonoBehaviour
    {
        [Tooltip("Friendly flag-carrier marker range (m).")]
        public float range = 200f;
        [Tooltip("Carrier marker holds full opacity up to here (m); linear fade out to 'range'.")]
        public float fadeStart = 120f;
        [Tooltip("Hostiles inside this distance (m) are marked whether or not they are in view.")]
        public float nearbyRange = 75f;
        [Tooltip("Hostiles in the camera's line of sight are marked out to here (m).")]
        public float hostileRange = 450f;
        [Tooltip("Hostile markers hold full opacity to here (m), then fade to 'hostileRange'.")]
        public float hostileFadeStart = 320f;
        [Tooltip("Extra lift above the entity's aim point so the triangle floats over the head.")]
        public float headClearance = 0.85f;

        // Step the sight ray forward so the viewer's own geometry never blocks it.
        const float LosSkin = 1f;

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
            Camera cam = Camera.main;
            Vector3 eye = cam != null ? cam.transform.position : origin + Vector3.up * 1.6f;
            float fadeSpan = Mathf.Max(1f, range - fadeStart);
            float hostileFadeSpan = Mathf.Max(1f, hostileRange - hostileFadeStart);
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
                float alpha;

                if (friendly)
                {
                    // Only the friendly flag carrier.
                    if (!isCarrier || distance > range) continue;
                    alpha = distance <= fadeStart ? 1f :
                        1f - (distance - fadeStart) / fadeSpan;
                }
                else
                {
                    bool sensed = SensorNetwork.Detects(avatar.team, target);
                    if (target.IsCloaked && !sensed) continue;
                    bool nearby = distance <= nearbyRange;
                    if (!nearby && !sensed)
                    {
                        if (distance > hostileRange) continue;
                        if (!HasLineOfSight(eye, target)) continue;
                    }
                    alpha = nearby || sensed || distance <= hostileFadeStart ? 1f :
                        1f - (distance - hostileFadeStart) / hostileFadeSpan;
                }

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
        /// World geometry between the viewer's eye and the target's aim point hides the
        /// marker. Same mask and skin as the bots' TargetFilter sight check; a hit on the
        /// target's own hierarchy still counts as visible.
        /// </summary>
        static bool HasLineOfSight(Vector3 eye, TargetableEntity target)
        {
            Vector3 delta = target.AimPoint - eye;
            float dist = delta.magnitude;
            if (dist <= LosSkin) return true;
            Vector3 dir = delta / dist;
            if (Physics.Raycast(eye + dir * LosSkin, dir, out RaycastHit hit, dist - LosSkin,
                    GameLayers.LosBlockMask, QueryTriggerInteraction.Ignore))
                return hit.collider.transform.root == target.transform.root;
            return true;
        }

        /// <summary>
        /// Characters / vehicles / drones only. Deployable covers both the companion
        /// drone and static gear (mines, remote turrets, sensors), so that kind is
        /// narrowed to actual CompanionDrone bodies. BaseStructure is always static.
        /// Shared with HostileHighlighter so the rim and the marker agree on what counts.
        /// </summary>
        public static bool IsMobileUnit(TargetableEntity t)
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
