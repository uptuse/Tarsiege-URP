using System;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Records every production jetpack tier through the real pole solver, compound
    /// wing deployment, telescoping stages, actuators, and ski release/recovery path.
    /// Frames live outside Assets and are intended for direct ffmpeg review encoding.
    /// </summary>
    internal static class JetpackAnimationProofCapture
    {
        const string PlayerPath = "Assets/Resources/Prefabs/Player/Player.prefab";
        const string OutputRoot = "Artifacts/jet-hardware-v3/animation-proof";
        const int ProofLayer = 31;
        const int Width = 1280;
        const int Height = 720;
        const int Fps = 24;
        const float Duration = 8f;
        const float StageY = 10000f;

        static readonly BindingFlags PrivateInstance =
            BindingFlags.Instance | BindingFlags.NonPublic;

        static readonly FieldInfo SolverField = typeof(JetpackVisualController)
            .GetField("_solver", PrivateInstance);
        static readonly FieldInfo DeploymentField = typeof(JetpackVisualController)
            .GetField("_deployment", PrivateInstance);
        static readonly FieldInfo MotionCharacterField = typeof(JetpackVisualController)
            .GetField("_motionCharacter", PrivateInstance);
        static readonly FieldInfo MotionStateField = typeof(JetpackMotionState)
            .GetField("state", PrivateInstance);
        static readonly MethodInfo DriveTelescoping = typeof(JetpackVisualController)
            .GetMethod("DriveTelescopingDeployment", PrivateInstance);
        static readonly MethodInfo DriveWingRoll = typeof(JetpackVisualController)
            .GetMethod("DriveWingRoll", PrivateInstance);
        static readonly MethodInfo DriveSki = typeof(JetpackVisualController)
            .GetMethod("DriveSkiDeployment", PrivateInstance);
        static readonly FieldInfo AfterburnerField = typeof(JetpackVisualController)
            .GetField("_afterburnerBlend", PrivateInstance);
        static readonly MethodInfo DriveGroundEffect = typeof(JetpackVisualController)
            .GetMethod("DriveGroundEffect", PrivateInstance);
        static readonly MethodInfo DriveEnergyGauge = typeof(JetpackVisualController)
            .GetMethod("DriveEnergyGauge", PrivateInstance);
        static readonly MethodInfo DriveSkiStance = typeof(JetpackVisualController)
            .GetMethod("DriveSkiStance", PrivateInstance);
        static readonly MethodInfo SetEmission = typeof(JetpackVisualController)
            .GetMethod("SetEmission", PrivateInstance);
        static readonly FieldInfo ViewCameraField = typeof(JetpackVisualController)
            .GetField("_viewCamera", PrivateInstance);

        [MenuItem("Let Gravity Wait/Frame Flight/Capture Real Jetpack Animations")]
        internal static void Run()
        {
            ValidateBindings();
            EditorApplication.delayCall += CaptureAll;
            Debug.Log("[JetpackAnimationProof] Scheduled deterministic animation capture.");
        }

        static void CaptureAll()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPath);
            if (prefab == null)
                throw new InvalidOperationException("Missing production player: " + PlayerPath);

            Directory.CreateDirectory(OutputRoot);
            GameObject cameraGo = new GameObject("JetpackAnimationProofCamera")
                { hideFlags = HideFlags.HideAndDontSave };
            Camera camera = cameraGo.AddComponent<Camera>();
            camera.enabled = false;
            camera.fieldOfView = 34f;
            camera.aspect = Width / (float)Height;
            camera.nearClipPlane = .025f;
            camera.farClipPlane = 30f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(.012f, .018f, .032f, 1f);
            camera.allowHDR = true;
            camera.cullingMask = 1 << ProofLayer;
            // Code-created cameras default to renderPostProcessing = false; the
            // recording must include the sandbox bloom stack or every emissive
            // (nozzle throats, signal strips) reads flat and dark on video.
            var cameraData =
                UnityEngine.Rendering.Universal.CameraExtensions
                    .GetUniversalAdditionalCameraData(camera);
            cameraData.renderPostProcessing = true;

            GameObject key = CreateDirectional("JetpackAnimationKey", 2.15f,
                new Color(1f, .84f, .68f), new Vector3(32f, -35f, 0f));
            GameObject fill = CreateDirectional("JetpackAnimationFill", .92f,
                new Color(.38f, .60f, 1f), new Vector3(18f, 140f, 0f));
            GameObject rim = CreateDirectional("JetpackAnimationRim", 1.35f,
                new Color(.30f, .88f, 1f), new Vector3(20f, 205f, 0f));

            AmbientMode oldAmbientMode = RenderSettings.ambientMode;
            Color oldAmbientLight = RenderSettings.ambientLight;
            float oldAmbientIntensity = RenderSettings.ambientIntensity;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(.13f, .16f, .22f);
            RenderSettings.ambientIntensity = .68f;

            try
            {
                foreach (JetpackArmorTier tier in new[]
                {
                    JetpackArmorTier.Light,
                    JetpackArmorTier.Medium,
                    JetpackArmorTier.Heavy,
                })
                    CaptureTier(prefab, camera, tier);
            }
            finally
            {
                RenderSettings.ambientMode = oldAmbientMode;
                RenderSettings.ambientLight = oldAmbientLight;
                RenderSettings.ambientIntensity = oldAmbientIntensity;
                UnityEngine.Object.DestroyImmediate(cameraGo);
                UnityEngine.Object.DestroyImmediate(key);
                UnityEngine.Object.DestroyImmediate(fill);
                UnityEngine.Object.DestroyImmediate(rim);
            }

            AssetDatabase.Refresh();
            Debug.Log("[JetpackAnimationProof] PASS: recorded Light, Medium, and " +
                      "Heavy through production stow, arm, thrust, airbrake, ski, " +
                      "and recovery motion. Output: " + OutputRoot);
        }

        static void ValidateBindings()
        {
            if (SolverField == null || DeploymentField == null ||
                MotionCharacterField == null || MotionStateField == null ||
                DriveTelescoping == null || DriveWingRoll == null ||
                DriveSki == null || AfterburnerField == null ||
                DriveGroundEffect == null || DriveEnergyGauge == null ||
                DriveSkiStance == null ||
                SetEmission == null || ViewCameraField == null)
                throw new MissingMemberException(
                    "Jetpack animation proof bindings drifted from the production controller.");
        }

        static void CaptureTier(
            GameObject prefab, Camera camera, JetpackArmorTier tier)
        {
            string frameDir = Path.Combine(
                OutputRoot, tier.ToString().ToLowerInvariant(), "frames");
            if (Directory.Exists(frameDir)) Directory.Delete(frameDir, true);
            Directory.CreateDirectory(frameDir);

            GameObject player = UnityEngine.Object.Instantiate(prefab);
            player.name = "JetpackAnimationProof_" + tier;
            player.hideFlags = HideFlags.HideAndDontSave;
            player.transform.SetPositionAndRotation(
                new Vector3(0f, StageY, 0f), Quaternion.identity);
            SetLayerRecursively(player.transform, ProofLayer);

            // Physics-only stage floor: the ski board fits itself to ground
            // probes, so without terrain it hangs on the airborne fallback. The
            // camera culls to ProofLayer, so the Default-layer floor is probed
            // by GroundMask raycasts but never rendered.
            GameObject stageFloor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            stageFloor.name = "JetpackAnimationProofFloor";
            stageFloor.hideFlags = HideFlags.HideAndDontSave;
            stageFloor.transform.position = new Vector3(0f, StageY - 0.5f, 0f);
            stageFloor.transform.localScale = new Vector3(40f, 1f, 40f);
            Physics.SyncTransforms();

            var rt = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32)
                { antiAliasing = 4, hideFlags = HideFlags.HideAndDontSave };
            var image = new Texture2D(Width, Height, TextureFormat.RGB24, false)
                { hideFlags = HideFlags.HideAndDontSave };
            camera.targetTexture = rt;

            try
            {
                foreach (Camera embedded in player.GetComponentsInChildren<Camera>(true))
                    embedded.enabled = false;
                foreach (AudioSource source in player.GetComponentsInChildren<AudioSource>(true))
                    source.enabled = false;
                foreach (Collider collider in player.GetComponentsInChildren<Collider>(true))
                    collider.enabled = false;

                // The recording proves the LOD0 silhouette; production LOD
                // selection is covered by the budget test, not this camera.
                foreach (LODGroup lodGroup in player.GetComponentsInChildren<LODGroup>(true))
                    lodGroup.ForceLOD(0);

                Transform firstPerson = Find(player.transform, "FirstPersonRig");
                Transform thirdPerson = Find(player.transform, "ThirdPersonBody");
                if (firstPerson == null || thirdPerson == null)
                    throw new InvalidOperationException("Player presentation roots missing.");
                firstPerson.gameObject.SetActive(false);
                thirdPerson.gameObject.SetActive(true);
                Transform armorRoot = ActivateTier(thirdPerson, tier);
                HideWeapons(armorRoot);

                // Raw SampleAnimation applies each clip's root curves without the
                // animator's runtime root handling, displacing the whole body by
                // up to a metre per clip — which rendered a correctly grounded
                // ski board as "floating at the hips". Normalize per frame: plant
                // the lowest toe at stage level for grounded postures, and pin
                // the hips to their rest height for airborne ones.
                PlayerAvatar avatar = player.GetComponent<PlayerAvatar>();
                ArmorVisualController armor = player.GetComponent<ArmorVisualController>();
                JetpackVisualController controller =
                    player.GetComponent<JetpackVisualController>();
                JetpackMotionState motionState = player.GetComponent<JetpackMotionState>();
                if (controller == null || motionState == null)
                    throw new InvalidOperationException(
                        "Production player lacks jetpack motion components.");
                if (avatar != null) avatar.team = Team.Beta;
                if (armor != null) armor.ApplyTeamPaint();
                ArmorDefinition definition = Resources.Load<ArmorDefinition>(
                    TarsiegePaths.ArmorDir + tier);
                if (definition == null)
                    throw new InvalidOperationException("Missing armor definition: " + tier);
                controller.ApplyArmorProfile(definition);
                controller.RefreshTeamMaterials();
                // The scene's own MainCamera sits kilometres from the stage and
                // would resolve the wake quality to Culled, silencing every
                // particle system. The capture camera is the viewer here.
                ViewCameraField.SetValue(controller, camera);

                JetpackPoleSolver solver =
                    (JetpackPoleSolver)SolverField.GetValue(controller);
                if (solver == null)
                    throw new InvalidOperationException("Production pole solver did not bind.");
                float motionCharacter = (float)MotionCharacterField.GetValue(controller);
                Animator animator = armorRoot.GetComponentInChildren<Animator>(true);
                AnimationClip airborne = LoadClip("Jump--InAir");
                AnimationClip idle = LoadClip("Stand--Idle");
                Transform animRoot = animator != null ? animator.transform : null;
                Vector3 animRootRest = animRoot != null
                    ? animRoot.localPosition : Vector3.zero;
                Transform hips = animator != null
                    ? animator.GetBoneTransform(HumanBodyBones.Hips) : null;
                float hipsRestY = hips != null ? hips.position.y : 0f;

                GameObject labelGo = BuildLabel(tier);
                TextMesh label = labelGo.GetComponent<TextMesh>();
                // Hoisted out of the frame loop: the rig doesn't grow systems
                // mid-capture, and a per-frame recursive scan is pure waste.
                ParticleSystem[] particleSystems =
                    player.GetComponentsInChildren<ParticleSystem>(true);
                JetpackSkiElectricField electricField =
                    player.GetComponentInChildren<JetpackSkiElectricField>(true);
                int frameCount = Mathf.RoundToInt(Duration * Fps);
                float dt = 1f / Fps;
                JetpackPosture priorPosture = JetpackPosture.Stowed;
                JetpackPosture priorEnginePosture = JetpackPosture.Stowed;
                float postureElapsed = 0f;

                for (int frame = 0; frame < frameCount; frame++)
                {
                    float elapsed = frame * dt;
                    JetpackPosture posture = ResolvePosture(elapsed);
                    if (posture != priorPosture)
                    {
                        priorPosture = posture;
                        postureElapsed = 0f;
                    }
                    else postureElapsed += dt;

                    // Ski uses the grounded clip: the airborne clip tucks the feet
                    // to root+0.43 while the board rides at root-0.09, which
                    // rendered a correctly-placed board as "floating at the knees".
                    AnimationClip clip =
                        posture == JetpackPosture.Stowed ||
                        posture == JetpackPosture.Ski
                            ? idle
                            : airborne;
                    if (animator != null && clip != null)
                    {
                        float clipTime = clip.isLooping
                            ? elapsed % Mathf.Max(.01f, clip.length)
                            : Mathf.Min(elapsed, clip.length);
                        animRoot.localPosition = animRootRest;
                        clip.SampleAnimation(animator.gameObject, clipTime);
                        animator.Update(0f);
                        bool groundedPosture =
                            posture == JetpackPosture.Stowed ||
                            posture == JetpackPosture.Ski;
                        if (groundedPosture)
                        {
                            Transform leftToes = animator.GetBoneTransform(
                                HumanBodyBones.LeftToes);
                            Transform rightToes = animator.GetBoneTransform(
                                HumanBodyBones.RightToes);
                            float lowest = Mathf.Min(
                                leftToes != null
                                    ? leftToes.position.y : float.MaxValue,
                                rightToes != null
                                    ? rightToes.position.y : float.MaxValue);
                            if (lowest < float.MaxValue)
                                animRoot.position += Vector3.up *
                                    (player.transform.position.y + 0.02f - lowest);
                        }
                        else if (hips != null)
                        {
                            animRoot.position += Vector3.up *
                                (hipsRestY - hips.position.y);
                        }
                    }

                    JetpackMotionState.Snapshot motion =
                        BuildMotion(player.transform, tier, posture, postureElapsed, elapsed);
                    MotionStateField.SetValue(motionState, motion);
                    solver.Step(motion, motionCharacter, elapsed, dt);
                    DeploymentField.SetValue(controller, solver.Deployment);
                    DriveTelescoping.Invoke(controller, null);
                    DriveWingRoll.Invoke(controller, null);
                    DriveSki.Invoke(controller, new object[] { dt });
                    DriveSkiStance.Invoke(controller, new object[] { dt });
                    // The exhaust/wake block owns smoke, heat, landing beats.
                    // The stage player never translates, so world-space smoke
                    // would pool into fog: clear it when the engines cut.
                    bool engines = posture == JetpackPosture.Armed ||
                                   posture == JetpackPosture.Thrust ||
                                   posture == JetpackPosture.Airbrake;
                    bool justCut = !engines && posture != priorEnginePosture &&
                                   postureElapsed < dt * 1.5f;
                    SetEmission.Invoke(controller,
                        new object[] { engines, justCut });
                    if (justCut)
                        foreach (ParticleSystem system in particleSystems)
                            if (system != null && system.gameObject.activeInHierarchy)
                                system.Clear(false);
                    priorEnginePosture = posture;
                    // Drive the production nozzle-glow response so the recording
                    // shows the emissive throat breathing with thrust exactly as
                    // it does live (afterburner ramp + ground-proximity bloom).
                    // Airbrake is retro-thrust: the burner stays lit there too,
                    // which is also the posture whose bores face this orbit.
                    AfterburnerField.SetValue(controller,
                        posture == JetpackPosture.Thrust ||
                        posture == JetpackPosture.Airbrake
                            ? Mathf.Clamp01(postureElapsed * 2.2f)
                            : 0f);
                    DriveEnergyGauge.Invoke(controller, null);
                    DriveGroundEffect.Invoke(controller, new object[] { true });
                    // The ski electric field + rotor-blur disc live in LateUpdate,
                    // which never runs in edit mode — step them explicitly.
                    if (electricField != null) electricField.Tick(dt);

                    // Edit mode never advances particle systems on its own —
                    // step every live system so smoke, heat, and wash render.
                    foreach (ParticleSystem system in particleSystems)
                        if (system != null && system.gameObject.activeInHierarchy &&
                            system.isPlaying)
                            system.Simulate(dt, false, false, true);

                    PositionCamera(camera, player.transform, controller, elapsed);
                    PositionLabel(label, camera, tier, posture);
                    Capture(camera, rt, image,
                        Path.Combine(frameDir, "frame_" + frame.ToString("D4") + ".png"));
                }

                UnityEngine.Object.DestroyImmediate(labelGo);
            }
            finally
            {
                camera.targetTexture = null;
                rt.Release();
                UnityEngine.Object.DestroyImmediate(rt);
                UnityEngine.Object.DestroyImmediate(image);
                UnityEngine.Object.DestroyImmediate(player);
                UnityEngine.Object.DestroyImmediate(stageFloor);
            }
        }

        static JetpackPosture ResolvePosture(float time)
        {
            if (time < .75f) return JetpackPosture.Stowed;
            if (time < 2.00f) return JetpackPosture.Armed;
            if (time < 3.55f) return JetpackPosture.Thrust;
            if (time < 4.90f) return JetpackPosture.Airbrake;
            if (time < 6.35f) return JetpackPosture.Ski;
            return JetpackPosture.Stowed;
        }

        static JetpackMotionState.Snapshot BuildMotion(
            Transform player, JetpackArmorTier tier, JetpackPosture posture,
            float postureElapsed, float elapsed)
        {
            float speed = tier == JetpackArmorTier.Light ? 32f :
                tier == JetpackArmorTier.Medium ? 28f : 23f;
            Vector3 localVelocity = Vector3.zero;
            Vector3 localAccel = Vector3.zero;
            bool grounded = posture == JetpackPosture.Stowed ||
                            posture == JetpackPosture.Ski;
            bool fly = posture == JetpackPosture.Thrust;
            bool dive = posture == JetpackPosture.Airbrake;
            bool drift = posture == JetpackPosture.Ski;

            // Gameplay-scale direction changes: a lateral weave at real strafe
            // speeds during thrust, a hard closing decel during airbrake, and a
            // carve slalom during ski, so the recording exercises the solver's
            // directional response instead of hiding it behind gentle motion.
            if (posture == JetpackPosture.Armed)
                localVelocity = new Vector3(0f, 1.5f, speed * .30f);
            else if (posture == JetpackPosture.Thrust)
            {
                localVelocity = new Vector3(
                    Mathf.Sin(elapsed * 1.3f) * 18f, 5f, speed);
                localAccel = new Vector3(
                    Mathf.Cos(elapsed * 1.3f) * 26f, 14f, 1.5f);
            }
            else if (posture == JetpackPosture.Airbrake)
            {
                localVelocity = new Vector3(
                    Mathf.Sin(elapsed * 1.7f) * 8f, -18f, speed * .82f);
                localAccel = new Vector3(
                    Mathf.Sin(elapsed * 1.7f) * 10f, -7f, -26f);
            }
            else if (posture == JetpackPosture.Ski)
            {
                localVelocity = new Vector3(3f, 0f, speed * 1.08f);
                localAccel = new Vector3(
                    Mathf.Sin(elapsed * 1.6f) * 30f, 0f, 0f);
            }

            float proximity = posture == JetpackPosture.Ski ? 0.85f :
                posture == JetpackPosture.Thrust ? 0.18f : 0f;
            var nozzleProx = new float[6];
            var nozzleHits = new bool[6];
            for (int i = 0; i < nozzleProx.Length; i++)
            {
                nozzleProx[i] = proximity;
                nozzleHits[i] = posture == JetpackPosture.Ski;
            }

            return new JetpackMotionState.Snapshot
            {
                nozzleGroundProx = nozzleProx,
                nozzleGroundHits = nozzleHits,
                worldPosition = player.position,
                worldVelocity = player.TransformDirection(localVelocity),
                frameDisplacement = Vector3.zero,
                speed = localVelocity.magnitude,
                localVelocity = localVelocity,
                localAccel = localAccel,
                jerk = Vector3.zero,
                speed01 = Mathf.Clamp01(localVelocity.magnitude / 45f),
                carve = localAccel.x,
                verticalLoad = localAccel.y,
                grounded = grounded,
                diveActive = dive,
                driftActive = drift,
                flyActive = fly,
                isAlive = true,
                inVehicle = false,
                team = Team.Beta,
                energy01 = 1f,
                health01 = 1f,
                posture = posture,
                postureBlend = Mathf.Clamp01(postureElapsed / .40f),
            };
        }

        static void PositionCamera(
            Camera camera, Transform player,
            JetpackVisualController controller, float elapsed)
        {
            // Frame the live rendered bounds of the active jet rig so the pack —
            // the subject under review — fills the shot through every posture,
            // instead of a fixed chest offset that left it small and low.
            Bounds bounds = default;
            bool hasBounds = false;
            foreach (Renderer renderer in controller.JetpackRoot
                         .GetComponentsInChildren<Renderer>(false))
            {
                // Solid geometry only: particle and trail renderers report
                // origin-anchored or empty bounds that would drag the frame
                // toward world zero while the stage sits at +10000.
                if (!renderer.enabled) continue;
                if (!(renderer is MeshRenderer) &&
                    !(renderer is SkinnedMeshRenderer)) continue;
                if (!hasBounds) { bounds = renderer.bounds; hasBounds = true; }
                else bounds.Encapsulate(renderer.bounds);
            }
            // During ski the story is at the feet: pull the board and its film
            // into frame so the runners and ground contact are actually visible
            // instead of cropping at mid-thigh.
            if (controller.SkiDeployment01 > 0.05f)
            {
                var skiBounds = new Bounds(
                    controller.SkiBoardCenter,
                    Vector3.one * (controller.SkiBoardRadius * 1.6f));
                if (hasBounds) bounds.Encapsulate(skiBounds);
                else { bounds = skiBounds; hasBounds = true; }
            }
            Vector3 focus = hasBounds
                ? bounds.center
                : player.position + Vector3.up * 1.14f;
            float radius = hasBounds
                ? Mathf.Max(bounds.extents.magnitude, 0.30f)
                : 0.60f;
            float phase = Mathf.Clamp01(elapsed / Duration);
            float yaw = Mathf.Sin(phase * Mathf.PI) * 27f;
            float distance = radius * 2.85f;
            Vector3 rear = Quaternion.AngleAxis(yaw, Vector3.up) *
                           new Vector3(0f, radius * .22f, -distance);
            camera.transform.position = focus + rear;
            camera.transform.LookAt(focus, Vector3.up);
        }

        static GameObject BuildLabel(JetpackArmorTier tier)
        {
            GameObject go = new GameObject("JetpackAnimationLabel_" + tier)
                { hideFlags = HideFlags.HideAndDontSave, layer = ProofLayer };
            TextMesh label = go.AddComponent<TextMesh>();
            label.anchor = TextAnchor.UpperLeft;
            label.alignment = TextAlignment.Left;
            label.fontSize = 72;
            label.characterSize = .010f;
            label.color = Color.white;
            return go;
        }

        static void PositionLabel(
            TextMesh label, Camera camera, JetpackArmorTier tier,
            JetpackPosture posture)
        {
            label.text = tier.ToString().ToUpperInvariant() + "  •  " +
                         posture.ToString().ToUpperInvariant();
            label.transform.position = camera.ViewportToWorldPoint(
                new Vector3(.035f, .95f, 1.25f));
            label.transform.rotation = camera.transform.rotation;
        }

        static AnimationClip LoadClip(string name)
        {
            string path = CharacterPaths.TpClipDir + name + ".anim.fbx";
            return AssetDatabase.LoadAllAssetsAtPath(path)
                .OfType<AnimationClip>()
                .FirstOrDefault(value => !value.name.StartsWith("__preview__"));
        }

        static void Capture(
            Camera camera, RenderTexture rt, Texture2D image, string path)
        {
            camera.Render();
            RenderTexture previous = RenderTexture.active;
            RenderTexture.active = rt;
            image.ReadPixels(new Rect(0, 0, Width, Height), 0, 0, false);
            image.Apply(false, false);
            RenderTexture.active = previous;
            File.WriteAllBytes(path, image.EncodeToPNG());
        }

        static Transform ActivateTier(Transform root, JetpackArmorTier tier)
        {
            Transform selected = null;
            foreach (Transform child in root)
                if (child.name.StartsWith("TIER_", StringComparison.Ordinal))
                {
                    bool active = child.name == "TIER_" + tier;
                    child.gameObject.SetActive(active);
                    if (active) selected = child;
                }
            return selected ?? throw new InvalidOperationException("Missing TIER_" + tier);
        }

        static void HideWeapons(Transform tier)
        {
            Transform socket = Find(tier, "WeaponSocket_R");
            if (socket == null) return;
            foreach (Transform child in socket)
                if (child.name.StartsWith("W3P_", StringComparison.Ordinal))
                    child.gameObject.SetActive(false);
        }

        static Transform Find(Transform root, string name)
        {
            foreach (Transform value in root.GetComponentsInChildren<Transform>(true))
                if (value.name == name) return value;
            return null;
        }

        static GameObject CreateDirectional(
            string name, float intensity, Color color, Vector3 rotation)
        {
            GameObject go = new GameObject(name)
                { hideFlags = HideFlags.HideAndDontSave };
            Light light = go.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = intensity;
            light.color = color;
            light.shadows = LightShadows.Soft;
            go.transform.rotation = Quaternion.Euler(rotation);
            return go;
        }

        static void SetLayerRecursively(Transform root, int layer)
        {
            root.gameObject.layer = layer;
            foreach (Transform child in root)
                SetLayerRecursively(child, layer);
        }
    }
}
