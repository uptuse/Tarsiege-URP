using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Tarsiege
{
    /// <summary>Stable, cosmetic-only Disc Launcher chassis and finish catalog.</summary>
    public static class SpinfusorCustomizationCatalog
    {
        public const int ChassisCount = 50;
        public const int ColorwayCount = 10;
        public const int ChoiceCount = ColorwayCount;

        public static readonly string[] ChassisNames =
        {
            "T1 CLASSIC", "T2 CLASSIC", "T3 RIVALS", "ASCEND PATHFINDER", "ASCEND BRUTE",
            "LEGIONS RAIDER", "LEGIONS SENTINEL", "AERIAL ASSAULT",
            "VENGEANCE IMPERIAL", "VENGEANCE PHOENIX",
            "ROTORJACK", "CYCLONE RELAY", "SIXFOLD CRADLE", "GYRE SENTINEL",
            "BREACH BELL", "BOMBARD CROWN", "SIEGE LANTERN", "REPULSOR YOKE",
            "LONGWATCH", "NEEDLEPOINT", "RANGEFINDER", "TWIN DATUM",
            "ION LOOM", "PLASMA MANTLE", "ARC CASKET", "HELIX BRIDGE",
            "ARSENAL ZERO", "SUNHAMMER", "TALON CIRCUIT", "CONCORD FORGE",
            "AXIAL RUPTOR", "CAGECASTER", "ROTOR HALO", "BRISTLEBACK",
            "VIPER DISC", "CHAMBERWING", "REBOUND CARBINE", "COPPERHEAD",
            "REPULSOR HOWL", "CROWN MORTAR", "BASTION ARC", "FLUX CARBINE",
            "TWIN SUN", "PHASE LOOM", "ARC FOUNDRY", "NEEDLE DISC",
            "PRISM RAIL", "LATTICE BURNER", "LONGSHOT HALO", "MERIDIAN BREAKER"
        };

        public static readonly string[] ChassisSlugs =
        {
            "T1Classic", "T2Classic", "T3Rivals", "AscendPathfinder", "AscendBrute",
            "LegionsRaider", "LegionsSentinel", "AerialAssault",
            "VengeanceImperial", "VengeancePhoenix",
            "Rotorjack", "CycloneRelay", "SixfoldCradle", "GyreSentinel",
            "BreachBell", "BombardCrown", "SiegeLantern", "RepulsorYoke",
            "Longwatch", "Needlepoint", "Rangefinder", "TwinDatum",
            "IonLoom", "PlasmaMantle", "ArcCasket", "HelixBridge",
            "ArsenalZero", "Sunhammer", "TalonCircuit", "ConcordForge",
            "AxialRuptor", "Cagecaster", "RotorHalo", "Bristleback",
            "ViperDisc", "Chamberwing", "ReboundCarbine", "Copperhead",
            "RepulsorHowl", "CrownMortar", "BastionArc", "FluxCarbine",
            "TwinSun", "PhaseLoom", "ArcFoundry", "NeedleDisc",
            "PrismRail", "LatticeBurner", "LongshotHalo", "MeridianBreaker"
        };

        public static readonly string[] ColorwayNames =
        {
            "DIAMOND SWORD CLASSIC", "BLOOD EAGLE CLASSIC", "CHILDREN OF PHOENIX",
            "STARWOLF FRONTIER", "VENGEANCE IMPERIAL", "VENGEANCE PHOENIX",
            "ASCEND PATHFINDER", "ASCEND BRUTE", "RIVALS NEON", "AERIAL STORM"
        };

        internal readonly struct Palette
        {
            public readonly Color body;
            public readonly Color secondary;
            public readonly Color accent;
            public readonly Color metal;
            public readonly Color polymer;
            public readonly Color disc;
            public readonly Color glow;

            public Palette(string bodyHex, string secondaryHex, string accentHex,
                string metalHex, string polymerHex, string discHex, string glowHex)
            {
                body = Hex(bodyHex);
                secondary = Hex(secondaryHex);
                accent = Hex(accentHex);
                metal = Hex(metalHex);
                polymer = Hex(polymerHex);
                disc = Hex(discHex);
                glow = Hex(glowHex);
            }
        }

        static readonly Palette[] Palettes =
        {
            new("D7E1E7", "215B91", "D18A2D", "59636A", "111820", "F08B25", "42D6FF"),
            new("681E22", "252A2E", "B9873D", "4A4B4C", "100E0F", "D84A2B", "FF9A44"),
            new("3B285F", "D4C9AE", "C89A35", "57525C", "17121C", "E46A2E", "E95DDA"),
            new("56654A", "B9AB84", "C98832", "555C58", "171B18", "E0772D", "62D2C2"),
            new("9BA7AF", "27384B", "B86C3B", "4E5960", "12171B", "D56832", "58C7F0"),
            new("C8B992", "682B31", "D39A39", "5B5651", "181313", "E7752F", "FFB13B"),
            new("4B8DB1", "D5E2E7", "DD7B2B", "56656C", "111A20", "F3862F", "54E2FF"),
            new("303B43", "6A2728", "B26A32", "4A5255", "111518", "D8532D", "FF7A38"),
            new("151B25", "304FB0", "E0499D", "46505F", "0B0D13", "D92B8C", "3FE7FF"),
            new("31656B", "98A8AB", "D6B33E", "4D5B5E", "101819", "E19B32", "60E4D8")
        };

        public static int ClampChassis(int value) => Mathf.Clamp(value, 0, ChassisCount - 1);
        public static int ClampColorway(int value) => Mathf.Clamp(value, 0, ColorwayCount - 1);
        public static int ClampChoice(int value) => ClampColorway(value);
        public static string ChassisName(int value) => ChassisNames[ClampChassis(value)];
        public static string ColorwayName(int value) => ColorwayNames[ClampColorway(value)];
        internal static Palette GetPalette(int value) => Palettes[ClampColorway(value)];

        static Color Hex(string value)
        {
            ColorUtility.TryParseHtmlString("#" + value, out Color color);
            return color;
        }
    }

    /// <summary>
    /// Replaces only the visual model beneath existing 1P/3P Disc Launcher rigs.
    /// Weapon definitions, sockets, recoil, damage, timing and simulation state are untouched.
    /// </summary>
    public sealed class SpinfusorCosmeticController : MonoBehaviour
    {
        const string ResourceRoot = "Weapons/SpinfusorCustomization/Models/SpinfusorModel_";
        const string OriginalModelName = "Model_gun_spinfusor";
        const string CosmeticPrefix = "Model_SpinfusorCosmetic_";

        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly int ColorId = Shader.PropertyToID("_Color");
        static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        static readonly int EmissionStrengthId = Shader.PropertyToID("_EmissionStrength");

        MaterialPropertyBlock _block;

        public void Apply(Loadout loadout)
        {
            if (loadout == null) return;
            int chassis = SpinfusorCustomizationCatalog.ClampChassis(loadout.spinfusorChassis);
            int colorway = SpinfusorCustomizationCatalog.ClampColorway(loadout.spinfusorColorway);
            string slug = SpinfusorCustomizationCatalog.ChassisSlugs[chassis];
            GameObject prefab = Resources.Load<GameObject>(ResourceRoot + slug);
            if (prefab == null)
            {
                Debug.LogWarning("[SpinfusorCosmetics] Missing chassis resource: " + slug, this);
                return;
            }

            Transform[] descendants = GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < descendants.Length; i++)
            {
                Transform weapon = descendants[i];
                if (weapon == null) continue;
                bool firstPerson = weapon.name == "VM_gun_spinfusor";
                if (!firstPerson && weapon.name != "W3P_gun_spinfusor") continue;
                ApplyToWeapon(weapon, prefab, slug, colorway, firstPerson);
            }
        }

        void ApplyToWeapon(Transform weapon, GameObject prefab, string slug, int colorway,
            bool firstPerson)
        {
            Transform original = FindDeep(weapon, OriginalModelName);
            if (original == null) return;

            string wantedName = CosmeticPrefix + slug;
            Transform cosmetic = null;
            for (int i = weapon.childCount - 1; i >= 0; i--)
            {
                Transform child = weapon.GetChild(i);
                if (!child.name.StartsWith(CosmeticPrefix, StringComparison.Ordinal)) continue;
                if (child.name == wantedName) cosmetic = child;
                else Remove(child.gameObject);
            }

            if (cosmetic == null)
            {
                GameObject instance = Instantiate(prefab, original.parent, false);
                instance.name = wantedName;
                cosmetic = instance.transform;
                cosmetic.localPosition = original.localPosition;
                cosmetic.localRotation = original.localRotation;
                cosmetic.localScale = original.localScale;
            }

            // The cosmetic prefab ships on Default; the rig it replaces lives on the Player
            // layer, which is the only layer FirstPersonWeaponLighting's key/fill/rim cull to.
            // Without this the held model renders with no weapon lighting at all.
            SetLayerRecursively(cosmetic, original.gameObject.layer);

            original.gameObject.SetActive(false);
            cosmetic.gameObject.SetActive(true);
            ApplyPbrFamily(original, cosmetic, colorway, firstPerson);
            RebindMotion(weapon, cosmetic);
        }

        void ApplyPbrFamily(Transform original, Transform cosmetic, int colorway,
            bool firstPerson)
        {
            var family = new Dictionary<string, Material>(StringComparer.Ordinal);
            Renderer[] sourceRenderers = original.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < sourceRenderers.Length; i++)
            {
                Material[] materials = sourceRenderers[i].sharedMaterials;
                for (int slot = 0; slot < materials.Length; slot++)
                {
                    Material material = materials[slot];
                    if (material != null && material.name.StartsWith("M_WF_", StringComparison.Ordinal))
                        family[material.name] = material;
                }
            }

            var palette = SpinfusorCustomizationCatalog.GetPalette(colorway);
            Renderer[] renderers = cosmetic.GetComponentsInChildren<Renderer>(true);
            _block ??= new MaterialPropertyBlock();
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer renderer = renderers[i];
                Material[] materials = renderer.sharedMaterials;
                string[] roles = new string[materials.Length];
                for (int slot = 0; slot < materials.Length; slot++)
                {
                    roles[slot] = Role(materials[slot]);
                    string familyName = FamilyMaterial(roles[slot]);
                    if (familyName != null && family.TryGetValue(familyName, out Material replacement))
                        materials[slot] = replacement;
                }
                renderer.sharedMaterials = materials;

                renderer.shadowCastingMode = firstPerson ? ShadowCastingMode.Off : ShadowCastingMode.On;
                renderer.receiveShadows = !firstPerson;
                for (int slot = 0; slot < materials.Length; slot++)
                {
                    Color color = PaletteColor(palette, roles[slot]);
                    renderer.GetPropertyBlock(_block, slot);
                    _block.SetColor(BaseColorId, color);
                    _block.SetColor(ColorId, color);
                    if (roles[slot] == "Glow")
                    {
                        _block.SetColor(EmissionColorId, color * 3.5f);
                        _block.SetFloat(EmissionStrengthId, 5f);
                    }
                    renderer.SetPropertyBlock(_block, slot);
                    _block.Clear();
                }
            }
        }

        static string Role(Material material)
        {
            if (material == null) return "Body";
            string name = material.name;
            if (name.Contains("Secondary") || name.Contains("PanelNavy") || name.Contains("FieldOlive")) return "Secondary";
            if (name.Contains("Accent") || name.Contains("Copper")) return "Accent";
            if (name.Contains("Polymer") || name.Contains("Graphite")) return "Polymer";
            if (name.Contains("Disc")) return "Disc";
            if (name.Contains("Glow")) return "Glow";
            if (name.Contains("Metal")) return "Metal";
            return "Body";
        }

        static string FamilyMaterial(string role) => role switch
        {
            "Secondary" => "M_WF_PanelNavy",
            "Accent" => "M_WF_AccentOchre",
            "Metal" => "M_WF_Metal",
            "Polymer" => "M_WF_Graphite",
            "Disc" => "M_WF_DiscOrange",
            "Glow" => "M_WF_GlowCyan",
            _ => "M_WF_Ceramic"
        };

        static Color PaletteColor(SpinfusorCustomizationCatalog.Palette palette, string role) =>
            role switch
            {
                "Secondary" => palette.secondary,
                "Accent" => palette.accent,
                "Metal" => palette.metal,
                "Polymer" => palette.polymer,
                "Disc" => palette.disc,
                "Glow" => palette.glow,
                _ => palette.body
            };

        static void RebindMotion(Transform weapon, Transform cosmetic)
        {
            var motion = weapon.GetComponent<WeaponMechanicalAnimator>();
            if (motion == null) return;
            Transform disc = FindDeep(cosmetic, "DiscProjectile");
            Transform topRail = FindDeep(cosmetic, "DiscTopRailRecoil");
            if (disc == null || topRail == null) return;

            motion.ResetPose();
            motion.Configure(motion.weaponId, motion.profile, disc, topRail,
                motion.shotDuration, motion.idlePeriod, motion.idleTranslation,
                motion.idleRotation, motion.recoilDistance, motion.idleSpinDegrees,
                motion.firingSpinDegrees);
        }

        static void SetLayerRecursively(Transform root, int layer)
        {
            Transform[] descendants = root.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < descendants.Length; i++)
                descendants[i].gameObject.layer = layer;
        }

        static Transform FindDeep(Transform root, string name)
        {
            if (root == null) return null;
            Transform[] descendants = root.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < descendants.Length; i++)
                if (descendants[i].name == name) return descendants[i];
            return null;
        }

        static void Remove(GameObject target)
        {
            target.SetActive(false);
            if (Application.isPlaying) Destroy(target);
            else DestroyImmediate(target);
        }
    }
}
