using System;
using System.Collections.Generic;

namespace Tarsiege.Simulation
{
    /// <summary>
    /// The named deterministic streams of docs/MULTIPLAYER_DESIGN.md §C7.
    ///
    /// Values are part of the protocol: a stream's seed is derived from its number, so
    /// renumbering one changes every sequence it produces. Add new streams at the end,
    /// never renumber an existing one, and treat a change here as a content version
    /// change (§C8) exactly as §C7 requires of the algorithm itself.
    /// </summary>
    public enum RngStream : uint
    {
        Movement = 1,
        WeaponSpread = 2,
        ProjectilePresentation = 3,
        Ai = 4,
        WorldEvents = 5,
        Spawn = 6
    }

    /// <summary>
    /// Serializable RNG state. Two integers, nothing derived — this is the whole of a
    /// stream's position, so capturing it captures the counter that §C7 requires when a
    /// stream participates in prediction or replay.
    /// </summary>
    [Serializable]
    public struct RngState : IEquatable<RngState>
    {
        [SimField(SimFieldClass.SimState)]
        public ulong state;
        [SimField(SimFieldClass.SimState)]
        public ulong increment;

        public bool Equals(RngState other) =>
            state == other.state && increment == other.increment;

        public override bool Equals(object obj) => obj is RngState other && Equals(other);

        public override int GetHashCode() => (state ^ increment).GetHashCode();

        public override string ToString() => $"{state:x16}:{increment:x16}";
    }

    /// <summary>
    /// PCG-XSH-RR 64/32 — a fixed, specified, integer-only generator, per §C7.
    ///
    /// §C7 forbids <c>UnityEngine.Random</c> inside the simulation boundary and forbids
    /// <c>GetHashCode</c>, <c>System.Random</c> and string hashing for seed derivation,
    /// because all three are runtime- or platform-dependent. It also requires that the
    /// algorithm itself be specified rather than implied — "changing the RNG algorithm is
    /// a protocol and content version change." So the algorithm is named and versioned
    /// here (<see cref="AlgorithmVersion"/>), and every operation below is integer
    /// arithmetic with explicitly unchecked overflow. Nothing about the sequence depends
    /// on the platform's floating-point behaviour, JIT, or object layout.
    ///
    /// PCG rather than xorshift because it admits multiple independent sequences from one
    /// generator family: the odd <see cref="RngState.increment"/> selects the stream, so
    /// per-entity and per-action streams are genuinely distinct rather than the same
    /// sequence at different offsets, which is what §C7's "named streams ... seeded from
    /// match, entity, and action identity" needs.
    ///
    /// Deliberately free of <c>UnityEngine</c>: §C1 forbids the simulation assembly from
    /// referencing engine presentation types, and Phase A2 moves this file into
    /// <c>Tarsiege.Simulation</c> unchanged. Do not add a Unity dependency here.
    /// </summary>
    public struct DeterministicRng
    {
        /// <summary>
        /// Bump when the generator or the seed derivation changes. §C7: that is a protocol
        /// and content version change (§C8), not an implementation detail.
        /// </summary>
        public const uint AlgorithmVersion = 1;

        const ulong Multiplier = 6364136223846793005UL;

        // SplitMix64 constants. Used only for seed derivation, never for output.
        const ulong MixGamma = 0x9E3779B97F4A7C15UL;
        const ulong MixA = 0xBF58476D1CE4E5B9UL;
        const ulong MixB = 0x94D049BB133111EBUL;

        // Domain separators, so folding a zero entity id into a zero action id cannot
        // collide with the stream number alone.
        const ulong StreamSalt = 0x5851F42D4C957F2DUL;
        const ulong EntitySalt = 0x14057B7EF767814FUL;
        const ulong ActionSalt = 0x2545F4914F6CDD1DUL;
        const ulong SequenceSalt = 0x9E6C63D0676A9A99UL;

        [SimField(SimFieldClass.SimState)]
        ulong _state;
        [SimField(SimFieldClass.SimState)]
        ulong _increment; // always odd; selects the stream within the PCG family

        // ------------------------------------------------------------------ construction

        /// <summary>
        /// Seeds directly from a state/sequence pair. Prefer <see cref="ForStream"/> —
        /// this exists for tests and for restoring a captured stream.
        /// </summary>
        public DeterministicRng(ulong seed, ulong sequence)
        {
            _state = 0UL;
            _increment = (sequence << 1) | 1UL; // odd, per PCG
            Step();
            unchecked { _state += seed; }
            Step();
        }

        /// <summary>
        /// The §C7 constructor: a stream identified by match, stream name, entity and
        /// action. Every argument is an integer — no names, no paths, no hashes of
        /// either, because §C8 says identity is never a path or a name and §C7 says
        /// string hashing is never a seed.
        /// </summary>
        /// <param name="matchSeed">Per-match seed, frozen into <c>SimulationConfig</c> (§C8).</param>
        /// <param name="stream">Which named stream.</param>
        /// <param name="entityId">Stable entity id, or 0 for a match-global stream.</param>
        /// <param name="actionId">Action sequence / ordinal, or 0 when not per-action.</param>
        public static DeterministicRng ForStream(
            ulong matchSeed, RngStream stream, ulong entityId = 0UL, ulong actionId = 0UL)
        {
            ulong h = Mix(matchSeed);
            unchecked
            {
                h = Mix(h ^ (StreamSalt + (ulong)stream));
                h = Mix(h ^ (EntitySalt + entityId));
                h = Mix(h ^ (ActionSalt + actionId));
                return new DeterministicRng(h, Mix(h ^ SequenceSalt));
            }
        }

        /// <summary>
        /// SplitMix64 finalizer. Fixed algorithm, integer-only, defined overflow — the
        /// three properties §C7 demands of seed derivation.
        /// </summary>
        public static ulong Mix(ulong z)
        {
            unchecked
            {
                z += MixGamma;
                z = (z ^ (z >> 30)) * MixA;
                z = (z ^ (z >> 27)) * MixB;
                return z ^ (z >> 31);
            }
        }

        // ------------------------------------------------------------------ capture

        /// <summary>Captures the stream position. §C7: counters are captured.</summary>
        public RngState Capture() => new RngState { state = _state, increment = _increment };

        /// <summary>
        /// Restores a captured position. Forces the increment odd so a zeroed or
        /// corrupted record degrades to a valid stream rather than a generator that
        /// silently stops advancing.
        /// </summary>
        public void Restore(in RngState captured)
        {
            _state = captured.state;
            _increment = captured.increment | 1UL;
        }

        // ------------------------------------------------------------------ output

        /// <summary>
        /// One 32-bit draw. The output permutation is applied to the *pre*-advance state,
        /// which is what makes PCG's output independent of the LCG's low-bit weakness.
        /// </summary>
        public uint NextUInt()
        {
            ulong previous = _state;
            Step();
            unchecked
            {
                uint xorshifted = (uint)(((previous >> 18) ^ previous) >> 27);
                int rot = (int)(previous >> 59);
                return (xorshifted >> rot) | (xorshifted << ((-rot) & 31));
            }
        }

        /// <summary>
        /// Uniform in [0, bound). Rejection-sampled, so the distribution is exactly
        /// uniform rather than modulo-biased — bias here would be a real determinism
        /// hazard, since the rejection threshold is what makes the draw count a pure
        /// function of the sequence rather than of the bound's factorisation.
        /// Returns 0 for a bound of 0 or less.
        /// </summary>
        public uint NextUInt(uint bound)
        {
            if (bound == 0U) return 0U;
            unchecked
            {
                uint threshold = (uint)(-(int)bound) % bound;
                while (true)
                {
                    uint r = NextUInt();
                    if (r >= threshold) return r % bound;
                }
            }
        }

        /// <summary>Uniform in [minInclusive, maxExclusive). Returns min when the range is empty.</summary>
        public int NextInt(int minInclusive, int maxExclusive)
        {
            if (maxExclusive <= minInclusive) return minInclusive;
            unchecked
            {
                uint span = (uint)((long)maxExclusive - minInclusive);
                return (int)((long)minInclusive + NextUInt(span));
            }
        }

        /// <summary>
        /// Uniform in [0, 1). Built from the top 24 bits so the result is an exact
        /// integer multiple of 2^-24 — every value is exactly representable, so the
        /// conversion carries no rounding and cannot vary by platform.
        /// </summary>
        public float NextFloat01() => (NextUInt() >> 8) * (1.0f / 16777216.0f);

        /// <summary>Uniform in [min, max).</summary>
        public float NextFloat(float min, float max) => min + (max - min) * NextFloat01();

        /// <summary>Fair coin.</summary>
        public bool NextBool() => (NextUInt() & 1U) != 0U;

        /// <summary>
        /// In-place Fisher-Yates. Draw order is fixed (descending, one draw per step), so
        /// the permutation is a pure function of the stream position and the count.
        /// </summary>
        public void Shuffle<T>(IList<T> items)
        {
            if (items == null) return;
            for (int i = items.Count - 1; i > 0; i--)
            {
                int j = NextInt(0, i + 1);
                if (j == i) continue;
                (items[i], items[j]) = (items[j], items[i]);
            }
        }

        void Step()
        {
            unchecked { _state = _state * Multiplier + _increment; }
        }
    }
}
