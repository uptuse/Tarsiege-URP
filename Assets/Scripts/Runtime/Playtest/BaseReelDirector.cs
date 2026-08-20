using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Owner-review reel recorder for the base complex. Two modes, chosen by
    /// the FIRST LINE of the marker file Tools/playtest/BASE_REEL_ENABLE:
    ///
    ///   tour   — flies a smooth Catmull-Rom camera path through the complex.
    ///            Waypoints come from Tools/playtest/basereel-path.json
    ///            (COMPLEX-LOCAL positions + look targets + per-leg seconds),
    ///            transformed by the placed ForgeComplex_C instance, so the
    ///            authored path survives any re-placement of the base.
    ///   chase  — follows the local player avatar (glue runs driven over
    ///            PlayBridge) from a shoulder offset.
    ///
    /// Records EVERY frame at captureFramerate 30 to Artifacts/basereel/
    /// until TotalFrames, then stops. Marker-armed, offline-only, sandbox-only,
    /// never batch — same discipline as FxShowcaseDirector (read it). UI and
    /// foreign cameras are suppressed every frame.
    /// </summary>
    [DefaultExecutionOrder(600)]
    public sealed class BaseReelDirector : MonoBehaviour
    {
        const string MarkerPath = "Tools/playtest/BASE_REEL_ENABLE";
        const string PathJson = "Tools/playtest/basereel-path.json";
        const string OutDir = "Artifacts/basereel";
        const int CaptureFps = 30;

        [System.Serializable]
        class TourLeg
        {
            public float[] pos;    // complex-local camera position (x,y,z)
            public float[] look;   // complex-local look target
            public float seconds = 3f;
        }

        [System.Serializable]
        class TourPath
        {
            public TourLeg[] legs;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install()
        {
            if (Application.isBatchMode) return;
            if (!File.Exists(MarkerPath)) return;
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            if (!scene.name.Contains("TarsiegeSandbox")) return;
            if (Networking.LaunchConfigProvider.Current.Role != Networking.LaunchRole.None)
                return;

            var go = new GameObject("__BaseReelDirector");
            DontDestroyOnLoad(go);
            go.AddComponent<BaseReelDirector>();
        }

        Camera _cam;
        Transform _complex;
        Transform _chaseTarget;
        bool _chaseMode;
        int _frame;
        int _totalFrames;
        bool _recording;
        RenderTexture _rt;
        Texture2D _tex;

        // Tour interpolation state.
        Vector3[] _positions;
        Vector3[] _lookTargets;
        float[] _legEnds;      // cumulative seconds
        float _tourSeconds;
        float _clock;

        void Start()
        {
            Directory.CreateDirectory(OutDir);
            string mode = File.ReadAllText(MarkerPath).Trim().ToLowerInvariant();
            _chaseMode = mode.StartsWith("chase");

            var complexGo = GameObject.Find("Forge Complex C")
                ?? GameObject.Find("ForgeComplex_C")
                ?? GameObject.Find("ForgeComplex_C(Clone)");
            if (complexGo == null)
            {
                Debug.LogError("[BaseReel] ForgeComplex_C not found in scene; aborting.");
                enabled = false;
                return;
            }
            _complex = complexGo.transform;

            var camGo = new GameObject("__BaseReel_Cam");
            _cam = camGo.AddComponent<Camera>();
            // This camera is rendered explicitly into _rt below. Leaving it enabled
            // also submits it to the Game view at depth 100, where its default origin
            // can overwrite the player's view with an apparent below-terrain frame.
            _cam.enabled = false;
            _cam.depth = 100f;
            _cam.fieldOfView = 68f;
            _cam.nearClipPlane = 0.1f;
            _cam.farClipPlane = 4000f;
            camGo.AddComponent<AudioListener>();
            // Explicit render target: ScreenCapture.CaptureScreenshot dumps the
            // OS swapchain, and an UNFOCUSED editor never repaints it — the
            // first chase reel was 2700 identical copies of a stale backbuffer.
            // Rendering the reel camera into an RT by hand does not depend on
            // the window at all (FlythroughRecorder's pattern).
            _rt = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGB32);
            _tex = new Texture2D(1280, 720, TextureFormat.RGB24, false);

            if (_chaseMode)
            {
                // The avatar spawns AFTER scene load (menu/spawn flow), so don't
                // abort — LateUpdate polls until it exists and recording starts
                // from that frame.
                _totalFrames = 2700;   // 90 s of glue runs — six features + resets
            }
            else
            {
                if (!LoadTourPath())
                {
                    enabled = false;
                    return;
                }
                _totalFrames = Mathf.CeilToInt(_tourSeconds * CaptureFps) + 30;
            }

            Time.captureFramerate = CaptureFps;
            _recording = true;
            Debug.Log("[BaseReel] recording " + _totalFrames + " frames (" +
                      (_chaseMode ? "chase" : "tour") + ") to " + OutDir);
        }

        bool LoadTourPath()
        {
            if (!File.Exists(PathJson))
            {
                Debug.LogError("[BaseReel] tour path missing: " + PathJson);
                return false;
            }
            var path = JsonUtility.FromJson<TourPath>(File.ReadAllText(PathJson));
            if (path?.legs == null || path.legs.Length < 2)
            {
                Debug.LogError("[BaseReel] tour path needs >= 2 legs");
                return false;
            }
            int n = path.legs.Length;
            _positions = new Vector3[n];
            _lookTargets = new Vector3[n];
            _legEnds = new float[n];
            float t = 0f;
            for (int i = 0; i < n; i++)
            {
                TourLeg leg = path.legs[i];
                _positions[i] = _complex.TransformPoint(
                    new Vector3(leg.pos[0], leg.pos[1], leg.pos[2]));
                _lookTargets[i] = _complex.TransformPoint(
                    new Vector3(leg.look[0], leg.look[1], leg.look[2]));
                t += Mathf.Max(0.5f, leg.seconds);
                _legEnds[i] = t;
            }
            _tourSeconds = t;
            return true;
        }

        /// <summary>Catmull-Rom over the waypoint list at global tour time.</summary>
        Vector3 SamplePath(Vector3[] points, float clock)
        {
            int n = points.Length;
            // Which leg are we in, and how far through it?
            int leg = 0;
            while (leg < n - 1 && clock > _legEnds[leg]) leg++;
            float legStart = leg == 0 ? 0f : _legEnds[leg - 1];
            float u = Mathf.InverseLerp(legStart, _legEnds[leg], clock);

            Vector3 p0 = points[Mathf.Max(0, leg - 1)];
            Vector3 p1 = points[leg];
            Vector3 p2 = points[Mathf.Min(n - 1, leg + 1)];
            Vector3 p3 = points[Mathf.Min(n - 1, leg + 2)];
            float u2 = u * u, u3 = u2 * u;
            return 0.5f * ((2f * p1) + (-p0 + p2) * u +
                (2f * p0 - 5f * p1 + 4f * p2 - p3) * u2 +
                (-p0 + 3f * p1 - 3f * p2 + p3) * u3);
        }

        void SuppressOverlays()
        {
            foreach (var canvas in FindObjectsByType<Canvas>(FindObjectsInactive.Include,
                         FindObjectsSortMode.None))
                canvas.enabled = false;
            foreach (var doc in FindObjectsByType<UnityEngine.UIElements.UIDocument>(
                         FindObjectsInactive.Include, FindObjectsSortMode.None))
                doc.gameObject.SetActive(false);
            foreach (var mb in FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None))
                if (mb != null && (mb.GetType().Name.Contains("PoseStudio")
                                   || mb.GetType().Name.Contains("FrameBudgetMonitor")))
                    mb.enabled = false;
            foreach (var other in Camera.allCameras)
                if (other != null && _cam != null && other != _cam)
                    other.gameObject.SetActive(false);
        }

        void LateUpdate()
        {
            if (!_recording) return;
            if (_chaseMode && _chaseTarget == null)
            {
                // The LOCAL player only — FindFirstObjectByType grabbed a BOT
                // standing at Alpha base (bots are PlayerAvatars too) and the
                // first chase reel filmed it idling. The local avatar is the one
                // with an enabled input relay.
                foreach (var avatar in FindObjectsByType<PlayerAvatar>(FindObjectsSortMode.None))
                {
                    var relay = avatar.GetComponentInChildren<PlayerInputRelay>(true);
                    if (relay != null && relay.isActiveAndEnabled)
                    {
                        _chaseTarget = avatar.transform;
                        Debug.Log("[BaseReel] chase target acquired: " + avatar.name);
                        break;
                    }
                }
                if (_chaseTarget == null) return;   // not spawned yet — hold recording
            }
            // Hold until the run actually reaches the site: the first reel spent
            // 400 frames on the avatar idling at its spawn base while the
            // harness was still being armed.
            if (_chaseMode && _frame == 0 &&
                Vector3.Distance(_chaseTarget.position, _complex.position) > 400f)
                return;
            SuppressOverlays();

            if (_chaseMode && _chaseTarget != null)
            {
                Vector3 vel = Vector3.zero;
                var motor = _chaseTarget.GetComponent<PlayerMotor>();
                if (motor != null) vel = motor.Velocity;
                Vector3 back = vel.sqrMagnitude > 4f
                    ? -vel.normalized : -_chaseTarget.forward;
                // 6 m back / 2.2 m up (was 9/3.5): at 9 m the rider was a dot —
                // the first reels were unreadable inside 12-18 m rooms.
                Vector3 wanted = _chaseTarget.position + back * 6f + Vector3.up * 2.2f;
                _cam.transform.position = Vector3.Lerp(
                    _cam.transform.position, wanted, 0.12f);
                _cam.transform.rotation = Quaternion.Slerp(_cam.transform.rotation,
                    Quaternion.LookRotation(
                        (_chaseTarget.position + Vector3.up * 1.2f -
                         _cam.transform.position).normalized, Vector3.up), 0.15f);
            }
            else if (!_chaseMode)
            {
                _clock += 1f / CaptureFps;
                float clock = Mathf.Min(_clock, _tourSeconds - 0.001f);
                _cam.transform.position = SamplePath(_positions, clock);
                Vector3 look = SamplePath(_lookTargets, clock);
                _cam.transform.rotation = Quaternion.LookRotation(
                    (look - _cam.transform.position).normalized, Vector3.up);
            }

            RenderTexture prev = RenderTexture.active;
            _cam.targetTexture = _rt;
            _cam.Render();
            RenderTexture.active = _rt;
            _tex.ReadPixels(new Rect(0, 0, _rt.width, _rt.height), 0, 0);
            _cam.targetTexture = null;
            RenderTexture.active = prev;
            File.WriteAllBytes(
                Path.Combine(OutDir, "f_" + _frame.ToString("00000") + ".png"),
                _tex.EncodeToPNG());
            _frame++;
            if (_frame >= _totalFrames)
            {
                _recording = false;
                Time.captureFramerate = 0;
                Debug.Log("[BaseReel] DONE — " + _frame + " frames");
            }
        }
    }
}
