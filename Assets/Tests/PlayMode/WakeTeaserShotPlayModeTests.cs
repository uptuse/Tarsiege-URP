using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Tarsiege.Tests
{
    /// <summary>
    /// Deterministic teaser shot: one Gale Rider at the bottom of a 72 m bowl while
    /// thirty-two Forge Riders crest the rim and transition Fly -> Dive -> Drift.
    /// This is an isolated presentation fixture; it does not change movement simulation.
    /// </summary>
    public sealed class WakeTeaserShotPlayModeTests
    {
        const float StageY = 7200f;
        const float BowlRadius = 72f;
        const float BowlDepth = 18f;
        const float Dt = 1f / 60f;
        const int ReviewLayer = 30;
        const int SimulationFrames = 540;
        const int CaptureEvery = 4;

        sealed class Bot
        {
            public int index;
            public JetpackArmorTier tier;
            public GameObject root;
            public GameObject marker;
            public RibbonTrail[] trails;
            public Color wakeColor;
            public float delay;
            public float duration;
            public float startX;
            public float startHeight;
            public float startDepth;
            public float passX;
            public bool visible;
            public Vector3 position;
            public Vector3 velocity;
        }

        sealed class PressureRing
        {
            public LineRenderer line;
            public Bot bot;
            public float trigger;
            public bool spawned;
            public Vector3 position;
            public Quaternion rotation;
        }

        readonly List<GameObject> _owned = new List<GameObject>();
        readonly List<Material> _materials = new List<Material>();
        readonly List<Mesh> _meshes = new List<Mesh>();
        readonly List<Bot> _bots = new List<Bot>();
        readonly List<PressureRing> _pressureRings = new List<PressureRing>();

        WakePresentationProfile _profile;
        GameObject _playerPrefab;
        RibbonTrail _template;
        GameObject _stageRoot;
        Camera _camera;
        RenderTexture _target;
        ParticleSystem _fieldSeeds;
        ParticleSystem.Particle[] _fieldParticles;
        Vector3[] _fieldParticleBases;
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
            foreach (Mesh mesh in _meshes)
                if (mesh != null) UnityEngine.Object.DestroyImmediate(mesh);
            for (int i = _owned.Count - 1; i >= 0; i--)
                if (_owned[i] != null) UnityEngine.Object.DestroyImmediate(_owned[i]);
            _pressureRings.Clear();
            _bots.Clear();
            _materials.Clear();
            _meshes.Clear();
            _owned.Clear();
            yield return null;
        }

        [UnityTest, Timeout(300000)]
        public IEnumerator CaptureOneAgainstThirtyTwoBowlTeaser()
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
                "Screenshots", "ApprovedWake", "TeaserBowl");
            Directory.CreateDirectory(_outputDirectory);
            string frameDirectory = PrepareFrameDirectory("frames");

            BuildStage();
            BuildForegroundRider();
            BuildFormation();
            BuildFieldSeeds();
            BuildPressureRings();

            _now = 0f;
            int frameIndex = 0;
            bool capturedKeyframe = false;
            for (int frame = 0; frame < SimulationFrames; frame++)
            {
                float time = frame * Dt;
                _now = time;
                UpdateBots(time);
                UpdateFieldSeeds(time);
                UpdatePressureRings(time);
                PositionCamera(time);

                if (frame % CaptureEvery == 0)
                {
                    CaptureFrame(frameDirectory, frameIndex++);
                    if (!capturedKeyframe && time >= 7.2f)
                    {
                        Capture(Path.Combine(
                            _outputDirectory, "wake_teaser_bowl_keyframe.png"));
                        capturedKeyframe = true;
                    }
                }

                if (frame % 30 == 0) yield return null;
            }

            Assert.AreEqual(SimulationFrames / CaptureEvery,
                Directory.GetFiles(frameDirectory, "frame_*.png").Length,
                "teaser frame sequence is incomplete");
            Assert.IsTrue(File.Exists(Path.Combine(
                _outputDirectory, "wake_teaser_bowl_keyframe.png")),
                "teaser keyframe was not captured");
        }

        void BuildStage()
        {
            _stageRoot = Own(new GameObject("WakeTeaser_BowlStage"));
            SetLayerRecursive(_stageRoot, ReviewLayer);

            GameObject bowl = Own(new GameObject("TeaserObjectiveBowl"));
            bowl.layer = ReviewLayer;
            bowl.transform.SetParent(_stageRoot.transform, false);
            Mesh bowlMesh = BuildBowlMesh();
            bowl.AddComponent<MeshFilter>().sharedMesh = bowlMesh;
            MeshRenderer bowlRenderer = bowl.AddComponent<MeshRenderer>();
            bowlRenderer.sharedMaterial = NewLitMaterial(
                new Color(0.075f, 0.11f, 0.15f), 0.28f, 0.54f);

            GameObject apron = GameObject.CreatePrimitive(PrimitiveType.Plane);
            Own(apron);
            apron.name = "TeaserBowlApron";
            apron.layer = ReviewLayer;
            apron.transform.SetParent(_stageRoot.transform, false);
            apron.transform.position = new Vector3(0f, StageY + BowlDepth - 0.35f, 0f);
            apron.transform.localScale = new Vector3(42f, 1f, 42f);
            Collider apronCollider = apron.GetComponent<Collider>();
            if (apronCollider != null) apronCollider.enabled = false;
            apron.GetComponent<Renderer>().sharedMaterial = NewLitMaterial(
                new Color(0.045f, 0.066f, 0.09f), 0.12f, 0.32f);

            GameObject sunObject = Own(new GameObject("TeaserSun"));
            sunObject.layer = ReviewLayer;
            sunObject.transform.SetParent(_stageRoot.transform, false);
            Light sun = sunObject.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.intensity = 1.35f;
            sun.color = new Color(0.82f, 0.9f, 1f);
            sun.transform.rotation = Quaternion.Euler(34f, -28f, 0f);

            GameObject rimLightObject = Own(new GameObject("TeaserWarmRim"));
            rimLightObject.layer = ReviewLayer;
            rimLightObject.transform.SetParent(_stageRoot.transform, false);
            rimLightObject.transform.position = new Vector3(0f, StageY + 30f, 58f);
            Light rim = rimLightObject.AddComponent<Light>();
            rim.type = LightType.Point;
            rim.range = 96f;
            rim.intensity = 260f;
            rim.color = new Color(1f, 0.34f, 0.1f);

            GameObject cameraObject = Own(new GameObject("TeaserCamera"));
            cameraObject.layer = ReviewLayer;
            cameraObject.transform.SetParent(_stageRoot.transform, false);
            _camera = cameraObject.AddComponent<Camera>();
            _camera.enabled = false;
            _camera.cullingMask = 1 << ReviewLayer;
            _camera.fieldOfView = 53f;
            _camera.aspect = 16f / 9f;
            _camera.nearClipPlane = 0.08f;
            _camera.farClipPlane = 1400f;
            _camera.clearFlags = CameraClearFlags.Skybox;
            _target = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGB32)
            {
                name = "WakeTeaserTarget"
            };
        }

        Mesh BuildBowlMesh()
        {
            const int radialSegments = 18;
            const int angularSegments = 96;
            int ringSize = angularSegments + 1;
            var vertices = new Vector3[(radialSegments + 1) * ringSize];
            var uvs = new Vector2[vertices.Length];
            var triangles = new int[radialSegments * angularSegments * 6];

            for (int ring = 0; ring <= radialSegments; ring++)
            {
                float u = ring / (float)radialSegments;
                float radius = BowlRadius * u;
                float height = BowlDepth * Mathf.Pow(u, 1.68f);
                for (int segment = 0; segment <= angularSegments; segment++)
                {
                    float angle = segment / (float)angularSegments * Mathf.PI * 2f;
                    int index = ring * ringSize + segment;
                    vertices[index] = new Vector3(
                        Mathf.Cos(angle) * radius,
                        StageY + height,
                        Mathf.Sin(angle) * radius);
                    uvs[index] = new Vector2(segment / (float)angularSegments, u);
                }
            }

            int triangle = 0;
            for (int ring = 0; ring < radialSegments; ring++)
            for (int segment = 0; segment < angularSegments; segment++)
            {
                int a = ring * ringSize + segment;
                int b = (ring + 1) * ringSize + segment;
                int c = b + 1;
                int d = a + 1;
                triangles[triangle++] = a;
                triangles[triangle++] = c;
                triangles[triangle++] = b;
                triangles[triangle++] = a;
                triangles[triangle++] = d;
                triangles[triangle++] = c;
            }

            var mesh = new Mesh { name = "WakeTeaser_ObjectiveBowl" };
            mesh.vertices = vertices;
            mesh.uv = uvs;
            mesh.triangles = triangles;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            _meshes.Add(mesh);
            return mesh;
        }

        void BuildForegroundRider()
        {
            GameObject rider = BuildProductionMarker(
                "TeaserForeground_GaleRoamer", Team.Alpha, JetpackArmorTier.Medium);
            rider.transform.position = new Vector3(0f, StageY + 0.45f, -1.5f);
            rider.transform.rotation = Quaternion.LookRotation(Vector3.forward, Vector3.up);
        }

        void BuildFormation()
        {
            // Kites: high, fast flanks. Roamers: the readable central body.
            // Breakers: delayed, low, direct pressure through the middle.
            for (int i = 0; i < 8; i++)
            {
                float side = i < 4 ? -1f : 1f;
                float lane = i % 4;
                AddBot(JetpackArmorTier.Light,
                    side * (34f + lane * 7.5f), 1.1f + lane * 0.10f,
                    43f + lane * 2.2f, 8f + lane * 2f,
                    side * (11f + lane * 2.2f));
            }

            for (int i = 0; i < 16; i++)
            {
                float lane = i - 7.5f;
                AddBot(JetpackArmorTier.Medium,
                    lane * 5.7f, 1.58f + (i % 4) * 0.09f,
                    35f + (i % 3) * 2.1f, 4f + (i % 4) * 2f,
                    Mathf.Clamp(lane * 1.75f, -18f, 18f));
            }

            for (int i = 0; i < 8; i++)
            {
                float lane = i - 3.5f;
                AddBot(JetpackArmorTier.Heavy,
                    lane * 6.3f, 2.28f + (i % 3) * 0.12f,
                    27f + (i % 2) * 1.8f, 0f,
                    lane * 3.2f);
            }

            Assert.AreEqual(32, _bots.Count, "teaser formation must contain 32 bots");
        }

        void AddBot(JetpackArmorTier tier, float startX, float delay,
            float height, float depthOffset, float passX)
        {
            int index = _bots.Count;
            var bot = new Bot
            {
                index = index,
                tier = tier,
                root = Own(new GameObject("TeaserBot_" + index.ToString("00"))),
                trails = new RibbonTrail[2],
                wakeColor = _profile.ColorFor(Team.Beta, tier),
                delay = delay,
                duration = tier == JetpackArmorTier.Light ? 7.4f :
                    tier == JetpackArmorTier.Heavy ? 6.4f : 7.0f,
                startX = startX,
                startHeight = height,
                startDepth = depthOffset,
                passX = passX
            };
            bot.root.layer = ReviewLayer;
            bot.root.transform.SetParent(_stageRoot.transform, false);

            for (int strand = 0; strand < bot.trails.Length; strand++)
            {
                GameObject trailObject = UnityEngine.Object.Instantiate(
                    _template.gameObject, bot.root.transform);
                Own(trailObject);
                trailObject.name = bot.root.name + "_Strand_" + strand;
                trailObject.transform.localPosition = new Vector3(
                    (strand - 0.5f) * 0.46f, 0.08f, 0f);
                SetLayerRecursive(trailObject, ReviewLayer);
                trailObject.SetActive(true);
                RibbonTrail trail = trailObject.GetComponent<RibbonTrail>();
                trail.enabled = false;
                trail.SetViewCamera(_camera);
                trail.SetWakePalette(bot.wakeColor,
                    _profile.AccentFor(Team.Beta, bot.tier));
                trail.ClearRibbon();
                bot.trails[strand] = trail;
            }

            bot.marker = BuildProductionMarker(
                bot.root.name + "_Forge", Team.Beta, tier);
            bot.marker.SetActive(false);
            bot.root.SetActive(false);
            _bots.Add(bot);
        }

        GameObject BuildProductionMarker(
            string name, Team team, JetpackArmorTier tier)
        {
            GameObject marker = UnityEngine.Object.Instantiate(_playerPrefab);
            Own(marker);
            marker.name = name;
            PlayerAvatar avatar = marker.GetComponent<PlayerAvatar>();
            if (avatar != null) avatar.SetTeam(team);

            string armorName = tier == JetpackArmorTier.Light ? "Light" :
                tier == JetpackArmorTier.Heavy ? "Heavy" : "Medium";
            ArmorDefinition armor = Resources.Load<ArmorDefinition>(
                "Data/Armors/" + armorName);
            PlayerMotor motor = marker.GetComponent<PlayerMotor>();
            if (motor != null && armor != null) motor.ApplyArmor(armor);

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
            foreach (Camera camera in marker.GetComponentsInChildren<Camera>(true))
                camera.enabled = false;
            foreach (Light light in marker.GetComponentsInChildren<Light>(true))
                light.enabled = false;
            SetLayerRecursive(marker, ReviewLayer);
            return marker;
        }

        void BuildFieldSeeds()
        {
            GameObject go = Own(new GameObject("TeaserSharedFieldSeeds"));
            go.layer = ReviewLayer;
            go.transform.SetParent(_stageRoot.transform, false);
            _fieldSeeds = go.AddComponent<ParticleSystem>();
            _fieldSeeds.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = _fieldSeeds.main;
            main.playOnAwake = false;
            main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 180;
            main.startLifetime = 20f;
            main.startSize = 0.08f;

            ParticleSystemRenderer renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
            renderer.sharedMaterial = NewParticleMaterial();

            const int count = 160;
            _fieldParticles = new ParticleSystem.Particle[count];
            _fieldParticleBases = new Vector3[count];
            var random = new System.Random(77119);
            for (int i = 0; i < count; i++)
            {
                float x = Mathf.Lerp(-37f, 37f, (float)random.NextDouble());
                float z = Mathf.Lerp(-8f, 55f, (float)random.NextDouble());
                Vector3 surface = BowlSurface(new Vector3(x, 0f, z));
                float lift = Mathf.Lerp(0.35f, 7.5f, (float)random.NextDouble());
                _fieldParticleBases[i] = surface + Vector3.up * lift;
                _fieldParticles[i].position = _fieldParticleBases[i];
                _fieldParticles[i].startLifetime = 20f;
                _fieldParticles[i].remainingLifetime = 20f;
                _fieldParticles[i].startSize = Mathf.Lerp(
                    0.015f, 0.055f, (float)random.NextDouble());
                _fieldParticles[i].startColor = new Color(
                    0.68f, 0.86f, 1f, Mathf.Lerp(
                        0.08f, 0.22f, (float)random.NextDouble()));
            }
            _fieldSeeds.SetParticles(_fieldParticles, count);
            _fieldSeeds.Pause(false);
        }

        void BuildPressureRings()
        {
            AddPressureRing(_bots[1], 4.85f);
            AddPressureRing(_bots[20], 5.35f);
            AddPressureRing(_bots[27], 6.05f);
            AddPressureRing(_bots[30], 7.82f);
        }

        void AddPressureRing(Bot bot, float trigger)
        {
            GameObject go = Own(new GameObject(
                "PressureRing_" + _pressureRings.Count));
            go.layer = ReviewLayer;
            go.transform.SetParent(_stageRoot.transform, false);
            LineRenderer line = go.AddComponent<LineRenderer>();
            line.enabled = false;
            line.loop = true;
            line.useWorldSpace = false;
            line.positionCount = 64;
            line.widthMultiplier = 0.12f;
            line.numCornerVertices = 2;
            line.sharedMaterial = NewParticleMaterial();
            for (int i = 0; i < line.positionCount; i++)
            {
                float angle = i / (float)line.positionCount * Mathf.PI * 2f;
                line.SetPosition(i, new Vector3(
                    Mathf.Cos(angle), Mathf.Sin(angle), 0f));
            }
            _pressureRings.Add(new PressureRing
            {
                line = line,
                bot = bot,
                trigger = trigger
            });
        }

        void UpdateBots(float time)
        {
            foreach (Bot bot in _bots)
            {
                float u = (time - bot.delay) / bot.duration;
                if (u < 0f)
                {
                    if (bot.visible)
                    {
                        bot.visible = false;
                        bot.marker.SetActive(false);
                        bot.root.SetActive(false);
                    }
                    continue;
                }

                if (!bot.visible)
                {
                    bot.visible = true;
                    bot.root.SetActive(true);
                    bot.marker.SetActive(true);
                    foreach (RibbonTrail trail in bot.trails) trail.ClearRibbon();
                }

                bool arrived = u >= 1f;
                u = Mathf.Clamp01(u);
                Vector3 position = EvaluateBotPosition(bot, u);
                float previousU = Mathf.Max(0f, u - Dt / bot.duration);
                Vector3 previous = EvaluateBotPosition(bot, previousU);
                Vector3 velocity = (position - previous) / Dt;
                if (velocity.sqrMagnitude < 0.01f) velocity = Vector3.forward * 18f;
                bot.position = position;
                bot.velocity = velocity;

                WakeMovementState state = u < 0.31f
                    ? WakeMovementState.Fly
                    : u < 0.78f
                        ? WakeMovementState.Dive
                        : WakeMovementState.Drift;
                bool surface = state == WakeMovementState.Drift;
                Vector3 surfacePoint = surface ? BowlSurface(position) : Vector3.zero;
                Vector3 surfaceNormal = surface ? BowlNormal(position) : Vector3.up;
                TickBot(bot, position, velocity, state,
                    surface, surfacePoint, surfaceNormal, !arrived);
            }
        }

        Vector3 EvaluateBotPosition(Bot bot, float u)
        {
            float sideBias = Mathf.Sin((bot.index + 1) * 2.17f) * 2.6f;
            Vector3 p0 = new Vector3(
                bot.startX, StageY + bot.startHeight,
                94f + bot.startDepth);
            Vector3 p1 = new Vector3(
                bot.startX * 0.92f + sideBias,
                StageY + bot.startHeight + 5f,
                69f + bot.startDepth * 0.35f);
            Vector3 p2 = new Vector3(
                bot.startX * 0.55f,
                StageY + 11f + (bot.tier == JetpackArmorTier.Light ? 6f :
                    bot.tier == JetpackArmorTier.Heavy ? 0f : 3f),
                27f);

            if (u < 0.78f)
            {
                float t = u / 0.78f;
                float inv = 1f - t;
                return inv * inv * p0 + 2f * inv * t * p1 + t * t * p2;
            }

            float drift = Smoothstep01((u - 0.78f) / 0.22f);
            float x = Mathf.Lerp(p2.x, bot.passX, drift);
            float z = Mathf.Lerp(p2.z, -5f - bot.index % 3 * 1.8f, drift);
            Vector3 surface = BowlSurface(new Vector3(x, 0f, z));
            return surface + BowlNormal(surface) *
                (bot.tier == JetpackArmorTier.Heavy ? 1.65f : 1.35f);
        }

        void TickBot(Bot bot, Vector3 position, Vector3 velocity,
            WakeMovementState state, bool surface,
            Vector3 surfacePoint, Vector3 surfaceNormal, bool emitting)
        {
            bot.root.transform.position = position;
            bot.root.transform.rotation = Quaternion.LookRotation(
                velocity.normalized, surface ? surfaceNormal : Vector3.up);
            bot.marker.transform.position = position;
            bot.marker.transform.rotation = bot.root.transform.rotation;

            float distance = Vector3.Distance(_camera.transform.position, position);
            WakeQualityTier tier = distance <= 35f ? WakeQualityTier.Near :
                distance <= 90f ? WakeQualityTier.Mid : WakeQualityTier.Far;
            WakeStateStyle style = _profile.GetStateStyle(state);
            WakeQualitySettings quality = _profile.GetQuality(tier);
            bool detailedStrands = tier == WakeQualityTier.Near &&
                (bot.index % 6 == 0 ||
                 bot.tier == JetpackArmorTier.Heavy && bot.index >= 28);
            float speed = velocity.magnitude;
            for (int i = 0; i < bot.trails.Length; i++)
            {
                RibbonTrail trail = bot.trails[i];
                trail.SetPresentation(style, quality,
                    _profile.WidthFor(bot.tier), false,
                    _profile.keyCoreColor, 0f);
                trail.SetWakePalette(bot.wakeColor,
                    _profile.AccentFor(Team.Beta, bot.tier));
                trail.SetMotion(Mathf.Clamp01(speed / 50f), velocity,
                    -velocity.normalized);
                trail.SetSurfaceContact(surface, surfacePoint, surfaceNormal, null);
                trail.SetEmitting(emitting && (i == 0 || detailedStrands), false);
                trail.PresentationTick(_now, Dt);
            }
        }

        void UpdateFieldSeeds(float time)
        {
            if (_fieldSeeds == null || _fieldParticles == null) return;
            float pressure = Smoothstep01((time - 4.6f) / 3.2f);
            for (int i = 0; i < _fieldParticles.Length; i++)
            {
                Vector3 seed = _fieldParticleBases[i];
                float phase = i * 1.618f + time * 1.4f;
                float proximity = Mathf.Clamp01((58f - seed.z) / 48f);
                float wave = pressure * proximity;
                Vector3 displaced = seed + new Vector3(
                    Mathf.Sin(phase) * (0.08f + wave * 0.65f),
                    Mathf.Cos(phase * 0.73f) * (0.05f + wave * 0.34f),
                    -wave * (0.5f + (i % 7) * 0.16f));
                _fieldParticles[i].position = displaced;
                _fieldParticles[i].remainingLifetime = 20f;
            }
            _fieldSeeds.SetParticles(_fieldParticles, _fieldParticles.Length);
        }

        void UpdatePressureRings(float time)
        {
            foreach (PressureRing ring in _pressureRings)
            {
                float age = time - ring.trigger;
                if (age < 0f || age > 0.72f || !ring.bot.visible)
                {
                    ring.line.enabled = false;
                    continue;
                }

                if (!ring.spawned)
                {
                    ring.spawned = true;
                    ring.position = ring.bot.position;
                    ring.rotation = Quaternion.LookRotation(
                        ring.bot.velocity.normalized, Vector3.up);
                }

                float t = Mathf.Clamp01(age / 0.72f);
                ring.line.enabled = true;
                ring.line.transform.position = ring.position;
                ring.line.transform.rotation = ring.rotation;
                ring.line.transform.localScale = Vector3.one * Mathf.Lerp(0.55f, 9.5f, t);
                Color color = Color.Lerp(ring.bot.wakeColor, Color.white, 0.46f);
                color.a = Mathf.Pow(1f - t, 1.7f) * 0.72f;
                ring.line.startColor = color;
                ring.line.endColor = color;
                ring.line.widthMultiplier = Mathf.Lerp(0.16f, 0.035f, t);
            }
        }

        void PositionCamera(float time)
        {
            float threat = Smoothstep01((time - 3.5f) / 5f);
            Vector3 position = Vector3.Lerp(
                new Vector3(0f, StageY + 4.35f, -11.2f),
                new Vector3(0f, StageY + 4.0f, -10.2f), threat);
            Vector3 target = Vector3.Lerp(
                new Vector3(0f, StageY + 10.5f, 44f),
                new Vector3(0f, StageY + 6.2f, 24f), threat);

            float impact = Mathf.Clamp01((time - 7.82f) / 0.6f) *
                Mathf.Clamp01((8.7f - time) / 0.7f);
            position += new Vector3(
                Mathf.Sin(time * 79f) * 0.075f,
                Mathf.Cos(time * 61f) * 0.045f, 0f) * impact;
            _camera.transform.position = position;
            _camera.transform.LookAt(target, Vector3.up);
            _camera.fieldOfView = Mathf.Lerp(52f, 51f, threat);
        }

        Vector3 BowlSurface(Vector3 position)
        {
            float radius = Mathf.Min(BowlRadius,
                new Vector2(position.x, position.z).magnitude);
            float u = Mathf.Clamp01(radius / BowlRadius);
            return new Vector3(position.x,
                StageY + BowlDepth * Mathf.Pow(u, 1.68f), position.z);
        }

        Vector3 BowlNormal(Vector3 position)
        {
            float radius = new Vector2(position.x, position.z).magnitude;
            if (radius < 0.001f) return Vector3.up;
            float u = Mathf.Clamp01(radius / BowlRadius);
            float slope = BowlDepth * 1.68f / BowlRadius * Mathf.Pow(u, 0.68f);
            return new Vector3(
                -position.x / radius * slope,
                1f,
                -position.z / radius * slope).normalized;
        }

        Material NewLitMaterial(Color color, float metallic, float smoothness)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) shader = Shader.Find("Standard");
            var material = new Material(shader) { color = color };
            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);
            if (material.HasProperty("_Metallic")) material.SetFloat("_Metallic", metallic);
            if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", smoothness);
            _materials.Add(material);
            return material;
        }

        Material NewParticleMaterial()
        {
            Shader shader = Shader.Find("Tarsiege/TeamParticle");
            if (shader == null)
                shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            var material = new Material(shader);
            if (material.HasProperty("_BaseColor"))
                material.SetColor("_BaseColor", Color.white);
            _materials.Add(material);
            return material;
        }

        string PrepareFrameDirectory(string name)
        {
            string directory = Path.Combine(_outputDirectory, name);
            Directory.CreateDirectory(directory);
            foreach (string file in Directory.GetFiles(directory, "frame_*.png"))
                File.Delete(file);
            return directory;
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

        T Own<T>(T value) where T : UnityEngine.Object
        {
            if (value is GameObject gameObject) _owned.Add(gameObject);
            return value;
        }

        static float Smoothstep01(float value)
        {
            float t = Mathf.Clamp01(value);
            return t * t * (3f - 2f * t);
        }

        static void SetLayerRecursive(GameObject root, int layer)
        {
            foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
                child.gameObject.layer = layer;
        }
    }
}
