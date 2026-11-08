using System;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Animations.Rigging;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Builds an isolated answer to one question: can the existing lightweight arms follow a
    /// camera-owned blaster with two stock TwoBoneIK constraints and no presentation
    /// solver, retargeted holding clip, shoulder correction, wrist pass, or per-frame
    /// finger pass? Fingers receive one fixed authored curl because they never need to move.
    /// Nothing produced here is referenced by the shipping player prefabs.
    /// </summary>
    internal static class MinimalTwoHandIkPrototypeForge
    {
        const string SourceArmsPath =
            "Assets/Resources/Prefabs/Character/TerraformerArms_1P.prefab";
        const string OutputFolder = "Assets/Diagnostics/Hands";
        const string PrefabPath = OutputFolder + "/MinimalTwoHandIK_Blaster.prefab";
        const string ControllerPath = OutputFolder + "/MinimalTwoHandIK.controller";
        const string MotionClipPath = OutputFolder + "/MinimalTwoHandIK_GunSway.anim";
        const string SceneFolder = "Assets/Scenes/Diagnostics";
        internal const string ScenePath = SceneFolder + "/MinimalTwoHandIK_Blaster.unity";

        [MenuItem("Let Gravity Wait/Diagnostics/Build Minimal Two-Hand IK Prototype")]
        internal static void Run()
        {
            EnsureFolder(OutputFolder);
            EnsureFolder(SceneFolder);

            GameObject prefabRoot = BuildPrefabRoot();
            try
            {
                PrefabUtility.SaveAsPrefabAsset(prefabRoot, PrefabPath);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(prefabRoot);
            }

            BuildScene();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[MinimalTwoHandIK] Built isolated proof: " + PrefabPath +
                      " and " + ScenePath + ". The shipping first-person prefab was untouched.");
        }

        static GameObject BuildPrefabRoot()
        {
            GameObject source = PrefabUtility.LoadPrefabContents(SourceArmsPath);
            try
            {
                Transform sourceArms = source.transform.Find("TIER_Light/Arms");
                if (sourceArms == null)
                    throw new InvalidOperationException("Light Arms donor was not found in " +
                                                        SourceArmsPath);

                Transform sourceSocket = sourceArms.Find("ViewmodelSocket");
                Transform sourceGun = sourceSocket != null
                    ? sourceSocket.Find("VM_gun_blaster")
                    : null;
                WeaponPresentation sourcePresentation = sourceGun != null
                    ? sourceGun.GetComponent<WeaponPresentation>()
                    : null;
                if (sourceGun == null || sourcePresentation == null ||
                    sourcePresentation.gripR == null || sourcePresentation.gripL == null)
                    throw new InvalidOperationException(
                        "The Light blaster donor or its explicit grip markers are missing.");

                var root = new GameObject("MinimalTwoHandIK_Blaster");

                var armsMount = new GameObject("ArmsMount");
                armsMount.transform.SetParent(root.transform, false);
                // Put the shoulders behind and below the camera-facing weapon. This is
                // one authored root placement, not a per-frame shoulder correction.
                armsMount.transform.localPosition = sourcePresentation.firstPersonRigPosition +
                                                    new Vector3(.007f, -.404f, .315f);
                armsMount.transform.localRotation =
                    Quaternion.Euler(sourcePresentation.firstPersonRigEuler);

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

                var gunAnchor = new GameObject("CameraOwnedGun");
                gunAnchor.transform.SetParent(root.transform, false);
                AddGunSway(gunAnchor);

                GameObject gun = UnityEngine.Object.Instantiate(sourceGun.gameObject);
                gun.name = "Blaster";
                gun.transform.SetParent(gunAnchor.transform, false);
                // The approved weapon-only framing sat the palm only 18 cm from the
                // camera, which makes any correctly sized glove dominate the image.
                // Move this diagnostic gun farther away and enlarge only the gun so its
                // screen coverage stays useful while the arms retain human scale.
                gun.transform.localPosition = new Vector3(.15f, -.16f, .50f);
                gun.transform.localRotation = Quaternion.Euler(-5f, -25f, 2f);
                gun.transform.localScale *= 1.5f;
                gun.SetActive(true);
                StripGunBehaviours(gun);

                Transform gripR = FindNamed(gun.transform, "Grip_R");
                Transform gripL = FindNamed(gun.transform, "Grip_L");
                if (gripR == null || gripL == null)
                    throw new InvalidOperationException("Cloned blaster lost its grip markers.");

                Transform rightUpper = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
                Transform rightLower = animator.GetBoneTransform(HumanBodyBones.RightLowerArm);
                Transform rightHand = animator.GetBoneTransform(HumanBodyBones.RightHand);
                Transform leftUpper = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
                Transform leftLower = animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
                Transform leftHand = animator.GetBoneTransform(HumanBodyBones.LeftHand);
                if (rightUpper == null || rightLower == null || rightHand == null ||
                    leftUpper == null || leftLower == null || leftHand == null)
                    throw new InvalidOperationException("One or more humanoid arm bones are missing.");

                var targets = new GameObject("IKTargets");
                targets.transform.SetParent(root.transform, false);
                Transform rightTarget = TargetAtGrip(gripR, "RightHandTarget",
                    Quaternion.identity);
                Transform leftTarget = TargetAtGrip(gripL, "LeftHandTarget",
                    Quaternion.Euler(-26f, 180f, -10f));
                BakeStaticGrip(animator);

                Transform rightHint = CreateHint(targets.transform, "RightElbowHint",
                    rightUpper.position, rightTarget.position, new Vector3(.28f, -.20f, -.12f));
                Transform leftHint = CreateHint(targets.transform, "LeftElbowHint",
                    leftUpper.position, leftTarget.position, new Vector3(-.28f, -.20f, -.12f));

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
                LogReach("right", rightUpper, rightLower, rightHand, rightTarget);
                LogReach("left", leftUpper, leftLower, leftHand, leftTarget);
                return root;
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(source);
            }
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

        static Transform TargetAtGrip(Transform grip, string name, Quaternion palmOffset)
        {
            var target = new GameObject(name).transform;
            target.SetParent(grip, false);
            target.localPosition = Vector3.zero;
            // This constant marker-space rotation is deliberately the only hand-to-gun
            // rotation calibration in the prototype.
            target.localRotation = palmOffset;
            return target;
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
            CurlStaticFingers(animator, right, 70f, 35f);
            CurlStaticFingers(animator, left, -70f, -35f);
        }

        static void CurlStaticFingers(Animator animator, HumanBodyBones[] bones,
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

        static Transform CreateHint(Transform parent, string name, Vector3 shoulder,
                                    Vector3 target, Vector3 cameraOffset)
        {
            var hint = new GameObject(name).transform;
            hint.SetParent(parent, false);
            hint.position = Vector3.Lerp(shoulder, target, .5f) + cameraOffset;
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
            if (controller != null)
            {
                controller.name = "MinimalTwoHandIK";
                EditorUtility.SetDirty(controller);
                return controller;
            }
            controller = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
            return controller;
        }

        static void AddGunSway(GameObject gunAnchor)
        {
            AnimationClip clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(MotionClipPath);
            if (clip == null)
            {
                clip = new AnimationClip
                {
                    name = "MinimalTwoHandIK_GunSway",
                    legacy = true,
                    frameRate = 30f,
                    wrapMode = WrapMode.Loop,
                };
                clip.SetCurve("", typeof(Transform), "m_LocalPosition.x",
                    LoopCurve(0f, .006f, 2f));
                clip.SetCurve("", typeof(Transform), "m_LocalPosition.y",
                    LoopCurve(0f, .004f, 2f, .5f));
                AssetDatabase.CreateAsset(clip, MotionClipPath);
            }

            Animation animation = gunAnchor.AddComponent<Animation>();
            animation.playAutomatically = true;
            animation.wrapMode = WrapMode.Loop;
            animation.AddClip(clip, clip.name);
            animation.clip = clip;
        }

        static AnimationCurve LoopCurve(float center, float amplitude, float duration,
                                        float phase = 0f)
        {
            var curve = new AnimationCurve(
                new Keyframe(0f, center + Mathf.Sin(phase * Mathf.PI * 2f) * amplitude),
                new Keyframe(duration * .25f,
                    center + Mathf.Sin((phase + .25f) * Mathf.PI * 2f) * amplitude),
                new Keyframe(duration * .5f,
                    center + Mathf.Sin((phase + .5f) * Mathf.PI * 2f) * amplitude),
                new Keyframe(duration * .75f,
                    center + Mathf.Sin((phase + .75f) * Mathf.PI * 2f) * amplitude),
                new Keyframe(duration,
                    center + Mathf.Sin(phase * Mathf.PI * 2f) * amplitude));
            for (int i = 0; i < curve.length; i++)
            {
                AnimationUtility.SetKeyLeftTangentMode(curve, i,
                    AnimationUtility.TangentMode.Auto);
                AnimationUtility.SetKeyRightTangentMode(curve, i,
                    AnimationUtility.TangentMode.Auto);
            }
            curve.postWrapMode = WrapMode.Loop;
            return curve;
        }

        static void BuildScene()
        {
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,
                                                      NewSceneMode.Single);

            var cameraObject = new GameObject("PrototypeCamera");
            cameraObject.tag = "MainCamera";
            Camera camera = cameraObject.AddComponent<Camera>();
            camera.fieldOfView = 75f;
            camera.nearClipPlane = .01f;
            camera.farClipPlane = 100f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(.035f, .045f, .06f, 1f);

            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            instance.transform.SetParent(cameraObject.transform, false);

            var lightObject = new GameObject("KeyLight");
            Light light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 2.2f;
            light.color = new Color(1f, .94f, .86f);
            lightObject.transform.rotation = Quaternion.Euler(38f, -32f, 0f);

            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(.24f, .27f, .34f);
            EditorSceneManager.SaveScene(scene, ScenePath);
            Selection.activeGameObject = instance;
        }

        static void LogReach(string side, Transform upper, Transform lower, Transform hand,
                             Transform target)
        {
            float span = Vector3.Distance(upper.position, lower.position) +
                         Vector3.Distance(lower.position, hand.position);
            float distance = Vector3.Distance(upper.position, target.position);
            Debug.Log("[MinimalTwoHandIK] " + side + " target " +
                      distance.ToString("F3") + " m / arm " + span.ToString("F3") + " m" +
                      (distance > span ? " (OUT OF REACH)" : ""));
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
    }
}
