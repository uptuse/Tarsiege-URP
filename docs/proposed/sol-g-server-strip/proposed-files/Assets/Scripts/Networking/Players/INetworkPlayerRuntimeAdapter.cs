using System;
using Tarsiege.Simulation;
using UnityEngine;

namespace Tarsiege.Networking
{
    /// <summary>
    /// One sampled client intent. It contains no device object, displacement, velocity,
    /// damage, or hit result.
    /// </summary>
    public readonly struct NetworkPlayerCommandSample
    {
        public NetworkPlayerCommandSample(
            Vector2 move, bool space, bool ski, bool fire, float yaw, float pitch)
        {
            Move = Vector2.ClampMagnitude(move, 1f);
            Space = space;
            Ski = ski;
            Fire = fire;
            Yaw = Mathf.Repeat(yaw, 360f);
            Pitch = Mathf.Clamp(pitch, -89f, 89f);
        }

        public Vector2 Move { get; }
        public bool Space { get; }
        public bool Ski { get; }
        public bool Fire { get; }
        public float Yaw { get; }
        public float Pitch { get; }
    }

    /// <summary>
    /// Dependency-inversion seam implemented by Tarsiege.Runtime. Networking owns the
    /// contract and never names PlayerAvatar, PlayerMotor, PlayerInputRelay, weapons,
    /// cameras, renderers, audio, or the Runtime simulation bootstrap.
    /// </summary>
    public interface INetworkPlayerRuntimeAdapter
    {
        bool IsUsable { get; }
        string FailureReason { get; }

        event Action<string> AuthoritativeWeaponFired;

        void PrepareForNetworkSpawn();

        void ApplyRole(
            bool ownsLocalControl,
            bool simulatesMovement,
            bool simulatesGameplay,
            bool serverProcess);

        NetworkPlayerCommandSample SampleLocalCommand();

        bool TryPlaceAtSpawn(bool placesSelf);

        void NotifyLocalPlayerSpawned();
        void NotifyLocalPlayerDespawned();

        bool TryRegisterSimulation(EntityId entity, out string reason);
        void UnregisterSimulation();

        SimCommandEnqueueResult EnqueueCommand(in SimPlayerCommand command);
        void ClearExternalInput();
    }

    internal static class NetworkPlayerRuntimeAdapterResolver
    {
        public static INetworkPlayerRuntimeAdapter Resolve(GameObject owner)
        {
            if (owner == null) return null;
            MonoBehaviour[] candidates = owner.GetComponents<MonoBehaviour>();
            for (int i = 0; i < candidates.Length; i++)
                if (candidates[i] is INetworkPlayerRuntimeAdapter adapter)
                    return adapter;
            return null;
        }
    }
}
