using System.Collections.Generic;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Tribes-style laser spotting: while a player holds the Targeting Laser on solid
    /// geometry, a team-owned SpotMarker stands at that point; teammates carrying a
    /// Mortar get a firing cue on it (HudScreen). The spot lingers after the laser
    /// leaves and then expires.
    ///
    /// This polls WeaponController.BeamPainting rather than being called from the weapon:
    /// Runtime/Weapons is simulation and Runtime/Sandbox is harness, so the dependency
    /// has to point this way. It also means a weapon definition — a ScriptableObject
    /// shared by every wielder — never has to hold per-player paint state, which is what
    /// made the old static BeamWeaponDef.PaintedPoint unusable (and unused).
    ///
    /// Tick/paint logic is Update-free so EditMode tests can drive it directly.
    /// </summary>
    public class SpotSystem : MonoBehaviour
    {
        [Tooltip("Seconds a spot survives after the laser leaves it.")]
        public float lingerSeconds = 12f;

        [Tooltip("Safety cap on simultaneous live spots (oldest released one is dropped).")]
        public int maxActive = 8;

        readonly List<SpotMarker> _markers = new List<SpotMarker>(8);

        public IReadOnlyList<SpotMarker> ActiveSpots => _markers;

        void Update() => Tick(Time.deltaTime);

        /// <summary>
        /// One frame: re-assert spots for every live painter, then age and reap.
        /// Public so EditMode tests can step it with a fixed dt.
        /// </summary>
        public void Tick(float dt)
        {
            PollPainters();

            for (int i = _markers.Count - 1; i >= 0; i--)
            {
                var marker = _markers[i];
                if (marker == null)
                {
                    _markers.RemoveAt(i);
                    continue;
                }
                marker.Tick(dt);
                if (marker.Expired) RemoveMarker(i);
            }
        }

        /// <summary>
        /// Every painter whose laser is currently on a surface refreshes (or creates)
        /// its own spot. Only the local avatar paints today; bots reach this the moment
        /// their controllers are registered, with no change here.
        /// </summary>
        void PollPainters()
        {
            var avatars = RegistryOf<PlayerAvatar>.Items;
            for (int i = 0; i < avatars.Count; i++)
            {
                var avatar = avatars[i];
                if (avatar == null) continue;

                var weapons = avatar.weapons;
                if (weapons == null || !weapons.BeamPainting) continue;

                Paint(avatar.team, avatar.gameObject, weapons.BeamPaintPoint);
            }
        }

        /// <summary>
        /// Refreshes this painter's spot, or opens one. One live spot per painter, so
        /// sweeping the laser moves the designation instead of littering the field.
        /// </summary>
        public SpotMarker Paint(Team team, GameObject painter, Vector3 point)
        {
            var existing = FindByPainter(painter);
            if (existing != null)
            {
                existing.team = team;
                existing.Refresh(point);
                UpdatePip(existing);
                return existing;
            }

            // Only released spots are evictable — a spot someone is actively lasing is
            // never dropped to make room.
            while (_markers.Count >= maxActive && DropOldestReleased()) { }
            if (_markers.Count >= maxActive) return null;

            var go = new GameObject("Spot_" + team);
            go.transform.position = point;
            var marker = go.AddComponent<SpotMarker>();
            marker.team = team;
            marker.painter = painter;
            marker.lingerSeconds = lingerSeconds;
            marker.label = "SPOT";
            marker.Refresh(point);

            // Explicit registration keeps EditMode tests (no OnEnable callbacks) honest;
            // Register is duplicate-safe for play mode.
            RegistryOf<SpotMarker>.Register(marker);
            _markers.Add(marker);

            var hud = UIRouter.Instance != null ? UIRouter.Instance.Hud : null;
            if (hud != null)
                marker.hudPipHandle = hud.AddCompassPip(point, SpotMarker.SpotColor);

            GameEvents.Notify("Target designated");
            return marker;
        }

        SpotMarker FindByPainter(GameObject painter)
        {
            for (int i = 0; i < _markers.Count; i++)
            {
                var m = _markers[i];
                if (m != null && m.painter == painter) return m;
            }
            return null;
        }

        bool DropOldestReleased()
        {
            int best = -1;
            float oldest = -1f;
            for (int i = 0; i < _markers.Count; i++)
            {
                var m = _markers[i];
                if (m == null || m.Held) continue;
                if (m.SinceReleased > oldest) { oldest = m.SinceReleased; best = i; }
            }
            if (best < 0) return false;
            RemoveMarker(best);
            return true;
        }

        /// <summary>A swept laser moves the spot, so the compass pip has to move with it.</summary>
        void UpdatePip(SpotMarker marker)
        {
            var hud = UIRouter.Instance != null ? UIRouter.Instance.Hud : null;
            if (hud == null) return;
            if (marker.hudPipHandle >= 0) hud.RemoveCompassPip(marker.hudPipHandle);
            marker.hudPipHandle = hud.AddCompassPip(marker.transform.position, SpotMarker.SpotColor);
        }

        void RemoveMarker(int index)
        {
            var marker = _markers[index];
            _markers.RemoveAt(index);
            if (marker == null) return;
            if (marker.hudPipHandle >= 0)
                UIRouter.Instance?.Hud?.RemoveCompassPip(marker.hudPipHandle);
            RegistryOf<SpotMarker>.Unregister(marker);
            if (Application.isPlaying) Destroy(marker.gameObject);
            else DestroyImmediate(marker.gameObject);
        }

        void OnDisable()
        {
            for (int i = _markers.Count - 1; i >= 0; i--) RemoveMarker(i);
        }
    }
}
