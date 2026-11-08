using UnityEngine;
using UnityEngine.UIElements;

namespace Tarsiege
{
    /// <summary>
    /// Settings modal on its own UIDocument overlay (sorted above the main HUD
    /// document; deliberately not a UIRouter modal so feature and HUD code stay
    /// decoupled). Esc opens it when no UIRouter modal is up, Esc closes it again.
    /// Edits apply live through SettingsStore.Save → SettingsStore.Changed;
    /// this component also applies FOV + mouse sensitivity to the scene since
    /// CameraDirector/PlayerInputRelay don't subscribe themselves.
    /// </summary>
    public class SettingsScreen : MonoBehaviour, ISettingsPresentation
    {
        public static SettingsScreen Instance { get; private set; }

        public bool IsOpen { get; private set; }

        /// <summary>
        /// Raised after Close() has fully torn down. MenuScreen suspends itself while
        /// this screen is up (it draws at sortingOrder 50, BELOW the menu at 70) and
        /// resumes on this event. An event rather than MenuScreen polling IsOpen every
        /// frame: docs/MULTIPLAYER_TEMPLATE_AUDIT.md:116-122 rejects polling UI.
        /// </summary>
        public event System.Action Closed;

        UIDocument _doc;
        VisualElement _rootLayer;
        VisualElement _panel;

        /// <summary>Scrolling content host. Every row goes here, not on _panel — the panel
        /// keeps only the fixed title and button rows so those never scroll away.</summary>
        VisualElement _content;
        SettingsData _edit;
        CameraDirector _cameraDirector;

        PlayerInputRelay _boundRelay;
        bool _blockedLastFrame;

        void Awake()
        {
            Instance = this;
            SettingsPresentation.Current = this;
            _doc = gameObject.GetComponent<UIDocument>();
            if (_doc == null) _doc = gameObject.AddComponent<UIDocument>();
            if (_doc.panelSettings == null)
                _doc.panelSettings = Resources.Load<PanelSettings>(TarsiegePaths.PanelSettings);
            _doc.sortingOrder = 50f; // above the main UI document
        }

        void OnEnable()
        {
            SettingsStore.Changed += ApplyToScene;
            ApplyToScene(SettingsStore.Current);
        }

        void OnDisable()
        {
            SettingsStore.Changed -= ApplyToScene;
            BindRelay(null);
            ReleaseLayer();
        }

        void OnDestroy()
        {
            if (ReferenceEquals(SettingsPresentation.Current, this))
                SettingsPresentation.Current = null;
            ReleaseLayer();
            if (Instance == this) Instance = null;
        }

        /// <summary>
        /// Idempotent teardown. Releases the Esc-ladder bit AND raises Closed: MenuScreen
        /// suspends itself while this screen is up and only resumes on that event, so a
        /// screen destroyed while open would otherwise leave the main menu hidden forever
        /// with the cursor state stuck.
        /// </summary>
        void ReleaseLayer()
        {
            if (!IsOpen) return;
            IsOpen = false;
            MenuLayer.Set(MenuLayerId.Settings, false);
            MenuLayer.ApplyCapture();
            Closed?.Invoke();
        }

        void Update()
        {
            // LocalPlayerContext, not the registry: in a session the registry can hand
            // back a remote player, and this screen writes look sensitivity into the
            // relay it binds.
            var avatar = LocalPlayerContext.Avatar;
            BindRelay(avatar != null ? avatar.relay : null);
            _blockedLastFrame = MenuLayer.Above(MenuLayerId.Settings);
        }

        void BindRelay(PlayerInputRelay relay)
        {
            if (ReferenceEquals(_boundRelay, relay)) return;
            if (_boundRelay != null) _boundRelay.MenuToggled -= OnMenuToggled;
            _boundRelay = relay;
            if (_boundRelay != null)
            {
                _boundRelay.MenuToggled += OnMenuToggled;
                ApplyToScene(SettingsStore.Current); // fresh spawn picks up saved sens/FOV
            }
        }

        void OnMenuToggled()
        {
            // Esc only CLOSES settings now. Opening moved to PauseScreen's SETTINGS
            // button so the two screens stop competing for the same key — Esc has one
            // meaning per surface, and the surface you get is the pause menu.
            if (_blockedLastFrame) return;
            if (IsOpen) Close();
        }

        public void Open()
        {
            if (IsOpen) return;
            _edit = SettingsStore.Current.Clone();
            BuildUi();
            IsOpen = true;
            MenuLayer.Set(MenuLayerId.Settings, true);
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
            MenuLayer.Set(MenuLayerId.Settings, false);
            SetInputCaptured(false);
            Closed?.Invoke();
        }

        /// <summary>
        /// Capture is derived from the whole MenuLayer stack, not from this screen alone
        /// — closing one surface must not re-lock the cursor while another is still up.
        /// The parameter is now redundant and kept only so call sites read unchanged.
        /// </summary>
        void SetInputCaptured(bool captured) => MenuLayer.ApplyCapture();

        // ------------------------------------------------------------------ UI build

        void BuildUi()
        {
            var root = _doc != null ? _doc.rootVisualElement : null;
            if (root == null) return;

            Styles.AbsoluteFill(root);   // zero-height-root defence (UIRouter.cs:74-77)

            _rootLayer = Styles.FullScreen();
            _rootLayer.pickingMode = PickingMode.Position;
            _rootLayer.style.backgroundColor = new Color(0f, 0f, 0f, 0.45f);
            root.Add(_rootLayer);

            // Definite pixel height + a geometry hook, the TuningScreen.cs:554-580 shape.
            // The old flat column had no ScrollView and simply overflowed once the row
            // count grew; a ScrollView only clips inside a parent whose height resolves.
            _panel = Styles.Column();
            Styles.Panel(_panel);
            SkinLibrary.PanelChrome(_panel);   // no-op without the optional skin
            _panel.style.position = Position.Absolute;
            _panel.style.width = 520f;
            _panel.style.left = Length.Percent(50);
            _panel.style.translate = new Translate(Length.Percent(-50), 0);
            _panel.style.top = 40f;
            _panel.style.height = PanelHeightPx();
            _rootLayer.Add(_panel);

            _rootLayer.RegisterCallback<GeometryChangedEvent>(_ => ResizePanel());

            var title = Styles.Header("SETTINGS");
            title.style.flexShrink = 0f;
            _panel.Add(title);

            var scroll = new ScrollView(ScrollViewMode.Vertical);
            scroll.style.flexGrow = 1f;
            scroll.style.flexShrink = 1f;
            // minHeight 0 is what lets flex actually clip, and therefore what makes this
            // scroll at all. Without it the content grows straight past the panel.
            scroll.style.minHeight = 0f;
            _panel.Add(scroll);
            _content = scroll;

            Section("DISPLAY");
            AddToggle("Fullscreen", _edit.fullscreen,
                v => { _edit.fullscreen = v; Commit(); });
            AddResolutionRow();
            AddToggle("VSync", _edit.vsync,
                v => { _edit.vsync = v; Commit(); });
            AddSlider("Framerate cap", 0f, 240f, _edit.fpsCap,
                v => { _edit.fpsCap = SnapFps(v); Commit(); },
                v => SnapFps(v) <= 0 ? "uncapped" : SnapFps(v).ToString());
            AddSlider("Field of view", 60f, 100f, _edit.fov,
                v => { _edit.fov = Mathf.Round(v); Commit(); }, v => v.ToString("0"));
            AddSlider("Visual quality", 0f, 2f, _edit.visualQuality,
                v => { _edit.visualQuality = Mathf.RoundToInt(v); Commit(); },
                v => ((VisualQualityTier)Mathf.RoundToInt(v)).ToString());
            // Night mode and a running time-of-day clock are mutually exclusive
            // (NightModeController defers to the clock), and that rule must be VISIBLE:
            // a stale slider silently swallowing the toggle read as "settings are
            // broken" in playtest. Each control therefore snaps the other through its
            // own callback so readouts and _edit stay in sync from one source of truth.
            Toggle nightToggle = null;
            Slider todSlider = null;
            todSlider = AddSlider("Time-of-day speed", 0f, 8f, _edit.todSpeed,
                v =>
                {
                    _edit.todSpeed = v;
                    if (v >= 0.05f && _edit.nightMode && nightToggle != null)
                        nightToggle.value = false;   // fires its callback; see below
                    Commit();
                },
                v => v < 0.05f ? "frozen" : v.ToString("0.0") + " deg/min");
            nightToggle = AddToggle("Night mode", _edit.nightMode,
                v =>
                {
                    _edit.nightMode = v;
                    if (v && _edit.todSpeed >= 0.05f && todSlider != null)
                        todSlider.value = 0f;        // fires its callback; updates readout
                    Commit();
                });

            Section("AUDIO");
            AddSlider("Master volume", 0f, 1f, _edit.masterVolume,
                v => { _edit.masterVolume = v; Commit(); }, v => Mathf.RoundToInt(v * 100f) + "%");
            AddSlider("SFX volume", 0f, 1f, _edit.sfxVolume,
                v => { _edit.sfxVolume = v; Commit(); }, v => Mathf.RoundToInt(v * 100f) + "%");
            AddSlider("Music volume", 0f, 1f, _edit.musicVolume,
                v => { _edit.musicVolume = v; Commit(); }, v => Mathf.RoundToInt(v * 100f) + "%");

            Section("GAMEPLAY");
            AddSlider("Mouse sensitivity", 0.02f, 0.40f, _edit.mouseSensitivity,
                v => { _edit.mouseSensitivity = v; Commit(); }, v => v.ToString("0.00"));
            AddSlider("Gamepad sensitivity", 60f, 360f, _edit.padLookSensitivity,
                v => { _edit.padLookSensitivity = Mathf.Round(v); Commit(); },
                v => v.ToString("0") + " deg/s");
            AddToggle("Invert look Y", _edit.invertY,
                v => { _edit.invertY = v; Commit(); });
            AddToggle("Toggle Drift (instead of hold)", _edit.skiToggle,
                v => { _edit.skiToggle = v; Commit(); });
            AddToggle("First Flight guidance on first play", _edit.guidedIntro,
                v => { _edit.guidedIntro = v; Commit(); });
            AddToggle("Third-person camera by default", _edit.thirdPersonDefault,
                v => { _edit.thirdPersonDefault = v; Commit(); });

            Section("THIRD PERSON");
            AddToggle("Free look — hold Z", _edit.tpFreeLook,
                v => { _edit.tpFreeLook = v; Commit(); });
            AddToggle("Orbit camera — Shift+Z", _edit.tpOrbitCamera,
                v => { _edit.tpOrbitCamera = v; Commit(); });
            AddToggle("Show crosshair in third person", _edit.tpCrosshair,
                v => { _edit.tpCrosshair = v; Commit(); });
            AddToggle("Allow zoom in third person", _edit.tpZoom,
                v => { _edit.tpZoom = v; Commit(); });

            Section("HUD");
            AddToggle("Hit markers", _edit.hitMarkers,
                v => { _edit.hitMarkers = v; Commit(); });
            AddToggle("Damage numbers", _edit.damageNumbers,
                v => { _edit.damageNumbers = v; Commit(); });
            AddArmorTintRow();

            var row = Styles.Row();
            row.style.justifyContent = Justify.SpaceBetween;
            row.style.marginTop = 10f;
            row.style.flexShrink = 0f;
            row.Add(Styles.Button("CONTROLS", OpenControls));
            row.Add(Styles.Button("CREDITS", OpenCredits));
            row.Add(Styles.Button("CLOSE", Close));
            _panel.Add(row);
        }

        /// <summary>ControlsScreen draws at 55, above this document at 50 — no suspend.</summary>
        void OpenControls() => ControlsScreen.Instance?.Open();

        /// <summary>Snap the cap slider to the rates players actually want.</summary>
        static int SnapFps(float v)
        {
            int[] stops = { 0, 30, 60, 90, 120, 144, 165, 240 };
            int best = stops[0];
            float bestDist = Mathf.Abs(v - best);
            foreach (int s in stops)
            {
                float d = Mathf.Abs(v - s);
                if (d < bestDist) { best = s; bestDist = d; }
            }
            return best;
        }

        void AddResolutionRow()
        {
            var row = Styles.Row();
            row.style.alignItems = Align.Center;
            row.style.marginBottom = 6f;

            var name = Styles.Label("Resolution", 12, Styles.Text);
            name.style.width = 190f;
            row.Add(name);

            var choices = new System.Collections.Generic.List<string> { "Native" };
            var seen = new System.Collections.Generic.HashSet<long>();
            foreach (var r in Screen.resolutions)
                if (seen.Add(((long)r.width << 32) | (uint)r.height))
                    choices.Add(r.width + " x " + r.height);

            string current = _edit.resolutionWidth <= 0
                ? "Native"
                : _edit.resolutionWidth + " x " + _edit.resolutionHeight;
            if (!choices.Contains(current)) choices.Add(current);

            var dd = new DropdownField(choices, choices.IndexOf(current));
            dd.style.flexGrow = 1f;
            dd.RegisterValueChangedCallback(evt =>
            {
                if (evt.newValue == "Native")
                {
                    _edit.resolutionWidth = 0;
                    _edit.resolutionHeight = 0;
                }
                else
                {
                    string[] parts = evt.newValue.Split('x');
                    if (parts.Length == 2 &&
                        int.TryParse(parts[0].Trim(), out int w) &&
                        int.TryParse(parts[1].Trim(), out int h))
                    {
                        _edit.resolutionWidth = w;
                        _edit.resolutionHeight = h;
                    }
                }
                Commit();
            });
            row.Add(dd);

            _content.Add(row);
        }

        /// <summary>Section divider inside the scrolling content.</summary>
        void Section(string title)
        {
            var header = Styles.Header(title);
            header.style.marginTop = 10f;
            _content.Add(header);
        }

        /// <summary>
        /// CreditsScreen draws at 72, above this document at 50, so it simply covers this
        /// one — no suspend needed. Mirrors PauseScreen.OpenSettings.
        /// </summary>
        void OpenCredits() => CreditsScreen.Instance?.Open();

        float PanelHeightPx()
        {
            float h = _rootLayer != null && _rootLayer.resolvedStyle.height > 1f
                ? _rootLayer.resolvedStyle.height
                : Screen.height;
            return Mathf.Max(240f, h - 80f);
        }

        void ResizePanel()
        {
            if (_panel == null) return;
            _panel.style.height = PanelHeightPx();
        }

        void Commit() => SettingsStore.Save(_edit);

        Slider AddSlider(string label, float lo, float hi, float value,
            System.Action<float> onChange, System.Func<float, string> format)
        {
            var row = Styles.Row();
            row.style.alignItems = Align.Center;
            row.style.marginBottom = 6f;

            var name = Styles.Label(label, 12, Styles.Text);
            name.style.width = 190f;
            row.Add(name);

            var slider = new Slider(lo, hi) { value = value };
            slider.style.flexGrow = 1f;
            row.Add(slider);

            var readout = Styles.Label(format(value), 12, Styles.TextDim);
            readout.style.width = 70f;
            readout.style.unityTextAlign = TextAnchor.MiddleRight;
            slider.RegisterValueChangedCallback(evt =>
            {
                readout.text = format(evt.newValue);
                onChange(evt.newValue);
            });
            row.Add(readout);

            _content.Add(row);
            return slider;
        }

        Toggle AddToggle(string label, bool value, System.Action<bool> onChange)
        {
            var row = Styles.Row();
            row.style.alignItems = Align.Center;
            row.style.marginBottom = 6f;

            var name = Styles.Label(label, 12, Styles.Text);
            name.style.width = 260f;
            row.Add(name);

            var toggle = new Toggle { value = value };
            toggle.RegisterValueChangedCallback(evt => onChange(evt.newValue));
            row.Add(toggle);

            _content.Add(row);
            return toggle;
        }

        /// <summary>
        /// Armor tint cycle (L3 progression unlock). Writes ProfileStore (cosmetic
        /// profile), not SettingsStore — tints belong to the character, not the app.
        /// </summary>
        void AddArmorTintRow()
        {
            var row = Styles.Row();
            row.style.alignItems = Align.Center;
            row.style.marginBottom = 6f;

            var name = Styles.Label("Frame tint", 12, Styles.Text);
            name.style.width = 260f;
            row.Add(name);

            int level = Progression.Level(ProfileStore.Current.xp);
            if (!Progression.IsUnlocked(UnlockId.ArmorTints, level))
            {
                row.Add(Styles.Label("unlocks at level 3", 11, Styles.TextDim));
            }
            else
            {
                int index = Mathf.Clamp(ProfileStore.Current.armorTintIndex, 0,
                    ArmorVisualController.TintCount - 1);
                Button cycle = null;
                cycle = Styles.Button(ArmorVisualController.TintName(index), () =>
                {
                    var profile = ProfileStore.Current;
                    profile.armorTintIndex = (profile.armorTintIndex + 1) %
                                             ArmorVisualController.TintCount;
                    ProfileStore.Save(profile);
                    cycle.text = ArmorVisualController
                        .TintName(profile.armorTintIndex);
                    foreach (var avatar in RegistryOf<PlayerAvatar>.Items)
                        avatar.GetComponent<ArmorVisualController>()?.ReapplyTint();
                });
                row.Add(cycle);
            }
            _content.Add(row);
        }

        // ------------------------------------------------------- live scene appliers

        void ApplyToScene(SettingsData data)
        {
            SoundMixer.Apply(data);
            FindAnyObjectByType<VisualQualityController>()?.Apply(
                (VisualQualityTier)data.visualQuality);

            // The LOCAL player's director, never FindAnyObjectByType: every player
            // rig carries a CameraDirector (bots lose theirs in SanitizeOfflineBot,
            // remote proxies keep a disabled one), so in a session "any" is as likely
            // a proxy's as ours and the FOV slider would drive a camera nobody looks
            // through. Same rule the relay binding below already follows. Re-resolved
            // per apply because the rig is rebuilt on every respawn.
            var localAvatar = LocalPlayerContext.Avatar;
            _cameraDirector = localAvatar != null
                ? localAvatar.GetComponentInChildren<CameraDirector>(true)
                : null;
            if (_cameraDirector != null)
            {
                _cameraDirector.baseFov = data.fov;
                // Speed kick headroom, +8 rather than +15. This derivation is what
                // actually owns CameraDirector.maxFov at runtime — it overwrites the
                // field's default on every settings apply.
                _cameraDirector.maxFov = data.fov + 8f;
            }

            // LocalPlayerContext, not the registry: in a session RegistryOf holds every
            // avatar including remote ones, so Items[0] can be someone else — the local
            // player's sensitivity would silently never update while a remote relay is
            // mutated instead.
            var avatar = LocalPlayerContext.Avatar;
            if (avatar != null && avatar.relay != null)
            {
                avatar.relay.lookSensitivity = data.mouseSensitivity;
                avatar.relay.padLookSensitivity = data.padLookSensitivity;
                avatar.relay.invertY = data.invertY;
                avatar.relay.skiToggle = data.skiToggle;
            }

            var hud = UIRouter.Instance != null ? UIRouter.Instance.Hud : null;
            if (hud != null)
            {
                hud.SetHitMarkersEnabled(data.hitMarkers);
                hud.SetDamageNumbersEnabled(data.damageNumbers);
            }
        }
    }
}
