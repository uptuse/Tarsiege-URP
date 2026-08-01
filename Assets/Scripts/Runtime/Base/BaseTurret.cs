using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// The physical turret mount: yaw/pitch traversal, energy, and firing through its
    /// TurretBarrelDef. Health + EnergyPool + PoweredObject + RepairableSwitch siblings
    /// are added by the forge. Targeting decisions live in TurretBrain.
    /// </summary>
    public class BaseTurret : MonoBehaviour
    {
        [Header("Rig (forge-wired)")]
        public Transform yawPivot;
        public Transform pitchPivot;
        public Transform muzzle;

        [Header("Config")]
        public TurretBarrelDef barrel;
        public Team team = Team.Beta;

        Health _health;
        EnergyPool _energy;
        PoweredObject _powered;
        RepairableSwitch _switch;

        public EnergyPool Energy => _energy;

        void Awake()
        {
            _health = GetComponent<Health>();
            _energy = GetComponent<EnergyPool>();
            _powered = GetComponent<PoweredObject>();
            _switch = GetComponent<RepairableSwitch>();
            if (_health != null && _health.team != Team.Neutral)
                team = _health.team;
        }

        /// <summary>Alive + powered + functional (tracking allowed).</summary>
        public bool IsOperational =>
            (_health == null || _health.IsAlive) &&
            (_powered == null || _powered.IsPowered) &&
            (_switch == null || _switch.IsFunctional);

        /// <summary>Operational and enough energy for one shot.</summary>
        public bool CanFire =>
            IsOperational && barrel != null && barrel.projectile != null &&
            _energy != null && _energy.Value >= barrel.energyPerShot;

        /// <summary>Rotate yaw pivot around world up and pitch pivot within clamp toward the point.</summary>
        public void AimTowards(Vector3 worldPoint, float dt)
        {
            if (barrel == null || dt <= 0f) return;

            if (yawPivot != null)
            {
                Vector3 flat = MathsUtil.Horizontal(worldPoint - yawPivot.position);
                if (flat.sqrMagnitude > 1e-4f)
                {
                    float desiredYaw = Mathf.Atan2(flat.x, flat.z) * Mathf.Rad2Deg;
                    float yaw = Mathf.MoveTowardsAngle(yawPivot.eulerAngles.y, desiredYaw,
                        barrel.traverseYawSpeed * dt);
                    yawPivot.rotation = Quaternion.Euler(0f, yaw, 0f);
                }
            }

            if (pitchPivot != null)
            {
                Vector3 to = worldPoint - pitchPivot.position;
                float horiz = MathsUtil.Horizontal(to).magnitude;
                float desiredElev = Mathf.Atan2(to.y, Mathf.Max(0.001f, horiz)) * Mathf.Rad2Deg;
                desiredElev = Mathf.Clamp(desiredElev, barrel.minPitch, barrel.maxPitch);

                float currentElev = -NormalizeAngle(pitchPivot.localEulerAngles.x);
                float elev = Mathf.MoveTowardsAngle(currentElev, desiredElev, barrel.pitchSpeed * dt);
                elev = Mathf.Clamp(elev, barrel.minPitch, barrel.maxPitch);
                pitchPivot.localRotation = Quaternion.Euler(-elev, 0f, 0f);
            }
        }

        /// <summary>Angle in degrees between the muzzle forward and the direction to the point.</summary>
        public float AimError(Vector3 worldPoint)
        {
            if (muzzle == null) return 180f;
            Vector3 to = worldPoint - muzzle.position;
            if (to.sqrMagnitude < 1e-6f) return 0f;
            return Vector3.Angle(muzzle.forward, to);
        }

        /// <summary>Drain energy and fire the barrel's projectile from the muzzle.</summary>
        public void Fire(TargetableEntity target)
        {
            if (muzzle == null || barrel == null || barrel.projectile == null) return;
            if (!CanFire) return;
            if (!_energy.TryDrain(barrel.energyPerShot)) return;

            var ctx = new FireContext
            {
                origin = muzzle.position,
                direction = muzzle.forward,
                shooterVelocity = Vector3.zero,
                team = team,
                owner = gameObject,
                lockTarget = target,
                energyPool = _energy
            };
            barrel.projectile.Fire(in ctx);
        }

        static float NormalizeAngle(float degrees)
        {
            degrees %= 360f;
            if (degrees > 180f) degrees -= 360f;
            return degrees;
        }
    }
}
