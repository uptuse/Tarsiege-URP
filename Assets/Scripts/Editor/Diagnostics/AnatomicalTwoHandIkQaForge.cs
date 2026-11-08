using System.Text;
using System.IO;
using System;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Animations.Rigging;
using Tarsiege.Diagnostics;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Builds the second-pass two-hand QA set. Unlike the attachment-only proof, this
    /// set explicitly authors weapon axes, body-side shoulders, elbow poles, and palm
    /// rotations per weapon. It remains isolated from the shipping player prefab.
    /// </summary>
    internal static class AnatomicalTwoHandIkQaForge
    {
        const string SourceArmsPath =
            "Assets/Resources/Prefabs/Character/TerraformerArms_1P.prefab";
        const string OutputFolder = "Assets/Diagnostics/Hands/AnatomicalQA";
        const string ControllerPath = OutputFolder + "/AnatomicalTwoHandIK.controller";
        const string SceneFolder = "Assets/Scenes/Diagnostics";
        internal const string ScenePath = SceneFolder + "/AnatomicalTwoHandIK_QA.unity";

        sealed class Pose
        {
            public string id;
            public string label;
            public Vector3 axisEuler;
            public Vector3 axisPostEuler;
            public Vector3 gunPosition;
            public Vector3 gunEuler = new Vector3(-4f, -24f, 2f);
            public float screenRoll;
            public float displayLength;
            public Vector3 rightPalmEuler;
            public Vector3 leftPalmEuler = new Vector3(-26f, 180f, -10f);
                        public bool explicitRightTarget;
            public Vector3 rightTargetPosition;
public Vector3 rightTargetOffset;
            public Vector3 leftTargetOffset;
            public bool explicitLeftTarget;
            public Vector3 leftTargetPosition;
            public Vector3 rightElbowOffset = new Vector3(.17f, -.18f, .02f);
            public Vector3 leftElbowOffset = new Vector3(-.16f, -.18f, .02f);
        }

        // Corrections are post-multiplied in the source gun's local space. The three
        // replacement models below arrived with inconsistent forward/up conventions:
        // MGL and Cybertron length ran vertically; the heavy rifle faced backward; the
        // Nemesis rifle needed both forward and up inverted to expose its full body.
        static readonly Pose[] Poses =
        {
            new Pose { id="gun_spinfusor", label="Spinfusor",
                gunPosition=new Vector3(.15f,-.13f,.52f), displayLength=.92f,
                explicitLeftTarget=true,
                leftTargetPosition=new Vector3(-.09f,-.16f,.52f) },
            new Pose { id="gun_grenade", label="Grenade Launcher",
                axisEuler=new Vector3(-90f,0f,0f),
                gunPosition=new Vector3(.16f,-.18f,.53f),
                gunEuler=new Vector3(-4f,-35f,2f), displayLength=.55f,
                explicitLeftTarget=true,
                leftTargetPosition=new Vector3(0f,-.14f,.50f) },
            new Pose { id="gun_plasma", label="Plasma",
                gunPosition=new Vector3(.15f,-.13f,.54f), displayLength=.90f,
                explicitLeftTarget=true,
                leftTargetPosition=new Vector3(-.09f,-.14f,.52f) },
            new Pose { id="gun_laser", label="Laser Rifle",
                axisEuler=Vector3.zero,
                gunPosition=new Vector3(.15f,-.14f,.54f),
                gunEuler=new Vector3(-3f,-28f,1f), displayLength=.78f,
                explicitLeftTarget=true,
                leftTargetPosition=new Vector3(-.08f,-.17f,.53f) },
            new Pose { id="gun_mortar", label="Mortar",
                axisEuler=new Vector3(90f,0f,0f),
                axisPostEuler=new Vector3(0f,180f,0f),
                gunPosition=new Vector3(.16f,-.10f,.54f),
                gunEuler=new Vector3(-6f,-80f,2f), screenRoll=90f,
                displayLength=.44f,
                explicitRightTarget=true,
                rightTargetPosition=new Vector3(.18f,-.16f,.54f),
                leftPalmEuler=new Vector3(-88f,0f,172f),
                explicitLeftTarget=true,
                leftTargetPosition=new Vector3(0f,-.08f,.47f),
                rightElbowOffset=new Vector3(.18f,-.18f,.02f),
                leftElbowOffset=new Vector3(-.20f,-.14f,.04f) },
            new Pose { id="gun_chaingun", label="Chaingun",
                axisEuler=new Vector3(0f,180f,0f),
                gunPosition=new Vector3(.13f,-.17f,.54f),
                gunEuler=new Vector3(-4f,-32f,2f), displayLength=.60f,
                explicitLeftTarget=true,
                leftTargetPosition=new Vector3(-.08f,-.17f,.53f) },
            new Pose { id="gun_blaster", label="Blaster",
                gunPosition=new Vector3(.15f,-.13f,.52f), displayLength=.86f,
                explicitLeftTarget=true,
                leftTargetPosition=new Vector3(-.06f,-.16f,.52f) },
        };

        [MenuItem("Let Gravity Wait/Diagnostics/Build Anatomical Two-Hand IK QA Set")]
        internal static void Run()
        {
            EnsureFolder(OutputFolder);
            EnsureFolder(SceneFolder);

            foreach (Pose pose in Poses)
            {
                GameObject root = BuildPrefabRoot(pose);
                try
                {
                    PrefabUtility.SaveAsPrefabAsset(root, PrefabPath(pose));
                }
                finally { UnityEngine.Object.DestroyImmediate(root); }
            }

            BuildScene();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[AnatomicalTwoHandIK] Built " + Poses.Length +
                      " isolated body-side pose prefabs and " + ScenePath + ".");
        }

        static string PrefabPath(Pose pose) => OutputFolder + "/QA_" + pose.id + ".prefab";

        static GameObject BuildPrefabRoot(Pose pose)
        {
            GameObject source = PrefabUtility.LoadPrefabContents(SourceArmsPath);
            try
            {
                Transform sourceArms = source.transform.Find("TIER_Light/Arms");
                Transform sourceSocket = sourceArms != null
                    ? sourceArms.Find("ViewmodelSocket") : null;
                Transform sourceGun = sourceSocket != null
                    ? sourceSocket.Find("VM_" + pose.id) : null;
                WeaponPresentation sourcePresentation = sourceGun != null
                    ? sourceGun.GetComponent<WeaponPresentation>() : null;
                if (sourceArms == null || sourceGun == null || sourcePresentation == null ||
                    sourcePresentation.gripR == null || sourcePresentation.gripL == null)
                    throw new InvalidOperationException(pose.label + " donor or grips are missing.");

                var root = new GameObject("AnatomicalQA_" + pose.id);
                var armsMount = new GameObject("ArmsMount");
                armsMount.transform.SetParent(root.transform, false);
                // The neutral Animator restores this donor to shoulders centered at
                // (-.012, .390, -.422) in camera space when Play Mode begins. Parent
                // placement survives that reset and moves the pair to the authored
                // body line centered at (0, -.305, .055).
                armsMount.transform.localPosition = new Vector3(.012f, -.695f, .477f);

                GameObject arms = UnityEngine.Object.Instantiate(sourceArms.gameObject);
                arms.name = "NeutralArms";
                arms.transform.SetParent(armsMount.transform, false);
                arms.SetActive(true);
                StripLayeredArmSystem(arms);

                Animator animator = arms.GetComponent<Animator>();
                if (animator == null || !animator.isHuman)
                    throw new InvalidOperationException("The Light arms donor is not humanoid.");
                animator.runtimeAnimatorController = NeutralController();
                animator.applyRootMotion = false;
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

                Transform rightUpper = Bone(animator, HumanBodyBones.RightUpperArm);
                Transform rightLower = Bone(animator, HumanBodyBones.RightLowerArm);
                Transform rightHand = Bone(animator, HumanBodyBones.RightHand);
                Transform leftUpper = Bone(animator, HumanBodyBones.LeftUpperArm);
                Transform leftLower = Bone(animator, HumanBodyBones.LeftLowerArm);
                Transform leftHand = Bone(animator, HumanBodyBones.LeftHand);

                var gunAnchor = new GameObject("CameraOwnedGun");
                gunAnchor.transform.SetParent(root.transform, false);

                GameObject gun = UnityEngine.Object.Instantiate(sourceGun.gameObject);
                gun.name = pose.label;
                gun.transform.SetParent(gunAnchor.transform, false);
                gun.transform.localPosition = pose.gunPosition;
                gun.transform.localRotation = Quaternion.AngleAxis(
                                                  pose.screenRoll, Vector3.forward) *
                                              Quaternion.Euler(pose.gunEuler) *
                                              Quaternion.Euler(pose.axisEuler) *
                                              Quaternion.Euler(pose.axisPostEuler);
                gun.SetActive(true);
                StripGunBehaviours(gun);
                ScaleToDisplayLength(root.transform, gun.transform, pose.displayLength);

                Transform gripR = FindNamed(gun.transform, "Grip_R");
                Transform gripL = FindNamed(gun.transform, "Grip_L");
                if (gripR == null || gripL == null)
                    throw new InvalidOperationException(pose.label + " lost grip markers.");

                Transform rightTarget;
                if (pose.explicitRightTarget)
                {
                    rightTarget = new GameObject("RightHandTarget").transform;
                    rightTarget.SetParent(gunAnchor.transform, false);
                    rightTarget.localPosition = pose.rightTargetPosition;
                    rightTarget.rotation = gripR.rotation *
                                           Quaternion.Euler(pose.rightPalmEuler);
                }
                else
                {
                    rightTarget = TargetAtGrip(gripR, "RightHandTarget",
                        pose.rightTargetOffset, Quaternion.Euler(pose.rightPalmEuler));
                }
                Transform leftTarget;
                if (pose.explicitLeftTarget)
                {
                    leftTarget = new GameObject("LeftHandTarget").transform;
                    leftTarget.SetParent(gunAnchor.transform, false);
                    leftTarget.localPosition = pose.leftTargetPosition;
                    leftTarget.localRotation = gun.transform.localRotation *
                                               Quaternion.Euler(pose.leftPalmEuler);
                }
                else
                {
                    leftTarget = TargetAtGrip(gripL, "LeftHandTarget",
                        pose.leftTargetOffset, Quaternion.Euler(pose.leftPalmEuler));
                }
                                arms.AddComponent<StaticGripPoseKeeper>();
BakeStaticGrip(animator);

                var targets = new GameObject("IKTargets");
                targets.transform.SetParent(root.transform, false);
                Transform rightHint = CreateHint(targets.transform, "RightElbowHint",
                    rightUpper.position, rightTarget.position, pose.rightElbowOffset);
                Transform leftHint = CreateHint(targets.transform, "LeftElbowHint",
                    leftUpper.position, leftTarget.position, pose.leftElbowOffset);

                var rigObject = new GameObject("StockTwoBoneRig");
                rigObject.transform.SetParent(arms.transform, false);
                Rig rig = rigObject.AddComponent<Rig>();
                AddConstraint(rigObject.transform, "RightArmIK", rightUpper, rightLower,
                    rightHand, rightTarget, rightHint);
                AddConstraint(rigObject.transform, "LeftArmIK", leftUpper, leftLower,
                    leftHand, leftTarget, leftHint);
                RigBuilder builder = arms.AddComponent<RigBuilder>();
                builder.layers.Add(new RigLayer(rig, true));

                SetLayerRecursive(root.transform, 0);
                DisableShadows(root);
                return root;
            }
            finally { PrefabUtility.UnloadPrefabContents(source); }
        }

        static Transform Bone(Animator animator, HumanBodyBones bone)
        {
            Transform result = animator.GetBoneTransform(bone);
            if (result == null) throw new InvalidOperationException("Missing bone " + bone);
            return result;
        }

        static void ScaleToDisplayLength(Transform space, Transform gun, float length)
        {
            if (!TryBounds(space, gun, out Bounds bounds)) return;
            float current = Mathf.Max(bounds.size.x, Mathf.Max(bounds.size.y, bounds.size.z));
            if (current > 1e-5f) gun.localScale *= length / current;
        }

        static bool TryBounds(Transform space, Transform root, out Bounds bounds)
        {
            bool found = false;
            bounds = default;
            foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
            {
                Bounds local = renderer.localBounds;
                for (int x = -1; x <= 1; x += 2)
                for (int y = -1; y <= 1; y += 2)
                for (int z = -1; z <= 1; z += 2)
                {
                    Vector3 point = local.center + Vector3.Scale(local.extents,
                        new Vector3(x, y, z));
                    point = space.InverseTransformPoint(renderer.transform.TransformPoint(point));
                    if (!found) { bounds = new Bounds(point, Vector3.zero); found = true; }
                    else bounds.Encapsulate(point);
                }
            }
            return found;
        }

        static void StripLayeredArmSystem(GameObject arms)
        {
            foreach (FirstPersonArmPresentation component in
                     arms.GetComponents<FirstPersonArmPresentation>())
                UnityEngine.Object.DestroyImmediate(component);
            foreach (RigBuilder component in arms.GetComponents<RigBuilder>())
                UnityEngine.Object.DestroyImmediate(component);
            Transform oldRig = arms.transform.Find("CharacterRig");
            if (oldRig != null) UnityEngine.Object.DestroyImmediate(oldRig.gameObject);
            Transform socket = arms.transform.Find("ViewmodelSocket");
            if (socket != null) UnityEngine.Object.DestroyImmediate(socket.gameObject);
        }

        static void StripGunBehaviours(GameObject gun)
        {
            foreach (MonoBehaviour component in gun.GetComponentsInChildren<MonoBehaviour>(true))
                UnityEngine.Object.DestroyImmediate(component);
            foreach (Animation component in gun.GetComponentsInChildren<Animation>(true))
                UnityEngine.Object.DestroyImmediate(component);
            foreach (Animator component in gun.GetComponentsInChildren<Animator>(true))
                UnityEngine.Object.DestroyImmediate(component);
        }

        static Transform TargetAtGrip(Transform grip, string name, Vector3 position,
                                      Quaternion rotation)
        {
            var target = new GameObject(name).transform;
            target.SetParent(grip, false);
            target.localPosition = position;
            target.localRotation = rotation;
            return target;
        }

        static Transform CreateHint(Transform parent, string name, Vector3 shoulder,
                                    Vector3 target, Vector3 cameraOffset)
        {
            var hint = new GameObject(name).transform;
            hint.SetParent(parent, false);
            hint.position = Vector3.Lerp(shoulder, target, .48f) + cameraOffset;
            return hint;
        }

        static void AddConstraint(Transform parent, string name, Transform upper,
                                  Transform lower, Transform hand, Transform target,
                                  Transform hint)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            TwoBoneIKConstraint constraint = go.AddComponent<TwoBoneIKConstraint>();
            TwoBoneIKConstraintData data = constraint.data;
            data.root = upper;
            data.mid = lower;
            data.tip = hand;
            data.target = target;
            data.hint = hint;
            data.targetPositionWeight = 1f;
            data.targetRotationWeight = 1f;
            data.hintWeight = 1f;
            constraint.data = data;
            constraint.weight = 1f;
        }

        static RuntimeAnimatorController NeutralController()
        {
            AnimatorController controller =
                AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
            return controller != null
                ? controller
                : AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
        }

        static void BakeStaticGrip(Animator animator)
        {
            HumanBodyBones[] right =
            {
                HumanBodyBones.RightIndexProximal, HumanBodyBones.RightIndexIntermediate,
                HumanBodyBones.RightIndexDistal, HumanBodyBones.RightMiddleProximal,
                HumanBodyBones.RightMiddleIntermediate, HumanBodyBones.RightMiddleDistal,
                HumanBodyBones.RightRingProximal, HumanBodyBones.RightRingIntermediate,
                HumanBodyBones.RightRingDistal, HumanBodyBones.RightLittleProximal,
                HumanBodyBones.RightLittleIntermediate, HumanBodyBones.RightLittleDistal,
                HumanBodyBones.RightThumbProximal, HumanBodyBones.RightThumbIntermediate,
                HumanBodyBones.RightThumbDistal,
            };
            HumanBodyBones[] left =
            {
                HumanBodyBones.LeftIndexProximal, HumanBodyBones.LeftIndexIntermediate,
                HumanBodyBones.LeftIndexDistal, HumanBodyBones.LeftMiddleProximal,
                HumanBodyBones.LeftMiddleIntermediate, HumanBodyBones.LeftMiddleDistal,
                HumanBodyBones.LeftRingProximal, HumanBodyBones.LeftRingIntermediate,
                HumanBodyBones.LeftRingDistal, HumanBodyBones.LeftLittleProximal,
                HumanBodyBones.LeftLittleIntermediate, HumanBodyBones.LeftLittleDistal,
                HumanBodyBones.LeftThumbProximal, HumanBodyBones.LeftThumbIntermediate,
                HumanBodyBones.LeftThumbDistal,
            };
            Curl(animator, right, 68f, 32f);
            Curl(animator, left, 68f, 32f);
        }

        static void Curl(Animator animator, HumanBodyBones[] bones,
                         float fingerDegrees, float thumbDegrees)
        {
            for (int i = 0; i < bones.Length; i++)
            {
                Transform joint = animator.GetBoneTransform(bones[i]);
                if (joint == null) continue;
                float degrees = i >= 12 ? thumbDegrees : fingerDegrees;
                joint.localRotation *= Quaternion.AngleAxis(degrees, Vector3.back);
            }
        }

        static void BuildScene()
        {
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,
                                                      NewSceneMode.Single);
            var cameraObject = new GameObject("PoseQACamera");
            cameraObject.tag = "MainCamera";
            Camera camera = cameraObject.AddComponent<Camera>();
            camera.fieldOfView = 50f;
            camera.nearClipPlane = .01f;
            camera.farClipPlane = 100f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(.018f, .025f, .04f, 1f);

            GameObject firstInstance = null;
            for (int i = 0; i < Poses.Length; i++)
            {
                GameObject prefab =
                    AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath(Poses[i]));
                GameObject instance =
                    (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
                instance.name = "QA_" + Poses[i].id;
                instance.transform.SetParent(cameraObject.transform, false);
                instance.transform.localPosition = new Vector3(i * 100f, 0f, 0f);
                if (i == 0) firstInstance = instance;
            }

            var keyObject = new GameObject("KeyLight");
            Light key = keyObject.AddComponent<Light>();
            key.type = LightType.Directional;
            key.intensity = 5.4f;
            key.color = new Color(1f, .94f, .86f);
            keyObject.transform.rotation = Quaternion.Euler(34f, -38f, 0f);

            var fillObject = new GameObject("FillLight");
            Light fill = fillObject.AddComponent<Light>();
            fill.type = LightType.Directional;
            fill.intensity = 2.7f;
            fill.color = new Color(.58f, .72f, 1f);
            fillObject.transform.rotation = Quaternion.Euler(18f, 142f, 0f);

            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(.38f, .42f, .52f);
            EditorSceneManager.SaveScene(scene, ScenePath);
            Selection.activeGameObject = firstInstance;
        }

        static Transform FindNamed(Transform root, string name)
        {
            foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
                if (child.name == name) return child;
            return null;
        }

        static void DisableShadows(GameObject root)
        {
            foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
            {
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
            }
        }

        static void SetLayerRecursive(Transform root, int layer)
        {
            root.gameObject.layer = layer;
            foreach (Transform child in root) SetLayerRecursive(child, layer);
        }

        static void EnsureFolder(string path)
        {
            string[] parts = path.Split('/');
            string current = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = current + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next))
                    AssetDatabase.CreateFolder(current, parts[i]);
                current = next;
            }
        }
    

[MenuItem("Let Gravity Wait/Diagnostics/Capture Anatomical QA Frame")]
        internal static void CaptureCurrentFrame()
        {
            Camera camera = Camera.main;
            if (camera == null)
                throw new InvalidOperationException("Anatomical QA camera is missing.");

            const int width = 1280;
            const int height = 720;
            RenderTexture previousActive = RenderTexture.active;
            RenderTexture previousTarget = camera.targetTexture;
            var target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            var texture = new Texture2D(width, height, TextureFormat.RGB24, false);
            try
            {
                camera.targetTexture = target;
                camera.Render();
                RenderTexture.active = target;
                texture.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                texture.Apply(false, false);

                string folder = Path.GetFullPath("Captures/AnatomicalTwoHandIK_QA/Review");
                Directory.CreateDirectory(folder);
                string path = Path.Combine(folder, "current_frame.png");
                File.WriteAllBytes(path, texture.EncodeToPNG());
                Debug.Log("[AnatomicalTwoHandIK] Captured " + path);
            }
            finally
            {
                camera.targetTexture = previousTarget;
                RenderTexture.active = previousActive;
                UnityEngine.Object.DestroyImmediate(texture);
                UnityEngine.Object.DestroyImmediate(target);
            }
        }


[MenuItem("Let Gravity Wait/Diagnostics/Record Anatomical QA Motion")]
        internal static void RecordMotion()
        {
            if (!EditorApplication.isPlaying)
                throw new InvalidOperationException("Enter Play Mode before recording.");

            Camera camera = Camera.main;
            if (camera == null)
                throw new InvalidOperationException("Anatomical QA camera is missing.");

            const int width = 1280;
            const int height = 720;
            const int frameCount = 60;
            const float deltaTime = 1f / 30f;
            string rootFolder =
                Path.GetFullPath("Captures/AnatomicalTwoHandIK_QA/MotionFrames_v4");
            Directory.CreateDirectory(rootFolder);

            var roots = new GameObject[Poses.Length];
            var originalRootPositions = new Vector3[Poses.Length];
            for (int i = 0; i < Poses.Length; i++)
            {
                Transform child = camera.transform.Find("QA_" + Poses[i].id);
                if (child == null)
                    throw new InvalidOperationException("Missing QA root for " + Poses[i].label);
                roots[i] = child.gameObject;
                originalRootPositions[i] = child.localPosition;
                child.localPosition = new Vector3((i + 1) * 100f, 0f, 0f);
            }

            RenderTexture previousActive = RenderTexture.active;
            RenderTexture previousTarget = camera.targetTexture;
            var target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            var texture = new Texture2D(width, height, TextureFormat.RGB24, false);
            var metrics = new StringBuilder();
            try
            {
                camera.targetTexture = target;
                for (int i = 0; i < Poses.Length; i++)
                {
                    Pose pose = Poses[i];
                    GameObject root = roots[i];
                    root.transform.localPosition = Vector3.zero;

                    Transform anchor = FindNamed(root.transform, "CameraOwnedGun");
                    Transform rightTarget = FindNamed(root.transform, "RightHandTarget");
                    Transform leftTarget = FindNamed(root.transform, "LeftHandTarget");
                    Animator animator = root.GetComponentInChildren<Animator>();
                    RigBuilder builder = root.GetComponentInChildren<RigBuilder>();
                    StaticGripPoseKeeper keeper =
                        root.GetComponentInChildren<StaticGripPoseKeeper>();
                    if (anchor == null || rightTarget == null || leftTarget == null ||
                        animator == null || builder == null || keeper == null)
                        throw new InvalidOperationException("Incomplete QA rig for " + pose.label);

                    Transform rightHand =
                        animator.GetBoneTransform(HumanBodyBones.RightHand);
                    Transform leftHand =
                        animator.GetBoneTransform(HumanBodyBones.LeftHand);
                    Vector3 basePosition = anchor.localPosition;
                    Quaternion baseRotation = anchor.localRotation;
                    float motionScale =
                        pose.id == "gun_grenade" ? .30f :
                        pose.id == "gun_plasma" ? .55f :
                        pose.id == "gun_mortar" ? .55f :
                        pose.id == "gun_blaster" ? .55f : .75f;
                    float maxRightError = 0f;
                    float maxLeftError = 0f;
                    string folder = Path.Combine(rootFolder, pose.id);
                    Directory.CreateDirectory(folder);

                    for (int frame = 0; frame < frameCount; frame++)
                    {
                        float phase = frame * Mathf.PI * 2f / frameCount;
                        anchor.localPosition = basePosition + motionScale *
                            new Vector3(Mathf.Sin(phase) * .026f,
                                Mathf.Sin(phase * 2f) * .015f,
                                Mathf.Cos(phase) * .010f);
                        anchor.localRotation = baseRotation * Quaternion.Euler(
                            Mathf.Sin(phase * 1.3f) * 2.5f * motionScale,
                            Mathf.Cos(phase) * 5.5f * motionScale,
                            Mathf.Sin(phase * .7f) * 3f * motionScale);

                        builder.Evaluate(deltaTime);
                        keeper.ApplyNow();
                        maxRightError = Mathf.Max(maxRightError,
                            Vector3.Distance(rightHand.position, rightTarget.position));
                        maxLeftError = Mathf.Max(maxLeftError,
                            Vector3.Distance(leftHand.position, leftTarget.position));

                        camera.Render();
                        RenderTexture.active = target;
                        texture.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                        texture.Apply(false, false);
                        string framePath = Path.Combine(folder,
                            "frame_" + frame.ToString("D4") + ".png");
                        File.WriteAllBytes(framePath, texture.EncodeToPNG());
                    }

                    anchor.localPosition = basePosition;
                    anchor.localRotation = baseRotation;
                    root.transform.localPosition = new Vector3((i + 1) * 100f, 0f, 0f);
                    metrics.AppendLine(pose.label +
                        "|maxRight=" + maxRightError.ToString("F6") +
                        "|maxLeft=" + maxLeftError.ToString("F6"));
                }

                File.WriteAllText(Path.Combine(rootFolder, "qa_metrics.txt"),
                    metrics.ToString());
                Debug.Log("[AnatomicalTwoHandIK] Recorded " +
                    (Poses.Length * frameCount) + " movement frames to " + rootFolder +
                    "\n" + metrics);
            }
            finally
            {
                for (int i = 0; i < roots.Length; i++)
                    if (roots[i] != null)
                        roots[i].transform.localPosition = originalRootPositions[i];
                camera.targetTexture = previousTarget;
                RenderTexture.active = previousActive;
                UnityEngine.Object.DestroyImmediate(texture);
                UnityEngine.Object.DestroyImmediate(target);
            }
        }
}
}
