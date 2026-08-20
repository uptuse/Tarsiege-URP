using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// One PBR surface language for every shipped locked gun. The source weapons came
    /// from unrelated packs and several contain no usable UVs, so these materials use
    /// object-space triplanar projection. The texture set still carries real albedo,
    /// normal, metallic, occlusion, height and smoothness information; it just does not
    /// depend on the donor asset's UV quality.
    /// </summary>
    internal static class LockedWeaponMaterialForge
    {
        internal const string Root = "Assets/Content/Weapons/FamilyMaterials/";
        internal const string TextureRoot = Root + "Textures/";
        internal const string MaterialRoot = Root + "Materials/";
        internal const string ShaderName = "Tarsiege/WeaponFamily";
        internal const string TeamMaterialName = "M_WF_TeamPaint";

        const int TextureSize = 512;

        enum Surface
        {
            TeamPaint,
            Ceramic,
            PanelNavy,
            FieldOlive,
            Graphite,
            Metal,
            HeatMetal,
            Copper,
            DiscOrange,
            AccentOchre,
            GlowCyan,
            GlowTarget,
            GlowRepair,
        }

        enum TextureFamily { Ceramic, Graphite, Metal, HeatMetal, Disc, Glow }

        static readonly Dictionary<Surface, Material> Materials = new();

        [MenuItem("Tarsiege/Weapons/Forge Cohesive Weapon Materials")]
        public static void RunFromMenu() => Run();

        internal static void Run()
        {
            BuildLibrary();
            LockedGunForge.Run();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[WeaponFamily] Forged cohesive PBR materials across nine weapons.");
        }

        internal static void Apply(string weaponId, GameObject model)
        {
            EnsureLibrary();
            int slots = 0;
            foreach (Renderer renderer in model.GetComponentsInChildren<Renderer>(true))
            {
                Material[] assigned = renderer.sharedMaterials;
                for (int i = 0; i < assigned.Length; i++)
                {
                    Surface surface = Classify(weaponId, renderer.name,
                        assigned[i] != null ? assigned[i].name : string.Empty, i);
                    assigned[i] = Materials[surface];
                    slots++;
                }
                renderer.sharedMaterials = assigned;
                renderer.receiveShadows = true;
            }
            ApplyUtilityFrontAccent(weaponId, model.transform);
            Debug.Log($"[WeaponFamily] {weaponId}: assigned {slots} material slots");
        }

        /// <summary>
        /// Repair and Targeting share retro-proj geometry. Preserve the same body palette,
        /// then make the forward assembly the semantic read: repair red, targeting green.
        /// Renderer centers are measured in donor-model space so this remains stable if the
        /// complete held weapon is moved, scaled or posed by the presentation forge.
        /// </summary>
        static void ApplyUtilityFrontAccent(string weaponId, Transform model)
        {
            Surface accent;
            if (weaponId == "gun_repair") accent = Surface.GlowRepair;
            else if (weaponId == "gun_targeting") accent = Surface.GlowTarget;
            else return;

            Renderer[] renderers = model.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0) return;

            float minZ = float.PositiveInfinity;
            float maxZ = float.NegativeInfinity;
            foreach (Renderer renderer in renderers)
                for (int corner = 0; corner < 8; corner++)
                {
                    Bounds bounds = renderer.bounds;
                    Vector3 world = new Vector3(
                        (corner & 1) == 0 ? bounds.min.x : bounds.max.x,
                        (corner & 2) == 0 ? bounds.min.y : bounds.max.y,
                        (corner & 4) == 0 ? bounds.min.z : bounds.max.z);
                    float z = model.InverseTransformPoint(world).z;
                    minZ = Mathf.Min(minZ, z);
                    maxZ = Mathf.Max(maxZ, z);
                }

            float frontStart = Mathf.Lerp(minZ, maxZ, .56f);
            foreach (Renderer renderer in renderers)
            {
                float centerZ = model.InverseTransformPoint(renderer.bounds.center).z;
                if (centerZ < frontStart) continue;
                Material[] assigned = renderer.sharedMaterials;
                for (int slot = 0; slot < assigned.Length; slot++)
                    assigned[slot] = Materials[accent];
                renderer.sharedMaterials = assigned;
            }
        }

        static void EnsureLibrary()
        {
            if (Materials.Count > 0 && Materials[Surface.Ceramic] != null) return;
            Materials.Clear();
            foreach (Surface surface in Enum.GetValues(typeof(Surface)))
            {
                Material material = AssetDatabase.LoadAssetAtPath<Material>(
                    MaterialRoot + MaterialName(surface) + ".mat");
                if (material == null)
                {
                    BuildLibrary();
                    return;
                }
                Materials[surface] = material;
            }
        }

        static void BuildLibrary()
        {
            Forge.EnsureFolder(TextureRoot.TrimEnd('/'));
            Forge.EnsureFolder(MaterialRoot.TrimEnd('/'));

            foreach (TextureFamily family in Enum.GetValues(typeof(TextureFamily)))
                GenerateTextureSet(family);

            Materials.Clear();
            AddMaterial(Surface.TeamPaint, TextureFamily.Ceramic,
                TeamUtil.BodyPaintColor(Team.Alpha), 7.5f, .72f);
            AddMaterial(Surface.Ceramic, TextureFamily.Ceramic,
                new Color(.84f, .78f, .67f), 6.5f, .78f);
            AddMaterial(Surface.PanelNavy, TextureFamily.Ceramic,
                new Color(.105f, .18f, .26f), 7f, .76f);
            AddMaterial(Surface.FieldOlive, TextureFamily.Ceramic,
                new Color(.34f, .33f, .235f), 6f, .82f);
            AddMaterial(Surface.Graphite, TextureFamily.Graphite,
                new Color(.065f, .074f, .085f), 9f, .66f);
            AddMaterial(Surface.Metal, TextureFamily.Metal,
                new Color(.54f, .575f, .62f), 7.5f, .86f);
            AddMaterial(Surface.HeatMetal, TextureFamily.HeatMetal,
                new Color(.29f, .19f, .12f), 7f, .88f);
            AddMaterial(Surface.Copper, TextureFamily.Metal,
                new Color(.57f, .275f, .095f), 7.5f, .84f);
            AddMaterial(Surface.DiscOrange, TextureFamily.Disc,
                new Color(.90f, .285f, .035f), 5.5f, .92f);
            AddMaterial(Surface.AccentOchre, TextureFamily.Ceramic,
                new Color(.74f, .425f, .065f), 6.5f, .82f);
            AddMaterial(Surface.GlowCyan, TextureFamily.Glow,
                new Color(.025f, .055f, .060f), 5f, .18f,
                new Color(.04f, .78f, 1f), 4.2f);
            // Targeting = GREEN, Repair = RED. These were the other way round, which is
            // the reported "target laser ... have the circle on the side of the gun
            // radiate green" and "repair gun ... the circle should be red". The two
            // weapons share one source model and one first-person placement, so this
            // emissive IS the thing that tells them apart in the hand — and it now
            // matches each weapon's beam colour in AssetForge rather than contradicting it.
            // Blue kept low on purpose: GlowCyan already occupies the blue-green corner
            // of this palette (plasma, laser), so a minty target ring would collide with
            // it at a glance. .28 blue read as cyan and the family test caught it.
            AddMaterial(Surface.GlowTarget, TextureFamily.Glow,
                new Color(.015f, .058f, .022f), 5f, .18f,
                new Color(.08f, 1f, .15f), 4.0f);
            AddMaterial(Surface.GlowRepair, TextureFamily.Glow,
                new Color(.062f, .022f, .018f), 5f, .18f,
                new Color(1f, .085f, .055f), 3.8f);

            AssetDatabase.SaveAssets();
        }

        static void AddMaterial(Surface surface, TextureFamily family, Color color,
                                float tiling, float normalScale,
                                Color emission = default, float emissionStrength = 0f)
        {
            Shader shader = Shader.Find(ShaderName);
            if (shader == null)
                throw new InvalidOperationException("Weapon family shader missing: " + ShaderName);

            string familyName = family.ToString();
            var material = new Material(shader)
            {
                name = MaterialName(surface),
                enableInstancing = true,
            };
            material.SetColor("_BaseColor", color);
            material.SetTexture("_BaseMap", LoadTexture(familyName, "BaseColor"));
            material.SetTexture("_NormalMap", LoadTexture(familyName, "Normal"));
            material.SetTexture("_MaskMap", LoadTexture(familyName, "Mask"));
            material.SetFloat("_Tiling", tiling);
            material.SetFloat("_ProjectionMode", 0f);
            material.SetFloat("_BlendSharpness", 6f);
            material.SetFloat("_NormalScale", normalScale);
            material.SetFloat("_Metallic", 1f);
            material.SetFloat("_Smoothness", 1f);
            material.SetFloat("_OcclusionStrength", 1f);
            material.SetColor("_BandColor", BandColor(surface));
            material.SetFloat("_BandScale", .8f);
            material.SetFloat("_BandWidth", .11f);
            material.SetFloat("_BandStrength", BandStrength(surface));
            if (emissionStrength > 0f)
            {
                material.SetTexture("_EmissionMap", LoadTexture("Glow", "Emission"));
                material.SetColor("_EmissionColor", emission);
                material.SetFloat("_EmissionStrength", emissionStrength);
                material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            }
            Material saved = Forge.CreateAsset(material,
                MaterialRoot + material.name + ".mat");
            Materials[surface] = saved;
        }

        static string MaterialName(Surface surface) => "M_WF_" + surface;

        static Color BandColor(Surface surface)
        {
            switch (surface)
            {
                case Surface.PanelNavy:
                case Surface.FieldOlive:
                case Surface.Graphite:
                    return new Color(.42f, .46f, .50f);
                case Surface.HeatMetal:
                    return new Color(.63f, .28f, .075f);
                case Surface.Copper:
                case Surface.DiscOrange:
                    return new Color(.07f, .075f, .085f);
                case Surface.GlowCyan:
                case Surface.GlowTarget:
                case Surface.GlowRepair:
                    return Color.black;
                default:
                    return new Color(.065f, .105f, .15f);
            }
        }

        static float BandStrength(Surface surface)
        {
            switch (surface)
            {
                case Surface.GlowCyan:
                case Surface.GlowTarget:
                case Surface.GlowRepair:
                    return 0f;
                default:
                    return .64f;
            }
        }



        static Texture2D LoadTexture(string family, string suffix) =>
            AssetDatabase.LoadAssetAtPath<Texture2D>(
                TextureRoot + "WF_" + family + "_" + suffix + ".png");

        static void GenerateTextureSet(TextureFamily family)
        {
            int count = TextureSize * TextureSize;
            float[] height = new float[count];
            Color32[] albedo = new Color32[count];
            Color32[] mask = new Color32[count];
            Color32[] emission = family == TextureFamily.Glow ? new Color32[count] : null;
            int seed = 117 + (int)family * 977;

            for (int y = 0; y < TextureSize; y++)
            for (int x = 0; x < TextureSize; x++)
            {
                int index = y * TextureSize + x;
                float u = (x + .5f) / TextureSize;
                float v = (y + .5f) / TextureSize;
                float broad = Fbm(u, v, seed);
                float fine = Fbm(u, v, seed + 41, 12);
                float grain = Fbm(u, v, seed + 83, 30);
                float scratch = ScratchField(u, v, seed) * SmoothThreshold(.35f, .72f, broad);
                float chip = SmoothThreshold(.74f, .90f, broad * .72f + fine * .28f);
                float dirt = SmoothThreshold(.58f, .90f, Fbm(u, v, seed + 211, 6));
                DamageField(u, v, seed, out float gouge, out float impact, out float rubbed);
                scratch = Mathf.Max(scratch, gouge);
                chip = Mathf.Max(chip, impact);
                dirt = Mathf.Max(dirt, rubbed * .62f);

                float value;
                float metallic;
                float occlusion;
                float smoothness;
                switch (family)
                {
                    case TextureFamily.Ceramic:
                        value = Mathf.Lerp(.96f, .70f, dirt * .38f + scratch * .62f);
                        value = Mathf.Lerp(value, .25f, chip * .92f);
                        height[index] = .50f + (grain - .5f) * .055f - scratch * .34f - chip * .18f;
                        metallic = Mathf.Lerp(.035f, .82f, chip);
                        occlusion = 1f - dirt * .15f - scratch * .12f - chip * .10f;
                        smoothness = Mathf.Lerp(.46f + (fine - .5f) * .12f,
                            .62f, chip) - scratch * .20f;
                        break;
                    case TextureFamily.Graphite:
                        value = .87f + (broad - .5f) * .10f + scratch * .18f - dirt * .10f;
                        height[index] = .50f + (grain - .5f) * .10f - scratch * .24f;
                        metallic = .015f;
                        occlusion = .94f - dirt * .11f - scratch * .06f;
                        smoothness = .22f + fine * .10f - scratch * .12f;
                        break;
                    case TextureFamily.Metal:
                        value = .72f + (fine - .5f) * .16f + scratch * .21f - dirt * .08f;
                        height[index] = .50f + (DirectionalGrain(u, v, seed) - .5f) * .12f - scratch * .27f;
                        metallic = .96f;
                        occlusion = .96f - dirt * .10f - scratch * .08f;
                        smoothness = .52f + fine * .16f - scratch * .31f;
                        break;
                    case TextureFamily.HeatMetal:
                        value = .61f + (broad - .5f) * .14f + scratch * .14f - dirt * .10f;
                        height[index] = .50f + (DirectionalGrain(u, v, seed) - .5f) * .09f - scratch * .23f;
                        metallic = .94f;
                        occlusion = .90f - dirt * .15f - scratch * .07f;
                        smoothness = .38f + fine * .13f - dirt * .12f - scratch * .21f;
                        break;
                    case TextureFamily.Disc:
                        value = .92f - dirt * .17f - scratch * .52f;
                        value = Mathf.Lerp(value, .24f, chip * .90f);
                        height[index] = .50f + (grain - .5f) * .07f - scratch * .36f - chip * .17f;
                        metallic = Mathf.Lerp(.025f, .75f, chip * .72f);
                        occlusion = .97f - dirt * .15f - scratch * .10f;
                        smoothness = .34f + fine * .09f - scratch * .18f;
                        break;
                    default: // Glow
                        float cells = GlowCells(u, v);
                        value = .30f + cells * .34f;
                        height[index] = .50f + (cells - .5f) * .06f;
                        metallic = .12f;
                        occlusion = .98f;
                        smoothness = .72f;
                        byte e = Byte(.60f + cells * .40f);
                        emission[index] = new Color32(e, e, e, 255);
                        break;
                }

                byte c = Byte(value);
                albedo[index] = new Color32(c, c, c, 255);
                mask[index] = new Color32(Byte(metallic), Byte(occlusion),
                    Byte(height[index]), Byte(smoothness));
            }

            Color32[] normal = NormalFromHeight(height, family == TextureFamily.Graphite ? 3.2f : 4.8f);
            string name = family.ToString();
            WriteTexture(name, "BaseColor", albedo, false);
            WriteTexture(name, "Normal", normal, true);
            WriteTexture(name, "Mask", mask, false, data: true);
            if (emission != null) WriteTexture(name, "Emission", emission, false);
        }

        static void WriteTexture(string family, string suffix, Color32[] pixels,
                                 bool normal, bool data = false)
        {
            var texture = new Texture2D(TextureSize, TextureSize, TextureFormat.RGBA32,
                false, normal || data) { name = "WF_" + family + "_" + suffix };
            texture.SetPixels32(pixels);
            texture.Apply(false, false);
            string path = TextureRoot + texture.name + ".png";
            Forge.WritePngAndImport(path, texture);
            UnityEngine.Object.DestroyImmediate(texture);

            if (!(AssetImporter.GetAtPath(path) is TextureImporter importer)) return;
            importer.textureType = normal ? TextureImporterType.NormalMap
                                          : TextureImporterType.Default;
            if (!normal) importer.sRGBTexture = !data;
            importer.wrapMode = TextureWrapMode.Repeat;
            importer.filterMode = FilterMode.Trilinear;
            importer.mipmapEnabled = true;
            importer.streamingMipmaps = true;
            importer.anisoLevel = 8;
            importer.maxTextureSize = TextureSize;
            importer.textureCompression = TextureImporterCompression.CompressedHQ;
            importer.compressionQuality = 100;
            importer.SaveAndReimport();
        }

        static Color32[] NormalFromHeight(float[] height, float strength)
        {
            var result = new Color32[height.Length];
            for (int y = 0; y < TextureSize; y++)
            for (int x = 0; x < TextureSize; x++)
            {
                float left = height[y * TextureSize + Wrap(x - 1)];
                float right = height[y * TextureSize + Wrap(x + 1)];
                float down = height[Wrap(y - 1) * TextureSize + x];
                float up = height[Wrap(y + 1) * TextureSize + x];
                Vector3 n = new Vector3((left - right) * strength,
                    (down - up) * strength, 1f).normalized;
                result[y * TextureSize + x] = new Color32(
                    Byte(n.x * .5f + .5f), Byte(n.y * .5f + .5f),
                    Byte(n.z * .5f + .5f), 255);
            }
            return result;
        }

        static int Wrap(int value) => (value + TextureSize) % TextureSize;
        static byte Byte(float value) => (byte)Mathf.RoundToInt(Mathf.Clamp01(value) * 255f);

        static float Fbm(float u, float v, int seed, int baseFrequency = 4)
        {
            float sum = 0f;
            float weight = .54f;
            float total = 0f;
            int frequency = baseFrequency;
            for (int octave = 0; octave < 4; octave++)
            {
                sum += PeriodicNoise(u, v, frequency, seed + octave * 131) * weight;
                total += weight;
                weight *= .52f;
                frequency *= 2;
            }
            return sum / total;
        }

        static float PeriodicNoise(float u, float v, int frequency, int seed)
        {
            float px = u * frequency;
            float py = v * frequency;
            int x0 = Mathf.FloorToInt(px);
            int y0 = Mathf.FloorToInt(py);
            float tx = Smooth(px - x0);
            float ty = Smooth(py - y0);
            int x1 = (x0 + 1) % frequency;
            int y1 = (y0 + 1) % frequency;
            x0 = ((x0 % frequency) + frequency) % frequency;
            y0 = ((y0 % frequency) + frequency) % frequency;
            float a = Hash01(x0, y0, seed);
            float b = Hash01(x1, y0, seed);
            float c = Hash01(x0, y1, seed);
            float d = Hash01(x1, y1, seed);
            return Mathf.Lerp(Mathf.Lerp(a, b, tx), Mathf.Lerp(c, d, tx), ty);
        }

        static float Smooth(float t) => t * t * (3f - 2f * t);

        static float Hash01(int x, int y, int seed)
        {
            unchecked
            {
                uint h = (uint)(x * 374761393 + y * 668265263 + seed * 69069);
                h = (h ^ (h >> 13)) * 1274126177u;
                h ^= h >> 16;
                return (h & 0x00ffffffu) / 16777215f;
            }
        }

        static float ScratchField(float u, float v, int seed)
        {
            float a = ThinLine(Repeat01(u * 19f + v * 1.7f + Hash01(2, 7, seed)), .018f);
            float b = ThinLine(Repeat01(v * 31f - u * .8f + Hash01(5, 3, seed)), .012f);
            float c = ThinLine(Repeat01(u * 43f + v * .35f + Hash01(8, 1, seed)), .009f);
            return Mathf.Clamp01(a * .62f + b * .25f + c * .18f);
        }

        // A small number of deliberate, seamless damage marks creates readable wear
        // at first-person scale. Broad procedural noise alone averages away once the
        // 512px maps are mipmapped on compact weapon parts.
        static void DamageField(float u, float v, int seed, out float scratch,
                                out float chip, out float rubbed)
        {
            scratch = 0f;
            rubbed = 0f;
            for (int i = 0; i < 13; i++)
            {
                float centerX = Hash01(i, 17, seed + 301);
                float centerY = Hash01(i, 29, seed + 307);
                float dx = WrappedDelta(u, centerX);
                float dy = WrappedDelta(v, centerY);
                float angle = Hash01(i, 43, seed + 311) * Mathf.PI * 2f;
                float cosine = Mathf.Cos(angle);
                float sine = Mathf.Sin(angle);
                float along = Mathf.Abs(dx * cosine + dy * sine);
                float across = Mathf.Abs(-dx * sine + dy * cosine);
                float length = Mathf.Lerp(.035f, .145f, Hash01(i, 59, seed + 313));
                float width = Mathf.Lerp(.0014f, .0038f, Hash01(i, 71, seed + 317));
                float line = (1f - SmoothThreshold(width, width * 2.8f, across)) *
                             (1f - SmoothThreshold(length * .72f, length, along));
                scratch = Mathf.Max(scratch, line);

                float halo = (1f - SmoothThreshold(width * 3f, width * 11f, across)) *
                             (1f - SmoothThreshold(length * .45f, length * 1.15f, along));
                rubbed = Mathf.Max(rubbed, halo * .52f);
            }

            chip = 0f;
            for (int i = 0; i < 19; i++)
            {
                float centerX = Hash01(i, 83, seed + 401);
                float centerY = Hash01(i, 97, seed + 409);
                float dx = WrappedDelta(u, centerX);
                float dy = WrappedDelta(v, centerY);
                float aspect = Mathf.Lerp(.55f, 1.65f, Hash01(i, 101, seed + 419));
                float radius = Mathf.Lerp(.0045f, .016f, Hash01(i, 107, seed + 421));
                float distance = Mathf.Sqrt(dx * dx * aspect + dy * dy / aspect);
                float irregularity = Mathf.Lerp(.72f, 1.12f,
                    PeriodicNoise(u, v, 64, seed + i * 23));
                float mark = 1f - SmoothThreshold(radius * .62f * irregularity,
                    radius * irregularity, distance);
                chip = Mathf.Max(chip, mark);
            }
        }

        static float WrappedDelta(float value, float center) =>
            Repeat01(value - center + .5f) - .5f;

        static float Repeat01(float value) => value - Mathf.Floor(value);
        static float ThinLine(float value, float width) =>
            1f - SmoothThreshold(width, width * 3.2f, Mathf.Abs(value - .5f));

        static float SmoothThreshold(float edge0, float edge1, float value)
        {
            float t = Mathf.Clamp01((value - edge0) /
                Mathf.Max(.000001f, edge1 - edge0));
            return Smooth(t);
        }

        static float DirectionalGrain(float u, float v, int seed)
        {
            float lines = .5f + .5f * Mathf.Sin((u * 170f + v * 3.5f + seed) * Mathf.PI * 2f);
            return Mathf.Lerp(lines, Fbm(u, v, seed + 99, 18), .42f);
        }

        static float GlowCells(float u, float v)
        {
            float bands = .5f + .5f * Mathf.Sin((u * 7f + v * 2f) * Mathf.PI * 2f);
            float ribs = .5f + .5f * Mathf.Sin(v * 28f * Mathf.PI * 2f);
            return Mathf.Clamp01(.28f + bands * .44f + ribs * .18f);
        }

        /// <summary>
        /// Moving mechanisms receive an intentional value/hue break from the static
        /// shell. This is applied after the general material classification so motion
        /// remains readable in both first- and third-person lighting.
        /// </summary>
        internal static void ApplyMotionContrast(string weaponId, Transform primary,
                                                 Transform secondary)
        {
            EnsureLibrary();
            switch (weaponId)
            {
                case "gun_spinfusor":
                    Paint(secondary, Surface.Copper, Surface.AccentOchre, Surface.Metal);
                    break;
                case "gun_grenade":
                    Paint(primary, Surface.AccentOchre, Surface.Copper);
                    Paint(secondary, Surface.HeatMetal, Surface.Metal);
                    break;
                case "gun_blaster":
                    Paint(secondary, Surface.Copper);
                    break;
                case "gun_plasma":
                    Paint(primary, Surface.GlowCyan);
                    Paint(secondary, Surface.Copper);
                    break;
                case "gun_chaingun":
                    Paint(primary, Surface.Copper);
                    Paint(secondary, Surface.AccentOchre);
                    break;
                case "gun_targeting":
                    Paint(primary, Surface.GlowTarget);
                    Paint(secondary, Surface.GlowTarget);
                    break;
                case "gun_mortar":
                    Paint(primary, Surface.FieldOlive, Surface.HeatMetal, Surface.Ceramic);
                    Paint(secondary, Surface.Copper, Surface.AccentOchre);
                    break;
                case "gun_laser":
                    Paint(primary, Surface.Copper, Surface.GlowCyan, Surface.Metal);
                    Paint(secondary, Surface.AccentOchre);
                    break;
                case "gun_repair":
                    Paint(primary, Surface.GlowRepair);
                    Paint(secondary, Surface.GlowRepair);
                    break;
            }
        }

        static void Paint(Transform root, params Surface[] palette)
        {
            if (root == null || palette == null || palette.Length == 0) return;
            foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
            {
                Material[] assigned = renderer.sharedMaterials;
                uint hash = StableHash(renderer.name);
                for (int slot = 0; slot < assigned.Length; slot++)
                    assigned[slot] = Materials[palette[(int)((hash + (uint)slot) %
                        (uint)palette.Length)]];
                renderer.sharedMaterials = assigned;
            }
        }

        static Surface Classify(string weaponId, string rendererName,
                                string sourceMaterial, int slot)
        {
            string w = weaponId.ToLowerInvariant();
            string r = rendererName.ToLowerInvariant();
            string m = sourceMaterial.ToLowerInvariant();
            string key = r + "|" + m;

            if (w.Contains("spinfusor")) return ClassifySpinfusor(r, m, slot);
            if (w.Contains("grenade")) return ClassifyGrenade(r);
            if (w.Contains("plasma")) return ClassifyPlasma(r, m);
            if (w.Contains("laser") && !w.Contains("target")) return ClassifyLaser(r, m);
            if (w.Contains("mortar")) return ClassifyMortar(r, m);
            if (w.Contains("chaingun")) return ClassifyChaingun(r, m);
            if (w.Contains("blaster")) return ClassifyPackGun(key, Surface.GlowCyan);
            if (w.Contains("target")) return ClassifyUtility(r, Surface.GlowTarget);
            if (w.Contains("repair")) return ClassifyUtility(r, Surface.GlowRepair);
            return StableSurface(key, false);
        }

        static Surface ClassifySpinfusor(string renderer, string material, int slot)
        {
            string key = renderer + "|" + material;
            if (renderer.Contains("player_guide") || key.Contains("guide cyan") ||
                key.Contains("экран") || key.Contains("screen") || key.Contains("стекло"))
                return Surface.GlowCyan;
            if (renderer.Contains("discprojectile"))
            {
                if (ContainsAny(material, "металл", "metal")) return Surface.Metal;
                if (ContainsAny(material, "черный", "black", "намот")) return Surface.Graphite;
                return slot % 5 == 3 ? Surface.AccentOchre : Surface.DiscOrange;
            }
            if (ContainsAny(material, "основной белый", "white"))
            {
                int panel = (int)(StableHash(renderer) % 100u);
                if (panel < 52) return Surface.TeamPaint;
                if (panel < 78) return Surface.Ceramic;
                if (panel < 90) return Surface.PanelNavy;
                return panel < 96 ? Surface.Copper : Surface.AccentOchre;
            }
            if (ContainsAny(material, "металл", "metal")) return Surface.Metal;
            if (ContainsAny(material, "черный", "black", "провода", "намот", "svg"))
                return Surface.Graphite;
            if (ContainsAny(renderer, "rail_trim", "gusset", "reactorcore", "hex"))
                return Surface.Metal;
            return StableSurface(key, false);
        }

        static Surface ClassifyGrenade(string renderer)
        {
            if (renderer.Contains("barrel")) return Surface.HeatMetal;
            if (renderer.Contains("chamber")) return Surface.Graphite;
            if (renderer.Contains("frontdetail")) return Surface.Metal;
            if (renderer.Contains("launcherbody")) return Surface.Ceramic;
            if (TryTrailingNumber(renderer, out int number))
            {
                if (number % 11 == 0) return Surface.AccentOchre;
                if (number % 7 == 0) return Surface.FieldOlive;
                if (number % 4 == 0) return Surface.Metal;
                if (number % 3 == 0) return Surface.PanelNavy;
            }
            return Surface.Ceramic;
        }

        static Surface ClassifyPlasma(string renderer, string material)
        {
            if (ContainsAny(material, "white")) return Surface.Ceramic;
            if (ContainsAny(material, "material.003", "material.001", "material.007"))
                return Surface.GlowCyan;
            if (ContainsAny(material, "material.002")) return Surface.Metal;
            if (ContainsAny(material, "material.005")) return Surface.Copper;
            if (ContainsAny(material, "material.006")) return Surface.AccentOchre;
            if (ContainsAny(material, "material.004")) return Surface.PanelNavy;
            if (ContainsAny(renderer, "nurbspath")) return Surface.GlowCyan;
            return StableSurface(renderer + "|" + material, true);
        }

        static Surface ClassifyLaser(string renderer, string material)
        {
            if (material.Contains("glass")) return Surface.GlowCyan;
            if (material.Contains("greycoat")) return Surface.Ceramic;
            if (material.Contains("paintlayer"))
                return (StableHash(renderer) & 1u) == 0u ? Surface.Copper
                                                        : Surface.AccentOchre;
            if (material.Contains("shadow")) return Surface.Metal;
            return StableSurface(renderer + "|" + material, true);
        }

        static Surface ClassifyMortar(string renderer, string material)
        {
            if (material.Contains("material_0"))
                return StableHash(renderer) % 3u == 0u ? Surface.Ceramic
                                                       : Surface.FieldOlive;
            if (material.Contains("material.005")) return Surface.Graphite;
            if (material.Contains("material.006")) return Surface.Metal;
            if (material.Contains("material.002")) return Surface.HeatMetal;
            return StableSurface(renderer + "|" + material, true);
        }

        static Surface ClassifyChaingun(string renderer, string material)
        {
            if (ContainsAny(renderer, "rotor", "bearing", "ring")) return Surface.HeatMetal;
            if (material.Contains("uv_1")) return Surface.Ceramic;
            if (material.Contains("uv_2")) return Surface.PanelNavy;
            return StableHash(renderer) % 4u == 0u ? Surface.Copper : Surface.Metal;
        }

        static Surface ClassifyPackGun(string key, Surface glow)
        {
            if (ContainsAny(key, "glass", "glow", "light", "0g", "0r")) return glow;
            return StableSurface(key, true);
        }

        static Surface ClassifyUtility(string renderer, Surface glow)
        {
            if (ContainsAny(renderer, "cylinder.004", "cylinder.005")) return glow;
            if (renderer.StartsWith("cylinder", StringComparison.Ordinal))
                return renderer.EndsWith(".001", StringComparison.Ordinal) ? Surface.HeatMetal
                                                                           : Surface.Metal;
            if (renderer.StartsWith("plane", StringComparison.Ordinal)) return Surface.Graphite;
            return StableSurface(renderer, true);
        }

        static Surface StableSurface(string key, bool allowAccent)
        {
            uint hash = StableHash(key);
            int bucket = (int)(hash % 100u);
            if (bucket < 36) return Surface.Ceramic;
            if (bucket < 55) return Surface.PanelNavy;
            if (bucket < 69) return Surface.Graphite;
            if (bucket < 83) return Surface.Metal;
            if (bucket < 92) return Surface.Copper;
            return allowAccent ? Surface.AccentOchre : Surface.Ceramic;
        }

        static uint StableHash(string value)
        {
            unchecked
            {
                uint hash = 2166136261u;
                foreach (char c in value)
                {
                    hash ^= c;
                    hash *= 16777619u;
                }
                return hash;
            }
        }

        static bool ContainsAny(string value, params string[] needles)
        {
            foreach (string needle in needles)
                if (value.Contains(needle)) return true;
            return false;
        }

        static bool TryTrailingNumber(string value, out int number)
        {
            int start = value.Length;
            while (start > 0 && char.IsDigit(value[start - 1])) start--;
            return int.TryParse(value.Substring(start), NumberStyles.Integer,
                CultureInfo.InvariantCulture, out number);
        }
    }
}
