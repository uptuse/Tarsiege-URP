using System;
using System.Collections.Generic;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Gimbals generated vehicle jet assemblies against local movement and drives
    /// their layered flame/smoke particle systems from pilot input, speed and boost.
    /// The forge names every movable engine root "FX_Thrust*", so the rig remains
    /// self-wiring when a generated vehicle gains or loses engines.
    /// </summary>
    [RequireComponent(typeof(Rigidbody), typeof(FlyerMotor))]
    public sealed class VehicleJetRig : MonoBehaviour
    {
        [Header("Articulation")]
        [SerializeField, Range(0f, 35f)] float maxGimbalAngle = 18f;
        [SerializeField, Min(0.1f)] float gimbalResponse = 8f;
        [SerializeField] float velocityDeflection = 0.55f;
        [SerializeField] float inputDeflection = 10f;

        [Header("Fire response")]
        [SerializeField, Range(0f, 1f)] float idleIntensity = 0.22f;
        [SerializeField, Min(1f)] float boostIntensity = 1.65f;
        [SerializeField, Min(0f)] float smokeSpeedThreshold = 5f;

        readonly List<Jet> _jets = new List<Jet>();
        Rigidbody _rb;
        FlyerMotor _motor;

        sealed class Jet
        {
            public Transform root;
            public Quaternion restRotation;
            public ParticleSystem[] particles;
        }

        void Awake()
        {
            _rb = GetComponent<Rigidbody>();
            _motor = GetComponent<FlyerMotor>();
            RebuildCache();
        }

        void OnTransformChildrenChanged()
        {
            if (isActiveAndEnabled)
                RebuildCache();
        }

        void RebuildCache()
        {
            _jets.Clear();
            foreach (Transform child in GetComponentsInChildren<Transform>(true))
            {
                if (child == transform ||
                    !child.name.StartsWith("FX_Thrust", StringComparison.Ordinal))
                    continue;

                _jets.Add(new Jet
                {
                    root = child,
                    restRotation = child.localRotation,
                    particles = child.GetComponentsInChildren<ParticleSystem>(true)
                });
            }
        }

        void LateUpdate()
        {
            if (_rb == null || _motor == null || _jets.Count == 0)
                return;

            float dt = Mathf.Max(Time.deltaTime, 0.0001f);
            Vector3 localVelocity = transform.InverseTransformDirection(_rb.linearVelocity);
            float targetPitch = Mathf.Clamp(
                -localVelocity.y * velocityDeflection - _motor.liftInput * inputDeflection,
                -maxGimbalAngle, maxGimbalAngle);
            float targetYaw = Mathf.Clamp(
                localVelocity.x * velocityDeflection + _motor.moveInput.x * inputDeflection,
                -maxGimbalAngle, maxGimbalAngle);

            float inputLoad = Mathf.Clamp01(
                Mathf.Abs(_motor.moveInput.y) * 0.65f +
                Mathf.Abs(_motor.moveInput.x) * 0.25f +
                Mathf.Abs(_motor.liftInput) * 0.45f);
            float speedLoad = _motor.def != null
                ? Mathf.Clamp01(_motor.Speed / Mathf.Max(_motor.def.maxSpeed, 1f))
                : Mathf.Clamp01(_motor.Speed / 40f);
            float intensity = Mathf.Max(idleIntensity, inputLoad, speedLoad * 0.75f);
            if (_motor.Boosting)
                intensity *= boostIntensity;

            float damping = 1f - Mathf.Exp(-gimbalResponse * dt);
            Quaternion deflection = Quaternion.Euler(targetPitch, targetYaw, -targetYaw * 0.18f);
            foreach (Jet jet in _jets)
            {
                if (jet.root == null) continue;
                jet.root.localRotation = Quaternion.Slerp(
                    jet.root.localRotation, jet.restRotation * deflection, damping);
                DriveParticles(jet.particles, intensity, speedLoad);
            }
        }

        void DriveParticles(ParticleSystem[] particles, float intensity, float speedLoad)
        {
            if (particles == null) return;

            foreach (ParticleSystem ps in particles)
            {
                if (ps == null) continue;
                bool smoke = ps.name.IndexOf("Smoke", StringComparison.OrdinalIgnoreCase) >= 0;
                bool core = ps.name.IndexOf("Core", StringComparison.OrdinalIgnoreCase) >= 0;

                var emission = ps.emission;
                emission.enabled = !smoke || _motor.Speed >= smokeSpeedThreshold;
                emission.rateOverTimeMultiplier = smoke
                    ? Mathf.Lerp(0.35f, 1.35f, speedLoad)
                    : Mathf.Lerp(0.35f, core ? 2.2f : 1.65f, Mathf.Clamp01(intensity));

                // Keep the authored MinMax start curves intact. Unity 6 validates every
                // velocity curve when their multipliers are rewritten at runtime, which
                // can emit errors even while Velocity over Lifetime is disabled.
                var main = ps.main;
                main.simulationSpeed = smoke
                    ? Mathf.Lerp(0.85f, 1.20f, speedLoad)
                    : Mathf.Lerp(0.90f, core ? 1.45f : 1.30f, Mathf.Clamp01(intensity));

                if (emission.enabled && !ps.isPlaying)
                    ps.Play();
                else if (!emission.enabled && ps.isPlaying)
                    ps.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            }
        }
    }
}
