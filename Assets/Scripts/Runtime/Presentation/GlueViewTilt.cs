using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// The ski-glue VIEW ROLL, and nothing else: given the surface up-axis the motor is
    /// glued to (already in the body's local frame) it advances a damped tilt toward it
    /// and hands the result back. No gameplay state, no rules, no writes — the caller
    /// owns the quaternion and decides what to do with it.
    ///
    /// <para><b>Why this is its own file in Presentation/ rather than four lines inside
    /// PlayerAvatar.</b> <c>Assets/Scripts/Runtime/Movement/**</c> is SIMULATION under the
    /// §C9 role table, and SIM001 forbids wall-clock time there — for the right reason:
    /// anything frame-timed inside a body that also runs on a fixed tick is a determinism
    /// hazard waiting to be mistaken for physics. A camera roll genuinely IS frame-timed,
    /// so it belongs on the presentation side of that line, where <c>Time.deltaTime</c> is
    /// the correct clock rather than a boundary violation to be argued around.</para>
    ///
    /// <para>Convergence is exact by design: once the tilt is within a twentieth of a
    /// degree of identity it SNAPS there. That is what lets the avatar's composed rig
    /// write fall back to its original pitch-only statement when glue is not holding,
    /// instead of running a near-identity multiply forever.</para>
    /// </summary>
    public static class GlueViewTilt
    {
        /// <summary>
        /// Exponential damp rate, 1/s. Same order as GroundProbe's normal smoothing: the
        /// moments worth reading are the transitions — floor into quarter-pipe, lip into
        /// ceiling — and an instant roll at 40 m/s is a camera event nobody can follow.
        /// </summary>
        public const float DampRate = 10f;

        /// <summary>
        /// Maximum first-person departure from the ordinary world-stable frame. The
        /// surface still reads, but a wall cannot rotate the display ninety degrees and
        /// a ceiling can never invert it. Combat aim remains the dominant visual frame.
        /// </summary>
        public const float MaxTiltDegrees = 25f;

        /// <summary>Below this the tilt is identity, exactly. Degrees.</summary>
        public const float SnapDegrees = 0.05f;

        /// <summary>
        /// One frame of damping toward <paramref name="localUp"/> — the glue normal
        /// expressed in the BODY's local frame, so the roll never fights body yaw.
        /// </summary>
        public static Quaternion Advance(Quaternion current, Vector3 localUp)
        {
            Quaternion target = TargetFor(localUp);

            Quaternion next = Quaternion.Slerp(
                current, target, MathsUtil.ExpDamp(DampRate, Time.deltaTime));
            return Quaternion.Angle(next, Quaternion.identity) < SnapDegrees
                ? Quaternion.identity
                : next;
        }

        /// <summary>Pure target calculation, split out so the comfort bound is testable.</summary>
        public static Quaternion TargetFor(Vector3 localUp)
        {
            if (localUp.sqrMagnitude <= 0.0001f) return Quaternion.identity;
            Quaternion physical = Quaternion.FromToRotation(Vector3.up, localUp.normalized);
            return Quaternion.RotateTowards(
                Quaternion.identity, physical, MaxTiltDegrees);
        }
    }
}
