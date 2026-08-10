using System.Collections.Generic;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Tarsiege
{
    /// <summary>
    /// Editor/development-build overlay for tuning the active first-person gun.
    /// Changes are intentionally play-session-only; Copy emits forge-ready values.
    /// </summary>
    public sealed class FirstPersonGunFineTunePanel : MonoBehaviour
    {
        struct Baseline
        {
            public Vector3 position;
            public Quaternion rotation;
            public Vector3 scale;
        }

        readonly Dictionary<WeaponPresentation, Baseline> _baselines =
            new Dictionary<WeaponPresentation, Baseline>();
        bool _visible = true;
        Rect _window = new Rect(18f, 90f, 290f, 350f);
        float _positionStep = .005f;
        float _rotationStep = 1f;
        float _scaleStep = .02f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Create()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (FindFirstObjectByType<FirstPersonGunFineTunePanel>() != null) return;
            var go = new GameObject("FirstPersonGunFineTunePanel");
            DontDestroyOnLoad(go);
            go.AddComponent<FirstPersonGunFineTunePanel>();
#endif
        }

        void Update()
        {
#if ENABLE_INPUT_SYSTEM
            if (Keyboard.current != null && Keyboard.current.f8Key.wasPressedThisFrame)
                _visible = !_visible;
#else
            if (Input.GetKeyDown(KeyCode.F8)) _visible = !_visible;
#endif
        }

        void OnGUI()
        {
            if (!_visible) return;
            _window = GUI.Window(771026, _window, DrawWindow, "1P GUN FINE TUNE  ·  F8");
        }

        void DrawWindow(int id)
        {
            WeaponPresentation p = ActivePresentation();
            if (p == null)
            {
                GUILayout.Label("No active first-person gun.");
                GUI.DragWindow();
                return;
            }

            Remember(p);
            GUILayout.Label(p.name);
            GUILayout.Label("Position  " + Format(p.firstPersonAnchorPosition));
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("← Left")) Move(p, Vector3.left * _positionStep);
            if (GUILayout.Button("Right →")) Move(p, Vector3.right * _positionStep);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("↑ Up")) Move(p, Vector3.up * _positionStep);
            if (GUILayout.Button("Down ↓")) Move(p, Vector3.down * _positionStep);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Toward player")) Move(p, Vector3.back * _positionStep);
            if (GUILayout.Button("Away")) Move(p, Vector3.forward * _positionStep);
            GUILayout.EndHorizontal();

            Vector3 euler = SignedEuler(p.firstPersonAnchorRotation.eulerAngles);
            GUILayout.Space(6f);
            GUILayout.Label("Rotation  " + Format(euler));
            RotationRow(p, "Pitch", Vector3.right);
            RotationRow(p, "Yaw", Vector3.up);
            RotationRow(p, "Roll", Vector3.forward);

            GUILayout.Space(6f);
            GUILayout.Label("Uniform scale  " + p.transform.localScale.x.ToString("0.000"));
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("− Scale")) Scale(p, 1f - _scaleStep);
            if (GUILayout.Button("Scale +")) Scale(p, 1f + _scaleStep);
            GUILayout.EndHorizontal();

            GUILayout.Space(8f);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Reset")) ResetPresentation(p);
            if (GUILayout.Button("Copy values")) Copy(p);
            GUILayout.EndHorizontal();
            GUILayout.Label("Steps: position .005 · rotation 1° · scale 2%");
            GUI.DragWindow(new Rect(0f, 0f, 10000f, 24f));
        }

        static WeaponPresentation ActivePresentation()
        {
            foreach (ViewmodelController vm in
                     FindObjectsByType<ViewmodelController>(FindObjectsSortMode.None))
            {
                if (!vm.isActiveAndEnabled || vm.viewmodelSocket == null) continue;
                string id = vm.CurrentViewmodelId;
                if (string.IsNullOrEmpty(id)) continue;
                Transform node = vm.viewmodelSocket.Find("VM_" + id);
                if (node == null || !node.gameObject.activeInHierarchy) continue;
                WeaponPresentation p = node.GetComponent<WeaponPresentation>();
                if (p != null) return p;
            }
            return null;
        }

        void Remember(WeaponPresentation p)
        {
            if (_baselines.ContainsKey(p)) return;
            _baselines[p] = new Baseline
            {
                position = p.firstPersonAnchorPosition,
                rotation = p.firstPersonAnchorRotation,
                scale = p.transform.localScale,
            };
        }

        static void Move(WeaponPresentation p, Vector3 delta) =>
            p.firstPersonAnchorPosition += delta;

        void RotationRow(WeaponPresentation p, string label, Vector3 axis)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUILayout.Width(52f));
            if (GUILayout.Button("−")) Rotate(p, axis, -_rotationStep);
            if (GUILayout.Button("+")) Rotate(p, axis, _rotationStep);
            GUILayout.EndHorizontal();
        }

        static void Rotate(WeaponPresentation p, Vector3 axis, float degrees) =>
            p.firstPersonAnchorRotation = Quaternion.AngleAxis(degrees, axis) *
                                          p.firstPersonAnchorRotation;

        static void Scale(WeaponPresentation p, float factor)
        {
            float value = Mathf.Clamp(p.transform.localScale.x * factor, .05f, 5f);
            p.transform.localScale = Vector3.one * value;
        }

        void ResetPresentation(WeaponPresentation p)
        {
            if (!_baselines.TryGetValue(p, out Baseline baseline)) return;
            p.firstPersonAnchorPosition = baseline.position;
            p.firstPersonAnchorRotation = baseline.rotation;
            p.transform.localScale = baseline.scale;
        }

        static void Copy(WeaponPresentation p)
        {
            Vector3 euler = SignedEuler(p.firstPersonAnchorRotation.eulerAngles);
            string value = p.name + "  anchor=" + Format(p.firstPersonAnchorPosition) +
                           "  euler=" + Format(euler) +
                           "  scale=" + p.transform.localScale.x.ToString("0.0000");
            GUIUtility.systemCopyBuffer = value;
            Debug.Log("[GunFineTune] " + value);
        }

        static Vector3 SignedEuler(Vector3 value) => new Vector3(
            value.x > 180f ? value.x - 360f : value.x,
            value.y > 180f ? value.y - 360f : value.y,
            value.z > 180f ? value.z - 360f : value.z);

        static string Format(Vector3 value) =>
            "(" + value.x.ToString("0.000") + ", " + value.y.ToString("0.000") +
            ", " + value.z.ToString("0.000") + ")";
    }
}
