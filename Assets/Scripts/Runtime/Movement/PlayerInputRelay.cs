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
        public event Action MenuToggled;
        public event Action MapToggled;
        public event Action ExitVehicleRequested;

        public float lookSensitivity = 0.12f;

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

            var look = _gameplay.AddAction("Look", InputActionType.Value, "<Mouse>/delta");

            var space = _gameplay.AddAction("Space", InputActionType.Button, "<Keyboard>/space");
            space.started += _ => { SpaceHeld = true; _spaceDownTime = Time.unscaledTime; };
            space.canceled += _ =>
            {
                SpaceHeld = false;
                if (Time.unscaledTime - _spaceDownTime < 0.18f) SpaceTapped?.Invoke();
            };

            var ski = _gameplay.AddAction("Ski", InputActionType.Button, "<Keyboard>/leftShift");
            ski.started += _ => SkiHeld = true;
            ski.canceled += _ => SkiHeld = false;

            var fire = _gameplay.AddAction("Fire", InputActionType.Button, "<Mouse>/leftButton");
            fire.started += _ => { FireHeld = true; FirePressed?.Invoke(); };
            fire.canceled += _ => { FireHeld = false; FireReleased?.Invoke(); };

            var alt = _gameplay.AddAction("Alt", InputActionType.Button, "<Mouse>/rightButton");
            alt.started += _ => { AltHeld = true; AltPressed?.Invoke(); };
            alt.canceled += _ => { AltHeld = false; AltReleased?.Invoke(); };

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

            Bind("Grenade", "<Keyboard>/g", () => GrenadeThrown?.Invoke());
            Bind("Mine", "<Keyboard>/b", () => MineDropped?.Invoke());
            Bind("Pack", "<Keyboard>/f", () => PackActivated?.Invoke());
            Bind("Interact", "<Keyboard>/e", () => Interacted?.Invoke());
            Bind("Flare", "<Keyboard>/h", () => FlarePopped?.Invoke());
            Bind("Respawn", "<Keyboard>/k", () => RespawnRequested?.Invoke());
            Bind("Menu", "<Keyboard>/escape", () => MenuToggled?.Invoke());
            Bind("Map", "<Keyboard>/m", () => MapToggled?.Invoke());
            Bind("ExitVehicle", "<Keyboard>/x", () => ExitVehicleRequested?.Invoke());

        }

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
            _zoomModifierHeld = false;
        }

        void Bind(string name, string path, Action callback)
        {
            var a = _gameplay.AddAction(name, InputActionType.Button, path);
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
            Look = _gameplay["Look"].ReadValue<Vector2>() * lookSensitivity;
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
