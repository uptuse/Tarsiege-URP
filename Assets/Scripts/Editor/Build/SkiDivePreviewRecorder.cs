using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Renders the imported FPSSample ski/dive candidates on the actual active
    /// medium armor body. Frames are written outside Assets so they never become
    /// project content; ffmpeg turns each sequence into a review video.
    /// </summary>
    internal static class SkiDivePreviewRecorder
    {
        const int Size = 640;
        const int Fps = 30;
        const float Seconds = 2.4f;
        const int PreviewLayer = 31;

        enum PreviewKind
        {
            Body3P,
            Weapon1P,
        }

        readonly struct Candidate
        {
            public readonly string FileName;
            public readonly string ClipName;
            public readonly PreviewKind Kind;

            public Candidate(string fileName, string clipName, PreviewKind kind = PreviewKind.Body3P)
            {
                FileName = fileName;
                ClipName = clipName;
                Kind = kind;
            }
        }

        static readonly Candidate[] Candidates =
        {
            new Candidate("01_body_jet_in_air", "Jump--InAir"),
            new Candidate("02_body_jet_in_air_sprint", "Jump--InAir_Sprint"),
            new Candidate("03_body_jet_takeoff", "Jump--StandToJump"),
            new Candidate("04_body_jet_takeoff_sprint", "Jump--StandToJump_Sprint"),
            new Candidate("05_body_jet_land_anticipation", "Jump--InAir_LandAntic"),
            new Candidate("06_body_jet_land_anticipation_sprint", "Jump--InAir_LandAntic_Sprint"),
            new Candidate("07_body_jet_hard_land", "Jump--Jump_HardLand"),
            new Candidate("08_body_jet_land_to_stand", "Jump--LandToStand"),
            new Candidate("09_body_jet_land_to_stand_sprint", "Jump--LandToStand_Sprint"),
            new Candidate("10_weapon_takeoff", "Firstperson--StandToJump_Weapon", PreviewKind.Weapon1P),
            new Candidate("11_weapon_takeoff_sprint", "Firstperson--StandToJump_Sprint_Weapon", PreviewKind.Weapon1P),
            new Candidate("12_weapon_jet_in_air", "Firstperson--InAir_Weapon", PreviewKind.Weapon1P),
            new Candidate("13_weapon_jet_in_air_sprint", "Firstperson--InAir_Sprint_Weapon", PreviewKind.Weapon1P),
            new Candidate("14_weapon_hard_land", "Firstperson--Jump_HardLand_Weapon", PreviewKind.Weapon1P),
            new Candidate("15_weapon_hard_land_sprint", "Firstperson--Jump_HardLand_Sprint_Weapon", PreviewKind.Weapon1P),
            new Candidate("16_weapon_land_to_stand", "Firstperson--LandToStand_Weapon", PreviewKind.Weapon1P),
            new Candidate("17_weapon_land_to_stand_sprint", "Firstperson--LandToStand_Sprint_Weapon", PreviewKind.Weapon1P),
        };

        [MenuItem("Let Gravity Wait/Render Flight Animation Previews")]
        internal static void Run()
        {
            var bodyPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/Resources/Prefabs/Character/TerraformerBody_3P.prefab");
            var weaponPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/Resources/Prefabs/Character/TerraformerArms_1P.prefab");
            if (bodyPrefab == null || weaponPrefab == null)
                throw new InvalidOperationException("Missing TerraformerBody_3P prefab.");

            string projectRoot = Directory.GetParent(Application.dataPath).FullName;
            string outputRoot = Path.Combine(projectRoot, "Captures", "AnimationPreviews", "Jetpack");
            Directory.CreateDirectory(outputRoot);

            Color oldAmbient = RenderSettings.ambientLight;
            var oldAmbientMode = RenderSettings.ambientMode;
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.42f, 0.45f, 0.50f);

            var cameraGo = new GameObject("AnimationPreviewCamera")
                { hideFlags = HideFlags.HideAndDontSave };
            var camera = cameraGo.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.035f, 0.045f, 0.065f);
            camera.fieldOfView = 34f;
            camera.nearClipPlane = 0.03f;
            camera.farClipPlane = 100f;
            camera.cullingMask = 1 << PreviewLayer;
            camera.allowHDR = false;
            camera.allowMSAA = true;

            var keyGo = new GameObject("AnimationPreviewKey")
                { hideFlags = HideFlags.HideAndDontSave };
            var key = keyGo.AddComponent<Light>();
            key.type = LightType.Directional;
            key.intensity = 2.5f;
            key.color = new Color(1f, 0.91f, 0.80f);
            keyGo.transform.rotation = Quaternion.Euler(35f, -35f, 0f);

            var rimGo = new GameObject("AnimationPreviewRim")
                { hideFlags = HideFlags.HideAndDontSave };
            var rim = rimGo.AddComponent<Light>();
            rim.type = LightType.Directional;
            rim.intensity = 1.4f;
            rim.color = new Color(0.35f, 0.55f, 1f);
            rimGo.transform.rotation = Quaternion.Euler(20f, 145f, 0f);

            try
            {
                foreach (Candidate candidate in Candidates)
                    RenderCandidate(candidate.Kind == PreviewKind.Weapon1P ? weaponPrefab : bodyPrefab,
                                    camera, outputRoot, candidate);
            }
            finally
            {
                if (AnimationMode.InAnimationMode()) AnimationMode.StopAnimationMode();
                UnityEngine.Object.DestroyImmediate(cameraGo);
                UnityEngine.Object.DestroyImmediate(keyGo);
                UnityEngine.Object.DestroyImmediate(rimGo);
                RenderSettings.ambientMode = oldAmbientMode;
                RenderSettings.ambientLight = oldAmbient;
            }

            Debug.Log("[AnimationPreview] Rendered " + Candidates.Length +
                      " ski/dive candidates to " + outputRoot);
        }

        static void RenderCandidate(GameObject prefab, Camera camera, string outputRoot,
                                    Candidate candidate)
        {
            string clipDir = candidate.Kind == PreviewKind.Weapon1P
                ? CharacterPaths.FpClipDir
                : CharacterPaths.TpClipDir;
            string clipPath = clipDir + candidate.ClipName + ".anim.fbx";
            AnimationClip clip = LoadClip(clipPath);
            if (clip == null)
                throw new InvalidOperationException("Missing clip: " + clipPath);

            AnimationClip companionClip = null;
            if (candidate.Kind == PreviewKind.Weapon1P)
            {
                string companionName = candidate.ClipName.Replace("_Weapon", string.Empty);
                companionClip = LoadClip(CharacterPaths.FpClipDir + companionName + ".anim.fbx");
                if (companionClip == null)
                    throw new InvalidOperationException("Missing companion arms clip: " + companionName);
            }

            var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            instance.hideFlags = HideFlags.HideAndDontSave;
            instance.transform.SetPositionAndRotation(new Vector3(0f, 10000f, 0f), Quaternion.identity);
            SetLayerRecursively(instance.transform, PreviewLayer);

            Animator animator = null;
            Animator companionAnimator = null;
            foreach (Animator candidateAnimator in instance.GetComponentsInChildren<Animator>(true))
            {
                if (candidate.Kind == PreviewKind.Body3P &&
                    candidateAnimator.gameObject.activeInHierarchy &&
                    candidateAnimator.avatar != null && candidateAnimator.avatar.isHuman)
                {
                    animator = candidateAnimator;
                    break;
                }

                if (candidate.Kind == PreviewKind.Weapon1P &&
                    candidateAnimator.runtimeAnimatorController != null &&
                    candidateAnimator.runtimeAnimatorController.name == "AC_Terraformer_Weapon_1P")
                {
                    animator = candidateAnimator;
                    continue;
                }

                if (candidate.Kind == PreviewKind.Weapon1P &&
                    candidateAnimator.gameObject.activeInHierarchy &&
                    candidateAnimator.avatar != null && candidateAnimator.avatar.isHuman)
                {
                    companionAnimator = candidateAnimator;
                }
            }
            if (animator == null)
                throw new InvalidOperationException("No compatible Animator in preview prefab.");
            if (candidate.Kind == PreviewKind.Weapon1P && companionAnimator == null)
                throw new InvalidOperationException("No humanoid arms Animator in preview prefab.");

            string frameDir = Path.Combine(outputRoot, candidate.FileName, "frames");
            if (Directory.Exists(frameDir)) Directory.Delete(frameDir, true);
            Directory.CreateDirectory(frameDir);

            var rt = new RenderTexture(Size, Size, 24, RenderTextureFormat.ARGB32)
                { antiAliasing = 4, hideFlags = HideFlags.HideAndDontSave };
            var image = new Texture2D(Size, Size, TextureFormat.RGB24, false)
                { hideFlags = HideFlags.HideAndDontSave };
            camera.targetTexture = rt;

            try
            {
                AnimationMode.StartAnimationMode();
                SamplePose(animator, clip, companionAnimator, companionClip, 0f);
                Bounds bounds = CharacterBounds(instance);
                Vector3 focus = bounds.center + Vector3.up * bounds.extents.y * 0.02f;
                float radius = Mathf.Max(bounds.extents.magnitude, 1.1f);
                Vector3 viewDirection = new Vector3(0.58f, 0.20f, 1f).normalized;
                float distance = radius / Mathf.Tan(camera.fieldOfView * 0.5f * Mathf.Deg2Rad) * 1.18f;
                camera.transform.position = focus + viewDirection * distance;
                camera.transform.LookAt(focus, Vector3.up);

                int frameCount = Mathf.RoundToInt(Seconds * Fps);
                for (int frame = 0; frame < frameCount; frame++)
                {
                    float elapsed = frame / (float)Fps;
                    float time;
                    if (clip.isLooping)
                    {
                        time = elapsed % Mathf.Max(clip.length, 0.01f);
                    }
                    else
                    {
                        float cycle = clip.length + 0.35f;
                        time = Mathf.Min(elapsed % cycle, clip.length);
                    }

                    SamplePose(animator, clip, companionAnimator, companionClip, time);
                    camera.Render();

                    RenderTexture previous = RenderTexture.active;
                    RenderTexture.active = rt;
                    image.ReadPixels(new Rect(0, 0, Size, Size), 0, 0, false);
                    image.Apply(false, false);
                    RenderTexture.active = previous;

                    string path = Path.Combine(frameDir, "frame_" + frame.ToString("D4") + ".png");
                    File.WriteAllBytes(path, image.EncodeToPNG());
                }
            }
            finally
            {
                if (AnimationMode.InAnimationMode()) AnimationMode.StopAnimationMode();
                camera.targetTexture = null;
                rt.Release();
                UnityEngine.Object.DestroyImmediate(rt);
                UnityEngine.Object.DestroyImmediate(image);
                UnityEngine.Object.DestroyImmediate(instance);
            }

            Debug.Log("[AnimationPreview] " + candidate.FileName + " <- " + candidate.ClipName);
        }

        static void Sample(GameObject target, AnimationClip clip, float time)
        {
            AnimationMode.BeginSampling();
            AnimationMode.SampleAnimationClip(target, clip, time);
            AnimationMode.EndSampling();
        }

        static void SamplePose(Animator primary, AnimationClip primaryClip,
                               Animator companion, AnimationClip companionClip, float time)
        {
            AnimationMode.BeginSampling();
            if (companion != null && companionClip != null)
                AnimationMode.SampleAnimationClip(companion.gameObject, companionClip, time);
            AnimationMode.SampleAnimationClip(primary.gameObject, primaryClip, time);
            AnimationMode.EndSampling();
        }

        static AnimationClip LoadClip(string path)
        {
            foreach (UnityEngine.Object asset in AssetDatabase.LoadAllAssetsAtPath(path))
                if (asset is AnimationClip c && !c.name.StartsWith("__preview__"))
                    return c;
            return null;
        }

        static Bounds CharacterBounds(GameObject root)
        {
            bool found = false;
            Bounds bounds = default;
            foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
            {
                if (!renderer.gameObject.activeInHierarchy) continue;
                if (!found)
                {
                    bounds = renderer.bounds;
                    found = true;
                }
                else bounds.Encapsulate(renderer.bounds);
            }
            if (!found) bounds = new Bounds(Vector3.up, new Vector3(1.2f, 2.2f, 1.2f));
            return bounds;
        }

        static void SetLayerRecursively(Transform root, int layer)
        {
            root.gameObject.layer = layer;
            foreach (Transform child in root)
                SetLayerRecursively(child, layer);
        }
    }
}
