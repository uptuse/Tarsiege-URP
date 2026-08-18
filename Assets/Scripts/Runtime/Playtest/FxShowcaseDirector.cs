using System.Collections;
using System.IO;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Owner-review harness: fires REAL projectiles (Spinfusor discs flat,
    /// Mortar rounds on ballistic arcs) from a fixed bot rig at the open valley
    /// floor and records the resulting in-game impacts as a 30 fps frame
    /// sequence for the FX review reels. This replaces the edit-mode FxGauntlet
    /// captures as the owner's judgment view ("I need to see it rigged in game
    /// from a bot") — the gauntlet remains the deterministic regression rig.
    ///
    /// Armed ONLY by the marker file Tools/playtest/FX_SHOWCASE_ENABLE (same
    /// pattern as PlayBridge's ENABLE marker): normal play, soaks and tests
    /// never see it. Offline-only (never under a bound session), sandbox-only,
    /// never in batch mode. Self-installing, code-only — no scene or forge
    /// contact, disposable by design.
    ///
    /// Output: Artifacts/fxshowcase/f_0000.png ... (~20 s at captureFramerate
    /// 30). Assemble with: ffmpeg -framerate 30 -i f_%04d.png out.mp4.
    /// </summary>
    [DefaultExecutionOrder(600)]
    public sealed class FxShowcaseDirector : MonoBehaviour
    {
        const string MarkerPath = "Tools/playtest/FX_SHOWCASE_ENABLE";
        const string OutDir = "Artifacts/fxshowcase";
        const int CaptureFps = 30;
        const int TotalFrames = 660;           // ~22 s
        const float ShotInterval = 2.6f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install()
        {
            if (Application.isBatchMode) return;
            if (!File.Exists(MarkerPath)) return;
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            if (!scene.name.Contains("TarsiegeSandbox")) return;
            if (Networking.LaunchConfigProvider.Current.Role != Networking.LaunchRole.None)
                return;

            var go = new GameObject("__FxShowcaseDirector");
            DontDestroyOnLoad(go);
            go.AddComponent<FxShowcaseDirector>();
            Debug.Log("[FxShowcase] armed — recording " + TotalFrames + " frames to " + OutDir);
        }

        Camera _cam;
        Transform _muzzle;
        Vector3 _target;
        ProjectileWeaponDef _disc;
        ProjectileWeaponDef _mortar;
        int _frame;
        bool _recording;

        void Start()
        {
            Directory.CreateDirectory(OutDir);

            // Impact zone: the open valley floor the FxGauntlet uses.
            _target = new Vector3(1250f, 0f, 1350f);
            var terrain = Terrain.activeTerrain;
            if (terrain != null)
                _target.y = terrain.SampleHeight(_target) + terrain.GetPosition().y;

            SuppressOverlays();

            // Own camera outranks the player rig for the showcase session.
            // Deactivate every existing camera GameObject (kills the Cinemachine
            // brain and their AudioListeners with it) without referencing the
            // Cinemachine assembly — Tarsiege.Runtime does not depend on it.
            foreach (var other in Camera.allCameras)
                if (other != null) other.gameObject.SetActive(false);

            var camGo = new GameObject("__FxShowcase_Cam");
            _cam = camGo.AddComponent<Camera>();
            _cam.depth = 100f;
            _cam.fieldOfView = 65f;
            _cam.nearClipPlane = 0.1f;
            _cam.farClipPlane = 4000f;
            // Gameplay-height vantage: 24 m back, 3 m up, looking at the zone.
            _cam.transform.position = _target + new Vector3(0f, 3f, -24f);
            _cam.transform.rotation = Quaternion.LookRotation(
                (_target + Vector3.up * 2f - _cam.transform.position).normalized, Vector3.up);
            camGo.AddComponent<AudioListener>();

            // The "bot": a fixed muzzle rig at the camera's right shoulder.
            var rig = new GameObject("__FxShowcase_BotRig");
            rig.transform.position = _cam.transform.position + new Vector3(3.5f, 0.5f, 2f);
            _muzzle = rig.transform;

            _disc = Resources.Load<ProjectileWeaponDef>("Data/Weapons/Spinfusor");
            _mortar = Resources.Load<ProjectileWeaponDef>("Data/Weapons/Mortar");
            if (_disc == null || _mortar == null)
            {
                Debug.LogError("[FxShowcase] weapon defs missing (Spinfusor/Mortar); aborting.");
                enabled = false;
                return;
            }

            Time.captureFramerate = CaptureFps;   // fixed-step frames for clean video
            _recording = true;
            StartCoroutine(FireLoop());
        }

        IEnumerator FireLoop()
        {
            yield return new WaitForSeconds(1.5f);
            bool disc = true;
            while (_recording)
            {
                // Vary the impact point so silhouettes and decals accumulate
                // across the reel like a real fight.
                Vector3 jitter = new Vector3(
                    Random.Range(-6f, 6f), 0f, Random.Range(-4f, 6f));
                Fire(disc ? _disc : _mortar, _target + jitter, arc: !disc);
                disc = !disc;
                yield return new WaitForSeconds(ShotInterval);
            }
        }

        void Fire(ProjectileWeaponDef def, Vector3 impact, bool arc)
        {
            var prefab = Resources.Load<GameObject>(
                "Prefabs/Projectiles/" + def.projectilePrefabName);
            if (prefab == null)
            {
                Debug.LogWarning("[FxShowcase] projectile prefab missing for " + def.name);
                return;
            }

            Vector3 origin = _muzzle.position;
            Vector3 dir;
            if (arc && def.projectileGravity > 0.01f)
            {
                // Solve the low ballistic arc for the mortar's muzzle speed.
                Vector3 flat = impact - origin;
                float y = flat.y;
                flat.y = 0f;
                float x = flat.magnitude;
                float v = def.muzzleSpeed;
                float g = def.projectileGravity;
                float v2 = v * v;
                float disc2 = v2 * v2 - g * (g * x * x + 2f * y * v2);
                float angle = disc2 > 0f
                    ? Mathf.Atan((v2 - Mathf.Sqrt(disc2)) / (g * x))
                    : 40f * Mathf.Deg2Rad;   // out of range: lob at 40°
                dir = (flat.normalized * Mathf.Cos(angle) + Vector3.up * Mathf.Sin(angle))
                    .normalized;
            }
            else
            {
                dir = (impact - origin).normalized;
            }

            var go = Instantiate(prefab, origin, Quaternion.LookRotation(dir));
            var projectile = go.GetComponent<Projectile>();
            if (projectile == null)
            {
                Debug.LogWarning("[FxShowcase] no Projectile on " + prefab.name);
                Destroy(go);
                return;
            }
            var ctx = new FireContext
            {
                origin = origin,
                direction = dir,
                shooterVelocity = Vector3.zero,
                team = Team.Alpha,
                owner = _muzzle.gameObject,
            };
            projectile.Launch(def, ctx, dir * def.muzzleSpeed);
        }

        /// <summary>
        /// Clean-plate view, enforced EVERY frame: the main menu (a UI Toolkit
        /// UIDocument) and other overlays spawn after Start, so a one-shot
        /// sweep missed them. Projectiles need no match, so nuking all UI is
        /// safe for the showcase session.
        /// </summary>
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
            SuppressOverlays();
            ScreenCapture.CaptureScreenshot(
                Path.Combine(OutDir, "f_" + _frame.ToString("0000") + ".png"));
            _frame++;
            if (_frame >= TotalFrames)
            {
                _recording = false;
                Time.captureFramerate = 0;
                Debug.Log("[FxShowcase] DONE — " + _frame + " frames at " + OutDir);
            }
        }
    }
}
