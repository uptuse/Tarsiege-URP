using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>Persisted best ski-course run: 10 Hz (pos, yaw) samples + time.</summary>
    [Serializable]
    public class GhostRun
    {
        public float time;
        public float sampleInterval = 0.1f;
        public List<float> px = new List<float>();
        public List<float> py = new List<float>();
        public List<float> pz = new List<float>();
        public List<float> yaw = new List<float>();

        public int Count => px.Count;

        public void Add(Vector3 p, float y)
        {
            px.Add(p.x); py.Add(p.y); pz.Add(p.z); yaw.Add(y);
        }

        public Vector3 PosAt(int i) => new Vector3(px[i], py[i], pz[i]);
    }

    /// <summary>
    /// Records the player at 10 Hz while the practice course runs; on a new best
    /// time saves the run as ghost_course.json and awards PB XP. On the next course
    /// start the saved best replays as a translucent ghost capsule + trail
    /// (M_Ghost material, forge-wired; falls back to a runtime transparent unlit).
    /// </summary>
    public class GhostRecorder : MonoBehaviour
    {
        [Tooltip("Forge-wired translucent ghost material (MaterialForge 'M_Ghost').")]
        public Material ghostMaterial;

        /// <summary>Test hook: when set, load/save use this absolute path instead.</summary>
        internal static string OverridePath;

        /// <summary>
        /// Domain reload is disabled. <see cref="OverridePath"/> left set would write a
        /// real session's ghost run into a test file, and <c>_course</c> caches a
        /// <see cref="PracticeCourse"/> from the previous session's scene — a destroyed
        /// object that <c>FindCourse</c>'s <c>== null</c> check does catch, but only after
        /// it has already been handed out once per call site.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            OverridePath = null;
            _course = null;
        }

        static string FilePath => string.IsNullOrEmpty(OverridePath)
            ? Path.Combine(Application.persistentDataPath, "ghost_course.json")
            : OverridePath;

        const float SampleInterval = 0.1f;

        GhostRun _best;
        bool _bestLoaded;

        GhostRun _recording;
        float _recordClock;
        float _runStartTime;
        bool _running;

        GameObject _ghost;
        float _ghostStartTime;

        void OnEnable()
        {
            PracticeCourse.CourseStarted += OnCourseStarted;
            PracticeCourse.CourseFinished += OnCourseFinished;
        }

        void OnDisable()
        {
            PracticeCourse.CourseStarted -= OnCourseStarted;
            PracticeCourse.CourseFinished -= OnCourseFinished;
            StopRun();
        }

        void OnCourseStarted()
        {
            _recording = new GhostRun { sampleInterval = SampleInterval };
            _recordClock = 0f;
            _runStartTime = Time.time;
            _running = true;

            var best = Best();
            if (best != null && best.Count > 1)
                SpawnGhost();
        }

        void OnCourseFinished(float elapsed)
        {
            if (_running && _recording != null && _recording.Count > 1)
            {
                var best = Best();
                if (best == null || best.Count < 2 || elapsed < best.time)
                {
                    _recording.time = elapsed;
                    SaveBest(_recording);
                    var profile = ProfileStore.Current;
                    profile.bestCourseTime = elapsed;
                    ProfileStore.Save(profile);
                    GameEvents.Notify($"COURSE PB — {elapsed:0.00}s ghost saved");
                    ProgressionHooks.Award(100, "Ski course PB");
                }
            }
            StopRun();
        }

        void StopRun()
        {
            _running = false;
            _recording = null;
            DespawnGhost();
        }

        void Update()
        {
            if (_running)
            {
                RecordTick();
                ReplayTick();

                // Course reset (wrong order / time limit) leaves Running false with no
                // finish event; detect and clean up.
                var course = FindCourse();
                if (course != null && !course.Running)
                    StopRun();
            }
        }

        static PracticeCourse _course;

        static PracticeCourse FindCourse()
        {
            if (_course == null) _course = FindAnyObjectByType<PracticeCourse>();
            return _course;
        }

        void RecordTick()
        {
            var avatar = LocalPlayerContext.Avatar;
            if (avatar == null || _recording == null) return;

            _recordClock += Time.deltaTime;
            while (_recordClock >= SampleInterval)
            {
                _recordClock -= SampleInterval;
                _recording.Add(avatar.transform.position, avatar.transform.eulerAngles.y);
            }
        }

        // ------------------------------------------------------------------- replay

        void SpawnGhost()
        {
            DespawnGhost();
            var best = Best();
            if (best == null || best.Count < 2) return;

            _ghost = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            _ghost.name = "CourseGhost";
            foreach (var c in _ghost.GetComponents<Collider>()) Destroy(c);

            var renderer = _ghost.GetComponent<Renderer>();
            renderer.sharedMaterial = ghostMaterial != null ? ghostMaterial : FallbackMaterial();
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            var trail = _ghost.AddComponent<TrailRenderer>();
            trail.time = 0.6f;
            trail.startWidth = 0.35f;
            trail.endWidth = 0.02f;
            trail.sharedMaterial = renderer.sharedMaterial;

            _ghost.transform.position = best.PosAt(0);
            _ghostStartTime = Time.time;
        }

        void ReplayTick()
        {
            if (_ghost == null) return;
            var best = Best();
            if (best == null || best.Count < 2) return;

            float t = (Time.time - _ghostStartTime) / best.sampleInterval;
            int i = Mathf.FloorToInt(t);
            if (i >= best.Count - 1)
            {
                DespawnGhost();
                return;
            }
            float frac = t - i;
            Vector3 pos = Vector3.Lerp(best.PosAt(i), best.PosAt(i + 1), frac);
            float yaw = Mathf.LerpAngle(best.yaw[i], best.yaw[i + 1], frac);
            _ghost.transform.SetPositionAndRotation(pos, Quaternion.Euler(0f, yaw, 0f));
        }

        void DespawnGhost()
        {
            if (_ghost != null)
            {
                Destroy(_ghost);
                _ghost = null;
            }
        }

        /// <summary>
        /// The procedural translucent-cyan ghost material, or null when this process has no
        /// shaders to build it from (dedicated server / <c>-nographics</c>). Same defect
        /// class as <c>MeteorShowerEvent.StreakMaterial</c> (rehearsal R3): both shader names
        /// resolve to null in a server build and <c>new Material(null)</c> throws. A null
        /// <c>sharedMaterial</c> at the call site is legal and renders nothing.
        /// </summary>
        static Material FallbackMaterial()
        {
            Shader shader = UrpShaders.FindUnlitOrNull();
            if (shader == null) return null;
            var mat = new Material(shader) { name = "M_Ghost_Fallback" };
            var cyan = new Color(0.3f, 0.9f, 1f, 0.35f);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", cyan);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", cyan);
            // HDRP/Unlit transparent surface type.
            if (mat.HasProperty("_Surface"))
            {
                mat.SetFloat("_Surface", 1f);
                mat.SetFloat("_Blend", 0f);
                mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            }
            return mat;
        }

        // ---------------------------------------------------------------- best I/O

        GhostRun Best()
        {
            if (!_bestLoaded)
            {
                _best = LoadBest();
                _bestLoaded = true;
            }
            return _best;
        }

        internal static GhostRun LoadBest()
        {
            try
            {
                if (File.Exists(FilePath))
                    return JsonUtility.FromJson<GhostRun>(File.ReadAllText(FilePath));
            }
            catch (Exception e)
            {
                Debug.LogWarning("[GhostRecorder] Load failed: " + e.Message);
            }
            return null;
        }

        void SaveBest(GhostRun run)
        {
            _best = run;
            _bestLoaded = true;
            try
            {
                File.WriteAllText(FilePath, JsonUtility.ToJson(run));
            }
            catch (Exception e)
            {
                Debug.LogWarning("[GhostRecorder] Save failed: " + e.Message);
            }
        }
    }
}
