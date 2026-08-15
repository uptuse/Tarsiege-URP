using System;
using UnityEngine;

namespace Tarsiege
{
    [Flags]
    public enum ClientInputPulse : uint
    {
        None = 0,
        SpacePressed = 1 << 0,
        SpaceReleased = 1 << 1,
        SkiPressed = 1 << 2,
        FirePressed = 1 << 3,
        FireReleased = 1 << 4,
        AltPressed = 1 << 5,
        AltReleased = 1 << 6,
        Grenade = 1 << 7,
        Mine = 1 << 8,
        Pack = 1 << 9,
        Interact = 1 << 10,
        Flare = 1 << 11,
        Respawn = 1 << 12,
        NightVision = 1 << 13,
        Menu = 1 << 14,
        Map = 1 << 15,
        ExitVehicle = 1 << 16,
    }

    public struct ClientInputFrame
    {
        public Vector2 Move;
        public Vector2 Look;
        public bool SpaceHeld;
        public bool SkiHeld;
        public bool BoostHeld;
        public bool FireHeld;
        public bool AltHeld;
        public bool ScoreboardHeld;
        public ClientInputPulse Pulses;
        public int WeaponSlot;
        public int WeaponCycle;
        public int CameraZoom;
    }

    public interface IClientInputBackend : IDisposable
    {
        ClientInputFrame Poll(float mouseSensitivity, float padSensitivity, bool invertY);
        void SetEnabled(bool enabled);
    }

    public enum ClientShortcut
    {
        Escape,
        Diagnostics,
        DroneToggle,
        DroneCycle,
        Ping,
    }

    public static class ClientInputBackendRegistry
    {
        static Func<IClientInputBackend> s_Factory;
        static Func<ClientShortcut, bool> s_Shortcut;

        public static void Bind(
            Func<IClientInputBackend> factory,
            Func<ClientShortcut, bool> shortcut)
        {
            s_Factory = factory ?? throw new ArgumentNullException(nameof(factory));
            s_Shortcut = shortcut ?? throw new ArgumentNullException(nameof(shortcut));
        }

        public static IClientInputBackend Create() => s_Factory?.Invoke();

        public static bool WasPressed(ClientShortcut shortcut) =>
            s_Shortcut != null && s_Shortcut(shortcut);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            s_Factory = null;
            s_Shortcut = null;
        }
    }
}
