using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Tarsiege
{
    /// <summary>
    /// Two HDRP-safe orthographic top-down cameras built at Awake: a 256 px follow
    /// cam (tracks player XZ + yaw, pushed to the HUD via HudScreen.SetMinimapTexture)
    /// and a 1024 px fixed overview cam rendered only while the command map is open.
    /// Both render a cheap culling mask (terrain/base/vehicle/deployable) with no
    /// volumetrics-dependent layers.
    /// </summary>
    public class MinimapSystem : MonoBehaviour
    {
        public static MinimapSystem Instance { get; private set; }

        public float followOrthoSize = 150f;
        public float overviewOrthoSize = 2100f;
        public Vector3 overviewCenter = Vector3.zero; // forge-wired map centre (XZ used)

        public RenderTexture FollowTexture { get; private set; }
        public RenderTexture OverviewTexture { get; private set; }

        /// <summary>World-units half-extent currently shown by the follow map.</summary>
        public float FollowExtent => followOrthoSize;

        Camera _followCam;
        Camera _overviewCam;
        bool _pushedToHud;

        void Awake()
        {
            Instance = this;
            if (overviewCenter == Vector3.zero && Terrain.activeTerrain != null)
            {
                var terrain = Terrain.activeTerrain;
                overviewCenter = terrain.transform.position + terrain.terrainData.size * 0.5f;
            }
            FollowTexture = new RenderTexture(256, 256, 16) { name = "RT_Minimap" };
            OverviewTexture = new RenderTexture(1024, 1024, 16) { name = "RT_CommandMap" };
            _followCam = BuildCamera("MinimapCam", FollowTexture, followOrthoSize, true);
            _overviewCam = BuildCamera("CommandMapCam", OverviewTexture, overviewOrthoSize, false);
            _overviewCam.transform.SetPositionAndRotation(
                new Vector3(overviewCenter.x, 900f, overviewCenter.z),
                Quaternion.Euler(90f, 0f, 0f)); // north-up
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (FollowTexture != null) FollowTexture.Release();
            if (OverviewTexture != null) OverviewTexture.Release();
        }

        Camera BuildCamera(string name, RenderTexture rt, float size, bool enabled)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var cam = go.AddComponent<Camera>();
            cam.orthographic = true;
            cam.orthographicSize = size;
            cam.nearClipPlane = 1f;
            cam.farClipPlane = 1500f;
            cam.targetTexture = rt;
            cam.cullingMask = (1 << 0) | (1 << GameLayers.Terrain) | (1 << GameLayers.BaseObject) |
                              (1 << GameLayers.Vehicle) | (1 << GameLayers.Deployable);
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.03f, 0.05f, 0.07f, 1f);
            cam.enabled = enabled;

            // URP: clear colour comes from the Camera itself (set above). The map render
            // opts out of post and volumes so the HUD texture stays flat and cheap.
            var urp = go.AddComponent<UniversalAdditionalCameraData>();
            urp.renderPostProcessing = false;
            urp.renderShadows = false;
            urp.requiresColorTexture = false;
            urp.requiresDepthTexture = false;
            urp.volumeLayerMask = 0;
            return cam;
        }

        /// <summary>Command map open/close: the 1024 overview renders only while open.</summary>
        public void SetOverviewActive(bool active)
        {
            if (_overviewCam != null) _overviewCam.enabled = active;
        }

        /// <summary>Overview world→map: returns 0..1 UV across the overview texture.</summary>
        public Vector2 WorldToOverviewUv(Vector3 world)
        {
            float half = overviewOrthoSize;
            return new Vector2(
                Mathf.Clamp01((world.x - overviewCenter.x + half) / (2f * half)),
                Mathf.Clamp01((world.z - overviewCenter.z + half) / (2f * half)));
        }

        void LateUpdate()
        {
            var hud = UIRouter.Instance != null ? UIRouter.Instance.Hud : null;
            if (!_pushedToHud && hud != null)
            {
                hud.SetMinimapTexture(FollowTexture);
                _pushedToHud = true;
            }

            var avatar = RegistryOf<PlayerAvatar>.Items.Count > 0
                ? RegistryOf<PlayerAvatar>.Items[0] : null;
            if (avatar == null || _followCam == null) return;

            Transform anchor = avatar.transform;
            float yaw = anchor.eulerAngles.y;
            _followCam.transform.SetPositionAndRotation(
                anchor.position + Vector3.up * 400f,
                Quaternion.Euler(90f, yaw, 0f)); // player-up map rotates with view
            hud?.SetMinimapView(anchor.position, yaw, followOrthoSize);
        }
    }
}
