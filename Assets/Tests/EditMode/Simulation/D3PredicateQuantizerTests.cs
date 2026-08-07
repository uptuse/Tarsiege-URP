using System;
using System.Globalization;
using NUnit.Framework;
using Tarsiege.Simulation;

namespace Tarsiege.Tests.Simulation
{
    /// <summary>
    /// D-3 M1 — <see cref="PredicateQuantizer"/>.
    ///
    /// <para><b>THE ONE TEST THAT JUSTIFIES THE FILE'S EXISTENCE</b> is
    /// <see cref="QuantizeToStep_MatchesStateHashBuilderRounding"/>. The same rounding is written
    /// three times in this tree — <c>StateHashBuilder.AppendQuantized</c>, B2-2's landed
    /// <c>AttachmentPredicateGrid.QuantizeToStep</c>, and this promotion — and they agree today only
    /// by inspection. Agreement is compared <b>through the hash itself</b> rather than by
    /// re-implementing the comparison, so the assertion is on the exact integer that gets hashed.
    /// </para>
    /// </summary>
    [TestFixture]
    public class D3PredicateQuantizerTests
    {
        static readonly float[] Values =
        {
            0f, -0f, 0.5f, -0.5f, 1.5f, -1.5f, 2.5f, -2.5f,
            0.0499999f, 0.05f, 0.0500001f, -0.05f,
            0.049999997f, 1.0f / 3.0f, -1.0f / 3.0f,
            123.456f, -123.456f, 1e-7f, -1e-7f
        };

        static readonly float[] Quanta = { 1e-3f, 5e-3f, 1e-2f, 2.5e-2f, 5e-2f };

        [Test]
        public void QuantizeToStep_MatchesStateHashBuilderRounding()
        {
            int compared = 0;
            foreach (float q in Quanta)
                foreach (float v in Values)
                {
                    var expected = new StateHashBuilder();
                    expected.AppendQuantized(v, q);

                    var actual = new StateHashBuilder();
                    actual.AppendInt64(PredicateQuantizer.QuantizeToStep(v, q));

                    Assert.AreEqual(expected.Value, actual.Value, string.Format(
                        CultureInfo.InvariantCulture,
                        "QuantizeToStep({0:R}, {1:R}) does not hash identically to " +
                        "StateHashBuilder.AppendQuantized — the promoted quantizer and the hash " +
                        "builder have diverged, which is silent everywhere else", v, q));
                    compared++;
                }

            Assert.AreEqual(Values.Length * Quanta.Length, compared,
                "the equivalence sweep must actually run; a sweep that compares nothing is a false green");
        }

        /// <summary>
        /// Half-away-from-zero, not banker's: a signed gap must behave the same on both sides of
        /// zero, and <c>Math.Round</c> does not have that property.
        /// </summary>
        [Test]
        public void QuantizeToStep_IsSymmetricAboutZero()
        {
            foreach (float q in Quanta)
                for (int i = -400; i <= 400; i++)
                {
                    float v = i * q * 0.5f;
                    Assert.AreEqual(
                        -PredicateQuantizer.QuantizeToStep(v, q),
                        PredicateQuantizer.QuantizeToStep(-v, q),
                        $"QuantizeToStep(-x) must equal -QuantizeToStep(x) at v={v}, q={q}");
                }
        }

        /// <summary>
        /// A predicate over a difference of two separately quantized operands must not drift when
        /// one of them is rounded a second time.
        /// </summary>
        [Test]
        public void Quantize_IsIdempotent()
        {
            foreach (float q in Quanta)
                for (int i = -500; i <= 500; i++)
                {
                    float v = i * q * 0.37f;
                    float once = PredicateQuantizer.Quantize(v, q);
                    float twice = PredicateQuantizer.Quantize(once, q);
                    Assert.AreEqual(once, twice, 0f,
                        $"Quantize is not idempotent at v={v}, q={q}: {once} then {twice}");
                }
        }

        [Test]
        public void QuantizeToStep_RefusesNonFiniteAndNonPositiveInputs()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => PredicateQuantizer.QuantizeToStep(1f, 0f));
            Assert.Throws<ArgumentOutOfRangeException>(() => PredicateQuantizer.QuantizeToStep(1f, -0.01f));
            Assert.Throws<ArgumentOutOfRangeException>(() => PredicateQuantizer.QuantizeToStep(1f, float.NaN));
            Assert.Throws<ArgumentOutOfRangeException>(() => PredicateQuantizer.QuantizeToStep(1f, float.PositiveInfinity));
            Assert.Throws<ArgumentOutOfRangeException>(() => PredicateQuantizer.QuantizeToStep(float.NaN, 0.01f));
            Assert.Throws<ArgumentOutOfRangeException>(() => PredicateQuantizer.QuantizeToStep(float.NegativeInfinity, 0.01f));
        }

        /// <summary>
        /// The bin-edge query is the cost quantization ADDS, measured rather than assumed: zero at
        /// a rounding boundary (half-integer multiples of the quantum), maximal at a bin centre.
        /// </summary>
        [Test]
        public void BinEdgeDistance_IsZeroOnBoundariesAndMaximalAtCentres()
        {
            const float q = 0.01f;
            for (int i = -50; i <= 50; i++)
            {
                float boundary = (i + 0.5f) * q;
                Assert.AreEqual(0f, PredicateQuantizer.BinEdgeDistance(boundary, q), q * 1e-3f,
                    $"a value on a rounding boundary must report ~0 edge distance (i={i})");

                float centre = i * q;
                Assert.AreEqual(q * 0.5f, PredicateQuantizer.BinEdgeDistance(centre, q), q * 1e-3f,
                    $"a value at a bin centre must report ~half a quantum (i={i})");
            }
        }

        /// <summary>
        /// The diagnostic path must stay callable whether or not quantization is enabled — with no
        /// grid there is no edge to be near, which is an answer rather than an exception.
        /// </summary>
        [Test]
        public void BinEdgeDistance_ReportsInfinityRatherThanThrowing()
        {
            Assert.AreEqual(float.PositiveInfinity, PredicateQuantizer.BinEdgeDistance(1f, 0f));
            Assert.AreEqual(float.PositiveInfinity, PredicateQuantizer.BinEdgeDistance(1f, -1f));
            Assert.AreEqual(float.PositiveInfinity, PredicateQuantizer.BinEdgeDistance(1f, float.NaN));
            Assert.AreEqual(float.PositiveInfinity, PredicateQuantizer.BinEdgeDistance(float.NaN, 0.01f));
            Assert.AreEqual(float.PositiveInfinity, PredicateQuantizer.BinEdgeDistance(float.PositiveInfinity, 0.01f));
        }

        [Test]
        public void IsUsableQuantum_AgreesWithWhatQuantizeToStepAccepts()
        {
            float[] candidates = { 1e-3f, 1f, 0f, -1e-3f, float.NaN, float.PositiveInfinity, float.NegativeInfinity };
            foreach (float q in candidates)
            {
                bool usable = PredicateQuantizer.IsUsableQuantum(q);
                bool accepted;
                try
                {
                    PredicateQuantizer.QuantizeToStep(1f, q);
                    accepted = true;
                }
                catch (ArgumentOutOfRangeException)
                {
                    accepted = false;
                }

                Assert.AreEqual(accepted, usable,
                    $"IsUsableQuantum({q}) must predict exactly what QuantizeToStep accepts, or " +
                    "callers validating configuration up front will still throw inside a tick");
            }
        }
    }
}
