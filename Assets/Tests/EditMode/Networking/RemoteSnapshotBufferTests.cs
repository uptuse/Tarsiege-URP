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
    }
}
