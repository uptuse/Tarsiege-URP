using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Crown Relay: a building-scale movement battlefield cut from
    /// one monumental mass. The historical class name is retained because ForgeReliquary
    /// is already a stable pipeline entry point; the emitted asset is a new Station type.
    ///
    /// Broadside supplies the spatial grammar (huge open volume, long speed halls,
    /// mutually visible elevations). Fable 5 supplies the discipline: no stacked
    /// storeys, no unsupported ramps, no blind maze, and no straight physical capture
    /// line. The objective beacon is visible from every main gate, while four solid
    /// prow blades split the final approach into diagonal choices.
    /// </summary>
    internal static class ReliquaryBaseForge
    {
        const string PrefabDir = "Assets/Prefabs/Buildings/";
        const string MeshDir = "Assets/Meshes/Buildings/CarvedBroadside/";
        const string MatDir = "Assets/Materials/CarvedBroadside/";
        // Generated texture data follows the project's existing Assets/Textures
        // policy; ForgeReliquary deterministically recreates it with the materials.
        const string TexDir = "Assets/Textures/Generated/CarvedBroadside/";

        internal const string PrefabName = "ForgeCarvedBroadside_Fable5";
        internal const string PrefabPath = PrefabDir + PrefabName + ".prefab";
        internal const string SceneInstanceName = "Crown Relay";

        // A plateau well clear of Alpha, Beta and Complex C. SceneForge seats the
        // monolithic plinth at the highest sample under the footprint.
        internal static readonly Vector2 Site = new Vector2(2300f, 700f);
        internal const float SiteYaw = 0f;
        internal const float FootprintHalfX = 230f;
        // The south-side roller loop reaches to z=-264 (centre -250, plus its
        // 12 m trough and shell). Keep the terrain seating sample honest about the
        // full authored footprint instead of treating the exterior route as scenery.
        internal const float FootprintHalfZ = 265f;

        const int SkiLayer = GameLayers.InteriorSkiable;
        const int BaseLayer = GameLayers.BaseObject;

        static Material _shell;
        static Material _interior;
        static Material _flow;
        static Material _undercroft;
        static Material _crown;
        static Material _objective;
        static Material _boost;
        static Material _hazard;

        internal static void Run()
        {
            Forge.EnsureFolder(PrefabDir.TrimEnd('/'));
            Forge.EnsureFolder(MeshDir.TrimEnd('/'));
            Forge.EnsureFolder(MatDir.TrimEnd('/'));
            Forge.EnsureFolder(TexDir.TrimEnd('/'));
            CreateSurfaceLanguage();
            Assemble();
            AssetDatabase.SaveAssets();
        }

        static void Assemble()
        {
            var root = new GameObject(PrefabName) { layer = BaseLayer };

            var architecture = new MeshBuilder(MeshUvMode.WorldAligned);
            BuildMonolith(architecture);
            Mesh architectureMesh = Save(architecture, "CarvedBroadside_Monolith", 52f);
            AddMeshPair(root.transform, "Monolith", architectureMesh, _shell, skiable: true);

            var terraces = new MeshBuilder(MeshUvMode.WorldAligned);
            BuildTerraces(terraces);
            Mesh terraceMesh = Save(terraces, "CarvedBroadside_SolidShoulders", 48f);
            AddMeshPair(root.transform, "Terraces", terraceMesh, _interior, skiable: true);

            var undercroft = new MeshBuilder(MeshUvMode.WorldAligned);
            BuildUndercroft(undercroft);
            Mesh undercroftMesh = Save(undercroft, "CarvedBroadside_LowerMass", 48f);
            AddMeshPair(root.transform, "Undercroft", undercroftMesh, _undercroft, skiable: true);

            Transform routeRoot = NewRoot("Movement_Routes", root.transform).transform;
            var carvedSupports = new MeshBuilder(MeshUvMode.WorldAligned);
            int routeCount = 0;
            int renderVerts = 0;
            int collisionVerts = 0;
            float worstSeam = 0f;
            foreach (SkiRouteBuilder.RouteSpec spec in RoutePlan())
            {
                ValidateReliquaryRadius(spec);
                SkiRouteBuilder.RouteMeshes built = SkiRouteBuilder.Build(spec);
                Material material = spec.name.Contains("Crown") ? _crown :
                    spec.name.Contains("Undercroft") ? _undercroft : _flow;
                EmitRoute(built, routeRoot, material);
                AddCarvedSupport(carvedSupports, spec, built);
                routeCount++;
                renderVerts += built.renderVertexCount;
                collisionVerts += built.collisionVertexCount;
                worstSeam = Mathf.Max(worstSeam, built.maxSeamDeg);
            }

            Mesh supportMesh = Save(carvedSupports, "CarvedBroadside_RouteMass", 48f);
            AddMeshPair(root.transform, "Carved_Route_Mass", supportMesh,
                _interior, skiable: true);

            BuildObjective(root.transform);
            BuildWayfinding(root.transform);
            BuildBoostPads(root.transform);
            BuildAnchors(root.transform);

            SetLayerRecursive(root, BaseLayer);
            foreach (MeshCollider mc in root.GetComponentsInChildren<MeshCollider>(true))
                mc.gameObject.layer = SkiLayer;
            foreach (GlueBoostPad pad in root.GetComponentsInChildren<GlueBoostPad>(true))
                SetLayerRecursive(pad.gameObject, 2); // triggers stay out of sim queries

            GameObject asset = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath, out bool ok);
            UnityEngine.Object.DestroyImmediate(root);
            if (!ok || asset == null)
                throw new InvalidOperationException("[ReliquaryBaseForge] Failed saving " + PrefabPath);

            Forge.Ok(PrefabPath + " (" + routeCount + " authored routes; " +
                     renderVerts + " render / " + collisionVerts +
                     " collision route vertices; worst seam " +
                     worstSeam.ToString("F1") + " degrees)");
        }

        // --------------------------------------------------------- spatial grammar

        static void BuildMonolith(MeshBuilder mb)
        {
            // One terrain-independent block. Everything above is understood as a cut
            // into this mass, not a collection of props placed on a slab.
            mb.ChamferBox(Matrix4x4.TRS(new Vector3(0f, -30f, 0f), Quaternion.identity,
                Vector3.one), new Vector3(448f, 60f, 368f), 22f);

            // The outer shell is built from eight giant piers so all four cardinal
            // gates are true cuts. Their tapered faces are the exterior ski terrain.
            AddPier(mb, new Vector3(-166f, 0f, -104f), 0f, 72f, 132f, 94f);
            AddPier(mb, new Vector3(-166f, 0f, 104f), 0f, 72f, 132f, 94f);
            AddPier(mb, new Vector3(166f, 0f, -104f), 0f, 72f, 132f, 94f);
            AddPier(mb, new Vector3(166f, 0f, 104f), 0f, 72f, 132f, 94f);
            AddPier(mb, new Vector3(-92f, 0f, -164f), 90f, 64f, 118f, 82f);
            AddPier(mb, new Vector3(92f, 0f, -164f), 90f, 64f, 118f, 82f);
            AddPier(mb, new Vector3(-92f, 0f, 164f), 90f, 64f, 118f, 82f);
            AddPier(mb, new Vector3(92f, 0f, 164f), 90f, 64f, 118f, 82f);

            // Four roof shoulders leave a 72 m longitudinal light slot. They make the
            // room indoor while the beacon and sky remain a constant compass.
            mb.TrapezoidPrism(Matrix4x4.TRS(new Vector3(-118f, 92f, -86f),
                Quaternion.identity, Vector3.one), new Vector2(150f, 172f),
                new Vector2(134f, 160f), 18f);
            mb.TrapezoidPrism(Matrix4x4.TRS(new Vector3(-118f, 92f, 86f),
                Quaternion.identity, Vector3.one), new Vector2(150f, 172f),
                new Vector2(134f, 160f), 18f);
            mb.TrapezoidPrism(Matrix4x4.TRS(new Vector3(118f, 92f, -86f),
                Quaternion.identity, Vector3.one), new Vector2(150f, 172f),
                new Vector2(134f, 160f), 18f);
            mb.TrapezoidPrism(Matrix4x4.TRS(new Vector3(118f, 92f, 86f),
                Quaternion.identity, Vector3.one), new Vector2(150f, 172f),
                new Vector2(134f, 160f), 18f);
        }

        static void AddPier(MeshBuilder mb, Vector3 basePosition, float yaw,
            float width, float length, float height)
        {
            Matrix4x4 m = Matrix4x4.TRS(basePosition,
                Quaternion.Euler(0f, yaw, 0f), Vector3.one);
            mb.TrapezoidPrism(m, new Vector2(width, length),
                new Vector2(width - 18f, length - 14f), height);
        }

        static void BuildTerraces(MeshBuilder mb)
        {
            // The +24 m shoulders are not slabs. These four long tapered blocks are
            // the building itself; channels are cut across their top faces. The side
            // gates pass between the north and south blocks, keeping the whole room
            // visually open.
            for (int side = -1; side <= 1; side += 2)
            for (int end = -1; end <= 1; end += 2)
            {
                Vector3 p = new Vector3(side * 126f, 0f, end * 82f);
                mb.TrapezoidPrism(Matrix4x4.TRS(p, Quaternion.identity, Vector3.one),
                    new Vector2(92f, 132f), new Vector2(66f, 112f), 24f);
            }

            // Four radial prow blades are the final, local piece of tactical
            // complexity. Every cardinal sightline reaches the beacon above them;
            // every physical line is split into one of the four diagonal doors.
            for (int q = 0; q < 4; q++)
            {
                Quaternion rot = Quaternion.Euler(0f, q * 90f, 0f);
                Vector3 p = rot * new Vector3(0f, 0f, -26f);
                mb.TrapezoidPrism(Matrix4x4.TRS(p, rot, Vector3.one),
                    new Vector2(34f, 66f), new Vector2(22f, 47f), 25f);
            }

            // Paired cover fins grow from the shoulder masses. They hide a body but
            // never the objective beacon or the opposite side of the chamber.
            for (int side = -1; side <= 1; side += 2)
            for (int end = -1; end <= 1; end += 2)
            {
                Vector3 p = new Vector3(side * 112f, 24f, end * 86f);
                mb.TrapezoidPrism(Matrix4x4.TRS(p,
                    Quaternion.Euler(0f, side * end * 18f, 0f), Vector3.one),
                    new Vector2(12f, 36f), new Vector2(7f, 27f), 10f);
            }
        }

        static void BuildUndercroft(MeshBuilder mb)
        {
            // A broad pan beneath the heart gives the bowl real depth while remaining
            // one room. Its tapered banks are solid and rise into the shoulder roots.
            mb.TrapezoidPrism(Matrix4x4.TRS(new Vector3(0f, -12f, 0f),
                Quaternion.identity, Vector3.one), new Vector2(240f, 214f),
                new Vector2(196f, 174f), 12f);

            // Gate tongues carry the exterior grade into the monolith. Their chamfer
            // radius is architectural scale, so even the entrance thresholds invite
            // skiing instead of behaving like door-frame collision traps.
            for (int q = 0; q < 4; q++)
            {
                Quaternion rot = Quaternion.Euler(0f, q * 90f, 0f);
                Vector3 center = rot * new Vector3(0f, -4f, -184f);
                mb.ChamferBox(Matrix4x4.TRS(center, rot, Vector3.one),
                    new Vector3(46f, 8f, 82f), 9f);
            }
        }

        static IEnumerable<SkiRouteBuilder.RouteSpec> RoutePlan()
        {
            // The heart is the only true low point. Every route can be understood in
            // relation to this bowl, so exploration never becomes disorientation.
            yield return new SkiRouteBuilder.RouteSpec
            {
                name = "CarvedBroadside_ObjectiveBowl",
                primitive = RoutePrimitive.Bowl,
                center = new Vector3(0f, 0f, 0f),
                bowlRadius = 72f,
                bowlDepth = 18f,
                bowlFillet = 16f,
                bowlLip = 3f,
                thickness = 1.6f,
                renderSegments = 64,
                collisionSegments = 28,
            };

            // Four architecture-scale halls accelerate toward the shared battlefield.
            // They release at the bowl perimeter; the solid prow owns the final split.
            foreach (SkiRouteBuilder.RouteSpec approach in PrimaryApproaches())
                yield return approach;

            // Roller-coaster-scale exterior looping ramp across the south face. The 30 m
            // centreline radius gives the upright capsule a very generous vertical
            // turn, while the 24 m trough keeps a 12 m lateral fillet everywhere —
            // exactly the production minimum validated below. A literal 360-degree
            // return makes this deep U-trough overlap its own entry near the bottom
            // (thin coaster rails can merge there; a 15 m-deep ski corridor cannot),
            // so the final 45 degrees remain open as a momentum-preserving launch. Long flat leads make
            // the feature readable, give the player room to enter glue above 8 m/s,
            // and preserve a clean momentum exit after the crown.
            yield return new SkiRouteBuilder.RouteSpec
            {
                name = "CarvedBroadside_Exterior_WallLoop",
                primitive = RoutePrimitive.WallLoop,
                center = new Vector3(0f, 50f, -250f),
                radius = 30f,
                startDeg = -90f,
                sweepDeg = -315f,
                loopNormal = Vector3.forward,
                leadIn = new[]
                {
                    new Vector3(150f, 20f, -250f),
                    new Vector3(110f, 20f, -250f),
                    new Vector3(70f, 20f, -250f),
                    new Vector3(40f, 20f, -250f),
                },
                width = 24f,
                wallExtra = 3f,
                thickness = 1.8f,
                renderSegments = 36,
                collisionSegments = 18,
                smoothPasses = 2,
            };

            // Broadside's long halls become two low speed canyons and two mutually
            // visible shoulder bands. They are long enough to matter at 100+ mph.
            yield return LongChannel("CarvedBroadside_Lower_West", -112f, 5f, 150f, 40f);
            yield return LongChannel("CarvedBroadside_Lower_East", 112f, 5f, 150f, 40f);
            yield return LongChannel("CarvedBroadside_Shoulder_West", -132f, 36f, 145f, 40f);
            yield return LongChannel("CarvedBroadside_Shoulder_East", 132f, 36f, 145f, 40f);
            yield return LongChannel("CarvedBroadside_Crown_West", -166f, 52f, 125f, 36f);
            yield return LongChannel("CarvedBroadside_Crown_East", 166f, 52f, 125f, 36f);

            // Four broad S-ramps move between the open bands. Thick support lofts are
            // generated from these exact splines below, so none reads as a floating
            // skate-park ramp.
            yield return Ascent("SouthWest", new Vector3(-74f, 3f, -132f),
                new Vector3(-132f, 36f, -72f));
            yield return Ascent("SouthEast", new Vector3(74f, 3f, -132f),
                new Vector3(132f, 36f, -72f));
            yield return Ascent("NorthWest", new Vector3(-74f, 3f, 132f),
                new Vector3(-132f, 36f, 72f));
            yield return Ascent("NorthEast", new Vector3(74f, 3f, 132f),
                new Vector3(132f, 36f, 72f));

            // High breaches arrive on the crown instead of bypassing the encounter.
            yield return Breach("NorthWest", new Vector3(-50f, 52f, 206f),
                new Vector3(-166f, 52f, 116f));
            yield return Breach("NorthEast", new Vector3(50f, 52f, 206f),
                new Vector3(166f, 52f, 116f));
            yield return Breach("SouthWest", new Vector3(-50f, 52f, -206f),
                new Vector3(-166f, 52f, -116f));
            yield return Breach("SouthEast", new Vector3(50f, 52f, -206f),
                new Vector3(166f, 52f, -116f));

            // Landmark wall transfers are cut into the inner pier faces.
            yield return Quarter("CarvedBroadside_Wall_NorthWest",
                new Vector3(-102f, 5f, 118f), new Vector3(-142f, 5f, 118f), 1);
            yield return Quarter("CarvedBroadside_Wall_NorthEast",
                new Vector3(102f, 5f, 118f), new Vector3(142f, 5f, 118f), -1);
            yield return Quarter("CarvedBroadside_Wall_SouthWest",
                new Vector3(-102f, 5f, -118f), new Vector3(-142f, 5f, -118f), 1);
            yield return Quarter("CarvedBroadside_Wall_SouthEast",
                new Vector3(102f, 5f, -118f), new Vector3(142f, 5f, -118f), -1);
        }

        static IEnumerable<SkiRouteBuilder.RouteSpec> PrimaryApproaches()
        {
            for (int q = 0; q < 4; q++)
            {
                Quaternion rot = Quaternion.Euler(0f, q * 90f, 0f);
                Vector3[] local =
                {
                    new Vector3(0f, 0f, -224f),
                    new Vector3(0f, 1f, -190f),
                    new Vector3(0f, 2f, -165f),
                    new Vector3(0f, 0f, -143f),
                    new Vector3(0f, -2f, -122f),
                };
                for (int i = 0; i < local.Length; i++) local[i] = rot * local[i];
                yield return Channel("CarvedBroadside_Approach_" + q,
                    local, 44f, 3f, 20f);
            }
        }

        static SkiRouteBuilder.RouteSpec LongChannel(string name, float x, float y,
            float halfLength, float width)
        {
            return Channel(name, new[]
            {
                new Vector3(x, y, -halfLength),
                new Vector3(x * .98f, y - 1f, -halfLength * .35f),
                new Vector3(x * .98f, y - 1f, halfLength * .35f),
                new Vector3(x, y, halfLength),
            }, width, 3f, width - 24f);
        }

        static SkiRouteBuilder.RouteSpec Ascent(string suffix, Vector3 low, Vector3 high)
        {
            Vector3 delta = high - low;
            return Channel("CarvedBroadside_Ascent_" + suffix, new[]
            {
                low,
                low + delta * .28f + new Vector3(Mathf.Sign(high.x) * 8f, -1f, 0f),
                low + delta * .68f + new Vector3(Mathf.Sign(high.x) * 5f, 2f, 0f),
                high,
            }, 36f, 3f, 12f);
        }

        static SkiRouteBuilder.RouteSpec Breach(string suffix, Vector3 outside, Vector3 inside)
        {
            Vector3 delta = inside - outside;
            return Channel("CarvedBroadside_Crown_Breach_" + suffix, new[]
            {
                outside,
                outside + delta * .25f,
                outside + delta * .62f + Vector3.down * 2f,
                inside,
            }, 36f, 3f, 12f);
        }

        static SkiRouteBuilder.RouteSpec Channel(string name, Vector3[] points,
            float width, float wallExtra, float flatWidth = 0f)
        {
            return new SkiRouteBuilder.RouteSpec
            {
                name = name,
                primitive = RoutePrimitive.HalfPipe,
                controlPoints = points,
                width = width,
                wallExtra = wallExtra,
                flatWidth = flatWidth,
                thickness = 1.6f,
                renderSegments = 30,
                collisionSegments = 14,
                smoothPasses = 5,
            };
        }

        static SkiRouteBuilder.RouteSpec Quarter(string name, Vector3 a, Vector3 b, int side)
        {
            return new SkiRouteBuilder.RouteSpec
            {
                name = name,
                primitive = RoutePrimitive.QuarterPipe,
                controlPoints = new[] { a, b },
                controlPointsArePolyline = true,
                width = 14f,
                side = side,
                wallExtra = 7f,
                thickness = 1.5f,
                renderSegments = 28,
                collisionSegments = 14,
                smoothPasses = 0,
            };
        }

        static void AddCarvedSupport(MeshBuilder supports,
            SkiRouteBuilder.RouteSpec spec, SkiRouteBuilder.RouteMeshes built)
        {
            if (spec.primitive == RoutePrimitive.Bowl ||
                spec.name.Contains("Approach") || spec.name.Contains("Lower") ||
                spec.name.Contains("Wall"))
                return;

            float depth = spec.name.Contains("Breach") ? 18f :
                spec.name.Contains("Crown") ? 12f :
                spec.name.Contains("Shoulder") ? 2f : 18f;
            float halfTop = spec.width * .5f + 2f;
            float halfBottom = halfTop + 7f;
            Vector2[] solidProfile =
            {
                new Vector2(-halfBottom, -depth),
                new Vector2(halfBottom, -depth),
                new Vector2(halfTop, -1.4f),
                new Vector2(-halfTop, -1.4f),
            };
            supports.Loft(built.spine, solidProfile, null, null, null, true);
        }

        static void ValidateReliquaryRadius(SkiRouteBuilder.RouteSpec spec)
        {
            float radius = float.MaxValue;
            if (spec.primitive == RoutePrimitive.HalfPipe)
                radius = spec.flatWidth > 0f
                    ? (spec.width - spec.flatWidth) * .5f
                    : spec.width * .5f;
            else if (spec.primitive == RoutePrimitive.Tube ||
                spec.primitive == RoutePrimitive.WallLoop)
                radius = spec.width * .5f;
            else if (spec.primitive == RoutePrimitive.QuarterPipe)
                radius = spec.width;
            else if (spec.primitive == RoutePrimitive.Bowl)
                radius = spec.bowlFillet;
            if (radius < 12f)
                throw new InvalidOperationException("[Reliquary] " + spec.name +
                    " has a " + radius + " m ride transition; production minimum is 12 m.");
        }

        // -------------------------------------------------------- objective / cues

        static void BuildObjective(Transform root)
        {
            var solid = new MeshBuilder(MeshUvMode.WorldAligned);
            Vector2[] pedestal =
            {
                new Vector2(0f, 0f), new Vector2(11f, 0f),
                new Vector2(14f, 3f), new Vector2(14f, 6f),
                new Vector2(9f, 10f), new Vector2(6f, 16f),
                new Vector2(3f, 20f), new Vector2(0f, 21f),
            };
            solid.Lathe(Matrix4x4.TRS(new Vector3(0f, -18f, 0f),
                Quaternion.identity, Vector3.one), pedestal, 48);
            Mesh pedestalMesh = Save(solid, "CarvedBroadside_ObjectivePedestal", 48f);
            AddMeshPair(root, "Objective_Pedestal", pedestalMesh, _objective, skiable: true);

            var halo = new MeshBuilder();
            halo.Torus(Matrix4x4.TRS(new Vector3(0f, 43f, 0f), Quaternion.identity,
                Vector3.one), 15f, 1.15f, 56, 10);
            halo.Torus(Matrix4x4.TRS(new Vector3(0f, 43f, 0f),
                Quaternion.Euler(90f, 0f, 0f), Vector3.one), 11f, .62f, 48, 8);
            halo.Torus(Matrix4x4.TRS(new Vector3(0f, 43f, 0f),
                Quaternion.Euler(90f, 90f, 0f), Vector3.one), 11f, .62f, 48, 8);
            halo.Capsule(Matrix4x4.TRS(new Vector3(0f, 43f, 0f), Quaternion.identity,
                Vector3.one), 3f, 8f, 20, 5);
            Mesh haloMesh = Save(halo, "CarvedBroadside_ObjectiveHalo", 55f);
            AddRender(root, "Objective_Halo", haloMesh, _objective, false);
        }

        static void BuildWayfinding(Transform root)
        {
            var cues = new MeshBuilder();
            // Cyan seams describe circulation; amber seams identify the four diagonal
            // objective doors. Navigation is encoded on the surfaces, not on signs.
            cues.Torus(Matrix4x4.TRS(new Vector3(0f, -17.6f, 0f), Quaternion.identity,
                new Vector3(1.08f, 1f, .94f)), 47f, .32f, 96, 6);
            cues.Torus(Matrix4x4.TRS(new Vector3(0f, 24.4f, 0f), Quaternion.identity,
                new Vector3(1.18f, 1f, .9f)), 116f, .28f, 96, 6);
            Mesh cueMesh = Save(cues, "CarvedBroadside_WayfindingCyan", 55f);
            AddRender(root, "Wayfinding_Cyan", cueMesh, _objective, false);

            var hazard = new MeshBuilder();
            for (int q = 0; q < 4; q++)
            {
                Quaternion rot = Quaternion.Euler(0f, q * 90f + 45f, 0f);
                Vector3 p = rot * new Vector3(0f, -14.8f, -43f);
                hazard.ChamferBox(Matrix4x4.TRS(p, rot, Vector3.one),
                    new Vector3(20f, .25f, 1.2f), .2f);
            }
            Mesh hazardMesh = Save(hazard, "CarvedBroadside_ObjectiveDoors", 45f);
            AddRender(root, "Objective_Boundary", hazardMesh, _hazard, false);
        }

        static void BuildBoostPads(Transform root)
        {
            Transform pads = NewRoot("BoostPads_Amber", root).transform;
            AddBoost(pads, new Vector3(-12f, .25f, -184f), 0f, 18f);
            AddBoost(pads, new Vector3(12f, .25f, 184f), 180f, 18f);
            AddBoost(pads, new Vector3(184f, .25f, -12f), 90f, 18f);
            AddBoost(pads, new Vector3(-184f, .25f, 12f), -90f, 18f);
            AddBoost(pads, new Vector3(-112f, 5.25f, -108f), 0f, 16f);
            AddBoost(pads, new Vector3(112f, 5.25f, 108f), 180f, 16f);
            AddBoost(pads, new Vector3(-132f, 36.25f, 82f), 180f, 16f);
            AddBoost(pads, new Vector3(132f, 36.25f, -82f), 0f, 16f);
            // Run-up for the exterior loop. The boost only fires after
            // ski glue has latched, so it rewards a committed line rather than
            // pulling a walking player onto the structure.
            AddBoost(pads, new Vector3(105f, 20.25f, -250f), 0f, 22f);
        }

        static void AddBoost(Transform parent, Vector3 pos, float yaw, float width)
        {
            var pad = new GameObject("Boost_" + parent.childCount) { layer = 2 };
            pad.transform.SetParent(parent, false);
            pad.transform.SetLocalPositionAndRotation(pos, Quaternion.Euler(0f, yaw, 0f));
            var trigger = pad.AddComponent<BoxCollider>();
            trigger.isTrigger = true;
            trigger.size = new Vector3(width, 2.4f, 2.2f);
            trigger.center = Vector3.up * 1.2f;
            pad.AddComponent<GlueBoostPad>();

            var strip = GameObject.CreatePrimitive(PrimitiveType.Cube);
            UnityEngine.Object.DestroyImmediate(strip.GetComponent<Collider>());
            strip.name = "Amber_Flow_Bar";
            strip.transform.SetParent(pad.transform, false);
            strip.transform.localPosition = Vector3.up * .06f;
            strip.transform.localScale = new Vector3(width, .12f, 1.8f);
            strip.GetComponent<MeshRenderer>().sharedMaterial = _boost;
        }

        static void BuildAnchors(Transform root)
        {
            Transform anchors = NewRoot("Anchors", root).transform;
            Anchor(anchors, "Objective_Reliquary", new Vector3(0f, -15f, 0f));
            Anchor(anchors, "Camera_Hero_Entrance", new Vector3(0f, 30f, -212f));
            Anchor(anchors, "Camera_Hero_Heart", new Vector3(96f, 42f, -104f));
            Anchor(anchors, "Camera_Hero_Crown", new Vector3(-154f, 70f, 34f));
            Anchor(anchors, "Inventory_Reserved_North", new Vector3(88f, 6f, 106f));
            Anchor(anchors, "Inventory_Reserved_South", new Vector3(-88f, 6f, -106f));
            Anchor(anchors, "High_Breach_North", new Vector3(0f, 52f, 206f));
            Anchor(anchors, "High_Breach_South", new Vector3(0f, 52f, -206f));
            Anchor(anchors, "Exterior_Loop_East_Entry", new Vector3(150f, 20f, -250f));
            Anchor(anchors, "Exterior_Loop_Launch_Exit", new Vector3(21.21f, 28.79f, -250f));
            Anchor(anchors, "Camera_Hero_Exterior_Loop", new Vector3(0f, 62f, -302f));
        }

        static void Anchor(Transform parent, string name, Vector3 position)
        {
            GameObject go = NewRoot(name, parent);
            go.transform.localPosition = position;
        }

        // ------------------------------------------------------------- materials

        static void CreateSurfaceLanguage()
        {
            Texture2D chalk = CreatePattern("T_CarvedBroadside_Chalk",
                new Color(.78f, .81f, .84f), new Color(.91f, .92f, .91f), Pattern.Chalk);
            Texture2D graphite = CreatePattern("T_CarvedBroadside_Graphite",
                new Color(.075f, .105f, .14f), new Color(.16f, .21f, .27f), Pattern.Grid);
            Texture2D flow = CreatePattern("T_CarvedBroadside_Flow",
                new Color(.28f, .52f, .62f), new Color(.62f, .82f, .87f), Pattern.Flow);

            _shell = CreateLit("M_CarvedBroadside_Shell", chalk, Color.white, .10f, .31f, .22f);
            _interior = CreateLit("M_CarvedBroadside_Interior", graphite, Color.white, .18f, .35f, .55f);
            _flow = CreateLit("M_CarvedBroadside_Flow", flow,
                new Color(.68f, .88f, .94f), .12f, .43f, .48f);
            _undercroft = CreateLit("M_CarvedBroadside_Lower", graphite,
                new Color(.58f, .39f, .24f), .16f, .31f, .62f);
            _crown = CreateLit("M_CarvedBroadside_Crown", chalk,
                new Color(.88f, .90f, 1f), .16f, .46f, .28f);
            _objective = CreateEmissive("M_CarvedBroadside_Objective",
                new Color(1f, .57f, .12f), 6200f, .72f);
            _boost = CreateEmissive("M_CarvedBroadside_Boost",
                new Color(.18f, .86f, 1f), 6500f, .58f);
            _hazard = CreateEmissive("M_CarvedBroadside_Door",
                new Color(1f, .72f, .18f), 4200f, .42f);
        }

        enum Pattern { Chalk, Grid, Flow }

        static Texture2D CreatePattern(string name, Color low, Color high, Pattern pattern)
        {
            const int size = 128;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, true, false)
            {
                name = name,
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 4,
            };
            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float nx = x / (float)size;
                float ny = y / (float)size;
                float wave = .5f + .5f * Mathf.Sin(nx * Mathf.PI * 8f +
                    Mathf.Sin(ny * Mathf.PI * 4f) * .65f);
                float value;
                if (pattern == Pattern.Chalk)
                {
                    float mineral = Mathf.Sin((nx + ny) * Mathf.PI * 6f) * .5f + .5f;
                    value = .42f + wave * .17f + mineral * .16f;
                }
                else if (pattern == Pattern.Grid)
                {
                    float gx = Mathf.Min(x % 32, 32 - x % 32);
                    float gy = Mathf.Min(y % 32, 32 - y % 32);
                    float seam = Mathf.Min(gx, gy) < 1.2f ? 0f : 1f;
                    value = (.35f + wave * .35f) * (.62f + seam * .38f);
                }
                else
                {
                    float lane = Mathf.Abs(Mathf.Sin((nx * 2f + ny * .35f) * Mathf.PI * 3f));
                    float arrow = Mathf.Abs(Mathf.Sin((nx - ny * .22f) * Mathf.PI * 2f));
                    value = .34f + lane * .26f + arrow * .14f;
                }
                pixels[y * size + x] = Color.Lerp(low, high, Mathf.Clamp01(value));
            }
            texture.SetPixels(pixels);
            texture.Apply(true, false);
            return Forge.CreateAsset(texture, TexDir + name + ".asset");
        }

        static Material CreateLit(string name, Texture texture, Color tint,
            float metallic, float smoothness, float scale)
        {
            Shader shader = Shader.Find(UrpMaterialCompat.LitShader);
            if (shader == null) throw new InvalidOperationException("URP/Lit shader missing.");
            var material = new Material(shader) { name = name, enableInstancing = true };
            UrpMaterialCompat.SetColor(material, "_BaseColor", tint);
            UrpMaterialCompat.SetTexture(material, "_BaseColorMap", texture);
            UrpMaterialCompat.SetTextureScale(material, "_BaseColorMap", new Vector2(scale, scale));
            UrpMaterialCompat.SetFloat(material, "_Metallic", metallic);
            UrpMaterialCompat.SetFloat(material, "_Smoothness", smoothness);
            UrpMaterialCompat.Validate(material);
            return Forge.CreateAsset(material, MatDir + name + ".mat");
        }

        static Material CreateEmissive(string name, Color color, float nits, float smoothness)
        {
            Shader shader = Shader.Find(UrpMaterialCompat.LitShader);
            if (shader == null) throw new InvalidOperationException("URP/Lit shader missing.");
            var material = new Material(shader) { name = name, enableInstancing = true };
            UrpMaterialCompat.SetColor(material, "_BaseColor", color * .11f);
            UrpMaterialCompat.SetFloat(material, "_Metallic", .16f);
            UrpMaterialCompat.SetFloat(material, "_Smoothness", smoothness);
            UrpMaterialCompat.SetEmissive(material, color, nits);
            UrpMaterialCompat.Validate(material);
            return Forge.CreateAsset(material, MatDir + name + ".mat");
        }

        // --------------------------------------------------------------- emission

        static Mesh Save(MeshBuilder builder, string name, float smoothing) =>
            Forge.CreateAsset(builder.Build(name, smoothing), MeshDir + name + ".asset");

        static void AddMeshPair(Transform parent, string name, Mesh mesh,
            Material material, bool skiable)
        {
            AddRender(parent, name + "_Render", mesh, material, true);
            var collision = new GameObject(name + "_Collision")
            {
                layer = skiable ? SkiLayer : BaseLayer,
                isStatic = true,
            };
            collision.transform.SetParent(parent, false);
            collision.AddComponent<MeshCollider>().sharedMesh = mesh;
        }

        static void AddRender(Transform parent, string name, Mesh mesh,
            Material material, bool shadows)
        {
            var go = new GameObject(name) { layer = BaseLayer, isStatic = true };
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = shadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
        }

        static void EmitRoute(SkiRouteBuilder.RouteMeshes built,
            Transform parent, Material material)
        {
            Mesh render = Forge.CreateAsset(built.render, MeshDir + built.name + ".asset");
            Mesh collision = Forge.CreateAsset(built.collision,
                MeshDir + built.name + "_col.asset");
            var route = new GameObject(built.name) { layer = BaseLayer, isStatic = true };
            route.transform.SetParent(parent, false);
            route.AddComponent<MeshFilter>().sharedMesh = render;
            route.AddComponent<MeshRenderer>().sharedMaterial = material;
            var col = new GameObject(built.name + "_Collision")
            {
                layer = SkiLayer,
                isStatic = true,
            };
            col.transform.SetParent(route.transform, false);
            col.AddComponent<MeshCollider>().sharedMesh = collision;
        }

        static GameObject NewRoot(string name, Transform parent)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            return go;
        }

        static void SetLayerRecursive(GameObject go, int layer)
        {
            go.layer = layer;
            foreach (Transform child in go.transform)
                SetLayerRecursive(child.gameObject, layer);
        }
    }
}
