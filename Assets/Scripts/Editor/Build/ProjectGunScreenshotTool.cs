using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>Deterministic 9 weapons x 3 armors x 2 views acceptance capture.</summary>
    internal static class ProjectGunScreenshotTool
    {
        const string PlayerPath = "Assets/Resources/Prefabs/Player/Player.prefab";
        const string Output = "Artifacts/project-gun";
        const int Width = 640;
        const int Height = 360;

        static readonly string[] Armors = { "Light", "Medium", "Heavy" };
        static readonly string[] Ids =
        {
            "gun_spinfusor", "gun_grenade", "gun_plasma", "gun_laser",
            "gun_mortar", "gun_chaingun", "gun_blaster", "gun_targeting",
            "gun_repair"
        };

        [MenuItem("Let Gravity Wait/Weapons/Capture Project Gun Matrix")]
        internal static void Run() => RunForTeam(Team.Alpha, Output);

        [MenuItem("Let Gravity Wait/Weapons/Capture Gale + Forge Gun Proof")]
        internal static void RunTeamProof()
        {
            RunForTeam(Team.Alpha, "Artifacts/team-identity/gale");
            RunForTeam(Team.Beta, "Artifacts/team-identity/forge");
        }

        static void RunForTeam(Team team, string output)
        {
            Directory.CreateDirectory(output);
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPath);
            if (prefab == null) throw new InvalidOperationException("Missing " + PlayerPath);

            GameObject player = UnityEngine.Object.Instantiate(prefab);
            player.name = "ProjectGunCapturePlayer";
            player.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            GameObject cameraGo = new GameObject("ProjectGunCaptureCamera");
            Camera camera = cameraGo.AddComponent<Camera>();
            camera.fieldOfView = 75f;
            camera.aspect = 16f / 9f;
            camera.nearClipPlane = .025f;
            camera.farClipPlane = 100f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(.055f, .075f, .11f);
            camera.allowHDR = true;
            camera.cullingMask = ~0;

            GameObject keyGo = new GameObject("ProjectGunCaptureKey");
            Light key = keyGo.AddComponent<Light>();
            key.type = LightType.Directional;
            key.intensity = 1.5f;
            key.transform.rotation = Quaternion.Euler(35f, -35f, 0f);

            GameObject fillGo = new GameObject("ProjectGunCaptureFill");
            Light fill = fillGo.AddComponent<Light>();
            fill.type = LightType.Directional;
            fill.intensity = .8f;
            fill.color = new Color(.55f, .72f, 1f);
            fill.transform.rotation = Quaternion.Euler(15f, 145f, 0f);

            GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "ProjectGunCaptureGround";
            ground.transform.localScale = Vector3.one * 3f;
            var groundMaterial = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            groundMaterial.color = new Color(.10f, .12f, .15f);
            ground.GetComponent<Renderer>().sharedMaterial = groundMaterial;

            try
            {
                foreach (Camera embedded in player.GetComponentsInChildren<Camera>(true))
                    embedded.enabled = false;

                Transform fpRoot = Find(player.transform, "FirstPersonRig");
                Transform tpRoot = Find(player.transform, "ThirdPersonBody");
                Transform cameraRig = Find(player.transform, "CameraRig");
                if (fpRoot == null || tpRoot == null || cameraRig == null)
                    throw new InvalidOperationException("Player presentation roots missing");
                PlayerAvatar avatar = player.GetComponent<PlayerAvatar>();
                if (avatar != null) avatar.team = team;
                ArmorVisualController armorController =
                    player.GetComponent<ArmorVisualController>();
                if (armorController != null) armorController.ApplyTeamPaint();
                JetpackVisualController jetpack =
                    player.GetComponent<JetpackVisualController>();
                if (jetpack != null) jetpack.RefreshTeamMaterials();

                foreach (string armorTier in Armors)
                    foreach (string id in Ids)
                    {
                        if (jetpack != null)
                        {
                            jetpack.ApplyArmorProfile(Resources.Load<ArmorDefinition>(
                                TarsiegePaths.ArmorDir + armorTier));
                            jetpack.RefreshTeamMaterials();
                        }
                        Transform fpTier = ActivateTier(fpRoot, armorTier);
                        Transform tpTier = ActivateTier(tpRoot, armorTier);
                        Transform fpSocket = Find(fpTier, "ViewmodelSocket");
                        Transform tpSocket = Find(tpTier, "WeaponSocket_R");
                        Transform fp = ActivateWeapon(fpSocket, "VM_", id);
                        Transform tp = ActivateWeapon(tpSocket, "W3P_", id);

                        fpRoot.gameObject.SetActive(true);
                        tpRoot.gameObject.SetActive(false);
                        SampleIdle(fpTier);
                        WeaponPresentation presentation =
                            fp.GetComponent<WeaponPresentation>();
                        presentation.ApplyFirstPersonRigPose(fpRoot);
                        BindTarget(fpSocket, presentation.gripL);
                        FirstPersonArmPresentation armPresentation = null;
                        foreach (FirstPersonArmPresentation candidate in
                                 fpTier.GetComponentsInChildren<FirstPersonArmPresentation>(true))
                        {
                            Animator owner = candidate.GetComponent<Animator>();
                            if (owner != null && owner.isHuman) { armPresentation = candidate; break; }
                        }
                        if (armPresentation != null) armPresentation.ApplyNow(true);
                        BindTarget(tpSocket, tp.GetComponent<WeaponPresentation>().gripL);

                        camera.transform.SetPositionAndRotation(
                            cameraRig.position, cameraRig.rotation);
                        Capture(camera, Path.Combine(output,
                            "1p_" + armorTier.ToLowerInvariant() + "_" + id + ".png"));
                        if (armorTier == "Medium")
                        {
                            foreach (int fov in new[] { 60, 100 })
                            {
                                camera.fieldOfView = fov;
                                Capture(camera, Path.Combine(output,
                                    "1p_fov" + fov + "_medium_" + id + ".png"));
                            }
                            camera.fieldOfView = 75f;

                            WeaponMechanicalAnimator motion =
                                fp.GetComponent<WeaponMechanicalAnimator>();
                            if (motion != null)
                            {
                                motion.ResetPose();
                                motion.PreviewPose(0f, -1f);
                                Capture(camera, Path.Combine(output,
                                    "motion_idle_a_medium_" + id + ".png"));
                                motion.PreviewPose(motion.idlePeriod * .25f, -1f);
                                Capture(camera, Path.Combine(output,
                                    "motion_idle_b_medium_" + id + ".png"));
                                motion.ResetPose();
                                motion.PreviewPose(0f, .16f);
                                Capture(camera, Path.Combine(output,
                                    "motion_fire_medium_" + id + ".png"));
                                motion.ResetPose();
                            }
                        }

                        fpRoot.gameObject.SetActive(false);
                        tpRoot.gameObject.SetActive(true);
                        SampleIdle(tpTier);
                        camera.fieldOfView = 45f;
                        camera.transform.position = new Vector3(2.7f, 1.48f, .45f);
                        camera.transform.LookAt(new Vector3(0f, 1.20f, .18f));
                        Capture(camera, Path.Combine(output,
                            "3p_" + armorTier.ToLowerInvariant() + "_" + id + ".png"));
                        if (armorTier == "Medium")
                        {
                            camera.transform.position = new Vector3(0f, 1.48f, 2.8f);
                            camera.transform.LookAt(new Vector3(0f, 1.20f, .18f));
                            Capture(camera, Path.Combine(output,
                                "3p_front_medium_" + id + ".png"));
                            camera.transform.position = new Vector3(1.8f, 1.65f, -2.2f);
                            camera.transform.LookAt(new Vector3(0f, 1.28f, .45f));
                            Capture(camera, Path.Combine(output,
                                "3p_aim_medium_" + id + ".png"));
                        }
                        camera.fieldOfView = 75f;
                    }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(player);
                UnityEngine.Object.DestroyImmediate(cameraGo);
                UnityEngine.Object.DestroyImmediate(keyGo);
                UnityEngine.Object.DestroyImmediate(fillGo);
                UnityEngine.Object.DestroyImmediate(groundMaterial);
                UnityEngine.Object.DestroyImmediate(ground);
            }

            AssetDatabase.Refresh();
            Debug.Log("[ProjectGun] captured 117 " + TeamUtil.DisplayName(team) +
                      " framing and motion acceptance frames to " + output);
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

        static Transform ActivateWeapon(Transform socket, string prefix, string id)
        {
            Transform selected = null;
            foreach (Transform child in socket)
                if (child.name.StartsWith(prefix, StringComparison.Ordinal))
                {
                    bool active = child.name == prefix + id;
                    child.gameObject.SetActive(active);
                    if (active) selected = child;
                }
            return selected ?? throw new InvalidOperationException("Missing " + prefix + id);
        }

        static void BindTarget(Transform socket, Transform grip)
        {
            Transform target = socket.Find("LeftHandIKTarget");
            if (target != null) target.SetPositionAndRotation(grip.position, grip.rotation);
        }

        static void SampleIdle(Transform tier)
        {
            Animator animator = tier.GetComponentInChildren<Animator>(true);
            if (animator == null || !animator.gameObject.activeInHierarchy) return;
            AnimationClip clip = AssetDatabase.LoadAllAssetsAtPath(
                    CharacterPaths.FpClipDir + "Firstperson--Idle.anim.fbx")
                .OfType<AnimationClip>()
                .FirstOrDefault(c => !c.name.StartsWith("__preview__"));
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
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == name) return t;
            return null;
        }
    }
}
