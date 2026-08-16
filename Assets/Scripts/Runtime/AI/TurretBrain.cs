using Tarsiege.Simulation;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Turret targeting FSM (Idle → Acquire → Track → Fire). Thinks at 4 Hz, aims every
    /// frame through BaseTurret. Leads targets, solves mortar arcs, requires a 1.2 s
    /// continuous lock for homing barrels, and keeps aiming at the last-seen position
    /// for 3 s after losing a target. RepairableSwitch disables this component while
    /// the turret is destroyed.
    ///
    /// <para><b>Multiplayer split, added by the base-defense wave.</b> This component runs
    /// on EVERY peer, because a turret is scene-authored (base turrets) or a replicated
    /// deployable (Dep_Turret) and nothing ever disabled it on a client. The two halves
    /// are now separated explicitly:</para>
    /// <list type="bullet">
    /// <item><b>Aiming is presentation and stays local everywhere.</b> Neither the base
    /// turret (no NetworkObject at all) nor Dep_Turret (a NetworkObject whose placement
    /// rides the spawn message, with no NetworkTransform) replicates its yaw and pitch
    /// pivots, so a client that stopped aiming would render frozen turrets. A client's aim
    /// is therefore a local guess that may differ from the server's by whatever their
    /// target choices differ by — §C5 layer-1 cosmetic, and the honest cost of not
    /// replicating the traverse.</item>
    /// <item><b>FIRING is gameplay and is now authority-only.</b> Before this wave every
    /// client ran the whole FSM including <c>BaseTurret.Fire</c>, spawning its own pooled
    /// round and running its own damage — server-authoritative in name only, and the exact
    /// thing that would have doubled every turret shot the moment the server started
    /// replicating one.</item>
    /// </list>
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
        [SimField(SimFieldClass.SimConfig)] public float idleScanSpeed = 25f;

        [Tooltip("Runtime buff on barrel range (BaseAlarm sets 1.25 for 60 s).")]
        [SimField(SimFieldClass.SimState)] public float rangeMultiplier = 1f;
        [Tooltip("Runtime multiplier on barrel fire interval (BaseAlarm sets 0.75 for 60 s).")]
        [SimField(SimFieldClass.SimState)] public float refireMultiplier = 1f;

        /// <summary>
        /// Global bait: when set (companion drone Decoy mode), turrets strongly prefer
        /// this target while it stays eligible. Cleared by the setter or on scene load.
        /// </summary>
        public static TargetableEntity PreferredTarget;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => PreferredTarget = null;

        [SimField(SimFieldClass.DerivedCache)] BaseTurret _turret;
        [SimField(SimFieldClass.SimState)] TargetableEntity _target;
        [SimField(SimFieldClass.DerivedCache)] Vector3 _aimPoint;
        [SimField(SimFieldClass.SimState)] Vector3 _lastSeenPos;
        [SimField(SimFieldClass.SimState)] float _thinkTimer;
        [SimField(SimFieldClass.SimState)] float _nextFireTime;
        [SimField(SimFieldClass.SimState)] float _reacquireBlockedUntil;
        [SimField(SimFieldClass.SimState)] float _memoryUntil;
        [SimField(SimFieldClass.SimState)] float _lockTimer;
        [SimField(SimFieldClass.Presentation)] float _idleAngle;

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
                    // THE AUTHORITY GATE. Aiming above is presentation and runs
                    // everywhere; pulling the trigger is gameplay and belongs to the
                    // authority alone. The refire clock advances on BOTH sides so a
                    // client's local FSM keeps the same cadence and does not thrash the
                    // aim between shots — it just never spawns anything.
                    if (IsFiringAuthority) _turret.Fire(_target);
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

                // THE CANONICAL ACQUIRE SCAN (§C6). The walk order is still
                // RegistryOf<TargetableEntity>.Items, which is ENABLE order and is not
                // deterministic — but the CHOICE no longer depends on it. Selection is an
                // argmax over the strict total order in TurretTargetOrdering (quantized
                // score, then quantized distance, then stable collider-derived key), and a
                // total order has a unique maximum, so any permutation of the same
                // candidate set yields the same target. That is the launch bar: same world
                // state, same target. What it is NOT is a full determinism claim for
                // turret targeting — the eligibility inputs still read wall-clock
                // (TargetableEntity.Velocity is Time.deltaTime-derived, and
                // TargetFilter.HasLineOfSight is a raw Physics.Raycast rather than an
                // ISimWorldQuery). Those are F3's, and this comment is here so the next
                // reader does not mistake an ordered choice for a deterministic one.
                TargetableEntity best = null;
                uint bestScore = 0u;
                uint bestDistance = 0u;
                ulong bestKey = 0UL;
                ushort quantum = TurretTargetOrdering.SessionQuantum();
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

                    // A zero bucket is "not a candidate", preserving the pre-existing
                    // `w > 0` gate: a target at exactly maximum range is not engaged.
                    uint score = TurretTargetOrdering.QuantizeScore(w);
                    if (score == 0u) continue;

                    uint quantized = TurretTargetOrdering.QuantizeDistance(dist, quantum);
                    ulong key = TurretTargetOrdering.StableKey(t);
                    if (best != null && !TurretTargetOrdering.Beats(
                            score, quantized, key, bestScore, bestDistance, bestKey))
                        continue;

                    best = t;
                    bestScore = score;
                    bestDistance = quantized;
                    bestKey = key;
                }

                if (best != null && best != _target)
                {
                    _target = best;
                    _lockTimer = 0f;
                    _lastSeenPos = best.AimPoint;
                }
            }
        }

        /// <summary>
        /// May THIS peer pull the trigger?
        ///
        /// <para>Fail-open on an unbound composition and fail-closed on a bound one, which
        /// is the same shape every other bound/legacy branch in the codebase takes. No
        /// session means the offline sandbox, the bot soak, the gun-feel harness and every
        /// EditMode fixture — all of which must keep firing exactly as they did. A bound
        /// session means a real match, and there exactly one peer may fire.</para>
        ///
        /// <para><c>Observer</c> is treated as non-firing for the same reason
        /// <c>PooledEntityLifecycleBackend.IsAuthorized</c> refuses it outright: an
        /// observer has no authority to create anything.</para>
        /// </summary>
        public static bool IsFiringAuthority
        {
            get
            {
                SimulationHostBootstrap host = SimulationHostBootstrap.Instance;
                if (host == null || !host.IsSessionBound) return true;
                return host.SessionAuthority == SimulationAuthority.Server;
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
