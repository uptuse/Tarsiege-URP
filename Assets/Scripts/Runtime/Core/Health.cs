using System;
using UnityEngine;
using Tarsiege.Simulation;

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
        [SimField(SimFieldClass.SimConfig)]
        public float maxHealth = 100f;

        [SimField(SimFieldClass.SimState)]
        public Team team = Team.Neutral;

        [SimField(SimFieldClass.SimConfig)]
        public HealthCategory category = HealthCategory.Player;
        [Tooltip("Label used by the kill feed, e.g. 'Beta Sentry Turret'.")]
        [SimField(SimFieldClass.Presentation)]
        public string displayName = "";
        [Tooltip("If false, object stays in scene at 0 hp (disabled-repairable pattern).")]
        [SimField(SimFieldClass.SimConfig)]
        public bool destroyOnDeath = true;

        [field: SimField(SimFieldClass.SimState)]
        public float Current { get; private set; }

        /// <summary>
        /// C5: the tick this object crossed to zero, 0 while alive. Latched by the death
        /// transition, cleared by revive. Predicted freely — it rolls back.
        /// </summary>
        [SimField(SimFieldClass.SimState)]
        ulong _deathTick;

        /// <summary>
        /// C5: the tick authority committed the despawn, 0 until then. Authority only, at
        /// or before the confirmation frontier — which is what makes death reversible.
        /// </summary>
        [SimField(SimFieldClass.SimState)]
        ulong _despawnCommitTick;

        public SimTick DeathTick => new SimTick(_deathTick);
        public SimTick DespawnCommitTick => new SimTick(_despawnCommitTick);

        /// <summary>Whether the death transition has fired and not been revived.</summary>
        public bool IsDead => _deathTick != 0UL;

        /// <summary>
        /// STAYS `Current > 0f`, and must NOT become `!IsDead`. `Repair` raises Current
        /// above zero one frame before the revive threshold clears the death, so the two
        /// predicates deliberately disagree during that window; collapsing them silently
        /// changes revive behaviour on generators, switches and turrets, all of which
        /// subscribe to <see cref="Revived"/>.
        /// </summary>
        public bool IsAlive => Current > 0f;
        public float Fraction => maxHealth > 0f ? Current / maxHealth : 0f;

        /// <summary>Single-slot pre-damage modifier (e.g. shield pack). Returns modified info.</summary>
        [SimField(SimFieldClass.DerivedCache)]
        public Func<DamageInfo, DamageInfo> damageModifier;

        [field: SimField(SimFieldClass.Presentation)]
        public event Action<DamageInfo> Damaged;
        [field: SimField(SimFieldClass.Presentation)]
        public event Action<Health, DamageInfo> Died;
        [field: SimField(SimFieldClass.Presentation)]
        public event Action<Health> Revived;
        [field: SimField(SimFieldClass.Presentation)]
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
            if (category == HealthCategory.BaseObject && info.bonusVsStructures > 0f)
                info.amount *= 1f + info.bonusVsStructures;
            if (info.selfInflicted) info.amount *= 0.3f;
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

        /// <summary>
        /// PRESENTATION-SIDE REPLICATION SEAM (§C6). Applies an authoritative health value
        /// arriving from the server and raises the SAME events a local change would, so
        /// every existing listener — HUD, corpse handling, damage FX, alarms — works
        /// unmodified on a client that never computed the number itself.
        ///
        /// <para>It fires the TRANSITIONS, not just <see cref="Changed"/>: crossing to zero
        /// raises <see cref="Died"/> and crossing back raises <see cref="Revived"/>, because
        /// a listener that only ever hears "changed" cannot tell a scratch from a death.
        /// The <see cref="DamageInfo"/> it passes is deliberately empty — a replicated value
        /// carries no attacker, no direction and no damage type, and inventing them would be
        /// worse than saying nothing.</para>
        ///
        /// <para>NOTHING IN THE SIMULATION MAY READ THIS. The asmdef ladder already
        /// guarantees it (<c>Tarsiege.Simulation</c> cannot see this assembly) and no
        /// sim-side reader may be added: this is a display of the server's answer, never an
        /// input to anyone's authority.</para>
        /// </summary>
        public void ApplyReplicated(float current)
        {
            float clamped = Mathf.Clamp(current, 0f, maxHealth);
            bool wasAlive = IsAlive;
            if (Mathf.Approximately(clamped, Current)) return;

            Current = clamped;
            Changed?.Invoke(Current, maxHealth);

            if (wasAlive && !IsAlive) Died?.Invoke(this, default);
            else if (!wasAlive && IsAlive) Revived?.Invoke(this);
        }

        public void SetHealth(float value)
        {
            Current = Mathf.Clamp(value, 0f, maxHealth);
            Changed?.Invoke(Current, maxHealth);
        }

public HealthState CaptureSimulationState()
        {
            return new HealthState
            {
                Current = Current,
                Team = (byte)team,
                MaxHealthAtCapture = maxHealth,
                DeathTick = _deathTick,
                DespawnCommitTick = _despawnCommitTick
            };
        }

    

public void RestoreSimulationState(in HealthState state)
        {
            StateValidationResult validation = state.Validate();
            if (!validation.IsValid)
                throw new ArgumentException(
                    $"Invalid health state: {validation.Code}", nameof(state));
            if (BitConverter.SingleToInt32Bits(maxHealth) !=
                BitConverter.SingleToInt32Bits(state.MaxHealthAtCapture))
                throw new InvalidOperationException(
                    $"Health config mismatch: live max {maxHealth} differs from " +
                    $"capture max {state.MaxHealthAtCapture}.");

            Current = state.Current;
            team = (Team)state.Team;
            _deathTick = state.DeathTick;
            _despawnCommitTick = state.DespawnCommitTick;
        }
}
}
