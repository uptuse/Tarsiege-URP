using System.Collections.Generic;
using NUnit.Framework;
using Tarsiege;
using Tarsiege.Simulation;

namespace Tarsiege.Tests
{
    /// <summary>
    /// Locks the §C7 generator down.
    ///
    /// The golden vectors below are the point of this file. §C7 says the RNG algorithm is
    /// part of the protocol and that changing it is a content and protocol version change
    /// (§C8) — which is only enforceable if a change is *detectable*. Without fixed
    /// vectors, swapping the multiplier or reordering the seed derivation would silently
    /// desynchronise two builds that both believe they are compatible.
    ///
    /// So: if a vector below fails, the generator changed. That is not automatically a bug,
    /// but it is never a free change. Bump
    /// <see cref="DeterministicRng.AlgorithmVersion"/>, regenerate these, and treat it as a
    /// protocol break.
    /// </summary>
    public class DeterministicRngTests
    {
        static uint[] Take(DeterministicRng rng, int count)
        {
            var result = new uint[count];
            for (int i = 0; i < count; i++) result[i] = rng.NextUInt();
            return result;
        }

        // ------------------------------------------------------------------ golden vectors

        [Test]
        public void GoldenVector_DirectSeed()
        {
            var rng = new DeterministicRng(1UL, 1UL);
            Assert.That(Take(rng, 6), Is.EqualTo(new[]
            {
                3380776849u, 361947764u, 3223725655u, 2781001427u, 2944471638u, 1813784697u
            }), "PCG-XSH-RR 64/32 output changed — see the note at the top of this file.");
        }

        [Test]
        public void GoldenVector_SpawnStream()
        {
            var rng = DeterministicRng.ForStream(0UL, RngStream.Spawn);
            Assert.That(Take(rng, 6), Is.EqualTo(new[]
            {
                1248223834u, 3857261806u, 4235995398u, 1255016023u, 466747050u, 2673518004u
            }), "Seed derivation for the spawn stream changed — this is a protocol break (§C8).");
        }

        [Test]
        public void GoldenVector_MovementStream()
        {
            var rng = DeterministicRng.ForStream(0x5EED7A251E6EUL, RngStream.Movement);
            Assert.That(Take(rng, 6), Is.EqualTo(new[]
            {
                1243316941u, 3735088894u, 1878703119u, 2565635574u, 536143527u, 3290815397u
            }));
        }

        [Test]
        public void GoldenVector_Shuffle()
        {
            var items = new List<int> { 0, 1, 2, 3, 4, 5, 6, 7 };
            DeterministicRng.ForStream(0UL, RngStream.Spawn).Shuffle(items);

            // Fisher-Yates draw order is part of the contract too: SpawnAllocator's
            // selection order is this permutation, so a change here relocates every spawn.
            Assert.That(items, Is.EqualTo(new[] { 4, 1, 5, 7, 3, 0, 6, 2 }));
        }

        [Test]
        public void GoldenVector_BoundedDraws()
        {
            var rng = DeterministicRng.ForStream(0UL, RngStream.Spawn);
            var drawn = new int[8];
            for (int i = 0; i < drawn.Length; i++) drawn[i] = rng.NextInt(0, 4);

            Assert.That(drawn, Is.EqualTo(new[] { 2, 2, 2, 3, 2, 0, 1, 2 }),
                "Rejection sampling changed — bounded draws are not a pure function of the "
                + "raw sequence any more.");
        }

        // ------------------------------------------------------------------ properties

        [Test]
        public void SameKey_ProducesSameSequence()
        {
            var a = DeterministicRng.ForStream(42UL, RngStream.Spawn, 1UL, 7UL);
            var b = DeterministicRng.ForStream(42UL, RngStream.Spawn, 1UL, 7UL);
            Assert.That(Take(a, 32), Is.EqualTo(Take(b, 32)));
        }

        [Test]
        public void DifferentStreams_Diverge()
        {
            uint[] movement = Take(DeterministicRng.ForStream(99UL, RngStream.Movement), 16);
            uint[] spawn = Take(DeterministicRng.ForStream(99UL, RngStream.Spawn), 16);
            Assert.That(spawn, Is.Not.EqualTo(movement),
                "Named streams must be independent, not the same sequence at an offset.");
        }

        [Test]
        public void DifferentEntities_Diverge()
        {
            uint[] first = Take(DeterministicRng.ForStream(7UL, RngStream.Spawn, 1UL), 16);
            uint[] second = Take(DeterministicRng.ForStream(7UL, RngStream.Spawn, 2UL), 16);
            Assert.That(second, Is.Not.EqualTo(first));
        }

        [Test]
        public void DifferentActions_Diverge()
        {
            uint[] first = Take(DeterministicRng.ForStream(7UL, RngStream.Spawn, 0UL, 1UL), 16);
            uint[] second = Take(DeterministicRng.ForStream(7UL, RngStream.Spawn, 0UL, 2UL), 16);
            Assert.That(second, Is.Not.EqualTo(first));
        }

        [Test]
        public void CaptureRestore_ResumesTheSameSequence()
        {
            var rng = DeterministicRng.ForStream(5UL, RngStream.WorldEvents);
            Take(rng, 11); // advance to a non-trivial position

            RngState saved = rng.Capture();
            uint[] expected = Take(rng, 8);

            rng.Restore(saved);
            Assert.That(Take(rng, 8), Is.EqualTo(expected),
                "§C7 requires stream counters to be capturable; a restore that does not "
                + "resume the exact sequence cannot support replay.");
        }

        [Test]
        public void Restore_ForcesOddIncrement()
        {
            // A zeroed or truncated record must degrade to a valid stream rather than to a
            // generator whose state stops advancing.
            var rng = new DeterministicRng(3UL, 3UL);
            rng.Restore(new RngState { state = 123UL, increment = 0UL });

            uint[] drawn = Take(rng, 4);
            Assert.That(drawn[0], Is.Not.EqualTo(drawn[1]).Or.Not.EqualTo(drawn[2]));
        }

        [Test]
        public void NextInt_StaysInRange_AndCoversIt()
        {
            var rng = DeterministicRng.ForStream(1UL, RngStream.Ai);
            var seen = new HashSet<int>();
            for (int i = 0; i < 4000; i++)
            {
                int v = rng.NextInt(-3, 5);
                Assert.That(v, Is.InRange(-3, 4));
                seen.Add(v);
            }
            Assert.That(seen.Count, Is.EqualTo(8), "Every value in the range should occur.");
        }

        [Test]
        public void NextInt_EmptyRange_ReturnsMinimum()
        {
            var rng = DeterministicRng.ForStream(1UL, RngStream.Ai);
            Assert.That(rng.NextInt(5, 5), Is.EqualTo(5));
            Assert.That(rng.NextInt(5, 2), Is.EqualTo(5));
        }

        [Test]
        public void NextFloat01_IsHalfOpenUnitInterval()
        {
            var rng = DeterministicRng.ForStream(2UL, RngStream.ProjectilePresentation);
            for (int i = 0; i < 4000; i++)
            {
                float v = rng.NextFloat01();
                Assert.That(v, Is.GreaterThanOrEqualTo(0f).And.LessThan(1f));
            }
        }

        [Test]
        public void BoundedDraws_AreNotModuloBiased()
        {
            // 3 does not divide 2^32, so a naive `% bound` would over-represent the low
            // buckets. The rejection loop is what removes that, and the bias it removes is
            // small — hence a large sample and a tolerance rather than an exact count.
            const int samples = 120000;
            var counts = new int[3];
            var rng = DeterministicRng.ForStream(11UL, RngStream.WeaponSpread);
            for (int i = 0; i < samples; i++) counts[rng.NextInt(0, 3)]++;

            int expected = samples / 3;
            foreach (int c in counts)
                Assert.That(c, Is.EqualTo(expected).Within(expected * 0.02f));
        }

        [Test]
        public void Shuffle_IsAPermutation()
        {
            var items = new List<int>();
            for (int i = 0; i < 64; i++) items.Add(i);

            DeterministicRng.ForStream(3UL, RngStream.Spawn).Shuffle(items);

            items.Sort();
            for (int i = 0; i < 64; i++)
                Assert.That(items[i], Is.EqualTo(i), "Shuffle lost or duplicated an element.");
        }

        [Test]
        public void Shuffle_ToleratesNullAndTrivialInput()
        {
            var rng = DeterministicRng.ForStream(4UL, RngStream.Spawn);
            Assert.DoesNotThrow(() => rng.Shuffle<int>(null));
            Assert.DoesNotThrow(() => rng.Shuffle(new List<int>()));
            Assert.DoesNotThrow(() => rng.Shuffle(new List<int> { 1 }));
        }

        [Test]
        public void Mix_IsStableAndSpreads()
        {
            // Seed derivation must not collapse adjacent inputs — consecutive match seeds
            // are the common case.
            Assert.That(DeterministicRng.Mix(0UL), Is.EqualTo(DeterministicRng.Mix(0UL)));

            var seen = new HashSet<ulong>();
            for (ulong i = 0; i < 1000; i++) seen.Add(DeterministicRng.Mix(i));
            Assert.That(seen.Count, Is.EqualTo(1000));
        }
    }
}
