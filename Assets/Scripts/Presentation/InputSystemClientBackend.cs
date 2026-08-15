using UnityEngine;
using UnityEngine.InputSystem;

namespace Tarsiege
{
    sealed class InputSystemClientBackend : IClientInputBackend
    {
        readonly InputActionMap _map;

        public InputSystemClientBackend()
        {
            _map = new InputActionMap("Gameplay");
            var move = _map.AddAction("Move", InputActionType.Value);
            move.AddCompositeBinding("2DVector")
                .With("Up", "<Keyboard>/w").With("Down", "<Keyboard>/s")
                .With("Left", "<Keyboard>/a").With("Right", "<Keyboard>/d");
            move.AddBinding("<Gamepad>/leftStick");
            _map.AddAction("Look", InputActionType.Value, "<Mouse>/delta");
            _map.AddAction("PadLook", InputActionType.Value, "<Gamepad>/rightStick",
                processors: "stickDeadzone(min=0.15)");
            Button("Space", "<Keyboard>/space", "<Gamepad>/buttonSouth");
            Button("Ski", "<Keyboard>/leftShift", "<Gamepad>/leftShoulder");
            Button("Scoreboard", "<Keyboard>/tab", "<Gamepad>/select");
            Button("Fire", "<Mouse>/leftButton", "<Gamepad>/rightTrigger");
            Button("Alt", "<Mouse>/rightButton", "<Gamepad>/leftTrigger");
            Button("PadCycle", "<Gamepad>/buttonNorth");
            for (int i = 0; i < 5; i++) Button($"Slot{i + 1}", $"<Keyboard>/{i + 1}");
            Button("ZoomModifier", "<Keyboard>/leftAlt", "<Keyboard>/leftCtrl");
            _map.AddAction("Cycle", InputActionType.Value, "<Mouse>/scroll/y");
            Button("Grenade", "<Keyboard>/g", "<Gamepad>/dpad/up");
            Button("Mine", "<Keyboard>/b", "<Gamepad>/dpad/down");
            Button("Pack", "<Keyboard>/f", "<Gamepad>/buttonEast");
            Button("Interact", "<Keyboard>/e", "<Gamepad>/buttonWest");
            Button("Flare", "<Keyboard>/h", "<Gamepad>/dpad/left");
            Button("NightVision", "<Keyboard>/n");
            var respawn = _map.AddAction("Respawn", InputActionType.Button);
            respawn.AddCompositeBinding("ButtonWithOneModifier")
                .With("Modifier", "<Keyboard>/ctrl").With("Button", "<Keyboard>/k");
            Button("Menu", "<Keyboard>/escape", "<Gamepad>/start");
            Button("Map", "<Keyboard>/m");
            Button("ExitVehicle", "<Keyboard>/x", "<Gamepad>/dpad/right");
        }

        void Button(string name, string path, string second = null)
        {
            var action = _map.AddAction(name, InputActionType.Button, path);
            if (second != null) action.AddBinding(second);
        }

        public void SetEnabled(bool enabled)
        {
            if (enabled) _map.Enable(); else _map.Disable();
        }

        public ClientInputFrame Poll(float mouseSensitivity, float padSensitivity, bool invertY)
        {
            Vector2 look = _map["Look"].ReadValue<Vector2>() * mouseSensitivity;
            Vector2 pad = _map["PadLook"].ReadValue<Vector2>();
            if (pad.sqrMagnitude > 0.0001f)
                look += pad * (padSensitivity * Time.unscaledDeltaTime);
            if (invertY) look.y = -look.y;
            var frame = new ClientInputFrame
            {
                Move = _map["Move"].ReadValue<Vector2>(),
                Look = look,
                SpaceHeld = _map["Space"].IsPressed(),
                SkiHeld = _map["Ski"].IsPressed(),
                BoostHeld = _map["Ski"].IsPressed(),
                FireHeld = _map["Fire"].IsPressed(),
                AltHeld = _map["Alt"].IsPressed(),
                ScoreboardHeld = _map["Scoreboard"].IsPressed(),
                WeaponSlot = -1,
            };
            Pulse(ref frame, "Space", ClientInputPulse.SpacePressed, ClientInputPulse.SpaceReleased);
            if (_map["Ski"].WasPressedThisFrame()) frame.Pulses |= ClientInputPulse.SkiPressed;
            Pulse(ref frame, "Fire", ClientInputPulse.FirePressed, ClientInputPulse.FireReleased);
            Pulse(ref frame, "Alt", ClientInputPulse.AltPressed, ClientInputPulse.AltReleased);
            OneShot(ref frame, "Grenade", ClientInputPulse.Grenade);
            OneShot(ref frame, "Mine", ClientInputPulse.Mine);
            OneShot(ref frame, "Pack", ClientInputPulse.Pack);
            OneShot(ref frame, "Interact", ClientInputPulse.Interact);
            OneShot(ref frame, "Flare", ClientInputPulse.Flare);
            OneShot(ref frame, "Respawn", ClientInputPulse.Respawn);
            OneShot(ref frame, "NightVision", ClientInputPulse.NightVision);
            OneShot(ref frame, "Menu", ClientInputPulse.Menu);
            OneShot(ref frame, "Map", ClientInputPulse.Map);
            OneShot(ref frame, "ExitVehicle", ClientInputPulse.ExitVehicle);
            for (int i = 0; i < 5; i++)
                if (_map[$"Slot{i + 1}"].WasPressedThisFrame()) frame.WeaponSlot = i;
            if (_map["PadCycle"].WasPressedThisFrame()) frame.WeaponCycle = 1;
            float scroll = _map["Cycle"].ReadValue<float>();
            if (Mathf.Abs(scroll) > 0.01f)
            {
                bool zoom = _map["ZoomModifier"].IsPressed() || frame.AltHeld;
                if (zoom) frame.CameraZoom = scroll > 0 ? 1 : -1;
                else frame.WeaponCycle = scroll > 0 ? -1 : 1;
            }
            return frame;
        }

        void Pulse(ref ClientInputFrame frame, string action,
                   ClientInputPulse pressed, ClientInputPulse released)
        {
            if (_map[action].WasPressedThisFrame()) frame.Pulses |= pressed;
            if (_map[action].WasReleasedThisFrame()) frame.Pulses |= released;
        }

        void OneShot(ref ClientInputFrame frame, string action, ClientInputPulse pulse)
        {
            if (_map[action].WasPressedThisFrame()) frame.Pulses |= pulse;
        }

        public void Dispose() => _map.Dispose();
    }

    static class InputSystemClientBackendInstaller
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Install() => ClientInputBackendRegistry.Bind(
            () => new InputSystemClientBackend(), WasPressed);

        static bool WasPressed(ClientShortcut shortcut)
        {
            Keyboard keyboard = Keyboard.current;
            Mouse mouse = Mouse.current;
            switch (shortcut)
            {
                case ClientShortcut.Escape:
                    return keyboard != null && keyboard.escapeKey.wasPressedThisFrame;
                case ClientShortcut.Diagnostics:
                    return keyboard != null && keyboard.f7Key.wasPressedThisFrame;
                case ClientShortcut.DroneToggle:
                    return keyboard != null && keyboard.tKey.wasPressedThisFrame;
                case ClientShortcut.DroneCycle:
                    return keyboard != null && keyboard.yKey.wasPressedThisFrame;
                case ClientShortcut.Ping:
                    return (keyboard != null && keyboard.qKey.wasPressedThisFrame) ||
                           (mouse != null && mouse.middleButton.wasPressedThisFrame);
                default:
                    return false;
            }
        }
    }
}
