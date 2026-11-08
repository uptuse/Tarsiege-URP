using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Tarsiege.EditorBuild
{
    /// <summary>Captures selected faction Mediums beside approved Heavy suits.</summary>
    internal static class MediumVanguardTeamLineupCapture
    {
        const string PlayerPath = "Assets/Resources/Prefabs/Player/Player.prefab";
        const string GaleHeadPath =
            "Assets/Materials/Character/Review/MediumHeadDecals/" +
            "M_Roamer_Medium_Head_Decal_OffsetCrest.mat";
        const string ForgeHeadBasePath =
            "Assets/Textures/Character/Review/RoamerMediumWardenForge/" +
            "T_Roamer_Medium_Head_Forge_Warden_BaseColor.png";
        const string ForgeHeadMetalPath =
            "Assets/Textures/Character/Review/RoamerMediumWardenForge/" +
            "T_Roamer_Medium_Head_Forge_Warden_MetallicSmoothness.png";
        const string ForgeHeadEmissionPath =
            "Assets/Resources/Textures/Character/RoamerMediumApproved/" +
            "T_Roamer_Medium_Head_Forge_Emissive.png";
        const string Output =
            "Artifacts/review/armor-materials-20260827/" +
            "medium-selected-team-lineup";
        const int Width = 1800;
        const int Height = 900;

        static readonly Color GaleBody = new Color(.022f, .030f, .040f, 1f);
        static readonly Color GalePrimary = new Color(.67f, .63f, .54f, 1f);
        static readonly Color GaleSecondary = new Color(.055f, .066f, .076f, 1f);
        static readonly Color GaleTertiary = new Color(.020f, .072f, .085f, 1f);
        static readonly Color GaleAccent = new Color(.030f, .085f, .048f, 1f);

        static readonly Color ForgeBody = new Color(.006f, .008f, .011f, 1f);
        static readonly Color ForgePrimary = new Color(.083f, .090f, .098f, 1f);
        static readonly Color ForgeSecondary = new Color(.012f, .016f, .021f, 1f);
        static readonly Color ForgeTertiary = new Color(.16f, .085f, .032f, 1f);
        static readonly Color ForgeAccent = new Color(.31f, .075f, .020f, 1f);

        // Selected body contracts: Gale Vanguard and Forge Warden.
        // Entries are chest, shoulders, arms, hips, thighs, knees, and shins.
        static readonly int[] VanguardPatterns = { 18, 2, 13, 19, 23, 14, 6 };
        static readonly int[] WardenPatterns = { 19, 27, 26, 22, 25, 18, 17 };

        [MenuItem("Let Gravity Wait/Armor/Capture Selected Medium Team Lineup")]
        internal static void Run()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPath);
            Material galeHeadSource = AssetDatabase.LoadAssetAtPath<Material>(GaleHeadPath);
            Texture2D forgeHeadBase = AssetDatabase.LoadAssetAtPath<Texture2D>(
                ForgeHeadBasePath);
            Texture2D forgeHeadMetal = AssetDatabase.LoadAssetAtPath<Texture2D>(
                ForgeHeadMetalPath);
            Texture2D forgeHeadEmission = AssetDatabase.LoadAssetAtPath<Texture2D>(
                ForgeHeadEmissionPath);
            Shader liveryShader = Shader.Find("Tarsiege/Review/MediumLivery");
            if (prefab == null) throw new InvalidOperationException("Missing " + PlayerPath);
            if (galeHeadSource == null) throw new InvalidOperationException("Missing " + GaleHeadPath);
            if (forgeHeadBase == null) throw new InvalidOperationException("Missing " + ForgeHeadBasePath);
            if (forgeHeadMetal == null) throw new InvalidOperationException("Missing " + ForgeHeadMetalPath);
            if (forgeHeadEmission == null)
                throw new InvalidOperationException("Missing " + ForgeHeadEmissionPath);
            if (liveryShader == null)
                throw new InvalidOperationException("Medium livery review shader unavailable");

            Directory.CreateDirectory(Output);
            Material liveryMaterial = new Material(liveryShader)
            {
                name = "M_Medium_Vanguard_Lineup_Runtime"
            };
            Material approvedPrimary = AssetDatabase.LoadAssetAtPath<Material>(
                "Assets/Materials/Character/Approved/Medium/" +
                "M_Roamer_Medium_Primary.mat");
            if (approvedPrimary != null)
            {
                liveryMaterial.SetTexture("_BaseMap", approvedPrimary.GetTexture("_BaseMap"));
                liveryMaterial.SetTexture("_BumpMap", approvedPrimary.GetTexture("_BumpMap"));
                liveryMaterial.SetFloat("_BumpScale", .58f);
            }

            Material galeHead = new Material(galeHeadSource)
            {
                name = "M_Roamer_Medium_Head_Vanguard_Gale_Runtime"
            };
            Material forgeHead = new Material(galeHeadSource)
            {
                name = "M_Roamer_Medium_Head_Vanguard_Forge_Runtime"
            };
            forgeHead.SetTexture("_BaseMap", forgeHeadBase);
            forgeHead.SetTexture("_MainTex", forgeHeadBase);
            forgeHead.SetTexture("_MetallicGlossMap", forgeHeadMetal);
            forgeHead.SetFloat("_Metallic", 1f);
            forgeHead.SetFloat("_GlossMapScale", 1f);
            forgeHead.SetTexture("_EmissionMap", forgeHeadEmission);

            GameObject cameraGo = new GameObject("MediumVanguardLineupCamera");
            Camera camera = cameraGo.AddComponent<Camera>();
            camera.fieldOfView = 34f;
            camera.aspect = (float)Width / Height;
            camera.nearClipPlane = .025f;
            camera.farClipPlane = 100f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(.020f, .027f, .038f);
            camera.allowHDR = true;

            GameObject key = CreateDirectional("MediumVanguardLineupKey", 1.62f,
                new Color(1f, .96f, .91f), new Vector3(30f, -35f, 0f));
            GameObject fill = CreateDirectional("MediumVanguardLineupFill", .70f,
                new Color(.51f, .68f, 1f), new Vector3(18f, 142f, 0f));
            GameObject rim = CreateDirectional("MediumVanguardLineupRim", 1.05f,
                new Color(.62f, .85f, 1f), new Vector3(24f, 202f, 0f));

            GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "MediumVanguardLineupGround";
            ground.transform.localScale = new Vector3(1.25f, 1f, .62f);
            Material groundMaterial = new Material(
                Shader.Find("Universal Render Pipeline/Lit"));
            groundMaterial.SetColor("_BaseColor", new Color(.050f, .058f, .071f));
            groundMaterial.SetFloat("_Smoothness", .18f);
            ground.GetComponent<Renderer>().sharedMaterial = groundMaterial;

            AmbientMode oldMode = RenderSettings.ambientMode;
            Color oldLight = RenderSettings.ambientLight;
            float oldIntensity = RenderSettings.ambientIntensity;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(.19f, .21f, .25f);
            RenderSettings.ambientIntensity = .70f;

            var players = new List<GameObject>();
            var runtimeMaterials = new List<Material>();
            try
            {
                players.Add(CreateSuit(prefab, "Gale_Medium_Vanguard",
                    new Vector3(3.15f, 0f, 0f), Team.Alpha, "Medium",
                    liveryMaterial, galeHead, runtimeMaterials));
                players.Add(CreateSuit(prefab, "Gale_Heavy",
                    new Vector3(1.10f, 0f, 0f), Team.Alpha, "Heavy", null, null,
                    runtimeMaterials));
                players.Add(CreateSuit(prefab, "Forge_Medium_Warden",
                    new Vector3(-1.10f, 0f, 0f), Team.Beta, "Medium",
                    liveryMaterial, forgeHead, runtimeMaterials));
                players.Add(CreateSuit(prefab, "Forge_Heavy",
                    new Vector3(-3.15f, 0f, 0f), Team.Beta, "Heavy", null, null,
                    runtimeMaterials));

                CaptureView(camera, players, 0f, "front.png");
                CaptureView(camera, players, -38f, "threequarter.png");
                CaptureView(camera, players, 180f, "back.png");
            }
            finally
            {
                RenderSettings.ambientMode = oldMode;
                RenderSettings.ambientLight = oldLight;
                RenderSettings.ambientIntensity = oldIntensity;
                foreach (GameObject player in players)
                    UnityEngine.Object.DestroyImmediate(player);
                foreach (Material material in runtimeMaterials)
                    UnityEngine.Object.DestroyImmediate(material);
                UnityEngine.Object.DestroyImmediate(cameraGo);
                UnityEngine.Object.DestroyImmediate(key);
                UnityEngine.Object.DestroyImmediate(fill);
                UnityEngine.Object.DestroyImmediate(rim);
                UnityEngine.Object.DestroyImmediate(groundMaterial);
                UnityEngine.Object.DestroyImmediate(ground);
                UnityEngine.Object.DestroyImmediate(galeHead);
                UnityEngine.Object.DestroyImmediate(forgeHead);
                UnityEngine.Object.DestroyImmediate(liveryMaterial);
            }

            AssetDatabase.Refresh();
            Debug.Log("[MediumSelectedLineup] captured Gale Vanguard and Forge " +
                      "Warden beside approved Heavy to " + Output);
        }

        static GameObject CreateSuit(GameObject prefab, string name, Vector3 position,
            Team team, string armor, Material liveryMaterial, Material headMaterial,
            List<Material> runtimeMaterials)
        {
            GameObject player = UnityEngine.Object.Instantiate(prefab);
            player.name = name;
            player.transform.SetPositionAndRotation(position, Quaternion.identity);
            foreach (Camera embedded in player.GetComponentsInChildren<Camera>(true))
                embedded.enabled = false;
            Transform fpRoot = Find(player.transform, "FirstPersonRig");
            Transform tpRoot = Find(player.transform, "ThirdPersonBody");
            if (fpRoot == null || tpRoot == null)
                throw new InvalidOperationException("Player presentation roots missing");
            fpRoot.gameObject.SetActive(false);
            tpRoot.gameObject.SetActive(true);

            PlayerAvatar avatar = player.GetComponent<PlayerAvatar>();
            ArmorVisualController controller = player.GetComponent<ArmorVisualController>();
            if (avatar != null) avatar.team = team;
            if (controller != null) controller.ApplyTeamPaint();

            Transform tier = ActivateTier(tpRoot, armor);
            foreach (Renderer renderer in player.GetComponentsInChildren<Renderer>(true))
                renderer.enabled = renderer.transform.IsChildOf(tier);
            HideWeapons(tier);
            SampleIdle(tier);

            if (armor == "Medium")
            {
                Renderer[] renderers = tier.GetComponentsInChildren<Renderer>(true)
                    .Where(renderer => renderer.name.StartsWith("MEDIUM_",
                        StringComparison.Ordinal))
                    .ToArray();
                ClearBlocks(renderers);
                SwapHead(tier, headMaterial);
                ApplyVanguard(renderers, team, liveryMaterial, runtimeMaterials);
            }
            return player;
        }

        static void ClearBlocks(IEnumerable<Renderer> renderers)
        {
            foreach (Renderer renderer in renderers)
            {
                renderer.SetPropertyBlock(null);
                for (int slot = 0; slot < renderer.sharedMaterials.Length; slot++)
                    renderer.SetPropertyBlock(null, slot);
            }
        }

        static void InstallReviewMaterial(IEnumerable<Renderer> renderers,
            Material headMaterial, Material liveryMaterial)
        {
            foreach (Renderer renderer in renderers)
            {
                Material[] materials = renderer.sharedMaterials;
                bool changed = false;
                for (int slot = 0; slot < materials.Length; slot++)
                {
                    Material material = materials[slot];
                    if (IsHead(material, headMaterial) || IsLine(material)) continue;
                    materials[slot] = liveryMaterial;
                    changed = true;
                }
                if (changed) renderer.sharedMaterials = materials;
            }
        }

        static void ApplyVanguard(IEnumerable<Renderer> renderers, Team team,
            Material liveryMaterial, ICollection<Material> runtimeMaterials)
        {
            bool forge = team == Team.Beta;
            Color body = forge ? ForgeBody : GaleBody;
            Color primary = forge ? ForgePrimary : GalePrimary;
            Color secondary = forge ? ForgeSecondary : GaleSecondary;
            Color tertiary = forge ? ForgeTertiary : GaleTertiary;
            Color accent = forge ? ForgeAccent : GaleAccent;
            float metallic = forge ? .42f : .16f;
            float smoothness = forge ? .54f : .34f;
            int[] patterns = forge ? WardenPatterns : VanguardPatterns;

            foreach (Renderer renderer in renderers)
            {
                int role = RoleFor(renderer.name);
                int pattern = role == 0 ? 0 : patterns[role - 1];
                bool mirror = renderer.name.EndsWith("_R", StringComparison.Ordinal);
                Bounds bounds = renderer.bounds;
                Material[] materials = renderer.sharedMaterials;
                bool changed = false;
                for (int slot = 0; slot < materials.Length; slot++)
                {
                    Material material = materials[slot];
                    if (material == null || IsHead(material, null)) continue;
                    if (IsLine(material))
                    {
                        Color line = Color.Lerp(accent, secondary, .32f);
                        Material lineMaterial = new Material(material)
                        {
                            name = material.name + "_Vanguard_" +
                                (forge ? "Forge" : "Gale") + "_Runtime"
                        };
                        lineMaterial.SetColor("_BaseColor", line);
                        lineMaterial.SetColor("_Color", line);
                        lineMaterial.SetColor("_EmissionColor", line * .12f);
                        materials[slot] = lineMaterial;
                        runtimeMaterials.Add(lineMaterial);
                        changed = true;
                    }
                    else
                    {
                        Material plateMaterial = new Material(liveryMaterial)
                        {
                            name = "M_Vanguard_" + (forge ? "Forge_" : "Gale_") +
                                renderer.name + "_Runtime"
                        };
                        Color p = role == 0 ? body : primary;
                        Color s = role == 0 ? body : secondary;
                        Color t = role == 0 ? body : tertiary;
                        plateMaterial.SetColor("_Primary", p);
                        plateMaterial.SetColor("_Secondary", s);
                        plateMaterial.SetColor("_Tertiary", t);
                        plateMaterial.SetColor("_Accent", accent);
                        plateMaterial.SetFloat("_Pattern", pattern);
                        plateMaterial.SetFloat("_Marking", role == 1 || role == 2 ||
                            role == 3 || role == 5 ? (forge ? 4f : 5f) : 0f);
                        plateMaterial.SetFloat("_Mirror", mirror ? 1f : 0f);
                        plateMaterial.SetFloat("_Role", role);
                        plateMaterial.SetFloat("_Metallic", role == 0 ? .07f : metallic);
                        plateMaterial.SetFloat("_SecondaryMetallic", role == 0 ? .10f :
                            Mathf.Clamp01(metallic + .18f));
                        plateMaterial.SetFloat("_Smoothness", role == 0 ? .22f : smoothness);
                        plateMaterial.SetFloat("_SecondarySmoothness", role == 0 ? .26f :
                            Mathf.Clamp01(smoothness + .09f));
                        plateMaterial.SetVector("_PartMin", new Vector4(bounds.min.x,
                            bounds.min.y, bounds.min.z, 0f));
                        plateMaterial.SetVector("_PartMax", new Vector4(bounds.max.x,
                            bounds.max.y, bounds.max.z, 0f));
                        materials[slot] = plateMaterial;
                        runtimeMaterials.Add(plateMaterial);
                        changed = true;
                    }
                }
                if (changed) renderer.sharedMaterials = materials;
            }
        }

        static void SwapHead(Transform tier, Material headMaterial)
        {
            if (headMaterial == null) return;
            foreach (Renderer renderer in tier.GetComponentsInChildren<Renderer>(true))
            {
                Material[] materials = renderer.sharedMaterials;
                var slots = new List<int>();
                for (int slot = 0; slot < materials.Length; slot++)
                    if (materials[slot] != null && materials[slot].name ==
                        "M_Roamer_Medium_Head")
                    {
                        materials[slot] = headMaterial;
                        slots.Add(slot);
                    }
                if (slots.Count == 0) continue;
                renderer.sharedMaterials = materials;
                foreach (int slot in slots)
                {
                    var block = new MaterialPropertyBlock();
                    block.SetColor("_BaseColor", Color.white);
                    block.SetColor("_Color", Color.white);
                    block.SetColor("_EmissionColor", Color.white);
                    CopyTexture(headMaterial, block, "_BaseMap");
                    CopyTexture(headMaterial, block, "_MainTex");
                    CopyTexture(headMaterial, block, "_BumpMap");
                    CopyTexture(headMaterial, block, "_MetallicGlossMap");
                    CopyTexture(headMaterial, block, "_OcclusionMap");
                    CopyTexture(headMaterial, block, "_EmissionMap");
                    renderer.SetPropertyBlock(block, slot);
                }
            }
        }

        static void CopyTexture(Material material, MaterialPropertyBlock block,
            string property)
        {
            Texture texture = material.GetTexture(property);
            if (texture != null) block.SetTexture(property, texture);
        }

        static int RoleFor(string name)
        {
            if (name == "MEDIUM_BaseBody") return 0;
            if (name.IndexOf("ChestPlate", StringComparison.Ordinal) >= 0) return 1;
            if (name.IndexOf("ShoulderShell", StringComparison.Ordinal) >= 0) return 2;
            if (name.IndexOf("SideShell", StringComparison.Ordinal) >= 0) return 3;
            if (name.IndexOf("HipShell", StringComparison.Ordinal) >= 0 ||
                name.IndexOf("AbdomenShell", StringComparison.Ordinal) >= 0) return 4;
            if (name.IndexOf("ThighShell", StringComparison.Ordinal) >= 0) return 5;
            if (name.IndexOf("KneeGuard", StringComparison.Ordinal) >= 0) return 6;
            if (name.IndexOf("ShinFront", StringComparison.Ordinal) >= 0) return 7;
            return 3;
        }

        static bool IsLine(Material material)
        {
            return material != null && material.name.IndexOf("_Line",
                StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static bool IsHead(Material material, Material headMaterial)
        {
            return material != null && (material == headMaterial ||
                material.name.IndexOf("_Head", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        static void CaptureView(Camera camera, IReadOnlyList<GameObject> players,
            float yaw, string fileName)
        {
            foreach (GameObject player in players)
                player.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            Bounds bounds = EnabledBounds(players);
            Vector3 target = bounds.center + Vector3.up * bounds.size.y * .035f;
            float verticalDistance = bounds.extents.y /
                Mathf.Tan(camera.fieldOfView * .5f * Mathf.Deg2Rad);
            float horizontalFov = 2f * Mathf.Atan(
                Mathf.Tan(camera.fieldOfView * .5f * Mathf.Deg2Rad) * camera.aspect);
            float horizontalDistance = bounds.extents.x / Mathf.Tan(horizontalFov * .5f);
            float distance = Mathf.Max(verticalDistance, horizontalDistance) * 1.16f;
            camera.transform.position = target + Vector3.forward * distance;
            camera.transform.LookAt(target);
            Capture(camera, Path.Combine(Output, fileName));
        }

        static Bounds EnabledBounds(IEnumerable<GameObject> players)
        {
            Renderer[] renderers = players.SelectMany(player =>
                    player.GetComponentsInChildren<Renderer>(true))
                .Where(renderer => renderer.enabled &&
                    renderer.gameObject.activeInHierarchy)
                .ToArray();
            if (renderers.Length == 0)
                throw new InvalidOperationException("Vanguard lineup has no renderers");
            Bounds bounds = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++)
                bounds.Encapsulate(renderers[i].bounds);
            return bounds;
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
                .FirstOrDefault(candidate => !candidate.name.StartsWith("__preview__"));
            if (clip == null) return;
            clip.SampleAnimation(animator.gameObject, 0f);
            animator.Update(0f);
        }

        static Transform Find(Transform root, string name)
        {
            foreach (Transform transform in root.GetComponentsInChildren<Transform>(true))
                if (transform.name == name) return transform;
            return null;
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

        static void Capture(Camera camera, string path)
        {
            RenderTexture rt = new RenderTexture(Width, Height, 24,
                RenderTextureFormat.ARGB32) { antiAliasing = 4 };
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
    }
}
