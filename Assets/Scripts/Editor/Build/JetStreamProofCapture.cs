using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Captures the production Player prefab with its real emitter-owned jet streams.
    /// This is deliberately an audit-first capture: a missing or detached stream aborts
    /// the render instead of producing a misleading beauty reel.
    /// </summary>
    internal static class JetStreamProofCapture
    {
        const string PlayerPath = "Assets/Resources/Prefabs/Player/Player.prefab";
        const string OutputRoot = "Artifacts/jet-stream-proof";
        const int ProofLayer = 31;
        const int Width = 960;
        const int Height = 540;
        const int FramesPerVariation = 60;
        const float Dt = 1f / 20f;
        const float StageY = 10000f;

        static readonly BindingFlags PrivateInstance =
            BindingFlags.Instance | BindingFlags.NonPublic;

        [Serializable]
        sealed class ProofManifest
        {
            public string generatedUtc;
            public string sourcePrefab;
            public int fps;
            public int width;
            public int height;
            public List<VariationAudit> variations = new List<VariationAudit>();
        }

        [Serializable]
        sealed class VariationAudit
        {
            public string team;
            public string armor;
            public int expectedPhysicalEmitters;
            public int physicalEmitters;
            public int mainRibbons;
            public int wingtipVortices;
            public int smokeSystems;
            public int heatSystems;
            public int groundWashSystems;
            public string[] emitterNames;
            public string[] mainRibbonParents;
            public string[] vortexParents;
            public bool passed;
        }

        [MenuItem("Let Gravity Wait/Frame Flight/Capture Jet Stream Variation Proof")]
        internal static void Run()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPath);
            if (prefab == null)
                throw new InvalidOperationException("Missing production player: " + PlayerPath);

            string frames = Path.Combine(OutputRoot, "frames");
            if (Directory.Exists(frames)) Directory.Delete(frames, true);
            Directory.CreateDirectory(frames);

            var manifest = new ProofManifest
            {
                generatedUtc = DateTime.UtcNow.ToString("O"),
                sourcePrefab = PlayerPath,
                fps = Mathf.RoundToInt(1f / Dt),
                width = Width,
                height = Height,
            };

            GameObject cameraGo = new GameObject("JetStreamProofCamera")
                { hideFlags = HideFlags.HideAndDontSave };
            Camera camera = cameraGo.AddComponent<Camera>();
            camera.enabled = false;
            camera.fieldOfView = 48f;
            camera.aspect = Width / (float)Height;
            camera.nearClipPlane = .05f;
            camera.farClipPlane = 120f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(.012f, .019f, .035f, 1f);
            camera.allowHDR = true;
            camera.cullingMask = 1 << ProofLayer;

            GameObject key = CreateDirectional("JetStreamProofKey", 2.2f,
                new Color(1f, .83f, .66f), new Vector3(36f, -34f, 0f));
            GameObject fill = CreateDirectional("JetStreamProofFill", 1.0f,
                new Color(.32f, .56f, 1f), new Vector3(20f, 145f, 0f));
            GameObject rim = CreateDirectional("JetStreamProofRim", 1.5f,
                new Color(.22f, .80f, 1f), new Vector3(18f, 210f, 0f));
            GameObject floor = BuildFloor();

            AmbientMode oldAmbientMode = RenderSettings.ambientMode;
            Color oldAmbientLight = RenderSettings.ambientLight;
            float oldAmbientIntensity = RenderSettings.ambientIntensity;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(.10f, .14f, .22f);
            RenderSettings.ambientIntensity = .72f;

            int frameIndex = 0;
            try
            {
                foreach (Team team in new[] { Team.Alpha, Team.Beta })
                foreach (JetpackArmorTier tier in new[]
                {
                    JetpackArmorTier.Light,
                    JetpackArmorTier.Medium,
                    JetpackArmorTier.Heavy,
                })
                    CaptureVariation(prefab, camera, team, tier, frames,
                        ref frameIndex, manifest);

                File.WriteAllText(Path.Combine(OutputRoot, "manifest.json"),
                    JsonUtility.ToJson(manifest, true));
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
                UnityEngine.Object.DestroyImmediate(floor);
            }

            AssetDatabase.Refresh();
            Debug.Log($"[JetStreamProof] PASS: {manifest.variations.Count} production " +
                $"team/armor variations, {frameIndex} frames at {Width}x{Height}. " +
                "All streams resolve to physical JetEmitter_* transforms. Output: " +
                OutputRoot);
        }

        static void CaptureVariation(
            GameObject prefab, Camera camera, Team team, JetpackArmorTier tier,
            string frames, ref int frameIndex, ProofManifest manifest)
        {
            GameObject player = UnityEngine.Object.Instantiate(prefab);
            player.name = $"JetStreamProof_{team}_{tier}";
            player.hideFlags = HideFlags.HideAndDontSave;
            player.transform.SetPositionAndRotation(new Vector3(0f, StageY, 0f),
                Quaternion.identity);
            SetLayerRecursively(player.transform, ProofLayer);

            try
            {
                foreach (Camera embedded in player.GetComponentsInChildren<Camera>(true))
                    embedded.enabled = false;
                foreach (AudioSource source in player.GetComponentsInChildren<AudioSource>(true))
                    source.enabled = false;
                foreach (Collider collider in player.GetComponentsInChildren<Collider>(true))
                    collider.enabled = false;

                Transform firstPerson = Find(player.transform, "FirstPersonRig");
                Transform thirdPerson = Find(player.transform, "ThirdPersonBody");
                if (firstPerson == null || thirdPerson == null)
                    throw new InvalidOperationException("Player presentation roots missing.");
                firstPerson.gameObject.SetActive(false);
                thirdPerson.gameObject.SetActive(true);
                Transform armorRoot = ActivateTier(thirdPerson, tier);
                HideWeapons(armorRoot);

                PlayerAvatar avatar = player.GetComponent<PlayerAvatar>();
                ArmorVisualController armor = player.GetComponent<ArmorVisualController>();
                JetpackVisualController controller = player.GetComponent<JetpackVisualController>();
                if (controller == null)
                    throw new InvalidOperationException("Player lacks JetpackVisualController.");
                if (avatar != null) avatar.team = team;
                if (armor != null) armor.ApplyTeamPaint();
                ArmorDefinition definition = Resources.Load<ArmorDefinition>(
                    TarsiegePaths.ArmorDir + tier);
                if (definition == null)
                    throw new InvalidOperationException("Missing armor definition: " + tier);
                controller.ApplyArmorProfile(definition);
                controller.RefreshTeamMaterials();

                JetpackRigBinding rig = GetRig(controller, tier);
                VariationAudit audit = AuditRig(rig, team, tier);
                manifest.variations.Add(audit);

                WakePresentationProfile profile = controller.WakeProfile ??
                    Resources.Load<WakePresentationProfile>(
                        "Data/Presentation/WakePresentation");
                if (profile == null)
                    throw new InvalidOperationException("Wake presentation profile missing.");

                ConfigureTrails(rig.ribbons, camera, team, false);
                ConfigureTrails(rig.wingtipVortices, camera, team, true);
                foreach (MonoBehaviour behaviour in
                         player.GetComponentsInChildren<MonoBehaviour>(true))
                    if (!(behaviour is RibbonTrail)) behaviour.enabled = false;

                float now = 0f;
                for (int localFrame = 0; localFrame < FramesPerVariation; localFrame++)
                {
                    float t = localFrame / (FramesPerVariation - 1f);
                    now += Dt;
                    float speed = tier == JetpackArmorTier.Heavy ? 22f :
                        tier == JetpackArmorTier.Medium ? 26f : 30f;
                    Vector3 velocity = new Vector3(
                        Mathf.Sin(t * Mathf.PI * 2f) * 3.0f,
                        Mathf.Sin(t * Mathf.PI) * 1.1f,
                        speed);
                    player.transform.position += velocity * Dt;
                    player.transform.rotation = Quaternion.Euler(
                        Mathf.Sin(t * Mathf.PI * 2f) * 2f,
                        Mathf.Sin(t * Mathf.PI * 2f) * 4f, 0f);

                    JetpackPosture posture = t > .70f && t < .87f
                        ? JetpackPosture.Airbrake
                        : JetpackPosture.Thrust;
                    PoseHardware(controller, rig, tier, posture);
                    TickTrails(rig.ribbons, profile, tier, team,
                        WakeMovementState.Fly, velocity, now, false);
                    TickTrails(rig.wingtipVortices, profile, tier, team,
                        WakeMovementState.Fly, velocity, now, true);
                    TickParticles(rig.smokeParticles);
                    TickParticles(rig.heatParticles);
                    TickParticles(rig.groundWashParticles);

                    Vector3 focus = player.transform.position + Vector3.up * 1.35f;
                    Vector3 cameraOffset = tier == JetpackArmorTier.Heavy
                        ? new Vector3(3.5f, 2.15f, -7.8f)
                        : new Vector3(2.75f, 2.0f, -7.1f);
                    camera.transform.position = player.transform.position + cameraOffset;
                    camera.transform.LookAt(focus);
                    Capture(camera, Path.Combine(frames,
                        $"frame_{frameIndex:00000}.png"));
                    frameIndex++;
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(player);
            }
        }

        static VariationAudit AuditRig(
            JetpackRigBinding rig, Team team, JetpackArmorTier tier)
        {
            int expected = tier == JetpackArmorTier.Heavy ? 2 : 4;
            RequireLength(rig.nozzleTransforms, expected, tier, "physical emitters");
            RequireLength(rig.ribbons, expected, tier, "main ribbons");
            RequireLength(rig.wingtipVortices, expected, tier, "wingtip vortices");
            RequireLength(rig.smokeParticles, expected, tier, "smoke systems");
            RequireLength(rig.heatParticles, expected, tier, "heat systems");
            RequireLength(rig.groundWashParticles, expected, tier, "ground wash systems");

            for (int i = 0; i < expected; i++)
            {
                Transform emitter = rig.nozzleTransforms[i];
                if (emitter == null || !emitter.name.StartsWith("JetEmitter_",
                        StringComparison.Ordinal))
                    throw new InvalidOperationException($"{tier} emitter {i} is not physical.");
                RequireOwned(rig.ribbons[i].transform, emitter, tier, i, "main ribbon");
                RequireOwned(rig.wingtipVortices[i].transform, emitter, tier, i, "vortex");
                RequireOwned(rig.smokeParticles[i].transform, emitter, tier, i, "smoke");
                RequireOwned(rig.heatParticles[i].transform, emitter, tier, i, "heat");
                RequireOwned(rig.groundWashParticles[i].transform, emitter, tier, i,
                    "ground wash");
            }

            return new VariationAudit
            {
                team = team == Team.Alpha ? "Gale" : "Forge",
                armor = tier.ToString(),
                expectedPhysicalEmitters = expected,
                physicalEmitters = rig.nozzleTransforms.Length,
                mainRibbons = rig.ribbons.Length,
                wingtipVortices = rig.wingtipVortices.Length,
                smokeSystems = rig.smokeParticles.Length,
                heatSystems = rig.heatParticles.Length,
                groundWashSystems = rig.groundWashParticles.Length,
                emitterNames = rig.nozzleTransforms.Select(value => value.name).ToArray(),
                mainRibbonParents = rig.ribbons.Select(value => value.transform.parent.name).ToArray(),
                vortexParents = rig.wingtipVortices.Select(value => value.transform.parent.name).ToArray(),
                passed = true,
            };
        }

        static void RequireLength<T>(T[] values, int expected,
            JetpackArmorTier tier, string label) where T : UnityEngine.Object
        {
            if (values == null || values.Length != expected || values.Any(value => value == null))
                throw new InvalidOperationException(
                    $"{tier} {label}: expected {expected} non-null, got " +
                    (values == null ? "null" : values.Length.ToString()));
        }

        static void RequireOwned(Transform stream, Transform emitter,
            JetpackArmorTier tier, int index, string label)
        {
            if (stream == null || (stream != emitter && !stream.IsChildOf(emitter)))
                throw new InvalidOperationException(
                    $"{tier} {label} {index} is detached from {emitter.name}.");
        }

        static void ConfigureTrails(
            RibbonTrail[] trails, Camera camera, Team team, bool vortex)
        {
            FieldInfo cameraField = typeof(RibbonTrail).GetField(
                "_viewCamera", PrivateInstance);
            foreach (RibbonTrail trail in trails)
            {
                trail.gameObject.SetActive(true);
                trail.enabled = false;
                cameraField?.SetValue(trail, camera);
                if (vortex) trail.ConfigureWingtipVortex();
                trail.SetTeamColor(TeamUtil.AccentColor(team));
                trail.ClearRibbon();
            }
        }

        static void TickTrails(
            RibbonTrail[] trails, WakePresentationProfile profile,
            JetpackArmorTier tier, Team team, WakeMovementState state,
            Vector3 velocity, float now, bool vortex)
        {
            WakeStateStyle style = profile.GetStateStyle(state);
            WakeQualitySettings quality = profile.GetQuality(WakeQualityTier.Near);
            foreach (RibbonTrail trail in trails)
            {
                if (vortex) trail.ConfigureWingtipVortex();
                trail.SetPresentation(style, quality, profile.WidthFor(tier),
                    true, profile.keyCoreColor,
                    profile.KeyPulse(now) * profile.keyCoreBlend);
                trail.SetTeamColor(TeamUtil.AccentColor(team));
                trail.SetMotion(Mathf.Clamp01(velocity.magnitude / 50f), velocity,
                    -velocity.normalized);
                trail.SetEmitting(true, false);
                trail.PresentationTick(now, Dt);
            }
        }

        static void TickParticles(ParticleSystem[] systems)
        {
            foreach (ParticleSystem system in systems)
            {
                if (!system.isPlaying) system.Play(true);
                system.Simulate(Dt, true, false, true);
            }
        }

        static void PoseHardware(
            JetpackVisualController controller, JetpackRigBinding rig,
            JetpackArmorTier tier, JetpackPosture posture)
        {
            JetpackPostureSet postureSet = (JetpackPostureSet)typeof(JetpackVisualController)
                .GetField("postureSet", PrivateInstance)?.GetValue(controller);
            if (postureSet == null) return;
            for (int i = 0; i < rig.podPivots.Length; i++)
                rig.podPivots[i].localRotation =
                    postureSet.GetPose(tier, posture, i).restRotation;
            for (int i = 0; i < rig.wingRolls.Length; i++)
            {
                float flight = tier == JetpackArmorTier.Light ? 12f :
                    tier == JetpackArmorTier.Medium ? 9f : 7f;
                float side = (i & 1) == 0 ? -1f : 1f;
                rig.wingRolls[i].localRotation = Quaternion.Euler(
                    0f, flight * side, 0f);
            }
        }

        static JetpackRigBinding GetRig(
            JetpackVisualController controller, JetpackArmorTier tier)
        {
            var rigs = (JetpackRigBinding[])typeof(JetpackVisualController)
                .GetField("armorRigs", PrivateInstance)?.GetValue(controller);
            if (rigs == null)
                throw new InvalidOperationException("Player armor rig bindings missing.");
            return rigs.First(value => value.tier == tier);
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

        static GameObject BuildFloor()
        {
            GameObject floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
            floor.name = "JetStreamProofFloor";
            floor.hideFlags = HideFlags.HideAndDontSave;
            floor.layer = ProofLayer;
            floor.transform.position = new Vector3(0f, StageY - .03f, 55f);
            floor.transform.localScale = new Vector3(8f, 1f, 14f);
            UnityEngine.Object.DestroyImmediate(floor.GetComponent<Collider>());
            Renderer renderer = floor.GetComponent<Renderer>();
            Shader shader = Shader.Find("Universal Render Pipeline/Lit") ??
                Shader.Find("Standard");
            Material material = new Material(shader)
                { hideFlags = HideFlags.HideAndDontSave };
            material.color = new Color(.045f, .065f, .10f, 1f);
            renderer.sharedMaterial = material;
            return floor;
        }

        static GameObject CreateDirectional(
            string name, float intensity, Color color, Vector3 rotation)
        {
            GameObject go = new GameObject(name)
                { hideFlags = HideFlags.HideAndDontSave, layer = ProofLayer };
            Light light = go.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = intensity;
            light.color = color;
            light.shadows = LightShadows.Soft;
            light.cullingMask = 1 << ProofLayer;
            go.transform.rotation = Quaternion.Euler(rotation);
            return go;
        }

        static void Capture(Camera camera, string path)
        {
            var rt = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32)
                { antiAliasing = 2, hideFlags = HideFlags.HideAndDontSave };
            var texture = new Texture2D(Width, Height, TextureFormat.RGB24, false)
                { hideFlags = HideFlags.HideAndDontSave };
            RenderTexture previous = RenderTexture.active;
            camera.targetTexture = rt;
            camera.Render();
            RenderTexture.active = rt;
            texture.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
            texture.Apply();
            File.WriteAllBytes(path, texture.EncodeToPNG());
            camera.targetTexture = null;
            RenderTexture.active = previous;
            rt.Release();
            UnityEngine.Object.DestroyImmediate(texture);
            UnityEngine.Object.DestroyImmediate(rt);
        }

        static void SetLayerRecursively(Transform root, int layer)
        {
            root.gameObject.layer = layer;
            foreach (Transform child in root)
                SetLayerRecursively(child, layer);
        }
    }
}
