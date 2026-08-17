using System;
using UnityEngine;
using Tarsiege.Simulation;

namespace Tarsiege
{
    /// <summary>
    /// Missile lock-on: while seeking (WeaponController sets seeking when the current
    /// weapon is a homing projectile), scans hostile vehicles / flyers / base structures
    /// within range and a narrow cone, builds Progress 0→1 over lockSeconds on-target,
    /// decays off-target. LockWarning fires every 0.5 s while a target is being locked.
    /// </summary>
    public class MissileLock : MonoBehaviour
    {
        [Tooltip("Aim frame (muzzle). Set by WeaponController.")]
        public Transform aimTransform;

        /// <summary>
        /// §C6 <b>SimConfig</b>, and the classification is the one <c>Health.TeamChanged</c>'s
        /// own doc comment already names for this field: it is a per-match COPY of the
        /// owner's team, alongside <c>PlayerAvatar.team</c>, <c>TargetableEntity.team</c> and
        /// <c>WeaponController._team</c>. It is not captured, not restored and not on the
        /// wire — <c>HealthState.Team</c> is the only team any peer is ever told.
        ///
        /// <para>MUTABLE-LOOKING BUT NOT AUTHORITATIVE. It is written twice, and both writes
        /// are re-derivations rather than decisions: <see cref="Awake"/> seeds it from the
        /// sibling <see cref="Health"/>, and <c>WeaponController.Initialize</c> rewrites it
        /// whenever the avatar's team is applied. That second write is what puts this field
        /// on the wave-1 propagation chain already — <c>Health.TeamChanged</c> →
        /// <c>NetworkPlayerOwnership.OnReplicatedTeamChanged</c> →
        /// <c>PlayerAvatar.SetTeam</c> → <c>WeaponController.Initialize</c> → here — so a
        /// client that is TOLD a different team stops locking onto its own side. Nothing new
        /// is wired for it; the pin that it stays connected is
        /// <c>D2TeamFanoutTests</c>.</para>
        ///
        /// <para>If this ever becomes a value this component decides for itself rather than
        /// receives, it is SimState and needs capture — it would then be deciding who a
        /// missile may kill.</para>
        /// </summary>
        [SimField(SimFieldClass.SimConfig)]
        public Team team = Team.Alpha;
        public bool seeking;

        public float maxRange = 350f;
        public float coneDegrees = 10f;
        public float lockSeconds = 1.5f;
        public float decayPerSecond = 2f;

        public float Progress { get; private set; }
        public TargetableEntity LockedTarget =>
            Progress >= 1f && _target != null && _target.IsAlive ? _target : null;

        /// <summary>Fired every 0.5 s at the entity being locked (HUD + vehicles subscribe).</summary>
        public static event Action<TargetableEntity> LockWarning;

        /// <summary>
        /// Domain reload is disabled, so subscribers from the previous play session stay
        /// wired. For a lock warning that means last session's HUD and vehicle cockpits
        /// keep receiving alarms — into destroyed objects.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => LockWarning = null;

        TargetableEntity _target;
        float _warnAt;

        void Awake()
        {
            var health = GetComponent<Health>();
            if (health != null) team = health.team;
        }

        void Update()
        {
            float dt = Time.deltaTime;
            Transform aim = aimTransform != null ? aimTransform : transform;

            TargetableEntity best = null;
            float bestAngle = coneDegrees;

            if (seeking)
            {
                var items = RegistryOf<TargetableEntity>.Items;
                for (int i = 0; i < items.Count; i++)
                {
                    TargetableEntity t = items[i];
                    if (t == null || !t.IsAlive) continue;
                    if (!TeamUtil.IsHostile(team, t.team)) continue;
                    if (t.kind != TargetKind.GroundVehicle &&
                        t.kind != TargetKind.Flyer &&
                        t.kind != TargetKind.BaseStructure) continue;

                    Vector3 to = t.AimPoint - aim.position;
                    float dist = to.magnitude;
                    if (dist > maxRange || dist < 1f) continue;

                    float angle = Vector3.Angle(aim.forward, to);
                    if (angle > bestAngle) continue;

                    if (Physics.Linecast(aim.position, t.AimPoint,
                            GameLayers.LosBlockMask, QueryTriggerInteraction.Ignore)) continue;

                    best = t;
                    bestAngle = angle;
                }
            }

            if (best == null)
            {
                Progress = Mathf.Max(0f, Progress - decayPerSecond * dt);
                if (Progress <= 0f) _target = null;
                return;
            }

            if (best != _target)
            {
                _target = best;
                Progress = 0f;
                _warnAt = 0f;
            }

            Progress = Mathf.Min(1f, Progress + dt / Mathf.Max(0.01f, lockSeconds));

            if (Time.time >= _warnAt)
            {
                _warnAt = Time.time + 0.5f;
                LockWarning?.Invoke(_target);
            }
        }
    }
}
