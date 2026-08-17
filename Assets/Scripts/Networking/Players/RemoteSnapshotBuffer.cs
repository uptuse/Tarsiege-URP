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

        /// <summary>
        /// Aim pitch in degrees, NEW AT v13 and defaulted so every pre-v13 construction site
        /// still compiles to the pre-v13 behaviour (flat aim).
        ///
        /// <para>It rides here rather than in a second buffer because it is the same KIND of
        /// value as <see cref="HeadingDegrees"/> — an out-of-component header field on the same
        /// <c>AvatarBaselineFull</c>/<c>AvatarStateDelta</c>, produced by the same tick, and
        /// consumed by the same interpolator. Two buffers would be two clocks.</para>
        /// </summary>
        public readonly float PitchDegrees;

        /// <summary>
        /// The authority's velocity at <see cref="Tick"/>, and the three locomotion flags the
        /// same <c>PlayerMovementState</c> carries. PRESENTATION ONLY: nothing integrates them,
        /// nothing corrects from them, and no proxy's transform is derived from them — the
        /// transform comes from <see cref="Position"/>, as it always did.
        ///
        /// <para>They ride in this struct for the reason <see cref="PitchDegrees"/> does: they are
        /// produced by the same tick, arrive in the same message, and are consumed by the same
        /// interpolator. An animation fed from the newest sample while the body renders six ticks
        /// behind would lead its own legs by 100 ms — two buffers would be two clocks.</para>
        ///
        /// <para>Costs no protocol: component 0 of the D-6 baseline already carries all four, and
        /// <c>BaselineApplySystem</c> already decodes it to read the position.</para>
        /// </summary>
        public readonly SimVec3 Velocity;
        public readonly bool Grounded;
        public readonly bool Skiing;
        public readonly bool Jetting;

        public RemoteTransformSample(
            uint tick,
            SimVec3 position,
            float headingDegrees,
            float pitchDegrees = 0f,
            SimVec3 velocity = default,
            bool grounded = false,
            bool skiing = false,
            bool jetting = false)
        {
            Tick = tick;
            Position = position;
            HeadingDegrees = headingDegrees;
            PitchDegrees = pitchDegrees;
            Velocity = velocity;
            Grounded = grounded;
            Skiing = skiing;
            Jetting = jetting;
        }

        public bool Equals(RemoteTransformSample other) =>
            Tick == other.Tick && Position.Equals(other.Position) &&
            HeadingDegrees.Equals(other.HeadingDegrees) &&
            PitchDegrees.Equals(other.PitchDegrees) &&
            Velocity.Equals(other.Velocity) &&
            Grounded == other.Grounded && Skiing == other.Skiing &&
            Jetting == other.Jetting;

        public override bool Equals(object obj) =>
            obj is RemoteTransformSample other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = (int)Tick;
                hash = hash * 397 ^ Position.GetHashCode();
                hash = hash * 397 ^ HeadingDegrees.GetHashCode();
                hash = hash * 397 ^ PitchDegrees.GetHashCode();
                hash = hash * 397 ^ Velocity.GetHashCode();
                byte flags = (byte)((Grounded ? 1 : 0) | (Skiing ? 2 : 0) | (Jetting ? 4 : 0));
                return hash * 397 ^ flags;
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

        /// <summary>Interpolated aim pitch in degrees. NEW AT v13.</summary>
        public readonly float PitchDegrees;

        /// <summary>
        /// Interpolated velocity, and the locomotion flags in force over the sampled interval.
        /// The velocity is lerped like the position — it is a continuous quantity produced by the
        /// same two ticks. The FLAGS ARE NOT: a boolean has no midpoint, and half of "skiing"
        /// would be a state the authority never occupied. They are taken from the sample that
        /// OPENS the interval, which is the state that held from it until the next one arrived.
        /// </summary>
        public readonly SimVec3 Velocity;
        public readonly bool Grounded;
        public readonly bool Skiing;
        public readonly bool Jetting;
        public readonly bool ClampedToOldest;
        public readonly bool ClampedToNewest;

        internal RemoteSnapshotSampleResult(
            uint targetTick,
            SimVec3 position,
            float headingDegrees,
            float pitchDegrees,
            SimVec3 velocity,
            bool grounded,
            bool skiing,
            bool jetting,
            bool clampedToOldest,
            bool clampedToNewest)
        {
            TargetTick = targetTick;
            Position = position;
            HeadingDegrees = headingDegrees;
            PitchDegrees = pitchDegrees;
            Velocity = velocity;
            Grounded = grounded;
            Skiing = skiing;
            Jetting = jetting;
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
                !IsFinite(sample.Position.Z) || !IsFinite(sample.HeadingDegrees) ||
                !IsFinite(sample.PitchDegrees) || !IsFinite(sample.Velocity.X) ||
                !IsFinite(sample.Velocity.Y) || !IsFinite(sample.Velocity.Z))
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
                    // PLAIN lerp, deliberately NOT LerpHeading. Heading is an angle on a
                    // circle and has to take the short way round 0/360; pitch is bounded to
                    // ±89° by PlayerCommand.MaxPitchUnits and never wraps, so shortest-arc
                    // logic here would be dead code at best and would invent a wrap through
                    // straight-up at worst.
                    before.PitchDegrees + (after.PitchDegrees - before.PitchDegrees) * t,
                    Lerp(before.Velocity, after.Velocity, t),
                    before.Grounded,
                    before.Skiing,
                    before.Jetting,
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
                targetTick, sample.Position, sample.HeadingDegrees, sample.PitchDegrees,
                sample.Velocity, sample.Grounded, sample.Skiing, sample.Jetting,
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
