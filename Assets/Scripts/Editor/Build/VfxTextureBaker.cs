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
        /// Pseudo-3D billow (owner: "smoke and color layers need to look more
        /// 3D... highlight and shade"): a cluster of overlapping sphere lobes,
        /// Lambert-shaded from upper-left, shading baked into RGB (1.0 lit ->
        /// ~0.45 crevice) so a runtime tint yields highlight/shadow variations
        /// of the SAME palette. Alpha is the feathered lobed coverage.
        /// </summary>
        static Color BillowVariant(float u, float v, int quadrant)
        {
            float x = (u - 0.5f) * 2f;
            float y = (v - 0.5f) * 2f;
            Vector3 light = new Vector3(-0.42f, 0.78f, 0.46f).normalized;

            // Iter 2: more, smaller, tighter lobes with noise-broken radii —
            // the first bake's 8 clean spheres read as a balloon cluster.
            const int Lobes = 14;
            float coverage = 0f;
            float shade = 0f;
            for (int i = 0; i < Lobes; i++)
            {
                float px = (Hash01(quadrant * 311 + i * 47) - 0.5f) * 0.95f;
                float py = (Hash01(quadrant * 733 + i * 91) - 0.5f) * 0.95f;
                float r = Mathf.Lerp(0.16f, 0.34f, Hash01(quadrant * 577 + i * 13));
                float dx = x - px, dy = y - py;
                // Break the circular rim with angular noise per lobe.
                float ang = Mathf.Atan2(dy, dx);
                float wobble = 1f + 0.28f * (Mathf.PerlinNoise(
                    Mathf.Cos(ang) * 1.8f + i * 3.1f, Mathf.Sin(ang) * 1.8f + i * 7.7f) - 0.5f);
                float re = r * wobble;
                float d2 = dx * dx + dy * dy;
                if (d2 >= re * re) continue;
                float dz = Mathf.Sqrt(Mathf.Max(0.0001f, re * re - d2));
                var n = new Vector3(dx / re, dy / re, dz / re);
                float lam = 0.30f + 0.70f * Mathf.Max(0f, Vector3.Dot(n, light));
                float a = 1f - Mathf.Sqrt(d2) / re;
                a = Mathf.Pow(a * a * (3f - 2f * a), 1.35f);   // stronger feather
                if (a > coverage) { coverage = a; shade = lam; }
                else shade = Mathf.Max(shade, lam * a * 0.9f);
            }
            // Interior turbulence carries more of the depth read now.
            float turb = 0f, amp = 0.55f, freq = 5.5f;
            for (int o = 0; o < 3; o++)
            {
                turb += amp * Mathf.PerlinNoise(u * freq + quadrant * 11.3f, v * freq + 3.7f);
                amp *= 0.5f;
                freq *= 2.1f;
            }
            shade *= 0.60f + 0.50f * turb;

            float alpha = Mathf.Clamp01(coverage * 1.2f);
            float lum = Mathf.Clamp01(shade);
            return new Color(lum, lum, lum, alpha);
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
