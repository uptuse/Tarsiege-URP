using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Deterministic 3D value noise with analytic derivatives. CurlNoise treats
    /// three decorrelated samples as a vector potential, so the returned flow is
    /// divergence-free without finite differences or UnityEngine.Random.
    /// </summary>
    public static class NoiseUtil
    {
        public readonly struct Sample
        {
            public readonly float value;
            public readonly Vector3 derivative;

            public Sample(float value, Vector3 derivative)
            {
                this.value = value;
                this.derivative = derivative;
            }
        }

        public static float Value3D(Vector3 position, uint seed = 0u) =>
            ValueWithDerivative(position, seed).value;

        public static Sample ValueWithDerivative(Vector3 position, uint seed = 0u)
        {
            int x0 = Mathf.FloorToInt(position.x);
            int y0 = Mathf.FloorToInt(position.y);
            int z0 = Mathf.FloorToInt(position.z);
            float tx = position.x - x0;
            float ty = position.y - y0;
            float tz = position.z - z0;

            float ux = Fade(tx);
            float uy = Fade(ty);
            float uz = Fade(tz);
            float dux = FadeDerivative(tx);
            float duy = FadeDerivative(ty);
            float duz = FadeDerivative(tz);

            float n000 = HashToSignedUnit(x0, y0, z0, seed);
            float n100 = HashToSignedUnit(x0 + 1, y0, z0, seed);
            float n010 = HashToSignedUnit(x0, y0 + 1, z0, seed);
            float n110 = HashToSignedUnit(x0 + 1, y0 + 1, z0, seed);
            float n001 = HashToSignedUnit(x0, y0, z0 + 1, seed);
            float n101 = HashToSignedUnit(x0 + 1, y0, z0 + 1, seed);
            float n011 = HashToSignedUnit(x0, y0 + 1, z0 + 1, seed);
            float n111 = HashToSignedUnit(x0 + 1, y0 + 1, z0 + 1, seed);

            float x00 = Mathf.LerpUnclamped(n000, n100, ux);
            float x10 = Mathf.LerpUnclamped(n010, n110, ux);
            float x01 = Mathf.LerpUnclamped(n001, n101, ux);
            float x11 = Mathf.LerpUnclamped(n011, n111, ux);
            float y0v = Mathf.LerpUnclamped(x00, x10, uy);
            float y1v = Mathf.LerpUnclamped(x01, x11, uy);
            float value = Mathf.LerpUnclamped(y0v, y1v, uz);

            float dx00 = (n100 - n000) * dux;
            float dx10 = (n110 - n010) * dux;
            float dx01 = (n101 - n001) * dux;
            float dx11 = (n111 - n011) * dux;
            float dx = Mathf.LerpUnclamped(
                Mathf.LerpUnclamped(dx00, dx10, uy),
                Mathf.LerpUnclamped(dx01, dx11, uy), uz);

            float dy0 = (x10 - x00) * duy;
            float dy1 = (x11 - x01) * duy;
            float dy = Mathf.LerpUnclamped(dy0, dy1, uz);
            float dz = (y1v - y0v) * duz;
            return new Sample(value, new Vector3(dx, dy, dz));
        }

        public static Vector3 CurlNoise(Vector3 position, uint seed = 0u)
        {
            Sample ax = ValueWithDerivative(
                position + new Vector3(19.19f, 73.73f, 11.17f), seed + 0x68bc21ebu);
            Sample ay = ValueWithDerivative(
                position + new Vector3(47.47f, 13.13f, 97.97f), seed + 0x02e5be93u);
            Sample az = ValueWithDerivative(
                position + new Vector3(89.89f, 31.31f, 53.53f), seed + 0x967a889bu);

            return new Vector3(
                az.derivative.y - ay.derivative.z,
                ax.derivative.z - az.derivative.x,
                ay.derivative.x - ax.derivative.y);
        }

        static float Fade(float t) => t * t * t * (t * (t * 6f - 15f) + 10f);

        static float FadeDerivative(float t) =>
            30f * t * t * (t * (t - 2f) + 1f);

        static float HashToSignedUnit(int x, int y, int z, uint seed)
        {
            unchecked
            {
                uint h = seed;
                h ^= (uint)x * 0x8da6b343u;
                h ^= (uint)y * 0xd8163841u;
                h ^= (uint)z * 0xcb1ab31fu;
                h ^= h >> 16;
                h *= 0x7feb352du;
                h ^= h >> 15;
                h *= 0x846ca68bu;
                h ^= h >> 16;
                return (h & 0x00ffffffu) * (2f / 16777215f) - 1f;
            }
        }
    }
}
