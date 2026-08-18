using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Site C — the additive base complex, and the ski course IS the base.
    ///
    /// <para>WHAT THIS IS. One coherent multi-level building at the east rim-gate pass
    /// whose rooms are connected by all eight <see cref="RoutePrimitive"/> shapes into
    /// a single closed lap. Entry half-pipe -> bowl hall -> quarter-pipe wall room ->
    /// vertical wall loop -> roller pump corridor -> launch gap -> ceiling-run gallery
    /// -> exit tube -> back into the bowl hall. A helix ramp branches off the lap up to
    /// level 2 and the cantilevered flag platform, because a flag stand belongs at the
    /// end of a climb, not on the speed lane.</para>
    ///
    /// <para>ZERO HEIGHTMAP CONTACT. TerrainForge is not touched and TerrainLookTests
    /// stays pinned. The complex grounds itself the way SceneForge grounds everything
    /// else — by SAMPLING terrain height at forge time (SceneForge.OnGround) — and then
    /// makes up the difference with geometry: the deck sits <see cref="PlinthSink"/> m
    /// below the sampled median on a chamfered plinth, and four berm skirts feather
    /// from the plinth edge back up to grade. Real excavation is Phase C5 and is
    /// owner-gated behind the terrain re-bless lane.</para>
    ///
    /// <para>COLLIDER STRATEGY (two kinds, never mixed on one object):
    /// <list type="bullet">
    /// <item>Flat shells, slabs, parapets, plinth, berms — per-panel BoxColliders on
    /// layer <c>BaseObject</c>, exactly ArchitectureForge's rule.</item>
    /// <item>Curved ski surfaces — one MeshCollider per route, built from that route's
    /// DECIMATED collision mesh, on layer <c>InteriorSkiable</c> (16) so the glue probe
    /// can see it and so the walkable smoke chains cast straight through it.</item>
    /// </list>
    /// Every collider object carries exactly one collider: ColliderIdentityForge
    /// refuses to stamp an object with two, and it stamps layer 16 as of this change.
    /// Every ski collision mesh is DOUBLE-WOUND (SkiRouteBuilder.MakeDoubleSided) —
    /// physics queries ignore the back faces of a non-convex MeshCollider, so without
    /// it a rider inside a tube or under the ceiling ribbon probes empty space and
    /// glue looks broken.</para>
    ///
    /// <para>LIGHT BUDGET. <see cref="MaxComplexLights"/> = 4 punctual,
    /// <see cref="MaxComplexShadowed"/> = 0, asserted in <see cref="ValidatePlan"/>.
    /// v1 spends only TWO of them: SmokeRunner's scene cap is 32 and the shipped scene
    /// already runs ~30 (26 building lights + 4 sky directionals), so the headroom is
    /// real but thin. Interiors are carried by <c>M_ComplexGlow</c> emissive strips,
    /// the reflection probe SceneForge places, and APV — not by punctual fill.</para>
    ///
    /// <para>NOT HERE, DELIBERATELY: no FlagStand (FlagStand.For(team) returns the
    /// first match and a third stand would shadow A/B), no SpawnPoints, no team, no
    /// networked prefab. The site carries reserved ANCHORS only — <c>FlagPlatform_C</c>
    /// and friends — so C2 can promote it without moving geometry.</para>
    ///
    /// Deterministic and idempotent: meshes go through <c>Forge.CreateAsset</c>
    /// (GUID-stable copy-serialize), the prefab is overwritten in place.
    /// </summary>
    internal static class BaseComplexForge
    {
        const string PrefabDir = "Assets/Prefabs/Buildings/";
        const string MeshDir = "Assets/Meshes/Buildings/";
        const string MatDir = "Assets/Materials/";

        internal const string PrefabName = "ForgeComplex_C";
        internal const string PrefabPath = PrefabDir + PrefabName + ".prefab";

        /// <summary>The name SceneForge gives the placed instance; scene-inventory row `complex_c` matches it.</summary>
        internal const string SceneInstanceName = "Forge Complex C";

        // ------------------------------------------------------- placement contract

        /// <summary>Site C plan position (east rim-gate pass). SceneForge samples terrain here.</summary>
        internal static readonly Vector2 SiteC = new Vector2(3480f, 1830f);

        /// <summary>Facing, degrees. ~240 aims the entry cut back down the pass toward SiteB.</summary>
        internal const float SiteYaw = 240f;

        /// <summary>Deck depth below the sampled terrain median, metres. Geometry, never heightmap.</summary>
        // 0 until the C5 terrain carve exists: with zero heightmap contact a
        // 6 m sink simply buried L1 inside the hillside (7 smoke traversal
        // failures traced to terrain/rocks at below-grade waypoints). The
        // "carved-in" read returns WITH the carve.
        internal const float PlinthSink = 0f;

        // ------------------------------------------------------------ light budget

        internal const int MaxComplexLights = 4;
        internal const int MaxComplexShadowed = 0;

        // -------------------------------------------------------------- smoke API
        // Single source of truth for the SmokeRunner chains (building-local; the
        // runner transforms them through the placed instance, so moving the site
        // never desyncs the gate).

        /// <summary>
        /// Walkable circulation loop: entry cut -> bowl hall deck -> quarter-pipe room
        /// -> roller corridor -> launch chamber -> gallery -> back through the cross
        /// wall -> helix shaft -> bowl hall. Every leg passes through a real portal.
        /// </summary>
        internal static readonly Vector3[] TraversalComplexLocal =
        {
            // The entry cut's walkable surface is the half-pipe RIBBON, not the plinth
            // 1.5 m below it, so these two ride the ribbon (y from its own sampled
            // spine). Standing them on the plinth made the climb into the bowl hall a
            // 1.5 m step that the straight capsule cast clipped on the deck slab edge.
            new Vector3(0f, 2.4f, -80f),      // entry cut, on the ribbon (ride y 1.75)
            new Vector3(0f, 0.8f, -62f),      // ribbon at the portal (ride y 0.18)
            new Vector3(0f, 0.6f, -50f),      // bowl hall south deck band
            new Vector3(-30f, 0.6f, -46f),    // west deck band
            new Vector3(-30f, 0.6f, -14f),
            new Vector3(-46f, 0.6f, -14f),    // through the west portal
            new Vector3(-70f, 0.6f, -22f),    // quarter-pipe room floor
            new Vector3(-88f, 0.6f, -20f),
            new Vector3(-88f, 0.6f, 10f),     // toward the cross-wall portal
            new Vector3(-88f, 0.6f, 32f),     // roller corridor
            new Vector3(-88f, 0.6f, 72f),
            new Vector3(-80f, 0.6f, 88f),     // launch chamber
            new Vector3(-60f, 0.6f, 88f),     // through the divider portal into the gallery
            new Vector3(-30f, 0.6f, 74f),
            new Vector3(0f, 0.6f, 50f),
            new Vector3(0f, 0.6f, 26f),
            new Vector3(0f, 0.6f, 12f),       // through the cross-wall centre portal
            new Vector3(0f, 0.6f, 4f),        // bowl hall north deck band
            new Vector3(30f, 0.6f, 10f),      // east deck band
            new Vector3(48f, 0.6f, 10f),      // through the east ground-return portal
            new Vector3(78f, 0.6f, 12f),      // helix shaft floor, clear of the ramp
            // Pulled in from x 88: at 26.1 m from the helix axis this sits OUTSIDE the
            // ramp's 12-24 m ribbon band, so a walker is not standing inside the spiral.
            new Vector3(84f, 0.6f, -34f),
            new Vector3(56f, 0.6f, -36f),
            new Vector3(44f, 0.6f, -30f),     // back through the helix-access portal
            new Vector3(30f, 0.6f, -30f),     // bowl hall east deck band
        };

        /// <summary>
        /// The ski circuit — one full lap, in order, riding every primitive. Waypoints
        /// sit ~1 m off the ride surface. The route meshes themselves are on layer 16,
        /// which the smoke cast mask excludes ON PURPOSE: this chain therefore proves
        /// the STRUCTURE (portals, walls, slabs) leaves the circuit open, which is the
        /// failure a forge can actually cause.
        /// </summary>
        internal static readonly Vector3[] TraversalSkiLoopLocal =
        {
            new Vector3(0f, 9.4f, -118f),     // 1 entry half-pipe lip (ride y 8.38)
            new Vector3(0f, 5.4f, -96f),      //   (ride y 4.44)
            new Vector3(0f, 1.9f, -76f),      //   (ride y 0.91 at -72)
            new Vector3(0f, 0.9f, -60f),      // through the south portal
            new Vector3(0f, 0.8f, -44f),      //   onto the bowl hall's south deck band
            // 2 — the bowl is ridden on the RIM, not through the pan. Two reasons, both
            //     structural: a straight capsule cast from the deck down into the pan
            //     clips the deck slab's own edge (the aperture is square, the bowl is
            //     round), and the pan sits 15 m below grade in terrain C1 does not
            //     carve, so it is inside the hillside until C5. The bowl surface itself
            //     is layer 16 and plays fine; it is this GATE that cannot stand in it.
            //     Do not "fix" this back to a dive without the terrain carve.
            new Vector3(-14f, 0.8f, -44f),    //   round the aperture, south-west corner
            new Vector3(-30f, 0.8f, -30f),    //   west deck band
            new Vector3(-30f, 1.6f, -16f),    //   bowl rim, heading for the portal
            new Vector3(-46f, 1.6f, -14f),    // through the west portal
            new Vector3(-52f, 1f, -13f),      // 3 wall-loop lead-in
            new Vector3(-70f, 1f, -13f),      //   loop bottom
            new Vector3(-90f, 1f, -13f),      //   loop exit
            new Vector3(-88f, 1f, 4f),        // 4 into the roller corridor
            new Vector3(-88f, 3.2f, 32f),     //   pump crest
            new Vector3(-88f, 1.4f, 45f),     //   pump trough
            new Vector3(-88f, 3.2f, 58f),
            new Vector3(-88f, 1.4f, 76f),
            new Vector3(-78f, 1f, 88f),       // 5 launch gap run-up
            new Vector3(-72f, 3.4f, 88f),     //   kicker lip
            new Vector3(-65f, 5.5f, 88f),     //   in flight, through the divider portal
            new Vector3(-58f, 3.6f, 88f),     //   landing table
            new Vector3(-38f, 1f, 88f),       // 6 gallery floor
            new Vector3(4f, 1f, 88f),
            new Vector3(36f, 16.5f, 88f),     // 7 up the ascent transition
            new Vector3(24f, 32f, 88f),       //   onto the ceiling
            new Vector3(-4f, 32f, 87f),
            new Vector3(-30f, 32f, 80f),
            new Vector3(-44f, 32f, 58f),
            new Vector3(-40f, 32f, 41f),      //   descent entry
            new Vector3(-40f, 16.5f, 27f),    //   down the wall transition
            new Vector3(-40f, 1f, 46f),       //   back on the floor, heading north
            new Vector3(-28f, 1f, 54f),
            new Vector3(0f, 2f, 52f),         // 8 into the exit tube
            new Vector3(40f, 2f, 52f),        //   through the divider portal
            new Vector3(74f, 2f, 54f),        //   corkscrew
            new Vector3(90f, 2f, 68f),
            new Vector3(74f, 2f, 84f),
            new Vector3(58f, 2f, 68f),
            new Vector3(58f, 2f, 30f),        //   through the cross-wall portal
            new Vector3(56f, 0.6f, 14f),      // 9 helix shaft floor
            new Vector3(44f, 0.6f, 10f),      //   through the ground-return portal
            new Vector3(30f, 0.6f, 4f),       //   bowl hall east deck band
            new Vector3(30f, 0.8f, -30f),     //   round the aperture (see the rim note above)
            new Vector3(14f, 0.8f, -44f),     //   south-east corner
            new Vector3(0f, 0.8f, -44f),      //   lap closed on the south deck band
        };

        // ---------------------------------------------------------------- data model

        enum Bucket { Hull, Interior, Floor, Trim, Glow }

        struct Portal
        {
            public float center;   // distance along the run from endpoint a
            public float width;
            public float height;
            public float sillY;    // relative to the run's baseY

            public Portal(float center, float width, float height, float sillY)
            {
                this.center = center; this.width = width;
                this.height = height; this.sillY = sillY;
            }
        }

        sealed class WallRun
        {
            public Vector2 a, b;
            public float baseY;
            public float height;
            public float thickness = 1.8f;   // plan rule: 1.2 - 2.0 m
            public Bucket bucket = Bucket.Hull;

            /// <summary>Signed lateral offset for the thin interior liner skin; 0 = none.</summary>
            public float linerOffset;
            /// <summary>Emit the liner on BOTH faces (internal dividers see two rooms).</summary>
            public bool linerBoth;

            /// <summary>Cove fillet radius at the wall/floor junction, metres (2 - 4). 0 = none.</summary>
            public float coveRadius;
            /// <summary>Which face(s) get the cove: -1, +1, or 0 for both.</summary>
            public int coveSide;
            /// <summary>Floor height the cove sits on.</summary>
            public float coveFloorY;

            public readonly List<Portal> portals = new List<Portal>();
        }

        struct Slab { public Rect rect; public float topY, thickness; }

        struct BoxDef { public Vector3 center, size, euler; }

        struct ChamferDef
        {
            public Vector3 center, size, euler;
            public float chamfer;
            public Bucket bucket;
            public bool collide;
        }

        struct ParapetDef
        {
            public Vector3[] path;
            public float topY, height, width, grooveDepth;
            public bool closed;
        }

        struct CollarDef
        {
            public string name;
            public Vector3 center;
            public float innerRadius, halfSquare, y, thickness;
            public int segments;
        }

        struct LightDef { public string name; public Vector3 pos; public float lumen, range; }

        struct AnchorDef { public string name; public Vector3 pos; public float yaw; }

        sealed class ComplexPlan
        {
            public string name;
            public readonly List<WallRun> walls = new List<WallRun>();
            public readonly List<Slab> slabs = new List<Slab>();
            public readonly List<ChamferDef> chamfered = new List<ChamferDef>();
            public readonly List<ParapetDef> parapets = new List<ParapetDef>();
            public readonly List<CollarDef> collars = new List<CollarDef>();
            public readonly List<BoxDef> glowStrips = new List<BoxDef>();
            public readonly List<LightDef> lights = new List<LightDef>();
            public readonly List<AnchorDef> anchors = new List<AnchorDef>();
            public readonly List<SkiRouteBuilder.RouteSpec> routes =
                new List<SkiRouteBuilder.RouteSpec>();
        }

        // ---------------------------------------------------------------------- run

        internal static void Run()
        {
            Forge.EnsureFolder("Assets/Prefabs/Buildings");
            Forge.EnsureFolder("Assets/Meshes/Buildings");
            Assemble(PlanV1());
            WriteTraversalJson();
        }

        /// <summary>
        /// Exports both traversal chains to Artifacts/basecomplex/traversals.json in
        /// COMPLEX-LOCAL coordinates, overwritten each run.
        ///
        /// The ski loop doubles as the camera-tour spine for BaseReelDirector, so it
        /// has to come from the same array SmokeRunner gates rather than from a hand
        /// copy — a reel that flies a stale spine through a wall is exactly the kind
        /// of silent drift a second copy of these numbers would guarantee. Artifacts/
        /// is gitignored and regenerated, which is the right home for it.
        ///
        /// Written with a StringBuilder rather than JsonUtility: JsonUtility cannot
        /// serialise a bare array at the top level and would force a wrapper type for
        /// two lists of floats.
        /// </summary>
        static void WriteTraversalJson()
        {
            const string relativePath = "Artifacts/basecomplex/traversals.json";
            try
            {
                var text = new System.Text.StringBuilder(4096);
                text.Append("{\n  \"walk\": ");
                AppendChain(text, TraversalComplexLocal);
                text.Append(",\n  \"skiLoop\": ");
                AppendChain(text, TraversalSkiLoopLocal);
                text.Append("\n}\n");

                string absolute = Forge.ToAbsolute(relativePath);
                System.IO.Directory.CreateDirectory(
                    System.IO.Path.GetDirectoryName(absolute));
                System.IO.File.WriteAllText(absolute, text.ToString(),
                    new System.Text.UTF8Encoding(false));
                Forge.Ok(relativePath + " (" + TraversalComplexLocal.Length + " walk, " +
                         TraversalSkiLoopLocal.Length + " ski-loop points)");
            }
            catch (Exception e)
            {
                // Artifacts are diagnostic output, never a build input. A read-only or
                // missing Artifacts tree must not take the prefab down with it.
                Debug.LogWarning("[BaseComplexForge] could not write " + relativePath +
                                 " (non-fatal): " + e.Message);
            }
        }

        static void AppendChain(System.Text.StringBuilder text, Vector3[] points)
        {
            text.Append('[');
            for (int i = 0; i < points.Length; i++)
            {
                if (i > 0) text.Append(',');
                text.Append("\n    [")
                    .Append(points[i].x.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)).Append(", ")
                    .Append(points[i].y.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)).Append(", ")
                    .Append(points[i].z.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)).Append(']');
            }
            text.Append("\n  ]");
        }

        // ------------------------------------------------------------- plan (v1)

        /// <summary>
        /// ComplexPlan v1. All coordinates building-local, +Z deep, deck at y = 0
        /// (world = sampled terrain median - PlinthSink). Level 2 at y = 22, roof ring
        /// at y = 38, bowl pan at y = -9, plinth top at y = -1.5.
        ///
        /// Rooms, west to east:
        ///   quarter-pipe wall room  X [-100,-40]  Z [-40, 20]   (wall loop lives here)
        ///   roller / launch corridor X [-100,-68] Z [ 20,100]
        ///   bowl hall               X [ -40, 40]  Z [-58, 20]   (18 m bowl, 9 m deep)
        ///   ceiling-run gallery     X [ -68, 44]  Z [ 20,100]   (ceiling ribbon at y 33)
        ///   helix shaft             X [  40,100]  Z [-40, 20]   (helix to level 2)
        ///   exit-tube shaft         X [  44,100]  Z [ 20,100]
        ///   entry cut               X [ -15, 15]  Z [-124,-58]  (open to sky)
        /// </summary>
        static ComplexPlan PlanV1()
        {
            var p = new ComplexPlan { name = PrefabName };

            // Three playable storeys plus a roof crown. Interior span is the bowl pan
            // (-9) to the roof ring (44) = 53 m, and the bowl-hall atrium is open the
            // whole way, so a rider on the level-3 ring looks straight down 53 m of
            // stacked circuit into the bowl. That single sightline is the site.
            const float ShellBase = -14f;
            const float ShellHeight = 60f;      // -14 .. 46
            const float UpperBase = -8f;
            const float UpperHeight = 54f;      // -8 .. 46
            const float Thick = 1.8f;
            const float DeckY = 0f;             // L1 — entry, bowl, wall room, corridors
            const float LevelTwo = 22f;         // L2 — helix landing, flag platform
            const float LevelThree = 33f;       // L3 — ceiling-run level and its ring
            const float RoofY = 44f;

            WallRun W(float ax, float az, float bx, float bz, float baseY, float height,
                      Bucket bucket, float liner, bool linerBoth = false,
                      float cove = 0f, int coveSide = 0, float coveFloor = 0f)
            {
                var w = new WallRun
                {
                    a = new Vector2(ax, az),
                    b = new Vector2(bx, bz),
                    baseY = baseY,
                    height = height,
                    thickness = Thick,
                    bucket = bucket,
                    linerOffset = liner,
                    linerBoth = linerBoth,
                    coveRadius = cove,
                    coveSide = coveSide,
                    coveFloorY = coveFloor,
                };
                p.walls.Add(w);
                return w;
            }

            // ---- outer shell (liner offsets point at the room side).
            W(-100f, -40f, -100f, 100f, ShellBase, ShellHeight, Bucket.Hull, +0.95f,
              cove: 3f, coveSide: +1, coveFloor: DeckY);                    // west outer
            W(-100f, 100f, 100f, 100f, ShellBase, ShellHeight, Bucket.Hull, +0.95f,
              cove: 3f, coveSide: +1, coveFloor: DeckY);                    // north outer
            W(100f, 100f, 100f, -40f, ShellBase, ShellHeight, Bucket.Hull, +0.95f,
              cove: 3f, coveSide: +1, coveFloor: DeckY);                    // east outer
            W(100f, -40f, 40f, -40f, ShellBase, ShellHeight, Bucket.Hull, +0.95f,
              cove: 3f, coveSide: +1, coveFloor: DeckY);                    // helix shaft south
            W(-40f, -40f, -100f, -40f, ShellBase, ShellHeight, Bucket.Hull, +0.95f,
              cove: 3f, coveSide: +1, coveFloor: DeckY);                    // quarter-pipe room south

            var bowlSouth = W(-40f, -58f, 40f, -58f, ShellBase, ShellHeight, Bucket.Hull,
                              +0.95f, cove: 3f, coveSide: +1, coveFloor: DeckY);
            bowlSouth.portals.Add(new Portal(40f, 20f, 14f, 12f));          // entry half-pipe

            var bowlWest = W(-40f, -58f, -40f, 20f, ShellBase, ShellHeight, Bucket.Hull,
                             +0.95f, linerBoth: true, cove: 3f, coveSide: 0, coveFloor: DeckY);
            bowlWest.portals.Add(new Portal(44f, 16f, 13f, 14f));           // to the wall room

            var bowlEast = W(40f, -58f, 40f, 20f, ShellBase, ShellHeight, Bucket.Hull,
                             -0.95f, linerBoth: true, cove: 3f, coveSide: 0, coveFloor: DeckY);
            bowlEast.portals.Add(new Portal(28f, 16f, 13f, 14f));           // helix access (Z -30)
            bowlEast.portals.Add(new Portal(52f, 12f, 12f, 36f));           // level-2 link (Z -6)
            bowlEast.portals.Add(new Portal(68f, 16f, 13f, 14f));           // ground return (Z 10)

            var cross = W(-100f, 20f, 100f, 20f, ShellBase, ShellHeight, Bucket.Hull,
                          +0.95f, linerBoth: true, cove: 3f, coveSide: 0, coveFloor: DeckY);
            cross.portals.Add(new Portal(12f, 18f, 16f, 12f));              // roller corridor (X -88)
            cross.portals.Add(new Portal(70f, 18f, 12f, 47f));              // L3 ring <-> ceiling run (X -30)
            cross.portals.Add(new Portal(100f, 18f, 14f, 14f));             // bowl <-> gallery (X 0)
            cross.portals.Add(new Portal(158f, 22f, 20f, 12f));             // exit tube (X 58)

            var corridorDivider = W(-68f, 20f, -68f, 100f, UpperBase, UpperHeight,
                                    Bucket.Hull, +0.95f, linerBoth: true,
                                    cove: 3f, coveSide: 0, coveFloor: DeckY);
            corridorDivider.portals.Add(new Portal(70f, 18f, 16f, 6f));     // launch-gap flight (Z 90)

            var tubeDivider = W(44f, 20f, 44f, 100f, UpperBase, UpperHeight,
                                Bucket.Hull, -0.95f, linerBoth: true,
                                cove: 3f, coveSide: 0, coveFloor: DeckY);
            tubeDivider.portals.Add(new Portal(32f, 22f, 20f, 6f));         // exit tube lead-in (Z 52)

            W(-15f, -124f, -15f, -58f, -10f, 24f, Bucket.Hull, +0.95f);     // entry cut west
            W(15f, -124f, 15f, -58f, -10f, 24f, Bucket.Hull, -0.95f);       // entry cut east

            // ---- floors. The bowl hall deck is four bands around a 40 x 40 aperture;
            // the circle-to-square gap is closed by a collar rather than by leaving
            // four open pits into the plinth.
            void S(float x, float z, float w, float d, float topY, float thickness) =>
                p.slabs.Add(new Slab
                {
                    rect = new Rect(x, z, w, d),
                    topY = topY,
                    thickness = thickness,
                });

            S(-40f, -58f, 20f, 78f, DeckY, 1.5f);        // bowl deck, west band
            S(20f, -58f, 20f, 78f, DeckY, 1.5f);         // bowl deck, east band
            S(-20f, -58f, 40f, 18f, DeckY, 1.5f);        // bowl deck, south band
            S(-20f, 0f, 40f, 20f, DeckY, 1.5f);          // bowl deck, north band
            p.collars.Add(new CollarDef
            {
                name = PrefabName + "_bowl_collar",
                center = new Vector3(0f, DeckY, -20f),
                innerRadius = 20f,                        // bowl radius 18 + 2 m rim lip
                halfSquare = 20f,
                y = DeckY,
                thickness = 1.5f,
                segments = 48,
            });

            S(-40f, -58f, 16f, 78f, LevelTwo, 1.2f);     // level-2 gallery, west band
            S(24f, -58f, 16f, 78f, LevelTwo, 1.2f);      // level-2 gallery, east band
            S(-24f, -58f, 48f, 14f, LevelTwo, 1.2f);     // level-2 gallery, south band
            S(-24f, 4f, 48f, 16f, LevelTwo, 1.2f);       // level-2 gallery, north band
            S(-8f, -14f, 16f, 18f, LevelTwo, 1.0f);      // CANTILEVERED flag platform
            S(40f, -14f, 12f, 12f, LevelTwo, 1.2f);      // helix link deck to the L2 portal

            // L3 ring — the third playable storey. Same four bands around the same
            // aperture, at the ceiling-run's own elevation, so the ring and the
            // inverted ribbon in the gallery read as ONE level seen through the cross
            // wall's L3 portal rather than as two unrelated bits of geometry.
            S(-40f, -58f, 16f, 78f, LevelThree, 1.2f);   // L3 ring, west band
            S(24f, -58f, 16f, 78f, LevelThree, 1.2f);    // L3 ring, east band
            S(-24f, -58f, 48f, 14f, LevelThree, 1.2f);   // L3 ring, south band
            S(-24f, 4f, 48f, 16f, LevelThree, 1.2f);     // L3 ring, north band

            S(-40f, -58f, 16f, 78f, RoofY, 1.2f);        // roof ring, west band
            S(24f, -58f, 16f, 78f, RoofY, 1.2f);         // roof ring, east band
            S(-24f, -58f, 48f, 14f, RoofY, 1.2f);        // roof ring, south band
            S(-24f, 4f, 48f, 16f, RoofY, 1.2f);          // roof ring, north band (oculus between)

            S(40f, -40f, 60f, 60f, DeckY, 1.5f);         // helix shaft floor
            S(-100f, -40f, 60f, 60f, DeckY, 1.5f);       // quarter-pipe room floor
            S(-100f, -40f, 60f, 60f, RoofY, 1.5f);       // quarter-pipe room ceiling
            S(-100f, 20f, 32f, 80f, DeckY, 1.5f);        // roller / launch corridor floor
            S(-100f, 20f, 32f, 80f, RoofY, 1.5f);        // roller / launch corridor ceiling
            S(-68f, 20f, 112f, 80f, DeckY, 1.5f);        // gallery floor
            S(-68f, 20f, 112f, 80f, 36f, 1.5f);          // gallery ceiling (ribbon backs onto it)
            S(44f, 20f, 56f, 80f, DeckY, 1.5f);          // exit-tube shaft floor
            S(44f, 20f, 56f, 80f, RoofY, 1.5f);          // exit-tube shaft ceiling

            // ---- plinth. Four boxes, NOT one: a solid slab under the bowl would trap
            // anyone who dropped into the pan inside its collider.
            void Plinth(float cx, float cz, float sx, float sz, float chamfer)
            {
                p.chamfered.Add(new ChamferDef
                {
                    center = new Vector3(cx, -14.5f, cz),
                    size = new Vector3(sx, 26f, sz),
                    euler = Vector3.zero,
                    chamfer = chamfer,
                    bucket = Bucket.Hull,
                    collide = true,
                });
            }
            Plinth(-64f, -12f, 88f, 236f, 6f);           // X [-108,-20]
            Plinth(64f, -12f, 88f, 236f, 6f);            // X [  20,108]
            Plinth(0f, -85f, 40f, 90f, 0f);              // X [-20,20], Z [-130,-40]
            Plinth(0f, 53f, 40f, 106f, 0f);              // X [-20,20], Z [   0, 106]

            // ---- berm skirts: the plinth edge feathered back up to grade. They are
            // 8 m thick so an undulating site cannot leave one floating.
            Berm(p, new Vector3(0f, -1.5f, 106f), Vector3.forward, 216f);
            Berm(p, new Vector3(108f, -1.5f, -12f), Vector3.right, 236f);
            Berm(p, new Vector3(-108f, -1.5f, -12f), Vector3.left, 236f);
            Berm(p, new Vector3(-62f, -1.5f, -130f), Vector3.back, 92f);
            Berm(p, new Vector3(62f, -1.5f, -130f), Vector3.back, 92f);
            // The X [-16,16] gap in the south berm is the entry cut. Do not close it.

            // ---- parapets with recessed grooves along every open edge.
            // The level-2 rail is an OPEN path with a 16 m gap on the Z = 4 edge: a
            // closed ring here would rail off the one thing the level exists for, the
            // cantilevered flag platform, and nothing in the geometry would say so.
            p.parapets.Add(new ParapetDef
            {
                path = new[]
                {
                    new Vector3(-8f, LevelTwo, 4f),
                    new Vector3(-24f, LevelTwo, 4f),
                    new Vector3(-24f, LevelTwo, -44f),
                    new Vector3(24f, LevelTwo, -44f),
                    new Vector3(24f, LevelTwo, 4f),
                    new Vector3(8f, LevelTwo, 4f),
                },
                topY = LevelTwo, height = 1.25f, width = 0.75f, grooveDepth = 0.12f,
                closed = false,
            });
            p.parapets.Add(new ParapetDef
            {
                path = RectPath(-24f, -44f, 24f, 4f, LevelThree),
                topY = LevelThree, height = 1.25f, width = 0.75f, grooveDepth = 0.12f,
                closed = true,
            });
            // Flag platform's own edge rail, likewise open at the approach.
            p.parapets.Add(new ParapetDef
            {
                path = new[]
                {
                    new Vector3(-8f, LevelTwo, 4f),
                    new Vector3(-8f, LevelTwo, -14f),
                    new Vector3(8f, LevelTwo, -14f),
                    new Vector3(8f, LevelTwo, 4f),
                },
                topY = LevelTwo, height = 1.25f, width = 0.6f, grooveDepth = 0.1f,
                closed = false,
            });
            p.parapets.Add(new ParapetDef
            {
                path = RectPath(-24f, -44f, 24f, 4f, RoofY),
                topY = RoofY, height = 1.25f, width = 0.75f, grooveDepth = 0.12f,
                closed = true,
            });

            // ---- glow strips (M_ComplexGlow). These, not punctual lights, are what
            // makes the interior readable; see the light-budget note in the header.
            void Glow(float cx, float cy, float cz, float sx, float sy, float sz) =>
                p.glowStrips.Add(new BoxDef
                {
                    center = new Vector3(cx, cy, cz),
                    size = new Vector3(sx, sy, sz),
                    euler = Vector3.zero,
                });

            Glow(-38.5f, 20.6f, -19f, 0.18f, 0.12f, 74f);   // bowl hall, west wall
            Glow(38.5f, 20.6f, -19f, 0.18f, 0.12f, 74f);    // bowl hall, east wall
            Glow(0f, 20.6f, -56.5f, 76f, 0.12f, 0.18f);     // bowl hall, south wall
            Glow(0f, 20.6f, 18.5f, 76f, 0.12f, 0.18f);      // bowl hall, cross wall
            Glow(0f, 42.6f, -56.5f, 76f, 0.12f, 0.18f);     // bowl hall, roof line
            Glow(-24.4f, 34.3f, -20f, 0.14f, 0.1f, 48f);    // L3 ring rims
            Glow(24.4f, 34.3f, -20f, 0.14f, 0.1f, 48f);
            Glow(0f, 34.3f, -43.6f, 48f, 0.1f, 0.14f);
            Glow(0f, 34.3f, 3.6f, 48f, 0.1f, 0.14f);
            Glow(-24.4f, 23.3f, -20f, 0.14f, 0.1f, 48f);    // level-2 aperture rims
            Glow(24.4f, 23.3f, -20f, 0.14f, 0.1f, 48f);
            Glow(0f, 23.3f, -43.6f, 48f, 0.1f, 0.14f);
            Glow(0f, 23.3f, 3.6f, 48f, 0.1f, 0.14f);
            Glow(-66.6f, 8f, 60f, 0.16f, 0.12f, 76f);       // gallery, west wall
            Glow(42.6f, 8f, 60f, 0.16f, 0.12f, 76f);        // gallery, east wall
            Glow(-12f, 34.2f, 60f, 0.14f, 0.1f, 74f);       // gallery ceiling line
            Glow(-98.6f, 8f, -12f, 0.16f, 0.12f, 54f);      // wall room, west
            Glow(-70f, 29.5f, -13f, 22f, 0.1f, 0.14f);      // above the wall loop crown
                                                            // (loop shell tops out at 27.5)
            Glow(-88f, 8f, 60f, 0.12f, 0.1f, 74f);          // roller corridor spine light
            Glow(98.6f, 8f, -12f, 0.16f, 0.12f, 54f);       // helix shaft, east
            Glow(70f, 23.3f, -12f, 0.14f, 0.1f, 30f);       // helix landing edge
            Glow(70f, 8f, 60f, 0.16f, 0.12f, 74f);          // tube shaft

            // ---- lights: ZERO. Not an oversight — a measurement.
            //
            // The shipped scene runs 34 punctual lights against SmokeRunner's cap of
            // 32 the moment this site is placed, so every light this complex adds
            // comes straight out of a budget that is already over. The site was
            // designed emissive-first (M_ComplexGlow strips on every wall head, ring
            // rim and route edge, plus the reflection probe SceneForge places and
            // APV), so it costs nothing to honour that completely rather than
            // half-way. The cap below stays at 4 and is asserted on the BUILT
            // hierarchy, so the moment anyone adds one back the forge says so.
            //
            // If the interior reads too dark in a capture, the fix is nits on
            // M_ComplexGlow (MaterialForge.CreateComplexSurfaces), not punctual fill.

            // ---- reserved anchors. NO FlagStand, NO SpawnPoint components (see header).
            void Anchor(string anchorName, float x, float y, float z, float yaw) =>
                p.anchors.Add(new AnchorDef
                {
                    name = anchorName, pos = new Vector3(x, y, z), yaw = yaw,
                });
            Anchor("FlagPlatform_C", 0f, LevelTwo, -6f, 180f);
            Anchor("Anchor_ComplexEntry", 0f, 8f, -118f, 0f);
            Anchor("Anchor_BowlPan", 0f, -9f, -20f, 0f);
            Anchor("Anchor_LevelTwoLanding", 88f, LevelTwo, -12f, 180f);
            Anchor("Anchor_LoopBottom", -70f, 0f, -13f, 90f);
            Anchor("Anchor_LaunchLip", -72f, 2.2f, 88f, 90f);
            Anchor("Anchor_CeilingRun", 0f, LevelThree, 84f, 270f);
            Anchor("Anchor_LevelThreeRing", -30f, LevelThree, 12f, 180f);
            Anchor("Anchor_ExitTube", 58f, 0f, 14f, 180f);

            BuildRoutes(p);
            return p;
        }

        // ------------------------------------------------------------------ routes

        /// <summary>
        /// The circuit, in lap order. Handoffs are position-and-tangent matched where
        /// one piece flows into the next (landing -> gallery floor -> ceiling ascent,
        /// ceiling descent -> exit tube); the launch gap is the one deliberate break,
        /// and it is air, not a seam.
        /// </summary>
        static void BuildRoutes(ComplexPlan p)
        {
            // 1 — entry half pipe: grade (y 9) down to the bowl hall deck over 78 m.
            p.routes.Add(new SkiRouteBuilder.RouteSpec
            {
                name = PrefabName + "_r1_entry_halfpipe",
                primitive = RoutePrimitive.HalfPipe,
                controlPoints = new[]
                {
                    new Vector3(0f, 9f, -122f),
                    new Vector3(0f, 7.5f, -112f),
                    new Vector3(0f, 4.5f, -96f),
                    new Vector3(0f, 1.8f, -80f),
                    new Vector3(0f, 0.4f, -66f),
                    new Vector3(0f, 0f, -54f),
                    new Vector3(0f, 0f, -44f),
                },
                width = 14f, wallExtra = 1.5f, thickness = 1.5f,
                renderSegments = 26, collisionSegments = 10,
            });

            // 2 — bowl hall: 18 m radius, 9 m deep, flat pan + 9 m rim fillet.
            p.routes.Add(new SkiRouteBuilder.RouteSpec
            {
                name = PrefabName + "_r2_bowl",
                primitive = RoutePrimitive.Bowl,
                center = new Vector3(0f, 0f, -20f),
                bowlRadius = 18f, bowlDepth = 9f, bowlFillet = 9f, bowlLip = 2f,
                thickness = 1.5f,
                renderSegments = 48, collisionSegments = 20,
            });

            // 3 — helix ramp: bowl hall deck up to level 2 without a single stair.
            //     450 deg over an 18 m radius = 141 m of arc for 22 m of rise (8.9 deg).
            p.routes.Add(new SkiRouteBuilder.RouteSpec
            {
                name = PrefabName + "_r3_helix",
                primitive = RoutePrimitive.HelixRamp,
                center = new Vector3(70f, 0f, -12f),
                radius = 18f, startDeg = 270f, sweepDeg = 450f, rise = 22f,
                leadIn = new[]
                {
                    new Vector3(42f, 0f, -30f),
                    new Vector3(52f, 0f, -30f),
                    new Vector3(62f, 0f, -30f),
                },
                leadOut = new[]
                {
                    new Vector3(88f, 22f, -4f),
                    new Vector3(88f, 22f, 2f),
                    new Vector3(84f, 22f, 7f),
                    new Vector3(74f, 22f, 8f),
                    new Vector3(62f, 22f, 5f),
                    new Vector3(54f, 22f, -1f),
                    new Vector3(50f, 22f, -6f),
                },
                width = 12f, bankDegrees = 14f,
                curbHeight = 1.4f, deckThickness = 1.2f, curbFillet = 1f,
                renderSegments = 12, collisionSegments = 10,
            });

            // 4 / 5 — the wall room's two facing quarter pipes. Toes sit 9 m off each
            //         wall face so the transition ends vertical exactly at the wall.
            p.routes.Add(new SkiRouteBuilder.RouteSpec
            {
                name = PrefabName + "_r4_quarterpipe_south",
                primitive = RoutePrimitive.QuarterPipe,
                controlPoints = new[]
                {
                    new Vector3(-92f, 0f, -30.1f),
                    new Vector3(-48f, 0f, -30.1f),
                },
                controlPointsArePolyline = true,
                width = 9f, wallExtra = 5f, thickness = 1.5f, side = -1,
                renderSegments = 14, collisionSegments = 10,
            });
            p.routes.Add(new SkiRouteBuilder.RouteSpec
            {
                name = PrefabName + "_r5_quarterpipe_north",
                primitive = RoutePrimitive.QuarterPipe,
                controlPoints = new[]
                {
                    new Vector3(-76f, 0f, 10.1f),
                    new Vector3(-48f, 0f, 10.1f),
                },
                controlPointsArePolyline = true,
                width = 9f, wallExtra = 5f, thickness = 1.5f, side = +1,
                renderSegments = 14, collisionSegments = 10,
            });

            // 6 — the wall loop. 13 m major radius, 7 m trough radius, ridden inside;
            //     parallel transport keeps the trough opening at the loop centre the
            //     whole way round, which is what makes it hold at speed under glue.
            p.routes.Add(new SkiRouteBuilder.RouteSpec
            {
                name = PrefabName + "_r6_wallloop",
                primitive = RoutePrimitive.WallLoop,
                center = new Vector3(-70f, 13f, -13f),
                radius = 13f, startDeg = -90f, sweepDeg = -360f,
                loopNormal = Vector3.forward,
                leadIn = new[]
                {
                    new Vector3(-50f, 0f, -13f),
                    new Vector3(-56f, 0f, -13f),
                    new Vector3(-62f, 0f, -13f),
                },
                leadOut = new[]
                {
                    new Vector3(-78f, 0f, -13f),
                    new Vector3(-86f, 0f, -13f),
                    new Vector3(-93f, 0f, -13f),
                },
                controlPointsArePolyline = true,
                width = 14f, wallExtra = 0.5f, thickness = 1.5f,
                renderSegments = 26, collisionSegments = 10,
            });

            // 7 — roller pump corridor. 2.8 m amplitude over a 26 m wavelength peaks
            //     at ~34 deg, inside the 25.8-47.2 deg gain band the ski model pays
            //     out on; the envelope ramps it in and out so the portal and the
            //     kicker handoff both sit at deck level.
            p.routes.Add(new SkiRouteBuilder.RouteSpec
            {
                name = PrefabName + "_r7_rollers",
                primitive = RoutePrimitive.RollerSpine,
                controlPoints = new[]
                {
                    new Vector3(-88f, 0f, 4f),
                    new Vector3(-88f, 0f, 30f),
                    new Vector3(-88f, 0f, 56f),
                    new Vector3(-88f, 0f, 76f),
                    new Vector3(-86f, 0f, 83f),
                    new Vector3(-82f, 0f, 87f),
                    new Vector3(-78f, 0f, 88f),
                },
                // Control POLYGON, not a polyline: the 30-degree corners in that
                // closing turn have to be interpolated, or the seam gate rejects them.
                width = 12f, curbHeight = 1.4f, deckThickness = 1.2f, curbFillet = 1f,
                rollerAmplitude = 2.8f, rollerWavelength = 26f, rollerRampMetres = 14f,
                renderSegments = 12, collisionSegments = 10,
            });

            // 8 — launch gap: kicker, 14 m of air through the divider portal, table.
            p.routes.Add(new SkiRouteBuilder.RouteSpec
            {
                name = PrefabName + "_r8_launchgap",
                primitive = RoutePrimitive.LaunchGap,
                controlPoints = new[]
                {
                    new Vector3(-78f, 0f, 88f),
                    new Vector3(-76.5f, 0.15f, 88f),
                    new Vector3(-75f, 0.5f, 88f),
                    new Vector3(-73.5f, 1.15f, 88f),
                    new Vector3(-72f, 2.2f, 88f),
                },
                landingPoints = new[]
                {
                    new Vector3(-58f, 2.6f, 88f),
                    new Vector3(-55f, 1.8f, 88f),
                    new Vector3(-51f, 0.9f, 88f),
                    new Vector3(-47f, 0.3f, 88f),
                    new Vector3(-42f, 0.05f, 88f),
                    new Vector3(-38f, 0f, 88f),
                },
                width = 12f, curbHeight = 1.2f, deckThickness = 1.2f, curbFillet = 1f,
                renderSegments = 12, collisionSegments = 10,
            });

            // 9 — the ceiling run. ONE continuous ribbon: gallery floor, a 16.5 m
            //     ascent transition onto the ceiling, a long ceiling leg, then a
            //     16.5 m descent against the cross wall back to the floor. The trough
            //     opening follows the transported frame, so it faces up on the floor,
            //     sideways on the wall and DOWN on the ceiling with no special case.
            p.routes.Add(new SkiRouteBuilder.RouteSpec
            {
                name = PrefabName + "_r9_ceilingrun",
                primitive = RoutePrimitive.HalfPipe,
                controlPoints = CeilingRunPolyline(),
                controlPointsArePolyline = true,
                width = 14f, wallExtra = 0.5f, thickness = 1.5f,
                renderSegments = 24, collisionSegments = 10,
            });

            // 10 — exit tube: straight lead-in, a 270 deg curved barrel (the ride
            //      climbs its outer wall — that is the corkscrew), then out through
            //      the cross wall onto the helix shaft floor. Spine is the AXIS, so
            //      y 7 puts the ride surface on the deck.
            p.routes.Add(new SkiRouteBuilder.RouteSpec
            {
                name = PrefabName + "_r10_exit_tube",
                primitive = RoutePrimitive.Tube,
                controlPoints = ExitTubePolyline(),
                controlPointsArePolyline = true,
                width = 14f, thickness = 1.5f, slitDegrees = 16f,
                renderSegments = 30, collisionSegments = 10,
            });
        }

        /// <summary>
        /// The ceiling run's spine, assembled leg by leg. Analytic arcs are appended
        /// at full density; hand-authored legs go through Catmull-Rom FIRST, because a
        /// raw control polygon with 25-30 degree corners is precisely what the seam
        /// gate exists to reject. Each leg's first and last control points are shared
        /// with the neighbouring arc's endpoints, which makes the tangents line up at
        /// every junction instead of hoping the smoothing pass hides a kink.
        /// </summary>
        static Vector3[] CeilingRunPolyline()
        {
            var pts = new List<Vector3>();

            // Gallery floor, running +X toward the ascent.
            pts.AddRange(SkiRouteBuilder.CatmullRom(new[]
            {
                new Vector3(-38f, 0f, 88f),
                new Vector3(-16f, 0f, 88f),
                new Vector3(4f, 0f, 88f),
                new Vector3(18f, 0f, 88f),
                new Vector3(24f, 0f, 88f),
            }, 6));

            // Ascent: vertical circle in XY at Z 88. Bottom (24,0,88) heading +X, wall
            // point (40.5,16.5,88) — the trough opens AWAY from the wall there, so its
            // far face lands at X 42, inside the divider's 43.1 m inner face.
            pts.AddRange(SkiRouteBuilder.ArcXY(new Vector3(24f, 16.5f, 88f), 16.5f,
                -90f, 180f, SkiRouteBuilder.SamplesForArc(16.5f, 180f)));

            // Ceiling leg, heading -X out of the ascent and -Z into the descent.
            pts.AddRange(SkiRouteBuilder.CatmullRom(new[]
            {
                new Vector3(24f, 33f, 88f),
                new Vector3(4f, 33f, 88f),
                new Vector3(-14f, 33f, 86f),
                new Vector3(-30f, 33f, 80f),
                new Vector3(-40f, 33f, 70f),
                new Vector3(-44f, 33f, 58f),
                new Vector3(-42f, 33f, 48f),
                new Vector3(-40f, 33f, 40f),
            }, 6));

            // Descent: vertical circle in ZY at X -40. Top (-40,33,40) heading -Z,
            // wall point (-40,16.5,23.5) against the cross wall, bottom (-40,0,40)
            // heading +Z.
            pts.AddRange(SkiRouteBuilder.ArcZY(new Vector3(-40f, 16.5f, 40f), 16.5f,
                90f, 180f, SkiRouteBuilder.SamplesForArc(16.5f, 180f)));

            // Floor yaw arc back toward +X, then the straight run into the tube mouth.
            pts.AddRange(SkiRouteBuilder.ArcXZ(new Vector3(-28f, 0f, 40f), 12f,
                180f, -90f, SkiRouteBuilder.SamplesForArc(12f, 90f)));
            pts.Add(new Vector3(-22f, 0f, 52f));
            pts.Add(new Vector3(-14f, 0f, 52f));
            return pts.ToArray();
        }

        static Vector3[] ExitTubePolyline()
        {
            var pts = new List<Vector3>
            {
                new Vector3(-14f, 7f, 52f),
                new Vector3(10f, 7f, 52f),
                new Vector3(34f, 7f, 52f),
                new Vector3(56f, 7f, 52f),
            };
            pts.AddRange(SkiRouteBuilder.Helix(new Vector3(74f, 7f, 68f), 16f,
                270f, 270f, 0f, SkiRouteBuilder.SamplesForArc(16f, 270f)));
            pts.AddRange(new[]
            {
                new Vector3(58f, 7f, 60f),
                new Vector3(58f, 7f, 40f),
                new Vector3(58f, 7f, 22f),
                new Vector3(58f, 7f, 12f),
            });
            return pts.ToArray();
        }

        static Vector3[] RectPath(float x0, float z0, float x1, float z1, float y) =>
            new[]
            {
                new Vector3(x0, y, z0),
                new Vector3(x1, y, z0),
                new Vector3(x1, y, z1),
                new Vector3(x0, y, z1),
            };

        /// <summary>
        /// One berm skirt: an inclined slab from the plinth edge out and up to grade.
        /// Feathering the cut with geometry is what lets v1 touch no heightmap at all.
        /// </summary>
        static void Berm(ComplexPlan p, Vector3 innerCenter, Vector3 outDir, float length)
        {
            const float Run = 30f;
            const float Rise = PlinthSink + 1.5f;    // plinth top back up to grade
            const float Thickness = 8f;

            Vector3 slope = (outDir.normalized * Run + Vector3.up * Rise).normalized;
            float slant = Mathf.Sqrt(Run * Run + Rise * Rise);
            Vector3 side = Vector3.Cross(Vector3.up, outDir.normalized).normalized;
            Vector3 normal = Vector3.Cross(slope, side).normalized;
            if (normal.y < 0f) normal = -normal;

            Vector3 mid = innerCenter + slope * (slant * 0.5f);
            Quaternion q = Quaternion.LookRotation(slope, normal);
            p.chamfered.Add(new ChamferDef
            {
                center = mid - normal * (Thickness * 0.5f),
                size = new Vector3(length, Thickness, slant),
                euler = q.eulerAngles,
                chamfer = 0.6f,
                bucket = Bucket.Hull,
                collide = true,
            });
        }

        // ---------------------------------------------------------------- emission

        static void Assemble(ComplexPlan plan)
        {
            ValidatePlan(plan);

            var hull = new MeshBuilder(MeshUvMode.WorldAligned);
            var interior = new MeshBuilder();
            var floor = new MeshBuilder();
            var trim = new MeshBuilder();
            var glow = new MeshBuilder();
            var colliders = new List<BoxDef>();

            MeshBuilder Of(Bucket bucket)
            {
                switch (bucket)
                {
                    case Bucket.Interior: return interior;
                    case Bucket.Floor: return floor;
                    case Bucket.Trim: return trim;
                    case Bucket.Glow: return glow;
                    default: return hull;
                }
            }

            foreach (WallRun w in plan.walls)
                EmitWall(w, Of(w.bucket), interior, trim, colliders);
            foreach (Slab s in plan.slabs)
                EmitSlab(s, floor, colliders);
            foreach (ChamferDef d in plan.chamfered)
            {
                Of(d.bucket).ChamferBox(
                    Matrix4x4.TRS(d.center, Quaternion.Euler(d.euler), Vector3.one),
                    d.size, d.chamfer);
                if (d.collide)
                    colliders.Add(new BoxDef { center = d.center, size = d.size, euler = d.euler });
            }
            foreach (ParapetDef p in plan.parapets)
                EmitParapet(p, trim, colliders);
            foreach (BoxDef g in plan.glowStrips)
                glow.Box(Matrix4x4.TRS(g.center, Quaternion.Euler(g.euler), Vector3.one), g.size);

            // ---- persist the five bucket meshes.
            Mesh hullMesh = Save(hull, plan.name + "_hull");
            Mesh interiorMesh = Save(interior, plan.name + "_interior");
            Mesh floorMesh = Save(floor, plan.name + "_floor");
            Mesh trimMesh = Save(trim, plan.name + "_trim");
            Mesh glowMesh = Save(glow, plan.name + "_glow");

            // ---- hierarchy.
            var root = new GameObject(plan.name) { layer = GameLayers.BaseObject };

            RenderChild(root, "Mesh_Hull", hullMesh, "M_ComplexHull", "M_BaseHullAlpha");
            RenderChild(root, "Mesh_Interior", interiorMesh, "M_ComplexInterior", "M_Interior_Alpha");
            RenderChild(root, "Mesh_Floor", floorMesh, "M_ComplexFloor", "M_Floor");
            RenderChild(root, "Mesh_Trim", trimMesh, "M_ComplexTrim", "M_Trim_Alpha");
            RenderChild(root, "Mesh_Glow", glowMesh, "M_ComplexGlow", "M_TrimInterior_Alpha");

            var colliderRoot = new GameObject("Colliders");
            colliderRoot.transform.SetParent(root.transform, false);
            for (int i = 0; i < colliders.Count; i++)
            {
                BoxDef d = colliders[i];
                var go = new GameObject("Col_" + i.ToString("0000"));
                go.transform.SetParent(colliderRoot.transform, false);
                go.transform.SetLocalPositionAndRotation(d.center, Quaternion.Euler(d.euler));
                go.AddComponent<BoxCollider>().size = d.size;
                go.isStatic = true;
            }

            var collarRoot = new GameObject("Collars");
            collarRoot.transform.SetParent(root.transform, false);
            foreach (CollarDef c in plan.collars)
                EmitCollar(c, collarRoot.transform);

            var routeRoot = new GameObject("Routes");
            routeRoot.transform.SetParent(root.transform, false);
            int routeRenderVerts = 0, routeCollisionVerts = 0;
            float worstSeam = 0f;
            foreach (SkiRouteBuilder.RouteSpec spec in plan.routes)
            {
                SkiRouteBuilder.RouteMeshes routeMeshes = SkiRouteBuilder.Build(spec);
                routeRenderVerts += routeMeshes.renderVertexCount;
                routeCollisionVerts += routeMeshes.collisionVertexCount;
                worstSeam = Mathf.Max(worstSeam, routeMeshes.maxSeamDeg);
                EmitRoute(routeMeshes, routeRoot.transform);
            }

            var lightRoot = new GameObject("Lights");
            lightRoot.transform.SetParent(root.transform, false);
            foreach (LightDef l in plan.lights)
                AddLight(lightRoot, l);

            var anchorRoot = new GameObject("Anchors");
            anchorRoot.transform.SetParent(root.transform, false);
            foreach (AnchorDef a in plan.anchors)
            {
                var go = new GameObject(a.name);
                go.transform.SetParent(anchorRoot.transform, false);
                go.transform.SetLocalPositionAndRotation(a.pos, Quaternion.Euler(0f, a.yaw, 0f));
            }

            // Light budget, asserted on the BUILT hierarchy rather than on the plan:
            // the plan count is a promise, the component count is the fact SmokeRunner
            // and the scene budget will actually see.
            Light[] built = root.GetComponentsInChildren<Light>(true);
            int shadowedLights = 0;
            foreach (Light l in built)
                if (l.shadows != LightShadows.None) shadowedLights++;
            if (built.Length > MaxComplexLights || shadowedLights > MaxComplexShadowed)
            {
                UnityEngine.Object.DestroyImmediate(root);
                throw new InvalidOperationException("[BaseComplexForge] light budget breached: " +
                    built.Length + " punctual (max " + MaxComplexLights + "), " +
                    shadowedLights + " shadowed (max " + MaxComplexShadowed + ").");
            }

            // Layer pass LAST: everything is BaseObject, then the ski collision
            // children are re-stamped to InteriorSkiable. Order matters — a recursive
            // stamp after this would silently take the ski surfaces off layer 16 and
            // the glue probe would never see them again.
            SetLayerRecursive(root, GameLayers.BaseObject);
            StampSkiLayer(routeRoot.transform);

            GameObject asset = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath, out bool ok);
            UnityEngine.Object.DestroyImmediate(root);
            if (!ok || asset == null)
                throw new InvalidOperationException("[BaseComplexForge] Failed saving " + PrefabPath);

            Forge.Ok(PrefabPath + " (" + colliders.Count + " box colliders, " +
                     plan.routes.Count + " ski routes, " + plan.lights.Count + " lights, " +
                     plan.anchors.Count + " anchors; route verts " + routeRenderVerts +
                     " render / " + routeCollisionVerts + " collision; worst seam " +
                     worstSeam.ToString("F1") + " deg of " +
                     SkiRouteBuilder.MaxSeamDeviationDeg + ")");
        }

        static void ValidatePlan(ComplexPlan plan)
        {
            if (plan.lights.Count > MaxComplexLights)
                throw new InvalidOperationException("[BaseComplexForge] " + plan.name +
                    " breaks the light budget: " + plan.lights.Count + " punctual lights, max " +
                    MaxComplexLights + ". SmokeRunner's scene cap is 32 and the shipped scene " +
                    "already runs about 30 — this complex is emissive-lit by design.");

            var anchorNames = new HashSet<string>(StringComparer.Ordinal);
            bool flagPlatform = false;
            foreach (AnchorDef a in plan.anchors)
            {
                if (!anchorNames.Add(a.name))
                    throw new InvalidOperationException("[BaseComplexForge] duplicate anchor '" +
                        a.name + "' — SceneForge finds anchors by name.");
                if (a.name == "FlagPlatform_C") flagPlatform = true;
            }
            if (!flagPlatform)
                throw new InvalidOperationException("[BaseComplexForge] the reserved " +
                    "FlagPlatform_C anchor is missing; C2 promotes the site through it.");

            var routeNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (SkiRouteBuilder.RouteSpec r in plan.routes)
                if (!routeNames.Add(r.name))
                    throw new InvalidOperationException("[BaseComplexForge] duplicate route name '" +
                        r.name + "' — route meshes are saved by name and would overwrite.");

            // The whole point of C1: every primitive is in the building, not in a
            // side gauntlet. A missing one is a silent regression of the design.
            foreach (RoutePrimitive primitive in Enum.GetValues(typeof(RoutePrimitive)))
            {
                bool present = false;
                foreach (SkiRouteBuilder.RouteSpec r in plan.routes)
                    if (r.primitive == primitive) { present = true; break; }
                if (!present)
                    throw new InvalidOperationException("[BaseComplexForge] the complex no longer " +
                        "contains a " + primitive + " route. The base IS the test course: all " +
                        "eight primitives are required content, not a wish list.");
            }
        }

        static Mesh Save(MeshBuilder builder, string meshName) =>
            Forge.CreateAsset(builder.Build(meshName), MeshDir + meshName + ".asset");

        static void RenderChild(GameObject root, string childName, Mesh mesh,
                                string materialName, string fallbackName)
        {
            var go = new GameObject(childName);
            go.transform.SetParent(root.transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = LoadMatOr(materialName, fallbackName);
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            go.isStatic = true;
        }

        static Material LoadMatOr(string materialName, string fallbackName)
        {
            var m = AssetDatabase.LoadAssetAtPath<Material>(MatDir + materialName + ".mat");
            if (m != null) return m;
            Debug.LogWarning("[BaseComplexForge] material " + materialName +
                             " missing; falling back to " + fallbackName +
                             " (run ForgeMaterials).");
            m = AssetDatabase.LoadAssetAtPath<Material>(MatDir + fallbackName + ".mat");
            if (m == null)
                throw new InvalidOperationException("[BaseComplexForge] Missing material " +
                    materialName + " and fallback " + fallbackName + " — run ForgeMaterials first.");
            return m;
        }

        /// <summary>
        /// One wall run as jamb / header / sill boxes around its portals, one
        /// BoxCollider per structural box. Every portal additionally gets THICK
        /// chamfered jambs and a header in the trim bucket — the single rule that
        /// stops a generated interior reading as a paper box, because an opening with
        /// no reveal has no thickness cue at any distance.
        /// </summary>
        static void EmitWall(WallRun w, MeshBuilder bucket, MeshBuilder interiorBucket,
                             MeshBuilder trimBucket, List<BoxDef> colliders)
        {
            Vector2 d2 = (w.b - w.a).normalized;
            float len = Vector2.Distance(w.a, w.b);
            var d3 = new Vector3(d2.x, 0f, d2.y);
            var a3 = new Vector3(w.a.x, w.baseY, w.a.y);
            Vector3 n3 = Vector3.Cross(Vector3.up, d3);
            Quaternion q = Quaternion.LookRotation(d3);

            void SegBox(MeshBuilder mb, float s0, float s1, float y0, float y1,
                        float thickness, float lateral, bool collide)
            {
                if (s1 - s0 < 0.01f || y1 - y0 < 0.01f) return;
                Vector3 center = a3 + d3 * ((s0 + s1) * 0.5f) + n3 * lateral +
                                 Vector3.up * ((y0 + y1) * 0.5f);
                var size = new Vector3(thickness, y1 - y0, s1 - s0);
                mb.Box(Matrix4x4.TRS(center, q, Vector3.one), size);
                if (collide && colliders != null)
                    colliders.Add(new BoxDef { center = center, size = size, euler = q.eulerAngles });
            }

            var ordered = new List<Portal>(w.portals);
            ordered.Sort((x, y) => x.center.CompareTo(y.center));

            void EmitRun(MeshBuilder mb, float thickness, float lateral, bool collide, float widen)
            {
                float cursor = 0f;
                foreach (Portal op in ordered)
                {
                    float ow = op.width + widen;
                    float oh = op.height + widen * 0.5f;
                    float sill = Mathf.Max(0f, op.sillY - widen * 0.25f);
                    float s0 = op.center - ow * 0.5f, s1 = op.center + ow * 0.5f;
                    SegBox(mb, cursor, s0, 0f, w.height, thickness, lateral, collide);
                    SegBox(mb, s0, s1, sill + oh, w.height, thickness, lateral, collide);
                    SegBox(mb, s0, s1, 0f, sill, thickness, lateral, collide);
                    cursor = Mathf.Max(cursor, s1);
                }
                SegBox(mb, cursor, len, 0f, w.height, thickness, lateral, collide);
            }

            EmitRun(bucket, w.thickness, 0f, collide: true, widen: 0f);
            if (Mathf.Abs(w.linerOffset) > 0.001f && interiorBucket != null)
            {
                EmitRun(interiorBucket, 0.08f, w.linerOffset, collide: false, widen: 0.35f);
                if (w.linerBoth)
                    EmitRun(interiorBucket, 0.08f, -w.linerOffset, collide: false, widen: 0.35f);
            }

            // Thick chamfered reveals. The jamb box is deliberately WIDER than the
            // wall so it reads from both faces without any face-side logic.
            if (trimBucket != null)
            {
                float jambThickness = w.thickness + 1.1f;
                const float JambWidth = 1.1f;
                const float Chamfer = 0.3f;
                foreach (Portal op in ordered)
                {
                    float s0 = op.center - op.width * 0.5f, s1 = op.center + op.width * 0.5f;
                    float y0 = w.baseY + op.sillY;
                    float y1 = y0 + op.height;

                    void Jamb(float c0, float c1, float b0, float b1)
                    {
                        if (c1 - c0 < 0.01f || b1 - b0 < 0.01f) return;
                        Vector3 center = new Vector3(w.a.x, 0f, w.a.y) +
                                         d3 * ((c0 + c1) * 0.5f) +
                                         Vector3.up * ((b0 + b1) * 0.5f);
                        trimBucket.ChamferBox(Matrix4x4.TRS(center, q, Vector3.one),
                            new Vector3(jambThickness, b1 - b0, c1 - c0), Chamfer);
                    }
                    Jamb(s0 - JambWidth, s0, y0 - 0.4f, y1 + JambWidth);      // left reveal
                    Jamb(s1, s1 + JambWidth, y0 - 0.4f, y1 + JambWidth);      // right reveal
                    Jamb(s0 - JambWidth, s1 + JambWidth, y1, y1 + JambWidth); // header
                    Jamb(s0 - JambWidth, s1 + JambWidth, y0 - 0.4f, y0);      // sill lip
                }
            }

            if (w.coveRadius > 0.001f)
            {
                if (w.coveSide >= 0) EmitCove(w, +1, interiorBucket, colliders, ordered, len);
                if (w.coveSide <= 0) EmitCove(w, -1, interiorBucket, colliders, ordered, len);
            }
        }

        /// <summary>
        /// Cove fillet along a wall/floor junction: a concave quarter-round that fills
        /// the 90-degree corner from OUTSIDE the arc, so the exposed surface curves
        /// away from the room rather than bulging into it.
        ///
        /// Its collision is ONE 45-degree box tangent to the arc, which under-fills
        /// everywhere except the tangent line. That direction is chosen on purpose:
        /// an over-filled cove would push a skier off a surface they can see is clear.
        ///
        /// THE COVE BREAKS AT EVERY DOORWAY. A cove is where a wall meets a floor, and
        /// there is no wall in a portal — running it straight through put a 0.9 m
        /// chamfer bar across the threshold of every opening in the building, which is
        /// both wrong to look at and a trip hazard the traversal gate rightly refused.
        /// Only openings that actually reach the cove (their sill is below
        /// floor + radius) break it, so a high window or an upper-level portal leaves
        /// the run below it continuous.
        /// </summary>
        static void EmitCove(WallRun w, int side, MeshBuilder bucket, List<BoxDef> colliders,
                             List<Portal> portals, float runLength)
        {
            if (bucket == null) return;
            float rc = w.coveRadius;
            Vector2 d2 = (w.b - w.a).normalized;
            var d3 = new Vector3(d2.x, 0f, d2.y);
            Vector3 n3 = Vector3.Cross(Vector3.up, d3) * side;
            float half = w.thickness * 0.5f;
            Vector3 origin = new Vector3(w.a.x, w.coveFloorY, w.a.y) + n3 * half;

            // Profile in the loft frame. Authored symmetric in x, with the corner
            // direction folded into the spine offset above; a mirrored cove is still
            // a cove.
            const int Bands = 6;
            var profile = new List<Vector2>(Bands + 4)
            {
                new Vector2(rc, 0f),
                new Vector2(0f, 0f),
                new Vector2(0f, rc),
            };
            for (int i = 0; i <= Bands; i++)
            {
                float a = Mathf.Lerp(180f, 270f, i / (float)Bands) * Mathf.Deg2Rad;
                profile.Add(new Vector2(rc + rc * Mathf.Cos(a), rc + rc * Mathf.Sin(a)));
            }
            Vector2[] profilePoints = profile.ToArray();
            Vector3 diagonal = (n3 + Vector3.up).normalized;
            Quaternion q = Quaternion.LookRotation(d3, diagonal);

            // The gap each doorway takes out of the run. The extra margin clears the
            // chamfered jamb the portal also carries, so the reveal reads clean.
            const float DoorMargin = 1.4f;
            var spans = new List<Vector2>();      // (start, end) along the run
            float cursor = 0f;
            if (portals != null)
            {
                foreach (Portal op in portals)
                {
                    if (w.baseY + op.sillY >= w.coveFloorY + rc) continue;   // high opening
                    float s0 = op.center - op.width * 0.5f - DoorMargin;
                    float s1 = op.center + op.width * 0.5f + DoorMargin;
                    if (s0 > cursor) spans.Add(new Vector2(cursor, s0));
                    cursor = Mathf.Max(cursor, s1);
                }
            }
            if (cursor < runLength) spans.Add(new Vector2(cursor, runLength));

            foreach (Vector2 span in spans)
            {
                float length = span.y - span.x;
                if (length < 0.5f) continue;
                Vector3 a3 = origin + d3 * span.x;
                Vector3 b3 = origin + d3 * span.y;
                bucket.Loft(new[] { a3, b3 }, profilePoints, null, null, null, capEnds: true);
                colliders.Add(new BoxDef
                {
                    center = (a3 + b3) * 0.5f + diagonal * (0.414f * rc - rc * 0.5f),
                    size = new Vector3(2f * rc, rc, length),
                    euler = q.eulerAngles,
                });
            }
        }

        static void EmitSlab(Slab s, MeshBuilder bucket, List<BoxDef> colliders)
        {
            var center = new Vector3(s.rect.center.x, s.topY - s.thickness * 0.5f, s.rect.center.y);
            var size = new Vector3(s.rect.width, s.thickness, s.rect.height);
            bucket.Box(center, size);
            colliders.Add(new BoxDef { center = center, size = size, euler = Vector3.zero });
        }

        /// <summary>
        /// Lofted parapet with a recessed groove on both faces. The groove is what
        /// gives a 1.2 m rail a shadow line at 40 m; a flat slab of the same size
        /// reads as a placeholder from any distance.
        /// </summary>
        static void EmitParapet(ParapetDef def, MeshBuilder bucket, List<BoxDef> colliders)
        {
            var path = new List<Vector3>(def.path);
            if (def.closed) path.Add(def.path[0]);

            float w = def.width * 0.5f;
            float h = def.height;
            float g = Mathf.Clamp(def.grooveDepth, 0.02f, w * 0.5f);
            var profile = new[]
            {
                new Vector2(-w, 0f),
                new Vector2(w, 0f),
                new Vector2(w, h * 0.34f),
                new Vector2(w - g, h * 0.40f),
                new Vector2(w - g, h * 0.60f),
                new Vector2(w, h * 0.66f),
                new Vector2(w, h),
                new Vector2(-w, h),
                new Vector2(-w, h * 0.66f),
                new Vector2(-w + g, h * 0.60f),
                new Vector2(-w + g, h * 0.40f),
                new Vector2(-w, h * 0.34f),
            };

            for (int i = 0; i < path.Count - 1; i++)
            {
                Vector3 a = path[i], b = path[i + 1];
                Vector3 delta = b - a;
                if (delta.sqrMagnitude < 0.0001f) continue;
                bucket.Loft(new[] { a, b }, profile, null, null, null, capEnds: true);
                colliders.Add(new BoxDef
                {
                    center = (a + b) * 0.5f + Vector3.up * (h * 0.5f),
                    size = new Vector3(def.width, h, delta.magnitude),
                    euler = Quaternion.LookRotation(delta.normalized).eulerAngles,
                });
            }
        }

        /// <summary>
        /// The flat annulus between the bowl's circular rim and the square deck
        /// aperture. Emitted as its own mesh with its own MeshCollider rather than
        /// folded into the floor bucket, because a fan of trapezoids is precisely the
        /// shape a box collider cannot approximate.
        /// </summary>
        static void EmitCollar(CollarDef def, Transform parent)
        {
            var mb = new MeshBuilder();
            Vector3 Inner(float a) =>
                def.center + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * def.innerRadius;
            Vector3 Outer(float a)
            {
                float cx = Mathf.Cos(a), sz = Mathf.Sin(a);
                float t = def.halfSquare / Mathf.Max(Mathf.Abs(cx), Mathf.Abs(sz));
                return def.center + new Vector3(cx * t, 0f, sz * t);
            }

            Vector3 drop = Vector3.down * def.thickness;
            for (int j = 0; j < def.segments; j++)
            {
                float a0 = j / (float)def.segments * Mathf.PI * 2f;
                float a1 = (j + 1) / (float)def.segments * Mathf.PI * 2f;
                Vector3 i0 = Inner(a0), i1 = Inner(a1), o0 = Outer(a0), o1 = Outer(a1);
                mb.Quad(i0, i1, o1, o0);                                   // top, +Y
                mb.Quad(i0 + drop, o0 + drop, o1 + drop, i1 + drop);       // underside, -Y
            }

            Mesh mesh = Forge.CreateAsset(mb.Build(def.name, 40f), MeshDir + def.name + ".asset");
            var go = new GameObject("Collar_" + def.name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = Vector3.zero;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = LoadMatOr("M_ComplexFloor", "M_Floor");
            go.AddComponent<MeshCollider>().sharedMesh = mesh;
            go.isStatic = true;
        }

        /// <summary>
        /// One route piece: a render child (no collider) and a collision child (one
        /// MeshCollider, no renderer, layer InteriorSkiable). Splitting them is what
        /// keeps ColliderIdentityForge's "exactly one collider per object" rule true
        /// and what lets the dense render mesh cost physics nothing.
        /// </summary>
        static void EmitRoute(SkiRouteBuilder.RouteMeshes built, Transform parent)
        {
            Mesh render = Forge.CreateAsset(built.render, MeshDir + built.name + ".asset");
            Mesh collision = Forge.CreateAsset(built.collision,
                MeshDir + built.name + "_col.asset");

            var go = new GameObject(built.name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = render;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = LoadMatOr("M_ComplexFloor", "M_Floor");
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            go.isStatic = true;

            var col = new GameObject(built.name + "_col");
            col.transform.SetParent(go.transform, false);
            var mc = col.AddComponent<MeshCollider>();
            mc.sharedMesh = collision;
            col.isStatic = true;
        }

        static void AddLight(GameObject parent, LightDef def)
        {
            var go = new GameObject(def.name);
            go.transform.SetParent(parent.transform, false);
            go.transform.localPosition = def.pos;
            var l = go.AddComponent<Light>();
            l.type = LightType.Point;
            l.range = def.range;
            l.color = new Color(0.86f, 0.94f, 1f);
            l.shadows = LightShadows.None;      // MaxComplexShadowed = 0, enforced here
            l.intensity = UrpLightUnits.Punctual(def.lumen, 0f);
            var extra = go.AddComponent<UnityEngine.Rendering.Universal.UniversalAdditionalLightData>();
            extra.usePipelineSettings = true;
        }

        static void SetLayerRecursive(GameObject go, int layer)
        {
            go.layer = layer;
            foreach (Transform t in go.transform)
                SetLayerRecursive(t.gameObject, layer);
        }

        static void StampSkiLayer(Transform routeRoot)
        {
            foreach (MeshCollider mc in routeRoot.GetComponentsInChildren<MeshCollider>(true))
                mc.gameObject.layer = GameLayers.InteriorSkiable;
        }
    }
}
