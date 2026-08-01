#if UNITY_EDITOR
using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Renders the shipping tier prefab and runtime armor MPBs inside the real
    /// sandbox HDRP scene under four representative weather states. The scene is
    /// opened read-only and never saved.
    /// </summary>
    internal static class ArmorMaterialShot
    {
        const string ScenePath = "Assets/Scenes/TarsiegeSandbox.unity";
        const string BodyPath =
            "Assets/Resources/Prefabs/Character/TerraformerBody_3P.prefab";
        const string TextureRoot = "Assets/Textures/Character/T_";
        const int Width = 1800;
        const int Height = 1100;

        struct LightingState
        {
            public string name;
            public float time;
            public float storm;

            public LightingState(string name, float time, float storm)
            {
                this.name = name;
                this.time = time;
                this.storm = storm;
            }
        }

        internal static void Run()
        {
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            Terrain terrain = Terrain.activeTerrain;
            if (terrain == null)
                throw new InvalidOperationException("No terrain in " + ScenePath);

            var bodyPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(BodyPath);
            var profile = Resources.Load<ArtDirectionProfile>(
                "Data/Presentation/ArtDirection");
            if (bodyPrefab == null || profile == null)
                throw new InvalidOperationException(
                    "Armor material capture inputs are missing.");

            var controls = new[]
            {
                AssetDatabase.LoadAssetAtPath<Texture2D>(
                    TextureRoot + "Hunter_ArmorControl.png"),
                AssetDatabase.LoadAssetAtPath<Texture2D>(
                    TextureRoot + "Tactical_ArmorControl.png"),
                AssetDatabase.LoadAssetAtPath<Texture2D>(
                    TextureRoot + "Exterminator_ArmorControl.png"),
            };
            string[] tiers = { "Light", "Medium", "Heavy" };
            Team[] teams = { Team.Alpha, Team.Beta, Team.Neutral };

            Vector3 centre = OnTerrain(terrain, new Vector2(852f, 941f));
            var captureRoot = new GameObject("__ArmorMaterialCapture");
            for (int row = 0; row < teams.Length; row++)
                for (int col = 0; col < tiers.Length; col++)
                {
                    var body = (GameObject)PrefabUtility.InstantiatePrefab(bodyPrefab);
                    body.name = teams[row] + "_" + tiers[col];
                    body.transform.SetParent(captureRoot.transform, true);
                    Vector3 flat = centre +
                        new Vector3((col - 1) * 3.1f, 0f, (1 - row) * 4.0f);
                    body.transform.position = OnTerrain(
                        terrain, new Vector2(flat.x, flat.z));
                    body.transform.rotation = Quaternion.Euler(0f, 180f, 0f);
                    ConfigureTier(body.transform, tiers[col]);
                    HideWeapons(body.transform);
                    ApplyPaint(
                        body.transform, teams[row], profile, controls[col],
                        controls[1]);
                }

            string output = Path.Combine(
                Forge.ProjectRoot, "Screenshots", "ArmorTwoTone", "HDRP");
            Directory.CreateDirectory(output);

            var cameraGo = new GameObject("__ArmorMaterialCamera");
            var camera = cameraGo.AddComponent<Camera>();
            cameraGo.AddComponent<HDAdditionalCameraData>();
            camera.fieldOfView = 34f;
            camera.nearClipPlane = 0.1f;
            camera.farClipPlane = 8000f;
            camera.transform.position = centre + new Vector3(7f, 4.2f, -13f);
            camera.transform.LookAt(centre + new Vector3(0f, 1.25f, 0f));

            SkyDirector sky = UnityEngine.Object.FindFirstObjectByType<SkyDirector>(
                FindObjectsInactive.Include);
            float oldTime = sky != null ? sky.TimeOfDay01 : 0f;
            float oldStorm = sky != null ? sky.StormWeight01 : 0f;
            LightingState[] states =
            {
                new LightingState("clear_day", 0.638f, 0f),
                new LightingState("dusk", 0.80f, 0f),
                new LightingState("overcast", 0.638f, 0.55f),
                new LightingState("full_storm", 0.638f, 1f),
            };

            try
            {
                foreach (LightingState state in states)
                {
                    if (sky != null)
                    {
                        sky.TimeOfDay01 = state.time;
                        sky.StormWeight01 = state.storm;
                        sky.ApplyImmediate();
                    }
                    Capture(camera, Path.Combine(output, state.name + ".png"));
                }
            }
            finally
            {
                if (sky != null)
                {
                    sky.TimeOfDay01 = oldTime;
                    sky.StormWeight01 = oldStorm;
                    sky.ApplyImmediate();
                }
                UnityEngine.Object.DestroyImmediate(cameraGo);
                UnityEngine.Object.DestroyImmediate(captureRoot);
            }

            Debug.Log("[ArmorMaterialShot] HDRP captures written to " + output);
        }

        static Vector3 OnTerrain(Terrain terrain, Vector2 xz)
        {
            var p = new Vector3(xz.x, 0f, xz.y);
            p.y = terrain.SampleHeight(p) + terrain.transform.position.y;
            return p;
        }

        static void ConfigureTier(Transform body, string tier)
        {
            foreach (Transform child in body)
                if (child.name.StartsWith("TIER_", StringComparison.Ordinal))
                    child.gameObject.SetActive(child.name == "TIER_" + tier);
        }

        static void HideWeapons(Transform root)
        {
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                if (t.name.StartsWith("W3P_", StringComparison.Ordinal))
                    t.gameObject.SetActive(false);
        }

        static void ApplyPaint(
            Transform root,
            Team team,
            ArtDirectionProfile profile,
            Texture2D control,
            Texture2D tacticalControl)
        {
            int paint = Shader.PropertyToID("_PaintColor");
            int secondary = Shader.PropertyToID("_SecondaryPaintColor");
            int marking = Shader.PropertyToID("_MarkingColor");
            int emissive = Shader.PropertyToID("_EmissionColor");
            int armorControl = Shader.PropertyToID("_ArmorControl");
            int wear = Shader.PropertyToID("_WearAmount");
            int dirt = Shader.PropertyToID("_DirtAmount");
            int roughness = Shader.PropertyToID("_PaintRoughness");

            foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
            {
                Material[] materials = renderer.sharedMaterials;
                for (int i = 0; i < materials.Length; i++)
                {
                    Material material = materials[i];
                    if (material == null || !material.HasProperty(paint)) continue;
                    var block = new MaterialPropertyBlock();
                    block.SetColor(paint, profile.ArmorPrimary(team));
                    block.SetColor(secondary, profile.ArmorSecondary(team));
                    block.SetColor(marking, profile.ArmorMarking(team));
                    block.SetColor(emissive, profile.ArmorEmissive(team));
                    block.SetTexture(
                        armorControl,
                        material.name.IndexOf(
                            "Hunter_Donor",
                            StringComparison.OrdinalIgnoreCase) >= 0
                            ? tacticalControl : control);
                    block.SetFloat(wear, profile.fieldMaintainedWear);
                    block.SetFloat(dirt, profile.fieldMaintainedDirt);
                    block.SetFloat(roughness, profile.armorPaintRoughness);
                    renderer.SetPropertyBlock(block, i);
                }
            }
        }

        static void Capture(Camera camera, string path)
        {
            var target = new RenderTexture(
                Width, Height, 24, RenderTextureFormat.ARGB32);
            target.antiAliasing = 1;
            var image = new Texture2D(Width, Height, TextureFormat.RGBA32, false);
            try
            {
                camera.targetTexture = target;
                for (int i = 0; i < 3; i++) camera.Render();
                RenderTexture.active = target;
                image.ReadPixels(new Rect(0f, 0f, Width, Height), 0, 0);
                image.Apply();
                File.WriteAllBytes(path, image.EncodeToPNG());
            }
            finally
            {
                RenderTexture.active = null;
                camera.targetTexture = null;
                UnityEngine.Object.DestroyImmediate(image);
                UnityEngine.Object.DestroyImmediate(target);
            }
        }
    }
}
#endif
