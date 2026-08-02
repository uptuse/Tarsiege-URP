using System;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Ski-course timing: passing gate 0 starts the clock, gates must then be taken in
    /// order; finishing the last gate reports the time. Wrong order or exceeding the time
    /// limit resets. The forge creates trigger colliders on the gate objects; Start()
    /// self-wires a CourseGate onto each (idempotent if the forge already added them).
    /// HUD listens to the static events.
    /// </summary>
    public class PracticeCourse : MonoBehaviour
    {
        [Tooltip("Gate trigger objects, in course order. Gate 0 is the start line.")]
        public Transform[] gates;
        public float timeLimit = 120f;

        /// <summary>Seconds without reaching the next gate before a run is abandoned
        /// (playtest: a grazed start gate left the HUD timer running forever).</summary>
        public const float ProgressTimeout = 60f;

        /// <summary>(gates passed, total gates)</summary>
        public static event Action<int, int> GateReached;
        /// <summary>(elapsed seconds)</summary>
        public static event Action<float> CourseFinished;
        public static event Action CourseStarted;
        /// <summary>Run abandoned without finishing (wrong order, timeout, death,
        /// match end). HUD must hide the timer on this.</summary>
        public static event Action CourseReset;

        /// <summary>
        /// Domain reload is disabled, so these keep the previous play session's HUD, ghost
        /// recorder and progression hooks subscribed. A run in session two would post its
        /// split times to session one's dead listeners as well as its own.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            GateReached = null;
            CourseFinished = null;
            CourseStarted = null;
            CourseReset = null;
        }

        int _nextGate;
        bool _running;
        float _startTime;
        float _lastProgressTime;

        public bool Running => _running;
        public float Elapsed => _running ? Time.time - _startTime : 0f;

        void OnEnable()
        {
            GameEvents.ObjectDestroyed += OnObjectDestroyed;
            GameEvents.MatchEnded += OnMatchEnded;
        }

        void OnDisable()
        {
            GameEvents.ObjectDestroyed -= OnObjectDestroyed;
            GameEvents.MatchEnded -= OnMatchEnded;
        }

        /// <summary>A dead runner's course is over; reset quietly (no feed noise on
        /// top of the death beat).</summary>
        void OnObjectDestroyed(Health victim, DamageInfo info)
        {
            if (!_running || victim == null) return;
            var avatar = victim.GetComponentInParent<PlayerAvatar>();
            if (avatar != null && avatar == LocalPlayerContext.Avatar)
                ResetCourse(null);
        }

        void OnMatchEnded(MatchOutcome outcome)
        {
            if (_running) ResetCourse(null);
        }

        void Start()
        {
            if (gates == null) return;
            for (int i = 0; i < gates.Length; i++)
            {
                if (gates[i] == null) continue;
                var gate = gates[i].GetComponent<CourseGate>();
                if (gate == null) gate = gates[i].gameObject.AddComponent<CourseGate>();
                gate.index = i;
                gate.course = this;
            }
        }

        void Update()
        {
            if (!_running) return;
            if (Time.time - _startTime > timeLimit)
                ResetCourse("Course reset — time limit");
            // A grazed start gate with no follow-through is an abandoned run, not a
            // permanent HUD fixture: dismiss quietly after a minute of no progress.
            else if (Time.time - _lastProgressTime > ProgressTimeout)
                ResetCourse(null);
        }

        internal void OnGatePassed(int index)
        {
            if (gates == null || gates.Length == 0) return;

            if (index == 0 && !_running)
            {
                _running = true;
                _startTime = Time.time;
                _lastProgressTime = Time.time;
                _nextGate = 1;
                CourseStarted?.Invoke();
                GateReached?.Invoke(1, gates.Length);
                if (gates.Length == 1) Finish();
                return;
            }

            if (!_running) return;

            if (index == _nextGate)
            {
                _nextGate++;
                _lastProgressTime = Time.time;
                GateReached?.Invoke(_nextGate, gates.Length);
                if (_nextGate >= gates.Length) Finish();
            }
            else if (index != _nextGate - 1)
            {
                // Re-touching the gate just passed is harmless; anything else is wrong order.
                ResetCourse("Course reset — wrong gate order");
            }
        }

        void Finish()
        {
            float elapsed = Time.time - _startTime;
            _running = false;
            _nextGate = 0;
            CourseFinished?.Invoke(elapsed);
        }

        /// <summary>Abandon the run. Null reason = quiet (death/match end/timeout).</summary>
        void ResetCourse(string reason)
        {
            _running = false;
            _nextGate = 0;
            CourseReset?.Invoke();
            if (!string.IsNullOrEmpty(reason)) GameEvents.Notify(reason);
        }

        /// <summary>
        /// Per-gate trigger relay. The forge builds a trigger collider on each gate child
        /// and this component (added by the forge or by PracticeCourse.Start) reports
        /// player pass-throughs to the parent course.
        /// </summary>
        public class CourseGate : MonoBehaviour
        {
            public int index;
            public PracticeCourse course;

            void OnTriggerEnter(Collider other)
            {
                if (course == null) return;
                if (other.GetComponentInParent<PlayerAvatar>() == null) return;
                course.OnGatePassed(index);
            }
        }
    }
}
