using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using Tarsiege.Networking;
using Tarsiege.Simulation;
using UnityEngine;
using UnityEngine.TestTools;

namespace Tarsiege.Tests
{
    /// <summary>
    /// The divergence harness's own gate. Two runs in ONE process must be identical, or every
    /// cross-process number the harness produces is noise.
    /// </summary>
    /// <remarks>
    /// This is <c>AttachmentDeterminismTests.SelfReproducible</c> applied to the two-process
    /// harness, and it exists for the same reason: if the harness is measuring frame order or
    /// leftover scene state rather than the motor, a cross-process envelope of "0.4 m p95"
    /// describes the harness. The envelope itself does not gate — there is no pass threshold in
    /// this phase — but this does.
    /// </remarks>
    public class DivergenceHarnessTests
    {
        DivergenceCourseRunner _runner;

        [TearDown]
        public void TearDown()
        {
            if (_runner != null) _runner.Dispose();
            _runner = null;
        }

        [UnityTest]
        public IEnumerator SelfReproducibleInOneProcess()
        {
            _runner = new DivergenceCourseRunner();
            _runner.BuildRamp();
            yield return null; // let the ramp collider register before any cast

            DivergenceRun first = _runner.Execute(null);
            _runner.Dispose();
            _runner = null;

            _runner = new DivergenceCourseRunner();
            _runner.BuildRamp();
            yield return null;

            DivergenceRun second = _runner.Execute(null);

            Assert.Greater(first.SkiTicks, 0,
                "the course never entered the ski state — two identical free-falls match " +
                "trivially, so this gate would pass without touching the attachment branch");
            Assert.AreEqual(GoldenCourse.TickCount, first.Records.Count);
            Assert.AreEqual(first.Records.Count, second.Records.Count);
            Assert.AreEqual(first.LayoutFingerprint, second.LayoutFingerprint,
                "two runs sealed different adapter layouts, so their component indices are not comparable");
            Assert.AreEqual(first.State0Sha256, second.State0Sha256,
                "the two runs did not start from the same tick-0 aggregate, so any later " +
                "difference would be measuring the start position rather than the motor");

            AssertRunsIdentical(first, second, "second run in the same process");
        }

        /// <summary>
        /// The tick-0 handoff must be a no-op when both sides were going to agree anyway.
        /// A blob that changes the run it restores is not a handoff, it is a perturbation.
        /// </summary>
        [UnityTest]
        public IEnumerator RestoringTheHandoffBlobReproducesTheRun()
        {
            _runner = new DivergenceCourseRunner();
            _runner.BuildRamp();
            yield return null;

            DivergenceRun leader = _runner.Execute(null);
            byte[] blob = leader.State0Blob;
            _runner.Dispose();
            _runner = null;

            _runner = new DivergenceCourseRunner();
            _runner.BuildRamp();
            yield return null;

            DivergenceRun follower = _runner.Execute(blob);

            Assert.IsTrue(follower.State0WasRestored, "the follower did not actually restore the blob");
            AssertRunsIdentical(leader, follower, "run restored from state0.bin");
        }

        /// <summary>
        /// A truncated or foreign blob must be refused by name, never restored. A partial read
        /// that restores produces a first-differing tick of 0, which reads exactly like a
        /// catastrophic determinism failure and is in fact a file-system race.
        /// </summary>
        [UnityTest]
        public IEnumerator ATruncatedHandoffBlobIsRefusedRatherThanRestored()
        {
            _runner = new DivergenceCourseRunner();
            _runner.BuildRamp();
            yield return null;

            DivergenceRun leader = _runner.Execute(null);
            byte[] truncated = new byte[leader.State0Blob.Length - 1];
            System.Array.Copy(leader.State0Blob, truncated, truncated.Length);
            _runner.Dispose();
            _runner = null;

            _runner = new DivergenceCourseRunner();
            _runner.BuildRamp();
            yield return null;

            DivergenceCourseRunner runner = _runner;
            Assert.Throws<System.InvalidOperationException>(() => runner.Execute(truncated));
        }

        static void AssertRunsIdentical(DivergenceRun a, DivergenceRun b, string what)
        {
            IReadOnlyList<DivergenceTickRecord> left = a.Records;
            IReadOnlyList<DivergenceTickRecord> right = b.Records;
            Assert.AreEqual(left.Count, right.Count, what + ": tick counts differ");

            for (int i = 0; i < left.Count; i++)
            {
                DivergenceTickRecord x = left[i];
                DivergenceTickRecord y = right[i];

                Assert.AreEqual(x.ExactStateHash, y.ExactStateHash,
                    what + ": ExactStateHash differs at tick " + i);
                Assert.AreEqual(x.DiagnosticStateDigest, y.DiagnosticStateDigest,
                    what + ": DiagnosticStateDigest differs at tick " + i);
                Assert.AreEqual(x.ComponentDigests.Length, y.ComponentDigests.Length,
                    what + ": component count differs at tick " + i);
                for (int c = 0; c < x.ComponentDigests.Length; c++)
                    Assert.AreEqual(x.ComponentDigests[c], y.ComponentDigests[c],
                        what + ": component " + a.ComponentTypes[c].Value + " differs at tick " + i);

                Assert.AreEqual(x.Attached, y.Attached, what + ": Attached differs at tick " + i);
                Assert.AreEqual(x.Skiing, y.Skiing, what + ": Skiing differs at tick " + i);
                Assert.AreEqual(x.Position.x, y.Position.x, what + ": position x differs at tick " + i);
                Assert.AreEqual(x.Position.y, y.Position.y, what + ": position y differs at tick " + i);
                Assert.AreEqual(x.Position.z, y.Position.z, what + ": position z differs at tick " + i);
                Assert.AreEqual(x.Velocity.x, y.Velocity.x, what + ": velocity x differs at tick " + i);
                Assert.AreEqual(x.Velocity.y, y.Velocity.y, what + ": velocity y differs at tick " + i);
                Assert.AreEqual(x.Velocity.z, y.Velocity.z, what + ": velocity z differs at tick " + i);
            }
        }

        /// <summary>
        /// The written record must be parseable by the analyzer that reads it — a harness whose
        /// two halves disagree about the file format reports a divergence of "could not run".
        /// </summary>
        [UnityTest]
        public IEnumerator TheRecordIsWellFormedNdjson()
        {
            _runner = new DivergenceCourseRunner();
            _runner.BuildRamp();
            yield return null;

            DivergenceRun run = _runner.Execute(null);
            string text = DivergenceCourseRunner.FormatNdjson(run, "a");
            string[] lines = text.Split('\n');

            // header + ticks + footer + the trailing empty string after the final newline
            Assert.AreEqual(run.Records.Count + 3, lines.Length);
            StringAssert.Contains("\"ev\":\"div_run_start\"", lines[0]);
            StringAssert.Contains("\"ev\":\"div_tick\"", lines[1]);
            StringAssert.Contains("\"tick\":0", lines[1]);
            StringAssert.Contains("\"ev\":\"div_run_end\"", lines[lines.Length - 2]);
            Assert.AreEqual(string.Empty, lines[lines.Length - 1]);
        }
    }
}
