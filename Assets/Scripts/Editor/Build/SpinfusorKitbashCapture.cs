using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>Actual 1P rig proof for the twenty Armory Salvage chassis.</summary>
    internal static class SpinfusorKitbashCapture
    {
        const string PlayerPath = "Assets/Resources/Prefabs/Player/Player.prefab";
        const string Output = "Artifacts/concepts/spinfusor-kitbash20/1p";
        const string ConversionOutput = "Artifacts/concepts/disc-conversion20/1p";
        const int Width = 1280;
        const int Height = 720;

        [MenuItem("Let Gravity Wait/Weapons/Capture Salvage Chassis 1P")]
        internal static void Run() => RunRange(10, 30, Output);

        [MenuItem("Let Gravity Wait/Weapons/Capture Conversion Guns 1P")]
        internal static void RunConversions() => RunRange(30, 50, ConversionOutput);

        static void RunRange(int startChassis, int endChassis, string output)
        {
            Directory.CreateDirectory(output);
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPath);
            if (prefab == null) throw new InvalidOperationException("Missing " + PlayerPath);

            GameObject player = UnityEngine.Object.Instantiate(prefab);
            player.name = "SpinfusorKitbashCapturePlayer";
            player.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

            GameObject cameraObject = new GameObject("SpinfusorKitbashCaptureCamera");
            Camera camera = cameraObject.AddComponent<Camera>();
            camera.fieldOfView = 75f;
            camera.aspect = 16f / 9f;
            camera.nearClipPlane = .025f;
            camera.farClipPlane = 100f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(.035f, .052f, .075f);
            camera.allowHDR = true;
            camera.cullingMask = ~0;

            GameObject keyObject = new GameObject("SpinfusorKitbashCaptureKey");
            Light key = keyObject.AddComponent<Light>();
            key.type = LightType.Directional;
            key.intensity = 1.7f;
            key.color = new Color(1f, .94f, .86f);
            key.transform.rotation = Quaternion.Euler(32f, -38f, 0f);

            GameObject fillObject = new GameObject("SpinfusorKitbashCaptureFill");
            Light fill = fillObject.AddComponent<Light>();
            fill.type = LightType.Directional;
            fill.intensity = .85f;
            fill.color = new Color(.48f, .70f, 1f);
            fill.transform.rotation = Quaternion.Euler(18f, 142f, 0f);

            try
            {
                foreach (Camera embedded in player.GetComponentsInChildren<Camera>(true))
                    embedded.enabled = false;

                Transform fpRoot = Find(player.transform, "FirstPersonRig");
                Transform tpRoot = Find(player.transform, "ThirdPersonBody");
                Transform cameraRig = Find(player.transform, "CameraRig");
                if (fpRoot == null || tpRoot == null || cameraRig == null)
                    throw new InvalidOperationException("Player presentation roots missing");

                Transform fpTier = ActivateTier(fpRoot, "Medium");
                Transform socket = Find(fpTier, "ViewmodelSocket");
                Transform weapon = ActivateWeapon(socket, "VM_gun_spinfusor");
                fpRoot.gameObject.SetActive(true);
                tpRoot.gameObject.SetActive(false);
                SampleIdle(fpTier);

                WeaponPresentation presentation = weapon.GetComponent<WeaponPresentation>();
                presentation.ApplyFirstPersonRigPose(fpRoot);
                BindTarget(socket, presentation.gripL);
                FirstPersonArmPresentation arms = fpTier
                    .GetComponentsInChildren<FirstPersonArmPresentation>(true)
                    .FirstOrDefault(candidate =>
                    {
                        Animator owner = candidate.GetComponent<Animator>();
                        return owner != null && owner.isHuman;
                    });
                if (arms != null) arms.ApplyNow(true);

                camera.transform.SetPositionAndRotation(cameraRig.position, cameraRig.rotation);
                var cosmetics = player.GetComponent<SpinfusorCosmeticController>() ??
                                player.AddComponent<SpinfusorCosmeticController>();

                for (int chassis = startChassis; chassis < endChassis;
                     chassis++)
                {
                    cosmetics.Apply(new Loadout
                    {
                        spinfusorChassis = chassis,
                        spinfusorColorway = 0
                    });
                    SampleIdle(fpTier);
                    presentation.ApplyFirstPersonRigPose(fpRoot);
                    if (arms != null) arms.ApplyNow(true);

                    string slug = SpinfusorCustomizationCatalog.ChassisSlugs[chassis];
                    WeaponMechanicalAnimator motion = weapon.GetComponent<WeaponMechanicalAnimator>();
                    if (motion != null) motion.ResetPose();
                    Capture(camera, Path.Combine(output, $"{chassis + 1:00}_{slug}_idle.png"));

                    if (motion != null) motion.PreviewPose(motion.idlePeriod * .25f, .16f);
                    Capture(camera, Path.Combine(output, $"{chassis + 1:00}_{slug}_fire.png"));
                    if (motion != null) motion.ResetPose();
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(player);
                UnityEngine.Object.DestroyImmediate(cameraObject);
                UnityEngine.Object.DestroyImmediate(keyObject);
                UnityEngine.Object.DestroyImmediate(fillObject);
            }

            AssetDatabase.Refresh();
            Debug.Log("[SpinfusorKitbashCapture] captured " + (endChassis - startChassis) +
                      " chassis x 2 actual 1P poses to " + output);
        }

        static Transform ActivateTier(Transform root, string armor)
        {
            Transform selected = null;
            foreach (Transform child in root)
                if (child.name.StartsWith("TIER_", StringComparison.Ordinal))
                {
                    bool active = child.name == "TIER_" + armor;
                    child.gameObject.SetActive(active);
                    if (active) selected = child;
                }
            return selected ?? throw new InvalidOperationException("Missing TIER_" + armor);
        }

        static Transform ActivateWeapon(Transform socket, string name)
        {
            Transform selected = null;
            foreach (Transform child in socket)
                if (child.name.StartsWith("VM_", StringComparison.Ordinal))
                {
                    bool active = child.name == name;
                    child.gameObject.SetActive(active);
                    if (active) selected = child;
                }
            return selected ?? throw new InvalidOperationException("Missing " + name);
        }

        static void BindTarget(Transform socket, Transform grip)
        {
            Transform target = socket.Find("LeftHandIKTarget");
            if (target != null && grip != null)
                target.SetPositionAndRotation(grip.position, grip.rotation);
        }

        static void SampleIdle(Transform tier)
        {
            Animator animator = tier.GetComponentInChildren<Animator>(true);
            if (animator == null || !animator.gameObject.activeInHierarchy) return;
            AnimationClip clip = AssetDatabase.LoadAllAssetsAtPath(
                    CharacterPaths.FpClipDir + "Firstperson--Idle.anim.fbx")
                .OfType<AnimationClip>()
                .FirstOrDefault(candidate => !candidate.name.StartsWith("__preview__"));
            if (clip == null) return;
            clip.SampleAnimation(animator.gameObject, 0f);
            animator.Update(0f);
        }

        static void Capture(Camera camera, string path)
        {
            var target = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32)
            {
                antiAliasing = 4
            };
            var texture = new Texture2D(Width, Height, TextureFormat.RGB24, false);
            RenderTexture previous = RenderTexture.active;
            camera.targetTexture = target;
            camera.Render();
            RenderTexture.active = target;
            texture.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
            texture.Apply();
            File.WriteAllBytes(path, texture.EncodeToPNG());
            camera.targetTexture = null;
            RenderTexture.active = previous;
            UnityEngine.Object.DestroyImmediate(texture);
            UnityEngine.Object.DestroyImmediate(target);
        }

        static Transform Find(Transform root, string name)
        {
            foreach (Transform candidate in root.GetComponentsInChildren<Transform>(true))
                if (candidate.name == name) return candidate;
            return null;
        }
    }
}
