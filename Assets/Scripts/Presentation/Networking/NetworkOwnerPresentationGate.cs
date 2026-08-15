using System;
using Unity.Cinemachine;
using UnityEngine;

namespace Tarsiege.Networking.Presentation
{
    /// <summary>
    /// Client-only owner-presentation adapter. It keeps cameras, listeners, camera
    /// controllers, and first-person renderers on remote player instances inert while
    /// restoring their exact authored enabled states when local ownership is granted.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class NetworkOwnerPresentationGate : MonoBehaviour,
        INetworkOwnerPresentationGate
    {
        CameraModeController[] _cameraModes = Array.Empty<CameraModeController>();
        CameraDirector[] _cameraDirectors = Array.Empty<CameraDirector>();
        CinemachineCamera[] _virtualCameras = Array.Empty<CinemachineCamera>();
        Camera[] _cameras = Array.Empty<Camera>();
        AudioListener[] _audioListeners = Array.Empty<AudioListener>();
        Renderer[] _firstPersonRenderers = Array.Empty<Renderer>();

        bool[] _cameraModeStates = Array.Empty<bool>();
        bool[] _cameraDirectorStates = Array.Empty<bool>();
        bool[] _virtualCameraStates = Array.Empty<bool>();
        bool[] _cameraStates = Array.Empty<bool>();
        bool[] _audioListenerStates = Array.Empty<bool>();
        bool[] _firstPersonRendererStates = Array.Empty<bool>();

        bool _captured;
        bool? _lastEnabled;

        void Awake()
        {
            CaptureBindings();
        }

        public void SetOwnerPresentation(bool enabled)
        {
            if (!_captured) CaptureBindings();
            if (_lastEnabled == enabled) return;

            Apply(_cameraModes, _cameraModeStates, enabled);
            Apply(_cameraDirectors, _cameraDirectorStates, enabled);
            Apply(_virtualCameras, _virtualCameraStates, enabled);
            Apply(_cameras, _cameraStates, enabled);
            Apply(_audioListeners, _audioListenerStates, enabled);
            Apply(_firstPersonRenderers, _firstPersonRendererStates, enabled);
            _lastEnabled = enabled;
        }

        void CaptureBindings()
        {
            _cameraModes = GetComponentsInChildren<CameraModeController>(true);
            _cameraDirectors = GetComponentsInChildren<CameraDirector>(true);
            _virtualCameras = GetComponentsInChildren<CinemachineCamera>(true);
            _cameras = GetComponentsInChildren<Camera>(true);
            _audioListeners = GetComponentsInChildren<AudioListener>(true);

            Transform firstPersonRig = FindDeep(transform, "FirstPersonRig") ??
                                       FindDeep(transform, "TerraformerArms_1P");
            _firstPersonRenderers = firstPersonRig != null
                ? firstPersonRig.GetComponentsInChildren<Renderer>(true)
                : Array.Empty<Renderer>();

            _cameraModeStates = Capture(_cameraModes);
            _cameraDirectorStates = Capture(_cameraDirectors);
            _virtualCameraStates = Capture(_virtualCameras);
            _cameraStates = Capture(_cameras);
            _audioListenerStates = Capture(_audioListeners);
            _firstPersonRendererStates = Capture(_firstPersonRenderers);
            _captured = true;
        }

        static bool[] Capture(Behaviour[] components)
        {
            var states = new bool[components.Length];
            for (int i = 0; i < components.Length; i++)
                states[i] = components[i] != null && components[i].enabled;
            return states;
        }

        static bool[] Capture(Renderer[] renderers)
        {
            var states = new bool[renderers.Length];
            for (int i = 0; i < renderers.Length; i++)
                states[i] = renderers[i] != null && renderers[i].enabled;
            return states;
        }

        static void Apply<T>(T[] components, bool[] authoredStates, bool enabled)
            where T : Behaviour
        {
            for (int i = 0; i < components.Length; i++)
                if (components[i] != null)
                    components[i].enabled = enabled && authoredStates[i];
        }

        static void Apply(Renderer[] renderers, bool[] authoredStates, bool enabled)
        {
            for (int i = 0; i < renderers.Length; i++)
                if (renderers[i] != null)
                    renderers[i].enabled = enabled && authoredStates[i];
        }

        static Transform FindDeep(Transform root, string objectName)
        {
            Transform[] children = root.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < children.Length; i++)
                if (children[i].name == objectName) return children[i];
            return null;
        }
    }
}
