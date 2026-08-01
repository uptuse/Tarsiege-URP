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
        Renderer[] _renderers;
        Collider[] _colliders;
        MaterialPropertyBlock _mpb;
        float _flashUntil = -999f;
        bool _flashApplied;
        int _patrolIndex;
        int _patrolDir = 1;
        Coroutine _revive;

        void Awake()
        {
            _health = GetComponent<Health>();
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
            var players = RegistryOf<PlayerAvatar>.Items;
            if (players.Count > 0 && players[0] != null && players[0].motor != null)
                MaxHitSpeed = Mathf.Max(MaxHitSpeed, players[0].motor.Speed);
        }

        void OnDied(Health victim, DamageInfo info)
        {
            SetVisible(false);
            if (_revive != null) StopCoroutine(_revive);
            _revive = StartCoroutine(ReviveRoutine());
        }

        IEnumerator ReviveRoutine()
        {
            yield return new WaitForSeconds(reviveDelay);
            if (_health != null) _health.Repair(_health.maxHealth);
            SetVisible(true);
            _revive = null;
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
            UpdateFlash();
            UpdatePatrol();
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
