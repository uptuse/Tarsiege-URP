using System.Collections;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Practice target: emissive hit flash, records the player's speed at hit time,
    /// hides on death and self-repairs to full after a delay. Optional ping-pong patrol
    /// (TargetableEntity derives Velocity from transform motion automatically).
    /// </summary>
    public class TargetDummy : MonoBehaviour
    {
        [Tooltip("If set (2+), the dummy ping-pongs along these points.")]
        public Transform[] patrolPoints;
        public float patrolSpeed = 20f;
        public float reviveDelay = 5f;

        /// <summary>Highest player speed recorded at the moment of any hit (m/s).</summary>
        public float MaxHitSpeed;

        static readonly int EmissiveColorId = Shader.PropertyToID("_EmissionColor");
        static readonly Color FlashColor = new Color(1f, 0.45f, 0.1f);
        const float FlashSeconds = 0.3f;
        const float FlashIntensity = 40f;

        Health _health;
        TargetableEntity _targetable;
        Renderer[] _renderers;
        Collider[] _colliders;
        MaterialPropertyBlock _mpb;
        float _flashUntil = -999f;
        bool _flashApplied;
        int _patrolIndex;
        int _patrolDir = 1;
        float _matchPoll;
        bool _matchSuppressed;
        Coroutine _revive;

        void Awake()
        {
            _health = GetComponent<Health>();
            _targetable = GetComponent<TargetableEntity>();
            if (_health != null)
            {
                _health.team = Team.Beta;
                _health.category = HealthCategory.Dummy;
                _health.destroyOnDeath = false;
            }
            _renderers = GetComponentsInChildren<Renderer>();
            _colliders = GetComponentsInChildren<Collider>();
            _mpb = new MaterialPropertyBlock();
        }

        void OnEnable()
        {
            if (_health == null) return;
            _health.Damaged += OnDamaged;
            _health.Died += OnDied;
        }

        void OnDisable()
        {
            if (_health == null) return;
            _health.Damaged -= OnDamaged;
            _health.Died -= OnDied;
        }

        void OnDamaged(DamageInfo info)
        {
            _flashUntil = Time.time + FlashSeconds;

            // T1.7 — attribute the hit to WHOEVER LANDED IT, not to whichever avatar
            // registered first. This read `RegistryOf<PlayerAvatar>.Items[0].motor.Speed`, so
            // the moment a second avatar existed — a bot, a remote player — the dummy's ski
            // gauge reported a stranger's speed for the local player's shot, which is a
            // readout that is silently wrong rather than absent.
            //
            // Still gated on the local avatar: this is a sandbox training gauge for the person
            // at the keyboard, and a bot's spinfusor hit is not their personal best.
            PlayerAvatar shooter = ShooterOf(info);
            if (shooter != null && shooter == LocalPlayerContext.Avatar && shooter.motor != null)
                MaxHitSpeed = Mathf.Max(MaxHitSpeed, shooter.motor.Speed);
        }

        /// <summary>
        /// The avatar behind a hit, or null when the damage came from a turret, an explosion
        /// with no owner, or anything else that is not a player. Mirrors
        /// <c>ProgressionHooks.IsPlayerKill</c>'s resolution: the source object may be the
        /// projectile, so the avatar is looked up through the parent chain.
        /// </summary>
        static PlayerAvatar ShooterOf(in DamageInfo info) =>
            info.source == null ? null : info.source.GetComponentInParent<PlayerAvatar>();

        void OnDied(Health victim, DamageInfo info)
        {
            SetVisible(false);
            if (_revive != null) StopCoroutine(_revive);
            _revive = StartCoroutine(ReviveRoutine());
        }

        IEnumerator ReviveRoutine()
        {
            yield return new WaitForSeconds(reviveDelay);
            _revive = null;
            if (_matchSuppressed) yield break; // match gate owns visibility now
            if (_health != null) _health.Repair(_health.maxHealth);
            SetVisible(true);
        }

        void SetVisible(bool visible)
        {
            foreach (var r in _renderers)
                if (r != null) r.enabled = visible;
            foreach (var c in _colliders)
                if (c != null) c.enabled = visible;
        }

        void Update()
        {
            UpdateMatchGate();
            if (_matchSuppressed) return;
            UpdateFlash();
            UpdatePatrol();
        }

        /// <summary>
        /// Practice dummies are forged into the Alpha yard as permanently
        /// Beta-team, self-reviving targets. During a live match every turret
        /// and bot farms them forever — endless kill-feed spam and splash that
        /// wrecks the base around them. While a match runs they go dark: hidden,
        /// colliders off, TargetableEntity disabled (which unregisters it from
        /// every acquisition sweep). Restored at full health when the match ends
        /// so the training loop still works between matches.
        /// </summary>
        void UpdateMatchGate()
        {
            _matchPoll -= Time.deltaTime;
            if (_matchPoll > 0f) return;
            _matchPoll = 0.5f;

            var director = MatchDirector.Instance;
            bool live = director != null && director.MatchRunning;
            if (live == _matchSuppressed) return;
            _matchSuppressed = live;

            if (live)
            {
                if (_revive != null)
                {
                    StopCoroutine(_revive);
                    _revive = null;
                }
                SetVisible(false);
                if (_targetable != null) _targetable.enabled = false;
            }
            else
            {
                if (_health != null) _health.Repair(_health.maxHealth);
                if (_targetable != null) _targetable.enabled = true;
                SetVisible(true);
            }
        }

        void UpdateFlash()
        {
            float remaining = _flashUntil - Time.time;
            if (remaining > 0f)
            {
                float k = Mathf.Clamp01(remaining / FlashSeconds);
                _mpb.SetColor(EmissiveColorId, FlashColor * (k * FlashIntensity));
                foreach (var r in _renderers)
                    if (r != null) r.SetPropertyBlock(_mpb);
                _flashApplied = true;
            }
            else if (_flashApplied)
            {
                _flashApplied = false;
                _mpb.SetColor(EmissiveColorId, Color.black);
                foreach (var r in _renderers)
                    if (r != null) r.SetPropertyBlock(_mpb);
            }
        }

        void UpdatePatrol()
        {
            if (patrolPoints == null || patrolPoints.Length < 2) return;
            if (_health != null && !_health.IsAlive) return;

            var target = patrolPoints[_patrolIndex];
            if (target == null) return;

            transform.position = Vector3.MoveTowards(
                transform.position, target.position, patrolSpeed * Time.deltaTime);

            if ((transform.position - target.position).sqrMagnitude < 0.25f)
            {
                int next = _patrolIndex + _patrolDir;
                if (next < 0 || next >= patrolPoints.Length)
                {
                    _patrolDir = -_patrolDir;
                    next = _patrolIndex + _patrolDir;
                }
                _patrolIndex = next;
            }
        }
    }
}
