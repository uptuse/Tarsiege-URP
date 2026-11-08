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
        [Tooltip("Imported engine meshes that should follow the generated gimbal roots.")]
        public Transform[] articulatedMechanisms = Array.Empty<Transform>();

        [Header("Fire response")]
        [SerializeField, Range(0f, 1f)] float idleIntensity = 0.35f;
        [SerializeField, Min(1f)] float boostIntensity = 1.65f;
        [SerializeField, Min(0f)] float smokeSpeedThreshold = 5f;

        [Header("Whole-vehicle feedback")]
        [SerializeField, Min(0.1f)] float audioResponse = 5f;
        [SerializeField, Range(0.1f, 0.95f)] float damageSmokeThreshold = 0.65f;
        [SerializeField, Range(0.5f, 1f)] float speedTrailThreshold = 0.86f;

        readonly List<Jet> _jets = new List<Jet>();
        readonly List<Mechanism> _mechanisms = new List<Mechanism>();
        Rigidbody _rb;
        FlyerMotor _motor;
        Health _health;
        AudioSource _engineAudio;
        ParticleSystem _damageSmoke;
        ParticleSystem _damageSparks;
        ParticleSystem _groundDust;
        float _engineBaseVolume = 0.8f;
        float _engineBasePitch = 1f;
        float _lastHealthFraction = 1f;
        float _nextImpactFxTime;

        sealed class Jet
        {
            public Transform root;
            public Quaternion restRotation;
            public ParticleSystem[] particles;
            public Light[] lights;
            public float[] lightIntensities;
            public TrailRenderer[] trails;
        }

        sealed class Mechanism
        {
            public Transform root;
            public Quaternion restRotation;
        }

        void Awake()
        {
            _rb = GetComponent<Rigidbody>();
            _motor = GetComponent<FlyerMotor>();
            _health = GetComponent<Health>();
            RebuildCache();
            _lastHealthFraction = _health != null ? _health.Fraction : 1f;
        }

        void OnTransformChildrenChanged()
        {
            if (isActiveAndEnabled)
                RebuildCache();
        }

        void RebuildCache()
        {
            _jets.Clear();
            _mechanisms.Clear();
            _engineAudio = GetComponent<AudioSource>();
            if (_engineAudio != null)
            {
                _engineBaseVolume = _engineAudio.volume;
                _engineBasePitch = _engineAudio.pitch;
            }
            _damageSmoke = null;
            _damageSparks = null;
            _groundDust = null;
            foreach (Transform child in GetComponentsInChildren<Transform>(true))
            {
                ParticleSystem ps = child.GetComponent<ParticleSystem>();
                if (ps != null)
                {
                    if (child.name == "DamageSmoke") _damageSmoke = ps;
                    else if (child.name == "DamageSparks") _damageSparks = ps;
                    else if (child.name == "GroundSkimmerDust") _groundDust = ps;
                }

                if (child == transform ||
                    !child.name.StartsWith("FX_Thrust", StringComparison.Ordinal))
                    continue;

                Light[] lights = child.GetComponentsInChildren<Light>(true);
                _jets.Add(new Jet
                {
                    root = child,
                    restRotation = child.localRotation,
                    particles = child.GetComponentsInChildren<ParticleSystem>(true),
                    lights = lights,
                    lightIntensities = Array.ConvertAll(lights, light => light.intensity),
                    trails = child.GetComponentsInChildren<TrailRenderer>(true)
                });
            }

            if (articulatedMechanisms != null)
            {
                foreach (Transform mechanism in articulatedMechanisms)
                {
                    if (mechanism == null) continue;
                    _mechanisms.Add(new Mechanism
                    {
                        root = mechanism,
                        restRotation = mechanism.localRotation
                    });
                }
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
                DriveJetPresentation(jet, intensity, speedLoad);
            }
            foreach (Mechanism mechanism in _mechanisms)
            {
                if (mechanism.root == null) continue;
                mechanism.root.localRotation = Quaternion.Slerp(
                    mechanism.root.localRotation,
                    mechanism.restRotation * deflection, damping);
            }

            DriveEngineAudio(intensity, speedLoad, dt);
            DriveDamageFx();
            DriveGroundDust(speedLoad);
        }

        void DriveParticles(ParticleSystem[] particles, float intensity, float speedLoad)
        {
            if (particles == null) return;

            foreach (ParticleSystem ps in particles)
            {
                if (ps == null) continue;
                bool smoke = ps.name.IndexOf("Smoke", StringComparison.OrdinalIgnoreCase) >= 0;
                bool core = ps.name.IndexOf("Core", StringComparison.OrdinalIgnoreCase) >= 0;
                bool trail = ps.name.IndexOf("Trail", StringComparison.OrdinalIgnoreCase) >= 0;

                var emission = ps.emission;
                emission.enabled = !smoke || _motor.Speed >= smokeSpeedThreshold;
                emission.rateOverTimeMultiplier = smoke
                    ? Mathf.Lerp(trail ? 0.08f : 0.22f,
                        trail ? 1.55f : 0.90f, speedLoad)
                    : Mathf.Lerp(0.65f, core ? 2.35f : 1.85f, Mathf.Clamp01(intensity));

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

        void DriveJetPresentation(Jet jet, float intensity, float speedLoad)
        {
            if (jet.lights != null)
            {
                float flicker = 0.96f + Mathf.PerlinNoise(Time.time * 13f,
                    (float)(EntityId.ToULong(jet.root.GetEntityId()) % 100000UL) * .01f) * .08f;
                float lightLoad = Mathf.Clamp01(Mathf.Max(intensity, speedLoad));
                if (_motor.Boosting) lightLoad = Mathf.Clamp01(lightLoad * 1.25f);
                for (int i = 0; i < jet.lights.Length; i++)
                {
                    Light light = jet.lights[i];
                    if (light == null) continue;
                    // Engine lights are authored disabled (ExhaustFxForge) so a parked,
                    // empty vehicle stays dark and off the scene light budget.
                    light.enabled = _motor.PilotPresent && lightLoad > 0.08f;
                    light.intensity = jet.lightIntensities[i] *
                                      Mathf.Lerp(0.35f, 1.25f, lightLoad) * flicker;
                }
            }

            if (jet.trails == null) return;
            bool emitTrail = _motor.Boosting || speedLoad >= speedTrailThreshold;
            foreach (TrailRenderer trail in jet.trails)
                if (trail != null) trail.emitting = emitTrail;
        }

        void DriveEngineAudio(float intensity, float speedLoad, float dt)
        {
            if (_engineAudio == null) return;

            float mass01 = _motor.def != null
                ? Mathf.InverseLerp(450f, 3500f, _motor.def.mass)
                : 0.25f;
            float register = Mathf.Lerp(1.28f, 0.68f, mass01);
            float targetPitch = _engineBasePitch * (register +
                speedLoad * Mathf.Lerp(0.48f, 0.25f, mass01) +
                (_motor.Boosting ? 0.16f : 0f));
            float targetVolume = _engineBaseVolume * Mathf.Lerp(
                0.42f, _motor.Boosting ? 1.12f : 1f,
                Mathf.Clamp01(Mathf.Max(intensity, speedLoad)));
            float damping = 1f - Mathf.Exp(-audioResponse * dt);
            _engineAudio.pitch = Mathf.Lerp(_engineAudio.pitch, targetPitch, damping);
            _engineAudio.volume = Mathf.Lerp(_engineAudio.volume, targetVolume, damping);
        }

        void DriveDamageFx()
        {
            if (_health == null) return;
            float fraction = _health.Fraction;
            float damageLoad = Mathf.InverseLerp(
                damageSmokeThreshold, 0.08f, fraction);

            if (_damageSmoke != null)
            {
                var emission = _damageSmoke.emission;
                emission.enabled = damageLoad > 0.01f;
                emission.rateOverTimeMultiplier = Mathf.Lerp(0.20f, 1.65f, damageLoad);
                var main = _damageSmoke.main;
                main.simulationSpeed = Mathf.Lerp(0.75f, 1.25f, damageLoad);
                if (emission.enabled && !_damageSmoke.isPlaying)
                    _damageSmoke.Play();
                else if (!emission.enabled && _damageSmoke.isPlaying)
                    _damageSmoke.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            }

            if (_damageSparks != null && fraction < _lastHealthFraction - 0.002f)
            {
                int count = Mathf.Clamp(
                    Mathf.CeilToInt((_lastHealthFraction - fraction) * 42f), 3, 18);
                _damageSparks.Emit(count);
            }
            _lastHealthFraction = fraction;
        }

        void DriveGroundDust(float speedLoad)
        {
            if (_groundDust == null) return;
            bool closeToGround = _motor.def != null &&
                _motor.def.locomotionMode == VehicleLocomotionMode.GroundSkimmer &&
                _motor.Altitude >= 0f && _motor.Altitude <= 2.4f &&
                _motor.Speed >= 4f;
            var emission = _groundDust.emission;
            emission.enabled = closeToGround;
            emission.rateOverTimeMultiplier = Mathf.Lerp(0.35f, 1.85f, speedLoad);
            if (closeToGround && !_groundDust.isPlaying)
                _groundDust.Play();
            else if (!closeToGround && _groundDust.isPlaying)
                _groundDust.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        }

        void OnCollisionEnter(Collision collision)
        {
            if (_motor == null || collision == null || Time.time < _nextImpactFxTime)
                return;
            float speed = collision.relativeVelocity.magnitude;
            float threshold = _motor.def != null
                ? Mathf.Max(5f, _motor.def.crashMinSpeed * 0.45f)
                : 6f;
            if (speed < threshold) return;

            _nextImpactFxTime = Time.time + 0.12f;
            ContactPoint contact = collision.contactCount > 0
                ? collision.GetContact(0)
                : default;
            Vector3 point = collision.contactCount > 0 ? contact.point : transform.position;
            Vector3 normal = collision.contactCount > 0 ? contact.normal : Vector3.up;
            FxUtil.Spawn("FX_Impact_Armor", point,
                Quaternion.LookRotation(normal), 1.5f);
            if (_damageSparks != null)
                _damageSparks.Emit(Mathf.Clamp(Mathf.RoundToInt(speed), 4, 24));
        }

        void OnDisable()
        {
            foreach (Jet jet in _jets)
                if (jet.trails != null)
                    foreach (TrailRenderer trail in jet.trails)
                        if (trail != null) trail.emitting = false;
        }
    }
}
