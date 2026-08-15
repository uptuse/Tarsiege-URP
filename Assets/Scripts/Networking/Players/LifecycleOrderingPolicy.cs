using System;
using Tarsiege.Simulation;

namespace Tarsiege.Networking
{
    /// <summary>Protocol-visible lifecycle order. Append only; never renumber.</summary>
    public enum LifecycleOrdinal : byte
    {
        FinalState = 1,
        CommittedEffects = 2,
        Despawn = 3
    }

    /// <summary>
    /// Fixed-capacity, fail-closed D-8 ordering guard. It validates emission order;
    /// it never silently buffers or reorders a caller's effects.
    /// </summary>
    public sealed class LifecycleOrderingPolicy : IAuthoritativeLifecycleOrdering
    {
        struct Slot
        {
            public bool Occupied;
            public EntityId Entity;
            public uint Generation;
            public LifecycleOrdinal Last;
        }

        readonly Slot[] _slots;

        public LifecycleOrderingPolicy(int capacity = 256)
        {
            if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));
            _slots = new Slot[capacity];
        }

        public int Capacity => _slots.Length;

        /// <summary>
        /// Register a spawn generation. Repeating the active generation is idempotent.
        /// Reusing an identity is allowed only after its prior generation completed
        /// Despawn and the new generation is wrap-safely newer.
        /// </summary>
        public bool TryBegin(EntityId entity, uint generation, out SimDiagnosticCode code)
        {
            code = SimDiagnosticCode.None;
            if (generation == 0)
                return Reject(out code);

            int empty = -1;
            for (int i = 0; i < _slots.Length; i++)
            {
                if (!_slots[i].Occupied)
                {
                    if (empty < 0) empty = i;
                    continue;
                }
                if (_slots[i].Entity != entity) continue;
                if (_slots[i].Generation == generation) return true;
                if (_slots[i].Last != LifecycleOrdinal.Despawn ||
                    !TickMath.IsAhead(generation, _slots[i].Generation))
                    return Reject(out code);
                _slots[i].Generation = generation;
                _slots[i].Last = 0;
                return true;
            }

            if (empty < 0) return Reject(out code);
            _slots[empty] = new Slot
            {
                Occupied = true,
                Entity = entity,
                Generation = generation,
                Last = 0
            };
            return true;
        }

        /// <summary>
        /// Accept the exact next ordinal, or an exact repeat idempotently. A gap,
        /// regression, unknown generation, or value outside the declared enum is a
        /// named violation and leaves the slot unchanged.
        /// </summary>
        public bool TryEmit(EntityId entity, uint generation, LifecycleOrdinal ordinal,
            out SimDiagnosticCode code)
        {
            code = SimDiagnosticCode.None;
            if (ordinal < LifecycleOrdinal.FinalState || ordinal > LifecycleOrdinal.Despawn)
                return Reject(out code);

            for (int i = 0; i < _slots.Length; i++)
            {
                if (!_slots[i].Occupied || _slots[i].Entity != entity ||
                    _slots[i].Generation != generation)
                    continue;

                LifecycleOrdinal last = _slots[i].Last;
                if (last == ordinal) return true;
                int expected = (int)last + 1;
                if ((int)ordinal != expected)
                    return Reject(out code);
                _slots[i].Last = ordinal;
                return true;
            }
            return Reject(out code);
        }

        public bool TryGet(EntityId entity, out uint generation, out LifecycleOrdinal last)
        {
            for (int i = 0; i < _slots.Length; i++)
            {
                if (!_slots[i].Occupied || _slots[i].Entity != entity) continue;
                generation = _slots[i].Generation;
                last = _slots[i].Last;
                return true;
            }
            generation = 0;
            last = 0;
            return false;
        }

        /// <summary>
        /// Production registration overload. Rebinding an active generation is
        /// idempotent; reuse after a completed despawn advances the generation.
        /// </summary>
        public bool TryBegin(EntityId entity, out SimDiagnosticCode code)
        {
            for (int i = 0; i < _slots.Length; i++)
            {
                if (!_slots[i].Occupied || _slots[i].Entity != entity) continue;
                if (_slots[i].Last != LifecycleOrdinal.Despawn)
                {
                    code = SimDiagnosticCode.None;
                    return true;
                }

                uint next = unchecked(_slots[i].Generation + 1U);
                if (next == 0U) next = 1U;
                return TryBegin(entity, next, out code);
            }

            return TryBegin(entity, 1U, out code);
        }

        public bool TryEmitFinalState(EntityId entity, out SimDiagnosticCode code) =>
            TryEmitCurrent(entity, LifecycleOrdinal.FinalState, out code);

        public bool TryEmitCommittedEffects(EntityId entity, out SimDiagnosticCode code) =>
            TryEmitCurrent(entity, LifecycleOrdinal.CommittedEffects, out code);

        public bool TryEmitDespawn(EntityId entity, out SimDiagnosticCode code) =>
            TryEmitCurrent(entity, LifecycleOrdinal.Despawn, out code);

        public bool TryGetCurrent(EntityId entity, out uint generation, out byte ordinal)
        {
            bool found = TryGet(entity, out generation, out LifecycleOrdinal last);
            ordinal = (byte)last;
            return found;
        }

        bool TryEmitCurrent(
            EntityId entity,
            LifecycleOrdinal ordinal,
            out SimDiagnosticCode code)
        {
            for (int i = 0; i < _slots.Length; i++)
            {
                if (!_slots[i].Occupied || _slots[i].Entity != entity) continue;
                return TryEmit(entity, _slots[i].Generation, ordinal, out code);
            }

            return Reject(out code);
        }

        static bool Reject(out SimDiagnosticCode code)
        {
            code = SimDiagnosticCode.DespawnOrderingViolation;
            return false;
        }
    }
}
