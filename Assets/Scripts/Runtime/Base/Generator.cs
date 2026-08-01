using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Base generator. Requires a Health sibling (forge sets destroyOnDeath=false so
    /// the generator stays in scene as disabled-repairable). Feeds PowerNetwork.
    /// </summary>
    [RequireComponent(typeof(Health))]
    public class Generator : MonoBehaviour
    {
        Health _health;

        public Team Team => _health != null ? _health.team : Team.Neutral;
        public bool IsOnline => _health != null && _health.IsAlive;

        void Awake()
        {
            _health = GetComponent<Health>();
        }

        void OnEnable()
        {
            if (_health == null) _health = GetComponent<Health>();
            if (_health != null)
            {
                _health.Died += OnDied;
                _health.Revived += OnRevived;
            }
            PowerNetwork.Register(this);
        }

        void OnDisable()
        {
            if (_health != null)
            {
                _health.Died -= OnDied;
                _health.Revived -= OnRevived;
            }
            PowerNetwork.Unregister(this);
        }

        void OnDied(Health health, DamageInfo info)
        {
            PowerNetwork.RaiseChanged(Team);
            GameEvents.Notify($"{health.displayName} destroyed");
        }

        void OnRevived(Health health)
        {
            PowerNetwork.RaiseChanged(Team);
            GameEvents.Notify($"{health.displayName} back online");
        }
    }
}
