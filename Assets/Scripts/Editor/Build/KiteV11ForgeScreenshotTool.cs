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
    /// Captures the currently production-wired Light/Kite model from the actual Player
    /// prefab. Uses the real humanoid avatar, 3P animation clips, team materials, and
    /// Light jetpack binding. It never saves the temporary scene objects.
    /// </summary>
    internal static class KiteV11ForgeScreenshotTool
    {
        const string PlayerPath = "Assets/Resources/Prefabs/Player/Player.prefab";
        const string Output =
            "Artifacts/concepts/light-hunter-rescue/v11-unity-3p-forge";
        const int Width = 1000;
        const int Height = 1000;

        [MenuItem("Let Gravity Wait/Armor/Capture Kite V11 Forge In-Game 3P")]
        internal static void Run()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPath);
            if (prefab == null)
                throw new InvalidOperationException("Missing " + PlayerPath);

            Directory.CreateDirectory(Output);
            GameObject player = UnityEngine.Object.Instantiate(prefab);
            player.name = "KiteV11ForgeInGameCapture";
            player.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

            GameObject cameraGo = new GameObject("KiteV11CaptureCamera");
            Camera camera = cameraGo.AddComponent<Camera>();
            camera.fieldOfView = 34f;
            camera.aspect = 1f;
            camera.nearClipPlane = .025f;
            camera.farClipPlane = 100f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(.018f, .027f, .042f);
            camera.allowHDR = true;
            camera.cullingMask = ~0;

            GameObject keyGo = CreateDirectional(
                "KiteV11Key", 2.05f, Color.white, new Vector3(30f, -38f, 0f));
            GameObject fillGo = CreateDirectional(
                "KiteV11Fill", .88f, new Color(.48f, .68f, 1f),
                new Vector3(16f, 142f, 0f));
            GameObject rimGo = CreateDirectional(
                "KiteV11Rim", 1.05f, new Color(.46f, .88f, 1f),
                new Vector3(22f, 205f, 0f));

            GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "KiteV11Ground";
            ground.transform.localScale = Vector3.one * 4f;
            ground.transform.position = Vector3.zero;
            Material groundMaterial = new Material(
                Shader.Find("Universal Render Pipeline/Lit"));
            groundMaterial.SetColor("_BaseColor", new Color(.045f, .058f, .076f));
            groundMaterial.SetFloat("_Smoothness", .16f);
            ground.GetComponent<Renderer>().sharedMaterial = groundMaterial;

            AmbientMode oldAmbientMode = RenderSettings.ambientMode;
            Color oldAmbientLight = RenderSettings.ambientLight;
            float oldAmbientIntensity = RenderSettings.ambientIntensity;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(.19f, .22f, .28f);
            RenderSettings.ambientIntensity = .90f;

            try
            {
                foreach (Camera embedded in player.GetComponentsInChildren<Camera>(true))
                    embedded.enabled = false;
                foreach (TrailRenderer trail in
                         player.GetComponentsInChildren<TrailRenderer>(true))
                {
                    trail.emitting = false;
                    trail.Clear();
                }
                foreach (ParticleSystem particles in
                         player.GetComponentsInChildren<ParticleSystem>(true))
                    particles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

                Transform firstPerson = Find(player.transform, "FirstPersonRig");
                Transform thirdPerson = Find(player.transform, "ThirdPersonBody");
                if (thirdPerson == null)
                    throw new InvalidOperationException(
                        "Player prefab has no ThirdPersonBody.");
                if (firstPerson != null) firstPerson.gameObject.SetActive(false);
                thirdPerson.gameObject.SetActive(true);

                Transform tier = ActivateLightTier(thirdPerson);
                HideWeapons(tier);

                PlayerAvatar avatar = player.GetComponent<PlayerAvatar>();
                if (avatar != null) avatar.team = Team.Beta;
                ArmorVisualController armor =
                    player.GetComponent<ArmorVisualController>();
                if (armor != null) armor.ApplyTeamPaint();

                JetpackVisualController jetpack =
                    player.GetComponent<JetpackVisualController>();
                ArmorDefinition light = Resources.Load<ArmorDefinition>(
                    TarsiegePaths.ArmorDir + "Light");
                if (jetpack != null)
                {
                    jetpack.ApplyArmorProfile(light);
                    jetpack.RefreshTeamMaterials();
                }

                Transform jetpackRoot = jetpack != null ? jetpack.ThirdPersonJetpackRoot : null;
                if (jetpackRoot != null) jetpackRoot.gameObject.SetActive(false);

                SamplePose(tier, "Stand--Idle", .20f);
                PoseCamera(camera, new Vector3(0f, 1.38f, 4.15f),
                    new Vector3(0f, 1.18f, .02f));
                Capture(camera, Path.Combine(Output, "front.png"));

                PoseCamera(camera, new Vector3(4.15f, 1.38f, 0f),
                    new Vector3(0f, 1.18f, 0f));
                Capture(camera, Path.Combine(Output, "side.png"));

                PoseCamera(camera, new Vector3(0f, 1.40f, -4.15f),
                    new Vector3(0f, 1.20f, -.02f));
                Capture(camera, Path.Combine(Output, "back.png"));

                // The airborne frame is sampled from the exact 3P clip used by the
                // production InAir/Ski controller. Elevation is presentation-only.
                if (jetpackRoot != null) jetpackRoot.gameObject.SetActive(true);
                SamplePose(tier, "Jump--InAir_Sprint", .48f);
                thirdPerson.position = new Vector3(0f, 1.12f, 0f);
                PoseCamera(camera, new Vector3(3.75f, 2.45f, 4.15f),
                    new Vector3(0f, 1.92f, .05f));
                Capture(camera, Path.Combine(Output, "flying.png"));

                // The production Ski blend uses the same high-speed airborne clip.
                // Force the real Light jetpack's two ski elements through its private
                // deployment driver so this still uses production geometry and fit.
                thirdPerson.position = Vector3.zero;
                thirdPerson.localRotation = Quaternion.Euler(11f, 0f, 0f);
                SamplePose(tier, "Jump--InAir_Sprint", .76f);
                if (jetpack != null)
                    ForceSkiDeployment(player, jetpack);
                PoseCamera(camera, new Vector3(4.05f, 1.72f, 4.05f),
                    new Vector3(0f, 1.10f, .16f));
                Capture(camera, Path.Combine(Output, "skiing.png"));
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
            Debug.Log("[KiteV11ForgeInGame] captured front/back/side/flying/skiing to " +
                      Output);
        }

        static Transform ActivateLightTier(Transform root)
        {
            Transform selected = null;
            foreach (Transform child in root)
            {
                if (!child.name.StartsWith("TIER_", StringComparison.Ordinal))
                    continue;
                bool active = child.name == "TIER_Light";
                child.gameObject.SetActive(active);
                if (active) selected = child;
            }
            return selected ?? throw new InvalidOperationException("Missing TIER_Light");
        }

        static void HideWeapons(Transform tier)
        {
            Transform socket = Find(tier, "WeaponSocket_R");
            if (socket == null) return;
            foreach (Transform child in socket)
                if (child.name.StartsWith("W3P_", StringComparison.Ordinal))
                    child.gameObject.SetActive(false);
        }

        static void SamplePose(Transform tier, string clipName, float normalizedTime)
        {
            Animator animator = tier.GetComponentInChildren<Animator>(true);
            if (animator == null)
                throw new InvalidOperationException("Kite tier has no Animator.");
            string path = CharacterPaths.TpClipDir + clipName + ".anim.fbx";
            AnimationClip clip = AssetDatabase.LoadAllAssetsAtPath(path)
                .OfType<AnimationClip>()
                .FirstOrDefault(c => !c.name.StartsWith("__preview__"));
            if (clip == null)
                throw new InvalidOperationException("Missing pose clip " + path);
            clip.SampleAnimation(animator.gameObject,
                Mathf.Clamp01(normalizedTime) * clip.length);
            animator.Update(0f);
        }

        static void ForceSkiDeployment(
            GameObject player, JetpackVisualController jetpack)
        {
            JetpackMotionState motion = player.GetComponent<JetpackMotionState>();
            if (motion == null) return;

            FieldInfo stateField = typeof(JetpackMotionState).GetField(
                "state", BindingFlags.Instance | BindingFlags.NonPublic);
            MethodInfo drive = typeof(JetpackVisualController).GetMethod(
                "DriveSkiDeployment",
                BindingFlags.Instance | BindingFlags.NonPublic);
            if (stateField == null || drive == null)
                throw new MissingMemberException(
                    "Jetpack ski preview reflection binding drifted.");

            JetpackMotionState.Snapshot state = motion.Current;
            state.posture = JetpackPosture.Ski;
            state.postureBlend = 1f;
            state.grounded = true;
            state.speed01 = .78f;
            state.localVelocity = new Vector3(0f, 0f, 32f);
            stateField.SetValue(motion, state);

            // Two 0.65-second steps take the production deployment exactly to 1.0.
            drive.Invoke(jetpack, new object[] { .65f });
            drive.Invoke(jetpack, new object[] { .65f });
        }

        static GameObject CreateDirectional(
            string name, float intensity, Color color, Vector3 rotation)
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

        static void PoseCamera(Camera camera, Vector3 position, Vector3 target)
        {
            camera.transform.position = position;
            camera.transform.LookAt(target);
        }

        static void Capture(Camera camera, string path)
        {
            RenderTexture rt = new RenderTexture(
                Width, Height, 24, RenderTextureFormat.ARGB32)
            {
                antiAliasing = 4
            };
            Texture2D texture = new Texture2D(
                Width, Height, TextureFormat.RGB24, false);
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
            if (root == null) return null;
            foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
                if (child.name == name) return child;
            return null;
        }
    }
}
