using UnityEditor;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Standalone, modular reference build for the four-vane jetpack concept. This
    /// deliberately does not touch the live Player prefab: each numbered piece can
    /// be judged, replaced by a Blender mesh, or reused as a mounting standard first.
    /// </summary>
    internal static class ReferenceJetpackForge
    {
        const string MeshDir = "Assets/Meshes/JetpackReference/";
        const string PrefabPath =
            "Assets/Resources/Prefabs/Jetpack/JetpackReferencePrototype.prefab";
        const string VanePrefabPath =
            "Assets/Resources/Prefabs/Jetpack/JetpackReferenceVane.prefab";
        const string ArmorMaterialPath =
            "Assets/Materials/M_JetpackReferenceArmor.mat";

        static Material _armor;
        static Material _trim;
        static Material _mechanical;
        static Material _glow;

        [MenuItem("Let Gravity Wait/Frame Flight/Reference Prototype/Forge Piece 1 - Chassis")]
        internal static void RunPiece1()
        {
            LoadMaterials();

            Mesh armorMesh = SaveMesh("jetpack_reference_chassis_armor",
                BuildArmorMesh());
            Mesh trimMesh = SaveMesh("jetpack_reference_chassis_trim",
                BuildTrimMesh());
            Mesh mechanicalMesh = SaveMesh("jetpack_reference_chassis_mechanical",
                BuildMechanicalMesh());
            Mesh recessMesh = SaveMesh("jetpack_reference_chassis_recesses",
                BuildRecessMesh());
            Mesh glowMesh = SaveMesh("jetpack_reference_chassis_glow",
                BuildGlowMesh());
            Mesh socketMechanical = SaveMesh("jetpack_reference_socket_mechanical",
                BuildSocketMechanicalMesh());
            Mesh socketTrim = SaveMesh("jetpack_reference_socket_trim",
                BuildSocketTrimMesh());

            var root = new GameObject("JetpackReferencePrototype");
            root.SetActive(false);

            // The concept's central pack is noticeably wider and shorter than the
            // first blockout. Keeping that correction on one parent preserves the
            // authored details while giving us a clean proportion control.
            var chassisCore = new GameObject("ChassisCore");
            chassisCore.transform.SetParent(root.transform, false);
            chassisCore.transform.localScale = new Vector3(1f, 0.78f, 1f);

            AddPart(chassisCore.transform, "MechanicalFrame", mechanicalMesh, _mechanical);
            AddPart(chassisCore.transform, "ArmorShell", armorMesh, _armor);
            AddPart(chassisCore.transform, "ArmorTrim", trimMesh, _trim);
            AddPart(chassisCore.transform, "RecessesAndVents", recessMesh, _mechanical);
            AddPart(chassisCore.transform, "DisplayAndStatusGlow", glowMesh, _glow);

            CreateSocket(root.transform, "Socket_UL", new Vector3(-0.245f, 0.160f, -0.035f),
                socketMechanical, socketTrim);
            CreateSocket(root.transform, "Socket_UR", new Vector3(0.245f, 0.160f, -0.035f),
                socketMechanical, socketTrim);
            CreateSocket(root.transform, "Socket_LL", new Vector3(-0.235f, -0.160f, -0.035f),
                socketMechanical, socketTrim);
            CreateSocket(root.transform, "Socket_LR", new Vector3(0.235f, -0.160f, -0.035f),
                socketMechanical, socketTrim);

            root.SetActive(true);
            Forge.EnsureFolder("Assets/Resources/Prefabs/Jetpack");
            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            Object.DestroyImmediate(root);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Debug.Log("[Jetpack Reference] Piece 1 forged: central chassis + four modular sockets. " +
                      "The live Player prefab was not modified.");
            Forge.Ok(PrefabPath);
        }

        [MenuItem("Let Gravity Wait/Frame Flight/Reference Prototype/Forge Piece 2 - Prototype Vane")]
        internal static void RunPiece2()
        {
            // Piece 2 is deterministic and always starts from the clean Piece 1
            // chassis. That makes iteration safe while the vane silhouette changes.
            RunPiece1();

            Mesh mechanicalMesh = SaveMesh("jetpack_reference_vane_yoke",
                BuildVaneMechanicalMesh());
            Mesh armorMesh = SaveMesh("jetpack_reference_vane_primary_armor",
                BuildVaneArmorMesh());
            Mesh panelMesh = SaveMesh("jetpack_reference_vane_primary_panels",
                BuildVanePanelMesh());
            Mesh detailMesh = SaveMesh("jetpack_reference_vane_primary_details",
                BuildVaneDetailMesh());
            Mesh trimMesh = SaveMesh("jetpack_reference_vane_primary_trim",
                BuildVaneTrimMesh());
            Mesh glowMesh = SaveMesh("jetpack_reference_vane_primary_glow",
                BuildVaneGlowMesh());
            Mesh secondaryMesh = SaveMesh("jetpack_reference_vane_secondary_lance",
                BuildVaneSecondaryMesh());
            Mesh secondaryPanelMesh = SaveMesh("jetpack_reference_vane_secondary_panels",
                BuildVaneSecondaryPanelMesh());
            Mesh secondaryTrimMesh = SaveMesh("jetpack_reference_vane_secondary_trim",
                BuildVaneSecondaryTrimMesh());

            var vaneRoot = new GameObject("JetpackReferenceVane");
            AddPart(vaneRoot.transform, "ArticulatedYoke", mechanicalMesh, _mechanical);

            var primary = new GameObject("PrimaryVane");
            primary.transform.SetParent(vaneRoot.transform, false);
            primary.transform.localScale = new Vector3(1.25f, 1f, 1f);
            AddPart(primary.transform, "FacetedArmorShell", armorMesh, _armor);
            AddPart(primary.transform, "LayeredArmorPanels", panelMesh, _armor);
            AddPart(primary.transform, "CoolingVentsAndSeams", detailMesh, _mechanical);
            AddPart(primary.transform, "EdgeRailsAndFasteners", trimMesh, _trim);
            AddPart(primary.transform, "PrimaryStatusGlow", glowMesh, _glow);

            // The narrower outer blade is intentionally its own transform and mesh.
            // The pivot preserves the visibly separate two-stage construction while
            // the small Euler offsets create the compound bend in the reference.
            var secondary = new GameObject("SecondaryVanePivot");
            secondary.transform.SetParent(primary.transform, false);
            secondary.transform.localPosition = new Vector3(0.004f, 0.525f, 0.004f);
            secondary.transform.localRotation = Quaternion.Euler(-4f, 5f, 0f);
            AddPart(secondary.transform, "OuterBlade", secondaryMesh, _armor);
            AddPart(secondary.transform, "OuterBladeInsetPanels", secondaryPanelMesh, _mechanical);
            AddPart(secondary.transform, "OuterBladeEdgeHighlight", secondaryTrimMesh, _trim);

            var tipMount = new GameObject("VaneTip");
            tipMount.transform.SetParent(secondary.transform, false);
            tipMount.transform.localPosition = new Vector3(0f, 0.500f, 0f);

            PrefabUtility.SaveAsPrefabAsset(vaneRoot, VanePrefabPath);
            Object.DestroyImmediate(vaneRoot);

            GameObject chassis = PrefabUtility.LoadPrefabContents(PrefabPath);
            try
            {
                GameObject vanePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(VanePrefabPath);
                AttachVane(chassis.transform, vanePrefab, "Socket_UL", "Vane_UL",
                    new Vector3(5f, -6f, 42.5f), new Vector3(-5f, 5f, 0f), 1.20f);
                AttachVane(chassis.transform, vanePrefab, "Socket_UR", "Vane_UR",
                    new Vector3(5f, 6f, -42.5f), new Vector3(-5f, -5f, 0f), 1.20f);
                AttachVane(chassis.transform, vanePrefab, "Socket_LL", "Vane_LL",
                    new Vector3(-5f, -6f, 137.5f), new Vector3(5f, 5f, 0f), 1.20f);
                AttachVane(chassis.transform, vanePrefab, "Socket_LR", "Vane_LR",
                    new Vector3(-5f, 6f, -137.5f), new Vector3(5f, -5f, 0f), 1.20f);
                PrefabUtility.SaveAsPrefabAsset(chassis, PrefabPath);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(chassis);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[Jetpack Reference] Piece 2 forged: four Meshy-template two-stage vanes.");
            Forge.Ok(VanePrefabPath);
            Forge.Ok(PrefabPath);
        }

        static void LoadMaterials()
        {
            _trim = AssetDatabase.LoadAssetAtPath<Material>(
                "Assets/Materials/M_JetpackArmorTrim.mat");
            _mechanical = AssetDatabase.LoadAssetAtPath<Material>(
                "Assets/Materials/M_JetpackMechanical.mat");
            _glow = AssetDatabase.LoadAssetAtPath<Material>(
                "Assets/Materials/M_Emissive_Alpha.mat");

            if (_trim == null || _mechanical == null || _glow == null)
                throw new System.InvalidOperationException(
                    "Reference jetpack requires the forged jetpack and emissive materials.");

            var armor = new Material(_trim) { name = "M_JetpackReferenceArmor" };
            armor.SetColor("_BaseColor", new Color(0.12f, 0.18f, 0.27f, 1f));
            armor.SetFloat("_Metallic", 0.78f);
            armor.SetFloat("_Smoothness", 0.34f);
            armor.enableInstancing = true;
            _armor = Forge.CreateAsset(armor, ArmorMaterialPath);
        }

        static MeshBuilder BuildArmorMesh()
        {
            var b = new MeshBuilder();

            // Three tapered volumes create the faceted, compact backpack silhouette.
            b.TrapezoidPrism(At(0f, -0.285f, 0f),
                new Vector2(0.235f, 0.125f), new Vector2(0.315f, 0.165f), 0.115f);
            b.TrapezoidPrism(At(0f, -0.170f, 0f),
                new Vector2(0.315f, 0.165f), new Vector2(0.345f, 0.155f), 0.340f);
            b.TrapezoidPrism(At(0f, 0.170f, 0f),
                new Vector2(0.345f, 0.155f), new Vector2(0.245f, 0.125f), 0.115f);

            // Rear-facing layered plates. Breaking this into panels creates readable
            // manufacturing seams without textures or dense topology.
            b.ChamferBox(At(0f, 0.185f, -0.092f),
                new Vector3(0.205f, 0.125f, 0.024f), 0.018f);
            b.ChamferBox(At(0f, -0.015f, -0.097f),
                new Vector3(0.205f, 0.205f, 0.026f), 0.020f);
            b.ChamferBox(At(0f, -0.210f, -0.090f),
                new Vector3(0.190f, 0.112f, 0.022f), 0.017f);

            for (int side = -1; side <= 1; side += 2)
            {
                b.ChamferBox(At(side * 0.128f, 0.105f, -0.091f,
                        0f, 0f, side * 8f),
                    new Vector3(0.090f, 0.150f, 0.024f), 0.015f);
                b.ChamferBox(At(side * 0.125f, -0.115f, -0.090f,
                        0f, 0f, -side * 7f),
                    new Vector3(0.088f, 0.135f, 0.022f), 0.014f);
            }
            return b;
        }

        static MeshBuilder BuildTrimMesh()
        {
            var b = new MeshBuilder();

            b.ChamferBox(At(0f, 0.278f, -0.010f),
                new Vector3(0.205f, 0.046f, 0.135f), 0.012f);
            b.ChamferBox(At(0f, -0.278f, -0.005f),
                new Vector3(0.188f, 0.042f, 0.125f), 0.011f);
            b.ChamferBox(At(0f, -0.010f, -0.117f),
                new Vector3(0.058f, 0.155f, 0.022f), 0.010f);

            // Four diagonal face braces echo the attachment geometry while leaving
            // a clear central service panel.
            for (int ySide = -1; ySide <= 1; ySide += 2)
            for (int xSide = -1; xSide <= 1; xSide += 2)
                b.ChamferBox(At(xSide * 0.102f, ySide * 0.190f, -0.116f,
                        0f, 0f, xSide * ySide * 24f),
                    new Vector3(0.028f, 0.102f, 0.018f), 0.006f);

            // Edge rails provide the metallic highlight line visible in the concept.
            for (int side = -1; side <= 1; side += 2)
                b.ChamferBox(At(side * 0.174f, 0f, -0.015f),
                    new Vector3(0.027f, 0.370f, 0.112f), 0.006f);
            return b;
        }

        static MeshBuilder BuildMechanicalMesh()
        {
            var b = new MeshBuilder();

            // The dark carrier remains visible around the armor shell as a structural
            // perimeter, avoiding the "single extruded box" appearance.
            b.ChamferBox(At(0f, 0f, 0.025f),
                new Vector3(0.395f, 0.535f, 0.105f), 0.020f);
            b.ChamferBox(At(0f, 0f, -0.055f),
                new Vector3(0.110f, 0.455f, 0.058f), 0.014f);

            Vector3[] socketPositions =
            {
                new Vector3(-0.245f, 0.205f, -0.035f),
                new Vector3( 0.245f, 0.205f, -0.035f),
                new Vector3(-0.235f,-0.205f, -0.035f),
                new Vector3( 0.235f,-0.205f, -0.035f),
            };
            foreach (Vector3 socket in socketPositions)
            {
                Vector3 inner = new Vector3(Mathf.Sign(socket.x) * 0.155f,
                    socket.y * 0.82f, -0.035f);
                AddRod(b, inner, socket, 0.027f, 8);
                AddRod(b, inner + Vector3.up * Mathf.Sign(socket.y) * 0.035f,
                    socket + Vector3.up * Mathf.Sign(socket.y) * 0.018f, 0.012f, 8);
            }

            // Mirrored hydraulic lines and side receiver blocks.
            for (int side = -1; side <= 1; side += 2)
            {
                AddRod(b, new Vector3(side * 0.158f, 0.130f, -0.085f),
                    new Vector3(side * 0.196f, 0.055f, -0.090f), 0.010f, 8);
                AddRod(b, new Vector3(side * 0.158f, -0.130f, -0.085f),
                    new Vector3(side * 0.196f, -0.055f, -0.090f), 0.010f, 8);
                b.ChamferBox(At(side * 0.195f, 0f, -0.045f),
                    new Vector3(0.042f, 0.105f, 0.075f), 0.008f);
            }
            return b;
        }

        static MeshBuilder BuildRecessMesh()
        {
            var b = new MeshBuilder();

            // Screen bezel and lower maintenance cavity.
            b.ChamferBox(At(0f, 0.188f, -0.113f),
                new Vector3(0.122f, 0.067f, 0.020f), 0.012f);
            b.ChamferBox(At(0f, -0.024f, -0.128f),
                new Vector3(0.132f, 0.126f, 0.020f), 0.014f);
            b.ChamferBox(At(0f, -0.210f, -0.112f),
                new Vector3(0.105f, 0.057f, 0.018f), 0.009f);

            // Cooling slots and visible fasteners are intentionally separate geometry
            // so a future Blender replacement can bake them or preserve them as parts.
            for (int side = -1; side <= 1; side += 2)
            {
                for (int i = 0; i < 4; i++)
                    b.ChamferBox(At(side * 0.120f, 0.055f - i * 0.035f, -0.127f,
                            0f, 0f, side * 8f),
                        new Vector3(0.050f, 0.012f, 0.012f), 0.003f);

                foreach (float y in new[] { 0.235f, 0.100f, -0.105f, -0.235f })
                    b.Cylinder(At(side * 0.122f, y, -0.132f, 90f, 0f, 0f),
                        0.008f, 0.012f, 6, true);
            }

            // Horizontal ribs in the exposed central service channel.
            for (int i = 0; i < 3; i++)
                b.ChamferBox(At(0f, -0.065f + i * 0.035f, -0.141f),
                    new Vector3(0.091f, 0.012f, 0.012f), 0.003f);
            return b;
        }

        static MeshBuilder BuildGlowMesh()
        {
            var b = new MeshBuilder();
            b.ChamferBox(At(0f, 0.188f, -0.127f),
                new Vector3(0.085f, 0.036f, 0.008f), 0.006f);

            // Small bars read as instrumentation rather than decorative neon.
            for (int i = -2; i <= 2; i++)
                b.Box(At(i * 0.014f, 0.188f, -0.133f),
                    new Vector3(0.007f, 0.022f, 0.006f));
            for (int side = -1; side <= 1; side += 2)
                b.ChamferBox(At(side * 0.152f, -0.205f, -0.116f),
                    new Vector3(0.028f, 0.008f, 0.008f), 0.002f);
            return b;
        }

        static MeshBuilder BuildSocketMechanicalMesh()
        {
            var b = new MeshBuilder();
            Matrix4x4 faceRear = At(0f, 0f, -0.030f, 90f, 0f, 0f);
            b.Cylinder(faceRear, 0.057f, 0.052f, 12, true);
            b.Torus(At(0f, 0f, -0.060f, 90f, 0f, 0f),
                0.057f, 0.010f, 12, 6);
            b.Cylinder(At(0f, 0f, -0.071f, 90f, 0f, 0f),
                0.024f, 0.065f, 10, true);
            return b;
        }

        static MeshBuilder BuildSocketTrimMesh()
        {
            var b = new MeshBuilder();
            b.Torus(At(0f, 0f, -0.088f, 90f, 0f, 0f),
                0.038f, 0.006f, 12, 5);
            for (int i = 0; i < 6; i++)
            {
                float angle = i * Mathf.PI / 3f;
                b.Cylinder(At(Mathf.Cos(angle) * 0.043f,
                        Mathf.Sin(angle) * 0.043f, -0.096f, 90f, 0f, 0f),
                    0.0045f, 0.010f, 6, true);
            }
            return b;
        }

        static MeshBuilder BuildVaneMechanicalMesh()
        {
            var b = new MeshBuilder();

            // Concentric knuckle and forked yoke keep the vane credible as a moving
            // assembly instead of letting the blade intersect the chassis socket.
            b.Cylinder(At(0f, 0f, 0f, 90f, 0f, 0f), 0.046f, 0.058f, 12, true);
            b.Torus(At(0f, 0f, -0.034f, 90f, 0f, 0f),
                0.047f, 0.008f, 12, 5);
            AddRod(b, new Vector3(-0.035f, 0.018f, 0f),
                new Vector3(-0.050f, 0.115f, 0f), 0.014f, 8);
            AddRod(b, new Vector3(0.035f, 0.018f, 0f),
                new Vector3(0.050f, 0.115f, 0f), 0.014f, 8);

            // Internal spar remains visible through the vent gaps and terminates at
            // the separate secondary-vane pivot.
            b.LoftRolledEnds(new[]
                {
                    new Vector3(0f, 0.055f, 0.010f),
                    new Vector3(0f, 0.180f, 0.006f),
                    new Vector3(-0.004f, 0.355f, 0.001f),
                    new Vector3(0.004f, 0.525f, 0.004f),
                },
                MeshBuilder.SuperEllipsePoints(8, 0.050f, 0.025f, 3.4f),
                0.006f,
                new[] { 0.60f, 1.0f, 0.80f, 0.30f },
                new[] { 0.80f, 1.0f, 0.78f, 0.40f });

            // Paired actuator barrels bridge the joint into the loaded blade root.
            AddRod(b, new Vector3(-0.024f, 0.030f, 0.027f),
                new Vector3(-0.040f, 0.145f, 0.022f), 0.008f, 8);
            AddRod(b, new Vector3(0.024f, 0.030f, 0.027f),
                new Vector3(0.040f, 0.145f, 0.022f), 0.008f, 8);
            return b;
        }

        static MeshBuilder BuildVaneArmorMesh()
        {
            var b = new MeshBuilder();

            // This is only the broad primary control surface. It bends laterally and
            // in depth before terminating at the secondary-vane pivot.
            b.LoftRolledEnds(new[]
                {
                    new Vector3(0f, 0.070f, 0f),
                    new Vector3(0f, 0.150f, -0.004f),
                    new Vector3(-0.008f, 0.275f, -0.010f),
                    new Vector3(-0.003f, 0.410f, -0.004f),
                    new Vector3(0.004f, 0.525f, 0.004f),
                },
                MeshBuilder.SuperEllipsePoints(12, 0.094f, 0.033f, 4.2f),
                0.009f,
                new[] { 0.34f, 0.72f, 1.0f, 0.78f, 0.36f },
                new[] { 0.65f, 0.90f, 1.0f, 0.83f, 0.44f },
                new[] { 0f, -3f, -7f, -2f, 5f });
            return b;
        }

        static MeshBuilder BuildVanePanelMesh()
        {
            var b = new MeshBuilder();
            const float face = -0.038f;

            // Tapered plates sit slightly proud of the shell, creating real seams
            // and specular breaks before any normal-map or decal pass is added.
            b.TrapezoidPrism(At(0f, 0.105f, face),
                new Vector2(0.090f, 0.012f), new Vector2(0.160f, 0.015f), 0.145f);
            b.TrapezoidPrism(At(-0.003f, 0.260f, face - 0.002f),
                new Vector2(0.165f, 0.015f), new Vector2(0.125f, 0.013f), 0.165f);
            b.TrapezoidPrism(At(0.001f, 0.435f, face - 0.001f),
                new Vector2(0.110f, 0.012f), new Vector2(0.045f, 0.009f), 0.085f);
            return b;
        }

        static MeshBuilder BuildVaneDetailMesh()
        {
            var b = new MeshBuilder();
            const float rear = -0.047f;

            // Opposing vent banks expose the internal spar without perforating the
            // main collision silhouette. They can become baked cavities in Blender.
            for (int side = -1; side <= 1; side += 2)
            {
                for (int i = 0; i < 5; i++)
                    b.ChamferBox(At(side * (0.052f + i * 0.004f),
                            0.235f + i * 0.043f, rear, 0f, 0f, -side * 10f),
                        new Vector3(0.046f, 0.011f, 0.010f), 0.0025f);
            }

            // Panel separation bars are geometry now; later they can be replaced by
            // trim-sheet grooves if draw-call pressure matters.
            foreach (float y in new[] { 0.220f, 0.335f, 0.435f })
                b.ChamferBox(At(0f, y, rear),
                    new Vector3(Mathf.Lerp(0.155f, 0.055f, (y - 0.22f) / 0.25f),
                        0.008f, 0.009f), 0.002f);
            return b;
        }

        static MeshBuilder BuildVaneTrimMesh()
        {
            var b = new MeshBuilder();

            // Segmented edge rails follow the outer silhouette. Using rods here
            // provides round highlight lines at low cost and supports later rigging.
            Vector3[] left =
            {
                new Vector3(-0.035f, 0.095f, -0.038f),
                new Vector3(-0.082f, 0.220f, -0.042f),
                new Vector3(-0.078f, 0.345f, -0.038f),
                new Vector3(-0.050f, 0.445f, -0.028f),
                new Vector3(-0.016f, 0.520f, -0.010f),
            };
            for (int side = -1; side <= 1; side += 2)
            {
                for (int i = 0; i < left.Length - 1; i++)
                {
                    Vector3 a = left[i];
                    Vector3 c = left[i + 1];
                    a.x *= side;
                    c.x *= side;
                    AddRod(b, a, c, 0.0045f, 7);
                }

                foreach (float y in new[] { 0.165f, 0.300f, 0.430f })
                    b.Cylinder(At(side * Mathf.Lerp(0.065f, 0.030f, y / 0.52f),
                            y, -0.052f, 90f, 0f, 0f),
                        0.006f, 0.011f, 6, true);
            }

            b.Torus(At(0f, 0.087f, -0.051f, 90f, 0f, 0f),
                0.032f, 0.005f, 10, 5);
            return b;
        }

        static MeshBuilder BuildVaneGlowMesh()
        {
            var b = new MeshBuilder();
            b.ChamferBox(At(0f, 0.145f, -0.056f),
                new Vector3(0.052f, 0.008f, 0.007f), 0.002f);
            b.ChamferBox(At(0f, 0.405f, -0.043f),
                new Vector3(0.038f, 0.006f, 0.006f), 0.0015f);
            return b;
        }

        static MeshBuilder BuildVaneSecondaryMesh()
        {
            var b = new MeshBuilder();

            // Meshy's outer blade is much broader than the concept-image needle.
            // Keep it separate for articulation, but taper a substantial ferrule
            // through a shallow compound curve to the sharp outer point.
            b.LoftRolledEnds(new[]
                {
                    new Vector3(0f, 0f, 0f),
                    new Vector3(-0.003f, 0.060f, 0.002f),
                    new Vector3(-0.010f, 0.190f, 0.006f),
                    new Vector3(-0.007f, 0.360f, 0.005f),
                    new Vector3(0f, 0.500f, 0f),
                },
                MeshBuilder.SuperEllipsePoints(10, 0.082f, 0.024f, 3.8f),
                0.006f,
                new[] { 0.52f, 1.0f, 0.90f, 0.52f, 0.035f },
                new[] { 0.68f, 1.0f, 0.82f, 0.50f, 0.08f },
                new[] { 0f, 3f, 8f, 5f, 0f });

            // Distinct ferrule makes the two-piece construction unmistakable.
            b.ChamferBox(At(0f, 0.025f, 0f),
                new Vector3(0.105f, 0.055f, 0.030f), 0.008f);
            return b;
        }

        static MeshBuilder BuildVaneSecondaryPanelMesh()
        {
            var b = new MeshBuilder();
            const float face = -0.028f;

            // Three inexpensive raised plates break up the long outer surface in
            // the same places as the sculpted donor's panel fields. They remain
            // separate geometry so a Blender pass can replace them with baked seams.
            b.TrapezoidPrism(At(-0.003f, 0.105f, face, 0f, 0f, 2f),
                new Vector2(0.128f, 0.010f), new Vector2(0.142f, 0.011f), 0.135f);
            b.TrapezoidPrism(At(-0.006f, 0.255f, face - 0.002f, 0f, 0f, 3f),
                new Vector2(0.132f, 0.011f), new Vector2(0.088f, 0.009f), 0.160f);
            b.TrapezoidPrism(At(-0.004f, 0.405f, face - 0.001f, 0f, 0f, 2f),
                new Vector2(0.076f, 0.009f), new Vector2(0.018f, 0.006f), 0.105f);
            return b;
        }

        static MeshBuilder BuildVaneSecondaryTrimMesh()
        {
            var b = new MeshBuilder();
            AddRod(b, new Vector3(-0.042f, 0.035f, -0.020f),
                new Vector3(-0.026f, 0.250f, -0.013f), 0.0035f, 6);
            AddRod(b, new Vector3(-0.026f, 0.250f, -0.013f),
                new Vector3(-0.002f, 0.475f, -0.002f), 0.0025f, 6);
            b.Torus(At(0f, 0.024f, -0.015f, 90f, 0f, 0f),
                0.038f, 0.004f, 10, 4);
            return b;
        }

        static void CreateSocket(Transform parent, string name, Vector3 position,
            Mesh mechanicalMesh, Mesh trimMesh)
        {
            var socket = new GameObject(name);
            socket.transform.SetParent(parent, false);
            socket.transform.localPosition = position;

            // The reference uses compact bearings. Scale only their visible shells;
            // the mount itself remains full scale so vane length is unaffected.
            var visual = new GameObject("SocketVisual");
            visual.transform.SetParent(socket.transform, false);
            visual.transform.localScale = Vector3.one * 0.74f;
            AddPart(visual.transform, "Knuckle", mechanicalMesh, _mechanical);
            AddPart(visual.transform, "LockRingAndBolts", trimMesh, _trim);

            var mount = new GameObject("VaneMount");
            mount.transform.SetParent(socket.transform, false);
            mount.transform.localPosition = new Vector3(0f, 0f, -0.105f);
            mount.transform.localRotation = Quaternion.identity;
        }

        static void AttachVane(Transform chassis, GameObject vanePrefab,
            string socketName, string instanceName, Vector3 localEuler,
            Vector3 secondaryEuler, float secondaryExtension)
        {
            Transform mount = chassis.Find(socketName + "/VaneMount");
            if (mount == null)
                throw new System.InvalidOperationException(socketName + "/VaneMount is missing.");

            var instance = (GameObject)PrefabUtility.InstantiatePrefab(vanePrefab, mount);
            instance.name = instanceName;
            instance.transform.localPosition = Vector3.zero;
            instance.transform.localRotation = Quaternion.Euler(localEuler);
            instance.transform.localScale = Vector3.one;

            Transform secondary = instance.transform.Find("PrimaryVane/SecondaryVanePivot");
            if (secondary == null)
                throw new System.InvalidOperationException(instanceName + " secondary pivot is missing.");
            secondary.localRotation = Quaternion.Euler(secondaryEuler);
            secondary.localScale = new Vector3(1f, secondaryExtension, 1f);
        }

        static void AddPart(Transform parent, string name, Mesh mesh, Material material)
        {
            var part = new GameObject(name);
            part.transform.SetParent(parent, false);
            part.AddComponent<MeshFilter>().sharedMesh = mesh;
            part.AddComponent<MeshRenderer>().sharedMaterial = material;
        }

        static Mesh SaveMesh(string name, MeshBuilder builder) =>
            Forge.CreateAsset(builder.Build(name, 35f), MeshDir + name + ".asset");

        static Matrix4x4 At(float x, float y, float z,
            float pitch = 0f, float yaw = 0f, float roll = 0f) =>
            Matrix4x4.TRS(new Vector3(x, y, z),
                Quaternion.Euler(pitch, yaw, roll), Vector3.one);

        static void AddRod(MeshBuilder builder, Vector3 start, Vector3 end,
            float radius, int segments)
        {
            Vector3 direction = end - start;
            if (direction.sqrMagnitude < 0.000001f)
                return;
            builder.Cylinder(Matrix4x4.TRS((start + end) * 0.5f,
                    Quaternion.FromToRotation(Vector3.up, direction), Vector3.one),
                radius, direction.magnitude, segments, true);
        }
    }
}
