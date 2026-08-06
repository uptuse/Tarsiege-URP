// C5 milestone 3 — G7, the bundle's named deliverable: splash damage that resolves in the
// same order on every peer.
//
// THE BUG THIS REMOVES. Explosion.Apply used to do:
//
//     Physics.OverlapSphere(...)                     // backend order, undefined
//     var targets = new Dictionary<Health, Entry>(); // hash order, undefined
//     foreach (var kv in targets) { ... ApplyDamage ... }
//
// Two undefined orderings feeding a mutation. Two peers with identical inputs can kill a
// DIFFERENT SET of players with one grenade, and nothing reports it — the damage numbers
// are right on both sides, only the order differs, and order decides who dies first when a
// chain reaction is involved. That is what makes it a determinism bug rather than a physics
// bug, and why the fix is a canonical order rather than a tolerance.
//
// WHAT THIS FILE IS: the pure selection + ordering + emission-order rules. Storage is
// CALLER-OWNED (finding F3).
// WHAT IT IS NOT: the damage arithmetic, the falloff curve, the LOS test or the impulse.
// Those stay in Explosion.cs. Moving them here would make this a rewrite of live combat
// maths and the diff unreviewable — and the numbers are not what is wrong.
//
// F3, in one sentence: Explosion.Apply is RE-ENTRANT through Health.Died ->
// VehicleRoot.OnDied -> a second explosion, so a static scratch buffer would be corrupted
// mid-blast by the blast it triggered. A caller-owned SplashTargetSet is a local; re-entry
// gets its own.

using System;

namespace Tarsiege.Simulation
{
    /// <summary>One selected splash target: what to damage, how far, and by which collider.</summary>
    public readonly struct SplashTarget
    {
        /// <summary>The damageable ENTITY, never a component reference (§C8: object identity is not cross-process identity).</summary>
        public readonly EntityId Entity;

        /// <summary>The nearest collider on that entity, for the impulse origin and the LOS ray.</summary>
        public readonly ulong ColliderId;

        /// <summary>Quantized through the SAME quantizer the casts use. The primary sort key.</summary>
        public readonly uint QuantizedDistance;

        /// <summary>The victim's team, read from its captured <see cref="HealthState.Team"/>.</summary>
        public readonly byte Team;

        public SplashTarget(EntityId entity, ulong colliderId, uint quantizedDistance, byte team)
        {
            if (entity.Value == 0UL) throw new ArgumentOutOfRangeException(nameof(entity));
            if (colliderId == 0UL) throw new ArgumentOutOfRangeException(nameof(colliderId));
            Entity = entity;
            ColliderId = colliderId;
            QuantizedDistance = quantizedDistance;
            Team = team;
        }
    }

    /// <summary>
    /// The §C6 comparator. Quantized distance ascending, then stable collider id ascending.
    ///
    /// <para>Both keys already exist on <c>SimQueryHit</c>, so C5 invents no quantization
    /// and cannot disagree with C2's <c>SimQueryOrdering</c>. The tie-break is not a
    /// nicety: a symmetric pair of walls at equal quantized distance is the ORDINARY case
    /// for splash, and without a stable secondary key those two targets swap order between
    /// peers whenever the backend feels like it.</para>
    /// </summary>
    public static class DamageOrdering
    {
        public static int Compare(in SplashTarget left, in SplashTarget right)
        {
            if (left.QuantizedDistance != right.QuantizedDistance)
                return left.QuantizedDistance < right.QuantizedDistance ? -1 : 1;
            if (left.ColliderId != right.ColliderId)
                return left.ColliderId < right.ColliderId ? -1 : 1;
            // Entity last: two colliders can share neither id nor entity, so reaching here
            // means the same collider twice, which the dedupe below has already prevented.
            if (left.Entity.Value != right.Entity.Value)
                return left.Entity.Value < right.Entity.Value ? -1 : 1;
            return 0;
        }
    }

    /// <summary>
    /// The selected, deduplicated, canonically ordered target set for one blast.
    ///
    /// <para><b>Caller-owned</b> (F3). Construct one per blast, on the stack of the caller
    /// that is applying it.</para>
    ///
    /// <para><b>Dedupe keeps the NEAREST collider per entity.</b> A player is several
    /// colliders; taking the first one the backend reports would make falloff depend on
    /// backend order, which is the bug wearing a different hat.</para>
    ///
    /// <para><b>Overflow is select-then-sort</b>, never first-k-seen: an insert past
    /// capacity evicts the canonically LARGEST retained element if the newcomer is
    /// smaller, so the retained set is always the k canonically-smallest. Truncating by
    /// arrival order would make an overflowing blast peer-dependent — the exact failure
    /// G7 exists to remove, reintroduced at the capacity boundary.</para>
    /// </summary>
    public sealed class SplashTargetSet
    {
        /// <summary>
        /// 32. Bound chosen so <c>perActionOrdinal</c> (ushort, +1 for the impact event)
        /// cannot wrap — see ProjectileEventIdentity. A larger blast is possible in
        /// principle; it overflows deterministically and reports, rather than silently
        /// widening a protocol bound.
        /// </summary>
        public const int DefaultCapacity = 32;

        [SimField(SimFieldClass.TickScratch)] readonly SplashTarget[] _targets;
        [SimField(SimFieldClass.TickScratch)] int _count;

        /// <summary>
        /// TickScratch, deliberately: it is a DIAGNOSTIC, never hashed and never
        /// replicated. A blast that clipped is worth reporting, but two peers whose
        /// buffers differ in size must not diverge because one of them counted an
        /// overflow — the retained SET is what has to match, and that is what the
        /// canonical order guarantees.
        /// </summary>
        [SimField(SimFieldClass.TickScratch)] int _overflowCount;

        public SplashTargetSet(int capacity = DefaultCapacity)
        {
            if (capacity < 1) throw new ArgumentOutOfRangeException(nameof(capacity));
            _targets = new SplashTarget[capacity];
        }

        public int Count => _count;
        public int Capacity => _targets.Length;

        /// <summary>Targets that did not fit. Non-zero means the blast was clipped — a metric, never a silence.</summary>
        public int OverflowCount => _overflowCount;

        public void Clear()
        {
            _count = 0;
            _overflowCount = 0;
        }

        /// <summary>
        /// Insert, dedupe by entity (keeping the nearer collider), and keep the array in
        /// canonical order at all times. Returns false when the target was dropped by
        /// overflow — which the caller counts, never ignores.
        /// </summary>
        public bool Insert(in SplashTarget candidate)
        {
            for (int i = 0; i < _count; i++)
            {
                if (_targets[i].Entity.Value != candidate.Entity.Value) continue;

                // Same entity: keep the canonically smaller of the two colliders. Using
                // the comparator rather than distance alone means the tie-break decides
                // ties here too, so dedupe and ordering can never disagree.
                if (DamageOrdering.Compare(candidate, _targets[i]) < 0)
                {
                    RemoveAt(i);
                    break;
                }
                return true;   // already hold the better collider for this entity
            }

            if (_count == _targets.Length)
            {
                if (DamageOrdering.Compare(candidate, _targets[_count - 1]) >= 0)
                {
                    _overflowCount++;
                    return false;
                }
                RemoveAt(_count - 1);      // evict the canonically largest
                _overflowCount++;
            }

            int insertAt = _count;
            for (int i = 0; i < _count; i++)
            {
                if (DamageOrdering.Compare(candidate, _targets[i]) >= 0) continue;
                insertAt = i;
                break;
            }
            for (int i = _count; i > insertAt; i--) _targets[i] = _targets[i - 1];
            _targets[insertAt] = candidate;
            _count++;
            return true;
        }

        void RemoveAt(int index)
        {
            for (int i = index; i < _count - 1; i++) _targets[i] = _targets[i + 1];
            _count--;
        }

        /// <summary>
        /// THE ONLY WAY OUT. There is no indexer and no ToArray, deliberately: the caller
        /// rule "splash damage MUST be emitted in canonical order, one pass" becomes
        /// structural rather than a comment somebody can forget. Emitting out of order
        /// would require writing different code, not just different order of calls.
        ///
        /// <para>[C2] The ordinal a target receives comes from the landed
        /// <c>EventOrdinalAllocator</c> and from nowhere else. The impact event is emitted
        /// first and consumes ordinal 0; each target in this walk then calls
        /// <c>TryNext</c> on the same (source, action) and receives 1..N. The walk's index
        /// is NOT the ordinal — it is an assertion that the allocator and the order agree
        /// (<c>Ordinal</c> below, Debug/test level only). Two sources for one number agree
        /// in every test and disagree the first time anything else emits into the same
        /// action.</para>
        /// </summary>
        public Enumerator GetEnumerator() => new Enumerator(this);

        public struct Enumerator
        {
            [SimField(SimFieldClass.SimConfig)] readonly SplashTargetSet _set;

            /// <summary>
            /// TickScratch: a walk position, alive for one blast and never captured. The
            /// A2-002 gate caught this one unclassified, which is the rule working — an
            /// unclassified mutable field in this assembly is exactly what it exists to
            /// stop, enumerator or not.
            /// </summary>
            [SimField(SimFieldClass.TickScratch)] int _index;

            internal Enumerator(SplashTargetSet set)
            {
                _set = set;
                _index = -1;
            }

            public SplashTarget Current => _set._targets[_index];

            /// <summary>
            /// [C2] ASSERTION ONLY — never written into a key. The expected allocator
            /// ordinal for the current target (index + 1, because the impact consumed 0).
            /// Compare it against what <c>TryNext</c> returned, under Debug/test builds;
            /// a mismatch means something else emitted into this action mid-walk, which
            /// is the exact condition the canonical-order rule exists to forbid.
            /// </summary>
            public ushort ExpectedOrdinal => (ushort)(_index + 1);

            public bool MoveNext() => ++_index < _set._count;
        }
    }

    /// <summary>
    /// Whether a splash target may be damaged by this blast. Pure, and separated from the
    /// set so the friendly-fire rule is one readable predicate rather than a condition
    /// buried in an insert loop.
    /// </summary>
    public static class SplashAdmission
    {
        /// <summary>
        /// §C6 friendly fire, decided from CAPTURED state.
        ///
        /// <para><paramref name="victimTeam"/> comes from <see cref="HealthState.Team"/> —
        /// the field the F21 merge kept precisely because this path reads it. Reading a
        /// live component's `team` here instead would make the decision depend on a Unity
        /// object at damage time rather than on captured state at tick time, and a rollback
        /// that restored a different team would not re-decide it.</para>
        ///
        /// <para>Neutral (0) is damageable by everyone: it is the authored default for
        /// world objects, not an alliance.</para>
        /// </summary>
        public static bool Admits(byte attackerTeam, byte victimTeam, bool selfInflicted)
        {
            if (selfInflicted) return true;                 // you may always hurt yourself
            if (victimTeam == 0 || attackerTeam == 0) return true;
            return attackerTeam != victimTeam;
        }
    }
}
