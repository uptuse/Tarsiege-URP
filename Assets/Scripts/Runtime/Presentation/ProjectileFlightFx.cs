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

        public Transform tumbleTarget;
        public Vector3 tumbleAxis = new Vector3(0.71f, 0.43f, 0.55f);
        public float tumbleDegreesPerSecond;

        public Transform pulseTarget;
        [Range(0f, 0.5f)] public float pulseAmount;
        public float pulseFrequency = 8f;

        Vector3 _pulseBaseScale = Vector3.one;
        float _phase;

        void Awake()
        {
            if (pulseTarget != null) _pulseBaseScale = pulseTarget.localScale;
        }

        void OnEnable()
        {
            _phase = Random.value * Mathf.PI * 2f;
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
            ParticleSystem[] particles = GetComponentsInChildren<ParticleSystem>(true);
            for (int i = 0; i < particles.Length; i++)
                particles[i].Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        }

        void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            if (spinTarget != null && spinDegreesPerSecond != 0f)
                spinTarget.Rotate(spinAxis.normalized, spinDegreesPerSecond * dt, Space.Self);

            if (tumbleTarget != null && tumbleDegreesPerSecond != 0f)
                tumbleTarget.Rotate(tumbleAxis.normalized, tumbleDegreesPerSecond * dt, Space.Self);

            if (pulseTarget != null && pulseAmount > 0f)
            {
                _phase += dt * pulseFrequency * Mathf.PI * 2f;
                float scale = 1f + Mathf.Sin(_phase) * pulseAmount;
                pulseTarget.localScale = _pulseBaseScale * scale;
            }
        }
    }
}
