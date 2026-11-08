using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Tarsiege
{
    /// <summary>
    /// Single owner of dynamic sky state: time-of-day clock (sun/moon/celestials),
    /// weather FSM (Clear/Overcast/Storm blending the storm Volume's weight, with
    /// lightning + delayed thunder), wind (WindZone + audio + terrain waving grass),
    /// pooled flybys with contrails, night shooting stars, and meteor-shower sky
    /// dressing. Registers on SkyHook (ISkyDirector) for TimeOfDaySystem and
    /// MeteorShowerEvent. ApplyImmediate() is edit-mode-safe (pure light/volume/
    /// transform/renderer writes — no coroutines, pools, or audio) and is what
    /// ScreenshotTool drives for deterministic captures.
    /// All references are forge-wired by SceneForge and defensively null-checked:
    /// a partially wired director degrades instead of throwing.
    /// </summary>
    public class SkyDirector : MonoBehaviour, ISkyDirector
    {
        // ------------------------------------------------------------------ wiring

        [Header("Lights")]
        [Tooltip("Scene sun directional (forge-wired 'Sun', 100k lux).")]
        public Light sunLight;
        [Tooltip("Moon directional, 0.5 lux / 7800 K, shadows off, disabled by default.")]
        public Light moonLight;
        [Tooltip("Lightning directional, disabled by default; pulsed during storms.")]
        public Light lightningLight;
        [Tooltip("Cool sky-fill directional (~3% of key, 7800 K, shadows off). Stands " +
                 "in for the bounce/sky-dome term a single key over a uniform ambient " +
                 "probe cannot produce. Dimmed with the sun; never fully off.")]
        public Light fillLight;

        [Tooltip("Day and night switch instantly at the horizon instead of fading " +
                 "through twilight. Reviewer ruling: the long dim in-between was the " +
                 "readability problem. Turn off to restore the gradual ramp.")]
        public bool instantDayNight = true;

        [Header("Cloud shadows")]
        [Tooltip("Greyscale coverage map projected through the sun as a light cookie. Drifting " +
                 "shadow bands across the hillsides, which is the cheapest way to stop every " +
                 "slope reading as uniformly lit — no volumetrics, no temporal cost, one texture. " +
                 "SceneForge wires SkyForge's cloud_cumulus map here; leave null to disable.")]
        public Texture cloudShadowCookie;
        [Tooltip("Metres of world covered by one tile of the cookie.")]
        [Min(1f)] public float cloudShadowMetres = 2600f;
        [Tooltip("Cookie drift per full day, in tiles. Driven off the day CLOCK, not Time.time, " +
                 "so bookmark captures stay byte-deterministic.")]
        public Vector2 cloudShadowDriftPerDay = new(6f, 2.5f);

        [Header("Volumes")]
        [Tooltip("Global Volume with TarsiegeStormProfile, priority 10, weight 0.")]
        public Volume stormVolume;

        [Header("Exposure")]
        [Tooltip("Drive exposure from sun elevation instead of screen content. " +
                 "Auto-metering renormalises every frame to mid-grey, which flattens " +
                 "contrast and pumps as the sky swings through frame at ski speed; it " +
                 "also makes shadowed enemies fade in and out. This keeps the day/night " +
                 "range without reacting to where the player happens to be looking. " +
                 "Runtime only — edit mode uses the profile's own Fixed value.")]
        public bool driveExposure = true;
        [Tooltip("EV100 once the sun is above ~15 deg. 13.0 keeps shadow-side combat " +
                 "readable while preserving sunlit highlight headroom.")]
        // 13.0 -> 12.3, i.e. 0.7 stops brighter daylight. This does NOT weaken the fog: fog
        // opacity comes from optical depth (mean free path), which is untouched — exposure
        // lifts the fog and the terrain behind it together, so the contrast falloff with
        // distance that reads as depth is preserved. What it does risk is clipping the sky,
        // which is the thing to watch in the captures rather than the haze.
        public float dayExposureEV = 12.3f;
        [Tooltip("EV100 at deep night (sun below -12 deg), moonlit levels.")]
        public float nightExposureEV = 4f;

        [Header("URP sky tint")]
        [Tooltip("Skybox tint at midday. Warmer than neutral to match HDRP's 5500 K sun.")]
        public Color daySkyTint = new Color(0.62f, 0.66f, 0.72f, 1f);
        [Tooltip("Skybox tint at night.")]
        public Color nightSkyTint = new Color(0.10f, 0.13f, 0.22f, 1f);
        [Tooltip("Source skybox asset. Auto-captured on first apply; survives domain " +
                 "reloads (the DontSave runtime instance does not).")]
        public Material skyboxSource;
        [Tooltip("Per-scene multiplier applied after the day/night sky exposure curve. " +
                 "Use this to normalize LDR panoramas without retuning the global lighting curve.")]
        [Range(0f, 2f)] public float skyExposureMultiplier = 1f;
        [Tooltip("Base panoramic/cubemap yaw in degrees before the existing slow sky drift.")]
        public float skyboxRotationOffset = ForgedSkyboxRotation;

        [Header("Sky Rig (SkyRig.prefab instance)")]
        [Tooltip("SkyRig root; repositioned to the camera every frame (no parallax).")]
        public Transform skyAnchor;

        [Tooltip("MountainRing root; follows the camera in XZ at a fixed altitude (never Y). " +
                 "Optional — leave empty and the ring simply stays parked at map centre.")]
        public Transform horizonAnchor;

        [Tooltip("Star dome on the SkyRig. Found by name if left empty.")]
        public Renderer starDome;

        [Tooltip("Cloud dome on the SkyRig. Found by name if left empty.")]
        public Renderer cloudDome;
        [Tooltip("Legacy: planet was cut from the SkyRig (v3 playtest); forge wiring leaves this null and all handling null-tolerates it.")]
        public Renderer planetRenderer;
        [Tooltip("Legacy: planet ring was cut from the SkyRig (v3 playtest); null, tolerated everywhere.")]
        public Renderer ringRenderer;
        [Tooltip("Moon disc renderers (SkyRig/Moon_A, SkyRig/Moon_B).")]
        public Renderer[] moonRenderers;
        [Tooltip("Aurora ribbon renderers (SkyRig/Aurora/Ribbon_*).")]
        public Renderer[] auroraRenderers;
        [Tooltip("Optional: transform tracked to the moon light direction (Moon_A).")]
        public Transform moonDisc;

        [Header("Wind")]
        [Tooltip("Scene WindZone (directional).")]
        public WindZone windZone;
        [Tooltip("Scene terrain for wavingGrass params (optional).")]
        public Terrain terrain;

        [Header("Audio")]
        [Tooltip("Looping 2D wind ambience source (clip: wind_loop).")]
        public AudioSource windSource;
        [Tooltip("One-shot 2D thunder source (clip: thunder_distant).")]
        public AudioSource thunderSource;
        [Tooltip("Looping 2D rumble source used during meteor showers.")]
        public AudioSource rumbleSource;
        [Tooltip("thunder_distant clip (assigned to thunderSource if its clip is empty).")]
        public AudioClip thunderClip;
        [Tooltip("meteor_rumble clip (assigned to rumbleSource if its clip is empty).")]
        public AudioClip meteorRumbleClip;

        [Header("Flybys / Streaks")]
        [Tooltip("Silhouette mesh for distant flybys (havoc_hull).")]
        public Mesh flybyMesh;
        [Tooltip("Dark hull material for flybys (M_Dark).")]
        public Material flybyMaterial;
        [Tooltip("Contrail trail material (Sky/M_Contrail).")]
        public Material contrailMaterial;
        [Tooltip("Shooting-star / meteor streak material (Sky/M_SkyStreak).")]
        public Material streakMaterial;

        [Header("Clock")]
        [Tooltip("Full day length in minutes at default speed (speed 0 freezes).")]
        public float dayLengthMinutes = 30f;
        [Tooltip("Boot time (0 midnight, 0.5 noon). 0.638 reproduces the forged " +
                 "sun: elevation 46, yaw 30. Do not lower it for 'more raking light': " +
                 "35 deg was tested and buries AlphaBase in the SW rim's shadow, and " +
                 "40 deg puts the band edge in the near foreground. The flatness is in " +
                 "the content, not the sun angle.")]
        public float bootTimeOfDay01 = 0.638f;

        [Header("Weather")]
        public bool weatherEnabled = true;
        public int weatherSeed = 1234;

        // ------------------------------------------------------------- public API

        public static SkyDirector Instance { get; private set; }

        /// <summary>0 = midnight, 0.5 = noon. Setting it marks the sun as driven.</summary>
        public float TimeOfDay01
        {
            get => _t01 < 0f ? Mathf.Repeat(bootTimeOfDay01, 1f) : _t01;
            set { _t01 = Mathf.Repeat(value, 1f); _sunDriven = true; }
        }

        /// <summary>
        /// EV100 this director wants the frame exposed at, published every apply (edit mode
        /// included, where the volume itself is deliberately not driven). NightVisionController
        /// derives tube gain from the gap between this and <see cref="dayExposureEV"/>, which is
        /// what makes goggles useless at noon and useful at midnight without a rule saying so.
        /// </summary>
        public float CurrentExposureEV { get; private set; }

        /// <summary>Sun elevation in degrees for the current time of day; negative after dusk.</summary>
        public float CurrentSunElevationDeg { get; private set; }

        /// <summary>Current storm blend; setting pins both current and target weight.</summary>
        public float StormWeight01
        {
            get => _storm;
            set => _storm = _stormTarget = Mathf.Clamp01(value);
        }

        /// <summary>
        /// Apply the current sky state to lights/volumes/renderers/transforms right
        /// now. Edit-mode-safe: no pooling, audio, or scheduling side effects.
        /// </summary>
        public void ApplyImmediate()
        {
            EnsureInit();
            AnchorToCamera();
            ApplyState();
        }

        /// <summary>ISkyDirector: settings todSpeed (deg/min, 0..8). 0 freezes the clock.</summary>
        public void SetTimeOfDaySpeed(float degreesPerMinute)
        {
            _degPerMin = Mathf.Max(0f, degreesPerMinute);
        }

        /// <summary>ISkyDirector: sky dressing only — streak rate spike + rumble bed.</summary>
        public void TriggerMeteorShower(float durationSeconds)
        {
            _showerRemaining = Mathf.Max(_showerRemaining, durationSeconds);
            if (Application.isPlaying && rumbleSource != null)
            {
                if (rumbleSource.clip == null) rumbleSource.clip = meteorRumbleClip;
                if (rumbleSource.clip != null)
                {
                    rumbleSource.loop = true;
                    rumbleSource.volume = 0.3f;
                    if (!rumbleSource.isPlaying) rumbleSource.Play();
                }
            }
        }

        // ------------------------------------------------------------------ state

        enum WeatherState { Clear, Overcast, Storm }

        float _t01 = -1f;              // sentinel: boot value until first set/advance
        float _degPerMin;              // current clock speed; 0 = frozen
        bool _sunDriven;               // false = forged sun look untouched
        bool _inited;

        float _storm;
        float _stormTarget;
        WeatherState _weather = WeatherState.Clear;
        float _weatherTimer;
        bool _stormAfterOvercast;
        System.Random _rng;

        float _baseSunIntensity = -1f;
        float _baseFillIntensity = -1f;
        float _nextLightningIn;
        float _lightningTimer;

        Volume _exposureVolume;
        ColorAdjustments _exposure;
        ArtDirectionProfile _artDirection;
        UnityEngine.Rendering.ProbeVolumesOptions _apvOptions;
        ReflectionProbe[] _reflectionProbes;
        float[] _reflectionProbeBaseIntensity;

        // URP sky/ambient drive. CALIBRATION: these set the day/night range that HDRP's
        // PhysicallyBasedSky + exposure used to produce implicitly.
        // HDRP's physical sky held a deeper blue while its indirect term kept the
        // terrain and architecture readable. Split those responsibilities here
        // instead of lifting the whole URP skybox uniformly.
        const float DaySkyExposure = 0.68f;
        const float NightSkyExposure = 0.035f;
        /// <summary>
        /// Night skybox exposure on the Tarsiege/SkyboxBlend path. The 0.035 floor above
        /// exists to crush a DAYTIME panorama into something that reads as night; applied
        /// to a real night cubemap it throws away the airglow, horizon and dust structure
        /// the night HDRI was fetched for and leaves the same black dome as before.
        /// Only the MATERIAL uses this — see the skyExposure note in ApplySkyAmbient.
        /// </summary>
        const float NightSkyExposureHdri = 0.45f;
        // Keep enough sky fill for combat readability without erasing the key-light
        // modeling that gives terrain, armor, and architecture their material read.
        // 2026-09-02 lighting pass: 0.68 -> 0.85 with the matching sun raise (UrpLightUnits
        // SunLux 118000 -> 95000) — the owner's playtest read the world as underexposed.
        const float DayAmbient = 0.85f;
        const float NightAmbient = 0.10f;
        // Full storms retain half of the authored key/ambient energy for gameplay readability.
        const float StormLightFloor = 0.50f;
        /// <summary>
        /// Multiplier on the authored sky-fill intensity. Keep the world fill at its authored
        /// value; the local first-person weapon has its own Player-layer lighting rig. Raising
        /// this to solve a viewmodel problem washes out terrain relief, architecture, and haze.
        /// </summary>
        const float DaylightFillBoost = 1f;
        // Absolute night fill in URP intensity units. The authored daytime fill is deliberately
        // subtle, so a percentage of it is still effectively black after sunset.
        // Blend back to the authored value by day to preserve the daytime key/fill ratio.
        const float NightFillIntensity = 0.05f;
        // Atmosphere. HDRP fog albedo was (0.86,0.90,1.0) clear / (0.62,0.68,0.80) storm; base
        // height 260 m with the layer thinning out by 700 m, which is what keeps the peaks clear.
        static readonly Color DayFogColor = new Color(0.86f, 0.90f, 1.0f);
        static readonly Color NightFogColor = new Color(0.05f, 0.07f, 0.12f);
        static readonly Color StormFogColor = new Color(0.62f, 0.68f, 0.80f);
        static readonly Color DayScatter = new Color(1.0f, 0.98f, 0.92f);
        static readonly Color SunsetScatter = new Color(1.0f, 0.72f, 0.45f);
        /// <summary>World altitude the mountain ring is pinned to. 0 keeps the bands at the
        /// height MountainRingForge authored them against — the terrain floor, not the
        /// viewer.</summary>
        const float HorizonAnchorY = 0f;

        const float FogBaseHeight = 260f;
        const float FogFalloff = 440f;        // (maximumHeight 700 - baseHeight 260)
        const float FogSkyStrength = 0.14f;
        /// <summary>
        /// HDRP's fog "albedo" (0.86, 0.90, 1.0) is a scattering albedo, not the colour the fog
        /// emits — the visible colour is that albedo times the light actually scattered into the
        /// view. Feeding the albedo straight in as a colour made the haze self-luminous and pushed
        /// the whole set over 1.2x, planet_vista to 4.3x.
        /// CALIBRATED against base_wide / planet_vista.
        /// </summary>
        const float FogAlbedoToColor = 0.34f;
        const float ContactShadowIntensity = 0.55f;
        // URP's APV SH response is substantially dimmer than HDRP's indirect
        // diffuse/SSGI combination for the same baked fixtures. Calibrated against
        // interior_hall so walls retain form without flattening the punctual pools.
        const float DayApvIntensity = 3.5f;
        // A small camera lift compensates for the enclosed ambient term. The former +3 stops
        // multiplied every emissive by 8x and forced all fixtures through the tonemapper shoulder.
        const float InteriorExposureBoost = 1.25f;
        const float ClearCoverage = 0.50f;
        const float StormCoverage = 0.78f;
        // Cheap cloud-to-world coupling. This is deliberately subtle: the clouds should
        // nudge the scene lighting, not become a second expensive lighting system.
        const float CloudSunDimStrength = 0.08f;
        const float CloudAmbientDimStrength = 0.10f;
        const float CloudReflectionDimStrength = 0.06f;

        // Sky dressing driven per frame: stars fade in as the sun sets, clouds track sun colour.
        const float StarFadeElevation = 2f;   // degrees below which stars begin to show
        static readonly int StarIntensityId = Shader.PropertyToID("_Intensity");
        static readonly int CloudSunDirId = Shader.PropertyToID("_SunDir");
        static readonly int CloudSunColorId = Shader.PropertyToID("_SunColor");
        static readonly int CloudCoverageId = Shader.PropertyToID("_Coverage");
        static readonly int CloudIntensityId = Shader.PropertyToID("_Intensity");
        static readonly int CloudWindScrollId = Shader.PropertyToID("_WindScroll");
        static readonly int CloudWindJitterId = Shader.PropertyToID("_WindJitter");

        static readonly int SkyExposureId = Shader.PropertyToID("_Exposure");
        static readonly int SkyTintId = Shader.PropertyToID("_SkyTint");
        static readonly int SkyAtmosphereId = Shader.PropertyToID("_AtmosphereThickness");
        static readonly int SkyRotationId = Shader.PropertyToID("_Rotation");
        // Tarsiege/SkyboxBlend only: day->night cubemap cross-fade, and the cubemap tint
        // (_Tint, not the procedural sky's _SkyTint — different shader, different name).
        static readonly int SkyBlendId = Shader.PropertyToID("_Blend");
        static readonly int SkyCubeTintId = Shader.PropertyToID("_Tint");
        // A cubemap skybox multiplies _Tint by unity_ColorSpaceDouble, so 0.5 grey is
        // NEUTRAL and white would double the sky. The cool bias is for twilight on the
        // DAY cube; the night cube is already night-coloured and gets neutral.
        static readonly Color NeutralCubeTint = new Color(0.5f, 0.5f, 0.5f, 1f);
        static readonly Color NightCubeTint = new Color(0.30f, 0.34f, 0.44f, 1f);
        Material _skyboxInstance;
        float _lastSkyExposure = -1f;
        float _lastSkyBlend = -1f;

        const float SkyDriftRate = 0.5f;
        static readonly Vector2 CloudWindDir = new Vector2(1f, 0.3f).normalized;
        const float CloudDriftSpeed = 0.44f;
        const float ForgedSkyboxRotation = 94.26f;
        float _skyDriftDeg;
        Vector2 _cloudWindScroll;

        float _nextFlybyIn;
        float _nextStreakIn;
        float _showerRemaining;
        // Disc visibility tracking the moon light's dusk/night fade. 1 when the sun
        // is not driven (forged look) so authored moon placement stays untouched.
        float _moonDiscFade = 1f;

        MaterialPropertyBlock _mpb;
        readonly Dictionary<Renderer, Color> _baseColor = new Dictionary<Renderer, Color>();

        class Mover
        {
            public GameObject go;
            public Vector3 velocity;
            public float life;
            public TrailRenderer[] trails;
        }

        readonly List<Mover> _flybyPool = new List<Mover>();
        readonly List<Mover> _streakPool = new List<Mover>();

        static readonly int UnlitColorId = Shader.PropertyToID("_BaseColor");
        // Tarsiege/SkyAurora: the shader owns hue, rays, folds and the lower border;
        // the director only drives visibility, the clock, and the substorm envelope.
        static readonly int AuroraFadeId = Shader.PropertyToID("_Fade");
        // Tarsiege/SkyAurora derives its own scrolling from the clock, so the two scroll
        // offsets the first pass drove are gone: they could only translate one shared
        // noise field, which is exactly why the curtains read as sliding wallpaper.
        static readonly int AuroraTimeId = Shader.PropertyToID("_AuroraTime");
        static readonly int AuroraPhaseId = Shader.PropertyToID("_Phase");
        static readonly int AuroraActivityId = Shader.PropertyToID("_Activity");
        // URP/Unlit tiles through _BaseMap_ST; the HDRP name set nothing, so the scroll was dead.
        static readonly int UnlitColorMapStId = Shader.PropertyToID("_BaseMap_ST");
        const int SkyObjectLayer = 15; // GameLayers.SkyObject

        // -------------------------------------------------------------- lifecycle

        void OnEnable()
        {
            Instance = this;
            SkyHook.Director = this;
            EnsureInit();
        }

        void OnDisable()
        {
            if (ReferenceEquals(SkyHook.Director, this)) SkyHook.Director = null;
            if (ReferenceEquals(Instance, this)) Instance = null;
        }

        void EnsureInit()
        {
            // Domain hot-reload persists _inited (serializable) but nulls _mpb
            // (MaterialPropertyBlock is not) — rebuild it or every MPB user NREs.
            if (_inited)
            {
                if (_mpb == null) _mpb = new MaterialPropertyBlock();
                if (_artDirection == null)
                    _artDirection = Resources.Load<ArtDirectionProfile>(
                        "Data/Presentation/ArtDirection");
                return;
            }
            _inited = true;
            _mpb = new MaterialPropertyBlock();
            _artDirection = Resources.Load<ArtDirectionProfile>(
                "Data/Presentation/ArtDirection");
            _degPerMin = dayLengthMinutes > 0.01f ? 360f / dayLengthMinutes : 0f;
            _rng = new System.Random(weatherSeed);
            _nextFlybyIn = NextRange(120f, 300f);
            _nextStreakIn = NextRange(10f, 25f);
            _weatherTimer = NextRange(240f, 480f);
            if (sunLight != null && _baseSunIntensity < 0f)
                _baseSunIntensity = sunLight.intensity;
            CaptureBaseColor(planetRenderer);
            CaptureBaseColor(ringRenderer);
            CaptureBaseColors(moonRenderers);
            CaptureBaseColors(auroraRenderers);
        }

        void CaptureBaseColors(Renderer[] list)
        {
            if (list == null) return;
            foreach (var r in list) CaptureBaseColor(r);
        }

        void CaptureBaseColor(Renderer r)
        {
            if (r == null || _baseColor.ContainsKey(r)) return;
            var mat = r.sharedMaterial;
            _baseColor[r] = mat != null && mat.HasProperty(UnlitColorId)
                ? mat.GetColor(UnlitColorId) : Color.white;
        }

        float NextRange(float min, float max) =>
            min + (float)(_rng?.NextDouble() ?? 0.5) * (max - min);

        // ----------------------------------------------------------------- update

        void Update()
        {
            EnsureInit();
            float dt = Time.deltaTime;

            if (_degPerMin > 0f)
            {
                // deg/min -> deg/sec -> fraction of the 360-degree day per second.
                _t01 = Mathf.Repeat(TimeOfDay01 + dt * _degPerMin / (60f * 360f), 1f);
                _sunDriven = true;
            }

            _skyDriftDeg += dt * SkyDriftRate / 60f;
            _cloudWindScroll += CloudWindDir * (CloudDriftSpeed * dt);

            UpdateWeather(dt);
            UpdateLightning(dt);
            UpdateWind(dt);
            UpdateFlybys(dt);
            UpdateStreaks(dt);
            ApplyState();
        }

        void LateUpdate() => AnchorToCamera();

        void AnchorToCamera()
        {
            if (skyAnchor == null && horizonAnchor == null) return;
            Camera cam = ResolveViewCamera();
            if (cam == null) return;

            if (skyAnchor != null) skyAnchor.position = cam.transform.position;

            // The horizon ring follows in XZ ONLY. Copying Y as well (as the sky rig does)
            // would carry the mountains upward with a jetting player, which reads instantly
            // as fake — celestial bodies belong at infinity, a mountain range does not.
            // Holding Y also keeps the bands' authored altitudes meaningful: they are set
            // against the terrain rim they have to clear, not against the viewer.
            if (horizonAnchor != null)
            {
                Vector3 p = cam.transform.position;
                horizonAnchor.position = new Vector3(p.x, HorizonAnchorY, p.z);
            }
        }

        /// <summary>
        /// The camera the sky and ambient should be evaluated from. Edit-mode captures use an
        /// untagged temp camera, so prefer it — otherwise vista/night bookmarks would see the sky
        /// (and interior ambient) from wherever Camera.main happens to sit.
        /// </summary>
        static Camera ResolveViewCamera()
        {
            if (!Application.isPlaying)
            {
                foreach (Camera c in Camera.allCameras)
                    if (c != null && c.name == "TarsiegeScreenshotCam") return c;
            }
            return Camera.main;
        }

        // -------------------------------------------------------------- sun curve

        /// <summary>-28 deg at midnight, peaks +62 deg at noon; crosses the forged
        /// 46 deg at t = 0.638 (descending, afternoon).</summary>
        static float SunElevationDeg(float t01)
        {
            float s = Mathf.Sin(t01 * Mathf.PI);
            return -28f + 90f * s * s;
        }

        /// <summary>Light yaw sweep; yaw(0.638) = 30 matches the forged sun azimuth.</summary>
        static float SunYawDeg(float t01) => 360f * t01 - 200f;

        // ------------------------------------------------------------ apply state

        void ApplyState()
        {
            float t = TimeOfDay01;
            float sunElev = SunElevationDeg(t);
            CurrentSunElevationDeg = sunElev;
            float stormDim = Mathf.Lerp(1f, StormLightFloor, _storm);
            float cloudSunDim = CloudLightingDim(CloudSunDimStrength);

            if (sunLight != null)
            {
                if (_baseSunIntensity < 0f) _baseSunIntensity = sunLight.intensity;
                // With the clock frozen the boot-time curve IS the forged pose
                // (elevation 46.1, yaw 29.7 at 0.638), so drive the sun from it
                // rather than trusting the scene's saved rotation: a play session
                // that ran the clock and then saved bakes a sunset pose into the
                // scene, and every later boot would ship near-horizon shadows
                // under a rig whose ambient/exposure still assume midday.
                if (_sunDriven || dayLengthMinutes <= 0.01f)
                {
                    sunLight.transform.rotation = Quaternion.Euler(sunElev, SunYawDeg(t), 0f);
                    if (sunLight.useColorTemperature)
                        sunLight.colorTemperature =
                            Mathf.Lerp(2600f, 5500f, Mathf.Clamp01(sunElev / 15f));
                    float horizon = Mathf.Clamp01((sunElev + 3f) / 13f);
                    // Unity 6 directional Light.intensity is interpreted in lux.
                    sunLight.intensity = _baseSunIntensity * horizon * stormDim * cloudSunDim;
                }
                else
                {
                    // Forged look preserved: storms and clouds only nudge the sun a bit.
                    sunLight.intensity = _baseSunIntensity * stormDim * cloudSunDim;
                }
            }

            ApplyCloudShadows(t);
            ApplyFill(sunElev, stormDim, cloudSunDim);
            ApplyMoon(sunElev);
            ApplyCelestials(sunElev);
            ApplyAurora(sunElev);
            ApplyExposure(sunElev);
            ApplySkyAmbient(sunElev, stormDim);

            if (stormVolume != null) stormVolume.weight = _storm;
        }

        /// <summary>
        /// Drives the URP skybox and ambient light from sun elevation.
        ///
        /// HDRP got this for free: PhysicallyBasedSky darkened with the sun and fed ambient
        /// automatically. URP's skybox is a static material, so without this the sky stays full
        /// daylight at midnight and ambient light never drops — which is why the night bookmark
        /// rendered blown-out white rather than dark.
        /// </summary>
        void ApplySkyAmbient(float sunElev, float stormDim)
        {
            // Deliberately NOT gated on isPlaying: ScreenshotTool captures bookmarks in edit
            // mode through ApplyImmediate(), so gating here left every shot lit by the static
            // daylight skybox — which is what made night_sky render blown-out white.
            // Edit-mode-safe: the skybox is instanced with DontSave and the scene is never saved.
            if (_skyboxInstance == null)
            {
                // Domain reload destroys the previous DontSave instance, leaving
                // RenderSettings.skybox null with the asset reference lost — after
                // which this method silently controlled nothing for the rest of the
                // session. Remember the source asset (serialized) and self-heal.
                Material src = RenderSettings.skybox != null ? RenderSettings.skybox : skyboxSource;
#if UNITY_EDITOR
                if (src == null)
                    src = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>(
                        "Assets/Settings/TarsiegeSky.mat");
#endif
                if (src == null) return;
                if (skyboxSource == null) skyboxSource = src;
                // Instance it: writing to the shared asset would dirty the project.
                _skyboxInstance = new Material(src) { hideFlags = HideFlags.DontSave };
                RenderSettings.skybox = _skyboxInstance;
            }

            // Day 0 -> full, civil twilight -> fading, astronomical night -> floor.
            // Smoothstep rather than linear, and biased later: the linear ramp kept evening
            // (planet_vista, sun just past the horizon) at near-full daylight ambient.
            // Reviewer ruling: the day/night TRANSITION is removed — it is an instant
            // change, not a fade. The gradual smoothstep is what produced the long
            // murky in-between where the map read as too dark to fight in, and no
            // amount of fill tuning fixes a state you spend minutes inside. The ramp is
            // kept behind a flag rather than deleted, because every downstream term
            // (ambient, exposure, fog, APV fade, reflection) reads day01 and the smooth
            // form is the only way back if the hard cut proves worse.
            float day01 = instantDayNight
                ? (sunElev > 0f ? 1f : 0f)
                : Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((sunElev + 4f) / 16f));

            float cloudSkyDim = CloudLightingDim(CloudAmbientDimStrength);
            float cloudReflectionDim = CloudLightingDim(CloudReflectionDimStrength);

            float exposure = Mathf.Lerp(NightSkyExposure, DaySkyExposure, day01) * stormDim * cloudSkyDim;
            // Storm floor: a full storm at midday used to render a ~95% black frame
            // (storm.png). Day01-scaled so nights stay genuinely dark.
            exposure = Mathf.Max(exposure, 0.16f * day01);

            // Night cubemap cross-fade. Only Tarsiege/SkyboxBlend has _Blend; the stock
            // Skybox/Cubemap and the procedural fallback keep the legacy dimmed-day path
            // untouched, which is also what a machine with no staged night HDRI gets.
            bool blendSky = _skyboxInstance.HasProperty(SkyBlendId);
            float nightBlend = blendSky
                ? (instantDayNight ? (sunElev > 0f ? 0f : 1f)
                                   : Mathf.Clamp01((-sunElev - 2f) / 10f))
                : 0f;
            if (blendSky) _skyboxInstance.SetFloat(SkyBlendId, nightBlend);

            // The MATERIAL's exposure diverges from the lighting-side value once the real
            // night sky is under the blend (see NightSkyExposureHdri). Everything
            // downstream — fog colour, cloud lighting, sky dressing — still keys off
            // `exposure`, because every one of those constants was calibrated against it;
            // re-pointing them at a 13x brighter night value would light the clouds at
            // midnight, not fix the sky.

            float skyExposure = blendSky
                ? Mathf.Lerp(exposure, NightSkyExposureHdri * stormDim * cloudSkyDim, nightBlend)
                : exposure;
            skyExposure *= Mathf.Max(0f, skyExposureMultiplier);

            if (_skyboxInstance.HasProperty(SkyExposureId))
                _skyboxInstance.SetFloat(SkyExposureId, skyExposure);
            if (_skyboxInstance.HasProperty(SkyTintId))
                _skyboxInstance.SetColor(SkyTintId, Color.Lerp(nightSkyTint, daySkyTint, day01));
            if (blendSky && _skyboxInstance.HasProperty(SkyCubeTintId))
            {
                // Twilight keeps a cool bias on the day panorama as it dims; the tint then
                // returns to neutral as the night cube takes over. Tinting a night sky
                // blue a second time is what made the old night read muddy rather than dark.
                // The DAY end of this lerp was NeutralCubeTint — 0.5 grey, i.e. no tint at all
                // — so the daylight sky was whatever grey the HDRI panorama happened to be,
                // and no amount of fog tuning could make it read as sky. It is now an
                // art-directed daylight tint. The NIGHT-blend target below stays neutral on
                // purpose: the comment above is right that tinting the night cube a second
                // time is what made night read muddy.
                Color dayCube = _artDirection != null
                    ? _artDirection.daySkyCubeTint
                    : NeutralCubeTint;
                Color dusk = Color.Lerp(NightCubeTint, dayCube, day01);
                _skyboxInstance.SetColor(SkyCubeTintId,
                    Color.Lerp(dusk, NeutralCubeTint, nightBlend));
            }
            if (_skyboxInstance.HasProperty(SkyAtmosphereId))
                _skyboxInstance.SetFloat(SkyAtmosphereId, Mathf.Lerp(0.4f, 1.0f, day01));
            if (_skyboxInstance.HasProperty(SkyRotationId))
                _skyboxInstance.SetFloat(SkyRotationId, skyboxRotationOffset + _skyDriftDeg);

            float ambient = Mathf.Lerp(NightAmbient, DayAmbient, day01) * stormDim * cloudSkyDim;
            // Realtime probes capture the bases' cyan emissive strips. At full strength
            // that coloured reflection overwhelms neutral metals across the scene.
            float reflection = Mathf.Lerp(0.08f, 0.35f, day01) * cloudReflectionDim;

            // Interiors: URP cannot vary ambient per Volume, so the zone the view is standing in
            // scales the global instead. Without this, sky ambient floods the bunker through its
            // own walls and swamps the interior punctual lights (interior_hall read 0.55x).
            Camera view = ResolveViewCamera();
            if (view != null &&
                InteriorAmbientZone.Evaluate(view.transform.position, out float w,
                                             out float ambMul, out float refMul))
            {
                ambient *= Mathf.Lerp(1f, ambMul, w);
                reflection *= Mathf.Lerp(1f, refMul, w);
            }

            RenderSettings.ambientIntensity = ambient;
            RenderSettings.reflectionIntensity = reflection;
            ApplyBakedLightScale(ambient, reflection);

            ApplyApvFade(day01);
            ApplyAtmosphere(day01, exposure);
            ApplySkyDressing(sunElev, day01, exposure);

            // Ambient probe only needs refreshing while the sky is actually changing — and
            // the CROSS-FADE changes it without moving exposure at all, so a blend-only
            // drift (dusk holding a steady exposure while the night cube slides in) would
            // otherwise leave the ambient probe on the day sky for the whole transition.
            if (Mathf.Abs(skyExposure - _lastSkyExposure) > 0.01f ||
                Mathf.Abs(nightBlend - _lastSkyBlend) > 0.02f)
            {
                _lastSkyExposure = skyExposure;
                _lastSkyBlend = nightBlend;
                DynamicGI.UpdateEnvironment();
            }
        }

        /// <summary>
        /// Stars and clouds: the two pieces of sky dressing HDRP got from PhysicallyBasedSky and
        /// its VolumetricClouds override. Both are dome geometry on the SkyRig, so they are driven
        /// through property blocks rather than by writing the shared material — writing the
        /// material would dirty the asset every time an edit-mode capture ran.
        /// </summary>
        void ApplySkyDressing(float sunElev, float day01, float exposure)
        {
            if (_mpb == null) _mpb = new MaterialPropertyBlock();
            ResolveDomes();

            float skyLevel = Mathf.Clamp01(exposure / DaySkyExposure);

            if (starDome != null)
            {
                // Stars appear as the sun drops past the horizon and are gone by full daylight.
                float starFade = 1f - Mathf.SmoothStep(-8f, StarFadeElevation, sunElev);
                starDome.gameObject.SetActive(starFade > 0.001f);
                if (starFade > 0.001f)
                {
                    _mpb.Clear();
                    _mpb.SetFloat(StarIntensityId, starFade);
                    starDome.SetPropertyBlock(_mpb);
                }
            }

            if (cloudDome != null)
            {
                // The raymarch is the single most expensive thing in the sky; the Performance
                // tier skips it entirely rather than paying ~3ms for weather.
                cloudDome.gameObject.SetActive(VisualQualityProfile.CloudsEnabled);
            }

            if (cloudDome != null && VisualQualityProfile.CloudsEnabled)
            {
                Vector3 sunDir = sunLight != null ? -sunLight.transform.forward : Vector3.up;
                // Clouds are lit by the sun, so they must go dark at night rather than glowing.
                Color sunColor = Color.Lerp(SunsetScatter, DayScatter, day01) * skyLevel;

                _mpb.Clear();
                _mpb.SetVector(CloudSunDirId, sunDir);
                _mpb.SetColor(CloudSunColorId, sunColor);
                // Storms overcast the sky; clear weather keeps scattered cumulus.
                _mpb.SetFloat(CloudCoverageId, Mathf.Lerp(ClearCoverage, StormCoverage, _storm));
                _mpb.SetFloat(CloudIntensityId, Mathf.Max(0.05f, skyLevel));
                _mpb.SetVector(CloudWindScrollId, new Vector4(_cloudWindScroll.x, _cloudWindScroll.y, 0f, 0f));
                _mpb.SetFloat(CloudWindJitterId, Application.isPlaying ? Time.time : 0f);
                cloudDome.SetPropertyBlock(_mpb);
            }
        }

        void ResolveDomes()
        {
            if ((starDome != null && cloudDome != null) || skyAnchor == null) return;
            foreach (Transform t in skyAnchor.GetComponentsInChildren<Transform>(true))
            {
                if (starDome == null && t.name == "StarDome")
                    starDome = t.GetComponent<Renderer>();
                else if (cloudDome == null && t.name == "CloudDome")
                    cloudDome = t.GetComponent<Renderer>();
            }
        }

        /// <summary>
        /// APV bounce is a daytime snapshot (baked at the forged sun, bootTimeOfDay01
        /// 0.638). Fade it toward the ambient probe as the sun sets so buildings do not
        /// glow with baked daylight at dusk/night. Storms also dim it with the sun that
        /// generated it. Writes the shared profile's component in place, the same way
        /// stormVolume/postExposure reach the stack; edit-mode captures need this too.
        /// </summary>
        /// <summary>
        /// With APV baked, LightingData carries two more DAYLIGHT snapshots that ignore
        /// the day/night cycle: the global ambient probe (RenderSettings.ambientIntensity
        /// does nothing against a baked probe — night terrain stayed daylight-lit) and
        /// the baked reflection probes (the interiors' rough-specular fill, glowing at
        /// night). Both are rescaled here by the same day/night factors the dynamic path
        /// uses. Engaged only when APV data is actually loaded; without it the legacy
        /// skybox-ambient path is untouched.
        /// </summary>
        void ApplyBakedLightScale(float ambient, float reflection)
        {
            if (!ProbeReferenceVolume.instance.isInitialized ||
                !ProbeReferenceVolume.instance.DataHasBeenLoaded()) return;

            // NOTE: RenderSettings.ambientProbe cannot be rescaled here — once baked
            // LightingData exists the engine uses its internal copy and user writes are
            // inert (measured, in both Skybox and Custom ambient modes). The bake instead
            // produces a BLACK ambient probe (ApvForge bakes under a blacked-out sky).

            // URP's spec fallback (glossyEnvironmentColor) is ambient-SH L0 x
            // reflectionIntensity, and that SH reads back as the BAKED daylight value.
            // The 0.15 night floor that was invisible pre-bake becomes a frame-wide glow
            // at the night EV pin (4.5 = 8.5 stops open), so in the baked world the
            // reflection floor must go all the way to 0 with the sun.
            RenderSettings.reflectionIntensity =
                reflection * Mathf.Clamp01(ambient / DayAmbient);

            if (_reflectionProbes == null)
            {
                _reflectionProbes = FindObjectsByType<ReflectionProbe>(
                    FindObjectsInactive.Include);
                _reflectionProbeBaseIntensity = new float[_reflectionProbes.Length];
                for (int i = 0; i < _reflectionProbes.Length; i++)
                    _reflectionProbeBaseIntensity[i] = _reflectionProbes[i].intensity;
            }
            for (int i = 0; i < _reflectionProbes.Length; i++)
                if (_reflectionProbes[i] != null)
                    _reflectionProbes[i].intensity = _reflectionProbeBaseIntensity[i] * reflection;
        }

        void ApplyApvFade(float day01)
        {
            if (_apvOptions == null)
            {
                VolumeProfile profile = null;
                foreach (Volume v in FindObjectsByType<Volume>(FindObjectsInactive.Include))
                    if (v.isGlobal && v.priority <= 0f && v.sharedProfile != null)
                        { profile = v.sharedProfile; break; }
                if (profile == null || !profile.TryGet(out _apvOptions)) return;
            }
            float stormDim = Mathf.Lerp(1f, StormLightFloor, _storm);
            _apvOptions.intensityMultiplier.value = DayApvIntensity * day01 * stormDim;
        }

        /// <summary>
        /// Drives the height-fog and contact-shadow passes, the URP stand-ins for HDRP's
        /// volumetric fog and contact shadows. They live in a renderer feature rather than a
        /// Volume because URP cannot toggle renderer features per frame — but their parameters
        /// still belong to the day/night curve, so they are driven here with everything else.
        /// </summary>
        void ApplyAtmosphere(float day01, float exposure)
        {
            if (!TarsiegeAtmosphereFeature.AnyActive) return;

            // Fog is lit by the sky, so it dims with it. Keying only off day01 left the haze at
            // full daylight brightness through a dusk that had already gone dark.
            float skyLevel = Mathf.Clamp01(exposure / DaySkyExposure);
            Color clearFog = _artDirection != null ? _artDirection.clearFog : DayFogColor;
            Color stormFog = _artDirection != null ? _artDirection.stormFog : StormFogColor;
            float clearMeanFreePath = Mathf.Max(100f, _artDirection != null
                ? _artDirection.clearMeanFreePath
                : ArtDirectionProfile.DefaultClearMeanFreePath);
            float stormMeanFreePath = Mathf.Max(100f, _artDirection != null
                ? _artDirection.stormMeanFreePath
                : ArtDirectionProfile.DefaultStormMeanFreePath);
            // Height shaping and sky blending moved to the profile alongside the mean free
            // paths, so the whole atmosphere is one asset to tune rather than a code edit and
            // a domain reload per experiment. The consts below remain the no-profile fallback.
            float fogBaseHeight = _artDirection != null
                ? _artDirection.fogBaseHeight
                : FogBaseHeight;
            float fogFalloff = Mathf.Max(1f, _artDirection != null
                ? _artDirection.fogFalloff
                : FogFalloff);
            float fogSkyStrength = Mathf.Clamp01(_artDirection != null
                ? _artDirection.fogSkyStrength
                : FogSkyStrength);

            Color fogColor = Color.Lerp(NightFogColor, clearFog, day01);
            fogColor = Color.Lerp(fogColor, stormFog, _storm);

            Vector3 sunDir = sunLight != null ? -sunLight.transform.forward : Vector3.up;

            var fog = new TarsiegeAtmosphereFeature.FogSettings
            {
                color = fogColor * (skyLevel * FogAlbedoToColor),
                // In-scatter toward the sun: warm at low elevation, near-white at noon.
                sunColor = Color.Lerp(SunsetScatter, DayScatter, day01) * (skyLevel * FogAlbedoToColor),
                sunDirection = sunDir,
                // The forge-authored art-direction profile is the sole owner of mean
                // free path. Interpolate density rather than distance so weather blends
                // optical depth without a discontinuity.
                density = Mathf.Lerp(1f / clearMeanFreePath, 1f / stormMeanFreePath, _storm),
                baseHeight = fogBaseHeight,
                falloff = fogFalloff,
                maxOpacity = Mathf.Lerp(0.76f, 0.97f, _storm),
                // Interiors and the viewmodel sit inside this radius and must stay clear.
                startDistance = 45f,
                skyStrength = fogSkyStrength,
            };

            var contact = new TarsiegeAtmosphereFeature.ContactSettings
            {
                sunDirection = sunDir,
                // Fades out at night with the sun that casts them.
                intensity = ContactShadowIntensity * Mathf.Lerp(0.25f, 1f, day01),
                distance = 0.45f,
                thickness = 0.55f,
                steps = 12f,
                fadeDistance = 45f,
            };

            // Drive every tier's instance, not just the one currently rendering.
            TarsiegeAtmosphereFeature.DriveAll(fog, contact);
        }

        /// <summary>
        /// Fixed exposure driven by sun elevation, layered over the global profile by
        /// a private high-priority volume. Play mode only: creating the volume in edit
        /// mode would break ApplyImmediate()'s edit-mode-safe contract, and ScreenshotTool
        /// pins its own Fixed EV per bookmark.
        /// </summary>
        void ApplyExposure(float sunElev)
        {
            float t = Mathf.Clamp01((sunElev + 12f) / 27f);
            // Storms dim the sun hard; open up 1.4 stops so overcast
            // and heavy weather stay readable rather than going muddy.
            float ev = Mathf.Lerp(nightExposureEV, dayExposureEV, t) - _storm * 1.4f;
            // Published before the guards below: the EV curve is the sky's opinion of the light
            // level whether or not this director owns the volume this frame, and NVG gain reads
            // it in edit mode too.
            CurrentExposureEV = ev;

            if (!driveExposure || !Application.isPlaying) return;
            if (_exposure == null && !CreateExposureVolume()) return;

            // UrpExposure owns the EV -> postExposure mapping so the runtime curve and the
            // deterministic screenshot pins stay in agreement. See that class for calibration.
            float post = UrpExposure.ToPostExposure(ev);
            Camera view = ResolveViewCamera();
            if (view != null &&
                InteriorAmbientZone.Evaluate(view.transform.position, out float interiorWeight,
                                             out _, out _))
                post += InteriorExposureBoost * interiorWeight;
            _exposure.postExposure.value = post;
        }

        bool CreateExposureVolume()
        {
            var go = new GameObject("~SkyDirector Exposure") { hideFlags = HideFlags.DontSave };
            go.transform.SetParent(transform, false);

            _exposureVolume = go.AddComponent<Volume>();
            _exposureVolume.isGlobal = true;
            _exposureVolume.weight = 1f;
            _exposureVolume.priority = 50f; // above the global profile and stormVolume (10)

            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            profile.hideFlags = HideFlags.DontSave;
            _exposureVolume.profile = profile;

            _exposure = profile.Add<ColorAdjustments>(true);
            _exposure.postExposure.overrideState = true;
            return _exposure != null;
        }

        /// <summary>
        /// Tracks the key so the fill never outshines it, but keeps a small floor so
        /// night keeps a cool wrap instead of collapsing to the flat ambient probe.
        /// Orientation is authored, not driven — it reads as a sky dome, not a source.
        /// </summary>
        /// <summary>
        /// Project the cloud coverage map through the sun as a light cookie, so hillsides get
        /// drifting shadow bands instead of reading uniformly lit.
        ///
        /// The cheap half of sky beautification: one texture and a scroll, no volumetrics.
        /// Deliberately NOT raymarched clouds — those rely on temporal reprojection, the exact
        /// technique rejected for this camera (see the SMAA-over-TAA note in
        /// SceneForge.CreateMainCamera): at 150 km/h the accumulation smears, and the capture
        /// harness's 48 warm-up frames would never converge.
        ///
        /// Drift is driven off the day CLOCK, not Time.time, so a bookmark capture at a given
        /// timeOfDay01 stays byte-reproducible — pixel diffing depends on that.
        ///
        /// URP sizes directional cookies in world units through UniversalAdditionalLightData;
        /// setting Light.cookie alone is the spot/point path and would silently do nothing.
        /// </summary>
        void ApplyCloudShadows(float t01)
        {
            if (sunLight == null) return;
            if (cloudShadowCookie == null)
            {
                if (sunLight.cookie != null) sunLight.cookie = null;
                return;
            }

            sunLight.cookie = cloudShadowCookie;

            var data = sunLight.GetComponent<UniversalAdditionalLightData>();
            if (data == null) return;
            data.lightCookieSize = new Vector2(cloudShadowMetres, cloudShadowMetres);
            // Wrapped so the offset cannot grow without bound over a long session.
            data.lightCookieOffset = new Vector2(
                Mathf.Repeat(cloudShadowDriftPerDay.x * t01, 1f) * cloudShadowMetres,
                Mathf.Repeat(cloudShadowDriftPerDay.y * t01, 1f) * cloudShadowMetres);
        }

        void ApplyFill(float sunElev, float stormDim, float cloudDim)
        {
            if (fillLight == null) return;
            if (_baseFillIntensity < 0f)
                _baseFillIntensity = fillLight.intensity * DaylightFillBoost;
            float day = _sunDriven ? Mathf.Clamp01((sunElev + 6f) / 16f) : 1f;
            // Sky fill survives weather more strongly than the direct sun. This keeps
            // silhouettes readable without flattening clear-day key/fill contrast.
            float weatherFill = Mathf.Lerp(1f, 0.65f, _storm);
            fillLight.intensity =
                Mathf.Lerp(NightFillIntensity, _baseFillIntensity, day) * weatherFill * cloudDim;
        }

        /// <summary>
        /// Returns a tiny, cheap dimming factor from the current cloud cover.
        ///
        /// This is not real volumetric lighting. It just lets the clouds slightly
        /// affect the world so they are not pure sky dressing.
        /// </summary>
        float CloudLightingDim(float strength)
        {
            if (!VisualQualityProfile.CloudsEnabled) return 1f;
            float coverage = Mathf.Lerp(ClearCoverage, StormCoverage, _storm);
            float dim = 1f - coverage * strength;
            return Mathf.Clamp(dim, 0.85f, 1f);
        }

        void ApplyMoon(float sunElev)
        {
            if (moonLight == null) return;
            float fade = Mathf.Clamp01((5f - sunElev) / 10f);
            bool on = fade > 0.001f;
            moonLight.enabled = on;
            // The disc must track the light's fade: without this, a daylight frame
            // after a dusk/night one kept the disc parked mid-sky where the previous
            // bookmark left it — the "black planet" in the day captures.
            _moonDiscFade = fade;
            if (!on) return;
            float moonElev = Mathf.Clamp(12f - sunElev, 8f, 75f);
            float moonYaw = SunYawDeg(TimeOfDay01) + 180f;
            moonLight.transform.rotation = Quaternion.Euler(moonElev, moonYaw, 0f);
            // 40 was HDRP lux. In URP a directional intensity of 1 IS full sunlight, so the
            // literal value lit the terrain at 40x the sun and blew the night bookmark to white.
            moonLight.intensity =
                UrpLightUnits.NightDirectional(40f) * fade * Mathf.Lerp(1f, 0.15f, _storm);
            if (moonLight.useColorTemperature) moonLight.colorTemperature = 7800f;
            if (moonDisc != null && skyAnchor != null)
            {
                moonDisc.position = skyAnchor.position - moonLight.transform.forward * 4500f;
                // Face the baked-lit longitude (lon 0 = +Z, forge convention) at the
                // viewer. LookRotation(light.forward) pointed the baked DARK hemisphere
                // at the camera, rendering the disc black at dusk.
                moonDisc.rotation = Quaternion.LookRotation(
                    (skyAnchor.position - moonDisc.position).normalized);
            }
        }

        void ApplyCelestials(float sunElev)
        {
            // Moons hide behind storm cloud cover (transparents draw after cloud
            // compositing, so the fade IS the occlusion — also the right look).
            // planetRenderer/ringRenderer are legacy null slots; FadeRenderer no-ops.
            float a = (1f - Mathf.Clamp01(_storm * 1.4f)) * _moonDiscFade;
            // HDRP/Unlit _UnlitColor is post-exposure (display-relative): the baked
            // ~1.0-range colors read the same at any EV, so only a mild mood dim at
            // night — never a physical-nits rescale (that's what flooded the frame).
            float lum = Mathf.Lerp(0.65f, 1f, Mathf.Clamp01((sunElev + 12f) / 22f));
            FadeRenderer(planetRenderer, a, lum);
            FadeRenderer(ringRenderer, a, lum);
            if (moonRenderers != null)
                foreach (var r in moonRenderers) FadeRenderer(r, a, lum);
        }

        void FadeRenderer(Renderer r, float alpha, float lum = 1f)
        {
            if (r == null || _mpb == null) return;
            if (!_baseColor.TryGetValue(r, out Color baseColor)) { CaptureBaseColor(r); _baseColor.TryGetValue(r, out baseColor); }
            float k = alpha * lum;
            _mpb.Clear();
            _mpb.SetColor(UnlitColorId, new Color(baseColor.r * k, baseColor.g * k,
                                                  baseColor.b * k, baseColor.a * alpha));
            r.SetPropertyBlock(_mpb);
            r.enabled = alpha > 0.01f;
        }

        void ApplyAurora(float sunElev)
        {
            // Forge-wired arrays predate the 5-ribbon rig: re-resolve by name so the
            // deeper curtains are driven too, instead of sticking at material
            // defaults (_Fade 1 = always on, even in daylight).
            if (skyAnchor != null && (auroraRenderers == null || auroraRenderers.Length < 5))
            {
                var found = new List<Renderer>();
                foreach (Transform tr in skyAnchor.GetComponentsInChildren<Transform>(true))
                    if (tr.name.StartsWith("Ribbon_"))
                    {
                        var rr = tr.GetComponent<Renderer>();
                        if (rr != null) found.Add(rr);
                    }
                if (found.Count > 0) auroraRenderers = found.ToArray();
            }
            if (auroraRenderers == null) return;
            float strength = Mathf.Clamp01((-8f - sunElev) / 6f) * (1f - _storm);
            bool on = strength > 0.01f;
            float clock = Application.isPlaying ? Time.time : 0f; // deterministic in edit mode
            for (int i = 0; i < auroraRenderers.Length; i++)
            {
                var r = auroraRenderers[i];
                if (r == null) continue;
                r.enabled = on;
                if (!on) continue;
                // Whole-curtain throb, softened from 0.75+0.25: once the shader resolves
                // individual filaments, a 25% brightness swing across the entire sheet is
                // the one motion that reads as an effect rather than as aurora.
                float pulse = 0.85f + 0.15f * Mathf.Sin(clock * 0.6f + i * 2.1f);
                // Substorm envelope: a ~209 s cycle that only clears the smoothstep window
                // for a few seconds, so the curtains are majestic almost always and break
                // into fast shimmer occasionally. Per-ribbon phase keeps them out of sync.
                float activity = Mathf.SmoothStep(0f, 1f,
                    Mathf.Clamp01(((0.5f + 0.5f * Mathf.Sin(clock * 0.03f + i * 1.3f)) - 0.55f)
                                  / 0.40f));
                _mpb.Clear();
                _mpb.SetFloat(AuroraFadeId, strength * pulse);
                _mpb.SetFloat(AuroraTimeId, clock);
                _mpb.SetFloat(AuroraPhaseId, i * 2.1f);
                _mpb.SetFloat(AuroraActivityId, activity);
                r.SetPropertyBlock(_mpb);
            }
        }

        // ---------------------------------------------------------------- weather

        void UpdateWeather(float dt)
        {
            if (weatherEnabled && Application.isPlaying)
            {
                _weatherTimer -= dt;
                if (_weatherTimer <= 0f) AdvanceWeather();
            }
            // Max slope ~0.12/s: a full storm rolls in over ~8 s.
            _storm = Mathf.MoveTowards(_storm, _stormTarget, dt * 0.12f);
        }

        void AdvanceWeather()
        {
            switch (_weather)
            {
                case WeatherState.Clear:
                    _weather = WeatherState.Overcast;
                    _stormTarget = 0.35f;
                    _stormAfterOvercast = _rng.NextDouble() < 0.6;
                    _weatherTimer = NextRange(90f, 180f);
                    break;
                case WeatherState.Overcast:
                    if (_stormAfterOvercast)
                    {
                        _weather = WeatherState.Storm;
                        _stormTarget = 1f;
                        _weatherTimer = NextRange(120f, 240f);
                    }
                    else
                    {
                        _weather = WeatherState.Clear;
                        _stormTarget = 0f;
                        _weatherTimer = NextRange(240f, 480f);
                    }
                    break;
                case WeatherState.Storm:
                    _weather = WeatherState.Overcast;
                    _stormTarget = 0.35f;
                    _stormAfterOvercast = false;
                    _weatherTimer = NextRange(60f, 120f);
                    break;
            }
        }

        void UpdateLightning(float dt)
        {
            if (lightningLight == null || !Application.isPlaying) return;
            if (_lightningTimer > 0f)
            {
                _lightningTimer -= dt;
                if (_lightningTimer <= 0f) lightningLight.enabled = false;
            }
            if (_storm < 0.55f) return;
            _nextLightningIn -= dt;
            if (_nextLightningIn > 0f) return;
            _nextLightningIn = NextRange(8f, 30f);
            _lightningTimer = 0.15f;
            lightningLight.transform.rotation =
                Quaternion.Euler(45f, NextRange(0f, 360f), 0f);
            // Was 30k-60k lux in HDRP units.
            lightningLight.intensity =
                UrpLightUnits.Directional(NextRange(30000f, 60000f));
            lightningLight.enabled = true;

            if (thunderSource != null)
            {
                if (thunderSource.clip == null) thunderSource.clip = thunderClip;
                if (thunderSource.clip != null)
                {
                    float distance = NextRange(800f, 3400f);
                    thunderSource.volume = Mathf.Clamp01(900f / distance);
                    thunderSource.PlayDelayed(distance / 340f); // speed of sound
                }
            }
        }

        // ------------------------------------------------------------------- wind

        void UpdateWind(float dt)
        {
            if (!Application.isPlaying) return;
            float time = Time.time;
            // 2-octave gust noise.
            float gust = 0.65f * Mathf.PerlinNoise(time * 0.05f, 0.37f)
                       + 0.35f * Mathf.PerlinNoise(time * 0.21f, 7.13f);
            float wind01 = Mathf.Clamp01(gust * 0.55f + Mathf.Lerp(0.15f, 0.85f, _storm));

            if (windZone != null)
            {
                windZone.windMain = Mathf.Lerp(0.2f, 1.5f, wind01);
                windZone.windTurbulence = Mathf.Lerp(0.1f, 0.9f, wind01);
            }
            if (windSource != null)
            {
                if (!windSource.isPlaying && windSource.clip != null)
                {
                    windSource.loop = true;
                    windSource.Play();
                }
                windSource.volume = 0.08f + 0.45f * wind01;
                windSource.pitch = 0.9f + 0.25f * wind01;
            }
            if (terrain != null && terrain.terrainData != null)
            {
                // Note: instanced mesh details ignore wavingGrass (documented Unity
                // limitation) — this carries any texture details, trees, and intent.
                var td = terrain.terrainData;
                td.wavingGrassStrength = Mathf.Lerp(0.3f, 0.8f, wind01);
                td.wavingGrassSpeed = Mathf.Lerp(0.3f, 0.8f, wind01);
                td.wavingGrassAmount = Mathf.Lerp(0.3f, 0.7f, wind01);
            }
            // Meteor shower bookkeeping (audio bed fade).
            if (_showerRemaining > 0f)
            {
                _showerRemaining -= dt;
                if (rumbleSource != null && rumbleSource.isPlaying)
                {
                    rumbleSource.volume = 0.3f * Mathf.Clamp01(_showerRemaining / 3f);
                    if (_showerRemaining <= 0f) rumbleSource.Stop();
                }
            }
        }

        // ----------------------------------------------------------------- flybys

        void UpdateFlybys(float dt)
        {
            if (!Application.isPlaying) return;
            _nextFlybyIn -= dt;
            if (_nextFlybyIn <= 0f)
            {
                _nextFlybyIn = NextRange(120f, 300f);
                LaunchFlyby();
            }
            TickMovers(_flybyPool, dt);
        }

        void LaunchFlyby()
        {
            if (flybyMesh == null || flybyMaterial == null) return;
            Vector3 center = skyAnchor != null ? skyAnchor.position : Vector3.zero;
            float heading = NextRange(0f, 360f) * Mathf.Deg2Rad;
            var across = new Vector3(Mathf.Cos(heading), 0f, Mathf.Sin(heading));
            float altitude = NextRange(500f, 900f);
            Vector3 start = center - across * 2400f + Vector3.up * altitude
                            + Vector3.Cross(across, Vector3.up) * NextRange(-600f, 600f);
            Vector3 velocity = across * 150f;

            Mover m = GetPooled(_flybyPool, 2, CreateFlyby);
            if (m == null) return;
            m.go.transform.SetPositionAndRotation(start, Quaternion.LookRotation(across));
            m.velocity = velocity;
            m.life = 32f;
            m.go.SetActive(true);
            if (m.trails != null)
                foreach (var tr in m.trails) if (tr != null) tr.Clear();
        }

        Mover CreateFlyby()
        {
            var go = new GameObject("SkyFlyby") { layer = SkyObjectLayer };
            go.transform.SetParent(transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = flybyMesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = flybyMaterial;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            var trails = new TrailRenderer[2];
            for (int i = 0; i < 2; i++)
            {
                var wing = new GameObject(i == 0 ? "Contrail_L" : "Contrail_R")
                    { layer = SkyObjectLayer };
                wing.transform.SetParent(go.transform, false);
                wing.transform.localPosition = new Vector3(i == 0 ? -6f : 6f, 0f, -2f);
                var tr = wing.AddComponent<TrailRenderer>();
                tr.sharedMaterial = contrailMaterial != null ? contrailMaterial : flybyMaterial;
                tr.time = 10f;
                tr.startWidth = 2.5f;
                tr.endWidth = 0f;
                tr.minVertexDistance = 8f;
                tr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                trails[i] = tr;
            }
            return new Mover { go = go, trails = trails };
        }

        // ------------------------------------------------ shooting stars / meteors

        void UpdateStreaks(float dt)
        {
            if (!Application.isPlaying) return;
            float sunElev = SunElevationDeg(TimeOfDay01);
            bool night = sunElev < -8f;
            bool shower = _showerRemaining > 0f;
            if (night || shower)
            {
                _nextStreakIn -= dt;
                if (_nextStreakIn <= 0f)
                {
                    // Night ambience ~3/min; meteor shower ~30/min (day or night).
                    _nextStreakIn = shower ? NextRange(1.2f, 2.8f) : NextRange(12f, 28f);
                    LaunchStreak();
                }
            }
            TickMovers(_streakPool, dt);
        }

        void LaunchStreak()
        {
            Mover m = GetPooled(_streakPool, 8, CreateStreak);
            if (m == null) return;
            Vector3 center = skyAnchor != null ? skyAnchor.position : Vector3.zero;
            float az = NextRange(0f, 360f) * Mathf.Deg2Rad;
            float elev = NextRange(30f, 65f) * Mathf.Deg2Rad;
            var dir = new Vector3(Mathf.Sin(az) * Mathf.Cos(elev), Mathf.Sin(elev),
                                  Mathf.Cos(az) * Mathf.Cos(elev));
            Vector3 start = center + dir * NextRange(2200f, 3200f);
            float fall = NextRange(0f, 360f) * Mathf.Deg2Rad;
            Vector3 velocity = (new Vector3(Mathf.Cos(fall), 0f, Mathf.Sin(fall))
                                + Vector3.down * 1.7f).normalized * 900f;
            m.go.transform.SetPositionAndRotation(start,
                Quaternion.FromToRotation(Vector3.up, -velocity));
            m.velocity = velocity;
            m.life = 1.1f;
            m.go.SetActive(true);
        }

        Mover CreateStreak()
        {
            // Stretched emissive capsule reads as a streak at distance.
            var go = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            go.name = "SkyStreak";
            go.layer = SkyObjectLayer;
            Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(transform, false);
            go.transform.localScale = new Vector3(2f, 30f, 2f);
            var mr = go.GetComponent<Renderer>();
            if (streakMaterial != null) mr.sharedMaterial = streakMaterial;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return new Mover { go = go };
        }

        // ------------------------------------------------------------ pool helpers

        Mover GetPooled(List<Mover> pool, int max, System.Func<Mover> factory)
        {
            foreach (var m in pool)
                if (m.go != null && !m.go.activeSelf) return m;
            if (pool.Count >= max) return null;
            var created = factory();
            if (created?.go == null) return null;
            created.go.SetActive(false);
            pool.Add(created);
            return created;
        }

        void TickMovers(List<Mover> pool, float dt)
        {
            foreach (var m in pool)
            {
                if (m.go == null || !m.go.activeSelf) continue;
                m.go.transform.position += m.velocity * dt;
                m.life -= dt;
                if (m.life <= 0f) m.go.SetActive(false);
            }
        }
    }
}
