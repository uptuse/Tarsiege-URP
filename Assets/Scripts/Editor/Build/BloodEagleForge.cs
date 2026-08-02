using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Self-contained forge for the Blood Eagle Spinfusor — a disc launcher modeled
    /// on the TRIBES 3: Rivals "Blood Eagle" spinfusor skin: gunmetal receiver,
    /// twin cantilevered forward rails, an exposed red/white-striped disc in an
    /// angled top cradle, violet holo-sight screen, white eagle medallion, red
    /// emissive trims, raked grip and forward-canted magazine.
    ///
    /// One file produces everything the weapon needs: part meshes (one per
    /// material), HDRP materials, a synthesized fire sound, the projectile prefab,
    /// the ProjectileWeaponDef, and 1P/3P viewmodel injection into the character
    /// prefabs. Idempotent; re-run after CharacterForge to restore the injected
    /// viewmodels. Headless: -executeMethod Tarsiege.EditorBuild.BloodEagleForge.Forge
    ///
    /// Weapon local space: +Z muzzle, +Y up; the -X flank faces the 1P camera.
    /// </summary>
    internal static class BloodEagleForge
    {
        // Meshes/materials live under Resources so the runtime bootstrap
        // (BESViewmodelWatcher) can rebuild the viewmodel after other forges
        // delete-and-recreate the character prefabs.
        const string MeshDir = "Assets/Resources/" + BEDiscCradle.ResourceDir;
        const string MatDir = "Assets/Resources/" + BEDiscCradle.ResourceDir;
        const string SharedMatDir = "Assets/Materials/";
        const string AudioDir = "Assets/Audio/Generated/";
        const string ArmsPrefabPath = "Assets/Resources/Prefabs/Character/TerraformerArms_1P.prefab";
        const string BodyPrefabPath = "Assets/Resources/Prefabs/Character/TerraformerBody_3P.prefab";

        const string ViewmodelId = "weapon_spinfusor_be";

        // Cradle disc mount (shared by viewmodel assembly + mesh authoring).
        static readonly Vector3 DiscPivotPos = new Vector3(0f, 0.155f, 0.06f);
        static readonly Vector3 DiscPivotEuler = new Vector3(-10f, 0f, 0f);
        static readonly Vector3 MuzzleVisualPos = new Vector3(0f, 0.265f, 0.74f);

        [MenuItem("Tarsiege/Forge Blood Eagle Spinfusor")]
        public static void ForgeMenu() => Run();

        /// <summary>Batchmode entry point (exits the editor when done).</summary>
        public static void Forge()
        {
            try
            {
                Run();
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
                Debug.Log("[BloodEagleForge] Completed cleanly.");
                if (Application.isBatchMode) EditorApplication.Exit(0);
            }
            catch (Exception e)
            {
                Debug.LogError("[BloodEagleForge] FAILED: " + e);
                if (Application.isBatchMode) EditorApplication.Exit(1);
            }
        }

        public static void Run()
        {
            CleanLegacyAssets();
            // Keep the legacy material/projectile generation below for the fired disc
            // and backwards-compatible assets; the held weapon now comes from the
            // canonical Blender-authored visual forge.
            BuildMaterials();
            BuildMeshes();
            SpinfusorVisualForge.Run();
            BuildAudio();
            BuildProjectilePrefab();
            BuildWeaponDef();
            InjectViewmodel(ArmsPrefabPath, "ViewmodelSocket", "VM_" + ViewmodelId,
                            new Vector3(0.26f, -0.28f, 0.42f), firstPerson: true);
            InjectViewmodel(BodyPrefabPath, "WeaponSocket_R", "W3P_" + ViewmodelId,
                            Vector3.zero, firstPerson: false);
            AssetDatabase.SaveAssets();
            Debug.Log("[BloodEagleForge] Blood Eagle Spinfusor forged.");
        }

        /// <summary>Removes assets from the pre-Resources layout of earlier runs.</summary>
        static void CleanLegacyAssets()
        {
            string[] meshes =
            {
                "bes_weapon_gun", "bes_weapon_red", "bes_weapon_steel", "bes_weapon_dark",
                "bes_weapon_white", "bes_weapon_glow", "bes_weapon_screen",
                "bes_cradledisc_steel", "bes_cradledisc_white", "bes_cradledisc_red",
                "bes_disc_projectile"
            };
            foreach (string m in meshes)
                AssetDatabase.DeleteAsset("Assets/Meshes/" + m + ".asset");
            string[] mats =
            {
                "M_BES_Gun", "M_BES_Red", "M_BES_Steel", "M_BES_Dark", "M_BES_White",
                "M_BES_Glow", "M_BES_Screen", "M_BES_ProjDisc"
            };
            foreach (string m in mats)
                AssetDatabase.DeleteAsset("Assets/Materials/" + m + ".mat");
        }

        // ================================================================ materials

        static void BuildMaterials()
        {
            Simple("M_BES_Gun", new Color(0.10f, 0.105f, 0.125f), 0.8f, 0.5f);
            Simple("M_BES_Red", new Color(0.45f, 0.05f, 0.045f), 0.3f, 0.5f);
            Simple("M_BES_Steel", new Color(0.52f, 0.53f, 0.57f), 0.92f, 0.7f);
            Simple("M_BES_Dark", new Color(0.055f, 0.055f, 0.06f), 0.25f, 0.45f);
            Simple("M_BES_White", new Color(0.85f, 0.85f, 0.83f), 0.1f, 0.5f);
            // Viewmodel sits ~0.5 m from camera: physical exposure weight so trims
            // read as lit strips, not bloom orbs (same lesson as interior trims).
            // Low smoothness keeps colored key/fill speculars from tinting the glow.
            Emissive("M_BES_Glow", new Color(1f, 0.10f, 0.06f), 2600f, 1.0f);
            Emissive("M_BES_Screen", new Color(0.45f, 0.25f, 1f), 900f, 1.0f);
            // Fired disc: house projectile style — exposure weight 0 clips to a hot
            // tracer orb at any daylight EV. Nits must track the house value in
            // MaterialForge (3000, cut from 30000 to stop a single bolt throwing a
            // screen-wide bloom streak); see the projectile block there for the why.
            Emissive("M_BES_ProjDisc", new Color(1f, 0.13f, 0.08f), 3000f, 0f);
        }

        static Shader Lit()
        {
            Shader s = UrpShaders.Find(UrpShaders.Lit);
            if (s == null) throw new InvalidOperationException("URP Lit shader not found — is URP active?");
            return s;
        }

        static void Simple(string name, Color color, float metallic, float smoothness)
        {
            var mat = new Material(Lit()) { name = name };
            mat.SetColor("_BaseColor", color);
            mat.SetFloat("_Metallic", metallic);
            mat.SetFloat("_Smoothness", smoothness);
            // HDRP geometric specular AA has no URP counterpart; dropped rather than set blind.
            mat.enableInstancing = true;
            ValidateHdrp(mat);
            EditorBuild.Forge.CreateAsset(mat, MatDir + name + ".mat");
        }

        static void Emissive(string name, Color color, float intensityNits, float exposureWeight)
        {
            var mat = new Material(Lit()) { name = name };
            mat.SetColor("_BaseColor", Color.black);
            mat.SetFloat("_Metallic", 0.1f);
            mat.SetFloat("_Smoothness", 0.25f);
            // exposureWeight is HDRP-only (it blended emission against the exposure stage URP
            // does not have); the nits themselves still need scaling into URP's HDR range.
            UrpMaterialCompat.SetEmissive(mat, color, intensityNits);
            mat.enableInstancing = true;
            ValidateHdrp(mat);
            EditorBuild.Forge.CreateAsset(mat, MatDir + name + ".mat");
        }

        static void SetFloatIfPresent(Material m, string prop, float v)
        {
            if (m.HasProperty(prop)) m.SetFloat(prop, v);
        }

        static void ValidateHdrp(Material mat)
        {
            try { UrpMaterialCompat.Validate(mat); }
            catch (Exception e) { Debug.LogWarning("[BloodEagleForge] Validate " + mat.name + ": " + e.Message); }
        }

        // =================================================================== meshes

        static void BuildMeshes()
        {
            SaveMesh("bes_weapon_gun", GunmetalParts());
            SaveMesh("bes_weapon_red", RedParts());
            SaveMesh("bes_weapon_steel", SteelParts());
            SaveMesh("bes_weapon_dark", DarkParts());
            SaveMesh("bes_weapon_white", WhiteParts());
            SaveMesh("bes_weapon_glow", GlowParts());
            SaveMesh("bes_weapon_screen", ScreenParts());
            SaveMesh("bes_cradledisc_steel", CradleDiscBody());
            SaveMesh("bes_cradledisc_white", CradleDiscStripes(white: true));
            SaveMesh("bes_cradledisc_red", CradleDiscStripes(white: false));
            SaveMesh("bes_disc_projectile", DiscProjectile());
        }

        static void SaveMesh(string name, MeshBuilder b)
        {
            EditorBuild.Forge.CreateAsset(b.Build(name), MeshDir + name + ".asset");
        }

        /// <summary>Cylinder/lathe frame with the local Y axis along world +Z.</summary>
        static Matrix4x4 AlongZ(Vector3 pos) =>
            Matrix4x4.TRS(pos, Quaternion.Euler(90f, 0f, 0f), Vector3.one);

        /// <summary>Cylinder/lathe frame with the local Y axis along world +X.</summary>
        static Matrix4x4 AlongX(Vector3 pos) =>
            Matrix4x4.TRS(pos, Quaternion.Euler(0f, 0f, -90f), Vector3.one);

        /// <summary>
        /// Flat convex polygon fan on a plane of constant X, facing -X (the visible
        /// 1P flank). Points are (z, y) offsets from center; the reversed fan order
        /// yields a -X normal for points authored clockwise-on-screen (standard
        /// z-right/y-up sketch order). Triangles are emitted as degenerate quads.
        /// </summary>
        static void FlankPoly(MeshBuilder b, Vector3 center, Vector2[] zy)
        {
            Vector3 P(Vector2 p) => center + new Vector3(0f, p.y, p.x);
            for (int i = zy.Length - 2; i >= 1; i--)
                b.Quad(P(zy[0]), P(zy[i + 1]), P(zy[i]), P(zy[0]));
        }

        // ------------------------------------------------------------- gunmetal core

        static MeshBuilder GunmetalParts()
        {
            var b = new MeshBuilder();

            // Receiver core + tapered nose + tapered tail.
            b.Box(new Vector3(0f, 0f, -0.10f), new Vector3(0.11f, 0.21f, 0.34f));
            b.TrapezoidPrism(Matrix4x4.TRS(new Vector3(0f, -0.005f, 0.07f), Quaternion.Euler(90f, 0f, 0f), Vector3.one),
                             new Vector2(0.11f, 0.20f), new Vector2(0.085f, 0.13f), 0.13f);
            b.TrapezoidPrism(Matrix4x4.TRS(new Vector3(0f, 0f, -0.27f), Quaternion.Euler(-90f, 0f, 0f), Vector3.one),
                             new Vector2(0.11f, 0.21f), new Vector2(0.08f, 0.15f), 0.09f);

            // Sight housing (rear top) with a sloped hood.
            b.Box(new Vector3(0f, 0.15f, -0.21f), new Vector3(0.095f, 0.075f, 0.24f));
            b.TrapezoidPrism(Matrix4x4.TRS(new Vector3(0f, 0.1875f, -0.21f), Quaternion.identity, Vector3.one),
                             new Vector2(0.095f, 0.24f), new Vector2(0.07f, 0.19f), 0.062f);

            // Rear tower carrying the cantilevered rails.
            b.Box(new Vector3(0f, 0.225f, -0.135f), new Vector3(0.055f, 0.135f, 0.11f));
            b.TrapezoidPrism(Matrix4x4.TRS(new Vector3(0f, 0.29f, -0.135f), Quaternion.identity, Vector3.one),
                             new Vector2(0.055f, 0.11f), new Vector2(0.04f, 0.08f), 0.03f);

            // Cradle base saddle under the disc.
            b.Box(new Vector3(0f, 0.125f, 0.05f), new Vector3(0.075f, 0.03f, 0.16f));

            // Torch mount block, left-front.
            b.Box(new Vector3(-0.03f, 0.01f, 0.15f), new Vector3(0.085f, 0.09f, 0.08f));

            // Trigger guard: thin loft loop under the receiver.
            Vector3[] guard = MeshBuilder.Bezier(new Vector3(0f, -0.10f, 0.00f),
                                                new Vector3(0f, -0.205f, -0.02f),
                                                new Vector3(0f, -0.205f, -0.15f),
                                                new Vector3(0f, -0.10f, -0.17f), 9);
            b.Loft(guard, MeshBuilder.SuperEllipsePoints(8, 0.014f, 0.008f, 6f));

            // Flank bolts (left side is the 1P-visible flank).
            for (int i = 0; i < 4; i++)
            {
                float z = -0.24f + 0.10f * i;
                b.Cylinder(AlongX(new Vector3(-0.0565f, 0.075f, z)), 0.009f, 0.008f, 10, true);
            }

            // Top greeble strip on the receiver ahead of the sight.
            b.Box(new Vector3(0f, 0.117f, -0.02f), new Vector3(0.05f, 0.025f, 0.10f));
            return b;
        }

        // ----------------------------------------------------------------- crimson

        static MeshBuilder RedParts()
        {
            var b = new MeshBuilder();

            // Mid rail slab: crisp box core + raised segment panels + tapered tip
            // (the reference's slab reads as hard paneling, not a smooth loft).
            b.Box(new Vector3(0f, 0.20f, 0.28f), new Vector3(0.058f, 0.048f, 0.64f));
            for (int i = 0; i < 4; i++)
                b.Box(new Vector3(0f, 0.227f, 0.045f + i * 0.14f), new Vector3(0.050f, 0.012f, 0.095f));
            b.TrapezoidPrism(Matrix4x4.TRS(new Vector3(0f, 0.20f, 0.60f), Quaternion.Euler(90f, 0f, 0f), Vector3.one),
                             new Vector2(0.058f, 0.048f), new Vector2(0.032f, 0.026f), 0.065f);

            // Red sleeves over the top steel barrel.
            b.Cylinder(AlongZ(new Vector3(0f, 0.265f, 0.50f)), 0.0305f, 0.17f, 14, true);
            b.Cylinder(AlongZ(new Vector3(0f, 0.265f, 0.67f)), 0.0285f, 0.055f, 14, true);

            // Receiver flank plates + chevron accents (visible -X side mirrored +X).
            foreach (float x in new[] { -0.058f, 0.058f })
            {
                b.Box(new Vector3(x, 0.03f, -0.13f), new Vector3(0.012f, 0.13f, 0.22f));
                b.Box(Matrix4x4.TRS(new Vector3(x, 0.055f, 0.035f), Quaternion.Euler(30f, 0f, 0f), Vector3.one),
                      new Vector3(0.012f, 0.075f, 0.028f));
                b.Box(Matrix4x4.TRS(new Vector3(x, 0.02f, 0.075f), Quaternion.Euler(30f, 0f, 0f), Vector3.one),
                      new Vector3(0.012f, 0.075f, 0.028f));
            }
            // Sight-flank BE insignia bars (moved aft to clear the optic window).
            b.Box(Matrix4x4.TRS(new Vector3(-0.049f, 0.16f, -0.20f), Quaternion.Euler(40f, 0f, 0f), Vector3.one),
                  new Vector3(0.006f, 0.055f, 0.018f));
            b.Box(new Vector3(-0.049f, 0.135f, -0.245f), new Vector3(0.006f, 0.02f, 0.06f));

            // Forward-canted magazine behind the grip.
            var magFrame = Matrix4x4.TRS(new Vector3(0f, -0.16f, -0.30f), Quaternion.Euler(-24f, 0f, 0f), Vector3.one);
            b.Box(magFrame, new Vector3(0.068f, 0.19f, 0.095f));
            b.Box(new Vector3(0f, -0.095f, -0.285f), new Vector3(0.078f, 0.05f, 0.125f)); // feed block

            // Rear stock: tapering wedge + raked lower blade.
            b.TrapezoidPrism(Matrix4x4.TRS(new Vector3(0f, -0.01f, -0.36f), Quaternion.Euler(-90f, 0f, 0f), Vector3.one),
                             new Vector2(0.09f, 0.17f), new Vector2(0.07f, 0.11f), 0.085f);
            b.Box(Matrix4x4.TRS(new Vector3(0f, -0.115f, -0.345f), Quaternion.Euler(35f, 0f, 0f), Vector3.one),
                  new Vector3(0.05f, 0.15f, 0.04f));

            // Lower blade fin beneath the rails (tapering forward), plus strut.
            b.TrapezoidPrism(Matrix4x4.TRS(new Vector3(0f, 0.115f, 0.30f), Quaternion.Euler(90f, 0f, 0f), Vector3.one),
                             new Vector2(0.014f, 0.10f), new Vector2(0.014f, 0.042f), 0.30f);
            b.Box(new Vector3(0f, 0.155f, 0.325f), new Vector3(0.010f, 0.05f, 0.022f));

            // Grip front panel.
            b.Box(Matrix4x4.TRS(new Vector3(0f, -0.185f, -0.115f), Quaternion.Euler(-14f, 0f, 0f), Vector3.one),
                  new Vector3(0.028f, 0.15f, 0.014f));
            return b;
        }

        // ------------------------------------------------------------------- steel

        static MeshBuilder SteelParts()
        {
            var b = new MeshBuilder();

            // Top barrel: long thin lathe along +Z with a tapered tip, z -0.18 -> 0.72.
            b.Lathe(AlongZ(new Vector3(0f, 0.265f, -0.18f)), new[]
            {
                new Vector2(0f, 0f),
                new Vector2(0.024f, 0f),
                new Vector2(0.024f, 0.68f),
                new Vector2(0.0295f, 0.70f),
                new Vector2(0.0295f, 0.76f),
                new Vector2(0.019f, 0.84f),
                new Vector2(0.011f, 0.90f),
                new Vector2(0f, 0.90f),
            }, 16);

            // Chrome guard band arcing left-right over the cradle disc; peak sits
            // clear of the rail slab underside so the band never clips it.
            Vector3[] arc = MeshBuilder.Bezier(new Vector3(-0.088f, 0.145f, 0.10f),
                                               new Vector3(-0.058f, 0.30f, 0.10f),
                                               new Vector3(0.058f, 0.30f, 0.10f),
                                               new Vector3(0.088f, 0.145f, 0.10f), 11);
            b.Loft(arc, MeshBuilder.SuperEllipsePoints(8, 0.007f, 0.026f, 6f));

            // Cradle trunnion ring under the disc.
            b.Torus(Matrix4x4.TRS(new Vector3(0f, 0.135f, 0.06f), Quaternion.Euler(DiscPivotEuler), Vector3.one),
                    0.075f, 0.012f, 24, 8);

            // Torch: body cylinder + collar + lens cap, left-front, pointing +Z.
            b.Cylinder(AlongZ(new Vector3(-0.045f, 0.01f, 0.215f)), 0.036f, 0.10f, 16, true);
            b.Torus(AlongZ(new Vector3(-0.045f, 0.01f, 0.245f)), 0.036f, 0.007f, 16, 8);
            b.Cylinder(AlongZ(new Vector3(-0.045f, 0.01f, 0.268f)), 0.028f, 0.012f, 16, true);

            // Side knob on the sight (image: circular dial on the flank).
            b.Cylinder(AlongX(new Vector3(-0.052f, 0.155f, -0.255f)), 0.022f, 0.012f, 14, true);
            return b;
        }

        // ------------------------------------------------------------ black polymer

        static MeshBuilder DarkParts()
        {
            var b = new MeshBuilder();

            // Raked pistol grip: curved loft, rounded-rect section.
            Vector3[] gripSpine = MeshBuilder.Bezier(new Vector3(0f, -0.09f, -0.12f),
                                                     new Vector3(0f, -0.17f, -0.145f),
                                                     new Vector3(0f, -0.24f, -0.175f),
                                                     new Vector3(0f, -0.315f, -0.19f), 8);
            b.Loft(gripSpine, MeshBuilder.SuperEllipsePoints(10, 0.026f, 0.040f, 4f));
            b.Box(Matrix4x4.TRS(new Vector3(0f, -0.315f, -0.19f), Quaternion.Euler(-16f, 0f, 0f), Vector3.one),
                  new Vector3(0.058f, 0.025f, 0.09f)); // base flare

            // Magazine base (follows the mag cant).
            b.Box(Matrix4x4.TRS(new Vector3(0f, -0.2525f, -0.34f), Quaternion.Euler(-24f, 0f, 0f), Vector3.one),
                  new Vector3(0.074f, 0.045f, 0.105f));

            // Stock butt pad.
            b.Box(new Vector3(0f, -0.01f, -0.415f), new Vector3(0.075f, 0.135f, 0.028f));

            // Medallion backing puck on the visible flank.
            b.Cylinder(AlongX(new Vector3(-0.062f, 0.03f, -0.05f)), 0.048f, 0.012f, 22, true);

            // Sight screen bezel.
            b.Box(Matrix4x4.TRS(new Vector3(0f, 0.185f, -0.338f), Quaternion.Euler(-15f, 0f, 0f), Vector3.one),
                  new Vector3(0.075f, 0.075f, 0.012f));

            // Trigger blade root (glow tip added in GlowParts).
            b.Box(Matrix4x4.TRS(new Vector3(0f, -0.125f, -0.065f), Quaternion.Euler(12f, 0f, 0f), Vector3.one),
                  new Vector3(0.014f, 0.035f, 0.012f));
            return b;
        }

        // ---------------------------------------------------------- white medallion

        static MeshBuilder WhiteParts()
        {
            var b = new MeshBuilder();
            var c = new Vector3(-0.0695f, 0.03f, -0.05f); // just proud of the backing puck

            // Medallion ring.
            b.Torus(AlongX(new Vector3(-0.0665f, 0.03f, -0.05f)), 0.043f, 0.006f, 22, 8);

            // Stylized eagle head, beak forward (+Z), on the -X plane.
            // Skull + brow.
            FlankPoly(b, c, new Vector2[]
            {
                new Vector2(-0.018f, 0.016f), new Vector2(-0.010f, 0.029f),
                new Vector2(0.010f, 0.027f), new Vector2(0.023f, 0.013f),
                new Vector2(0.025f, 0.001f), new Vector2(-0.006f, 0.004f),
            });
            // Upper beak wedge.
            FlankPoly(b, c, new Vector2[]
            {
                new Vector2(0.023f, 0.011f), new Vector2(0.039f, -0.004f),
                new Vector2(0.028f, -0.004f), new Vector2(0.021f, -0.001f),
            });
            // Hooked beak tip.
            FlankPoly(b, c, new Vector2[]
            {
                new Vector2(0.037f, -0.003f), new Vector2(0.033f, -0.015f),
                new Vector2(0.027f, -0.005f),
            });
            // Neck feathers: jagged zigzag falling left-down.
            FlankPoly(b, c, new Vector2[]
            {
                new Vector2(-0.020f, 0.012f), new Vector2(-0.002f, 0.005f),
                new Vector2(-0.023f, -0.007f),
            });
            FlankPoly(b, c, new Vector2[]
            {
                new Vector2(-0.006f, 0.004f), new Vector2(0.012f, -0.003f),
                new Vector2(-0.011f, -0.017f),
            });
            FlankPoly(b, c, new Vector2[]
            {
                new Vector2(-0.015f, -0.012f), new Vector2(0.003f, -0.020f),
                new Vector2(-0.007f, -0.030f),
            });
            return b;
        }

        // ------------------------------------------------------------- red emissive

        static MeshBuilder GlowParts()
        {
            var b = new MeshBuilder();

            // Rail top strip + flank strips.
            b.Box(new Vector3(0f, 0.2355f, 0.26f), new Vector3(0.012f, 0.006f, 0.58f));
            b.Box(new Vector3(-0.0305f, 0.196f, 0.28f), new Vector3(0.004f, 0.014f, 0.60f));
            b.Box(new Vector3(0.0305f, 0.196f, 0.28f), new Vector3(0.004f, 0.014f, 0.60f));

            // Barrel tip ring.
            b.Torus(AlongZ(new Vector3(0f, 0.265f, 0.695f)), 0.0275f, 0.005f, 16, 8);

            // Magazine slot lights (follow the mag cant, visible flank).
            var magRot = Quaternion.Euler(-24f, 0f, 0f);
            for (int i = 0; i < 3; i++)
            {
                Vector3 local = new Vector3(-0.0355f, -0.045f * i + 0.045f, 0f);
                Vector3 pos = new Vector3(0f, -0.16f, -0.30f) + magRot * local;
                b.Box(Matrix4x4.TRS(pos, magRot, Vector3.one), new Vector3(0.004f, 0.026f, 0.05f));
            }

            // Trigger tip.
            b.Box(Matrix4x4.TRS(new Vector3(0f, -0.152f, -0.058f), Quaternion.Euler(18f, 0f, 0f), Vector3.one),
                  new Vector3(0.013f, 0.032f, 0.011f));

            // Lower fin edge light.
            b.Box(new Vector3(0f, 0.092f, 0.42f), new Vector3(0.009f, 0.007f, 0.22f));

            // Stock edge light + receiver studs.
            b.Box(new Vector3(0f, 0.052f, -0.385f), new Vector3(0.055f, 0.006f, 0.05f));
            b.Box(new Vector3(-0.0565f, -0.035f, -0.02f), new Vector3(0.004f, 0.012f, 0.05f));

            // Torch lens ring.
            b.Torus(AlongZ(new Vector3(-0.045f, 0.01f, 0.272f)), 0.030f, 0.004f, 16, 8);
            return b;
        }

        // ----------------------------------------------------------- violet screen

        static MeshBuilder ScreenParts()
        {
            var b = new MeshBuilder();
            // Rear holo eyepiece.
            b.Box(Matrix4x4.TRS(new Vector3(0f, 0.185f, -0.3445f), Quaternion.Euler(-15f, 0f, 0f), Vector3.one),
                  new Vector3(0.058f, 0.058f, 0.004f));
            // Flank optic window at the sight's front (the reference's violet pane).
            b.Box(new Vector3(-0.049f, 0.16f, -0.115f), new Vector3(0.004f, 0.046f, 0.055f));
            return b;
        }

        // ------------------------------------------------------------- cradle disc

        static MeshBuilder CradleDiscBody()
        {
            var b = new MeshBuilder();
            // Lens-profiled disc around local Y (the spin axis), radius 0.105.
            b.Lathe(Matrix4x4.identity, new[]
            {
                new Vector2(0f, -0.017f),
                new Vector2(0.062f, -0.017f),
                new Vector2(0.097f, -0.009f),
                new Vector2(0.105f, 0f),
                new Vector2(0.097f, 0.009f),
                new Vector2(0.062f, 0.017f),
                new Vector2(0f, 0.017f),
            }, 28);
            // Chrome hub dome.
            b.Lathe(Matrix4x4.identity, new[]
            {
                new Vector2(0f, 0.016f),
                new Vector2(0.03f, 0.016f),
                new Vector2(0.022f, 0.030f),
                new Vector2(0f, 0.034f),
            }, 16);
            return b;
        }

        /// <summary>Alternating rim stripe segments; white=true even, false odd.</summary>
        static MeshBuilder CradleDiscStripes(bool white)
        {
            var b = new MeshBuilder();
            const int Segments = 10;
            for (int i = 0; i < Segments; i++)
            {
                if ((i % 2 == 0) != white) continue;
                float a = (i + 0.5f) / Segments * 360f;
                Quaternion rot = Quaternion.AngleAxis(a, Vector3.up);
                Vector3 pos = rot * new Vector3(0f, 0f, 0.088f);
                b.Box(Matrix4x4.TRS(pos, rot, Vector3.one), new Vector3(0.052f, 0.037f, 0.028f));
            }
            return b;
        }

        static MeshBuilder DiscProjectile()
        {
            var b = new MeshBuilder();
            b.Lathe(Matrix4x4.identity, new[]
            {
                new Vector2(0f, -0.048f),
                new Vector2(0.16f, -0.048f),
                new Vector2(0.25f, -0.012f),
                new Vector2(0.25f, 0.012f),
                new Vector2(0.16f, 0.048f),
                new Vector2(0f, 0.048f),
            }, 24);
            return b;
        }

        // ==================================================================== audio

        const int SR = 44100;

        static void BuildAudio()
        {
            EditorBuild.Forge.WriteBytesAndImport(AudioDir + "be_disc_fire.wav",
                                                  EncodeWav(BeDiscFire()));
        }

        /// <summary>
        /// Heavier Blood Eagle disc launch: deep 170->36 Hz chirp, ring-modulated
        /// metallic ping (the disc leaving the cradle), band-passed noise transient,
        /// soft clip, then a short feedback-delay tail.
        /// </summary>
        static float[] BeDiscFire()
        {
            int n = (int)(1.1f * SR);
            var buf = new float[n];
            var rng = new System.Random(97);
            double ph = 0, ring = 0;
            float lpNoise = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)SR;
                float f = Mathf.Lerp(170f, 36f, Mathf.Clamp01(t / 0.10f));
                ph += 2.0 * Math.PI * f / SR;
                float thump = (float)Math.Sin(ph) * Mathf.Exp(-t * 11f);

                ring += 2.0 * Math.PI * 1350.0 / SR;
                float metal = (float)(Math.Sin(ring) * (0.6 + 0.4 * Math.Sin(2.0 * Math.PI * 92.0 * t)))
                              * Mathf.Exp(-t * 18f) * 0.5f;

                float noise = 0f;
                if (t < 0.035f)
                {
                    float w = (float)(rng.NextDouble() * 2 - 1);
                    lpNoise += 0.25f * (w - lpNoise); // crude band-limit
                    noise = (w - lpNoise) * (1f - t / 0.035f) * 0.9f;
                }

                float s = 1.8f * (thump + metal + 0.7f * noise);
                buf[i] = s / (1f + Mathf.Abs(s)); // soft clip
            }
            // Feedback delay tail (canyon slapback).
            int d1 = (int)(0.061f * SR), d2 = (int)(0.107f * SR);
            for (int i = 0; i < n; i++)
            {
                float s = buf[i];
                if (i >= d1) s += buf[i - d1] * 0.30f;
                if (i >= d2) s += buf[i - d2] * 0.18f;
                buf[i] = s;
            }
            float peak = 1e-5f;
            for (int i = 0; i < n; i++) peak = Mathf.Max(peak, Mathf.Abs(buf[i]));
            for (int i = 0; i < n; i++) buf[i] *= 0.85f / peak;
            return buf;
        }

        static byte[] EncodeWav(float[] samples)
        {
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                int dataLen = samples.Length * 2;
                w.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));
                w.Write(36 + dataLen);
                w.Write(System.Text.Encoding.ASCII.GetBytes("WAVE"));
                w.Write(System.Text.Encoding.ASCII.GetBytes("fmt "));
                w.Write(16);
                w.Write((short)1);
                w.Write((short)1);
                w.Write(SR);
                w.Write(SR * 2);
                w.Write((short)2);
                w.Write((short)16);
                w.Write(System.Text.Encoding.ASCII.GetBytes("data"));
                w.Write(dataLen);
                for (int i = 0; i < samples.Length; i++)
                    w.Write((short)Mathf.RoundToInt(Mathf.Clamp(samples[i], -1f, 1f) * 32760f));
                w.Flush();
                return ms.ToArray();
            }
        }

        // =============================================================== projectile

        static void BuildProjectilePrefab()
        {
            var go = new GameObject("Proj_DiscBE") { layer = GameLayers.Projectile };
            try
            {
                go.AddComponent<Projectile>().explosionFxName = "FX_Explosion_M";

                var vis = new GameObject("Visual") { layer = GameLayers.Projectile };
                vis.transform.SetParent(go.transform, false);
                vis.transform.localEulerAngles = new Vector3(90f, 0f, 0f);
                vis.AddComponent<MeshFilter>().sharedMesh = LoadMesh("bes_disc_projectile");
                vis.AddComponent<MeshRenderer>().sharedMaterial = LoadMat("M_BES_ProjDisc");

                var trail = go.AddComponent<TrailRenderer>();
                trail.time = 0.25f;
                trail.startWidth = 0.08f;
                trail.endWidth = 0.01f;
                trail.startColor = new Color(1f, 0.16f, 0.08f);
                trail.endColor = new Color(1f, 0.16f, 0.08f, 0f);
                trail.sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>(SharedMatDir + "M_Particle_Add.mat");
                trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                trail.minVertexDistance = 0.2f;

                SaveAsPrefab(go, "Assets/Resources/" + TarsiegePaths.ProjectilePrefabDir + "Proj_DiscBE.prefab");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        // =============================================================== weapon def

        static void BuildWeaponDef()
        {
            var def = ScriptableObject.CreateInstance<ProjectileWeaponDef>();
            // Asset object name (m_Name) == Resources load key. CreateAsset copies the
            // in-memory name over the existing asset, so leaving it unset serialized an
            // empty m_Name — loadout slots that display def.name showed a blank entry.
            def.name = "SpinfusorBE";
            def.displayName = "Blood Eagle Spinfusor";
            def.weaponId = BEDiscCradle.WeaponId;
            def.reticleId = "disc";
            def.fireInterval = 1.0f;
            def.energyCostPerShot = 0f;
            def.ammoType = BEDiscCradle.AmmoType;
            def.maxAmmo = 20;
            def.ammoPerShot = 1;
            def.inheritFactor = 0.75f;
            def.viewmodelId = ViewmodelId;
            def.damage = 90f;
            def.splashRadius = 6f;
            def.impulseNs = 1900f;
            def.muzzleSpeed = 80f;
            def.projectileGravity = 0f;
            def.lifetime = 8f;
            def.bounces = 0;
            def.bounciness = 1f;
            def.fuseSeconds = 0f;
            def.projectileRadius = 0.15f;
            def.sticky = false;
            def.damageType = DamageType.Explosive;
            def.projectilePrefabName = "Proj_DiscBE";
            def.automatic = false;
            def.homing = false;
            def.fireSound = AssetDatabase.LoadAssetAtPath<AudioClip>(AudioDir + "be_disc_fire.wav");
            def.muzzleFlashPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/Resources/" + TarsiegePaths.FxPrefabDir + "FX_MuzzleFlash.prefab");
            if (def.fireSound == null)
                Debug.LogWarning("[BloodEagleForge] be_disc_fire.wav not imported yet.");
            if (def.muzzleFlashPrefab == null)
                Debug.LogWarning("[BloodEagleForge] FX_MuzzleFlash.prefab missing (run ForgePrefabs).");

            EditorBuild.Forge.CreateAsset(def,
                "Assets/Resources/" + TarsiegePaths.WeaponDir + "SpinfusorBE.asset");
        }

        // ======================================================== viewmodel inject

        /// <summary>
        /// Adds (or rebuilds) the Blood Eagle viewmodel node inside a character
        /// prefab. Non-destructive to everything else in the prefab: only the
        /// named child under the socket is replaced.
        /// </summary>
        static void InjectViewmodel(string prefabPath, string socketName, string nodeName,
                                    Vector3 localPos, bool firstPerson)
        {
            var root = PrefabUtility.LoadPrefabContents(prefabPath);
            if (root == null)
            {
                Debug.LogWarning("[BloodEagleForge] Missing prefab: " + prefabPath +
                                 " (run ForgeCharacter first).");
                return;
            }
            try
            {
                // EVERY match, not just the first: the 3P body prefab carries one
                // WeaponSocket_R per armor tier, and injecting into only one would
                // leave the other two tiers without the Blood Eagle spinfusor. The
                // arms prefab still has exactly one ViewmodelSocket, so it is
                // unaffected.
                var sockets = new List<Transform>();
                foreach (var t in root.GetComponentsInChildren<Transform>(true))
                    if (t.name == socketName) sockets.Add(t);

                if (sockets.Count == 0)
                {
                    Debug.LogWarning("[BloodEagleForge] Socket '" + socketName + "' not found in " +
                                     prefabPath + " — viewmodel skipped.");
                    return;
                }

                foreach (Transform socket in sockets)
                {
                    Transform stale = socket.Find(nodeName);
                    if (stale != null) UnityEngine.Object.DestroyImmediate(stale.gameObject);

                    GameObject vm = BuildWeaponNode(nodeName);
                    vm.transform.SetParent(socket, false);
                    vm.transform.localPosition = localPos;

                    if (firstPerson)
                    {
                        foreach (var r in vm.GetComponentsInChildren<Renderer>(true))
                            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    }

                    vm.SetActive(false); // ViewmodelController toggles it
                }

                PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
                EditorBuild.Forge.Ok(prefabPath + " <- " + nodeName +
                                     " (" + sockets.Count + " socket" +
                                     (sockets.Count == 1 ? ")" : "s)"));
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        /// <summary>
        /// Assembles the full weapon (parts + spinning cradle disc + MuzzleVisual)
        /// as a fresh inactive GameObject at identity. Shared by the prefab
        /// injection and the BEShot hero-shot renderer.
        /// </summary>
        internal static GameObject BuildWeaponNode(string nodeName)
        {
            return SpinfusorVisualForge.Instantiate(
                SpinfusorVisualForge.Variant.BloodEagle, nodeName);
        }

        static string PartMaterial(string meshName)
        {
            switch (meshName)
            {
                case "bes_weapon_gun": return "M_BES_Gun";
                case "bes_weapon_red": return "M_BES_Red";
                case "bes_weapon_steel": return "M_BES_Steel";
                case "bes_weapon_dark": return "M_BES_Dark";
                case "bes_weapon_white": return "M_BES_White";
                case "bes_weapon_glow": return "M_BES_Glow";
                case "bes_weapon_screen": return "M_BES_Screen";
                default: return "M_BES_Gun";
            }
        }

        static void AddPart(GameObject parent, string meshName, string matName,
                            Vector3 localPos, Vector3 localEuler)
        {
            var go = new GameObject(meshName);
            go.transform.SetParent(parent.transform, false);
            go.transform.localPosition = localPos;
            go.transform.localEulerAngles = localEuler;
            go.AddComponent<MeshFilter>().sharedMesh = LoadMesh(meshName);
            go.AddComponent<MeshRenderer>().sharedMaterial = LoadMat(matName);
        }

        // ================================================================== loaders

        static Mesh LoadMesh(string meshName)
        {
            var m = AssetDatabase.LoadAssetAtPath<Mesh>(MeshDir + meshName + ".asset");
            if (m == null)
                throw new InvalidOperationException("[BloodEagleForge] Missing mesh " + meshName);
            return m;
        }

        static Material LoadMat(string matName)
        {
            var m = AssetDatabase.LoadAssetAtPath<Material>(MatDir + matName + ".mat");
            if (m == null)
                throw new InvalidOperationException("[BloodEagleForge] Missing material " + matName);
            return m;
        }

        static Transform FindDeep(Transform t, string childName)
        {
            for (int i = 0; i < t.childCount; i++)
            {
                Transform c = t.GetChild(i);
                if (c.name == childName) return c;
                Transform found = FindDeep(c, childName);
                if (found != null) return found;
            }
            return null;
        }

        static void SaveAsPrefab(GameObject go, string assetPath)
        {
            string dir = Path.GetDirectoryName(assetPath)?.Replace('\\', '/');
            EditorBuild.Forge.EnsureFolder(dir);
            // Save in place so Unity preserves the prefab GUID and nested references.
            PrefabUtility.SaveAsPrefabAsset(go, assetPath);
            EditorBuild.Forge.Ok(assetPath);
        }
    }
}
