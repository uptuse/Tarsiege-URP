using System;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Tarsiege
{
    /// <summary>
    /// Owns all input actions (defined in code — no asset dependency) and exposes
    /// per-frame intents. Movement verbs are split across two keys:
    /// LeftShift held = ski (SkiHeld), Space held = jet/flight (SpaceHeld),
    /// Space tapped = hop (SpaceTapped).
    /// </summary>
    public class PlayerInputRelay : MonoBehaviour
    {
        public Vector2 Move { get; private set; }
        public Vector2 Look { get; private set; }
        /// <summary>Space: jet/flight while held (tap = hop via SpaceTapped).</summary>
        public bool SpaceHeld { get; private set; }
        /// <summary>LeftShift: ski while held.</summary>
        public bool SkiHeld { get; private set; }
        public bool FireHeld { get; private set; }
        public bool AltHeld { get; private set; }
        /// <summary>Tab: match scoreboard while held (HUD peek, never a menu).</summary>
        public bool ScoreboardHeld { get; private set; }

        public event Action SpaceTapped;
        public event Action FirePressed;
        public event Action FireReleased;
        public event Action AltPressed;
        public event Action AltReleased;
        public event Action<int> WeaponSlotSelected; // 0-based
        public event Action<int> WeaponCycle;        // +1 / -1
        /// <summary>
        /// Left Alt (or Left Ctrl) + scroll: +1 = zoom in, -1 = zoom out. The modifier keeps
        /// the wheel free for weapon cycling — while it is held the notch is consumed
        /// here and WeaponCycle is NOT raised, so the two can never both fire.
        /// </summary>
        public event Action<int> CameraZoomed;
        public event Action GrenadeThrown;
        public event Action MineDropped;
        public event Action PackActivated;
        public event Action Interacted;
        public event Action FlarePopped;
        public event Action RespawnRequested;
        public event Action NightVisionToggled;
        public event Action MenuToggled;
        public event Action MapToggled;
        public event Action ExitVehicleRequested;

        public float lookSensitivity = 0.12f;
        /// <summary>Degrees/sec of look at full right-stick deflection (gamepad only).</summary>
        public float padLookSensitivity = 180f;
        public bool invertY;
        /// <summary>False = classic hold-to-ski; true = tap toggles (accessibility).</summary>
        public bool skiToggle;

        InputActionMap _gameplay;
        bool _gameplayEnabled = true;
        bool _zoomModifierHeld;
        float _spaceDownTime;

        void Awake()
        {
            _gameplay = new InputActionMap("Gameplay");

            var move = _gameplay.AddAction("Move", InputActionType.Value);
            move.AddCompositeBinding("2DVector")
                .With("Up", "<Keyboard>/w").With("Down", "<Keyboard>/s")
                .With("Left", "<Keyboard>/a").With("Right", "<Keyboard>/d");
            move.AddBinding("<Gamepad>/leftStick");

            var look = _gameplay.AddAction("Look", InputActionType.Value, "<Mouse>/delta");

            // Separate from Look on purpose: the stick is rate-based (deg/sec, scaled
            // by dt in Update) while the mouse is displacement-based (counts).
            _gameplay.AddAction("PadLook", InputActionType.Value,
                "<Gamepad>/rightStick", processors: "stickDeadzone(min=0.15)");

            var space = _gameplay.AddAction("Space", InputActionType.Button, "<Keyboard>/space");
            space.AddBinding("<Gamepad>/buttonSouth");
            space.started += _ => { SpaceHeld = true; _spaceDownTime = Time.unscaledTime; };
            space.canceled += _ =>
            {
                SpaceHeld = false;
                if (Time.unscaledTime - _spaceDownTime < 0.18f) SpaceTapped?.Invoke();
            };

            var ski = _gameplay.AddAction("Ski", InputActionType.Button, "<Keyboard>/leftShift");
            ski.AddBinding("<Gamepad>/leftShoulder");
            ski.started += _ => SkiHeld = skiToggle ? !SkiHeld : true;
            ski.canceled += _ => { if (!skiToggle) SkiHeld = false; };

            var scoreboard = _gameplay.AddAction("Scoreboard", InputActionType.Button,
                "<Keyboard>/tab");
            scoreboard.AddBinding("<Gamepad>/select");
            scoreboard.started += _ => ScoreboardHeld = true;
            scoreboard.canceled += _ => ScoreboardHeld = false;

            var fire = _gameplay.AddAction("Fire", InputActionType.Button, "<Mouse>/leftButton");
            fire.AddBinding("<Gamepad>/rightTrigger");
            fire.started += _ => { if (!_gameplayEnabled) return; FireHeld = true; FirePressed?.Invoke(); };
            fire.canceled += _ => { FireHeld = false; FireReleased?.Invoke(); };

            var alt = _gameplay.AddAction("Alt", InputActionType.Button, "<Mouse>/rightButton");
            alt.AddBinding("<Gamepad>/leftTrigger");
            alt.started += _ => { if (!_gameplayEnabled) return; AltHeld = true; AltPressed?.Invoke(); };
            alt.canceled += _ => { AltHeld = false; AltReleased?.Invoke(); };

            var padCycle = _gameplay.AddAction("PadCycle", InputActionType.Button,
                "<Gamepad>/buttonNorth");
            padCycle.performed += _ => WeaponCycle?.Invoke(1);

            for (int i = 0; i < 5; i++)
            {
                int slot = i;
                var a = _gameplay.AddAction($"Slot{i + 1}", InputActionType.Button,
                    $"<Keyboard>/{i + 1}");
                a.performed += _ => WeaponSlotSelected?.Invoke(slot);
            }

            // Two modifiers on purpose: macOS can be configured to swallow
            // Ctrl+scroll (accessibility screen zoom), so Alt is the safe twin.
            var zoomMod = _gameplay.AddAction("ZoomModifier", InputActionType.Button,
                "<Keyboard>/leftAlt");
            zoomMod.AddBinding("<Keyboard>/leftCtrl");
            zoomMod.started += _ => _zoomModifierHeld = true;
            zoomMod.canceled += _ => _zoomModifierHeld = false;

            var scroll = _gameplay.AddAction("Cycle", InputActionType.Value, "<Mouse>/scroll/y");
            scroll.performed += ctx =>
            {
                float v = ctx.ReadValue<float>();
                if (Mathf.Abs(v) <= 0.01f) return;
                // One wheel, two consumers, one owner: the modifier decides.
                if (_zoomModifierHeld) CameraZoomed?.Invoke(v > 0 ? 1 : -1);
                else WeaponCycle?.Invoke(v > 0 ? -1 : 1);
            };

            Bind("Grenade", "<Keyboard>/g", () => GrenadeThrown?.Invoke(), "<Gamepad>/dpad/up");
            Bind("Mine", "<Keyboard>/b", () => MineDropped?.Invoke(), "<Gamepad>/dpad/down");
            Bind("Pack", "<Keyboard>/f", () => PackActivated?.Invoke(), "<Gamepad>/buttonEast");
            Bind("Interact", "<Keyboard>/e", () => Interacted?.Invoke(), "<Gamepad>/buttonWest");
            Bind("Flare", "<Keyboard>/h", () => FlarePopped?.Invoke(), "<Gamepad>/dpad/left");
            Bind("NightVision", "<Keyboard>/n", () => NightVisionToggled?.Invoke());
            var respawn = _gameplay.AddAction("Respawn", InputActionType.Button);
            respawn.AddCompositeBinding("ButtonWithOneModifier")
                .With("Modifier", "<Keyboard>/ctrl")
                .With("Button", "<Keyboard>/k");
            respawn.performed += _ => RespawnRequested?.Invoke();
            Bind("Menu", "<Keyboard>/escape", () => MenuToggled?.Invoke(), "<Gamepad>/start");
            Bind("Map", "<Keyboard>/m", () => MapToggled?.Invoke());
            Bind("ExitVehicle", "<Keyboard>/x", () => ExitVehicleRequested?.Invoke(),
                "<Gamepad>/dpad/right");

        }

        /// <summary>
        /// The player-facing control manual, grouped for the controls screen. Built
        /// fresh per call (never cached in a static) so the static-reset audit stays
        /// clean. Keep in lockstep with the bindings above — this IS the documentation.
        /// </summary>
        public static (string group, string action, string key, string pad)[] BindingCatalog()
            => new[]
        {
            ("MOVEMENT", "Move", "W A S D", "Left stick"),
            ("MOVEMENT", "Look", "Mouse", "Right stick"),
            ("MOVEMENT", "Jet (hold) / Hop (tap)", "Space", "A"),
            ("MOVEMENT", "Ski", "Left Shift (hold)", "LB"),
            ("COMBAT", "Fire", "Left mouse", "RT"),
            ("COMBAT", "Alt-fire / Aim", "Right mouse", "LT"),
            ("COMBAT", "Weapon slots", "1 – 5", ""),
            ("COMBAT", "Cycle weapon", "Scroll wheel", "Y"),
            ("COMBAT", "Grenade", "G", "D-pad up"),
            ("COMBAT", "Mine", "B", "D-pad down"),
            ("EQUIPMENT", "Pack ability", "F", "B"),
            ("EQUIPMENT", "Flare", "H", "D-pad left"),
            ("EQUIPMENT", "Interact / Stations", "E", "X"),
            ("EQUIPMENT", "Exit vehicle", "X", "D-pad right"),
            ("EQUIPMENT", "Night vision", "N", ""),
            ("INTERFACE", "Scoreboard", "Tab (hold)", "Select"),
            ("INTERFACE", "Command map", "M", ""),
            ("INTERFACE", "Camera zoom", "Alt + Scroll", ""),
            ("INTERFACE", "1st / 3rd person", "V", ""),
            ("INTERFACE", "Photo mode", "P", ""),
            ("INTERFACE", "Respawn", "Ctrl + K", ""),
            ("INTERFACE", "Menu / Pause", "Esc", "Start"),
        };

        void OnEnable() => _gameplay?.Enable();

        void OnDisable()
        {
            _gameplay?.Disable();
            Move = Vector2.zero;
            Look = Vector2.zero;
            SpaceHeld = false;
            SkiHeld = false;
            FireHeld = false;
            AltHeld = false;
            ScoreboardHeld = false;
            _zoomModifierHeld = false;
        }

        void Bind(string name, string path, Action callback, string padPath = null)
        {
            var a = _gameplay.AddAction(name, InputActionType.Button, path);
            if (padPath != null) a.AddBinding(padPath);
            a.performed += _ => callback();
        }

        void Update()
        {
            if (!_gameplayEnabled)
            {
                Move = Vector2.zero;
                Look = Vector2.zero;
                return;
            }
            Move = _gameplay["Move"].ReadValue<Vector2>();
            Vector2 look = _gameplay["Look"].ReadValue<Vector2>() * lookSensitivity;
            // Right stick is rate-based (deg/sec), mouse is displacement-based (counts),
            // so the pad contribution scales by dt and its own sensitivity.
            Vector2 pad = _gameplay["PadLook"].ReadValue<Vector2>();
            if (pad.sqrMagnitude > 0.0001f)
                look += pad * (padLookSensitivity * Time.unscaledDeltaTime);
            if (invertY) look.y = -look.y;
            Look = look;
        }

        /// <summary>UIRouter disables gameplay input while menus are open (Menu action stays live).</summary>
        public void SetGameplayEnabled(bool enabled)
        {
            _gameplayEnabled = enabled;
            SpaceHeld = enabled && SpaceHeld;
            SkiHeld = enabled && SkiHeld;
            _zoomModifierHeld = enabled && _zoomModifierHeld;
            FireHeld = false;
            AltHeld = false;
        }

        void OnDestroy() => _gameplay?.Dispose();
    }
}
