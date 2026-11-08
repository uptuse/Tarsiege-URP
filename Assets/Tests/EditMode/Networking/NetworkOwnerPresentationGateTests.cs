using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Tarsiege.Networking;
using Tarsiege.Networking.Presentation;
using Unity.Cinemachine;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Tarsiege.Tests.Networking
{
    public sealed class NetworkOwnerPresentationGateTests
    {
        GameObject _root;

        [TearDown]
        public void TearDown()
        {
            if (_root != null) Object.DestroyImmediate(_root);
        }

        [Test]
        public void RemoteGateDisablesOnlyOwnerPresentationSurface()
        {
            Surface surface = CreateSurface();

            surface.Gate.SetOwnerPresentation(false);

            Assert.That(surface.CameraMode.enabled, Is.False);
            Assert.That(surface.CameraDirector.enabled, Is.False);
            Assert.That(surface.VirtualCamera.enabled, Is.False);
            Assert.That(surface.Camera.enabled, Is.False);
            Assert.That(surface.AudioListener.enabled, Is.False);
            Assert.That(surface.FirstPersonRenderer.enabled, Is.False);
            Assert.That(surface.WorldRenderer.enabled, Is.True,
                "third-person/world renderers are not owner-exclusive");
        }

        [Test]
        public void OwnerGateRestoresExactAuthoredStatesAndIsIdempotent()
        {
            Surface surface = CreateSurface();
            surface.VirtualCamera.enabled = false;
            surface.Camera.enabled = false;

            Object.DestroyImmediate(surface.Gate);
            surface.Gate = _root.AddComponent<NetworkOwnerPresentationGate>();
            surface.Gate.SetOwnerPresentation(false);
            surface.Gate.SetOwnerPresentation(true);

            Assert.That(surface.CameraMode.enabled, Is.True);
            Assert.That(surface.CameraDirector.enabled, Is.True);
            Assert.That(surface.VirtualCamera.enabled, Is.False);
            Assert.That(surface.Camera.enabled, Is.False);
            Assert.That(surface.AudioListener.enabled, Is.True);
            Assert.That(surface.FirstPersonRenderer.enabled, Is.True);

            surface.FirstPersonRenderer.enabled = false;
            surface.Gate.SetOwnerPresentation(true);
            Assert.That(surface.FirstPersonRenderer.enabled, Is.False,
                "a repeated owner signal must not overwrite live presentation state");
        }

        [Test]
        public void PlayerOwnershipResolvesAndDelegatesToClientGateWithoutCinemachineEdge()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/Resources/Prefabs/Player/Player.prefab");
            Assert.That(prefab, Is.Not.Null);
            _root = Object.Instantiate(prefab);

            NetworkPlayerOwnership ownership =
                _root.GetComponent<NetworkPlayerOwnership>();
            NetworkOwnerPresentationGate gate =
                _root.GetComponent<NetworkOwnerPresentationGate>();
            Assert.That(ownership, Is.Not.Null);
            Assert.That(gate, Is.Not.Null);

            MethodInfo awake = typeof(NetworkPlayerOwnership).GetMethod(
                "Awake", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(awake, Is.Not.Null);
            awake.Invoke(ownership, null);

            FieldInfo gateField = typeof(NetworkPlayerOwnership).GetField(
                "_presentationGate", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(gateField, Is.Not.Null);
            Assert.That(gateField.FieldType,
                Is.EqualTo(typeof(INetworkOwnerPresentationGate)));
            Assert.That(gateField.GetValue(ownership), Is.SameAs(gate));

            CinemachineCamera fpsCamera = _root
                .GetComponentsInChildren<CinemachineCamera>(true)
                .First(camera => camera.gameObject.name == "FpsCamera");
            MethodInfo setPresentation = typeof(NetworkPlayerOwnership).GetMethod(
                "SetOwnerPresentation", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(setPresentation, Is.Not.Null);

            setPresentation.Invoke(ownership, new object[] { false });
            Assert.That(fpsCamera.enabled, Is.False);
            setPresentation.Invoke(ownership, new object[] { true });
            Assert.That(fpsCamera.enabled, Is.True);

            string[] networkingReferences = typeof(NetworkPlayerOwnership).Assembly
                .GetReferencedAssemblies().Select(reference => reference.Name).ToArray();
            Assert.That(networkingReferences, Does.Not.Contain("Unity.Cinemachine"));
        }

        [Test]
        public void RealPlayerPrefabNeverRendersFirstPersonRigInThirdPersonOrAsRemote()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/Resources/Prefabs/Player/Player.prefab");
            Assert.That(prefab, Is.Not.Null);
            _root = Object.Instantiate(prefab);

            CameraModeController mode = _root.GetComponent<CameraModeController>();
            NetworkOwnerPresentationGate gate =
                _root.GetComponent<NetworkOwnerPresentationGate>();
            Transform firstPersonRig = _root.GetComponentsInChildren<Transform>(true)
                .FirstOrDefault(child => child.name == "FirstPersonRig");

            Assert.That(mode, Is.Not.Null);
            Assert.That(gate, Is.Not.Null);
            Assert.That(firstPersonRig, Is.Not.Null);

            mode.Resolve();
            mode.RefreshRenderers();
            mode.SetMode(true);

            Renderer[] firstPersonRenderers =
                firstPersonRig.GetComponentsInChildren<Renderer>(true);
            Assert.That(firstPersonRenderers, Is.Not.Empty,
                "the real prefab must exercise an actual first-person render surface");
            Assert.That(firstPersonRenderers.Any(renderer => renderer.enabled), Is.False,
                "third-person mode must suppress every renderer below FirstPersonRig");

            mode.SetMode(false);
            gate.SetOwnerPresentation(false);
            Assert.That(firstPersonRenderers.Any(renderer => renderer.enabled), Is.False,
                "remote avatars must never expose their first-person rig");
        }

        Surface CreateSurface()
        {
            _root = new GameObject("Player");
            CameraModeController cameraMode = _root.AddComponent<CameraModeController>();

            var cameraRig = new GameObject("CameraRig");
            cameraRig.transform.SetParent(_root.transform);
            CameraDirector cameraDirector = cameraRig.AddComponent<CameraDirector>();
            CinemachineCamera virtualCamera = cameraRig.AddComponent<CinemachineCamera>();
            Camera camera = cameraRig.AddComponent<Camera>();
            AudioListener listener = cameraRig.AddComponent<AudioListener>();

            var firstPersonRig = new GameObject("FirstPersonRig");
            firstPersonRig.transform.SetParent(_root.transform);
            MeshRenderer firstPersonRenderer = firstPersonRig.AddComponent<MeshRenderer>();

            var thirdPersonBody = new GameObject("ThirdPersonBody");
            thirdPersonBody.transform.SetParent(_root.transform);
            MeshRenderer worldRenderer = thirdPersonBody.AddComponent<MeshRenderer>();

            return new Surface
            {
                Gate = _root.AddComponent<NetworkOwnerPresentationGate>(),
                CameraMode = cameraMode,
                CameraDirector = cameraDirector,
                VirtualCamera = virtualCamera,
                Camera = camera,
                AudioListener = listener,
                FirstPersonRenderer = firstPersonRenderer,
                WorldRenderer = worldRenderer,
            };
        }

        sealed class Surface
        {
            public NetworkOwnerPresentationGate Gate;
            public CameraModeController CameraMode;
            public CameraDirector CameraDirector;
            public CinemachineCamera VirtualCamera;
            public Camera Camera;
            public AudioListener AudioListener;
            public MeshRenderer FirstPersonRenderer;
            public MeshRenderer WorldRenderer;
        }
    }
}
