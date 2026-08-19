using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Deterministic benchmark screenshots (2560x1440 PNG) from the sandbox scene.
    /// TAA / clouds / volumetrics are temporal, so each shot warms up with 48
    /// camera.Render() calls before ReadPixels. Reads "-bookmark &lt;name&gt;" from the
    /// command line (default: all). The scene is never saved.
    ///
    /// v2: every bookmark pins a FIXED exposure EV (the scene profile is switching
    /// to Automatic 6.5-14.5, which would destabilize captures), and may drive the
    /// SkyDirector (TimeOfDay01 / StormWeight01 + ApplyImmediate, edit-mode-safe)
    /// for night/dusk/storm looks. Everything is captured by BookmarkState and
    /// restored after the shot. The warmup loop is stopwatched and logged per
    /// bookmark (ms/frame) — the grass draw-distance fallback decision reads this.
    ///
    /// v2 layout: framings prefer deriving from scene objects at capture time
    /// (interior anchors via TryInteriorFraming; frameObjectName lookups for the
    /// turret hero / door facade shots) and fall back to constants computed from
    /// SceneForge's Alpha base frame (AlphaLocal) — never raw v1 coordinates.
    /// </summary>
    internal static class ScreenshotTool
    {
        const string ScenePath = "Assets/Scenes/TarsiegeSandbox.unity";
        const string VolumeProfilePath = "Assets/Settings/TarsiegeVolumeProfile.asset";
        const int Warmup = 48;
        /// <summary>Frames in the GPU-synced timing loop. See <see cref="MeasureFrameMs"/>.</summary>
        const int TimedFrames = 16;
        const int CaptureWidth = 2560;
        const int CaptureHeight = 1440;

        enum PovMode { None, FirstPerson, ThirdPerson }

        /// <summary>
        /// One body in a POV bookmark's cast. Member 0 is the SUBJECT: the camera is
        /// framed on it and every other member is placed relative to it. A bookmark
        /// that names no cast is implicitly a cast of one built from its own pov*
        /// fields, which is what weapon_pov and thirdperson have always been.
        /// </summary>
        class CastMember
        {
            /// <summary>ArmorDefinition name; null keeps the prefab's authored tier.</summary>
            public string armor;
            /// <summary>TP clip base name. Null = "Stand--Idle".</summary>
            public string clip;
            /// <summary>Pod deployment posture; null leaves the authored stow.</summary>
            public JetpackPosture? posture;
            /// <summary>Develop the exhaust plume and drive the nozzles hot.</summary>
            public bool jets;
            /// <summary>Placement relative to the subject, in the shared yaw frame
            /// (right, up, forward). The subject itself sits at zero.</summary>
            public Vector3 offset;
            /// <summary>Body euler (pitch, yaw, roll) on top of the shared yaw. The yaw
            /// term is how a supporting body turns to face the subject.</summary>
            public Vector3 tilt;
        }

        class Bookmark
        {
            public Vector2 pos;        // world XZ
            public Vector2 lookAt;     // world XZ
            public float heightOffset; // above terrain
            public float lookHeight = 10f; // look-at height above terrain

            // --- v2 state ---
            public float fixedEV = 13.0f;      // pinned Fixed exposure for this shot
            /// <summary>Vertical FOV. 60 is the gameplay lens and the default every
            /// pre-hero bookmark was framed against; a hero still wants a longer one
            /// (45-55) because it compresses the ridge planes into layers.</summary>
            public float fov = 60f;
            /// <summary>
            /// Pinned <c>ArtDirectionProfile.clearMeanFreePath</c> — metres of clear air
            /// before the fog reaches 1/e. NaN leaves the forged value (650 m) alone.
            ///
            /// This is the single strongest lever on how a landscape reads. At 650 m the
            /// down-valley bookmarks lose the whole midground to white: SiteA to SiteB is
            /// ~2.9 km, i.e. 4.5 mean free paths, so the far ridge arrives at ~1% contrast.
            /// Raising it thins the haze without removing it, which keeps the aerial
            /// perspective that separates the ridge planes. The gameplay value is a
            /// READABILITY decision (silhouettes at range) and is not touched — this is
            /// captured and restored per bookmark exactly like exposure.
            /// </summary>
            public float meanFreePathM = float.NaN;
            public float timeOfDay01 = float.NaN;   // SkyDirector clock (0=midnight, 0.5=noon)
            public float stormWeight01 = float.NaN; // SkyDirector storm blend
            public Vector3? sunEuler;          // legacy manual sun override (dusk)
            public float sunTempK = -1f;
            /// <summary>
            /// Fade day01 through twilight for THIS CAPTURE ONLY, restoring SkyDirector's
            /// setting afterwards. The shipped default is a hard cut at the horizon by reviewer
            /// ruling (the long dim in-between hurt readability in play); that ruling is about
            /// gameplay and stays. A twilight bookmark has to opt out or day01 steps to 1 the
            /// instant the sun clears the horizon and the frame renders a noon sky over unlit
            /// ground, which is what made `dusk` useless for judging.
            /// </summary>
            public bool smoothTerminator;
            public bool interiorAnchors;       // reframe from architecture anchors if present
            public PovMode pov = PovMode.None; // temporary Player instance framing

            // --- hero POV extras (hero_heavy_jet). Every one is inert at its default,
            // so the existing weapon_pov / thirdperson bookmarks are untouched.
            /// <summary>Metres to lift the SUBJECT above the terrain — an airborne cast.
            /// The camera and every other member derive from the lifted origin.</summary>
            public float povAirHeight;
            /// <summary>Chase-camera offset in the subject's yaw frame. Null = the
            /// default over-the-shoulder rig used by `thirdperson`.</summary>
            public Vector3? povCamOffset;
            /// <summary>Look-target offset in the subject's yaw frame. Null = the
            /// default. Bias this away from the body to push the subject off-centre.</summary>
            public Vector3? povLookOffset;
            /// <summary>The bodies to spawn, subject first. Null = a single undressed
            /// member, which is what weapon_pov and thirdperson have always been.</summary>
            public CastMember[] povCast;

            public string scenario = "clear_day";
            public VisualQualityTier qualityTier = VisualQualityTier.High;

            // Reframe pos/lookAt from a named scene object at capture time (the
            // authored layout is base-local, so scene objects are the truth):
            // lookAt snaps to the object's XZ, pos to lookAt + frameCamOffset.
            // The dictionary pos/lookAt stay as computed fallbacks.
            public string frameObjectName;
            public Vector2 frameCamOffset;
        }

        // ---- v2 Alpha base frame. Mirrors SceneForge.Frame(SiteA, SiteB): the
        // whole base layout (BunkerHall 96x64, turrets at base-local (+-62,-55),
        // vehicle pad (58,-16), wall ring r95, door facing -fwd) is authored in
        // this frame, so bookmark fallbacks derive from it instead of raw world
        // coordinates. yaw = atan2(d.x, d.y) ~ 47.6 deg; sun sits at azimuth 210.
        /// <summary>
        /// Per-frame cost at this bookmark, WITH a GPU sync, in milliseconds.
        ///
        /// <b>Why the sync.</b> The previous version of this timed a bare <c>cam.Render()</c> loop
        /// and reported 0.8-2.5 ms/frame at 2560x1440. That number was CPU submit time: Render
        /// queues work and returns without waiting, so the measurement was blind to everything on
        /// the GPU. Proven by a discriminating A/B — disabling parallax entirely (keyword off,
        /// fade 0, steps 2), which removes up to 4x32 = 128 mask fetches per pixel across the
        /// largest surface in frame, moved nothing: vista 2.0 -> 1.8, base_closeup 2.2 -> 2.4,
        /// primary_route 1.5 -> 1.6. Some went UP. That is noise, not a measurement.
        ///
        /// A 1x1 ReadPixels off the target forces the pipeline to drain, so each iteration
        /// includes the GPU work it submitted. The absolute number is still not the in-game HUD
        /// figure docs/TERRAIN_SURFACE.md asks for — no gameplay, no UI, a fixed camera — but it
        /// is a REPEATABLE RELATIVE instrument, which is what "did this phase cost us?" needs.
        /// Anything reported from it must say which it is.
        /// </summary>
        static double MeasureFrameMs(Camera cam, RenderTexture rt)
        {
            var probe = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            RenderTexture prev = RenderTexture.active;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                for (int i = 0; i < TimedFrames; i++)
                {
                    cam.Render();
                    RenderTexture.active = rt;
                    probe.ReadPixels(new Rect(0, 0, 1, 1), 0, 0);
                    probe.Apply();          // blocks until the GPU has actually produced the frame
                }
            }
            finally
            {
                watch.Stop();
                RenderTexture.active = prev;
                UnityEngine.Object.DestroyImmediate(probe);
            }
            return watch.Elapsed.TotalMilliseconds / TimedFrames;
        }

        static readonly Vector2 SiteA = new Vector2(900f, 1000f);
        static readonly Vector2 SiteB = new Vector2(3200f, 3100f);
        static readonly Vector2 AlphaFwd = (SiteB - SiteA).normalized;
        static readonly Vector2 AlphaRight = new Vector2(AlphaFwd.y, -AlphaFwd.x);

        /// <summary>Base-local (right, fwd) offsets to world XZ (SceneForge.BaseFrame.At).</summary>
        static Vector2 AlphaLocal(float rightOffset, float fwdOffset)
            => SiteA + AlphaRight * rightOffset + AlphaFwd * fwdOffset;

        // Camera XZ offsets for object-derived framings.
        // Door facade: 48 m straight out on the -fwd (door / sun) side.
        static readonly Vector2 DoorCamOffset = AlphaFwd * -48f;
        // Turret hero: 9 m out at world azimuth 190 — a three-quarter front angle
        // on the turret's 227.6 facing, with the sun (az 210) 20 deg off-axis
        // behind the camera for modeled, sun-lit hull.
        static readonly Vector2 TurretCamOffset =
            9f * new Vector2(Mathf.Sin(190f * Mathf.Deg2Rad), Mathf.Cos(190f * Mathf.Deg2Rad));

        static readonly Dictionary<string, Bookmark> Bookmarks = new Dictionary<string, Bookmark>
        {
            // Four cardinal skyline checks from the literal map centre. These are intentionally
            // low, gameplay-like frames: backdrop work must read as a continuous silhouette
            // from where most traversal happens, not only from hand-picked scenic overlooks.
            ["center_north"] = new Bookmark { pos = new Vector2(2048f, 2048f), lookAt = new Vector2(2048f, 4050f), heightOffset = 24f, lookHeight = 220f, fov = 70f },
            ["center_east"]  = new Bookmark { pos = new Vector2(2048f, 2048f), lookAt = new Vector2(4050f, 2048f), heightOffset = 24f, lookHeight = 220f, fov = 70f },
            ["center_south"] = new Bookmark { pos = new Vector2(2048f, 2048f), lookAt = new Vector2(2048f, 46f),   heightOffset = 24f, lookHeight = 220f, fov = 70f },
            ["center_west"]  = new Bookmark { pos = new Vector2(2048f, 2048f), lookAt = new Vector2(46f, 2048f),   heightOffset = 24f, lookHeight = 220f, fov = 70f },
            // Alpha plateau rim looking down the valley toward Beta.
            ["vista"] = new Bookmark { pos = new Vector2(900f, 1250f), lookAt = new Vector2(3200f, 3100f), heightOffset = 25f },
            // BunkerHall facade + vehicle door + forcefield from 48 m out on the
            // door side (door faces -fwd, azimuth ~228; the sun at azimuth 210 is
            // ~18 deg behind the camera axis, so the facade is front-lit).
            // Reframed from Anchor_DoorMain when the v2 building exists.
            ["base_closeup"] = new Bookmark
            {
                pos = AlphaLocal(0f, -80f), lookAt = AlphaLocal(0f, -32f),
                heightOffset = 5f, lookHeight = 5.5f,
                frameObjectName = "Anchor_DoorMain", frameCamOffset = DoorCamOffset,
            },
            // Alpha AA turret (v2 base-local (-62,-55)): camera 9 m out at a
            // sun-side three-quarter front angle, slightly low looking up at the
            // head, valley rim + sky behind. Reframed from the turret instance.
            ["turret_hero"] = new Bookmark
            {
                pos = AlphaLocal(-62f, -55f) + TurretCamOffset,
                lookAt = AlphaLocal(-62f, -55f),
                heightOffset = 1.2f, lookHeight = 2.4f,
                frameObjectName = "Alpha AA Turret", frameCamOffset = TurretCamOffset,
            },
            // Alpha generator close-up: the turret_hero of the generator hall. 6 m out on
            // the door side at eye height, EV pinned a stop and a half brighter than
            // interior_hall — that bookmark frames the whole room and leaves the machine
            // itself a silhouette, which is no use for judging imported art.
            ["generator_hero"] = new Bookmark
            {
                pos = AlphaLocal(0f, 16f), lookAt = AlphaLocal(0f, 10f),
                heightOffset = 1.7f, lookHeight = 1.4f, fixedEV = 4.0f,
                frameObjectName = "Alpha Generator", frameCamOffset = AlphaFwd * -6f,
            },
            // Alpha base from ~75 m out on the sun side, 22 m up, vista behind
            // (high + far enough that near-wall trims/shadows stay out of frame).
            ["base_wide"] = new Bookmark { pos = new Vector2(852f, 941f), lookAt = new Vector2(900f, 1000f), heightOffset = 22f, lookHeight = 4f },
            // timeOfDay01 0.786 puts SkyDirector's curve at +7 deg elevation on the descending
            // side, matching the authored sunEuler pitch; the euler then supplies the azimuth.
            // Without the clock the sky/ambient stayed at full daylight and this bookmark
            // rendered byte-identical to 'vista'.
            ["dusk"] = new Bookmark { pos = new Vector2(900f, 1250f), lookAt = new Vector2(3200f, 3100f), heightOffset = 25f, timeOfDay01 = 0.786f, sunEuler = new Vector3(7f, 315f, 0f), sunTempK = 4200f, fixedEV = 11f, smoothTerminator = true },

            // --- v2 bookmarks ---
            // Generator hall interior: ~11.5 m behind the GenL/GenR pair (rear-wall
            // side, building-local z ~29.5), looking across BOTH generators toward
            // the corridor door with a slight down-angle. Reframed from the
            // ArchitectureForge anchors when the building exists.
            ["interior_hall"] = new Bookmark
            {
                pos = AlphaLocal(0f, 29.5f), lookAt = AlphaLocal(0f, 10f),
                // URP has no HDRP-style exposure adaptation. The runtime applies a
                // three-quarter-stop interior lift; this EV pin reproduces that same result in
                // the edit-mode deterministic capture.
                heightOffset = 2.1f, lookHeight = 1.3f, fixedEV = 5.5f, interiorAnchors = true,
            },
            // Midnight vista: moon, stars, aurora, emissive trims. lookHeight 1500
            // pitches ~30 deg up into the aurora band (ribbons sit at 40-70 deg
            // elevation north) — at the old horizon framing the entire display sat
            // above the frame and this bookmark never showed it.
            ["night_sky"] = new Bookmark { pos = new Vector2(900f, 1250f), lookAt = new Vector2(500f, 3500f), heightOffset = 25f, lookHeight = 1500f, timeOfDay01 = 0f, fixedEV = 4.5f },
            // Civil dusk down-valley: the ringed planet sits at azimuth 48, dead
            // center of the vista framing toward Beta.
            ["planet_vista"] = new Bookmark { pos = new Vector2(900f, 1250f), lookAt = new Vector2(3200f, 3100f), heightOffset = 25f, timeOfDay01 = 0.80f, fixedEV = 10f },
            ["storm"] = new Bookmark { pos = new Vector2(852f, 941f), lookAt = new Vector2(900f, 1000f), heightOffset = 22f, lookHeight = 4f, stormWeight01 = 1f, fixedEV = 10.8f, scenario = "storm" },
            ["landmark"] = new Bookmark
            {
                pos = AlphaLocal(-90f, 105f), lookAt = AlphaLocal(-28f, 18f),
                heightOffset = 8f, lookHeight = 22f,
                // KNOWN, DELIBERATELY NOT FIXED: this lookup always fails. SceneForge's Group()
                // leaves the landmark's own transform at the world origin while its masts sit at
                // the base, so FindNear measures 1345 m from SiteA against a 300 m limit and the
                // capture falls back to pos/lookAt below. The same bug exists in the HDRP project,
                // so both this shot and the HDRP_Reference plate frame the identical fallback —
                // fixing it here alone would reframe URP and invalidate the comparison. Fix it in
                // both projects and re-shoot the reference plate together, or not at all.
                frameObjectName = "Alpha Communications Spire",
                frameCamOffset = AlphaRight * -80f + AlphaFwd * 80f,
            },
            ["primary_route"] = new Bookmark
            {
                pos = AlphaLocal(0f, 150f), lookAt = AlphaLocal(0f, 520f),
                heightOffset = 5f, lookHeight = 14f,
            },
            // 1P viewmodel read against a real scene: player on the Alpha gate
            // track (base-local (12,70)) aiming down-valley toward Beta — gate
            // barriers + wall ring in midground, valley haze + sky beyond, sun
            // (az 210) almost directly behind the camera (look az ~48).
            ["weapon_pov"] = new Bookmark
            {
                pos = AlphaLocal(12f, 70f), lookAt = new Vector2(3200f, 3100f),
                heightOffset = 1.7f, lookHeight = 10f, pov = PovMode.FirstPerson,
            },
            // Chase-cam 3P body in open sunlight outside the hall's door (sun)
            // side — base-local (20,-60), clear of the building's NE-cast shadow —
            // with the bunker facade ~35 m ahead in midground. The chase offset
            // keeps the body ~4.6 m from the lens, back-lit side toward camera.
            ["thirdperson"] = new Bookmark
            {
                pos = AlphaLocal(20f, -60f), lookAt = AlphaLocal(0f, -32f),
                heightOffset = 0f, lookHeight = 6f, pov = PovMode.ThirdPerson,
            },
            // Hero shot: heavy armor under jet, 26 m over the Alpha plateau rim, with
            // the whole Beta valley behind it. Shares `dusk`'s vantage and sun setup —
            // the only lighting in the set that models the ridge instead of flattening
            // it — so this frame is directly comparable to a known-good capture.
            //
            // Framing: the camera sits 9 m back and 2.6 m to the body's RIGHT while the
            // look target is biased left and high, which lands the flyer ~10% left of
            // centre and ~48% of the way down the frame. Subject in the lower-left
            // third, valley throat filling the rest. The sun (az 315) is then ~93 deg
            // camera-left, i.e. square onto the flyer's visible side rather than behind
            // it — lit subject against the hazed valley, not a silhouette.
            ["hero_heavy_jet"] = new Bookmark
            {
                pos = new Vector2(900f, 1250f), lookAt = new Vector2(3200f, 3100f),
                heightOffset = 25f, pov = PovMode.ThirdPerson,
                timeOfDay01 = 0.786f, sunEuler = new Vector3(7f, 315f, 0f),
                sunTempK = 4200f, fixedEV = 11f, smoothTerminator = true,
                povAirHeight = 26f,
                povCamOffset = new Vector3(2.6f, 2.2f, -9.0f),
                povLookOffset = new Vector3(-2.0f, 2.6f, 16.0f),
                // Heavy closing on a light and a medium. Depth does the storytelling:
                // the subject is 9 m from the lens and the other two sit 28-33 m out,
                // so all three read at once without overlapping, and the size falloff
                // between them is what sells the valley's scale.
                //
                // Each supporting body's yaw is the bearing back to the subject
                // (atan2 of its own offset, negated), so both are turned into the
                // fight rather than flying alongside it. Nose-down pitch plus opposed
                // bank gives a still the direction of travel it otherwise cannot show.
                povCast = new[]
                {
                    // Subject: lower-left foreground, banked left.
                    new CastMember
                    {
                        armor = "Heavy", clip = "Jump--InAir",
                        posture = JetpackPosture.Thrust, jets = true,
                        offset = Vector3.zero,
                        tilt = new Vector3(12f, 0f, -8f),
                    },
                    // Light: high and right, hard bank, bearing -162 deg back onto the heavy.
                    new CastMember
                    {
                        armor = "Light", clip = "Jump--InAir",
                        posture = JetpackPosture.Thrust, jets = true,
                        offset = new Vector3(9f, 8f, 28f),
                        tilt = new Vector3(8f, -162f, 26f),
                    },
                    // Medium: centre-left, deepest, bearing 159 deg back onto the heavy.
                    new CastMember
                    {
                        armor = "Medium", clip = "Jump--InAir",
                        posture = JetpackPosture.Thrust, jets = true,
                        offset = new Vector3(-13f, 6f, 33f),
                        tilt = new Vector3(5f, 159f, -18f),
                    },
                },
            },
        };

        internal static void Run()
        {
            string filter = ReadArg("-bookmark");

            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

            // APV streams a couple of cells per rendered frame by default. A capture run
            // renders only a handful of warmup frames per bookmark, so whether the base's
            // probe cells are resident by a given capture is a race — measured as bimodal
            // interior_hall results (1.13 loaded vs 0.28 not). Load everything up front.
            UnityEngine.Rendering.ProbeReferenceVolume.instance.loadMaxCellsPerFrame = true;

            Terrain terrain = Terrain.activeTerrain;
            if (terrain == null)
                throw new InvalidOperationException("No active Terrain in " + ScenePath);

            string outDir = Path.Combine(Forge.ProjectRoot, "Screenshots");
            Directory.CreateDirectory(outDir);

            foreach (var kv in Bookmarks)
            {
                if (filter != null && !string.Equals(filter, kv.Key, StringComparison.OrdinalIgnoreCase))
                    continue;
                Capture(kv.Key, kv.Value, terrain, outDir);
            }
        }

        static string ReadArg(string flag)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase))
                    return args[i + 1];
            return null;
        }

        static Vector3 OnTerrain(Terrain t, Vector2 xz, float offset)
        {
            var probe = new Vector3(xz.x, 0f, xz.y);
            float y = t.SampleHeight(probe) + t.transform.position.y + offset;
            return new Vector3(xz.x, y, xz.y);
        }

        static void Capture(string name, Bookmark bm, Terrain terrain, string outDir)
        {
            var quality = Resources.Load<VisualQualityProfile>(
                "Data/Presentation/VisualQuality_" + bm.qualityTier);
            if (quality != null) quality.Apply();
            BookmarkState state = BookmarkState.Apply(bm);
            GameObject go = null;
            List<GameObject> povCast = null;
            RenderTexture rt = null;
            Texture2D tex = null;
            try
            {
                go = new GameObject("TarsiegeScreenshotCam");
                var cam = go.AddComponent<Camera>();
                cam.fieldOfView = bm.fov;
                cam.nearClipPlane = 0.1f;
                cam.farClipPlane = 8000f;

                var hd = go.AddComponent<UniversalAdditionalCameraData>();
                try
                {
                    hd.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
                    hd.antialiasingQuality = AntialiasingQuality.High;
                    hd.renderPostProcessing = true;
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[Forge] Could not enable AA on screenshot camera: " + e.Message);
                }

                Vector2 posXz = bm.pos, lookXz = bm.lookAt;
                if (!string.IsNullOrEmpty(bm.frameObjectName))
                {
                    Transform frameTarget = FindNear(bm.frameObjectName, SiteA, 300f);
                    if (frameTarget != null)
                    {
                        lookXz = new Vector2(frameTarget.position.x, frameTarget.position.z);
                        posXz = lookXz + bm.frameCamOffset;
                    }
                    else
                        Debug.LogWarning("[Forge] bookmark '" + name + "': frame object '" +
                                         bm.frameObjectName +
                                         "' not found; using fallback coordinates.");
                }

                Vector3 camPos = OnTerrain(terrain, posXz, bm.heightOffset);
                Vector3 camLook = OnTerrain(terrain, lookXz, bm.lookHeight);

                if (bm.interiorAnchors && TryInteriorFraming(out Vector3 aPos, out Vector3 aLook))
                {
                    camPos = aPos;
                    camLook = aLook;
                }

                povCast = bm.pov != PovMode.None
                    ? SpawnPovCast(bm, terrain, ref camPos, ref camLook)
                    : new List<GameObject>();

                go.transform.position = camPos;
                go.transform.LookAt(camLook);

                // BookmarkState.Apply ran before this camera existed, so SkyDirector evaluated
                // ambient from Camera.main's position. Anything position-dependent — above all the
                // interior ambient zones — was therefore measured at the wrong place. Re-apply now
                // that the capture camera is where it will actually shoot from.
                state.ReapplySky();

                rt = new RenderTexture(CaptureWidth, CaptureHeight, 24, RenderTextureFormat.ARGB32);
                rt.Create();
                cam.targetTexture = rt;

                // One render before re-applying: URP instantiates renderer features lazily, on the
                // first render through a pipeline asset. Until that happens there is no atmosphere
                // feature for SkyDirector to drive, so the first bookmark of a run captured with
                // every fog and contact-shadow uniform still at zero — silently unfogged, while
                // every later bookmark was correct.
                cam.Render();
                state.ReapplySky();

                for (int i = 0; i < Warmup; i++)
                    cam.Render();

                double frameMs = MeasureFrameMs(cam, rt);
                Debug.Log("[Forge] bookmark '" + name + "': " + frameMs.ToString("F2") +
                          " ms/frame (GPU-synced, " + TimedFrames + " frames at " +
                          CaptureWidth + "x" + CaptureHeight + ")");

                RenderTexture prevActive = RenderTexture.active;
                RenderTexture.active = rt;
                tex = new Texture2D(CaptureWidth, CaptureHeight, TextureFormat.RGBA32, false);
                tex.ReadPixels(new Rect(0, 0, CaptureWidth, CaptureHeight), 0, 0);
                tex.Apply();
                RenderTexture.active = prevActive;

                string outPath = Path.Combine(outDir, name + ".png");
                File.WriteAllBytes(outPath, tex.EncodeToPNG());
                string csvPath = Path.Combine(outDir, "visual_regression.csv");
                if (!File.Exists(csvPath))
                    File.WriteAllText(csvPath,
                        // Column DELIBERATELY renamed from warmup_ms_per_frame: that series was
                        // CPU submit time and blind to GPU cost (a full parallax disable moved it
                        // by noise). Plotting the two together would compare unlike things.
                        "bookmark,scenario,quality,width,height,gpu_synced_ms_per_frame,fixed_ev,storm\n");
                File.AppendAllText(csvPath,
                    $"{name},{bm.scenario},{bm.qualityTier},{CaptureWidth},{CaptureHeight}," +
                    $"{frameMs:0.00},{bm.fixedEV:0.0}," +
                    $"{(float.IsNaN(bm.stormWeight01) ? 0f : bm.stormWeight01):0.00}\n");
                Forge.Ok(outPath);
            }
            finally
            {
                if (tex != null) UnityEngine.Object.DestroyImmediate(tex);
                if (rt != null)
                {
                    // A timed-out MCP screenshot request can enter cleanup while the temporary
                    // camera still owns this target. Detach both camera and active RT first;
                    // otherwise Unity logs one error per remaining bookmark and the sweep stalls.
                    if (go != null)
                    {
                        Camera cleanupCamera = go.GetComponent<Camera>();
                        if (cleanupCamera != null && cleanupCamera.targetTexture == rt)
                            cleanupCamera.targetTexture = null;
                    }
                    if (RenderTexture.active == rt)
                        RenderTexture.active = null;
                    rt.Release();
                    UnityEngine.Object.DestroyImmediate(rt);
                }
                if (go != null) UnityEngine.Object.DestroyImmediate(go);
                if (povCast != null)
                    for (int i = 0; i < povCast.Count; i++)
                        if (povCast[i] != null)
                            UnityEngine.Object.DestroyImmediate(povCast[i]);
                state?.Restore();
            }
        }

        // -------------------------------------------------------- interior framing

        /// <summary>
        /// Frame the interior shot from the ArchitectureForge anchors when the v2
        /// building is in the scene: camera INSIDE the generator hall, ~11.5 m
        /// behind the GenL/GenR pair on the rear-wall side (anchors sit at
        /// building-local z 18; the hall spans z 4..31.6), eye height 1.7 above
        /// the 0.4 floor the anchors sit on, looking across both generators
        /// toward the corridor door with a slight down-angle. Falls back to
        /// fixed coordinates.
        /// </summary>
        static bool TryInteriorFraming(out Vector3 camPos, out Vector3 camLook)
        {
            camPos = default;
            camLook = default;
            Transform door = FindNear("Anchor_DoorMain", SiteA, 300f);
            Transform genL = FindNear("Anchor_GenL", SiteA, 300f);
            Transform genR = FindNear("Anchor_GenR", SiteA, 300f);
            if (door == null || genL == null || genR == null) return false;

            Vector3 mid = (genL.position + genR.position) * 0.5f; // y = floor top
            Vector3 toCorridor = door.position - mid;
            toCorridor.y = 0f;
            if (toCorridor.sqrMagnitude < 1f) return false;
            toCorridor.Normalize();
            camPos = mid - toCorridor * 11.5f + Vector3.up * 1.7f;
            camLook = mid + toCorridor * 8f + Vector3.up * 0.9f;
            return true;
        }

        static Transform FindNear(string objectName, Vector2 nearXz, float maxDist)
        {
            foreach (var t in UnityEngine.Object.FindObjectsByType<Transform>(
                         FindObjectsInactive.Include))
            {
                if (t.name != objectName) continue;
                Vector2 xz = new Vector2(t.position.x, t.position.z);
                if (Vector2.Distance(xz, nearXz) <= maxDist) return t;
            }
            return null;
        }

        // ------------------------------------------------------------- player pov

        /// <summary>
        /// Bakes a rig into its idle pose for a still. Edit mode runs no Animator, so
        /// a freshly instantiated character stands in bind pose — arms out sideways,
        /// and for the 1P rig that means a T-pose wrapped around the camera. Both the
        /// FP and TP clip sets are humanoid, so the same sampling the Animation window
        /// uses gives us the real pose here; the sampled local TRS is read back and
        /// re-applied after leaving animation mode, because StopAnimationMode would
        /// otherwise restore the bind pose out from under the capture.
        ///
        /// Clips only: the animation.rigging layer (the foregrip IK that pulls the off
        /// hand onto the weapon) is NOT applied. RigBuilder.Evaluate re-runs the whole
        /// graph, and with no controller playing in edit mode that resets the pose we
        /// just sampled — so these stills show the left hand where the raw clip puts it,
        /// which in 1P is noticeably higher and further out than it sits in play mode.
        /// Non-fatal — a rig that will not sample simply keeps its bind pose.
        /// </summary>
        static bool PoseIdle(Transform rigRoot, string clipDir, string clipBaseName)
        {
            if (rigRoot == null) return false;

            // Pick the humanoid Animator by avatar, not by hierarchy order: the weapon
            // viewmodels parented under the sockets are model prefabs and carry their
            // own (generic, avatar-less) Animators.
            Animator animator = null;
            foreach (var a in rigRoot.GetComponentsInChildren<Animator>(true))
                if (a.avatar != null && a.avatar.isHuman) { animator = a; break; }
            if (animator == null)
            {
                Debug.LogWarning("[Forge] pov bookmark: no humanoid Animator under '" +
                                 rigRoot.name + "' — rig stays in bind pose.");
                return false;
            }

            AnimationClip clip = null;
            foreach (UnityEngine.Object o in
                     AssetDatabase.LoadAllAssetsAtPath(clipDir + clipBaseName + ".anim.fbx"))
                if (o is AnimationClip c && !c.name.StartsWith("__preview__")) { clip = c; break; }
            if (clip == null)
            {
                Debug.LogWarning("[Forge] pov bookmark: idle clip '" + clipBaseName +
                                 "' not found — rig stays in bind pose.");
                return false;
            }

            GameObject go = animator.gameObject;
            Transform[] bones = go.GetComponentsInChildren<Transform>(true);
            var pos = new Vector3[bones.Length];
            var rot = new Quaternion[bones.Length];
            var scale = new Vector3[bones.Length];

            try
            {
                AnimationMode.StartAnimationMode();
                AnimationMode.BeginSampling();
                AnimationMode.SampleAnimationClip(go, clip, 0f);
                AnimationMode.EndSampling();
                for (int i = 0; i < bones.Length; i++)
                {
                    pos[i] = bones[i].localPosition;
                    rot[i] = bones[i].localRotation;
                    scale[i] = bones[i].localScale;
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Forge] pov bookmark: could not sample '" + clipBaseName +
                                 "' (" + e.Message + ") — rig stays in bind pose.");
                return false;
            }
            finally
            {
                if (AnimationMode.InAnimationMode()) AnimationMode.StopAnimationMode();
            }

            for (int i = 0; i < bones.Length; i++)
            {
                bones[i].localPosition = pos[i];
                bones[i].localRotation = rot[i];
                bones[i].localScale = scale[i];
            }

            // Mirror PlayerAnimationDriver.AimWeaponSocket: at runtime the 3P weapon's
            // rotation is locked to the aim vector every LateUpdate, so a still that
            // used the baked hand-relative rotation would show a weapon angle the game
            // never renders. Level aim here — these bookmarks look at the horizon.
            Transform socket = FindDeep(rigRoot, "WeaponSocket_R");
            if (socket != null)
            {
                Vector3 aim = rigRoot.forward;
                if (aim.sqrMagnitude > 1e-6f)
                    socket.rotation = Quaternion.LookRotation(aim, Vector3.up);
            }
            return true;
        }

        /// <summary>
        /// Instantiate a POV bookmark's cast (edit mode: no Awake/Update runs) and frame
        /// the camera on its subject. Trail/particle children are force-cleared so
        /// nothing can streak the frame, and every body is baked into a real pose via
        /// PoseIdle rather than left in a bind-pose T. Returns the temporary instances,
        /// subject first; the caller destroys them all.
        /// </summary>
        static List<GameObject> SpawnPovCast(Bookmark bm, Terrain terrain,
            ref Vector3 camPos, ref Vector3 camLook)
        {
            var spawned = new List<GameObject>();
            var prefab = Resources.Load<GameObject>(TarsiegePaths.PlayerPrefabDir + "Player");
            if (prefab == null)
            {
                Debug.LogWarning("[Forge] pov bookmark: Player prefab missing; capturing scene only.");
                return spawned;
            }

            Vector3 origin = OnTerrain(terrain, bm.pos, bm.povAirHeight);
            Vector3 lookTarget = OnTerrain(terrain, bm.lookAt, bm.lookHeight);
            Vector3 fwd = lookTarget - origin;
            fwd.y = 0f;
            Quaternion yaw = fwd.sqrMagnitude > 0.01f
                ? Quaternion.LookRotation(fwd.normalized)
                : Quaternion.identity;

            // An undressed member reproduces the legacy path exactly: the prefab's own
            // armor tier, Stand--Idle, pods as authored, no plume.
            CastMember[] cast = bm.povCast ?? new[] { new CastMember() };

            for (int i = 0; i < cast.Length; i++)
            {
                GameObject actor = SpawnActor(
                    prefab, bm, cast[i], origin + yaw * cast[i].offset, yaw, i);
                if (actor != null) spawned.Add(actor);
            }

            // Framing hangs off the SUBJECT's origin, never off a spawned transform:
            // member 0 is banked, and reading the camera out of a tilted body would
            // roll the horizon with it.
            if (bm.pov == PovMode.FirstPerson)
            {
                Transform rig = spawned.Count > 0
                    ? FindDeep(spawned[0].transform, "CameraRig") : null;
                Vector3 eye = rig != null ? rig.position : origin + Vector3.up * 1.7f;
                camPos = eye;
                camLook = eye + yaw * Vector3.forward * 30f + Vector3.up * 1.5f;
            }
            else
            {
                Vector3 chase = bm.povCamOffset ?? new Vector3(0.6f, 1.9f, -4.6f);
                Vector3 look = bm.povLookOffset ?? new Vector3(0f, 1.5f, 4f);
                camPos = origin + yaw * chase;
                camLook = origin + yaw * look;
            }
            return spawned;
        }

        /// <summary>
        /// Instantiate and dress one cast member. Only the subject (index 0) may use
        /// the FirstPerson branch; supporting bodies are always third-person, since a
        /// second set of view arms would render into the same frame.
        /// </summary>
        static GameObject SpawnActor(GameObject prefab, Bookmark bm, CastMember member,
            Vector3 feet, Quaternion yaw, int index)
        {
            var player = UnityEngine.Object.Instantiate(prefab, feet, yaw);
            player.name = index == 0 ? "PovPlayer" : "PovCast_" + index;
            if (member.tilt != Vector3.zero)
                player.transform.rotation = yaw * Quaternion.Euler(member.tilt);

            // Nothing pooled/emissive may streak a still: kill trails (SkiTrail is
            // forged emitting=false + point-free, but stay safe against drift) and
            // stop the jetpack particle systems.
            foreach (var tr in player.GetComponentsInChildren<TrailRenderer>(true))
            {
                tr.emitting = false;
                tr.Clear();
            }
            foreach (var ribbon in player.GetComponentsInChildren<RibbonTrail>(true))
            {
                ribbon.SetEmitting(false, true);
                ribbon.ClearRibbon();
            }
            foreach (var ps in player.GetComponentsInChildren<ParticleSystem>(true))
                ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            Transform body = FindDeep(player.transform, "ThirdPersonBody");
            Transform arms = FindDeep(player.transform, "FirstPersonRig");

            if (bm.pov == PovMode.FirstPerson && index == 0)
            {
                // Body casts shadows only (matches CameraModeController 1P policy).
                if (body != null)
                    foreach (var r in body.GetComponentsInChildren<Renderer>(true))
                        r.shadowCastingMode = ShadowCastingMode.ShadowsOnly;
                if (arms != null)
                {
                    // Arms + viewmodel, posed: without PoseIdle the skinned arms sit
                    // in bind pose wrapped around the camera and render as stray
                    // near-plane slivers, so a failed sample hides them instead.
                    Transform armsModel = FindDeep(arms, "Arms");
                    bool posed = PoseIdle(arms, CharacterPaths.FpClipDir, "Firstperson--Idle");
                    if (armsModel != null)
                        foreach (var r in armsModel.GetComponentsInChildren<Renderer>(true))
                            r.enabled = posed;
                    Transform socket = FindDeep(arms, "ViewmodelSocket");
                    if (socket != null)
                        foreach (var r in socket.GetComponentsInChildren<Renderer>(true))
                            r.enabled = true;
                    ActivateFirstViewmodel(arms, "VM_");
                }
            }
            else // ThirdPerson
            {
                if (arms != null)
                    foreach (var r in arms.GetComponentsInChildren<Renderer>(true))
                        r.enabled = false;
                if (body != null)
                {
                    foreach (var r in body.GetComponentsInChildren<Renderer>(true))
                    {
                        r.enabled = true;
                        r.shadowCastingMode = ShadowCastingMode.On;
                    }
                    // Pose and viewmodel resolve UNDER the selected tier: each TIER_*
                    // child carries its own humanoid Animator and weapon socket, and
                    // both lookups include inactive objects, so passing the body root
                    // binds whichever tier happens to sort first (PrefabForge makes the
                    // same distinction when it serializes the prefab).
                    Transform tier = ActivateArmorTier(body, member.armor) ?? body;
                    PoseIdle(tier, CharacterPaths.TpClipDir, member.clip ?? "Stand--Idle");
                    ActivateFirstViewmodel(tier, "W3P_");
                    // Mount the jetpack AFTER posing: BindUpperBackMount calibrates off
                    // the live chest/neck/shoulder bones, so on an unposed rig it would
                    // fit the pack to a bind pose the shot never renders.
                    MountJetpack(player, member);
                }
            }
            return player;
        }

        /// <summary>
        /// Select one TIER_* child of the 3P body, exactly as ArmorVisualController does
        /// at runtime, and return it. A null/empty <paramref name="armor"/> returns null
        /// and touches nothing — the bookmarks that predate armor selection keep the
        /// tier the prefab ships active and the body root they always resolved against.
        /// </summary>
        static Transform ActivateArmorTier(Transform body, string armor)
        {
            if (body == null || string.IsNullOrEmpty(armor)) return null;

            string want = "TIER_" + armor;
            Transform selected = null;
            foreach (Transform child in body)
            {
                if (!child.name.StartsWith("TIER_", StringComparison.Ordinal)) continue;
                bool active = child.name == want;
                child.gameObject.SetActive(active);
                if (active) selected = child;
            }
            if (selected == null)
                Debug.LogWarning("[Forge] pov bookmark: no '" + want +
                                 "' under the 3P body — capturing the authored tier.");
            return selected;
        }

        /// <summary>
        /// Fit the armor tier's jetpack to the posed body and, if the bookmark asks for
        /// one, settle its pods into a deployment posture.
        ///
        /// <b>Why this is needed at all.</b> The pack is mounted at RUNTIME:
        /// <c>JetpackVisualController.BindUpperBackMount</c> reparents JetRig_* onto the
        /// UpperChest bone and <c>SetArmorModelVisibility</c> picks which tier's rig is
        /// visible. An edit-mode Instantiate runs no Awake, so an untouched instance
        /// renders the authored Medium rig sitting at the player origin. ApplyArmorProfile
        /// is public precisely so loadout previews can drive that path without a
        /// CharacterController; this is the same use.
        /// </summary>
        static void MountJetpack(GameObject player, CastMember member)
        {
            if (string.IsNullOrEmpty(member.armor)) return;

            if (!Enum.TryParse(member.armor, true, out JetpackArmorTier tier))
            {
                Debug.LogWarning("[Forge] pov bookmark: '" + member.armor +
                                 "' is not a JetpackArmorTier — jetpack left unmounted.");
                return;
            }

            var jet = player.GetComponent<JetpackVisualController>();
            var armor = Resources.Load<ArmorDefinition>(TarsiegePaths.ArmorDir + member.armor);
            if (jet == null || armor == null)
            {
                Debug.LogWarning("[Forge] pov bookmark: jetpack controller or " +
                                 TarsiegePaths.ArmorDir + member.armor +
                                 " missing — jetpack left unmounted.");
                return;
            }

            // Degrade, never throw: a hero still is not worth taking the batch down.
            try
            {
                jet.ApplyArmorProfile(armor);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Forge] pov bookmark: ApplyArmorProfile(" + member.armor +
                                 ") failed (" + e.Message + ") — jetpack left unmounted.");
                return;
            }

            if (member.posture.HasValue) PosePods(player, tier, member.posture.Value);
            if (member.jets) IgniteJets(player, tier);
        }

        /// <summary>
        /// Develop the exhaust plume and drive the nozzles hot.
        ///
        /// <b>Why Simulate.</b> The jet emitters are world-space, looping, playOnAwake=false
        /// systems that <see cref="JetpackVisualController"/> starts each frame from
        /// SetEmission. Edit mode runs no Update, so a Play() alone leaves the plume
        /// empty; ParticleSystem.Simulate steps a system forward without a running
        /// player loop, and the paused state it leaves behind survives the warmup
        /// renders unchanged — which is exactly what a deterministic capture needs.
        /// Each system is stepped past its OWN longest startLifetime (PrefabForge:
        /// SmokeWisps 3.1-4.2 s, HeatCore 0.10-0.20 s) or the column is a stub at the
        /// nozzle. Rates match the runtime's full-thrust values.
        ///
        /// The RibbonTrail exhaust is deliberately NOT revived: it builds its mesh from
        /// a motion history appended per-frame, and a body that has never moved has no
        /// history to build from. Particles carry the plume in a still.
        /// </summary>
        static void IgniteJets(GameObject player, JetpackArmorTier tier)
        {
            Transform rigRoot = FindDeep(player.transform, "JetRig_" + tier);
            if (rigRoot == null)
            {
                Debug.LogWarning("[Forge] pov bookmark: no JetRig_" + tier + " — no plume.");
                return;
            }

            int lit = 0;
            foreach (ParticleSystem ps in rigRoot.GetComponentsInChildren<ParticleSystem>(true))
            {
                bool smoke = ps.name == "SmokeWisps";
                // GroundWash is driven by a nozzle-to-ground raycast the still has no
                // way to satisfy, and firing it midair would put a dust ring in the sky.
                if (!smoke && ps.name != "HeatCore") continue;

                ps.gameObject.SetActive(true);
                var emission = ps.emission;
                emission.enabled = true;
                emission.rateOverTime = smoke ? 42f : 52f;
                ps.Simulate(smoke ? 4.4f : 0.35f, true, true);
                lit++;
            }

            // Nozzle emission is a per-frame MaterialPropertyBlock write in DriveGlow,
            // so an unrun instance shows cold nozzles over a live plume. Same property
            // names, pinned at a thrust-bright value instead of a ground-proximity curve.
            var block = new MaterialPropertyBlock();
            Color hot = new Color(0.45f, 0.85f, 1f) * 6f;
            int glows = 0;
            foreach (Renderer r in rigRoot.GetComponentsInChildren<Renderer>(true))
            {
                if (!r.name.EndsWith("NozzleGlow", StringComparison.Ordinal)) continue;
                r.GetPropertyBlock(block);
                block.SetColor("_BaseColor", hot);
                block.SetColor("_EmissionColor", hot);
                r.SetPropertyBlock(block);
                glows++;
            }

            Debug.Log("[Forge] pov bookmark: " + tier + " jets — " + lit +
                      " emitters simulated, " + glows + " nozzles driven hot.");
        }

        /// <summary>
        /// Put the pods where <see cref="JetpackPoleSolver"/> would leave them once its
        /// springs have settled — the steady state of a zero-motion snapshot, which is
        /// <c>restRotation</c> and the authored dormant socket plus <c>socketOffset</c>.
        /// The solver itself is frame-driven and cannot converge inside a still capture.
        ///
        /// Pod names and their ORDER mirror PrefabForge's per-tier rig builders; the
        /// posture set is indexed by that same ordinal, so the two must not drift.
        /// </summary>
        static void PosePods(GameObject player, JetpackArmorTier tier, JetpackPosture posture)
        {
            var postures = Resources.Load<JetpackPostureSet>("Data/Presentation/JetpackPostures");
            if (postures == null)
            {
                Debug.LogWarning("[Forge] pov bookmark: JetpackPostures missing — pods stay stowed.");
                return;
            }

            string[] pods = tier == JetpackArmorTier.Heavy
                ? new[] { "L", "R" }
                : new[] { "UL", "UR", "LL", "LR" };

            for (int i = 0; i < pods.Length; i++)
            {
                Transform pivot = FindDeep(player.transform, "JetPivot_" + tier + "_" + pods[i]);
                if (pivot == null) continue;
                try
                {
                    JetpackPostureSet.PolePose pose = postures.GetPose(tier, posture, i);
                    pivot.localPosition += pose.socketOffset;
                    pivot.localRotation = pose.restRotation;
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[Forge] pov bookmark: " + tier + "/" + posture +
                                     " pod " + pods[i] + " (" + e.Message + ") — left stowed.");
                }
            }
        }

        /// <summary>
        /// Activate a representative viewmodel child. Prefers the Spinfusor — it is
        /// slot 1 of the default loadout and the hero model, so it is what a POV shot
        /// should actually show; tf_weapon_a is the fallback.
        /// </summary>
        static void ActivateFirstViewmodel(Transform root, string prefix)
        {
            // Hide every variant first — the same one-of-N contract ViewmodelController
            // enforces at runtime. Without this, whichever variant the prefab ships
            // active (tf_weapon_a) renders on top of the one selected here, and the POV
            // shot shows two weapons overlapping.
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t.name.StartsWith(prefix, StringComparison.Ordinal))
                    t.gameObject.SetActive(false);

            Transform preferred = FindDeep(root, prefix + "weapon_spinfusor") ??
                                  FindDeep(root, prefix + "tf_weapon_a");
            if (preferred != null)
            {
                preferred.gameObject.SetActive(true);
                return;
            }
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                if (!t.name.StartsWith(prefix, StringComparison.Ordinal)) continue;
                t.gameObject.SetActive(true);
                return;
            }
        }

        static Transform FindDeep(Transform t, string childName)
        {
            for (int i = 0; i < t.childCount; i++)
            {
                Transform c = t.GetChild(i);
                if (c.name == childName) return c;
                Transform found = FindDeep(c, childName);
                if (found != null) return found;
            }
            return null;
        }

        // ---------------------------------------------------------- bookmark state

        /// <summary>
        /// Captures + restores everything a bookmark mutates: exposure mode/EV,
        /// SkyDirector time-of-day + storm weight, or (fallback) the sun transform.
        /// The scene itself is never saved, but restore keeps multi-bookmark runs
        /// independent of dictionary order.
        /// </summary>
        class BookmarkState
        {
            // Exposure pin. URP has no Exposure override; UrpExposure maps the bookmark's
            // HDRP EV onto ColorAdjustments.postExposure so shots stay deterministic.
            ColorAdjustments _exposure;
            bool _postOverride;
            float _post;

            // Haze pin. SkyDirector recomputes fog density from the art-direction profile
            // on every ApplyImmediate, so the override has to live on the ASSET for the
            // duration of the shot rather than on the uniforms it writes.
            ArtDirectionProfile _art;
            float _artMeanFreePath;
            bool _artTouched;

            // SkyDirector (Wave-2 parallel class; null-tolerant).
            SkyDirector _sky;
            float _skyTime;
            float _skyStorm;
            bool _skyTouched;
            /// <summary>Set when a bookmark overrode the sun pose, so ReapplySky can re-assert it.</summary>
            Bookmark _sunOverride;   // null until ApplySunFallback runs
            bool _skyInstantDayNight, _skyInstantTouched;

            // Legacy sun override / no-director fallback.
            Light _sun;
            Quaternion _sunRotation;
            float _sunTemperature;
            bool _sunUseTemperature;
            bool _sunTouched;

            public static BookmarkState Apply(Bookmark bm)
            {
                var state = new BookmarkState();
                state.PinExposure(bm.fixedEV);
                // Before the sky runs: ApplyImmediate reads the profile to build the fog.
                state.PinHaze(bm.meanFreePathM);

                // Always drive SkyDirector, even for bookmarks that name no time of day. It owns
                // the skybox, the sun pose, ambient intensity and the interior ambient zones, so a
                // capture that skips it inherits whatever the previously captured bookmark happened
                // to leave behind — order-dependent, and the reason interior_hall never responded
                // to interior lighting changes. Bookmarks without a timeOfDay01 simply keep
                // SkyDirector's own clock, which is the scene's forged default.
                const bool wantsSky = true;
                if (state.TryApplySkyDirector(bm))
                {
                    // A sunEuler alongside a time of day is an azimuth override: SkyDirector's
                    // yaw is a fixed function of its clock, so a bookmark that wants the sun in a
                    // particular compass direction has to re-pose the light afterwards. Under HDRP
                    // posing the sun was enough on its own because PhysicallyBasedSky read the
                    // light; in URP the skybox and ambient are SkyDirector's alone, so the clock
                    // has to be set first or the sky stays at whatever the last bookmark left.
                    if (bm.sunEuler.HasValue) state.ApplySunFallback(bm);
                    return state;
                }

                if (wantsSky || bm.sunEuler.HasValue)
                    state.ApplySunFallback(bm);
                return state;
            }

            void PinExposure(float ev)
            {
                var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(VolumeProfilePath);
                if (profile == null)
                {
                    Debug.LogWarning("[Forge] bookmark: volume profile not found at " +
                                     VolumeProfilePath);
                    return;
                }
                if (!profile.TryGet(out ColorAdjustments color))
                    color = profile.Add<ColorAdjustments>(true);
                _exposure = color;
                _postOverride = color.postExposure.overrideState;
                _post = color.postExposure.value;

                UrpExposure.Pin(profile, ev);
            }

            /// <summary>
            /// Thin the atmosphere for this capture only. The profile is a forged asset and
            /// the gameplay value is a readability ruling, so this mutates it in memory and
            /// Restore puts it back; nothing here saves assets, and the capture run never
            /// writes the scene either.
            /// </summary>
            void PinHaze(float meanFreePathM)
            {
                if (float.IsNaN(meanFreePathM)) return;
                var art = Resources.Load<ArtDirectionProfile>("Data/Presentation/ArtDirection");
                if (art == null)
                {
                    Debug.LogWarning("[Forge] bookmark: ArtDirection profile not found; " +
                                     "capturing at the scene's own haze.");
                    return;
                }
                _art = art;
                _artMeanFreePath = art.clearMeanFreePath;
                art.clearMeanFreePath = Mathf.Max(100f, meanFreePathM);
                _artTouched = true;
            }

            /// <summary>
            /// Re-run SkyDirector once the capture camera is in position, so camera-dependent
            /// state (interior ambient zones, sky anchor) is evaluated where the shot is taken.
            /// </summary>
            public void ReapplySky()
            {
                if (!_skyTouched || _sky == null) return;
                try { _sky.ApplyImmediate(); }
                catch (Exception e)
                {
                    Debug.LogWarning("[Forge] bookmark: SkyDirector re-apply failed: " + e.Message);
                }

                // ApplyImmediate RE-POSES THE SUN from SkyDirector's clock whenever _sunDriven is
                // set — and setting TimeOfDay01 is what sets it. So every re-apply silently undid
                // the bookmark's own sun override, and Capture re-applies twice after Apply ran.
                // Measured on `dusk`, which pins (7 deg, 315) at 4200 K: the shipped frame was
                // (6.91, 82.96) at 3936 K — the sun nearly due east instead of north-west, i.e.
                // the bookmark's whole reason for existing was discarded before the first warm-up
                // frame. The override has to be the LAST write, so re-assert it here rather than
                // ordering the call sites and hoping nobody adds a third one.
                if (_sunOverride != null) ApplySunFallback(_sunOverride);
            }

            bool TryApplySkyDirector(Bookmark bm)
            {
                try
                {
                    SkyDirector sky = SkyDirector.Instance;
                    if (sky == null)
                        sky = UnityEngine.Object.FindAnyObjectByType<SkyDirector>(
                            FindObjectsInactive.Include);
                    if (sky == null) return false;

                    _sky = sky;
                    _skyTime = sky.TimeOfDay01;
                    _skyStorm = sky.StormWeight01;
                    _skyInstantDayNight = sky.instantDayNight;
                    _skyInstantTouched = false;

                    // SkyDirector ships instantDayNight ON by a reviewer ruling: day and night
                    // switch at the horizon because the long dim twilight was a readability
                    // problem in play. That is a GAMEPLAY decision and this must not change it.
                    //
                    // But it also makes day01 a step function of sign(sunElev), and every
                    // downstream term reads day01 — so at the `dusk` bookmark's +6.91 deg the
                    // skybox sits at full-day exposure 0.68, nightBlend 0, ambient 0.94 and APV
                    // 3.5, while direct light on near-flat ground is sin(6.9) x horizon 0.762 =
                    // about 9% of noon. That is the "noon sky over a near-black foreground" the
                    // frame actually shipped, and it made dusk useless for judging anything.
                    //
                    // A judging frame is not a gameplay state, so the smooth ramp is requested
                    // per bookmark and restored afterwards. The ruling stands in play.
                    if (bm.smoothTerminator && sky.instantDayNight)
                    {
                        sky.instantDayNight = false;
                        _skyInstantTouched = true;
                    }

                    if (!float.IsNaN(bm.timeOfDay01)) sky.TimeOfDay01 = bm.timeOfDay01;
                    if (!float.IsNaN(bm.stormWeight01)) sky.StormWeight01 = bm.stormWeight01;
                    sky.ApplyImmediate();
                    _skyTouched = true;
                    return true;
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[Forge] bookmark: SkyDirector drive failed (" + e.Message +
                                     "); falling back to sun override.");
                    _sky = null;
                    _skyTouched = false;
                    return false;
                }
            }

            /// <summary>Manual sun pose when no SkyDirector is available.</summary>
            void ApplySunFallback(Bookmark bm)
            {
                _sunOverride = bm;
                // Prefer SkyDirector's own sun. "First directional light in the scene" is
                // arbitrary order and can land on the moon or the fill light, in which case
                // posing it changes the frame not at all.
                SkyDirector sky = _sky ?? SkyDirector.Instance ??
                                  UnityEngine.Object.FindAnyObjectByType<SkyDirector>(
                                      FindObjectsInactive.Include);
                Light sun = sky != null ? sky.sunLight : null;
                if (sun == null)
                {
                    foreach (Light light in UnityEngine.Object.FindObjectsByType<Light>())
                    {
                        if (light.type != LightType.Directional) continue;
                        sun = light;
                        break;
                    }
                }
                if (sun != null)
                {
                    _sun = sun;
                    _sunRotation = sun.transform.rotation;
                    _sunTemperature = sun.colorTemperature;
                    _sunUseTemperature = sun.useColorTemperature;
                }
                if (_sun == null)
                {
                    Debug.LogWarning("[Forge] bookmark: no directional light found in scene.");
                    return;
                }

                Vector3 euler;
                float tempK;
                if (bm.sunEuler.HasValue)
                {
                    euler = bm.sunEuler.Value;
                    tempK = bm.sunTempK > 0f ? bm.sunTempK : 4200f;
                }
                else
                {
                    // Crude SkyDirector-less approximation of the TOD curve
                    // (elevation -28..62 over the half-day sine).
                    float t = float.IsNaN(bm.timeOfDay01) ? 0.42f : bm.timeOfDay01;
                    float elevation = -28f + 90f * Mathf.Sin(Mathf.PI * t);
                    euler = new Vector3(elevation, 210f, 0f);
                    tempK = elevation < 15f ? 2600f : 5500f;
                }
                _sun.transform.rotation = Quaternion.Euler(euler);
                _sun.useColorTemperature = true;
                _sun.colorTemperature = tempK;
                _sunTouched = true;
            }

            public void Restore()
            {
                if (_exposure != null)
                {
                    _exposure.postExposure.overrideState = _postOverride;
                    _exposure.postExposure.value = _post;
                }
                if (_skyTouched && _sky != null)
                {
                    try
                    {
                        if (_skyInstantTouched) _sky.instantDayNight = _skyInstantDayNight;
                        _sky.TimeOfDay01 = _skyTime;
                        _sky.StormWeight01 = _skyStorm;
                        _sky.ApplyImmediate();
                    }
                    catch (Exception e)
                    {
                        Debug.LogWarning("[Forge] bookmark: SkyDirector restore failed: " + e.Message);
                    }
                }
                if (_sunTouched && _sun != null)
                {
                    _sun.transform.rotation = _sunRotation;
                    _sun.colorTemperature = _sunTemperature;
                    _sun.useColorTemperature = _sunUseTemperature;
                }
            }
        }
    }
}
