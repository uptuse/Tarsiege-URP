using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Tribes-style visual armor kits (Light "Scout" / Medium "Trooper" / Heavy
    /// "Juggernaut"): 30 bone-attached procedural meshes authored in CHARACTER
    /// SPACE — feet origin, +Y up, +Z forward, meters, against the Terraformer
    /// FBX identity pose (~1.87 m tall; hips ~0.98, chest ~1.32, pads ~1.52,
    /// head center ~1.68, crown ~1.87) — plus the declarative piece table and
    /// the prefab attach step. Mirrored pieces (pads, thighs, shins) share one
    /// side-parameterized recipe (side = +1 right/+X, -1 left/-X) built only
    /// from bilaterally symmetric primitives at side*x centers with side*angle
    /// rotations — never negative scale, so no winding bugs. Materials:
    /// PLATE = M_ArmorPlate (near-white, MPB-tintable), DARK = M_Dark,
    /// GLOW = M_Trim_Alpha (cyan slits; class identity = glow shape/count).
    /// </summary>
    internal static class ArmorKitForge
    {
        // Playtest feedback: the forged silhouettes read poorly in-game. Soft-disabled
        // pending a redesign — meshes/materials/controller code all stay in the repo
        // (BuildMeshes still runs so the assets exist for the next iteration), but
        // Attach() no-ops so the body prefab keeps its stock look.
        //
        // NOTE before flipping this back on: the Piece table and the mesh recipes below
        // are both written against the FPSSample Terraformer, which the body prefab no
        // longer uses. The bone names ("Chest", "Head", "Left_Pad", "Right_UpperLeg", …)
        // do not exist on the Sci-Fi Trooper's Unreal-mannequin rig — they map to
        // spine_03, head, clavicle_l/r, thigh_r and so on — and the character-space
        // offsets were measured against the Terraformer's ~1.87 m identity pose. Both
        // need redoing as part of that redesign; the flag alone is not enough.
        internal static readonly bool Enabled = false;

        const string MeshDir = "Assets/Meshes/";
        const string MatDir = "Assets/Materials/";
        const string Plate = "M_ArmorPlate";
        const string Dark = "M_Dark";
        const string Glow = "M_Trim_Alpha";

        // ---------------------------------------------------------- piece table

        /// <summary>Mesh-to-bone-to-material mapping for one armor piece.</summary>
        internal struct Piece
        {
            public readonly string Mesh;        // asset name under Assets/Meshes/
            public readonly string Bone;        // exact bone name (FindDeep, never GetBoneTransform)
            public readonly string Material;    // material asset name under Assets/Materials/
            public readonly string ArmorClass;  // "Light" / "Medium" / "Heavy" (== ArmorDefinition asset name)

            public Piece(string mesh, string bone, string material, string armorClass)
            {
                Mesh = mesh; Bone = bone; Material = material; ArmorClass = armorClass;
            }
        }

        /// <summary>
        /// All 30 armor pieces. Consumed by Attach below and by SmokeRunner /
        /// CharacterForge (internal on purpose). Bones per design: Chest,
        /// UpperChest (cowl rides the torso so the head turns beneath it),
        /// Backpack (dedicated attach bone), Left/Right_Pad, Head,
        /// Left/Right_UpperLeg, Left/Right_LowerLeg.
        /// </summary>
        internal static readonly Piece[] Pieces =
        {
            // LIGHT "Scout" (9)
            new Piece("armor_l_chest",      "Chest",          Plate, "Light"),
            new Piece("armor_l_chest_glow", "Chest",          Glow,  "Light"),
            new Piece("armor_l_pad_r",      "Right_Pad",      Plate, "Light"),
            new Piece("armor_l_pad_l",      "Left_Pad",       Plate, "Light"),
            new Piece("armor_l_pack",       "Backpack",       Plate, "Light"),
            new Piece("armor_l_pack_dark",  "Backpack",       Dark,  "Light"),
            new Piece("armor_l_pack_glow",  "Backpack",       Glow,  "Light"),
            new Piece("armor_l_helm",       "Head",           Plate, "Light"),
            new Piece("armor_l_helm_glow",  "Head",           Glow,  "Light"),
            // MEDIUM "Trooper" (8)
            new Piece("armor_m_chest",      "Chest",          Plate, "Medium"),
            new Piece("armor_m_chest_glow", "Chest",          Glow,  "Medium"),
            new Piece("armor_m_pad_r",      "Right_Pad",      Plate, "Medium"),
            new Piece("armor_m_pad_l",      "Left_Pad",       Plate, "Medium"),
            new Piece("armor_m_pack",       "Backpack",       Plate, "Medium"),
            new Piece("armor_m_pack_dark",  "Backpack",       Dark,  "Medium"),
            new Piece("armor_m_pack_glow",  "Backpack",       Glow,  "Medium"),
            new Piece("armor_m_helm",       "Head",           Plate, "Medium"),
            // HEAVY "Juggernaut" (13)
            new Piece("armor_h_chest",      "Chest",          Plate, "Heavy"),
            new Piece("armor_h_chest_glow", "Chest",          Glow,  "Heavy"),
            new Piece("armor_h_cowl",       "UpperChest",     Plate, "Heavy"),
            new Piece("armor_h_pack",       "Backpack",       Plate, "Heavy"),
            new Piece("armor_h_pack_dark",  "Backpack",       Dark,  "Heavy"),
            new Piece("armor_h_pack_glow",  "Backpack",       Glow,  "Heavy"),
            new Piece("armor_h_pad_r",      "Right_Pad",      Plate, "Heavy"),
            new Piece("armor_h_pad_l",      "Left_Pad",       Plate, "Heavy"),
            new Piece("armor_h_thigh_r",    "Right_UpperLeg", Plate, "Heavy"),
            new Piece("armor_h_thigh_l",    "Left_UpperLeg",  Plate, "Heavy"),
            new Piece("armor_h_shin_r",     "Right_LowerLeg", Plate, "Heavy"),
            new Piece("armor_h_shin_l",     "Left_LowerLeg",  Plate, "Heavy"),
            new Piece("armor_h_helm",       "Head",           Plate, "Heavy"),
        };

        // --------------------------------------------------------- mesh building

        /// <summary>Builds and saves all 30 armor meshes (called from MeshForge.Run).</summary>
        internal static void BuildMeshes()
        {
            // Light "Scout" — slim recon harness, twin jet nacelles, visor slit.
            Save("armor_l_chest", LightChest());
            Save("armor_l_chest_glow", LightChestGlow());
            Save("armor_l_pad_r", LightPad(+1f));
            Save("armor_l_pad_l", LightPad(-1f));
            Save("armor_l_pack", LightPack());
            Save("armor_l_pack_dark", LightPackDark());
            Save("armor_l_pack_glow", LightPackGlow());
            Save("armor_l_helm", LightHelm());
            Save("armor_l_helm_glow", LightHelmGlow());
            // Medium "Trooper" — boxy plating, squared pauldrons, engine jetpack.
            Save("armor_m_chest", MediumChest());
            Save("armor_m_chest_glow", MediumChestGlow());
            Save("armor_m_pad_r", MediumPad(+1f));
            Save("armor_m_pad_l", MediumPad(-1f));
            Save("armor_m_pack", MediumPack());
            Save("armor_m_pack_dark", MediumPackDark());
            Save("armor_m_pack_glow", MediumPackGlow());
            Save("armor_m_helm", MediumHelm());
            // Heavy "Juggernaut" — slab chest, head cowl, twin-stack back unit, leg plate.
            Save("armor_h_chest", HeavyChest());
            Save("armor_h_chest_glow", HeavyChestGlow());
            Save("armor_h_cowl", HeavyCowl());
            Save("armor_h_pack", HeavyPack());
            Save("armor_h_pack_dark", HeavyPackDark());
            Save("armor_h_pack_glow", HeavyPackGlow());
            Save("armor_h_pad_r", HeavyPad(+1f));
            Save("armor_h_pad_l", HeavyPad(-1f));
            Save("armor_h_thigh_r", HeavyThigh(+1f));
            Save("armor_h_thigh_l", HeavyThigh(-1f));
            Save("armor_h_shin_r", HeavyShin(+1f));
            Save("armor_h_shin_l", HeavyShin(-1f));
            Save("armor_h_helm", HeavyHelm());
        }

        static void Save(string name, MeshBuilder b) =>
            Forge.CreateAsset(b.Build(name), MeshDir + name + ".asset");

        // ------------------------------------------------------------ prefab wiring

        /// <summary>
        /// Attach the armor kits to a body instance sitting at the world origin
        /// in the authoring pose (CharacterForge.BuildBodyPrefab time). Per bone:
        /// one ArmorSocket_&lt;Bone&gt; child, holding one ARM_&lt;Class&gt;
        /// holder per class with content there. Each holder is snapped to WORLD
        /// identity after parenting — the character-space trick: meshes land
        /// exactly where authored and bone animation carries them rigidly.
        /// ARM_Medium starts active (Player prefab default armor). Missing bones
        /// or mesh assets warn and skip (graceful-degrade convention). Logs every
        /// bone's world position/scale for recipe calibration.
        /// </summary>
        internal static void Attach(GameObject bodyRoot)
        {
            if (!Enabled)
            {
                Debug.Log("[Forge] ArmorKit: disabled — body prefab keeps stock look.");
                return;
            }

            var logged = new HashSet<string>();
            foreach (Piece p in Pieces)
            {
                Transform bone = ResolveBone(bodyRoot.transform, p.Bone);
                if (bone == null)
                {
                    Debug.LogWarning("[Forge] ArmorKit: bone '" + p.Bone +
                                     "' not found (no fallback either) — skipping " + p.Mesh);
                    continue;
                }
                if (logged.Add(bone.name))
                    Debug.Log("[Forge] ArmorKit bone " + bone.name + " @ " +
                              bone.position.ToString("F4") + " scale " +
                              bone.lossyScale.ToString("F4"));

                string socketName = "ArmorSocket_" + bone.name;
                Transform socket = bone.Find(socketName);
                if (socket == null)
                {
                    socket = new GameObject(socketName).transform;
                    socket.SetParent(bone, false);
                }

                string holderName = "ARM_" + p.ArmorClass;
                Transform holder = socket.Find(holderName);
                if (holder == null)
                {
                    holder = new GameObject(holderName).transform;
                    holder.SetParent(socket, false);
                    // Snap to world identity (character space). Also neutralize any
                    // bone scale so authored meter dimensions survive.
                    holder.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                    Vector3 ls = socket.lossyScale;
                    if (!Mathf.Approximately(ls.x, 1f) || !Mathf.Approximately(ls.y, 1f) ||
                        !Mathf.Approximately(ls.z, 1f))
                        holder.localScale = new Vector3(1f / ls.x, 1f / ls.y, 1f / ls.z);
                    holder.gameObject.SetActive(p.ArmorClass == "Medium");
                }

                var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(MeshDir + p.Mesh + ".asset");
                if (mesh == null)
                {
                    Debug.LogWarning("[Forge] ArmorKit: mesh missing: " + p.Mesh +
                                     " (run ForgeMeshes first) — piece skipped.");
                    continue;
                }
                var mat = AssetDatabase.LoadAssetAtPath<Material>(MatDir + p.Material + ".mat");
                if (mat == null)
                    Debug.LogWarning("[Forge] ArmorKit: material missing: " + p.Material +
                                     " (run ForgeMaterials first) — piece keeps default material.");

                var go = new GameObject(p.Mesh);
                go.transform.SetParent(holder, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                if (mat != null) mr.sharedMaterial = mat;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            }

            // Every kit ships a full HelmDome skull shell, so the stock head covers
            // go: the hair renders over everything, and the beehive is a bright
            // orange honeycomb dome that reads as curly hair at gameplay distance —
            // both break the armored silhouette. Armor is always equipped, so this
            // is permanent; the face stays visible through the dome's front gap.
            foreach (var t in bodyRoot.GetComponentsInChildren<Transform>(true))
                if (t.name.StartsWith("Geom_HelmetHair", System.StringComparison.Ordinal) ||
                    t.name.StartsWith("Geom_Helmet_Beehive", System.StringComparison.Ordinal) ||
                    t.name.StartsWith("Geom_Helmet_Glass", System.StringComparison.Ordinal))
                {
                    t.gameObject.SetActive(false);
                    Debug.Log("[Forge] ArmorKit: hid " + t.name + " (stock head cover)");
                }
        }

        /// <summary>Exact-name bone lookup with the designed fallback chain.</summary>
        static Transform ResolveBone(Transform root, string boneName)
        {
            Transform t = FindDeep(root, boneName);
            if (t != null) return t;
            string fallback = boneName switch
            {
                "UpperChest" => "Chest",
                "Left_Pad" => "Left_Shoulder",
                "Right_Pad" => "Right_Shoulder",
                _ => null,
            };
            if (fallback == null) return null;
            Transform f = FindDeep(root, fallback);
            if (f != null)
                Debug.LogWarning("[Forge] ArmorKit: bone '" + boneName +
                                 "' missing — using fallback '" + fallback + "'.");
            return f;
        }

        static Transform FindDeep(Transform t, string childName)
        {
            if (t.name == childName) return t;
            for (int i = 0; i < t.childCount; i++)
            {
                Transform found = FindDeep(t.GetChild(i), childName);
                if (found != null) return found;
            }
            return null;
        }

        // ------------------------------------------------------------- LIGHT kit
        //
        // Slim recon harness: nothing wider than the torso, twin slender jet
        // nacelles above the shoulders, brow-band helmet with a cyan visor slit.

        /// <summary>Sternum harness + slim back plate + waist webbing. ~216 tris.</summary>
        static MeshBuilder LightChest()
        {
            var b = new MeshBuilder();
            // Sternum plate, tilted back 8 deg (top toward the spine), with a
            // chamfer cap and bottom bevel so it never reads as a bare slab.
            var sternum = At(0f, 1.17f, 0.14f, -8f, 0f, 0f);
            b.TrapezoidPrism(sternum, new Vector2(0.28f, 0.05f), new Vector2(0.22f, 0.04f), 0.26f);
            b.TrapezoidPrism(sternum * Matrix4x4.Translate(new Vector3(0f, 0.26f, 0f)),
                             new Vector2(0.22f, 0.04f), new Vector2(0.17f, 0.03f), 0.035f);
            b.TrapezoidPrism(sternum * Matrix4x4.Translate(new Vector3(0f, -0.035f, 0f)),
                             new Vector2(0.24f, 0.042f), new Vector2(0.28f, 0.05f), 0.035f);
            // Clavicle straps from the sternum top toward each Pad bone (yawed
            // outward, rolled so the outer end climbs to the shoulder).
            for (int s = -1; s <= 1; s += 2)
            {
                Quaternion rot = Quaternion.Euler(0f, s * 35f, 0f) *
                                 Quaternion.Euler(0f, 0f, s * 25f);
                b.Box(Matrix4x4.TRS(new Vector3(s * 0.10f, 1.49f, 0.07f), rot, Vector3.one),
                      new Vector3(0.16f, 0.03f, 0.05f));
            }
            // Slim back plate + cap.
            var back = At(0f, 1.15f, -0.15f);
            b.TrapezoidPrism(back, new Vector2(0.26f, 0.04f), new Vector2(0.20f, 0.035f), 0.30f);
            b.TrapezoidPrism(back * Matrix4x4.Translate(new Vector3(0f, 0.30f, 0f)),
                             new Vector2(0.20f, 0.035f), new Vector2(0.16f, 0.028f), 0.03f);
            // Waist strap: front run + angled flank runs wrapping toward the hips.
            b.Box(new Vector3(0f, 1.08f, 0.12f), new Vector3(0.30f, 0.04f, 0.03f));
            for (int s = -1; s <= 1; s += 2)
                b.Box(At(s * 0.155f, 1.08f, 0.045f, 0f, s * 55f, 0f),
                      new Vector3(0.03f, 0.04f, 0.17f));
            // Witness bolts on the sternum face.
            for (int s = -1; s <= 1; s += 2)
            {
                b.Cylinder(At(s * 0.085f, 1.21f, 0.165f, 90f, 0f, 0f), 0.012f, 0.02f, 6, true);
                b.Cylinder(At(s * 0.065f, 1.40f, 0.155f, 90f, 0f, 0f), 0.012f, 0.02f, 6, true);
            }
            return b;
        }

        /// <summary>Cyan chevron: shallow V on the sternum. 24 tris.</summary>
        static MeshBuilder LightChestGlow()
        {
            var b = new MeshBuilder();
            // Outer ends rolled up so the two slits meet in a V at the centerline.
            for (int s = -1; s <= 1; s += 2)
                b.Box(At(s * 0.045f, 1.33f, 0.155f, 0f, 0f, s * 20f),
                      new Vector3(0.09f, 0.012f, 0.012f));
            return b;
        }

        /// <summary>Small rounded pad cap with a rim step. Fore-aft symmetric. 24 tris.</summary>
        static MeshBuilder LightPad(float side)
        {
            var b = new MeshBuilder();
            var m = At(side * 0.19f, 1.516f, 0f);
            b.TrapezoidPrism(m, new Vector2(0.115f, 0.135f), new Vector2(0.11f, 0.13f), 0.012f);
            b.TrapezoidPrism(m * Matrix4x4.Translate(new Vector3(0f, 0.012f, 0f)),
                             new Vector2(0.11f, 0.13f), new Vector2(0.08f, 0.10f), 0.045f);
            return b;
        }

        /// <summary>Nacelle base frame: splayed outward 6 deg (tips lean out). </summary>
        static Matrix4x4 NacelleFrame(int side) =>
            Matrix4x4.TRS(new Vector3(side * 0.10f, 1.10f, -0.22f),
                          Quaternion.Euler(0f, 0f, -side * 6f), Vector3.one);

        /// <summary>Twin lathe jet spindles + spine plate + cross spar. ~488 tris.</summary>
        static MeshBuilder LightPack()
        {
            var b = new MeshBuilder();
            for (int s = -1; s <= 1; s += 2)
            {
                Matrix4x4 nm = NacelleFrame(s);
                // Slim spindle rising to ~1.54 (tip just above the shoulder line).
                b.Lathe(nm, new[]
                {
                    new Vector2(0f, 0f),
                    new Vector2(0.045f, 0.06f),
                    new Vector2(0.055f, 0.22f),
                    new Vector2(0.035f, 0.34f),
                    new Vector2(0.05f, 0.40f),
                    new Vector2(0f, 0.44f),
                }, 12);
                // Waist collar ring on the spindle.
                b.Torus(nm * Matrix4x4.Translate(new Vector3(0f, 0.30f, 0f)),
                        0.045f, 0.008f, 10, 5);
                // Mount bracket back to the spine plate.
                b.Box(nm * Matrix4x4.Translate(new Vector3(-s * 0.065f, 0.16f, 0f)),
                      new Vector3(0.07f, 0.05f, 0.035f));
            }
            // Center spine plate + cross spar between the nacelles.
            b.TrapezoidPrism(At(0f, 1.12f, -0.20f),
                             new Vector2(0.10f, 0.05f), new Vector2(0.08f, 0.04f), 0.34f);
            b.Box(new Vector3(0f, 1.36f, -0.21f), new Vector3(0.24f, 0.05f, 0.04f));
            return b;
        }

        /// <summary>Nozzle bells + intake collars (dark). ~320 tris.</summary>
        static MeshBuilder LightPackDark()
        {
            var b = new MeshBuilder();
            for (int s = -1; s <= 1; s += 2)
            {
                Matrix4x4 nm = NacelleFrame(s);
                // Bell under the nacelle base. Profile ascends (bottom lip up to
                // the throat) so lathe normals face outward.
                b.Lathe(nm, new[]
                {
                    new Vector2(0.05f, -0.07f),
                    new Vector2(0.045f, -0.05f),
                    new Vector2(0.03f, 0f),
                }, 10);
                // Intake collar ring at the tip.
                b.Torus(nm * Matrix4x4.Translate(new Vector3(0f, 0.405f, 0f)),
                        0.05f, 0.008f, 10, 6);
            }
            return b;
        }

        /// <summary>Exhaust discs recessed in the bells + flank slits. ~104 tris.</summary>
        static MeshBuilder LightPackGlow()
        {
            var b = new MeshBuilder();
            for (int s = -1; s <= 1; s += 2)
            {
                Matrix4x4 nm = NacelleFrame(s);
                b.Cylinder(nm * Matrix4x4.Translate(new Vector3(0f, -0.055f, 0f)),
                           0.028f, 0.01f, 10, true);
                b.Box(nm * Matrix4x4.Translate(new Vector3(s * 0.052f, 0.25f, 0f)),
                      new Vector3(0.014f, 0.10f, 0.014f));
            }
            return b;
        }

        /// <summary>Forehead brow-band spine (also used, pushed forward, for the visor).</summary>
        static Vector3[] BrowSpine(float zPush = 0f) =>
            MeshBuilder.Bezier(
                new Vector3(-0.09f, 1.74f, 0.02f + zPush),
                new Vector3(-0.05f, 1.753f, 0.14f + zPush),
                new Vector3(0.05f, 1.753f, 0.14f + zPush),
                new Vector3(0.09f, 1.74f, 0.02f + zPush), 7);

        /// <summary>Brow band loft + swept ear fins + rear band. ~172 tris.</summary>
        /// <summary>
        /// Skull shell: partial surface of revolution around the head with a front
        /// gap for the face. The stock beehive/glass helmet is hidden at attach
        /// time, so these shells ARE the cranium — every class helm must call this
        /// or the head is a hole. +Z (face) is 90° in ArcLathe's angle convention,
        /// so the sweep starts past the face gap and wraps the rest of the way.
        /// </summary>
        static void HelmDome(MeshBuilder b, float r, float crownY, float faceHalfDeg)
        {
            var profile = new[]
            {
                new Vector2(r * 0.97f, 1.595f),
                new Vector2(r * 1.04f, 1.66f),
                new Vector2(r * 1.00f, 1.73f),
                new Vector2(r * 0.82f, 1.79f),
                new Vector2(r * 0.50f, crownY - 0.015f),
                new Vector2(0f, crownY),
            };
            b.ArcLathe(At(0f, 0f, 0.005f), profile, 22,
                       90f + faceHalfDeg, 360f - 2f * faceHalfDeg);
        }

        static MeshBuilder LightHelm()
        {
            var b = new MeshBuilder();
            HelmDome(b, 0.112f, 1.83f, 46f);
            b.Loft(BrowSpine(), MeshBuilder.SuperEllipsePoints(8, 0.018f, 0.03f, 2.5f),
                   null, null, null, true);
            for (int s = -1; s <= 1; s += 2)
            {
                // Ear fin raked back 30 deg.
                b.TrapezoidPrism(At(s * 0.09f, 1.65f, 0.01f, -30f, 0f, 0f),
                                 new Vector2(0.02f, 0.06f), new Vector2(0.01f, 0.03f), 0.10f);
                // Tie strip from the rear band to the fin.
                b.Box(At(s * 0.08f, 1.73f, -0.058f, 0f, s * 30f, 0f),
                      new Vector3(0.02f, 0.028f, 0.06f));
            }
            // Rear band around the back of the head.
            b.Box(new Vector3(0f, 1.73f, -0.085f), new Vector3(0.14f, 0.03f, 0.02f));
            return b;
        }

        /// <summary>Visor slit: brow spine pushed forward, thin section, pokes proud. ~84 tris.</summary>
        static MeshBuilder LightHelmGlow()
        {
            var b = new MeshBuilder();
            b.Loft(BrowSpine(0.012f), MeshBuilder.SuperEllipsePoints(6, 0.019f, 0.007f, 2f),
                   null, null, null, true);
            return b;
        }

        // ------------------------------------------------------------ MEDIUM kit
        //
        // Classic boxy line-infantry read: squared shoulders wider than the hips,
        // flat chest slab with chamfer, a jetpack that is unmistakably an engine.

        /// <summary>Boxy cuirass + chamfer + abdominal step + back slab + ribs. ~180 tris.</summary>
        static MeshBuilder MediumChest()
        {
            var b = new MeshBuilder();
            var front = At(0f, 1.14f, 0.13f, -6f, 0f, 0f);
            b.TrapezoidPrism(front, new Vector2(0.40f, 0.09f), new Vector2(0.34f, 0.07f), 0.32f);
            b.TrapezoidPrism(front * Matrix4x4.Translate(new Vector3(0f, 0.32f, 0f)),
                             new Vector2(0.34f, 0.07f), new Vector2(0.28f, 0.05f), 0.05f);
            b.Box(new Vector3(0f, 1.10f, 0.12f), new Vector3(0.34f, 0.10f, 0.07f));
            var back = At(0f, 1.13f, -0.16f);
            b.TrapezoidPrism(back, new Vector2(0.38f, 0.08f), new Vector2(0.34f, 0.06f), 0.34f);
            b.TrapezoidPrism(back * Matrix4x4.Translate(new Vector3(0f, 0.34f, 0f)),
                             new Vector2(0.34f, 0.06f), new Vector2(0.30f, 0.045f), 0.04f);
            for (int s = -1; s <= 1; s += 2)
            {
                // Side ribs bridging front and back slabs.
                b.Box(new Vector3(s * 0.20f, 1.28f, 0f), new Vector3(0.05f, 0.28f, 0.10f));
                // Witness bolts on the cuirass corners.
                b.Cylinder(At(s * 0.165f, 1.17f, 0.175f, 90f, 0f, 0f), 0.014f, 0.022f, 6, true);
                b.Cylinder(At(s * 0.14f, 1.42f, 0.16f, 90f, 0f, 0f), 0.014f, 0.022f, 6, true);
            }
            return b;
        }

        /// <summary>Single horizontal chest bar. 12 tris.</summary>
        static MeshBuilder MediumChestGlow()
        {
            var b = new MeshBuilder();
            b.Box(new Vector3(0f, 1.36f, 0.165f), new Vector3(0.16f, 0.022f, 0.012f));
            return b;
        }

        /// <summary>Squared overhanging pauldron: wide face down, rim lip, antenna nub. 48 tris.</summary>
        static MeshBuilder MediumPad(float side)
        {
            var b = new MeshBuilder();
            var m = At(side * 0.22f, 1.505f, 0f);
            // Wide footprint at the bottom = the overhang; chamfer crown on top.
            b.TrapezoidPrism(m, new Vector2(0.19f, 0.21f), new Vector2(0.15f, 0.17f), 0.11f);
            b.TrapezoidPrism(m * Matrix4x4.Translate(new Vector3(0f, 0.11f, 0f)),
                             new Vector2(0.15f, 0.17f), new Vector2(0.12f, 0.14f), 0.03f);
            b.Box(new Vector3(side * 0.22f, 1.495f, 0f), new Vector3(0.20f, 0.02f, 0.22f));
            b.Box(new Vector3(side * 0.22f, 1.67f, 0f), new Vector3(0.015f, 0.05f, 0.015f));
            return b;
        }

        /// <summary>Thruster pod frame: canted so the bell mouth points down-outward.</summary>
        static Matrix4x4 PodFrame(int side) =>
            Matrix4x4.TRS(new Vector3(side * 0.11f, 1.06f, -0.24f),
                          Quaternion.Euler(0f, 0f, side * 12f), Vector3.one);

        /// <summary>Engine housing + top intake + twin thruster pods + rails. ~140 tris.</summary>
        static MeshBuilder MediumPack()
        {
            var b = new MeshBuilder();
            b.TrapezoidPrism(At(0f, 1.10f, -0.24f),
                             new Vector2(0.30f, 0.13f), new Vector2(0.26f, 0.11f), 0.36f);
            b.Box(new Vector3(0f, 1.49f, -0.24f), new Vector3(0.24f, 0.06f, 0.10f));
            b.Box(new Vector3(0f, 1.525f, -0.24f), new Vector3(0.26f, 0.015f, 0.12f));
            for (int s = -1; s <= 1; s += 2)
            {
                b.Cylinder(PodFrame(s), 0.055f, 0.15f, 10, true);
                b.Box(new Vector3(s * 0.145f, 1.26f, -0.24f), new Vector3(0.03f, 0.30f, 0.09f));
            }
            return b;
        }

        /// <summary>Flared thruster bells + fuel line + intake grill (dark). ~308 tris.</summary>
        static MeshBuilder MediumPackDark()
        {
            var b = new MeshBuilder();
            for (int s = -1; s <= 1; s += 2)
            {
                // Bell with flared lip below the pod (profile ascends lip -> throat
                // for outward lathe normals), matching the pod cant.
                b.Lathe(PodFrame(s) * Matrix4x4.Translate(new Vector3(0f, -0.075f, 0f)), new[]
                {
                    new Vector2(0.058f, -0.10f),
                    new Vector2(0.062f, -0.09f),
                    new Vector2(0.05f, -0.05f),
                    new Vector2(0.03f, 0f),
                }, 12);
            }
            // Fuel line arcing from the housing top into the right pod.
            b.Tube(MeshBuilder.Bezier(
                new Vector3(0f, 1.47f, -0.30f),
                new Vector3(0.15f, 1.43f, -0.35f),
                new Vector3(0.19f, 1.24f, -0.35f),
                new Vector3(0.11f, 1.13f, -0.28f), 8), 0.012f, 8);
            // Grill bars across the intake rear.
            for (int i = 0; i < 3; i++)
                b.Box(new Vector3(0f, 1.475f + i * 0.018f, -0.295f),
                      new Vector3(0.25f, 0.008f, 0.02f));
            return b;
        }

        /// <summary>Glowing bell throats inside the flares. 80 tris.</summary>
        static MeshBuilder MediumPackGlow()
        {
            var b = new MeshBuilder();
            for (int s = -1; s <= 1; s += 2)
                b.Cylinder(PodFrame(s) * Matrix4x4.Translate(new Vector3(0f, -0.155f, 0f)),
                           0.026f, 0.012f, 10, true);
            return b;
        }

        /// <summary>Squared brow with chamfer + cheek plates. 48 tris.</summary>
        static MeshBuilder MediumHelm()
        {
            var b = new MeshBuilder();
            HelmDome(b, 0.120f, 1.85f, 40f);
            b.Box(new Vector3(0f, 1.75f, 0.08f), new Vector3(0.19f, 0.045f, 0.05f));
            b.TrapezoidPrism(At(0f, 1.7725f, 0.08f),
                             new Vector2(0.19f, 0.05f), new Vector2(0.15f, 0.035f), 0.03f);
            for (int s = -1; s <= 1; s += 2)
                b.Box(new Vector3(s * 0.085f, 1.66f, 0.05f), new Vector3(0.025f, 0.08f, 0.06f));
            return b;
        }

        // ------------------------------------------------------------- HEAVY kit
        //
        // Walking tank: shoulder line ~2x head width, cowl arcing OVER the skull,
        // twin exhaust stacks breaking the skyline, armored legs. Whole kit stays
        // inside ~0.55 m radius (Heavy capsule), cowl/rib apex <= 2.2 m.

        /// <summary>Slab chest + sternum ridge + abdomen band + waist skirt. ~182 tris.</summary>
        static MeshBuilder HeavyChest()
        {
            var b = new MeshBuilder();
            var slab = At(0f, 1.08f, 0.15f, -5f, 0f, 0f);
            b.TrapezoidPrism(slab, new Vector2(0.52f, 0.15f), new Vector2(0.44f, 0.11f), 0.40f);
            b.TrapezoidPrism(slab * Matrix4x4.Translate(new Vector3(0f, 0.40f, 0f)),
                             new Vector2(0.44f, 0.11f), new Vector2(0.38f, 0.08f), 0.05f);
            // Sternum ridge proud of the slab, same tilt, own chamfer tip.
            var ridge = At(0f, 1.10f, 0.225f, -5f, 0f, 0f);
            b.TrapezoidPrism(ridge, new Vector2(0.10f, 0.04f), new Vector2(0.06f, 0.03f), 0.38f);
            b.TrapezoidPrism(ridge * Matrix4x4.Translate(new Vector3(0f, 0.38f, 0f)),
                             new Vector2(0.06f, 0.03f), new Vector2(0.04f, 0.02f), 0.03f);
            b.Box(new Vector3(0f, 1.04f, 0.10f), new Vector3(0.46f, 0.12f, 0.12f));
            var back = At(0f, 1.07f, -0.18f);
            b.TrapezoidPrism(back, new Vector2(0.50f, 0.11f), new Vector2(0.44f, 0.09f), 0.42f);
            b.TrapezoidPrism(back * Matrix4x4.Translate(new Vector3(0f, 0.42f, 0f)),
                             new Vector2(0.44f, 0.09f), new Vector2(0.40f, 0.07f), 0.04f);
            // Waist skirt: two plates splayed 15 deg, bottoms flared outward.
            for (int s = -1; s <= 1; s += 2)
            {
                b.TrapezoidPrism(At(s * 0.19f, 0.86f, 0.08f, 0f, 0f, s * 15f),
                                 new Vector2(0.22f, 0.05f), new Vector2(0.18f, 0.04f), 0.16f);
                b.Cylinder(At(s * 0.19f, 1.04f, 0.165f, 90f, 0f, 0f), 0.016f, 0.024f, 6, true);
            }
            // Collar plate behind the neck.
            b.Box(new Vector3(0f, 1.53f, -0.10f), new Vector3(0.30f, 0.05f, 0.10f));
            return b;
        }

        /// <summary>Triple vertical chest vents; center vent proud of the ridge. 36 tris.</summary>
        static MeshBuilder HeavyChestGlow()
        {
            var b = new MeshBuilder();
            // Flanking vents sit proud of the slab; the center vent needs extra z
            // to clear the sternum ridge face.
            for (int s = -1; s <= 1; s += 2)
                b.Box(new Vector3(s * 0.06f, 1.32f, 0.205f), new Vector3(0.022f, 0.10f, 0.012f));
            b.Box(new Vector3(0f, 1.32f, 0.235f), new Vector3(0.022f, 0.10f, 0.012f));
            return b;
        }

        /// <summary>
        /// The signature cowl: bezier arch lofted shoulder-to-shoulder over the
        /// head (apex ~1.97, crown 1.87), riding UpperChest so the head turns
        /// freely beneath it. Loft-frame note: with a near-vertical start tangent
        /// the parallel-transported 'up' axis lands on ~+Z (fore-aft) and 'right'
        /// on the radial axis, so the wide fore-aft half-axis goes on ry and the
        /// end taper on scaleY (the design table lists them swapped; same intent).
        /// ~312 tris.
        /// </summary>
        static MeshBuilder HeavyCowl()
        {
            var b = new MeshBuilder();
            Vector3[] spine = MeshBuilder.Bezier(
                new Vector3(-0.30f, 1.58f, -0.06f),
                new Vector3(-0.22f, 2.10f, -0.10f),
                new Vector3(0.22f, 2.10f, -0.10f),
                new Vector3(0.30f, 1.58f, -0.06f), 9);
            float[] taper = { 0.75f, 0.9f, 1f, 1f, 1f, 1f, 1f, 0.9f, 0.75f };
            b.Loft(spine, MeshBuilder.SuperEllipsePoints(10, 0.04f, 0.10f, 3.5f),
                   null, taper, null, true);
            // Reinforcing rib along the outer crown (apex ~2.02, under the 2.2 cap).
            b.Tube(MeshBuilder.Bezier(
                new Vector3(-0.31f, 1.60f, -0.06f),
                new Vector3(-0.23f, 2.145f, -0.10f),
                new Vector3(0.23f, 2.145f, -0.10f),
                new Vector3(0.31f, 1.60f, -0.06f), 9), 0.014f, 6);
            // Anchor blocks where the arch meets the shoulders.
            for (int s = -1; s <= 1; s += 2)
                b.TrapezoidPrism(At(s * 0.28f, 1.52f, -0.06f),
                                 new Vector2(0.14f, 0.16f), new Vector2(0.10f, 0.12f), 0.10f);
            return b;
        }

        /// <summary>Housing + twin stacks + base skirt + side pods. ~276 tris.</summary>
        static MeshBuilder HeavyPack()
        {
            var b = new MeshBuilder();
            var hm = At(0f, 1.02f, -0.28f);
            b.TrapezoidPrism(hm, new Vector2(0.44f, 0.19f), new Vector2(0.40f, 0.15f), 0.48f);
            b.TrapezoidPrism(hm * Matrix4x4.Translate(new Vector3(0f, 0.48f, 0f)),
                             new Vector2(0.40f, 0.15f), new Vector2(0.36f, 0.12f), 0.04f);
            b.Box(new Vector3(0f, 0.98f, -0.26f), new Vector3(0.46f, 0.10f, 0.20f));
            for (int s = -1; s <= 1; s += 2)
            {
                // Twin stacks breaking the shoulder skyline behind the cowl (tops ~1.77).
                b.Cylinder(At(s * 0.14f, 1.62f, -0.26f), 0.07f, 0.30f, 12, true);
                // Side pods + chamfer caps.
                b.Box(new Vector3(s * 0.27f, 1.20f, -0.26f), new Vector3(0.10f, 0.18f, 0.14f));
                b.TrapezoidPrism(At(s * 0.27f, 1.29f, -0.26f),
                                 new Vector2(0.10f, 0.14f), new Vector2(0.07f, 0.11f), 0.03f);
                // Witness bolts on the rear face.
                b.Cylinder(At(s * 0.15f, 1.44f, -0.37f, 90f, 0f, 0f), 0.016f, 0.024f, 6, true);
                b.Cylinder(At(s * 0.15f, 1.06f, -0.385f, 90f, 0f, 0f), 0.016f, 0.024f, 6, true);
            }
            return b;
        }

        /// <summary>Stack collars + rear intake grills + under-bells (dark). ~432 tris.</summary>
        static MeshBuilder HeavyPackDark()
        {
            var b = new MeshBuilder();
            for (int s = -1; s <= 1; s += 2)
            {
                b.Torus(At(s * 0.14f, 1.62f, -0.26f), 0.075f, 0.014f, 12, 6);
                // Under-bell flaring below the housing (ascending profile).
                b.Lathe(At(s * 0.12f, 0.94f, -0.26f), new[]
                {
                    new Vector2(0.085f, -0.10f),
                    new Vector2(0.07f, -0.06f),
                    new Vector2(0.05f, 0f),
                }, 12);
            }
            for (int i = 0; i < 4; i++)
                b.Box(new Vector3(0f, 1.16f + i * 0.07f, -0.385f),
                      new Vector3(0.26f, 0.02f, 0.015f));
            return b;
        }

        /// <summary>Stack throats + rear vent bar. ~92 tris.</summary>
        static MeshBuilder HeavyPackGlow()
        {
            var b = new MeshBuilder();
            for (int s = -1; s <= 1; s += 2)
                b.Cylinder(At(s * 0.14f, 1.772f, -0.26f), 0.05f, 0.012f, 10, true);
            b.Box(new Vector3(0f, 1.44f, -0.37f), new Vector3(0.18f, 0.02f, 0.012f));
            return b;
        }

        /// <summary>Massive pauldron + rim lip + canted arm skirt. Fore-aft symmetric. 48 tris.</summary>
        static MeshBuilder HeavyPad(float side)
        {
            var b = new MeshBuilder();
            var m = At(side * 0.26f, 1.505f, 0f);
            b.TrapezoidPrism(m, new Vector2(0.26f, 0.28f), new Vector2(0.20f, 0.22f), 0.15f);
            b.TrapezoidPrism(m * Matrix4x4.Translate(new Vector3(0f, 0.15f, 0f)),
                             new Vector2(0.20f, 0.22f), new Vector2(0.16f, 0.18f), 0.035f);
            b.Box(new Vector3(side * 0.26f, 1.495f, 0f), new Vector3(0.27f, 0.02f, 0.29f));
            // Outer skirt dropping down the upper arm, canted 20 deg out at the bottom.
            b.TrapezoidPrism(At(side * 0.33f, 1.36f, 0f, 0f, 0f, side * 20f),
                             new Vector2(0.06f, 0.28f), new Vector2(0.045f, 0.24f), 0.14f);
            return b;
        }

        /// <summary>Lofted thigh wrap + retaining ring + knee cap. ~192 tris.</summary>
        static MeshBuilder HeavyThigh(float side)
        {
            var b = new MeshBuilder();
            // Vertical loft down the thigh; superellipse section (lateral 0.105,
            // fore-aft 0.115) tapering toward the knee.
            var spine = new[]
            {
                new Vector3(side * 0.11f, 0.92f, 0f),
                new Vector3(side * 0.11f, 0.77f, 0f),
                new Vector3(side * 0.11f, 0.62f, 0f),
            };
            float[] taper = { 1f, 0.95f, 0.9f };
            b.Loft(spine, MeshBuilder.SuperEllipsePoints(10, 0.105f, 0.115f, 3f),
                   taper, taper, null, true);
            // Upper retaining ring.
            b.Torus(At(side * 0.11f, 0.90f, 0f), 0.118f, 0.008f, 12, 5);
            // Knee cap plate, pitched to seat against the knee.
            b.TrapezoidPrism(At(side * 0.10f, 0.53f, 0.075f, -15f, 0f, 0f),
                             new Vector2(0.09f, 0.05f), new Vector2(0.06f, 0.03f), 0.06f);
            return b;
        }

        /// <summary>Shin guard + downward-widening ankle flare + front ridge. 36 tris.</summary>
        static MeshBuilder HeavyShin(float side)
        {
            var b = new MeshBuilder();
            b.TrapezoidPrism(At(side * 0.10f, 0.14f, 0.06f),
                             new Vector2(0.13f, 0.07f), new Vector2(0.10f, 0.05f), 0.28f);
            b.TrapezoidPrism(At(side * 0.10f, 0.08f, 0.06f),
                             new Vector2(0.16f, 0.09f), new Vector2(0.13f, 0.07f), 0.06f);
            b.Box(new Vector3(side * 0.10f, 0.27f, 0.10f), new Vector3(0.03f, 0.24f, 0.015f));
            return b;
        }

        /// <summary>Low armored brow + neck guard. 24 tris.</summary>
        static MeshBuilder HeavyHelm()
        {
            var b = new MeshBuilder();
            HelmDome(b, 0.128f, 1.87f, 36f);
            b.TrapezoidPrism(At(0f, 1.735f, 0.07f),
                             new Vector2(0.20f, 0.06f), new Vector2(0.16f, 0.04f), 0.05f);
            b.Box(new Vector3(0f, 1.62f, -0.09f), new Vector3(0.16f, 0.05f, 0.03f));
            return b;
        }

        // --------------------------------------------------------------- helpers

        static Matrix4x4 At(float x, float y, float z) =>
            Matrix4x4.TRS(new Vector3(x, y, z), Quaternion.identity, Vector3.one);

        /// <summary>
        /// TRS at (x, y, z) with Euler(pitch, yaw, roll). Unity conventions:
        /// +pitch tips local up toward +Z (so "tilted back" plates use negative
        /// pitch); +roll tips local up toward -X (so a top splayed outward on
        /// side s uses -s*deg, a bottom flared outward uses +s*deg).
        /// </summary>
        static Matrix4x4 At(float x, float y, float z, float pitchDeg, float yawDeg, float rollDeg) =>
            Matrix4x4.TRS(new Vector3(x, y, z),
                          Quaternion.Euler(pitchDeg, yawDeg, rollDeg), Vector3.one);
    }
}
