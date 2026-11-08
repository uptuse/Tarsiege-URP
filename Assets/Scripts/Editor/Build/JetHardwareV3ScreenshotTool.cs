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
    /// Isolated matched review plates for the approved production hardware. The capture
    /// layer excludes every object in the user's active scene, so each image shows
    /// exactly one approved armor, one physical 4/4/2 rig, and no arbitrary wakes.
    /// </summary>
    internal static class JetHardwareV3ScreenshotTool
    {
        const string PlayerPath = "Assets/Resources/Prefabs/Player/Player.prefab";
        const string Output = "Artifacts/jet-hardware-v3/unity-review";
        const int PreviewLayer = 31;
        const int Size = 900;

        static readonly BindingFlags PrivateInstance =
            BindingFlags.Instance | BindingFlags.NonPublic;

        [MenuItem("Let Gravity Wait/Frame Flight/Capture Approved V3 Hardware Review")]
        internal static void Run()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPath);
            if (prefab == null) throw new InvalidOperationException("Missing " + PlayerPath);
            Directory.CreateDirectory(Output);

            GameObject cameraGo = new GameObject("JetHardwareV3ReviewCamera")
                { hideFlags = HideFlags.HideAndDontSave };
            Camera camera = cameraGo.AddComponent<Camera>();
            camera.fieldOfView = 31f;
            camera.aspect = 1f;
            camera.nearClipPlane = 0.025f;
            camera.farClipPlane = 30f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.018f, 0.025f, 0.042f);
            camera.allowHDR = true;
            camera.cullingMask = 1 << PreviewLayer;

            GameObject keyGo = CreateDirectional(
                "JetHardwareV3ReviewKey", 2.15f, new Color(1f, .84f, .68f),
                new Vector3(32f, -35f, 0f));
            GameObject fillGo = CreateDirectional(
                "JetHardwareV3ReviewFill", .92f, new Color(.38f, .60f, 1f),
                new Vector3(18f, 140f, 0f));
            GameObject rimGo = CreateDirectional(
                "JetHardwareV3ReviewRim", 1.35f, new Color(.30f, .88f, 1f),
                new Vector3(20f, 205f, 0f));

            AmbientMode oldAmbientMode = RenderSettings.ambientMode;
            Color oldAmbientLight = RenderSettings.ambientLight;
            float oldAmbientIntensity = RenderSettings.ambientIntensity;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(.13f, .16f, .22f);
            RenderSettings.ambientIntensity = .68f;

            try
            {
                foreach (Team team in new[] { Team.Alpha, Team.Beta })
                    foreach (JetpackArmorTier tier in new[]
                    {
                        JetpackArmorTier.Light,
                        JetpackArmorTier.Medium,
                        JetpackArmorTier.Heavy,
                    })
                        CaptureCombination(prefab, camera, team, tier);
            }
            finally
            {
                RenderSettings.ambientMode = oldAmbientMode;
                RenderSettings.ambientLight = oldAmbientLight;
                RenderSettings.ambientIntensity = oldAmbientIntensity;
                UnityEngine.Object.DestroyImmediate(cameraGo);
                UnityEngine.Object.DestroyImmediate(keyGo);
                UnityEngine.Object.DestroyImmediate(fillGo);
                UnityEngine.Object.DestroyImmediate(rimGo);
            }

            AssetDatabase.Refresh();
            Debug.Log("[JetHardwareV3] captured 24 isolated hardware review plates to " +
                Output);
        }

        static void CaptureCombination(
            GameObject prefab, Camera camera, Team team, JetpackArmorTier tier)
        {
            GameObject player = UnityEngine.Object.Instantiate(prefab);
            player.name = "JetHardwareV3ReviewPlayer";
            player.hideFlags = HideFlags.HideAndDontSave;
            player.transform.SetPositionAndRotation(new Vector3(0f, 10000f, 0f),
                Quaternion.identity);
            SetLayerRecursively(player.transform, PreviewLayer);

            try
            {
                foreach (Camera embedded in player.GetComponentsInChildren<Camera>(true))
                    embedded.enabled = false;
                Transform fpRoot = Find(player.transform, "FirstPersonRig");
                Transform tpRoot = Find(player.transform, "ThirdPersonBody");
                if (fpRoot == null || tpRoot == null)
                    throw new InvalidOperationException("Player presentation roots missing.");
                fpRoot.gameObject.SetActive(false);
                tpRoot.gameObject.SetActive(true);

                Transform armorRoot = ActivateTier(tpRoot, tier.ToString());
                HideWeapons(armorRoot);

                PlayerAvatar avatar = player.GetComponent<PlayerAvatar>();
                ArmorVisualController armor = player.GetComponent<ArmorVisualController>();
                JetpackVisualController jetpack = player.GetComponent<JetpackVisualController>();
                if (avatar != null) avatar.team = team;
                if (armor != null) armor.ApplyTeamPaint();
                if (jetpack == null)
                    throw new InvalidOperationException("Player lacks JetpackVisualController.");
                jetpack.ApplyArmorProfile(Resources.Load<ArmorDefinition>(
                    TarsiegePaths.ArmorDir + tier));
                jetpack.RefreshTeamMaterials();

                string teamName = team == Team.Alpha ? "gale" : "forge";
                string tierName = tier.ToString().ToLowerInvariant();
                string folder = Path.Combine(Output, teamName, tierName);
                Directory.CreateDirectory(folder);

                PoseHardware(jetpack, tier, JetpackPosture.Thrust, false);
                PoseCamera(camera, new Vector3(-2.55f, 10001.62f, -3.05f),
                    new Vector3(0f, 10001.28f, -.05f));
                Capture(camera, Path.Combine(folder, "flight_threequarter.png"));
                PoseCamera(camera, new Vector3(0f, 10001.55f, -3.75f),
                    new Vector3(0f, 10001.30f, -.05f));
                Capture(camera, Path.Combine(folder, "flight_back.png"));

                PoseHardware(jetpack, tier, JetpackPosture.Airbrake, false);
                Capture(camera, Path.Combine(folder, "airbrake_back.png"));

                PoseHardware(jetpack, tier, JetpackPosture.Stowed, true);
                Capture(camera, Path.Combine(folder, "stowed_back.png"));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(player);
            }
        }

        static void PoseHardware(
            JetpackVisualController controller,
            JetpackArmorTier tier,
            JetpackPosture posture,
            bool collapse)
        {
            var rigs = (JetpackRigBinding[])typeof(JetpackVisualController)
                .GetField("armorRigs", PrivateInstance).GetValue(controller);
            var postureSet = (JetpackPostureSet)typeof(JetpackVisualController)
                .GetField("postureSet", PrivateInstance).GetValue(controller);
            JetpackRigBinding rig = rigs.First(value => value.tier == tier);
            for (int i = 0; i < rig.podPivots.Length; i++)
                rig.podPivots[i].localRotation =
                    postureSet.GetPose(tier, posture, i).restRotation;

            float deployment = posture == JetpackPosture.Stowed ? 0f : 1f;
            for (int i = 0; i < rig.wingRolls.Length; i++)
            {
                float stowed = tier == JetpackArmorTier.Light ? 76f :
                    tier == JetpackArmorTier.Medium ? (i < 2 ? 18f : 68f) : 48f;
                float flight = tier == JetpackArmorTier.Light ? 12f :
                    tier == JetpackArmorTier.Medium ? 9f : 7f;
                float side = (i & 1) == 0 ? -1f : 1f;
                rig.wingRolls[i].localRotation = Quaternion.Euler(
                    0f, Mathf.Lerp(stowed, flight, deployment) * side, 0f);
            }

            if (collapse)
                for (int i = 0; i < rig.telescopingStages.Length; i++)
                {
                    if (i >= rig.nozzleTransforms.Length ||
                        rig.telescopingStages[i] == null ||
                        rig.nozzleTransforms[i] == null) continue;
                    float collapseRatio = tier == JetpackArmorTier.Heavy ? .20f : .27f;
                    float inward = Mathf.Abs(rig.nozzleTransforms[i].localPosition.y) *
                        collapseRatio;
                    rig.telescopingStages[i].localPosition += Vector3.up * inward;
                    rig.nozzleTransforms[i].localPosition += Vector3.up * inward;
                }

            LayoutActuators(rig, controller.JetpackRoot);
        }

        static void LayoutActuators(JetpackRigBinding rig, Transform root)
        {
            for (int i = 0; i < rig.actuatorAnchors.Length; i++)
            {
                Vector3 start = rig.actuatorAnchors[i].position;
                Vector3 end = rig.actuatorAttaches[i].position;
                PlaceSegment(rig.actuatorBarrels[i], start,
                    Vector3.Lerp(start, end, .58f), root.up);
                PlaceSegment(rig.actuatorPistons[i],
                    Vector3.Lerp(start, end, .42f), end, root.up);
            }
        }

        static void PlaceSegment(
            Transform segment, Vector3 start, Vector3 end, Vector3 up)
        {
            Vector3 delta = end - start;
            float length = delta.magnitude;
            if (length < .0001f) return;
            segment.SetPositionAndRotation((start + end) * .5f,
                Quaternion.LookRotation(delta / length, up));
            Vector3 scale = segment.localScale;
            float parentScale = segment.parent != null
                ? Mathf.Max(.0001f, segment.parent.lossyScale.z)
                : 1f;
            scale.z = length / parentScale;
            segment.localScale = scale;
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
                .FirstOrDefault(value => !value.name.StartsWith("__preview__"));
            if (clip == null) return;
            clip.SampleAnimation(animator.gameObject, 0f);
            animator.Update(0f);
        }

        static GameObject CreateDirectional(
            string name, float intensity, Color color, Vector3 rotation)
        {
            GameObject go = new GameObject(name) { hideFlags = HideFlags.HideAndDontSave };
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
            var rt = new RenderTexture(Size, Size, 24, RenderTextureFormat.ARGB32)
                { antiAliasing = 4, hideFlags = HideFlags.HideAndDontSave };
            var texture = new Texture2D(Size, Size, TextureFormat.RGB24, false)
                { hideFlags = HideFlags.HideAndDontSave };
            RenderTexture previous = RenderTexture.active;
            camera.targetTexture = rt;
            camera.Render();
            RenderTexture.active = rt;
            texture.ReadPixels(new Rect(0, 0, Size, Size), 0, 0);
            texture.Apply();
            File.WriteAllBytes(path, texture.EncodeToPNG());
            camera.targetTexture = null;
            RenderTexture.active = previous;
            rt.Release();
            UnityEngine.Object.DestroyImmediate(texture);
            UnityEngine.Object.DestroyImmediate(rt);
        }

        static Transform Find(Transform root, string name)
        {
            foreach (Transform value in root.GetComponentsInChildren<Transform>(true))
                if (value.name == name) return value;
            return null;
        }

        static void SetLayerRecursively(Transform root, int layer)
        {
            root.gameObject.layer = layer;
            foreach (Transform child in root)
                SetLayerRecursively(child, layer);
        }
    }
}
