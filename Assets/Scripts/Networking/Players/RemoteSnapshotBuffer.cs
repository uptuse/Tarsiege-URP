using System;
using Tarsiege.Simulation;

namespace Tarsiege.Networking
{
    /// <summary>One presentation-only transform sample from authoritative state.</summary>
    public readonly struct RemoteTransformSample : IEquatable<RemoteTransformSample>
    {
        public readonly uint Tick;
        public readonly SimVec3 Position;
        public readonly float HeadingDegrees;

        public RemoteTransformSample(uint tick, SimVec3 position, float headingDegrees)
        {
            Tick = tick;
            Position = position;
            HeadingDegrees = headingDegrees;
        }

        public bool Equals(RemoteTransformSample other) =>
            Tick == other.Tick && Position.Equals(other.Position) &&
            HeadingDegrees.Equals(other.HeadingDegrees);

        public override bool Equals(object obj) =>
            obj is RemoteTransformSample other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = (int)Tick;
                hash = hash * 397 ^ Position.GetHashCode();
                return hash * 397 ^ HeadingDegrees.GetHashCode();
            }
        }
    }

    /// <summary>Coded insertion result; an identical duplicate is accepted without publishing.</summary>
    public readonly struct RemoteSnapshotInsertResult
    {
        public readonly bool Accepted;
        public readonly bool Published;
        public readonly SimDiagnosticCode Code;

        RemoteSnapshotInsertResult(bool accepted, bool published, SimDiagnosticCode code)
        {
            Accepted = accepted;
            Published = published;
            Code = code;
        }

        public bool Idempotent => Accepted && !Published;

        internal static RemoteSnapshotInsertResult Publish() =>
            new RemoteSnapshotInsertResult(true, true, SimDiagnosticCode.None);

        internal static RemoteSnapshotInsertResult Repeat() =>
            new RemoteSnapshotInsertResult(true, false, SimDiagnosticCode.None);

        internal static RemoteSnapshotInsertResult Reject() =>
            new RemoteSnapshotInsertResult(false, false, SimDiagnosticCode.BaselineInvalid);
    }

    /// <summary>One interpolation result and whether a zero-horizon clamp was applied.</summary>
    public readonly struct RemoteSnapshotSampleResult
    {
        public readonly uint TargetTick;
        public readonly SimVec3 Position;
        public readonly float HeadingDegrees;
        public readonly bool ClampedToOldest;
        public readonly bool ClampedToNewest;

        internal RemoteSnapshotSampleResult(
            uint targetTick,
            SimVec3 position,
            float headingDegrees,
            bool clampedToOldest,
            bool clampedToNewest)
        {
            TargetTick = targetTick;
            Position = position;
            HeadingDegrees = headingDegrees;
            ClampedToOldest = clampedToOldest;
            ClampedToNewest = clampedToNewest;
        }
    }

    /// <summary>
    /// Fixed-capacity presentation buffer. Samples are accepted only in wrap-safe increasing
    /// tick order, rendered six server ticks behind, and never extrapolated past the newest
    /// authoritative value.
    /// </summary>
    public sealed class RemoteSnapshotBuffer
    {
        public const uint InterpolationDelayTicks = 6;

        readonly RemoteTransformSample[] _samples;
        int _head;
        int _count;

        public RemoteSnapshotBuffer(int capacity)
        {
            if (capacity < 2) throw new ArgumentOutOfRangeException(nameof(capacity));
            _samples = new RemoteTransformSample[capacity];
        }

        public int Capacity => _samples.Length;
        public int Count => _count;

        public RemoteSnapshotInsertResult TryInsert(in RemoteTransformSample sample)
        {
            if (!IsFinite(sample.Position.X) || !IsFinite(sample.Position.Y) ||
                !IsFinite(sample.Position.Z) || !IsFinite(sample.HeadingDegrees))
                return RemoteSnapshotInsertResult.Reject();

            if (_count > 0)
            {
                RemoteTransformSample newest = At(_count - 1);
                int distance = TickMath.Distance(sample.Tick, newest.Tick);
                if (distance == int.MinValue || distance < 0)
                    return RemoteSnapshotInsertResult.Reject();
                if (distance == 0)
                    return newest.Equals(sample)
                        ? RemoteSnapshotInsertResult.Repeat()
                        : RemoteSnapshotInsertResult.Reject();
            }

            if (_count < _samples.Length)
            {
                _samples[PhysicalIndex(_count)] = sample;
                _count++;
            }
            else
            {
                _samples[_head] = sample;
                _head = (_head + 1) % _samples.Length;
            }
            return RemoteSnapshotInsertResult.Publish();
        }

        /// <summary>
        /// Samples at <paramref name="serverTick"/> minus six ticks. Before/after the buffered
        /// interval clamps to its endpoint; after-newest is explicitly the zero-extrapolation
        /// policy rather than an accidental velocity projection.
        /// </summary>
        public bool TrySample(uint serverTick, out RemoteSnapshotSampleResult result)
        {
            if (_count == 0)
            {
                result = default;
                return false;
            }

            uint targetTick = unchecked(serverTick - InterpolationDelayTicks);
            RemoteTransformSample oldest = At(0);
            RemoteTransformSample newest = At(_count - 1);
            int targetFromOldest = TickMath.Distance(targetTick, oldest.Tick);
            int targetFromNewest = TickMath.Distance(targetTick, newest.Tick);

            if (targetFromOldest == int.MinValue || targetFromNewest == int.MinValue)
            {
                result = default;
                return false;
            }
            if (targetFromOldest <= 0)
            {
                result = FromEndpoint(targetTick, oldest, clampedOldest: targetFromOldest < 0,
                    clampedNewest: false);
                return true;
            }
            if (targetFromNewest >= 0)
            {
                result = FromEndpoint(targetTick, newest, clampedOldest: false,
                    clampedNewest: targetFromNewest > 0);
                return true;
            }

            for (int i = 0; i < _count - 1; i++)
            {
                RemoteTransformSample before = At(i);
                RemoteTransformSample after = At(i + 1);
                int span = TickMath.Distance(after.Tick, before.Tick);
                int offset = TickMath.Distance(targetTick, before.Tick);
                if (span <= 0 || offset < 0 || offset > span) continue;

                float t = offset / (float)span;
                result = new RemoteSnapshotSampleResult(
                    targetTick,
                    Lerp(before.Position, after.Position, t),
                    LerpHeading(before.HeadingDegrees, after.HeadingDegrees, t),
                    clampedToOldest: false,
                    clampedToNewest: false);
                return true;
            }

            result = default;
            return false;
        }

        RemoteTransformSample At(int logicalIndex) =>
            _samples[PhysicalIndex(logicalIndex)];

        int PhysicalIndex(int logicalIndex) => (_head + logicalIndex) % _samples.Length;

        static RemoteSnapshotSampleResult FromEndpoint(
            uint targetTick,
            in RemoteTransformSample sample,
            bool clampedOldest,
            bool clampedNewest) =>
            new RemoteSnapshotSampleResult(
                targetTick, sample.Position, sample.HeadingDegrees,
                clampedOldest, clampedNewest);

        static SimVec3 Lerp(in SimVec3 a, in SimVec3 b, float t) =>
            new SimVec3(
                a.X + (b.X - a.X) * t,
                a.Y + (b.Y - a.Y) * t,
                a.Z + (b.Z - a.Z) * t);

        static float LerpHeading(float a, float b, float t)
        {
            float delta = Repeat(b - a + 180f, 360f) - 180f;
            return Repeat(a + delta * t, 360f);
        }

        static float Repeat(float value, float length) =>
            value - (float)Math.Floor(value / length) * length;

        static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
