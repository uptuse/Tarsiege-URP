using System;
using UnityEngine;

namespace Tarsiege
{
    public interface IDamageable
    {
        void ApplyDamage(in DamageInfo info);
    }

    public interface IImpulseReceiver
    {
        /// <summary>impulse in N·s applied at origin; receiver converts by its own mass.</summary>
        void AddImpulse(Vector3 impulseNs, Vector3 origin);
        float Mass { get; }
    }

    public enum HealthCategory
    {
        Player,
        BaseObject,
        Vehicle,
        Deployable,
        Dummy
    }

    public class Health : MonoBehaviour, IDamageable
    {
        public float maxHealth = 100f;
        public Team team = Team.Neutral;
        public HealthCategory category = HealthCategory.Player;
        [Tooltip("Label used by the kill feed, e.g. 'Beta Sentry Turret'.")]
        public string displayName = "";
        [Tooltip("If false, object stays in scene at 0 hp (disabled-repairable pattern).")]
        public bool destroyOnDeath = true;

        public float Current { get; private set; }
        public bool IsAlive => Current > 0f;
        public float Fraction => maxHealth > 0f ? Current / maxHealth : 0f;

        /// <summary>Single-slot pre-damage modifier (e.g. shield pack). Returns modified info.</summary>
        public Func<DamageInfo, DamageInfo> damageModifier;

        public event Action<DamageInfo> Damaged;
        public event Action<Health, DamageInfo> Died;
        public event Action<Health> Revived;
        public event Action<float, float> Changed; // (current, max)

        void Awake()
        {
            Current = maxHealth;
            if (string.IsNullOrEmpty(displayName)) displayName = gameObject.name;
        }

        void OnEnable() => RegistryOf<Health>.Register(this);
        void OnDisable() => RegistryOf<Health>.Unregister(this);

        public float TypeMultiplier(DamageType type)
        {
            switch (category)
            {
                case HealthCategory.BaseObject:
                    if (type == DamageType.Explosive) return 1.5f;
                    if (type == DamageType.Kinetic) return 0.5f;
                    return 1f;
                case HealthCategory.Vehicle:
                    return type == DamageType.Explosive ? 1.25f : 1f;
                default:
                    return 1f;
            }
        }

        public void ApplyDamage(in DamageInfo rawInfo)
        {
            var info = rawInfo;
            if (!IsAlive)
            {
                // Dead-but-repairable objects still take impulse-free hits silently.
                return;
            }
            info.amount *= TypeMultiplier(info.type);
            if (info.selfInflicted) info.amount *= 0.5f;
            if (damageModifier != null) info = damageModifier(info);

            Current = Mathf.Max(0f, Current - info.amount);
            Damaged?.Invoke(info);
            Changed?.Invoke(Current, maxHealth);

            bool lethal = Current <= 0f;
            if (!info.selfInflicted && IsPlayerSourced(info.source))
                GameEvents.RaiseDamageDealt(info.hitPoint, info.amount, lethal);

            if (lethal)
            {
                Died?.Invoke(this, info);
                GameEvents.RaiseObjectDestroyed(this, info);
                if (destroyOnDeath) Destroy(gameObject);
            }
        }

        /// <summary>True when the damage source is the local player, or a vehicle they occupy.</summary>
        static bool IsPlayerSourced(GameObject source)
        {
            if (source == null) return false;
            if (source.GetComponentInParent<PlayerAvatar>() != null) return true;

            // Piloted vehicle: the (hidden) avatar rides somewhere under the vehicle root.
            var avatars = RegistryOf<PlayerAvatar>.Items;
            for (int i = 0; i < avatars.Count; i++)
            {
                var a = avatars[i];
                if (a != null && a.transform.root == source.transform.root) return true;
            }
            return false;
        }

        /// <summary>Heal by amount; revives a dead-but-present object once past reviveThreshold fraction.</summary>
        public void Repair(float amount, float reviveThreshold = 0.2f)
        {
            bool wasDead = !IsAlive;
            Current = Mathf.Min(maxHealth, Current + amount);
            Changed?.Invoke(Current, maxHealth);
            if (wasDead && Fraction >= reviveThreshold)
                Revived?.Invoke(this);
        }

        public void SetHealth(float value)
        {
            Current = Mathf.Clamp(value, 0f, maxHealth);
            Changed?.Invoke(Current, maxHealth);
        }
    }
}
