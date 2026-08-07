// PROPOSED — not compiled from docs/. Intended Asset path:
//   Assets/Tests/PlayMode/AttachmentQuantizationGridTests.cs
// See docs/proposed/b2-attachment/README.proposed.md before copying.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using NUnit.Framework;
using Tarsiege.Simulation;
using UnityEngine;
using UnityEngine.TestTools;

namespace Tarsiege.Tests
{
    /// <summary>
    /// B2-2 — the attachment sensitivity grid (docs/MULTIPLAYER_B2_D_EXECUTION_MAP.md §3).
    ///
    /// THE QUESTION. At what perturbation magnitude does <c>PlayerMotor._attached</c> flip,
    /// and what quantum applied to the predicate INPUTS drives the flip rate to zero at that
    /// magnitude? D-3's primary attachment mitigation stands or falls on that number.
    ///
    /// WHAT THIS FILE MAY AND MAY NOT DO. B2-2 is lane-free and test-only: it modifies no
    /// shipping file. That has one hard consequence which shapes the whole design — the
    /// motor cannot be quantized, because quantizing it means editing
    /// <c>PlayerMotor.BallisticClearsSurface</c>, which is D-3's lane slot. So the
    /// experiment is split:
    ///
    ///   * the EPSILON axis is closed loop and real. Two runs of the unmodified motor from
    ///     start positions differing by epsilon, compared tick by tick. Flip counts, position
    ///     delta and ticks-to-2 m all come from the shipping code path.
    ///
    ///   * the QUANTUM x HYSTERESIS axis is open loop. Each tick records the continuous
    ///     inputs to the discrete branch, re-derived through the same public static casts the
    ///     motor uses (<c>GroundProbe.SampleGroundAt</c>) and the same arithmetic
    ///     (<c>PlayerMotor.cs:759-782</c>). <see cref="AttachmentPredicateGrid"/> then replays
    ///     the branch over those recordings under each candidate. That is a replica, not the
    ///     motor, and <see cref="PredicateReplica_ReproducesTheMotorsOwnBranch"/> measures and
    ///     gates how closely it tracks the real thing before any recommendation is made.
    ///
    /// WHAT REFUTATION LOOKS LIKE. B2-2 succeeds by producing a decision, not a green. Four
    /// distinct outcomes are recorded in the artifact's <c>recommendation.verdict</c>:
    /// a quantum is named; no candidate holds the branch (off-ramp per Done 4); the flips are
    /// not the ballistic branch's to fix; or the trajectory already exceeds the correction
    /// budget so stabilising the branch buys D-3 nothing. Only the first supports building
    /// the primary mitigation.
    ///
    /// GEOMETRY. The B1-era probe (<c>AttachmentDeterminismTests</c>) skis a single flat
    /// ramp, on which the ballistic detach test never fires — every detach there is a
    /// jetting detach. A grid measured on that course sweeps a branch that never executed and
    /// returns zeros that read as "robust". This fixture therefore builds a CREST: two slabs
    /// meeting along a convex break, so the terrain genuinely outruns gravity and
    /// <c>BallisticClearsSurface</c> is exercised. The tape gate below refuses to proceed
    /// unless it fired.
    /// </summary>
    public class AttachmentQuantizationGridTests
    {
        const float Dt = 1f / 120f;             // PlayerMotor.tickRate default

        // ── crest geometry ─────────────────────────────────────────────────────────
        const float UpperAngle = 22f;           // holds a ski line
        const float LowerAngle = 40f;           // steep enough that the ground falls away
        const float CrestZ = -3f;               // world z where the two surfaces meet
        const float UpperStartZ = -300f;
        const float LowerEndZ = 400f;
        const float SlabWidth = 120f;
        const float SlabThickness = 2f;
        const float HalfThickness = SlabThickness * 0.5f;

        /// <summary>
        /// The upper slab is carried this far PAST the crest so the two colliders overlap
        /// instead of leaving a hairline hole at the seam — a hole would make the near cast
        /// miss, producing a no-ground detach that looks like a ballistic one. Past the crest
        /// the upper surface is above the lower, so the overlap can only ever be a step DOWN
        /// of <c>overlap * (tan(lower) - tan(upper))</c> ~ 4 cm, two orders below the
        /// 1.5 m the break itself contributes over the look-ahead horizon.
        /// </summary>
        const float SeamOverlap = 0.1f;

        const float StartZ = -200f;
        const float StartHeightAboveSurface = 1f;

        // ── tape ───────────────────────────────────────────────────────────────────
        const int SettleTicks = 180;
        const int CarveRightTicks = 120;
        const int JetBurstTicks = 60;
        const int AirborneTicks = 90;
        const int LandTicks = 150;
        const int CarveLeftTicks = 120;
        const int JetWhileSkiingTicks = 60;
        const int FinalSkiTicks = 720;          // must be long enough to reach the crest

        // ── sweep axes ─────────────────────────────────────────────────────────────
        // Epsilon and quantum are exactly the exec map's grid. Hysteresis is this
        // candidate's addition; see README.proposed.md §"Schema deviations".
        static readonly float[] Epsilons = { 1e-6f, 1e-5f, 1e-4f, 1e-3f, 1e-2f };
        static readonly float[] Quanta = { 0f, 1e-3f, 5e-3f, 1e-2f, 2.5e-2f, 5e-2f };
        static readonly float[] Hystereses = { 0f, 1e-3f, 5e-3f, 1e-2f, 2.5e-2f };

        // ── replica coupling to PlayerMotor's private cast spans ───────────────────
        // PlayerMotor.cs:86-87 (NearCastUp/NearCastDown) and :764-765 (the look-ahead
        // cast). They are private consts, so the replica restates them. If the motor
        // changes them, ReplicaFidelity falls and the fidelity gate fails loudly —
        // which is the intended failure mode, not a silent drift.
        const float NearCastUp = 1.5f;
        const float NearCastDown = 4f;
        const float AheadCastUp = 2f;
        const float AheadCastDown = 400f;

        GameObject _upperSlab;
        GameObject _lowerSlab;
        GameObject _player;
        PlayerMotor _motor;
        GroundProbe _probe;

        /// <summary>Caller-owned results buffer the landed SampleGroundAt signature requires.</summary>
        readonly SimQueryHit[] _castHits = new SimQueryHit[8];

        /// <summary>For the geometry gate, which builds no player and so has no bound probe.</summary>
        readonly OfflineWorldQuery _geometryWorld = new OfflineWorldQuery();
        CharacterController _controller;
        EnergyPool _energy;

        // ── analytic surfaces ──────────────────────────────────────────────────────

        /// <summary>
        /// Top-surface height of a slab whose centre plane passes through
        /// <paramref name="yOffset"/> at z = 0, rotated <paramref name="angleDeg"/> about X.
        /// Plane: cos(a)(y - yOffset) + sin(a) z = halfThickness.
        /// </summary>
        static float PlaneY(float angleDeg, float z, float yOffset)
        {
            float a = angleDeg * Mathf.Deg2Rad;
            return yOffset + (HalfThickness - Mathf.Sin(a) * z) / Mathf.Cos(a);
        }

        /// <summary>Vertical shift that makes the lower slab's surface meet the upper's at the crest.</summary>
        static float LowerYOffset()
        {
            return PlaneY(UpperAngle, CrestZ, 0f) - PlaneY(LowerAngle, CrestZ, 0f);
        }

        static float UpperSurfaceY(float z) { return PlaneY(UpperAngle, z, 0f); }
        static float LowerSurfaceY(float z) { return PlaneY(LowerAngle, z, LowerYOffset()); }

        /// <summary>The composite course: upper slab before the crest, lower slab after.</summary>
        static float CourseSurfaceY(float z)
        {
            return z <= CrestZ + SeamOverlap ? UpperSurfaceY(z) : LowerSurfaceY(z);
        }

        // ── scene ──────────────────────────────────────────────────────────────────

        /// <summary>
        /// Sliding the slab along its own surface direction leaves its plane unchanged, so
        /// the analytic surface functions above stay exact for any span or centre.
        /// </summary>
        static GameObject BuildSlab(string name, float angleDeg, float yOffset,
                                    float zCentre, float zSpan)
        {
            float a = angleDeg * Mathf.Deg2Rad;
            float cos = Mathf.Cos(a);
            float sin = Mathf.Sin(a);

            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.localScale = new Vector3(SlabWidth, SlabThickness, zSpan / cos);
            go.transform.rotation = Quaternion.Euler(angleDeg, 0f, 0f);
            go.transform.position = new Vector3(0f, yOffset, 0f)
                                    + new Vector3(0f, -sin, cos) * (zCentre / cos);
            go.layer = GameLayers.Terrain;
            return go;
        }

        void BuildCourse()
        {
            float upperEnd = CrestZ + SeamOverlap;
            _upperSlab = BuildSlab("CrestUpper", UpperAngle, 0f,
                (UpperStartZ + upperEnd) * 0.5f, upperEnd - UpperStartZ);
            _lowerSlab = BuildSlab("CrestLower", LowerAngle, LowerYOffset(),
                (CrestZ + LowerEndZ) * 0.5f, LowerEndZ - CrestZ);

            // MODERNIZED 2026-08-07 — REQUIRED, and it is an isolation bug rather than a gate
            // problem. The slabs are created and their transforms written in one frame, and a
            // query issued before the physics scene has taken those writes finds nothing.
            // CourseGeometryMatchesItsAnalyticSurface PASSES in isolation and FAILED after the
            // sweep for exactly this reason ("no collider under z = -290.0"), which reads as a
            // hole in the course and is not one. Syncing here rather than at the call sites
            // means no future caller can forget it.
            Physics.SyncTransforms();
        }

        static Vector3 StartPosition()
        {
            return new Vector3(0f, CourseSurfaceY(StartZ) + StartHeightAboveSurface, StartZ);
        }

        void BuildPlayer(Vector3 position)
        {
            var armor = Resources.Load<ArmorDefinition>(TarsiegePaths.ArmorDir + "Light");
            Assert.IsNotNull(armor, "real armor asset missing — run ForgeGameAssets: " +
                TarsiegePaths.ArmorDir + "Light");

            _player = new GameObject("GridPlayer") { layer = GameLayers.Player };
            _player.transform.position = position;
            _controller = _player.AddComponent<CharacterController>();
            _probe = _player.AddComponent<GroundProbe>();
            // MODERNIZED 2026-08-07. GroundProbe's queries are an INJECTED capability now, not
            // the static physics scene. Bind the production offline implementor — the same one
            // AttachmentDeterminismTests.cs:117 binds — never a hand-written double: a double
            // would make the replica measure the double's arithmetic instead of the motor's,
            // which is the exact failure `replica_fidelity` exists to catch.
            _probe.BindWorldQuery(new OfflineWorldQuery());
            _energy = _player.AddComponent<EnergyPool>();
            _motor = _player.AddComponent<PlayerMotor>();
            _motor.ApplyArmor(armor);
            _energy.SetFull(); // capacity changed after Awake
        }

        void DestroyPlayer()
        {
            if (_player != null) UnityEngine.Object.DestroyImmediate(_player);
            _player = null;
            _motor = null;
            _probe = null;
            _controller = null;
            _energy = null;
        }

        [TearDown]
        public void TearDown()
        {
            DestroyPlayer();
            if (_upperSlab != null) UnityEngine.Object.DestroyImmediate(_upperSlab);
            if (_lowerSlab != null) UnityEngine.Object.DestroyImmediate(_lowerSlab);
            _upperSlab = null;
            _lowerSlab = null;
        }

        // ── the tape ───────────────────────────────────────────────────────────────

        readonly struct Command
        {
            public readonly Vector2 Move;
            public readonly bool Space;
            public readonly bool Ski;

            public Command(Vector2 move, bool space, bool ski)
            {
                Move = move;
                Space = space;
                Ski = ski;
            }
        }

        /// <summary>
        /// The B1 course's transitions, then a long ski leg that carries the player over the
        /// crest. The jet phases sit early so the ballistic break is met attached and under
        /// ski — the one configuration in which the branch under study can fire.
        /// </summary>
        static List<Command> BuildGridTape()
        {
            var cmds = new List<Command>(1600);
            var forward = new Vector2(0f, 1f);
            var carveLeft = new Vector2(-0.7f, 0.7f);
            var carveRight = new Vector2(0.7f, 0.7f);

            void Hold(int ticks, Vector2 move, bool space, bool ski)
            {
                for (int i = 0; i < ticks; i++) cmds.Add(new Command(move, space, ski));
            }

            Hold(SettleTicks, forward, false, true);          // settle and build speed
            Hold(CarveRightTicks, carveRight, false, true);   // lateral stress on the constraint
            Hold(JetBurstTicks, forward, true, false);        // jetting detach
            Hold(AirborneTicks, forward, false, false);       // airborne
            Hold(LandTicks, forward, false, true);            // land + reattach under ski
            Hold(CarveLeftTicks, carveLeft, false, true);     // carve the other way
            Hold(JetWhileSkiingTicks, forward, true, true);   // the ambiguous case
            Hold(FinalSkiTicks, forward, false, true);        // run the crest

            return cmds;
        }

        // ── the run ────────────────────────────────────────────────────────────────

        /// <summary>
        /// Drives <c>PlayerMotor.Tick</c> directly at a fixed dt, and after each tick
        /// re-derives the branch's continuous inputs with the motor's own public static
        /// probe. The site is post-tick, so it carries the surface snap's <c>excess</c> as a
        /// vertical offset relative to the motor's internal evaluation point; both runs are
        /// sampled identically, and the fidelity test bounds what that offset costs.
        /// </summary>
        List<AttachmentPredicateGrid.PredicateSample> RunTrace(
            Vector3 startPos, IReadOnlyList<Command> cmds)
        {
            BuildPlayer(startPos);
            _motor.Teleport(startPos, Vector3.zero); // clears _attached and _reattachTimer
            Physics.SyncTransforms();

            float lookahead = Mathf.Max(_motor.detachLookahead, 0.001f);
            float gravity = _motor.gravity;
            float radius = _controller.radius;
            float skin = _controller.skinWidth;

            var trace = new List<AttachmentPredicateGrid.PredicateSample>(cmds.Count);

            for (int i = 0; i < cmds.Count; i++)
            {
                Command c = cmds[i];
                _motor.moveInput = c.Move;
                _motor.spaceHeld = c.Space;
                _motor.skiHeld = c.Ski;
                _motor.Tick(Dt);

                Vector3 here = _motor.transform.position;
                Vector3 velocity = _motor.Velocity;

                // PlayerMotor.cs:769-770 — the ballistic look-ahead point.
                Vector3 predicted = here + velocity * lookahead
                                    + Vector3.down * (0.5f * gravity * lookahead * lookahead);

                bool haveNow = GroundProbe.SampleGroundAt(
                    _probe.World, _castHits, here, NearCastUp, NearCastDown, out SimQueryHit nowHit);
                bool haveAhead = GroundProbe.SampleGroundAt(
                    _probe.World, _castHits, predicted, AheadCastUp, AheadCastDown,
                    out SimQueryHit aheadHit);

                // Absent ground the gap is undefined, not zero — the Have* flags carry that,
                // and every consumer checks them before reading a gap. Zero is used only so
                // the artifact stays finite.
                float gapNow = haveNow ? here.y - nowHit.Point.Y : 0f;
                float gapAhead = haveAhead ? predicted.y - aheadHit.Point.Y : 0f;

                // PlayerMotor.cs:804-805
                Vector3 n = _probe.Normal;
                float restingGap = (radius + skin) / Mathf.Max(n.y, 0.25f) - radius;

                PlayerMovementState state = _motor.CaptureSimulationState();

                trace.Add(new AttachmentPredicateGrid.PredicateSample(
                    i,
                    _motor.Attached, _motor.Skiing, _motor.Jetting, _motor.Grounded, c.Ski,
                    state.ReattachTimer, state.GroundExemptTimer,
                    here.x, here.y, here.z,
                    haveNow, haveAhead, gapNow, gapAhead, restingGap, n.y));
            }

            DestroyPlayer();
            return trace;
        }

        // ── memoized sweep ─────────────────────────────────────────────────────────

        sealed class SweepResult
        {
            public List<AttachmentPredicateGrid.PredicateSample> Baseline;
            public List<AttachmentPredicateGrid.GridCell> Cells;
            public AttachmentPredicateGrid.TapeStats Tape;
            public AttachmentPredicateGrid.FlipCauses CausesAtTarget;
            public AttachmentPredicateGrid.Recommendation Recommendation;
            public float ReplicaFidelity;
            public float DetachClearance;
        }

        static SweepResult _sweep;

        /// <summary>
        /// Domain reload is disabled project-wide, so statics survive between runs of the
        /// suite in one Editor session. Clearing here keeps the memo scoped to a single
        /// fixture run — otherwise a second run would re-emit the first run's artifact.
        /// </summary>
        [OneTimeSetUp]
        public void ClearMemo()
        {
            _sweep = null;
        }

        /// <summary>
        /// Six motor runs (one baseline + one per epsilon), then the whole quantum x
        /// hysteresis plane in pure code. Memoized because three tests consume it and the
        /// physics half is the only expensive part.
        /// </summary>
        IEnumerator EnsureSweep()
        {
            if (_sweep != null) yield break;

            BuildCourse();
            yield return null; // let the colliders register before any cast

            List<Command> tape = BuildGridTape();
            Vector3 start = StartPosition();

            List<AttachmentPredicateGrid.PredicateSample> baseline = RunTrace(start, tape);

            // detachClearance is read off the motor, never hardcoded — a designer changing
            // it must move this measurement with it.
            BuildPlayer(start);
            float detachClearance = _motor.detachClearance;
            DestroyPlayer();

            var cells = new List<AttachmentPredicateGrid.GridCell>(
                Epsilons.Length * Quanta.Length * Hystereses.Length);
            var causesAtTarget = new AttachmentPredicateGrid.FlipCauses();

            for (int e = 0; e < Epsilons.Length; e++)
            {
                float eps = Epsilons[e];
                List<AttachmentPredicateGrid.PredicateSample> perturbed =
                    RunTrace(start + new Vector3(eps, 0f, 0f), tape);

                int coherent = AttachmentPredicateGrid.CoherentTickCount(baseline, perturbed);
                var causes = AttachmentPredicateGrid.ClassifyFlips(
                    baseline, perturbed, coherent, detachClearance);

                if (Mathf.Abs(eps - AttachmentPredicateGrid.TargetEpsilonMetres) <= eps * 1e-3f)
                    causesAtTarget = causes;

                for (int q = 0; q < Quanta.Length; q++)
                    for (int h = 0; h < Hystereses.Length; h++)
                        cells.Add(AttachmentPredicateGrid.Evaluate(
                            baseline, perturbed, eps, Quanta[q], Hystereses[h],
                            detachClearance, Dt));

                yield return null; // keep the Editor responsive between runs
            }

            float fidelity = AttachmentPredicateGrid.ReplicaFidelity(baseline, detachClearance);

            _sweep = new SweepResult
            {
                Baseline = baseline,
                Cells = cells,
                Tape = AttachmentPredicateGrid.Summarize(baseline, detachClearance),
                CausesAtTarget = causesAtTarget,
                ReplicaFidelity = fidelity,
                DetachClearance = detachClearance,
                Recommendation = AttachmentPredicateGrid.Select(
                    cells, AttachmentPredicateGrid.TargetEpsilonMetres, fidelity, causesAtTarget)
            };
        }

        // ── 1. geometry gate ───────────────────────────────────────────────────────

        /// <summary>
        /// The analytic surface the start position is derived from must be the surface the
        /// colliders actually present. A slab misplaced by a metre puts the player under the
        /// course, which free-falls the whole tape and yields a clean sweep of zeros — the
        /// same false green the B1 probe warns about, arrived at through geometry instead of
        /// through the tape.
        /// </summary>
        [UnityTest]
        public IEnumerator CourseGeometryMatchesItsAnalyticSurface()
        {
            BuildCourse();
            yield return null;

            Assert.AreEqual(UpperSurfaceY(CrestZ), LowerSurfaceY(CrestZ), 1e-3f,
                "the two slabs do not meet at the crest — the composite surface has a step, " +
                "so any detach measured there is a cliff artifact rather than a crest");

            Assert.Less(LowerSurfaceY(CrestZ + 50f), UpperSurfaceY(CrestZ + 50f) - 10f,
                "past the crest the lower surface must fall well away from the upper one, " +
                "or the ballistic branch has nothing to detect");

            float[] probes =
            {
                UpperStartZ + 10f, StartZ, CrestZ - 20f, CrestZ - 1f,
                CrestZ + 20f, CrestZ + 120f, LowerEndZ - 10f
            };

            foreach (float z in probes)
            {
                float expected = CourseSurfaceY(z);
                // A standalone query, NOT _probe.World: this gate runs BuildCourse() without
                // BuildPlayer(), so there is no probe to borrow one from. Same production
                // implementor either way — the gate asserts collider placement, and the
                // world query is how it reaches the colliders.
                bool hitGround = GroundProbe.SampleGroundAt(
                    _geometryWorld, _castHits, new Vector3(0f, expected, z), 5f, 50f,
                    out SimQueryHit hit);

                Assert.IsTrue(hitGround, string.Format(CultureInfo.InvariantCulture,
                    "no collider under z = {0:F1}; the course has a hole there and a cast " +
                    "through it produces a no-ground detach that mimics a ballistic one", z));
                Assert.AreEqual(expected, hit.Point.Y, 0.02f,
                    string.Format(CultureInfo.InvariantCulture,
                        "collider surface at z = {0:F1} is {1:F3} m, analytic surface is " +
                        "{2:F3} m — StartPosition() is derived from the analytic form, so " +
                        "they must agree", z, hit.Point.Y, expected));
            }
        }

        // ── 2. tape gate — first, and it gates ─────────────────────────────────────

        /// <summary>
        /// Per the exec map: at least one detach, one reattach, some airborne ticks and some
        /// ski ticks. This fixture adds the requirement the B1 probe could not make — at
        /// least one BALLISTIC detach. A tape that only ever detaches by jetting sweeps a
        /// branch that never ran, and every quantum then appears to work.
        /// </summary>
        [UnityTest]
        public IEnumerator TapeExercisesEveryAttachmentTransition()
        {
            yield return EnsureSweep();

            Debug.Log(FormatTapeSummary(_sweep.Tape));
            AssertTapeIsValid(_sweep.Tape);
        }

        static string FormatTapeSummary(AttachmentPredicateGrid.TapeStats t)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "=== B2-2 TAPE ===\n" +
                "ticks {0} ({1:F1} s)  ski {2}  airborne {3}\n" +
                "detaches {4} (ballistic {5}, jetting {6})  reattaches {7}\n" +
                "z travelled {8:F1} -> {9:F1} (crest at {10:F1})",
                t.Ticks, t.Ticks * Dt, t.SkiTicks, t.AirborneTicks,
                t.Detaches, t.BallisticDetaches, t.JettingDetaches, t.Reattaches,
                t.StartZ, t.EndZ, CrestZ);
        }

        /// <summary>
        /// Called by the gate test AND by the sweep before it writes anything. NUnit does not
        /// promise execution order inside a fixture, so relying on the gate test to run first
        /// would let an invalid tape produce a published artifact.
        /// </summary>
        static void AssertTapeIsValid(AttachmentPredicateGrid.TapeStats t)
        {
            Assert.Greater(t.SkiTicks, 0, "the tape never entered the ski state");
            Assert.Greater(t.AirborneTicks, 0, "the tape never left the ground");
            Assert.GreaterOrEqual(t.Detaches, 1, "the tape never detached");
            Assert.GreaterOrEqual(t.Reattaches, 1, "the tape never reattached");

            Assert.GreaterOrEqual(t.BallisticDetaches, 1, string.Format(
                CultureInfo.InvariantCulture,
                "the tape never took the BALLISTIC detach branch — it reached z = {0:F1} " +
                "and the crest is at z = {1:F1}. Every quantum in the grid would then " +
                "report zero flips for a predicate that never executed, which reads as " +
                "'the branch is robust' and invites skipping D-3's mitigation. Retune: " +
                "raise FinalSkiTicks, or move StartZ closer to the crest, until the run " +
                "crosses it attached and under ski.", t.EndZ, CrestZ));
        }

        // ── 3. harness gate ────────────────────────────────────────────────────────

        /// <summary>
        /// Zero perturbation must reproduce the trace exactly. If it does not, the harness is
        /// measuring scene state or frame order rather than float sensitivity, and no row of
        /// the grid means anything.
        /// </summary>
        [UnityTest]
        public IEnumerator SelfReproducible_UnderTheGridTape()
        {
            BuildCourse();
            yield return null;

            List<Command> tape = BuildGridTape();
            Vector3 start = StartPosition();

            List<AttachmentPredicateGrid.PredicateSample> a = RunTrace(start, tape);
            List<AttachmentPredicateGrid.PredicateSample> b = RunTrace(start, tape);

            Assert.AreEqual(a.Count, b.Count, "the two runs consumed different tape lengths");

            int skiTicks = 0;
            for (int i = 0; i < a.Count; i++) if (a[i].Skiing) skiTicks++;
            Assert.Greater(skiTicks, 0,
                "the course never entered the ski state — two identical free-falls match " +
                "trivially, so this gate would pass without touching the attachment branch");

            for (int i = 0; i < a.Count; i++)
            {
                Assert.AreEqual(a[i].Attached, b[i].Attached, string.Format(
                    CultureInfo.InvariantCulture,
                    "identical inputs produced different attachment states at tick {0}", i));
                Assert.AreEqual(0f, a[i].Distance(b[i]), 1e-4f, string.Format(
                    CultureInfo.InvariantCulture,
                    "identical inputs produced different positions at tick {0}", i));
            }
        }

        // ── 4. instrument gate ─────────────────────────────────────────────────────

        /// <summary>
        /// The open-loop half of the grid is only worth reading if the replica takes the same
        /// branch the motor took. This measures that directly: replay the recorded inputs
        /// through the unquantized replica and compare against the motor's own
        /// <c>Attached</c> sequence, tick for tick.
        ///
        /// Below <see cref="AttachmentPredicateGrid.ReplicaFidelityHardFloor"/> the replica is
        /// not tracking the branch at all and this fails. Between the hard floor and
        /// <see cref="AttachmentPredicateGrid.ReplicaFidelityFloor"/> it passes, but
        /// <c>Select</c> refuses to name a quantum and records
        /// <c>instrument_inadequate_replica_fidelity</c> — an honest third outcome, distinct
        /// from both "the mitigation works" and "the mitigation is refuted".
        /// </summary>
        [UnityTest]
        public IEnumerator PredicateReplica_ReproducesTheMotorsOwnBranch()
        {
            yield return EnsureSweep();

            float fidelity = _sweep.ReplicaFidelity;

            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "=== B2-2 REPLICA FIDELITY ===\n" +
                "{0:P2} of {1} ticks (defensible floor {2:P0}, hard floor {3:P0})",
                fidelity, _sweep.Baseline.Count,
                AttachmentPredicateGrid.ReplicaFidelityFloor,
                AttachmentPredicateGrid.ReplicaFidelityHardFloor));

            Assert.GreaterOrEqual(fidelity, AttachmentPredicateGrid.ReplicaFidelityHardFloor,
                string.Format(CultureInfo.InvariantCulture,
                    "the branch replica reproduced only {0:P2} of PlayerMotor's own " +
                    "attachment sequence. The quantum axis of this grid is computed through " +
                    "that replica, so below {1:P0} it is measuring the replica's arithmetic " +
                    "rather than the motor's. Check the cast spans restated at the top of " +
                    "this file against PlayerMotor.cs:86-87 and :764-765 before reading any " +
                    "cell.", fidelity, AttachmentPredicateGrid.ReplicaFidelityHardFloor));
        }

        // ── 5. the sweep ───────────────────────────────────────────────────────────

        /// <summary>
        /// The measurement. Gates on completeness only — a cell's value is evidence, not a
        /// pass condition, and the primary hypothesis is free to lose here.
        /// </summary>
        [UnityTest]
        public IEnumerator AttachmentFlips_ByEpsilonAndCandidateQuantum()
        {
            yield return EnsureSweep();

            AssertTapeIsValid(_sweep.Tape);

            int expected = Epsilons.Length * Quanta.Length * Hystereses.Length;
            Assert.AreEqual(expected, _sweep.Cells.Count,
                "the grid is incomplete; a missing cell is a missing row of evidence");

            for (int e = 0; e < Epsilons.Length; e++)
                for (int q = 0; q < Quanta.Length; q++)
                    for (int h = 0; h < Hystereses.Length; h++)
                    {
                        bool present = false;
                        for (int i = 0; i < _sweep.Cells.Count && !present; i++)
                        {
                            AttachmentPredicateGrid.GridCell c = _sweep.Cells[i];
                            present = c.Epsilon == Epsilons[e] && c.Quantum == Quanta[q] &&
                                      c.Hysteresis == Hystereses[h];
                        }
                        Assert.IsTrue(present, string.Format(CultureInfo.InvariantCulture,
                            "no cell for epsilon {0:G3} x quantum {1:G3} x hysteresis {2:G3}",
                            Epsilons[e], Quanta[q], Hystereses[h]));
                    }

            string path = WriteArtifact();

            var report = new StringBuilder();
            report.AppendLine("=== B2-2 — ATTACHMENT SENSITIVITY GRID ===");
            report.AppendLine("artifact: " + path);
            report.AppendLine(AttachmentPredicateGrid.FormatTable(_sweep.Cells));
            report.AppendLine("verdict:  " + _sweep.Recommendation.Verdict);
            report.AppendLine("rationale: " + _sweep.Recommendation.Rationale);
            report.AppendLine();
            report.AppendLine("Reading it (docs/proposed/b2-attachment/README.proposed.md):");
            report.AppendLine("  'closed' columns are the unmodified motor and vary with epsilon only.");
            report.AppendLine("  'open' columns are the branch replica and are what the candidate moves.");
            report.AppendLine("  disagree > 0 at every (q, h) for epsilon 1e-3 -> off-ramp, per Done 4.");
            Debug.Log(report.ToString());
        }

        // ── 6. the cost side of the recommendation ─────────────────────────────────

        /// <summary>
        /// A mitigation that holds the branch but shifts the trajectory past the correction
        /// budget costs more than it buys. Two things are checked, and only when there is a
        /// recommendation to check: the candidate must not change the unperturbed run's
        /// branch sequence (so it cannot move <c>MovementTests</c> or the
        /// <c>FixedStepEquivalenceTests</c> golden course), and the closed-loop separation at
        /// the epsilon it survives must sit under the 2 m hard-correction threshold.
        ///
        /// When there is no recommendation this test asserts the OFF-RAMP was recorded
        /// properly instead. Refutation is a result; it is not permitted to be silent, and it
        /// is not permitted to be dressed up as a pass with no evidence behind it.
        /// </summary>
        [UnityTest]
        public IEnumerator RecommendedCandidate_IsBelowTheHardCorrectionThreshold()
        {
            yield return EnsureSweep();

            AttachmentPredicateGrid.Recommendation r = _sweep.Recommendation;

            if (!r.Exists || r.Verdict != AttachmentPredicateGrid.VerdictSupported)
            {
                Assert.IsNotEmpty(r.Verdict, "a refutation must carry a verdict code");
                Assert.IsNotEmpty(r.Rationale, "a refutation must carry its reasoning");

                Debug.LogWarning(
                    "=== B2-2 OFF-RAMP: PRIMARY ATTACHMENT MITIGATION NOT SUPPORTED ===\n" +
                    "verdict:   " + r.Verdict + "\n" +
                    "rationale: " + r.Rationale + "\n" +
                    "D-3 must plan server-confirmed attachment transitions with a local " +
                    "grace window rather than predicate-input quantization. This test " +
                    "passes: the bundle's deliverable is a decision, and the decision is " +
                    "recorded in the artifact.");
                yield break;
            }

            AttachmentPredicateGrid.GridCell chosen = default(AttachmentPredicateGrid.GridCell);
            bool found = false;
            for (int i = 0; i < _sweep.Cells.Count && !found; i++)
            {
                AttachmentPredicateGrid.GridCell c = _sweep.Cells[i];
                if (c.Quantum == r.Quantum && c.Hysteresis == r.Hysteresis &&
                    c.Epsilon == r.SurvivesEpsilon)
                {
                    chosen = c;
                    found = true;
                }
            }
            Assert.IsTrue(found, "the recommendation names a cell that is not in the grid");

            Assert.AreEqual(0, chosen.BaselineBranchMutations,
                "the recommended candidate changes the UNPERTURBED run's branch sequence, so " +
                "it is a gameplay change, not a stabilisation. Per D-3's hazard note the " +
                "correct response is the fallback, never a wider tolerance on the golden course");

            Assert.Less(r.MaxPositionDeltaMetres, AttachmentPredicateGrid.HardCorrectionMetres,
                string.Format(CultureInfo.InvariantCulture,
                    "at epsilon {0:G3} the two runs separate by {1:F3} m, at or past the " +
                    "{2:F1} m hard-correction threshold, with the branch held. Holding the " +
                    "branch is then not sufficient for D-3's correction budget",
                    r.SurvivesEpsilon, r.MaxPositionDeltaMetres,
                    AttachmentPredicateGrid.HardCorrectionMetres));

            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "=== B2-2 RECOMMENDATION ===\n" +
                "quantum {0:G4} m, hysteresis {1:G4} m (band {2:G4} m)\n" +
                "survives epsilon {3:G3}; residual {4:F2} flips/ski-minute; " +
                "closed-loop separation {5:F3} m\n{6}",
                r.Quantum, r.Hysteresis, r.BandWidthMetres, r.SurvivesEpsilon,
                r.ResidualFlipsPerSkiMinute, r.MaxPositionDeltaMetres, r.Rationale));
        }

        // ── 7. the quantizer contract D-3 inherits ─────────────────────────────────

        /// <summary>
        /// The grid's rounding must be the rounding <c>StateHashBuilder.AppendQuantized</c>
        /// already ships (<c>SimulationState.cs:97-109</c>), or D-3's <c>PredicateQuantizer</c>
        /// will agree with one of them and disagree with the other. Compared through the hash
        /// itself rather than by re-implementing the comparison, so the check is on the exact
        /// integer that gets hashed.
        /// </summary>
        [Test]
        public void Quantize_MatchesStateHashBuilderRounding()
        {
            float[] values =
            {
                0f, -0f, 0.5f, -0.5f, 1.5f, -1.5f, 2.5f, -2.5f,
                0.0499999f, 0.05f, 0.0500001f, -0.05f,
                0.049999997f, 1.0f / 3.0f, -1.0f / 3.0f,
                123.456f, -123.456f, 1e-7f, -1e-7f
            };
            float[] quanta = { 1e-3f, 5e-3f, 1e-2f, 2.5e-2f, 5e-2f };

            foreach (float q in quanta)
                foreach (float v in values)
                {
                    var expected = new StateHashBuilder();
                    expected.AppendQuantized(v, q);

                    var actual = new StateHashBuilder();
                    actual.AppendInt64(AttachmentPredicateGrid.QuantizeToStep(v, q));

                    Assert.AreEqual(expected.Value, actual.Value, string.Format(
                        CultureInfo.InvariantCulture,
                        "QuantizeToStep({0:R}, {1:R}) does not hash identically to " +
                        "StateHashBuilder.AppendQuantized; D-3's PredicateQuantizer is " +
                        "required to match that rounding", v, q));
                }
        }

        [Test]
        public void Quantize_IsIdempotentAndSymmetricAboutZero()
        {
            float[] quanta = { 1e-3f, 1e-2f, 5e-2f };
            for (int i = -400; i <= 400; i++)
            {
                float v = i * 0.0037f;
                foreach (float q in quanta)
                {
                    float once = AttachmentPredicateGrid.Quantize(v, q);
                    Assert.AreEqual(once, AttachmentPredicateGrid.Quantize(once, q), q * 1e-3f,
                        "quantization must be idempotent");
                    Assert.AreEqual(once, -AttachmentPredicateGrid.Quantize(-v, q), q * 1e-3f,
                        "quantization must be symmetric about zero");
                }
            }
        }

        [Test]
        public void Quantize_OffColumnIsTheIdentity()
        {
            Assert.AreEqual(1.2345f, AttachmentPredicateGrid.Quantize(1.2345f, 0f),
                "quantum 0 is the grid's 'off' column and must not alter the value");
            Assert.Throws<ArgumentOutOfRangeException>(
                () => AttachmentPredicateGrid.QuantizeToStep(1f, 0f),
                "the integer step is undefined for a non-positive quantum");
        }

        // ── artifact ───────────────────────────────────────────────────────────────

        static string ArtifactDirectory()
        {
            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string stamp = DateTime.UtcNow.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
            // Deliberately outside Assets/: an artifact written under Assets/ would be
            // imported, generate a .meta, and show up as a working-tree change.
            return Path.Combine(projectRoot, "Artifacts", "multiplayer-b2-attachment-" + stamp);
        }

        /// <summary>
        /// HEAD's commit, read straight off the git plumbing — the test assembly cannot spawn
        /// a process, and an artifact that cannot name its commit cannot be re-derived.
        /// </summary>
        static string ReadCommit()
        {
            try
            {
                string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
                string gitDir = Path.Combine(projectRoot, ".git");
                if (!Directory.Exists(gitDir)) return "unknown";

                string head = File.ReadAllText(Path.Combine(gitDir, "HEAD")).Trim();
                if (!head.StartsWith("ref:", StringComparison.Ordinal)) return head;

                string refPath = head.Substring(4).Trim();
                string loose = Path.Combine(gitDir, refPath.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(loose)) return File.ReadAllText(loose).Trim();

                string packed = Path.Combine(gitDir, "packed-refs");
                if (File.Exists(packed))
                    foreach (string line in File.ReadAllLines(packed))
                    {
                        if (line.Length == 0 || line[0] == '#' || line[0] == '^') continue;
                        int sp = line.IndexOf(' ');
                        if (sp > 0 && line.Substring(sp + 1).Trim() == refPath)
                            return line.Substring(0, sp);
                    }

                return "unknown";
            }
            catch (IOException)
            {
                return "unknown";
            }
            catch (UnauthorizedAccessException)
            {
                return "unknown";
            }
        }

        string WriteArtifact()
        {
            string dir = ArtifactDirectory();
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, "grid.json");

            string json = AttachmentPredicateGrid.ToJson(
                ReadCommit(),
                Application.unityVersion,
                DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                _sweep.Tape,
                _sweep.ReplicaFidelity,
                _sweep.CausesAtTarget,
                _sweep.Cells,
                _sweep.Recommendation);

            File.WriteAllText(path, json, new UTF8Encoding(false));
            return path;
        }
    }
}
