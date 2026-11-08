using Unity.Cinemachine;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Switches Cinemachine cameras by priority (FPS / vehicle / death) and applies a
    /// speed-based FOV kick to the FPS camera, plus first-person flight feel:
    /// a lateral lean into strafe/carve (lens Dutch), a burn rumble at full
    /// thrust, and a low-energy sputter so the tank state is felt without
    /// looking at the HUD.
    ///
    /// Runs in LateUpdate, pinned between CameraModeController (-100, publishes the
    /// zoom offset) and CinemachineBrain (0, reads the lens). It used to write the
    /// lens from Update, which read the zoom target published in the PREVIOUS
    /// frame's LateUpdate and a motion snapshot JetpackMotionState (order 100) had
    /// not refreshed yet: aim zoom and the flight lean each trailed the input by a
    /// frame. Same phase, explicit order, same-frame response.
    /// </summary>
    [DefaultExecutionOrder(-90)]
    public class CameraDirector : MonoBehaviour
    {
        public CinemachineCamera fpsCamera;      // follows the avatar camera rig
        public PlayerMotor motor;
        [Tooltip("Forge-wired; drives lean, burn rumble, and energy sputter.")]
        public JetpackMotionState motionState;

        [Header("Flight feel")]
        [Tooltip("Degrees of lateral lean per m/s of sideways velocity.")]
        public float leanPerLateralSpeed = 0.22f;
        public float leanMaxDegrees = 5f;
        public float leanDamping = 7f;
        [Tooltip("Peak Dutch jitter at full afterburner, degrees.")]
        public float burnRumbleDegrees = 0.45f;
        [Tooltip("Below this jet energy the camera sputters while thrusting.")]
        public float sputterEnergy = JetpackMotionState.LowTankThreshold;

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
        float _lean;

        void Start()
        {
            _fov = baseFov;
            if (fpsCamera != null) fpsCamera.Priority = FpsPriority;
        }

        void LateUpdate()
        {
            if (fpsCamera == null || motor == null) return;
            float t = Mathf.Clamp01(motor.Speed / fovSpeedRange);
            float target = Mathf.Lerp(baseFov, maxFov, t * t);
            _fov = Mathf.Lerp(_fov, target, MathsUtil.ExpDamp(fovDamping, Time.deltaTime));
            var lens = fpsCamera.Lens;
            lens.FieldOfView = Mathf.Max(minFov, _fov - zoomFovOffset);
            // Scale Dutch with the actual FOV so apparent screen wobble stays
            // constant — unscaled, a scoped zoom (FOV 20 vs 75) magnifies the
            // rumble/sputter ~3.7x right when the player is trying to aim.
            lens.Dutch = FlightDutch() *
                (lens.FieldOfView / Mathf.Max(1f, baseFov));
            fpsCamera.Lens = lens;
        }

        float FlightDutch()
        {
            if (motionState == null) return 0f;
            JetpackMotionState.Snapshot motion = motionState.Current;

            // Lean into lateral motion (air) or the carve (ski). Negative sign:
            // moving right rolls the horizon left, the way a banking pilot sees it.
            float lateral = motion.posture == JetpackPosture.Ski
                ? Mathf.Clamp(motion.carve / 40f, -1f, 1f) * 14f
                : motion.grounded ? 0f : motion.localVelocity.x;
            float targetLean = Mathf.Clamp(
                -lateral * leanPerLateralSpeed, -leanMaxDegrees, leanMaxDegrees);
            _lean = Mathf.Lerp(_lean, targetLean,
                MathsUtil.ExpDamp(leanDamping, Time.deltaTime));

            // Burn rumble: perlin jitter while the jet is shoving hard.
            float thrust01 = motion.flyActive
                ? Mathf.Clamp01(motion.localAccel.y / 18f)
                : 0f;
            float rumble = thrust01 > 0.01f
                ? (Mathf.PerlinNoise(Time.time * 23f, 0.5f) - 0.5f) * 2f *
                  burnRumbleDegrees * thrust01
                : 0f;

            // Low-tank sputter: the engine strains rhythmically as energy runs
            // out mid-burn — felt before the HUD is read.
            float sputter = 0f;
            if (motion.flyActive && motion.energy01 < sputterEnergy)
            {
                float strain = JetpackMotionState.LowTankStrain01(
                    motion.energy01, sputterEnergy);
                sputter = Mathf.Sin(Time.time * 41f) *
                          Mathf.Max(0f, Mathf.Sin(Time.time * 6.5f)) *
                          0.7f * strain;
            }

            return _lean + rumble + sputter;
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
