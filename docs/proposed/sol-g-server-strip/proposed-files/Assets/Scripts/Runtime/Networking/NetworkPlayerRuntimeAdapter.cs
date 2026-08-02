using System;
using Tarsiege.Networking;
using Tarsiege.Simulation;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Runtime composition for NetworkPlayerOwnership. This adapter contains gameplay/input
    /// wiring but no camera, audio, renderer, Cinemachine, URP, or rigging ownership.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(PlayerAvatar))]
    public sealed class NetworkPlayerRuntimeAdapter : MonoBehaviour, INetworkPlayerRuntimeAdapter
    {
        PlayerAvatar _avatar;
        PlayerInputRelay _input;
        PlayerMotor _motor;
        WeaponController _weapons;
        PackController _packs;
        InteractionProbe _interaction;
        bool _registered;

        public bool IsUsable => _avatar != null && _motor != null;
        public string FailureReason => IsUsable
            ? ""
            : "PlayerAvatar and PlayerMotor are required by the network runtime adapter.";

        public event Action<string> AuthoritativeWeaponFired;

        void Awake()
        {
            _avatar = GetComponent<PlayerAvatar>();
            _input = GetComponent<PlayerInputRelay>();
            _motor = GetComponent<PlayerMotor>();
            _weapons = GetComponent<WeaponController>();
            _packs = GetComponent<PackController>();
            _interaction = GetComponent<InteractionProbe>();
        }

        public void PrepareForNetworkSpawn()
        {
            if (_input != null) _input.enabled = false;
            if (_interaction != null) _interaction.enabled = false;
            if (_motor != null) _motor.enabled = false;
            if (_weapons != null) _weapons.enabled = false;
            if (_packs != null) _packs.enabled = false;
        }

        public void ApplyRole(
            bool ownsLocalControl,
            bool simulatesMovement,
            bool simulatesGameplay,
            bool serverProcess)
        {
            if (!IsUsable)
                throw new InvalidOperationException(FailureReason);

            if (_input != null) _input.enabled = ownsLocalControl;
            if (_interaction != null) _interaction.enabled = ownsLocalControl;
            _motor.enableRenderInterpolation = !serverProcess;
            _motor.enabled = simulatesMovement;

            if (_weapons != null)
            {
                _weapons.Fired -= OnWeaponFired;
                if (serverProcess) _weapons.Fired += OnWeaponFired;
                _weapons.enabled = simulatesGameplay;
            }
            if (_packs != null) _packs.enabled = simulatesGameplay;
        }

        public NetworkPlayerCommandSample SampleLocalCommand()
        {
            return new NetworkPlayerCommandSample(
                _input != null ? _input.Move : Vector2.zero,
                _input != null && _input.SpaceHeld,
                _input != null && _input.SkiHeld,
                _input != null && _input.FireHeld,
                _avatar != null ? _avatar.YawDegrees : transform.eulerAngles.y,
                _avatar != null ? _avatar.PitchDegrees : 0f);
        }

        public bool TryPlaceAtSpawn(bool placesSelf)
        {
            if (!placesSelf) return true;
            if (_avatar == null || _motor == null) return false;
            if (!SpawnPoints.TryPick(_avatar.team, out Vector3 position, out Quaternion rotation))
                return true;

            transform.SetPositionAndRotation(position, rotation);
            _motor.Teleport(position, Vector3.zero, discardCurrentFrameDelta: true);
            return true;
        }

        public void NotifyLocalPlayerSpawned()
        {
            if (_avatar == null) throw new InvalidOperationException(FailureReason);
            LocalPlayerContext.Set(_avatar);
            GameEvents.RaisePlayerSpawned(gameObject);
        }

        public void NotifyLocalPlayerDespawned() => LocalPlayerContext.Clear(_avatar);

        public bool TryRegisterSimulation(EntityId entity, out string reason)
        {
            SimulationHostBootstrap host = SimulationHostBootstrap.Instance;
            if (host == null || !host.IsSessionBound)
            {
                reason = "No bound canonical simulation host.";
                return false;
            }

            if (!host.RegisterAvatar(entity, _avatar))
            {
                reason = "The network avatar could not be registered with the serial host.";
                return false;
            }

            _registered = true;
            reason = "";
            return true;
        }

        public void UnregisterSimulation()
        {
            if (!_registered) return;
            SimulationHostBootstrap host = SimulationHostBootstrap.Instance;
            if (host != null && host.IsSessionBound && _avatar != null)
                host.UnregisterAvatar(_avatar);
            _registered = false;
        }

        public SimCommandEnqueueResult EnqueueCommand(in SimPlayerCommand command)
        {
            SimulationHostBootstrap host = SimulationHostBootstrap.Instance;
            if (host == null || !host.IsSessionBound)
                throw new InvalidOperationException("The canonical simulation host is unavailable.");
            return host.EnqueueCommand(command);
        }

        public void ClearExternalInput()
        {
            if (_avatar != null) _avatar.ClearExternalInput();
        }

        void OnWeaponFired(WeaponDefinition definition) =>
            AuthoritativeWeaponFired?.Invoke(definition != null ? definition.name : "");

        void OnDestroy()
        {
            if (_weapons != null) _weapons.Fired -= OnWeaponFired;
        }
    }
}
