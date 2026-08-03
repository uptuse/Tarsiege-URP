using UnityEngine;

namespace Tarsiege
{
    public static class MathsUtil
    {
        /// <summary>
        /// Time for a projectile of speed s (from origin) to intercept a target moving at
        /// constant velocity. Returns false if no positive solution.
        /// Solves (v·v − s²)t² + 2(Δp·v)t + Δp·Δp = 0.
        /// </summary>
        public static bool SolveInterceptTime(Vector3 origin, float projectileSpeed,
            Vector3 targetPos, Vector3 targetVel, out float time)
        {
            Vector3 dp = targetPos - origin;
            float a = Vector3.Dot(targetVel, targetVel) - projectileSpeed * projectileSpeed;
            float b = 2f * Vector3.Dot(dp, targetVel);
            float c = Vector3.Dot(dp, dp);
            time = 0f;

            if (Mathf.Abs(a) < 1e-4f)
            {
                if (Mathf.Abs(b) < 1e-6f) return false;
                time = -c / b;
                return time > 0f;
            }

            float disc = b * b - 4f * a * c;
            if (disc < 0f) return false;
            float sqrt = Mathf.Sqrt(disc);
            float t1 = (-b - sqrt) / (2f * a);
            float t2 = (-b + sqrt) / (2f * a);
            time = Mathf.Min(t1, t2);
            if (time <= 0f) time = Mathf.Max(t1, t2);
            return time > 0f;
        }

        /// <summary>Lead point for constant-velocity target; falls back to current position.</summary>
        public static Vector3 LeadPoint(Vector3 origin, float projectileSpeed,
            Vector3 targetPos, Vector3 targetVel)
        {
            if (SolveInterceptTime(origin, projectileSpeed, targetPos, targetVel, out float t))
                return targetPos + targetVel * Mathf.Min(t, 8f);
            return targetPos;
        }

        /// <summary>
        /// Low-arc launch pitch (radians above horizontal) to hit a point at horizontal
        /// distance d and height difference h with speed s under gravity g. False if out of range.
        /// </summary>
        public static bool BallisticLowArc(float d, float h, float s, float g, out float pitchRad)
        {
            pitchRad = 0f;
            float s2 = s * s;
            float disc = s2 * s2 - g * (g * d * d + 2f * h * s2);
            if (disc < 0f || d < 1e-3f) return false;
            pitchRad = Mathf.Atan2(s2 - Mathf.Sqrt(disc), g * d);
            return true;
        }

        /// <summary>
        /// Launch direction that puts a ballistic projectile on <paramref name="target"/>,
        /// matching how ProjectileWeaponDef actually fires: the shot leaves at
        /// <c>dir * speed + inherited</c> and then takes gravity on Y only.
        ///
        /// Because the inherited velocity is constant over the flight (projectiles carry
        /// no drag), a shot that hits <c>target</c> is exactly a plain shot — no inherit —
        /// that hits <c>target - inherited * flightTime</c>. Flight time depends on the
        /// solution, so the drift-compensated target is iterated to a fixed point.
        ///
        /// Each pass cuts the error roughly four-fold, so the count is not cosmetic: a
        /// stationary shooter is exact on the first pass, but a mortarman skiing at
        /// ~40 m/s is still ~1 m out after four and only settles by eight. Under-iterating
        /// is worse than it sounds — where the drift is too large to cancel at all, a
        /// short run returns a confident bogus direction instead of correctly reporting
        /// that no solution exists.
        ///
        /// Returns false when no low arc exists (target out of range, drift too large to
        /// cancel, or the point is directly overhead).
        /// </summary>
        public static bool BallisticAimDirection(Vector3 origin, Vector3 target,
            Vector3 inherited, float speed, float gravity,
            out Vector3 dir, out float flightTime, out float pitchRad)
        {
            dir = Vector3.forward;
            flightTime = 0f;
            pitchRad = 0f;
            if (speed <= 1e-3f || gravity <= 1e-3f) return false;

            Vector3 aimAt = target;
            for (int i = 0; i < 8; i++)
            {
                Vector3 delta = aimAt - origin;
                Vector3 flat = Horizontal(delta);
                float d = flat.magnitude;
                if (!BallisticLowArc(d, delta.y, speed, gravity, out pitchRad)) return false;

                float horizontalSpeed = speed * Mathf.Cos(pitchRad);
                if (horizontalSpeed <= 1e-3f) return false;

                flightTime = d / horizontalSpeed;
                dir = flat / d * Mathf.Cos(pitchRad) + Vector3.up * Mathf.Sin(pitchRad);
                aimAt = target - inherited * flightTime;
            }
            return true;
        }

        /// <summary>Frame-rate independent exponential damping factor.</summary>
        public static float ExpDamp(float lambda, float dt) => 1f - Mathf.Exp(-lambda * dt);

        public static Vector3 Horizontal(Vector3 v) => new Vector3(v.x, 0f, v.z);
    

/// <summary>
        /// Semi-implicit second-order spring. Frequency is in Hz and zeta is the
        /// damping ratio (below one intentionally overshoots).
        /// </summary>
        public static float SpringDamp(
            float current, float target, ref float velocity,
            float frequency, float zeta, float dt)
        {
            dt = Mathf.Clamp(dt, 0f, 1f / 30f);
            float omega = 2f * Mathf.PI * Mathf.Clamp(frequency, 0f, 100f);
            zeta = Mathf.Clamp(zeta, 0f, 10f);
            if (dt <= 0f || omega <= 0f) return current;

            int steps = Mathf.Clamp(
                Mathf.CeilToInt(omega * dt / 0.5f), 1, 32);
            float stepDt = dt / steps;
            for (int i = 0; i < steps; i++)
            {
                float acceleration =
                    omega * omega * (target - current) -
                    2f * zeta * omega * velocity;
                velocity += acceleration * stepDt;
                current += velocity * stepDt;
            }

            if (!IsFinite(current) || !IsFinite(velocity))
            {
                velocity = 0f;
                return target;
            }
            return current;
        }

        /// <summary>Vector form of the semi-implicit second-order spring.</summary>
        public static Vector3 SpringDamp(
            Vector3 current, Vector3 target, ref Vector3 velocity,
            float frequency, float zeta, float dt)
        {
            dt = Mathf.Clamp(dt, 0f, 1f / 30f);
            float omega = 2f * Mathf.PI * Mathf.Clamp(frequency, 0f, 100f);
            zeta = Mathf.Clamp(zeta, 0f, 10f);
            if (dt <= 0f || omega <= 0f) return current;

            int steps = Mathf.Clamp(
                Mathf.CeilToInt(omega * dt / 0.5f), 1, 32);
            float stepDt = dt / steps;
            for (int i = 0; i < steps; i++)
            {
                Vector3 acceleration =
                    omega * omega * (target - current) -
                    2f * zeta * omega * velocity;
                velocity += acceleration * stepDt;
                current += velocity * stepDt;
            }

            if (!IsFinite(current) || !IsFinite(velocity))
            {
                velocity = Vector3.zero;
                return target;
            }
            return current;
        }

        /// <summary>
        /// Quaternion spring using the shortest axis-angle error. Angular velocity
        /// is retained in radians per second so follow-through survives target changes.
        /// </summary>
        public static Quaternion SpringDamp(
            Quaternion current, Quaternion target, ref Vector3 angularVelocity,
            float frequency, float zeta, float dt)
        {
            current = NormalizeSafe(current);
            target = NormalizeSafe(target);

            Quaternion error = target * Quaternion.Inverse(current);
            if (error.w < 0f)
                error = new Quaternion(-error.x, -error.y, -error.z, -error.w);
            error = NormalizeSafe(error);
            error.ToAngleAxis(out float angleDeg, out Vector3 axis);
            if (angleDeg > 180f) angleDeg -= 360f;

            Vector3 rotationError =
                axis.sqrMagnitude > 0.000001f
                    ? axis.normalized * (angleDeg * Mathf.Deg2Rad)
                    : Vector3.zero;
            Vector3 applied = SpringDamp(
                Vector3.zero, rotationError, ref angularVelocity,
                frequency, zeta, dt);

            if (!IsFinite(applied) || !IsFinite(angularVelocity))
            {
                angularVelocity = Vector3.zero;
                return target;
            }

            float appliedRadians = applied.magnitude;
            if (appliedRadians <= 0.000001f) return current;
            Quaternion delta = Quaternion.AngleAxis(
                appliedRadians * Mathf.Rad2Deg,
                applied / appliedRadians);
            return NormalizeSafe(delta * current);
        }

        static Quaternion NormalizeSafe(Quaternion value)
        {
            float magnitude = Mathf.Sqrt(
                value.x * value.x + value.y * value.y +
                value.z * value.z + value.w * value.w);
            if (magnitude <= 0.000001f || !IsFinite(magnitude))
                return Quaternion.identity;
            float inverse = 1f / magnitude;
            return new Quaternion(
                value.x * inverse, value.y * inverse,
                value.z * inverse, value.w * inverse);
        }

        static bool IsFinite(float value) =>
            !float.IsNaN(value) && !float.IsInfinity(value);

        static bool IsFinite(Vector3 value) =>
            IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
}
}
