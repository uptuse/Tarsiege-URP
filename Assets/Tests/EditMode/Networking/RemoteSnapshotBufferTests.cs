using NUnit.Framework;
using Tarsiege.Networking;
using Tarsiege.Simulation;

namespace Tarsiege.Tests.Networking
{
    public sealed class RemoteSnapshotBufferTests
    {
        static RemoteTransformSample Sample(
            uint tick,
            float x,
            float heading = 0f) =>
            new RemoteTransformSample(tick, new SimVec3(x, x * 2f, -x), heading);

        [Test]
        public void BufferIsFixedCapacity_AndOverwritesOnlyTheOldestSample()
        {
            var buffer = new RemoteSnapshotBuffer(3);
            buffer.TryInsert(Sample(10, 10));
            buffer.TryInsert(Sample(11, 11));
            buffer.TryInsert(Sample(12, 12));
            buffer.TryInsert(Sample(13, 13));

            Assert.That(buffer.Count, Is.EqualTo(3));
            Assert.That(buffer.Capacity, Is.EqualTo(3));
            Assert.That(buffer.TrySample(16, out RemoteSnapshotSampleResult oldest), Is.True);
            Assert.That(oldest.TargetTick, Is.EqualTo(10));
            Assert.That(oldest.Position.X, Is.EqualTo(11),
                "tick 10 was overwritten, so a target before the ring clamps to tick 11");
            Assert.That(oldest.ClampedToOldest, Is.True);
        }

        [Test]
        public void DuplicateIsIdempotent_ConflictStaleAndAmbiguousTicksRejectWithoutMutation()
        {
            var buffer = new RemoteSnapshotBuffer(3);
            RemoteTransformSample first = Sample(100, 1);
            Assert.That(buffer.TryInsert(first).Published, Is.True);
            Assert.That(buffer.TryInsert(first).Idempotent, Is.True);
            Assert.That(buffer.TryInsert(Sample(100, 2)).Code,
                Is.EqualTo(SimDiagnosticCode.BaselineInvalid));
            Assert.That(buffer.TryInsert(Sample(99, 3)).Code,
                Is.EqualTo(SimDiagnosticCode.BaselineInvalid));
            Assert.That(buffer.TryInsert(Sample(unchecked(100u + 0x80000000u), 4)).Code,
                Is.EqualTo(SimDiagnosticCode.BaselineInvalid));
            Assert.That(buffer.Count, Is.EqualTo(1));
            Assert.That(buffer.TrySample(106, out RemoteSnapshotSampleResult unchanged), Is.True);
            Assert.That(unchanged.Position.X, Is.EqualTo(1));
        }

        [Test]
        public void SamplesAtServerTickMinusSix_AndInterpolatesBracketingValues()
        {
            var buffer = new RemoteSnapshotBuffer(4);
            buffer.TryInsert(Sample(94, 0, 350));
            buffer.TryInsert(Sample(96, 10, 10));

            Assert.That(buffer.TrySample(101, out RemoteSnapshotSampleResult result), Is.True);
            Assert.That(result.TargetTick, Is.EqualTo(95));
            Assert.That(result.Position.X, Is.EqualTo(5).Within(0.0001f));
            Assert.That(result.Position.Y, Is.EqualTo(10).Within(0.0001f));
            Assert.That(result.Position.Z, Is.EqualTo(-5).Within(0.0001f));
            Assert.That(result.HeadingDegrees, Is.EqualTo(0).Within(0.0001f),
                "heading interpolation takes the short path across zero degrees");
            Assert.That(result.ClampedToNewest, Is.False);
            Assert.That(result.ClampedToOldest, Is.False);
        }

        [Test]
        public void NewerTargetClampsToNewest_WithZeroExtrapolationHorizon()
        {
            var buffer = new RemoteSnapshotBuffer(4);
            buffer.TryInsert(Sample(10, 10));
            buffer.TryInsert(Sample(12, 12));

            Assert.That(buffer.TrySample(30, out RemoteSnapshotSampleResult result), Is.True);
            Assert.That(result.TargetTick, Is.EqualTo(24));
            Assert.That(result.Position.X, Is.EqualTo(12));
            Assert.That(result.ClampedToNewest, Is.True);
        }

        [Test]
        public void TickOrderingAndInterpolationAreWrapSafe()
        {
            var buffer = new RemoteSnapshotBuffer(4);
            buffer.TryInsert(Sample(uint.MaxValue - 2, 0));
            Assert.That(buffer.TryInsert(Sample(1, 4)).Published, Is.True);

            Assert.That(buffer.TrySample(6, out RemoteSnapshotSampleResult result), Is.True);
            Assert.That(result.TargetTick, Is.Zero);
            Assert.That(result.Position.X, Is.EqualTo(3).Within(0.0001f),
                "target 0 is three of four wrap-safe ticks through the interval");
        }

        [Test]
        public void EmptyBufferAndAmbiguousTargetFailClosed()
        {
            var buffer = new RemoteSnapshotBuffer(2);
            Assert.That(buffer.TrySample(10, out _), Is.False);
            buffer.TryInsert(Sample(0, 0));

            uint ambiguousServerTick = unchecked(0x80000000u + RemoteSnapshotBuffer.InterpolationDelayTicks);
            Assert.That(buffer.TrySample(ambiguousServerTick, out _), Is.False);
        }

        [Test]
        public void NonFiniteSamplesAreRejectedAsBaselineInvalid()
        {
            var buffer = new RemoteSnapshotBuffer(2);
            RemoteSnapshotInsertResult result = buffer.TryInsert(
                new RemoteTransformSample(1, new SimVec3(float.NaN, 0, 0), 0));

            Assert.That(result.Accepted, Is.False);
            Assert.That(result.Code, Is.EqualTo(SimDiagnosticCode.BaselineInvalid));
            Assert.That(buffer.Count, Is.Zero);
        }

        /// <summary>
        /// v13. Pitch rides the same buffer as heading and position, and is interpolated on the
        /// same clock — one sampler, not a second one that could drift a proxy's gun off its body.
        ///
        /// <para>The endpoint clamp is asserted too, because that is the case a dropped delta
        /// produces: the aim holds its last authoritative elevation rather than extrapolating
        /// through the floor.</para>
        /// </summary>
        [Test]
        public void PitchInterpolatesOnTheSameClockAsPositionAndHeading()
        {
            var buffer = new RemoteSnapshotBuffer(4);
            buffer.TryInsert(new RemoteTransformSample(94, new SimVec3(0, 0, 0), 0f, -40f));
            buffer.TryInsert(new RemoteTransformSample(96, new SimVec3(10, 0, 0), 0f, 40f));

            Assert.That(buffer.TrySample(101, out RemoteSnapshotSampleResult mid), Is.True);
            Assert.That(mid.TargetTick, Is.EqualTo(95));
            Assert.That(mid.PitchDegrees, Is.EqualTo(0f).Within(0.0001f),
                "halfway between -40 and +40 is level, the same t the position used");

            Assert.That(buffer.TrySample(120, out RemoteSnapshotSampleResult past), Is.True);
            Assert.That(past.ClampedToNewest, Is.True);
            Assert.That(past.PitchDegrees, Is.EqualTo(40f).Within(0.0001f),
                "past the newest sample the aim holds, it does not keep swinging");
        }

        /// <summary>
        /// PLAIN lerp, deliberately not the shortest-arc form heading uses. Pitch is bounded to
        /// ±89° and never wraps, so -80 to +80 must pass through level — the 200° "short way"
        /// through straight-up that <c>LerpHeading</c> would take is a pose no player can hold.
        /// </summary>
        [Test]
        public void PitchDoesNotTakeTheShortArcThroughVertical()
        {
            var buffer = new RemoteSnapshotBuffer(4);
            buffer.TryInsert(new RemoteTransformSample(10, new SimVec3(0, 0, 0), 0f, -80f));
            buffer.TryInsert(new RemoteTransformSample(12, new SimVec3(0, 0, 0), 0f, 80f));

            Assert.That(buffer.TrySample(17, out RemoteSnapshotSampleResult result), Is.True);
            Assert.That(result.TargetTick, Is.EqualTo(11));
            Assert.That(result.PitchDegrees, Is.EqualTo(0f).Within(0.0001f));
        }

        /// <summary>A non-finite pitch is refused on the same terms as a non-finite position.</summary>
        [Test]
        public void NonFinitePitchIsRejectedAsBaselineInvalid()
        {
            var buffer = new RemoteSnapshotBuffer(2);
            RemoteSnapshotInsertResult result = buffer.TryInsert(
                new RemoteTransformSample(1, new SimVec3(0, 0, 0), 0f, float.PositiveInfinity));

            Assert.That(result.Accepted, Is.False);
            Assert.That(result.Code, Is.EqualTo(SimDiagnosticCode.BaselineInvalid));
            Assert.That(buffer.Count, Is.Zero);
        }

        /// <summary>
        /// Two samples that agree on everything but PITCH are a CONFLICT, not a duplicate. The
        /// idempotence path keys off full equality, so forgetting pitch in
        /// <c>RemoteTransformSample.Equals</c> would have silently swallowed a look-up-in-place —
        /// exactly the pitch-only change the server goes out of its way to send.
        /// </summary>
        [Test]
        public void PitchParticipatesInSampleIdentity()
        {
            var buffer = new RemoteSnapshotBuffer(4);
            var level = new RemoteTransformSample(50, new SimVec3(1, 2, 3), 90f, 0f);
            Assert.That(buffer.TryInsert(level).Published, Is.True);
            Assert.That(buffer.TryInsert(level).Idempotent, Is.True);

            var looking = new RemoteTransformSample(50, new SimVec3(1, 2, 3), 90f, -30f);
            Assert.That(buffer.TryInsert(looking).Code,
                Is.EqualTo(SimDiagnosticCode.BaselineInvalid));
        }

        /// <summary>
        /// THE LOCOMOTION RIDE-ALONG. Velocity and the three movement flags travel in this buffer
        /// rather than beside it, for the reason pitch does: they are produced by the same tick and
        /// consumed by the same interpolator, and an animation fed from the newest sample while the
        /// body renders six ticks behind would lead its own legs by 100 ms.
        ///
        /// <para>Velocity is a continuous quantity and LERPS. The flags do not: a boolean has no
        /// midpoint, and half of "skiing" is a state the authority never occupied — so they are
        /// taken from the sample that OPENS the interval, which is the state that held until the
        /// next one arrived.</para>
        /// </summary>
        [Test]
        public void VelocityInterpolatesAndLocomotionFlagsStepFromTheOpeningSample()
        {
            var buffer = new RemoteSnapshotBuffer(4);
            buffer.TryInsert(new RemoteTransformSample(
                94, new SimVec3(0, 0, 0), 0f, 0f,
                new SimVec3(10f, 0f, 0f), grounded: true, skiing: true, jetting: false));
            buffer.TryInsert(new RemoteTransformSample(
                96, new SimVec3(10, 0, 0), 0f, 0f,
                new SimVec3(30f, -8f, 0f), grounded: false, skiing: false, jetting: true));

            // target = 101 - 6 = 95, the midpoint of the pair.
            Assert.That(buffer.TrySample(101, out RemoteSnapshotSampleResult mid), Is.True);
            Assert.That(mid.Velocity.X, Is.EqualTo(20f).Within(0.0001f));
            Assert.That(mid.Velocity.Y, Is.EqualTo(-4f).Within(0.0001f));
            Assert.That(mid.Grounded, Is.True, "the interval opened grounded");
            Assert.That(mid.Skiing, Is.True);
            Assert.That(mid.Jetting, Is.False);

            Assert.That(buffer.TrySample(120, out RemoteSnapshotSampleResult past), Is.True);
            Assert.That(past.ClampedToNewest, Is.True);
            Assert.That(past.Velocity.X, Is.EqualTo(30f).Within(0.0001f),
                "past the newest sample the buffer holds, it never extrapolates");
            Assert.That(past.Jetting, Is.True);
        }

        /// <summary>
        /// A non-finite VELOCITY is refused at the same door as a non-finite position: it reaches
        /// an Animator blend parameter, and a NaN there corrupts the pose for the session.
        /// </summary>
        [Test]
        public void ANonFiniteVelocityIsRejected()
        {
            var buffer = new RemoteSnapshotBuffer(4);
            RemoteSnapshotInsertResult result = buffer.TryInsert(new RemoteTransformSample(
                1, new SimVec3(0, 0, 0), 0f, 0f,
                new SimVec3(float.NaN, 0f, 0f)));

            Assert.That(result.Accepted, Is.False);
            Assert.That(result.Code, Is.EqualTo(SimDiagnosticCode.BaselineInvalid));
            Assert.That(buffer.Count, Is.EqualTo(0));
        }

        /// <summary>
        /// Same-tick samples that differ only in locomotion are a CONFLICT, not a duplicate — the
        /// twin of <see cref="PitchParticipatesInSampleIdentity"/>. Leaving them out of equality
        /// would let a stale animation state be swallowed as "already have it".
        /// </summary>
        [Test]
        public void LocomotionParticipatesInSampleIdentity()
        {
            var buffer = new RemoteSnapshotBuffer(4);
            var running = new RemoteTransformSample(
                50, new SimVec3(1, 2, 3), 90f, 0f, new SimVec3(5f, 0f, 0f), grounded: true);
            Assert.That(buffer.TryInsert(running).Published, Is.True);
            Assert.That(buffer.TryInsert(running).Idempotent, Is.True);

            var skiing = new RemoteTransformSample(
                50, new SimVec3(1, 2, 3), 90f, 0f, new SimVec3(5f, 0f, 0f),
                grounded: true, skiing: true);
            Assert.That(buffer.TryInsert(skiing).Code,
                Is.EqualTo(SimDiagnosticCode.BaselineInvalid));
        }
    }
}
