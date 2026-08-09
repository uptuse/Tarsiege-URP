using System;
using System.Collections.Generic;
using NUnit.Framework;
using Tarsiege.Simulation;

namespace Tarsiege.Tests
{
    /// <summary>
    /// <see cref="GoldenCourse"/> is one source for a command stream that three files used to
    /// hold three drifted copies of. These tests pin the thing that makes the unification
    /// worth doing: the stream is <b>byte-identical</b> to the attachment determinism probe's
    /// original, so migrating that probe changed what it measures by nothing at all.
    /// </summary>
    public sealed class GoldenCourseTests
    {
        /// <summary>
        /// The segment list exactly as <c>AttachmentDeterminismTests.BuildSkiCourse</c> held
        /// it before the migration, transcribed here as the reference.
        /// </summary>
        /// <remarks>
        /// Duplicating it in a test is the opposite of the drift this file exists to end, and
        /// that is deliberate: a pin has to be an independent statement of the value, or it
        /// pins nothing. If the course is ever changed on purpose, this test fails first and
        /// says so, which is the moment to re-measure the probe rather than to edit the
        /// expectation.
        /// </remarks>
        static List<GoldenCourseCommand> OriginalProbeSegments()
        {
            var commands = new List<GoldenCourseCommand>(960);

            void Hold(int ticks, float moveX, float moveZ, bool space, bool ski)
            {
                for (int i = 0; i < ticks; i++)
                    commands.Add(new GoldenCourseCommand(moveX, moveZ, space, ski));
            }

            Hold(180, 0f, 1f, false, true);       // settle onto the surface and build speed
            Hold(120, 0.7f, 0.7f, false, true);   // carve — stresses the attachment constraint laterally
            Hold(60, 0f, 1f, true, false);        // jet burst — forces a detach
            Hold(90, 0f, 1f, false, false);       // airborne, no ski input
            Hold(150, 0f, 1f, false, true);       // land + reattach under ski
            Hold(120, -0.7f, 0.7f, false, true);  // carve the other way
            Hold(60, 0f, 1f, true, true);         // jet WHILE skiing — the ambiguous case
            Hold(180, 0f, 1f, false, true);       // settle back onto the line

            return commands;
        }

        [Test]
        public void TheStreamMatchesTheAttachmentProbesOriginalSegments()
        {
            List<GoldenCourseCommand> expected = OriginalProbeSegments();
            GoldenCourseCommand[] actual = GoldenCourse.Commands();

            Assert.AreEqual(960, expected.Count, "the transcribed reference is not 960 ticks");
            Assert.AreEqual(expected.Count, actual.Length);
            for (int tick = 0; tick < expected.Count; tick++)
                Assert.AreEqual(expected[tick], actual[tick], "tick " + tick + " differs");
        }

        [Test]
        public void CommandAtAgreesWithTheMaterialisedArray()
        {
            GoldenCourseCommand[] commands = GoldenCourse.Commands();
            for (int tick = 0; tick < commands.Length; tick++)
                Assert.AreEqual(commands[tick], GoldenCourse.CommandAt(tick));
        }

        [Test]
        public void ARunPastTheEndOfTheCourseIsRefusedRatherThanClamped()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => GoldenCourse.CommandAt(-1));
            Assert.Throws<ArgumentOutOfRangeException>(() => GoldenCourse.CommandAt(GoldenCourse.TickCount));
        }

        [Test]
        public void TheRepeatingFormIsTheCourseForTheFirstLapAndWrapsAfter()
        {
            for (int tick = 0; tick < GoldenCourse.TickCount; tick++)
                Assert.AreEqual(GoldenCourse.CommandAt(tick), GoldenCourse.CommandAtRepeating(tick),
                    "lap one must be bit-identical to the course, or a long run is not comparable " +
                    "to the probe's one-lap run at all");

            Assert.AreEqual(GoldenCourse.CommandAt(0), GoldenCourse.CommandAtRepeating(GoldenCourse.TickCount));
            Assert.AreEqual(GoldenCourse.CommandAt(7), GoldenCourse.CommandAtRepeating(GoldenCourse.TickCount * 3 + 7));
        }

        /// <summary>
        /// The probe's own false-green guard, asserted on the stream rather than on a run: a
        /// course that never asks to ski produces a clean sweep of zeroes that reads exactly
        /// like "the attachment branch is robust".
        /// </summary>
        [Test]
        public void TheCourseAsksToSkiAndAsksToStop()
        {
            int skiTicks = GoldenCourse.SkiRequestedTicks();
            Assert.Greater(skiTicks, 0, "the course never asks to ski");
            Assert.Less(skiTicks, GoldenCourse.TickCount,
                "the course never releases ski, so it exercises no detach transition");
        }

        /// <summary>
        /// Lengthening the ramp must not move the start. The slab rotates about the origin, so
        /// a longer run is the same hill with more of it — if this ever stopped being true, a
        /// 3600-tick run would be a different experiment from a 960-tick one and the two could
        /// not be compared.
        /// </summary>
        [Test]
        public void ALongerRunGetsALongerRampAndTheSameStart()
        {
            Assert.AreEqual(GoldenCourse.RampLength, GoldenCourse.RampLengthFor(GoldenCourse.TickCount));
            Assert.AreEqual(GoldenCourse.RampLength, GoldenCourse.RampLengthFor(1));
            Assert.Greater(GoldenCourse.RampLengthFor(3600), GoldenCourse.RampLength);
            Assert.AreEqual(GoldenCourse.RampLength * 4, GoldenCourse.RampLengthFor(3600));
        }

        /// <summary>
        /// A long run needs a WIDE hill as well as a long one. The first divergence run on
        /// this geometry carved off the side of the ramp at tick 1284 and free-fell for the
        /// remaining 2315 ticks — two identical free-falls agree trivially, so the result
        /// looked perfect and measured almost nothing.
        /// </summary>
        [Test]
        public void ALongerRunAlsoGetsAWiderRamp()
        {
            Assert.AreEqual(GoldenCourse.RampWidth, GoldenCourse.RampWidthFor(GoldenCourse.TickCount));
            Assert.AreEqual(GoldenCourse.RampWidth, GoldenCourse.RampWidthFor(1));
            Assert.AreEqual(GoldenCourse.RampWidth * 4, GoldenCourse.RampWidthFor(3600));
            Assert.Greater(GoldenCourse.RampWidthFor(3600), 2f * 57.94f,
                "a 3600-tick run must be wider than the 57.94 m the course reaches in its " +
                "FIRST lap, or the extra laps leave the hill immediately");
        }

        /// <summary>
        /// The surface formula must reproduce the <c>Mathf</c> arithmetic the probe used, bit
        /// for bit. A few ulps of start position is not a rounding difference on a
        /// threshold-driven attachment branch.
        /// </summary>
        [Test]
        public void SurfaceHeightReproducesTheProbesArithmetic()
        {
            float radians = 22f * 0.0174532924f;
            float expected = (0.5f - (float)Math.Sin(radians) * -300f) / (float)Math.Cos(radians);
            Assert.AreEqual(expected, GoldenCourse.SurfaceY(22f, -300f));
            Assert.AreEqual(expected + 1f, GoldenCourse.StartY);
            Assert.Greater(GoldenCourse.StartY, 100f,
                "the start dropped below the ramp surface, which free-falls the whole course");
        }
    }
}
