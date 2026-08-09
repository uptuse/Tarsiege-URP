using System.Collections;
using System.Collections.Generic;
using System.Text;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Tarsiege.Tests
{
    /// <summary>
    /// Phase 0 measurement harness for docs/MULTIPLAYER_PLAN.md.
    ///
    /// The plan's top risk is that <see cref="PlayerMotor.Attached"/> is a DISCRETE state
    /// driven by CONTINUOUS threshold predicates (detachLookahead, detachClearance,
    /// reattachLockout, surfaceSnapMaxGap). If sub-millimetre float divergence between a
    /// client and the server can flip it, the two sides take different branches and
    /// diverge by metres within a few ticks — a bifurcation, which blend-based
    /// reconciliation cannot hide.
    ///
    /// The plan proposed running a server and a simulated client from identical commands.
    /// That is not the sharpest experiment available, and it cannot use isolated
    /// PhysicsScenes because GroundProbe issues STATIC Physics.SphereCast / Physics.Raycast
    /// calls (GroundProbe.cs:65, :104), which only ever hit the default physics scene.
    ///
    /// Instead: run the same command stream twice from the same physics scene, perturbing
    /// only the start position by an epsilon far below any physical significance. That
    /// isolates the exact quantity we care about — how sensitive the attachment branch is
    /// to the float noise a real client/server pair will always have — with no network,
    /// no second process, and no confounds.
    ///
    /// SelfReproducible is a real gate and must pass. The epsilon sweep is a MEASUREMENT:
    /// it logs the numbers Phase 3's mitigation (predicate-input quantization) will be
    /// judged against, and does not fail the build on its own.
    /// </summary>
    public class AttachmentDeterminismTests
    {
        const float Dt = 1f / 120f;     // PlayerMotor.tickRate default
        const float RampAngle = 22f;    // shallow enough to hold a ski line, steep enough to accelerate

        GameObject _ramp;
        GameObject _player;
        PlayerMotor _motor;
        EnergyPool _energy;

        /// <summary>One tick of scripted input. No relay in tests — fields are driven directly.</summary>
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

        readonly struct Sample
        {
            public readonly bool Attached;
            public readonly bool Skiing;
            public readonly Vector3 Position;
            public readonly Vector3 Velocity;

            public Sample(PlayerMotor m)
            {
                Attached = m.Attached;
                Skiing = m.Skiing;
                Position = m.transform.position;
                Velocity = m.Velocity;
            }
        }

        // ── scene construction (mirrors MovementTests conventions) ──────────────────

        void BuildRamp()
        {
            _ramp = GameObject.CreatePrimitive(PrimitiveType.Cube);
            _ramp.name = "DeterminismRamp";
            _ramp.transform.localScale = new Vector3(120f, 1f, 900f);
            _ramp.transform.rotation = Quaternion.Euler(RampAngle, 0f, 0f);
            _ramp.transform.position = Vector3.zero;
            _ramp.layer = GameLayers.Terrain;
        }

        /// <summary>
        /// Ramp top-surface height at z (plane n·p = 0.5, n = (0, cos a, sin a)), matching
        /// MovementTests. The start position MUST be derived from this: the ramp is rotated
        /// about the origin, so at z = -300 its surface is at y = 121.8, and a hardcoded
        /// start of y = 40 puts the player 82 m UNDER the ramp, where it free-falls for the
        /// whole course. That yields "0 ticks skiing" and a sweep of zero flips, which reads
        /// as "the attachment branch is robust" while actually measuring nothing.
        /// </summary>
        static float SurfaceY(float angleDegrees, float z)
        {
            return (0.5f - Mathf.Sin(angleDegrees * Mathf.Deg2Rad) * z)
                   / Mathf.Cos(angleDegrees * Mathf.Deg2Rad);
        }

        static Vector3 StartPosition()
        {
            const float z = -300f;
            return new Vector3(0f, SurfaceY(RampAngle, z) + 1f, z);
        }

        void BuildPlayer(Vector3 position)
        {
            var armor = Resources.Load<ArmorDefinition>(TarsiegePaths.ArmorDir + "Light");
            Assert.IsNotNull(armor, "real armor asset missing — run ForgeGameAssets: " +
                TarsiegePaths.ArmorDir + "Light");

            _player = new GameObject("DeterminismPlayer") { layer = GameLayers.Player };
            _player.transform.position = position;
            _player.AddComponent<CharacterController>();
            _player.AddComponent<GroundProbe>().BindWorldQuery(new OfflineWorldQuery());
            _energy = _player.AddComponent<EnergyPool>();
            _motor = _player.AddComponent<PlayerMotor>();
            _motor.ApplyArmor(armor);
            _energy.SetFull(); // capacity changed after Awake
        }

        void DestroyPlayer()
        {
            if (_player != null) Object.DestroyImmediate(_player);
            _player = null;
            _motor = null;
            _energy = null;
        }

        [TearDown]
        public void TearDown()
        {
            DestroyPlayer();
            if (_ramp != null) Object.DestroyImmediate(_ramp);
            _ramp = null;
        }

        // ── the command stream ─────────────────────────────────────────────────────

        /// <summary>
        /// A ski run that deliberately exercises every attachment transition: hold a line,
        /// jet off (detach), fall, land and reattach, then carve. Roughly 8 seconds at
        /// 120 Hz. Scripted rather than recorded so the harness has no asset dependency.
        /// </summary>
        /// <remarks>
        /// MIGRATED to <see cref="Tarsiege.Simulation.GoldenCourse"/> (C6 Part B / D-3 MH).
        /// The segment list that used to sit here is now the single source read by this probe
        /// and by both divergence processes, because a divergence envelope measured on a
        /// different eight seconds is not comparable to this probe's sensitivity numbers —
        /// which is the entire reason the divergence harness extends it. The stream is
        /// byte-identical to the one this method built before the migration; that identity is
        /// pinned by <c>GoldenCourseTests.TheStreamMatchesTheAttachmentProbesOriginalSegments</c>,
        /// so a future edit to the course cannot quietly change what this file measures.
        /// </remarks>
        static List<Command> BuildSkiCourse()
        {
            Tarsiege.Simulation.GoldenCourseCommand[] course = Tarsiege.Simulation.GoldenCourse.Commands();
            var cmds = new List<Command>(course.Length);
            for (int i = 0; i < course.Length; i++)
                cmds.Add(new Command(
                    new Vector2(course[i].MoveX, course[i].MoveZ), course[i].Space, course[i].Ski));
            return cmds;
        }

        // ── the run ────────────────────────────────────────────────────────────────

        /// <summary>
        /// Drives PlayerMotor.Tick directly at a fixed dt, bypassing the Update
        /// accumulator so the trace depends only on the command stream.
        /// </summary>
        List<Sample> RunTrace(Vector3 startPos, IReadOnlyList<Command> cmds)
        {
            BuildPlayer(startPos);
            _motor.Teleport(startPos, Vector3.zero); // clears _attached and _reattachTimer
            Physics.SyncTransforms();

            var trace = new List<Sample>(cmds.Count);
            for (int i = 0; i < cmds.Count; i++)
            {
                Command c = cmds[i];
                _motor.moveInput = c.Move;
                _motor.spaceHeld = c.Space;
                _motor.skiHeld = c.Ski;
                _motor.Tick(Dt);
                trace.Add(new Sample(_motor));
            }

            DestroyPlayer();
            return trace;
        }

        struct Divergence
        {
            public int FirstAttachedFlipTick;   // -1 when the traces never disagree
            public int AttachedFlipCount;
            public int FirstPositionBreakTick;  // first tick past 2 m — the hard-correction threshold
            public float MaxPositionDelta;
        }

        static Divergence Compare(List<Sample> a, List<Sample> b)
        {
            var d = new Divergence { FirstAttachedFlipTick = -1, FirstPositionBreakTick = -1 };
            int n = Mathf.Min(a.Count, b.Count);

            for (int i = 0; i < n; i++)
            {
                if (a[i].Attached != b[i].Attached)
                {
                    if (d.FirstAttachedFlipTick < 0) d.FirstAttachedFlipTick = i;
                    d.AttachedFlipCount++;
                }

                float delta = Vector3.Distance(a[i].Position, b[i].Position);
                if (delta > d.MaxPositionDelta) d.MaxPositionDelta = delta;
                if (delta > 2f && d.FirstPositionBreakTick < 0) d.FirstPositionBreakTick = i;
            }

            return d;
        }

        // ── gate: the harness itself must be reproducible ──────────────────────────

        /// <summary>
        /// Zero perturbation must produce an identical trace. If this fails the harness is
        /// measuring frame-order or scene state rather than float sensitivity, and every
        /// number below is meaningless.
        /// </summary>
        [UnityTest]
        public IEnumerator SelfReproducible()
        {
            BuildRamp();
            yield return null; // let the ramp collider register before any cast

            var cmds = BuildSkiCourse();
            Vector3 start = StartPosition();

            List<Sample> a = RunTrace(start, cmds);
            List<Sample> b = RunTrace(start, cmds);

            int skiTicks = 0;
            foreach (Sample s in a) if (s.Skiing) skiTicks++;
            Assert.Greater(skiTicks, 0,
                "the course never entered the ski state — two identical free-falls match " +
                "trivially, so this gate would pass without touching the attachment branch");

            Divergence d = Compare(a, b);
            Assert.AreEqual(-1, d.FirstAttachedFlipTick,
                "identical inputs produced different attachment states — the harness is not " +
                "isolating float sensitivity, so the epsilon sweep below cannot be trusted");
            Assert.AreEqual(0f, d.MaxPositionDelta, 1e-4f,
                "identical inputs produced different positions");
        }

        // ── measurement: how sensitive is the attachment branch? ───────────────────

        /// <summary>
        /// Phase 0 deliverable. Perturbs the start position by epsilons spanning the range
        /// of float divergence a real client/server pair exhibits, and reports how fast the
        /// attachment branch and the trajectory come apart.
        ///
        /// Read the console output, not the pass/fail. This does not gate.
        /// </summary>
        [UnityTest]
        public IEnumerator AttachmentSensitivityToEpsilon()
        {
            BuildRamp();
            yield return null;

            var cmds = BuildSkiCourse();
            Vector3 start = StartPosition();
            List<Sample> baseline = RunTrace(start, cmds);

            int skiTicks = 0;
            foreach (Sample s in baseline) if (s.Skiing) skiTicks++;
            float skiMinutes = skiTicks * Dt / 60f;

            // This DOES gate, even though the flip counts below do not. A course that never
            // attaches produces a clean sweep of zeroes that reads exactly like "the branch
            // is robust" — the most dangerous possible false green, because the conclusion
            // it invites is "skip the Phase 3 mitigation".
            Assert.Greater(skiTicks, 0,
                "the course never entered the ski state, so this sweep exercised nothing. " +
                "Check the start position against the ramp surface before trusting any row.");

            float[] epsilons = { 1e-6f, 1e-5f, 1e-4f, 1e-3f };

            var report = new StringBuilder();
            report.AppendLine("=== PHASE 0 — ATTACHMENT BIFURCATION BASELINE ===");
            report.AppendLine($"course: {cmds.Count} ticks @ {Dt * 1000f:F2} ms  " +
                              $"({cmds.Count * Dt:F1} s, {skiTicks} ticks skiing)");
            report.AppendLine();
            report.AppendLine("epsilon(m) | 1st flip tick | flips | flips/ski-min | >2m at tick | max dpos(m)");
            report.AppendLine("-----------+---------------+-------+---------------+-------------+------------");

            foreach (float eps in epsilons)
            {
                List<Sample> perturbed = RunTrace(start + new Vector3(eps, 0f, 0f), cmds);
                Divergence d = Compare(baseline, perturbed);

                string firstFlip = d.FirstAttachedFlipTick < 0 ? "none" : d.FirstAttachedFlipTick.ToString();
                string firstBreak = d.FirstPositionBreakTick < 0 ? "none" : d.FirstPositionBreakTick.ToString();
                float perMin = skiMinutes > 0f ? d.AttachedFlipCount / skiMinutes : 0f;

                report.AppendLine($"{eps,10:G2} | {firstFlip,13} | {d.AttachedFlipCount,5} | " +
                                  $"{perMin,13:F1} | {firstBreak,11} | {d.MaxPositionDelta,10:F3}");
            }

            report.AppendLine();
            report.AppendLine("Interpretation (docs/MULTIPLAYER_PLAN.md Phase 3):");
            report.AppendLine("  'none' across the sweep      -> the branch is robust; quantization may be unnecessary.");
            report.AppendLine("  flips only at 1e-3           -> predicate-input quantization at 1 cm should hold.");
            report.AppendLine("  flips at 1e-5 or below       -> primary mitigation is in doubt; expect to need");
            report.AppendLine("                                  authoritative latching, and re-read the off-ramps.");

            Debug.Log(report.ToString());
        }
    }
}
