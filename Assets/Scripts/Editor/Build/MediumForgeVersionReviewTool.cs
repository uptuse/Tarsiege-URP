using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Tarsiege.EditorBuild
{
    /// <summary>Captures thirty authored Forge treatments for the selected Medium.</summary>
    internal static class MediumForgeVersionReviewTool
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
            "Artifacts/review/armor-materials-20260827/medium-forge-versions";
        const int Size = 900;

        static readonly Color Black = new Color(.006f, .008f, .011f, 1f);
        static readonly Color Obsidian = new Color(.012f, .016f, .021f, 1f);
        static readonly Color Charcoal = new Color(.027f, .032f, .038f, 1f);
        static readonly Color Graphite = new Color(.050f, .057f, .064f, 1f);
        static readonly Color Gunmetal = new Color(.083f, .090f, .098f, 1f);
        static readonly Color Steel = new Color(.16f, .17f, .18f, 1f);
        static readonly Color Ash = new Color(.25f, .25f, .24f, 1f);
        static readonly Color WarmAsh = new Color(.31f, .28f, .24f, 1f);
        static readonly Color DarkBronze = new Color(.075f, .038f, .016f, 1f);
        static readonly Color Bronze = new Color(.16f, .085f, .032f, 1f);
        static readonly Color Burnished = new Color(.23f, .14f, .070f, 1f);
        static readonly Color Oxide = new Color(.13f, .040f, .017f, 1f);
        static readonly Color Rust = new Color(.20f, .055f, .023f, 1f);
        static readonly Color Ember = new Color(.31f, .060f, .010f, 1f);
        static readonly Color Orange = new Color(.52f, .095f, .010f, 1f);
        static readonly Color DullOrange = new Color(.31f, .075f, .020f, 1f);
        static readonly Color ColdIron = new Color(.095f, .115f, .125f, 1f);

        sealed class Spec
        {
            internal readonly string Slug;
            internal readonly Color Body;
            internal readonly Color Primary;
            internal readonly Color Secondary;
            internal readonly Color Tertiary;
            internal readonly Color Accent;
            internal readonly int[] Patterns;
            internal readonly int Marking;
            internal readonly bool Mirror;
            internal readonly float Metallic;
            internal readonly float Smoothness;

            internal Spec(string slug, Color body, Color primary, Color secondary,
                Color tertiary, Color accent, int[] patterns, int marking,
                bool mirror = true, float metallic = .28f, float smoothness = .43f)
            {
                Slug = slug;
                Body = body;
                Primary = primary;
                Secondary = secondary;
                Tertiary = tertiary;
                Accent = accent;
                Patterns = patterns;
                Marking = marking;
                Mirror = mirror;
                Metallic = metallic;
                Smoothness = smoothness;
            }
        }

        sealed class Binding
        {
            internal Renderer Renderer;
            internal Material Material;
            internal int Role;
            internal bool Line;
        }

        static int[] P(int chest, int shoulder, int arm, int hip, int thigh,
            int knee, int shin)
        {
            return new[] { chest, shoulder, arm, hip, thigh, knee, shin };
        }

        static readonly Spec[] Specs =
        {
            // Heavy-derived translations.
            new Spec("HeavyParity", Obsidian, Charcoal, Gunmetal, DarkBronze,
                Orange, P(19, 21, 7, 5, 17, 18, 21), 1),
            new Spec("HeavyPlateMap", Black, Graphite, Charcoal, Bronze,
                Orange, P(20, 19, 25, 5, 23, 18, 6), 4),
            new Spec("HeavyLinework", Obsidian, Charcoal, Gunmetal, DarkBronze,
                DullOrange, P(14, 19, 26, 22, 17, 14, 21), 2, true, .32f, .47f),
            new Spec("HeavyWarmMetal", Black, Gunmetal, Charcoal, Burnished,
                Orange, P(22, 14, 16, 19, 12, 18, 26), 6, true, .38f, .50f),
            new Spec("HeavyInverse", Obsidian, Graphite, Black, Steel,
                DullOrange, P(25, 21, 23, 11, 17, 18, 13), 3),
            new Spec("HeavyCommand", Black, Charcoal, Gunmetal, WarmAsh,
                Orange, P(18, 14, 16, 5, 20, 19, 1), 7),

            // Dark industrial family.
            new Spec("CoalGuard", Black, Charcoal, Obsidian, Gunmetal,
                DullOrange, P(6, 2, 26, 5, 17, 14, 6), 5),
            new Spec("Cinder", Obsidian, Graphite, Charcoal, Oxide,
                Ember, P(1, 21, 13, 19, 23, 18, 22), 2, false),
            new Spec("BlackFurnace", Black, Obsidian, Gunmetal, DarkBronze,
                Orange, P(27, 4, 23, 12, 3, 14, 28), 6),
            new Spec("NightSmelter", Black, Charcoal, ColdIron, Bronze,
                Ember, P(22, 8, 6, 19, 13, 18, 8), 1, true, .36f, .51f),
            new Spec("AshPatrol", Charcoal, Graphite, Ash, DarkBronze,
                DullOrange, P(20, 27, 17, 21, 25, 18, 23), 4, true, .25f, .39f),
            new Spec("CarbonService", Obsidian, Gunmetal, Charcoal, Steel,
                Orange, P(13, 2, 16, 19, 12, 14, 16), 3),

            // Bronze and oxide material studies.
            new Spec("BronzeWarden", Black, Bronze, Charcoal, Gunmetal,
                Orange, P(19, 14, 17, 22, 28, 18, 26), 7, true, .40f, .48f),
            new Spec("OxideOfficer", Obsidian, Oxide, Graphite, Burnished,
                Orange, P(14, 19, 25, 5, 20, 18, 12), 5, false, .31f, .42f),
            new Spec("Burnished", Black, Burnished, Charcoal, Gunmetal,
                DullOrange, P(18, 21, 23, 11, 3, 14, 6), 2, true, .44f, .52f),
            new Spec("CopperRail", Obsidian, Graphite, Bronze, Charcoal,
                Orange, P(26, 27, 13, 19, 24, 18, 17), 6, false, .36f, .48f),
            new Spec("EmberSpine", Black, Charcoal, Gunmetal, Oxide,
                Orange, P(22, 9, 16, 12, 4, 19, 28), 1),
            new Spec("Heatshield", Obsidian, Steel, Charcoal, Bronze,
                Ember, P(20, 14, 7, 25, 17, 18, 21), 4, true, .37f, .46f),

            // Asymmetric command layouts.
            new Spec("DiagonalAnvil", Black, Charcoal, Gunmetal, DarkBronze,
                Orange, P(3, 4, 23, 12, 3, 18, 4), 5, false),
            new Spec("Counterburn", Obsidian, Graphite, ColdIron, Bronze,
                Ember, P(4, 3, 17, 11, 4, 14, 3), 2, false),
            new Spec("SplitFoundry", Black, Charcoal, Gunmetal, Burnished,
                Orange, P(11, 17, 25, 15, 11, 19, 17), 7, false),
            new Spec("LowerGuard", Obsidian, Gunmetal, Charcoal, Oxide,
                DullOrange, P(8, 21, 7, 24, 28, 18, 24), 3, true),
            new Spec("LeftHammer", Black, Graphite, Charcoal, Bronze,
                Orange, P(25, 17, 26, 11, 3, 14, 28), 6, false),
            new Spec("RaiderOxide", Obsidian, Charcoal, Oxide, Gunmetal,
                Ember, P(12, 9, 23, 25, 4, 19, 3), 1, false),

            // Premium / Vanguard finalists.
            new Spec("SentinelForge", Black, Charcoal, Gunmetal, DarkBronze,
                Orange, P(20, 19, 25, 5, 17, 18, 21), 8),
            new Spec("WardenForge", Black, Gunmetal, Obsidian, Bronze,
                DullOrange, P(19, 27, 26, 22, 25, 18, 17), 4, true, .42f, .54f),
            new Spec("VanguardDark", Black, Graphite, Charcoal, DarkBronze,
                Orange, P(18, 2, 13, 19, 23, 14, 6), 5),
            new Spec("VanguardBronze", Obsidian, Charcoal, Gunmetal, Burnished,
                DullOrange, P(18, 2, 13, 19, 23, 14, 6), 5, true, .38f, .49f),
            new Spec("VanguardEmber", Black, Gunmetal, Charcoal, Oxide,
                Orange, P(18, 14, 26, 5, 23, 18, 6), 8, false),
            new Spec("VanguardPrime", Black, Charcoal, ColdIron, Bronze,
                Orange, P(20, 14, 26, 5, 23, 18, 6), 8, true, .35f, .51f),
        };

        [MenuItem("Let Gravity Wait/Armor/Capture 30 Medium Forge Versions")]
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
            if (galeHeadSource == null || forgeHeadBase == null ||
                forgeHeadMetal == null ||
                forgeHeadEmission == null || liveryShader == null)
                throw new InvalidOperationException("Forge Medium review assets missing");

            Directory.CreateDirectory(Output);
            Material liverySource = new Material(liveryShader)
            {
                name = "M_Forge_Medium_Version_Source_Runtime"
            };
            Material approvedPrimary = AssetDatabase.LoadAssetAtPath<Material>(
                "Assets/Materials/Character/Approved/Medium/" +
                "M_Roamer_Medium_Primary.mat");
            if (approvedPrimary != null)
            {
                liverySource.SetTexture("_BaseMap", approvedPrimary.GetTexture("_BaseMap"));
                liverySource.SetTexture("_BumpMap", approvedPrimary.GetTexture("_BumpMap"));
                liverySource.SetFloat("_BumpScale", .58f);
            }

            Material forgeHead = new Material(galeHeadSource)
            {
                name = "M_Roamer_Medium_Head_Forge_Warden_Runtime"
            };
            forgeHead.SetTexture("_BaseMap", forgeHeadBase);
            forgeHead.SetTexture("_MainTex", forgeHeadBase);
            forgeHead.SetTexture("_MetallicGlossMap", forgeHeadMetal);
            forgeHead.SetFloat("_Metallic", 1f);
            forgeHead.SetFloat("_GlossMapScale", 1f);
            forgeHead.SetTexture("_EmissionMap", forgeHeadEmission);
            forgeHead.SetColor("_BaseColor", Color.white);
            forgeHead.SetColor("_Color", Color.white);
            forgeHead.SetColor("_EmissionColor", Color.white);
            forgeHead.EnableKeyword("_EMISSION");

            GameObject player = UnityEngine.Object.Instantiate(prefab);
            player.name = "MediumForgeVersionReviewPlayer";
            player.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

            GameObject cameraGo = new GameObject("MediumForgeVersionReviewCamera");
            Camera camera = cameraGo.AddComponent<Camera>();
            camera.fieldOfView = 37f;
            camera.aspect = 1f;
            camera.nearClipPlane = .025f;
            camera.farClipPlane = 100f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(.020f, .027f, .038f);
            camera.allowHDR = true;

            GameObject key = CreateDirectional("MediumForgeVersionKey", 1.58f,
                new Color(1f, .96f, .91f), new Vector3(30f, -35f, 0f));
            GameObject fill = CreateDirectional("MediumForgeVersionFill", .68f,
                new Color(.51f, .68f, 1f), new Vector3(18f, 142f, 0f));
            GameObject rim = CreateDirectional("MediumForgeVersionRim", 1.02f,
                new Color(.78f, .55f, .36f), new Vector3(24f, 202f, 0f));

            GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "MediumForgeVersionGround";
            ground.transform.localScale = Vector3.one * 4f;
            Material groundMaterial = new Material(
                Shader.Find("Universal Render Pipeline/Lit"));
            groundMaterial.SetColor("_BaseColor", new Color(.050f, .057f, .068f));
            groundMaterial.SetFloat("_Smoothness", .18f);
            ground.GetComponent<Renderer>().sharedMaterial = groundMaterial;

            AmbientMode oldMode = RenderSettings.ambientMode;
            Color oldLight = RenderSettings.ambientLight;
            float oldIntensity = RenderSettings.ambientIntensity;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(.19f, .20f, .22f);
            RenderSettings.ambientIntensity = .69f;

            var runtimeMaterials = new List<Material>();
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
                ArmorVisualController controller = player.GetComponent<ArmorVisualController>();
                if (avatar != null) avatar.team = Team.Beta;
                if (controller != null) controller.ApplyTeamPaint();

                Transform tier = ActivateMedium(tpRoot);
                foreach (Renderer renderer in player.GetComponentsInChildren<Renderer>(true))
                    renderer.enabled = renderer.transform.IsChildOf(tier);
                HideWeapons(tier);
                SampleIdle(tier);
                Renderer[] renderers = tier.GetComponentsInChildren<Renderer>(true)
                    .Where(renderer => renderer.name.StartsWith("MEDIUM_",
                        StringComparison.Ordinal))
                    .ToArray();
                ClearBlocks(renderers);
                SwapHead(tier, forgeHead);
                List<Binding> bindings = InstallBindings(
                    renderers, forgeHead, liverySource, runtimeMaterials);

                Bounds bounds = EnabledBounds(player);
                float distance = FrameDistance(bounds);
                for (int option = 0; option < Specs.Length; option++)
                {
                    ApplySpec(bindings, Specs[option]);
                    string folder = Path.Combine(Output, (option + 1) + "_" +
                        Specs[option].Slug.ToLowerInvariant());
                    Directory.CreateDirectory(folder);
                    PoseCamera(camera, bounds, 0f, distance, bounds.center);
                    Capture(camera, Path.Combine(folder, "front.png"));
                    PoseCamera(camera, bounds, 38f, distance, bounds.center);
                    Capture(camera, Path.Combine(folder, "threequarter.png"));
                    PoseCamera(camera, bounds, 180f, distance, bounds.center);
                    Capture(camera, Path.Combine(folder, "back.png"));
                    if (option == 25)
                    {
                        float oldFieldOfView = camera.fieldOfView;
                        camera.fieldOfView = 31f;
                        Vector3 headTarget = bounds.center +
                            Vector3.up * bounds.extents.y * .72f;
                        float headDistance = distance * .27f;
                        PoseCamera(camera, bounds, 0f, headDistance, headTarget);
                        Capture(camera, Path.Combine(folder, "helmet_front.png"));
                        PoseCamera(camera, bounds, 42f, headDistance, headTarget);
                        Capture(camera, Path.Combine(folder,
                            "helmet_threequarter.png"));
                        PoseCamera(camera, bounds, 90f, headDistance, headTarget);
                        Capture(camera, Path.Combine(folder, "helmet_profile.png"));
                        camera.fieldOfView = oldFieldOfView;
                    }
                }
            }
            finally
            {
                RenderSettings.ambientMode = oldMode;
                RenderSettings.ambientLight = oldLight;
                RenderSettings.ambientIntensity = oldIntensity;
                UnityEngine.Object.DestroyImmediate(player);
                foreach (Material material in runtimeMaterials)
                    UnityEngine.Object.DestroyImmediate(material);
                UnityEngine.Object.DestroyImmediate(cameraGo);
                UnityEngine.Object.DestroyImmediate(key);
                UnityEngine.Object.DestroyImmediate(fill);
                UnityEngine.Object.DestroyImmediate(rim);
                UnityEngine.Object.DestroyImmediate(groundMaterial);
                UnityEngine.Object.DestroyImmediate(ground);
                UnityEngine.Object.DestroyImmediate(forgeHead);
                UnityEngine.Object.DestroyImmediate(liverySource);
            }

            AssetDatabase.Refresh();
            Debug.Log("[MediumForgeVersions] captured 90 authored Forge frames to " +
                      Output);
        }

        static List<Binding> InstallBindings(IEnumerable<Renderer> renderers,
            Material headMaterial, Material liverySource,
            ICollection<Material> runtimeMaterials)
        {
            var bindings = new List<Binding>();
            foreach (Renderer renderer in renderers)
            {
                Material[] materials = renderer.sharedMaterials;
                bool changed = false;
                for (int slot = 0; slot < materials.Length; slot++)
                {
                    Material original = materials[slot];
                    if (IsHead(original, headMaterial)) continue;
                    bool line = IsLine(original);
                    Material runtime = new Material(line ? original : liverySource)
                    {
                        name = "M_ForgeVersion_" + renderer.name + "_" + slot +
                            "_Runtime"
                    };
                    materials[slot] = runtime;
                    runtimeMaterials.Add(runtime);
                    bindings.Add(new Binding
                    {
                        Renderer = renderer,
                        Material = runtime,
                        Role = RoleFor(renderer.name),
                        Line = line
                    });
                    changed = true;
                }
                if (changed) renderer.sharedMaterials = materials;
            }
            return bindings;
        }

        static void ApplySpec(IEnumerable<Binding> bindings, Spec spec)
        {
            foreach (Binding binding in bindings)
            {
                if (binding.Line)
                {
                    Color line = Color.Lerp(spec.Accent, spec.Secondary, .28f);
                    binding.Material.SetColor("_BaseColor", line);
                    binding.Material.SetColor("_Color", line);
                    binding.Material.SetColor("_EmissionColor", line * .13f);
                    continue;
                }

                int role = binding.Role;
                int pattern = role == 0 ? 0 : spec.Patterns[role - 1];
                bool right = binding.Renderer.name.EndsWith("_R",
                    StringComparison.Ordinal);
                Bounds bounds = binding.Renderer.bounds;
                binding.Material.SetColor("_Primary", role == 0 ? spec.Body : spec.Primary);
                binding.Material.SetColor("_Secondary", role == 0 ? spec.Body : spec.Secondary);
                binding.Material.SetColor("_Tertiary", role == 0 ? spec.Body : spec.Tertiary);
                binding.Material.SetColor("_Accent", spec.Accent);
                binding.Material.SetFloat("_Pattern", pattern);
                binding.Material.SetFloat("_Marking", role == 1 || role == 2 ||
                    role == 3 || role == 5 ? spec.Marking : 0f);
                binding.Material.SetFloat("_Mirror", spec.Mirror && right ? 1f : 0f);
                binding.Material.SetFloat("_Role", role);
                binding.Material.SetFloat("_Metallic", role == 0 ? .08f : spec.Metallic);
                binding.Material.SetFloat("_SecondaryMetallic", role == 0 ? .12f :
                    Mathf.Clamp01(spec.Metallic + .17f));
                binding.Material.SetFloat("_Smoothness", role == 0 ? .23f : spec.Smoothness);
                binding.Material.SetFloat("_SecondarySmoothness", role == 0 ? .28f :
                    Mathf.Clamp01(spec.Smoothness + .08f));
                binding.Material.SetVector("_PartMin", new Vector4(bounds.min.x,
                    bounds.min.y, bounds.min.z, 0f));
                binding.Material.SetVector("_PartMax", new Vector4(bounds.max.x,
                    bounds.max.y, bounds.max.z, 0f));
            }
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

        static void SwapHead(Transform tier, Material headMaterial)
        {
            foreach (Renderer renderer in tier.GetComponentsInChildren<Renderer>(true))
            {
                Material[] materials = renderer.sharedMaterials;
                bool changed = false;
                for (int slot = 0; slot < materials.Length; slot++)
                    if (materials[slot] != null && materials[slot].name ==
                        "M_Roamer_Medium_Head")
                    {
                        materials[slot] = headMaterial;
                        changed = true;
                    }
                if (changed) renderer.sharedMaterials = materials;
            }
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

        static Transform ActivateMedium(Transform root)
        {
            Transform selected = null;
            foreach (Transform child in root)
                if (child.name.StartsWith("TIER_", StringComparison.Ordinal))
                {
                    bool active = child.name == "TIER_Medium";
                    child.gameObject.SetActive(active);
                    if (active) selected = child;
                }
            return selected ?? throw new InvalidOperationException("Missing TIER_Medium");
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

        static void PoseCamera(Camera camera, Bounds bounds, float azimuth,
            float distance, Vector3 target)
        {
            Vector3 radial = Quaternion.Euler(0f, azimuth, 0f) * Vector3.forward;
            camera.transform.position = target + radial * distance +
                                        Vector3.up * (.06f * bounds.size.y);
            camera.transform.LookAt(target);
        }

        static float FrameDistance(Bounds bounds)
        {
            float halfSpan = Mathf.Max(bounds.extents.y, bounds.extents.x);
            return halfSpan * 1.12f / Mathf.Tan(18.5f * Mathf.Deg2Rad);
        }

        static Bounds EnabledBounds(GameObject player)
        {
            Renderer[] renderers = player.GetComponentsInChildren<Renderer>(true)
                .Where(renderer => renderer.enabled &&
                    renderer.gameObject.activeInHierarchy)
                .ToArray();
            if (renderers.Length == 0)
                throw new InvalidOperationException("Forge review has no renderers");
            Bounds bounds = renderers[0].bounds;
            for (int index = 1; index < renderers.Length; index++)
                bounds.Encapsulate(renderers[index].bounds);
            return bounds;
        }

        static void Capture(Camera camera, string path)
        {
            RenderTexture rt = new RenderTexture(Size, Size, 24,
                RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            Texture2D texture = new Texture2D(Size, Size, TextureFormat.RGB24, false);
            RenderTexture old = RenderTexture.active;
            camera.targetTexture = rt;
            camera.Render();
            RenderTexture.active = rt;
            texture.ReadPixels(new Rect(0, 0, Size, Size), 0, 0);
            texture.Apply();
            File.WriteAllBytes(path, texture.EncodeToPNG());
            camera.targetTexture = null;
            RenderTexture.active = old;
            UnityEngine.Object.DestroyImmediate(texture);
            UnityEngine.Object.DestroyImmediate(rt);
        }
    }
}
