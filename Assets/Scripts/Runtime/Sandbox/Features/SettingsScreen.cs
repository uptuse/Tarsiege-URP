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
    public class SettingsScreen : MonoBehaviour
    {
        public static SettingsScreen Instance { get; private set; }

        public bool IsOpen { get; private set; }

        UIDocument _doc;
        VisualElement _rootLayer;
        VisualElement _panel;
        SettingsData _edit;
        CameraDirector _cameraDirector;

        PlayerInputRelay _boundRelay;
        bool _blockedLastFrame;

        void Awake()
        {
            Instance = this;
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
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        void Update()
        {
            var avatar = RegistryOf<PlayerAvatar>.Items.Count > 0
                ? RegistryOf<PlayerAvatar>.Items[0] : null;
            BindRelay(avatar != null ? avatar.relay : null);
            _blockedLastFrame =
                (UIRouter.Instance != null && UIRouter.Instance.AnyModalOpen) ||
                (CommandMapScreen.Instance != null && CommandMapScreen.Instance.IsOpen) ||
                PhotoMode.Active;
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
            SetInputCaptured(false);
        }

        void SetInputCaptured(bool captured)
        {
            UnityEngine.Cursor.lockState = captured ? CursorLockMode.None : CursorLockMode.Locked;
            UnityEngine.Cursor.visible = captured;
            var avatar = RegistryOf<PlayerAvatar>.Items.Count > 0
                ? RegistryOf<PlayerAvatar>.Items[0] : null;
            if (avatar != null && avatar.relay != null)
                avatar.relay.SetGameplayEnabled(!captured);
        }

        // ------------------------------------------------------------------ UI build

        void BuildUi()
        {
            var root = _doc != null ? _doc.rootVisualElement : null;
            if (root == null) return;

            _rootLayer = Styles.FullScreen();
            _rootLayer.pickingMode = PickingMode.Position;
            _rootLayer.style.backgroundColor = new Color(0f, 0f, 0f, 0.45f);
            _rootLayer.style.justifyContent = Justify.Center;
            _rootLayer.style.alignItems = Align.Center;
            root.Add(_rootLayer);

            _panel = Styles.Column();
            Styles.Panel(_panel);
            _panel.style.width = 460f;
            _rootLayer.Add(_panel);

            _panel.Add(Styles.Header("SETTINGS"));

            AddSlider("Field of view", 60f, 100f, _edit.fov,
                v => { _edit.fov = Mathf.Round(v); Commit(); }, v => v.ToString("0"));
            AddSlider("Mouse sensitivity", 0.02f, 0.40f, _edit.mouseSensitivity,
                v => { _edit.mouseSensitivity = v; Commit(); }, v => v.ToString("0.00"));
            AddSlider("Master volume", 0f, 1f, _edit.masterVolume,
                v => { _edit.masterVolume = v; Commit(); }, v => Mathf.RoundToInt(v * 100f) + "%");
            AddSlider("SFX volume", 0f, 1f, _edit.sfxVolume,
                v => { _edit.sfxVolume = v; Commit(); }, v => Mathf.RoundToInt(v * 100f) + "%");
            AddSlider("Music volume", 0f, 1f, _edit.musicVolume,
                v => { _edit.musicVolume = v; Commit(); }, v => Mathf.RoundToInt(v * 100f) + "%");
            AddSlider("Time-of-day speed", 0f, 8f, _edit.todSpeed,
                v => { _edit.todSpeed = v; Commit(); },
                v => v < 0.05f ? "frozen" : v.ToString("0.0") + " deg/min");
            AddSlider("Visual quality", 0f, 2f, _edit.visualQuality,
                v => { _edit.visualQuality = Mathf.RoundToInt(v); Commit(); },
                v => ((VisualQualityTier)Mathf.RoundToInt(v)).ToString());

            AddToggle("Third-person camera by default", _edit.thirdPersonDefault,
                v => { _edit.thirdPersonDefault = v; Commit(); });
            AddToggle("Hit markers", _edit.hitMarkers,
                v => { _edit.hitMarkers = v; Commit(); });
            AddToggle("Damage numbers", _edit.damageNumbers,
                v => { _edit.damageNumbers = v; Commit(); });
            AddArmorTintRow();

            var row = Styles.Row();
            row.style.justifyContent = Justify.FlexEnd;
            row.style.marginTop = 10f;
            row.Add(Styles.Button("CLOSE", Close));
            _panel.Add(row);
        }

        void Commit() => SettingsStore.Save(_edit);

        void AddSlider(string label, float lo, float hi, float value,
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

            _panel.Add(row);
        }

        void AddToggle(string label, bool value, System.Action<bool> onChange)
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

            _panel.Add(row);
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

            var name = Styles.Label("Armor tint", 12, Styles.Text);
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
                    ArmorVisualController.TintPalette.Length - 1);
                Button cycle = null;
                cycle = Styles.Button(ArmorVisualController.TintPalette[index].name, () =>
                {
                    var profile = ProfileStore.Current;
                    profile.armorTintIndex = (profile.armorTintIndex + 1) %
                                             ArmorVisualController.TintPalette.Length;
                    ProfileStore.Save(profile);
                    cycle.text = ArmorVisualController
                        .TintPalette[profile.armorTintIndex].name;
                    foreach (var avatar in RegistryOf<PlayerAvatar>.Items)
                        avatar.GetComponent<ArmorVisualController>()?.ReapplyTint();
                });
                row.Add(cycle);
            }
            _panel.Add(row);
        }

        // ------------------------------------------------------- live scene appliers

        void ApplyToScene(SettingsData data)
        {
            SoundMixer.Apply(data);
            FindFirstObjectByType<VisualQualityController>()?.Apply(
                (VisualQualityTier)data.visualQuality);

            if (_cameraDirector == null)
                _cameraDirector = FindFirstObjectByType<CameraDirector>();
            if (_cameraDirector != null)
            {
                _cameraDirector.baseFov = data.fov;
                _cameraDirector.maxFov = data.fov + 15f;
            }

            var avatar = RegistryOf<PlayerAvatar>.Items.Count > 0
                ? RegistryOf<PlayerAvatar>.Items[0] : null;
            if (avatar != null && avatar.relay != null)
                avatar.relay.lookSensitivity = data.mouseSensitivity;

            var hud = UIRouter.Instance != null ? UIRouter.Instance.Hud : null;
            if (hud != null)
            {
                hud.SetHitMarkersEnabled(data.hitMarkers);
                hud.SetDamageNumbersEnabled(data.damageNumbers);
            }
        }
    }
}
