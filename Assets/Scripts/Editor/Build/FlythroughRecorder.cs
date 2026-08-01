using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Renders an offline camera flythrough to a PNG sequence for review.
    ///
    /// This is deliberately not Unity Recorder: it renders in edit mode with no play
    /// loop, so the result is deterministic and identical between runs — the same
    /// property that makes ScreenshotTool's bookmarks usable for visual regression.
    /// Frames land outside Assets/ so Unity never imports several hundred PNGs.
    ///
    /// Encode the result with:
    ///   ffmpeg -framerate 30 -i Captures/Flythrough/frame_%04d.png \
    ///          -c:v libx264 -pix_fmt yuv420p -crf 18 Captures/cliff_flythrough.mp4
    /// </summary>
    internal static class FlythroughRecorder
    {
        const int Width = 1920;
        const int Height = 1080;
        /// <summary>URP builds its renderer features on first render; see ScreenshotTool.</summary>
        const int Warmup = 8;
        /// <summary>14 seconds at 30 fps.</summary>
        internal const int TotalFrames = 420;
        internal const string OutDir = "Captures/Flythrough";

        /// <summary>One authored camera station. Interpolated Catmull-Rom.</summary>
        internal struct Key
        {
            public Vector3 position;
            public Vector3 lookAt;
            public Key(Vector3 position, Vector3 lookAt)
            {
                this.position = position;
                this.lookAt = lookAt;
            }
        }

        /// <summary>One sampled slice of wall: where it is, which way it faces, how tall.</summary>
        struct WallSlice
        {
            public Vector3 foot;      // XZ of the wall, Y at its base
            public Vector3 outward;   // horizontal, away from the hill
            public float top;
        }

        /// <summary>
        /// Flies the cliff ribbon: rise up the face, descend, then traverse it laterally
        /// both ways.
        ///
        /// The path is built from the placed pieces rather than from a circle fitted to
        /// their bounding box. The ribbon follows a cirque *arc*, not a full ring, so a
        /// fitted circle puts the camera over open grass for most of its sweep — the
        /// first cut of this spent two thirds of its running time looking at a meadow.
        /// Sampling the pieces' own positions and facings keeps the wall in frame and
        /// survives the solver being retuned.
        /// </summary>
        internal static void RunCliffOrbit() => RunCliffOrbitRange(0, TotalFrames);

        /// <summary>
        /// Renders <paramref name="count"/> frames starting at <paramref name="first"/>.
        /// A full pass takes ~100 s, which outlives the editor-bridge request timeout —
        /// the caller then retries, and since a fresh run clears the folder the render
        /// restarts forever. Chunking keeps each call comfortably inside the timeout.
        /// Only the chunk starting at 0 clears previous output.
        /// </summary>
        internal static void RunCliffOrbitRange(int first, int count)
        {
            Transform ribbon = FindRibbonRoot();
            if (ribbon == null)
            {
                Debug.LogWarning("[Flythrough] No 'Cliffs' group in the scene; run ForgeScene.");
                return;
            }

            List<WallSlice> wall = SampleWall(ribbon);
            if (wall.Count < 6)
            {
                Debug.LogWarning("[Flythrough] Too little wall sampled (" + wall.Count + ").");
                return;
            }

            float baseY = 0f, topY = 0f;
            foreach (WallSlice s in wall) { baseY += s.foot.y; topY += s.top; }
            baseY /= wall.Count;
            topY /= wall.Count;
            float relief = Mathf.Max(30f, topY - baseY);

            // Sample the arc by fraction rather than by index so segment framing does
            // not shift when the piece count changes.
            WallSlice Slice(float u)
            {
                float f = Mathf.Clamp01(u) * (wall.Count - 1);
                int i = Mathf.Clamp(Mathf.FloorToInt(f), 0, wall.Count - 2);
                float frac = f - i;
                return new WallSlice
                {
                    foot = Vector3.Lerp(wall[i].foot, wall[i + 1].foot, frac),
                    outward = Vector3.Slerp(wall[i].outward, wall[i + 1].outward, frac).normalized,
                    top = Mathf.Lerp(wall[i].top, wall[i + 1].top, frac),
                };
            }

            // Camera stands off in front of the rock; the look point sits just inside it.
            Key Shot(float u, float height01, float standoff)
            {
                WallSlice s = Slice(u);
                float y = Mathf.Lerp(s.foot.y + 8f, s.top + 14f, height01);
                Vector3 pos = s.foot + s.outward * standoff + Vector3.up * (y - s.foot.y);
                Vector3 look = s.foot - s.outward * 6f;
                look.y = Mathf.Lerp(y, s.foot.y + relief * 0.45f, 0.6f);
                return new Key(pos, look);
            }

            var keys = new List<Key>();
            // 1. Rise up the face on one bearing.
            for (int i = 0; i <= 4; i++)
                keys.Add(Shot(0.18f, i / 4f, Mathf.Lerp(52f, 78f, i / 4f)));
            // 2. Descend, drifting along so it is not a mirror of the climb.
            for (int i = 1; i <= 4; i++)
            {
                float t = i / 4f;
                keys.Add(Shot(Mathf.Lerp(0.18f, 0.34f, t), 1f - t, Mathf.Lerp(78f, 50f, t)));
            }
            // 3. Traverse the arc one way, low and close.
            for (int i = 1; i <= 6; i++)
            {
                float t = i / 6f;
                keys.Add(Shot(Mathf.Lerp(0.34f, 0.94f, t),
                              0.16f + Mathf.Sin(t * Mathf.PI) * 0.22f, 46f));
            }
            // 4. Back the other way, pulling out and up into a closing wide.
            for (int i = 1; i <= 5; i++)
            {
                float t = i / 5f;
                keys.Add(Shot(Mathf.Lerp(0.94f, 0.30f, t),
                              Mathf.Lerp(0.2f, 0.72f, t), Mathf.Lerp(46f, 230f, t * t)));
            }

            Record(keys, OutDir, TotalFrames, first, count);
        }

        /// <summary>
        /// Buckets the placed wall pieces by bearing around their centroid and returns
        /// only the populated buckets, ordered along the arc.
        /// </summary>
        static List<WallSlice> SampleWall(Transform ribbon)
        {
            var pieces = new List<Transform>();
            foreach (Transform t in ribbon.GetComponentsInChildren<Transform>(true))
                if (t.name.StartsWith("Cliff_", StringComparison.Ordinal)) pieces.Add(t);
            if (pieces.Count == 0) return new List<WallSlice>();

            var centre = Vector2.zero;
            foreach (Transform t in pieces) centre += new Vector2(t.position.x, t.position.z);
            centre /= pieces.Count;

            const int Buckets = 64;
            var sum = new Vector3[Buckets];
            var dir = new Vector3[Buckets];
            var low = new float[Buckets];
            var high = new float[Buckets];
            var count = new int[Buckets];
            for (int i = 0; i < Buckets; i++) { low[i] = float.MaxValue; high[i] = float.MinValue; }

            foreach (Transform t in pieces)
            {
                Vector2 d = new Vector2(t.position.x, t.position.z) - centre;
                float bearing = Mathf.Atan2(d.x, d.y) * Mathf.Rad2Deg;
                int b = Mathf.Clamp((int)((bearing + 180f) / 360f * Buckets), 0, Buckets - 1);
                Vector3 outward = t.rotation * Vector3.forward;
                outward.y = 0f;
                if (outward.sqrMagnitude < 1e-4f) continue;
                sum[b] += new Vector3(t.position.x, 0f, t.position.z);
                dir[b] += outward.normalized;
                low[b] = Mathf.Min(low[b], t.position.y);
                high[b] = Mathf.Max(high[b], t.position.y);
                count[b]++;
            }

            var slices = new List<WallSlice>();
            for (int b = 0; b < Buckets; b++)
            {
                // Thin buckets are stragglers at the ends of chains; including them
                // makes the camera lurch off the wall.
                if (count[b] < 2 || dir[b].sqrMagnitude < 1e-4f) continue;
                Vector3 foot = sum[b] / count[b];
                foot.y = low[b];
                slices.Add(new WallSlice
                {
                    foot = foot,
                    outward = dir[b].normalized,
                    top = high[b],
                });
            }
            return slices;
        }

        static Transform FindRibbonRoot()
        {
            GameObject group = GameObject.Find("Cliffs");
            return group == null ? null : group.transform;
        }

        static Bounds MeasureBounds(Transform root)
        {
            var bounds = new Bounds();
            bool first = true;
            foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
            {
                if (first) { bounds = renderer.bounds; first = false; }
                else bounds.Encapsulate(renderer.bounds);
            }
            return bounds;
        }

        /// <summary>
        /// Renders frames [first, first+count) of a <paramref name="frames"/>-frame path.
        /// The path parametrisation depends only on <paramref name="frames"/>, so
        /// chunks join seamlessly.
        /// </summary>
        internal static void Record(List<Key> keys, string outDir, int frames,
                                    int first = 0, int count = -1)
        {
            if (keys.Count < 4)
            {
                Debug.LogWarning("[Flythrough] Need at least 4 keys for a spline.");
                return;
            }
            if (count < 0) count = frames - first;
            int end = Mathf.Min(frames, first + count);
            string abs = Path.Combine(Forge.ProjectRoot, outDir);
            if (first == 0 && Directory.Exists(abs))
                foreach (string stale in Directory.GetFiles(abs, "frame_*.png"))
                    File.Delete(stale);
            Directory.CreateDirectory(abs);

            GameObject go = null;
            RenderTexture rt = null;
            Texture2D tex = null;
            RenderTexture prevActive = RenderTexture.active;
            try
            {
                go = new GameObject("ZZ_FlythroughCam") { hideFlags = HideFlags.HideAndDontSave };
                Camera cam = go.AddComponent<Camera>();
                Camera main = Camera.main;
                if (main != null)
                {
                    cam.fieldOfView = main.fieldOfView;
                    cam.nearClipPlane = main.nearClipPlane;
                    cam.farClipPlane = main.farClipPlane;
                    cam.clearFlags = main.clearFlags;
                    cam.backgroundColor = main.backgroundColor;
                    cam.cullingMask = main.cullingMask;
                }
                cam.enabled = false;

                rt = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32);
                rt.Create();
                cam.targetTexture = rt;
                tex = new Texture2D(Width, Height, TextureFormat.RGBA32, false);

                Place(cam, keys, first / (float)(frames - 1));
                for (int i = 0; i < Warmup; i++) cam.Render();

                var watch = System.Diagnostics.Stopwatch.StartNew();
                for (int f = first; f < end; f++)
                {
                    Place(cam, keys, f / (float)(frames - 1));
                    // Two renders: the first settles anything the pipeline defers a
                    // frame (TAA-style history, atmosphere uniforms) after a big camera
                    // jump, which otherwise ghosts the first frames of each segment.
                    cam.Render();
                    cam.Render();

                    RenderTexture.active = rt;
                    tex.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
                    tex.Apply();
                    RenderTexture.active = prevActive;
                    File.WriteAllBytes(
                        Path.Combine(abs, "frame_" + f.ToString("D4") + ".png"),
                        tex.EncodeToPNG());

                }
                watch.Stop();
                int rendered = Mathf.Max(1, end - first);
                Debug.Log(string.Format(
                    "[Flythrough] frames {0}-{1} of {2} to {3} in {4:F1} s ({5:F0} ms/frame)",
                    first, end - 1, frames, outDir, watch.Elapsed.TotalSeconds,
                    watch.Elapsed.TotalMilliseconds / rendered));
            }
            finally
            {
                RenderTexture.active = prevActive;
                if (go != null) UnityEngine.Object.DestroyImmediate(go);
                if (rt != null) { rt.Release(); UnityEngine.Object.DestroyImmediate(rt); }
                if (tex != null) UnityEngine.Object.DestroyImmediate(tex);
            }
        }

        static void Place(Camera cam, List<Key> keys, float t)
        {
            cam.transform.position = Spline(keys, t, position: true);
            Vector3 look = Spline(keys, t, position: false);
            cam.transform.rotation = Quaternion.LookRotation(
                (look - cam.transform.position).normalized, Vector3.up);
        }

        /// <summary>
        /// Catmull-Rom through the keys. A linear lerp would visibly corner at every
        /// station; the spline is what makes it read as a camera move rather than a
        /// slideshow.
        /// </summary>
        static Vector3 Spline(List<Key> keys, float t, bool position)
        {
            int last = keys.Count - 1;
            float f = Mathf.Clamp01(t) * last;
            int i = Mathf.Min(Mathf.FloorToInt(f), last - 1);
            float u = f - i;

            Vector3 P(int index)
            {
                index = Mathf.Clamp(index, 0, last);
                return position ? keys[index].position : keys[index].lookAt;
            }
            Vector3 p0 = P(i - 1), p1 = P(i), p2 = P(i + 1), p3 = P(i + 2);
            return 0.5f * ((2f * p1) + (-p0 + p2) * u +
                           (2f * p0 - 5f * p1 + 4f * p2 - p3) * u * u +
                           (-p0 + 3f * p1 - 3f * p2 + p3) * u * u * u);
        }
    }
}
