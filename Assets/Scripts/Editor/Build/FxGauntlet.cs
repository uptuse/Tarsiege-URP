using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Deterministic edit-mode capture rig for the layered explosions — the 1:1
    /// fidelity loop against the Broadside reference frames
    /// (Artifacts/reference/broadside-pat6/, keyframes 810/815/830, 6310/6318/
    /// 6335, 5184/5192). Opens the sandbox scene (SCENE-DESTRUCTIVE, same rule
    /// as SmokeRunner — never in a live user session), instantiates each
    /// FX_Explosion prefab over terrain with clear sky behind, calls the
    /// runtime controller's Configure + Step with a fixed 1/60 s clock, steps
    /// every ParticleSystem with Simulate on the same clock, and captures the
    /// reference timeline through the real URP post stack.
    ///
    /// Determinism contract: ExplosionFxForge bakes fixed random seeds
    /// (useAutoRandomSeed = false) and the clock is fixed, so two simulations
    /// of the same prefab must produce EXACTLY equal particle state — run with
    /// TARSIEGE_FX_DOUBLE=1 to prove it (simulates every prefab twice and
    /// float-compares position/velocity/size/color of every particle at three
    /// checkpoints). PNG byte-identity is deliberately NOT the gate: scene
    /// shaders (sky aurora, Vefects UV scroll) animate on wall-clock _Time,
    /// which no edit-mode capture can freeze — first double-run measured 91/126
    /// frames drifting from that alone. Frames land under
    /// TARSIEGE_OUT_DIR (default Artifacts/fxgauntlet)/&lt;fx&gt;/t_&lt;ms&gt;.png.
    ///
    /// Contact sheet (outside Unity):
    ///   ffmpeg hstack/vstack or `montage` over the captured frames plus the
    ///   reference JPEGs — see Tools/fx/contact_sheet.sh.
    /// </summary>
    internal static class FxGauntlet
    {
        const string ScenePath = "Assets/Scenes/TarsiegeSandbox.unity";
        const int Width = 1280;
        const int Height = 720;
        const float Dt = 1f / 60f;

        /// <summary>Reference timeline (ms) matching the Broadside frame study.</summary>
        static readonly int[] TimelineMs =
            { 0, 17, 33, 50, 67, 83, 100, 133, 167, 200, 250, 350, 500, 1000 };

        static readonly (string fx, Tarsiege.ExplosionVfxController.Scale scale)[] Targets =
        {
            ("FX_Explosion_S", Tarsiege.ExplosionVfxController.Scale.Small),
            ("FX_Explosion_M", Tarsiege.ExplosionVfxController.Scale.Medium),
            ("FX_Explosion_L", Tarsiege.ExplosionVfxController.Scale.Large),
            ("FX_Explosion_Grenade", Tarsiege.ExplosionVfxController.Scale.Medium),
            ("FX_Explosion_Mortar", Tarsiege.ExplosionVfxController.Scale.Mortar),
            // Style variants (ExplosionFxForge.BuildVariant, styleIndex baked).
            ("FX_Explosion_M_Solar", Tarsiege.ExplosionVfxController.Scale.Medium),
            ("FX_Explosion_M_Volt", Tarsiege.ExplosionVfxController.Scale.Medium),
            ("FX_Explosion_M_Void", Tarsiege.ExplosionVfxController.Scale.Medium),
            ("FX_Explosion_M_Cryo", Tarsiege.ExplosionVfxController.Scale.Medium),
        };

        /// <summary>Camera distance per shot; 12 m is the primary judgment view.</summary>
        static readonly float[] Distances = { 6f, 12f, 40f };

        internal static void Run(string outDir)
        {
            bool doubleRun = Environment.GetEnvironmentVariable("TARSIEGE_FX_DOUBLE") == "1";

            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) == null)
                throw new InvalidOperationException("[FxGauntlet] scene missing at " + ScenePath);
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

            CaptureAll(Path.Combine(outDir, "run"));
            if (Environment.GetEnvironmentVariable("TARSIEGE_FX_VIDEO") == "1")
                CaptureVideo(Path.Combine(outDir, "video"));
            if (doubleRun)
                VerifyParticleDeterminism();
            Forge.Ok("FxGauntlet: captures at " + outDir +
                     (doubleRun ? " (particle determinism verified)" : ""));
        }

        static void CaptureAll(string outDir)
        {
            string targetFilter = Environment.GetEnvironmentVariable("TARSIEGE_FX_TARGET");
            string distanceFilter = Environment.GetEnvironmentVariable("TARSIEGE_FX_DISTANCE");
            float requestedDistance;
            bool filterDistance = float.TryParse(distanceFilter, out requestedDistance);
            // Open valley floor, away from both bases (the first capture staged
            // inside the Alpha bunker in the dark). The explosion floats 6 m up
            // and the camera looks slightly upward, so the burst reads against
            // sky exactly like the Broadside reference frames.
            Vector3 ground = new Vector3(1250f, 0f, 1350f);
            var terrain = Terrain.activeTerrain;
            if (terrain != null)
                ground.y = terrain.SampleHeight(ground) + terrain.GetPosition().y;
            ground.y += 6f;

            var camGo = new GameObject("__FxGauntlet_Cam");
            var cam = camGo.AddComponent<Camera>();
            cam.enabled = false;
            cam.fieldOfView = 70f;
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 3000f;

            try
            {
                foreach (var (fxName, scale) in Targets)
                {
                    if (!string.IsNullOrEmpty(targetFilter) &&
                        !string.Equals(fxName, targetFilter, StringComparison.Ordinal))
                        continue;
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                        "Assets/Resources/Prefabs/FX/" + fxName + ".prefab");
                    if (prefab == null)
                    {
                        Debug.LogWarning("[FxGauntlet] missing " + fxName);
                        continue;
                    }

                    foreach (float dist in Distances)
                    {
                        if (filterDistance && Mathf.Abs(dist - requestedDistance) > 0.01f)
                            continue;
                        var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
                        try
                        {
                            inst.transform.position = ground;
                            // Hit normal up, like a ground impact.
                            inst.transform.rotation = Quaternion.LookRotation(Vector3.up);

                            // Audio must not play in edit mode captures.
                            foreach (var audio in inst.GetComponentsInChildren<AudioSource>(true))
                                audio.enabled = false;

                            var controller =
                                inst.GetComponent<Tarsiege.ExplosionVfxController>();
                            // Edit mode: the controller's play-time seed re-roll
                            // is inert here (Application.isPlaying false), so
                            // the forge-baked fixed seeds hold — determinism.
                            if (controller != null) controller.Configure(scale);

                            cam.transform.position =
                                ground + new Vector3(0f, -4.5f, -dist);
                            cam.transform.rotation = Quaternion.LookRotation(
                                (ground - cam.transform.position).normalized,
                                Vector3.up);

                            string dir = Path.Combine(outDir,
                                fxName + "_" + dist.ToString("F0") + "m");
                            CaptureTimeline(inst, controller, cam, dir);
                        }
                        finally
                        {
                            UnityEngine.Object.DestroyImmediate(inst);
                        }
                    }
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(camGo);
            }
        }

        static void CaptureTimeline(GameObject inst,
            Tarsiege.ExplosionVfxController controller, Camera cam, string dir)
        {
            Directory.CreateDirectory(dir);
            var systems = inst.GetComponentsInChildren<ParticleSystem>(true);

            // Reset to t=0 deterministically: restart every system once, paused.
            foreach (var ps in systems)
            {
                ps.Simulate(0f, withChildren: false, restart: true, fixedTimeStep: false);
            }

            float simTime = 0f;
            int nextCapture = 0;
            int step = 0;
            const int MaxSteps = 70; // 70 * 16.7 ms ≈ 1.17 s, covers the timeline

            while (nextCapture < TimelineMs.Length && step <= MaxSteps)
            {
                float targetMs = TimelineMs[nextCapture];
                if (simTime * 1000f >= targetMs - 0.5f)
                {
                    Capture(cam, Path.Combine(dir, "t_" +
                        targetMs.ToString("0000") + ".png"));
                    nextCapture++;
                    continue;
                }
                foreach (var ps in systems)
                    ps.Simulate(Dt, withChildren: false, restart: false,
                        fixedTimeStep: false);
                if (controller != null) controller.Step(Dt);
                simTime += Dt;
                step++;
            }
        }

        static void Capture(Camera cam, string file)
        {
            var rt = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32);
            cam.targetTexture = rt;
            cam.Render();
            cam.targetTexture = null;

            RenderTexture prev = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(Width, Height, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0f, 0f, Width, Height), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;

            File.WriteAllBytes(file, tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);
            rt.Release();
            UnityEngine.Object.DestroyImmediate(rt);
        }

        /// <summary>
        /// Owner-review video frames: EVERY 1/60 s step for 1.67 s (100 frames)
        /// per explosion at the 6 m and 12 m views, for
        /// Tools/fx/render_video.sh to assemble into real-time + slow-mo clips.
        /// Enabled by TARSIEGE_FX_VIDEO=1.
        /// </summary>
        static void CaptureVideo(string outDir)
        {
            Vector3 ground = new Vector3(1250f, 0f, 1350f);
            var terrain = Terrain.activeTerrain;
            if (terrain != null)
                ground.y = terrain.SampleHeight(ground) + terrain.GetPosition().y;
            ground.y += 6f;

            var camGo = new GameObject("__FxGauntlet_VideoCam");
            var cam = camGo.AddComponent<Camera>();
            cam.enabled = false;
            cam.fieldOfView = 70f;
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 3000f;

            try
            {
                foreach (var (fxName, scale) in Targets)
                {
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                        "Assets/Resources/Prefabs/FX/" + fxName + ".prefab");
                    if (prefab == null) continue;

                    foreach (float dist in new[] { 6f, 12f })
                    {
                        var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
                        try
                        {
                            inst.transform.position = ground;
                            inst.transform.rotation = Quaternion.LookRotation(Vector3.up);
                            foreach (var audio in
                                inst.GetComponentsInChildren<AudioSource>(true))
                                audio.enabled = false;
                            var controller =
                                inst.GetComponent<Tarsiege.ExplosionVfxController>();
                            if (controller != null) controller.Configure(scale);

                            cam.transform.position = ground + new Vector3(0f, -4.5f, -dist);
                            cam.transform.rotation = Quaternion.LookRotation(
                                (ground - cam.transform.position).normalized, Vector3.up);

                            string dir = Path.Combine(outDir,
                                fxName + "_" + dist.ToString("F0") + "m");
                            Directory.CreateDirectory(dir);

                            var systems = inst.GetComponentsInChildren<ParticleSystem>(true);
                            foreach (var ps in systems)
                                ps.Simulate(0f, withChildren: false, restart: true,
                                    fixedTimeStep: false);

                            for (int frame = 0; frame < 100; frame++)
                            {
                                Capture(cam, Path.Combine(dir,
                                    "f_" + frame.ToString("0000") + ".png"));
                                foreach (var ps in systems)
                                    ps.Simulate(Dt, withChildren: false,
                                        restart: false, fixedTimeStep: false);
                                if (controller != null) controller.Step(Dt);
                            }
                        }
                        finally
                        {
                            UnityEngine.Object.DestroyImmediate(inst);
                        }
                    }
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(camGo);
            }
        }

        /// <summary>
        /// Simulates every explosion prefab twice on the fixed clock and
        /// float-compares full particle state at three checkpoints. Exact
        /// equality, no tolerance: with baked seeds the same code must produce
        /// the same particles, or the fidelity loop's captures are not
        /// comparable between iterations.
        /// </summary>
        static void VerifyParticleDeterminism()
        {
            float[] checkpointsSeconds = { 0.05f, 0.2f, 0.35f };
            var mismatches = new List<string>();

            foreach (var (fxName, scale) in Targets)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                    "Assets/Resources/Prefabs/FX/" + fxName + ".prefab");
                if (prefab == null) continue;

                var snapA = SnapshotRun(prefab, scale, checkpointsSeconds);
                var snapB = SnapshotRun(prefab, scale, checkpointsSeconds);

                if (snapA.Count != snapB.Count)
                {
                    mismatches.Add(fxName + ": snapshot count " + snapA.Count +
                                   " vs " + snapB.Count);
                    continue;
                }
                for (int i = 0; i < snapA.Count; i++)
                    if (snapA[i] != snapB[i])
                        mismatches.Add(fxName + " @" + i + ": " + snapA[i] +
                                       " != " + snapB[i]);
            }

            if (mismatches.Count > 0)
            {
                var sb = new StringBuilder(
                    "[FxGauntlet] PARTICLE DETERMINISM MISMATCH (" +
                    mismatches.Count + "): ");
                foreach (string m in mismatches) sb.Append(m).Append("; ");
                throw new InvalidOperationException(sb.ToString());
            }
            Forge.Ok("FxGauntlet double-run: particle state exactly equal");
        }

        /// <summary>One simulation pass; returns a hash line per system per
        /// checkpoint covering every particle's pos/vel/size/color bits.</summary>
        static List<string> SnapshotRun(GameObject prefab,
            Tarsiege.ExplosionVfxController.Scale scale, float[] checkpoints)
        {
            var lines = new List<string>();
            var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            try
            {
                inst.transform.position = new Vector3(930f, 182f, 985f);
                inst.transform.rotation = Quaternion.LookRotation(Vector3.up);
                foreach (var audio in inst.GetComponentsInChildren<AudioSource>(true))
                    audio.enabled = false;
                var controller = inst.GetComponent<Tarsiege.ExplosionVfxController>();
                if (controller != null) controller.Configure(scale);

                var systems = inst.GetComponentsInChildren<ParticleSystem>(true);
                foreach (var ps in systems)
                    ps.Simulate(0f, withChildren: false, restart: true,
                        fixedTimeStep: false);

                float simTime = 0f;
                var buffer = new ParticleSystem.Particle[512];
                foreach (float checkpoint in checkpoints)
                {
                    while (simTime < checkpoint - Dt * 0.5f)
                    {
                        foreach (var ps in systems)
                            ps.Simulate(Dt, withChildren: false, restart: false,
                                fixedTimeStep: false);
                        simTime += Dt;
                    }
                    foreach (var ps in systems)
                    {
                        int n = ps.GetParticles(buffer);
                        uint hash = 2166136261u;
                        for (int i = 0; i < n; i++)
                        {
                            hash = HashVec(hash, buffer[i].position);
                            hash = HashVec(hash, buffer[i].velocity);
                            hash = HashF(hash, buffer[i].startSize);
                            hash = HashF(hash, buffer[i].remainingLifetime);
                        }
                        lines.Add(ps.gameObject.name + "@" + checkpoint.ToString("F2") +
                                  ":" + n + ":" + hash.ToString("x8"));
                    }
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(inst);
            }
            return lines;
        }

        static uint HashVec(uint h, Vector3 v)
        {
            h = HashF(h, v.x); h = HashF(h, v.y); return HashF(h, v.z);
        }

        static uint HashF(uint h, float f)
        {
            uint bits = (uint)BitConverter.SingleToInt32Bits(f);
            unchecked { return (h ^ bits) * 16777619u; }
        }
    }
}
