using Unity.Cinemachine;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Switches Cinemachine cameras by priority (FPS / vehicle / death) and applies a
    /// speed-based FOV kick to the FPS camera.
    /// </summary>
    public class CameraDirector : MonoBehaviour
    {
        public CinemachineCamera fpsCamera;      // follows the avatar camera rig
        public PlayerMotor motor;

        public float baseFov = 75f;
        // Speed kick ceiling. Was 90 (base + 15); the wider the kick, the more the world
        // stretches and the smaller everything reads exactly when you are moving fastest.
        // SettingsScreen recomputes this from the FOV slider, so the derivation there is
        // the real owner of this number — changing it here alone does nothing once
        // settings apply.
        public float maxFov = 83f;
        public float fovSpeedRange = 80f; // speed at which max FOV is reached
        public float fovDamping = 6f;
        // Floor once the 1P zoom is subtracted. Dropped from 30 so a scoped weapon can
        // actually reach its zoom: CameraModeController.sniperZoomMax 53 against a 75
        // base wants ~22 degrees, and a 30 floor silently clamped it.
        public float minFov = 20f;

        /// <summary>
        /// Degrees of FOV subtracted after the speed kick — the single 1P zoom hook
        /// (driven by CameraModeController). Kept as an offset rather than a baseFov
        /// write so SettingsScreen's FOV slider and the speed kick both keep working.
        /// </summary>
        [HideInInspector] public float zoomFovOffset;

        const int FpsPriority = 20;
        const int VehiclePriority = 30;

        CinemachineCamera _activeVehicleCam;
        float _fov;

        void Start()
        {
            _fov = baseFov;
            if (fpsCamera != null) fpsCamera.Priority = FpsPriority;
        }

        void Update()
        {
            if (fpsCamera == null || motor == null) return;
            float t = Mathf.Clamp01(motor.Speed / fovSpeedRange);
            float target = Mathf.Lerp(baseFov, maxFov, t * t);
            _fov = Mathf.Lerp(_fov, target, MathsUtil.ExpDamp(fovDamping, Time.deltaTime));
            var lens = fpsCamera.Lens;
            lens.FieldOfView = Mathf.Max(minFov, _fov - zoomFovOffset);
            fpsCamera.Lens = lens;
        }

        public void EnterVehicleCamera(CinemachineCamera vehicleCam)
        {
            _activeVehicleCam = vehicleCam;
            if (vehicleCam != null)
            {
                vehicleCam.gameObject.SetActive(true);
                vehicleCam.Priority = VehiclePriority;
            }
        }

        public void ExitVehicleCamera()
        {
            if (_activeVehicleCam != null)
            {
                _activeVehicleCam.Priority = 0;
                _activeVehicleCam.gameObject.SetActive(false);
                _activeVehicleCam = null;
            }
        }
    }
}
