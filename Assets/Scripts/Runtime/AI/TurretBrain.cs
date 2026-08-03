using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Turret targeting FSM (Idle → Acquire → Track → Fire). Thinks at 4 Hz, aims every
    /// frame through BaseTurret. Leads targets, solves mortar arcs, requires a 1.2 s
    /// continuous lock for homing barrels, and keeps aiming at the last-seen position
    /// for 3 s after losing a target. RepairableSwitch disables this component while
    /// the turret is destroyed.
    /// </summary>
    [RequireComponent(typeof(BaseTurret))]
    public class TurretBrain : MonoBehaviour
    {
        const float ThinkInterval = 0.25f;      // 4 Hz
        const float ReacquireLockout = 0.4f;
        const float MemoryDuration = 3f;        // ThreatMemory
        const float MissileLockTime = 1.2f;
        const float BallisticGravity = 20f;     // matches Physics.gravity magnitude

        [Tooltip("Idle scan sweep speed, deg/s.")]
        public float idleScanSpeed = 25f;

        [Tooltip("Runtime buff on barrel range (BaseAlarm sets 1.25 for 60 s).")]
        public float rangeMultiplier = 1f;
        [Tooltip("Runtime multiplier on barrel fire interval (BaseAlarm sets 0.75 for 60 s).")]
        public float refireMultiplier = 1f;

        /// <summary>
        /// Global bait: when set (companion drone Decoy mode), turrets strongly prefer
        /// this target while it stays eligible. Cleared by the setter or on scene load.
        /// </summary>
        public static TargetableEntity PreferredTarget;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => PreferredTarget = null;

        BaseTurret _turret;
        TargetableEntity _target;
        Vector3 _aimPoint;
        Vector3 _lastSeenPos;
        float _thinkTimer;
        float _nextFireTime;
        float _reacquireBlockedUntil;
        float _memoryUntil;
        float _lockTimer;
        float _idleAngle;

        public TargetableEntity CurrentTarget => _target;

        void Awake()
        {
            _turret = GetComponent<BaseTurret>();
        }

        void OnEnable() => RegistryOf<TurretBrain>.Register(this);

        void OnDisable()
        {
            RegistryOf<TurretBrain>.Unregister(this);
            _target = null;
            _lockTimer = 0f;
            _memoryUntil = 0f;
        }

        public Team OwnerTeam => _turret != null ? _turret.team : Team.Neutral;

        void Update()
        {
            if (_turret == null || _turret.barrel == null) return;

            float dt = Time.deltaTime;
            _turret.Energy?.AdvanceUnmanaged(dt);
            if (!_turret.IsOperational)
            {
                _target = null;
                _lockTimer = 0f;
                return;
            }

            _thinkTimer += dt;
            if (_thinkTimer >= ThinkInterval)
            {
                _thinkTimer = 0f;
                Think();
            }

            var barrel = _turret.barrel;

            if (_target != null && !ComputeAimPoint(_target, out _aimPoint))
                LoseTarget();

            if (_target != null)
            {
                // Track + Fire
                _turret.AimTowards(_aimPoint, dt);
                _lockTimer += dt;

                bool homing = barrel.projectile != null && barrel.projectile.homing;
                bool lockReady = !homing || _lockTimer >= MissileLockTime;

                if (lockReady &&
                    Time.time >= _nextFireTime &&
                    _turret.AimError(_aimPoint) < barrel.aimToleranceDegrees &&
                    _turret.CanFire &&
                    !FriendlyFireRisk(barrel))
                {
                    _turret.Fire(_target);
                    _nextFireTime = Time.time + barrel.fireInterval * Mathf.Max(0.1f, refireMultiplier);
                    if (homing) _lockTimer = 0f; // fresh lock before each missile
                }
            }
            else if (Time.time < _memoryUntil)
            {
                // ThreatMemory: hold aim on last-seen position.
                _turret.AimTowards(_lastSeenPos, dt);
            }
            else
            {
                // Idle: slow yaw sweep.
                _idleAngle += idleScanSpeed * dt;
                Vector3 origin = _turret.yawPivot != null ? _turret.yawPivot.position : transform.position;
                Vector3 dir = Quaternion.Euler(0f, _idleAngle, 0f) * Vector3.forward;
                _turret.AimTowards(origin + dir * 40f + Vector3.up * 8f, dt);
            }
        }

        void Think()
        {
            var barrel = _turret.barrel;
            Vector3 eye = _turret.muzzle != null ? _turret.muzzle.position : transform.position;

            // Validate the current target.
            if (_target != null)
            {
                if (IsEligible(_target, eye, barrel))
                    _lastSeenPos = _target.AimPoint;
                else
                    LoseTarget();
            }

            // Decoy bait pulls turrets off their current target.
            if (_target != null && PreferredTarget != null && _target != PreferredTarget &&
                TeamUtil.IsHostile(_turret.team, PreferredTarget.team) &&
                IsEligible(PreferredTarget, eye, barrel))
            {
                _target = PreferredTarget;
                _lockTimer = 0f;
                _lastSeenPos = _target.AimPoint;
            }

            // Acquire. A practice dummy never holds a lock against a real raid:
            // the forged dummies are permanently-hostile, self-reviving, and sit
            // right next to the Alpha turrets, so distance scoring made them a
            // permanent target sink — raiders walked into the base untouched
            // while every turret farmed a dummy (the 16v16 soak's one-sided
            // scoreline). While the current target is a dummy the scan keeps
            // running, and any non-dummy candidate outscores it.
            bool currentIsDummy = _target != null && IsPracticeDummy(_target);
            if ((_target == null || currentIsDummy) && Time.time >= _reacquireBlockedUntil)
            {
                // Decoy bait: a globally preferred target wins outright while eligible.
                var bait = PreferredTarget;
                if (bait != null && TeamUtil.IsHostile(_turret.team, bait.team) &&
                    IsEligible(bait, eye, barrel))
                {
                    _target = bait;
                    _lockTimer = 0f;
                    _lastSeenPos = bait.AimPoint;
                    return;
                }

                TargetableEntity best = null;
                float bestScore = 0f;
                var items = RegistryOf<TargetableEntity>.Items;
                for (int i = 0; i < items.Count; i++)
                {
                    var t = items[i];
                    if (t == null || !IsEligible(t, eye, barrel)) continue;

                    float dist = Vector3.Distance(eye, t.AimPoint);
                    float w = 1f - dist / Mathf.Max(1f, EffectiveRange(barrel));
                    if (IsPracticeDummy(t)) w *= 0.05f;
                    switch (barrel.preference)
                    {
                        case TargetPreference.PreferFlyers:
                            if (t.kind == TargetKind.Flyer)
                                w *= barrel.preferenceMultiplier;
                            break;
                        case TargetPreference.PreferVehicles:
                            if (t.kind == TargetKind.Flyer || t.kind == TargetKind.GroundVehicle)
                                w *= 2f;
                            break;
                    }

                    if (w > bestScore)
                    {
                        bestScore = w;
                        best = t;
                    }
                }

                if (best != null && best != _target)
                {
                    _target = best;
                    _lockTimer = 0f;
                    _lastSeenPos = best.AimPoint;
                }
            }
        }

        /// <summary>Forged practice targets carry a TargetDummy on the same root.</summary>
        static bool IsPracticeDummy(TargetableEntity t) =>
            t != null && t.GetComponent<TargetDummy>() != null;

        float EffectiveRange(TurretBarrelDef barrel) =>
            barrel.range * Mathf.Max(0.1f, rangeMultiplier);

        /// <summary>
        /// A splash barrel must never engage inside its own blast radius: the
        /// mortar and plasma turrets both killed themselves firing at
        /// point-blank targets (splash has no team gate and only ×0.5 self).
        /// </summary>
        static float MinSafeRange(TurretBarrelDef barrel)
        {
            float splash = barrel.projectile != null ? barrel.projectile.splashRadius : 0f;
            return Mathf.Max(barrel.minRange, splash * 1.5f);
        }

        /// <summary>
        /// Skip-shot guard (the target stays tracked, the trigger waits):
        /// a friendly in the fire lane, a friendly inside the shell's splash at
        /// the impact point, or an impact so close the turret sits in its own
        /// blast. Ballistic barrels loft over the battlefield, so only the
        /// splash checks apply to them.
        ///
        /// This predicts the impact, so it can never be exact: lead error, travel
        /// time and an arc clipping the turret's own parapet all put shells
        /// somewhere other than where this looked. <see cref="FriendlyFire"/> is
        /// the damage-time backstop that makes own-team kills impossible rather
        /// than unlikely; this guard stays because not firing beats firing and
        /// dealing zero.
        /// </summary>
        bool FriendlyFireRisk(TurretBarrelDef barrel)
        {
            Vector3 origin = _turret.muzzle != null ? _turret.muzzle.position : transform.position;
            float splash = barrel.projectile != null ? barrel.projectile.splashRadius : 0f;
            Vector3 impact = _target != null ? _target.AimPoint : _aimPoint;

            if (splash > 0f)
            {
                if (Vector3.Distance(origin, impact) < splash * 1.5f) return true;

                var items = RegistryOf<TargetableEntity>.Items;
                for (int i = 0; i < items.Count; i++)
                {
                    var t = items[i];
                    if (t == null || t.team != _turret.team || !t.IsAlive) continue;
                    if (t.transform.root == transform.root) continue;
                    if (Vector3.Distance(t.AimPoint, impact) < splash) return true;
                }
            }

            return !barrel.useBallisticArc &&
                   TargetFilter.FriendlyInFireLane(_turret.team, transform.root, origin, _aimPoint);
        }

        bool IsEligible(TargetableEntity t, Vector3 eye, TurretBarrelDef barrel)
        {
            if (barrel.preference == TargetPreference.VehiclesOnly && t.kind == TargetKind.Infantry)
                return false;
            if (Vector3.Distance(eye, t.AimPoint) < MinSafeRange(barrel))
                return false;
            if (!TargetFilter.IsValidTarget(_turret.team, eye, t, EffectiveRange(barrel)))
                return false;
            if (barrel.useBallisticArc && !ComputeAimPoint(t, out _))
                return false;
            return true;
        }

        void LoseTarget()
        {
            _target = null;
            _lockTimer = 0f;
            _memoryUntil = Time.time + MemoryDuration;
            _reacquireBlockedUntil = Time.time + ReacquireLockout;
        }

        /// <summary>
        /// Lead point for direct fire; for ballistic barrels, a synthetic aim point along
        /// the low-arc launch direction. False when no firing solution exists.
        /// </summary>
        bool ComputeAimPoint(TargetableEntity t, out Vector3 aimPoint)
        {
            var barrel = _turret.barrel;
            Vector3 origin = _turret.muzzle != null ? _turret.muzzle.position : transform.position;
            float speed = barrel.projectile != null ? barrel.projectile.muzzleSpeed : 80f;

            Vector3 lead = MathsUtil.LeadPoint(origin, speed, t.AimPoint, t.Velocity);
            aimPoint = lead;

            if (!barrel.useBallisticArc)
                return true;

            Vector3 delta = lead - origin;
            Vector3 flat = MathsUtil.Horizontal(delta);
            float d = flat.magnitude;
            if (d < Mathf.Max(1f, barrel.minRange))
                return false;
            if (!MathsUtil.BallisticLowArc(d, delta.y, speed, BallisticGravity, out float pitchRad))
                return false;

            Vector3 dir = flat / d * Mathf.Cos(pitchRad) + Vector3.up * Mathf.Sin(pitchRad);
            aimPoint = origin + dir.normalized * Mathf.Max(d, 20f);
            return true;
        }
    }
}
