using System;
using System.IO;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Tarsiege
{
    /// <summary>
    /// P toggles a frozen free-fly photo camera: timescale 0, Cinemachine brain off,
    /// gameplay input + HUD off, WASD/QE fly + shift boost + scroll FOV on unscaled
    /// time, F12 captures a PNG. Exit restores the cached camera pose/FOV, brain,
    /// timescale, HUD and input. Guarded against modals and vehicle seats.
    /// </summary>
    public class PhotoMode : MonoBehaviour
    {
        public static bool Active { get; private set; }

        public float flySpeed = 12f;
        public float boostMultiplier = 4f;
        public float lookSensitivity = 0.12f;

        Camera _camera;
        CinemachineBrain _brain;
        Vector3 _savedPos;
        Quaternion _savedRot;
        float _savedFov;
        float _savedTimeScale;
        float _yaw;
        float _pitch;
        float _roll;
        float _fov;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => Active = false;

        void OnDisable()
        {
            if (Active) Exit();
        }

        void Update()
        {
            var kb = Keyboard.current;
            if (kb == null) return;

            if (kb.pKey.wasPressedThisFrame)
            {
                if (Active) Exit();
                else if (CanEnter()) Enter();
            }

            if (!Active) return;

            if (kb.f12Key.wasPressedThisFrame) Capture();
            Fly(kb, Mouse.current, Time.unscaledDeltaTime);
        }

        bool CanEnter()
        {
            if (MenuLayer.AnyOpen) return false;
            var avatar = FirstAvatar();
            if (avatar != null && avatar.InVehicle) return false;
            return ResolveCamera() != null;
        }

        Camera ResolveCamera()
        {
            if (_camera == null) _camera = Camera.main;
            return _camera;
        }

        static PlayerAvatar FirstAvatar() =>
            RegistryOf<PlayerAvatar>.Items.Count > 0 ? RegistryOf<PlayerAvatar>.Items[0] : null;

        void Enter()
        {
            var cam = ResolveCamera();
            if (cam == null) return;

            Active = true;
            // Registers so other surfaces refuse to open over the flying camera. Photo
            // mode deliberately does NOT use MenuLayer.ApplyCapture(): it wants the
            // cursor LOCKED for mouse-look, which is the opposite of every other layer.
            MenuLayer.Set(MenuLayerId.PhotoMode, true);
            _savedTimeScale = Time.timeScale;
            Time.timeScale = 0f;

            _brain = cam.GetComponent<CinemachineBrain>();
            if (_brain != null) _brain.enabled = false;

            var t = cam.transform;
            _savedPos = t.position;
            _savedRot = t.rotation;
            _savedFov = cam.fieldOfView;
            Vector3 e = t.eulerAngles;
            _yaw = e.y;
            _pitch = e.x > 180f ? e.x - 360f : e.x;
            _roll = 0f;
            _fov = cam.fieldOfView;

            var avatar = FirstAvatar();
            if (avatar != null && avatar.relay != null) avatar.relay.SetGameplayEnabled(false);
            if (UIRouter.Instance != null) UIRouter.Instance.SetHudVisible(false);
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        void Exit()
        {
            Active = false;
            MenuLayer.Set(MenuLayerId.PhotoMode, false);
            Time.timeScale = _savedTimeScale > 0f ? _savedTimeScale : 1f;

            var cam = ResolveCamera();
            if (cam != null)
            {
                cam.transform.SetPositionAndRotation(_savedPos, _savedRot);
                cam.fieldOfView = _savedFov;
            }
            if (_brain != null) _brain.enabled = true;

            var avatar = FirstAvatar();
            bool anyModal = UIRouter.Instance != null && UIRouter.Instance.AnyModalOpen;
            if (avatar != null && avatar.relay != null && !anyModal)
                avatar.relay.SetGameplayEnabled(true);
            if (UIRouter.Instance != null) UIRouter.Instance.SetHudVisible(true);
        }

        void Fly(Keyboard kb, Mouse mouse, float dt)
        {
            var cam = ResolveCamera();
            if (cam == null) return;
            var t = cam.transform;

            if (mouse != null)
            {
                Vector2 look = mouse.delta.ReadValue() * lookSensitivity;
                _yaw += look.x;
                _pitch = Mathf.Clamp(_pitch - look.y, -89f, 89f);

                float scroll = mouse.scroll.ReadValue().y;
                if (Mathf.Abs(scroll) > 0.01f)
                    _fov = Mathf.Clamp(_fov - Mathf.Sign(scroll) * 2f, 20f, 100f);
            }

            if (kb.zKey.isPressed) _roll += 40f * dt;
            if (kb.cKey.isPressed) _roll -= 40f * dt;
            if (kb.rKey.wasPressedThisFrame) _roll = 0f;

            t.rotation = Quaternion.Euler(_pitch, _yaw, _roll);
            cam.fieldOfView = _fov;

            Vector3 move = Vector3.zero;
            if (kb.wKey.isPressed) move += t.forward;
            if (kb.sKey.isPressed) move -= t.forward;
            if (kb.dKey.isPressed) move += t.right;
            if (kb.aKey.isPressed) move -= t.right;
            if (kb.eKey.isPressed) move += Vector3.up;
            if (kb.qKey.isPressed) move -= Vector3.up;

            float speed = flySpeed * (kb.leftShiftKey.isPressed ? boostMultiplier : 1f);
            t.position += move.normalized * (speed * dt);
        }

        void Capture()
        {
            string dir = Application.isEditor
                ? Path.Combine(Directory.GetParent(Application.dataPath).FullName,
                    "Screenshots/Photos")
                : Path.Combine(Application.persistentDataPath, "Photos");
            try
            {
                Directory.CreateDirectory(dir);
                string file = Path.Combine(dir,
                    "photo_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".png");
                ScreenCapture.CaptureScreenshot(file);
                GameEvents.Notify("Photo saved: " + Path.GetFileName(file));
            }
            catch (Exception e)
            {
                Debug.LogWarning("[PhotoMode] Capture failed: " + e.Message);
            }
        }
    }
}
