using System;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Hostile pilot for a FlyerMotor vehicle (patrol-wave Shrikes). Writes the same
    /// per-frame inputs a VehicleSeat would (moveInput/liftInput/lookInput with
    /// PilotPresent), flying a waypoint loop with a P-controlled altitude hold; when
    /// the player is a valid target inside engageRange it steers to the lead point
    /// and fires its own runtime WeaponController. FlyerMotor itself is untouched.
    /// </summary>
    public class FlyerAI : MonoBehaviour
    {
        [Tooltip("World-space patrol points, looped in order.")]
        public Vector3[] patrolPoints = Array.Empty<Vector3>();
        public float patrolAltitude = 60f;
        public float waypointRadius = 45f;
        public float engageRange = 400f;
        public float fireConeDegrees = 5f;
        [Tooltip("Optional: fly home to point 0 and self-despawn after this long. 0 = never.")]
        public float despawnAfter = 240f;

        FlyerMotor _motor;
        WeaponController _weapons;
        Health _health;
        TargetableEntity _self;
        int _waypoint;
        float _age;

        /// <summary>Muzzle projectile speed used for lead solving (VehicleBlaster ~150).</summary>
        public float projectileSpeed = 150f;

        void Awake()
        {
            _motor = GetComponent<FlyerMotor>();
            _weapons = GetComponent<WeaponController>();
            _health = GetComponent<Health>();
            _self = GetComponent<TargetableEntity>();
        }

        void OnDisable()
        {
            if (_motor != null)
            {
                _motor.PilotPresent = false;
                _motor.moveInput = Vector2.zero;
                _motor.liftInput = 0f;
            }
            if (_weapons != null) _weapons.SetFireHeld(false);
        }

        void Update()
        {
            if (_motor == null || (_health != null && !_health.IsAlive)) return;
            _age += Time.deltaTime;
            _motor.PilotPresent = true;

            Team myTeam = _health != null ? _health.team : Team.Beta;
            TargetableEntity target = AcquireTarget(myTeam);

            Vector3 steerTo;
            bool wantFire = false;
            if (target != null)
            {
                steerTo = MathsUtil.LeadPoint(transform.position, projectileSpeed,
                    target.AimPoint, target.Velocity);
                wantFire = true;
            }
            else
            {
                steerTo = CurrentPatrolPoint();
                if (MathsUtil.Horizontal(steerTo - transform.position).magnitude < waypointRadius)
                    _waypoint = patrolPoints.Length > 0
                        ? (_waypoint + 1) % patrolPoints.Length : 0;
                steerTo = CurrentPatrolPoint();
            }

            Steer(steerTo, target != null);
            Fire(myTeam, target, steerTo, wantFire);
        }

        TargetableEntity AcquireTarget(Team myTeam)
        {
            var avatars = RegistryOf<PlayerAvatar>.Items;
            for (int i = 0; i < avatars.Count; i++)
            {
                var avatar = avatars[i];
                if (avatar == null) continue;
                var t = avatar.targetable;
                if (t != null &&
                    TargetFilter.IsValidTarget(myTeam, transform.position, t, engageRange))
                    return t;
            }
            return null;
        }

        Vector3 CurrentPatrolPoint()
        {
            if (patrolPoints == null || patrolPoints.Length == 0)
                return transform.position + transform.forward * 100f;
            Vector3 p = patrolPoints[_waypoint % patrolPoints.Length];
            p.y = GroundHeight(p) + patrolAltitude;
            return p;
        }

        float GroundHeight(Vector3 p)
        {
            if (Physics.Raycast(new Vector3(p.x, 600f, p.z), Vector3.down,
                    out RaycastHit hit, 1200f, GameLayers.GroundMask,
                    QueryTriggerInteraction.Ignore))
                return hit.point.y;
            return p.y;
        }

        void Steer(Vector3 worldTarget, bool engaged)
        {
            Vector3 to = worldTarget - transform.position;
            Vector3 flat = MathsUtil.Horizontal(to);

            // Desired attitude → lookInput deltas (FlyerMotor consumes them as mouse).
            float desiredYaw = Mathf.Atan2(flat.x, flat.z) * Mathf.Rad2Deg;
            float yawErr = Mathf.DeltaAngle(transform.eulerAngles.y, desiredYaw);

            float desiredPitch = -Mathf.Atan2(to.y, Mathf.Max(1f, flat.magnitude)) * Mathf.Rad2Deg;
            float currentPitch = transform.eulerAngles.x;
            if (currentPitch > 180f) currentPitch -= 360f;
            float pitchErr = desiredPitch - currentPitch;

            float gain = 2.2f * Time.deltaTime * 60f; // deltas per frame, framerate-safe
            _motor.lookInput += new Vector2(
                Mathf.Clamp(yawErr * 0.06f, -gain, gain),
                Mathf.Clamp(-pitchErr * 0.06f, -gain, gain));

            // Throttle: full ahead when roughly facing the goal, ease in turns.
            float facing = Mathf.Clamp01(1f - Mathf.Abs(yawErr) / 120f);
            _motor.moveInput = new Vector2(0f, engaged ? Mathf.Max(0.5f, facing) : facing);

            // Altitude P-control on top of pitch steering.
            float altErr = to.y;
            _motor.liftInput = Mathf.Clamp(altErr * 0.05f, -1f, 1f);
            _motor.boostHeld = false;
        }

        void Fire(Team myTeam, TargetableEntity target, Vector3 aimPoint, bool wantFire)
        {
            if (_weapons == null) return;
            if (!wantFire || target == null)
            {
                _weapons.SetFireHeld(false);
                return;
            }
            Vector3 to = aimPoint - transform.position;
            float err = Vector3.Angle(transform.forward, to);
            // Wingmates fly the same patrol loop, so the craft ahead is often
            // dead-centre in the cone — without the lane check patrol Shrikes
            // shot each other down (friendly fire has no team gate).
            bool clear = err < fireConeDegrees &&
                !TargetFilter.FriendlyInFireLane(myTeam, transform.root,
                    transform.position, aimPoint);
            _weapons.SetFireHeld(clear);
            if (_self != null && clear)
                _self.LastFiredTime = Time.time;
        }

        /// <summary>True once the craft is past its lifetime and near home (despawnable).</summary>
        public bool ReadyToDespawn =>
            despawnAfter > 0f && _age > despawnAfter;
    }
}
