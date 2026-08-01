using System;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Shared energy pool: jetpack, energy weapons, packs. One per avatar/vehicle/turret.
    /// </summary>
    public class EnergyPool : MonoBehaviour
    {
        public float capacity = 100f;
        public float regenPerSecond = 20f;
        [Tooltip("Seconds of no regen after the pool is fully emptied.")]
        public float emptyRegenDelay = 0.35f;
        [Tooltip("Seconds of no regen after any drain — jets/weapons fight the full drain rate.")]
        public float drainRegenDelay = 0.2f;

        public float Value { get; private set; }
        public float Fraction => capacity > 0f ? Value / capacity : 0f;
        public bool IsStarved => Value <= 0.01f;

        /// <summary>Multiplier applied to regen (Energy Pack sets 1.35).</summary>
        public float regenMultiplier = 1f;

        public event Action<float, float> Changed; // (value, capacity)

        float _regenBlockedUntil;

        void Awake() => Value = capacity;

        void Update()
        {
            if (Value < capacity && Time.time >= _regenBlockedUntil)
            {
                Value = Mathf.Min(capacity, Value + regenPerSecond * regenMultiplier * Time.deltaTime);
                Changed?.Invoke(Value, capacity);
            }
        }

        /// <summary>All-or-nothing drain (weapon shots). False if insufficient.</summary>
        public bool TryDrain(float amount)
        {
            if (Value < amount) return false;
            Value -= amount;
            BlockRegen(drainRegenDelay);
            if (Value <= 0.01f) MarkEmptied();
            Changed?.Invoke(Value, capacity);
            return true;
        }

        /// <summary>
        /// Partial drain (jetpack, beams): drains up to amount, returns the fraction
        /// actually available (0..1) so thrust can sputter out.
        /// </summary>
        public float DrainUpTo(float amount)
        {
            if (amount <= 0f) return 1f;
            float drained = Mathf.Min(Value, amount);
            Value -= drained;
            BlockRegen(drainRegenDelay);
            if (Value <= 0.01f) MarkEmptied();
            Changed?.Invoke(Value, capacity);
            return drained / amount;
        }

        /// <summary>External drain (ELF beam). Negative amounts restore energy.</summary>
        public void ForceDrain(float amount)
        {
            Value = Mathf.Clamp(Value - amount, 0f, capacity);
            if (amount > 0f) BlockRegen(drainRegenDelay);
            if (Value <= 0.01f) MarkEmptied();
            Changed?.Invoke(Value, capacity);
        }

        void BlockRegen(float seconds)
        {
            _regenBlockedUntil = Mathf.Max(_regenBlockedUntil, Time.time + seconds);
        }

        public void SetFull() { Value = capacity; Changed?.Invoke(Value, capacity); }

        void MarkEmptied()
        {
            Value = 0f;
            _regenBlockedUntil = Time.time + emptyRegenDelay;
        }
    }
}
