using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Tarsiege
{
    /// <summary>
    /// Shipping teaser sequence: a Gale Roamer at the bottom of an objective bowl while
    /// thirty-two Forge Riders crest, Dive, and close through the lens. The sequence is
    /// deterministic and consumes the same Wake profile as gameplay.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class WakeTeaserBowlDirector : MonoBehaviour
    {
        public const int IncomingRiderCount = 32;
        public const float Duration = 9f;

        const float BowlRadius = 72f;
        const float BowlDepth = 18f;
        const float PresentationStep = 1f / 60f;

        [Header("Playback")]
        [SerializeField] bool playOnStart = true;
        [SerializeField] bool loop = true;
        [SerializeField] Camera shotCamera;
        [SerializeField] Light keyLight;

        [Header("Replaceable teaser audio")]
        [SerializeField] AudioClip windLoop;
        [SerializeField] AudioClip rumbleLoop;
        [SerializeField] AudioClip jetLoop;
        [SerializeField] AudioClip pressureImpact;

        sealed class Bot
        {
            public int index;
            public JetpackArmorTier tier;
            public GameObject root;
            public GameObject marker;
            public RibbonTrail[] trails;
            public Color wakeColor;
            public Color wakeAccent;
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
        Transform _stage;
        ParticleSystem _fieldSeeds;
        ParticleSystem.Particle[] _fieldParticles;
        Vector3[] _fieldParticleBases;
        VolumeProfile _runtimeVolumeProfile;
        AudioSource _windSource;
        AudioSource _rumbleSource;
        AudioSource _jetSource;
        AudioSource _impactSource;
        float _time;
        bool _initialized;
        bool _manualPlayback;
        bool _impactPlayed;

        public Camera ShotCamera => shotCamera;
        public float CurrentTime => _time;
        public int BotCount => _bots.Count;
        public int PhysicalRibbonCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < _bots.Count; i++)
                    if (_bots[i].trails != null) count += _bots[i].trails.Length;
                return count;
            }
        }
        public bool UsesOnlyPhysicalEmitters
        {
            get
            {
                for (int botIndex = 0; botIndex < _bots.Count; botIndex++)
                {
                    RibbonTrail[] trails = _bots[botIndex].trails;
                    if (trails == null) return false;
                    for (int i = 0; i < trails.Length; i++)
                        if (trails[i] == null || trails[i].VortexMode ||
                            trails[i].transform.parent == null ||
                            !trails[i].transform.parent.name.StartsWith(
                                "JetEmitter_", StringComparison.Ordinal))
                            return false;
                }
                return true;
            }
        }
        public bool Initialized => _initialized;

        public void ConfigureScene(
            Camera camera, Light sun, AudioClip wind, AudioClip rumble,
            AudioClip jets, AudioClip impact)
        {
            shotCamera = camera;
            keyLight = sun;
            windLoop = wind;
            rumbleLoop = rumble;
            jetLoop = jets;
            pressureImpact = impact;
        }

        public void SetManualPlayback(bool manual)
        {
            _manualPlayback = manual;
        }

        void Start()
        {
            if (playOnStart) Initialize();
        }

        void Update()
        {
            if (!_initialized || _manualPlayback) return;
            float next = _time + Time.deltaTime;
            if (next >= Duration && loop)
            {
                ResetPlayback();
                next %= Duration;
            }
            EvaluateAt(next);
        }

        public void Initialize()
        {
            if (_initialized) return;
            _profile = Resources.Load<WakePresentationProfile>(
                "Data/Presentation/WakePresentation");
            _playerPrefab = Resources.Load<GameObject>("Prefabs/Player/Player");
            if (_profile == null || _playerPrefab == null)
            {
                Debug.LogError("[WakeTeaser] Canonical Wake profile or Player prefab missing.");
                enabled = false;
                return;
            }

            RibbonTrail[] candidates =
                _playerPrefab.GetComponentsInChildren<RibbonTrail>(true);
            bool hasMainRibbon = false;
            for (int i = 0; i < candidates.Length; i++)
                if (!candidates[i].VortexMode) { hasMainRibbon = true; break; }
            if (!hasMainRibbon)
            {
                Debug.LogError("[WakeTeaser] Production main RibbonTrail template missing.");
                enabled = false;
                return;
            }

            ConfigureCameraAndLighting();
            BuildStage();
            BuildForegroundRider();
            BuildFormation();
            BuildFieldSeeds();
            BuildPressureRings();
            BuildLocalPost();
            BuildAudio();
            _initialized = true;
            ResetPlayback();
            EvaluateAt(0f);
            if (!_manualPlayback) StartAudio();
        }

        public void EvaluateAt(float time)
        {
            if (!_initialized) Initialize();
            if (!_initialized) return;
            _time = Mathf.Clamp(time, 0f, Duration);
            UpdateBots(_time);
            UpdateFieldSeeds(_time);
            UpdatePressureRings(_time);
            PositionCamera(_time);
            UpdateAudio(_time);
        }

        public void ResetPlayback()
        {
            _time = 0f;
            _impactPlayed = false;
            for (int i = 0; i < _bots.Count; i++)
            {
                Bot bot = _bots[i];
                bot.visible = false;
                if (bot.marker != null) bot.marker.SetActive(false);
                if (bot.root != null) bot.root.SetActive(false);
                if (bot.trails != null)
                    for (int trail = 0; trail < bot.trails.Length; trail++)
                        if (bot.trails[trail] != null)
                            bot.trails[trail].ClearRibbon();
            }
            for (int i = 0; i < _pressureRings.Count; i++)
            {
                _pressureRings[i].spawned = false;
                if (_pressureRings[i].line != null)
                    _pressureRings[i].line.enabled = false;
            }
        }

        void ConfigureCameraAndLighting()
        {
            if (shotCamera == null) shotCamera = Camera.main;
            if (shotCamera == null)
            {
                GameObject cameraObject = Own(new GameObject("WakeTeaserCamera"));
                cameraObject.tag = "MainCamera";
                shotCamera = cameraObject.AddComponent<Camera>();
            }
            shotCamera.fieldOfView = 52f;
            shotCamera.nearClipPlane = 0.08f;
            shotCamera.farClipPlane = 1400f;
            shotCamera.clearFlags = CameraClearFlags.Skybox;
            UniversalAdditionalCameraData cameraData =
                shotCamera.GetUniversalAdditionalCameraData();
            cameraData.renderPostProcessing = true;

            if (keyLight == null) keyLight = UnityEngine.Object.FindAnyObjectByType<Light>();
            if (keyLight == null)
            {
                GameObject lightObject = Own(new GameObject("WakeTeaserKey"));
                keyLight = lightObject.AddComponent<Light>();
            }
            keyLight.type = LightType.Directional;
            keyLight.intensity = 1.35f;
            keyLight.color = new Color(0.82f, 0.9f, 1f);
            keyLight.transform.rotation = Quaternion.Euler(34f, -28f, 0f);
        }

        void BuildStage()
        {
            GameObject stageObject = Own(new GameObject("WakeTeaser_BowlStage"));
            stageObject.transform.SetParent(transform, false);
            _stage = stageObject.transform;

            GameObject bowl = Own(new GameObject("TeaserObjectiveBowl"));
            bowl.transform.SetParent(_stage, false);
            bowl.AddComponent<MeshFilter>().sharedMesh = BuildBowlMesh();
            bowl.AddComponent<MeshRenderer>().sharedMaterial = NewLitMaterial(
                new Color(0.075f, 0.11f, 0.15f), 0.28f, 0.54f);

            GameObject apron = GameObject.CreatePrimitive(PrimitiveType.Plane);
            Own(apron);
            apron.name = "TeaserBowlApron";
            apron.transform.SetParent(_stage, false);
            apron.transform.position = new Vector3(0f, BowlDepth - 0.35f, 0f);
            apron.transform.localScale = new Vector3(42f, 1f, 42f);
            Collider apronCollider = apron.GetComponent<Collider>();
            if (apronCollider != null) apronCollider.enabled = false;
            apron.GetComponent<Renderer>().sharedMaterial = NewLitMaterial(
                new Color(0.045f, 0.066f, 0.09f), 0.12f, 0.32f);

            GameObject rimObject = Own(new GameObject("WakeTeaserWarmRim"));
            rimObject.transform.SetParent(_stage, false);
            rimObject.transform.position = new Vector3(0f, 30f, 58f);
            Light rim = rimObject.AddComponent<Light>();
            rim.type = LightType.Point;
            rim.range = 96f;
            rim.intensity = 260f;
            rim.color = new Color(1f, 0.34f, 0.1f);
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
                        Mathf.Cos(angle) * radius, height,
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
                "TeaserForeground_GaleRoamer", Team.Alpha,
                JetpackArmorTier.Medium);
            rider.transform.position = new Vector3(0f, 0.45f, -1.5f);
            rider.transform.rotation = Quaternion.LookRotation(Vector3.forward);
        }

        void BuildFormation()
        {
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
                    27f + (i % 2) * 1.8f, 0f, lane * 3.2f);
            }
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
                wakeColor = _profile.ColorFor(Team.Beta, tier),
                wakeAccent = _profile.AccentFor(Team.Beta, tier),
                delay = delay,
                duration = tier == JetpackArmorTier.Light ? 7.4f :
                    tier == JetpackArmorTier.Heavy ? 6.4f : 7f,
                startX = startX,
                startHeight = height,
                startDepth = depthOffset,
                passX = passX
            };
            bot.root.transform.SetParent(_stage, false);

            bot.marker = BuildProductionMarker(
                bot.root.name + "_Forge", Team.Beta, tier);
            bot.trails = FindPhysicalMainRibbons(bot.marker, tier);
            int expected = _profile.GetClassStyle(tier).physicalWingCount;
            if (bot.trails.Length != expected)
                Debug.LogError("[WakeTeaser] " + tier + " bot " + index +
                    " resolved " + bot.trails.Length + " physical Wake emitters; expected " +
                    expected + ".");
            for (int strand = 0; strand < bot.trails.Length; strand++)
            {
                RibbonTrail trail = bot.trails[strand];
                trail.SetViewCamera(shotCamera);
                trail.SetWakePalette(bot.wakeColor, bot.wakeAccent);
                trail.ClearRibbon();
            }
            bot.marker.SetActive(false);
            bot.root.SetActive(false);
            _bots.Add(bot);
        }

        static RibbonTrail[] FindPhysicalMainRibbons(
            GameObject marker, JetpackArmorTier tier)
        {
            string rigName = "JetRig_" + (tier == JetpackArmorTier.Light
                ? "Light" : tier == JetpackArmorTier.Heavy ? "Heavy" : "Medium");
            var found = new List<RibbonTrail>(4);
            RibbonTrail[] candidates =
                marker.GetComponentsInChildren<RibbonTrail>(true);
            for (int i = 0; i < candidates.Length; i++)
            {
                RibbonTrail candidate = candidates[i];
                if (candidate.VortexMode || candidate.transform.parent == null ||
                    !candidate.transform.parent.name.StartsWith(
                        "JetEmitter_", StringComparison.Ordinal))
                    continue;
                Transform ancestor = candidate.transform;
                while (ancestor != null && ancestor.name != rigName)
                    ancestor = ancestor.parent;
                if (ancestor != null) found.Add(candidate);
            }
            return found.ToArray();
        }

        GameObject BuildProductionMarker(
            string objectName, Team team, JetpackArmorTier tier)
        {
            GameObject marker = UnityEngine.Object.Instantiate(_playerPrefab);
            Own(marker);
            marker.name = objectName;
            PlayerAvatar avatar = marker.GetComponent<PlayerAvatar>();
            if (avatar != null) avatar.SetTeam(team);

            string armorName = tier == JetpackArmorTier.Light ? "Light" :
                tier == JetpackArmorTier.Heavy ? "Heavy" : "Medium";
            ArmorDefinition armor = Resources.Load<ArmorDefinition>(
                "Data/Armors/" + armorName);
            PlayerMotor motor = marker.GetComponent<PlayerMotor>();
            if (motor != null && armor != null) motor.ApplyArmor(armor);

            RibbonTrail[] markerTrails =
                marker.GetComponentsInChildren<RibbonTrail>(true);
            for (int i = 0; i < markerTrails.Length; i++)
            {
                markerTrails[i].SetEmitting(false, true);
                markerTrails[i].enabled = false;
                if (markerTrails[i].VortexMode)
                    markerTrails[i].gameObject.SetActive(false);
            }
            MonoBehaviour[] behaviours =
                marker.GetComponentsInChildren<MonoBehaviour>(true);
            for (int i = 0; i < behaviours.Length; i++) behaviours[i].enabled = false;
            Collider[] colliders = marker.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < colliders.Length; i++) colliders[i].enabled = false;
            AudioSource[] sources = marker.GetComponentsInChildren<AudioSource>(true);
            for (int i = 0; i < sources.Length; i++) sources[i].enabled = false;
            Camera[] cameras = marker.GetComponentsInChildren<Camera>(true);
            for (int i = 0; i < cameras.Length; i++) cameras[i].enabled = false;
            Light[] lights = marker.GetComponentsInChildren<Light>(true);
            for (int i = 0; i < lights.Length; i++) lights[i].enabled = false;
            return marker;
        }

        void BuildFieldSeeds()
        {
            GameObject field = Own(new GameObject("TeaserSharedFieldSeeds"));
            field.transform.SetParent(_stage, false);
            _fieldSeeds = field.AddComponent<ParticleSystem>();
            _fieldSeeds.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            ParticleSystem.MainModule main = _fieldSeeds.main;
            main.playOnAwake = false;
            main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 180;
            main.startLifetime = 20f;
            main.startSize = 0.04f;
            field.GetComponent<ParticleSystemRenderer>().sharedMaterial =
                NewParticleMaterial();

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
                Color fieldColor = _profile.particleSurfaceWash;
                fieldColor.a = Mathf.Lerp(
                    0.08f, 0.22f, (float)random.NextDouble());
                _fieldParticles[i].startColor = fieldColor;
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
            GameObject ringObject = Own(new GameObject(
                "PressureRing_" + _pressureRings.Count));
            ringObject.transform.SetParent(_stage, false);
            LineRenderer line = ringObject.AddComponent<LineRenderer>();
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
                line.SetPosition(i, new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f));
            }
            _pressureRings.Add(new PressureRing
            {
                line = line,
                bot = bot,
                trigger = trigger
            });
        }

        void BuildLocalPost()
        {
            GameObject volumeObject = Own(new GameObject("WakeTeaserLocalVolume"));
            volumeObject.transform.SetParent(transform, false);
            Volume volume = volumeObject.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = 100f;
            _runtimeVolumeProfile = ScriptableObject.CreateInstance<VolumeProfile>();
            _runtimeVolumeProfile.name = "WakeTeaser_RuntimeVolume";
            Bloom bloom = _runtimeVolumeProfile.Add<Bloom>(true);
            bloom.intensity.Override(0.42f);
            bloom.threshold.Override(1.08f);
            bloom.scatter.Override(0.55f);
            ColorAdjustments color =
                _runtimeVolumeProfile.Add<ColorAdjustments>(true);
            color.postExposure.Override(-0.08f);
            color.contrast.Override(12f);
            color.colorFilter.Override(new Color(0.92f, 0.96f, 1f));
            Vignette vignette = _runtimeVolumeProfile.Add<Vignette>(true);
            vignette.intensity.Override(0.22f);
            vignette.smoothness.Override(0.42f);
            volume.profile = _runtimeVolumeProfile;
        }

        void BuildAudio()
        {
            _windSource = CreateAudioSource("WakeTeaser_Wind", windLoop, true);
            _rumbleSource = CreateAudioSource("WakeTeaser_Rumble", rumbleLoop, true);
            _jetSource = CreateAudioSource("WakeTeaser_Jets", jetLoop, true);
            _impactSource = CreateAudioSource(
                "WakeTeaser_PressureImpact", pressureImpact, false);
        }

        AudioSource CreateAudioSource(string objectName, AudioClip clip, bool audioLoop)
        {
            GameObject audioObject = Own(new GameObject(objectName));
            audioObject.transform.SetParent(transform, false);
            AudioSource source = audioObject.AddComponent<AudioSource>();
            source.clip = clip;
            source.loop = audioLoop;
            source.playOnAwake = false;
            source.spatialBlend = 0f;
            source.volume = 0f;
            return source;
        }

        void StartAudio()
        {
            if (_windSource != null && _windSource.clip != null) _windSource.Play();
            if (_rumbleSource != null && _rumbleSource.clip != null) _rumbleSource.Play();
            if (_jetSource != null && _jetSource.clip != null) _jetSource.Play();
        }

        void UpdateAudio(float time)
        {
            float threat = Smoothstep01((time - 1.4f) / 6.2f);
            if (_windSource != null) _windSource.volume = Mathf.Lerp(0.22f, 0.08f, threat);
            if (_rumbleSource != null)
            {
                _rumbleSource.volume = Mathf.Lerp(0.015f, 0.52f, threat);
                _rumbleSource.pitch = Mathf.Lerp(0.66f, 0.90f, threat);
            }
            if (_jetSource != null)
            {
                _jetSource.volume = Smoothstep01((time - 2.2f) / 4.8f) * 0.48f;
                _jetSource.pitch = Mathf.Lerp(0.72f, 1.08f, threat);
            }
            if (!_manualPlayback && !_impactPlayed && time >= 7.72f)
            {
                _impactPlayed = true;
                if (_impactSource != null && _impactSource.clip != null)
                    _impactSource.Play();
            }
        }

        void UpdateBots(float time)
        {
            for (int b = 0; b < _bots.Count; b++)
            {
                Bot bot = _bots[b];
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
                    for (int i = 0; i < bot.trails.Length; i++)
                        bot.trails[i].ClearRibbon();
                }

                bool arrived = u >= 1f;
                u = Mathf.Clamp01(u);
                Vector3 position = EvaluateBotPosition(bot, u);
                float previousU = Mathf.Max(0f, u - PresentationStep / bot.duration);
                Vector3 previous = EvaluateBotPosition(bot, previousU);
                Vector3 velocity = (position - previous) / PresentationStep;
                if (velocity.sqrMagnitude < 0.01f) velocity = Vector3.forward * 18f;
                bot.position = position;
                bot.velocity = velocity;

                WakeMovementState state = u < 0.31f
                    ? WakeMovementState.Fly
                    : u < 0.78f ? WakeMovementState.Dive : WakeMovementState.Drift;
                bool surface = state == WakeMovementState.Drift;
                Vector3 surfacePoint = surface ? BowlSurface(position) : Vector3.zero;
                Vector3 surfaceNormal = surface ? BowlNormal(position) : Vector3.up;
                TickBot(bot, position, velocity, state, surface,
                    surfacePoint, surfaceNormal, !arrived);
            }
        }

        Vector3 EvaluateBotPosition(Bot bot, float u)
        {
            float sideBias = Mathf.Sin((bot.index + 1) * 2.17f) * 2.6f;
            Vector3 p0 = new Vector3(
                bot.startX, bot.startHeight, 94f + bot.startDepth);
            Vector3 p1 = new Vector3(
                bot.startX * 0.92f + sideBias, bot.startHeight + 5f,
                69f + bot.startDepth * 0.35f);
            Vector3 p2 = new Vector3(
                bot.startX * 0.55f,
                11f + (bot.tier == JetpackArmorTier.Light ? 6f :
                    bot.tier == JetpackArmorTier.Heavy ? 0f : 3f), 27f);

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
            WakeMovementState state, bool surface, Vector3 surfacePoint,
            Vector3 surfaceNormal, bool emitting)
        {
            bot.root.transform.position = position;
            bot.root.transform.rotation = Quaternion.LookRotation(
                velocity.normalized, surface ? surfaceNormal : Vector3.up);
            bot.marker.transform.position = position;
            bot.marker.transform.rotation = bot.root.transform.rotation;

            float distance = Vector3.Distance(shotCamera.transform.position, position);
            WakeQualityTier qualityTier = distance <= 35f ? WakeQualityTier.Near :
                distance <= 90f ? WakeQualityTier.Mid : WakeQualityTier.Far;
            WakeStateStyle style = _profile.GetStateStyle(state);
            WakeQualitySettings quality = _profile.GetQuality(qualityTier);
            WakeClassStyle classStyle = _profile.GetClassStyle(bot.tier);
            int strandBudget = _profile.StrandBudgetFor(
                bot.tier, qualityTier, bot.trails.Length);
            float speed = velocity.magnitude;
            for (int i = 0; i < bot.trails.Length; i++)
            {
                RibbonTrail trail = bot.trails[i];
                trail.SetFrameCharacter(classStyle);
                float lateral = bot.marker.transform.InverseTransformPoint(
                    trail.transform.position).x;
                trail.SetEmitterSignature(
                    i, bot.trails.Length,
                    Mathf.Abs(lateral) > 0.001f ? Mathf.Sign(lateral) : 0f);
                trail.SetExpression(new WakeExpression
                {
                    launch = state == WakeMovementState.Fly
                        ? Mathf.Clamp01(1f - _time / 1.2f) : 0f,
                    braking = state == WakeMovementState.Drift ? 0.46f : 0f,
                    energy = 1f
                }, _profile.interactionRadius, _profile.interactionStrength);
                trail.SetPresentation(style, quality,
                    _profile.WidthFor(bot.tier), false,
                    _profile.keyCoreColor, 0f);
                trail.SetWakePalette(bot.wakeColor, bot.wakeAccent);
                trail.SetMotion(Mathf.Clamp01(speed / 50f), velocity,
                    -velocity.normalized);
                trail.SetSurfaceContact(surface, surfacePoint, surfaceNormal, null);
                trail.SetEmitting(emitting && i < strandBudget, false);
                trail.PresentationTick(_time, PresentationStep);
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
                _fieldParticles[i].position = seed + new Vector3(
                    Mathf.Sin(phase) * (0.08f + wave * 0.65f),
                    Mathf.Cos(phase * 0.73f) * (0.05f + wave * 0.34f),
                    -wave * (0.5f + (i % 7) * 0.16f));
                _fieldParticles[i].remainingLifetime = 20f;
            }
            _fieldSeeds.SetParticles(_fieldParticles, _fieldParticles.Length);
        }

        void UpdatePressureRings(float time)
        {
            for (int i = 0; i < _pressureRings.Count; i++)
            {
                PressureRing ring = _pressureRings[i];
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
                ring.line.transform.localScale = Vector3.one *
                    Mathf.Lerp(0.55f, 9.5f, t);
                Color color = Color.Lerp(ring.bot.wakeAccent, Color.white, 0.32f);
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
                new Vector3(0f, 4.35f, -11.2f),
                new Vector3(0f, 4f, -10.2f), threat);
            Vector3 target = Vector3.Lerp(
                new Vector3(0f, 10.5f, 44f),
                new Vector3(0f, 6.2f, 24f), threat);
            float impact = Mathf.Clamp01((time - 7.82f) / 0.6f) *
                Mathf.Clamp01((8.7f - time) / 0.7f);
            position += new Vector3(
                Mathf.Sin(time * 79f) * 0.075f,
                Mathf.Cos(time * 61f) * 0.045f, 0f) * impact;
            shotCamera.transform.position = position;
            shotCamera.transform.LookAt(target, Vector3.up);
            shotCamera.fieldOfView = Mathf.Lerp(52f, 51f, threat);
        }

        Vector3 BowlSurface(Vector3 position)
        {
            float radius = Mathf.Min(BowlRadius,
                new Vector2(position.x, position.z).magnitude);
            float u = Mathf.Clamp01(radius / BowlRadius);
            return new Vector3(position.x,
                BowlDepth * Mathf.Pow(u, 1.68f), position.z);
        }

        Vector3 BowlNormal(Vector3 position)
        {
            float radius = new Vector2(position.x, position.z).magnitude;
            if (radius < 0.001f) return Vector3.up;
            float u = Mathf.Clamp01(radius / BowlRadius);
            float slope = BowlDepth * 1.68f / BowlRadius * Mathf.Pow(u, 0.68f);
            return new Vector3(
                -position.x / radius * slope, 1f,
                -position.z / radius * slope).normalized;
        }

        Material NewLitMaterial(Color color, float metallic, float smoothness)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) shader = Shader.Find("Standard");
            var material = new Material(shader) { color = color };
            if (material.HasProperty("_BaseColor"))
                material.SetColor("_BaseColor", color);
            if (material.HasProperty("_Metallic"))
                material.SetFloat("_Metallic", metallic);
            if (material.HasProperty("_Smoothness"))
                material.SetFloat("_Smoothness", smoothness);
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

        GameObject Own(GameObject owned)
        {
            _owned.Add(owned);
            return owned;
        }

        static float Smoothstep01(float value)
        {
            value = Mathf.Clamp01(value);
            return value * value * (3f - 2f * value);
        }

        void OnDestroy()
        {
            if (_runtimeVolumeProfile != null)
                Destroy(_runtimeVolumeProfile);
            for (int i = 0; i < _materials.Count; i++)
                if (_materials[i] != null) Destroy(_materials[i]);
            for (int i = 0; i < _meshes.Count; i++)
                if (_meshes[i] != null) Destroy(_meshes[i]);
        }
    }
}
