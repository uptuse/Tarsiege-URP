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
            // RE-AUTHORED against the measured floor grid (see the ski chain's note).
            // Walk lanes: wall-room south corridor z -28 + west walkway x -96;
            // roller-corridor flat shoulder x -74; around the launch ramp's west
            // foot; OVER the ceiling-run descent shells at x -30 (jetpack hop —
            // the z 38..60 band from x -38 to +38 is continuous pipe); helix shaft
            // east-wall lane x 96.
            new Vector3(0f, 2.4f, -80f),
            new Vector3(0f, 0.8f, -62f),
            new Vector3(0f, 0.6f, -44f),
            new Vector3(-14f, 0.6f, -38f),
            new Vector3(-30f, 0.6f, -30f),
            new Vector3(-30f, 0.6f, -14f),
            new Vector3(-44f, 0.6f, -14f),
            new Vector3(-48f, 0.6f, -28f),
            new Vector3(-88f, 0.6f, -28f),
            new Vector3(-96f, 0.9f, -26f),
            new Vector3(-96f, 0.9f, -16f),
            new Vector3(-96f, 0.9f, -1f),
            new Vector3(-88f, 0.6f, 4f),
            new Vector3(-88f, 3.4f, 19f),     // over the first roller crest, in the portal
            new Vector3(-88f, 1.1f, 30f),     // the full ski-proven wave line — every
            new Vector3(-88f, 2.6f, 38f),     // shoulder cut-in clipped a banked face
            new Vector3(-88f, 3.6f, 43f),
            new Vector3(-88f, 2.0f, 49f),
            new Vector3(-88f, 1.0f, 55f),
            new Vector3(-88f, 2.2f, 62f),
            new Vector3(-88f, 3.6f, 68f),
            new Vector3(-88f, 2.8f, 74f),
            new Vector3(-88f, 1.4f, 79f),
            new Vector3(-78f, 0.4f, 88f),
            new Vector3(-72f, 2.6f, 88f),     // ramp lip
            new Vector3(-62f, 6.5f, 88f),     // the gap (air)
            new Vector3(-46f, 0.7f, 88f),     // landing runout
            new Vector3(-30f, 0.6f, 86f),     // berm foot off the runout
            new Vector3(-30f, 3.6f, 83f),     // up the berm slope
            new Vector3(-30f, 8.3f, 81.8f),   // pop above the near-vertical shell face
            new Vector3(-30f, 8.0f, 79.5f),   // crest descent shell 1 (top 7.5 at z 80)
            new Vector3(-30f, 7.8f, 60f),     // shell 2, spanning the z-74 gap in air
            new Vector3(-28f, 7.8f, 44f),     // shell 3
            new Vector3(-28f, 0.7f, 28f),     // long drop clear of the shell's south face
            new Vector3(0f, 0.6f, 26f),
            new Vector3(0f, 0.6f, 12f),
            new Vector3(0f, 0.6f, 4f),
            new Vector3(30f, 0.6f, 10f),
            new Vector3(48f, 0.6f, 10f),
            new Vector3(78f, 0.6f, 12f),
            new Vector3(96f, 0.6f, 8f),
            new Vector3(96f, 0.6f, -12f),
            new Vector3(96f, 0.6f, -26f),
            new Vector3(96f, 0.6f, -36f),
            new Vector3(56f, 0.6f, -37f),
            new Vector3(44f, 0.6f, -30f),
            new Vector3(30f, 0.6f, -30f),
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
            // The LAP, re-authored against measured surfaces the day TraversalMask
            // gained layer 16. Roller crests measured at z 16-19 / 41-45 / 65-71;
            // the section is waypointed densely so no chord dips into a wave.
            // Ceiling-leg Y is 29.8 (underside 33.0 minus rider + bank margin).
            // The tube section follows the new C-curve out the X-58 south portal.
            new Vector3(0f, 8.8f, -118f),
            new Vector3(0f, 4.9f, -96f),
            new Vector3(0f, 1.7f, -76f),
            new Vector3(0f, 0.5f, -60f),
            new Vector3(0f, 0.4f, -44f),
            new Vector3(-14f, 0.4f, -38f),
            new Vector3(-30f, 0.4f, -30f),
            new Vector3(-30f, 0.4f, -16f),
            new Vector3(-44f, 0.4f, -14f),
            new Vector3(-48f, 0.4f, -26f),
            new Vector3(-70f, 0.4f, -28f),
            new Vector3(-88f, 0.4f, -26f),
            new Vector3(-96f, 0.8f, -26f),    // corner: west, THEN north — the diagonal clipped the loop
            new Vector3(-96f, 0.8f, -16f),
            new Vector3(-96f, 0.8f, -1f),
            new Vector3(-88f, 0.4f, 4f),
            new Vector3(-88f, 2.2f, 12f),
            new Vector3(-88f, 3.6f, 17f),     // crest 1 (waves bank up to the west: +0.6 over centre-ray)
            new Vector3(-88f, 1.8f, 25f),
            new Vector3(-88f, 1.1f, 30f),
            new Vector3(-88f, 2.6f, 38f),
            new Vector3(-88f, 3.6f, 43f),     // crest 2
            new Vector3(-88f, 2.0f, 49f),
            new Vector3(-88f, 1.0f, 55f),
            new Vector3(-88f, 2.2f, 62f),
            new Vector3(-88f, 3.6f, 68f),     // crest 3
            new Vector3(-88f, 2.8f, 74f),
            new Vector3(-88f, 1.4f, 79f),
            new Vector3(-78f, 0.4f, 88f),
            new Vector3(-72f, 2.6f, 88f),     // ramp lip
            new Vector3(-62f, 6.5f, 88f),     // flight apex
            new Vector3(-46f, 0.7f, 88f),     // landing runout
            new Vector3(-38f, 0.4f, 88f),
            new Vector3(4f, 0.4f, 88f),
            new Vector3(28f, 0.9f, 88f),      // ascent foot
            new Vector3(34f, 4.5f, 88f),
            new Vector3(37.5f, 12f, 88f),     // curl, wall face
            new Vector3(37.5f, 22f, 88f),
            new Vector3(36f, 24.8f, 88f),     // rolling over (inner face 27.8)
            new Vector3(32f, 28.0f, 88f),     // (inner face 30.3)
            new Vector3(26f, 30.2f, 88f),
            new Vector3(-4f, 30.2f, 87f),
            new Vector3(-28f, 29.0f, 80f),    // banked curve: underside dips to 32.0 here
            new Vector3(-36f, 29.0f, 70f),
            new Vector3(-42f, 29.0f, 58f),
            new Vector3(-38f, 29.4f, 41f),
            new Vector3(-40f, 6.8f, 27f),     // descent curl
            new Vector3(-40f, 0.6f, 46f),
            new Vector3(-28f, 0.7f, 54f),
            new Vector3(0f, 0.5f, 52f),       // the z-52 pipe corridor into the tube
            new Vector3(24f, 0.5f, 52f),
            new Vector3(38f, 0.6f, 52f),
            new Vector3(52.1f, 0.6f, 46.1f),  // C-curve
            new Vector3(58f, 0.6f, 32f),
            new Vector3(58f, 0.5f, 22f),
            new Vector3(56f, 0.4f, 14f),
            new Vector3(44f, 0.4f, 10f),
            new Vector3(30f, 0.4f, 4f),
            new Vector3(30f, 0.4f, -30f),
            new Vector3(14f, 0.4f, -38f),
            new Vector3(0f, 0.4f, -44f),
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

        struct Slab { public Rect rect; public float topY, thickness; public bool ceiling; }

        struct BoxDef { public Vector3 center, size, euler; }

        struct ChamferDef
        {
            public Vector3 center, size, euler;
            public float chamfer;
            public Bucket bucket;
            public bool collide;
        }

        /// <summary>
        /// A swept solid: a closed 2D section carried along a spine by
        /// parallel-transported frames, optionally scaled per station. This is the
        /// whole exterior-massing v3 vocabulary — every rounded band, tapered block
        /// and arch is one of these. See <see cref="EmitLoftShell"/> for the frame
        /// convention and <see cref="RoundRect"/>/<see cref="FilletClosed"/> for how
        /// the large-radius rounding is authored.
        /// </summary>
        struct LoftDef
        {
            public Vector3[] spine;
            public Vector2[] section;    // CLOSED, counter-clockwise, EVEN count
            public float[] scaleX, scaleY;
            public Bucket bucket;
            public bool capEnds;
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
            public readonly List<LoftDef> lofts = new List<LoftDef>();
            /// <summary>Collision-only boxes: the lofts render rounded, collide boxy.</summary>
            public readonly List<BoxDef> colliderBoxes = new List<BoxDef>();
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
        ///
        /// EXTERIOR MASSING v3 (see the exterior-massing section below). No room, slab,
        /// portal, route, anchor or level height moves — the whole pass is outside the
        /// wall centrelines. Nine rounded swept masses replace v2's ~36 chamfered
        /// boxes: one foundation, one skirt band, one battered cladding band, one
        /// cornice, one hero tower, two roof crowns, four facade ribs, one entry arch
        /// and its lintel. Roofline west to east: cornice 53 · corridor crown 70 ·
        /// tube crown 66 · the helix shaft carries the hero tower to 102.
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
            // North facade in THREE runs so the middle span can step down. Every other
            // outer wall encloses a room ceilinged at RoofY (44), so shortening one
            // opens a slot straight into that room; the gallery ceilings at 36, which
            // makes its span the only one in the building allowed to drop. 46 / 41 / 46
            // across the face, with the two dividers left standing proud as fins at the
            // notch edges and the gallery's 36 m roof court read as a sunken yard.
            W(-100f, 100f, -68f, 100f, ShellBase, ShellHeight, Bucket.Hull, +0.95f,
              cove: 3f, coveSide: +1, coveFloor: DeckY);                    // north outer, corridor block
            W(-68f, 100f, 44f, 100f, ShellBase, ShellHeight - 5f, Bucket.Hull, +0.95f,
              cove: 3f, coveSide: +1, coveFloor: DeckY);                    // north outer, gallery step (top 41)
            W(44f, 100f, 100f, 100f, ShellBase, ShellHeight, Bucket.Hull, +0.95f,
              cove: 3f, coveSide: +1, coveFloor: DeckY);                    // north outer, tube block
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
            // Ceiling variant: identical geometry, routed to a brighter/cooler
            // material so overhead planes read as "sky" and the floor-wall-ceiling
            // gradient gives depth in emissive-only interiors.
            void SC(float x, float z, float w, float d, float topY, float thickness) =>
                p.slabs.Add(new Slab
                {
                    rect = new Rect(x, z, w, d),
                    topY = topY,
                    thickness = thickness,
                    ceiling = true,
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

            SC(-40f, -58f, 16f, 78f, RoofY, 1.2f);       // roof ring, west band (ceiling)
            SC(24f, -58f, 16f, 78f, RoofY, 1.2f);        // roof ring, east band (ceiling)
            SC(-24f, -58f, 48f, 14f, RoofY, 1.2f);       // roof ring, south band (ceiling)
            SC(-24f, 4f, 48f, 16f, RoofY, 1.2f);         // roof ring, north band (ceiling, oculus between)

            S(40f, -40f, 60f, 60f, DeckY, 1.5f);         // helix shaft floor
            S(-100f, -40f, 60f, 60f, DeckY, 1.5f);       // quarter-pipe room floor
            SC(-100f, -40f, 60f, 60f, RoofY, 1.5f);      // quarter-pipe room ceiling
            S(-100f, 20f, 32f, 80f, DeckY, 1.5f);        // roller / launch corridor floor
            SC(-100f, 20f, 32f, 80f, RoofY, 1.5f);       // roller / launch corridor ceiling
            S(-68f, 20f, 112f, 80f, DeckY, 1.5f);        // gallery floor
            SC(-68f, 20f, 112f, 80f, 36f, 1.5f);         // gallery ceiling (ribbon backs onto it)
            S(44f, 20f, 56f, 80f, DeckY, 1.5f);          // exit-tube shaft floor
            SC(44f, 20f, 56f, 80f, RoofY, 1.5f);         // exit-tube shaft ceiling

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

            // ------------------------------------------------ exterior massing (v3)
            //
            // v2 rebuilt the SILHOUETTE out of ~36 chamfered boxes — hero tower, two
            // crowns, eight cornices, ten buttresses, a four-part maw, a seven-part
            // skirt, two foundation tiers — and the owner's read was still "a bunch of
            // little pieces put together". v3 rebuilds the VOCABULARY instead. The
            // brief, verbatim: "carved out of marble — not the material, the idea:
            // really smooth, one cohesive building. No hard angles, everything rounded
            // off," plus "the base looks small — more vertical height, taper towards
            // the top."
            //
            // Three rules follow from that, and they are why this section looks nothing
            // like v2:
            //
            //   FEWER AND BIGGER. Nine masses, not thirty-six. Four facades of cornice
            //   became ONE band swept round the whole building; seven skirt boxes
            //   became ONE; three stacked tower blocks became ONE continuous taper;
            //   jaws + visor + headboard became ONE arch. Where two masses still meet,
            //   the joint is buried inside a third (the ribs die into the cornice
            //   swell, the tower's rolled foot sits inside the cornice) rather than
            //   left as a lit ledge — a stepped tower with seams reads as three boxes.
            //
            //   ROUNDED IN METRES. Every edge is a circular fillet of 2-9 m, and the
            //   swept corners come out at 12-19 m because a sweep's outer radius is the
            //   path fillet PLUS the projection. ChamferBox could not do this: it
            //   bevels only the four vertical edges, once, at a hard 45 degrees, and
            //   1.2 m of bevel on a 60 m wall is invisible from the pass.
            //
            //   TAPER OUTSIDE THE WALLS. No wall, room, slab, portal, route, anchor or
            //   level height moves — the batter is a CLADDING band standing off the
            //   vertical walls, 7.8 degrees over its 35 m, and the tower/crowns taper
            //   on top of the roofline. Roofline reads 53 across the site, 66 and 70 at
            //   the crowns, 102 at the tower: up from v2's 71.5, with the envelope's
            //   110 still 8 m clear.
            //
            // Everything structural here is Bucket.Hull and collides. The outside of a
            // base is ski terrain in this game, so a mass a rider can reach is a mass a
            // rider can ride, and rounded IS the feature — every one of these surfaces
            // is skiable. Colliders stay boxy (see SweptSection/TaperedMass): the shell
            // is rounded, the collider is within ~0.5 m of it, which is the same deal
            // the plinth and berms already take.
            //
            // The one geometric subtlety worth keeping in your head: the cladding
            // stands 2.4 m OFF the wall face, because that stand-off is what buys the
            // 7 m path fillets that make the corners round (see PerimeterPath). That
            // leaves a sealed slot behind it, capped by the cornice above and the
            // foundation below — and filled with COLLISION so nothing can fall in.

            Vector2[] Section(Vector2[] points, float[] radii) =>
                FilletClosed(points, radii, 5);

            // Seam-light ribbon: a rounded bar sitting just proud of a hull surface.
            Vector2[] Ribbon(float outward, float halfWide, float halfTall)
            {
                Vector2[] bar = RoundRect(halfWide, halfTall, halfTall * 0.55f, 3);
                for (int i = 0; i < bar.Length; i++) bar[i].x -= outward;
                return bar;
            }

            // ---- 1. FOUNDATION. Site C is a ridge crest: the sampled grade falls to
            // 70 m BELOW the deck at the SE quarter (terrain y 216 vs root 286.7), so
            // without this the whole building hovers over the valley from below. v2
            // used two chamfered tiers with a visible step between them; v3 is ONE
            // tapered mass with a rolled foot, a dam flare that grows out of the ground
            // rather than a pedestal the building is parked on. Top stays at -25: the
            // deepest playable surface is the bowl pan at -9 and the plinth boxes stop
            // at -27.5, so nothing playable is cut.
            TaperedMass(p,
                new[] { new Vector3(0f, -96f, -10f), new Vector3(0f, -60f, -10f),
                        new Vector3(0f, -34f, -10f), new Vector3(0f, -25f, -10f) },
                new[] { 114f, 110f, 105.5f, 103.5f },
                new[] { 118f, 114f, 109.5f, 107.5f },
                cornerRadius: 24f, bottomRoll: 6f, topRoll: 0f,
                bucket: Bucket.Hull, collide: true);

            // ---- 2. THE HULL. Two swept bands and one cornice, all on the same
            // perimeter path, together forming a single carved elevation from y -30 to
            // y 53 with no horizontal joint anywhere in it.
            //
            //   SKIRT   -30..6   projects 8.0 -> 7.6   half-buried, near-plumb base
            //   CLADDING  6..41  projects 7.6 -> 3.6   the batter, 6.5 degrees
            //   CORNICE  41..53  projects 3.6 -> 8.0 -> 5.0, top rolled over
            //
            // The skirt's top projection and the cladding's bottom projection are the
            // SAME number on purpose: the two bands are flush at y 6 and read as one
            // surface that changes slope, which is where the lower seam light goes. The
            // cornice picks up the cladding's 3.6 exactly, swells to an 8 m overhang and
            // rolls back — one continuous brow instead of v2's eight cornice boxes.
            //
            // Nothing here projects past 8 m, and that ceiling is structural: see the
            // concave-radius note on PerimeterPath. The re-entrant corners cannot fillet
            // wider than 8.82 m, and a projection above that folds the swept surface.
            //
            // Stand-offs differ by design (see SweptSection): the two lower bands stand
            // 2.4-3.0 m off the wall to buy 7 m convex fillets, the cornice touches the
            // wall head at 0.5 m and therefore runs its own 2.5 m-filleted path.
            Vector2[] hullPath = PerimeterPath(7f, 12f);
            Vector2[] cornicePath = PerimeterPath(2.5f, 12f);

            SweptSection(p, hullPath, -12f, Section(
                new[] { new Vector2(-8f, -18f), new Vector2(-3f, -18f),
                        new Vector2(-3f, 18f), new Vector2(-7.6f, 18f) },
                new[] { 3.5f, 0f, 0f, 2f }),
                // One slice: the skirt only loses 0.4 m of projection over its 36 m,
                // so a single box tracks it to +/-0.2 m. The cladding above needs 5.
                Bucket.Hull, collideSlices: 1, collideInner: 0f);

            SweptSection(p, hullPath, 23.5f, Section(
                new[] { new Vector2(-7.6f, -17.5f), new Vector2(-2.4f, -17.5f),
                        new Vector2(-2.4f, 17.5f), new Vector2(-3.6f, 17.5f) },
                new[] { 2f, 0f, 0f, 3f }),
                Bucket.Hull, collideSlices: 5, collideInner: 0f);

            SweptSection(p, cornicePath, 47f, Section(
                new[] { new Vector2(-3.6f, -6f), new Vector2(-0.5f, -6f),
                        new Vector2(-0.5f, 6f), new Vector2(-5f, 6f),
                        new Vector2(-8f, -1.5f) },
                new[] { 2.5f, 0f, 0f, 3f, 4f }),
                Bucket.Hull, collideSlices: 4, collideInner: -0.5f);

            // Seam lights: TWO continuous lines round the whole building instead of
            // v2's twenty-odd face slots. This is the Broadside move — a base is read
            // at night by the line where its masses change, not by punched windows.
            SweptSection(p, hullPath, 6f, Ribbon(7.95f, 0.45f, 0.35f),
                         Bucket.Glow, collideSlices: 0, collideInner: 0f);
            SweptSection(p, hullPath, 40.6f, Ribbon(4f, 0.4f, 0.3f),
                         Bucket.Glow, collideSlices: 0, collideInner: 0f);

            // ---- 3. HERO TOWER over the helix shaft. v2 stacked three shrinking boxes
            // to 71.5 with a lit ledge at each setback. v3 is ONE mass tapering 38 m
            // half-width to 16 over 58 m of rise, topped out at 102 — the owner asked
            // for more height and a taper, and a single continuous taper is also the
            // only version that cannot read as a stack. Its foot rolls over a 2.5 m
            // fillet where it meets the shaft roofline, which is the joint that used to
            // be a hard step. The shaft is the only room with no ceiling slab, so this
            // mass IS its roof rather than floating over it.
            TaperedMass(p,
                new[] { new Vector3(70f, 44f, -11f), new Vector3(70f, 60f, -11f),
                        new Vector3(70f, 78f, -11f), new Vector3(70f, 92f, -11f),
                        new Vector3(70f, 102f, -11f) },
                new[] { 38f, 32f, 26f, 20f, 16f },
                new[] { 35f, 29.5f, 24f, 18.5f, 15f },
                cornerRadius: 9f, bottomRoll: 2.5f, topRoll: 6f,
                bucket: Bucket.Hull, collide: true);

            // ---- 4. ROOF CROWNS, likewise one tapered mass each, seated on their
            // room's own 44 m ceiling slab. Roofline across the site: 53 (cornice) /
            // 66 (tube) / 70 (corridor) / 102 (tower). The tube crown and the tower
            // OVERLAP in plan by 3 m on purpose — they fuse into one massif on the east
            // half rather than standing as two neighbours.
            TaperedMass(p,
                new[] { new Vector3(-86f, 44f, 60f), new Vector3(-86f, 58f, 60f),
                        new Vector3(-86f, 70f, 60f) },
                new[] { 21f, 17f, 12f }, new[] { 46f, 40f, 32f },
                cornerRadius: 8f, bottomRoll: 2f, topRoll: 5f,
                bucket: Bucket.Hull, collide: true);
            TaperedMass(p,
                new[] { new Vector3(76f, 44f, 62f), new Vector3(76f, 56f, 62f),
                        new Vector3(76f, 66f, 62f) },
                new[] { 30f, 24f, 17f }, new[] { 43f, 36f, 27f },
                cornerRadius: 8f, bottomRoll: 2f, topRoll: 5f,
                bucket: Bucket.Hull, collide: true);

            // Crown and tower seam rings: a 0.6 m collar of glow sitting 0.35 m proud
            // of each taper. The mass behind it is solid, so only the protruding rim
            // shows — one clean line round a tapering form, which is the read v2 tried
            // to get with eight face slots.
            void SeamRing(float cx, float cz, float y, float hx, float hz, float radius)
                => TaperedMass(p,
                    new[] { new Vector3(cx, y - 0.3f, cz), new Vector3(cx, y + 0.3f, cz) },
                    new[] { hx + 0.35f, hx + 0.35f }, new[] { hz + 0.35f, hz + 0.35f },
                    cornerRadius: radius, bottomRoll: 0f, topRoll: 0f,
                    bucket: Bucket.Glow, collide: false);
            SeamRing(70f, -11f, 74f, 27.33f, 25.22f, 9f);     // tower waist
            SeamRing(-86f, 60f, 58f, 17f, 40f, 8f);           // corridor crown
            SeamRing(76f, 62f, 56f, 24f, 36f, 8f);            // tube crown

            // ---- 5. FACADE RIBS. v2 leaned ten battered piers on the facades; v3 uses
            // FOUR, each far bigger (22 m wide, 59 m tall) and rounded to a 3.5 m
            // radius on a 7.8 m depth — near half-round — so they read as fluting
            // carved out of the hull rather than as parts bolted onto it. They spring
            // from the skirt at y -14 and run up THROUGH the cornice's springing line
            // to 45.5, where the cornice swell reaches x 108 and the rib's outer face
            // is at 107.3: the top is swallowed whole, no exposed ledge, no joint.
            //
            // The spine LEANS 2.3 m so the rib's outer face keeps a constant 4 m proud
            // of the battered cladding beneath it. A plumb rib would grow more proud as
            // it rose and read as anti-batter, which is precisely the warehouse cue
            // this whole pass exists to kill.
            void Rib(float side, float cz)
            {
                TaperedMass(p,
                    new[] { new Vector3(side * 107.91f, -14f, cz),
                            new Vector3(side * 107.8f, 6f, cz),
                            new Vector3(side * 105.8f, 41f, cz),
                            new Vector3(side * 105.65f, 45.5f, cz) },
                    new[] { 3.91f, 3.8f, 1.8f, 1.65f },
                    new[] { 11f, 11f, 9.5f, 9f },
                    cornerRadius: 3.5f, bottomRoll: 3f, topRoll: 1.5f,
                    bucket: Bucket.Hull, collide: true);
            }
            Rib(-1f, -8f);
            Rib(-1f, 62f);
            Rib(1f, -8f);
            Rib(1f, 62f);

            // ---- 6. ENTRY ARCH. v2's maw was four masses — two battered jaws, an
            // angled visor and a headboard. v3 is ONE solid swept along an arch spine:
            // up the west leg, over a 28 m radius crown, down the east leg. Because the
            // section is parallel-transported, the same rounded rectangle that is 18 m
            // wide at the legs becomes the crown's THICKNESS, so scaling it to 0.55
            // over the crown thins the brow to 10 m without a second mass or a seam.
            //
            // CLEARANCE IS STILL THE WHOLE CONSTRAINT. The ski entry route runs the cut
            // at deck level, so nothing over X [-15,15] may come below y 16. The legs
            // stand at |x| 19..37 (4 m clear of the channel, and clear of the cut walls'
            // 15.9 m outer faces); the crown's underside is y 47. The arch's north face
            // lands ON the bowl's south centreline at z -58, which also plugs the open
            // end of the cladding's stand-off slot.
            const float ArchHalfX = 9f, ArchDepth = 15.5f, ArchRadius = 28f;
            const float ArchSpring = 24f, ArchZ = -73.5f, CrownScale = 0.55f;
            var archSpine = new List<Vector3>
            {
                new Vector3(-28f, -14f, ArchZ),
                new Vector3(-28f, 4f, ArchZ),
            };
            var archScale = new List<float> { 1f, 1f };
            const int ArchSteps = 18;
            for (int i = 0; i <= ArchSteps; i++)
            {
                float a = Mathf.PI * (1f - i / (float)ArchSteps);
                archSpine.Add(new Vector3(Mathf.Cos(a) * ArchRadius,
                                          ArchSpring + Mathf.Sin(a) * ArchRadius, ArchZ));
                archScale.Add(1f - (1f - CrownScale) * Mathf.Abs(Mathf.Sin(a)));
            }
            archSpine.Add(new Vector3(28f, 4f, ArchZ));
            archSpine.Add(new Vector3(28f, -14f, ArchZ));
            archScale.Add(1f);
            archScale.Add(1f);
            LoftMass(p, archSpine.ToArray(),
                     RoundRect(ArchHalfX, ArchDepth, 5f, 5),
                     archScale.ToArray(), Bucket.Hull, collide: true, stride: 3);

            // One light following the arch's inner edge the whole way round. Section x
            // is the arch's inner direction at every station — toward the centreline on
            // the legs, downward over the crown — so a single ribbon does what v2 spent
            // five box slots failing to do.
            LoftMass(p, archSpine.ToArray(),
                     Ribbon(-9.3f, 0.4f, 2.5f), archScale.ToArray(),
                     Bucket.Glow, collide: false, stride: 3);

            // ---- 7. ENTRY LINTEL. The one connective mass: a rounded brow spanning
            // X +/-34 from the arch back into the bowl's south facade, tying the maw to
            // the building instead of leaving it as a free-standing gate. Soffit y 34,
            // well above the channel's 16 m clearance line.
            LoftMass(p,
                     new[] { new Vector3(0f, 40f, -78f), new Vector3(0f, 40f, -58f) },
                     RoundRect(34f, 6f, 5f, 5), null,
                     Bucket.Hull, collide: true, stride: 1);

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
                new Vector3(26f, 7f, 52f),
                new Vector3(38f, 7f, 52f),
            };
            // A flowing 90-degree C-curve, replacing the 270-degree barrel. The
            // barrel was unfixable in this room: whatever its sweep, its exit
            // tangent pointed back across its own entry leg (the first cut crossed
            // at (58, 52); the "fixed" cut exited the west mouth straight into the
            // entry pipe 9 m away). This curve enters heading +X at z 52, curls
            // right around centre (38, 32) r 20, and exits heading -Z at x 58 —
            // dead-aligned with the cross wall's X-58 exit portal. The spiral
            // showcase lives on in the r3 helix ramp; this tube's job is FLOW.
            pts.AddRange(SkiRouteBuilder.Helix(new Vector3(38f, 7f, 32f), 20f,
                90f, -90f, 0f, SkiRouteBuilder.SamplesForArc(20f, 90f)));
            pts.AddRange(new[]
            {
                new Vector3(58f, 7f, 24f),
                new Vector3(58f, 7f, 16f),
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

        // ------------------------------------------------- rounded-form toolkit (v3)
        //
        // The exterior is authored as SWEPT SOLIDS with large-radius rounding, not as
        // chamfered boxes. ChamferBox bevels only the four vertical edges, at a single
        // hard 45 degrees, and 0.3-1.2 m of bevel on a 60 m wall is invisible at the
        // distance this building is read from — which is why the v2 exterior still
        // photographed as stacked trays. Everything below exists to make one carved
        // mass instead: circular fillets measured in METRES (3-19 m radii), profiles
        // swept along paths so a run of facade is ONE surface, and per-station scaling
        // so that surface can taper as it rises.

        /// <summary>
        /// Circular fillet at one polygon vertex: the arc tangent to both edges,
        /// sampled into <paramref name="segments"/> spans. Returns the points that
        /// REPLACE the vertex (just the vertex itself when the radius is 0, the corner
        /// is straight, or the corner doubles back).
        ///
        /// The radius is clamped to 49% of either neighbouring edge, so an authored
        /// radius that does not fit simply rounds as far as it can rather than
        /// inverting the corner — a silent self-intersection in a 700 m sweep is not
        /// something the eye finds until it is in a capture.
        /// </summary>
        static void AppendCornerArc(List<Vector2> into, Vector2 previous, Vector2 corner,
                                    Vector2 next, float radius, int segments)
        {
            Vector2 d0 = (previous - corner).normalized;
            Vector2 d1 = (next - corner).normalized;
            float angle = Mathf.Acos(Mathf.Clamp(Vector2.Dot(d0, d1), -1f, 1f));
            if (radius <= 0.0001f || angle < 0.001f || angle > Mathf.PI - 0.001f)
            {
                into.Add(corner);
                return;
            }

            float half = angle * 0.5f;
            float tangent = Mathf.Min(radius / Mathf.Tan(half),
                                      Mathf.Min((previous - corner).magnitude,
                                                (next - corner).magnitude) * 0.49f);
            float effective = tangent * Mathf.Tan(half);
            Vector2 start = corner + d0 * tangent;
            Vector2 end = corner + d1 * tangent;
            Vector2 centre = corner + (d0 + d1).normalized * (effective / Mathf.Sin(half));

            float a0 = Mathf.Atan2(start.y - centre.y, start.x - centre.x);
            float a1 = Mathf.Atan2(end.y - centre.y, end.x - centre.x);
            while (a1 - a0 > Mathf.PI) a1 -= 2f * Mathf.PI;
            while (a1 - a0 < -Mathf.PI) a1 += 2f * Mathf.PI;
            for (int s = 0; s <= segments; s++)
            {
                float a = Mathf.Lerp(a0, a1, s / (float)segments);
                into.Add(centre + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * effective);
            }
        }

        /// <summary>Round every vertex of a CLOSED polygon (sections).</summary>
        static Vector2[] FilletClosed(Vector2[] points, float[] radii, int segments)
        {
            var output = new List<Vector2>(points.Length * (segments + 1));
            int n = points.Length;
            for (int i = 0; i < n; i++)
                AppendCornerArc(output, points[(i - 1 + n) % n], points[i],
                                points[(i + 1) % n], radii[i], segments);
            return output.ToArray();
        }

        /// <summary>Round the interior vertices of an OPEN polyline (sweep paths).</summary>
        static Vector2[] FilletOpen(Vector2[] points, float[] radii, int segments)
        {
            var output = new List<Vector2>(points.Length * (segments + 1)) { points[0] };
            for (int i = 1; i < points.Length - 1; i++)
                AppendCornerArc(output, points[i - 1], points[i], points[i + 1],
                                radii[i], segments);
            output.Add(points[points.Length - 1]);
            return output.ToArray();
        }

        /// <summary>Counter-clockwise rounded rectangle, corner radius in METRES.</summary>
        static Vector2[] RoundRect(float halfX, float halfY, float radius, int segments)
        {
            float r = Mathf.Min(radius, Mathf.Min(halfX, halfY) * 0.98f);
            return FilletClosed(
                new[]
                {
                    new Vector2(-halfX, -halfY), new Vector2(halfX, -halfY),
                    new Vector2(halfX, halfY), new Vector2(-halfX, halfY),
                },
                new[] { r, r, r, r }, segments);
        }

        /// <summary>
        /// The exterior sweep spine: the OUTER WALL CENTRELINES, walked
        /// counter-clockwise (building interior on the left) and left OPEN at the entry
        /// channel, with every corner filleted.
        ///
        /// The CONVEX radius is a room-clearance budget, not a taste knob. A 90 degree
        /// fillet of radius R pulls the path 0.293*R INSIDE the corner, the room starts
        /// 0.9 m inside the centreline, and the band's own stand-off pushes it back out
        /// — so a band standing 2.4 m off the wall affords R = 7 while the cornice,
        /// which has to touch the wall head, affords only R = 2.5. Both still read as
        /// rounded from outside, because the OUTER corner radius is R plus the
        /// projection: 11-16 m on every corner of this building.
        ///
        /// The CONCAVE radius is a different constraint and gets its own argument: at a
        /// re-entrant corner the band offsets toward the arc centre, so its outer
        /// surface sweeps a radius of (R - projection). Let that go negative and the
        /// surface folds through itself — a bowtie of inverted faces that an AABB replay
        /// cannot see and a capture absolutely can. Keep concave R above the widest
        /// projection on the band. Note the 0.49 edge clamp inside AppendCornerArc caps
        /// the two re-entrant corners here at 8.82 m whatever you ask for, because the
        /// bump's flank is only 18 m long — which is why nothing on this path projects
        /// more than 8 m.
        /// </summary>
        static Vector2[] PerimeterPath(float convexRadius, float concaveRadius)
        {
            const float GapX = 16.6f;   // the entry channel needs |x| > 15 kept clear
            var points = new[]
            {
                new Vector2(GapX, -58f), new Vector2(40f, -58f), new Vector2(40f, -40f),
                new Vector2(100f, -40f), new Vector2(100f, 100f), new Vector2(-100f, 100f),
                new Vector2(-100f, -40f), new Vector2(-40f, -40f), new Vector2(-40f, -58f),
                new Vector2(-GapX, -58f),
            };
            float x = convexRadius, v = concaveRadius;
            return FilletOpen(points, new[] { 0f, x, v, x, x, x, x, v, x, 0f }, 6);
        }

        /// <summary>
        /// Parallel-transported frames along a spine — the same construction
        /// <see cref="MeshBuilder.Loft"/> uses, factored out because the collider pass
        /// needs the identical frames the render shell was built on. A frame that
        /// disagrees by a degree puts a 20 m collider box through a wall.
        /// </summary>
        static void LoftFrames(Vector3[] spine, out Vector3[] tangent,
                               out Vector3[] right, out Vector3[] up)
        {
            int n = spine.Length;
            tangent = new Vector3[n];
            right = new Vector3[n];
            up = new Vector3[n];
            for (int i = 0; i < n; i++)
            {
                Vector3 d = i == 0 ? spine[1] - spine[0]
                          : i == n - 1 ? spine[i] - spine[i - 1]
                          : spine[i + 1] - spine[i - 1];
                tangent[i] = d.normalized;
                if (i == 0)
                {
                    Vector3 upRef = Mathf.Abs(Vector3.Dot(tangent[0], Vector3.up)) > 0.92f
                        ? Vector3.forward : Vector3.up;
                    right[0] = Vector3.Cross(tangent[0], upRef).normalized;
                    up[0] = Vector3.Cross(right[0], tangent[0]);
                }
                else
                {
                    Quaternion q = Quaternion.FromToRotation(tangent[i - 1], tangent[i]);
                    right[i] = q * right[i - 1];
                    up[i] = q * up[i - 1];
                }
            }
        }

        /// <summary>Horizontal span of a CONVEX section at height y; false if it misses.</summary>
        static bool SectionSpanX(Vector2[] section, float y, out float minX, out float maxX)
        {
            minX = float.MaxValue;
            maxX = float.MinValue;
            int n = section.Length;
            for (int i = 0; i < n; i++)
            {
                Vector2 a = section[i], b = section[(i + 1) % n];
                if (Mathf.Abs(a.y - y) < 0.0001f)
                {
                    minX = Mathf.Min(minX, a.x);
                    maxX = Mathf.Max(maxX, a.x);
                }
                if ((a.y < y && b.y > y) || (b.y < y && a.y > y))
                {
                    float x = Mathf.Lerp(a.x, b.x, (y - a.y) / (b.y - a.y));
                    minX = Mathf.Min(minX, x);
                    maxX = Mathf.Max(maxX, x);
                }
            }
            return minX <= maxX;
        }

        /// <summary>
        /// One continuous swept band around a perimeter path — the skirt, the battered
        /// cladding, the cornice and the seam lights are all this.
        ///
        /// <paramref name="section"/> is authored in (INWARD, UP) metres relative to
        /// the spine, so a band that stands off the wall has its whole section at
        /// negative x. Collision is a stack of <paramref name="collideSlices"/> boxes
        /// per straight chord, each sized to the section's mean outer face across its
        /// own slice: the render shell is rounded and battered, the collider is boxy
        /// and within about half a metre of it, which is the deal the ski surfaces
        /// already take everywhere else on this building.
        ///
        /// <paramref name="collideInner"/> is deliberately separate from the section's
        /// own inner edge. The cladding stands 2.4 m off the wall to buy corner radius,
        /// which leaves a sealed slot behind it; filling that slot with COLLISION (not
        /// geometry) is what stops a jetpack finding a 70 m shaft with no floor.
        /// </summary>
        static void SweptSection(ComplexPlan p, Vector2[] path, float spineY,
                                 Vector2[] section, Bucket bucket,
                                 int collideSlices, float collideInner)
        {
            var spine = new Vector3[path.Length];
            for (int i = 0; i < path.Length; i++)
                spine[i] = new Vector3(path[i].x, spineY, path[i].y);

            p.lofts.Add(new LoftDef
            {
                spine = spine, section = section, bucket = bucket, capEnds = true,
            });
            if (collideSlices <= 0) return;

            float lowY = float.MaxValue, highY = float.MinValue;
            foreach (Vector2 v in section)
            {
                lowY = Mathf.Min(lowY, v.y);
                highY = Mathf.Max(highY, v.y);
            }

            // Straight chords: merge path stations while the run stays within 30 deg of
            // its own start direction. A straight chord has no error at any length, and
            // the corner fillets are small enough (7 m, 2.5 m) that a 30 deg chord across
            // one sags 0.24 m and 0.09 m — inside the half-metre the boxy-collider deal
            // is worth. Tightening this to 15 deg costs 130 more collider objects and
            // buys 0.1 m, which is why it is not 15.
            var chords = new List<int[]>();
            int start = 0;
            float straight = Mathf.Cos(30f * Mathf.Deg2Rad);
            while (start < path.Length - 1)
            {
                int end = start + 1;
                Vector2 baseDir = (path[start + 1] - path[start]).normalized;
                while (end < path.Length - 1 &&
                       Vector2.Dot(baseDir, (path[end + 1] - path[end]).normalized) >= straight &&
                       (path[end + 1] - path[start]).magnitude <= 120f)
                    end++;
                chords.Add(new[] { start, end });
                start = end;
            }

            foreach (int[] chord in chords)
            {
                Vector2 a = path[chord[0]], b = path[chord[1]];
                Vector3 a3 = new Vector3(a.x, spineY, a.y);
                Vector3 b3 = new Vector3(b.x, spineY, b.y);
                Vector3 dir = (b3 - a3).normalized;
                float length = (b3 - a3).magnitude;
                if (length < 0.5f) continue;
                Quaternion q = Quaternion.LookRotation(dir, Vector3.up);
                Vector3 outward = q * Vector3.right;      // local +X is the outer face
                for (int s = 0; s < collideSlices; s++)
                {
                    float y0 = Mathf.Lerp(lowY, highY, s / (float)collideSlices);
                    float y1 = Mathf.Lerp(lowY, highY, (s + 1) / (float)collideSlices);
                    if (!SectionSpanX(section, Mathf.Lerp(y0, y1, 0.02f),
                                      out float outer0, out _) ||
                        !SectionSpanX(section, Mathf.Lerp(y0, y1, 0.98f),
                                      out float outer1, out _))
                        continue;
                    float outer = (outer0 + outer1) * 0.5f;       // negative = outward
                    float thickness = collideInner - outer;
                    if (thickness < 0.05f) continue;
                    Vector3 centre = (a3 + b3) * 0.5f
                                     + outward * (-(collideInner + outer) * 0.5f)
                                     + Vector3.up * ((y0 + y1) * 0.5f);
                    p.colliderBoxes.Add(new BoxDef
                    {
                        center = centre,
                        size = new Vector3(thickness, y1 - y0, length),
                        euler = q.eulerAngles,
                    });
                }
            }
        }

        /// <summary>
        /// A vertical tapered mass with rounded corners and rolled-over ends — the hero
        /// tower, the two roof crowns, the foundation and the facade ribs.
        ///
        /// Stations are authored as (centre, halfX, halfZ) bottom to top and the
        /// section is one rounded rectangle scaled per station, so the corner radius
        /// tapers with the mass rather than staying a constant bevel. The rolls are
        /// true quarter-round fillets sampled at 0/30/60/90 degrees: they consume the
        /// first and last <paramref name="bottomRoll"/> / <paramref name="topRoll"/>
        /// metres of the mass, so the authored bottom and top are the real extents and
        /// a mass seated on a roofline does not sink through it.
        /// </summary>
        static void TaperedMass(ComplexPlan p, Vector3[] centres, float[] halfX,
                                float[] halfZ, float cornerRadius, float bottomRoll,
                                float topRoll, Bucket bucket, bool collide)
        {
            int authored = centres.Length;
            float bottomY = centres[0].y, topY = centres[authored - 1].y;

            Vector3 CentreAt(float y)
            {
                for (int i = 0; i < authored - 1; i++)
                    if (y <= centres[i + 1].y || i == authored - 2)
                    {
                        float t = Mathf.InverseLerp(centres[i].y, centres[i + 1].y, y);
                        return Vector3.Lerp(centres[i], centres[i + 1], Mathf.Clamp01(t));
                    }
                return centres[0];
            }
            float HalfAt(float[] source, float y)
            {
                for (int i = 0; i < authored - 1; i++)
                    if (y <= centres[i + 1].y || i == authored - 2)
                    {
                        float t = Mathf.InverseLerp(centres[i].y, centres[i + 1].y, y);
                        return Mathf.Lerp(source[i], source[i + 1], Mathf.Clamp01(t));
                    }
                return source[0];
            }

            var ys = new List<float>();
            var xs = new List<float>();
            var zs = new List<float>();
            void Station(float y, float inset)
            {
                float hx = HalfAt(halfX, y) - inset;
                float hz = HalfAt(halfZ, y) - inset;
                if (hx < 0.15f || hz < 0.15f) return;
                ys.Add(y); xs.Add(hx); zs.Add(hz);
            }

            float[] phis = { 0f, 30f, 60f, 90f };
            if (bottomRoll > 0.01f)
                foreach (float phi in phis)
                    Station(bottomY + bottomRoll * (1f - Mathf.Cos(phi * Mathf.Deg2Rad)),
                            bottomRoll * (1f - Mathf.Sin(phi * Mathf.Deg2Rad)));
            else Station(bottomY, 0f);

            for (int i = 0; i < authored; i++)
                if (centres[i].y > bottomY + bottomRoll + 0.01f &&
                    centres[i].y < topY - topRoll - 0.01f)
                    Station(centres[i].y, 0f);

            if (topRoll > 0.01f)
                for (int k = phis.Length - 1; k >= 0; k--)
                    Station(topY - topRoll * (1f - Mathf.Cos(phis[k] * Mathf.Deg2Rad)),
                            topRoll * (1f - Mathf.Sin(phis[k] * Mathf.Deg2Rad)));
            else Station(topY, 0f);

            int n = ys.Count;
            if (n < 2) return;   // rolls ate the whole mass; nothing to emit
            var spine = new Vector3[n];
            var scaleX = new float[n];
            var scaleZ = new float[n];
            float refX = xs[0], refZ = zs[0];
            for (int i = 0; i < n; i++)
            {
                refX = Mathf.Max(refX, xs[i]);
                refZ = Mathf.Max(refZ, zs[i]);
            }
            for (int i = 0; i < n; i++)
            {
                Vector3 c = CentreAt(ys[i]);
                spine[i] = new Vector3(c.x, ys[i], c.z);
                scaleX[i] = xs[i] / refX;
                scaleZ[i] = zs[i] / refZ;
            }

            // Spine +Y: the frame puts section x on world X and section y on world Z.
            p.lofts.Add(new LoftDef
            {
                spine = spine,
                section = RoundRect(refX, refZ, cornerRadius, 5),
                scaleX = scaleX, scaleY = scaleZ,
                bucket = bucket, capEnds = true,
            });
            if (!collide) return;

            for (int i = 0; i < n - 1; i++)
            {
                if (ys[i + 1] - ys[i] < 0.05f) continue;
                p.colliderBoxes.Add(new BoxDef
                {
                    center = new Vector3((spine[i].x + spine[i + 1].x) * 0.5f,
                                         (ys[i] + ys[i + 1]) * 0.5f,
                                         (spine[i].z + spine[i + 1].z) * 0.5f),
                    size = new Vector3(xs[i] + xs[i + 1], ys[i + 1] - ys[i],
                                       zs[i] + zs[i + 1]),
                    euler = Vector3.zero,
                });
            }
        }

        /// <summary>
        /// A mass swept along an arbitrary spine — the entry arch and its lintel. The
        /// section must be SYMMETRIC about both axes, because the collider boxes are
        /// sized from its bounds and centred on the spine.
        /// </summary>
        static void LoftMass(ComplexPlan p, Vector3[] spine, Vector2[] section,
                             float[] scaleX, Bucket bucket, bool collide, int stride)
        {
            p.lofts.Add(new LoftDef
            {
                spine = spine, section = section, scaleX = scaleX,
                bucket = bucket, capEnds = true,
            });
            if (!collide) return;

            float halfW = 0f, halfH = 0f;
            foreach (Vector2 v in section)
            {
                halfW = Mathf.Max(halfW, Mathf.Abs(v.x));
                halfH = Mathf.Max(halfH, Mathf.Abs(v.y));
            }
            LoftFrames(spine, out _, out _, out Vector3[] up);
            for (int i = 0; i + stride < spine.Length; i += stride)
            {
                int j = Mathf.Min(i + stride, spine.Length - 1);
                float length = (spine[j] - spine[i]).magnitude;
                if (length < 0.5f) continue;
                float sx = scaleX == null ? 1f : (scaleX[i] + scaleX[j]) * 0.5f;
                Vector3 dir = (spine[j] - spine[i]).normalized;
                Vector3 frameUp = (up[i] + up[j]).normalized;
                p.colliderBoxes.Add(new BoxDef
                {
                    center = (spine[i] + spine[j]) * 0.5f,
                    size = new Vector3(halfW * 2f * sx, halfH * 2f, length),
                    euler = Quaternion.LookRotation(dir, frameUp).eulerAngles,
                });
            }
        }

        /// <summary>
        /// Renders one <see cref="LoftDef"/> as quads. Deliberately NOT
        /// <see cref="MeshBuilder.Loft"/>: Loft writes its own (u = section fraction,
        /// v = path length) UVs, which on a 700 m sweep stretches M_ComplexHull's
        /// normal map into streaks running the whole facade. Emitting quads keeps the
        /// hull builder's WorldAligned triplanar UVs, and <see cref="Save"/> hands the
        /// hull mesh a 50 degree smoothing angle so these rounded facets weld smooth
        /// while real 90 degree edges stay crisp.
        /// </summary>
        static void EmitLoftShell(MeshBuilder mesh, LoftDef def)
        {
            Vector3[] spine = def.spine;
            Vector2[] section = def.section;
            int n = spine.Length, pn = section.Length;
            LoftFrames(spine, out _, out Vector3[] right, out Vector3[] up);

            Vector3 At(int i, int j)
            {
                Vector2 s = section[j % pn];
                float sx = def.scaleX == null ? 1f : def.scaleX[i];
                float sy = def.scaleY == null ? 1f : def.scaleY[i];
                return spine[i] + right[i] * (s.x * sx) + up[i] * (s.y * sy);
            }

            for (int i = 0; i < n - 1; i++)
                for (int j = 0; j < pn; j++)
                    mesh.Quad(At(i, j), At(i + 1, j), At(i + 1, j + 1), At(i, j + 1));

            if (!def.capEnds || (pn & 1) != 0) return;
            // Convex-section zip cap: pair the section's two halves into real quads.
            // A triangle fan would need degenerate quads, and a zero-area face poisons
            // the smoothing-angle weld with a fallback normal.
            for (int j = 0; j <= pn / 2 - 2; j++)
            {
                mesh.Quad(At(0, j), At(0, j + 1), At(0, pn - 2 - j), At(0, pn - 1 - j));
                mesh.Quad(At(n - 1, pn - 1 - j), At(n - 1, pn - 2 - j),
                          At(n - 1, j + 1), At(n - 1, j));
            }
        }

        // ---------------------------------------------------------------- emission

        static void Assemble(ComplexPlan plan)
        {
            ValidatePlan(plan);

            var hull = new MeshBuilder(MeshUvMode.WorldAligned);
            var interior = new MeshBuilder();
            var floor = new MeshBuilder();
            var ceiling = new MeshBuilder();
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
                EmitSlab(s, s.ceiling ? ceiling : floor, colliders);
            foreach (ChamferDef d in plan.chamfered)
            {
                Of(d.bucket).ChamferBox(
                    Matrix4x4.TRS(d.center, Quaternion.Euler(d.euler), Vector3.one),
                    d.size, d.chamfer);
                if (d.collide)
                    colliders.Add(new BoxDef { center = d.center, size = d.size, euler = d.euler });
            }
            foreach (LoftDef d in plan.lofts)
                EmitLoftShell(Of(d.bucket), d);
            colliders.AddRange(plan.colliderBoxes);
            foreach (ParapetDef p in plan.parapets)
                EmitParapet(p, trim, colliders);
            foreach (BoxDef g in plan.glowStrips)
                glow.Box(Matrix4x4.TRS(g.center, Quaternion.Euler(g.euler), Vector3.one), g.size);

            // ---- persist the six bucket meshes. The hull is the only one built with
            // a smoothing angle: its rounded exterior masses are emitted as quad strips
            // (for the WorldAligned triplanar UVs M_ComplexHull's normal map needs), and
            // without a normal weld a 5 m fillet reads as five flat facets. 50 degrees
            // welds the fillets AND leaves both real 90 degree edges and the existing
            // 45 degree ChamferBox bevels on the plinth and berms exactly as they were.
            Mesh hullMesh = Save(hull, plan.name + "_hull", smoothingAngleDeg: 50f);
            Mesh interiorMesh = Save(interior, plan.name + "_interior");
            Mesh floorMesh = Save(floor, plan.name + "_floor");
            Mesh ceilingMesh = Save(ceiling, plan.name + "_ceiling");
            Mesh trimMesh = Save(trim, plan.name + "_trim");
            Mesh glowMesh = Save(glow, plan.name + "_glow");

            // ---- hierarchy.
            var root = new GameObject(plan.name) { layer = GameLayers.BaseObject };

            RenderChild(root, "Mesh_Hull", hullMesh, "M_ComplexHull", "M_BaseHullAlpha");
            RenderChild(root, "Mesh_Interior", interiorMesh, "M_ComplexInterior", "M_Interior_Alpha");
            RenderChild(root, "Mesh_Floor", floorMesh, "M_ComplexFloor", "M_Floor");
            RenderChild(root, "Mesh_Ceiling", ceilingMesh, "M_ComplexCeiling", "M_ComplexFloor");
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

            // ---- boost strips (Mario-Kart pads for the glue circuit). AFTER the
            // layer pass, deliberately: the pads live on Ignore Raycast(2), outside
            // every simulation query mask — a trigger on a sim layer would be one
            // more unattributable collider, the exact class of latch the runtime
            // gauntlet caused. The kick itself is gated inside PlayerMotor on the
            // held glue latch, so nothing here can boost a walker.
            var padRoot = new GameObject("BoostPads");
            padRoot.transform.SetParent(root.transform, false);
            padRoot.layer = 2;
            // (pos, yaw, width, inverted) — strips across the ride line, in lap order.
            EmitBoostPad(padRoot.transform, new Vector3(0f, 0.45f, -100f), 0f, 12f, false);   // entry halfpipe, upper
            EmitBoostPad(padRoot.transform, new Vector3(0f, 0.12f, -72f), 0f, 12f, false);    // entry halfpipe, lower
            EmitBoostPad(padRoot.transform, new Vector3(0f, -8.85f, -20f), 0f, 10f, false);   // bowl pan
            EmitBoostPad(padRoot.transform, new Vector3(-60f, 0.12f, -13f), 90f, 10f, false); // wall-room approach
            EmitBoostPad(padRoot.transform, new Vector3(-88f, 0.35f, 8f), 0f, 10f, false);    // roller corridor, start
            EmitBoostPad(padRoot.transform, new Vector3(-88f, 0.45f, 62f), 0f, 10f, false);   // roller corridor, late
            EmitBoostPad(padRoot.transform, new Vector3(-8f, 0.12f, 88f), 90f, 12f, false);   // gallery runway to the ascent
            EmitBoostPad(padRoot.transform, new Vector3(20f, 1.65f, 52f), 90f, 10f, false);   // exit tube, straight leg
            EmitBoostPad(padRoot.transform, new Vector3(-10f, 30.9f, 84f), 90f, 8f, true);    // ceiling run, inverted leg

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

        static Mesh Save(MeshBuilder builder, string meshName,
                         float smoothingAngleDeg = 180f) =>
            Forge.CreateAsset(builder.Build(meshName, smoothingAngleDeg),
                              MeshDir + meshName + ".asset");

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

        /// <summary>
        /// One boost pad: a trigger volume carrying <see cref="GlueBoostPad"/> plus a
        /// thin emissive strip child. Everything on Ignore Raycast(2); the strip's
        /// primitive collider is destroyed (a stray collider here would either need
        /// registry identity or block the ride it decorates). `inverted` hangs the
        /// trigger BELOW the surface for ceiling strips — the rider is under it.
        /// </summary>
        static void EmitBoostPad(Transform parent, Vector3 pos, float yaw, float width,
                                 bool inverted)
        {
            var pad = new GameObject("BoostPad_" + parent.childCount);
            pad.transform.SetParent(parent, false);
            pad.transform.SetLocalPositionAndRotation(pos, Quaternion.Euler(0f, yaw, 0f));
            pad.layer = 2;
            var box = pad.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.size = new Vector3(width, 2.4f, 1.8f);
            box.center = new Vector3(0f, inverted ? -1.2f : 1.2f, 0f);
            pad.AddComponent<GlueBoostPad>();

            var strip = GameObject.CreatePrimitive(PrimitiveType.Cube);
            UnityEngine.Object.DestroyImmediate(strip.GetComponent<Collider>());
            strip.name = "Strip";
            strip.layer = 2;
            strip.transform.SetParent(pad.transform, false);
            strip.transform.localPosition = new Vector3(0f, inverted ? -0.05f : 0.05f, 0f);
            strip.transform.localScale = new Vector3(width, 0.1f, 1.5f);
            var mr = strip.GetComponent<MeshRenderer>();
            mr.sharedMaterial = LoadMatOr("M_ComplexBoost", "M_ComplexGlow");
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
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
