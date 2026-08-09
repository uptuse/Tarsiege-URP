using System;

namespace Tarsiege.Simulation
{
    /// <summary>
    /// One tick of scripted golden-course input, expressed without UnityEngine so the
    /// stream itself can live inside the simulation boundary.
    /// </summary>
    /// <remarks>
    /// <c>MoveX</c> / <c>MoveZ</c> are the components of what the callers spell
    /// <c>Vector2 moveInput</c>. Keeping them as two floats is not a stylistic choice:
    /// <c>Tarsiege.Simulation.asmdef</c> declares <c>noEngineReferences</c>, asserted by
    /// <c>SimulationDurabilityTests</c>, so the one file that owns the course cannot name a
    /// Unity type. Callers reconstitute the vector at the seam.
    /// </remarks>
    public readonly struct GoldenCourseCommand : IEquatable<GoldenCourseCommand>
    {
        public readonly float MoveX;
        public readonly float MoveZ;
        public readonly bool Space;
        public readonly bool Ski;

        public GoldenCourseCommand(float moveX, float moveZ, bool space, bool ski)
        {
            MoveX = moveX;
            MoveZ = moveZ;
            Space = space;
            Ski = ski;
        }

        public bool Equals(GoldenCourseCommand other) =>
            MoveX.Equals(other.MoveX) && MoveZ.Equals(other.MoveZ) &&
            Space == other.Space && Ski == other.Ski;

        public override bool Equals(object obj) => obj is GoldenCourseCommand other && Equals(other);

        public override int GetHashCode()
        {
            // Deliberately arithmetic rather than string or tuple hashing: this value is a
            // convenience for callers, never a protocol quantity (SIM007 / §C7 forbid
            // GetHashCode from reaching anything deterministic).
            int h = MoveX.GetHashCode();
            h = (h * 397) ^ MoveZ.GetHashCode();
            h = (h * 397) ^ (Space ? 1 : 0);
            h = (h * 397) ^ (Ski ? 1 : 0);
            return h;
        }

        public override string ToString() =>
            "move=(" + MoveX.ToString("R", System.Globalization.CultureInfo.InvariantCulture) +
            "," + MoveZ.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + ")" +
            " space=" + (Space ? "1" : "0") + " ski=" + (Ski ? "1" : "0");
    }

    /// <summary>
    /// THE scripted command stream. One source, read by the attachment determinism probe,
    /// by the divergence harness's two processes, and by anything else that needs "the
    /// golden course" — so that a divergence number and a sensitivity number describe the
    /// same eight seconds of skiing.
    /// </summary>
    /// <remarks>
    /// <para>
    /// WHY THIS FILE EXISTS. `docs/MULTIPLAYER_C_EXECUTION_MAP.md` §4.2 and its drift-risk
    /// row name the failure directly: three copies of a "golden course" existed in the tree
    /// with slightly different inputs, so the divergence envelope was not comparable to the
    /// attachment sensitivity probe it is meant to extend. The stream below is
    /// <b>byte-identical</b> to <c>AttachmentDeterminismTests.BuildSkiCourse</c> as it stood
    /// when this file landed — that identity is the whole point of the migration and is
    /// pinned by <c>GoldenCourseTests</c>. Changing a segment boundary here changes what
    /// every consumer measures; do it deliberately, and re-measure the probe.
    /// </para>
    /// <para>
    /// ZERO-ATOM DISCIPLINE. Everything here is a static property returning a literal, a
    /// static method, or a local struct. Nothing is <c>const</c> and nothing is an
    /// <c>enum</c>: under <c>Assets/Scripts/Simulation/</c> both of those become A2-006
    /// protocol-surface lines the instant they are written, and this file is required to
    /// move the surface by exactly zero lines (D-3 FINGERPRINT_LEDGER row H). The M2
    /// precedent — literals inside a static property are not surface — is the shape used
    /// here, and it was verified by a surface diff rather than by recollection.
    /// </para>
    /// <para>
    /// NOT A PROTOCOL. The course never crosses the wire and is not part of §C8's
    /// compatibility surface. It is scripted rather than recorded so the harness carries no
    /// asset dependency.
    /// </para>
    /// </remarks>
    public static class GoldenCourse
    {
        // ── the course, as data ────────────────────────────────────────────────────

        /// <summary>Total ticks in the course: 960 at 120 Hz, i.e. eight seconds.</summary>
        public static int TickCount => 960;

        /// <summary>
        /// One movement substep, in seconds. §C2/ADR-0003: the authoritative tick is 60 Hz
        /// and carries two 120 Hz movement substeps; the course is written in substeps
        /// because <c>PlayerMotor.Tick</c> is the thing it drives.
        /// </summary>
        public static float TickDeltaSeconds => 1f / 120f;

        /// <summary>Course duration in seconds — <see cref="TickCount"/> substeps.</summary>
        public static float DurationSeconds => TickCount * TickDeltaSeconds;

        // ── the reference geometry the probe runs on ───────────────────────────────
        //
        // These are the attachment determinism probe's own numbers, moved here so that a
        // second consumer cannot silently run the same commands down a different hill. They
        // are NOT the only legal geometry — a caller with its own ramp keeps its own — but
        // any caller that wants a number comparable to the sensitivity probe uses these.

        /// <summary>Ramp pitch in degrees: shallow enough to hold a ski line, steep enough to accelerate.</summary>
        public static float RampAngleDegrees => 22f;

        /// <summary>Ramp box scale, X — the width of the skiable surface.</summary>
        public static float RampWidth => 120f;

        /// <summary>Ramp box scale, Y — the slab thickness the surface plane is offset by.</summary>
        public static float RampThickness => 1f;

        /// <summary>Ramp box scale, Z — the length of the run.</summary>
        public static float RampLength => 900f;

        /// <summary>Start Z. The avatar skis in +Z from here.</summary>
        public static float StartZ => -300f;

        /// <summary>How far above the ramp surface the avatar starts, in metres.</summary>
        public static float StartHeightAboveSurface => 1f;

        /// <summary>
        /// Ramp top-surface height at <paramref name="z"/> for a slab of unit thickness
        /// rotated about the origin by <see cref="RampAngleDegrees"/> — the plane
        /// n·p = 0.5 with n = (0, cos a, sin a).
        /// </summary>
        /// <remarks>
        /// The start position MUST be derived from this. The ramp rotates about the origin,
        /// so at z = -300 the surface sits at y ≈ 121.8; a hardcoded start of y = 40 puts
        /// the avatar 82 m UNDER the ramp, where it free-falls for the whole course. That
        /// yields "0 ticks skiing" and a clean sweep of zeroes, which reads exactly like
        /// "the attachment branch is robust" while measuring nothing. The false green this
        /// comment describes actually happened once.
        /// <para>
        /// The arithmetic reproduces <c>Mathf</c> bit for bit — <c>Mathf.Deg2Rad</c> is the
        /// float literal below, and <c>Mathf.Sin(x)</c> is <c>(float)Math.Sin(x)</c> — so
        /// that a caller migrated off its own copy of this formula lands on the same start
        /// position it did before, to the last bit. A double-precision "improvement" here
        /// would move every consumer's start by a few ulps, which on a threshold-driven
        /// attachment branch is not a rounding difference, it is a different experiment.
        /// </para>
        /// </remarks>
        public static float SurfaceY(float angleDegrees, float z)
        {
            float radians = angleDegrees * 0.0174532924f;
            float sin = (float)Math.Sin(radians);
            float cos = (float)Math.Cos(radians);
            return (0.5f - sin * z) / cos;
        }

        /// <summary>Start Y for the reference geometry: the surface at <see cref="StartZ"/> plus the drop height.</summary>
        public static float StartY => SurfaceY(RampAngleDegrees, StartZ) + StartHeightAboveSurface;

        // ── the command stream ─────────────────────────────────────────────────────

        /// <summary>
        /// The whole course, as a fresh array. A ski run that deliberately exercises every
        /// attachment transition: hold a line, carve, jet off (detach), fall, land and
        /// reattach, carve the other way, jet WHILE skiing (the ambiguous case), settle.
        /// </summary>
        /// <remarks>
        /// A new array every call, on purpose. A cached static array would be a mutable
        /// container field in the simulation assembly — an A2-002 finding — and, worse, a
        /// caller that wrote into it would silently change every later run's course. The
        /// allocation is 960 structs, once per run, against eight seconds of physics.
        /// </remarks>
        public static GoldenCourseCommand[] Commands()
        {
            var commands = new GoldenCourseCommand[TickCount];
            for (int tick = 0; tick < commands.Length; tick++)
                commands[tick] = CommandAt(tick);
            return commands;
        }

        /// <summary>
        /// The command for one tick, without materialising the array — the form the
        /// per-tick drivers want.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">
        /// The tick is outside the course. A course driver that runs past the end is asking
        /// a question this stream does not answer, and clamping would silently extend the
        /// run with a segment nobody designed.
        /// </exception>
        public static GoldenCourseCommand CommandAt(int tick)
        {
            if (tick < 0 || tick >= TickCount)
                throw new ArgumentOutOfRangeException(
                    nameof(tick), tick,
                    "The golden course is " + TickCount + " ticks long.");

            // Segment boundaries, cumulative. Written as explicit comparisons rather than a
            // table so that the stream reads the way the run feels.
            if (tick < 180) return Forward(false, true);        // settle onto the surface and build speed
            if (tick < 300) return CarveRight(false, true);     // carve — stresses the attachment constraint laterally
            if (tick < 360) return Forward(true, false);        // jet burst — forces a detach
            if (tick < 450) return Forward(false, false);       // airborne, no ski input
            if (tick < 600) return Forward(false, true);        // land + reattach under ski
            if (tick < 720) return CarveLeft(false, true);      // carve the other way
            if (tick < 780) return Forward(true, true);         // jet WHILE skiing — the ambiguous case
            return Forward(false, true);                        // settle back onto the line
        }

        /// <summary>
        /// The command for one tick of a run longer than the course, which repeats it.
        /// </summary>
        /// <remarks>
        /// A run of 3600 ticks is 3.75 laps of the eight-second course. Repeating the input
        /// stream is honest — the avatar does not reset, so lap two starts from wherever lap
        /// one left it and the state it left it in — but it is not four independent samples,
        /// and the result document says so. For <c>tick &lt; TickCount</c> this is exactly
        /// <see cref="CommandAt"/>, so a one-lap run is bit-identical to the probe's.
        /// </remarks>
        public static GoldenCourseCommand CommandAtRepeating(int tick)
        {
            int wrapped = tick % TickCount;
            if (wrapped < 0) wrapped += TickCount;
            return CommandAt(wrapped);
        }

        /// <summary>
        /// Ramp length needed to hold a run of <paramref name="tickCount"/> ticks, in metres.
        /// </summary>
        /// <remarks>
        /// <para>
        /// The ramp is a slab rotated about the origin, so lengthening it extends both ends
        /// and moves neither the surface plane nor <see cref="StartY"/>: a longer ramp is the
        /// same hill with more of it.
        /// </para>
        /// <para>
        /// ⚠ THAT ARGUMENT IS NOT BIT-EXACT, AND THE HARNESS MEASURED IT. A one-lap run on
        /// the 900 m ramp and the first lap of a 3600 m ramp diverge from tick 208, even
        /// though the avatar is nowhere near either end and the surface plane is identical —
        /// PhysX's box query is sensitive to the collider's scale in its low bits. The
        /// measured size of that sensitivity, over 960 ticks: <b>max position delta 0.0001 m,
        /// zero attachment flips, identical ski-tick count, and the trajectories re-converge
        /// to exactly zero by tick 959</b>. So a multi-lap run is the same experiment for
        /// every practical purpose and is <i>not</i> bit-identical to the probe's. The
        /// comparable configuration is one lap; anything longer is reported as its own run.
        /// </para>
        /// </remarks>
        public static float RampLengthFor(int tickCount)
        {
            if (tickCount <= TickCount) return RampLength;
            return RampLength * Laps(tickCount);
        }

        /// <summary>
        /// Ramp width needed to hold a run of <paramref name="tickCount"/> ticks, in metres.
        /// </summary>
        /// <remarks>
        /// <para>
        /// MEASURED, NOT GUESSED. The first divergence run on the reference geometry carved
        /// off the SIDE of the ramp at tick 1284 — 2315 of 3600 ticks were free-fall, and two
        /// identical free-falls agree trivially, which is the exact false green §4.2 warns
        /// about wearing its most convincing disguise. Length alone does not fix it: the
        /// course carves, so a long run needs a wide hill as well as a long one.
        /// </para>
        /// <para>
        /// Lap one never stands on the ground this adds: the course reaches |x| = 57.94 m
        /// inside its first 960 ticks, against this ramp's 60 m half-width — two metres of
        /// margin, measured. As with <see cref="RampLengthFor"/>, "never stands on it" is not
        /// the same as "cannot tell": rescaling the collider moves the trajectory in its low
        /// bits. Measured over one lap, that motion is ≤ 0.0001 m with zero attachment flips.
        /// </para>
        /// <para>
        /// That 2 m of margin is itself worth knowing: the attachment sensitivity probe's own
        /// course comes within two metres of running off the side of its own ramp.
        /// </para>
        /// </remarks>
        public static float RampWidthFor(int tickCount)
        {
            if (tickCount <= TickCount) return RampWidth;
            return RampWidth * Laps(tickCount);
        }

        static int Laps(int tickCount) => (tickCount + TickCount - 1) / TickCount;

        /// <summary>
        /// Ticks whose <c>Ski</c> flag is set. The probe's own false-green guard lives on
        /// this number: a course that never asks to ski produces a clean sweep of zeroes
        /// that reads like robustness.
        /// </summary>
        public static int SkiRequestedTicks()
        {
            int count = 0;
            for (int tick = 0; tick < TickCount; tick++)
                if (CommandAt(tick).Ski) count++;
            return count;
        }

        static GoldenCourseCommand Forward(bool space, bool ski) =>
            new GoldenCourseCommand(0f, 1f, space, ski);

        static GoldenCourseCommand CarveRight(bool space, bool ski) =>
            new GoldenCourseCommand(0.7f, 0.7f, space, ski);

        static GoldenCourseCommand CarveLeft(bool space, bool ski) =>
            new GoldenCourseCommand(-0.7f, 0.7f, space, ski);
    }
}
