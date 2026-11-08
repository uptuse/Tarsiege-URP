using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Presentation-only motion and pool reset for projectile flight effects. Projectile
    /// simulation continues to own the root transform; this component only animates child
    /// visuals and makes trails/particles start clean when an instance is rented again.
    /// </summary>
    public sealed class ProjectileFlightFx : MonoBehaviour
    {
        public Transform spinTarget;
        public Vector3 spinAxis = Vector3.forward;
        public float spinDegreesPerSecond;
        [Tooltip("Rebuild rotation from a fixed launch plane each frame, preventing visual precession.")]
        public bool stableSpinPlane = true;

        public Transform tumbleTarget;
        public Vector3 tumbleAxis = new Vector3(0.71f, 0.43f, 0.55f);
        public float tumbleDegreesPerSecond;

        public Transform pulseTarget;
        [Range(0f, 0.5f)] public float pulseAmount;
        public float pulseFrequency = 8f;

        [Header("Visible muzzle continuity")]
        [Tooltip("Seconds for the projectile visual to converge from the visible barrel to its authoritative simulation root.")]
        [Min(0.01f)] public float visualOriginBlendSeconds = 0.075f;

        Vector3 _pulseBaseScale = Vector3.one;
        Transform _visualOriginTarget;
        Vector3 _visualBaseLocalPosition;
        Vector3 _visualOriginStartLocalPosition;
        float _visualOriginBlendElapsed;
        bool _visualOriginBlendActive;
        float _phase;
        float _spinAngle;
        Quaternion _spinBaseRotation;

        void Awake()
        {
            if (pulseTarget != null) _pulseBaseScale = pulseTarget.localScale;
            if (spinTarget != null) _spinBaseRotation = spinTarget.localRotation;
            ResolveVisualOriginTarget();
        }

        void OnEnable()
        {
            _phase = Random.value * Mathf.PI * 2f;
            _spinAngle = 0f;
            if (spinTarget != null) spinTarget.localRotation = _spinBaseRotation;
            ResolveVisualOriginTarget();
            RestoreVisualOriginTarget();
            if (pulseTarget != null)
            {
                _pulseBaseScale = pulseTarget.localScale;
                pulseTarget.localScale = _pulseBaseScale;
            }

            TrailRenderer[] trails = GetComponentsInChildren<TrailRenderer>(true);
            for (int i = 0; i < trails.Length; i++) trails[i].Clear();

            ParticleSystem[] particles = GetComponentsInChildren<ParticleSystem>(true);
            for (int i = 0; i < particles.Length; i++)
            {
                particles[i].Clear(true);
                particles[i].Play(true);
            }
        }

        void OnDisable()
        {
            RestoreVisualOriginTarget();
            ParticleSystem[] particles = GetComponentsInChildren<ParticleSystem>(true);
            for (int i = 0; i < particles.Length; i++)
                particles[i].Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        }

        void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            if (_visualOriginBlendActive && _visualOriginTarget != null)
            {
                _visualOriginBlendElapsed += dt;
                float t = Mathf.Clamp01(_visualOriginBlendElapsed /
                    Mathf.Max(0.01f, visualOriginBlendSeconds));
                t = t * t * (3f - 2f * t);
                _visualOriginTarget.localPosition = Vector3.LerpUnclamped(
                    _visualOriginStartLocalPosition, _visualBaseLocalPosition, t);
                if (t >= 1f) _visualOriginBlendActive = false;
            }

            if (spinTarget != null && spinDegreesPerSecond != 0f)
            {
                if (stableSpinPlane)
                {
                    _spinAngle = Mathf.Repeat(
                        _spinAngle + spinDegreesPerSecond * dt, 360f);
                    spinTarget.localRotation = _spinBaseRotation *
                        Quaternion.AngleAxis(_spinAngle, spinAxis.normalized);
                }
                else
                    spinTarget.Rotate(spinAxis.normalized,
                        spinDegreesPerSecond * dt, Space.Self);
            }

            if (tumbleTarget != null && tumbleDegreesPerSecond != 0f)
                tumbleTarget.Rotate(tumbleAxis.normalized, tumbleDegreesPerSecond * dt, Space.Self);

            if (pulseTarget != null && pulseAmount > 0f)
            {
                _phase += dt * pulseFrequency * Mathf.PI * 2f;
                float scale = 1f + Mathf.Sin(_phase) * pulseAmount;
                pulseTarget.localScale = _pulseBaseScale * scale;
            }
        }

        /// <summary>
        /// Starts only the child visual at the barrel the player sees, then blends it to
        /// the authoritative projectile root. Collision, velocity and replicated state
        /// remain rooted at <c>FireContext.origin</c> throughout.
        /// </summary>
        public void BeginAtVisualOrigin(Vector3 visualOrigin)
        {
            if (visualOrigin == Vector3.zero) return;
            ResolveVisualOriginTarget();
            if (_visualOriginTarget == null) return;

            RestoreVisualOriginTarget();
            _visualOriginTarget.position = visualOrigin;
            _visualOriginStartLocalPosition = _visualOriginTarget.localPosition;
            _visualOriginBlendElapsed = 0f;
            _visualOriginBlendActive = true;
        }

        void ResolveVisualOriginTarget()
        {
            Transform target = spinTarget != null ? spinTarget :
                tumbleTarget != null ? tumbleTarget : pulseTarget;
            if (target == null) target = transform.Find("Visual");
            if (target == null || target == _visualOriginTarget) return;
            _visualOriginTarget = target;
            _visualBaseLocalPosition = target.localPosition;
        }

        void RestoreVisualOriginTarget()
        {
            if (_visualOriginTarget != null)
                _visualOriginTarget.localPosition = _visualBaseLocalPosition;
            _visualOriginBlendActive = false;
            _visualOriginBlendElapsed = 0f;
        }
    }
}
