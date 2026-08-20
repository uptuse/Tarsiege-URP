using System;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Keeps a small camera-space key/fill/rim rig available only for the local
    /// first-person weapon. The lights are authored by PrefabForge and restricted to
    /// the Player layer, so they improve the held model without relighting the level.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class FirstPersonWeaponLighting : MonoBehaviour
    {
        [SerializeField] Light[] weaponLights = Array.Empty<Light>();

        CameraDirector _cameraDirector;
        CameraModeController _cameraMode;
        bool? _lastEnabled;

        public Light[] WeaponLights => weaponLights;

        public void Configure(params Light[] lights)
        {
            weaponLights = lights ?? Array.Empty<Light>();
            _lastEnabled = null;
        }

        void Awake() => Resolve();

        void OnEnable()
        {
            Resolve();
            ApplyState();
        }

        void LateUpdate() => ApplyState();

        void OnDisable()
        {
            SetLights(false);
            _lastEnabled = false;
        }

        void Resolve()
        {
            if (_cameraDirector == null)
                _cameraDirector = GetComponent<CameraDirector>();
            if (_cameraMode == null)
                _cameraMode = GetComponentInParent<CameraModeController>(true);
        }

        void ApplyState()
        {
            Resolve();
            bool enabledForOwner = _cameraDirector != null && _cameraDirector.enabled;
            bool firstPerson = _cameraMode == null || !_cameraMode.IsThirdPerson;
            SetLights(enabledForOwner && firstPerson);
        }

        void SetLights(bool enabled)
        {
            if (_lastEnabled == enabled) return;
            for (int i = 0; i < weaponLights.Length; i++)
                if (weaponLights[i] != null)
                    weaponLights[i].enabled = enabled;
            _lastEnabled = enabled;
        }
    }
}
