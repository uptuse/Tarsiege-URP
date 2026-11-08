using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// High-resolution weapon-only frames intended for human display-placement markup.
    /// Arms and the current integrated-display experiment are hidden for an unobstructed gun.
    /// </summary>
    internal static class WeaponDisplayMarkupCapture
    {
        const string PlayerPath = "Assets/Resources/Prefabs/Player/Player.prefab";
        const string Output = "Artifacts/WeaponDisplayMarkup";
        const string DisplayOutput = "Artifacts/WeaponDisplayPlacement";
        static bool captureDisplays;
        static string ActiveOutput => captureDisplays ? DisplayOutput : Output;

        const int Width = 1600;
        const int Height = 900;

        static readonly string[] Ids =
        {
            "gun_spinfusor", "gun_grenade", "gun_plasma", "gun_laser",
            "gun_mortar", "gun_chaingun", "gun_blaster"
        };

        [MenuItem("Let Gravity Wait/Weapons/Capture Integrated Display Proof")]
        internal static void RunDisplayProof()
        {
            captureDisplays = true;
            try { Run(); }
            finally { captureDisplays = false; }
        }

        
[MenuItem("Let Gravity Wait/Weapons/Capture Display Placement Markup")]
        internal static void Run()
        {
            Directory.CreateDirectory(ActiveOutput);
            if (captureDisplays)
                File.WriteAllText(Path.Combine(DisplayOutput, "bounds.txt"), string.Empty);

            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPath);
            if (prefab == null) throw new InvalidOperationException("Missing " + PlayerPath);

            GameObject player = UnityEngine.Object.Instantiate(prefab);
            player.name = "WeaponDisplayMarkupPlayer";
            player.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

            GameObject cameraGo = new GameObject("WeaponDisplayMarkupCamera");
            Camera camera = cameraGo.AddComponent<Camera>();
            camera.fieldOfView = 60f;
            camera.aspect = 16f / 9f;
            camera.nearClipPlane = .02f;
            camera.farClipPlane = 100f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(.072f, .092f, .125f);
            camera.allowHDR = true;
            camera.cullingMask = 1 << 31;

            GameObject keyGo = Directional("MarkupKey", 2.6f,
                new Color(1f, .94f, .84f), new Vector3(28f, -42f, 0f));
            GameObject fillGo = Directional("MarkupFill", 1.35f,
                new Color(.48f, .70f, 1f), new Vector3(12f, 138f, 0f));
            GameObject rimGo = Directional("MarkupRim", .95f,
                new Color(.30f, .52f, 1f), new Vector3(-25f, 72f, 8f));

            try
            {
                foreach (Camera embedded in player.GetComponentsInChildren<Camera>(true))
                    embedded.enabled = false;

                Transform fpRoot = Find(player.transform, "FirstPersonRig");
                Transform cameraRig = Find(player.transform, "CameraRig");
                if (fpRoot == null || cameraRig == null)
                    throw new InvalidOperationException("Player first-person roots missing");

                Transform tier = ActivateMediumTier(fpRoot);
                Transform socket = Find(tier, "ViewmodelSocket");
                if (socket == null) throw new InvalidOperationException("ViewmodelSocket missing");

                foreach (string id in Ids)
                {
                    Transform weapon = ActivateWeapon(socket, id);
                    fpRoot.gameObject.SetActive(true);
                    SampleIdle(tier);

                    WeaponPresentation presentation =
                        weapon.GetComponent<WeaponPresentation>();
                    if (presentation == null)
                        throw new InvalidOperationException("Presentation missing for " + id);
                    presentation.ApplyFirstPersonRigPose(fpRoot);

                    FirstPersonArmPresentation armDriver =
                        tier.GetComponentsInChildren<FirstPersonArmPresentation>(true)
                            .FirstOrDefault(x =>
                            {
                                Animator owner = x.GetComponent<Animator>();
                                return owner != null && owner.isHuman;
                            });
                    if (armDriver != null) armDriver.ApplyNow(true);

                    Transform display = weapon.Find("IntegratedDisplay");

                    
// Capture only the authored source model. Generated mechanical helper meshes,
                    // integrated displays, arms, and unrelated scene renderers must never leak
                    // into the placement-markup reference.
                    Transform modelRoot = Find(weapon, "Model_" + id);
                    if (modelRoot == null)
                        throw new InvalidOperationException("Authored model root missing for " + id);
                    foreach (Renderer renderer in player.GetComponentsInChildren<Renderer>(true))
                        renderer.enabled = renderer.transform.IsChildOf(modelRoot) ||
                            (captureDisplays && display != null &&
                             renderer.transform.IsChildOf(display));

                                        SetLayerRecursive(weapon, 31);

                    if (display != null) display.gameObject.SetActive(captureDisplays);

                    
WeaponMechanicalAnimator mechanical =
                        weapon.GetComponent<WeaponMechanicalAnimator>();
                    if (mechanical != null)
                    {
                        mechanical.ResetPose();
                        mechanical.PreviewPose(0f, -1f);
                    }

                    camera.fieldOfView = id == "gun_mortar" ? 66f : 60f;
                    camera.transform.SetPositionAndRotation(
                        cameraRig.position, cameraRig.rotation);
                    if (captureDisplays) LogDisplayBounds(id, camera, display);
                    
Capture(camera, Path.Combine(ActiveOutput, id + ".png"));

                    if (display != null) display.gameObject.SetActive(true);
                    if (mechanical != null) mechanical.ResetPose();
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(player);
                UnityEngine.Object.DestroyImmediate(cameraGo);
                UnityEngine.Object.DestroyImmediate(keyGo);
                UnityEngine.Object.DestroyImmediate(fillGo);
                UnityEngine.Object.DestroyImmediate(rimGo);
            }

            AssetDatabase.Refresh();
            Debug.Log("[WeaponDisplayMarkup] seven weapon-only frames -> " + ActiveOutput);
        }

        static GameObject Directional(string name, float intensity, Color color,
            Vector3 euler)
        {
            var go = new GameObject(name);
            Light light = go.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = intensity;
            light.color = color;
            light.transform.rotation = Quaternion.Euler(euler);
            return go;
        }

        static Transform ActivateMediumTier(Transform root)
        {
            Transform selected = null;
            foreach (Transform child in root)
                if (child.name.StartsWith("TIER_", StringComparison.Ordinal))
                {
                    bool active = child.name == "TIER_Medium";
                    child.gameObject.SetActive(active);
                    if (active) selected = child;
                }
            return selected ?? throw new InvalidOperationException("TIER_Medium missing");
        }

        static Transform ActivateWeapon(Transform socket, string id)
        {
            Transform selected = null;
            foreach (Transform child in socket)
                if (child.name.StartsWith("VM_", StringComparison.Ordinal))
                {
                    bool active = child.name == "VM_" + id;
                    child.gameObject.SetActive(active);
                    if (active) selected = child;
                }
            return selected ?? throw new InvalidOperationException("Missing VM_" + id);
        }

        static void SampleIdle(Transform tier)
        {
            Animator animator = tier.GetComponentInChildren<Animator>(true);
            if (animator == null || !animator.gameObject.activeInHierarchy) return;
            AnimationClip clip = AssetDatabase.LoadAllAssetsAtPath(
                    CharacterPaths.FpClipDir + "Firstperson--Idle.anim.fbx")
                .OfType<AnimationClip>()
                .FirstOrDefault(c => !c.name.StartsWith("__preview__",
                    StringComparison.Ordinal));
            if (clip == null) return;
            clip.SampleAnimation(animator.gameObject, 0f);
            animator.Update(0f);
        }

        static void Capture(Camera camera, string path)
        {
            var rt = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32)
            {
                antiAliasing = 4
            };
            var texture = new Texture2D(Width, Height, TextureFormat.RGB24, false);
            RenderTexture old = RenderTexture.active;
            camera.targetTexture = rt;
            camera.Render();
            RenderTexture.active = rt;
            texture.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
            texture.Apply();
            File.WriteAllBytes(path, texture.EncodeToPNG());
            camera.targetTexture = null;
            RenderTexture.active = old;
            UnityEngine.Object.DestroyImmediate(texture);
            UnityEngine.Object.DestroyImmediate(rt);
        }

        static Transform Find(Transform root, string name)
        {
            foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
                if (child.name == name) return child;
            return null;
        }
    

static void SetLayerRecursive(Transform root, int layer)
        {
            foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
                child.gameObject.layer = layer;
        }


static void LogDisplayBounds(string id, Camera camera, Transform display)
        {
            if (display == null) return;
            Vector2 min = new Vector2(float.MaxValue, float.MaxValue);
            Vector2 max = new Vector2(float.MinValue, float.MinValue);
            bool any = false;
            foreach (Renderer renderer in display.GetComponentsInChildren<Renderer>(true))
            {
                if (!renderer.enabled || !renderer.gameObject.activeInHierarchy) continue;
                Bounds bounds = renderer.bounds;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = new Vector3(
                        (i & 1) == 0 ? bounds.min.x : bounds.max.x,
                        (i & 2) == 0 ? bounds.min.y : bounds.max.y,
                        (i & 4) == 0 ? bounds.min.z : bounds.max.z);
                    Vector3 viewport = camera.WorldToViewportPoint(corner);
                    if (viewport.z <= 0f) continue;
                    Vector2 topLeft = new Vector2(
                        viewport.x * Width, (1f - viewport.y) * Height);
                    min = Vector2.Min(min, topLeft);
                    max = Vector2.Max(max, topLeft);
                    any = true;
                }
            }
            string line = any
                ? $"{id} {min.x:F0},{min.y:F0}..{max.x:F0},{max.y:F0}"
                : $"{id} no visible renderer bounds";
            File.AppendAllText(Path.Combine(DisplayOutput, "bounds.txt"),
                line + Environment.NewLine);
            Debug.Log("[WeaponDisplayProof] " + line);
        }
}
}
