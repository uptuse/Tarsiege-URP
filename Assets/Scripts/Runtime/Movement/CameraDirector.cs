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
        public float maxFov = 90f;
        public float fovSpeedRange = 80f; // speed at which max FOV is reached
        public float fovDamping = 6f;
        public float minFov = 30f;        // floor once the 1P zoom is subtracted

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
