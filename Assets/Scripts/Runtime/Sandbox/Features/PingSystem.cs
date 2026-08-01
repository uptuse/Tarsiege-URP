using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Tarsiege
{
    /// <summary>
    /// Contextual pings (Q / middle mouse): raycast from the camera rig — a hostile
    /// TargetableEntity becomes a red 4 s enemy ping that follows the target (with an
    /// emissive highlight + feed line); anything else a yellow 8 s location ping.
    /// Max 3 live pings (oldest replaced), 0.5 s cooldown. Markers are exposed via
    /// RegistryOf&lt;PingMarker&gt; for compass/minimap/world labels. Core logic is
    /// Tick/Create-based so EditMode tests can drive it without Update.
    /// </summary>
    public class PingSystem : MonoBehaviour
    {
        public float range = 500f;
        public float cooldown = 0.5f;
        public int maxActive = 3;
        public float enemyPingSeconds = 4f;
        public float locationPingSeconds = 8f;

        readonly List<PingMarker> _mine = new List<PingMarker>();
        float _cooldownLeft;

        public IReadOnlyList<PingMarker> ActivePings => _mine;

        void Update()
        {
            Tick(Time.deltaTime);

            if (PhotoMode.Active) return;
            if (UIRouter.Instance != null && UIRouter.Instance.AnyModalOpen) return;
            if (SettingsScreen.Instance != null && SettingsScreen.Instance.IsOpen) return;
            if (CommandMapScreen.Instance != null && CommandMapScreen.Instance.IsOpen) return;

            bool pressed =
                (Keyboard.current != null && Keyboard.current.qKey.wasPressedThisFrame) ||
                (Mouse.current != null && Mouse.current.middleButton.wasPressedThisFrame);
            if (pressed) TryPingFromView();
        }

        /// <summary>Advances cooldown + all owned markers; destroys expired ones.</summary>
        public void Tick(float dt)
        {
            _cooldownLeft = Mathf.Max(0f, _cooldownLeft - dt);
            for (int i = _mine.Count - 1; i >= 0; i--)
            {
                var marker = _mine[i];
                if (marker == null)
                {
                    _mine.RemoveAt(i);
                    continue;
                }
                marker.Tick(dt);
                bool followDied = marker.kind == PingKind.Enemy && marker.follow == null;
                if (marker.Expired || followDied)
                    RemoveMarker(i);
            }
        }

        void TryPingFromView()
        {
            var avatar = RegistryOf<PlayerAvatar>.Items.Count > 0
                ? RegistryOf<PlayerAvatar>.Items[0] : null;
            if (avatar == null || avatar.cameraRig == null) return;

            Vector3 origin = avatar.cameraRig.position;
            Vector3 dir = avatar.cameraRig.forward;

            if (Physics.Raycast(origin, dir, out RaycastHit hit, range,
                    GameLayers.SolidMask | GameLayers.DamageableMask,
                    QueryTriggerInteraction.Ignore))
            {
                var target = hit.collider.GetComponentInParent<TargetableEntity>();
                if (target != null && TeamUtil.IsHostile(Team.Alpha, target.team) && target.IsAlive)
                {
                    var health = target.GetComponent<Health>();
                    string name = health != null && !string.IsNullOrEmpty(health.displayName)
                        ? health.displayName : target.name;
                    var marker = CreateEnemyPing(target.transform, name.ToUpperInvariant());
                    if (marker != null)
                    {
                        TargetHighlighter.Flash(target.gameObject, enemyPingSeconds,
                            new Color(1f, 0.15f, 0.1f));
                        GameEvents.Notify("Enemy spotted — " + name);
                    }
                    return;
                }
                CreateLocationPing(hit.point);
            }
            else
            {
                CreateLocationPing(origin + dir * 300f);
            }
        }

        /// <summary>Red marker following the target; null while on cooldown.</summary>
        public PingMarker CreateEnemyPing(Transform target, string label) =>
            Create(PingKind.Enemy, target != null ? target.position : Vector3.zero,
                target, label, enemyPingSeconds);

        /// <summary>Yellow marker at a fixed point; null while on cooldown.</summary>
        public PingMarker CreateLocationPing(Vector3 point) =>
            Create(PingKind.Location, point, null, "PING", locationPingSeconds);

        PingMarker Create(PingKind kind, Vector3 pos, Transform follow, string label, float seconds)
        {
            if (_cooldownLeft > 0f) return null;
            _cooldownLeft = cooldown;

            while (_mine.Count >= maxActive)
                RemoveMarker(0); // oldest first

            var go = new GameObject("Ping_" + kind);
            go.transform.position = pos;
            var marker = go.AddComponent<PingMarker>();
            marker.kind = kind;
            marker.follow = follow;
            marker.label = label;
            marker.duration = seconds;

            // Explicit registration keeps EditMode tests (no OnEnable callbacks) honest;
            // Register is duplicate-safe for play mode.
            RegistryOf<PingMarker>.Register(marker);
            _mine.Add(marker);

            // HUD compass/minimap pip (HudScreen tracks Waypoints itself but not pings).
            var hud = UIRouter.Instance != null ? UIRouter.Instance.Hud : null;
            if (hud != null)
                marker.hudPipHandle = follow != null
                    ? hud.AddCompassPip(follow, marker.Color)
                    : hud.AddCompassPip(pos, marker.Color);
            return marker;
        }

        void RemoveMarker(int index)
        {
            var marker = _mine[index];
            _mine.RemoveAt(index);
            if (marker == null) return;
            if (marker.hudPipHandle >= 0)
                UIRouter.Instance?.Hud?.RemoveCompassPip(marker.hudPipHandle);
            RegistryOf<PingMarker>.Unregister(marker);
            if (Application.isPlaying) Destroy(marker.gameObject);
            else DestroyImmediate(marker.gameObject);
        }

        void OnDisable()
        {
            for (int i = _mine.Count - 1; i >= 0; i--)
                RemoveMarker(i);
        }
    }
}
