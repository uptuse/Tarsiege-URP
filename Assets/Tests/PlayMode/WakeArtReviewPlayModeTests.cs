using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Tarsiege.Tests
{
    /// <summary>
    /// Deterministic PlayMode capture fixture for the Wake playbook's required review set.
    /// It drives the forged RibbonTrail implementation directly so the route, camera,
    /// exposure and quality policy are reproducible without changing movement simulation.
    /// </summary>
    public sealed class WakeArtReviewPlayModeTests
    {
        const float StageY = 6500f;
        const float Dt = 1f / 60f;
        const int ReviewLayer = 30;
        const BindingFlags PrivateInstance =
            BindingFlags.Instance | BindingFlags.NonPublic;

        sealed class Rig
        {
            public GameObject root;
            public GameObject marker;
            public RibbonTrail[] trails;
            public Team team;
            public WakeQualityTier quality;
            public bool key;
        }

        readonly List<GameObject> _owned = new List<GameObject>();
        readonly List<Material> _materials = new List<Material>();
        readonly List<Rig> _rigs = new List<Rig>();

        WakePresentationProfile _profile;
        GameObject _playerPrefab;
        RibbonTrail _template;
        GameObject _stageRoot;
        Camera _camera;
        RenderTexture _target;
        float _now;
        string _outputDirectory;

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.captureDeltaTime = 0f;
            if (_target != null)
            {
                _target.Release();
                UnityEngine.Object.DestroyImmediate(_target);
            }
            foreach (Material material in _materials)
                if (material != null) UnityEngine.Object.DestroyImmediate(material);
            for (int i = _owned.Count - 1; i >= 0; i--)
                if (_owned[i] != null) UnityEngine.Object.DestroyImmediate(_owned[i]);
            _materials.Clear();
            _owned.Clear();
            _rigs.Clear();
            yield return null;
        }

        [UnityTest, Timeout(300000)]
        public IEnumerator CaptureCompleteWakeReviewSet()
        {
            Time.captureDeltaTime = Dt;
            _profile = Resources.Load<WakePresentationProfile>(
                "Data/Presentation/WakePresentation");
            _playerPrefab = Resources.Load<GameObject>("Prefabs/Player/Player");
            Assert.IsNotNull(_profile, "forged Wake profile missing");
            Assert.IsNotNull(_playerPrefab, "forged Player prefab missing");

            RibbonTrail[] candidates =
                _playerPrefab.GetComponentsInChildren<RibbonTrail>(true);
            foreach (RibbonTrail candidate in candidates)
                if (!candidate.VortexMode) { _template = candidate; break; }
            Assert.IsNotNull(_template, "production main RibbonTrail template missing");

            _outputDirectory = Path.Combine(
                Directory.GetParent(Application.dataPath).FullName,
                "Screenshots", "ApprovedWake", "ReviewSet");
            Directory.CreateDirectory(_outputDirectory);
            BuildStage();

            yield return CaptureMatchedTeams();
            yield return CaptureDiveMid();
            yield return CaptureHillDrift();
            yield return CaptureInteriorSurfaceRoute();
            yield return CaptureKeyComparison();
            yield return CaptureLodComparison();
            yield return CaptureBattlefield();
            yield return CaptureRouteMotion();
            yield return CaptureChaseMotion();
            yield return CaptureLodMotion();

            string[] required =
            {
                "gale_near_exterior.png",
                "forge_near_exterior.png",
                "dive_mid.png",
                "drift_hill.png",
                "interior_floor_wall_ceiling.png",
                "key_and_teammate_gale_playmode.png",
                "lod_hero_near_mid_far.png",
                "battlefield_32v32.png"
            };
            foreach (string file in required)
                Assert.IsTrue(File.Exists(Path.Combine(_outputDirectory, file)),
                    "required Wake review capture missing: " + file);

            Assert.That(Directory.GetFiles(Path.Combine(
                _outputDirectory, "route_sequence_frames"), "frame_*.png").Length,
                Is.GreaterThanOrEqualTo(50));
            Assert.That(Directory.GetFiles(Path.Combine(
                _outputDirectory, "chase_frames"), "frame_*.png").Length,
                Is.GreaterThanOrEqualTo(50));
            Assert.That(Directory.GetFiles(Path.Combine(
                _outputDirectory, "scale64_playmode_frames"), "frame_*.png").Length,
                Is.GreaterThanOrEqualTo(35));
            Assert.That(Directory.GetFiles(Path.Combine(
                _outputDirectory, "lod_comparison_frames"), "frame_*.png").Length,
                Is.GreaterThanOrEqualTo(35));
        }

        void BuildStage()
        {
            _stageRoot = Own(new GameObject("WakeArtReview_PlayMode"));
            SetLayerRecursive(_stageRoot, ReviewLayer);

            GameObject floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
            Own(floor);
            floor.name = "ReviewFloor";
            floor.layer = ReviewLayer;
            floor.transform.SetParent(_stageRoot.transform);
            floor.transform.position = new Vector3(0f, StageY, 32f);
            floor.transform.localScale = new Vector3(18f, 1f, 18f);
            TintPrimitive(floor, new Color(0.17f, 0.19f, 0.23f, 1f), 0f);

            GameObject sunObject = Own(new GameObject("ReviewSun"));
            sunObject.layer = ReviewLayer;
            sunObject.transform.SetParent(_stageRoot.transform);
            Light sun = sunObject.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.intensity = 1.1f;
            sun.color = new Color(1f, 0.94f, 0.84f);
            sun.transform.rotation = Quaternion.Euler(48f, -28f, 0f);

            GameObject cameraObject = Own(new GameObject("ReviewCamera"));
            cameraObject.layer = ReviewLayer;
            cameraObject.transform.SetParent(_stageRoot.transform);
            _camera = cameraObject.AddComponent<Camera>();
            _camera.enabled = false;
            _camera.cullingMask = 1 << ReviewLayer;
            _camera.fieldOfView = 48f;
            _camera.aspect = 16f / 9f;
            _camera.nearClipPlane = 0.1f;
            _camera.farClipPlane = 1200f;
            _camera.clearFlags = CameraClearFlags.Skybox;
            _target = new RenderTexture(
                1280, 720, 24, RenderTextureFormat.ARGB32);
            _target.name = "WakeReviewTarget";
        }

        IEnumerator CaptureMatchedTeams()
        {
            ClearRigs();
            Rig gale = BuildRig("GaleNear", Team.Alpha,
                WakeQualityTier.Near, false, 2, true);
            DrawRoute(gale, Vector3.zero, 240, false, null, 0);
            PositionCamera(new Vector3(28f, StageY + 20f, -42f),
                new Vector3(0f, StageY + 9f, 30f), 45f);
            CaptureStill("gale_near_exterior.png");

            ClearRigs();
            Rig forge = BuildRig("ForgeNear", Team.Beta,
                WakeQualityTier.Near, false, 2, true);
            DrawRoute(forge, Vector3.zero, 240, false, null, 0);
            PositionCamera(new Vector3(28f, StageY + 20f, -42f),
                new Vector3(0f, StageY + 9f, 30f), 45f);
            CaptureStill("forge_near_exterior.png");
            yield return null;
        }

        IEnumerator CaptureDiveMid()
        {
            ClearRigs();
            Rig rig = BuildRig("DiveMid", Team.Beta,
                WakeQualityTier.Mid, false, 1, true);
            _now = 0f;
            for (int frame = 0; frame < 180; frame++)
            {
                float t = frame / 179f;
                Vector3 position = new Vector3(
                    Mathf.Sin(t * Mathf.PI * 1.4f) * 4f,
                    StageY + 30f - t * 24f,
                    4f + t * 52f);
                Vector3 velocity = new Vector3(
                    Mathf.Cos(t * Mathf.PI * 1.4f) * 5f, -12f, 26f);
                TickRig(rig, position, velocity, WakeMovementState.Dive,
                    false, default, default, null);
            }
            PositionCamera(new Vector3(48f, StageY + 28f, -35f),
                new Vector3(0f, StageY + 18f, 30f), 50f);
            CaptureStill("dive_mid.png");
            yield return null;
        }

        IEnumerator CaptureHillDrift()
        {
            ClearRigs();
            Vector3 normal = Quaternion.Euler(0f, 0f, -28f) * Vector3.up;
            GameObject hill = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Own(hill);
            hill.name = "ReviewDriftHill";
            hill.layer = ReviewLayer;
            hill.transform.position = new Vector3(0f, StageY + 2f, 28f);
            hill.transform.rotation = Quaternion.FromToRotation(Vector3.up, normal);
            hill.transform.localScale = new Vector3(42f, 0.7f, 75f);
            TintPrimitive(hill, new Color(0.25f, 0.27f, 0.3f, 1f), 0f);

            Rig rig = BuildRig("HillDrift", Team.Alpha,
                WakeQualityTier.Near, false, 2, true);
            _now = 0f;
            Vector3 planePoint = hill.transform.position + normal * 0.7f;
            Vector3 tangent = Vector3.ProjectOnPlane(Vector3.forward, normal).normalized;
            Vector3 side = Vector3.Cross(normal, tangent).normalized;
            for (int frame = 0; frame < 210; frame++)
            {
                float t = frame / 209f;
                Vector3 position = planePoint + tangent * (t * 58f - 22f) +
                    side * Mathf.Sin(t * Mathf.PI * 2f) * 6f + normal * 1.1f;
                Vector3 velocity = tangent * 29f +
                    side * Mathf.Cos(t * Mathf.PI * 2f) * 5f;
                TickRig(rig, position, velocity, WakeMovementState.Drift,
                    true, planePoint, normal, hill.transform);
            }
            PositionCamera(new Vector3(42f, StageY + 30f, -38f),
                new Vector3(0f, StageY + 7f, 28f), 48f);
            CaptureStill("drift_hill.png");
            yield return null;
        }

        IEnumerator CaptureInteriorSurfaceRoute()
        {
            ClearRigs();
            GameObject floor = BuildPanel("InteriorFloor",
                new Vector3(-10f, StageY + 1f, 20f),
                new Vector3(40f, 0.6f, 24f), Quaternion.identity);
            GameObject wall = BuildPanel("InteriorWall",
                new Vector3(10f, StageY + 11f, 20f),
                new Vector3(0.6f, 20f, 24f), Quaternion.identity);
            GameObject ceiling = BuildPanel("InteriorCeiling",
                new Vector3(20f, StageY + 21f, 20f),
                new Vector3(20f, 0.6f, 24f), Quaternion.identity);

            Rig rig = BuildRig("InteriorRoute", Team.Beta,
                WakeQualityTier.Hero, false, 2, true);
            _now = 0f;
            for (int frame = 0; frame < 240; frame++)
            {
                Vector3 position;
                Vector3 velocity;
                Vector3 normal;
                Vector3 point;
                Transform surface;
                if (frame < 80)
                {
                    float t = frame / 79f;
                    position = new Vector3(-28f + t * 38f, StageY + 2f, 20f);
                    velocity = Vector3.right * 28f;
                    normal = Vector3.up;
                    point = floor.transform.position + Vector3.up * 0.3f;
                    surface = floor.transform;
                }
                else if (frame < 160)
                {
                    float t = (frame - 80) / 79f;
                    position = new Vector3(9f, StageY + 2f + t * 19f, 20f);
                    velocity = Vector3.up * 24f;
                    normal = Vector3.left;
                    point = wall.transform.position + Vector3.left * 0.3f;
                    surface = wall.transform;
                }
                else
                {
                    float t = (frame - 160) / 79f;
                    position = new Vector3(10f + t * 20f, StageY + 20f, 20f);
                    velocity = Vector3.right * 26f;
                    normal = Vector3.down;
                    point = ceiling.transform.position + Vector3.down * 0.3f;
                    surface = ceiling.transform;
                }
                TickRig(rig, position, velocity, WakeMovementState.Drift,
                    true, point, normal, surface);
            }

            PositionCamera(new Vector3(-38f, StageY + 31f, -34f),
                new Vector3(4f, StageY + 11f, 20f), 52f);
            CaptureStill("interior_floor_wall_ceiling.png");
            yield return null;
        }

        IEnumerator CaptureKeyComparison()
        {
            ClearRigs();
            Rig key = BuildRig("GaleKey", Team.Alpha,
                WakeQualityTier.Hero, true, 2, true);
            Rig teammate = BuildRig("GaleTeammate", Team.Alpha,
                WakeQualityTier.Hero, false, 2, true);
            DrawSimpleCurve(key, new Vector3(-5f, 0f, 0f), 198,
                WakeMovementState.Fly, 30f);
            DrawSimpleCurve(teammate, new Vector3(5f, 0f, 0f), 198,
                WakeMovementState.Fly, 30f);
            PositionCamera(new Vector3(30f, StageY + 17f, -42f),
                new Vector3(0f, StageY + 9f, 26f), 45f);
            CaptureStill("key_and_teammate_gale_playmode.png");
            yield return null;
        }

        IEnumerator CaptureLodComparison()
        {
            ClearRigs();
            WakeQualityTier[] tiers =
            {
                WakeQualityTier.Hero,
                WakeQualityTier.Near,
                WakeQualityTier.Mid,
                WakeQualityTier.Far
            };
            for (int i = 0; i < tiers.Length; i++)
            {
                int strands = tiers[i] >= WakeQualityTier.Near ? 2 : 1;
                Rig rig = BuildRig("LOD_" + tiers[i], Team.Alpha,
                    tiers[i], false, strands, false);
                DrawSimpleCurve(rig, new Vector3((i - 1.5f) * 8f, 0f, 0f),
                    220, WakeMovementState.Coast, 28f);
            }
            PositionCamera(new Vector3(34f, StageY + 28f, -50f),
                new Vector3(0f, StageY + 8f, 30f), 48f);
            CaptureStill("lod_hero_near_mid_far.png");
            yield return null;
        }

        IEnumerator CaptureBattlefield()
        {
            ClearRigs();
            Rig[] riders = new Rig[64];
            for (int i = 0; i < riders.Length; i++)
            {
                WakeQualityTier tier = i < 2 ? WakeQualityTier.Hero :
                    i < 12 ? WakeQualityTier.Near :
                    i < 32 ? WakeQualityTier.Mid : WakeQualityTier.Far;
                int strands = tier >= WakeQualityTier.Near ? 2 : 1;
                riders[i] = BuildRig("Battle_" + i.ToString("00"),
                    i % 2 == 0 ? Team.Alpha : Team.Beta,
                    tier, i == 0, strands, false);
            }

            string frameDirectory = PrepareFrameDirectory("scale64_playmode_frames");
            _now = 0f;
            int frameIndex = 0;
            for (int frame = 0; frame < 180; frame++)
            {
                for (int i = 0; i < riders.Length; i++)
                {
                    float speed = 18f + i % 7 * 2.2f;
                    float t = frame * Dt;
                    Vector3 origin = new Vector3(
                        (i % 8 - 3.5f) * 10f,
                        StageY + 3f + i % 3 * 2.2f,
                        (i / 8 - 2f) * 10f);
                    Vector3 position = origin + Vector3.forward * (speed * t) +
                        Vector3.right * Mathf.Sin(t * 0.8f + i) * 2.5f;
                    WakeMovementState state =
                        (WakeMovementState)(1 + i % 4);
                    Vector3 velocity = Vector3.forward * speed;
                    if (state == WakeMovementState.Dive)
                    {
                        position.y -= speed * t * 0.16f;
                        velocity.y = -speed * 0.16f;
                    }
                    else if (state == WakeMovementState.Fly)
                    {
                        position.y += Mathf.Sin(t * 1.5f + i) * 4f;
                        velocity.y = Mathf.Cos(t * 1.5f + i) * 6f;
                    }
                    bool drift = state == WakeMovementState.Drift;
                    TickRig(riders[i], position, velocity, state, drift,
                        origin - Vector3.up, i % 2 == 0
                            ? Vector3.up : Vector3.right, null, i == 0);
                }

                if (frame % 3 == 0)
                {
                    PositionCamera(new Vector3(0f, StageY + 64f, -92f),
                        new Vector3(0f, StageY + 7f, 40f), 49f);
                    CaptureFrame(frameDirectory, frameIndex++);
                }
                if (frame % 30 == 0) yield return null;
            }
            PositionCamera(new Vector3(0f, StageY + 64f, -92f),
                new Vector3(0f, StageY + 7f, 40f), 49f);
            CaptureStill("battlefield_32v32.png");
        }

        IEnumerator CaptureRouteMotion()
        {
            ClearRigs();
            Rig rig = BuildRig("RouteMotion", Team.Alpha,
                WakeQualityTier.Hero, false, 2, true);
            string directory = PrepareFrameDirectory("route_sequence_frames");
            _now = 0f;
            int frameIndex = 0;
            for (int frame = 0; frame < 240; frame++)
            {
                DrawRouteFrame(rig, Vector3.zero, frame, 240);
                if (frame % 4 == 0)
                {
                    PositionCamera(new Vector3(28f, StageY + 20f, -42f),
                        new Vector3(0f, StageY + 9f, 30f), 45f);
                    CaptureFrame(directory, frameIndex++);
                }
                if (frame % 30 == 0) yield return null;
            }
        }

        IEnumerator CaptureChaseMotion()
        {
            ClearRigs();
            Rig gale = BuildRig("ChaseGale", Team.Alpha,
                WakeQualityTier.Near, false, 2, true);
            Rig forge = BuildRig("ChaseForge", Team.Beta,
                WakeQualityTier.Near, false, 2, true);
            string directory = PrepareFrameDirectory("chase_frames");
            _now = 0f;
            int frameIndex = 0;
            for (int frame = 0; frame < 180; frame++)
            {
                float t = frame * Dt;
                Vector3 galePosition = new Vector3(
                    -16f + t * 10f, StageY + 7f + Mathf.Sin(t * 2f) * 2f,
                    4f + t * 25f);
                Vector3 forgePosition = new Vector3(
                    16f - t * 10f, StageY + 9f + Mathf.Cos(t * 1.7f) * 2f,
                    4f + t * 25f);
                TickRig(gale, galePosition, new Vector3(10f, 0f, 25f),
                    frame < 90 ? WakeMovementState.Coast : WakeMovementState.Fly,
                    false, default, default, null, true);
                TickRig(forge, forgePosition, new Vector3(-10f, 0f, 25f),
                    frame < 90 ? WakeMovementState.Dive : WakeMovementState.Coast,
                    false, default, default, null, false);
                if (frame % 3 == 0)
                {
                    PositionCamera(new Vector3(36f, StageY + 23f, -46f),
                        new Vector3(0f, StageY + 8f, 38f), 48f);
                    CaptureFrame(directory, frameIndex++);
                }
                if (frame % 30 == 0) yield return null;
            }
        }

        IEnumerator CaptureLodMotion()
        {
            ClearRigs();
            WakeQualityTier[] tiers =
            {
                WakeQualityTier.Hero,
                WakeQualityTier.Near,
                WakeQualityTier.Mid,
                WakeQualityTier.Far
            };
            Rig[] rigs = new Rig[4];
            for (int i = 0; i < rigs.Length; i++)
                rigs[i] = BuildRig("LodMotion_" + tiers[i],
                    Team.Alpha, tiers[i], false,
                    tiers[i] >= WakeQualityTier.Near ? 2 : 1, false);

            string directory = PrepareFrameDirectory("lod_comparison_frames");
            _now = 0f;
            int frameIndex = 0;
            for (int frame = 0; frame < 150; frame++)
            {
                float t = frame * Dt;
                for (int i = 0; i < rigs.Length; i++)
                {
                    Vector3 position = new Vector3(
                        (i - 1.5f) * 9f + Mathf.Sin(t + i),
                        StageY + 6f + i * 1.2f,
                        2f + t * 27f);
                    TickRig(rigs[i], position, Vector3.forward * 27f,
                        WakeMovementState.Coast, false, default, default, null, i == 0);
                }
                if (frame % 3 == 0)
                {
                    PositionCamera(new Vector3(34f, StageY + 28f, -50f),
                        new Vector3(0f, StageY + 8f, 30f), 48f);
                    CaptureFrame(directory, frameIndex++);
                }
                if (frame % 30 == 0) yield return null;
            }
        }

        void DrawRoute(
            Rig rig, Vector3 offset, int frames, bool capture,
            string directory, int captureEvery)
        {
            _now = 0f;
            int captured = 0;
            for (int frame = 0; frame < frames; frame++)
            {
                DrawRouteFrame(rig, offset, frame, frames);
                if (capture && captureEvery > 0 && frame % captureEvery == 0)
                    CaptureFrame(directory, captured++);
            }
        }

        void DrawRouteFrame(Rig rig, Vector3 offset, int frame, int frames)
        {
            int segment = Mathf.Min(3, frame * 4 / Mathf.Max(1, frames));
            float local = (frame - segment * frames / 4f) /
                Mathf.Max(1f, frames / 4f);
            local = Mathf.Clamp01(local);
            Vector3 position;
            Vector3 velocity;
            WakeMovementState state;
            bool surface = false;
            Vector3 surfacePoint = default;
            Vector3 surfaceNormal = default;

            if (segment == 0)
            {
                state = WakeMovementState.Dive;
                position = new Vector3(
                    Mathf.Sin(local * Mathf.PI) * 3f,
                    StageY + 20f - local * 12f,
                    2f + local * 14f);
                velocity = new Vector3(4f, -12f, 24f);
            }
            else if (segment == 1)
            {
                state = WakeMovementState.Drift;
                surface = true;
                surfaceNormal = new Vector3(0.18f, 0.98f, 0f).normalized;
                surfacePoint = new Vector3(0f, StageY + 6.8f, 22f);
                position = new Vector3(
                    Mathf.Sin(local * Mathf.PI * 2f) * 4f,
                    StageY + 8f,
                    16f + local * 16f);
                velocity = new Vector3(
                    Mathf.Cos(local * Mathf.PI * 2f) * 5f, 0f, 28f);
            }
            else if (segment == 2)
            {
                state = WakeMovementState.Coast;
                position = new Vector3(
                    -Mathf.Sin(local * Mathf.PI) * 2.5f,
                    StageY + 8f + local,
                    32f + local * 15f);
                velocity = new Vector3(-3f, 1f, 25f);
            }
            else
            {
                state = WakeMovementState.Fly;
                position = new Vector3(
                    Mathf.Sin(local * Mathf.PI * 1.5f) * 3f,
                    StageY + 9f + local * 12f,
                    47f + local * 17f);
                velocity = new Vector3(3f, 12f, 28f);
            }

            TickRig(rig, position + offset, velocity, state,
                surface, surfacePoint + offset, surfaceNormal, null);
        }

        void DrawSimpleCurve(
            Rig rig, Vector3 offset, int frames,
            WakeMovementState state, float speed)
        {
            _now = 0f;
            for (int frame = 0; frame < frames; frame++)
            {
                float t = frame * Dt;
                Vector3 position = offset + new Vector3(
                    Mathf.Sin(t * 1.1f) * 3f,
                    StageY + 7f + Mathf.Sin(t * 0.7f) * 1.5f,
                    2f + t * speed);
                Vector3 velocity = new Vector3(
                    Mathf.Cos(t * 1.1f) * 3.3f,
                    Mathf.Cos(t * 0.7f),
                    speed);
                TickRig(rig, position, velocity, state,
                    false, default, default, null);
            }
        }

        Rig BuildRig(
            string name, Team team, WakeQualityTier quality,
            bool key, int strands, bool productionMarker)
        {
            var rig = new Rig
            {
                root = Own(new GameObject(name)),
                team = team,
                quality = quality,
                key = key,
                trails = new RibbonTrail[strands]
            };
            rig.root.layer = ReviewLayer;
            rig.root.transform.SetParent(_stageRoot.transform);

            for (int i = 0; i < strands; i++)
            {
                GameObject trailObject = UnityEngine.Object.Instantiate(
                    _template.gameObject, rig.root.transform);
                Own(trailObject);
                trailObject.name = name + "_Strand_" + i;
                trailObject.transform.localPosition = new Vector3(
                    (i - (strands - 1) * 0.5f) * 0.38f, 0f, 0f);
                SetLayerRecursive(trailObject, ReviewLayer);
                trailObject.SetActive(true);
                RibbonTrail trail = trailObject.GetComponent<RibbonTrail>();
                trail.enabled = false;
                typeof(RibbonTrail).GetField("_viewCamera", PrivateInstance)
                    .SetValue(trail, _camera);
                trail.SetTeamColor(TeamUtil.AccentColor(team));
                trail.ClearRibbon();
                rig.trails[i] = trail;
            }

            rig.marker = productionMarker
                ? BuildProductionMarker(name + "_Rider", team)
                : BuildSimpleMarker(name + "_Marker", team);
            if (!productionMarker)
                rig.marker.transform.SetParent(rig.root.transform, false);
            _rigs.Add(rig);
            return rig;
        }

        GameObject BuildProductionMarker(string name, Team team)
        {
            GameObject marker = UnityEngine.Object.Instantiate(_playerPrefab);
            Own(marker);
            marker.name = name;
            PlayerAvatar avatar = marker.GetComponent<PlayerAvatar>();
            if (avatar != null) avatar.SetTeam(team);
            foreach (RibbonTrail trail in
                     marker.GetComponentsInChildren<RibbonTrail>(true))
                trail.gameObject.SetActive(false);
            foreach (MonoBehaviour behaviour in
                     marker.GetComponentsInChildren<MonoBehaviour>(true))
                behaviour.enabled = false;
            foreach (Collider collider in
                     marker.GetComponentsInChildren<Collider>(true))
                collider.enabled = false;
            foreach (AudioSource source in
                     marker.GetComponentsInChildren<AudioSource>(true))
                source.enabled = false;
            SetLayerRecursive(marker, ReviewLayer);
            return marker;
        }

        GameObject BuildSimpleMarker(string name, Team team)
        {
            GameObject marker = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            Own(marker);
            marker.name = name;
            marker.layer = ReviewLayer;
            marker.transform.localScale = new Vector3(0.75f, 1.25f, 0.75f);
            Collider collider = marker.GetComponent<Collider>();
            if (collider != null) collider.enabled = false;
            TintPrimitive(marker, TeamUtil.AccentColor(team), 1.3f);
            return marker;
        }

        void TickRig(
            Rig rig, Vector3 position, Vector3 velocity,
            WakeMovementState state, bool surface,
            Vector3 surfacePoint, Vector3 surfaceNormal,
            Transform surfaceTransform, bool advanceClock = true)
        {
            if (advanceClock) _now += Dt;
            rig.root.transform.position = position;
            if (velocity.sqrMagnitude > 0.001f)
                rig.root.transform.rotation =
                    Quaternion.LookRotation(velocity.normalized, Vector3.up);
            if (rig.marker != null && rig.marker.transform.parent != rig.root.transform)
            {
                rig.marker.transform.position = position;
                rig.marker.transform.rotation = rig.root.transform.rotation;
            }

            WakeStateStyle style = _profile.GetStateStyle(state);
            WakeQualitySettings quality = _profile.GetQuality(rig.quality);
            float speed = velocity.magnitude;
            foreach (RibbonTrail trail in rig.trails)
            {
                trail.SetPresentation(style, quality,
                    _profile.WidthFor(JetpackArmorTier.Medium),
                    rig.key, _profile.keyCoreColor,
                    rig.key ? _profile.KeyPulse(_now) * _profile.keyCoreBlend : 0f);
                trail.SetTeamColor(TeamUtil.AccentColor(rig.team));
                trail.SetMotion(Mathf.Clamp01(speed / 50f), velocity,
                    velocity.sqrMagnitude > 0.001f
                        ? -velocity.normalized : Vector3.back);
                trail.SetSurfaceContact(surface, surfacePoint,
                    surfaceNormal, surfaceTransform);
                trail.SetEmitting(true, false);
                trail.PresentationTick(_now, Dt);
            }
        }

        GameObject BuildPanel(
            string name, Vector3 position, Vector3 scale, Quaternion rotation)
        {
            GameObject panel = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Own(panel);
            panel.name = name;
            panel.layer = ReviewLayer;
            panel.transform.position = position;
            panel.transform.localScale = scale;
            panel.transform.rotation = rotation;
            TintPrimitive(panel, new Color(0.13f, 0.15f, 0.19f), 0f);
            return panel;
        }

        void TintPrimitive(GameObject go, Color color, float emission)
        {
            Renderer renderer = go.GetComponent<Renderer>();
            if (renderer == null) return;
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) shader = Shader.Find("Standard");
            var material = new Material(shader);
            _materials.Add(material);
            material.color = color;
            if (emission > 0f && material.HasProperty("_EmissionColor"))
            {
                material.EnableKeyword("_EMISSION");
                material.SetColor("_EmissionColor", color * emission);
            }
            renderer.sharedMaterial = material;
        }

        void PositionCamera(Vector3 position, Vector3 target, float fieldOfView)
        {
            _camera.transform.position = position;
            _camera.transform.LookAt(target, Vector3.up);
            _camera.fieldOfView = fieldOfView;
        }

        void CaptureStill(string file)
        {
            Capture(Path.Combine(_outputDirectory, file));
        }

        void CaptureFrame(string directory, int index)
        {
            Capture(Path.Combine(directory,
                "frame_" + index.ToString("000") + ".png"));
        }

        void Capture(string path)
        {
            RenderTexture previous = RenderTexture.active;
            _camera.targetTexture = _target;
            _camera.Render();
            RenderTexture.active = _target;
            var image = new Texture2D(
                _target.width, _target.height, TextureFormat.RGB24, false);
            image.ReadPixels(new Rect(0f, 0f, _target.width, _target.height),
                0, 0, false);
            image.Apply(false, false);
            File.WriteAllBytes(path, image.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(image);
            RenderTexture.active = previous;
            _camera.targetTexture = null;
        }

        string PrepareFrameDirectory(string name)
        {
            string directory = Path.Combine(_outputDirectory, name);
            Directory.CreateDirectory(directory);
            foreach (string file in Directory.GetFiles(directory, "frame_*.png"))
                File.Delete(file);
            return directory;
        }

        void ClearRigs()
        {
            foreach (Rig rig in _rigs)
            {
                if (rig.root != null)
                {
                    _owned.Remove(rig.root);
                    UnityEngine.Object.DestroyImmediate(rig.root);
                }
                if (rig.marker != null)
                {
                    _owned.Remove(rig.marker);
                    if (rig.marker != null)
                        UnityEngine.Object.DestroyImmediate(rig.marker);
                }
                if (rig.trails != null)
                    foreach (RibbonTrail trail in rig.trails)
                        if (trail != null)
                            _owned.Remove(trail.gameObject);
            }
            _rigs.Clear();

            for (int i = _owned.Count - 1; i >= 0; i--)
            {
                GameObject go = _owned[i];
                if (go == null || go == _stageRoot ||
                    go == _camera.gameObject ||
                    go.transform.IsChildOf(_stageRoot.transform))
                    continue;
                UnityEngine.Object.DestroyImmediate(go);
                _owned.RemoveAt(i);
            }
        }

        T Own<T>(T value) where T : UnityEngine.Object
        {
            if (value is GameObject gameObject) _owned.Add(gameObject);
            return value;
        }

        static void SetLayerRecursive(GameObject root, int layer)
        {
            foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
                child.gameObject.layer = layer;
        }
    }
}
