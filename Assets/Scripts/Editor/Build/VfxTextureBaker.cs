using System;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Bakes small grayscale/alpha sprite textures for particle + VFX Graph use:
    /// soft circle, spark streak, smoke puff, ring, tiling noise.
    /// </summary>
    internal static class VfxTextureBaker
    {
        const string Dir = "Assets/ThirdParty/Textures/VFX/";

        internal static void Run()
        {
            Bake("soft_circle", 256, SoftCircle);
            Bake("spark", 128, Spark);
            Bake("smoke_puff", 256, SmokePuff);
            Bake("ring", 256, Ring);
            Bake("noise_64", 64, TilingNoise);
        }

        static void Bake(string name, int size, Func<float, float, int, Color> shade)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var px = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                float v = (y + 0.5f) / size;
                for (int x = 0; x < size; x++)
                {
                    float u = (x + 0.5f) / size;
                    px[y * size + x] = shade(u, v, size);
                }
            }
            tex.SetPixels(px);
            tex.Apply();
            Forge.WritePngAndImport(Dir + name + ".png", tex);
            UnityEngine.Object.DestroyImmediate(tex);
        }

        /// <summary>Radial white falloff (smooth quadratic).</summary>
        static Color SoftCircle(float u, float v, int size)
        {
            float d = Vector2.Distance(new Vector2(u, v), new Vector2(0.5f, 0.5f)) * 2f;
            float a = Mathf.Clamp01(1f - d);
            a *= a;
            return new Color(1f, 1f, 1f, a);
        }

        /// <summary>Thin bright horizontal streak with hot core.</summary>
        static Color Spark(float u, float v, int size)
        {
            float dy = Mathf.Abs(v - 0.5f) / 0.06f;             // thin core
            float across = Mathf.Exp(-dy * dy);
            float ends = Mathf.Sin(Mathf.Clamp01(u) * Mathf.PI); // fade both ends
            float a = Mathf.Clamp01(across * ends * 1.4f);
            return new Color(1f, 1f, 1f, a);
        }

        /// <summary>Fractal noise blob with radial alpha falloff.</summary>
        static Color SmokePuff(float u, float v, int size)
        {
            float n = 0f, amp = 0.5f, freq = 4f;
            for (int o = 0; o < 4; o++)
            {
                n += amp * Mathf.PerlinNoise(u * freq + 17.3f, v * freq + 9.1f);
                amp *= 0.5f;
                freq *= 2f;
            }
            float d = Vector2.Distance(new Vector2(u, v), new Vector2(0.5f, 0.5f)) * 2f;
            float fall = Mathf.Clamp01(1f - d);
            float a = Mathf.Clamp01(n * fall * fall * 1.8f);
            float g = 0.85f + 0.15f * n;
            return new Color(g, g, g, a);
        }

        /// <summary>Thin bright ring (shockwave).</summary>
        static Color Ring(float u, float v, int size)
        {
            float d = Vector2.Distance(new Vector2(u, v), new Vector2(0.5f, 0.5f)) * 2f;
            float band = Mathf.Abs(d - 0.75f) / 0.05f;
            float a = Mathf.Exp(-band * band);
            return new Color(1f, 1f, 1f, Mathf.Clamp01(a));
        }

        /// <summary>Tiling 2-octave perlin (wraps by sampling a torus of period 8).</summary>
        static Color TilingNoise(float u, float v, int size)
        {
            // Blend 4 corner samples for seamless tiling.
            const float p = 8f;
            float x = u * p, y = v * p;
            float n00 = Mathf.PerlinNoise(x, y);
            float n10 = Mathf.PerlinNoise(x - p, y);
            float n01 = Mathf.PerlinNoise(x, y - p);
            float n11 = Mathf.PerlinNoise(x - p, y - p);
            float n = Mathf.Lerp(Mathf.Lerp(n00, n10, u), Mathf.Lerp(n01, n11, u), v);
            return new Color(n, n, n, 1f);
        }
    }
}
