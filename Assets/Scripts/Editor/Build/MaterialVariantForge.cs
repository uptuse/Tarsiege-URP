using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Builds reviewable, production-ready PBR finish variants for all shipped weapons
    /// and the light/medium/heavy jetpack wing rigs. Wing finishes share a near-black
    /// textured primary skin with restrained metal edges and low-output signals.
    /// </summary>
    internal static class MaterialVariantForge
    {
        const string Root = "Assets/Content/MaterialVariants";
        const string WeaponMaterialRoot = Root + "/Weapons/Shared";
        const string WeaponPrefabRoot = Root + "/Weapons/Prefabs";
        const string WingMaterialRoot = Root + "/Wings/Materials";
        const string WingPrefabRoot = Root + "/Wings/Prefabs";
        const string PreviewRoot = Root + "/Previews";
        const string FamilyRoot = "Assets/Content/Weapons/FamilyMaterials/Materials";
        const string SourceRoot = "Assets/Content/SharedMaterials/CC0/ambientCG/Generated";
        const string PlayerPrefabPath = "Assets/Resources/Prefabs/Player/Player.prefab";

        static readonly string[] WeaponOptions = { "Armory", "Field", "Aegis" };
        static readonly string[] WingOptions = { "Clean", "Field", "Veteran", "Aegis" };

        static readonly string[] WeaponMaterials =
        {
            "M_WF_TeamPaint", "M_WF_Ceramic", "M_WF_PanelNavy",
            "M_WF_FieldOlive", "M_WF_Graphite", "M_WF_Metal",
            "M_WF_HeatMetal", "M_WF_Copper", "M_WF_DiscOrange",
            "M_WF_AccentOchre", "M_WF_GlowCyan", "M_WF_GlowTarget",
            "M_WF_GlowRepair",
        };

        static readonly (string Id, string Label)[] Weapons =
        {
            ("gun_spinfusor", "Spinfusor"),
            ("gun_grenade", "GrenadeLauncher"),
            ("gun_plasma", "PlasmaGun"),
            ("gun_laser", "LaserRifle"),
            ("gun_mortar", "Mortar"),
            ("gun_chaingun", "Chaingun"),
            ("gun_blaster", "Blaster"),
            ("gun_repair", "RepairGun"),
            ("gun_targeting", "TargetingLaser"),
        };

        static readonly string[] WingSets = { "Light", "Medium", "Heavy" };

        [MenuItem("Tarsiege/Presentation/Forge Material Variants")]
        public static void Run()
        {
            EnsureFolders();
            var weaponVariants = BuildWeaponMaterials();
            var wingVariants = BuildWingMaterials();
            ApplyProductionDefaults(weaponVariants, wingVariants);
            AssetDatabase.SaveAssets();

            GameObject player = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPrefabPath);
            if (player == null)
                throw new InvalidOperationException("Player prefab not found: " + PlayerPrefabPath);

            var weaponPrefabs = BuildWeaponPrefabs(player, weaponVariants);
            var wingPrefabs = BuildWingPrefabs(player, wingVariants);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            RenderPreviews(weaponPrefabs.Concat(wingPrefabs).ToArray());
            WriteManifest();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            Debug.Log("[MaterialVariants] Built 27 weapon options, 12 wing options, and preview renders.");
        }

        [MenuItem("Tarsiege/Presentation/Forge Dark Wing Materials")]
        public static void RunWingsOnly()
        {
            EnsureFolders();
            var wingVariants = BuildWingMaterials();
            Dictionary<string, Material> field = wingVariants["Field"];
            foreach (var pair in field)
            {
                Material target = FindMaterial(pair.Key);
                CopyPropertiesPreserveName(pair.Value, target);
            }
            AssetDatabase.SaveAssets();

            GameObject player = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPrefabPath);
            if (player == null)
                throw new InvalidOperationException("Player prefab not found: " + PlayerPrefabPath);

            var wingPrefabs = BuildWingPrefabs(player, wingVariants);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            RenderPreviews(wingPrefabs.ToArray());
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            Debug.Log("[MaterialVariants] Applied the dark wing palette to all 12 wing options.");
        }

static void EnsureFolders()
        {
            foreach (string folder in new[]
            {
                Root, WeaponMaterialRoot, WeaponPrefabRoot, WingMaterialRoot,
                WingPrefabRoot, PreviewRoot,
                WeaponMaterialRoot + "/Armory", WeaponMaterialRoot + "/Field",
                WeaponMaterialRoot + "/Aegis",
                WingMaterialRoot + "/Clean", WingMaterialRoot + "/Field",
                WingMaterialRoot + "/Veteran", WingMaterialRoot + "/Aegis",
            })
            {
                string absolute = Path.GetFullPath(folder);
                if (!Directory.Exists(absolute))
                    Directory.CreateDirectory(absolute);
            }
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        }

        static Dictionary<string, Dictionary<string, Material>> BuildWeaponMaterials()
        {
            var result = new Dictionary<string, Dictionary<string, Material>>();
            foreach (string option in WeaponOptions)
            {
                var optionMaterials = new Dictionary<string, Material>();
                foreach (string baseName in WeaponMaterials)
                {
                    Material source = AssetDatabase.LoadAssetAtPath<Material>(
                        FamilyRoot + "/" + baseName + ".mat");
                    if (source == null)
                        throw new InvalidOperationException("Missing family material: " + baseName);

                    var material = new Material(source)
                    {
                        name = baseName + "_" + option,
                        enableInstancing = true,
                    };
                    ConfigureWeaponMaterial(material, baseName, option);
                    string path = WeaponMaterialRoot + "/" + option + "/" +
                                  material.name + ".mat";
                    optionMaterials[baseName] = Upsert(material, path);
                }
                result[option] = optionMaterials;
            }
            return result;
        }

static void ConfigureWeaponMaterial(Material material, string baseName, string option)
        {
            if (option == "Aegis")
            {
                ConfigureAegisWeaponMaterial(material, baseName);
                return;
            }

            bool field = option == "Field";
            bool glow = baseName.IndexOf("Glow", StringComparison.Ordinal) >= 0;
            bool graphite = baseName.EndsWith("Graphite", StringComparison.Ordinal);
            bool metal = baseName.EndsWith("Metal", StringComparison.Ordinal) ||
                         baseName.EndsWith("HeatMetal", StringComparison.Ordinal) ||
                         baseName.EndsWith("Copper", StringComparison.Ordinal);

            if (!glow)
            {
                string family = graphite ? "Rubber004" :
                    (metal ? (field ? "Metal046B" : "Metal031") : "PaintedMetal007");
                material.SetTexture("_BaseMap", LoadTexture(family, "NeutralBase.png"));
                material.SetTexture("_NormalMap", LoadTexture(family, "NormalGL.jpg"));
                material.SetTexture("_MaskMap", LoadTexture(family, "Mask_MAHS.png"));

                float normal = graphite ? (field ? .48f : .24f) :
                    (metal ? (field ? .68f : .34f) : (field ? .54f : .28f));
                material.SetFloat("_NormalScale", normal);
                material.SetFloat("_Smoothness", graphite ? (field ? .76f : .88f) :
                    (metal ? (field ? .72f : .92f) : (field ? .78f : .92f)));
                material.SetFloat("_Metallic", graphite ? 0f : 1f);
                material.SetFloat("_OcclusionStrength", field ? .92f : .72f);
                material.SetFloat("_Tiling", graphite ? 11f : (metal ? 9f : 7.5f));
                material.SetFloat("_BandStrength", field ? .12f : .06f);
                material.SetFloat("_BandWidth", .075f);

                if (field && material.HasProperty("_BaseColor"))
                {
                    Color tint = material.GetColor("_BaseColor");
                    material.SetColor("_BaseColor",
                        Color.Lerp(tint, new Color(.055f, .06f, .07f, tint.a), .075f));
                }
            }
            else
            {
                material.SetFloat("_BandStrength", 0f);
                material.SetFloat("_NormalScale", field ? .34f : .22f);
                if (material.HasProperty("_EmissionStrength"))
                    material.SetFloat("_EmissionStrength",
                        material.GetFloat("_EmissionStrength") * (field ? 1.08f : 1f));
            }
        }

static void ConfigureAegisWeaponMaterial(Material material, string baseName)
        {
            bool glow = baseName.IndexOf("Glow", StringComparison.Ordinal) >= 0;
            bool graphite = baseName.EndsWith("Graphite", StringComparison.Ordinal);
            bool ceramic = baseName.EndsWith("Ceramic", StringComparison.Ordinal);
            bool metal = baseName.EndsWith("Metal", StringComparison.Ordinal) ||
                         baseName.EndsWith("HeatMetal", StringComparison.Ordinal) ||
                         baseName.EndsWith("Copper", StringComparison.Ordinal);

            if (glow)
            {
                Color emission = baseName.EndsWith("GlowTarget", StringComparison.Ordinal)
                    ? new Color(1f, .22f, .02f, 1f)
                    : baseName.EndsWith("GlowRepair", StringComparison.Ordinal)
                        ? new Color(.04f, 1f, .34f, 1f)
                        : new Color(.02f, .78f, 1f, 1f);
                Color housing = baseName.EndsWith("GlowTarget", StringComparison.Ordinal)
                    ? new Color(.12f, .025f, .005f, 1f)
                    : baseName.EndsWith("GlowRepair", StringComparison.Ordinal)
                        ? new Color(.005f, .10f, .035f, 1f)
                        : new Color(.005f, .055f, .12f, 1f);

                SetColorIfPresent(material, "_BaseColor", housing);
                SetColorIfPresent(material, "_EmissionColor", emission);
                SetIfPresent(material, "_EmissionStrength",
                    baseName.EndsWith("GlowCyan", StringComparison.Ordinal) ? 6.2f : 5.7f);
                SetIfPresent(material, "_NormalScale", .16f);
                SetIfPresent(material, "_Smoothness", 1f);
                SetIfPresent(material, "_BandStrength", 0f);
                return;
            }

            string family = graphite ? "Rubber004" :
                (metal ? "Metal031" : "PaintedMetal007");
            material.SetTexture("_BaseMap", LoadTexture(family, "NeutralBase.png"));
            material.SetTexture("_NormalMap", LoadTexture(family, "NormalGL.jpg"));
            material.SetTexture("_MaskMap", LoadTexture(family, "Mask_MAHS.png"));

            SetColorIfPresent(material, "_BaseColor", GetAegisWeaponColor(material, baseName));
            SetColorIfPresent(material, "_BandColor",
                baseName.EndsWith("DiscOrange", StringComparison.Ordinal) ||
                baseName.EndsWith("AccentOchre", StringComparison.Ordinal)
                    ? new Color(.008f, .025f, .075f, 1f)
                    : new Color(.015f, .64f, 1f, 1f));
            SetIfPresent(material, "_NormalScale",
                graphite ? .18f : metal ? .40f : ceramic ? .22f : .32f);
            SetIfPresent(material, "_Smoothness",
                graphite ? .54f : metal ? .90f : ceramic ? .82f : .74f);
            SetIfPresent(material, "_Metallic",
                graphite ? .04f : ceramic ? .24f : .88f);
            SetIfPresent(material, "_OcclusionStrength", .90f);
            SetIfPresent(material, "_Tiling", graphite ? 18f : metal ? 15f : 13f);
            SetIfPresent(material, "_BandScale", 1.45f);
            SetIfPresent(material, "_BandWidth", .045f);
            SetIfPresent(material, "_BandStrength",
                baseName.EndsWith("DiscOrange", StringComparison.Ordinal) ||
                baseName.EndsWith("AccentOchre", StringComparison.Ordinal) ? .08f : .24f);
        }

static Color GetAegisWeaponColor(Material material, string baseName)
        {
            if (baseName.EndsWith("TeamPaint", StringComparison.Ordinal))
                return new Color(.045f, .19f, .72f, 1f);
            if (baseName.EndsWith("Ceramic", StringComparison.Ordinal))
                return new Color(.46f, .72f, .95f, 1f);
            if (baseName.EndsWith("PanelNavy", StringComparison.Ordinal))
                return new Color(.012f, .035f, .12f, 1f);
            if (baseName.EndsWith("FieldOlive", StringComparison.Ordinal))
                return new Color(.02f, .32f, .34f, 1f);
            if (baseName.EndsWith("Graphite", StringComparison.Ordinal))
                return new Color(.008f, .016f, .035f, 1f);
            if (baseName.EndsWith("HeatMetal", StringComparison.Ordinal))
                return new Color(.22f, .08f, .42f, 1f);
            if (baseName.EndsWith("Copper", StringComparison.Ordinal))
                return new Color(.82f, .26f, .035f, 1f);
            if (baseName.EndsWith("DiscOrange", StringComparison.Ordinal))
                return new Color(1f, .12f, .01f, 1f);
            if (baseName.EndsWith("AccentOchre", StringComparison.Ordinal))
                return new Color(.96f, .48f, .015f, 1f);
            if (baseName.EndsWith("Metal", StringComparison.Ordinal))
                return new Color(.13f, .22f, .34f, 1f);
            return material.HasProperty("_BaseColor")
                ? material.GetColor("_BaseColor")
                : Color.white;
        }



        static Dictionary<string, Dictionary<string, Material>> BuildWingMaterials()
        {
            var result = new Dictionary<string, Dictionary<string, Material>>();
            foreach (string option in WingOptions)
            {
                var map = new Dictionary<string, Material>();
                foreach (string set in WingSets)
                {
                    foreach (string suffix in new[] { "Armor", "Trim" })
                    {
                        string baseName = "M_Jetpack" + set + suffix;
                        Material source = FindMaterial(suffix == "Armor"
                            ? "M_JetpackDark"
                            : "M_JetpackMechanical");
                        Material material = new Material(source)
                        {
                            name = baseName + "_" + option,
                            enableInstancing = true,
                        };
                        ConfigureWingArmor(material, suffix == "Trim", option);
                        map[baseName] = Upsert(material, WingMaterialRoot + "/" + option +
                            "/" + material.name + ".mat");
                    }
                }

                foreach (string baseName in new[]
                {
                    "M_JetpackMechanical", "M_JetpackDark",
                    "M_JetpackSignal", "M_ArmorPlate"
                })
                {
                    Material source = FindMaterial(baseName);
                    Material material = new Material(source)
                    {
                        name = baseName + "_" + option,
                        enableInstancing = true,
                    };
                    ConfigureWingUtility(material, baseName, option);
                    map[baseName] = Upsert(material, WingMaterialRoot + "/" + option +
                        "/" + material.name + ".mat");
                }
                result[option] = map;
            }
            return result;
        }

        static void ConfigureWingArmor(Material material, bool trim, string option)
        {
            bool clean = option == "Clean";
            bool veteran = option == "Veteran";
            string family = trim
                ? (veteran ? "Metal046B" : "Metal031")
                : "Rubber004";
            if (material.HasProperty("_BaseMap"))
                material.SetTexture("_BaseMap", LoadTexture(family, "NeutralBase.png"));
            if (material.HasProperty("_BumpMap"))
                material.SetTexture("_BumpMap", LoadTexture(family, "NormalGL.jpg"));
            if (material.HasProperty("_MetallicGlossMap"))
                material.SetTexture("_MetallicGlossMap", LoadTexture(family, "Mask_MAHS.png"));
            if (material.HasProperty("_OcclusionMap"))
                material.SetTexture("_OcclusionMap", LoadTexture(family, "Mask_MAHS.png"));

            Color blackSkin = option == "Aegis"
                ? new Color(.020f, .030f, .033f, 1f)
                : option == "Clean"
                    ? new Color(.024f, .029f, .031f, 1f)
                    : option == "Veteran"
                        ? new Color(.008f, .010f, .011f, 1f)
                        // Field is the gameplay finish: broad armor panels carry the
                        // approved midnight-navy coating instead of reading as black.
                        : new Color(.045f, .060f, .105f, 1f);
            Color darkEdge = veteran
                ? new Color(.035f, .039f, .041f, 1f)
                : option == "Field"
                    // Aged bronze is restricted to ribs, cowls and load hardware.
                    ? new Color(.110f, .084f, .054f, 1f)
                    : new Color(.052f, .060f, .064f, 1f);
            Color color = trim ? darkEdge : blackSkin;
            SetColorIfPresent(material, "_BaseColor", color);
            SetColorIfPresent(material, "_Color", color);
            SetIfPresent(material, "_BumpScale", trim ? .42f : clean ? .38f : .62f);
            SetIfPresent(material, "_Metallic", trim ? .90f : .16f);
            SetIfPresent(material, "_Smoothness", trim
                ? (clean ? .56f : veteran ? .30f : option == "Field" ? .40f : .44f)
                : (clean ? .34f : veteran ? .18f : option == "Field" ? .31f : .27f));
            SetIfPresent(material, "_OcclusionStrength", veteran ? 1f : .9f);
            material.EnableKeyword("_NORMALMAP");
            material.EnableKeyword("_METALLICSPECGLOSSMAP");
            material.EnableKeyword("_OCCLUSIONMAP");
        }

        static void ConfigureWingUtility(Material material, string baseName, string option)
        {
            if (baseName == "M_JetpackSignal")
            {
                Color signal = option == "Veteran"
                    ? new Color(.010f, .14f, .145f, 1f)
                    : option == "Aegis"
                        ? new Color(.018f, .27f, .28f, 1f)
                        : option == "Field"
                            ? new Color(.14f, .20f, .30f, 1f)
                            : new Color(.012f, .20f, .21f, 1f);
                SetColorIfPresent(material, "_BaseColor",
                    option == "Field"
                        ? new Color(.040f, .055f, .082f, 1f)
                        : new Color(.006f, .020f, .022f, 1f));
                SetColorIfPresent(material, "_Color",
                    option == "Field"
                        ? new Color(.040f, .055f, .082f, 1f)
                        : new Color(.006f, .020f, .022f, 1f));
                SetColorIfPresent(material, "_EmissionColor", signal);
                SetIfPresent(material, "_Metallic", .32f);
                SetIfPresent(material, "_Smoothness", option == "Field" ? .48f : .54f);
                material.EnableKeyword("_EMISSION");
                material.globalIlluminationFlags =
                    UnityEngine.MaterialGlobalIlluminationFlags.None;
                return;
            }

            bool clean = option == "Clean";
            bool veteran = option == "Veteran";
            string family = baseName == "M_JetpackDark" ? "Rubber004" :
                baseName == "M_JetpackMechanical" ? (veteran ? "Metal046B" : "Metal031") :
                (veteran ? "Metal046B" : "PaintedMetal007");
            if (material.HasProperty("_BaseMap"))
                material.SetTexture("_BaseMap", LoadTexture(family, "NeutralBase.png"));
            if (material.HasProperty("_BumpMap"))
                material.SetTexture("_BumpMap", LoadTexture(family, "NormalGL.jpg"));
            if (material.HasProperty("_MetallicGlossMap"))
                material.SetTexture("_MetallicGlossMap", LoadTexture(family, "Mask_MAHS.png"));
            if (material.HasProperty("_OcclusionMap"))
                material.SetTexture("_OcclusionMap", LoadTexture(family, "Mask_MAHS.png"));
            SetIfPresent(material, "_BumpScale", clean ? .28f : veteran ? .68f : .46f);
            SetIfPresent(material, "_Metallic", baseName == "M_JetpackDark" ? .16f : 1f);
            SetIfPresent(material, "_Smoothness", baseName == "M_JetpackDark" ? .27f :
                clean ? .72f : veteran ? .34f : .52f);
            SetIfPresent(material, "_OcclusionStrength", veteran ? 1f : .8f);
            Color utilityColor = baseName == "M_JetpackDark"
                ? (option == "Field"
                    ? new Color(.009f, .012f, .016f, 1f)
                    : new Color(.012f, .016f, .018f, 1f))
                : baseName == "M_JetpackMechanical"
                    ? (option == "Field"
                        ? new Color(.045f, .052f, .058f, 1f)
                        : new Color(.060f, .070f, .076f, 1f))
                    : option == "Field"
                        ? new Color(.078f, .062f, .047f, 1f)
                        : new Color(.030f, .038f, .043f, 1f);
            SetColorIfPresent(material, "_BaseColor", utilityColor);
            SetColorIfPresent(material, "_Color", utilityColor);
            material.EnableKeyword("_NORMALMAP");
            material.EnableKeyword("_METALLICSPECGLOSSMAP");
            material.EnableKeyword("_OCCLUSIONMAP");
        }

        static void ApplyProductionDefaults(
            Dictionary<string, Dictionary<string, Material>> weaponVariants,
            Dictionary<string, Dictionary<string, Material>> wingVariants)
        {
            foreach (string baseName in WeaponMaterials)
            {
                Material target = AssetDatabase.LoadAssetAtPath<Material>(
                    FamilyRoot + "/" + baseName + ".mat");
                CopyPropertiesPreserveName(weaponVariants["Field"][baseName], target);
            }

            Dictionary<string, Material> field = wingVariants["Field"];
            foreach (var pair in field)
            {
                Material target = FindMaterial(pair.Key);
                CopyPropertiesPreserveName(pair.Value, target);
            }
        }

        static List<(string Name, string Path)> BuildWeaponPrefabs(
            GameObject player,
            Dictionary<string, Dictionary<string, Material>> variants)
        {
            var previews = new List<(string Name, string Path)>();
            Transform[] transforms = player.GetComponentsInChildren<Transform>(true);
            foreach (var weapon in Weapons)
            {
                Transform source = transforms.FirstOrDefault(t =>
                    t.name == "VM_" + weapon.Id);
                if (source == null)
                    throw new InvalidOperationException("Viewmodel missing: VM_" + weapon.Id);

                foreach (string option in WeaponOptions)
                {
                    GameObject clone = UnityEngine.Object.Instantiate(source.gameObject);
                    clone.name = weapon.Label + "_" + option;
                    ResetRoot(clone.transform);
                    clone.SetActive(true);
                    SwapMaterials(clone, variants[option]);
                    string folder = WeaponPrefabRoot + "/" + weapon.Label;
                    Directory.CreateDirectory(Path.GetFullPath(folder));
                    AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                    string path = folder + "/" + clone.name + ".prefab";
                    PrefabUtility.SaveAsPrefabAsset(clone, path);
                    UnityEngine.Object.DestroyImmediate(clone);
                    previews.Add((cloneName(weapon.Label, option), path));
                }
            }
            return previews;
        }

        static List<(string Name, string Path)> BuildWingPrefabs(
            GameObject player,
            Dictionary<string, Dictionary<string, Material>> variants)
        {
            var previews = new List<(string Name, string Path)>();
            Transform[] transforms = player.GetComponentsInChildren<Transform>(true);
            foreach (string set in WingSets)
            {
                Transform source = transforms.FirstOrDefault(t => t.name == "JetRig_" + set);
                if (source == null)
                    throw new InvalidOperationException("Wing rig missing: JetRig_" + set);

                foreach (string option in WingOptions)
                {
                    GameObject clone = UnityEngine.Object.Instantiate(source.gameObject);
                    clone.name = "Wings_" + set + "_" + option;
                    ResetRoot(clone.transform);
                    clone.SetActive(true);
                    SwapMaterials(clone, variants[option]);
                    string folder = WingPrefabRoot + "/" + set;
                    Directory.CreateDirectory(Path.GetFullPath(folder));
                    AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                    string path = folder + "/" + clone.name + ".prefab";
                    PrefabUtility.SaveAsPrefabAsset(clone, path);
                    UnityEngine.Object.DestroyImmediate(clone);
                    previews.Add((cloneName("Wings_" + set, option), path));
                }
            }
            return previews;
        }

        static string cloneName(string label, string option) => label + "_" + option;

        static void ResetRoot(Transform root)
        {
            root.position = Vector3.zero;
            root.rotation = Quaternion.identity;
            root.localScale = Vector3.one;
        }

        static void SwapMaterials(GameObject root, Dictionary<string, Material> mapping)
        {
            foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
            {
                Material[] materials = renderer.sharedMaterials;
                bool changed = false;
                for (int i = 0; i < materials.Length; i++)
                {
                    Material current = materials[i];
                    if (current != null && mapping.TryGetValue(current.name, out Material replacement))
                    {
                        materials[i] = replacement;
                        changed = true;
                    }
                }
                if (changed)
                    renderer.sharedMaterials = materials;
            }
        }

        static void RenderPreviews((string Name, string Path)[] prefabs)
        {
            foreach (var entry in prefabs)
            {
                GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(entry.Path);
                if (asset == null)
                    continue;
                RenderPreview(asset, PreviewRoot + "/" + entry.Name + ".png");
            }
        }


        internal static void RenderNamedPrefab(
            string prefabPath,
            string previewName)
        {
            GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (asset == null)
                throw new InvalidOperationException(
                    "Preview prefab not found: " + prefabPath);

            RenderPreview(asset, PreviewRoot + "/" + previewName + ".png");
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        }


        static void RenderPreview(GameObject asset, string outputPath)
        {
            var utility = new PreviewRenderUtility();
            utility.cameraFieldOfView = 28f;
            utility.camera.clearFlags = CameraClearFlags.SolidColor;
            utility.camera.backgroundColor = new Color(.055f, .065f, .08f, 1f);
            utility.camera.nearClipPlane = .01f;
            utility.camera.farClipPlane = 10000f;
            utility.lights[0].intensity = 1.35f;
            utility.lights[0].transform.rotation = Quaternion.Euler(38f, 34f, 0f);
            utility.lights[1].intensity = .68f;
            utility.ambientColor = new Color(.30f, .34f, .40f, 1f);

            GameObject instance = UnityEngine.Object.Instantiate(asset);
            instance.transform.position = Vector3.zero;
            instance.transform.rotation = Quaternion.identity;
            utility.AddSingleGO(instance);

            Renderer[] renderers = instance.GetComponentsInChildren<Renderer>(true)
                .Where(r => !(r is ParticleSystemRenderer) &&
                            !(r is TrailRenderer) && !(r is LineRenderer))
                .ToArray();
            if (renderers.Length == 0)
            {
                utility.Cleanup();
                return;
            }

            Bounds bounds = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++)
                bounds.Encapsulate(renderers[i].bounds);
            instance.transform.position -= bounds.center;
            float radius = Mathf.Max(.05f, bounds.extents.magnitude);
            Vector3 direction = new Vector3(1.15f, .60f, -1f).normalized;
            float distance = radius /
                Mathf.Sin(utility.cameraFieldOfView * .5f * Mathf.Deg2Rad) * 1.04f;
            utility.camera.transform.position = direction * distance;
            utility.camera.transform.LookAt(Vector3.zero);

            utility.BeginPreview(new Rect(0, 0, 640, 640), GUIStyle.none);
            utility.camera.Render();
            Texture rendered = utility.EndPreview();
            RenderTexture temporary = RenderTexture.GetTemporary(
                rendered.width, rendered.height, 0, RenderTextureFormat.ARGB32);
            Graphics.Blit(rendered, temporary);
            RenderTexture previous = RenderTexture.active;
            RenderTexture.active = temporary;
            var copy = new Texture2D(rendered.width, rendered.height,
                TextureFormat.RGBA32, false);
            copy.ReadPixels(new Rect(0, 0, rendered.width, rendered.height), 0, 0);
            copy.Apply();
            File.WriteAllBytes(Path.GetFullPath(outputPath), copy.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(copy);
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(temporary);
            utility.Cleanup();
        }

static void WriteManifest()
        {
            string text =
                "TARSIEGE MATERIAL VARIANTS\n\n" +
                "Weapons: Armory (clean manufactured), Field (worn service), and Aegis (high-energy sci-fi prototype).\n" +
                "Wings: Clean, Field, Veteran, and Aegis for Light, Medium, and Heavy rigs.\n" +
                "Default gameplay finish: Field weapons and Field wings.\n\n" +
                "Wing material rationale:\n" +
                "- Near-black textured composite is the primary skin on every tier.\n" +
                "- Narrow dark-metal edges retain form under gameplay lighting.\n" +
                "- Powered routing uses a muted, low-output teal rather than cyan.\n" +
                "- Clean, Field, Veteran, and Aegis vary wear and response, not palette.\n\n" +
                "CC0 source surfaces:\n" +
                "- Metal031: clean smooth metal\n" +
                "- Metal046B: dark dirty worn metal\n" +
                "- PaintedMetal007: blue painted metal with scratches\n" +
                "- Rubber004: matte black rubberized surface\n" +
                "Source URLs and license are recorded under Assets/Content/SharedMaterials/CC0/ambientCG/SOURCES.txt.\n";
            File.WriteAllText(Path.GetFullPath(Root + "/README.txt"), text);
        }

        static Texture2D LoadTexture(string family, string suffix)
        {
            Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(
                SourceRoot + "/" + family + "_" + suffix);
            if (texture == null)
                throw new InvalidOperationException("Missing imported CC0 texture: " +
                    family + "_" + suffix);
            return texture;
        }

        static Material FindMaterial(string exactName)
        {
            foreach (string guid in AssetDatabase.FindAssets(exactName + " t:Material"))
            {
                Material material = AssetDatabase.LoadAssetAtPath<Material>(
                    AssetDatabase.GUIDToAssetPath(guid));
                if (material != null && material.name == exactName)
                    return material;
            }
            throw new InvalidOperationException("Material not found: " + exactName);
        }

        static Material Upsert(Material source, string path)
        {
            Material existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing == null)
            {
                AssetDatabase.CreateAsset(source, path);
                return source;
            }
            EditorUtility.CopySerialized(source, existing);
            existing.name = source.name;
            EditorUtility.SetDirty(existing);
            UnityEngine.Object.DestroyImmediate(source);
            return existing;
        }

        static void CopyPropertiesPreserveName(Material source, Material target)
        {
            if (source == null || target == null)
                return;
            string name = target.name;
            target.shader = source.shader;
            target.CopyPropertiesFromMaterial(source);
            target.shaderKeywords = source.shaderKeywords;
            target.enableInstancing = source.enableInstancing;
            target.globalIlluminationFlags = source.globalIlluminationFlags;
            target.name = name;
            EditorUtility.SetDirty(target);
        }

        static void SetIfPresent(Material material, string property, float value)
        {
            if (material.HasProperty(property))
                material.SetFloat(property, value);
        }

static void SetColorIfPresent(Material material, string property, Color value)
        {
            if (material.HasProperty(property))
                material.SetColor(property, value);
        }

    }
}
