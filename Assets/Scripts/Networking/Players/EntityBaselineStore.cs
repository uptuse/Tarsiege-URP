using System;
using System.Collections.Generic;
using Tarsiege.Simulation;

namespace Tarsiege.Networking
{
    /// <summary>Bounded, already-decoded input for one complete entity baseline.</summary>
    public readonly struct EntityBaselineFullData
    {
        public readonly EntityId EntityId;
        public readonly uint Generation;
        public readonly uint AuthoritativeTick;
        public readonly ulong LayoutFingerprint;
        public readonly uint ArmourContentId;
        public readonly IReadOnlyList<uint> WeaponContentIds;
        public readonly IReadOnlyList<byte[]> ComponentPayloads;

        public EntityBaselineFullData(
            EntityId entityId,
            uint generation,
            uint authoritativeTick,
            ulong layoutFingerprint,
            uint armourContentId,
            IReadOnlyList<uint> weaponContentIds,
            IReadOnlyList<byte[]> componentPayloads)
        {
            EntityId = entityId;
            Generation = generation;
            AuthoritativeTick = authoritativeTick;
            LayoutFingerprint = layoutFingerprint;
            ArmourContentId = armourContentId;
            WeaponContentIds = weaponContentIds;
            ComponentPayloads = componentPayloads;
        }
    }

    /// <summary>
    /// Bounded sparse input. Payloads are in ascending component-index order for the set bits
    /// in <see cref="ComponentMask"/>.
    /// </summary>
    public readonly struct EntityBaselineDeltaData
    {
        public readonly EntityId EntityId;
        public readonly uint Generation;
        public readonly uint AuthoritativeTick;
        public readonly uint BaselineTick;
        public readonly ulong LayoutFingerprint;
        public readonly byte ComponentMask;
        public readonly IReadOnlyList<byte[]> ComponentPayloads;

        public EntityBaselineDeltaData(
            EntityId entityId,
            uint generation,
            uint authoritativeTick,
            uint baselineTick,
            ulong layoutFingerprint,
            byte componentMask,
            IReadOnlyList<byte[]> componentPayloads)
        {
            EntityId = entityId;
            Generation = generation;
            AuthoritativeTick = authoritativeTick;
            BaselineTick = baselineTick;
            LayoutFingerprint = layoutFingerprint;
            ComponentMask = componentMask;
            ComponentPayloads = componentPayloads;
        }
    }

    /// <summary>A coded staging result. Accepted repeats are idempotent and not republished.</summary>
    public readonly struct EntityBaselineStageResult
    {
        public readonly bool Accepted;
        public readonly bool Published;
        public readonly SimDiagnosticCode Code;

        EntityBaselineStageResult(bool accepted, bool published, SimDiagnosticCode code)
        {
            Accepted = accepted;
            Published = published;
            Code = code;
        }

        public bool Idempotent => Accepted && !Published;

        internal static EntityBaselineStageResult Publish() =>
            new EntityBaselineStageResult(true, true, SimDiagnosticCode.None);

        internal static EntityBaselineStageResult Repeat() =>
            new EntityBaselineStageResult(true, false, SimDiagnosticCode.None);

        internal static EntityBaselineStageResult Reject(SimDiagnosticCode code) =>
            new EntityBaselineStageResult(false, false, code);
    }

    /// <summary>
    /// Immutable public view of a staged baseline. Arrays passed to ingress and arrays returned
    /// by this view are copied, so callers cannot mutate the store around its atomic publish.
    /// </summary>
    public sealed class EntityBaselineSnapshot
    {
        readonly uint[] _weaponContentIds;
        readonly byte[][] _componentPayloads;

        internal EntityBaselineSnapshot(
            EntityId entityId,
            uint generation,
            uint fullBaselineTick,
            uint lastStateTick,
            ulong layoutFingerprint,
            uint armourContentId,
            uint[] weaponContentIds,
            byte[][] componentPayloads,
            bool takeOwnership)
        {
            EntityId = entityId;
            Generation = generation;
            FullBaselineTick = fullBaselineTick;
            LastStateTick = lastStateTick;
            LayoutFingerprint = layoutFingerprint;
            ArmourContentId = armourContentId;
            _weaponContentIds = takeOwnership ? weaponContentIds : Clone(weaponContentIds);
            _componentPayloads = takeOwnership ? componentPayloads : Clone(componentPayloads);
        }

        public EntityId EntityId { get; }
        public uint Generation { get; }
        public uint FullBaselineTick { get; }
        public uint LastStateTick { get; }
        public ulong LayoutFingerprint { get; }
        public uint ArmourContentId { get; }
        public int WeaponCount => _weaponContentIds.Length;
        public int ComponentCount => _componentPayloads.Length;

        public uint GetWeaponContentId(int index) => _weaponContentIds[index];

        public byte[] GetComponentPayload(int index) => Clone(_componentPayloads[index]);

        internal bool FullEquals(in EntityBaselineFullData full)
        {
            if (EntityId != full.EntityId || Generation != full.Generation ||
                FullBaselineTick != full.AuthoritativeTick ||
                LastStateTick != full.AuthoritativeTick ||
                LayoutFingerprint != full.LayoutFingerprint ||
                ArmourContentId != full.ArmourContentId ||
                full.WeaponContentIds == null || full.ComponentPayloads == null ||
                _weaponContentIds.Length != full.WeaponContentIds.Count ||
                _componentPayloads.Length != full.ComponentPayloads.Count)
                return false;

            for (int i = 0; i < _weaponContentIds.Length; i++)
                if (_weaponContentIds[i] != full.WeaponContentIds[i]) return false;
            for (int i = 0; i < _componentPayloads.Length; i++)
                if (!BytesEqual(_componentPayloads[i], full.ComponentPayloads[i])) return false;
            return true;
        }

        internal bool DeltaEquals(in EntityBaselineDeltaData delta)
        {
            int payloadIndex = 0;
            for (int component = 0; component < _componentPayloads.Length; component++)
            {
                if ((delta.ComponentMask & (1 << component)) == 0) continue;
                if (!BytesEqual(_componentPayloads[component], delta.ComponentPayloads[payloadIndex++]))
                    return false;
            }
            return true;
        }

        internal byte[][] CloneComponentPayloads() => Clone(_componentPayloads);

        internal uint[] CloneWeaponContentIds() => Clone(_weaponContentIds);

        static bool BytesEqual(byte[] left, byte[] right)
        {
            if (left == null || right == null || left.Length != right.Length) return false;
            for (int i = 0; i < left.Length; i++)
                if (left[i] != right[i]) return false;
            return true;
        }

        static byte[] Clone(byte[] source)
        {
            var copy = new byte[source.Length];
            Buffer.BlockCopy(source, 0, copy, 0, source.Length);
            return copy;
        }

        static uint[] Clone(uint[] source)
        {
            var copy = new uint[source.Length];
            Array.Copy(source, copy, source.Length);
            return copy;
        }

        static byte[][] Clone(byte[][] source)
        {
            var copy = new byte[source.Length][];
            for (int i = 0; i < source.Length; i++) copy[i] = Clone(source[i]);
            return copy;
        }
    }

    /// <summary>
    /// Fixed-capacity, latest-generation/latest-tick baseline storage. Every candidate is fully
    /// validated and copied before the occupied slot reference is replaced, so rejection cannot
    /// partially mutate live state.
    /// </summary>
    public sealed class EntityBaselineStore
    {
        sealed class Slot
        {
            public EntityId EntityId;
            public EntityBaselineSnapshot Snapshot;
        }

        readonly Slot[] _slots;
        readonly int[] _componentSizes;
        readonly byte _validComponentMask;

        public EntityBaselineStore(int capacity, IReadOnlyList<int> componentSizes)
        {
            if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));
            if (componentSizes == null) throw new ArgumentNullException(nameof(componentSizes));
            if (componentSizes.Count == 0 || componentSizes.Count > 8)
                throw new ArgumentOutOfRangeException(nameof(componentSizes));

            _slots = new Slot[capacity];
            for (int i = 0; i < _slots.Length; i++) _slots[i] = new Slot();

            _componentSizes = new int[componentSizes.Count];
            for (int i = 0; i < componentSizes.Count; i++)
            {
                if (componentSizes[i] <= 0)
                    throw new ArgumentOutOfRangeException(nameof(componentSizes));
                _componentSizes[i] = componentSizes[i];
            }
            _validComponentMask = (byte)((1 << componentSizes.Count) - 1);
        }

        public int Capacity => _slots.Length;
        public int ComponentCount => _componentSizes.Length;

        public bool TryGet(EntityId entityId, out EntityBaselineSnapshot snapshot)
        {
            int slotIndex = Find(entityId);
            if (slotIndex < 0)
            {
                snapshot = null;
                return false;
            }

            EntityBaselineSnapshot stored = _slots[slotIndex].Snapshot;
            snapshot = new EntityBaselineSnapshot(
                stored.EntityId, stored.Generation, stored.FullBaselineTick, stored.LastStateTick,
                stored.LayoutFingerprint, stored.ArmourContentId,
                stored.CloneWeaponContentIds(), stored.CloneComponentPayloads(), takeOwnership: true);
            return true;
        }

        public EntityBaselineStageResult TryStageFull(in EntityBaselineFullData full)
        {
            if (!ValidateFull(full))
                return EntityBaselineStageResult.Reject(SimDiagnosticCode.BaselineInvalid);

            int slotIndex = Find(full.EntityId);
            EntityBaselineSnapshot previous = slotIndex >= 0 ? _slots[slotIndex].Snapshot : null;
            if (previous != null)
            {
                int generationDistance = TickMath.Distance(full.Generation, previous.Generation);
                if (generationDistance == int.MinValue || generationDistance < 0)
                    return EntityBaselineStageResult.Reject(SimDiagnosticCode.BaselineInvalid);

                if (generationDistance == 0)
                {
                    int tickDistance = TickMath.Distance(full.AuthoritativeTick, previous.LastStateTick);
                    if (tickDistance == int.MinValue || tickDistance < 0)
                        return EntityBaselineStageResult.Reject(SimDiagnosticCode.BaselineInvalid);
                    if (tickDistance == 0)
                        return previous.FullEquals(full)
                            ? EntityBaselineStageResult.Repeat()
                            : EntityBaselineStageResult.Reject(SimDiagnosticCode.BaselineInvalid);
                }
            }
            else
            {
                slotIndex = FindEmpty();
                if (slotIndex < 0)
                    return EntityBaselineStageResult.Reject(SimDiagnosticCode.BaselineInvalid);
            }

            uint[] weapons = CopyWeapons(full.WeaponContentIds);
            byte[][] components = CopyComponents(full.ComponentPayloads);
            var candidate = new EntityBaselineSnapshot(
                full.EntityId, full.Generation, full.AuthoritativeTick, full.AuthoritativeTick,
                full.LayoutFingerprint, full.ArmourContentId, weapons, components, takeOwnership: true);

            _slots[slotIndex].EntityId = full.EntityId;
            _slots[slotIndex].Snapshot = candidate;
            return EntityBaselineStageResult.Publish();
        }

        public EntityBaselineStageResult TryStageDelta(
            in EntityBaselineDeltaData delta,
            uint latestAllowedTick)
        {
            int slotIndex = Find(delta.EntityId);
            if (slotIndex < 0)
                return EntityBaselineStageResult.Reject(SimDiagnosticCode.BaselineMissing);
            if (!ValidateDeltaShape(delta))
                return EntityBaselineStageResult.Reject(SimDiagnosticCode.BaselineInvalid);

            EntityBaselineSnapshot previous = _slots[slotIndex].Snapshot;
            if (delta.Generation != previous.Generation ||
                delta.LayoutFingerprint != previous.LayoutFingerprint ||
                delta.BaselineTick != previous.FullBaselineTick)
                return EntityBaselineStageResult.Reject(SimDiagnosticCode.BaselineInvalid);

            int allowedDistance = TickMath.Distance(delta.AuthoritativeTick, latestAllowedTick);
            int stateDistance = TickMath.Distance(delta.AuthoritativeTick, previous.LastStateTick);
            if (allowedDistance == int.MinValue || allowedDistance > 0 ||
                stateDistance == int.MinValue || stateDistance < 0)
                return EntityBaselineStageResult.Reject(SimDiagnosticCode.BaselineInvalid);
            if (stateDistance == 0)
                return previous.DeltaEquals(delta)
                    ? EntityBaselineStageResult.Repeat()
                    : EntityBaselineStageResult.Reject(SimDiagnosticCode.BaselineInvalid);

            byte[][] merged = previous.CloneComponentPayloads();
            int payloadIndex = 0;
            for (int component = 0; component < merged.Length; component++)
            {
                if ((delta.ComponentMask & (1 << component)) == 0) continue;
                merged[component] = Clone(delta.ComponentPayloads[payloadIndex++]);
            }

            var candidate = new EntityBaselineSnapshot(
                previous.EntityId, previous.Generation, previous.FullBaselineTick,
                delta.AuthoritativeTick, previous.LayoutFingerprint, previous.ArmourContentId,
                previous.CloneWeaponContentIds(), merged, takeOwnership: true);
            _slots[slotIndex].Snapshot = candidate;
            return EntityBaselineStageResult.Publish();
        }

        bool ValidateFull(in EntityBaselineFullData full)
        {
            if (full.EntityId.Value == 0 || full.Generation == 0 ||
                full.LayoutFingerprint == 0 || full.ArmourContentId == 0 ||
                full.WeaponContentIds == null || full.WeaponContentIds.Count > 4 ||
                full.ComponentPayloads == null ||
                full.ComponentPayloads.Count != _componentSizes.Length)
                return false;

            for (int i = 0; i < full.WeaponContentIds.Count; i++)
                if (full.WeaponContentIds[i] == 0) return false;
            for (int i = 0; i < _componentSizes.Length; i++)
                if (full.ComponentPayloads[i] == null ||
                    full.ComponentPayloads[i].Length != _componentSizes[i]) return false;
            return true;
        }

        bool ValidateDeltaShape(in EntityBaselineDeltaData delta)
        {
            if (delta.EntityId.Value == 0 || delta.Generation == 0 ||
                delta.LayoutFingerprint == 0 || delta.ComponentMask == 0 ||
                (delta.ComponentMask & ~_validComponentMask) != 0 ||
                delta.ComponentPayloads == null)
                return false;

            int payloadIndex = 0;
            for (int component = 0; component < _componentSizes.Length; component++)
            {
                if ((delta.ComponentMask & (1 << component)) == 0) continue;
                if (payloadIndex >= delta.ComponentPayloads.Count ||
                    delta.ComponentPayloads[payloadIndex] == null ||
                    delta.ComponentPayloads[payloadIndex].Length != _componentSizes[component])
                    return false;
                payloadIndex++;
            }
            return payloadIndex == delta.ComponentPayloads.Count;
        }

        int Find(EntityId entityId)
        {
            if (entityId.Value == 0) return -1;
            for (int i = 0; i < _slots.Length; i++)
                if (_slots[i].Snapshot != null && _slots[i].EntityId == entityId) return i;
            return -1;
        }

        int FindEmpty()
        {
            for (int i = 0; i < _slots.Length; i++)
                if (_slots[i].Snapshot == null) return i;
            return -1;
        }

        static uint[] CopyWeapons(IReadOnlyList<uint> source)
        {
            var copy = new uint[source.Count];
            for (int i = 0; i < copy.Length; i++) copy[i] = source[i];
            return copy;
        }

        static byte[][] CopyComponents(IReadOnlyList<byte[]> source)
        {
            var copy = new byte[source.Count][];
            for (int i = 0; i < copy.Length; i++) copy[i] = Clone(source[i]);
            return copy;
        }

        static byte[] Clone(byte[] source)
        {
            var copy = new byte[source.Length];
            Buffer.BlockCopy(source, 0, copy, 0, source.Length);
            return copy;
        }
    }
}
