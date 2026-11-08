using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Isolated, deterministic material proof for the three armor silhouettes on both teams.
    /// The camera and lighting are shared across every frame so only the armor changes.
    /// </summary>
    internal static class TeamArmorScreenshotTool
    {
        const string PlayerPath = "Assets/Resources/Prefabs/Player/Player.prefab";
        const string Output = "Artifacts/team-identity/armor";
        const int Width = 800;
        const int Height = 800;
        const bool IncludeJetpack = false;


        static readonly string[] Armors = { "Light", "Medium", "Heavy" };

        [MenuItem("Let Gravity Wait/Armor/Capture Gale + Forge Turnarounds")]
        internal static void Run()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPath);
            if (prefab == null) throw new InvalidOperationException("Missing " + PlayerPath);

            Directory.CreateDirectory(Output);
            GameObject player = UnityEngine.Object.Instantiate(prefab);
            player.name = "TeamArmorCapturePlayer";
            player.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

            GameObject cameraGo = new GameObject("TeamArmorCaptureCamera");
            Camera camera = cameraGo.AddComponent<Camera>();
            camera.fieldOfView = 37f;
            camera.aspect = 1f;
            camera.nearClipPlane = .025f;
            camera.farClipPlane = 100f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(.032f, .044f, .064f);
            camera.allowHDR = true;
            camera.cullingMask = ~0;

            GameObject keyGo = CreateDirectional(
                "TeamArmorCaptureKey", 1.65f, Color.white, new Vector3(32f, -38f, 0f));
            GameObject fillGo = CreateDirectional(
                "TeamArmorCaptureFill", .72f, new Color(.55f, .72f, 1f),
                new Vector3(18f, 142f, 0f));
            GameObject rimGo = CreateDirectional(
                "TeamArmorCaptureRim", .95f, new Color(.58f, .88f, 1f),
                new Vector3(24f, 202f, 0f));

            GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "TeamArmorCaptureGround";
            ground.transform.localScale = Vector3.one * 4f;
            Material groundMaterial = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            groundMaterial.SetColor("_BaseColor", new Color(.065f, .078f, .095f));
            groundMaterial.SetFloat("_Smoothness", .20f);
            ground.GetComponent<Renderer>().sharedMaterial = groundMaterial;

            AmbientMode oldAmbientMode = RenderSettings.ambientMode;
            Color oldAmbientLight = RenderSettings.ambientLight;
            float oldAmbientIntensity = RenderSettings.ambientIntensity;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(.20f, .23f, .28f);
            RenderSettings.ambientIntensity = .72f;

            try
            {
                foreach (Camera embedded in player.GetComponentsInChildren<Camera>(true))
                    embedded.enabled = false;

                Transform fpRoot = Find(player.transform, "FirstPersonRig");
                Transform tpRoot = Find(player.transform, "ThirdPersonBody");
                if (fpRoot == null || tpRoot == null)
                    throw new InvalidOperationException("Player presentation roots missing");
                fpRoot.gameObject.SetActive(false);
                tpRoot.gameObject.SetActive(true);

                PlayerAvatar avatar = player.GetComponent<PlayerAvatar>();
                ArmorVisualController armorController = player.GetComponent<ArmorVisualController>();
                JetpackVisualController jetpack = player.GetComponent<JetpackVisualController>();

                foreach (Team team in new[] { Team.Alpha, Team.Beta })
                {
                    if (avatar != null) avatar.team = team;
                    if (armorController != null) armorController.ApplyTeamPaint();
                    string teamName = team == Team.Alpha ? "gale" : "forge";
                    string teamOutput = Path.Combine(Output, teamName);
                    Directory.CreateDirectory(teamOutput);

                    foreach (string armor in Armors)
                    {
                        Transform tier = ActivateTier(tpRoot, armor);
                        foreach (Renderer renderer in
                                 player.GetComponentsInChildren<Renderer>(true))
                            renderer.enabled = renderer.transform.IsChildOf(tier);
                        HideWeapons(tier);
                        SampleIdle(tier);

                        if (IncludeJetpack && jetpack != null)
                        {
                            jetpack.ApplyArmorProfile(Resources.Load<ArmorDefinition>(
                                TarsiegePaths.ArmorDir + armor));
                            jetpack.RefreshTeamMaterials();
                        }

                        Bounds bounds = EnabledBounds(player);
                        float distance = FrameDistance(bounds);
                        string stem = armor.ToLowerInvariant();

                        PoseCamera(camera, bounds, 0f, distance, bounds.center);
                        Capture(camera, Path.Combine(teamOutput, stem + "_front.png"));

                        PoseCamera(camera, bounds, 38f, distance, bounds.center);
                        Capture(camera, Path.Combine(teamOutput, stem + "_threequarter.png"));

                        PoseCamera(camera, bounds, 180f, distance, bounds.center);
                        Capture(camera, Path.Combine(teamOutput, stem + "_back.png"));

                        Vector3 bustTarget =
                            bounds.center + Vector3.up * bounds.extents.y * .55f;
                        PoseCamera(camera, bounds, 15f, distance * .45f, bustTarget);
                        Capture(camera, Path.Combine(teamOutput, stem + "_bust.png"));

                        if (armor == "Medium")
                        {
                            Vector3 helmetTarget =
                                bounds.center + Vector3.up * bounds.extents.y * .72f;
                            float helmetDistance = distance * .30f;
                            PoseCamera(camera, bounds, 0f, helmetDistance, helmetTarget);
                            Capture(camera, Path.Combine(
                                teamOutput, stem + "_helmet_front.png"));
                            PoseCamera(camera, bounds, 38f, helmetDistance, helmetTarget);
                            Capture(camera, Path.Combine(
                                teamOutput, stem + "_helmet_threequarter.png"));
                            PoseCamera(camera, bounds, 90f, helmetDistance, helmetTarget);
                            Capture(camera, Path.Combine(
                                teamOutput, stem + "_helmet_profile.png"));
                        }

                        PoseCamera(camera, bounds, 0f, 38f, bounds.center);
                        Capture(camera, Path.Combine(teamOutput, stem + "_range.png"));
                    }
                }
            }
            finally
            {
                RenderSettings.ambientMode = oldAmbientMode;
                RenderSettings.ambientLight = oldAmbientLight;
                RenderSettings.ambientIntensity = oldAmbientIntensity;
                UnityEngine.Object.DestroyImmediate(player);
                UnityEngine.Object.DestroyImmediate(cameraGo);
                UnityEngine.Object.DestroyImmediate(keyGo);
                UnityEngine.Object.DestroyImmediate(fillGo);
                UnityEngine.Object.DestroyImmediate(rimGo);
                UnityEngine.Object.DestroyImmediate(groundMaterial);
                UnityEngine.Object.DestroyImmediate(ground);
            }

            AssetDatabase.Refresh();
            Debug.Log("[TeamArmor] captured 36 matched Gale + Forge material proof frames to " +
                      Output);
        }

        static GameObject CreateDirectional(string name, float intensity, Color color,
            Vector3 rotation)
        {
            GameObject go = new GameObject(name);
            Light light = go.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = intensity;
            light.color = color;
            light.shadows = LightShadows.Soft;
            go.transform.rotation = Quaternion.Euler(rotation);
            return go;
        }

        static void PoseCamera(Camera camera, Bounds bounds, float azimuth,
            float distance, Vector3 target)
        {
            Vector3 radial =
                Quaternion.Euler(0f, azimuth, 0f) * Vector3.forward;
            Vector3 position = target + radial * distance;
            position.y = target.y + .06f * bounds.size.y;
            camera.transform.position = position;
            camera.transform.LookAt(target);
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

        static void HideWeapons(Transform tier)
        {
            Transform socket = Find(tier, "WeaponSocket_R");
            if (socket == null) return;
            foreach (Transform child in socket)
                if (child.name.StartsWith("W3P_", StringComparison.Ordinal))
                    child.gameObject.SetActive(false);
        }

        static void SampleIdle(Transform tier)
        {
            Animator animator = tier.GetComponentInChildren<Animator>(true);
            if (animator == null || !animator.gameObject.activeInHierarchy) return;
            AnimationClip clip = AssetDatabase.LoadAllAssetsAtPath(
                    CharacterPaths.TpClipDir + "Stand--Idle.anim.fbx")
                .OfType<AnimationClip>()
                .FirstOrDefault(c => !c.name.StartsWith("__preview__"));
            if (clip == null) return;
            clip.SampleAnimation(animator.gameObject, 0f);
            animator.Update(0f);
        }

        static void Capture(Camera camera, string path)
        {
            RenderTexture rt = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32)
            {
                antiAliasing = 4
            };
            Texture2D texture = new Texture2D(Width, Height, TextureFormat.RGB24, false);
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
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == name) return t;
            return null;
        }
    

        static float FrameDistance(Bounds bounds)
        {
            float halfSpan = Mathf.Max(bounds.extents.y, bounds.extents.x);
            return halfSpan * 1.12f / Mathf.Tan(18.5f * Mathf.Deg2Rad);
        }


        static Bounds EnabledBounds(GameObject player)
        {
            Renderer[] renderers = player.GetComponentsInChildren<Renderer>(true)
                .Where(r => r.enabled && r.gameObject.activeInHierarchy)
                .ToArray();
            if (renderers.Length == 0)
                throw new InvalidOperationException("Armor capture has no enabled renderers.");

            Bounds bounds = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++)
                bounds.Encapsulate(renderers[i].bounds);
            return bounds;
        }
}
}
