using System;

namespace Tarsiege.Simulation
{
    /// <summary>
    /// Rounding for the *inputs* to a discrete simulation branch, and the query for how close an
    /// operand is sitting to a rounding cliff.
    ///
    /// <para><b>WHAT THIS IS AFTER B2-2.</b> This type was designed as D-3's attachment
    /// mitigation: <c>PlayerMotor</c>'s attachment state is discrete and driven by continuous
    /// threshold predicates, so sub-millimetre float divergence between two peers can send them
    /// down different branches, and a bifurcation cannot be blended away — there is no
    /// intermediate state between attached and airborne. <b>B2-2 ran and answered that the
    /// mitigation is unnecessary</b>: verdict <c>primary_supported</c>, quantum 0, hysteresis 0,
    /// zero attachment flips across all 150 cells from ε = 1e-6 to 1e-2. So the role this type was
    /// built for is GONE, and it is not arriving through a side door — <b>it quantizes nothing by
    /// itself</b>. What survives is narrower and real:</para>
    /// <list type="number">
    /// <item><b>De-duplication.</b> The same rounding is written three times in this tree —
    /// <see cref="StateHashBuilder.AppendQuantized"/>, B2-2's
    /// <c>AttachmentPredicateGrid.QuantizeToStep</c>, and this. They agree today by inspection and
    /// by one test; nothing structural keeps them agreeing, and a divergence is silent.</item>
    /// <item><b><see cref="BinEdgeDistance"/></b>, which has no equivalent anywhere and is the only
    /// way to ask "is this operand sitting on a rounding cliff" — the question B2-2's
    /// <c>bin_edge_hazard_ticks</c> needed and D-3's correction-magnitude gates will need again for
    /// any OTHER quantized predicate.</item>
    /// </list>
    ///
    /// <para><b>WHAT IT DOES NOT DO.</b> It does not quantize simulation *state*. Position,
    /// velocity and the timers stay at full precision; only values feeding a comparison are
    /// snapped, and only at the comparison site. Quantizing state would put a staircase in the
    /// integrator, which is a different and much worse change.</para>
    ///
    /// <para><b>THE COST IT INTRODUCES, STATED.</b> Rounding does not remove sensitivity, it
    /// relocates it. A value sitting exactly on a bin boundary is *more* sensitive than before —
    /// arbitrarily small noise now moves it a whole quantum. <see cref="BinEdgeDistance"/> exists
    /// so that cost is measurable rather than assumed.</para>
    ///
    /// <para><b>AGREEMENT IS THE POINT.</b> This must round identically to
    /// <see cref="StateHashBuilder.AppendQuantized"/> (SimulationState.cs:97-109).
    /// <c>D3PredicateQuantizerTests.QuantizeToStep_MatchesStateHashBuilderRounding</c> asserts it
    /// through the hash itself, on the exact integer that gets hashed, rather than by
    /// re-implementing the comparison.</para>
    ///
    /// <para>D-3 milestone M1. <b>Zero protocol atoms</b>: no <c>const</c>, no enum, no governed
    /// struct field, no message row.</para>
    /// </summary>
    public static class PredicateQuantizer
    {
        /// <summary>
        /// The integer step, computed in double, rounded half **away from zero**.
        ///
        /// <para>Half-away-from-zero rather than banker's rounding because
        /// <see cref="StateHashBuilder.AppendQuantized"/> already chose it and the two must agree.
        /// It is also the symmetric choice: <c>QuantizeToStep(-x) == -QuantizeToStep(x)</c> for
        /// every x, so a predicate written about a signed gap behaves the same on both sides of
        /// zero. Banker's rounding does not have that property.</para>
        ///
        /// <para>Kept as a separate entry point from <see cref="Quantize"/> so the equivalence test
        /// can compare the exact integer, rather than a float that has been scaled back up and
        /// rounded a second time on the way out.</para>
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">
        /// A non-positive, NaN or infinite quantum, or a non-finite value. Both throw rather than
        /// clamping, and for the same reason the hash builder throws: a quantizer that silently
        /// accepted NaN would hash or branch on a value nobody can reproduce.
        /// </exception>
        public static long QuantizeToStep(float value, float quantum)
        {
            if (!(quantum > 0f) || float.IsNaN(quantum) || float.IsInfinity(quantum))
                throw new ArgumentOutOfRangeException(nameof(quantum));
            if (float.IsNaN(value) || float.IsInfinity(value))
                throw new ArgumentOutOfRangeException(nameof(value));

            double scaled = value / quantum;
            return scaled >= 0.0
                ? (long)Math.Floor(scaled + 0.5)
                : (long)Math.Ceiling(scaled - 0.5);
        }

        /// <summary>
        /// The quantized value itself, in the same units as the input.
        ///
        /// <para>Idempotent: <c>Quantize(Quantize(v, q), q) == Quantize(v, q)</c>, which matters
        /// because a predicate over a difference of two separately quantized operands must not
        /// drift when one of them is rounded a second time. Asserted by
        /// <c>D3PredicateQuantizerTests.Quantize_IsIdempotent</c>.</para>
        ///
        /// <para>Unlike B2-2's grid copy, a non-positive quantum <b>throws</b> here instead of
        /// returning the identity. In the grid, <c>q = 0</c> is the "off" column of a sweep axis
        /// and is a legitimate input. In shipping code it is a configuration mistake, and the
        /// decision to run without quantization belongs to the caller, validated once at
        /// construction instead of being re-decided silently on every tick.</para>
        /// </summary>
        public static float Quantize(float value, float quantum) =>
            (float)(QuantizeToStep(value, quantum) * (double)quantum);

        /// <summary>
        /// Distance from <paramref name="value"/> to the nearest rounding boundary, in the value's
        /// own units. Boundaries sit at half-integer multiples of the quantum.
        ///
        /// <para>This is the sensitivity that quantization *adds*, and it is a diagnostic rather
        /// than a control input: a correction that fires while the predicate input was sitting
        /// within float noise of a bin edge is explained by the edge, not by a prediction failure,
        /// and the two must not be counted together when the D-3 matrix reports corrections per
        /// second.</para>
        ///
        /// <para>Returns <see cref="float.PositiveInfinity"/> for a non-positive or non-finite
        /// quantum, and for a non-finite value — with no grid there is no edge to be near. That is
        /// a meaningful answer rather than an error because this method is called from the
        /// diagnostic path, which must stay callable whether or not quantization is enabled.</para>
        /// </summary>
        public static float BinEdgeDistance(float value, float quantum)
        {
            if (!IsUsableQuantum(quantum)) return float.PositiveInfinity;
            if (float.IsNaN(value) || float.IsInfinity(value)) return float.PositiveInfinity;

            double t = value / (double)quantum;
            double d = Math.Abs(t - Math.Floor(t) - 0.5);
            return (float)(d * quantum);
        }

        /// <summary>
        /// Whether <paramref name="quantum"/> is usable. Exposed so callers can validate
        /// configuration at construction and report a code, instead of discovering the problem as
        /// an exception thrown from inside a movement tick.
        /// </summary>
        public static bool IsUsableQuantum(float quantum) =>
            quantum > 0f && !float.IsNaN(quantum) && !float.IsInfinity(quantum);
    }
}
