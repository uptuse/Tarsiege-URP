// PROPOSED — not compiled from docs/. Intended Asset path:
//   Assets/Tests/PlayMode/AttachmentPredicateGrid.cs
// See docs/proposed/b2-attachment/README.proposed.md before copying.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Tarsiege.Tests
{
    /// <summary>
    /// B2-2's pure half: everything that does not need PhysX.
    ///
    /// The Unity-side test (<c>AttachmentQuantizationGridTests</c>) runs the real
    /// <c>PlayerMotor</c> twice — unperturbed and perturbed — and records, per tick, the
    /// continuous quantities that drive the discrete attachment branch. This class then
    /// sweeps candidate mitigations over those recordings with no physics, no scene and no
    /// randomness, so the whole q x h cross product costs two motor runs instead of
    /// 6 x 30 of them.
    ///
    /// The split matters for a second reason: everything here is deterministic and
    /// independently checkable. If the sweep is wrong, it is wrong in a file that can be
    /// unit-tested without an Editor.
    ///
    /// WHAT IS MEASURED, AND WHAT IS NOT
    ///
    ///   CLOSED LOOP (real, from the motor): attachment flips, position delta, ticks-to-2 m
    ///   between the unperturbed and perturbed runs. These depend on epsilon only — the
    ///   motor cannot be quantized without editing it, which B2-2 is forbidden to do.
    ///
    ///   OPEN LOOP (replica, from this file): given the SAME recorded predicate inputs, does
    ///   a candidate (quantum, hysteresis) make the two runs' branch decisions agree? This is
    ///   the q x h axis. It is a replica of PlayerMotor's branch, not the motor, and its
    ///   fidelity against the recorded motor state is measured, reported, and gated
    ///   (<see cref="ReplicaFidelity"/>). A recommendation made on a low-fidelity replica is
    ///   not defensible, and the verdict says so rather than quietly reporting a number.
    /// </summary>
    public static class AttachmentPredicateGrid
    {
        /// <summary>Artifact schema id. Bump on any field rename or semantic change.</summary>
        public const string Schema = "tarsiege.b2.attachment-grid.v1";

        /// <summary>
        /// Past this separation the two runs are no longer "the same situation with different
        /// float noise" — they are different situations, and a tick-indexed comparison of
        /// their predicate inputs measures nothing. Every open-loop count is therefore
        /// reported over the coherent prefix as well as over the whole tape.
        /// </summary>
        public const float CoherenceRadiusMetres = 0.25f;

        /// <summary>
        /// Pre-registered floor for a defensible recommendation: the replica must reproduce
        /// the motor's own attached/detached sequence on the unperturbed run at least this
        /// often at (q = 0, h = 0). Below it, the margin distribution the recommendation is
        /// derived from is dominated by replica error rather than by the motor's predicate.
        /// </summary>
        public const float ReplicaFidelityFloor = 0.90f;

        /// <summary>
        /// Below this the replica is not measuring the branch at all — a hard failure, not a
        /// weaker conclusion.
        /// </summary>
        public const float ReplicaFidelityHardFloor = 0.50f;

        /// <summary>Pre-registered target: the epsilon a candidate must survive (§B2-2 Done 4).</summary>
        public const float TargetEpsilonMetres = 1e-3f;

        /// <summary>§C2 hard-correction threshold the mitigation has to stay useful below.</summary>
        public const float HardCorrectionMetres = 2.0f;

        // ── verdicts ───────────────────────────────────────────────────────────────

        public const string VerdictSupported = "primary_supported";
        public const string VerdictNoCandidate = "refuted_no_candidate";
        public const string VerdictTrajectoryDominates = "refuted_trajectory_dominates";
        public const string VerdictNonBallistic = "refuted_non_ballistic_flips";
        public const string VerdictInstrument = "instrument_inadequate_replica_fidelity";

        // ── quantization, byte-identical to StateHashBuilder.AppendQuantized ────────

        /// <summary>
        /// The integer step <c>StateHashBuilder.AppendQuantized</c> hashes
        /// (<c>SimulationState.cs:97-109</c>): round half away from zero, computed in double.
        /// Kept as a separate entry point so the equivalence test can compare the exact
        /// integer rather than a float that has been scaled back up and rounded twice.
        /// D-3's <c>PredicateQuantizer</c> must agree with this, and a D-3 test asserts it.
        /// </summary>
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
        /// The quantized value itself. A non-positive quantum is the "off" column of the
        /// grid and is the identity — it is a sweep axis value, not an error, so unlike
        /// <see cref="QuantizeToStep"/> it does not throw.
        /// </summary>
        public static float Quantize(float value, float quantum)
        {
            if (!(quantum > 0f)) return value;
            return (float)(QuantizeToStep(value, quantum) * (double)quantum);
        }

        /// <summary>
        /// Distance from <paramref name="value"/> to the nearest rounding boundary of a
        /// <paramref name="quantum"/> grid, in metres. Boundaries sit at half-integer
        /// multiples of the quantum; a value sitting on one is maximally sensitive, because
        /// arbitrarily small noise moves it a whole quantum. This is the cliff that
        /// quantization introduces in exchange for the noise it absorbs, and it is why the
        /// grid sweeps hysteresis alongside it.
        /// </summary>
        public static float BinEdgeDistance(float value, float quantum)
        {
            if (!(quantum > 0f)) return float.PositiveInfinity;
            double t = value / (double)quantum;
            double d = Math.Abs(t - Math.Floor(t) - 0.5);
            return (float)(d * quantum);
        }

        // ── recorded inputs ────────────────────────────────────────────────────────

        /// <summary>
        /// One tick of the motor's attachment branch, sampled immediately after
        /// <c>PlayerMotor.Tick</c> returns.
        ///
        /// SITE OFFSET, stated once: the motor evaluates its ballistic test partway through
        /// the tick, at the post-move / pre-snap transform; this is sampled after the snap.
        /// The two differ by at most the snap's <c>excess</c>, vertically. Both runs are
        /// sampled at the identical site, so the baseline-vs-perturbed comparison is
        /// internally valid; the absolute margins carry that offset, which is what
        /// <see cref="ReplicaFidelity"/> exists to bound.
        /// </summary>
        public readonly struct PredicateSample
        {
            public readonly int Tick;

            // motor state, post-tick
            public readonly bool Attached;
            public readonly bool Skiing;
            public readonly bool Jetting;
            public readonly bool Grounded;
            public readonly bool SkiHeld;
            public readonly float ReattachTimer;
            public readonly float GroundExemptTimer;

            public readonly float PosX;
            public readonly float PosY;
            public readonly float PosZ;

            // re-derived predicate inputs (PlayerMotor.cs:759-782, :792-816)
            public readonly bool HaveNowGround;
            public readonly bool HaveAheadGround;
            public readonly float GapNow;
            public readonly float GapAhead;
            public readonly float RestingGap;
            public readonly float NormalY;

            public PredicateSample(
                int tick,
                bool attached, bool skiing, bool jetting, bool grounded, bool skiHeld,
                float reattachTimer, float groundExemptTimer,
                float posX, float posY, float posZ,
                bool haveNowGround, bool haveAheadGround,
                float gapNow, float gapAhead, float restingGap, float normalY)
            {
                Tick = tick;
                Attached = attached;
                Skiing = skiing;
                Jetting = jetting;
                Grounded = grounded;
                SkiHeld = skiHeld;
                ReattachTimer = reattachTimer;
                GroundExemptTimer = groundExemptTimer;
                PosX = posX;
                PosY = posY;
                PosZ = posZ;
                HaveNowGround = haveNowGround;
                HaveAheadGround = haveAheadGround;
                GapNow = gapNow;
                GapAhead = gapAhead;
                RestingGap = restingGap;
                NormalY = normalY;
            }

            /// <summary>
            /// <c>gapAhead - gapNow</c> — the quantity compared against
            /// <c>detachClearance</c> at <c>PlayerMotor.cs:782</c>.
            /// </summary>
            public float RawDrop { get { return GapAhead - GapNow; } }

            public float Distance(in PredicateSample other)
            {
                float dx = PosX - other.PosX;
                float dy = PosY - other.PosY;
                float dz = PosZ - other.PosZ;
                return (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
            }
        }

        // ── the branch replica ─────────────────────────────────────────────────────

        /// <summary>
        /// The candidate mitigation, applied to the predicate INPUTS.
        ///
        /// <paramref name="quantum"/> snaps both gaps to a grid before they are differenced
        /// — the plan's primary mitigation. <paramref name="hysteresis"/> widens the
        /// threshold in the direction that preserves the current state (a Schmitt trigger):
        /// while attached you must clear <c>clearance + h</c> to leave, and once detached
        /// the reattach side is correspondingly reluctant. Quantization absorbs noise
        /// everywhere except at its bin edges, where it manufactures a cliff; hysteresis has
        /// no edges but costs a lag. Sweeping both is what makes "smallest defensible
        /// candidate" a decision rather than a preference.
        /// </summary>
        public static bool BallisticDetach(
            in PredicateSample s, float quantum, float hysteresis,
            bool wasAttached, float detachClearance)
        {
            if (!s.HaveAheadGround) return true; // PlayerMotor.cs:773 — nothing under the path

            float now = Quantize(s.GapNow, quantum);
            float ahead = Quantize(s.GapAhead, quantum);
            float drop = ahead - now;

            float threshold = wasAttached
                ? detachClearance + hysteresis   // harder to leave
                : detachClearance - hysteresis;  // harder to come back

            return drop > threshold;
        }

        /// <summary>
        /// Replays PlayerMotor's attachment state machine over a recorded trace under a
        /// candidate. Mirrors <c>PlayerMotor.cs:452-453</c> (effective-grounded latch),
        /// <c>:512-513</c> (attach/detach on ski + grounded) and <c>:715-735</c> (jetting,
        /// ground presence, ballistic test).
        ///
        /// It reads the recorded timers rather than re-deriving them, so a replica detach
        /// where the motor did not detach leaves <c>ReattachTimer</c> reflecting the motor's
        /// history, not the replica's. That is a real approximation, it biases toward
        /// under-reporting lockout, and it is one of the errors <see cref="ReplicaFidelity"/>
        /// measures.
        /// </summary>
        public static bool[] ReplayBranch(
            IReadOnlyList<PredicateSample> trace, float quantum, float hysteresis,
            float detachClearance)
        {
            if (trace == null) throw new ArgumentNullException("trace");

            var attachedByTick = new bool[trace.Count];
            bool attached = false;

            for (int i = 0; i < trace.Count; i++)
            {
                PredicateSample s = trace[i];

                bool skiDetached = s.SkiHeld && s.ReattachTimer > 0f;
                bool effectiveGrounded = s.Grounded && s.GroundExemptTimer <= 0f && !skiDetached;

                if (attached) { if (!effectiveGrounded || !s.SkiHeld) attached = false; }
                else if (effectiveGrounded && s.SkiHeld) attached = true;

                if (s.Jetting) attached = false;
                else if (attached)
                {
                    if (!s.HaveNowGround ||
                        BallisticDetach(s, quantum, hysteresis, true, detachClearance))
                        attached = false;
                }

                attachedByTick[i] = attached;
            }

            return attachedByTick;
        }

        /// <summary>
        /// Fraction of ticks on which the unquantized replica reproduces the motor's own
        /// attached flag. This is the instrument-validity number: it is the honest answer to
        /// "is the open-loop half of this grid measuring PlayerMotor's branch, or its own?"
        /// </summary>
        public static float ReplicaFidelity(
            IReadOnlyList<PredicateSample> trace, float detachClearance)
        {
            if (trace == null || trace.Count == 0) return 0f;
            bool[] replica = ReplayBranch(trace, 0f, 0f, detachClearance);

            int agree = 0;
            for (int i = 0; i < trace.Count; i++)
                if (replica[i] == trace[i].Attached) agree++;

            return agree / (float)trace.Count;
        }

        // ── flip causes ────────────────────────────────────────────────────────────

        /// <summary>
        /// Why the two runs' attachment states disagree. Only <see cref="Ballistic"/>
        /// disagreements are addressable by quantizing <c>gapNow</c>/<c>gapAhead</c>; if the
        /// flips are dominated by the others, the plan's primary mitigation cannot fix them
        /// no matter what quantum is chosen, and the grid must say so instead of reporting a
        /// quantum that appears to work on a subset it never governed.
        /// </summary>
        public readonly struct FlipCauses
        {
            public readonly int Ballistic;
            public readonly int Jetting;
            public readonly int Grounded;
            public readonly int NoGround;
            public readonly int Unclassified;

            public FlipCauses(int ballistic, int jetting, int grounded, int noGround, int unclassified)
            {
                Ballistic = ballistic;
                Jetting = jetting;
                Grounded = grounded;
                NoGround = noGround;
                Unclassified = unclassified;
            }

            public int Total
            {
                get { return Ballistic + Jetting + Grounded + NoGround + Unclassified; }
            }

            public float BallisticShare
            {
                get { return Total == 0 ? 0f : Ballistic / (float)Total; }
            }
        }

        public static FlipCauses ClassifyFlips(
            IReadOnlyList<PredicateSample> baseline,
            IReadOnlyList<PredicateSample> perturbed,
            int coherentTicks,
            float detachClearance)
        {
            int ballistic = 0, jetting = 0, grounded = 0, noGround = 0, other = 0;
            int n = Math.Min(coherentTicks, Math.Min(baseline.Count, perturbed.Count));

            for (int i = 0; i < n; i++)
            {
                PredicateSample a = baseline[i];
                PredicateSample b = perturbed[i];
                if (a.Attached == b.Attached) continue;

                if (a.Jetting != b.Jetting) jetting++;
                else if (a.Grounded != b.Grounded) grounded++;
                else if (a.HaveNowGround != b.HaveNowGround ||
                         a.HaveAheadGround != b.HaveAheadGround) noGround++;
                else if ((a.RawDrop > detachClearance) != (b.RawDrop > detachClearance)) ballistic++;
                else other++;
            }

            return new FlipCauses(ballistic, jetting, grounded, noGround, other);
        }

        // ── the grid ───────────────────────────────────────────────────────────────

        /// <summary>
        /// One (epsilon, quantum, hysteresis) cell. The exec map's B2-2 <c>GridCell</c> is
        /// the first seven fields; the rest are additions this candidate argues for, each
        /// because a decision below depends on it. See README.proposed.md §"Schema
        /// deviations".
        /// </summary>
        public readonly struct GridCell
        {
            public readonly float Epsilon;
            public readonly float Quantum;
            public readonly float Hysteresis;

            // closed loop — real motor, epsilon-only (identical across the q x h plane)
            public readonly int AttachedFlipCount;
            public readonly float FlipsPerSkiMinute;
            public readonly int FirstFlipTick;
            public readonly float MaxPositionDeltaMetres;
            public readonly int TicksToTwoMetres;

            // open loop — replica, this is the axis the candidate actually moves
            public readonly int CoherentTicks;
            public readonly int PredicateDisagreements;
            public readonly int PredicateDisagreementsFull;
            public readonly int BinEdgeHazardTicks;
            public readonly int BaselineBranchMutations;
            public readonly float MaxAbsMarginMetres;
            public readonly float MinAbsMarginMetres;

            public GridCell(
                float epsilon, float quantum, float hysteresis,
                int attachedFlipCount, float flipsPerSkiMinute, int firstFlipTick,
                float maxPositionDeltaMetres, int ticksToTwoMetres,
                int coherentTicks, int predicateDisagreements, int predicateDisagreementsFull,
                int binEdgeHazardTicks, int baselineBranchMutations,
                float maxAbsMarginMetres, float minAbsMarginMetres)
            {
                Epsilon = epsilon;
                Quantum = quantum;
                Hysteresis = hysteresis;
                AttachedFlipCount = attachedFlipCount;
                FlipsPerSkiMinute = flipsPerSkiMinute;
                FirstFlipTick = firstFlipTick;
                MaxPositionDeltaMetres = maxPositionDeltaMetres;
                TicksToTwoMetres = ticksToTwoMetres;
                CoherentTicks = coherentTicks;
                PredicateDisagreements = predicateDisagreements;
                PredicateDisagreementsFull = predicateDisagreementsFull;
                BinEdgeHazardTicks = binEdgeHazardTicks;
                BaselineBranchMutations = baselineBranchMutations;
                MaxAbsMarginMetres = maxAbsMarginMetres;
                MinAbsMarginMetres = minAbsMarginMetres;
            }

            /// <summary>
            /// Width of predicate-input noise the candidate absorbs — and, identically, the
            /// systematic threshold error it introduces. The minimisation target for
            /// "smallest defensible".
            /// </summary>
            public float BandWidthMetres { get { return Quantum * 0.5f + Hysteresis; } }
        }

        /// <summary>Ticks before the two runs separate past <see cref="CoherenceRadiusMetres"/>.</summary>
        public static int CoherentTickCount(
            IReadOnlyList<PredicateSample> baseline, IReadOnlyList<PredicateSample> perturbed)
        {
            int n = Math.Min(baseline.Count, perturbed.Count);
            for (int i = 0; i < n; i++)
                if (baseline[i].Distance(perturbed[i]) > CoherenceRadiusMetres) return i;
            return n;
        }

        public static GridCell Evaluate(
            IReadOnlyList<PredicateSample> baseline,
            IReadOnlyList<PredicateSample> perturbed,
            float epsilon, float quantum, float hysteresis,
            float detachClearance, float dt)
        {
            if (baseline == null) throw new ArgumentNullException("baseline");
            if (perturbed == null) throw new ArgumentNullException("perturbed");

            int n = Math.Min(baseline.Count, perturbed.Count);
            int coherent = CoherentTickCount(baseline, perturbed);

            // ── closed loop: the motor's own divergence, epsilon only ──
            int flips = 0, firstFlip = -1, firstTwoMetre = -1, skiTicks = 0;
            float maxDelta = 0f;

            for (int i = 0; i < n; i++)
            {
                if (baseline[i].Skiing) skiTicks++;

                if (baseline[i].Attached != perturbed[i].Attached)
                {
                    if (firstFlip < 0) firstFlip = i;
                    flips++;
                }

                float delta = baseline[i].Distance(perturbed[i]);
                if (delta > maxDelta) maxDelta = delta;
                if (delta > HardCorrectionMetres && firstTwoMetre < 0) firstTwoMetre = i;
            }

            float skiMinutes = skiTicks * dt / 60f;
            float flipsPerSkiMinute = skiMinutes > 0f ? flips / skiMinutes : 0f;

            // ── open loop: the candidate's effect on the branch ──
            bool[] baseControl = ReplayBranch(baseline, 0f, 0f, detachClearance);
            bool[] baseCandidate = ReplayBranch(baseline, quantum, hysteresis, detachClearance);
            bool[] pertCandidate = ReplayBranch(perturbed, quantum, hysteresis, detachClearance);

            int disagreeCoherent = 0, disagreeFull = 0, mutations = 0, hazard = 0;
            float maxMargin = 0f;
            float minMargin = float.PositiveInfinity;

            for (int i = 0; i < n; i++)
            {
                if (baseCandidate[i] != pertCandidate[i])
                {
                    disagreeFull++;
                    if (i < coherent) disagreeCoherent++;
                }

                if (baseControl[i] != baseCandidate[i]) mutations++;

                if (i >= coherent) continue;

                // margins only mean anything where the branch is live: attached, with
                // ground under both casts. Elsewhere the gaps are free-fall numbers.
                PredicateSample a = baseline[i];
                if (!a.Attached || !a.HaveNowGround || !a.HaveAheadGround) continue;

                float margin = Math.Abs(a.RawDrop - detachClearance);
                if (margin > maxMargin) maxMargin = margin;
                if (margin < minMargin) minMargin = margin;

                if (quantum > 0f)
                {
                    // noise is measured, not assumed: the actual gap difference the epsilon
                    // produced at this tick.
                    PredicateSample b = perturbed[i];
                    float noise = Math.Max(
                        Math.Abs(a.GapNow - b.GapNow),
                        Math.Abs(a.GapAhead - b.GapAhead));

                    if (BinEdgeDistance(a.GapNow, quantum) < noise ||
                        BinEdgeDistance(a.GapAhead, quantum) < noise) hazard++;
                }
            }

            if (float.IsPositiveInfinity(minMargin)) minMargin = float.NaN;

            return new GridCell(
                epsilon, quantum, hysteresis,
                flips, flipsPerSkiMinute, firstFlip, maxDelta, firstTwoMetre,
                coherent, disagreeCoherent, disagreeFull, hazard, mutations,
                maxMargin, minMargin);
        }

        // ── selection ──────────────────────────────────────────────────────────────

        public readonly struct Recommendation
        {
            public readonly bool Exists;
            public readonly float Quantum;
            public readonly float Hysteresis;
            public readonly float SurvivesEpsilon;
            public readonly float ResidualFlipsPerSkiMinute;
            public readonly float BandWidthMetres;
            public readonly float MaxPositionDeltaMetres;
            public readonly string Verdict;
            public readonly string Rationale;

            public Recommendation(
                bool exists, float quantum, float hysteresis, float survivesEpsilon,
                float residualFlipsPerSkiMinute, float bandWidthMetres,
                float maxPositionDeltaMetres, string verdict, string rationale)
            {
                Exists = exists;
                Quantum = quantum;
                Hysteresis = hysteresis;
                SurvivesEpsilon = survivesEpsilon;
                ResidualFlipsPerSkiMinute = residualFlipsPerSkiMinute;
                BandWidthMetres = bandWidthMetres;
                MaxPositionDeltaMetres = maxPositionDeltaMetres;
                Verdict = verdict;
                Rationale = rationale;
            }
        }

        /// <summary>
        /// The pre-registered selection rule. Stated before the numbers exist so the
        /// threshold cannot be chosen to fit them.
        ///
        /// Admissible at the target epsilon:
        ///   C1  zero predicate disagreements over the coherent window;
        ///   C2  zero baseline branch mutations — the candidate provably does not change the
        ///       unperturbed run's branch sequence, so it cannot move MovementTests or the
        ///       FixedStepEquivalence golden course;
        ///   C3  zero bin-edge hazard ticks — no operand sits inside the measured noise of a
        ///       rounding boundary, because such a tick is more sensitive after quantization
        ///       than before it.
        ///
        /// Among admissible candidates choose the smallest absorbed-noise band
        /// (<c>q/2 + h</c>), tie-broken toward smaller hysteresis then smaller quantum.
        ///
        /// Refutation is a first-class outcome. No admissible candidate is not a failure of
        /// the experiment; it is the answer, and it routes D-3 to the fallback.
        /// </summary>
        public static Recommendation Select(
            IReadOnlyList<GridCell> cells, float targetEpsilon,
            float replicaFidelity, FlipCauses causesAtTarget)
        {
            if (cells == null) throw new ArgumentNullException("cells");

            if (replicaFidelity < ReplicaFidelityFloor)
                return new Recommendation(
                    false, 0f, 0f, targetEpsilon, 0f, 0f, 0f, VerdictInstrument,
                    string.Format(CultureInfo.InvariantCulture,
                        "replica reproduced only {0:P1} of the motor's attachment sequence " +
                        "(floor {1:P0}); the open-loop grid is not measuring PlayerMotor's " +
                        "branch closely enough to name a quantum. D-3 must instrument the " +
                        "predicate in-motor behind the quantizer instead of inferring it.",
                        replicaFidelity, ReplicaFidelityFloor));

            GridCell best = default(GridCell);
            bool found = false;
            float targetMaxDelta = 0f;
            bool sawTargetEpsilon = false;

            for (int i = 0; i < cells.Count; i++)
            {
                GridCell c = cells[i];
                if (!NearlyEqual(c.Epsilon, targetEpsilon)) continue;

                sawTargetEpsilon = true;
                targetMaxDelta = c.MaxPositionDeltaMetres; // epsilon-only, same in every cell

                if (c.PredicateDisagreements != 0) continue;
                if (c.BaselineBranchMutations != 0) continue;
                if (c.BinEdgeHazardTicks != 0) continue;

                if (!found ||
                    c.BandWidthMetres < best.BandWidthMetres ||
                    (NearlyEqual(c.BandWidthMetres, best.BandWidthMetres) &&
                     (c.Hysteresis < best.Hysteresis ||
                      (NearlyEqual(c.Hysteresis, best.Hysteresis) && c.Quantum < best.Quantum))))
                {
                    best = c;
                    found = true;
                }
            }

            if (!sawTargetEpsilon)
                return new Recommendation(
                    false, 0f, 0f, targetEpsilon, 0f, 0f, 0f, VerdictNoCandidate,
                    "the grid contains no row at the pre-registered target epsilon — " +
                    "incomplete sweep, not a result.");

            if (causesAtTarget.Total > 0 && causesAtTarget.BallisticShare < 0.5f)
                return new Recommendation(
                    false, 0f, 0f, targetEpsilon, 0f, 0f, targetMaxDelta, VerdictNonBallistic,
                    string.Format(CultureInfo.InvariantCulture,
                        "only {0}/{1} attachment flips at epsilon {2:G3} are attributable to " +
                        "the ballistic gap comparison (jetting {3}, grounded {4}, no-ground " +
                        "{5}, unclassified {6}). Quantizing gapNow/gapAhead cannot govern the " +
                        "majority of the observed instability at any quantum, so the plan's " +
                        "primary mitigation is the wrong instrument for it.",
                        causesAtTarget.Ballistic, causesAtTarget.Total, targetEpsilon,
                        causesAtTarget.Jetting, causesAtTarget.Grounded,
                        causesAtTarget.NoGround, causesAtTarget.Unclassified));

            if (!found)
                return new Recommendation(
                    false, 0f, 0f, targetEpsilon, 0f, 0f, targetMaxDelta, VerdictNoCandidate,
                    string.Format(CultureInfo.InvariantCulture,
                        "no (quantum, hysteresis) in the swept grid reaches zero predicate " +
                        "disagreement at epsilon {0:G3} without either mutating the " +
                        "unperturbed branch sequence or leaving an operand inside the " +
                        "measured noise of a rounding boundary. Per B2-2 Done 4 this is an " +
                        "off-ramp trigger: D-3 plans server-confirmed attachment transitions " +
                        "with a local grace window instead of predicate-input quantization.",
                        targetEpsilon));

            if (targetMaxDelta >= HardCorrectionMetres)
                return new Recommendation(
                    true, best.Quantum, best.Hysteresis, targetEpsilon,
                    best.FlipsPerSkiMinute, best.BandWidthMetres, targetMaxDelta,
                    VerdictTrajectoryDominates,
                    string.Format(CultureInfo.InvariantCulture,
                        "q={0:G3} h={1:G3} holds the branch at epsilon {2:G3}, but the two " +
                        "runs already separate by {3:F2} m (>= {4:F1} m hard-correction " +
                        "threshold) at that epsilon. Stabilising the branch does not buy D-3 " +
                        "what it needs, because the trajectory diverges past the correction " +
                        "budget without help from the branch.",
                        best.Quantum, best.Hysteresis, targetEpsilon, targetMaxDelta,
                        HardCorrectionMetres));

            return new Recommendation(
                true, best.Quantum, best.Hysteresis, targetEpsilon,
                best.FlipsPerSkiMinute, best.BandWidthMetres, targetMaxDelta,
                VerdictSupported,
                string.Format(CultureInfo.InvariantCulture,
                    "smallest absorbed-noise band ({0:G3} m) with zero predicate " +
                    "disagreement, zero unperturbed branch mutation and zero bin-edge hazard " +
                    "at epsilon {1:G3}; closed-loop separation at that epsilon is {2:F3} m.",
                    best.BandWidthMetres, targetEpsilon, targetMaxDelta));
        }

        static bool NearlyEqual(float a, float b)
        {
            return Math.Abs(a - b) <= 1e-9f + 1e-4f * Math.Max(Math.Abs(a), Math.Abs(b));
        }

        // ── artifact ───────────────────────────────────────────────────────────────

        public readonly struct TapeStats
        {
            public readonly int Ticks;
            public readonly int SkiTicks;
            public readonly int AirborneTicks;
            public readonly int Detaches;
            public readonly int Reattaches;
            public readonly int BallisticDetaches;
            public readonly int JettingDetaches;
            public readonly float StartZ;
            public readonly float EndZ;

            public TapeStats(int ticks, int skiTicks, int airborneTicks, int detaches,
                             int reattaches, int ballisticDetaches, int jettingDetaches,
                             float startZ, float endZ)
            {
                Ticks = ticks;
                SkiTicks = skiTicks;
                AirborneTicks = airborneTicks;
                Detaches = detaches;
                Reattaches = reattaches;
                BallisticDetaches = ballisticDetaches;
                JettingDetaches = jettingDetaches;
                StartZ = startZ;
                EndZ = endZ;
            }
        }

        /// <summary>
        /// Walks a single trace and counts the transitions the tape-validity gate needs. A
        /// detach is classified ballistic when the motor was attached, not jetting, still
        /// grounded, and the recorded drop cleared <c>detachClearance</c> — i.e. the branch
        /// B2-2 exists to measure actually fired, rather than the tape merely jetting off
        /// the ground.
        /// </summary>
        public static TapeStats Summarize(
            IReadOnlyList<PredicateSample> trace, float detachClearance)
        {
            if (trace == null || trace.Count == 0)
                return new TapeStats(0, 0, 0, 0, 0, 0, 0, 0f, 0f);

            int ski = 0, airborne = 0, detaches = 0, reattaches = 0, ballistic = 0, jetting = 0;
            bool previousAttached = false;

            for (int i = 0; i < trace.Count; i++)
            {
                PredicateSample s = trace[i];
                if (s.Skiing) ski++;
                if (!s.Grounded) airborne++;

                if (previousAttached && !s.Attached)
                {
                    detaches++;
                    if (s.Jetting) jetting++;
                    else if (s.Grounded && s.SkiHeld &&
                             (!s.HaveAheadGround || s.RawDrop > detachClearance)) ballistic++;
                }
                else if (!previousAttached && s.Attached) reattaches++;

                previousAttached = s.Attached;
            }

            return new TapeStats(
                trace.Count, ski, airborne, detaches, reattaches, ballistic, jetting,
                trace[0].PosZ, trace[trace.Count - 1].PosZ);
        }

        /// <summary>
        /// The machine-readable grid. Hand-rolled because JsonUtility cannot serialise
        /// nested arrays of structs and the test assembly has no third-party serialiser.
        /// Non-finite floats are emitted as null, which keeps the file valid JSON.
        /// </summary>
        public static string ToJson(
            string commit, string unityVersion, string utcDate,
            TapeStats tape, float replicaFidelity, FlipCauses causesAtTarget,
            IReadOnlyList<GridCell> cells, in Recommendation recommendation)
        {
            var sb = new StringBuilder(64 * 1024);
            sb.Append("{\n");
            sb.Append("  \"schema\": \"").Append(Schema).Append("\",\n");
            sb.Append("  \"bundle\": \"B2-2\",\n");
            sb.Append("  \"commit\": \"").Append(Escape(commit)).Append("\",\n");
            sb.Append("  \"unity\": \"").Append(Escape(unityVersion)).Append("\",\n");
            sb.Append("  \"utc_date\": \"").Append(Escape(utcDate)).Append("\",\n");

            sb.Append("  \"preregistration\": {\n");
            sb.Append("    \"target_epsilon_m\": ").Append(Num(TargetEpsilonMetres)).Append(",\n");
            sb.Append("    \"coherence_radius_m\": ").Append(Num(CoherenceRadiusMetres)).Append(",\n");
            sb.Append("    \"replica_fidelity_floor\": ").Append(Num(ReplicaFidelityFloor)).Append(",\n");
            sb.Append("    \"replica_fidelity_hard_floor\": ").Append(Num(ReplicaFidelityHardFloor)).Append(",\n");
            sb.Append("    \"hard_correction_m\": ").Append(Num(HardCorrectionMetres)).Append(",\n");
            sb.Append("    \"admissible\": \"predicate_disagreements==0 && baseline_branch_mutations==0 && bin_edge_hazard_ticks==0\",\n");
            sb.Append("    \"objective\": \"min(quantum/2 + hysteresis), tie-break min hysteresis then min quantum\"\n");
            sb.Append("  },\n");

            sb.Append("  \"tape\": {\n");
            sb.Append("    \"ticks\": ").Append(tape.Ticks).Append(",\n");
            sb.Append("    \"ski_ticks\": ").Append(tape.SkiTicks).Append(",\n");
            sb.Append("    \"airborne_ticks\": ").Append(tape.AirborneTicks).Append(",\n");
            sb.Append("    \"detaches\": ").Append(tape.Detaches).Append(",\n");
            sb.Append("    \"reattaches\": ").Append(tape.Reattaches).Append(",\n");
            sb.Append("    \"ballistic_detaches\": ").Append(tape.BallisticDetaches).Append(",\n");
            sb.Append("    \"jetting_detaches\": ").Append(tape.JettingDetaches).Append(",\n");
            sb.Append("    \"start_z\": ").Append(Num(tape.StartZ)).Append(",\n");
            sb.Append("    \"end_z\": ").Append(Num(tape.EndZ)).Append("\n");
            sb.Append("  },\n");

            sb.Append("  \"replica_fidelity\": ").Append(Num(replicaFidelity)).Append(",\n");

            sb.Append("  \"flip_causes_at_target_epsilon\": {\n");
            sb.Append("    \"ballistic\": ").Append(causesAtTarget.Ballistic).Append(",\n");
            sb.Append("    \"jetting\": ").Append(causesAtTarget.Jetting).Append(",\n");
            sb.Append("    \"grounded\": ").Append(causesAtTarget.Grounded).Append(",\n");
            sb.Append("    \"no_ground\": ").Append(causesAtTarget.NoGround).Append(",\n");
            sb.Append("    \"unclassified\": ").Append(causesAtTarget.Unclassified).Append("\n");
            sb.Append("  },\n");

            sb.Append("  \"cells\": [\n");
            for (int i = 0; i < cells.Count; i++)
            {
                GridCell c = cells[i];
                sb.Append("    {");
                sb.Append("\"epsilon\": ").Append(Num(c.Epsilon));
                sb.Append(", \"quantum\": ").Append(Num(c.Quantum));
                sb.Append(", \"hysteresis\": ").Append(Num(c.Hysteresis));
                sb.Append(", \"attached_flip_count\": ").Append(c.AttachedFlipCount);
                sb.Append(", \"flips_per_ski_minute\": ").Append(Num(c.FlipsPerSkiMinute));
                sb.Append(", \"first_flip_tick\": ").Append(c.FirstFlipTick);
                sb.Append(", \"max_position_delta_m\": ").Append(Num(c.MaxPositionDeltaMetres));
                sb.Append(", \"ticks_to_two_metres\": ").Append(c.TicksToTwoMetres);
                sb.Append(", \"coherent_ticks\": ").Append(c.CoherentTicks);
                sb.Append(", \"predicate_disagreements\": ").Append(c.PredicateDisagreements);
                sb.Append(", \"predicate_disagreements_full\": ").Append(c.PredicateDisagreementsFull);
                sb.Append(", \"bin_edge_hazard_ticks\": ").Append(c.BinEdgeHazardTicks);
                sb.Append(", \"baseline_branch_mutations\": ").Append(c.BaselineBranchMutations);
                sb.Append(", \"max_abs_margin_m\": ").Append(Num(c.MaxAbsMarginMetres));
                sb.Append(", \"min_abs_margin_m\": ").Append(Num(c.MinAbsMarginMetres));
                sb.Append(", \"band_width_m\": ").Append(Num(c.BandWidthMetres));
                sb.Append(i < cells.Count - 1 ? "},\n" : "}\n");
            }
            sb.Append("  ],\n");

            sb.Append("  \"recommendation\": {\n");
            sb.Append("    \"exists\": ").Append(recommendation.Exists ? "true" : "false").Append(",\n");
            sb.Append("    \"verdict\": \"").Append(Escape(recommendation.Verdict)).Append("\",\n");
            sb.Append("    \"quantum\": ").Append(Num(recommendation.Quantum)).Append(",\n");
            sb.Append("    \"hysteresis\": ").Append(Num(recommendation.Hysteresis)).Append(",\n");
            sb.Append("    \"band_width_m\": ").Append(Num(recommendation.BandWidthMetres)).Append(",\n");
            sb.Append("    \"survives_epsilon\": ").Append(Num(recommendation.SurvivesEpsilon)).Append(",\n");
            sb.Append("    \"residual_flips_per_ski_minute\": ").Append(Num(recommendation.ResidualFlipsPerSkiMinute)).Append(",\n");
            sb.Append("    \"closed_loop_max_position_delta_m\": ").Append(Num(recommendation.MaxPositionDeltaMetres)).Append(",\n");
            sb.Append("    \"rationale\": \"").Append(Escape(recommendation.Rationale)).Append("\"\n");
            sb.Append("  }\n");
            sb.Append("}\n");
            return sb.ToString();
        }

        static string Num(float v)
        {
            if (float.IsNaN(v) || float.IsInfinity(v)) return "null";
            return v.ToString("R", CultureInfo.InvariantCulture);
        }

        static string Escape(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            var sb = new StringBuilder(s.Length + 16);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < ' ') sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(c);
                        break;
                }
            }
            return sb.ToString();
        }

        /// <summary>Console table. The artifact is the record; this is for the operator.</summary>
        public static string FormatTable(IReadOnlyList<GridCell> cells)
        {
            var sb = new StringBuilder();
            sb.AppendLine("  eps      q        h        | closed: flips  maxdpos  >2m@ | open: coh  disagree  hazard  mutate  band");
            sb.AppendLine("  ---------------------------+-----------------------------+--------------------------------------------");
            for (int i = 0; i < cells.Count; i++)
            {
                GridCell c = cells[i];
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                    "  {0,-8:G2} {1,-8:G2} {2,-8:G2} | {3,12} {4,8:F3} {5,4} | {6,9} {7,9} {8,7} {9,7} {10,6:G3}",
                    c.Epsilon, c.Quantum, c.Hysteresis,
                    c.AttachedFlipCount, c.MaxPositionDeltaMetres,
                    c.TicksToTwoMetres < 0 ? "none" : c.TicksToTwoMetres.ToString(CultureInfo.InvariantCulture),
                    c.CoherentTicks, c.PredicateDisagreements, c.BinEdgeHazardTicks,
                    c.BaselineBranchMutations, c.BandWidthMetres));
            }
            return sb.ToString();
        }
    }
}
