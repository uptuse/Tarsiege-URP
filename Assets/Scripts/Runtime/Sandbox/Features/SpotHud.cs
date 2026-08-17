using System.Collections.Generic;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Feeds the HUD the laser spots the local player's team can see, plus — when a
    /// ballistic weapon is out — the firing solution that drops a shell on the spot.
    ///
    /// Runs in LateUpdate (after movement, like TeamMarkers) and pushes into HudScreen;
    /// the HUD owns projection, pooling and edge clamping. Spots themselves are owned by
    /// SpotSystem; this is the read side only.
    /// </summary>
    public class SpotHud : MonoBehaviour
    {
        [Tooltip("Spots further than this are not drawn (they stay live for others).")]
        public float maxDrawDistance = 1200f;

        /// <summary>
        /// Only weapons that can throw this far (v²/g on flat ground) are treated as
        /// siege pieces — the ones that should announce a spot they cannot reach.
        /// Keeps the Mortar talkative and the short-range Grenade Launcher quiet
        /// without hard-coding a weapon id.
        /// </summary>
        const float SiegeRangeMetres = 150f;

        readonly List<HudScreen.SpotCueInfo> _frame = new List<HudScreen.SpotCueInfo>(8);

        /// <summary>
        /// THE VIEWER. <c>LocalPlayerContext</c>, never <c>RegistryOf&lt;PlayerAvatar&gt;</c> —
        /// that registry holds EVERY avatar this process knows about, and in a session that means
        /// remote proxies and offline bots as well as the player at the keyboard, in registration
        /// order. <c>Items[0]</c> was therefore "whichever avatar spawned first", which on a
        /// client is routinely somebody else: the team filter below then hid this player's own
        /// spots and showed the enemy's, and every mortar solution was computed from a stranger's
        /// muzzle and inherited velocity.
        ///
        /// <para>The binding is the ownership-aware one — <c>NetworkPlayerOwnership</c> sets it
        /// only for <c>IsOwner &amp;&amp; IsClient</c>, <c>RespawnManager</c> sets it offline —
        /// and <c>LocalPlayerContext</c>'s own contract states the rule this file was breaking:
        /// "Runtime systems must not infer the local player from a registry."
        /// <c>TeamMarkers</c>, <c>ProgressionHooks</c>, <c>AccoladeTracker</c> and
        /// <c>SettingsScreen</c> all already ask this way. It is NOT the last unmigrated reader:
        /// <c>PingSystem</c>, <c>SkiTrailController</c>, <c>GhostRecorder</c>,
        /// <c>SupplyDropEvent</c> and <c>MeteorShowerEvent</c> still take <c>Items[0]</c>, and
        /// each is the same defect wearing a different cue. They are reported, not fixed here —
        /// this lane owns the HUD's spot read.</para>
        /// </summary>
        public static PlayerAvatar ResolveViewerAvatar() => LocalPlayerContext.Avatar;

        /// <summary>
        /// Whether one spot belongs on the viewer's HUD. Pure, so the two rules that matter —
        /// team-only, and a draw distance that never affects the spot's LIFETIME — are provable
        /// without a HUD, a camera or a session.
        /// </summary>
        public static bool SpotIsVisibleTo(
            Team spotTeam, Team viewerTeam, float distance, float maxDrawDistance) =>
            spotTeam == viewerTeam && distance <= maxDrawDistance;

        void LateUpdate()
        {
            var hud = UIRouter.Instance != null ? UIRouter.Instance.Hud : null;
            if (hud == null) return;

            _frame.Clear();
            PlayerAvatar avatar = ResolveViewerAvatar();
            if (avatar == null)
            {
                hud.SetSpotCues(_frame);
                hud.SetMortarCue(default);
                return;
            }

            Vector3 eye = avatar.cameraRig != null
                ? avatar.cameraRig.position : avatar.transform.position;

            SpotMarker nearest = null;
            float nearestDist = float.MaxValue;

            var spots = RegistryOf<SpotMarker>.Items;
            for (int i = 0; i < spots.Count; i++)
            {
                var spot = spots[i];
                if (spot == null) continue;

                float dist = Vector3.Distance(eye, spot.transform.position);
                // Team-only, never shown to the enemy; distant spots stay live for others.
                if (!SpotIsVisibleTo(spot.team, avatar.team, dist, maxDrawDistance)) continue;

                _frame.Add(new HudScreen.SpotCueInfo
                {
                    worldPos = spot.transform.position,
                    remaining01 = spot.Remaining01,
                    held = spot.Held,
                    distance = dist,
                });

                if (dist < nearestDist) { nearestDist = dist; nearest = spot; }
            }

            hud.SetSpotCues(_frame);
            hud.SetMortarCue(SolveCue(avatar, nearest));
        }

        /// <summary>
        /// Firing solution for the equipped weapon against the nearest friendly spot.
        /// Solved from the real muzzle with the real inherited velocity, so the cue
        /// tracks while the player is moving instead of only being true standing still.
        /// </summary>
        HudScreen.MortarCueInfo SolveCue(PlayerAvatar avatar, SpotMarker spot)
        {
            if (spot == null || avatar.InVehicle) return default;

            var weapons = avatar.weapons;
            if (weapons == null) return default;

            var def = weapons.Current as ProjectileWeaponDef;
            if (def == null || def.homing || def.projectileGravity <= 0f) return default;

            Transform muzzle = weapons.muzzle != null ? weapons.muzzle : avatar.transform;
            Vector3 origin = muzzle.position;
            Vector3 target = spot.transform.position;
            Vector3 inherited = avatar.motor != null
                ? avatar.motor.Velocity * def.inheritFactor : Vector3.zero;

            float range = Vector3.Distance(origin, target);
            float maxRange = def.muzzleSpeed * def.muzzleSpeed / def.projectileGravity;
            bool siege = maxRange >= SiegeRangeMetres;

            if (!MathsUtil.BallisticAimDirection(origin, target, inherited,
                    def.muzzleSpeed, def.projectileGravity,
                    out Vector3 dir, out _, out float pitchRad))
            {
                // A short-range launcher is out of range almost everywhere; only siege
                // weapons are worth an on-screen complaint.
                return siege
                    ? new HudScreen.MortarCueInfo
                    {
                        active = true, solvable = false, rangeMetres = range,
                    }
                    : default;
            }

            // Park the cue a fixed distance down the solved launch ray. It only has to
            // be a direction to point the crosshair at, and a fixed offset keeps the
            // marker a stable size instead of swimming with target distance.
            return new HudScreen.MortarCueInfo
            {
                active = true,
                solvable = true,
                aimWorldPos = origin + dir * 40f,
                pitchDegrees = pitchRad * Mathf.Rad2Deg,
                rangeMetres = range,
            };
        }

        void OnDisable()
        {
            var hud = UIRouter.Instance != null ? UIRouter.Instance.Hud : null;
            if (hud == null) return;
            hud.SetSpotCues(null);
            hud.SetMortarCue(default);
        }
    }
}
