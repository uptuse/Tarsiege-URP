using Unity.Netcode;
using UnityEngine;

namespace Tarsiege.Networking
{
    /// <summary>
    /// Enforces the owner/server/remote component boundary on the existing player
    /// prefab. This is presentation and input gating only; movement snapshots and
    /// prediction are implemented separately.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(NetworkObject))]
    [RequireComponent(typeof(PlayerAvatar))]
    public sealed class NetworkPlayerOwnership : NetworkBehaviour
    {
        PlayerAvatar _avatar;
        PlayerInputRelay _input;
        PlayerMotor _motor;
        WeaponController _weapons;
        PackController _packs;
        InteractionProbe _interaction;
        CameraModeController _cameraMode;
        CameraDirector _cameraDirector;

        void Awake()
        {
            _avatar = GetComponent<PlayerAvatar>();
            _input = GetComponent<PlayerInputRelay>();
            _motor = GetComponent<PlayerMotor>();
            _weapons = GetComponent<WeaponController>();
            _packs = GetComponent<PackController>();
            _interaction = GetComponent<InteractionProbe>();
            _cameraMode = GetComponent<CameraModeController>();
            _cameraDirector = GetComponentInChildren<CameraDirector>(true);

            // The same prefab remains valid for the offline sandbox. Only pre-gate it
            // when a live NetworkManager is about to spawn it; otherwise the normal
            // single-player components stay untouched.
            NetworkManager manager = NetworkManager.Singleton;
            if (manager != null && manager.IsListening)
            {
                if (_input != null) _input.enabled = false;
                SetOwnerPresentation(false);
            }
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();

            bool ownsPresentation = IsOwner && IsClient;
            bool simulatesGameplay = IsServer || ownsPresentation;

            if (_input != null) _input.enabled = ownsPresentation;
            if (_interaction != null) _interaction.enabled = ownsPresentation;
            if (_cameraMode != null) _cameraMode.enabled = ownsPresentation;
            if (_cameraDirector != null) _cameraDirector.enabled = ownsPresentation;

            // The server retains simulation components. A pure observing client does
            // not advance another player's motor, weapons, or pack state locally.
            if (_motor != null) _motor.enabled = simulatesGameplay;
            if (_weapons != null) _weapons.enabled = simulatesGameplay;
            if (_packs != null) _packs.enabled = simulatesGameplay;

            SetOwnerPresentation(ownsPresentation);

            if (ownsPresentation)
                LocalPlayerContext.Set(_avatar);
        }

        public override void OnNetworkDespawn()
        {
            LocalPlayerContext.Clear(_avatar);
            SetOwnerPresentation(false);
            base.OnNetworkDespawn();
        }

        void SetOwnerPresentation(bool enabled)
        {
            foreach (Camera playerCamera in GetComponentsInChildren<Camera>(true))
                playerCamera.enabled = enabled;

            foreach (AudioListener listener in GetComponentsInChildren<AudioListener>(true))
                listener.enabled = enabled;

            Transform firstPersonRig = FindDeep(transform, "FirstPersonRig") ??
                                       FindDeep(transform, "TerraformerArms_1P");
            if (!enabled && firstPersonRig != null)
            {
                foreach (Renderer renderer in firstPersonRig.GetComponentsInChildren<Renderer>(true))
                    renderer.enabled = false;
            }
        }

        static Transform FindDeep(Transform root, string objectName)
        {
            foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
                if (child.name == objectName) return child;
            return null;
        }
    }
}
