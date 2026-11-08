using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Data-driven enterable buildings v3 (two-storey). A BuildingPlan (wall runs
    /// with real openings and per-run baseY for upper floors, slabs, ramps, rooms,
    /// props, lights, anchors) is assembled into a
    /// prefab with per-material combined render meshes (exterior/interior/trim/
    /// trim-interior/floor), per-panel BoxColliders (never MeshColliders), interior
    /// lights on a powered root, an interior ambient-dimming box Volume, and named
    /// anchor transforms that SceneForge consumes — layout coordinates live here
    /// and only here. Also emits the wall_segment_v2 perimeter mesh and the
    /// ForceField_Large prefab spanning the 10 m vehicle door.
    /// Deterministic + idempotent: meshes are delete-then-create, prefabs are
    /// overwritten in place (GUID-stable).
    /// </summary>
    internal static class ArchitectureForge
    {
        const string PrefabDir = "Assets/Prefabs/Buildings/";
        const string BuildingMeshDir = "Assets/Meshes/Buildings/";
        const string MeshDir = "Assets/Meshes/";
        const string MatDir = "Assets/Materials/";
        const string InteriorProfilePath = "Assets/Settings/TarsiegeInteriorProfile.asset";

        // Interior floor height above the building origin (skirt/floor slab top).
        const float FloorTop = 0.4f;

        // ---------------------------------------------------------------- smoke API
        // Single source of truth for the SmokeRunner traversal (building-local
        // coordinates; transform through the placed building instance). Main path:
        // outside apron -> vehicle door -> annex bay -> corridor arch -> corridor ->
        // generator-hall door -> generator hall center -> west hall door -> ramp
        // base -> mezzanine ramp (waypoints ride the 24deg slope at +0.2 above the
        // deck, one waypoint exactly on the crest so no chord clips the upper
        // slab) -> ramp landing -> west mezzanine deck -> armory (v3 upper floor).
        internal static readonly Vector3[] TraversalMainLocal =
        {
            new Vector3(0f, 0.6f, -40f),
            new Vector3(0f, 0.6f, -32f),
            new Vector3(0f, 0.6f, -20f),
            new Vector3(0f, 0.6f, -8f),
            new Vector3(0f, 0.6f, -2f),
            new Vector3(0f, 0.6f, 4f),
            new Vector3(0f, 0.6f, 17f),
            new Vector3(-10f, 0.6f, 29f),   // toward the gen-hall west door
            new Vector3(-24f, 0.6f, 30f),   // ramp base apron (west flank)
            new Vector3(-24f, 4.6f, 19f),   // mid-ramp (surface 4.4 + 0.2)
            new Vector3(-24f, 8.6f, 10f),   // ramp crest (landing edge)
            new Vector3(-24f, 8.6f, 6f),    // ramp landing
            new Vector3(-24f, 8.6f, -2f),   // west mezzanine deck
            new Vector3(-11f, 8.6f, -2f),   // armory (through its west door)
        };

        // Spur: corridor -> side-room L doorway -> side-room L interior.
        internal static readonly Vector3[] TraversalSideLocal =
        {
            new Vector3(0f, 0.6f, -2f),
            new Vector3(-4f, 0.6f, -2f),
            new Vector3(-11f, 0.6f, -4f),
        };

        // Roof approach -> command-tower doorway -> hollow lift volume -> observation
        // ring -> open sky. The vertical legs deliberately pass through the 8 x 7 m
        // landing aperture; SmokeRunner capsule-casts this chain after every forge.
        internal static readonly Vector3[] TowerTraversalLocal =
        {
            new Vector3(0f, 26.6f, 4f),
            new Vector3(0f, 26.6f, 9f),
            new Vector3(0f, 26.6f, 14f),
            new Vector3(0f, 27.0f, 18f),
            new Vector3(0f, 35.0f, 18f),
            new Vector3(0f, 42.6f, 18f),
        };

        /// <summary>Vehicle-door center (sill level) in building-local space.</summary>
        internal static readonly Vector3 VehicleDoorLocal = new Vector3(0f, FloorTop, -32f);

        /// <summary>Half-extents for the Shrike door-clearance CheckBox (wing collider is 8.2 m wide).</summary>
        internal static readonly Vector3 VehicleDoorClearHalfExtents = new Vector3(4.3f, 2.2f, 0.6f);

        // Per-building light budget (asserted at assemble time and by SmokeRunner).
        // v3: raised 8 -> 12 punctual for the upper floor (armory / control room /
        // barracks / storage wing); shadow-map budget stays at 2 (the gen-hall
        // spots) — everything else leans on contact shadows.
        internal const int MaxLightsPerBuilding = 12;
        internal const int MaxShadowedPerBuilding = 2;

        // ---------------------------------------------------------------- data model

        struct Opening
        {
            public float center;   // distance along the wall run from endpoint a
            public float width, height, sillY;
            public bool emissiveFrame;

            public Opening(float c, float w, float h, float sill, bool emissive)
            {
                center = c; width = w; height = h; sillY = sill; emissiveFrame = emissive;
            }
        }

        class WallRun
        {
            public Vector2 a, b;               // plan-view centerline endpoints
            public float baseY;                // wall base height (0 = ground floor);
                                               // height/openings are relative to it
            public float height;
            public float thickness = 0.8f;
            public bool interior;              // interior partition: interior mesh bucket
            public float linerOffset;          // signed offset along Cross(up, dir) for the
                                               // interior liner skin; 0 = no liner
            public List<Opening> openings = new List<Opening>();
        }

        struct RoomSpec { public string name; public Rect rect; public float floorY; public float ceilingY; }

        struct PropSpec
        {
            public string mesh, mat;
            public Vector3 pos;
            public float yaw, scale;
            public bool collider;
        }

        struct LightSpec
        {
            public string name;
            public Vector3 pos, euler;
            public bool spot, shadows;
            public float lumen, range, angle;
        }

        struct AnchorSpec { public string name; public Vector3 pos; public float yaw; }

        struct SlabSpec { public Rect rect; public float topY, thickness; }

        struct RampSpec { public Vector3 a, b; public float width; }   // a/b on the top surface

        struct BoxDef { public Vector3 center, size, euler; }

        enum SurfaceBucket { Exterior, Interior, TrimExterior, TrimInterior, Floor }

        struct TrimBox
        {
            public Vector3 center, size, euler;
            public bool interiorMat;
        }

        struct ChamferBoxDef
        {
            public Vector3 center, size, euler;
            public float chamfer;
            public SurfaceBucket bucket;
            public bool collide;
        }

        struct TaperedDef
        {
            public Vector3 baseCenter, euler;
            public Vector2 bottomSize, topSize;
            public float height;
            public SurfaceBucket bucket;
            public bool collide;
        }

        class BuildingPlan
        {
            public string name;
            public List<WallRun> walls = new List<WallRun>();
            public List<SlabSpec> slabs = new List<SlabSpec>();
            public List<BoxDef> deco = new List<BoxDef>();       // parapets, buttresses (exterior + collider)
            public List<RampSpec> ramps = new List<RampSpec>();
            public List<RoomSpec> rooms = new List<RoomSpec>();
            public List<PropSpec> props = new List<PropSpec>();
            public List<LightSpec> lights = new List<LightSpec>();
            public List<AnchorSpec> anchors = new List<AnchorSpec>();
            public List<TrimBox> trims = new List<TrimBox>();
            public List<ChamferBoxDef> chamfered = new List<ChamferBoxDef>();
            public List<TaperedDef> tapered = new List<TaperedDef>();
            public List<BoxDef> interiorDeco = new List<BoxDef>();     // colliderless greeble
                                                                       // (pipes/ducts/conduit)
                                                                       // in the interior bucket
            public List<BoxDef> interiorVolumes = new List<BoxDef>();  // euler unused
            public bool reflectionProbe;
        }

        struct MatSet
        {
            public string hull, interior, trimExt, trimInt, floor, screen;
        }

        // ---------------------------------------------------------------------- run

        internal static void Run()
        {
            Forge.EnsureFolder("Assets/Prefabs/Buildings");
            Forge.EnsureFolder("Assets/Meshes/Buildings");

            SaveWallV2Mesh();
            ForgeForceFieldLarge();

            SaveInteriorPropMeshes();

            var alpha = new MatSet
            {
                hull = "M_BaseHullAlpha",
                interior = "M_Interior_Alpha",
                trimExt = "M_Trim_Alpha",
                trimInt = "M_TrimInterior_Alpha",
                floor = "M_Floor",
                screen = "M_Screen_Alpha",
            };
            var beta = new MatSet
            {
                hull = "M_BaseHullBeta",
                interior = "M_Interior_Beta",
                trimExt = "M_Trim_Beta",
                trimInt = "M_TrimInterior_Beta",
                floor = "M_Floor",
                screen = "M_Screen_Beta",
            };

            Assemble(BunkerHallPlan("BunkerHall_A", alpha), alpha);
            Assemble(BunkerHallPlan("BunkerHall_B", beta), beta);
            Assemble(BastionPlan("Bastion_B", beta), beta);
        }

        // -------------------------------------------------------------- mat helpers

        /// <summary>Load a material by forge name with an explicit fallback (the
        /// M_Interior_*/M_TrimInterior_* set is owned by the MaterialForge agent;
        /// until it lands we degrade to the closest existing material).</summary>
        static Material LoadMatOr(string matName, string fallbackName)
        {
            var m = AssetDatabase.LoadAssetAtPath<Material>(MatDir + matName + ".mat");
            if (m != null) return m;
            Debug.LogWarning("[Forge] ArchitectureForge: material " + matName +
                             " missing; falling back to " + fallbackName + ".");
            m = AssetDatabase.LoadAssetAtPath<Material>(MatDir + fallbackName + ".mat");
            if (m == null)
                throw new InvalidOperationException("[ArchitectureForge] Missing material " +
                    matName + " and fallback " + fallbackName + " — run ForgeMaterials first.");
            return m;
        }

        static Mesh LoadMeshAsset(string meshName)
        {
            // MeshForge meshes live in Assets/Meshes/; ArchitectureForge-private prop
            // meshes (bunks, consoles) live in Assets/Meshes/Buildings/.
            var m = AssetDatabase.LoadAssetAtPath<Mesh>(MeshDir + meshName + ".asset") ??
                    AssetDatabase.LoadAssetAtPath<Mesh>(BuildingMeshDir + meshName + ".asset");
            if (m == null)
                throw new InvalidOperationException("[ArchitectureForge] Missing mesh " +
                    MeshDir + meshName + ".asset — run ForgeMeshes first.");
            return m;
        }

        // ------------------------------------------------------------ wall emission

        /// <summary>
        /// Emit one wall run as jamb/header/sill boxes around its openings into the
        /// given mesh bucket, one BoxCollider per structural box. Optionally emits a
        /// thin interior liner skin (same openings, slightly widened, no colliders)
        /// into the interior bucket, and emissive frame boxes around flagged
        /// openings into the trim bucket.
        /// </summary>
        static void EmitWall(WallRun w, MeshBuilder bucket, MeshBuilder interiorBucket,
            MeshBuilder trimBucket, List<BoxDef> colliders)
        {
            Vector2 d2 = (w.b - w.a).normalized;
            float len = Vector2.Distance(w.a, w.b);
            var d3 = new Vector3(d2.x, 0f, d2.y);
            // baseY lifts the whole run (upper-floor partitions); heights/sills in
            // the run are relative to it.
            var a3 = new Vector3(w.a.x, w.baseY, w.a.y);
            Vector3 n3 = Vector3.Cross(Vector3.up, d3); // lateral (right of travel)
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

            void EmitRun(MeshBuilder mb, float thickness, float lateral, bool collide, float widen)
            {
                var ops = new List<Opening>(w.openings);
                ops.Sort((x, y) => x.center.CompareTo(y.center));
                float cursor = 0f;
                foreach (Opening op in ops)
                {
                    float ow = op.width + widen;
                    float oh = op.height + widen * 0.5f;
                    float sill = Mathf.Max(0f, op.sillY - widen * 0.25f);
                    float s0 = op.center - ow * 0.5f, s1 = op.center + ow * 0.5f;
                    SegBox(mb, cursor, s0, 0f, w.height, thickness, lateral, collide);
                    // Header above the opening.
                    SegBox(mb, s0, s1, sill + oh, w.height, thickness, lateral, collide);
                    // Sill below (doors get the under-floor strip, windows a parapet).
                    SegBox(mb, s0, s1, 0f, sill, thickness, lateral, collide);
                    cursor = s1;
                }
                SegBox(mb, cursor, len, 0f, w.height, thickness, lateral, collide);
            }

            EmitRun(bucket, w.thickness, 0f, collide: true, widen: 0f);
            if (!w.interior && Mathf.Abs(w.linerOffset) > 0.001f && interiorBucket != null)
                EmitRun(interiorBucket, 0.06f, w.linerOffset, collide: false, widen: 0.3f);

            // Emissive frames poke through both wall faces (no face-side logic needed).
            if (trimBucket != null)
            {
                foreach (Opening op in w.openings)
                {
                    if (!op.emissiveFrame) continue;
                    float ft = w.thickness + 0.15f;
                    float s0 = op.center - op.width * 0.5f, s1 = op.center + op.width * 0.5f;
                    float top = op.sillY + op.height;
                    void FrameBox(float c0, float c1, float y0, float y1)
                    {
                        Vector3 center = a3 + d3 * ((c0 + c1) * 0.5f) +
                                         Vector3.up * ((y0 + y1) * 0.5f);
                        trimBucket.Box(Matrix4x4.TRS(center, q, Vector3.one),
                            new Vector3(ft, y1 - y0, c1 - c0));
                    }
                    FrameBox(s0 - 0.3f, s0, op.sillY, top + 0.3f);   // left jamb
                    FrameBox(s1, s1 + 0.3f, op.sillY, top + 0.3f);   // right jamb
                    FrameBox(s0 - 0.3f, s1 + 0.3f, top, top + 0.3f); // header
                }
            }
        }

        static void EmitSlab(SlabSpec s, MeshBuilder bucket, List<BoxDef> colliders)
        {
            var center = new Vector3(s.rect.center.x, s.topY - s.thickness * 0.5f, s.rect.center.y);
            var size = new Vector3(s.rect.width, s.thickness, s.rect.height);
            bucket.Box(center, size);
            colliders.Add(new BoxDef { center = center, size = size, euler = Vector3.zero });
        }

        /// <summary>Skiable ramp: rotated box whose top surface passes through a→b
        /// (both on the surface), plus low side curbs so skiers stay on. Slope from
        /// the plan data is ≤ 25°.</summary>
        static void EmitRamp(RampSpec r, MeshBuilder bucket, List<BoxDef> colliders)
        {
            Vector3 delta = r.b - r.a;
            float slopeLen = delta.magnitude;
            Vector3 fwd = delta / slopeLen;
            Quaternion q = Quaternion.LookRotation(fwd);
            Vector3 up = q * Vector3.up;
            Vector3 right = q * Vector3.right;
            Vector3 mid = (r.a + r.b) * 0.5f;

            Vector3 deckCenter = mid - up * 0.25f;
            var deckSize = new Vector3(r.width, 0.5f, slopeLen);
            bucket.Box(Matrix4x4.TRS(deckCenter, q, Vector3.one), deckSize);
            colliders.Add(new BoxDef { center = deckCenter, size = deckSize, euler = q.eulerAngles });

            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 curbCenter = mid + right * side * (r.width * 0.5f - 0.125f) + up * 0.1f;
                var curbSize = new Vector3(0.25f, 0.6f, slopeLen);
                bucket.Box(Matrix4x4.TRS(curbCenter, q, Vector3.one), curbSize);
                colliders.Add(new BoxDef { center = curbCenter, size = curbSize, euler = q.eulerAngles });
            }
        }

        // ------------------------------------------------------------------ assemble

        static void Assemble(BuildingPlan plan, MatSet mats)
        {
            ValidatePlan(plan);

            // Exterior boxes share a single building-space projection. The old per-face
            // UVs restarted at (0,0) on every jamb/header/deco box, stamping the exact
            // same plate and grime streak across the facade.
            var extB = new MeshBuilder(MeshUvMode.WorldAligned);
            var intB = new MeshBuilder();
            var trimExtB = new MeshBuilder();
            var trimIntB = new MeshBuilder();
            var floorB = new MeshBuilder();
            var colliders = new List<BoxDef>();

            foreach (WallRun w in plan.walls)
                EmitWall(w, w.interior ? intB : extB, intB,
                         w.interior ? trimIntB : trimExtB, colliders);
            foreach (SlabSpec s in plan.slabs)
                EmitSlab(s, floorB, colliders);
            foreach (RampSpec r in plan.ramps)
                EmitRamp(r, floorB, colliders);
            foreach (BoxDef d in plan.deco)
            {
                extB.Box(Matrix4x4.TRS(d.center, Quaternion.Euler(d.euler), Vector3.one), d.size);
                colliders.Add(d);
            }

            MeshBuilder Bucket(SurfaceBucket bucket)
            {
                switch (bucket)
                {
                    case SurfaceBucket.Interior: return intB;
                    case SurfaceBucket.TrimExterior: return trimExtB;
                    case SurfaceBucket.TrimInterior: return trimIntB;
                    case SurfaceBucket.Floor: return floorB;
                    default: return extB;
                }
            }

            foreach (ChamferBoxDef d in plan.chamfered)
            {
                Bucket(d.bucket).ChamferBox(
                    Matrix4x4.TRS(d.center, Quaternion.Euler(d.euler), Vector3.one),
                    d.size, d.chamfer);
                if (d.collide)
                    colliders.Add(new BoxDef { center = d.center, size = d.size, euler = d.euler });
            }
            foreach (TaperedDef d in plan.tapered)
            {
                Bucket(d.bucket).TrapezoidPrism(
                    Matrix4x4.TRS(d.baseCenter, Quaternion.Euler(d.euler), Vector3.one),
                    d.bottomSize, d.topSize, d.height);
                if (d.collide)
                {
                    Vector2 footprint = new Vector2(
                        Mathf.Max(d.bottomSize.x, d.topSize.x),
                        Mathf.Max(d.bottomSize.y, d.topSize.y));
                    Vector3 center = d.baseCenter + Quaternion.Euler(d.euler) *
                        (Vector3.up * (d.height * 0.5f));
                    colliders.Add(new BoxDef
                    {
                        center = center,
                        size = new Vector3(footprint.x, d.height, footprint.y),
                        euler = d.euler,
                    });
                }
            }
            foreach (TrimBox t in plan.trims)
                (t.interiorMat ? trimIntB : trimExtB).Box(
                    Matrix4x4.TRS(t.center, Quaternion.Euler(t.euler), Vector3.one), t.size);
            foreach (BoxDef d in plan.interiorDeco) // greeble: render-only, no collider
                intB.Box(Matrix4x4.TRS(d.center, Quaternion.Euler(d.euler), Vector3.one), d.size);

            // Persist the combined per-material meshes (prefabs need asset meshes).
            Mesh extMesh = Forge.CreateAsset(extB.Build(plan.name + "_exterior"),
                BuildingMeshDir + plan.name + "_exterior.asset");
            Mesh intMesh = Forge.CreateAsset(intB.Build(plan.name + "_interior"),
                BuildingMeshDir + plan.name + "_interior.asset");
            Mesh trimExtMesh = Forge.CreateAsset(trimExtB.Build(plan.name + "_trim"),
                BuildingMeshDir + plan.name + "_trim.asset");
            Mesh trimIntMesh = Forge.CreateAsset(trimIntB.Build(plan.name + "_trim_interior"),
                BuildingMeshDir + plan.name + "_trim_interior.asset");
            Mesh floorMesh = Forge.CreateAsset(floorB.Build(plan.name + "_floor"),
                BuildingMeshDir + plan.name + "_floor.asset");

            // ---- hierarchy
            var root = new GameObject(plan.name) { layer = GameLayers.BaseObject };
            root.AddComponent<PoweredObject>(); // team set by SceneForge.SetTeam

            void RenderChild(string childName, Mesh mesh, string matName, string fallbackName)
            {
                var go = new GameObject(childName);
                go.transform.SetParent(root.transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = LoadMatOr(matName, fallbackName);
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                go.isStatic = true;
            }

            RenderChild("Mesh_Exterior", extMesh, mats.hull, "M_Floor");
            RenderChild("Mesh_Interior", intMesh, mats.interior, "M_Floor");
            RenderChild("Mesh_Trim", trimExtMesh, mats.trimExt, "M_Emissive_Alpha");
            RenderChild("Mesh_TrimInterior", trimIntMesh, mats.trimInt, mats.trimExt);
            RenderChild("Mesh_Floor", floorMesh, mats.floor, "M_Fallback_Floor");

            var colRoot = new GameObject("Colliders");
            colRoot.transform.SetParent(root.transform, false);
            for (int i = 0; i < colliders.Count; i++)
            {
                BoxDef d = colliders[i];
                var go = new GameObject("Col_" + i.ToString("000"));
                go.transform.SetParent(colRoot.transform, false);
                go.transform.SetLocalPositionAndRotation(d.center, Quaternion.Euler(d.euler));
                var bc = go.AddComponent<BoxCollider>();
                bc.size = d.size;
                go.isStatic = true;
            }

            var lightRoot = new GameObject("Lights");
            lightRoot.transform.SetParent(root.transform, false);
            foreach (LightSpec ls in plan.lights)
                AddLight(lightRoot, ls);

            var anchorRoot = new GameObject("Anchors");
            anchorRoot.transform.SetParent(root.transform, false);
            foreach (AnchorSpec a in plan.anchors)
            {
                var go = new GameObject(a.name);
                go.transform.SetParent(anchorRoot.transform, false);
                go.transform.SetLocalPositionAndRotation(a.pos, Quaternion.Euler(0f, a.yaw, 0f));
            }

            var propRoot = new GameObject("Props");
            propRoot.transform.SetParent(root.transform, false);
            foreach (PropSpec p in plan.props)
                AddProp(propRoot, p);

            AddInteriorVolume(root, plan);
            if (plan.reflectionProbe)
                AddReflectionProbe(root);

            SetLayerRecursive(root, GameLayers.BaseObject);
            // Local-volume trigger boxes go on Ignore Raycast so gameplay ray/sphere
            // casts (which default to hitting triggers) never see them.
            Transform vol = root.transform.Find("InteriorVolume");
            if (vol != null) vol.gameObject.layer = 2;

            string path = PrefabDir + plan.name + ".prefab";
            GameObject asset = PrefabUtility.SaveAsPrefabAsset(root, path, out bool ok);
            UnityEngine.Object.DestroyImmediate(root);
            if (!ok || asset == null)
                throw new InvalidOperationException("[ArchitectureForge] Failed saving " + path);
            Forge.Ok(path + " (" + colliders.Count + " box colliders, " +
                     plan.lights.Count + " lights, " + plan.anchors.Count + " anchors)");
        }

        static void ValidatePlan(BuildingPlan plan)
        {
            int shadowed = 0;
            foreach (LightSpec l in plan.lights)
                if (l.shadows) shadowed++;
            if (plan.lights.Count > MaxLightsPerBuilding || shadowed > MaxShadowedPerBuilding)
                throw new InvalidOperationException("[ArchitectureForge] " + plan.name +
                    " breaks the light budget: " + plan.lights.Count + " lights (max " +
                    MaxLightsPerBuilding + "), " + shadowed + " shadowed (max " +
                    MaxShadowedPerBuilding + ").");

            // Generator anchors must sit inside the generator-hall room rect.
            Rect genHall = default;
            bool hasGenHall = false;
            Rect armory = default;
            bool hasArmory = false;
            foreach (RoomSpec r in plan.rooms)
            {
                if (r.name == "GeneratorHall") { genHall = r.rect; hasGenHall = true; }
                if (r.name == "Armory") { armory = r.rect; hasArmory = true; }
            }
            foreach (AnchorSpec a in plan.anchors)
            {
                if (a.name.StartsWith("Anchor_Gen") &&
                    (!hasGenHall || !genHall.Contains(new Vector2(a.pos.x, a.pos.z))))
                    throw new InvalidOperationException("[ArchitectureForge] " + plan.name +
                        ": " + a.name + " is outside the GeneratorHall room rect.");
                // Buildings with an Armory keep their inventory-station anchors in it
                // (playtest: stations live in rooms INSIDE the base, not in corridors).
                if (hasArmory && a.name.StartsWith("Anchor_Inv") &&
                    !armory.Contains(new Vector2(a.pos.x, a.pos.z)))
                    throw new InvalidOperationException("[ArchitectureForge] " + plan.name +
                        ": " + a.name + " is outside the Armory room rect.");
            }
        }

        // ----------------------------------------------------------- child builders

        static void AddLight(GameObject parent, LightSpec s)
        {
            var go = new GameObject(s.name);
            go.transform.SetParent(parent.transform, false);
            go.transform.SetLocalPositionAndRotation(s.pos, Quaternion.Euler(s.euler));
            var l = go.AddComponent<Light>();
            l.type = s.spot ? LightType.Spot : LightType.Point;
            if (s.spot) l.spotAngle = s.angle;
            l.range = s.range;
            l.color = new Color(1f, 0.93f, 0.82f);
            l.shadows = s.shadows ? LightShadows.Soft : LightShadows.None;
            // URP punctual intensity is candela, not lumens: a spot's flux is concentrated into
            // its cone, so the angle has to be part of the conversion or narrow spots come out
            // ~11x too dim. This is what was capping interior_hall.
            l.intensity = UrpLightUnits.Punctual(s.lumen, s.spot ? s.angle : 0f);
            var hd = go.AddComponent<UniversalAdditionalLightData>();
            // URP has no contact shadows; interior props lose the extra grounding they got when
            // the per-building shadow-map budget (MaxShadowedPerBuilding) ran out.
            hd.usePipelineSettings = true;
        }

        static void AddProp(GameObject parent, PropSpec p)
        {
            var go = new GameObject("Prop_" + p.mesh);
            go.transform.SetParent(parent.transform, false);
            go.transform.SetLocalPositionAndRotation(p.pos, Quaternion.Euler(0f, p.yaw, 0f));
            float scale = p.scale > 0f ? p.scale : 1f;
            go.transform.localScale = Vector3.one * scale;
            Mesh mesh = LoadMeshAsset(p.mesh);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = LoadMatOr(p.mat, "M_Floor");
            if (p.collider)
            {
                var bc = go.AddComponent<BoxCollider>();
                bc.center = mesh.bounds.center;
                bc.size = mesh.bounds.size;
            }
            go.isStatic = true;
        }

        static void AddInteriorVolume(GameObject root, BuildingPlan plan)
        {
            if (plan.interiorVolumes.Count == 0) return;
            var go = new GameObject("InteriorVolume");
            go.transform.SetParent(root.transform, false);
            foreach (BoxDef d in plan.interiorVolumes)
            {
                var bc = go.AddComponent<BoxCollider>();
                bc.isTrigger = true;
                bc.center = d.center;
                bc.size = d.size;
            }
            // URP has no per-Volume ambient control, so interior ambient suppression is a runtime
            // zone that scales the single global ambient SkyDirector drives. The Volume itself is
            // no longer created: TarsiegeInteriorProfile had nothing URP could put in it.
            go.AddComponent<InteriorAmbientZone>()
              .Configure(InteriorAmbientMultiplier, InteriorReflectionMultiplier, 1.5f);
        }

        static void AddReflectionProbe(GameObject root)
        {
            try
            {
                var go = new GameObject("ReflectionProbe");
                go.transform.SetParent(root.transform, false);
                // Raised/enlarged for the roof command tower while still enclosing the
                // original hall and annex. OnAwake keeps the larger influence volume
                // from changing the steady-state render cost.
                go.transform.localPosition = new Vector3(0f, 18f, 0f);
                var probe = go.AddComponent<ReflectionProbe>();
                // OnAwake instead of EveryFrame: two 256px six-face probes were a
                // permanent GPU tax during traversal. A refresh on scenario changes
                // is visually sufficient and makes the steady-state cost effectively zero.
                probe.mode = UnityEngine.Rendering.ReflectionProbeMode.Realtime;
                probe.refreshMode = UnityEngine.Rendering.ReflectionProbeRefreshMode.OnAwake;
                probe.timeSlicingMode =
                    UnityEngine.Rendering.ReflectionProbeTimeSlicingMode.AllFacesAtOnce;
                probe.size = new Vector3(120f, 60f, 120f);
                probe.resolution = 256;
                probe.blendDistance = 8f;
                probe.boxProjection = true;
                probe.intensity = .35f;
                // URP uses the stock ReflectionProbe with no additional data component.
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Forge] Reflection probe setup failed (non-fatal): " + e.Message);
            }
        }

        static void SetLayerRecursive(GameObject go, int layer)
        {
            go.layer = layer;
            foreach (Transform t in go.transform)
                SetLayerRecursive(t.gameObject, layer);
        }

        // ================================================================ plans

        /// <summary>
        /// BunkerHall v3 — 96 (X) × 64 (Z) footprint, door faces -Z. Main hall block
        /// X∈[-48,48], Z∈[-8,32], h 26; front annex (vehicle bay) X∈[-32,32],
        /// Z∈[-32,-8], h 14. Walls 0.8 m. 10×6 m vehicle door (Shrike wing collider
        /// is 8.2 m wide), 2.5×3.5 personnel doors, generator hall X∈[-20,20]
        /// Z∈[4,~31.6] with 2 generator anchors + 6 m walkways, central corridor
        /// 8 m wide with 14×12 side rooms, window slits 3.0×0.6 @ y 4.5, skiable
        /// 25° curbed roof ramps, foundation skirt.
        /// v4 second floor (mezzanine at y 8.4, over the Z∈[-8,4] strip): one open
        /// operations loft rather than several undersized rooms. Armory crates and
        /// control consoles still create readable activity zones without partition
        /// walls or a low secondary ceiling. The west deck and ramp remain, keeping
        /// the multi-level traversal and overlook into the generator hall.
        /// v3 ground-floor west/east flanks (previously sealed dead space) opened
        /// via new gen-hall wall doors: Barracks (bunk props, west, with the 24°
        /// curbed interior ramp up to the mezzanine) and StorageWing (crates, east).
        /// Side rooms L/R keep their doors and also gain west/east doors into the
        /// flanks (circulation loop). Interior greeble: colliderless pipe/duct/
        /// conduit boxes in the interior mesh bucket.
        /// </summary>
        static BuildingPlan BunkerHallPlan(string buildingName, MatSet mats)
        {
            var p = new BuildingPlan { name = buildingName, reflectionProbe = true };

            WallRun W(float ax, float az, float bx, float bz, float h,
                float liner, bool interior = false, float thickness = 0.8f,
                float baseY = 0f)
            {
                var w = new WallRun
                {
                    a = new Vector2(ax, az),
                    b = new Vector2(bx, bz),
                    baseY = baseY,
                    height = h,
                    thickness = thickness,
                    interior = interior,
                    linerOffset = liner,
                };
                p.walls.Add(w);
                return w;
            }

            // ---- exterior shell (liner offsets point at the interior face).
            var annexFront = W(-32f, -32f, 32f, -32f, 14f, -0.43f);
            annexFront.openings.Add(new Opening(32f, 10f, 6f, FloorTop, true)); // vehicle door

            var annexL = W(-32f, -32f, -32f, -8f, 14f, +0.43f);
            annexL.openings.Add(new Opening(12f, 2.5f, 3.5f, FloorTop, true)); // personnel door
            var annexR = W(32f, -32f, 32f, -8f, 14f, -0.43f);
            annexR.openings.Add(new Opening(12f, 2.5f, 3.5f, FloorTop, true));

            W(-48f, -8f, -32f, -8f, 26f, -0.43f);   // hall front L
            W(32f, -8f, 48f, -8f, 26f, -0.43f);     // hall front R
            var hallFrontMid = W(-32f, -8f, 32f, -8f, 26f, -0.43f); // annex/hall divider
            hallFrontMid.openings.Add(new Opening(32f, 4f, 4.5f, FloorTop, false)); // corridor arch

            var hallL = W(-48f, -8f, -48f, 32f, 26f, +0.43f);
            var hallR = W(48f, -8f, 48f, 32f, 26f, -0.43f);
            foreach (float c in new[] { 8f, 16f, 24f, 32f })
            {
                hallL.openings.Add(new Opening(c, 3f, 0.6f, 4.5f, false)); // window slits
                hallR.openings.Add(new Opening(c, 3f, 0.6f, 4.5f, false));
            }
            var hallRear = W(-48f, 32f, 48f, 32f, 26f, +0.43f);
            foreach (float c in new[] { 12f, 36f, 60f, 84f })
                hallRear.openings.Add(new Opening(c, 3f, 0.6f, 4.5f, false));

            // ---- interior partitions (h 8, th 0.5).
            // The corridor and side-room dividers are intentionally omitted: the
            // entire front strip is now a single, generous ground-floor atrium.
            // The generator hall, mezzanine rooms, ramp, and vertical gameplay stay.
            var genS = W(-20f, 4f, 20f, 4f, 8f, 0f, interior: true, thickness: 0.5f);
            genS.openings.Add(new Opening(20f, 4f, 4.5f, FloorTop, true));   // corridor→hall door
            var genW = W(-20f, 4f, -20f, 31.6f, 8f, 0f, interior: true, thickness: 0.5f);
            genW.openings.Add(new Opening(25f, 4f, 4.5f, FloorTop, true));   // → barracks / ramp (Z 27..31)
            var genE = W(20f, 4f, 20f, 31.6f, 8f, 0f, interior: true, thickness: 0.5f);
            genE.openings.Add(new Opening(9f, 4f, 4.5f, FloorTop, true));    // → storage wing (Z 11..15)

            // The mezzanine intentionally has no room dividers. Furniture and
            // lighting define armory/control zones inside one generous loft.

            // ---- slabs: foundation skirt, floor, annex roof, hall roof, ramp landings.
            p.slabs.Add(new SlabSpec { rect = new Rect(-49f, -33f, 98f, 66f), topY = FloorTop, thickness = 0.6f });
            p.slabs.Add(new SlabSpec { rect = new Rect(-48f, -32f, 96f, 64f), topY = FloorTop, thickness = 0.5f });
            p.slabs.Add(new SlabSpec { rect = new Rect(-32.4f, -32.4f, 64.8f, 24.8f), topY = 14f, thickness = 0.8f });
            p.slabs.Add(new SlabSpec { rect = new Rect(-48.4f, -8.4f, 96.8f, 40.8f), topY = 26f, thickness = 0.8f });
            p.slabs.Add(new SlabSpec { rect = new Rect(32f, -14f, 9f, 6.5f), topY = 14f, thickness = 0.8f });  // ramp1 landing
            p.slabs.Add(new SlabSpec { rect = new Rect(-6f, -16.4f, 8f, 8.4f), topY = 26f, thickness = 0.8f }); // ramp2 landing

            // ---- v3 mezzanine slabs. Floor at 8.4 spans the front strip Z∈[-8,4]
            // from the west hall wall to the control room's east wall (X 18); the
            // ground partitions below top out at 8.0, so the slab (7.9..8.4) caps
            // the corridor/side rooms. Ramp landing bridges the flank at Z∈[4,10].
            // The full loft stays open to the 26 m hall roof.
            p.slabs.Add(new SlabSpec { rect = new Rect(-48f, -8f, 66f, 12f), topY = 8.4f, thickness = 0.5f });  // mezz floor
            p.slabs.Add(new SlabSpec { rect = new Rect(-28f, 4f, 8f, 6f), topY = 8.4f, thickness = 0.5f });     // ramp landing

            // ---- v3 interior ramp: barracks flank floor → mezzanine landing.
            // Rise 8.0 over run 18.0 → 24.0°, 4 m wide, curbed by EmitRamp
            // (skiable-gentle; same helper as the roof ramps).
            p.ramps.Add(new RampSpec
            {
                a = new Vector3(-24f, FloorTop, 28f),
                b = new Vector3(-24f, 8.4f, 10f),
                width = 4f,
            });

            // ---- skiable roof ramps (25° / 24.8°, 8 m wide, curbed).
            p.ramps.Add(new RampSpec
            {
                a = new Vector3(36.8f, -0.2f, -44f),
                b = new Vector3(36.8f, 14f, -14f),
                width = 8f,
            });
            p.ramps.Add(new RampSpec
            {
                a = new Vector3(-32f, 14f, -12.2f),
                b = new Vector3(-6f, 26f, -12.2f),
                width = 8f,
            });

            // ---- v5 exterior silhouette pass. Thin chamfered crowns sit directly
            // on the structural roof slabs, so the existing walkable BoxColliders
            // remain authoritative while the rendered outline loses its hard cube
            // corners. Tapered corner armor and leaned doorway ribs create a broad /
            // medium / small detail hierarchy without adding renderer children.
            void Chamfer(Vector3 center, Vector3 size, float chamfer,
                SurfaceBucket bucket = SurfaceBucket.Exterior, Vector3 euler = default,
                bool collide = false)
            {
                p.chamfered.Add(new ChamferBoxDef
                {
                    center = center,
                    size = size,
                    euler = euler,
                    chamfer = chamfer,
                    bucket = bucket,
                    collide = collide,
                });
            }

            void Taper(Vector3 baseCenter, Vector2 bottom, Vector2 top, float height,
                SurfaceBucket bucket = SurfaceBucket.Exterior, Vector3 euler = default,
                bool collide = false)
            {
                p.tapered.Add(new TaperedDef
                {
                    baseCenter = baseCenter,
                    bottomSize = bottom,
                    topSize = top,
                    height = height,
                    euler = euler,
                    bucket = bucket,
                    collide = collide,
                });
            }

            void Outline(Vector2[] points, float y, float thickness, bool interior = false)
            {
                for (int i = 0; i < points.Length; i++)
                {
                    Vector2 a = points[i];
                    Vector2 b = points[(i + 1) % points.Length];
                    Vector2 d = b - a;
                    Quaternion q = Quaternion.LookRotation(new Vector3(d.x, 0f, d.y));
                    p.trims.Add(new TrimBox
                    {
                        center = new Vector3((a.x + b.x) * 0.5f, y, (a.y + b.y) * 0.5f),
                        size = new Vector3(thickness, thickness, d.magnitude),
                        euler = q.eulerAngles,
                        interiorMat = interior,
                    });
                }
            }

            Vector2[] mainCrown =
            {
                new Vector2(-44.4f, -8.8f), new Vector2(44.4f, -8.8f),
                new Vector2(48.8f, -4.4f), new Vector2(48.8f, 28.4f),
                new Vector2(44.4f, 32.8f), new Vector2(-44.4f, 32.8f),
                new Vector2(-48.8f, 28.4f), new Vector2(-48.8f, -4.4f),
            };
            Vector2[] annexCrown =
            {
                new Vector2(-29.8f, -32.8f), new Vector2(29.8f, -32.8f),
                new Vector2(32.8f, -29.8f), new Vector2(32.8f, -10.2f),
                new Vector2(29.8f, -7.2f), new Vector2(-29.8f, -7.2f),
                new Vector2(-32.8f, -10.2f), new Vector2(-32.8f, -29.8f),
            };
            Chamfer(new Vector3(0f, 26.25f, 12f), new Vector3(97.6f, 0.5f, 41.6f), 4.4f);
            Chamfer(new Vector3(0f, 14.25f, -20f), new Vector3(65.6f, 0.5f, 25.6f), 3f);
            Outline(mainCrown, 26.56f, 0.24f);
            Outline(annexCrown, 14.56f, 0.22f);

            foreach (float x in new[] { -47.8f, 47.8f })
            {
                foreach (float z in new[] { -5.2f, 29.2f })
                {
                    Taper(new Vector3(x, FloorTop, z), new Vector2(5.4f, 7.2f),
                        new Vector2(2.8f, 4.2f), 7.2f);
                    Taper(new Vector3(x, 19f, z), new Vector2(2.8f, 4.2f),
                        new Vector2(5.2f, 7f), 7f);
                }
            }
            foreach (float x in new[] { -31.5f, 31.5f })
                Taper(new Vector3(x, FloorTop, -29.7f), new Vector2(4.4f, 5.4f),
                    new Vector2(2.4f, 3.2f), 6.5f);

            Chamfer(new Vector3(-18f, 7f, -32.55f), new Vector3(1.6f, 12f, 1.1f),
                0.28f, euler: new Vector3(0f, 0f, -12f));
            Chamfer(new Vector3(18f, 7f, -32.55f), new Vector3(1.6f, 12f, 1.1f),
                0.28f, euler: new Vector3(0f, 0f, 12f));

            // ---- v5 roof command tower. Two real octagonal wall rings retain a
            // hollow interior. The lower front run has a full-size roof doorway; the
            // upper ring has broad observation openings and no roof cap. Four floor
            // slabs form the mid-level landing around an 8 x 7 m jetpack aperture.
            const float TowerBaseY = 26f;
            const float TowerMidY = 34f;
            const float TowerTopY = 42f;
            Vector2[] towerLower =
            {
                new Vector2(-8f, 9f), new Vector2(8f, 9f),
                new Vector2(11f, 12f), new Vector2(11f, 24f),
                new Vector2(8f, 27f), new Vector2(-8f, 27f),
                new Vector2(-11f, 24f), new Vector2(-11f, 12f),
            };
            var towerDoor = W(towerLower[0].x, towerLower[0].y,
                towerLower[1].x, towerLower[1].y, TowerMidY - TowerBaseY,
                -0.43f, baseY: TowerBaseY);
            towerDoor.openings.Add(new Opening(8f, 4f, 5f, 0.4f, true));
            for (int i = 1; i < towerLower.Length; i++)
            {
                Vector2 a = towerLower[i];
                Vector2 b = towerLower[(i + 1) % towerLower.Length];
                W(a.x, a.y, b.x, b.y, TowerMidY - TowerBaseY, -0.43f,
                    baseY: TowerBaseY);
            }

            Vector2[] towerUpper =
            {
                new Vector2(-6f, 11f), new Vector2(6f, 11f),
                new Vector2(8f, 13f), new Vector2(8f, 23f),
                new Vector2(6f, 25f), new Vector2(-6f, 25f),
                new Vector2(-8f, 23f), new Vector2(-8f, 13f),
            };
            for (int i = 0; i < towerUpper.Length; i++)
            {
                Vector2 a = towerUpper[i];
                Vector2 b = towerUpper[(i + 1) % towerUpper.Length];
                var wall = W(a.x, a.y, b.x, b.y, TowerTopY - TowerMidY,
                    -0.43f, baseY: TowerMidY);
                float len = Vector2.Distance(a, b);
                if (i % 2 == 0)
                    wall.openings.Add(new Opening(len * 0.5f,
                        i == 0 || i == 4 ? 6f : 5f, 4.8f, 1.2f, true));
            }

            // Observation-ring floor around the central 8 x 7 m aperture.
            p.slabs.Add(new SlabSpec { rect = new Rect(-7.6f, 11.4f, 15.2f, 3.1f), topY = TowerMidY, thickness = 0.6f });
            p.slabs.Add(new SlabSpec { rect = new Rect(-7.6f, 21.5f, 15.2f, 3.1f), topY = TowerMidY, thickness = 0.6f });
            p.slabs.Add(new SlabSpec { rect = new Rect(-7.6f, 14.5f, 3.6f, 7f), topY = TowerMidY, thickness = 0.6f });
            p.slabs.Add(new SlabSpec { rect = new Rect(4f, 14.5f, 3.6f, 7f), topY = TowerMidY, thickness = 0.6f });

            Outline(towerLower, TowerMidY + 0.12f, 0.28f);
            Outline(towerUpper, TowerTopY + 0.08f, 0.3f);
            foreach (float x in new[] { -9.5f, 9.5f })
            {
                Taper(new Vector3(x, TowerBaseY, 11.5f), new Vector2(2.4f, 3.6f),
                    new Vector2(1.2f, 2f), TowerMidY - TowerBaseY);
                Taper(new Vector3(x, TowerBaseY, 24.5f), new Vector2(2.4f, 3.6f),
                    new Vector2(1.2f, 2f), TowerMidY - TowerBaseY);
            }

            // ---- parapets (1.2 m) with gaps where the ramps land.
            void Parapet(float cx, float cz, float sx, float sz, float topY)
            {
                p.deco.Add(new BoxDef
                {
                    center = new Vector3(cx, topY + 0.6f, cz),
                    size = new Vector3(sx, 1.2f, sz),
                    euler = Vector3.zero,
                });
            }
            Parapet(0f, 32.2f, 96.8f, 0.4f, 26f);                    // hall rear
            Parapet(-48.2f, 12f, 0.4f, 40.8f, 26f);                  // hall west
            Parapet(48.2f, 12f, 0.4f, 40.8f, 26f);                   // hall east
            Parapet(-27.2f, -8.2f, 42.4f, 0.4f, 26f);                // hall front (W of ramp2)
            Parapet(25.2f, -8.2f, 46.4f, 0.4f, 26f);                 // hall front (E of ramp2)
            Parapet(0f, -32.2f, 64.8f, 0.4f, 14f);                   // annex front
            Parapet(-32.2f, -20.4f, 0.4f, 24.8f, 14f);               // annex west
            Parapet(32.2f, -23.2f, 0.4f, 18.4f, 14f);                // annex east (S of ramp1 landing)

            // ---- buttresses: 2×1.5×10 leaned 22° into the hall side walls.
            foreach (float z in new[] { 2f, 14f, 26f })
            {
                p.deco.Add(new BoxDef
                {
                    center = new Vector3(49.2f, 4.8f, z),
                    size = new Vector3(1.5f, 10f, 2f),
                    euler = new Vector3(0f, 0f, 22f),
                });
                p.deco.Add(new BoxDef
                {
                    center = new Vector3(-49.2f, 4.8f, z),
                    size = new Vector3(1.5f, 10f, 2f),
                    euler = new Vector3(0f, 0f, -22f),
                });
            }

            // ---- v3 mezzanine railings (1.1 m, collidable deco) along every open
            // edge at y 8.4, with gaps only where the ramp crest and the landing→
            // deck path cross (X∈[-28,-20] at Z=4; X∈[-26,-22] at Z=10).
            void Railing(float cx, float cz, float sx, float sz)
            {
                p.deco.Add(new BoxDef
                {
                    center = new Vector3(cx, 8.95f, cz),
                    size = new Vector3(sx, 1.1f, sz),
                    euler = Vector3.zero,
                });
            }
            Railing(-38f, 4f, 20f, 0.15f);   // west deck, gen-hall edge (X -48..-28)
            Railing(-1f, 4f, 38f, 0.15f);    // open loft, gen-hall edge (X -20..18)
            Railing(-27f, 10f, 2f, 0.15f);   // ramp-landing stubs beside the crest
            Railing(-21f, 10f, 2f, 0.15f);
            Railing(-20f, 7f, 0.15f, 6f);    // ramp landing east edge (over gen wall)
            Railing(-19f, 4f, 2f, 0.15f);    // stub between landing rail and armory N wall

            // ---- rooms (validation + documentation).
            p.rooms.Add(new RoomSpec { name = "GeneratorHall", rect = new Rect(-20f, 4f, 40f, 27.6f), floorY = FloorTop, ceilingY = 25.2f });
            p.rooms.Add(new RoomSpec { name = "Corridor", rect = new Rect(-4f, -8f, 8f, 12f), floorY = FloorTop, ceilingY = 7.9f });
            p.rooms.Add(new RoomSpec { name = "SideRoomL", rect = new Rect(-18f, -8f, 14f, 12f), floorY = FloorTop, ceilingY = 7.9f });
            p.rooms.Add(new RoomSpec { name = "SideRoomR", rect = new Rect(4f, -8f, 14f, 12f), floorY = FloorTop, ceilingY = 7.9f });
            p.rooms.Add(new RoomSpec { name = "AnnexBay", rect = new Rect(-31.6f, -31.6f, 63.2f, 23.2f), floorY = FloorTop, ceilingY = 13.2f });
            // v4 mezzanine is a single open loft; ground flanks stay open as well.
            p.rooms.Add(new RoomSpec { name = "OperationsLoft", rect = new Rect(-48f, -8f, 66f, 12f), floorY = 8.4f, ceilingY = 25.2f });
            p.rooms.Add(new RoomSpec { name = "WestDeck", rect = new Rect(-48f, -8f, 30f, 12f), floorY = 8.4f, ceilingY = 25.2f });
            p.rooms.Add(new RoomSpec { name = "Barracks", rect = new Rect(-47.6f, 4f, 21.6f, 27.6f), floorY = FloorTop, ceilingY = 25.2f });
            p.rooms.Add(new RoomSpec { name = "StorageWing", rect = new Rect(20f, 4f, 27.6f, 27.6f), floorY = FloorTop, ceilingY = 25.2f });
            p.rooms.Add(new RoomSpec { name = "CommandTower", rect = new Rect(-10.6f, 9.4f, 21.2f, 17.2f), floorY = 26f, ceilingY = 33.4f });
            p.rooms.Add(new RoomSpec { name = "ObservationRing", rect = new Rect(-7.6f, 11.4f, 15.2f, 13.2f), floorY = 34f, ceilingY = 42f });

            // ---- interior lighting budget (v3): 2 shadowed spots + 10 shadowless
            // points = 12 (MaxLightsPerBuilding). New rooms get one point each;
            // contact shadows ground the props where the shadow-map budget is spent.
            // CALIBRATED: 8000 lm / range 25 / 70 deg left the generator hall reading
            // as a black void — two spots is all this room gets (the other ten budget
            // lights live in the corridor, side rooms, annex, barracks and storage),
            // and that output spread over a 47x31 m floor from 16 m up lit only the
            // generator tops. Raised for actual room fill; still 2 lights, so the
            // per-building (12) and scene (32) budgets are untouched. Emissive trim
            // nits are deliberately NOT raised — that is what blew out the doorways
            // previously; readability comes from these lights.
            // 2026-09-02 lighting pass: 600 lm / range 8 gave floor pools of ~1.5 URP
            // intensity at 2 m and nothing at all on the walls — the owner's playtest read
            // every interior as a black void (there is no baked bounce: APV is off and
            // bakedGI false, so these lights ARE the room). 2600 lm / range 15 puts walls
            // at readable levels while the range keeps rooms from bleeding into each other.
            // Gen hall stations are POINTS, not down-spots: a 105° cone from 16 m up lit a
            // floor pool and left every wall and the ceiling of the 47x31 m hall pure black
            // (measured mean luminance 17/255 — a void). An omni at the same flux reads the
            // whole room; the trims supply the accent.
            void Spot(string lightName, Vector3 pos)
            {
                p.lights.Add(new LightSpec
                {
                    name = lightName, pos = pos,
                    spot = false, shadows = true, lumen = 44000f, range = 55f,
                });
            }
            void Point(string lightName, Vector3 pos)
            {
                p.lights.Add(new LightSpec
                {
                    name = lightName, pos = pos, spot = false, shadows = false,
                    lumen = 2600f, range = 15f,
                });
            }
            Spot("Spot_GenHallL", new Vector3(-10f, 16f, 17f));
            Spot("Spot_GenHallR", new Vector3(10f, 16f, 17f));
            Point("Point_CorridorA", new Vector3(0f, 4.6f, -6f));
            Point("Point_CorridorB", new Vector3(0f, 4.6f, 2f));
            Point("Point_SideRoomL", new Vector3(-11f, 4.6f, -2f));
            Point("Point_SideRoomR", new Vector3(11f, 4.6f, -2f));
            Point("Point_Annex", new Vector3(0f, 6f, -20f));
            Point("Point_DoorApron", new Vector3(0f, 7f, -33.6f));
            Point("Point_Armory", new Vector3(-11f, 12.6f, -2f));
            Point("Point_Control", new Vector3(11f, 12.6f, -2f));
            Point("Point_Barracks", new Vector3(-37f, 6.6f, 19f));
            Point("Point_Storage", new Vector3(30f, 6.6f, 18f));

            // ---- emissive interior trim strips (M_TrimInterior_*; nit level is
            // owned by MaterialForge — 2200-nit-class interior trim as of v3).
            void TrimI(Vector3 c, Vector3 s) =>
                p.trims.Add(new TrimBox { center = c, size = s, interiorMat = true });
            TrimI(new Vector3(-3.6f, 7.7f, -2f), new Vector3(0.15f, 0.1f, 11.6f));  // corridor L
            TrimI(new Vector3(3.6f, 7.7f, -2f), new Vector3(0.15f, 0.1f, 11.6f));   // corridor R
            TrimI(new Vector3(-19.5f, 7.8f, 17.8f), new Vector3(0.15f, 0.1f, 26.8f)); // gen hall W
            TrimI(new Vector3(19.5f, 7.8f, 17.8f), new Vector3(0.15f, 0.1f, 26.8f));  // gen hall E
            TrimI(new Vector3(0f, 7.8f, 31.3f), new Vector3(39f, 0.1f, 0.15f));       // gen hall rear
            TrimI(new Vector3(-16f, 13.1f, -20f), new Vector3(30f, 0.1f, 0.15f));     // annex ceiling L
            TrimI(new Vector3(16f, 13.1f, -20f), new Vector3(30f, 0.1f, 0.15f));      // annex ceiling R
            TrimI(new Vector3(-11f, 7.7f, -2f), new Vector3(13.5f, 0.1f, 0.15f));     // side room L
            TrimI(new Vector3(11f, 7.7f, -2f), new Vector3(13.5f, 0.1f, 0.15f));      // side room R
            // Corridor arch frame (interior-nit trim on the exterior-bucket wall).
            TrimI(new Vector3(-2.2f, 2.65f, -8f), new Vector3(0.15f, 4.5f, 1f));
            TrimI(new Vector3(2.2f, 2.65f, -8f), new Vector3(0.15f, 4.5f, 1f));
            TrimI(new Vector3(0f, 5.05f, -8f), new Vector3(4.7f, 0.15f, 1f));
            // v3: mezzanine rooms, flank walls, and railing-top glow strips.
            TrimI(new Vector3(-47.3f, 7.7f, 18f), new Vector3(0.15f, 0.1f, 26f));     // barracks west wall
            TrimI(new Vector3(47.3f, 7.7f, 18f), new Vector3(0.15f, 0.1f, 26f));      // storage east wall
            TrimI(new Vector3(-38f, 9.55f, 4f), new Vector3(20f, 0.06f, 0.1f));       // deck railing top
            TrimI(new Vector3(0f, 9.55f, 4f), new Vector3(8f, 0.06f, 0.1f));          // landing railing top
            TrimI(new Vector3(-20f, 9.55f, 7f), new Vector3(0.1f, 0.06f, 6f));        // landing east railing

            // ---- named anchors — the SceneForge wiring contract.
            void Anchor(string anchorName, float x, float y, float z, float yaw) =>
                p.anchors.Add(new AnchorSpec { name = anchorName, pos = new Vector3(x, y, z), yaw = yaw });
            Anchor("Anchor_GenL", -8f, FloorTop, 18f, 180f);
            Anchor("Anchor_GenR", 8f, FloorTop, 18f, 180f);
            // v3: inventory stations moved from the ground side rooms into the
            // mezzanine Armory (same names — SceneForge finds them by prefix).
            Anchor("Anchor_InvL", -14f, 8.4f, 2f, 180f);
            Anchor("Anchor_InvR", -8f, 8.4f, 2f, 180f);
            Anchor("Anchor_DoorMain", 0f, FloorTop, -32f, 0f);
            Anchor("Anchor_RoofSensor", 40f, 26f, 24f, 0f);
            Anchor("Anchor_PadHint", 58f, 0f, -16f, 0f);
            // v3 room-center anchors for future wiring (unused by SceneForge today).
            Anchor("Anchor_ControlRoom", 11f, 8.4f, 0f, 180f);
            Anchor("Anchor_Barracks", -37f, FloorTop, 19f, 90f);
            Anchor("Anchor_Storage", 30f, FloorTop, 13f, 270f);

            // ---- props (existing greeble meshes; kept clear of the smoke traversal).
            void Prop(string mesh, string mat, float x, float y, float z, float yaw,
                bool collider, float scale = 1f)
            {
                p.props.Add(new PropSpec
                {
                    mesh = mesh, mat = mat, pos = new Vector3(x, y, z),
                    yaw = yaw, collider = collider, scale = scale,
                });
            }
            Prop("pipe_run", "M_Floor", -14f, FloorTop, 24f, 0f, false);
            Prop("pipe_run", "M_Floor", 14f, FloorTop, 24f, 0f, false);
            Prop("crate", mats.hull, -26f, FloorTop, -28f, 20f, true);
            Prop("crate", "M_Floor", -24.3f, FloorTop, -26.2f, 65f, true);
            Prop("crate", mats.hull, 27f, FloorTop, -12f, 140f, true);
            Prop("barrier", "M_Floor", -9f, 0f, -36f, 75f, true);
            Prop("roof_vent", mats.hull, -30f, 26f, 20f, 15f, false);
            Prop("roof_vent", mats.hull, 18f, 26f, 8f, 200f, false);
            Prop("roof_vent", mats.hull, 12f, 14f, -24f, 80f, false);
            // The two procedural antenna_mast props were removed in favour of the imported
            // Repeater Radio Tower (BaseStructureForge), which occupies this corner of the
            // roof. The sensor_mast dish is deliberately NOT touched — it carries the live
            // PulseSensor `dish` transform reference (PrefabForge.cs:1621), so removing it
            // would be a gameplay change rather than a visual one.
            Prop("tower_mast", "M_Floor", -42f, 26f, 22f, 0f, false, scale: 2.5f);

            // ---- v3 room props (all clear of the smoke traversal).
            // Armory (mezz): supply crates near the inventory stations.
            Prop("crate", mats.hull, -16f, 8.4f, -6f, 25f, true);
            Prop("crate", "M_Floor", -6.5f, 8.4f, -6.3f, 60f, true);
            Prop("crate", mats.hull, -44f, 8.4f, 0f, 110f, true); // west-deck spare
            // Control room (mezz): consoles below the gen-hall window + wall screen.
            Prop("console_screen", mats.screen, 7f, 8.4f, 2.6f, 180f, true);
            Prop("console_screen", mats.screen, 11f, 8.4f, 2.6f, 180f, true);
            Prop("console_screen", mats.screen, 15f, 8.4f, 2.6f, 180f, true);
            Prop("console_screen", mats.screen, 16.8f, 8.4f, -2f, 270f, true);
            // Barracks (ground west flank): bunks along the west + north walls.
            foreach (float z in new[] { 12f, 15.5f, 19f, 22.5f, 26f })
                Prop("bunk_frame", mats.interior, -45.8f, FloorTop, z, 90f, true);
            Prop("bunk_frame", mats.interior, -42f, FloorTop, 29.8f, 0f, true);
            Prop("bunk_frame", mats.interior, -37f, FloorTop, 29.8f, 0f, true);
            Prop("crate", "M_Floor", -30f, FloorTop, 24f, 200f, true); // footlockers
            Prop("crate", mats.hull, -31.3f, FloorTop, 22.4f, 240f, true);
            // Storage wing (ground east flank): crate stacks + relocated gen crate.
            Prop("crate", mats.hull, 26f, FloorTop, 10f, 300f, true);
            Prop("crate", "M_Floor", 28f, FloorTop, 24f, 15f, true);
            Prop("crate", mats.hull, 29.6f, FloorTop, 22.5f, 50f, true);
            Prop("crate", mats.hull, 42f, FloorTop, 28f, 335f, true);
            Prop("barrier", "M_Floor", 36f, FloorTop, 14f, 100f, true);

            // ---- v3 ceiling/wall greeble: colliderless boxes in the interior mesh
            // bucket (pipes with vertical drops, annex duct, corridor conduit).
            // All ≥ 4.9 m above walkable floors, clear of every capsule route.
            void Pipe(float cx, float cy, float cz, float sx, float sy, float sz) =>
                p.interiorDeco.Add(new BoxDef
                {
                    center = new Vector3(cx, cy, cz),
                    size = new Vector3(sx, sy, sz),
                    euler = Vector3.zero,
                });
            Pipe(-19.3f, 6.8f, 17.8f, 0.3f, 0.3f, 26f);   // gen hall W wall run
            Pipe(19.3f, 6.8f, 17.8f, 0.3f, 0.3f, 26f);    // gen hall E wall run
            Pipe(-19.3f, 3.5f, 30.5f, 0.3f, 6.6f, 0.3f);  // vertical drops
            Pipe(19.3f, 3.5f, 30.5f, 0.3f, 6.6f, 0.3f);
            Pipe(0f, 12.8f, -14f, 56f, 0.5f, 0.5f);       // annex ceiling duct
            Pipe(-1.5f, 7.5f, -2f, 0.25f, 0.25f, 11.6f);  // corridor ceiling conduits
            Pipe(1.5f, 7.5f, -2f, 0.25f, 0.25f, 11.6f);
            Pipe(-47.35f, 7.4f, 18f, 0.3f, 0.3f, 24f);    // barracks west-wall run
            Pipe(47.35f, 7.4f, 18f, 0.3f, 0.3f, 24f);     // storage east-wall run
            Pipe(47.35f, 3.9f, 29.5f, 0.3f, 7.3f, 0.3f);  // storage vertical drop

            // ---- interior ambient volume boxes (hall + annex bay). The hall box
            // spans the full block (X ±47, y 0.4..25.2, Z -7.6..31.6) so it already
            // covers the v3 mezzanine rooms and the opened barracks/storage flanks.
            p.interiorVolumes.Add(new BoxDef
            {
                center = new Vector3(0f, 12.8f, 12f),
                size = new Vector3(94f, 24.8f, 39.2f),
            });
            p.interiorVolumes.Add(new BoxDef
            {
                center = new Vector3(0f, 6.8f, -20f),
                size = new Vector3(62f, 12.4f, 22.4f),
            });
            return p;
        }

        /// <summary>Bastion_B — small Beta outpost, 48×32 footprint, h 12, one
        /// 6×5 door (vehicles not expected inside), window slits, parapet, skirt.</summary>
        static BuildingPlan BastionPlan(string buildingName, MatSet mats)
        {
            var p = new BuildingPlan { name = buildingName, reflectionProbe = false };

            var front = new WallRun
            {
                a = new Vector2(-24f, -16f), b = new Vector2(24f, -16f),
                height = 12f, linerOffset = -0.43f,
            };
            front.openings.Add(new Opening(24f, 6f, 5f, FloorTop, true));
            p.walls.Add(front);

            var left = new WallRun
            {
                a = new Vector2(-24f, -16f), b = new Vector2(-24f, 16f),
                height = 12f, linerOffset = +0.43f,
            };
            var right = new WallRun
            {
                a = new Vector2(24f, -16f), b = new Vector2(24f, 16f),
                height = 12f, linerOffset = -0.43f,
            };
            var rear = new WallRun
            {
                a = new Vector2(-24f, 16f), b = new Vector2(24f, 16f),
                height = 12f, linerOffset = +0.43f,
            };
            foreach (float c in new[] { 10f, 22f })
            {
                left.openings.Add(new Opening(c, 3f, 0.6f, 4f, false));
                right.openings.Add(new Opening(c, 3f, 0.6f, 4f, false));
            }
            rear.openings.Add(new Opening(14f, 3f, 0.6f, 4f, false));
            rear.openings.Add(new Opening(34f, 3f, 0.6f, 4f, false));
            p.walls.Add(left); p.walls.Add(right); p.walls.Add(rear);

            p.slabs.Add(new SlabSpec { rect = new Rect(-25f, -17f, 50f, 34f), topY = FloorTop, thickness = 0.6f });
            p.slabs.Add(new SlabSpec { rect = new Rect(-24f, -16f, 48f, 32f), topY = FloorTop, thickness = 0.5f });
            p.slabs.Add(new SlabSpec { rect = new Rect(-24.4f, -16.4f, 48.8f, 32.8f), topY = 12f, thickness = 0.8f });

            void Parapet(float cx, float cz, float sx, float sz)
            {
                p.deco.Add(new BoxDef
                {
                    center = new Vector3(cx, 12.6f, cz),
                    size = new Vector3(sx, 1.2f, sz),
                    euler = Vector3.zero,
                });
            }
            Parapet(0f, -16.2f, 48.8f, 0.4f);
            Parapet(0f, 16.2f, 48.8f, 0.4f);
            Parapet(-24.2f, 0f, 0.4f, 32.8f);
            Parapet(24.2f, 0f, 0.4f, 32.8f);

            p.rooms.Add(new RoomSpec { name = "MainRoom", rect = new Rect(-23.6f, -15.6f, 47.2f, 31.2f), ceilingY = 11.2f });

            p.lights.Add(new LightSpec
            {
                name = "Point_MainA", pos = new Vector3(0f, 7f, 5f),
                spot = false, shadows = false, lumen = 600f, range = 10f,
            });
            p.lights.Add(new LightSpec
            {
                name = "Point_MainB", pos = new Vector3(0f, 7f, -7f),
                spot = false, shadows = false, lumen = 600f, range = 10f,
            });

            void TrimI(Vector3 c, Vector3 s) =>
                p.trims.Add(new TrimBox { center = c, size = s, interiorMat = true });
            TrimI(new Vector3(0f, 10.8f, 15.2f), new Vector3(46f, 0.1f, 0.15f));
            TrimI(new Vector3(0f, 10.8f, -15.2f), new Vector3(46f, 0.1f, 0.15f));
            TrimI(new Vector3(-23.2f, 10.8f, 0f), new Vector3(0.15f, 0.1f, 30f));
            TrimI(new Vector3(23.2f, 10.8f, 0f), new Vector3(0.15f, 0.1f, 30f));

            void Anchor(string anchorName, float x, float y, float z, float yaw) =>
                p.anchors.Add(new AnchorSpec { name = anchorName, pos = new Vector3(x, y, z), yaw = yaw });
            Anchor("Anchor_DoorMain", 0f, FloorTop, -16f, 0f);
            Anchor("Anchor_InvL", -18f, FloorTop, 10f, 90f);
            Anchor("Anchor_RoofSensor", 20f, 12f, 12f, 0f);

            p.props.Add(new PropSpec { mesh = "crate", mat = mats.hull, pos = new Vector3(-18f, FloorTop, -10f), yaw = 30f, collider = true, scale = 1f });
            p.props.Add(new PropSpec { mesh = "crate", mat = "M_Floor", pos = new Vector3(-16.4f, FloorTop, -8.3f), yaw = 70f, collider = true, scale = 1f });
            p.props.Add(new PropSpec { mesh = "roof_vent", mat = mats.hull, pos = new Vector3(10f, 12f, 6f), yaw = 45f, collider = false, scale = 1f });

            p.interiorVolumes.Add(new BoxDef
            {
                center = new Vector3(0f, 6.2f, 0f),
                size = new Vector3(46.4f, 11.6f, 30.4f),
            });
            return p;
        }

        // ------------------------------------------------------- supporting assets

        /// <summary>
        /// Interior ambient suppression. With bakedGI off, interiors glow with full sky ambient
        /// straight through their walls, which both flattens them and drowns out their own
        /// punctual lights. HDRP solved it per-Volume with IndirectLightingController 0.15 /
        /// reflection 0.4 (APV rejected for headless-bake fragility).
        ///
        /// URP has no such override and no per-Volume ambient at all, so there is no profile to
        /// build: the multipliers live on the InteriorAmbientZone component that AddInteriorVolume
        /// attaches, and SkyDirector applies them to the one global ambient it already drives.
        /// The values are kept here so the interior look stays a forge-time decision.
        ///
        /// Still missing versus HDRP: the interior Fog override (meanFreePath 4000 = clear indoor
        /// air) that locally beat the global 720 m atmospheric fog. URP fog is a global Lighting
        /// setting, so interiors cannot opt out of fog per volume.
        /// </summary>
        /// CALIBRATED: this is a BOOST in URP, not the cut HDRP used, and the sign flip is the
        /// point. HDRP could afford to suppress interior ambient to 0.15 because SSGI and SSR put
        /// bounce light back on the walls. URP has neither, so ambient is the only fill a wall
        /// ever gets — cutting it rendered the hall's walls pure black (69% of the frame crushed
        /// to zero against HDRP's 0.4%) while the spot pools on the floor read correctly.
        /// Revisit once APV is baked (it restores real bounce, at which point this should come
        /// back down toward HDRP's value).
        // RE-DERIVED with APV baked: interiors inside the probe volumes are APV-lit, so the
        // global-ambient scale no longer reaches their walls (measured: interior_hall 1.133
        // at 3.0 vs 1.135 at 1.5 — inert). 1.0 = neutral; kept for any future interior
        // outside APV coverage. Pre-APV this was 3.0 (ambient stood in for bounce).
        // 2026-09-02 lighting pass: the URP asset now runs LegacyLightProbes — APV is OFF,
        // so the premise of the 1.0 re-derivation is gone and interiors had neither bounce
        // nor boost (walls crushed to black). Partially restored; below the old 3.0 because
        // the same pass also raised interior lumens and DayAmbient. Re-derive again if APV
        // ever comes back on.
        const float InteriorAmbientMultiplier = 2.0f;
        const float InteriorReflectionMultiplier = 1.0f;

        /// <summary>ArchitectureForge-private interior prop meshes (v3), saved into
        /// Assets/Meshes/Buildings/ so they never collide with MeshForge names:
        /// bunk_frame — barracks bunk from box primitives (1.0 × 1.9 × 2.2: four
        /// posts, two decks, two mattress slabs); console_screen — control-room
        /// console (pedestal, desk, 15°-tilted screen panel that takes M_Screen_*).
        /// </summary>
        static void SaveInteriorPropMeshes()
        {
            var bunk = new MeshBuilder();
            foreach (float sx in new[] { -0.45f, 0.45f })
                foreach (float sz in new[] { -1.05f, 1.05f })
                    bunk.Box(new Vector3(sx, 0.95f, sz), new Vector3(0.08f, 1.9f, 0.08f));
            bunk.Box(new Vector3(0f, 0.55f, 0f), new Vector3(1.0f, 0.1f, 2.2f));   // lower deck
            bunk.Box(new Vector3(0f, 1.35f, 0f), new Vector3(1.0f, 0.1f, 2.2f));   // upper deck
            bunk.Box(new Vector3(0f, 0.64f, 0f), new Vector3(0.9f, 0.08f, 2.1f));  // mattresses
            bunk.Box(new Vector3(0f, 1.44f, 0f), new Vector3(0.9f, 0.08f, 2.1f));
            Forge.CreateAsset(bunk.Build("bunk_frame"), BuildingMeshDir + "bunk_frame.asset");

            var console = new MeshBuilder();
            console.Box(new Vector3(0f, 0.35f, 0f), new Vector3(1.4f, 0.7f, 0.5f));      // pedestal
            console.Box(new Vector3(0f, 0.74f, -0.1f), new Vector3(1.6f, 0.08f, 0.7f));  // desk
            console.Box(Matrix4x4.TRS(new Vector3(0f, 1.35f, 0.15f),
                Quaternion.Euler(-15f, 0f, 0f), Vector3.one), new Vector3(1.5f, 0.8f, 0.06f));
            Forge.CreateAsset(console.Build("console_screen"),
                BuildingMeshDir + "console_screen.asset");
        }

        /// <summary>12×5×0.6 perimeter wall panel (v2 scale) + cap/skirt. SceneForge's
        /// wall-ring trim sits on the cap at y ≈ 5.3.</summary>
        static void SaveWallV2Mesh()
        {
            var b = new MeshBuilder();
            b.Box(new Vector3(0f, 2.5f, 0f), new Vector3(12f, 5f, 0.6f));
            b.Box(new Vector3(0f, 5.15f, 0f), new Vector3(12f, 0.3f, 0.9f));  // cap
            b.Box(new Vector3(0f, 0.25f, 0f), new Vector3(12f, 0.5f, 1.0f));  // skirt
            Forge.CreateAsset(b.Build("wall_segment_v2"), MeshDir + "wall_segment_v2.asset");
        }

        /// <summary>ForceField_Large — same wiring pattern as PrefabForge's ForceField
        /// (pane renderer FIRST child, solid + trigger BoxColliders on the root,
        /// ForceField/Health/PoweredObject) but sized to span the 10×6 m vehicle
        /// door. Placed by SceneForge at Anchor_DoorMain. Saved into Resources so
        /// SceneForge.Place() finds it by the usual path.</summary>
        static void ForgeForceFieldLarge()
        {
            var fb = new MeshBuilder();
            fb.Box(new Vector3(-5.3f, 3.6f, 0f), new Vector3(0.5f, 6.4f, 0.5f));
            fb.Box(new Vector3(5.3f, 3.6f, 0f), new Vector3(0.5f, 6.4f, 0.5f));
            fb.Box(new Vector3(0f, 6.85f, 0f), new Vector3(11.2f, 0.5f, 0.5f));
            fb.Box(new Vector3(0f, 0.08f, 0f), new Vector3(11.2f, 0.16f, 0.6f));
            Mesh frameMesh = Forge.CreateAsset(fb.Build("forcefield_frame_large"),
                MeshDir + "forcefield_frame_large.asset");

            var ff = new GameObject("ForceField_Large") { layer = GameLayers.ForceField };
            var health = ff.AddComponent<Health>();
            health.maxHealth = 1000f;
            health.category = HealthCategory.BaseObject;
            health.team = Team.Alpha;
            health.displayName = "Field Gate";
            health.destroyOnDeath = false;
            var field = ff.AddComponent<ForceField>();
            field.team = Team.Alpha;
            field.pushSpeed = 8f;
            ff.AddComponent<PoweredObject>();

            // Field pane FIRST: ForceField pulses GetComponentInChildren<Renderer>().
            var pane = new GameObject("FieldPane") { layer = GameLayers.ForceField };
            pane.transform.SetParent(ff.transform, false);
            pane.transform.localPosition = new Vector3(0f, 3.4f, 0f);
            var paneB = new MeshBuilder();
            paneB.Box(Vector3.zero, new Vector3(10.2f, 6f, 0.08f));
            Mesh paneMesh = Forge.CreateAsset(paneB.Build("forcefield_pane_large"),
                MeshDir + "forcefield_pane_large.asset");
            pane.AddComponent<MeshFilter>().sharedMesh = paneMesh;
            pane.AddComponent<MeshRenderer>().sharedMaterial = LoadMatOr("M_Glass", "M_Glass");

            var frame = new GameObject("Frame") { layer = GameLayers.ForceField };
            frame.transform.SetParent(ff.transform, false);
            frame.AddComponent<MeshFilter>().sharedMesh = frameMesh;
            frame.AddComponent<MeshRenderer>().sharedMaterial = LoadMatOr("M_Floor", "M_Fallback_Floor");

            var solid = ff.AddComponent<BoxCollider>();
            solid.center = new Vector3(0f, 3.4f, 0f);
            solid.size = new Vector3(10.2f, 6f, 0.25f);
            var trig = ff.AddComponent<BoxCollider>();
            trig.isTrigger = true;
            trig.center = new Vector3(0f, 3.5f, 0f);
            trig.size = new Vector3(10.8f, 6.6f, 1.6f);
            field.solidCollider = solid;
            field.triggerCollider = trig;

            string path = "Assets/Resources/" + TarsiegePaths.BasePrefabDir +
                          "ForceField_Large.prefab";
            Forge.EnsureFolder("Assets/Resources/Prefabs/BaseObjects");
            GameObject asset = PrefabUtility.SaveAsPrefabAsset(ff, path, out bool ok);
            UnityEngine.Object.DestroyImmediate(ff);
            if (!ok || asset == null)
                throw new InvalidOperationException("[ArchitectureForge] Failed saving " + path);
            Forge.Ok(path);
        }
    }
}
