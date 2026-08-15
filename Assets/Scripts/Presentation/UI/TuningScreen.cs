using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UIElements;

namespace Tarsiege
{
    /// <summary>
    /// Serialized snapshot of every runtime-tunable rendering value. This is the
    /// exact schema written to persistentDataPath/tuning.json and to the clipboard
    /// (COPY JSON) — hand it back to the forges to bake preferred values.
    /// Defaults mirror the forge-baked profile so a missing file is a no-op.
    /// </summary>
    [Serializable]
    public class TuningData
    {
        public bool tuningEnabled;

        // Exposure
        public bool exposureAuto = true;
        public float exposureCompensation = 0f;
        public float exposureLimitMin = 6.5f;
        public float exposureLimitMax = 14.5f;
        public float exposureFixedEv = 13.5f;

        // Fog
        public float fogMeanFreePath = ArtDirectionProfile.DefaultClearMeanFreePath;
        public float fogAnisotropy = 0.7f;
        public float fogDepthExtent = 600f;
        public float fogMultipleScattering = 0.3f;

        // Shadows / AO / sun
        public float microShadowOpacity = 0.6f;
        public float aoIntensity = 1.0f;
        public float contactShadowLength = 0.25f;
        public float sunIntensityMultiplier = 1f;

        // Post
        public float bloomIntensity = 0.12f;
        public float vignetteIntensity = 0.26f;
        public float filmGrainIntensity = 0.15f;
        public float chromaticAberration = 0.05f;
        public float lensFlareIntensity = 0.06f;
        public float saturation = 8f;

        // Sky / time
        public float timeOfDay01 = 0.638f;
        public float timeOfDaySpeed = 0f;
        public float stormWeight = 0f;

        // Emissives
        public float emissiveMultiplier = 1f;

        public TuningData Clone() => JsonUtility.FromJson<TuningData>(JsonUtility.ToJson(this));
    }

    /// <summary>
    /// One-time sweep of scene renderers for the forge-emissive material families
    /// (M_Trim*, M_Emissive*, M_Screen*); caches each material's original
    /// _EmissiveColor so a global multiplier can be applied and later restored.
    /// At runtime in a player these are per-scene instanced copies — mutating them
    /// is acceptable; in the editor Restore() undoes the edit on teardown.
    /// </summary>
    static class TuningEmissives
    {
        static readonly int EmissiveColorId = Shader.PropertyToID("_EmissionColor");
        static readonly string[] Prefixes = { "M_Trim", "M_Emissive", "M_Screen" };
        static Dictionary<Material, Color> _base;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => _base = null;

        public static void Apply(float multiplier)
        {
            EnsureSwept();
            foreach (var kv in _base)
                if (kv.Key != null)
                    kv.Key.SetColor(EmissiveColorId, kv.Value * multiplier);
        }

        /// <summary>Restore original emissive colors (editor hygiene on teardown).</summary>
        public static void Restore()
        {
            if (_base == null) return;
            foreach (var kv in _base)
                if (kv.Key != null)
                    kv.Key.SetColor(EmissiveColorId, kv.Value);
        }

        static void EnsureSwept()
        {
            if (_base != null) return;
            _base = new Dictionary<Material, Color>();
            var renderers = UnityEngine.Object.FindObjectsByType<Renderer>(
                FindObjectsInactive.Include);
            foreach (var r in renderers)
            {
                var mats = r.sharedMaterials;
                if (mats == null) continue;
                foreach (var mat in mats)
                {
                    if (mat == null || _base.ContainsKey(mat)) continue;
                    if (!NameMatches(mat.name)) continue;
                    if (!mat.HasProperty(EmissiveColorId)) continue;
                    _base[mat] = mat.GetColor(EmissiveColorId);
                }
            }
        }

        static bool NameMatches(string name)
        {
            foreach (string p in Prefixes)
                if (name.StartsWith(p, StringComparison.Ordinal)) return true;
            return false;
        }
    }

    /// <summary>
    /// F10 runtime tuning panel on its own UIDocument overlay (sorted above the
    /// settings document; same decoupled pattern as SettingsScreen). While open:
    /// timescale 0, gameplay input off, cursor unlocked — Esc or F10 closes and
    /// restores. Sliders live-apply to the ACTIVE global volume profile (runtime
    /// copy via volume.profile), the sun light, SkyDirector and the forge emissive
    /// materials, all null-tolerant. Values persist to persistentDataPath/
    /// tuning.json and re-apply on scene load when tuningEnabled is true; COPY
    /// JSON dumps the current values for baking back into the forges.
    /// </summary>
    public class TuningScreen : MonoBehaviour
    {
        public static TuningScreen Instance { get; private set; }

        public bool IsOpen { get; private set; }

        internal static string OverridePath; // test hook, mirrors SettingsStore

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => OverridePath = null;

        static string FilePath => string.IsNullOrEmpty(OverridePath)
            ? Path.Combine(Application.persistentDataPath, "tuning.json")
            : OverridePath;

        UIDocument _doc;
        VisualElement _rootLayer;
        VisualElement _panel;
        ScrollView _scroll;

        TuningData _data = new TuningData();
        TuningData _baseline = new TuningData();
        bool _acquired;
        bool _dirty;
        float _lastSaveAt;
        float _savedTimeScale = 1f;
        bool _blockedLastFrame;

        // Volume overrides (any may be null — tolerated everywhere).
        Volume _volume;
        // URP has no Exposure, Fog (volumetric), MicroShadowing, ScreenSpaceAmbientOcclusion
        // volume override, ContactShadows or ScreenSpaceLensFlare. Their sliders are dropped
        // rather than faked: SSAO is a Renderer Feature baked per tier by UrpSetup, and the
        // rest have no URP equivalent. TuningData still carries the fields so saved tuning
        // JSON from the HDRP project round-trips.
        Bloom _bloom;
        Vignette _vignette;
        FilmGrain _grain;
        ChromaticAberration _chroma;
        ColorAdjustments _colorAdjust;

        // Sun multiplier bookkeeping: external drivers (SkyDirector) rewrite
        // sun.intensity every frame; we detect their writes in LateUpdate and
        // rescale without compounding.
        Light _sun;
        float _sunUnscaled = -1f;
        float _lastAppliedSun = float.NaN;
        bool _sunScalingActive;

        // ---------------------------------------------------------------- lifecycle

        void Awake()
        {
            Instance = this;
            _doc = gameObject.GetComponent<UIDocument>();
            if (_doc == null) _doc = gameObject.AddComponent<UIDocument>();
            if (_doc.panelSettings == null)
                _doc.panelSettings = Resources.Load<PanelSettings>(TarsiegePaths.PanelSettings);
            _doc.sortingOrder = 60f; // above SettingsScreen (50) and the main HUD
        }

        IEnumerator Start()
        {
            // Let SkyDirector/forged refs finish their own OnEnable/Awake first.
            yield return null;
            Acquire();
            LoadFile();
        }

        void OnDestroy()
        {
            if (_dirty) SaveFile();
            TuningEmissives.Restore();
            if (IsOpen) Time.timeScale = _savedTimeScale > 0f ? _savedTimeScale : 1f;
            if (Instance == this) Instance = null;
        }

        void Update()
        {
            var kb = Keyboard.current;
            if (kb != null)
            {
                if (kb.f10Key.wasPressedThisFrame)
                {
                    if (IsOpen) Close();
                    // Use last frame's blocked state (race-proofing pattern from
                    // SettingsScreen): a modal that closed on this same frame's
                    // input shouldn't let us pop open underneath it.
                    else if (!_blockedLastFrame) Open();
                }
                else if (IsOpen && kb.escapeKey.wasPressedThisFrame)
                {
                    // Esc also fired the shared Menu action; SettingsScreen doesn't
                    // know about this panel and may have just opened over us on the
                    // same keypress — close both so Esc reads as "dismiss".
                    if (SettingsScreen.Instance != null && SettingsScreen.Instance.IsOpen)
                        SettingsScreen.Instance.Close();
                    Close();
                }
            }

            // Tuning is the precedence ceiling — a dev overlay always wins — so this is
            // always false today. Kept so the shape matches its peers and so inserting a
            // higher surface later is a one-line change.
            _blockedLastFrame = MenuLayer.Above(MenuLayerId.Tuning);

            if (_dirty && Time.unscaledTime - _lastSaveAt > 0.75f) SaveFile();
        }

        void LateUpdate() => ApplySunMultiplier();

        // ------------------------------------------------------------- open / close

        public void Open()
        {
            if (IsOpen) return;
            Acquire();
            _savedTimeScale = Time.timeScale;
            Time.timeScale = 0f;
            BuildUi();
            IsOpen = true;
            MenuLayer.Set(MenuLayerId.Tuning, true);
            SetInputCaptured(true);
        }

        public void Close()
        {
            if (!IsOpen) return;
            IsOpen = false;
            if (_rootLayer != null)
            {
                _rootLayer.RemoveFromHierarchy();
                _rootLayer = null;
            }
            Time.timeScale = _savedTimeScale > 0f ? _savedTimeScale : 1f;
            MenuLayer.Set(MenuLayerId.Tuning, false);
            SetInputCaptured(false);
            SaveFile();
        }

        /// <summary>
        /// Capture is derived from the whole MenuLayer stack, not from this screen alone
        /// — closing one surface must not re-lock the cursor while another is still up.
        /// The parameter is now redundant and kept only so call sites read unchanged.
        /// </summary>
        void SetInputCaptured(bool captured) => MenuLayer.ApplyCapture();

        // ---------------------------------------------------------------- acquire

        void Acquire()
        {
            if (_acquired) return;
            _acquired = true;

            AcquireVolume();
            AcquireSun();
            CaptureBaseline();
            _data = _baseline.Clone();
        }

        void AcquireVolume()
        {
            var storm = SkyDirector.Instance != null ? SkyDirector.Instance.stormVolume : null;
            Volume best = null;
            foreach (var v in FindObjectsByType<Volume>())
            {
                if (!v.isGlobal || v == storm || v.sharedProfile == null) continue;
                if (best == null || v.priority < best.priority) best = v;
            }
            if (best == null)
            {
                Debug.LogWarning("[TuningScreen] No global Volume found — profile sliders inert.");
                return;
            }
            _volume = best;
            // volume.profile instantiates a runtime copy of sharedProfile — the
            // asset on disk is never touched; VolumeManager blends the copy.
            var profile = _volume.profile;
            profile.TryGet(out _bloom);
            profile.TryGet(out _vignette);
            profile.TryGet(out _grain);
            profile.TryGet(out _chroma);
            profile.TryGet(out _colorAdjust);
        }

        void AcquireSun()
        {
            if (SkyDirector.Instance != null && SkyDirector.Instance.sunLight != null)
            {
                _sun = SkyDirector.Instance.sunLight;
                return;
            }
            var tod = FindAnyObjectByType<TimeOfDaySystem>();
            if (tod != null && tod.sun != null)
            {
                _sun = tod.sun;
                return;
            }
            foreach (var light in FindObjectsByType<Light>())
                if (light.type == LightType.Directional &&
                    (_sun == null || light.intensity > _sun.intensity))
                    _sun = light;
        }

        void CaptureBaseline()
        {
            var b = new TuningData();
            b.sunIntensityMultiplier = 1f;
            if (_bloom != null) b.bloomIntensity = _bloom.intensity.value;
            if (_vignette != null) b.vignetteIntensity = _vignette.intensity.value;
            if (_grain != null) b.filmGrainIntensity = _grain.intensity.value;
            if (_chroma != null) b.chromaticAberration = _chroma.intensity.value;
            if (_colorAdjust != null) b.saturation = _colorAdjust.saturation.value;
            var sky = SkyDirector.Instance;
            if (sky != null)
            {
                b.timeOfDay01 = sky.TimeOfDay01;
                b.stormWeight = sky.StormWeight01;
            }
            b.timeOfDaySpeed = SettingsStore.Current != null ? SettingsStore.Current.todSpeed : 0f;
            b.emissiveMultiplier = 1f;
            _baseline = b;
        }

        // ------------------------------------------------------------- persistence

        void LoadFile()
        {
            try
            {
                if (!File.Exists(FilePath)) return;
                var loaded = JsonUtility.FromJson<TuningData>(File.ReadAllText(FilePath));
                if (loaded == null) return;
                if (!loaded.tuningEnabled) return; // saved values ignored until enabled
                if (IsOpen) return;                // user beat the coroutine to F10
                _data = loaded;
                ApplyAll();
            }
            catch (Exception e)
            {
                Debug.LogWarning("[TuningScreen] tuning.json load failed: " + e.Message);
            }
        }

        void SaveFile()
        {
            _dirty = false;
            _lastSaveAt = Time.unscaledTime;
            try
            {
                File.WriteAllText(FilePath, JsonUtility.ToJson(_data, true));
            }
            catch (Exception e)
            {
                Debug.LogWarning("[TuningScreen] tuning.json save failed: " + e.Message);
            }
        }

        void MarkDirty() => _dirty = true;

        // ---------------------------------------------------------------- appliers

        void ApplyAll()
        {
            ApplyExposure();
            ApplyFog();
            ApplyShadows();
            ApplyPost();
            ApplySky();
            ApplyEmissives();
        }

        // Exposure and volumetric fog have no URP equivalent; SkyDirector now drives
        // ColorAdjustments.postExposure instead. Kept as no-ops so call sites stay intact.
        void ApplyExposure() { }

        void ApplyFog() { }

        void ApplyShadows()
        {
            if (!Mathf.Approximately(_data.sunIntensityMultiplier, 1f))
                _sunScalingActive = true;
        }

        void ApplyPost()
        {
            if (_bloom != null) _bloom.intensity.Override(_data.bloomIntensity);
            if (_vignette != null) _vignette.intensity.Override(_data.vignetteIntensity);
            if (_grain != null) _grain.intensity.Override(_data.filmGrainIntensity);
            if (_chroma != null) _chroma.intensity.Override(_data.chromaticAberration);
            if (_colorAdjust != null) _colorAdjust.saturation.Override(_data.saturation);
        }

        void ApplySky()
        {
            var sky = SkyDirector.Instance;
            if (sky != null)
            {
                // Only push when actually different: setting TimeOfDay01 flips the
                // sun to "driven" and abandons the forged look, so an untouched
                // slider must stay hands-off.
                if (Mathf.Abs(sky.TimeOfDay01 - _data.timeOfDay01) > 0.0005f)
                    sky.TimeOfDay01 = _data.timeOfDay01;
                if (Mathf.Abs(sky.StormWeight01 - _data.stormWeight) > 0.0005f)
                    sky.StormWeight01 = _data.stormWeight;
            }
            SkyHook.Director?.SetTimeOfDaySpeed(_data.timeOfDaySpeed);
        }

        void ApplyEmissives() => TuningEmissives.Apply(_data.emissiveMultiplier);

        void ApplySunMultiplier()
        {
            if (!_sunScalingActive || _sun == null) return;
            float current = _sun.intensity;
            // A driver (SkyDirector / TimeOfDaySystem) rewrote intensity since our
            // last write — adopt its value as the new unscaled base. If nothing
            // touched it, keep the cached base so the multiplier never compounds.
            if (float.IsNaN(_lastAppliedSun) || !Mathf.Approximately(current, _lastAppliedSun))
                _sunUnscaled = current;
            if (_sunUnscaled < 0f) _sunUnscaled = current;
            _lastAppliedSun = _sunUnscaled * _data.sunIntensityMultiplier;
            _sun.intensity = _lastAppliedSun;
        }

        // ------------------------------------------------------------------- reset

        void ResetSection(string key)
        {
            CopySection(_baseline, _data, key);
            ApplySection(key);
            MarkDirty();
            RebuildUi();
        }

        void ResetAll()
        {
            bool keepEnabled = _data.tuningEnabled;
            _data = _baseline.Clone();
            _data.tuningEnabled = keepEnabled;
            ApplyAll();
            MarkDirty();
            RebuildUi();
        }

        static void CopySection(TuningData from, TuningData to, string key)
        {
            switch (key)
            {
                case "exposure":
                    to.exposureAuto = from.exposureAuto;
                    to.exposureCompensation = from.exposureCompensation;
                    to.exposureLimitMin = from.exposureLimitMin;
                    to.exposureLimitMax = from.exposureLimitMax;
                    to.exposureFixedEv = from.exposureFixedEv;
                    break;
                case "fog":
                    to.fogMeanFreePath = from.fogMeanFreePath;
                    to.fogAnisotropy = from.fogAnisotropy;
                    to.fogDepthExtent = from.fogDepthExtent;
                    to.fogMultipleScattering = from.fogMultipleScattering;
                    break;
                case "shadows":
                    to.microShadowOpacity = from.microShadowOpacity;
                    to.aoIntensity = from.aoIntensity;
                    to.contactShadowLength = from.contactShadowLength;
                    to.sunIntensityMultiplier = from.sunIntensityMultiplier;
                    break;
                case "post":
                    to.bloomIntensity = from.bloomIntensity;
                    to.vignetteIntensity = from.vignetteIntensity;
                    to.filmGrainIntensity = from.filmGrainIntensity;
                    to.chromaticAberration = from.chromaticAberration;
                    to.lensFlareIntensity = from.lensFlareIntensity;
                    to.saturation = from.saturation;
                    break;
                case "sky":
                    to.timeOfDay01 = from.timeOfDay01;
                    to.timeOfDaySpeed = from.timeOfDaySpeed;
                    to.stormWeight = from.stormWeight;
                    break;
                case "emissive":
                    to.emissiveMultiplier = from.emissiveMultiplier;
                    break;
            }
        }

        void ApplySection(string key)
        {
            switch (key)
            {
                case "exposure": ApplyExposure(); break;
                case "fog": ApplyFog(); break;
                case "shadows": ApplyShadows(); break;
                case "post": ApplyPost(); break;
                case "sky": ApplySky(); break;
                case "emissive": ApplyEmissives(); break;
            }
        }

        // ---------------------------------------------------------------- UI build

        void RebuildUi()
        {
            if (!IsOpen) return;
            if (_rootLayer != null)
            {
                _rootLayer.RemoveFromHierarchy();
                _rootLayer = null;
            }
            BuildUi();
        }

        /// <summary>Panel height in pixels — screen-derived, never percent-of-zero.</summary>
        static float PanelHeightPx() => Mathf.Clamp(Screen.height * 0.82f, 320f, 1100f);

        void ResizePanel()
        {
            if (_panel == null) return;
            _panel.style.height = PanelHeightPx();
        }

        void BuildUi()
        {
            var root = _doc != null ? _doc.rootVisualElement : null;
            if (root == null) return;

            // This document's own root can come through with height 0 (percent
            // sizing then resolves to nothing and the panel collapses into a strip
            // at the top). Fill it defensively and size the panel in PIXELS.
            Styles.AbsoluteFill(root);

            _rootLayer = Styles.FullScreen();
            _rootLayer.pickingMode = PickingMode.Position;
            _rootLayer.style.backgroundColor = new Color(0f, 0f, 0f, 0.45f);
            _rootLayer.style.justifyContent = Justify.Center;
            _rootLayer.style.alignItems = Align.Center;
            root.Add(_rootLayer);

            _panel = Styles.Column();
            Styles.Panel(_panel);
            _panel.style.width = 560f;
            // DEFINITE pixel height (percent would inherit the root's zero height):
            // the ScrollView needs a real bound or flex shrinks every row to nothing.
            _panel.style.height = PanelHeightPx();
            _panel.style.position = Position.Absolute;
            _panel.style.top = 40f;
            _rootLayer.Add(_panel);
            root.RegisterCallback<GeometryChangedEvent>(_ => ResizePanel());

            var titleRow = Styles.Row();
            titleRow.style.justifyContent = Justify.SpaceBetween;
            titleRow.style.alignItems = Align.Center;
            titleRow.Add(Styles.Header("TUNING"));
            titleRow.Add(Styles.Label("F10 / Esc closes  ·  game paused", 10, Styles.TextDim));
            titleRow.style.flexShrink = 0f;
            _panel.Add(titleRow);

            _scroll = new ScrollView(ScrollViewMode.Vertical);
            _scroll.style.flexGrow = 1f;
            _scroll.style.flexShrink = 1f;
            _scroll.style.minHeight = 0f; // lets flex actually clip → real scrolling
            _panel.Add(_scroll);

            BuildExposureSection();
            BuildFogSection();
            BuildShadowsSection();
            BuildPostSection();
            BuildSkySection();
            BuildEmissiveSection();

            AddToggle("Apply on scene load (tuningEnabled)", _data.tuningEnabled,
                v => { _data.tuningEnabled = v; MarkDirty(); },
                "Re-apply these saved values every time a map loads. Off = this session only.",
                _panel);

            var row = Styles.Row();
            row.style.justifyContent = Justify.FlexEnd;
            row.style.marginTop = 10f;
            var resetAll = Styles.Button("RESET ALL", ResetAll);
            resetAll.style.marginRight = 6f;
            row.Add(resetAll);
            var copy = Styles.Button("COPY JSON", CopyToClipboard);
            copy.style.marginRight = 6f;
            row.Add(copy);
            row.Add(Styles.Button("CLOSE", Close));
            row.style.flexShrink = 0f;
            _panel.Add(row);
        }

        void CopyToClipboard()
        {
            GUIUtility.systemCopyBuffer = JsonUtility.ToJson(_data, true);
            GameEvents.Notify("Tuning values copied to clipboard");
        }

        // URP has no Exposure volume override. SkyDirector drives ColorAdjustments
        // postExposure from sun elevation instead, so there is nothing to tune here.
        void BuildExposureSection()
        {
            SectionHeader("EXPOSURE", "exposure", "Not available in URP");
        }

        // URP has no volumetric Fog override; only the built-in linear/exponential fog in
        // Lighting settings, which is not per-volume tunable.
        void BuildFogSection()
        {
            SectionHeader("FOG", "fog", "Not available in URP");
        }

        void BuildShadowsSection()
        {
            SectionHeader("SHADOWS / AO", "shadows", null);
            // Micro-shadows and contact shadows do not exist in URP, and AO is a Renderer
            // Feature baked per tier by UrpSetup rather than a runtime-tunable override.
            if (_sun != null)
                AddSlider("Sun intensity", 0.25f, 2f, _data.sunIntensityMultiplier,
                    v =>
                    {
                        _data.sunIntensityMultiplier = v;
                        _sunScalingActive = true;
                        MarkDirty();
                    },
                    v => "x" + v.ToString("0.00"),
                    "Sunlight power multiplier, on top of whatever the sky is doing.");
        }

        void BuildPostSection()
        {
            SectionHeader("POST", "post", null);
            if (_bloom != null)
                AddSlider("Bloom", 0f, 0.5f, _data.bloomIntensity,
                    v => { _data.bloomIntensity = v; ApplyPost(); MarkDirty(); },
                    v => v.ToString("0.000"),
                    "Glow bleeding off bright things.");
            if (_vignette != null)
                AddSlider("Vignette", 0f, 0.5f, _data.vignetteIntensity,
                    v => { _data.vignetteIntensity = v; ApplyPost(); MarkDirty(); },
                    v => v.ToString("0.000"),
                    "Darkened screen corners; draws the eye to the center.");
            if (_grain != null)
                AddSlider("Film grain", 0f, 0.4f, _data.filmGrainIntensity,
                    v => { _data.filmGrainIntensity = v; ApplyPost(); MarkDirty(); },
                    v => v.ToString("0.000"),
                    "Subtle animated noise; makes gradients feel filmic.");
            if (_chroma != null)
                AddSlider("Chromatic aberration", 0f, 0.2f, _data.chromaticAberration,
                    v => { _data.chromaticAberration = v; ApplyPost(); MarkDirty(); },
                    v => v.ToString("0.000"),
                    "Color fringing at screen edges (lens imperfection).");
            if (_colorAdjust != null)
                AddSlider("Saturation", -20f, 20f, _data.saturation,
                    v => { _data.saturation = v; ApplyPost(); MarkDirty(); },
                    v => v.ToString("+0.0;-0.0;0.0"),
                    "Color intensity. Left = washed out, right = vivid.");
        }

        void BuildSkySection()
        {
            SectionHeader("SKY / TIME", "sky",
                SkyDirector.Instance != null ? null : "SkyDirector missing");
            if (SkyDirector.Instance == null) return;
            AddSlider("Time of day", 0f, 1f, _data.timeOfDay01,
                v => { _data.timeOfDay01 = v; ApplySky(); MarkDirty(); },
                v => (v * 24f).ToString("0.0") + " h",
                "Drag the sun across the sky. 0.5 = noon, 0/1 = midnight.");
            AddSlider("Time speed", 0f, 8f, _data.timeOfDaySpeed,
                v => { _data.timeOfDaySpeed = v; ApplySky(); MarkDirty(); },
                v => v < 0.05f ? "frozen" : v.ToString("0.0") + " deg/min",
                "How fast the sun moves on its own. 0 = frozen at the time above.");
            AddSlider("Storm weight", 0f, 1f, _data.stormWeight,
                v => { _data.stormWeight = v; ApplySky(); MarkDirty(); },
                v => v.ToString("0.00"),
                "Blend toward full storm (clouds, fog, dim sun).");
        }

        void BuildEmissiveSection()
        {
            SectionHeader("EMISSIVES", "emissive", null);
            AddSlider("Global emissive", 0.2f, 2f, _data.emissiveMultiplier,
                v => { _data.emissiveMultiplier = v; ApplyEmissives(); MarkDirty(); },
                v => "x" + v.ToString("0.00"),
                "Brightness of glowing trim/screens/lights.");
        }

        // ------------------------------------------------------------- UI helpers

        /// <summary>Muted helper text shown under a control's label (55% opacity).</summary>
        static readonly Color DescText =
            new Color(Styles.Text.r, Styles.Text.g, Styles.Text.b, 0.55f);

        /// <summary>
        /// Add a control row to <paramref name="parent"/> (default: the scroll),
        /// optionally stacking a small wrapping description line beneath it.
        /// </summary>
        void AddRow(VisualElement row, string desc, VisualElement parent = null)
        {
            var target = parent ?? _scroll;
            // flexShrink 0 everywhere: rows keep their natural height and the
            // ScrollView scrolls, instead of the column compressing rows to fit.
            row.style.flexShrink = 0f;
            if (string.IsNullOrEmpty(desc))
            {
                target.Add(row);
                return;
            }
            var col = Styles.Column();
            col.style.marginBottom = 6f;
            col.style.flexShrink = 0f;
            row.style.marginBottom = 0f;
            col.Add(row);
            var d = Styles.Label(desc, 11, DescText);
            d.style.whiteSpace = WhiteSpace.Normal;
            d.style.marginTop = 1f;
            d.style.flexShrink = 0f;
            col.Add(d);
            target.Add(col);
        }

        void SectionHeader(string title, string key, string missingNote)
        {
            var row = Styles.Row();
            row.style.justifyContent = Justify.SpaceBetween;
            row.style.alignItems = Align.Center;
            row.style.marginTop = 8f;
            var header = Styles.Header(title);
            header.style.marginBottom = 2f;
            row.Add(header);
            if (missingNote == null)
            {
                var reset = Styles.Button("Reset", () => ResetSection(key));
                reset.style.fontSize = 10f;
                reset.style.paddingTop = 2f;
                reset.style.paddingBottom = 2f;
                reset.style.marginTop = 0f;
                row.Add(reset);
            }
            else
            {
                row.Add(Styles.Label(missingNote, 10, Styles.Warn));
            }
            row.style.flexShrink = 0f;
            _scroll.Add(row);
        }

        void AddSlider(string label, float lo, float hi, float value,
            Action<float> onChange, Func<float, string> format, string desc = null)
        {
            var row = Styles.Row();
            row.style.alignItems = Align.Center;
            row.style.marginBottom = 4f;

            var name = Styles.Label(label, 12, Styles.Text);
            name.style.width = 210f;
            row.Add(name);

            var slider = new Slider(lo, hi) { value = Mathf.Clamp(value, lo, hi) };
            slider.style.flexGrow = 1f;
            row.Add(slider);

            var readout = Styles.Label(format(value), 12, Styles.TextDim);
            readout.style.width = 78f;
            readout.style.unityTextAlign = TextAnchor.MiddleRight;
            slider.RegisterValueChangedCallback(evt =>
            {
                readout.text = format(evt.newValue);
                onChange(evt.newValue);
            });
            row.Add(readout);

            AddRow(row, desc);
        }

        /// <summary>Slider with a logarithmic value mapping (for wide metric ranges).</summary>
        void AddLogSlider(string label, float lo, float hi, float value,
            Action<float> onChange, Func<float, string> format, string desc = null)
        {
            float ToT(float v) => Mathf.Log(Mathf.Clamp(v, lo, hi) / lo) / Mathf.Log(hi / lo);
            float FromT(float t) => lo * Mathf.Pow(hi / lo, Mathf.Clamp01(t));

            var row = Styles.Row();
            row.style.alignItems = Align.Center;
            row.style.marginBottom = 4f;

            var name = Styles.Label(label, 12, Styles.Text);
            name.style.width = 210f;
            row.Add(name);

            var slider = new Slider(0f, 1f) { value = ToT(value) };
            slider.style.flexGrow = 1f;
            row.Add(slider);

            var readout = Styles.Label(format(value), 12, Styles.TextDim);
            readout.style.width = 78f;
            readout.style.unityTextAlign = TextAnchor.MiddleRight;
            slider.RegisterValueChangedCallback(evt =>
            {
                float v = FromT(evt.newValue);
                readout.text = format(v);
                onChange(v);
            });
            row.Add(readout);

            AddRow(row, desc);
        }

        void AddToggle(string label, bool value, Action<bool> onChange,
            string desc = null, VisualElement parent = null)
        {
            var row = Styles.Row();
            row.style.alignItems = Align.Center;
            row.style.marginBottom = 4f;

            var name = Styles.Label(label, 12, Styles.Text);
            name.style.width = 280f;
            row.Add(name);

            var toggle = new Toggle { value = value };
            toggle.RegisterValueChangedCallback(evt => onChange(evt.newValue));
            row.Add(toggle);

            AddRow(row, desc, parent);
        }
    }
}
