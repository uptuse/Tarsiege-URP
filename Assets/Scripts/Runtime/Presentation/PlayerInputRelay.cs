using System;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Input-neutral player intent hub. Device reads live in Tarsiege.Presentation and
    /// arrive through IClientInputBackend, keeping Runtime and dedicated servers free of
    /// Unity.InputSystem while preserving this component's serialized GUID and public API.
    /// </summary>
    public class PlayerInputRelay : MonoBehaviour
    {
        public Vector2 Move { get; private set; }
        public Vector2 Look { get; private set; }
        public bool SpaceHeld { get; private set; }
        public bool SkiHeld { get; private set; }
        public bool BoostHeld { get; private set; }
        public bool FireHeld { get; private set; }
        public bool AltHeld { get; private set; }
        public bool ScoreboardHeld { get; private set; }

        public event Action SpaceTapped;
        public event Action FirePressed;
        public event Action FireReleased;
        public event Action AltPressed;
        public event Action AltReleased;
        public event Action<int> WeaponSlotSelected;
        public event Action<int> WeaponCycle;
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
        public float padLookSensitivity = 180f;
        public bool invertY;
        public bool skiToggle;

        IClientInputBackend _backend;
        bool _gameplayEnabled = true;
        float _spaceDownTime;

        void Awake() => _backend = ClientInputBackendRegistry.Create();

        void OnEnable() => _backend?.SetEnabled(true);

        void OnDisable()
        {
            _backend?.SetEnabled(false);
            ClearHeldState();
        }

        void Update()
        {
            if (_backend == null) return;
            ClientInputFrame frame = _backend.Poll(
                lookSensitivity, padLookSensitivity, invertY);

            if ((frame.Pulses & ClientInputPulse.Menu) != 0) MenuToggled?.Invoke();
            if (!_gameplayEnabled)
            {
                ClearHeldState();
                return;
            }

            Move = frame.Move;
            Look = frame.Look;
            SpaceHeld = frame.SpaceHeld;
            BoostHeld = frame.BoostHeld;
            FireHeld = frame.FireHeld;
            AltHeld = frame.AltHeld;
            ScoreboardHeld = frame.ScoreboardHeld;
            if (skiToggle)
            {
                if ((frame.Pulses & ClientInputPulse.SkiPressed) != 0) SkiHeld = !SkiHeld;
            }
            else SkiHeld = frame.SkiHeld;

            if ((frame.Pulses & ClientInputPulse.SpacePressed) != 0)
                _spaceDownTime = Time.unscaledTime;
            if ((frame.Pulses & ClientInputPulse.SpaceReleased) != 0 &&
                Time.unscaledTime - _spaceDownTime < 0.18f)
                SpaceTapped?.Invoke();
            Raise(frame.Pulses, ClientInputPulse.FirePressed, FirePressed);
            Raise(frame.Pulses, ClientInputPulse.FireReleased, FireReleased);
            Raise(frame.Pulses, ClientInputPulse.AltPressed, AltPressed);
            Raise(frame.Pulses, ClientInputPulse.AltReleased, AltReleased);
            Raise(frame.Pulses, ClientInputPulse.Grenade, GrenadeThrown);
            Raise(frame.Pulses, ClientInputPulse.Mine, MineDropped);
            Raise(frame.Pulses, ClientInputPulse.Pack, PackActivated);
            Raise(frame.Pulses, ClientInputPulse.Interact, Interacted);
            Raise(frame.Pulses, ClientInputPulse.Flare, FlarePopped);
            Raise(frame.Pulses, ClientInputPulse.Respawn, RespawnRequested);
            Raise(frame.Pulses, ClientInputPulse.NightVision, NightVisionToggled);
            Raise(frame.Pulses, ClientInputPulse.Map, MapToggled);
            Raise(frame.Pulses, ClientInputPulse.ExitVehicle, ExitVehicleRequested);
            if (frame.WeaponSlot >= 0) WeaponSlotSelected?.Invoke(frame.WeaponSlot);
            if (frame.WeaponCycle != 0) WeaponCycle?.Invoke(frame.WeaponCycle);
            if (frame.CameraZoom != 0) CameraZoomed?.Invoke(frame.CameraZoom);
        }

        static void Raise(ClientInputPulse actual, ClientInputPulse expected, Action action)
        {
            if ((actual & expected) != 0) action?.Invoke();
        }

        void ClearHeldState()
        {
            Move = Vector2.zero;
            Look = Vector2.zero;
            SpaceHeld = false;
            SkiHeld = false;
            BoostHeld = false;
            FireHeld = false;
            AltHeld = false;
            ScoreboardHeld = false;
        }

        public void SetGameplayEnabled(bool enabled)
        {
            _gameplayEnabled = enabled;
            if (!enabled) ClearHeldState();
        }

        public static (string group, string action, string key, string pad)[] BindingCatalog()
            => new[]
        {
            ("MOVEMENT", "Move", "W A S D", "Left stick"),
            ("MOVEMENT", "Look", "Mouse", "Right stick"),
            ("MOVEMENT", "Fly (hold) / Hop (tap)", "Space", "A"),
            ("MOVEMENT", "Drift", "Left Shift (hold)", "LB"),
            ("COMBAT", "Fire", "Left mouse", "RT"),
            ("COMBAT", "Alt-fire / Aim", "Right mouse", "LT"),
            ("COMBAT", "Weapon slots", "1 – 5", ""),
            ("COMBAT", "Cycle weapon", "Scroll wheel", "Y"),
            ("COMBAT", "Grenade", "G", "D-pad up"),
            ("COMBAT", "Mine", "B", "D-pad down"),
            ("EQUIPMENT", "Rig ability", "F", "B"),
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

        void OnDestroy()
        {
            _backend?.Dispose();
            _backend = null;
        }
    }
}
