using System.Collections;
using System.IO;
using System.Reflection;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Owner-review capture for the Crown Relay exterior wall loop. This drives the
    /// real local avatar through the real forge-authored collider with Shift + Space
    /// held, records a deterministic 30 fps PNG sequence, and reports whether the
    /// motor stayed glued through the loop before its open launch.
    ///
    /// Armed only by Tools/playtest/SKI_GLUE_LOOP_VIDEO_ENABLE. Normal play, tests,
    /// multiplayer sessions and batch mode never install it.
    /// </summary>
    [DefaultExecutionOrder(2000)]
    public sealed class SkiGlueLoopVideoDirector : MonoBehaviour
    {
        const string MarkerPath = "Tools/playtest/SKI_GLUE_LOOP_VIDEO_ENABLE";
        const string CrownName = "Crown Relay";
        const string OutputRelative = "Captures/SkiGlueExteriorLoop/frames";
        const int CaptureFps = 30;
        const int Width = 1280;
        const int Height = 720;
        const int MaximumFrames = 240;
        const int LaunchTailFrames = 60;
        const int RiderReviewLayer = 30;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install()
        {
            if (Application.isBatchMode || !File.Exists(MarkerPath)) return;
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            if (!scene.name.Contains("TarsiegeSandbox")) return;
            if (Networking.LaunchConfigProvider.Current.Role != Networking.LaunchRole.None)
                return;

            var go = new GameObject("__SkiGlueLoopVideoDirector");
            DontDestroyOnLoad(go);
            go.AddComponent<SkiGlueLoopVideoDirector>();
        }

        PlayerAvatar _avatar;
        PlayerMotor _motor;
        Transform _crown;
        Camera _camera;
        Camera _riderOverlayCamera;
        MonoBehaviour _cameraMode;
        MethodInfo _setCameraMode;
        RenderTexture _target;
        RenderTexture _riderTarget;
        Texture2D _readback;
        Texture2D _riderReadback;
        string _outputDirectory;
        int _frame;
        int _glueFrames;
        int _launchFrame = -1;
        bool _sawGlue;
        bool _reachedCrown;
        bool _recording;
        float _maxSpeed;
        float _maxHeight;

        IEnumerator Start()
        {
            _outputDirectory = Path.GetFullPath(Path.Combine(
                Application.dataPath, "..", OutputRelative));
            Directory.CreateDirectory(_outputDirectory);
            foreach (string oldFrame in Directory.GetFiles(
                         _outputDirectory, "frame_*.png"))
                File.Delete(oldFrame);
            foreach (string oldRider in Directory.GetFiles(
                         _outputDirectory, "rider_*.png"))
                File.Delete(oldRider);

            GameObject crownObject = FindSceneObject(CrownName);
            if (crownObject == null)
            {
                Abort("Crown Relay is missing from the active scene");
                yield break;
            }
            _crown = crownObject.transform;

            // Use the production player prefab but keep this proof outside the menu /
            // session authority stack. That is the same disposable composition used
            // by the movement PlayMode tests and guarantees exactly one 120 Hz motor
            // writer while preserving the actual armor, ski and jetpack presentation.
            Vector3 start = _crown.TransformPoint(new Vector3(130f, 20.063f, -250f));
            GameObject playerPrefab = Resources.Load<GameObject>(
                "Prefabs/Player/Player");
            if (playerPrefab == null)
            {
                Abort("production Player prefab is missing");
                yield break;
            }
            GameObject playerObject = Instantiate(
                playerPrefab, start, Quaternion.Euler(0f, 270f, 0f));
            _avatar = playerObject.GetComponent<PlayerAvatar>();
            _motor = playerObject.GetComponent<PlayerMotor>();
            if (_avatar == null || _motor == null)
            {
                Abort("production Player prefab has no avatar/motor");
                yield break;
            }
            GroundProbe probe = playerObject.GetComponent<GroundProbe>();
            if (probe != null) probe.BindWorldQuery(new OfflineWorldQuery());
            PlayerInputRelay relay = playerObject.GetComponent<PlayerInputRelay>();
            if (relay != null) Destroy(relay);
            if (FindChild(_crown, "CarvedBroadside_Exterior_WallLoop") == null)
            {
                Abort("the exterior wall-loop mesh is missing from Crown Relay");
                yield break;
            }

            ArmorDefinition medium = Resources.Load<ArmorDefinition>(
                TarsiegePaths.ArmorDir + "Medium");
            if (medium != null) _motor.ApplyArmor(medium);
            EnergyPool energy = playerObject.GetComponent<EnergyPool>();
            if (energy != null) energy.SetFull();
            _motor.experimentalSkiGlue = true;

            // Presentation lives in a separate assembly. Invoke its public view-mode
            // seam by reflection so this runtime-only, marker-gated harness does not
            // introduce a Runtime -> Presentation assembly dependency.
            foreach (MonoBehaviour component in
                     _avatar.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (component == null || component.GetType().Name != "CameraModeController")
                    continue;
                _cameraMode = component;
                _setCameraMode = component.GetType().GetMethod(
                    "SetMode", BindingFlags.Instance | BindingFlags.Public);
                ActivateThirdPerson();
            }

            // The broad U-trough has real side walls, so a strict side camera cannot
            // see a rider in its channel. Render the real avatar a second time after
            // the world pass on an isolated review layer. The course stays opaque and
            // the rider's actual pose/materials remain readable through its near lip.
            foreach (Renderer renderer in _avatar.GetComponentsInChildren<Renderer>(true))
                if (renderer != null && renderer.gameObject != _avatar.gameObject)
                    renderer.gameObject.layer = RiderReviewLayer;

            BuildCamera();

            _motor.Teleport(start, Vector3.zero);
            _avatar.SetExternalInput(Vector2.zero, false, false, false, 270f, 0f);

            // Let the third-person body/camera blend finish while stationary.
            for (int i = 0; i < 15; i++) yield return null;
            ActivateThirdPerson(); // Start restores the prefab default once; override it.

            _motor.SetVelocity(_crown.TransformDirection(Vector3.left * 40f));
            _avatar.SetExternalInput(Vector2.zero, true, true, false, 270f, 0f);
            // The video clock owns the motor explicitly: four 120 Hz simulation ticks
            // per 30 fps frame. Disabling MonoBehaviour.Update prevents a second writer
            // and exactly matches the deterministic traversal validation.
            _motor.enabled = false;
            Time.captureFramerate = CaptureFps;
            _recording = true;
            Debug.Log("[SkiGlueLoopVideo] RECORDING — real avatar, real loop collider, " +
                      CaptureFps + " fps -> " + _outputDirectory);
        }

        void Update()
        {
            if (!_recording || _avatar == null) return;
            ActivateThirdPerson();
            // Shift + Space is the authored ski-glue thrust language. Zero steering
            // means the surface, not hidden input assistance, owns the whole line.
            _avatar.SetExternalInput(Vector2.zero, true, true, false, 270f, 0f);
            _motor.moveInput = Vector2.zero;
            _motor.spaceHeld = true;
            _motor.skiHeld = true;
            for (int tick = 0; tick < 4; tick++)
                _motor.Tick(1f / 120f);
        }

        void LateUpdate()
        {
            if (!_recording || _motor == null || _camera == null) return;

            Vector3 playerLocal = _crown.InverseTransformPoint(
                _avatar.transform.position);
            if (playerLocal.y >= 63f) _reachedCrown = true;
            bool glued = _motor.GlueActive;
            if (glued)
            {
                _sawGlue = true;
                _glueFrames++;
            }
            else if (_sawGlue && _reachedCrown && _launchFrame < 0 &&
                     Vector3.Distance(playerLocal,
                         new Vector3(21.21f, 28.79f, -250f)) < 24f)
            {
                _launchFrame = _frame;
                Debug.Log("[SkiGlueLoopVideo] clean launch at frame " + _launchFrame +
                          ", speed=" + _motor.Speed.ToString("F2") + " m/s, local=" +
                          playerLocal.ToString("F2"));
            }

            _maxSpeed = Mathf.Max(_maxSpeed, _motor.Speed);
            _maxHeight = Mathf.Max(_maxHeight, _avatar.transform.position.y);
            PositionCamera();
            CaptureFrame();
            _frame++;

            bool tailComplete = _launchFrame >= 0 &&
                                _frame >= _launchFrame + LaunchTailFrames;
            if (tailComplete || _frame >= MaximumFrames)
                Finish();
        }

        void BuildCamera()
        {
            var go = new GameObject("__SkiGlueLoopVideoCamera");
            DontDestroyOnLoad(go);
            _camera = go.AddComponent<Camera>();
            _camera.enabled = false;
            _camera.fieldOfView = 48f;
            _camera.nearClipPlane = 0.1f;
            _camera.farClipPlane = 4000f;
            _camera.clearFlags = CameraClearFlags.Skybox;
            _camera.allowHDR = true;
            _camera.allowMSAA = true;
            _camera.cullingMask &= ~(1 << RiderReviewLayer);
            _target = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32)
            {
                name = "SkiGlueLoopVideoTarget",
                antiAliasing = 4
            };
            _target.Create();
            _readback = new Texture2D(Width, Height, TextureFormat.RGB24, false);

            _riderTarget = new RenderTexture(
                Width, Height, 24, RenderTextureFormat.ARGB32)
            {
                name = "SkiGlueLoopVideoRiderTarget",
                antiAliasing = 4
            };
            _riderTarget.Create();
            _riderReadback = new Texture2D(
                Width, Height, TextureFormat.RGBA32, false);

            var overlayGo = new GameObject("__SkiGlueLoopVideoRiderOverlayCamera");
            DontDestroyOnLoad(overlayGo);
            _riderOverlayCamera = overlayGo.AddComponent<Camera>();
            _riderOverlayCamera.enabled = false;
            _riderOverlayCamera.clearFlags = CameraClearFlags.SolidColor;
            _riderOverlayCamera.backgroundColor = Color.clear;
            _riderOverlayCamera.cullingMask = 1 << RiderReviewLayer;
            _riderOverlayCamera.nearClipPlane = _camera.nearClipPlane;
            _riderOverlayCamera.farClipPlane = _camera.farClipPlane;
            _riderOverlayCamera.allowHDR = _camera.allowHDR;
            _riderOverlayCamera.allowMSAA = _camera.allowMSAA;
        }

        void PositionCamera()
        {
            Vector3 playerLocal = _crown.InverseTransformPoint(_avatar.transform.position);
            Vector3 cameraLocal;
            Vector3 lookLocal;

            if (_frame < 45)
            {
                // Close tracking establishes the rider, deployed ski and approach.
                cameraLocal = new Vector3(
                    playerLocal.x + 6f, playerLocal.y + 15f, -335f);
                lookLocal = playerLocal + new Vector3(0f, 2.5f, 0f);
                _camera.fieldOfView = 48f;
            }
            else if (_launchFrame < 0)
            {
                // Clean side-on proof: the full loop remains in frame while the rider
                // is visibly attached through wall and ceiling.
                cameraLocal = new Vector3(0f, 50f, -325f);
                lookLocal = new Vector3(0f, 50f, -250f);
                _camera.fieldOfView = 52f;
            }
            else
            {
                // Tight launch follow shows the peel is a genuine open exit, not a cut.
                cameraLocal = playerLocal + new Vector3(8f, 7f, -55f);
                lookLocal = playerLocal + new Vector3(0f, 2f, 0f);
                _camera.fieldOfView = 44f;
            }

            _camera.transform.position = _crown.TransformPoint(cameraLocal);
            Vector3 lookWorld = _crown.TransformPoint(lookLocal);
            _camera.transform.rotation = Quaternion.LookRotation(
                (lookWorld - _camera.transform.position).normalized, _crown.up);
            _riderOverlayCamera.transform.SetPositionAndRotation(
                _camera.transform.position, _camera.transform.rotation);
            _riderOverlayCamera.fieldOfView = _camera.fieldOfView;
            _riderOverlayCamera.aspect = _camera.aspect;
        }

        void CaptureFrame()
        {
            RenderTexture previous = RenderTexture.active;
            _camera.targetTexture = _target;
            _camera.Render();
            RenderTexture.active = _target;
            _readback.ReadPixels(new Rect(0f, 0f, Width, Height), 0, 0, false);
            _readback.Apply(false, false);
            File.WriteAllBytes(Path.Combine(_outputDirectory,
                "frame_" + _frame.ToString("0000") + ".png"), _readback.EncodeToPNG());

            _riderOverlayCamera.targetTexture = _riderTarget;
            _riderOverlayCamera.Render();
            RenderTexture.active = _riderTarget;
            _riderReadback.ReadPixels(new Rect(0f, 0f, Width, Height), 0, 0, false);
            _riderReadback.Apply(false, false);
            File.WriteAllBytes(Path.Combine(_outputDirectory,
                "rider_" + _frame.ToString("0000") + ".png"),
                _riderReadback.EncodeToPNG());
            _camera.targetTexture = null;
            _riderOverlayCamera.targetTexture = null;
            RenderTexture.active = previous;
        }

        void ActivateThirdPerson()
        {
            if (_cameraMode != null && _setCameraMode != null)
                _setCameraMode.Invoke(_cameraMode, new object[] { true });
        }

        void Finish()
        {
            _recording = false;
            Time.captureFramerate = 0;
            _avatar?.ClearExternalInput();
            string verdict = _sawGlue && _launchFrame >= 0 ? "PASS" : "INCOMPLETE";
            Debug.Log("[SkiGlueLoopVideo] DONE " + verdict + " — frames=" + _frame +
                      ", gluedFrames=" + _glueFrames + ", launchFrame=" + _launchFrame +
                      ", maxSpeed=" + _maxSpeed.ToString("F2") + " m/s, maxY=" +
                      _maxHeight.ToString("F2") + ", output=" + _outputDirectory);
        }

        void Abort(string reason)
        {
            Time.captureFramerate = 0;
            Debug.LogError("[SkiGlueLoopVideo] ABORT — " + reason);
            enabled = false;
        }

        void OnDestroy()
        {
            Time.captureFramerate = 0;
            if (_target != null) _target.Release();
            if (_riderTarget != null) _riderTarget.Release();
            if (_readback != null) Destroy(_readback);
            if (_riderReadback != null) Destroy(_riderReadback);
        }

        static GameObject FindSceneObject(string objectName)
        {
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                Transform found = FindChild(root.transform, objectName);
                if (found != null) return found.gameObject;
            }
            return null;
        }

        static Transform FindChild(Transform root, string objectName)
        {
            if (root.name == objectName) return root;
            for (int i = 0; i < root.childCount; i++)
            {
                Transform found = FindChild(root.GetChild(i), objectName);
                if (found != null) return found;
            }
            return null;
        }
    }
}
