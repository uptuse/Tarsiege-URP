using System;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Bakes small grayscale/alpha sprite textures for particle + VFX Graph use:
    /// soft circle, spark streak, smoke puff, ring, tiling noise — plus the
    /// Broadside-explosion set (star_burst core flash, filament_ball tendril
    /// shell, scorch_glow decal) consumed by ExplosionFxForge. All shading is
    /// pure deterministic math (PerlinNoise + integer hash), so re-bakes are
    /// byte-stable and the FxGauntlet regression captures stay comparable.
    /// </summary>
    internal static class VfxTextureBaker
    {
        const string Dir = "Assets/ThirdParty/Textures/VFX/";

        internal static void Run()
        {
            Bake("soft_circle", 256, SoftCircle);
            Bake("spark", 128, Spark);
            Bake("smoke_puff", 256, Single(SmokePuffVariant));
            Bake("ring", 256, Ring);
            Bake("noise_64", 64, TilingNoise);
            Bake("star_burst", 512, StarBurst);
            Bake("filament_ball", 512, Single(FilamentBallVariant));
            Bake("scorch_glow", 256, ScorchGlow);
            Bake("billow", 512, Single(BillowVariant));
            Bake("boom_ring", 256, BoomRing);

            // TeamParticle does not consume the particle flipbook UV stream, so
            // silhouette variety is authored as separate textures/materials and
            // separate low-count particle layers. This avoids the fixed repeated
            // "flower" card that made every smoke lobe and shell beat identical.
            for (int i = 0; i < 4; i++)
            {
                int variant = i;
                Bake("filament_ball_" + variant, 512,
                    (u, v, size) => FilamentBallVariant(u, v, variant));
                Bake("billow_" + variant, 512,
                    (u, v, size) => BillowVariant(u, v, variant));
                Bake("shard_" + variant, 256,
                    (u, v, size) => ShardVariant(u, v, variant));
            }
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

        /// <summary>
        /// Anamorphic starburst for the explosion core flash (layer 1). Eight
        /// arms with hash-varied length/width around a hot radial core; the two
        /// horizontal arms run ~1.6x longer, which is where the "anamorphic"
        /// read comes from. Spikes live in the texture so the look survives any
        /// bloom setting and ships identically in builds.
        /// </summary>
        static Color StarBurst(float u, float v, int size)
        {
            float2ToPolar(u, v, out float d, out float ang);

            // Hot core: steep exponential, saturates the middle.
            float core = Mathf.Exp(-d * d * 18f) * 1.6f;

            const int Arms = 8;
            float arms = 0f;
            for (int i = 0; i < Arms; i++)
            {
                float armAng = (Mathf.PI * 2f * i) / Arms;
                float h = Hash01(i * 7919 + 131);
                // Anamorphic stretch: arms near the horizontal axis reach further.
                float horiz = Mathf.Abs(Mathf.Cos(armAng));
                float len = Mathf.Lerp(0.55f, 0.8f, h) * Mathf.Lerp(1f, 1.6f, horiz * horiz);
                float width = Mathf.Lerp(0.035f, 0.06f, Hash01(i * 4243 + 97));

                float da = Mathf.DeltaAngle(ang * Mathf.Rad2Deg, armAng * Mathf.Rad2Deg)
                           * Mathf.Deg2Rad;
                // Angular gaussian narrows with radius so tips taper to points.
                float across = Mathf.Exp(-(da * da) / (width * width) * (0.5f + 2.5f * d));
                float along = Mathf.Clamp01(1f - d / len);
                arms += across * along * along;
            }

            float a = Mathf.Clamp01(core + arms);
            return new Color(1f, 1f, 1f, a);
        }

        /// <summary>
        /// Electric tendril ball for the explosion filament shell (layer 2):
        /// domain-warped ridge noise (bright ropes, dark gaps) inside a radial
        /// silhouette with a hot center. Luminance-graded on purpose — the
        /// TarsiegeFilamentErode shader erodes by luminance, rim first, so the
        /// dimmest rope tips vanish before the bright core.
        /// </summary>
        static Color FilamentBall(float u, float v, int size)
        {
            // Domain warp: bend the lookup space so ropes curl instead of band.
            float wx = u + 0.14f * (Mathf.PerlinNoise(u * 3.1f + 41.7f, v * 3.1f + 12.9f) - 0.5f);
            float wy = v + 0.14f * (Mathf.PerlinNoise(u * 3.1f + 77.2f, v * 3.1f + 55.4f) - 0.5f);

            float ridge = 0f, amp = 0.55f, freq = 5f;
            for (int o = 0; o < 4; o++)
            {
                float n = Mathf.PerlinNoise(wx * freq + 23.7f, wy * freq + 61.3f);
                float r = 1f - Mathf.Abs(2f * n - 1f);   // ridges at n == 0.5
                ridge += amp * r * r * r;                 // sharpen ropes, deepen gaps
                amp *= 0.55f;
                freq *= 2.1f;
            }

            float2ToPolar(u, v, out float d, out _);
            float sil = Mathf.Clamp01(1f - d);            // ball silhouette
            sil = sil * sil * (3f - 2f * sil);            // smoothstep shoulder
            float core = Mathf.Exp(-d * d * 10f) * 0.55f; // hot middle fill

            float lum = Mathf.Clamp01(ridge * 1.9f * sil + core);
            return new Color(lum, lum, lum, lum);
        }

        /// <summary>
        /// Warm residual-glow decal (layer 7): white-hot center through orange
        /// to a noise-broken dark rim. Color is baked warm here because the
        /// decal projects albedo/emission directly; alpha carries the mask.
        /// </summary>
        static Color ScorchGlow(float u, float v, int size)
        {
            float2ToPolar(u, v, out float d, out _);
            // Break the rim so the edge reads burnt, not stamped.
            float n = Mathf.PerlinNoise(u * 9.3f + 5.1f, v * 9.3f + 88.6f);
            float dr = Mathf.Clamp01(d * (1f + 0.30f * (n - 0.5f)));

            float fall = Mathf.Clamp01(1f - dr);
            float a = fall * fall;

            // Heat ramp: white-hot -> yellow -> deep orange as radius grows.
            // Neutral heat mark (owner cohesion note): white-hot to grey, so
            // the decal sits inside ANY style family instead of forcing orange.
            Color hot = new Color(1f, 0.99f, 0.95f);
            Color mid = new Color(0.85f, 0.82f, 0.78f);
            Color rim = new Color(0.35f, 0.35f, 0.36f);
            Color c = dr < 0.35f
                ? Color.Lerp(hot, mid, dr / 0.35f)
                : Color.Lerp(mid, rim, (dr - 0.35f) / 0.65f);
            c.a = a;
            return c;
        }

        /// <summary>
        /// Single-tile adapter for the lobed variant shaders. A 2x2 atlas +
        /// TextureSheetAnimation random-tile was tried first and REVERTED:
        /// fractional startFrame sampling straddled tile boundaries and drew
        /// square mush windows. Within-explosion silhouette variety now comes
        /// from per-particle rotation + the runtime seed re-roll instead;
        /// proper integer-frame TSA is a future follow-up.
        /// </summary>
        static Func<float, float, int, Color> Single(Func<float, float, int, Color> variant)
        {
            return (u, v, size) => variant(u, v, 0);
        }

        /// <summary>filament_ball variant: quadrant-offset domain warp.</summary>
        static Color FilamentBallVariant(float u, float v, int quadrant)
        {
            float off = 37.7f * quadrant;
            float wx = u + 0.14f * (Mathf.PerlinNoise(u * 3.1f + 41.7f + off, v * 3.1f + 12.9f) - 0.5f);
            float wy = v + 0.14f * (Mathf.PerlinNoise(u * 3.1f + 77.2f, v * 3.1f + 55.4f + off) - 0.5f);

            float ridge = 0f, amp = 0.55f, freq = 5f;
            for (int o = 0; o < 4; o++)
            {
                float n = Mathf.PerlinNoise(wx * freq + 23.7f + off, wy * freq + 61.3f + off * 0.7f);
                float r = 1f - Mathf.Abs(2f * n - 1f);
                ridge += amp * r * r * r;
                amp *= 0.55f;
                freq *= 2.1f;
            }

            float2ToPolar(u, v, out float d, out float ang);
            // Lobed silhouette: modulate the radius by low-frequency angular
            // noise so each variant is asymmetric, not a disc.
            // Cap: silhouette must die before the tile edge (d=1) or the
            // sprite renders as a hard square (first bake shipped that bug).
            float lobe = 0.62f + 0.26f * Mathf.PerlinNoise(
                Mathf.Cos(ang) * 1.3f + 9.1f + off, Mathf.Sin(ang) * 1.3f + 4.7f + off);
            float dn = Mathf.Clamp01(d / lobe);
            float sil = Mathf.Clamp01(1f - dn);
            sil = sil * sil * (3f - 2f * sil);
            float core = Mathf.Exp(-dn * dn * 10f) * 0.55f;

            float lum = Mathf.Clamp01(ridge * 1.9f * sil + core);
            return new Color(lum, lum, lum, lum);
        }

        /// <summary>
        /// shard variant: an angular translucent polygon chunk (the mortar-class
        /// shell debris seen at reference frame 8052). Sharp convex silhouette
        /// from 5-7 hash-placed half-plane cuts, bright rim, dimmer body.
        /// </summary>
        static Color ShardVariant(float u, float v, int quadrant)
        {
            float x = (u - 0.5f) * 2f;
            float y = (v - 0.5f) * 2f;
            int cuts = 5 + (quadrant & 1) + ((quadrant >> 1) & 1);
            float inside = 1f;   // min signed distance to the cut planes
            for (int i = 0; i < cuts; i++)
            {
                float a = (Mathf.PI * 2f * i) / cuts
                          + Hash01(quadrant * 131 + i * 17) * 0.9f;
                float r = Mathf.Lerp(0.45f, 0.9f, Hash01(quadrant * 977 + i * 313));
                float d = r - (x * Mathf.Cos(a) + y * Mathf.Sin(a));
                inside = Mathf.Min(inside, d);
            }
            if (inside <= 0f) return new Color(0f, 0f, 0f, 0f);
            // Bright rim, dimmer glassy body.
            float rim = Mathf.Exp(-inside * inside * 90f);
            float body = 0.35f + 0.25f * Hash01(quadrant * 7 + 3);
            float lum = Mathf.Clamp01(body + rim * 0.8f);
            return new Color(lum, lum, lum, Mathf.Clamp01(0.55f + rim * 0.45f));
        }

        /// <summary>smoke_puff variant: quadrant-offset lobed billow.</summary>
        static Color SmokePuffVariant(float u, float v, int quadrant)
        {
            float off = 53.3f * quadrant;
            float n = 0f, amp = 0.5f, freq = 4f;
            for (int o = 0; o < 4; o++)
            {
                n += amp * Mathf.PerlinNoise(u * freq + 17.3f + off, v * freq + 9.1f + off);
                amp *= 0.5f;
                freq *= 2f;
            }
            float2ToPolar(u, v, out float d, out float ang);
            // Lobed outline + feathered edge: dense core, wispy rim.
            // Same tile-edge cap as the filament variant.
            float lobe = 0.58f + 0.28f * Mathf.PerlinNoise(
                Mathf.Cos(ang) * 1.6f + 3.3f + off, Mathf.Sin(ang) * 1.6f + 8.8f + off);
            float dn = Mathf.Clamp01(d / lobe);
            float fall = Mathf.Clamp01(1f - dn);
            fall = Mathf.Pow(fall, 1.6f);          // feather
            float a = Mathf.Clamp01(n * fall * 2.0f);
            float g = 0.85f + 0.15f * n;
            return new Color(g, g, g, a);
        }

        /// <summary>
        /// Continuous turbulent smoke density. Earlier versions unioned fourteen
        /// Lambert spheres; at gameplay scale that construction read unmistakably
        /// as a balloon cluster. This version smoothly accumulates macro billows,
        /// domain-warps them at two scales, erodes the boundary with fine noise,
        /// and derives lighting from the density gradient. The result retains
        /// readable lobes but has curls, cavities and wispy tips rather than beads.
        /// RGB carries pseudo-volume lighting; alpha carries optical density.
        /// </summary>
        static Color BillowVariant(float u, float v, int quadrant)
        {
            const float e = 1f / 512f;
            float d = BillowDensity(u, v, quadrant);
            float dx = BillowDensity(u + e, v, quadrant)
                     - BillowDensity(u - e, v, quadrant);
            float dy = BillowDensity(u, v + e, quadrant)
                     - BillowDensity(u, v - e, quadrant);

            Vector3 normal = new Vector3(-dx * 34f, -dy * 34f, 1f).normalized;
            Vector3 light = new Vector3(-0.44f, 0.72f, 0.54f).normalized;
            float lambert = Mathf.Max(0f, Vector3.Dot(normal, light));
            float cavity = ThresholdSmooth(0.12f, 0.84f, d);
            float shade = Mathf.Lerp(0.24f, 1f, lambert)
                        * Mathf.Lerp(0.72f, 1.08f, cavity);
            float alpha = ThresholdSmooth(0.015f, 0.86f, d);
            alpha *= ThresholdSmooth(0f, 0.11f, d); // long, soft eroded fringe
            return new Color(shade, shade, shade, Mathf.Clamp01(alpha));
        }

        static float BillowDensity(float u, float v, int variant)
        {
            float off = variant * 19.37f;
            float warpX = Mathf.PerlinNoise(u * 2.35f + 13.1f + off, v * 2.35f + 71.4f) - 0.5f;
            float warpY = Mathf.PerlinNoise(u * 2.35f + 44.8f, v * 2.35f + 29.6f + off) - 0.5f;
            float x = (u - 0.5f + warpX * 0.11f) * 2f;
            float y = (v - 0.5f + warpY * 0.11f) * 2f;

            // One continuous advected volume, not a union of visible spheres.
            // Low-frequency noise tears the silhouette; higher octaves make the
            // interior roll and leave irregular translucent cavities.
            float ellipse = Mathf.Sqrt(x * x / (0.84f * 0.84f)
                                     + y * y / (0.71f * 0.71f));
            float outlineNoise = Mathf.PerlinNoise(
                u * 3.25f + 6.7f + off, v * 3.25f + 51.2f - off);
            float boundary = 1f - ellipse + (outlineNoise - 0.5f) * 0.38f;
            float body = ThresholdSmooth(-0.16f, 0.54f, boundary);

            float fbm = 0f, amp = 0.52f, freq = 4.1f;
            float ampSum = 0f;
            for (int octave = 0; octave < 4; octave++)
            {
                fbm += amp * Mathf.PerlinNoise(
                    (u + warpX * 0.09f) * freq + off + 7.3f,
                    (v + warpY * 0.09f) * freq + 31.8f - off);
                ampSum += amp;
                amp *= 0.5f;
                freq *= 2.08f;
            }
            fbm /= ampSum;

            float tendril = ThresholdSmooth(-0.31f, 0.10f, boundary)
                          * (1f - ThresholdSmooth(0.08f, 0.34f, boundary));
            float fine = Mathf.PerlinNoise(u * 19f + off, v * 19f + 91.2f);
            float density = body * (0.22f + fbm * 0.70f);
            density += tendril * ThresholdSmooth(0.48f, 0.78f, fine) * 0.22f;
            density *= ThresholdSmooth(-0.34f, -0.08f, boundary);
            return Mathf.Clamp01(density);
        }

        // Unity's Mathf.SmoothStep(from,to,t) interpolates between output values;
        // it is not HLSL/GLSL smoothstep(edge0,edge1,x). Texture masks need the
        // threshold form, otherwise their maximum alpha is edge0*edge1 (~0.03).
        static float ThresholdSmooth(float edge0, float edge1, float value)
        {
            float t = Mathf.Clamp01((value - edge0) / Mathf.Max(0.0001f, edge1 - edge0));
            return t * t * (3f - 2f * t);
        }

        /// <summary>
        /// Soft wide boom ring (owner: dimmer, blurred, radiating): a fat
        /// gaussian band with a feathered inner fill so the expansion reads as
        /// a pressure front, not a hard white circle.
        /// </summary>
        static Color BoomRing(float u, float v, int size)
        {
            float2ToPolar(u, v, out float d, out _);
            float band = Mathf.Exp(-Mathf.Pow((d - 0.68f) / 0.16f, 2f));
            float fill = Mathf.Clamp01(1f - d / 0.68f) * 0.18f;
            float a = Mathf.Clamp01(band * 0.85f + fill);
            return new Color(1f, 1f, 1f, a);
        }

        /// <summary>Center-relative polar helper shared by the explosion bakes.</summary>
        static void float2ToPolar(float u, float v, out float dist, out float angle)
        {
            float x = (u - 0.5f) * 2f;
            float y = (v - 0.5f) * 2f;
            dist = Mathf.Sqrt(x * x + y * y);
            angle = Mathf.Atan2(y, x);
        }

        /// <summary>Deterministic integer hash to [0,1) — no UnityEngine.Random.</summary>
        static float Hash01(int n)
        {
            unchecked
            {
                uint x = (uint)n;
                x ^= x >> 16; x *= 0x7feb352dU;
                x ^= x >> 15; x *= 0x846ca68bU;
                x ^= x >> 16;
                return (x & 0xFFFFFF) / 16777216f;
            }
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
