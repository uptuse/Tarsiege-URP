using UnityEngine;

using Tarsiege.Simulation;
namespace Tarsiege
{
    /// <summary>
    /// Rigidbody flight model (plan §9.2): mouse-aimed attitude with yaw-rate banking,
    /// thrust/strafe/lift accelerations, altitude-faded gravity-cancel hover assist,
    /// quadratic drag toward the tuned top speed, and energy-drained boost.
    /// Inputs are written each frame by the pilot's VehicleSeat.
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public class FlyerMotor : MonoBehaviour
    {        [SimField(SimFieldClass.SimConfig)] public VehicleDefinition def; // forge-set

        // --- Inputs (written by VehicleSeat each frame) ---
        [HideInInspector] public Vector2 moveInput;   // x = strafe, y = forward thrust
        [HideInInspector] public float liftInput;     // +1 up (Space) / -1 down (RMB)
        [HideInInspector] public Vector2 lookInput;   // mouse delta accumulated this frame; consumed+zeroed here
        [HideInInspector] public bool boostHeld;
        [HideInInspector] public bool PilotPresent;

        public bool Boosting { get; private set; }
        /// <summary>Metres above ground from the downward probe; -1 when nothing below
        /// within <see cref="AltitudeProbeRange"/> (over the void / off the map).</summary>
        public float Altitude { get; private set; } = -1f;
        public float Speed => _rb != null ? _rb.linearVelocity.magnitude : 0f;
        public Vector3 Velocity => _rb != null ? _rb.linearVelocity : Vector3.zero;
        public EnergyPool Energy => _energy;

        const float HoverAssistAccel = 20f;   // matches |Physics.gravity| (T2-style 20)
        const float ParkedExtraDrag = 1.5f;   // 1/s linear drag so unpiloted vehicles settle
        const float MaxPitch = 80f;

        // Playtest F0027: the ground probe only reached 10 m (the hover-assist band), so
        // Altitude sat at -1 in flight and the HUD showed ALT 0 m. One long ray serves
        // both consumers: hover assist fades out within a few metres regardless, and the
        // HUD gets a real reading at cruise altitude.
        const float AltitudeProbeRange = 500f;

        // Soft world bounds (playtest S1: a Shrike cruised to x/z 5190, a kilometre
        // past the terrain edge, with nothing pushing back). Past the terrain rect
        // + WorldBounds.Margin an inward acceleration ramps in; full push must beat
        // the strongest outward accel (Shrike thrust 35 + boost 70 = 105 m/s²), so
        // even a boosting flyer stalls within ~BoundsPushRamp metres and turns
        // around. Below the void floor the same budget pushes UP (beats gravity
        // 20), recovering vehicles that tunnelled or dropped off the world edge.
        const float BoundsPushAccel = 160f;
        const float BoundsPushBase = 0.25f;   // fraction applied immediately at the boundary
        const float BoundsPushRamp = 200f;    // m of overshoot to reach full push

        Rigidbody _rb;
        EnergyPool _energy;
        Health _health;

        float _aimYaw;
        float _aimPitch;
        float _prevAimYaw;
        float _yawRateSmoothed;
        float _bank;

        void Awake()
        {
            _rb = GetComponent<Rigidbody>();
            _energy = GetComponent<EnergyPool>();
            _health = GetComponent<Health>();

            // Safety wiring (PrefabForge also sets these on the prefab).
            if (_rb != null)
            {
                _rb.useGravity = true;
                _rb.isKinematic = false;
                if (def != null) _rb.mass = def.mass;
            }
            if (def != null && _energy != null)
            {
                _energy.capacity = def.energyCapacity;
                _energy.regenPerSecond = def.energyRegen;
            }

            Vector3 e = transform.eulerAngles;
            _aimYaw = e.y;
            _prevAimYaw = e.y;
            _aimPitch = Mathf.Clamp(Mathf.DeltaAngle(0f, e.x), -MaxPitch, MaxPitch);
        }

        void Start()
        {
            // EnergyPool.Awake captured the pre-override capacity; top up after wiring.
            if (_energy != null) _energy.SetFull();
        }

        void Update()
        {
            // Consume per-frame mouse deltas here (render rate), independent of physics rate.
            if (PilotPresent)
            {
                _aimYaw += lookInput.x;
                _aimPitch = Mathf.Clamp(_aimPitch - lookInput.y, -MaxPitch, MaxPitch);
            }
            lookInput = Vector2.zero;

            // Keep yaw bounded for float precision; shift the rate reference by the same offset.
            if (_aimYaw > 720f || _aimYaw < -720f)
            {
                float wrapped = Mathf.Repeat(_aimYaw, 360f);
                _prevAimYaw += wrapped - _aimYaw;
                _aimYaw = wrapped;
            }
        }

        void FixedUpdate()
        {
            if (_rb == null || def == null) return;
            float dt = Time.fixedDeltaTime;
            if (dt <= 0f) return;
            _energy?.AdvanceUnmanaged(dt);

            Vector2 move = moveInput;
            float lift = liftInput;
            bool boostWanted = boostHeld;
            if (!PilotPresent)
            {
                // Gentle auto-hover: no thrust, level out, hover assist still applies below.
                move = Vector2.zero;
                lift = 0f;
                boostWanted = false;
                _aimPitch = Mathf.MoveTowards(_aimPitch, 0f, 30f * dt);
            }

            // --- Attitude ---
            float yawRate = Mathf.DeltaAngle(_prevAimYaw, _aimYaw) / dt;
            _prevAimYaw = _aimYaw;
            _yawRateSmoothed = Mathf.Lerp(_yawRateSmoothed, yawRate, MathsUtil.ExpDamp(8f, dt));
            float targetBank = Mathf.Clamp(-_yawRateSmoothed * 0.5f, -def.maxBank, def.maxBank);
            _bank = Mathf.Lerp(_bank, targetBank, MathsUtil.ExpDamp(6f, dt));

            Quaternion targetRot = Quaternion.Euler(_aimPitch, _aimYaw, _bank);
            _rb.MoveRotation(Quaternion.RotateTowards(_rb.rotation, targetRot, def.pitchYawSpeed * dt));

            // --- Forces (ForceMode.Acceleration) ---
            Vector3 v = _rb.linearVelocity;
            Vector3 fwd = _rb.rotation * Vector3.forward;
            Vector3 right = _rb.rotation * Vector3.right;
            Vector3 a = Vector3.zero;

            a += fwd * (move.y * def.thrustAccel);
            a += right * (move.x * def.thrustAccel * def.strafeFactor);
            a += Vector3.up * ((lift > 0f ? def.vertUpAccel : def.vertDownAccel) * lift);

            // Hover assist: gravity cancel, full below fullHeight, fading to 0 at fadeHeight.
            // The same ray also feeds the HUD altimeter (see AltitudeProbeRange).
            Altitude = -1f;
            float assist = 0f;
            if (Physics.Raycast(_rb.position, Vector3.down, out RaycastHit hit, AltitudeProbeRange,
                    GameLayers.GroundMask, QueryTriggerInteraction.Ignore))
            {
                Altitude = hit.distance;
                float fade = Mathf.Max(def.hoverAssistFadeHeight - def.hoverAssistFullHeight, 0.01f);
                assist = Mathf.Clamp01(1f - (Altitude - def.hoverAssistFullHeight) / fade);
            }
            a += Vector3.up * (HoverAssistAccel * assist);

            // Boost (energy-gated) before drag so dragK can use the boosted top speed.
            Boosting = false;
            if (boostWanted && _energy != null &&
                _energy.DrainUpTo(def.boostEnergyPerSecond * dt) > 0.5f)
            {
                Boosting = true;
                a += fwd * def.boostAccel;
            }

            // Quadratic drag tuned so terminal speed = maxSpeed (boostMaxSpeed while boosting).
            float topSpeed = Boosting ? def.boostMaxSpeed : def.maxSpeed;
            float topAccel = Boosting ? def.thrustAccel + def.boostAccel : def.thrustAccel;
            float dragK = topAccel / Mathf.Max(topSpeed * topSpeed, 1f);
            a -= dragK * v.magnitude * v;

            if (!PilotPresent)
                a -= v * ParkedExtraDrag;

            // Soft world bounds + void floor (see the Bounds* constants above).
            float overshoot = WorldBounds.Overshoot(_rb.position, out Vector3 inward);
            if (overshoot > 0f)
                a += inward * (BoundsPushAccel * Mathf.Lerp(
                    BoundsPushBase, 1f, Mathf.Clamp01(overshoot / BoundsPushRamp)));
            if (_rb.position.y < WorldBounds.VoidFloorY)
                a += Vector3.up * (2f * HoverAssistAccel + BoundsPushAccel *
                    Mathf.Clamp01((WorldBounds.VoidFloorY - _rb.position.y) / BoundsPushRamp));

            _rb.AddForce(a, ForceMode.Acceleration);
        }

        void OnCollisionEnter(Collision collision)
        {
            if (def == null || _health == null || !_health.IsAlive) return;
            float impactSpeed = collision.relativeVelocity.magnitude;
            if (impactSpeed <= def.crashMinSpeed) return;

            float over = impactSpeed - def.crashMinSpeed;
            var info = new DamageInfo
            {
                amount = def.crashDamageK * over * over,
                type = DamageType.Kinetic,
                impulse = Vector3.zero,
                hitPoint = collision.contactCount > 0
                    ? collision.GetContact(0).point
                    : transform.position,
                source = gameObject,
                sourceTeam = _health.team,
                selfInflicted = false
            };
            _health.ApplyDamage(info);
        }
    }
}
