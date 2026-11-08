using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Tarsiege.EditorBuild
{
    /// <summary>Captures full-suit Gale Medium colorways with the selected Offset Crest head.</summary>
    internal static class MediumLimbColorwayReviewTool
    {
        const string PlayerPath = "Assets/Resources/Prefabs/Player/Player.prefab";
        const string SelectedHeadPath =
            "Assets/Materials/Character/Review/MediumHeadDecals/" +
            "M_Roamer_Medium_Head_Decal_OffsetCrest.mat";
        const string Output =
            "Artifacts/review/armor-materials-20260827/medium-whole-body-colorways";
        const int Size = 900;

        static readonly Color Ceramic = new Color(.72f, .76f, .75f, 1f);
        static readonly Color CoolWhite = new Color(.64f, .72f, .76f, 1f);
        static readonly Color WarmWhite = new Color(.67f, .63f, .54f, 1f);
        static readonly Color LightGray = new Color(.40f, .47f, .49f, 1f);
        static readonly Color Bone = new Color(.53f, .47f, .38f, 1f);
        static readonly Color Graphite = new Color(.055f, .066f, .076f, 1f);
        static readonly Color Slate = new Color(.10f, .135f, .16f, 1f);
        static readonly Color Gunmetal = new Color(.082f, .090f, .098f, 1f);
        static readonly Color Charcoal = new Color(.032f, .038f, .044f, 1f);
        static readonly Color Midnight = new Color(.022f, .030f, .040f, 1f);
        static readonly Color Obsidian = new Color(.010f, .015f, .022f, 1f);
        static readonly Color Moss = new Color(.030f, .085f, .048f, 1f);
        static readonly Color MossLine = new Color(.022f, .070f, .040f, 1f);
        static readonly Color Pine = new Color(.017f, .058f, .033f, 1f);
        static readonly Color Petrol = new Color(.020f, .072f, .085f, 1f);
        static readonly Color Jade = new Color(.028f, .120f, .068f, 1f);
        static readonly Color Olive = new Color(.080f, .092f, .030f, 1f);
        static readonly Color Navy = new Color(.025f, .055f, .092f, 1f);
        static readonly Color SlateBlue = new Color(.13f, .20f, .25f, 1f);
        static readonly Color Bronze = new Color(.24f, .15f, .075f, 1f);
        static readonly Color Ochre = new Color(.34f, .25f, .075f, 1f);
        static readonly Color Rust = new Color(.30f, .105f, .060f, 1f);
        static readonly Color Maroon = new Color(.17f, .035f, .040f, 1f);
        static readonly Color IceBlue = new Color(.22f, .40f, .48f, 1f);

        sealed class LiverySpec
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

            internal LiverySpec(string slug, Color body, Color primary,
                Color secondary, Color tertiary, Color accent, int[] patterns,
                int marking, bool mirror = false, float metallic = .16f,
                float smoothness = .34f)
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

        // Pattern order: chest, shoulders, arms, hips, thighs, knees, shins.
        static int[] P(int chest, int shoulder, int arm, int hip, int thigh,
            int knee, int shin)
        {
            return new[] { chest, shoulder, arm, hip, thigh, knee, shin };
        }

        static readonly LiverySpec[] Specs =
        {
            // Heavy-derived: broad, load-bearing visual mass with restrained IDs.
            new LiverySpec("HeavyHeritage", Midnight, Ceramic, Graphite, Gunmetal,
                Moss, P(20, 2, 7, 11, 21, 14, 8), 1),
            new LiverySpec("ForgeTransfer", Obsidian, Gunmetal, Charcoal, Bronze,
                Moss, P(22, 19, 16, 25, 12, 18, 26), 4, false, .28f, .42f),
            new LiverySpec("HeavyPolar", Midnight, CoolWhite, Navy, Slate,
                Petrol, P(5, 2, 6, 19, 1, 14, 21), 2),
            new LiverySpec("HeavySiege", Obsidian, Graphite, Ceramic, Moss,
                Jade, P(25, 21, 23, 11, 17, 18, 13), 6, true, .24f, .38f),
            new LiverySpec("HeavyRanger", Pine, Olive, Charcoal, Bone,
                Moss, P(19, 9, 7, 12, 28, 14, 26), 3, false, .12f, .28f),
            new LiverySpec("HeavyCommand", Midnight, WarmWhite, Graphite, Bronze,
                Moss, P(18, 14, 16, 5, 20, 19, 1), 7, true, .20f, .39f),

            // Aerospace/service: clean shell fields, registration rails, unit marks.
            new LiverySpec("FleetCommand", Midnight, CoolWhite, Navy, Petrol,
                Moss, P(6, 2, 26, 5, 17, 14, 6), 5),
            new LiverySpec("NavalSlate", Midnight, SlateBlue, CoolWhite, Navy,
                Petrol, P(1, 21, 13, 19, 23, 18, 22), 2, true, .20f, .42f),
            new LiverySpec("TestPilot", Charcoal, WarmWhite, Graphite, Ochre,
                Moss, P(27, 4, 23, 12, 3, 14, 28), 6),
            new LiverySpec("ArcticService", Graphite, CoolWhite, Slate, Petrol,
                IceBlue, P(22, 8, 6, 19, 13, 18, 8), 1, true),
            new LiverySpec("NightInterceptor", Obsidian, Midnight, Gunmetal, Petrol,
                CoolWhite, P(20, 27, 17, 21, 25, 18, 23), 4, false, .30f, .48f),
            new LiverySpec("RescueService", Charcoal, WarmWhite, Rust, Graphite,
                Moss, P(13, 2, 16, 19, 12, 14, 16), 3),

            // Original material/color languages.
            new LiverySpec("BoneWarden", Graphite, Bone, Charcoal, Pine,
                Moss, P(19, 14, 17, 22, 28, 18, 26), 7, true, .10f, .30f),
            new LiverySpec("MossCarapace", Obsidian, Moss, Graphite, Ceramic,
                Jade, P(14, 19, 25, 5, 20, 18, 12), 5, false, .18f, .36f),
            new LiverySpec("IcePetrol", Midnight, CoolWhite, Petrol, Navy,
                IceBlue, P(18, 21, 23, 11, 3, 14, 6), 2, true, .18f, .44f),
            new LiverySpec("JadeCarbon", Obsidian, Charcoal, Jade, Gunmetal,
                Moss, P(26, 27, 13, 19, 24, 18, 17), 6, false, .32f, .46f),
            new LiverySpec("SlateOlive", Charcoal, Slate, Olive, Bone,
                Moss, P(22, 9, 16, 12, 4, 19, 28), 1, true, .14f, .31f),
            new LiverySpec("ObsidianCeramic", Obsidian, Ceramic, Charcoal, Bronze,
                Moss, P(20, 14, 7, 25, 17, 18, 21), 4, false, .26f, .43f),

            // Asymmetric command: intentional cross-body balance, never random limbs.
            new LiverySpec("DiagonalStandard", Midnight, CoolWhite, Graphite, Moss,
                Jade, P(3, 4, 23, 12, 3, 18, 4), 5),
            new LiverySpec("Counterweight", Midnight, CoolWhite, Petrol, Slate,
                IceBlue, P(4, 3, 17, 11, 4, 14, 3), 2, true),
            new LiverySpec("OfficerSplit", Graphite, WarmWhite, Navy, Moss,
                Bronze, P(11, 17, 25, 15, 11, 19, 17), 7),
            new LiverySpec("LowerGuard", Charcoal, Gunmetal, CoolWhite, Olive,
                Moss, P(8, 21, 7, 24, 28, 18, 24), 3, true, .24f, .39f),
            new LiverySpec("LeftCommand", Midnight, Ceramic, Graphite, Pine,
                Moss, P(25, 17, 26, 11, 3, 14, 28), 6),
            new LiverySpec("RaiderOffset", Obsidian, Bone, Olive, Charcoal,
                Moss, P(12, 9, 23, 25, 4, 19, 3), 1, true, .18f, .32f),

            // Premium/menacing candidates.
            new LiverySpec("Sentinel", Obsidian, Ceramic, Charcoal, Moss,
                Jade, P(20, 19, 25, 5, 17, 18, 21), 8, false, .25f, .43f),
            new LiverySpec("Warden", Obsidian, Gunmetal, Midnight, Pine,
                CoolWhite, P(19, 27, 26, 22, 25, 18, 17), 4, true, .36f, .50f),
            new LiverySpec("Vanguard", Midnight, WarmWhite, Graphite, Petrol,
                Moss, P(18, 2, 13, 19, 23, 14, 6), 5),
            new LiverySpec("GhostPine", Pine, LightGray, Graphite, Moss,
                Ceramic, P(14, 21, 17, 25, 28, 19, 26), 7, true, .15f, .35f),
            new LiverySpec("BlackIce", Obsidian, Midnight, CoolWhite, Petrol,
                IceBlue, P(29, 27, 23, 11, 3, 18, 4), 2, false, .31f, .51f),
            new LiverySpec("GalePrime", Midnight, Ceramic, Graphite, Moss,
                Jade, P(20, 14, 26, 5, 23, 18, 6), 8, true, .22f, .42f),
        };

        [MenuItem("Let Gravity Wait/Armor/Capture Medium Whole-Body Colorways")]
        internal static void Run()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPath);
            Material selectedHead = AssetDatabase.LoadAssetAtPath<Material>(SelectedHeadPath);
            if (prefab == null) throw new InvalidOperationException("Missing " + PlayerPath);
            if (selectedHead == null)
                throw new InvalidOperationException("Missing " + SelectedHeadPath);

            Directory.CreateDirectory(Output);
            GameObject player = UnityEngine.Object.Instantiate(prefab);
            player.name = "MediumLimbReviewPlayer";
            player.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

            GameObject cameraGo = new GameObject("MediumLimbReviewCamera");
            Camera camera = cameraGo.AddComponent<Camera>();
            camera.fieldOfView = 37f;
            camera.aspect = 1f;
            camera.nearClipPlane = .025f;
            camera.farClipPlane = 100f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(.024f, .032f, .045f);
            camera.allowHDR = true;

            GameObject key = CreateDirectional(
                "MediumLimbReviewKey", 1.58f, new Color(1f, .96f, .91f),
                new Vector3(30f, -35f, 0f));
            GameObject fill = CreateDirectional(
                "MediumLimbReviewFill", .68f, new Color(.51f, .68f, 1f),
                new Vector3(18f, 142f, 0f));
            GameObject rim = CreateDirectional(
                "MediumLimbReviewRim", 1.02f, new Color(.62f, .85f, 1f),
                new Vector3(24f, 202f, 0f));

            GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "MediumLimbReviewGround";
            ground.transform.localScale = Vector3.one * 4f;
            Material groundMaterial = new Material(
                Shader.Find("Universal Render Pipeline/Lit"));
            groundMaterial.SetColor("_BaseColor", new Color(.055f, .064f, .078f));
            groundMaterial.SetFloat("_Smoothness", .18f);
            ground.GetComponent<Renderer>().sharedMaterial = groundMaterial;

            Shader liveryShader = Shader.Find("Tarsiege/Review/MediumLivery");
            if (liveryShader == null)
                throw new InvalidOperationException("Medium livery review shader is unavailable");
            Material liveryMaterial = new Material(liveryShader)
            {
                name = "M_Medium_Livery_Review_Runtime"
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

            AmbientMode oldMode = RenderSettings.ambientMode;
            Color oldLight = RenderSettings.ambientLight;
            float oldIntensity = RenderSettings.ambientIntensity;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(.19f, .21f, .25f);
            RenderSettings.ambientIntensity = .70f;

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

                Transform tier = ActivateMedium(tpRoot);
                foreach (Renderer renderer in player.GetComponentsInChildren<Renderer>(true))
                    renderer.enabled = renderer.transform.IsChildOf(tier);
                HideWeapons(tier);
                SampleIdle(tier);

                PlayerAvatar avatar = player.GetComponent<PlayerAvatar>();
                ArmorVisualController controller = player.GetComponent<ArmorVisualController>();
                if (avatar != null) avatar.team = Team.Alpha;
                if (controller != null) controller.ApplyTeamPaint();
                SwapHead(tier, selectedHead);

                Renderer[] mediumRenderers = tier.GetComponentsInChildren<Renderer>(true)
                    .Where(renderer => renderer.name.StartsWith("MEDIUM_",
                        StringComparison.Ordinal))
                    .ToArray();
                InstallReviewMaterial(mediumRenderers, selectedHead, liveryMaterial);
                Bounds bounds = EnabledBounds(player);
                float distance = FrameDistance(bounds);

                for (int option = 0; option < Specs.Length; option++)
                {
                    ClearBlocks(mediumRenderers);
                    SwapHead(tier, selectedHead);
                    ApplyOption(mediumRenderers, Specs[option], liveryMaterial);

                    string folder = Path.Combine(
                        Output, (option + 1) + "_" +
                        Specs[option].Slug.ToLowerInvariant());
                    Directory.CreateDirectory(folder);
                    PoseCamera(camera, bounds, 0f, distance, bounds.center);
                    Capture(camera, Path.Combine(folder, "front.png"));
                    PoseCamera(camera, bounds, 38f, distance, bounds.center);
                    Capture(camera, Path.Combine(folder, "threequarter.png"));
                    PoseCamera(camera, bounds, 180f, distance, bounds.center);
                    Capture(camera, Path.Combine(folder, "back.png"));
                }
            }
            finally
            {
                RenderSettings.ambientMode = oldMode;
                RenderSettings.ambientLight = oldLight;
                RenderSettings.ambientIntensity = oldIntensity;
                UnityEngine.Object.DestroyImmediate(player);
                UnityEngine.Object.DestroyImmediate(cameraGo);
                UnityEngine.Object.DestroyImmediate(key);
                UnityEngine.Object.DestroyImmediate(fill);
                UnityEngine.Object.DestroyImmediate(rim);
                UnityEngine.Object.DestroyImmediate(liveryMaterial);
                UnityEngine.Object.DestroyImmediate(groundMaterial);
                UnityEngine.Object.DestroyImmediate(ground);
            }

            AssetDatabase.Refresh();
            Debug.Log("[MediumWholeBodyReview] captured " + (Specs.Length * 3) +
                      " authored livery frames with Offset Crest head to " + Output);
        }

        static void InstallReviewMaterial(IEnumerable<Renderer> renderers,
            Material selectedHead, Material liveryMaterial)
        {
            foreach (Renderer renderer in renderers)
            {
                Material[] materials = renderer.sharedMaterials;
                bool changed = false;
                for (int slot = 0; slot < materials.Length; slot++)
                {
                    Material material = materials[slot];
                    if (IsHead(material, selectedHead) || IsLine(material)) continue;
                    materials[slot] = liveryMaterial;
                    changed = true;
                }
                if (changed) renderer.sharedMaterials = materials;
            }
        }

        static void ApplyOption(IEnumerable<Renderer> renderers, LiverySpec spec,
            Material liveryMaterial)
        {
            foreach (Renderer renderer in renderers)
            {
                int role = RoleFor(renderer.name);
                int pattern = role == 0 ? 0 : spec.Patterns[role - 1];
                bool rightSide = renderer.name.EndsWith("_R", StringComparison.Ordinal);
                bool mirror = spec.Mirror && rightSide;
                Bounds bounds = renderer.bounds;

                for (int slot = 0; slot < renderer.sharedMaterials.Length; slot++)
                {
                    Material material = renderer.sharedMaterials[slot];
                    if (material == null || material.name.IndexOf("_Head",
                        StringComparison.OrdinalIgnoreCase) >= 0) continue;

                    var block = new MaterialPropertyBlock();
                    if (IsLine(material))
                    {
                        Color line = Color.Lerp(spec.Accent, spec.Secondary, .32f);
                        block.SetColor("_BaseColor", line);
                        block.SetColor("_Color", line);
                        block.SetColor("_EmissionColor", line * .10f);
                    }
                    else if (material == liveryMaterial)
                    {
                        Color primary = role == 0 ? spec.Body : spec.Primary;
                        Color secondary = role == 0 ? spec.Body : spec.Secondary;
                        Color tertiary = role == 0 ? spec.Body : spec.Tertiary;
                        block.SetColor("_Primary", primary);
                        block.SetColor("_Secondary", secondary);
                        block.SetColor("_Tertiary", tertiary);
                        block.SetColor("_Accent", spec.Accent);
                        block.SetFloat("_Pattern", pattern);
                        block.SetFloat("_Marking", MarkingForRole(spec.Marking, role));
                        block.SetFloat("_Mirror", mirror ? 1f : 0f);
                        block.SetFloat("_Role", role);
                        block.SetFloat("_Metallic", role == 0 ? .07f : spec.Metallic);
                        block.SetFloat("_SecondaryMetallic", role == 0 ? .10f :
                            Mathf.Clamp01(spec.Metallic + .18f));
                        block.SetFloat("_Smoothness", role == 0 ? .22f : spec.Smoothness);
                        block.SetFloat("_SecondarySmoothness", role == 0 ? .26f :
                            Mathf.Clamp01(spec.Smoothness + .09f));
                        block.SetVector("_PartMin", new Vector4(bounds.min.x,
                            bounds.min.y, bounds.min.z, 0f));
                        block.SetVector("_PartMax", new Vector4(bounds.max.x,
                            bounds.max.y, bounds.max.z, 0f));
                    }
                    renderer.SetPropertyBlock(block, slot);
                }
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

        static int MarkingForRole(int marking, int role)
        {
            return role == 1 || role == 2 || role == 3 || role == 5 ? marking : 0;
        }

        static bool IsLine(Material material)
        {
            return material != null && material.name.IndexOf("_Line",
                StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static bool IsHead(Material material, Material selectedHead)
        {
            return material != null && (material == selectedHead ||
                material.name.IndexOf("_Head", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        static void ClearBlocks(IEnumerable<Renderer> renderers)
        {
            foreach (Renderer renderer in renderers)
                for (int slot = 0; slot < renderer.sharedMaterials.Length; slot++)
                    renderer.SetPropertyBlock(null, slot);
        }

        static void SwapHead(Transform tier, Material selectedHead)
        {
            foreach (Renderer renderer in tier.GetComponentsInChildren<Renderer>(true))
            {
                Material[] materials = renderer.sharedMaterials;
                var headSlots = new List<int>();
                for (int slot = 0; slot < materials.Length; slot++)
                    if (materials[slot] != null &&
                        (materials[slot].name == "M_Roamer_Medium_Head" ||
                         materials[slot].name == selectedHead.name))
                    {
                        materials[slot] = selectedHead;
                        headSlots.Add(slot);
                    }
                if (headSlots.Count == 0) continue;
                renderer.sharedMaterials = materials;
                foreach (int slot in headSlots)
                {
                    var block = new MaterialPropertyBlock();
                    block.SetColor("_BaseColor", Color.white);
                    block.SetColor("_Color", Color.white);
                    block.SetColor("_EmissionColor", Color.white);
                    CopyTexture(selectedHead, block, "_BaseMap");
                    CopyTexture(selectedHead, block, "_MainTex");
                    CopyTexture(selectedHead, block, "_BumpMap");
                    CopyTexture(selectedHead, block, "_MetallicGlossMap");
                    CopyTexture(selectedHead, block, "_OcclusionMap");
                    CopyTexture(selectedHead, block, "_EmissionMap");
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
                .Where(renderer => renderer.enabled && renderer.gameObject.activeInHierarchy)
                .ToArray();
            if (renderers.Length == 0)
                throw new InvalidOperationException("Medium limb capture has no renderers");
            Bounds bounds = renderers[0].bounds;
            for (int index = 1; index < renderers.Length; index++)
                bounds.Encapsulate(renderers[index].bounds);
            return bounds;
        }

        static Transform Find(Transform root, string name)
        {
            foreach (Transform transform in root.GetComponentsInChildren<Transform>(true))
                if (transform.name == name) return transform;
            return null;
        }

        static void Capture(Camera camera, string path)
        {
            RenderTexture rt = new RenderTexture(Size, Size, 24,
                RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            Texture2D texture = new Texture2D(Size, Size, TextureFormat.RGB24, false);
            RenderTexture previous = RenderTexture.active;
            camera.targetTexture = rt;
            camera.Render();
            RenderTexture.active = rt;
            texture.ReadPixels(new Rect(0, 0, Size, Size), 0, 0);
            texture.Apply();
            File.WriteAllBytes(path, texture.EncodeToPNG());
            camera.targetTexture = null;
            RenderTexture.active = previous;
            UnityEngine.Object.DestroyImmediate(texture);
            UnityEngine.Object.DestroyImmediate(rt);
        }
    }
}
