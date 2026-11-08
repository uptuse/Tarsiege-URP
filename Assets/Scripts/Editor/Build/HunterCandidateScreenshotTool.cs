using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Neutral evaluation render for the unused Hunter body from the same FaxLab
    /// family as Tactical/Roamer and Exterminator/Breaker. This never mutates the
    /// source prefab or material assets.
    /// </summary>
    internal static class HunterCandidateScreenshotTool
    {
        const string PrefabPath =
            "Assets/FaxLab3D/SciFiRobotCharactersPack/Prefabs/Hunter_Base.prefab";
        const string PosePath =
            "Assets/FaxLab3D/SciFiRobotCharactersPack/Animation/ANM_Hunter_Poses.fbx";
        const string NeutralBasePath =
            "Assets/FaxLab3D/SciFiRobotCharactersPack/Textures/" +
            "T_Hunter_BaseColor_NeutralPaint.png";
        const string Output = "Artifacts/team-identity/armor-candidates/hunter";
        const int Width = 800;
        const int Height = 800;

        [MenuItem("Let Gravity Wait/Armor/Capture Hunter Light Candidate")]
        internal static void Run()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            Texture2D neutralBase =
                AssetDatabase.LoadAssetAtPath<Texture2D>(NeutralBasePath);
            ArtDirectionProfile art = Resources.Load<ArtDirectionProfile>(
                "Data/Presentation/ArtDirection");
            if (prefab == null || neutralBase == null || art == null)
                throw new InvalidOperationException("Hunter candidate capture inputs missing");

            Directory.CreateDirectory(Output);
            GameObject hunter = UnityEngine.Object.Instantiate(prefab);
            hunter.name = "HunterLightCandidate";
            hunter.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            foreach (LODGroup lod in hunter.GetComponentsInChildren<LODGroup>(true))
                lod.ForceLOD(0);

            Material sourceMaterial = hunter.GetComponentInChildren<Renderer>(true)
                .sharedMaterial;
            Material candidateMaterial = new Material(sourceMaterial)
            {
                name = "M_Hunter_CandidateRuntime"
            };
            candidateMaterial.SetTexture("_BaseColor", neutralBase);
            foreach (Renderer renderer in hunter.GetComponentsInChildren<Renderer>(true))
                renderer.sharedMaterial = candidateMaterial;

            GameObject cameraGo = new GameObject("HunterCandidateCamera");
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
                "HunterCandidateKey", 1.65f, Color.white, new Vector3(32f, -38f, 0f));
            GameObject fillGo = CreateDirectional(
                "HunterCandidateFill", .72f, new Color(.55f, .72f, 1f),
                new Vector3(18f, 142f, 0f));
            GameObject rimGo = CreateDirectional(
                "HunterCandidateRim", .95f, new Color(.58f, .88f, 1f),
                new Vector3(24f, 202f, 0f));

            GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "HunterCandidateGround";
            ground.transform.localScale = Vector3.one * 4f;
            Material groundMaterial = new Material(
                Shader.Find("Universal Render Pipeline/Lit"));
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
                SampleIdle(hunter);
                foreach (Team team in new[] { Team.Alpha, Team.Beta })
                {
                    ApplyTeam(hunter, art, team);
                    string teamName = team == Team.Alpha ? "gale" : "forge";
                    string output = Path.Combine(Output, teamName);
                    Directory.CreateDirectory(output);

                    PoseCamera(camera, new Vector3(0f, 1.48f, 3.7f),
                        new Vector3(0f, 1.20f, .02f));
                    Capture(camera, Path.Combine(output, "front.png"));

                    PoseCamera(camera, new Vector3(2.85f, 1.58f, 2.65f),
                        new Vector3(0f, 1.22f, 0f));
                    Capture(camera, Path.Combine(output, "threequarter.png"));

                    PoseCamera(camera, new Vector3(-2.30f, 1.60f, -3.05f),
                        new Vector3(0f, 1.22f, 0f));
                    Capture(camera, Path.Combine(output, "back.png"));
                }
            }
            finally
            {
                RenderSettings.ambientMode = oldAmbientMode;
                RenderSettings.ambientLight = oldAmbientLight;
                RenderSettings.ambientIntensity = oldAmbientIntensity;
                UnityEngine.Object.DestroyImmediate(hunter);
                UnityEngine.Object.DestroyImmediate(candidateMaterial);
                UnityEngine.Object.DestroyImmediate(cameraGo);
                UnityEngine.Object.DestroyImmediate(keyGo);
                UnityEngine.Object.DestroyImmediate(fillGo);
                UnityEngine.Object.DestroyImmediate(rimGo);
                UnityEngine.Object.DestroyImmediate(groundMaterial);
                UnityEngine.Object.DestroyImmediate(ground);
            }

            AssetDatabase.Refresh();
            Debug.Log("[HunterCandidate] captured six non-destructive team proof frames to " +
                      Output);
        }

        static void ApplyTeam(GameObject hunter, ArtDirectionProfile art, Team team)
        {
            Color ceramic = art.ArmorSecondary(team);
            Color emissive = art.ArmorEmissive(team);
            emissive *= art.armorAccentEmissive;
            emissive.a = 1f;
            var block = new MaterialPropertyBlock();
            foreach (Renderer renderer in hunter.GetComponentsInChildren<Renderer>(true))
            {
                renderer.GetPropertyBlock(block);
                block.SetColor("_PaintColor", ceramic);
                block.SetColor("_EmissiveColor", emissive);
                renderer.SetPropertyBlock(block);
            }
        }

        static void SampleIdle(GameObject hunter)
        {
            Animator animator = hunter.GetComponentInChildren<Animator>(true);
            if (animator == null) return;
            AnimationClip clip = AssetDatabase.LoadAllAssetsAtPath(PosePath)
                .OfType<AnimationClip>()
                .FirstOrDefault(c => c.name == "root|IdlePose");
            if (clip != null) clip.SampleAnimation(animator.gameObject, 0f);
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
    }
}
