using System;
using System.Collections.Generic;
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
    ///
    /// <para><b>Capacity bounds LIVE generations, not lifetime ones.</b> A slot whose
    /// generation has reached <see cref="LifecycleOrdinal.Despawn"/> is RETIRED: the
    /// generation is complete, the slot keeps answering for it, and the slot is the first
    /// thing reclaimed when a new identity needs one. Before that distinction existed the
    /// table only ever filled: every distinct <c>EntityId</c> that ever began — every
    /// projectile, every deployable, every avatar — held its slot for the life of the
    /// process, so a dedicated server was counting down to a hard refusal from the moment
    /// it booted. It reached zero mid-match and then refused EVERY subsequent identity,
    /// including a late joiner's avatar, which is a whole match killed by a bookkeeping
    /// array. Measured 2026-08-17: turret refusals within ~5 minutes, then a
    /// <c>RegisterAvatar</c> refusal and a fatally latched host.</para>
    ///
    /// <para><b>Reclaim never weakens the guard, because only COMPLETED generations are
    /// reclaimable.</b> A live generation — one that has not published its final state,
    /// finished its committed effects and authorized its own removal — is never evicted at
    /// any pressure, so an out-of-order emission is refused exactly as before and genuine
    /// exhaustion (more concurrently-live identities than the table can hold) still fails
    /// closed. What is given up under pressure is only MEMORY OF A FINISHED LIFE, and it is
    /// given up oldest-completed-first.</para>
    ///
    /// <para><b>A RESERVE, because fail-closed is not the same as fair.</b> Reclaim made the
    /// table survive a long match; it did not decide WHO loses when concurrent demand
    /// genuinely exceeds capacity, and the answer "whoever asked last" put a joining
    /// player's avatar in the same queue as a projectile. The costs are not comparable — a
    /// refused shot is one round, a refused avatar is a player's match — so
    /// <see cref="ReservedCapacity"/> slots are withheld from
    /// <see cref="LifecycleAdmission.Contended"/> callers entirely. Pooled content saturating
    /// the table can no longer be the reason a player cannot join. See
    /// <see cref="LifecycleAdmission"/> for why the caller declares this rather than the
    /// table inferring it.</para>
    ///
    /// <para><b>Every operation is O(1)</b>, and that is a load-bearing property rather than
    /// tidiness. The table is sized to the whole concurrently-live population (2 240 slots in
    /// the shipping composition), and a linear scan is walked once per begin and once per
    /// emitted ordinal — four full scans per projectile lifetime. At the worst credible
    /// spawn rate for 64 players (~770 authoritative spawns/s: 64 blasters at 4 Hz plus 128
    /// deployed clamp turrets at 4 Hz) that is ~6.9 million slot visits per second of pure
    /// pointer-chasing on the server's main thread, arriving at exactly the moment of peak
    /// load — the scan would have been most expensive precisely when the frame budget was
    /// tightest. A key index, a free-list and an intrusive least-recently-completed list
    /// remove it without changing a single decision the guard makes.</para>
    /// </summary>
    public sealed class LifecycleOrderingPolicy : IAuthoritativeLifecycleOrdering
    {
        /// <summary>
        /// Slots withheld from <see cref="LifecycleAdmission.Contended"/> callers in the
        /// shipping composition, and the arithmetic behind the number.
        ///
        /// <para>The reserve has to cover every identity that binds through the damage
        /// egress CONCURRENTLY, because those are the ones whose refusal is not recoverable:
        /// <b>64 avatars</b> (ADR-0004's roster figure, and
        /// <c>RelevanceSolver.PlayerCapacity</c>) plus <b>25 scene-authored healths</b>
        /// measured in the shipping sandbox — 6 turrets, 6 dummies, 3 sensor masts, 3
        /// inventory stations, 2 generators, 2 force fields, 1 vehicle station, 2 parked
        /// vehicles. That is 89 required today.</para>
        ///
        /// <para><b>128 for the map, not 25, because the map is generated and growing.</b>
        /// The sandbox is one base pair; a full CTF layout at the density the project's own
        /// world-scale note calls for is credibly three times this much scene furniture, and
        /// 128 leaves the reserve intact at five times today's count. <b>Deployables,
        /// vehicles and every other spawned health are deliberately NOT counted here</b>:
        /// they reach the egress on an entity the lifecycle backend already began, so
        /// <c>BindHealth</c> finds the slot and is idempotent — they consume backend
        /// capacity, never reserve. 64 + 128 = 192.</para>
        ///
        /// <para><b>What it buys, given the contended share provably cannot be exhausted
        /// today.</b> The unreserved share is sized to the backend's own instance array, so a
        /// contended caller runs out of pooled slots before it runs out of ordering slots and
        /// never feels the reserve at all. The reserve is therefore not load-bearing at this
        /// composition — it is load-bearing against the NEXT one. It converts "somebody did
        /// the arithmetic once, correctly" into an invariant the code enforces, so that a
        /// future pool resize, a second spawner, or an arithmetic error costs a dropped shot
        /// instead of a failed join. That is the whole reason to prefer it to a bigger
        /// number.</para>
        /// </summary>
        public const int ReservedIdentityCapacity = 192;

        struct Slot
        {
            public bool Occupied;
            public EntityId Entity;
            public uint Generation;
            public LifecycleOrdinal Last;

            /// <summary>
            /// Completion stamp: the value of <see cref="_completions"/> when this
            /// generation reached <see cref="LifecycleOrdinal.Despawn"/>. ZERO MEANS LIVE,
            /// and that sentinel is the whole eviction rule — a slot with a zero stamp is
            /// never a reclaim candidate.
            /// </summary>
            public ulong Completed;

            /// <summary>
            /// Intrusive links into the retired list, or −1. Meaningful only while
            /// <see cref="Completed"/> is nonzero. The list is what makes
            /// "least-recently-completed" an O(1) answer instead of a scan, and it carries
            /// the SAME order the scan computed — completion stamps ascend from head to
            /// tail because a slot is only ever appended at the tail, at the one moment it
            /// completes.
            /// </summary>
            public int RetiredPrev;
            public int RetiredNext;
        }

        readonly Slot[] _slots;

        /// <summary>
        /// Entity value → slot. The whole reason begin, emit and lookup are O(1). It holds
        /// LIVE and RETIRED slots alike, because a retired slot must still answer for its
        /// generation — that is what refuses a late emission on a finished life.
        /// </summary>
        readonly Dictionary<ulong, int> _index;

        /// <summary>Never-used slots, popped before anything is evicted.</summary>
        readonly int[] _free;
        int _freeCount;

        /// <summary>Least- and most-recently-completed retired slots, or −1.</summary>
        int _retiredHead = -1;
        int _retiredTail = -1;

        readonly int _reserved;
        int _liveCount;
        int _retiredCount;

        /// <summary>Monotonic completion counter. Never zero once it has moved.</summary>
        ulong _completions;

        /// <summary>Completed slots reused by a later identity. Diagnostic.</summary>
        long _reclaimed;

        /// <summary>Allocations refused because only reserved capacity remained. Diagnostic.</summary>
        long _contendedRefusals;

        /// <param name="reserved">
        /// Slots no <see cref="LifecycleAdmission.Contended"/> caller may allocate. Must
        /// leave at least one unreserved slot: a table that reserved everything would refuse
        /// the pooled content the session is mostly made of, which is a composition error
        /// worth failing on at construction rather than at the first shot fired.
        /// </param>
        public LifecycleOrderingPolicy(int capacity = 256, int reserved = 0)
        {
            if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));
            if (reserved < 0 || reserved >= capacity)
                throw new ArgumentOutOfRangeException(
                    nameof(reserved),
                    $"a reserve of {reserved} in a table of {capacity} leaves no contended " +
                    "capacity; pooled content would be refused from the first spawn");

            _slots = new Slot[capacity];
            _reserved = reserved;
            _index = new Dictionary<ulong, int>(capacity);
            _free = new int[capacity];

            // Reverse order so the first allocation takes slot 0 and the table fills the way
            // the scan used to fill it. Nothing depends on it; a diff of two traces does.
            for (int i = capacity - 1; i >= 0; i--) _free[_freeCount++] = i;
        }

        public int Capacity => _slots.Length;

        /// <summary>Slots no contended caller may allocate.</summary>
        public int ReservedCapacity => _reserved;

        /// <summary>
        /// Slots holding a generation that has NOT completed. This is the number capacity
        /// actually bounds, and the one a soak should watch: it is flat on a healthy
        /// server and monotonically rising on a leaking one.
        /// </summary>
        public int LiveCount => _liveCount;

        /// <summary>
        /// Slots remembering a COMPLETED generation. Reclaimable, oldest first.
        /// </summary>
        public int RetiredCount => _retiredCount;

        /// <summary>
        /// How many times a completed generation's slot was handed to a new identity.
        /// Zero on a session that never filled the table; steadily rising is the NORMAL
        /// state of a long-lived server and is what makes it steady-state rather than
        /// terminal. Diagnostic — nothing branches on it.
        /// </summary>
        public long ReclaimedCount => _reclaimed;

        /// <summary>
        /// Contended allocations refused while reserved capacity was still free. Nonzero
        /// means the reserve DID something: that many pooled spawns were dropped so that a
        /// join could not be. Diagnostic — nothing branches on it, but a soak that reports
        /// it has found the saturation this whole mechanism was sized against.
        /// </summary>
        public long ContendedRefusalCount => _contendedRefusals;

        /// <summary>
        /// Register a spawn generation. Repeating the active generation is idempotent.
        /// Reusing an identity is allowed only after its prior generation completed
        /// Despawn and the new generation is wrap-safely newer.
        ///
        /// <para><b>A slot already holding this identity wins outright</b>, before admission
        /// is even consulted — so a reuse still has to be wrap-safely newer than the
        /// generation that slot remembers, a stale one is still refused, and an identity that
        /// already holds a slot can never be refused for want of one. Only a genuinely NEW
        /// identity allocates, and then a free slot is preferred over evicting anybody.
        /// Eviction is the last resort and its victim is the LEAST-RECENTLY-COMPLETED
        /// generation, never a live one.</para>
        /// </summary>
        public bool TryBegin(EntityId entity, uint generation, out SimDiagnosticCode code) =>
            TryBegin(entity, generation, LifecycleAdmission.Contended, out code);

        public bool TryBegin(
            EntityId entity,
            uint generation,
            LifecycleAdmission admission,
            out SimDiagnosticCode code)
        {
            code = SimDiagnosticCode.None;
            if (generation == 0)
                return Reject(out code);

            if (_index.TryGetValue(entity.Value, out int held))
            {
                if (_slots[held].Generation == generation) return true;
                if (_slots[held].Last != LifecycleOrdinal.Despawn ||
                    !TickMath.IsAhead(generation, _slots[held].Generation))
                    return Reject(out code);

                // Live again, in the slot it already owned. This is a REUSE, not an
                // allocation: the table is no fuller after it than before, so the reserve
                // has nothing to protect here and admission is deliberately not consulted.
                UnlinkRetired(held);
                _slots[held].Generation = generation;
                _slots[held].Last = 0;
                _slots[held].Completed = 0UL;
                _retiredCount--;
                _liveCount++;
                return true;
            }

            // THE ADMISSION GATE, and it is on LIVE count rather than on occupancy —
            // capacity has always bounded live generations, and a retired slot standing in
            // the way of a join would be memory of a finished life outranking a player.
            int ceiling = _slots.Length -
                (admission == LifecycleAdmission.Reserved ? 0 : _reserved);
            if (_liveCount >= ceiling)
            {
                if (admission == LifecycleAdmission.Contended && _liveCount < _slots.Length)
                    _contendedRefusals++;
                return Reject(out code);
            }

            int target;
            if (_freeCount > 0)
            {
                target = _free[--_freeCount];
            }
            else if (_retiredHead >= 0)
            {
                target = _retiredHead;
                UnlinkRetired(target);
                _index.Remove(_slots[target].Entity.Value);
                _retiredCount--;
                _reclaimed++;
            }
            else
            {
                // Unreachable while the admission gate above holds — free + live + retired
                // is the whole array, so no free and no retired means live == capacity and
                // the gate already refused. Kept because "cannot happen" is a claim, and a
                // silent overwrite of a live generation is the one outcome this class exists
                // to prevent.
                return Reject(out code);
            }

            _slots[target] = new Slot
            {
                Occupied = true,
                Entity = entity,
                Generation = generation,
                Last = 0,
                Completed = 0UL,
                RetiredPrev = -1,
                RetiredNext = -1
            };
            _index[entity.Value] = target;
            _liveCount++;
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

            if (!_index.TryGetValue(entity.Value, out int i)) return Reject(out code);
            if (_slots[i].Generation != generation) return Reject(out code);

            LifecycleOrdinal last = _slots[i].Last;
            if (last == ordinal) return true;
            int expected = (int)last + 1;
            if ((int)ordinal != expected)
                return Reject(out code);
            _slots[i].Last = ordinal;

            // THE ONE PLACE A GENERATION BECOMES RECLAIMABLE. Despawn is the declared
            // end of the chain, so reaching it — and only reaching it, in order,
            // through this guard — is what retires the slot. The stamp is a completion
            // ORDER, not a clock: this class has no tick and must not invent one.
            if (ordinal == LifecycleOrdinal.Despawn)
            {
                _slots[i].Completed = NextCompletion();
                LinkRetired(i);
                _liveCount--;
                _retiredCount++;
            }
            return true;
        }

        /// <summary>
        /// Next completion stamp. Zero is the LIVE sentinel and is skipped on the wrap that
        /// a 64-bit counter will not reach — stated rather than assumed, because a stamp
        /// that wrapped to zero would make a completed generation look live and pin its
        /// slot forever, which is the bug this whole mechanism removes.
        /// </summary>
        ulong NextCompletion()
        {
            _completions = unchecked(_completions + 1UL);
            if (_completions == 0UL) _completions = 1UL;
            return _completions;
        }

        /// <summary>Append at the tail: completion stamps ascend head → tail by construction.</summary>
        void LinkRetired(int slot)
        {
            _slots[slot].RetiredPrev = _retiredTail;
            _slots[slot].RetiredNext = -1;
            if (_retiredTail >= 0) _slots[_retiredTail].RetiredNext = slot;
            else _retiredHead = slot;
            _retiredTail = slot;
        }

        /// <summary>
        /// Remove from the retired list. A no-op on a slot that is not in it, so the
        /// live-again path can call it without first asking.
        /// </summary>
        void UnlinkRetired(int slot)
        {
            int prev = _slots[slot].RetiredPrev;
            int next = _slots[slot].RetiredNext;
            if (prev >= 0) _slots[prev].RetiredNext = next; else if (_retiredHead == slot) _retiredHead = next;
            if (next >= 0) _slots[next].RetiredPrev = prev; else if (_retiredTail == slot) _retiredTail = prev;
            _slots[slot].RetiredPrev = -1;
            _slots[slot].RetiredNext = -1;
        }

        public bool TryGet(EntityId entity, out uint generation, out LifecycleOrdinal last)
        {
            if (_index.TryGetValue(entity.Value, out int i))
            {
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
        public bool TryBegin(EntityId entity, out SimDiagnosticCode code) =>
            TryBegin(entity, LifecycleAdmission.Contended, out code);

        public bool TryBegin(
            EntityId entity, LifecycleAdmission admission, out SimDiagnosticCode code)
        {
            if (_index.TryGetValue(entity.Value, out int i))
            {
                if (_slots[i].Last != LifecycleOrdinal.Despawn)
                {
                    code = SimDiagnosticCode.None;
                    return true;
                }

                uint next = unchecked(_slots[i].Generation + 1U);
                if (next == 0U) next = 1U;
                return TryBegin(entity, next, admission, out code);
            }

            return TryBegin(entity, 1U, admission, out code);
        }

        public bool TryEmitFinalState(EntityId entity, out SimDiagnosticCode code) =>
            TryEmitCurrent(entity, LifecycleOrdinal.FinalState, out code);

        public bool TryEmitCommittedEffects(EntityId entity, out SimDiagnosticCode code) =>
            TryEmitCurrent(entity, LifecycleOrdinal.CommittedEffects, out code);

        public bool TryEmitDespawn(EntityId entity, out SimDiagnosticCode code) =>
            TryEmitCurrent(entity, LifecycleOrdinal.Despawn, out code);

        /// <summary>
        /// Complete a live identity's chain because it left the world without a despawn.
        ///
        /// <para><b>It walks, it does not jump.</b> Every ordinal still owed is emitted in
        /// declared order through <see cref="TryEmit"/> — the same call, the same checks, the
        /// same refusals — so the retired slot this leaves behind is indistinguishable from
        /// one a real despawn left, and a later emission on that generation is refused
        /// exactly as it would have been. There is deliberately no path here that removes a
        /// slot, clears an ordinal, or accepts one out of turn: a "forget this identity"
        /// door would be able to erase an ordering violation in flight, which is the one
        /// thing this class exists to make impossible.</para>
        ///
        /// <para><b>Empty walk on an already-complete identity</b> — the player who
        /// disconnects in the same tick they die reaches a slot at <c>Despawn</c>, the loop
        /// runs zero times, and the answer is true. That is the double-fire guard, and it is
        /// structural rather than a flag somebody has to remember to check.</para>
        /// </summary>
        /// <returns>
        /// False, with <see cref="SimDiagnosticCode.DespawnOrderingViolation"/>, when the
        /// table holds no slot for this identity. Releasing something that never began is a
        /// caller defect and is reported as one; this method never invents a slot.
        /// </returns>
        public bool TryReleaseIdentity(EntityId entity, out SimDiagnosticCode code)
        {
            code = SimDiagnosticCode.None;
            if (!_index.TryGetValue(entity.Value, out int i)) return Reject(out code);

            uint generation = _slots[i].Generation;
            while (_slots[i].Last != LifecycleOrdinal.Despawn)
            {
                var next = (LifecycleOrdinal)((int)_slots[i].Last + 1);
                if (!TryEmit(entity, generation, next, out code)) return false;
            }
            return true;
        }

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
            if (_index.TryGetValue(entity.Value, out int i))
                return TryEmit(entity, _slots[i].Generation, ordinal, out code);

            return Reject(out code);
        }

        static bool Reject(out SimDiagnosticCode code)
        {
            code = SimDiagnosticCode.DespawnOrderingViolation;
            return false;
        }
    }
}
