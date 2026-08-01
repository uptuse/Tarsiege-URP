using System;
using UnityEditor;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Procedurally draws the base-kit decal textures (panel lines, chevrons, grime,
    /// soot, stencil marks) into Assets/Textures/Decals/ and creates matching
    /// HDRP/Decal projector materials in Assets/Materials/Decals/. Seed-stable.
    /// </summary>
    internal static class DecalAtlasBaker
    {
        const int Size = 1024;
        const int Seed = 4242;
        const string TexDir = "Assets/Textures/Decals/";
        const string MatDir = "Assets/Materials/Decals/";

        internal static void Run()
        {
            Bake("panel_lines", 1, PanelLines);
            Bake("hazard_chevrons", 2, HazardChevrons);
            Bake("grime_radial", 3, GrimeRadial);
            Bake("soot_streak", 4, SootStreak);
            Bake("stencil_marks", 5, StencilMarks);
        }

        static void Bake(string name, int seedOffset, Action<Color[], System.Random> painter)
        {
            var px = new Color[Size * Size];
            for (int i = 0; i < px.Length; i++) px[i] = Color.clear;
            painter(px, new System.Random(Seed + seedOffset));

            var tex = new Texture2D(Size, Size, TextureFormat.RGBA32, false);
            tex.SetPixels(px);
            tex.Apply();
            string texPath = TexDir + name + ".png";
            Forge.WritePngAndImport(texPath, tex);
            UnityEngine.Object.DestroyImmediate(tex);

            CreateDecalMaterial(name, texPath);
        }

        static void CreateDecalMaterial(string name, string texPath)
        {
            Shader decal = UrpShaders.Find(UrpShaders.Decal);
            if (decal == null)
            {
                Debug.LogWarning("[Forge] HDRP/Decal shader not found; skipped material for " + name);
                return;
            }
            var mat = new Material(decal) { name = "D_" + name };
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
            if (tex != null)
            {
                // URP's bundled decal Shader Graph exposes the reference as
                // "Base_Map"; Lit-style shaders use "_BaseMap". Supporting both
                // prevents a silent white-default decal when the graph is active.
                if (mat.HasProperty("Base_Map"))
                    mat.SetTexture("Base_Map", tex);
                else if (mat.HasProperty("_BaseMap"))
                    mat.SetTexture("_BaseMap", tex);
                else
                    Debug.LogError("[Forge] Decal shader has no supported base-map property.");
            }
            if (mat.HasProperty("_DecalBlend"))
                mat.SetFloat("_DecalBlend", 0.8f);
            MaterialForge.Validate(mat);
            Forge.CreateAsset(mat, MatDir + "D_" + name + ".mat");
        }

        // ------------------------------------------------------------------ painters

        static void Set(Color[] px, int x, int y, Color c)
        {
            if (x < 0 || x >= Size || y < 0 || y >= Size) return;
            px[y * Size + x] = c;
        }

        /// <summary>Dark 2-4 px line strips on a grid with random breaks.</summary>
        static void PanelLines(Color[] px, System.Random rng)
        {
            var dark = new Color(0.06f, 0.06f, 0.07f, 0.85f);
            int cell = 128;
            // horizontal + vertical grid lines
            for (int line = cell; line < Size; line += cell)
            {
                int w = 2 + rng.Next(3);
                // horizontal, drawn in random-break segments
                int x = 0;
                while (x < Size)
                {
                    int seg = 60 + rng.Next(200);
                    bool draw = rng.NextDouble() > 0.25;
                    if (draw)
                        for (int sx = x; sx < Mathf.Min(x + seg, Size); sx++)
                            for (int t = 0; t < w; t++)
                                Set(px, sx, line + t, dark);
                    x += seg + rng.Next(30);
                }
                // vertical
                int y = 0;
                while (y < Size)
                {
                    int seg = 60 + rng.Next(200);
                    bool draw = rng.NextDouble() > 0.25;
                    if (draw)
                        for (int sy = y; sy < Mathf.Min(y + seg, Size); sy++)
                            for (int t = 0; t < w; t++)
                                Set(px, line + t, sy, dark);
                    y += seg + rng.Next(30);
                }
            }
            // occasional rivet dots along lines
            for (int i = 0; i < 500; i++)
            {
                int gx = cell * (1 + rng.Next(Size / cell - 1));
                int gy = rng.Next(Size);
                if (rng.NextDouble() < 0.5) { int t = gx; gx = gy; gy = t; }
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                        Set(px, gx + dx, gy + dy, new Color(0.1f, 0.1f, 0.11f, 0.9f));
            }
        }

        /// <summary>Yellow/black diagonal stripes in a horizontal band.</summary>
        static void HazardChevrons(Color[] px, System.Random rng)
        {
            var yellow = new Color(0.95f, 0.75f, 0.05f, 1f);
            var black = new Color(0.04f, 0.04f, 0.04f, 1f);
            int bandMin = Size / 2 - 128, bandMax = Size / 2 + 128;
            const int stripe = 64;
            for (int y = bandMin; y < bandMax; y++)
            {
                for (int x = 0; x < Size; x++)
                {
                    int k = ((x + y) / stripe) % 2;
                    // worn edges
                    float wear = (float)rng.NextDouble();
                    Color c = k == 0 ? yellow : black;
                    if (wear > 0.985f) c.a = 0.3f;
                    Set(px, x, y, c);
                }
            }
        }

        /// <summary>Soft dark radial blotches with alpha falloff.</summary>
        static void GrimeRadial(Color[] px, System.Random rng)
        {
            for (int b = 0; b < 26; b++)
            {
                float cx = (float)rng.NextDouble() * Size;
                float cy = (float)rng.NextDouble() * Size;
                float r = 60f + (float)rng.NextDouble() * 200f;
                float maxA = 0.25f + (float)rng.NextDouble() * 0.35f;
                var tone = new Color(0.09f, 0.085f, 0.08f, 1f);
                int x0 = Mathf.Max(0, (int)(cx - r)), x1 = Mathf.Min(Size - 1, (int)(cx + r));
                int y0 = Mathf.Max(0, (int)(cy - r)), y1 = Mathf.Min(Size - 1, (int)(cy + r));
                for (int y = y0; y <= y1; y++)
                {
                    for (int x = x0; x <= x1; x++)
                    {
                        float dx = x - cx, dy = y - cy;
                        float dist = Mathf.Sqrt(dx * dx + dy * dy) / r;
                        if (dist > 1f) continue;
                        float noise = Mathf.PerlinNoise(x * 0.02f + b * 31f, y * 0.02f);
                        float a = maxA * (1f - dist) * (1f - dist) * (0.5f + 0.5f * noise);
                        Color prev = px[y * Size + x];
                        float outA = Mathf.Max(prev.a, a);
                        px[y * Size + x] = new Color(tone.r, tone.g, tone.b, outA);
                    }
                }
            }
        }

        /// <summary>Vertical dark streaks fading downward (soot under emissives / vents).</summary>
        static void SootStreak(Color[] px, System.Random rng)
        {
            for (int s = 0; s < 70; s++)
            {
                int x = rng.Next(Size);
                int top = rng.Next(Size / 3);
                int len = 200 + rng.Next(600);
                int w = 3 + rng.Next(14);
                float baseA = 0.3f + (float)rng.NextDouble() * 0.4f;
                for (int y = top; y < Mathf.Min(top + len, Size); y++)
                {
                    float fade = 1f - (y - top) / (float)len;
                    for (int dx = -w / 2; dx <= w / 2; dx++)
                    {
                        float across = 1f - Mathf.Abs(dx) / (w * 0.5f + 0.001f);
                        float wob = Mathf.PerlinNoise(x * 0.7f + s, y * 0.01f);
                        float a = baseA * fade * across * (0.4f + 0.6f * wob);
                        int ix = x + dx;
                        if (ix < 0 || ix >= Size) continue;
                        Color prev = px[y * Size + ix];
                        if (a > prev.a)
                            px[y * Size + ix] = new Color(0.05f, 0.05f, 0.05f, a);
                    }
                }
            }
        }

        /// <summary>Simple stencil rectangles / dots / bars (numeral-stand-in markings).</summary>
        static void StencilMarks(Color[] px, System.Random rng)
        {
            var ink = new Color(0.92f, 0.92f, 0.9f, 0.9f);
            // 4x4 grid of marks
            for (int gy = 0; gy < 4; gy++)
            {
                for (int gx = 0; gx < 4; gx++)
                {
                    int ox = gx * 256 + 48, oy = gy * 256 + 48;
                    int kind = rng.Next(3);
                    if (kind == 0) // hollow rectangle
                    {
                        int w = 120 + rng.Next(40), h = 90 + rng.Next(40), t = 10;
                        for (int y = 0; y < h; y++)
                            for (int x = 0; x < w; x++)
                                if (x < t || x >= w - t || y < t || y >= h - t)
                                    Set(px, ox + x, oy + y, ink);
                    }
                    else if (kind == 1) // bars
                    {
                        int bars = 2 + rng.Next(3);
                        for (int b = 0; b < bars; b++)
                            for (int y = 0; y < 26; y++)
                                for (int x = 0; x < 140; x++)
                                    Set(px, ox + x, oy + b * 48 + y, ink);
                    }
                    else // dot cluster
                    {
                        for (int d = 0; d < 6; d++)
                        {
                            int cx = ox + rng.Next(140), cy = oy + rng.Next(140), r = 14;
                            for (int y = -r; y <= r; y++)
                                for (int x = -r; x <= r; x++)
                                    if (x * x + y * y <= r * r)
                                        Set(px, cx + x, cy + y, ink);
                        }
                    }
                }
            }
        }
    }
}
