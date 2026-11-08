using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using Unity.Cinemachine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Assembles the playable sandbox scene: managers, HDRP camera + sun + volume,
    /// terrain + rock scatter, AlphaBase (player) and BetaBase (hostile), ski course,
    /// target dummies, waypoints and pre-spawned vehicles. Ends with a wiring
    /// validation pass, then saves Assets/Scenes/TarsiegeSandbox.unity.
    /// </summary>
    internal static class SceneForge
    {
        const string ScenePath = "Assets/Scenes/TarsiegeSandbox.unity";
        const string TerrainDataPath = "Assets/Settings/TarsiegeTerrain.asset";
        const string ScatterPath = "Assets/Settings/rock_scatter.json";
        const string VolumeProfilePath = "Assets/Settings/TarsiegeVolumeProfile.asset";

        const string StormProfilePath = "Assets/Settings/TarsiegeStormProfile.asset";
        const string GeneratedAudioDir = "Assets/Audio/Generated/";
        const string BuildingPrefabDir = "Assets/Prefabs/Buildings/";
        // The bundled URP decal Shader Graph currently corrupts receiver alpha on
        // Metal (projected transparent texels punch holes in opaque architecture).
        // Keep the authored placements dormant until a receiver-safe decal graph
        // replaces it; clean intact surfaces are preferable to broken silhouettes.
        static readonly bool ProceduralDecalsEnabled = false;

        static readonly Vector2 SiteA = new Vector2(900f, 1000f);
        static readonly Vector2 SiteB = new Vector2(3200f, 3100f);

        // Temporary showroom of every robot-pack colour variant, parked on the Alpha
        // base's left flank so the team pair can be picked by eye in-game. Flip to
        // false and re-run ForgeScene once the colours are chosen (the scene is a
        // build artifact — SceneForge.Run rebuilds it from an empty scene every time).
        // Prototype showroom only; never include dozens of animated skinned robots
        // in the production sandbox scene.
        static readonly bool ColourLineupEnabled = false;
        const string RobotPackDir = "Assets/FaxLab3D/SciFiRobotCharactersPack/";

        static Terrain _terrain;
        static GameObject _managers;
        static Light _sun;

        internal static void Run()
        {
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            CreateManagers();
            CreateTerrain();     // before anything that samples heights
            ScatterRocks();
            CreateSunAndVolume();
            CreateMainCamera();
            CreateCinematicCameras();
            CreateFeatureSystems(); // after terrain + sun (wires both)
            CreateSkyRig();
            // MountainRing retired 2026-08-24 (owner call): the photographic panorama
            // skybox IS the horizon now; ring geometry would draw in front of it.
            BuildAlphaBase();
            BuildBetaBase();
            BuildComplexC();     // additive Site C; samples terrain, never writes it
            BuildReliquary();    // Fable 5; monumental self-grounding interior landscape
            BuildCitadelGate();  // carved mountain-base entrance behind the Alpha yard
            CloseQuartersArenaForge.PlaceInScene(); // Furnace Nine: compact multi-lane CQC arena
            BuildSkiCourse();
            BuildDummies();
            BuildSkiGlueGauntlet(); // inactive feel-test gauntlet; stamps come from ColliderIdentityForge
            if (ColourLineupEnabled) BuildColourLineup();
            BuildWaypoints();
            SpawnVehicles();
            ConfigureLighting();

            Validate();

            Forge.EnsureFolder("Assets/Scenes");
            if (!EditorSceneManager.SaveScene(scene, ScenePath))
                throw new InvalidOperationException("[SceneForge] Failed saving scene " + ScenePath);
            Forge.Ok(ScenePath);
            AddToBuildSettings();

            // NOTE: no scene-dressing chain here. Interior hall lighting lives in
            // ArchitectureForge's per-building light plan (inside the 12-light
            // per-building / 32 scene budget the smoke gate enforces) rather than as
            // a bolt-on scene pass — an earlier InteriorLightForge added 10 extra
            // lights on top and blew the scene budget to 42. Hero rocks and brutalist
            // base dressing were cut by art direction (2026-08-03); the terrain's own
            // basemapDistance (ConfigureTerrain) carries the distant-splat fix.

            // Last, because it has to see the final scene: the rebuild also destroys the
            // probe rig (APV volumes, per-scene data, the LightingData link) while leaving
            // APV switched ON in the URP tier assets — enabled and empty, which renders
            // black indirect rather than degrading to the legacy path. This restores the
            // scaffold and fails closed; BakeApv (GPU) still owns the actual bounce.
            ApvForge.EnsureScaffold();

            // Chained, not left to callers: the rebuild above destroyed every
            // SimColliderAuthoring stamp, and without them SimColliderRegistry fails
            // closed on the whole map (manifest closure step 2). Re-derives the stable
            // ids from the final hierarchy and re-emits the row-6101 revision asset.
            ColliderIdentityForge.Run();
        }

        // ==================================================================== helpers

        static float H(float x, float z)
        {
            return _terrain.SampleHeight(new Vector3(x, 0f, z)) + _terrain.transform.position.y;
        }

        static Vector3 OnGround(float x, float z, float yOffset = 0f)
        {
            return new Vector3(x, H(x, z) + yOffset, z);
        }

        static GameObject Group(string groupName, Transform parent = null)
        {
            var go = new GameObject(groupName);
            if (parent != null) go.transform.SetParent(parent, true);
            return go;
        }

        static GameObject Place(string resourcesPath, Vector3 pos, float yaw,
            Transform parent, string instanceName = null)
        {
            var prefab = Resources.Load<GameObject>(resourcesPath);
            if (prefab == null)
                throw new InvalidOperationException("[SceneForge] Missing prefab Resources/" +
                                                    resourcesPath + " — run ForgePrefabs first.");
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            if (parent != null)
                go.transform.SetParent(parent, true);
            go.transform.SetPositionAndRotation(pos, Quaternion.Euler(0f, yaw, 0f));
            if (!string.IsNullOrEmpty(instanceName)) go.name = instanceName;
            return go;
        }

        /// <summary>Push a team onto every team-carrying component of an instance.</summary>
        static void SetTeam(GameObject go, Team team)
        {
            foreach (var h in go.GetComponentsInChildren<Health>(true)) h.team = team;
            foreach (var t in go.GetComponentsInChildren<TargetableEntity>(true)) t.team = team;
            foreach (var s in go.GetComponentsInChildren<PulseSensor>(true)) s.team = team;
            foreach (var p in go.GetComponentsInChildren<PoweredObject>(true)) p.team = team;
            foreach (var i in go.GetComponentsInChildren<InventoryStation>(true)) i.team = team;
            foreach (var v in go.GetComponentsInChildren<VehicleStation>(true)) v.team = team;
            foreach (var f in go.GetComponentsInChildren<ForceField>(true)) f.team = team;
            foreach (var b in go.GetComponentsInChildren<BaseTurret>(true)) b.team = team;
        }

        /// <summary>Swap Alpha hull/emissive materials for the Beta faction set.</summary>
        static void ApplyTeamMaterials(GameObject go, Team team)
        {
            if (team != Team.Beta) return;
            var hullBeta = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/M_HullBeta.mat");
            var baseHullBeta = AssetDatabase.LoadAssetAtPath<Material>(
                "Assets/Materials/M_BaseHullBeta.mat");
            var trimBeta = AssetDatabase.LoadAssetAtPath<Material>(
                "Assets/Materials/M_Trim_Beta.mat");
            var emisBeta = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/M_Emissive_Beta.mat");
            var screenBeta = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/M_Screen_Beta.mat");
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            {
                Material[] mats = r.sharedMaterials;
                bool changed = false;
                for (int i = 0; i < mats.Length; i++)
                {
                    if (mats[i] == null) continue;
                    if (mats[i].name.Contains("M_BaseHullAlpha") && baseHullBeta != null)
                    {
                        mats[i] = baseHullBeta;
                        changed = true;
                    }
                    else if (mats[i].name.Contains("M_Trim_Alpha") && trimBeta != null)
                    {
                        mats[i] = trimBeta;
                        changed = true;
                    }
                    else if (mats[i].name.Contains("M_HullAlpha") && hullBeta != null)
                    {
                        mats[i] = hullBeta;
                        changed = true;
                    }
                    else if (mats[i].name.Contains("M_Screen_Alpha") && screenBeta != null)
                    {
                        mats[i] = screenBeta;
                        changed = true;
                    }
                    else if (mats[i].name.Contains("M_Emissive_Alpha") && emisBeta != null)
                    {
                        mats[i] = emisBeta;
                        changed = true;
                    }
                    else if (TryRobotBetaMaterial(mats[i].name, out Material robotBeta))
                    {
                        mats[i] = robotBeta;
                        changed = true;
                    }
                }
                if (changed) r.sharedMaterials = mats;
            }
        }

        /// <summary>
        /// Robot-pack bodies are painted M_&lt;Character&gt;_&lt;Colour&gt; (or bare
        /// M_&lt;Character&gt; for the unpainted base), so rather than enumerating two
        /// dozen name pairs, recognise the character and re-point at that same
        /// character's Beta colour. Returns false — leaving the Alpha material in
        /// place — for anything that is not a robot body, or when the Beta variant is
        /// missing. Never nulls a slot.
        /// </summary>
        static bool TryRobotBetaMaterial(string matName, out Material beta)
        {
            beta = null;
            if (string.IsNullOrEmpty(matName) || !matName.StartsWith("M_", StringComparison.Ordinal))
                return false;

            // Instanced materials arrive as "M_Tactical_Blue (Instance)".
            int paren = matName.IndexOf(' ');
            string clean = paren >= 0 ? matName.Substring(0, paren) : matName;

            string character = null;
            foreach (var t in CharacterForge.BodyTiers)
                if (clean == "M_" + t.Character ||
                    clean.StartsWith("M_" + t.Character + "_", StringComparison.Ordinal))
                { character = t.Character; break; }
            if (character == null) return false;

            string path = RobotPaths.Mat(character, TeamUtil.BodyColorName(Team.Beta));
            beta = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (beta == null)
                Debug.LogWarning("[SceneForge] Beta robot material missing: " + path +
                                 " — leaving " + matName + " in place.");
            return beta != null;
        }

        static void SetDisplayName(GameObject go, string display)
        {
            var h = go.GetComponent<Health>();
            if (h != null) h.displayName = BrandDisplayName(display);
            go.name = display;
        }

        static string BrandDisplayName(string display)
        {
            if (string.IsNullOrEmpty(display)) return display;
            return display.Replace("Alpha", "Gale").Replace("Beta", "Forge")
                .Replace("Inventory Station", "Armory")
                .Replace("Vehicle Station", "Hangar")
                .Replace("AA Turret", "AA Sentry")
                .Replace("Plasma Turret", "Plasma Sentry")
                .Replace("Mortar Turret", "Mortar Sentry")
                .Replace("Missile Turret", "Missile Sentry")
                .Replace("Base Turret", "Sentry")
                .Replace("Force Field", "Field Gate")
                .Replace("Gate Field", "Field Gate");
        }

        /// <summary>Static decorative mesh with an optional MeshCollider (bunkers, walls, pads).</summary>
        static GameObject StaticMesh(string meshName, string matName, Vector3 pos, float yaw,
            Transform parent, string instanceName, bool collider = true)
        {
            var go = new GameObject(instanceName) { layer = GameLayers.BaseObject };
            go.transform.SetParent(parent, true);
            go.transform.SetPositionAndRotation(pos, Quaternion.Euler(0f, yaw, 0f));
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>("Assets/Meshes/" + meshName + ".asset");
            var mat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/" + matName + ".mat");
            if (mesh == null)
                throw new InvalidOperationException("[SceneForge] Missing mesh " + meshName);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            if (collider)
                go.AddComponent<MeshCollider>().sharedMesh = mesh;
            go.isStatic = true;
            return go;
        }

        /// <summary>HDRP decal projector; projects along the +Z of the given euler rotation.</summary>
        static void Decal(string matName, Vector3 pos, Vector3 euler, Vector3 size,
            Transform parent, string instanceName, float fade = 1f)
        {
            if (!ProceduralDecalsEnabled) return;
            var mat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/Decals/D_" +
                                                              matName + ".mat");
            if (mat == null)
            {
                Debug.LogWarning("[SceneForge] Decal material missing: " + matName + " (skipped)");
                return;
            }
            var go = new GameObject(instanceName);
            go.transform.SetParent(parent, true);
            go.transform.SetPositionAndRotation(pos, Quaternion.Euler(euler));
            var proj = go.AddComponent<DecalProjector>();
            proj.material = mat;
            proj.size = size;
            proj.fadeFactor = fade;
            proj.pivot = new Vector3(0f, 0f, size.z * 0.5f);
        }

        /// <summary>Emissive light strip laid on top of a wall cap.</summary>
        static void TrimTop(GameObject wall, Team team, float topOffset = 3.23f)
        {
            StaticMesh("trim_strip", team == Team.Alpha ? "M_Trim_Alpha" : "M_Trim_Beta",
                wall.transform.position + Vector3.up * topOffset, wall.transform.eulerAngles.y,
                wall.transform, wall.name + "_Trim", collider: false);
        }

        /// <summary>
        /// wall_v2 (12x5, ArchitectureForge/MeshForge v2) when it exists, else the
        /// v1 wall_segment. Trim cap offset follows the wall height (5.23 vs 3.23).
        /// </summary>
        static string WallMeshName(out float trimOffset)
        {
            if (AssetDatabase.LoadAssetAtPath<Mesh>("Assets/Meshes/wall_v2.asset") != null)
            {
                trimOffset = 5.23f;
                return "wall_v2";
            }
            if (AssetDatabase.LoadAssetAtPath<Mesh>(
                    "Assets/Meshes/wall_segment_v2.asset") != null)
            {
                trimOffset = 5.3f; // ArchitectureForge cap sits at y≈5.3
                return "wall_segment_v2";
            }
            trimOffset = 3.23f;
            return "wall_segment";
        }

        // ============================================================= v2 buildings

        /// <summary>
        /// Instantiate an ArchitectureForge building prefab (parallel-authored under
        /// Assets/Prefabs/Buildings/). Returns null when absent so every call site
        /// degrades to the v1 kit placement. Adds a dirt-apron decal sized from the
        /// renderer bounds (B5: kills the floating-on-grass read).
        /// </summary>
        static GameObject PlaceBuilding(string buildingName, Vector3 pos, float yaw,
            Transform parent, Team team, string instanceName)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                BuildingPrefabDir + buildingName + ".prefab");
            if (prefab == null)
            {
                Debug.LogWarning("[SceneForge] Building prefab missing (v1 fallback): " +
                                 BuildingPrefabDir + buildingName + ".prefab");
                return null;
            }
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            go.transform.SetParent(parent, true);
            go.transform.SetPositionAndRotation(pos, Quaternion.Euler(0f, yaw, 0f));
            if (!string.IsNullOrEmpty(instanceName)) go.name = instanceName;
            SetTeam(go, team);
            ApplyTeamMaterials(go, team);

            // Foundation dirt apron projected around the footprint.
            Bounds b = new Bounds(pos, Vector3.zero);
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
                b.Encapsulate(r.bounds);
            Decal("grime_radial", new Vector3(b.center.x, pos.y + 0.4f, b.center.z),
                new Vector3(90f, yaw, 0f),
                new Vector3(b.size.x + 10f, b.size.z + 10f, 3f),
                go.transform, instanceName + "_Apron", 0.8f);

            Forge.Ok("Building " + buildingName + " → " + instanceName);
            return go;
        }

        /// <summary>
        /// Instantiate a prefab addressed by full asset path rather than by Resources
        /// path. Place() is Resources.Load-only, and vendored packs do not live under
        /// Resources/. Returns null (no throw) when the asset is absent, so a scene
        /// forge stays green on a project that has not imported the pack.
        /// </summary>
        static GameObject PlaceAsset(string assetPath, Vector3 pos, float yaw,
            Transform parent, string instanceName = null)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
            if (prefab == null) return null;
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            go.transform.SetParent(parent, true);
            go.transform.SetPositionAndRotation(pos, Quaternion.Euler(0f, yaw, 0f));
            if (!string.IsNullOrEmpty(instanceName)) go.name = instanceName;
            return go;
        }

        static Transform FindAnchor(GameObject building, string anchorName)
        {
            if (building == null) return null;
            foreach (var t in building.GetComponentsInChildren<Transform>(true))
                if (t.name == anchorName) return t;
            return null;
        }

        static Transform FindDeepChild(Transform root, string childName)
        {
            if (root == null) return null;
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == childName) return t;
            return null;
        }

        static Renderer FindRenderer(GameObject root, string childName)
        {
            Transform t = root != null ? FindDeepChild(root.transform, childName) : null;
            return t != null ? t.GetComponent<Renderer>() : null;
        }

        static GameObject FlagPart(PrimitiveType type, string partName, Transform parent,
            Vector3 localPosition, Vector3 localScale, Material material, bool collider,
            bool markStatic = true)
        {
            var part = GameObject.CreatePrimitive(type);
            part.name = partName;
            part.layer = GameLayers.BaseObject;
            part.transform.SetParent(parent, false);
            part.transform.localPosition = localPosition;
            part.transform.localScale = localScale;
            part.GetComponent<Renderer>().sharedMaterial = material;
            if (!collider)
                UnityEngine.Object.DestroyImmediate(part.GetComponent<Collider>());
            // The banner travels with a carrier, so it must not be batched as static.
            part.isStatic = markStatic;
            return part;
        }

        /// <summary>
        /// A team's flag plinth: pole and platform (static dressing) plus the two
        /// components the match runs on — a FlagStand that scores, and a CarryableFlag
        /// that can leave. The banner is deliberately a separate, non-static child so
        /// it can travel with a carrier without dragging the pole along.
        /// </summary>
        static void BuildFlagArea(Transform parent, Team team, Vector3 position, float yaw)
        {
            bool alpha = team == Team.Alpha;
            var floor = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/M_Floor.mat");
            var hull = AssetDatabase.LoadAssetAtPath<Material>(
                alpha ? "Assets/Materials/M_BaseHullAlpha.mat" : "Assets/Materials/M_BaseHullBeta.mat");
            var trim = AssetDatabase.LoadAssetAtPath<Material>(
                alpha ? "Assets/Materials/M_Trim_Alpha.mat" : "Assets/Materials/M_Trim_Beta.mat");
            var emissive = AssetDatabase.LoadAssetAtPath<Material>(
                alpha ? "Assets/Materials/M_Emissive_Alpha.mat" : "Assets/Materials/M_Emissive_Beta.mat");

            var area = Group(team + " Flag Area", parent);
            area.transform.SetPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));

            // Platform collider: NOT the primitive's CapsuleCollider. A capsule under
            // a squashed non-uniform scale (2.8, 0.15, 2.8) degenerates into a ~1.4 m
            // radius bulge around the pole — an invisible wall that pinned three flag
            // carriers on the "lip" in the 2026-08-02 playtest. A convex MeshCollider
            // on the cylinder mesh matches the visual disc exactly.
            var platform = FlagPart(PrimitiveType.Cylinder, "Flag Platform", area.transform,
                new Vector3(0f, 0.15f, 0f), new Vector3(2.8f, 0.15f, 2.8f), floor, false);
            var platformCol = platform.AddComponent<MeshCollider>();
            platformCol.sharedMesh = platform.GetComponent<MeshFilter>().sharedMesh;
            platformCol.convex = true;
            FlagPart(PrimitiveType.Cylinder, "Flag Platform Glow", area.transform,
                new Vector3(0f, 0.34f, 0f), new Vector3(2.35f, 0.05f, 2.35f), trim, false);
            FlagPart(PrimitiveType.Cylinder, "Flag Pole", area.transform,
                new Vector3(0f, 3.55f, 0f), new Vector3(0.09f, 3.2f, 0.09f), floor, false);

            // Egress ramps on two opposite sides (playtest S2: flat flag yards give a
            // walk-speed carrier no ski exit). ~5° prisms from the platform top to the
            // ground: shallow enough to ski down and to walk up, and they keep the
            // stand's raised identity instead of flattening it.
            const float rampLen = 3.6f, rampThick = 0.12f, rampWidth = 2.4f, lipTop = 0.30f;
            float rampAngle = Mathf.Atan2(lipTop, rampLen) * Mathf.Rad2Deg;
            for (int side = 0; side < 2; side++)
            {
                float sign = side == 0 ? 1f : -1f;
                var ramp = FlagPart(PrimitiveType.Cube,
                    side == 0 ? "Flag Ramp E" : "Flag Ramp W", area.transform,
                    new Vector3(sign * (1.4f + rampLen * 0.5f - 0.25f), lipTop * 0.5f, 0f),
                    new Vector3(rampLen, rampThick, rampWidth), floor, true);
                // Slope down and away from the platform edge.
                ramp.transform.localRotation = Quaternion.Euler(0f, 0f, -sign * rampAngle);
            }

            // Scoring volume + the flag's rest point.
            var standGo = Group("Flag Stand", area.transform);
            standGo.transform.localPosition = Vector3.zero;
            standGo.transform.localRotation = Quaternion.identity;
            var anchor = Group("Flag Anchor", standGo.transform);
            anchor.transform.localPosition = new Vector3(0f, 5.75f, 0f);
            anchor.transform.localRotation = Quaternion.identity;
            var stand = standGo.AddComponent<FlagStand>();
            stand.team = team;
            stand.flagAnchor = anchor.transform;

            // The banner: its own root, because CarryableFlag drives this transform.
            var flagRoot = Group(team + " Flag", area.transform);
            flagRoot.transform.localPosition = new Vector3(0f, 5.75f, 0f);
            flagRoot.transform.localRotation = Quaternion.identity;
            FlagPart(PrimitiveType.Cube, "Banner", flagRoot.transform,
                new Vector3(1.45f, 0f, 0f), new Vector3(2.7f, 1.45f, 0.08f), hull, false,
                markStatic: false);
            FlagPart(PrimitiveType.Cube, "Banner Stripe", flagRoot.transform,
                new Vector3(0.45f, 0f, -0.05f), new Vector3(0.28f, 1.25f, 0.1f), emissive, false,
                markStatic: false);
            var flag = flagRoot.AddComponent<CarryableFlag>();
            flag.team = team;
            // Contest window for a flag dropped in the field (F0034). Set explicitly
            // rather than left to the component default: the scene serializes whatever
            // the default was on the day AddComponent ran, so a later change to the
            // field default would silently never reach the built scene.
            flag.returnDelay = 15f;

            var marker = Group("Flag Marker", area.transform);
            marker.transform.localPosition = new Vector3(0f, 6.9f, 0f);
            marker.AddComponent<Waypoint>().label = TeamUtil.DisplayName(team) + " Key";
            // F0029: the waypoint label carries the lock state ("[LOCKED]" while the
            // owner's power still shields the flag).
            var lockStatus = marker.AddComponent<FlagLockStatus>();
            lockStatus.team = team;
            // The "you cannot take this yet" sting. Left null by the first pass, which
            // is half of why touching a locked flag felt like touching nothing.
            // Owner call 2026-09-01: no beepy feedback sounds. The "KEY SEALED" HUD
            // alert carries the message; the lock_warn beep stays unwired.
            lockStatus.shieldDeniedSound = null;

            // The lock made visible (F0029): a team-colored energy shield over the
            // stand while this team's generators keep it powered. Presentation only —
            // no collider; the authoritative gate stays MatchCore.CanTakeFlagOf,
            // which reads the same POWER state FlagShieldVisual mirrors.
            //
            // Three parts, because a dome alone already shipped once and still read as
            // "no force field anywhere" in the 2026-08-02 playtest. Each covers a view
            // the others lose:
            //   Dome — sphere r4.5 at y3.4, wrapping platform, pole and banner. The
            //          silhouette from outside, at approach range.
            //   Ring — the line where that sphere meets the ground (r ~2.95). The only
            //          part visible to a player STANDING on the flag looking down,
            //          which is exactly the moment the playtest reported as confusing.
            //   Beam — a column up the stand axis, poking out above the dome. Legible
            //          from the far side of the map: which base is still locked.
            var shieldMat = AssetDatabase.LoadAssetAtPath<Material>(
                "Assets/Materials/M_FlagShield.mat");
            if (shieldMat == null)
                shieldMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/M_Glass.mat");
            var edgeMat = AssetDatabase.LoadAssetAtPath<Material>(
                "Assets/Materials/M_FlagShieldEdge.mat");
            if (edgeMat == null) edgeMat = shieldMat;

            // One group so FlagShieldVisual drives every part off a single power
            // signal — they must never disagree about whether the flag is locked.
            var shield = Group("Flag Shield", area.transform);
            shield.transform.localPosition = Vector3.zero;
            shield.transform.localRotation = Quaternion.identity;

            FlagPart(PrimitiveType.Sphere, "Flag Shield Dome", shield.transform,
                new Vector3(0f, DomeCentreY, 0f),
                new Vector3(DomeRadius * 2f, DomeRadius * 2f, DomeRadius * 2f),
                shieldMat, false,
                markStatic: false); // renderer toggles + MPB pulse — must not batch

            // Segmented ring rather than a flat cylinder: a cylinder's end caps would
            // lay a translucent disc over the whole flag yard, and at 0.65 alpha that
            // reads as fog on the floor instead of a boundary line.
            float ringRadius = Mathf.Sqrt(Mathf.Max(
                0.01f, DomeRadius * DomeRadius - DomeCentreY * DomeCentreY));
            const int ringSegments = 24;
            float segLength = 2f * Mathf.PI * ringRadius / ringSegments * 1.06f; // 6% overlap
            for (int i = 0; i < ringSegments; i++)
            {
                float angle = i * (360f / ringSegments);
                var seg = FlagPart(PrimitiveType.Cube, "Flag Shield Ring " + i,
                    shield.transform,
                    Quaternion.Euler(0f, angle, 0f) * new Vector3(ringRadius, 0.45f, 0f),
                    new Vector3(0.14f, 0.9f, segLength), edgeMat, false,
                    markStatic: false);
                seg.transform.localRotation = Quaternion.Euler(0f, angle, 0f);
            }

            FlagPart(PrimitiveType.Cylinder, "Flag Shield Beam", shield.transform,
                new Vector3(0f, 6f, 0f), new Vector3(0.6f, 6f, 0.6f), edgeMat, false,
                markStatic: false);

            var shieldVis = shield.AddComponent<FlagShieldVisual>();
            shieldVis.team = team;
        }

        /// <summary>Flag shield dome geometry, shared with the ground-ring solve.</summary>
        const float DomeRadius = 4.5f;
        const float DomeCentreY = 3.4f;

        static List<Transform> FindAnchorsByPrefix(GameObject building, string prefix)
        {
            var found = new List<Transform>();
            if (building == null) return found;
            foreach (var t in building.GetComponentsInChildren<Transform>(true))
                if (t.name.StartsWith(prefix, StringComparison.Ordinal))
                    found.Add(t);
            found.Sort((a, x) => string.CompareOrdinal(a.name, x.name));
            return found;
        }

        // =================================================================== managers

        static void CreateManagers()
        {
            var managers = new GameObject("Managers");
            _managers = managers;
            managers.AddComponent<GameBootstrap>();
            managers.AddComponent<FrameBudgetMonitor>();
            var respawn = managers.AddComponent<RespawnManager>();
            respawn.respawnDelay = 3f;
            var quality = managers.AddComponent<VisualQualityController>();
            managers.AddComponent<DynamicResolutionController>();
            quality.performance = Resources.Load<VisualQualityProfile>(
                "Data/Presentation/VisualQuality_Performance");
            quality.high = Resources.Load<VisualQualityProfile>(
                "Data/Presentation/VisualQuality_High");
            quality.showcase = Resources.Load<VisualQualityProfile>(
                "Data/Presentation/VisualQuality_Showcase");
            // Lead with the authored presentation. Players can still opt into the
            // performance tier, but a first launch should not hide the atmosphere,
            // dense terrain detail, long shadows, and premium renderer features.
            quality.initialTier = VisualQualityTier.Showcase;

            var ui = new GameObject("UI");
            var doc = ui.AddComponent<UIDocument>();
            var panel = Resources.Load<PanelSettings>(TarsiegePaths.PanelSettings);
            if (panel != null) doc.panelSettings = panel;
            else Debug.LogWarning("[SceneForge] PanelSettings missing at Resources/" +
                                  TarsiegePaths.PanelSettings + " (UIRouter self-loads at runtime).");
            ui.AddComponent<UIRouter>();

            // Every overlay UIDocument is a SCENE ROOT, never a child of "UI".
            //
            // A UIDocument whose parent GameObject also has a UIDocument becomes a NESTED
            // document: its root is re-parented into the parent document's root as an
            // "<name>-container". That is fatal here for two reasons.
            //
            // 1. UIRouter.BuildTree() calls root.Clear(), which deletes every container
            //    that attached before it — silently orphaning those screens. An orphaned
            //    root belongs to no panel, so its layout resolves to NaN and NOTHING
            //    draws, while the tree still reports every element as visible. Whether it
            //    bites depends purely on OnEnable ordering, which is why this survived
            //    unnoticed until a new document shifted that order.
            // 2. A nested document's sortingOrder sorts it within its parent rather than
            //    against the panel, so the 40/45/50/60/70/71/72 ladder these screens rely
            //    on to layer correctly would not actually apply.
            //
            // At the scene root each document attaches straight to the panel and its
            // sortingOrder means what it says. UIDocument is [DisallowMultipleComponent],
            // so each screen still needs its own GameObject regardless.
            var settingsUi = new GameObject("SettingsUI");
            var settingsDoc = settingsUi.AddComponent<UIDocument>();
            if (panel != null) settingsDoc.panelSettings = panel;
            settingsUi.AddComponent<SettingsScreen>();

            // Esc surface. Sorts below SettingsUI so Settings, opened from inside it,
            // draws on top.
            var pauseUi = new GameObject("PauseUI");
            var pauseDoc = pauseUi.AddComponent<UIDocument>();
            if (panel != null) pauseDoc.panelSettings = panel;
            pauseUi.AddComponent<PauseScreen>();

            var mapUi = new GameObject("CommandMapUI");
            var mapDoc = mapUi.AddComponent<UIDocument>();
            if (panel != null) mapDoc.panelSettings = panel;
            mapUi.AddComponent<CommandMapScreen>();

            var tuningUi = new GameObject("TuningUI");
            var tuningDoc = tuningUi.AddComponent<UIDocument>();
            if (panel != null) tuningDoc.panelSettings = panel;
            tuningUi.AddComponent<TuningScreen>();

            // Front-end surfaces — SCENE ROOTS, deliberately NOT children of "UI".
            //
            // A UIDocument whose parent GameObject also has a UIDocument becomes a NESTED
            // document: its root is re-parented into the parent document's root as an
            // "<name>-container" child. Two consequences make that fatal here.
            //
            // 1. UIRouter.BuildTree() calls root.Clear(), which deletes every container
            //    that attached before it. MenuScreen is the one screen that builds during
            //    Start (the others build in Open() on a user click, much later), so it
            //    lands on a root that is then discarded. The failure is silent and total:
            //    the tree exists, every element reports visible, and resolvedStyle is NaN
            //    because an orphaned root belongs to no panel — nothing draws at all.
            // 2. A nested document's sortingOrder is meaningless. It sorts within its
            //    parent, not against the panel, so 70/71/72 would buy nothing and the menu
            //    could not reliably cover the HUD.
            //
            // At the scene root each document attaches straight to the panel and its
            // sortingOrder does what it says. The pre-existing overlays stay nested because
            // they build lazily and have always worked that way.
            var menuUi = new GameObject("MenuUI");
            var menuDoc = menuUi.AddComponent<UIDocument>();
            if (panel != null) menuDoc.panelSettings = panel;
            menuUi.AddComponent<MenuScreen>();

            var multiplayerUi = new GameObject("MultiplayerUI");
            var multiplayerDoc = multiplayerUi.AddComponent<UIDocument>();
            if (panel != null) multiplayerDoc.panelSettings = panel;
            multiplayerUi.AddComponent<MultiplayerScreen>();

            var creditsUi = new GameObject("CreditsUI");
            var creditsDoc = creditsUi.AddComponent<UIDocument>();
            if (panel != null) creditsDoc.panelSettings = panel;
            creditsUi.AddComponent<CreditsScreen>();

            // Read-only control manual — same scene-root rule as the trio above
            // (draws at 55, arbitrates at 45; opened from Settings and Pause).
            var controlsUi = new GameObject("ControlsUI");
            var controlsDoc = controlsUi.AddComponent<UIDocument>();
            if (panel != null) controlsDoc.panelSettings = panel;
            controlsUi.AddComponent<ControlsScreen>();

            CreateNetworkSession();

            Forge.Ok("Managers + UI (+PauseUI, +SettingsUI, +CommandMapUI, +TuningUI, "
                     + "+MenuUI, +MultiplayerUI, +CreditsUI, +ControlsUI) + NetworkSession");
        }

        /// <summary>
        /// The session object MUST be a scene ROOT. NetworkManager.OnEnable() calls
        /// NetworkManagerCheckForParent() and then DontDestroyOnLoad — nested it throws in a
        /// player build and pops an error dialog in the editor. It is deliberately NOT a
        /// child of Managers for that reason alone.
        /// </summary>
        static void CreateNetworkSession()
        {
            var session = new GameObject("NetworkSession");

            var manager = session.AddComponent<Unity.Netcode.NetworkManager>();
            session.AddComponent<Unity.Netcode.Transports.UTP.UnityTransport>();
            var controller = session.AddComponent<Tarsiege.Networking.NetworkSessionController>();
            session.AddComponent<Tarsiege.Networking.NetworkSessionBridge>();
            session.AddComponent<Tarsiege.Networking.NetworkTraceRecorder>();

            // Phase 1 keeps NGO's scene management OFF. With it on, NGO synchronises scene
            // loading and re-loads TarsiegeSandbox on the connecting client — destroying
            // Managers and the whole UI and re-running GameBootstrap, while the
            // DontDestroyOnLoad session object survives. Phase 5 turns it on deliberately.
            manager.NetworkConfig.EnableSceneManagement = false;

            var playerPrefab = Resources.Load<GameObject>(TarsiegePaths.PlayerPrefabDir + "Player");
            if (playerPrefab != null) manager.NetworkConfig.PlayerPrefab = playerPrefab;
            else Debug.LogWarning("[SceneForge] Player prefab missing — NetworkConfig.PlayerPrefab "
                                  + "left null, so no client will spawn. Run ForgePrefabs first.");

            // A development player starts networking only through an explicit -role, so an
            // unrelated batchmode capture cannot accidentally listen on the default port.
            // UNITY_SERVER builds do not consult this flag: the controller always resolves an
            // omitted role to Server in that subtarget.
            var controllerSo = new SerializedObject(controller);
            Forge.SetProp(controllerSo, "autoStartServerInBatchMode", p => p.boolValue = false);
            controllerSo.ApplyModifiedPropertiesWithoutUndo();

            Forge.Ok("NetworkSession (NetworkManager + UnityTransport + SessionController + Bridge + Trace)");
        }

        /// <summary>
        /// The two cinematic scene-root cameras. Roots on purpose: the death cam must
        /// outlive the corpse (rig cameras are destroyed with the avatar mid-beat),
        /// and the menu vista exists before any avatar does. Both are pure priority
        /// arithmetic against the rig's fps (20) / chase (25) / vehicle (30) cams.
        /// </summary>
        static void CreateCinematicCameras()
        {
            var death = new GameObject("DeathCam");
            death.AddComponent<DeathCamController>();

            var vista = new GameObject("MenuCinematic");
            var cine = vista.AddComponent<MenuCinematicController>();
            cine.orbitCenter = new Vector3(SiteA.x, 0f, SiteA.y);

            Forge.Ok("DeathCam + MenuCinematic");
        }

        // ============================================================ feature systems

        /// <summary>Base clip + AudioForge _v1.._v3 siblings; missing files skipped.</summary>
        static AudioClip[] OptionalClipVariants(string clipName)
        {
            var list = new System.Collections.Generic.List<AudioClip>();
            var baseClip = OptionalClip(clipName);
            if (baseClip != null) list.Add(baseClip);
            for (int i = 1; i <= 3; i++)
            {
                var v = AssetDatabase.LoadAssetAtPath<AudioClip>(
                    GeneratedAudioDir + clipName + "_v" + i + ".wav");
                if (v != null) list.Add(v);
            }
            return list.ToArray();
        }

        static AudioClip OptionalClip(string clipName)
        {
            var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(GeneratedAudioDir + clipName + ".wav");
            if (clip == null)
                Debug.LogWarning("[SceneForge] Optional AudioClip missing (left null): " +
                                 GeneratedAudioDir + clipName + ".wav");
            return clip;
        }

        /// <summary>
        /// Isolates one feature-system add: a throw while wiring one system (missing
        /// asset, null terrain, …) must never skip the systems added after it — that
        /// failure mode silently shipped scenes without CompanionDroneManager/PhotoMode
        /// (playtest: "T and P don't work"). Failures are logged loudly instead.
        /// </summary>
        static void AddFeature(string label, Action add)
        {
            try { add(); }
            catch (Exception e)
            {
                Debug.LogError("[SceneForge] Feature system '" + label +
                               "' failed to build — scene continues without it: " + e);
            }
        }

        /// <summary>
        /// Wave-2 feature managers on the Managers object: time of day, world events
        /// (+ patrol route), base alarm, minimap, pings, ski flow, ghost, progression,
        /// drone, ski trail, photo mode and team markers. Every asset reference is
        /// wired here so runtime code never scene-scans for content. Each add is
        /// individually guarded (see AddFeature).
        /// </summary>
        static void CreateFeatureSystems()
        {
            var m = _managers;

            AddFeature("TimeOfDay", () =>
            {
                var tod = m.AddComponent<TimeOfDaySystem>();
                tod.sun = _sun;
            });

            // --- World events (scheduler + sibling event components).
            AddFeature("WorldEventScheduler", () =>
            {
                var scheduler = m.AddComponent<WorldEventScheduler>();
                scheduler.seed = 12345;
            });

            AddFeature("SupplyDropEvent", () =>
            {
                var supply = m.AddComponent<SupplyDropEvent>();
                supply.cratePrefab = Resources.Load<GameObject>(
                    TarsiegePaths.SandboxPrefabDir + "SupplyCrate");
                supply.flyoverVisualPrefab = Resources.Load<GameObject>(
                    TarsiegePaths.SandboxPrefabDir + "SupplyFlyover");
                if (supply.cratePrefab == null)
                    Debug.LogWarning("[SceneForge] SupplyCrate prefab missing — run ForgePrefabs first.");
            });

            AddFeature("MeteorShowerEvent", () => m.AddComponent<MeteorShowerEvent>());

            AddFeature("PatrolWaveEvent", () =>
            {
                var patrol = m.AddComponent<PatrolWaveEvent>();
                patrol.patrolRoute = BuildPatrolRoute();
            });

            AddFeature("BaseAlarmSystem", () =>
            {
                var alarm = m.AddComponent<BaseAlarmSystem>();
                alarm.klaxonClip = OptionalClip("alarm_klaxon");
            });

            // --- QoL / feedback systems.
            AddFeature("MinimapSystem", () =>
            {
                var minimap = m.AddComponent<MinimapSystem>();
                minimap.overviewCenter = _terrain.transform.position +
                                         _terrain.terrainData.size * 0.5f;
            });

            AddFeature("PingSystem", () => m.AddComponent<PingSystem>());

            // Laser spotting: SpotSystem owns the painted markers, SpotHud draws them
            // and the mortar firing solution.
            AddFeature("SpotSystem", () => m.AddComponent<SpotSystem>());
            AddFeature("SpotHud", () => m.AddComponent<SpotHud>());

            AddFeature("SkiFlowFeedback", () =>
            {
                var flow = m.AddComponent<SkiFlowFeedback>();
                flow.windLoop = OptionalClip("wind_loop");
            });

            // Local-player body audio: ski slide loop, landing thumps, the audio
            // hitmarker pair, damage-taken thud. Clips degrade to silent when absent.
            AddFeature("LocalPlayerSfx", () =>
            {
                var body = m.AddComponent<LocalPlayerSfx>();
                body.skiLoop = OptionalClip("ski_loop");
                body.landThumps = OptionalClipVariants("land_thump");
                // Owner call 2026-09-01: the audio hitmarker was cut wholesale —
                // even scoped to local hits, a tick per landed shot reads as "annoying
                // pings". The reticle flash is the hit confirm. Clips stay forged;
                // rewire here if the call is ever reversed.
                body.hitConfirm = null;
                body.hitConfirmKill = null;
                body.damageTaken = OptionalClipVariants("damage_taken");
            });

            AddFeature("GhostRecorder", () =>
            {
                var ghost = m.AddComponent<GhostRecorder>();
                ghost.ghostMaterial = AssetDatabase.LoadAssetAtPath<Material>(
                    "Assets/Materials/M_Ghost.mat");
                if (ghost.ghostMaterial == null)
                    Debug.LogWarning("[SceneForge] M_Ghost missing — run ForgeMaterials first.");
            });

            AddFeature("ProgressionHooks", () => m.AddComponent<ProgressionHooks>());

            // Runs the CTF raid. Added after BaseAlarmSystem so the director's
            // escalation hooks find an alarm to drive.
            AddFeature("MatchDirector", () => m.AddComponent<MatchDirector>());

            // --- Vertical-slice presentation systems.
            AddFeature("MusicDirector", () =>
            {
                var music = m.AddComponent<MusicDirector>();
                music.menuLoop = OptionalClip("music_menu");
                music.calmLoop = OptionalClip("music_calm");
                music.tensionLayer = OptionalClip("music_tension_layer");
                music.combatLayer = OptionalClip("music_combat_layer");
                music.stingVictory = OptionalClip("sting_victory");
                music.stingDefeat = OptionalClip("sting_defeat");
            });

            AddFeature("UiSfxSource", () =>
            {
                var uiSfx = m.AddComponent<UiSfxSource>();
                uiSfx.click = OptionalClip("ui_click");
                uiSfx.confirm = OptionalClip("ui_confirm");
            });

            AddFeature("FlagFxController", () =>
            {
                var flagFx = m.AddComponent<FlagFxController>();
                flagFx.hornTaken = OptionalClip("horn_flag_taken");
                flagFx.hornDropped = OptionalClip("horn_flag_dropped");
                flagFx.hornReturned = OptionalClip("horn_flag_returned");
                flagFx.hornCaptured = OptionalClip("horn_flag_captured");
                flagFx.carrierLoop = OptionalClip("flag_carrier_loop");
            });

            AddFeature("AccoladeTracker", () => m.AddComponent<AccoladeTracker>());
            AddFeature("DemoDirector", () => m.AddComponent<DemoDirector>());
            AddFeature("AutoQualityProbe", () => m.AddComponent<AutoQualityProbe>());

            AddFeature("CompanionDroneManager", () =>
            {
                var droneMgr = m.AddComponent<CompanionDroneManager>();
                droneMgr.dronePrefab = Resources.Load<GameObject>(
                    TarsiegePaths.SandboxPrefabDir + "Drone");
                droneMgr.humClip = OptionalClip("drone_hum");
                if (droneMgr.dronePrefab == null)
                    Debug.LogWarning("[SceneForge] Drone prefab missing — run ForgePrefabs first.");
            });

            AddFeature("SkiTrailController", () => m.AddComponent<SkiTrailController>());
            AddFeature("PhotoMode", () => m.AddComponent<PhotoMode>());
            AddFeature("TeamMarkers", () => m.AddComponent<TeamMarkers>());
            // Hostile silhouette rim: tags enemy bodies for TarsiegeHostileHighlightFeature
            // (SetupUrp puts the pass on every tier renderer).
            AddFeature("HostileHighlighter", () => m.AddComponent<HostileHighlighter>());

            // Night: the goggles (N) and the settings-driven glide to midnight. Both drive
            // presentation-only state (a renderer feature and SkyDirector.TimeOfDay01).
            AddFeature("NightVisionController", () => m.AddComponent<NightVisionController>());
            AddFeature("NightModeController", () => m.AddComponent<NightModeController>());

            // Manifest closure step 3: the shipping-scene simulation session. It builds
            // its own SimulationHost at Awake (sibling Awake order is undefined, and a
            // bootstrap that starts unbound disables itself), so all the scene carries is
            // this installer. Offline only — a launched role composes through
            // NetworkSessionController.
            AddFeature("SandboxSimulationSessionInstaller",
                () => m.AddComponent<Networking.SandboxSimulationSessionInstaller>());

            Forge.Ok("Feature systems (events, alarm, minimap, pings, flow, ghost, " +
                     "progression, match, drone, trail, photo, team markers, night, " +
                     "simulation session)");
        }

        /// <summary>Beta base ↔ mid-valley patrol loop consumed by PatrolWaveEvent.</summary>
        static Transform[] BuildPatrolRoute()
        {
            var group = Group("PatrolRoutes", _managers.transform);
            Vector2 beta = SiteB, alpha = SiteA;
            Vector2 mid = Vector2.Lerp(beta, alpha, 0.45f);
            Vector2 dir = (mid - beta).normalized;
            Vector2 side = new Vector2(dir.y, -dir.x) * 150f;
            Vector2 half = Vector2.Lerp(beta, mid, 0.5f);
            Vector2[] loop =
            {
                beta + dir * 120f, // clear of the Beta wall ring
                half + side,
                mid,
                half - side,
            };
            var route = new Transform[loop.Length];
            for (int i = 0; i < loop.Length; i++)
            {
                var p = new GameObject("PatrolPoint_" + (i + 1));
                p.transform.SetParent(group.transform, true);
                p.transform.position = OnGround(loop[i].x, loop[i].y);
                route[i] = p.transform;
            }
            return route;
        }

        // ==================================================================== sky rig

        /// <summary>
        /// SkyDirector rig (Wave-2 parallel class from Runtime/World): moon +
        /// lightning lights, storm Volume, WindZone and wind/thunder audio sources.
        /// The director's serialized fields are wired DEFENSIVELY by candidate name
        /// through SerializedObject (its exact field names are being authored in
        /// parallel); anything unmatched is left null — SkyDirector null-checks all
        /// of its references. Celestial meshes (planet/ring/moons/aurora) are NOT
        /// built here; the director owns its SkyAnchor hierarchy.
        /// </summary>
        static void CreateSkyRig()
        {
            var go = new GameObject("SkyDirector");
            var director = go.AddComponent<SkyDirector>();

            // Time of day is DEPRECATED (2026-08-03). The sky is now a fixed photographic HDRI
            // whose sun is baked into the pixels, so a running clock would slide the lit terrain
            // out from under a sky that cannot follow. dayLengthMinutes 0 freezes the clock at
            // bootTimeOfDay01 (elevation 46.2, yaw 30) — the exact angle every lighting constant
            // in SkyDirector was calibrated against and the angle the APV bounce is baked at.
            //
            // Frozen, not deleted, and deliberately so: at that elevation day01 saturates to 1, so
            // exposure, ambient, reflection, fog colour, APV intensity and contact-shadow strength
            // all sit at precisely their existing tuned midday values, and the night dressing
            // (stars, moons, aurora, shooting stars) fades itself out through the same curve
            // instead of needing to be torn out of the forge. Restoring the cycle is one field.
            director.dayLengthMinutes = 0f;

            // Moon: faint directional, managed (enabled/oriented) by SkyDirector.
            var moonGo = new GameObject("Moon");
            moonGo.transform.SetParent(go.transform, false);
            moonGo.transform.rotation = Quaternion.Euler(50f, 210f, 0f);
            var moon = moonGo.AddComponent<Light>();
            moon.type = LightType.Directional;
            moon.intensity = UrpLightUnits.NightDirectional(0.5f); // was 0.5 lux in HDRP
            moon.useColorTemperature = true;
            moon.colorTemperature = 7800f;
            moon.shadows = LightShadows.None;
            moonGo.AddComponent<UniversalAdditionalLightData>();
            moon.enabled = false; // SkyDirector enables at night

            // Sky fill: cool directional from roughly opposite the sun and higher, at
            // ~3% of key. Stands in for the bounce/sky-dome term that a single key over
            // a uniform ambient probe cannot produce, so shadowed faces read as shaped
            // and cool rather than uniformly dark. Dimmed with the sun by SkyDirector.
            // Shadows stay off — this is a wrap light, not a second key.
            var fillGo = new GameObject("Sky Fill");
            fillGo.transform.SetParent(go.transform, false);
            fillGo.transform.rotation = Quaternion.Euler(50f, 226.42f, 0f);
            var fill = fillGo.AddComponent<Light>();
            fill.type = LightType.Directional;
            // 2026-09-02 lighting pass: 2925 lux (~3% of key, the HDRP ratio) produced a URP
            // intensity of 0.02 — nothing. Shadow sides crushed to black. ~9% of key reads as
            // sky bounce under ACES without flattening the sun's modelling.
            fill.intensity = UrpLightUnits.Directional(8500f);
            fill.useColorTemperature = true;
            fill.colorTemperature = 6500f;
            fill.shadows = LightShadows.None;
            fillGo.AddComponent<UniversalAdditionalLightData>();

            // Lightning: pulsed by the storm state machine.
            var lightningGo = new GameObject("Lightning");
            lightningGo.transform.SetParent(go.transform, false);
            lightningGo.transform.rotation = Quaternion.Euler(45f, 120f, 0f);
            var lightning = lightningGo.AddComponent<Light>();
            lightning.type = LightType.Directional;
            lightning.intensity = 0f;
            lightning.shadows = LightShadows.None;
            lightningGo.AddComponent<UniversalAdditionalLightData>();
            lightning.enabled = false;

            // Storm volume: weight 0→1 blends the whole storm look.
            var stormGo = new GameObject("Storm Volume");
            stormGo.transform.SetParent(go.transform, false);
            var stormVol = stormGo.AddComponent<Volume>();
            stormVol.isGlobal = true;
            stormVol.priority = 10f;
            stormVol.weight = 0f;
            var stormProfile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(StormProfilePath);
            if (stormProfile != null) stormVol.sharedProfile = stormProfile;
            else Debug.LogWarning("[SceneForge] Storm profile missing at " + StormProfilePath +
                                  " (SkyDirector weather will no-op).");

            // Wind.
            var windGo = new GameObject("WindZone");
            windGo.transform.SetParent(go.transform, false);
            var windZone = windGo.AddComponent<WindZone>();
            windZone.mode = WindZoneMode.Directional;
            windZone.windMain = 0.5f;
            windZone.windTurbulence = 0.3f;

            var windAudioGo = new GameObject("WindAudio");
            windAudioGo.transform.SetParent(go.transform, false);
            var windAudio = windAudioGo.AddComponent<AudioSource>();
            windAudio.clip = OptionalClip("wind_loop");
            windAudio.loop = true;
            windAudio.playOnAwake = false;
            windAudio.spatialBlend = 0f;
            windAudio.volume = 0f;

            var thunderGo = new GameObject("ThunderAudio");
            thunderGo.transform.SetParent(go.transform, false);
            var thunderAudio = thunderGo.AddComponent<AudioSource>();
            thunderAudio.clip = OptionalClip("thunder_distant");
            thunderAudio.loop = false;
            thunderAudio.playOnAwake = false;
            thunderAudio.spatialBlend = 0f;

            var rumbleGo = new GameObject("RumbleAudio");
            rumbleGo.transform.SetParent(go.transform, false);
            var rumbleAudio = rumbleGo.AddComponent<AudioSource>();
            rumbleAudio.clip = OptionalClip("meteor_rumble");
            rumbleAudio.loop = false;
            rumbleAudio.playOnAwake = false;
            rumbleAudio.spatialBlend = 0f;

            // Celestial rig: SkyForge bakes the full planet/ring/moon/aurora
            // hierarchy into a prefab; the director only animates it.
            var skyRigPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/Prefabs/Sky/SkyRig.prefab");
            if (skyRigPrefab != null)
            {
                var rig = (GameObject)PrefabUtility.InstantiatePrefab(skyRigPrefab);
                rig.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                director.skyAnchor = rig.transform;
                director.planetRenderer = FindRenderer(rig, "Planet");
                director.ringRenderer = FindRenderer(rig, "PlanetRing");
                director.moonRenderers = new[]
                    { FindRenderer(rig, "Moon_A"), FindRenderer(rig, "Moon_B") };
                // All FIVE that SkyForge.BuildSkyRigPrefab places. This wired only 0-2, so
                // Ribbon_3 and Ribbon_4 were never assigned here. It was invisible because
                // SkyDirector.ApplyAurora re-resolves by name whenever auroraRenderers.Length < 5
                // — the symptom was masked, not absent, and the forge stayed wrong. Wiring all
                // five means the runtime fallback stops being load-bearing.
                director.auroraRenderers = new[]
                {
                    FindRenderer(rig, "Ribbon_0"), FindRenderer(rig, "Ribbon_1"),
                    FindRenderer(rig, "Ribbon_2"), FindRenderer(rig, "Ribbon_3"),
                    FindRenderer(rig, "Ribbon_4"),
                };
                Transform moonA = FindDeepChild(rig.transform, "Moon_A");
                director.moonDisc = moonA;
            }
            else
            {
                Debug.LogWarning("[SceneForge] SkyRig.prefab missing (run ForgeSky) — " +
                                 "celestials absent, SkyDirector degrades to lights-only.");
            }

            director.rumbleSource = rumbleAudio;
            director.thunderClip = OptionalClip("thunder_distant");
            director.meteorRumbleClip = OptionalClip("meteor_rumble");
            director.terrain = Terrain.activeTerrain;
            // The skybox SkyDirector clones each session. Its ApplySkyAmbient self-heal reads
            // this field when RenderSettings.skybox has been lost to a domain reload — and the
            // only other rescue is an AssetDatabase load behind #if UNITY_EDITOR, i.e. nothing
            // at all in a player build. Left unwired (as it was), a build that ever loses the
            // skybox reference never gets it back. Serialize it here so the fallback exists
            // wherever the scene does.
            director.skyboxSource = SkyboxMaterial();
            director.flybyMesh = AssetDatabase.LoadAssetAtPath<Mesh>(
                "Assets/Meshes/havoc_hull.asset");
            director.flybyMaterial = AssetDatabase.LoadAssetAtPath<Material>(
                "Assets/Materials/M_Dark.mat");
            director.contrailMaterial = AssetDatabase.LoadAssetAtPath<Material>(
                "Assets/Materials/Sky/M_Contrail.mat");
            director.streakMaterial = AssetDatabase.LoadAssetAtPath<Material>(
                "Assets/Materials/Sky/M_SkyStreak.mat");

            // Defensive by-name wiring (see summary). Unmatched fields stay null.
            WireByName(director, _sun, "Light", "sun", "sunLight", "sunDirectional");

            // Cloud-shadow cookie. SkyForge.BakeCloudCoverageMaps has been baking these three
            // PNGs all along for HDRP volumetric clouds — a consumer that does not exist in URP —
            // so they were orphans. cloud_cumulus is 512^2, seamless by construction, and already
            // imported linear/Repeat/uncompressed by the texture postprocessor, i.e. exactly a
            // light cookie. Projecting it through the sun gives drifting shadow bands across the
            // hillsides for one texture and no per-frame cost, and retires the orphan.
            Texture2D cloudCookie = BuildCloudShadowCookie();
            if (cloudCookie != null) director.cloudShadowCookie = cloudCookie;
            else Debug.LogWarning("[SceneForge] cloud_cumulus.png missing (run ForgeSky) — " +
                                  "cloud shadows disabled; hillsides render uniformly lit.");
            WireByName(director, moon, "Light", "moon", "moonLight", "moonDirectional");
            WireByName(director, fill, "Light", "fill", "fillLight", "skyFillLight");
            WireByName(director, lightning, "Light", "lightning", "lightningLight");
            WireByName(director, stormVol, "Volume", "stormVolume", "stormVol", "weatherVolume");
            WireByName(director, windZone, "WindZone", "windZone", "wind");
            WireByName(director, windAudio, "AudioSource", "windAudio", "windSource", "windLoopSource");
            WireByName(director, thunderAudio, "AudioSource", "thunderAudio", "thunderSource");

            Forge.Ok("SkyDirector rig (moon, lightning, storm volume, wind, audio)");
        }

        /// <summary>
        /// Set the first matching serialized ObjectReference field on a component
        /// whose serialized type name contains typeHint. Logs and skips when no
        /// candidate exists — never throws (parallel-authored field-name drift).
        /// </summary>
        static void WireByName(Component comp, UnityEngine.Object value, string typeHint,
            params string[] candidates)
        {
            if (comp == null || value == null) return;
            try
            {
                var so = new SerializedObject(comp);
                foreach (string field in candidates)
                {
                    SerializedProperty p = so.FindProperty(field);
                    if (p == null || p.propertyType != SerializedPropertyType.ObjectReference)
                        continue;
                    if (!string.IsNullOrEmpty(typeHint) && !p.type.Contains(typeHint))
                        continue;
                    p.objectReferenceValue = value;
                    so.ApplyModifiedPropertiesWithoutUndo();
                    Debug.Log("[Forge] SkyDirector." + field + " ← " + value.name);
                    return;
                }
                Debug.LogWarning("[SceneForge] SkyDirector wiring skipped for '" + value.name +
                                 "' (no field named " + string.Join("/", candidates) + ").");
            }
            catch (Exception e)
            {
                Debug.LogWarning("[SceneForge] SkyDirector wiring failed for '" + value.name +
                                 "': " + e.Message);
            }
        }

        // ============================================================ camera/sun/volume

        static void CreateMainCamera()
        {
            var go = new GameObject("Main Camera") { tag = "MainCamera" };
            var cam = go.AddComponent<Camera>();
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 6000f;
            cam.allowDynamicResolution = false;
            var hdCam = go.AddComponent<UniversalAdditionalCameraData>();
            // TAA's temporal accumulation visibly smears the fast ski/jet camera.
            // SMAA preserves motion clarity while the pipeline's MSAA handles geometry edges.
            try
            {
                hdCam.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
                hdCam.antialiasingQuality = AntialiasingQuality.High;
                hdCam.renderPostProcessing = true;
                hdCam.dithering = true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[SceneForge] Gameplay camera AA setup failed (non-fatal): " +
                                 e.Message);
            }
            // Gameplay targets are render-interpolated and the 3P pivot is published in
            // LateUpdate. SmartUpdate can misclassify that pivot as physics-driven and
            // reduce the chase camera to the 50 Hz FixedUpdate cadence.
            var brain = go.AddComponent<CinemachineBrain>();
            brain.UpdateMethod = CinemachineBrain.UpdateMethods.LateUpdate;
            brain.BlendUpdateMethod = CinemachineBrain.BrainUpdateMethods.LateUpdate;
            go.AddComponent<AudioListener>();
            go.transform.position = OnGround(SiteA.x, SiteA.y - 60f, 6f);
            go.transform.rotation = Quaternion.Euler(5f, 0f, 0f);
            Forge.Ok("Main Camera (HDRP + CinemachineBrain)");
        }

        static void CreateSunAndVolume()
        {
            var sunGo = new GameObject("Sun");
            // Sun sits at sky azimuth ~210 (SSW), elevation 46: light travels toward
            // yaw 30, cross-lighting the Alpha base front + valley vista direction.
            // Elevation must stay >= ~45 or the SW rim's cast shadow lays a dark band
            // across the base plateaus (rim rises ~180-270 m within 400-900 m of Alpha).
            // Measured: 35 deg buries AlphaBase entirely, 40 deg puts the band edge in
            // the near foreground, and neither bought meaningful terrain form.
            sunGo.transform.rotation = Quaternion.Euler(46f, 30f, 0f);
            var light = sunGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.shadows = LightShadows.Soft;
            light.useColorTemperature = true;
            // Warm summery daylight (paired with neutral WB in the volume profile;
            // the glacial look used 5500 K + a -6 cool white-balance shift).
            light.colorTemperature = 5500f;
            light.color = Color.white;
            var hd = sunGo.AddComponent<UniversalAdditionalLightData>();
            SetSunIntensityLux(light, hd, 100000f);
            // Shadow map 512→2048 (the HDRP asset already allows it), contact shadows
            // for sub-cascade grounding, and a 1° disc so PCSS penumbras widen with
            // occluder distance (real sun is 0.53°; 1° reads better at game scale).
            try
            {
                // URP has no per-light shadow resolution override, no contact shadows and
                // no angular diameter (so no PCSS penumbra widening). Shadow resolution is
                // set per tier on the URP asset by UrpSetup instead.
                hd.usePipelineSettings = true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[SceneForge] Sun shadow/contact-shadow setup failed " +
                                 "(non-fatal): " + e.Message);
            }
            _sun = light;

            var volGo = new GameObject("Global Volume");
            var vol = volGo.AddComponent<Volume>();
            vol.isGlobal = true;
            vol.priority = 0f;
            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(VolumeProfilePath);
            if (profile == null)
                throw new InvalidOperationException("[SceneForge] Volume profile missing at " +
                                                    VolumeProfilePath + " — run SetupUrp first.");
            vol.sharedProfile = profile;
            Forge.Ok("Sun + Global Volume");
        }

        /// <summary>
        /// URP has no physical light units, so the authored lux value is renormalised against
        /// full daylight by UrpLightUnits rather than assigned directly.
        /// </summary>
        static void SetSunIntensityLux(Light light, UniversalAdditionalLightData hd, float lux)
        {
            light.intensity = UrpLightUnits.Directional(lux);
        }

        // ==================================================================== terrain

        static void CreateTerrain()
        {
            var td = AssetDatabase.LoadAssetAtPath<TerrainData>(TerrainDataPath);
            if (td == null)
                throw new InvalidOperationException("[SceneForge] TerrainData missing at " +
                                                    TerrainDataPath + " — run ForgeTerrain first.");
            var go = new GameObject("Terrain") { layer = GameLayers.Terrain };
            go.transform.position = Vector3.zero;
            _terrain = go.AddComponent<Terrain>();
            _terrain.terrainData = td;
            // Pixel error 3: kills visible LOD vertex swimming on the sculpted
            // ridgelines at ski speed (8 saved little on an M4).
            _terrain.heightmapPixelError = 3f;
            _terrain.basemapDistance = 4000f; // far hills keep splat texture
            _terrain.drawInstanced = true;
            _terrain.allowAutoConnect = true;
            // Instanced mesh-grass detail layers (painted by TerrainForge).
            // These are the AUTHORED scene values, and they govern editor captures and
            // the smoke gate. At runtime VisualQualityProfile.Apply overwrites both per
            // tier (Performance 0, High 120 m / 0.35, Showcase 450 m / 1.0), so this
            // number is what bookmark screenshots judge, not what ships to a player.
            // 300 m keeps the culling edge behind the fog rolloff at the 0.85-1.7 m tuft
            // size. Fog distance itself belongs to ArtDirectionProfile.
            _terrain.detailObjectDistance = 300f;
            _terrain.detailObjectDensity = 1f;

            try
            {
                // M_Terrain (height-blend enabled, MaterialForge) over the pipeline
                // default, which blends splats linearly (mushy transitions).
                // Prefer the triplanar fork (kills texture stretch on steep faces).
                // Existence is NOT enough: a forked shader that fails to compile still
                // produces a perfectly valid material asset, and assigning it renders
                // all 4 km of terrain magenta. Check the shader actually built.
                var terrainMat = AssetDatabase.LoadAssetAtPath<Material>(
                    "Assets/Materials/M_TerrainTriplanar.mat");
                if (terrainMat != null &&
                    (terrainMat.shader == null ||
                     ShaderUtil.ShaderHasError(terrainMat.shader)))
                {
                    Debug.LogWarning("[SceneForge] Tarsiege/TerrainTriplanar has compile " +
                                     "errors; falling back to M_Terrain.");
                    terrainMat = null;
                }
                if (terrainMat == null)
                    terrainMat = AssetDatabase.LoadAssetAtPath<Material>(
                        "Assets/Materials/M_Terrain.mat");
                RenderPipelineAsset rp = GraphicsSettings.currentRenderPipeline;
                if (terrainMat != null)
                    _terrain.materialTemplate = terrainMat;
                else if (rp != null && rp.defaultTerrainMaterial != null)
                    _terrain.materialTemplate = rp.defaultTerrainMaterial;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[SceneForge] Terrain material assignment skipped: " + e.Message);
            }

            var col = go.AddComponent<TerrainCollider>();
            col.terrainData = td;
            go.isStatic = true;
            Forge.Ok("Terrain (" + td.size.x + " m, layer Terrain)");
        }

        static void ScatterRocks()
        {
            string absolute = Forge.ToAbsolute(ScatterPath);
            if (!File.Exists(absolute))
            {
                Debug.LogWarning("[SceneForge] rock_scatter.json missing; skipping rocks.");
                return;
            }
            var data = JsonUtility.FromJson<TerrainForge.RockScatterData>(File.ReadAllText(absolute));
            if (data == null || data.entries == null || data.entries.Count == 0)
            {
                Debug.LogWarning("[SceneForge] rock_scatter.json empty; skipping rocks.");
                return;
            }
            if (data.schemaVersion >= 2 &&
                !TerrainForge.ValidateCoverageData(data, out string coverageError))
                throw new InvalidOperationException("[SceneForge] Invalid cliff coverage: " +
                                                    coverageError);

            var rockMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/M_Rock.mat");
            if (rockMat != null && !rockMat.enableInstancing)
            {
                rockMat.enableInstancing = true; // thousands of scatter draws
                EditorUtility.SetDirty(rockMat);
            }
            Mesh[] rockMeshes =
            {
                AssetDatabase.LoadAssetAtPath<Mesh>("Assets/Meshes/rock_a.asset"),
                AssetDatabase.LoadAssetAtPath<Mesh>("Assets/Meshes/rock_b.asset"),
                AssetDatabase.LoadAssetAtPath<Mesh>("Assets/Meshes/rock_c.asset"),
            };
            GameObject[] scanPrefabs = new GameObject[CliffForge.Slugs.Length];
            for (int i = 0; i < scanPrefabs.Length; i++)
                scanPrefabs[i] = AssetDatabase.LoadAssetAtPath<GameObject>(
                    CliffForge.PrefabPath(CliffForge.Slugs[i]));
            if (rockMeshes[0] == null)
            {
                Debug.LogWarning("[SceneForge] rock meshes missing; skipping rocks.");
                return;
            }

            var parent = Group("Rocks");
            var cliffParent = Group("Cliffs");
            var regionParents = new Dictionary<int, Transform>();
            var weatheringCache = new Dictionary<int, Material>();
            int placed = 0, cliffsPlaced = 0, talusPlaced = 0;
            // Site C exclusion at CONSUMPTION: rock_scatter.json predates the
            // complex (TerrainForge has no Site C guard yet), so seven rocks
            // land inside the 200x224 m footprint and grow through the floors.
            // Filtering here avoids a ForgeTerrain re-run; the proper scatter
            // guard moves into TerrainForge when C5 touches terrain anyway.
            Vector2 complexSite = BaseComplexForge.SiteC;
            const float ComplexExclusionRadius = 175f;

            for (int i = 0; i < data.entries.Count; i++)
            {
                var e = data.entries[i];

                if (Vector2.Distance(new Vector2(e.x, e.z), complexSite)
                    < ComplexExclusionRadius)
                    continue;

                if (e.kind == CliffRibbonForge.KindRibbon)
                {
                    int variant = Mathf.Clamp(e.variant, 0, scanPrefabs.Length - 1);
                    GameObject prefab = scanPrefabs[variant];
                    if (prefab == null)
                    {
                        Debug.LogWarning("[SceneForge] Missing cliff prefab variant " +
                                         variant + "; run ForgeCliffs.");
                        continue;
                    }

                    var scan = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
                    bool isTalus = e.role == CliffRibbonForge.RoleTalus;
                    scan.name = (isTalus ? "Talus_" : "Cliff_") + i;
                    Transform scanParent = cliffParent.transform;
                    if (e.chainId >= 0)
                    {
                        if (!regionParents.TryGetValue(e.chainId, out scanParent))
                        {
                            scanParent = Group("Ribbon_" + e.chainId.ToString("D3"),
                                               cliffParent.transform).transform;
                            regionParents.Add(e.chainId, scanParent);
                        }
                    }
                    scan.transform.SetParent(scanParent, true);

                    // The whole correction over the v2 coverage solver. Prefab +Z is
                    // the scanned face and +Y is up, so the piece stands upright with
                    // its face out of the hill. The old code drove +Z along the
                    // terrain normal instead, which tipped every formation onto its
                    // back on exactly the steep ground cliffs live on.
                    // Yaw to face out of the hill, then optionally pitch the scan onto
                    // its side so an up-facing scanned surface becomes a cliff face,
                    // then the small tilt. Order matters: the pitch is about the
                    // piece's own X, so it has to sit inside the yaw.
                    scan.transform.rotation =
                        Quaternion.Euler(0f, e.rotY, 0f) *
                        (e.pitched != 0 ? Quaternion.Euler(90f, 0f, 0f) : Quaternion.identity) *
                        Quaternion.Euler(e.tiltX, 0f, e.tiltZ);
                    // Wall and terrace pieces take their elevation from the solver's
                    // contour: the terrain directly under them is not where they
                    // belong, because they are deliberately pushed back into the
                    // hillside. Scree is the opposite — it lies on whatever ground it
                    // landed on, so seat it from the live terrain or it disappears
                    // under the valley floor.
                    scan.transform.position = isTalus
                        ? OnGround(e.x, e.z, -e.sink)
                        : new Vector3(e.x, e.y, e.z);
                    // A negative X mirrors the silhouette. Unity flips cull winding
                    // for negative-determinant transforms, so this costs nothing and
                    // doubles the apparent variety of a small scan set.
                    scan.transform.localScale = new Vector3(e.scaleX, e.scaleY, e.scaleZ);

                    SetLayerRecursively(scan, GameLayers.Terrain);
                    // Weathering variant. Variant 0 is what the prefab already carries,
                    // so only the others need a swap.
                    Material weathered = null;
                    if (e.palette > 0)
                    {
                        int key = variant * 64 + e.palette;
                        if (!weatheringCache.TryGetValue(key, out weathered))
                        {
                            weathered = AssetDatabase.LoadAssetAtPath<Material>(
                                "Assets/Materials/" +
                                CliffForge.MaterialName(CliffForge.Slugs[variant], e.palette) +
                                ".mat");
                            weatheringCache[key] = weathered;
                        }
                    }
                    foreach (Renderer renderer in
                             scan.GetComponentsInChildren<Renderer>(true))
                    {
                        if (weathered != null)
                        {
                            var mats = renderer.sharedMaterials;
                            for (int m = 0; m < mats.Length; m++) mats[m] = weathered;
                            renderer.sharedMaterials = mats;
                        }
                        // Overlapping pieces re-rendered into the sun shadow map cost
                        // roughly as much again as the ribbon itself. The walls carry
                        // the silhouette shadow; terraces, brows and scree read fine
                        // receiving light only.
                        renderer.shadowCastingMode =
                            e.role == CliffRibbonForge.RoleWall
                                ? ShadowCastingMode.On
                                : ShadowCastingMode.Off;
                        renderer.receiveShadows = true;
                        renderer.motionVectorGenerationMode =
                            MotionVectorGenerationMode.ForceNoMotion;
                    }
                    // Ribbon pieces are visual-only: the carve pass below pulls the
                    // TerrainCollider up under the visible rock instead.
                    foreach (MeshCollider collider in scan.GetComponentsInChildren<MeshCollider>(true))
                        UnityEngine.Object.DestroyImmediate(collider);
                    GameObjectUtility.SetStaticEditorFlags(scan,
                        StaticEditorFlags.OccludeeStatic |
                        StaticEditorFlags.ReflectionProbeStatic);
                    if (isTalus) talusPlaced++;
                    else cliffsPlaced++;
                    continue;
                }
                if (e.kind == 1 || e.kind == 2)
                {
                    // Superseded carpet coverage. ValidateCoverageData rejects schema
                    // < 3 before we get here, so this only trips if that gate is
                    // relaxed; skip rather than place a formation on its back.
                    continue;
                }

                Mesh mesh = rockMeshes[i % 3];
                if (mesh == null) continue;
                var go = new GameObject("Rock_" + i) { layer = GameLayers.Terrain };
                go.transform.SetParent(parent.transform, true);
                float sink = e.sink > 0f ? e.sink : 0.15f; // old JSON compat
                go.transform.position = OnGround(e.x, e.z, -sink * e.scale);
                go.transform.rotation = Quaternion.Euler(e.tiltX, e.rotY, e.tiltZ);
                go.transform.localScale = Vector3.one * e.scale;
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var rend = go.AddComponent<MeshRenderer>();
                rend.sharedMaterial = rockMat;
                if (e.scale > 2f)
                    go.AddComponent<MeshCollider>().sharedMesh = mesh;
                var lod = go.AddComponent<LODGroup>();
                lod.SetLODs(new[] { new LOD(0.03f, new Renderer[] { rend }) });
                lod.RecalculateBounds();
                // Dithered cross-fade at the cull edge (needs supportDitheringCrossFade
                // on the HDRP asset) — rocks dissolve instead of popping out.
                lod.fadeMode = LODFadeMode.CrossFade;
                lod.animateCrossFading = true;
                // Ground the big rocks: grime apron hides the mesh/terrain seam
                // (same trick as the building dirt aprons).
                if (e.scale > 4.5f)
                    Decal("grime_radial",
                        OnGround(e.x, e.z, 0.35f), new Vector3(90f, e.rotY, 0f),
                        new Vector3(e.scale * 3.2f, e.scale * 3.2f, 1.5f),
                        go.transform, "Rock_" + i + "_Apron", 0.65f);
                go.isStatic = true;
                placed++;
            }
            // Pull the terrain up under the ribbon before reporting, so the log line
            // describes the finished cliff rather than a wall floating on a hillside.
            CliffRibbonForge.ConformTerrain(_terrain, data, cliffParent.transform);

            Forge.Ok("Environment geology (" + placed + " rocks, " + cliffsPlaced +
                     " cliff pieces, " + talusPlaced + " talus boulders across " +
                     regionParents.Count + " ribbons)");
        }

        static void SetLayerRecursively(GameObject root, int layer)
        {
            root.layer = layer;
            foreach (Transform child in root.transform)
                SetLayerRecursively(child.gameObject, layer);
        }


        // =============================================================== base helpers

        /// <summary>Base-local frame: fwd points from this base toward the other one.</summary>
        struct BaseFrame
        {
            public Vector2 center;
            public float yaw;
            public Vector3 fwd;
            public Vector3 right;

            public Vector3 At(float rightOffset, float fwdOffset, float yOffset = 0f)
            {
                Vector3 p = new Vector3(center.x, 0f, center.y)
                            + right * rightOffset + fwd * fwdOffset;
                return OnGround(p.x, p.z, yOffset);
            }

            public float YawOf(float localYaw) => yaw + localYaw;
        }

        static BaseFrame Frame(Vector2 center, Vector2 toward)
        {
            Vector2 d = (toward - center).normalized;
            float yaw = Mathf.Atan2(d.x, d.y) * Mathf.Rad2Deg;
            Quaternion q = Quaternion.Euler(0f, yaw, 0f);
            return new BaseFrame
            {
                center = center,
                yaw = yaw,
                fwd = q * Vector3.forward,
                right = q * Vector3.right,
            };
        }

        /// <summary>
        /// Authors a team's spawn markers under a "SpawnPoints" group.
        ///
        /// Ordinals are assigned here rather than left at zero because SpawnAllocator
        /// orders candidates by ordinal to get the canonical, cross-process-stable
        /// ordering §C6 requires. The <c>team * 100 + index</c> scheme keeps them unique
        /// across teams too, so a marker's identity survives being reparented.
        /// </summary>
        static void BuildSpawnPoints(BaseFrame f, Transform parent, Team team, Vector2[] offsets)
        {
            var group = Group("SpawnPoints", parent);
            for (int i = 0; i < offsets.Length; i++)
            {
                var sp = new GameObject("SpawnPoint_" + team + "_" + i);
                sp.transform.SetParent(group.transform, true);
                sp.transform.SetPositionAndRotation(f.At(offsets[i].x, offsets[i].y, 0.5f),
                    Quaternion.Euler(0f, f.YawOf(0f), 0f));
                var marker = sp.AddComponent<SpawnPoint>();
                marker.team = team;
                marker.ordinal = (int)team * 100 + i;
            }
        }

        /// <summary>
        /// The base's single generator, on the hall's left generator pad.
        ///
        /// One per base, not two: with a pair, killing either one changed nothing a player
        /// could feel, so a generator raid had no moment. It sits ON a pad rather than
        /// centred between the two — centring reads better but puts a 3.6 m collider on the
        /// hall's centre line, which is the traversal route through the room. The smoke gate
        /// caught exactly that (waypoint 6 blocked, segment 5→6 impassable). The opposite pad
        /// is deliberately left bare; it is a floor decal, not a missing object.
        /// </summary>
        static GameObject PlaceGenerator(BaseFrame f, GameObject hall, Transform parent,
            Team team, string display, Vector3 fallback)
        {
            // The EAST pad (GenR), not the west one. Both are legal floor pads, but the
            // main traversal route leaves the hall through its WEST door — waypoint 7 is
            // at local (-10, 0.6, 29) and Anchor_GenL sits at (-8, ., 18), right on that
            // diagonal. Standing the generator there put a 3.6 m collider across the exit
            // and the smoke gate failed segment 6→7. GenR is off the route entirely.
            Transform pad = hall != null ? FindAnchor(hall, "Anchor_GenR") : null;
            if (pad == null && hall != null) pad = FindAnchor(hall, "Anchor_GenL");

            Vector3 pos = pad != null ? pad.position : fallback;
            float yaw = pad != null ? pad.eulerAngles.y : f.YawOf(180f);

            var gen = Place("Prefabs/BaseObjects/Generator", pos, yaw, parent);
            SetTeam(gen, team);
            SetDisplayName(gen, display);
            if (team == Team.Beta) ApplyTeamMaterials(gen, team);
            return gen;
        }

        static GameObject PlaceTurret(BaseFrame f, float rx, float fz, float localYaw,
            Transform parent, string barrelName, Team team, string display)
        {
            var go = Place("Prefabs/BaseObjects/BaseTurret", f.At(rx, fz), f.YawOf(localYaw),
                parent, display);
            var turret = go.GetComponent<BaseTurret>();
            var barrel = Resources.Load<TurretBarrelDef>(TarsiegePaths.TurretDir + barrelName);
            if (barrel == null)
                throw new InvalidOperationException("[SceneForge] Missing barrel def " + barrelName);
            turret.barrel = barrel;
            turret.team = team;

            // Enable the barrel mesh matching the def; the rest stay hidden.
            string suffix = barrelName.Replace("Barrel", ""); // AA / Plasma / Mortar / Missile
            Transform pitch = turret.pitchPivot;
            if (pitch != null)
            {
                foreach (Transform child in pitch)
                {
                    if (!child.name.StartsWith("Barrel_")) continue;
                    child.gameObject.SetActive(child.name == "Barrel_" + suffix);
                }
            }
            SetTeam(go, team);
            SetDisplayName(go, display);
            ApplyTeamMaterials(go, team);
            return go;
        }

        static void WallRing(BaseFrame f, Transform parent, float radius, int count,
            Team team, float gapCenterDeg = float.NaN, float gapHalfWidthDeg = 0f)
        {
            string wallMesh = WallMeshName(out float trimOffset);
            for (int i = 0; i < count; i++)
            {
                float angle = i * (360f / count);
                if (!float.IsNaN(gapCenterDeg) &&
                    Mathf.Abs(Mathf.DeltaAngle(angle, gapCenterDeg)) < gapHalfWidthDeg)
                    continue; // leave a gate opening
                float rad = (f.yaw + angle) * Mathf.Deg2Rad;
                Vector3 dir = new Vector3(Mathf.Sin(rad), 0f, Mathf.Cos(rad));
                Vector3 pos = new Vector3(f.center.x, 0f, f.center.y) + dir * radius;
                pos = OnGround(pos.x, pos.z);
                var wall = StaticMesh(wallMesh, team == Team.Alpha ? "M_HullAlpha" : "M_HullBeta",
                    pos, f.yaw + angle + 90f, parent, "Wall_" + i);
                TrimTop(wall, team, trimOffset);
            }
        }

        // ================================================================== dressing

        /// <summary>
        /// AAA dressing pass shared by both bases: decal projectors (panel lines,
        /// hazard chevrons, grime, soot, stencils), greeble props (crates, pipes,
        /// vents, antennas, barriers) and pad edge lights. Deterministic.
        /// </summary>
        static void DressBunker(BaseFrame f, Transform root, Team team, float rx, float fz,
            bool large, System.Random rng)
        {
            string hull = team == Team.Alpha ? "M_HullAlpha" : "M_HullBeta";
            string emis = team == Team.Alpha ? "M_Emissive_Alpha" : "M_Emissive_Beta";
            float R() => (float)rng.NextDouble();

            float roofY = large ? 8.05f : 5.05f;
            float halfZ = large ? 8f : 4f;      // bunker footprint half depth
            float doorZ = -(halfZ + 1.6f);      // ground just outside the -Z doorway

            // Roof + wall surface detail.
            Decal("panel_lines", f.At(rx, fz, roofY + 2f), new Vector3(90f, f.YawOf(0f), 0f),
                new Vector3(large ? 19f : 9f, large ? 11f : 7f, 4f), root, "Dec_Roof");
            Decal("panel_lines", f.At(rx, fz + doorZ - 2f, large ? 4f : 2.6f),
                new Vector3(0f, f.YawOf(0f), 0f),
                new Vector3(large ? 15f : 8f, large ? 7f : 4.5f, 5f), root, "Dec_FrontWall", 0.9f);
            // Doorway framing + wear.
            Decal("hazard_chevrons", f.At(rx, fz + doorZ, 0.1f), new Vector3(90f, f.YawOf(0f), 0f),
                new Vector3(6.5f, 3f, 2f), root, "Dec_DoorApron", 0.85f);
            Decal("stencil_marks", f.At(rx + (large ? 4.2f : 2.6f), fz + doorZ - 1.2f, 2.1f),
                new Vector3(0f, f.YawOf(0f), 0f), new Vector3(2.2f, 2.2f, 3f), root, "Dec_Stencil");
            Decal("grime_radial", f.At(rx, fz + doorZ + 1f, 0.3f), new Vector3(90f, f.YawOf(0f), 0f),
                new Vector3(large ? 14f : 9f, 6f, 2.5f), root, "Dec_DoorGrime", 0.8f);
            // Grime along the flanks, soot streaks off the roofline.
            float sideX = large ? 11f : 5.5f;
            Decal("grime_radial", f.At(rx - sideX, fz, 0.3f), new Vector3(90f, f.YawOf(0f), 0f),
                new Vector3(6f, large ? 12f : 7f, 2.5f), root, "Dec_GrimeL", 0.7f);
            Decal("grime_radial", f.At(rx + sideX, fz, 0.3f), new Vector3(90f, f.YawOf(0f), 0f),
                new Vector3(6f, large ? 12f : 7f, 2.5f), root, "Dec_GrimeR", 0.7f);
            Decal("soot_streak", f.At(rx - (large ? 5f : 2.5f), fz + doorZ - 1.4f, large ? 5.4f : 3.4f),
                new Vector3(0f, f.YawOf(0f), 0f), new Vector3(4f, 3.5f, 4f), root, "Dec_Soot", 0.8f);

            // Roof furniture.
            StaticMesh("roof_vent", hull, f.At(rx - (large ? 4.5f : 1.8f), fz + 1.5f, roofY),
                f.YawOf(R() * 360f), root, "Vent_A", collider: false);
            if (large)
                StaticMesh("roof_vent", hull, f.At(rx + 4.5f, fz - 2f, roofY),
                    f.YawOf(R() * 360f), root, "Vent_B", collider: false);
            var mastPos = f.At(rx + (large ? 6.5f : 2.4f), fz + (large ? 3.5f : 1.4f), roofY);
            StaticMesh("antenna_mast", "M_Floor", mastPos, f.YawOf(R() * 360f), root,
                "Antenna", collider: false);
            StaticMesh("antenna_tip", emis, mastPos + Vector3.up * 5.35f, 0f, root,
                "AntennaTip", collider: false);
        }

        static void CrateCluster(BaseFrame f, Transform root, Team team, float rx, float fz,
            int count, System.Random rng)
        {
            string hull = team == Team.Alpha ? "M_HullAlpha" : "M_HullBeta";
            float R() => (float)rng.NextDouble();
            for (int i = 0; i < count; i++)
            {
                float a = R() * Mathf.PI * 2f, d = R() * 2.2f;
                Vector3 pos = f.At(rx + Mathf.Cos(a) * d, fz + Mathf.Sin(a) * d);
                var crate = StaticMesh("crate", i % 3 == 2 ? "M_Floor" : hull, pos,
                    R() * 360f, root, "Crate");
                if (i % 2 == 0)
                    Decal("stencil_marks", crate.transform.position + Vector3.up * 0.55f +
                        crate.transform.forward * -0.9f,
                        new Vector3(0f, crate.transform.eulerAngles.y, 0f),
                        new Vector3(0.9f, 0.9f, 1f), crate.transform, "Dec_CrateStencil");
            }
            Decal("grime_radial", f.At(rx, fz, 0.3f), new Vector3(90f, f.YawOf(0f), 0f),
                new Vector3(7f, 7f, 2f), root, "Dec_CrateGrime", 0.7f);
        }

        static void DressVehiclePad(BaseFrame f, Transform root, Team team, float rx, float fz)
        {
            // The reusable VehicleStation now owns its roof/walls and opening
            // clearance lights. Keep scene dressing flat so both +/-Z ends remain
            // unmistakably open and vehicles never have to thread between posts.
            // Hazard strips along the long pad edges + approach wear.
            Decal("hazard_chevrons", f.At(rx - 3.9f, fz, 0.45f),
                new Vector3(90f, f.YawOf(0f), 0f), new Vector3(1.6f, 12f, 2f), root, "Dec_PadEdgeL");
            Decal("hazard_chevrons", f.At(rx + 3.9f, fz, 0.45f),
                new Vector3(90f, f.YawOf(0f), 0f), new Vector3(1.6f, 12f, 2f), root, "Dec_PadEdgeR");
            Decal("soot_streak", f.At(rx, fz + 2f, 0.45f), new Vector3(90f, f.YawOf(90f), 0f),
                new Vector3(5f, 10f, 2f), root, "Dec_PadSoot", 0.85f);
            Decal("grime_radial", f.At(rx, fz - 9f, 0.2f), new Vector3(90f, f.YawOf(0f), 0f),
                new Vector3(8f, 6f, 2f), root, "Dec_PadApron", 0.8f);
            Decal("grime_radial", f.At(rx, fz + 9f, 0.2f), new Vector3(90f, f.YawOf(0f), 0f),
                new Vector3(8f, 6f, 2f), root, "Dec_PadExit", 0.72f);
        }

        static void DressStation(BaseFrame f, Transform root, float rx, float fz)
        {
            // Soot shadow under the inventory canopy + grime footprint.
            Decal("grime_radial", f.At(rx, fz, 0.25f), new Vector3(90f, f.YawOf(0f), 0f),
                new Vector3(4f, 4f, 1.5f), root, "Dec_StationGrime", 0.9f);
        }

        /// <summary>
        /// Alpha's macro landmark: a stepped communications spine whose silhouette
        /// remains readable well beyond the perimeter. It deliberately reuses the
        /// modular mast kit and has no gameplay collision.
        /// </summary>
        static void BuildAlphaLandmark(BaseFrame f, Transform root)
        {
            var landmark = Group("Alpha Communications Spire", root).transform;
            Vector3 basePos = f.At(-28f, 18f, 8f);
            for (int i = 0; i < 4; i++)
            {
                Vector3 pos = basePos + Vector3.up * (i * 5.15f);
                var mast = StaticMesh("antenna_mast", i == 0 ? "M_HullAlpha" : "M_Floor",
                    pos, f.YawOf(i % 2 == 0 ? 0f : 45f), landmark,
                    "SpireBay_" + i, collider: false);
                mast.transform.localScale = new Vector3(
                    Mathf.Lerp(2.4f, 1.2f, i / 3f), 1f,
                    Mathf.Lerp(2.4f, 1.2f, i / 3f));
            }
            StaticMesh("antenna_tip", "M_Emissive_Alpha",
                basePos + Vector3.up * 25.8f, 0f, landmark, "SpireBeacon",
                collider: false).transform.localScale = Vector3.one * 1.8f;

            // Relay tower as skyline landmark — imported art if staged, otherwise
            // the spire beacon carries the 25 m read.
            TryPlaceRelayTower(f.At(-36f, 26f), f.YawOf(15f), landmark, Team.Alpha, "Alpha Relay Tower");

            CreateReflectionProbe("Alpha Base Reflection Probe", f.At(0f, 0f, 8f),
                f.YawOf(0f), new Vector3(190f, 40f, 190f), landmark, 12f);
        }

        static void TryPlaceRelayTower(Vector3 pos, float yaw, Transform parent, Team team, string name)
        {
            // BaseStructureForge output: Resources/Structures/RelayTower/RelayTower.prefab
            var prefab = Resources.Load<GameObject>("Structures/RelayTower/RelayTower");
            if (prefab == null) return;
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            go.transform.SetParent(parent, true);
            go.transform.SetPositionAndRotation(pos, Quaternion.Euler(0f, yaw, 0f));
            go.name = name;
            SetTeam(go, team);
            ApplyTeamMaterials(go, team);
        }

        static void CreateBaseFoundation(BaseFrame f, Transform parent)
        {
            // Large flat disc that kills the floating-on-grass read — replaces the
            // disabled grime_radial decal with geometry that survives batching.
            var disc = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            disc.name = "BaseFoundation";
            disc.layer = GameLayers.BaseObject;
            disc.transform.SetParent(parent, true);
            disc.transform.SetPositionAndRotation(f.At(0f, 0f, 0.06f), Quaternion.Euler(0f, f.yaw, 0f));
            disc.transform.localScale = new Vector3(38f, 0.12f, 38f);
            disc.GetComponent<Renderer>().sharedMaterial =
                AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/M_Floor.mat");
            UnityEngine.Object.DestroyImmediate(disc.GetComponent<Collider>());
            disc.isStatic = true;
        }

        static ReflectionProbe CreateReflectionProbe(string name, Vector3 position, float yaw,
            Vector3 size, Transform parent, float blendDistance)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, true);
            go.transform.SetPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));
            var probe = go.AddComponent<ReflectionProbe>();
            probe.mode = UnityEngine.Rendering.ReflectionProbeMode.Baked;
            probe.size = size;
            probe.resolution = 256;
            probe.hdr = true;
            probe.intensity = .35f;
            probe.boxProjection = true;
            probe.blendDistance = blendDistance;
            probe.importance = name.Contains("Interior") ? 2 : 1;
            return probe;
        }

        // ================================================================= Alpha base

        static void BuildAlphaBase()
        {
            BaseFrame f = Frame(SiteA, SiteB);
            var root = Group("AlphaBase");
            var label = root.AddComponent<BaseLabel>();
            label.team = Team.Alpha;
            label.baseName = "Gale Station";

            // v2 enterable BunkerHall (ArchitectureForge, parallel-authored) with its
            // anchor transforms driving gameplay placement; degrades to the v1 solid
            // bunker + yard layout when the prefab (or an individual anchor) is absent.
            GameObject hall = PlaceBuilding("BunkerHall_A", f.At(0f, 0f), f.YawOf(0f),
                root.transform, Team.Alpha, "Alpha Bunker");
            bool v2 = hall != null;
            if (v2)
                CreateReflectionProbe("Alpha Interior Reflection Probe",
                    f.At(0f, 8f, 8f), f.YawOf(0f), new Vector3(84f, 22f, 54f),
                    hall.transform, 6f);
            if (!v2)
                StaticMesh("bunker_hall", "M_HullAlpha", f.At(0f, 0f), f.YawOf(0f),
                    root.transform, "Alpha Bunker");

            // One generator per base, in the middle of the generator hall.
            PlaceGenerator(f, hall, root.transform, Team.Alpha, "Alpha Generator",
                fallback: f.At(0f, -14f));

            // Force field on the main door: ArchitectureForge's ForceField_Large
            // (10.2x6 pane) when present, else the v1 field instance-scaled to span
            // the 10x6 m vehicle door (pane/colliders are 4.4x3.4 at scale 1).
            Transform doorAnchor = FindAnchor(hall, "Anchor_DoorMain");
            bool hasLargeField = doorAnchor != null && Resources.Load<GameObject>(
                "Prefabs/BaseObjects/ForceField_Large") != null;
            var ff = Place(hasLargeField
                    ? "Prefabs/BaseObjects/ForceField_Large"
                    : "Prefabs/BaseObjects/ForceField",
                doorAnchor != null ? doorAnchor.position : f.At(0f, -9.2f),
                doorAnchor != null ? doorAnchor.eulerAngles.y : f.YawOf(0f),
                root.transform, "Alpha Force Field");
            if (doorAnchor != null && !hasLargeField)
                ff.transform.localScale = new Vector3(2.4f, 1.77f, 1f);
            SetTeam(ff, Team.Alpha);
            SetDisplayName(ff, "Gale Field Gate");

            // Inventory stations: out in the open yard, in front of the hall with the
            // other props. The hall side-room anchors (Anchor_Inv*) are deliberately
            // ignored — walk-up discoverability beats interior realism in the sandbox;
            // players were unable to find the stations indoors.
            for (int i = 0; i < 2; i++)
            {
                float rx = i == 0 ? -12f : 12f;
                var inv = Place("Prefabs/BaseObjects/InventoryStation", f.At(rx, -20f),
                    f.YawOf(i == 0 ? 90f : -90f), root.transform);
                SetTeam(inv, Team.Alpha);
                SetDisplayName(inv, "Gale Armory " + (i + 1));
            }

            // Vehicle station + pad. The v2 hall is 96 m wide (48 m half-width),
            // while the bay shell is 14 m wide. Centering it at right=55 makes the
            // bay's inner roof/wall plane land exactly on the hall's right=48 face,
            // reading as an attached armored annex rather than a detached shelter.
            var vsGo = Place("Prefabs/BaseObjects/VehicleStation",
                f.At(v2 ? 55f : 30f, v2 ? -16f : -8f), f.YawOf(0f), root.transform);
            SetTeam(vsGo, Team.Alpha);
            SetDisplayName(vsGo, "Gale Hangar");

            // Sentries.
            float turretX = v2 ? 62f : 32f, turretZ = v2 ? -55f : -26f;
            PlaceTurret(f, -turretX, turretZ, 180f, root.transform, "AABarrel", Team.Alpha,
                "Alpha AA Turret");
            PlaceTurret(f, turretX, turretZ, 180f, root.transform, "PlasmaBarrel", Team.Alpha,
                "Alpha Plasma Turret");

            // Sensor mast: bunker roof anchor, else behind the bunker.
            Transform roofAnchor = FindAnchor(hall, "Anchor_RoofSensor");
            var mast = Place("Prefabs/BaseObjects/PulseSensorMast",
                roofAnchor != null ? roofAnchor.position : f.At(0f, 22f), f.YawOf(0f),
                root.transform);
            SetTeam(mast, Team.Alpha);
            SetDisplayName(mast, "Gale Pulse Sensor");

            // Spawn points around the vehicle pad edge.
            BuildSpawnPoints(f, root.transform, Team.Alpha, v2
                ? new[] { new Vector2(46f, -26f), new Vector2(70f, -26f),
                          new Vector2(46f, -4f), new Vector2(70f, -4f) }
                : new[] { new Vector2(22f, -18f), new Vector2(38f, -18f),
                          new Vector2(22f, 2f), new Vector2(38f, 2f) });

            // Perimeter walls (gate gap facing the valley). v2: ring scales out to
            // clear the 96x64 hall footprint (r95, 20 segments of the 12 m wall_v2;
            // 40 segments if only the 6 m v1 wall exists yet).
            int wallCount = v2 ? (WallMeshName(out _) != "wall_segment" ? 20 : 40) : 12;
            WallRing(f, Group("Walls", root.transform).transform,
                radius: v2 ? 95f : 46f, count: wallCount,
                team: Team.Alpha, gapCenterDeg: 0f, gapHalfWidthDeg: v2 ? 12f : 20f);
            CreateBaseFoundation(f, root.transform);

            // ---- AAA dressing: decals, greebles, pad furniture.
            var rng = new System.Random(77);
            var dress = Group("Dressing", root.transform).transform;
            BuildAlphaLandmark(f, root.transform);
            BuildFlagArea(root.transform, Team.Alpha, f.At(12f, -2f, 0.4f), f.YawOf(0f));
            if (!v2)
            {
                DressBunker(f, dress, Team.Alpha, 0f, 0f, large: true, rng);
                // Pipe runs from the bunker flanks toward the generator yard.
                StaticMesh("pipe_run", "M_Floor", f.At(-9.5f, -11f), f.YawOf(63f), dress, "Pipes_L");
                StaticMesh("pipe_run", "M_Floor", f.At(9.5f, -11f), f.YawOf(-63f), dress, "Pipes_R");
                // Crates staged by the inventory stations + near the vehicle pad.
                CrateCluster(f, dress, Team.Alpha, -16f, -24f, 4, rng);
                CrateCluster(f, dress, Team.Alpha, 16f, -25f, 3, rng);
                CrateCluster(f, dress, Team.Alpha, 24f, 3f, 3, rng);
                DressStation(f, dress, -12f, -20f);
                DressStation(f, dress, 12f, -20f);
                DressVehiclePad(f, dress, Team.Alpha, 30f, -8f);
                // Barriers staggered at the gate gap.
                StaticMesh("barrier", "M_Floor", f.At(-6f, 41f), f.YawOf(70f), dress, "Barrier_1");
                StaticMesh("barrier", "M_Floor", f.At(5.5f, 43.5f), f.YawOf(105f), dress, "Barrier_2");
                StaticMesh("barrier", "M_Floor", f.At(0.5f, 38f), f.YawOf(85f), dress, "Barrier_3");
                // Tire wear leading out of the gate + generator-yard grime.
                Decal("soot_streak", f.At(1.5f, 32f, 0.15f), new Vector3(90f, f.YawOf(3f), 0f),
                    new Vector3(4.5f, 22f, 2f), dress, "Dec_GateTracks", 0.8f);
                Decal("grime_radial", f.At(0f, -16f, 0.25f), new Vector3(90f, f.YawOf(0f), 0f),
                    new Vector3(13f, 9f, 2f), dress, "Dec_YardGrime", 0.85f);
            }
            else
            {
                // v2: bunker exterior/interior dressing lives in the building prefab;
                // scene dressing stays OUTSIDE the 96x64 footprint.
                // Stage cargo diagonally away from both open bay approaches. The old
                // clusters at (52,-30)/(66,-2) overlapped a widest-vehicle sweep
                // through the new +/-Z openings.
                CrateCluster(f, dress, Team.Alpha, 42f, -36f, 4, rng);
                CrateCluster(f, dress, Team.Alpha, 74f, 4f, 3, rng);
                DressVehiclePad(f, dress, Team.Alpha, 55f, -16f);
                // Barriers staggered at the r95 gate gap.
                StaticMesh("barrier", "M_Floor", f.At(-6f, 88f), f.YawOf(70f), dress, "Barrier_1");
                StaticMesh("barrier", "M_Floor", f.At(5.5f, 91f), f.YawOf(105f), dress, "Barrier_2");
                StaticMesh("barrier", "M_Floor", f.At(0.5f, 84f), f.YawOf(85f), dress, "Barrier_3");
                Decal("soot_streak", f.At(1.5f, 72f, 0.15f), new Vector3(90f, f.YawOf(3f), 0f),
                    new Vector3(4.5f, 28f, 2f), dress, "Dec_GateTracks", 0.8f);
                // Door-approach wear on the vehicle-door side.
                Decal("hazard_chevrons", f.At(0f, -36f, 0.15f), new Vector3(90f, f.YawOf(0f), 0f),
                    new Vector3(10f, 4f, 2f), dress, "Dec_DoorApron", 0.85f);
            }

            Forge.Ok("AlphaBase" + (v2 ? " (v2 architecture)" : " (v1 kit)"));
        }

        // ================================================================== Beta base

        static void BuildBetaBase()
        {
            BaseFrame f = Frame(SiteB, SiteA);
            var root = Group("BetaBase");
            var label = root.AddComponent<BaseLabel>();
            label.team = Team.Beta;
            label.baseName = "Forge Station";

            // v2: one enterable BunkerHall + two Bastion outposts (ArchitectureForge,
            // parallel-authored); v1 fallback: two small solid bunkers.
            GameObject hallB = PlaceBuilding("BunkerHall_B", f.At(0f, 8f), f.YawOf(0f),
                root.transform, Team.Beta, "Beta Bunker");
            bool v2 = hallB != null;
            CreateReflectionProbe("Beta Base Reflection Probe", f.At(0f, 0f, 8f),
                f.YawOf(0f), new Vector3(190f, 40f, 190f), root.transform, 12f);
            if (v2)
                CreateReflectionProbe("Beta Interior Reflection Probe",
                    f.At(0f, 16f, 8f), f.YawOf(0f), new Vector3(84f, 22f, 54f),
                    hallB.transform, 6f);

            if (!v2)
                for (int i = 0; i < 2; i++)
                    StaticMesh("bunker_small", "M_HullBeta", f.At(i == 0 ? -12f : 12f, 6f),
                        f.YawOf(0f), root.transform, "Beta Bunker " + (i + 1));

            PlaceGenerator(f, hallB, root.transform, Team.Beta, "Beta Generator",
                fallback: f.At(0f, 13f));

            if (v2)
            {
                // Flanking outposts (optional — degrade silently when absent).
                PlaceBuilding("Bastion_B", f.At(-34f, -10f), f.YawOf(0f), root.transform,
                    Team.Beta, "Beta Bastion L");
                PlaceBuilding("Bastion_B", f.At(34f, -10f), f.YawOf(0f), root.transform,
                    Team.Beta, "Beta Bastion R");
            }

            // Corner sentries with LOS over the approaches (v2 ring pushed out to
            // clear the 96 m hall).
            float tb = v2 ? 70f : 40f;
            PlaceTurret(f, -tb, -tb, 180f, root.transform, "AABarrel", Team.Beta,
                "Beta AA Turret");
            PlaceTurret(f, tb, -tb, 180f, root.transform, "PlasmaBarrel", Team.Beta,
                "Beta Plasma Turret");
            PlaceTurret(f, -tb, tb, 0f, root.transform, "MortarBarrel", Team.Beta,
                "Beta Mortar Turret");
            PlaceTurret(f, tb, tb, 0f, root.transform, "MissileBarrel", Team.Beta,
                "Beta Missile Turret");

            // Sensor masts fore + aft (v2: pushed clear of the hall footprint).
            float sensorZ = v2 ? 48f : 30f;
            for (int i = 0; i < 2; i++)
            {
                var mast = Place("Prefabs/BaseObjects/PulseSensorMast",
                    f.At(0f, i == 0 ? sensorZ : -sensorZ), f.YawOf(0f), root.transform);
                SetTeam(mast, Team.Beta);
                SetDisplayName(mast, "Forge Pulse Sensor " + (i + 1));
                ApplyTeamMaterials(mast, Team.Beta);
            }

            // Main-gate force field facing Alpha, flanked by walls.
            var ff = Place("Prefabs/BaseObjects/ForceField", f.At(0f, -45f), f.YawOf(0f),
                root.transform, "Beta Gate Field");
            SetTeam(ff, Team.Beta);
            SetDisplayName(ff, "Forge Field Gate");
            var walls = Group("Walls", root.transform);
            string gateWallMesh = WallMeshName(out float gateTrim);
            var gwL = StaticMesh(gateWallMesh, "M_HullBeta", f.At(-6.5f, -45f), f.YawOf(90f),
                walls.transform, "Gate Wall L");
            TrimTop(gwL, Team.Beta, gateTrim);
            var gwR = StaticMesh(gateWallMesh, "M_HullBeta", f.At(6.5f, -45f), f.YawOf(90f),
                walls.transform, "Gate Wall R");
            TrimTop(gwR, Team.Beta, gateTrim);
            CreateBaseFoundation(f, root.transform);
            TryPlaceRelayTower(f.At(34f, 44f), f.YawOf(-20f), root.transform, Team.Beta, "Beta Relay Tower");

            // Raidable inventory station: side-room anchor when the hall carries one,
            // else behind the hall (v2) / mid-yard (v1).
            List<Transform> invAnchorsB = FindAnchorsByPrefix(hallB, "Anchor_Inv");
            Vector3 invPos = invAnchorsB.Count > 0
                ? invAnchorsB[0].position
                : f.At(0f, v2 ? 46f : 18f);
            float invYaw = invAnchorsB.Count > 0 ? invAnchorsB[0].eulerAngles.y : f.YawOf(180f);
            var inv = Place("Prefabs/BaseObjects/InventoryStation", invPos, invYaw,
                root.transform);
            SetTeam(inv, Team.Beta);
            SetDisplayName(inv, "Forge Armory");
            ApplyTeamMaterials(inv, Team.Beta);

            // Spawn points behind the hall, away from the Alpha approach. Beta had none at
            // all until now, which sent every Beta spawn to the world origin — see
            // SpawnAllocator.FallbackPosition and BOT_PLAN.md T1.5. Kept clear of the hall
            // footprint (local Z -24..40), the rear sensor mast at (0, 48) and the
            // inventory station at (0, 46).
            BuildSpawnPoints(f, root.transform, Team.Beta, v2
                ? new[] { new Vector2(-20f, 52f), new Vector2(20f, 52f),
                          new Vector2(-20f, 64f), new Vector2(20f, 64f) }
                : new[] { new Vector2(-14f, 26f), new Vector2(14f, 26f),
                          new Vector2(-14f, 36f), new Vector2(14f, 36f) });

            // ---- The prize. Seated in the hall's control room when the v2 building is
            // present, so the raid ends somewhere defended rather than in open ground.
            // Placement is staging only: the flag is gated on Beta's POWER state, which
            // is what stops a jetpack simply flying over all of this.
            Transform flagAnchorB = FindAnchor(hallB, "Anchor_ControlRoom");
            BuildFlagArea(root.transform, Team.Beta,
                flagAnchorB != null ? flagAnchorB.position : f.At(0f, 20f, 0.4f),
                flagAnchorB != null ? flagAnchorB.eulerAngles.y : f.YawOf(180f));

            // ---- AAA dressing.
            var rng = new System.Random(78);
            var dress = Group("Dressing", root.transform).transform;
            if (!v2)
            {
                DressBunker(f, dress, Team.Beta, -12f, 6f, large: false, rng);
                DressBunker(f, dress, Team.Beta, 12f, 6f, large: false, rng);
                StaticMesh("pipe_run", "M_Floor", f.At(-12f, 10f), f.YawOf(90f), dress, "Pipes_L");
                StaticMesh("pipe_run", "M_Floor", f.At(12f, 10f), f.YawOf(90f), dress, "Pipes_R");
                CrateCluster(f, dress, Team.Beta, 4f, 15f, 4, rng);
                CrateCluster(f, dress, Team.Beta, -6f, -20f, 3, rng);
                DressStation(f, dress, 0f, 18f);
            }
            else
            {
                // v2: building carries its own dressing; keep scene props outside the
                // 96x64 hall footprint (local X ±48, Z -24..40 at the f.At(0,8) seat).
                CrateCluster(f, dress, Team.Beta, -54f, 30f, 4, rng);
                CrateCluster(f, dress, Team.Beta, 54f, -34f, 3, rng);
            }
            // Barriers covering the gate-field approach.
            StaticMesh("barrier", "M_Floor", f.At(-4f, -52f), f.YawOf(95f), dress, "Barrier_1");
            StaticMesh("barrier", "M_Floor", f.At(4.5f, -50f), f.YawOf(78f), dress, "Barrier_2");
            Decal("hazard_chevrons", f.At(0f, -46.5f, 0.15f), new Vector3(90f, f.YawOf(0f), 0f),
                new Vector3(9f, 3f, 2f), dress, "Dec_GateApron", 0.85f);
            Decal("soot_streak", f.At(0f, -34f, 0.15f), new Vector3(90f, f.YawOf(2f), 0f),
                new Vector3(4.5f, 20f, 2f), dress, "Dec_GateTracks", 0.8f);

            Forge.Ok("BetaBase" + (v2 ? " (v2 architecture)" : " (v1 kit)"));
        }

        // ============================================================== base complex C

        /// <summary>
        /// Site C — the additive base complex at the east rim-gate pass
        /// (BaseComplexForge). This is the ONLY place the site touches the world, and
        /// it touches it by SAMPLING: the deck is planted at the terrain median over a
        /// 60 m ring, minus <c>PlinthSink</c>. Nothing here writes a heightmap sample,
        /// so TerrainLookTests' pin and the terrain fingerprint are untouched — the
        /// step from grade down to the deck is carried by the prefab's own plinth and
        /// berm skirts. Real excavation is Phase C5 and is owner-gated.
        ///
        /// A median rather than a single sample because a single probe on a pass floor
        /// can land on a boulder shoulder and lift the whole 200 m complex with it.
        ///
        /// Deliberately absent: no SpawnPoints, no FlagStand, no team. FlagStand.For
        /// returns the first match, so a third stand would shadow Alpha's or Beta's;
        /// the site carries the reserved FlagPlatform_C anchor instead and C2 promotes
        /// it. The waypoint is the only thing that makes it findable in play today.
        /// </summary>
        static void BuildComplexC()
        {
            var root = Group("ComplexC");

            Vector2 site = BaseComplexForge.SiteC;
            // MAX over the whole rotated footprint, not median over a 60 m ring:
            // the pass floor slopes enough that a median deck left five interior
            // waypoints inside the hillside (smoke Blame: "blocked by Terrain").
            // Seating the deck on the highest ground sample +0.5 m guarantees no
            // terrain pokes through any floor; the 27.5 m substructure and the
            // berm skirts carry the visual grounding on the downhill side.
            float deckY = MaxGroundY(site.x, site.y, 150f, 48) + 0.5f
                          - BaseComplexForge.PlinthSink;
            var position = new Vector3(site.x, deckY, site.y);

            GameObject complex = PlaceBuilding(BaseComplexForge.PrefabName, position,
                BaseComplexForge.SiteYaw, root.transform, Team.Alpha,
                BaseComplexForge.SceneInstanceName);
            if (complex == null)
            {
                // Prefab absent (fresh clone before ForgeBaseComplex): degrade with an
                // actionable warning rather than taking the scene build down.
                Debug.LogWarning("[SceneForge] " + BaseComplexForge.PrefabName +
                                 " missing — Site C skipped. Run ForgeBaseComplex.");
                return;
            }

            // Bowl hall centre, one storey up: the interior specular fill for a site
            // whose rooms are lit by emissive strips rather than punctual lights.
            CreateReflectionProbe("Complex C Reflection Probe",
                complex.transform.TransformPoint(new Vector3(0f, 12f, -20f)),
                BaseComplexForge.SiteYaw, new Vector3(150f, 48f, 150f),
                complex.transform, 8f);

            var wp = Place("Prefabs/Sandbox/WaypointMarker",
                OnGround(site.x, site.y), 0f, root.transform, "Waypoint Forge Complex");
            wp.GetComponent<Waypoint>().label = "Rim Gate";

            Forge.Ok("ComplexC at " + position.ToString("F1") + " yaw " +
                     BaseComplexForge.SiteYaw + " (deck " + BaseComplexForge.PlinthSink +
                     " m below the sampled median)");
        }

        /// <summary>
        /// Crown Relay. The terrain below this 460 x 380 m footprint
        /// varies by roughly 45 m, so the prefab carries a 60 m carved plinth and is
        /// seated at the highest footprint sample. This keeps every interior route
        /// clear without changing one heightmap sample; the low side reads as a
        /// monumental undercroft rather than a floating slab.
        /// </summary>
        static void BuildReliquary()
        {
            var root = Group("CrownRelay");
            Vector2 site = ReliquaryBaseForge.Site;
            float deckY = MaxGroundY(site.x, site.y,
                Mathf.Max(ReliquaryBaseForge.FootprintHalfX,
                          ReliquaryBaseForge.FootprintHalfZ), 64) + 5f;
            Vector3 position = new Vector3(site.x, deckY, site.y);

            GameObject reliquary = PlaceBuilding(ReliquaryBaseForge.PrefabName,
                position, ReliquaryBaseForge.SiteYaw, root.transform, Team.Alpha,
                ReliquaryBaseForge.SceneInstanceName);
            if (reliquary == null)
            {
                Debug.LogWarning("[SceneForge] " + ReliquaryBaseForge.PrefabName +
                    " missing — Crown Relay skipped. Run ForgeReliquary.");
                return;
            }

            CreateReflectionProbe("Crown Relay Heart Reflection Probe",
                reliquary.transform.TransformPoint(new Vector3(0f, 36f, 0f)),
                ReliquaryBaseForge.SiteYaw, new Vector3(360f, 112f, 310f),
                reliquary.transform, 10f);

            var wp = Place("Prefabs/Sandbox/WaypointMarker",
                OnGround(site.x, site.y), 0f, root.transform,
                "Waypoint Crown Relay");
            wp.GetComponent<Waypoint>().label = "Crown Relay";

            Forge.Ok("Crown Relay at " + position.ToString("F1") +
                " — one visible heart, split approaches, open shoulders and crown");
        }

        /// <summary>
        /// Feel-test gauntlet: six inactive interior-ski pieces placed in the scene so
        /// <see cref="ColliderIdentityForge"/> stamps their colliders. Activated at
        /// runtime by <see cref="SkiGlueGauntletDirector"/> behind the marker file gate.
        /// Open valley floor east of the sandbox base, lifted well clear of the terrain
        /// so terrain leaking into a glue cast never confuses a reading.
        /// </summary>
        static void BuildSkiGlueGauntlet()
        {
            // SkiGlueGauntletForge.PlaceInScene degrades gracefully when meshes are
            // absent (fresh clone before ForgeSkiGlueGauntlet).
            GameObject gauntlet = SkiGlueGauntletForge.PlaceInScene(null);
            if (gauntlet == null) return;

            // Same site the director used to compute at runtime: open valley floor east
            // of the sandbox base (1250, ?, 1600), 150 m above terrain.
            const float siteX = 1250f;
            const float siteZ = 1600f;
            const float altitude = 150f;
            float y = H(siteX, siteZ) + altitude;
            gauntlet.transform.position = new Vector3(siteX, y, siteZ);

            Forge.Ok("SkiGlueGauntlet (inactive) at (" + siteX + ", " +
                     y.ToString("F1") + ", " + siteZ + ")");
        }

        /// <summary>
        /// Horizon backdrop bands. Renderer-only and collider-free, so unlike the gauntlet
        /// above this contributes nothing to <see cref="ColliderIdentityForge"/> and cannot
        /// move manifest row 6101.
        /// <para>Wired to <see cref="SkyDirector.horizonAnchor"/> so the ring follows the
        /// camera in XZ at a fixed altitude. Without that wiring the bands stay parked at
        /// map centre — still visible, just with the wrong parallax near the map edge.</para>
        /// </summary>
        static void BuildMountainRing()
        {
            // Degrades gracefully when meshes are absent (fresh clone before
            // ForgeMountainRing).
            GameObject ring = MountainRingForge.PlaceInScene(null);
            if (ring == null) return;

            var director = UnityEngine.Object.FindFirstObjectByType<SkyDirector>();
            if (director != null) director.horizonAnchor = ring.transform;
            else Debug.LogWarning("[SceneForge] no SkyDirector — mountain ring will not " +
                                  "follow the camera.");

            Forge.Ok("MountainRing (" + ring.transform.childCount + " bands, no colliders)");
        }

        /// <summary>
        /// The Obsidian Citadel gate: the carved-in entrance of the future mountain
        /// base, embedded in the cliff wall NW of the Alpha yard. The prefab is the
        /// Meshy→clean-retopo build under Content/Stations; this owns WORLD placement
        /// only. The entrance recess is a facade marker (~3.4 m deep at this scale) —
        /// the interior arrives with the base it will front. The entrance faces local +Z
        /// and the placement constants live on <see cref="CitadelCarveForge"/> (single
        /// source shared with the terrain collar). The back mass buries into the 60°+
        /// wall and the collar laps the flanks — that burial is the composition, not an
        /// accident: do not "fix" it by pulling the pivot out.
        /// </summary>
        static void BuildCitadelGate()
        {
            // P_ObsidianCitadel_Final wraps the Blender clean-retopo trace (15K), NOT the
            // decimated Meshy blob in P_ObsidianCitadel_FeelTest — the trace is the owner's
            // base. It is authored at world scale (125 x 75 x 124 m) with the entrance on
            // local +Z, and its FBX node carries a 270 X axis correction the prefab must
            // keep: mount the MODEL root, never the raw mesh sub-asset, or it lies on its
            // back (2026-08-26).
            const string PrefabPath =
                "Assets/Content/Stations/ObsidianCitadel/Prefabs/P_ObsidianCitadel_Final.prefab";
            var root = Group("CitadelGate");
            // Placement constants live on CitadelCarveForge — the terrain collar and the
            // building must agree on the site, so there is exactly one source for it.
            GameObject gate = PlaceAsset(PrefabPath,
                new Vector3(CitadelCarveForge.SiteX, CitadelCarveForge.SiteY, CitadelCarveForge.SiteZ),
                CitadelCarveForge.SiteYaw, root.transform, "Citadel Gate");
            if (gate == null)
            {
                Debug.LogWarning("[SceneForge] ObsidianCitadel prefab missing — Citadel Gate " +
                    "skipped (fresh clone before the station content exists).");
                return;
            }
            gate.transform.localScale = Vector3.one * CitadelCarveForge.SiteScale;
            CitadelInteriorForge.PlaceInScene(gate, root.transform);

            // Waypoint at the portal mouth (on the yard plain), not the pivot (in rock).
            var wp = Place("Prefabs/Sandbox/WaypointMarker", OnGround(818f, 848f), 0f,
                root.transform, "Waypoint Citadel Gate");
            wp.GetComponent<Waypoint>().label = "Citadel Gate";

            Forge.Ok("Citadel Gate at (784, 213, 794) yaw 122 scale 135 — portal on the yard, " +
                     "wings and back buried in the wall");
        }

        /// <summary>Highest terrain sample over a disc (rings + center) — used to
        /// seat the complex deck ABOVE every point of sloped ground it spans.</summary>
        static float MaxGroundY(float cx, float cz, float radius, int samples)
        {
            float best = H(cx, cz);
            // Three concentric rings so interior humps are sampled, not just the rim.
            for (int ring = 1; ring <= 3; ring++)
            {
                float r = radius * ring / 3f;
                int n = samples / 3;
                for (int i = 0; i < n; i++)
                {
                    float a = i / (float)n * Mathf.PI * 2f;
                    best = Mathf.Max(best, H(cx + Mathf.Cos(a) * r, cz + Mathf.Sin(a) * r));
                }
            }
            return best;
        }

        /// <summary>Median terrain height over a ring — robust to one boulder.</summary>
        static float MedianGroundY(float cx, float cz, float radius, int samples)
        {
            var heights = new List<float>(samples + 1) { H(cx, cz) };
            for (int i = 0; i < samples; i++)
            {
                float a = i / (float)samples * Mathf.PI * 2f;
                heights.Add(H(cx + Mathf.Cos(a) * radius, cz + Mathf.Sin(a) * radius));
            }
            heights.Sort();
            return heights[heights.Count / 2];
        }

        // =============================================================== cloud shadows

        /// <summary>
        /// A SOFTENED copy of SkyForge's cumulus coverage map, for use as the sun's cookie.
        ///
        /// The raw map cannot be used directly: it is a coverage mask that reaches 0, and a URP
        /// directional cookie MULTIPLIES the light, so black texels mean fully unlit ground. Used
        /// raw it produced near-black bands across the playable valley and turned the vista
        /// gloomy — the goal is drifting shadow, not an eclipse.
        ///
        /// So the mask is remapped to [ShadowFloor, 1] and blurred slightly: clouds dim the sun,
        /// they do not switch it off. Emitted next to the other generated settings rather than
        /// written back over SkyForge's PNG, so the source map keeps its own meaning and this
        /// forge does not reach into another step's output.
        /// </summary>
        static Texture2D BuildCloudShadowCookie()
        {
            const string srcPath = "Assets/ThirdParty/Textures/Sky/cloud_cumulus.png";
            const string dstPath = "Assets/Settings/TarsiegeCloudShadowCookie.png";
            const float ShadowFloor = 0.62f;   // darkest a cloud may make the ground

            var src = AssetDatabase.LoadAssetAtPath<Texture2D>(srcPath);
            if (src == null) return null;

            // The source imports uncompressed/linear/no-mips (TarsiegeTexturePostprocessor keeps
            // it that way), but readability is not guaranteed — go through a blit so this works
            // regardless of the source's isReadable.
            var rt = RenderTexture.GetTemporary(src.width, src.height, 0,
                RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            Graphics.Blit(src, rt);
            RenderTexture prev = RenderTexture.active;
            RenderTexture.active = rt;
            var readable = new Texture2D(src.width, src.height, TextureFormat.RGBA32, false, true);
            readable.ReadPixels(new Rect(0, 0, src.width, src.height), 0, 0);
            readable.Apply();
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);

            Color32[] px = readable.GetPixels32();
            for (int i = 0; i < px.Length; i++)
            {
                float c = px[i].r / 255f;
                byte v = (byte)Mathf.RoundToInt(Mathf.Lerp(ShadowFloor, 1f, c) * 255f);
                px[i] = new Color32(v, v, v, 255);
            }
            readable.SetPixels32(px);
            readable.Apply();

            Forge.WritePngAndImport(dstPath, readable);
            UnityEngine.Object.DestroyImmediate(readable);

            var importer = AssetImporter.GetAtPath(dstPath) as TextureImporter;
            if (importer != null)
            {
                importer.textureType = TextureImporterType.Default;
                importer.sRGBTexture = false;            // a light multiplier, not a colour
                importer.wrapMode = TextureWrapMode.Repeat;   // it tiles across the map
                importer.filterMode = FilterMode.Bilinear;
                importer.mipmapEnabled = false;
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                importer.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(dstPath);
        }

        // ================================================================= ski course

        static void BuildSkiCourse()
        {
            var root = Group("SkiCourse");

            // The SAME centreline the terrain is shaped around. This used to be a hardcoded
            // route that was byte-identical to TerrainForge's FALLBACK ValleyPath — so when the
            // authored route moved into EnvironmentAuthoring, TerrainForge followed it and this
            // did not. Measured divergence: control points up to 116.6 m apart, and because
            // arc-length resampling is forgiving the gates still landed 1-34 m off the authored
            // axis rather than obviously wrong — gate 2 sat outside the authored 22 m visual
            // corridor, on terrain shaped for a different line. One resolver, so it cannot drift
            // a third time.
            Vector2[] route = TerrainForge.ResolveValleyPath();

            // Arc-length parameterization of the S-curve polyline.
            float total = 0f;
            var segLengths = new float[route.Length - 1];
            for (int i = 0; i < segLengths.Length; i++)
            {
                segLengths[i] = Vector2.Distance(route[i], route[i + 1]);
                total += segLengths[i];
            }

            var gates = new List<Transform>();
            for (int g = 0; g < 6; g++)
            {
                float fraction = 0.15f + g * 0.14f; // 0.15 .. 0.85
                float target = fraction * total;
                Vector2 pos = route[0];
                Vector2 tangent = (route[1] - route[0]).normalized;
                float walked = 0f;
                for (int i = 0; i < segLengths.Length; i++)
                {
                    if (walked + segLengths[i] >= target)
                    {
                        float t = (target - walked) / segLengths[i];
                        pos = Vector2.Lerp(route[i], route[i + 1], t);
                        tangent = (route[i + 1] - route[i]).normalized;
                        break;
                    }
                    walked += segLengths[i];
                }

                float yaw = Mathf.Atan2(tangent.x, tangent.y) * Mathf.Rad2Deg;
                var gate = Place("Prefabs/Sandbox/CourseGate", OnGround(pos.x, pos.y),
                    yaw, root.transform, "Gate " + (g + 1));
                gates.Add(gate.transform);
            }

            var courseGo = new GameObject("PracticeCourse");
            courseGo.transform.SetParent(root.transform, true);
            var course = courseGo.AddComponent<PracticeCourse>();
            course.gates = gates.ToArray();
            course.timeLimit = 120f;

            // F0044: the course was the playtest's best skiing and completely
            // undiscoverable — nothing pointed at it. Waypoint is this project's
            // in-world text mechanism (HudScreen.UpdateWaypoints), and the additive
            // bases already use exactly this marker for findability.
            var wp = Place("Prefabs/Sandbox/WaypointMarker",
                gates[0].position, 0f, root.transform, "Waypoint Ski Course");
            wp.GetComponent<Waypoint>().label = "Lines";

            Forge.Ok("SkiCourse (6 gates + waypoint)");
        }

        // ==================================================================== dummies

        static void BuildDummies()
        {
            BaseFrame f = Frame(SiteA, SiteB);
            var root = Group("TargetDummies");

            // Three static dummies on the plateau rim.
            Vector2[] staticOffsets = { new Vector2(58f, -40f), new Vector2(66f, -20f),
                                        new Vector2(74f, -55f) };
            for (int i = 0; i < staticOffsets.Length; i++)
            {
                var d = Place("Prefabs/Sandbox/TargetDummy", f.At(staticOffsets[i].x, staticOffsets[i].y),
                    f.YawOf(-90f), root.transform, "Static Dummy " + (i + 1));
                SetDisplayName(d, "Static Dummy " + (i + 1));
            }

            // Three patrolling dummies (ping-pong ±30 m along base-right).
            Vector2[] movingOffsets = { new Vector2(60f, 15f), new Vector2(72f, 35f),
                                        new Vector2(84f, 0f) };
            for (int i = 0; i < movingOffsets.Length; i++)
            {
                Vector2 c = movingOffsets[i];
                var d = Place("Prefabs/Sandbox/TargetDummy", f.At(c.x, c.y), f.YawOf(-90f),
                    root.transform, "Patrol Dummy " + (i + 1));
                SetDisplayName(d, "Patrol Dummy " + (i + 1));

                var points = Group("PatrolPoints_" + (i + 1), root.transform);
                var a = new GameObject("A");
                a.transform.SetParent(points.transform, true);
                a.transform.position = f.At(c.x - 30f, c.y, 0.2f);
                var b = new GameObject("B");
                b.transform.SetParent(points.transform, true);
                b.transform.position = f.At(c.x + 30f, c.y, 0.2f);
                var dummy = d.GetComponent<TargetDummy>();
                dummy.patrolPoints = new[] { a.transform, b.transform };
                dummy.patrolSpeed = 20f;
            }
            Forge.Ok("TargetDummies (3 static + 3 patrol)");
        }

        // =================================================================== waypoints

        // ============================================================ colour lineup

        /// <summary>Rows of the lineup grid — one per robot-pack character.</summary>
        static readonly string[] LineupChars =
            { "Exterminator", "Tactical", "Hunter", "UtilityBot" };

        /// <summary>
        /// Columns. The five colours every character ships come FIRST so they line up
        /// in shared columns — a faction colour is only usable if it exists on all
        /// three tier models, and the aligned columns make that obvious at a glance.
        /// The last four are single-character exclusives and are therefore NOT
        /// team-eligible; each gets its own column, so every row has holes.
        /// </summary>
        static readonly string[] LineupColors =
            { "Base", "BareMetal", "Black", "Blue", "Red", "Navy", "Arctic", "Purple", "White" };

        /// <summary>
        /// Parks every robot-pack colour variant on the Alpha base's LEFT flank.
        /// Placement constraints (do not move without re-checking these): the v2
        /// BunkerHall_A footprint is 96x64 centred on the frame origin, so |right|
        /// must exceed 48; the perimeter WallRing is r95, so the whole grid must stay
        /// inside that. Everything gameplay-ish — spawn points, vehicle pad, dummies
        /// — sits on the base RIGHT, which is why the left flank is free.
        /// </summary>
        static void BuildColourLineup()
        {
            if (!AssetDatabase.IsValidFolder(RobotPackDir.TrimEnd('/') + "/Prefabs"))
            {
                Debug.LogWarning("[SceneForge] Colour lineup skipped — " + RobotPackDir +
                                 "Prefabs not found (robot pack not imported).");
                return;
            }

            const float LineupRight = -75f;   // leftmost column; clears the 96-wide bunker
            const float LineupFwd = -16f;     // first row
            const float ColStep = 2.6f;
            const float RowStep = 4.5f;

            BaseFrame f = Frame(SiteA, SiteB);
            var root = Group("ColourLineup");
            int placed = 0;

            for (int row = 0; row < LineupChars.Length; row++)
            {
                string ch = LineupChars[row];
                for (int col = 0; col < LineupColors.Length; col++)
                {
                    string color = LineupColors[col];
                    string prefabName = ch + "_" + color;
                    var go = PlaceAsset(RobotPackDir + "Prefabs/" + prefabName + ".prefab",
                        f.At(LineupRight + col * ColStep, LineupFwd - row * RowStep),
                        f.YawOf(180f), root.transform);
                    if (go == null) continue;   // legitimate hole: variant doesn't exist

                    SetDisplayName(go, ch + " " + color);

                    // The lineup is scenery: it must never block a ski line, absorb a
                    // shot, or register on GroundProbe.
                    foreach (var c in go.GetComponentsInChildren<Collider>(true))
                        UnityEngine.Object.DestroyImmediate(c);

                    // Waypoint is this project's only in-world text mechanism
                    // (HudScreen.UpdateWaypoints projects and labels it).
                    var lbl = new GameObject("Label");
                    lbl.transform.SetParent(go.transform, false);
                    lbl.transform.localPosition = new Vector3(0f, 2.1f, 0f);
                    lbl.AddComponent<Waypoint>().label = ch + " " + color;
                    placed++;
                }
            }

            var find = new GameObject("Waypoint Colour Lineup");
            find.transform.SetParent(root.transform, false);
            find.transform.position = f.At(LineupRight + 4f * ColStep, LineupFwd - 1.5f * RowStep, 3f);
            find.AddComponent<Waypoint>().label = "Colour Lineup";

            Forge.Ok("ColourLineup (" + placed + " variants)");
        }

        static void BuildWaypoints()
        {
            var root = Group("Waypoints");
            (string label, Vector2 pos)[] wps =
            {
                ("Gale Station", SiteA),
                ("Forge Station", SiteB),
                ("Bowl", new Vector2(1600f, 1800f)),
                ("North Ridge", new Vector2(1200f, 2200f)),
                ("East Ridge", new Vector2(2800f, 2000f)),
            };
            foreach (var (label, pos) in wps)
            {
                var wp = Place("Prefabs/Sandbox/WaypointMarker", OnGround(pos.x, pos.y),
                    0f, root.transform, "Waypoint " + label);
                wp.GetComponent<Waypoint>().label = label;
            }
            Forge.Ok("Waypoints (5)");
        }

        // ==================================================================== vehicles

        static void SpawnVehicles()
        {
            var root = Group("Vehicles");
            SpawnFleet(Frame(SiteA, SiteB), Team.Alpha, root.transform);
            SpawnFleet(Frame(SiteB, SiteA), Team.Beta, root.transform);
            Forge.Ok("Vehicles (four-vehicle lineup at each base)");
        }

        static void SpawnFleet(BaseFrame f, Team team, Transform parent)
        {
            // The v2 bunker fills local X +/-48 and the perimeter wall sits at r95.
            // Park the fleet on the otherwise-clear left flank at X=-72: far enough
            // from the bunker for the R35 ramp, but still safely inside the wall.
            // All noses face outward (-local X), so varying local Z makes a genuine
            // side-by-side row and leaves every cockpit/ramp accessible from the base.
            Transform fleet = Group(team + " Fleet", parent).transform;
            ParkVehicle(f, team, fleet, "Vehicle_Sparrow", "Sparrow", -27f, 2f);
            ParkVehicle(f, team, fleet, "Vehicle_Shrike", "Shrike", -9f, 2f);
            ParkVehicle(f, team, fleet, "Vehicle_Havoc", "Havoc", 9f, 3f);
            ParkVehicle(f, team, fleet, "Vehicle_R35", "R35", 27f, 3.6f);
        }

        static void ParkVehicle(BaseFrame f, Team team, Transform parent,
            string prefabName, string displayName, float fwdOffset, float yOffset)
        {
            GameObject prefab = Resources.Load<GameObject>(
                "Prefabs/Vehicles/" + prefabName);
            bool networkRoot = prefab != null &&
                prefab.GetComponent<Unity.Netcode.NetworkObject>() != null;

            // NGO scene NetworkObjects must remain roots (parenting them under a
            // presentation-only fleet group invalidates their scene identity).
            // Their team-prefixed root names preserve the same logical grouping.
            GameObject vehicle = Place("Prefabs/Vehicles/" + prefabName,
                f.At(-72f, fwdOffset, yOffset), f.YawOf(-90f),
                networkRoot ? null : parent,
                networkRoot ? team + " " + displayName : displayName);
            SetTeam(vehicle, team);
            ApplyTeamMaterials(vehicle, team);
        }

        // ==================================================================== lighting

        /// <summary>
        /// The shipping sky. The forged procedural TarsiegeSky is the horizon
        /// (owner look call 2026-09-01 — the photographic mountain panorama is
        /// retired; M_MountainPanorama stays on disk, unbound, for reference).
        /// </summary>
        static Material SkyboxMaterial()
        {
            return AssetDatabase.LoadAssetAtPath<Material>("Assets/Settings/TarsiegeSky.mat");
        }

        static void ConfigureLighting()
        {
            // Skybox + environment are SCENE RenderSettings, so they only persist if written into
            // THIS scene before it saves. SetupUrp.CreateSkybox sets RenderSettings.skybox in
            // memory, but that write lands on whatever transient scene was open during SetupUrp and
            // is discarded when SceneForge rebuilds TarsiegeSandbox from an empty scene. The result
            // was invisible for the scene's whole life: an empty scene defaults to Unity's built-in
            // procedural skybox, which looks almost identical to the forged procedural TarsiegeSky —
            // so nobody noticed the scene never actually referenced our material until it became a
            // photographic HDRI and the built-in gradient showed through instead. This is the
            // wipe-rule fix: the forge that owns the scene assigns the environment.
            var sky = SkyboxMaterial();
            if (sky != null)
            {
                RenderSettings.skybox = sky;
                RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Skybox;
                RenderSettings.ambientIntensity = 1f;
                RenderSettings.defaultReflectionMode =
                    UnityEngine.Rendering.DefaultReflectionMode.Skybox;
                // Built-in fog stays OFF — TarsiegeAtmosphereFeature owns the height fog; running
                // both doubles the haze (same reason UrpSetup.CreateSkybox sets it).
                RenderSettings.fog = false;
                DynamicGI.UpdateEnvironment();
                Forge.Ok("RenderSettings.skybox → " + sky.name);
            }
            else
            {
                Debug.LogWarning("[SceneForge] TarsiegeSky.mat not found — scene keeps the built-in " +
                                 "skybox. Run SetupUrp before ForgeScene.");
            }

            try
            {
                var ls = new LightingSettings
                {
                    name = "TarsiegeLighting",
                    bakedGI = false,
                    realtimeGI = false,
                };
                Forge.CreateAsset(ls, "Assets/Settings/TarsiegeLighting.lighting");
                Lightmapping.lightingSettings = ls;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[SceneForge] LightingSettings assignment skipped: " + e.Message);
            }
        }

        // ================================================================== validation

        static void Validate()
        {
            var failures = new List<string>();

            var turrets = UnityEngine.Object.FindObjectsByType<BaseTurret>(
                FindObjectsInactive.Include);
            foreach (var t in turrets)
            {
                if (t.barrel == null) failures.Add("Turret '" + t.name + "' has no barrel def");
                if (t.muzzle == null) failures.Add("Turret '" + t.name + "' has no muzzle");
                if (t.yawPivot == null || t.pitchPivot == null)
                    failures.Add("Turret '" + t.name + "' missing pivots");
            }

            int alphaGens = 0, betaGens = 0;
            foreach (var g in UnityEngine.Object.FindObjectsByType<Generator>(
                         FindObjectsInactive.Include))
            {
                var h = g.GetComponent<Health>();
                if (h == null) { failures.Add("Generator '" + g.name + "' missing Health"); continue; }
                if (h.team == Team.Alpha) alphaGens++;
                else if (h.team == Team.Beta) betaGens++;
                else failures.Add("Generator '" + g.name + "' has neutral team");
            }
            // Exactly one per base (PlaceGenerator). A second would be a silent duplicate
            // placement, and zero means the hall lost its anchors — both are failures.
            if (alphaGens != 1) failures.Add("Expected exactly 1 Alpha generator, found " + alphaGens);
            if (betaGens != 1) failures.Add("Expected exactly 1 Beta generator, found " + betaGens);

            foreach (var p in UnityEngine.Object.FindObjectsByType<PoweredObject>(
                         FindObjectsInactive.Include))
                if (p.team == Team.Neutral)
                    failures.Add("PoweredObject '" + p.name + "' left neutral (would never power down)");

            var course = UnityEngine.Object.FindAnyObjectByType<PracticeCourse>();
            if (course == null) failures.Add("PracticeCourse missing");
            else if (course.gates == null || course.gates.Length == 0)
                failures.Add("PracticeCourse.gates empty");

            // Spawn markers, per team. Counting the total was not enough: the scene passed
            // this check for its whole life with four markers that were all Alpha, so every
            // Beta spawn silently resolved to SpawnAllocator.FallbackPosition at the world
            // origin. A per-team assertion is what would have caught it.
            var allSpawns = UnityEngine.Object.FindObjectsByType<SpawnPoint>(
                FindObjectsInactive.Include);
            int spawnPoints = allSpawns.Length;
            foreach (Team t in new[] { Team.Alpha, Team.Beta })
            {
                var ordinals = new HashSet<int>();
                int count = 0;
                bool duplicateOrdinal = false;
                foreach (SpawnPoint sp in allSpawns)
                {
                    if (sp.team != t) continue;
                    count++;
                    if (!ordinals.Add(sp.ordinal)) duplicateOrdinal = true;
                }

                if (count < 2)
                    failures.Add($"Expected ≥2 {t} spawn points, found {count}");
                if (duplicateOrdinal)
                    failures.Add($"{t} spawn points carry duplicate ordinals — SpawnAllocator "
                                 + "orders by ordinal, so ties break on position instead (§C6)");
            }
            if (spawnPoints < 4) failures.Add("Expected ≥4 spawn points, found " + spawnPoints);

            if (UnityEngine.Object.FindAnyObjectByType<Terrain>() == null)
                failures.Add("Terrain missing");
            if (UnityEngine.Object.FindAnyObjectByType<RespawnManager>() == null)
                failures.Add("RespawnManager missing");
            if (UnityEngine.Object.FindAnyObjectByType<UIRouter>() == null)
                failures.Add("UIRouter missing");
            if (UnityEngine.Object.FindAnyObjectByType<CinemachineBrain>() == null)
                failures.Add("CinemachineBrain missing");

            // Wave-2 feature systems.
            if (UnityEngine.Object.FindAnyObjectByType<TimeOfDaySystem>() == null)
                failures.Add("TimeOfDaySystem missing");
            if (UnityEngine.Object.FindAnyObjectByType<WorldEventScheduler>() == null)
                failures.Add("WorldEventScheduler missing");
            var patrolEvent = UnityEngine.Object.FindAnyObjectByType<PatrolWaveEvent>();
            if (patrolEvent == null || patrolEvent.patrolRoute == null ||
                patrolEvent.patrolRoute.Length == 0)
                failures.Add("PatrolWaveEvent.patrolRoute empty");
            if (UnityEngine.Object.FindAnyObjectByType<BaseAlarmSystem>() == null)
                failures.Add("BaseAlarmSystem missing");
            if (UnityEngine.Object.FindAnyObjectByType<MinimapSystem>() == null)
                failures.Add("MinimapSystem missing");
            if (UnityEngine.Object.FindAnyObjectByType<PingSystem>() == null)
                failures.Add("PingSystem missing");
            if (UnityEngine.Object.FindAnyObjectByType<SpotSystem>() == null)
                failures.Add("SpotSystem missing");
            if (UnityEngine.Object.FindAnyObjectByType<SpotHud>() == null)
                failures.Add("SpotHud missing");
            if (UnityEngine.Object.FindAnyObjectByType<SkiFlowFeedback>() == null)
                failures.Add("SkiFlowFeedback missing");
            if (UnityEngine.Object.FindAnyObjectByType<GhostRecorder>() == null)
                failures.Add("GhostRecorder missing");
            if (UnityEngine.Object.FindAnyObjectByType<ProgressionHooks>() == null)
                failures.Add("ProgressionHooks missing");
            if (UnityEngine.Object.FindAnyObjectByType<CompanionDroneManager>() == null)
                failures.Add("CompanionDroneManager missing");
            if (UnityEngine.Object.FindAnyObjectByType<SkiTrailController>() == null)
                failures.Add("SkiTrailController missing");
            if (UnityEngine.Object.FindAnyObjectByType<PhotoMode>() == null)
                failures.Add("PhotoMode missing");
            if (UnityEngine.Object.FindAnyObjectByType<SettingsScreen>() == null)
                failures.Add("SettingsScreen missing");
            if (UnityEngine.Object.FindAnyObjectByType<CommandMapScreen>() == null)
                failures.Add("CommandMapScreen missing");
            if (UnityEngine.Object.FindAnyObjectByType<MenuScreen>() == null)
                failures.Add("MenuScreen missing");
            if (UnityEngine.Object.FindAnyObjectByType<MultiplayerScreen>() == null)
                failures.Add("MultiplayerScreen missing");
            if (UnityEngine.Object.FindAnyObjectByType<CreditsScreen>() == null)
                failures.Add("CreditsScreen missing");

            // Credits data is REQUIRED: it is the attribution surface that ships inside the
            // build, and the working-tree licence files are all gitignored. The UI SKIN is
            // deliberately NOT validated — optional art must never fail the scene, matching
            // the AssetFetcher/CharacterFetch degradation precedent.
            if (Resources.Load<CreditsManifest>(TarsiegePaths.CreditsManifest) == null)
                failures.Add("CreditsManifest missing at Resources/" + TarsiegePaths.CreditsManifest
                             + " — run ForgeCredits");

            var session = UnityEngine.Object.FindAnyObjectByType<Unity.Netcode.NetworkManager>();
            if (session == null)
                failures.Add("NetworkManager missing");
            else if (session.transform.parent != null)
                failures.Add("NetworkManager must be a scene ROOT (it calls DontDestroyOnLoad)");
            else if (session.NetworkConfig.PlayerPrefab == null)
                failures.Add("NetworkConfig.PlayerPrefab unset — no client would spawn");
            if (UnityEngine.Object.FindAnyObjectByType<Tarsiege.Networking.NetworkSessionBridge>() == null)
                failures.Add("NetworkSessionBridge missing — MultiplayerScreen would stay unsupported");
            if (UnityEngine.Object.FindAnyObjectByType<Tarsiege.Networking.NetworkTraceRecorder>() == null)
                failures.Add("NetworkTraceRecorder missing — Phase A1 process evidence would be unavailable");
            if (UnityEngine.Object.FindAnyObjectByType<SkyDirector>() == null)
                failures.Add("SkyDirector missing");

            int dummies = UnityEngine.Object.FindObjectsByType<TargetDummy>(
                FindObjectsInactive.Include).Length;
            int waypoints = UnityEngine.Object.FindObjectsByType<Waypoint>(
                FindObjectsInactive.Include).Length;
            int seats = UnityEngine.Object.FindObjectsByType<VehicleSeat>(
                FindObjectsInactive.Include).Length;

            Debug.Log("[Forge] Scene summary: " + turrets.Length + " turrets, " +
                      (alphaGens + betaGens) + " generators (A" + alphaGens + "/B" + betaGens + "), " +
                      spawnPoints + " spawn points, " + dummies + " dummies, " + waypoints +
                      " waypoints, " + seats + " vehicle seats.");

            if (failures.Count > 0)
            {
                foreach (string f in failures)
                    Debug.LogError("[Forge] SCENE VALIDATION: " + f);
                throw new InvalidOperationException("[SceneForge] Validation failed with " +
                                                    failures.Count + " error(s).");
            }
            Forge.Ok("SceneForge validation");
        }

        static void AddToBuildSettings()
        {
            var scenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            foreach (var s in scenes)
                if (s.path == ScenePath)
                    return;
            scenes.Add(new EditorBuildSettingsScene(ScenePath, true));
            EditorBuildSettings.scenes = scenes.ToArray();
            Forge.Ok("EditorBuildSettings (+" + ScenePath + ")");
        }

        // =============================================================== spawn patch

        /// <summary>
        /// Replaces only the authored vehicle root in the current shipping scene.
        /// This is the narrow, non-destructive counterpart to <see cref="Run"/> for
        /// changing fleet parking without rebuilding terrain, bases, or dressing.
        /// </summary>
        internal static void PatchVehicleLineups()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath)
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

            _terrain = UnityEngine.Object.FindFirstObjectByType<Terrain>();
            if (_terrain == null)
                throw new InvalidOperationException(
                    "[SceneForge] PatchVehicleLineups requires the shipping terrain.");

            foreach (GameObject go in scene.GetRootGameObjects())
                if (go.name == "Vehicles" || go.GetComponent<VehicleRoot>() != null)
                {
                    UnityEngine.Object.DestroyImmediate(go);
                }

            SpawnVehicles();
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene, ScenePath))
                throw new InvalidOperationException("[SceneForge] Failed saving scene " + ScenePath);

            Tarsiege.Editor.MapInitialPopulationForge.Run();
            Forge.Ok("PatchVehicleLineups (4 Alpha + 4 Beta) → " + ScenePath);
        }

        /// <summary>
        /// Adds the missing spawn markers to an existing scene, in place.
        ///
        /// <see cref="Run"/> rebuilds the scene from an empty one, so it is the wrong tool
        /// when the saved scene carries work that is not yet reproducible from the forge.
        /// This is the narrow alternative: it adds Beta's markers (which never existed —
        /// the scene shipped with four markers, all Alpha, so every Beta spawn resolved to
        /// <see cref="SpawnAllocator.FallbackPosition"/>) and backfills ordinals on the
        /// Alpha markers that predate the field, and touches nothing else.
        ///
        /// Idempotent: a base that already has markers for its team is left alone apart
        /// from ordinal backfill, so running it twice is a no-op.
        /// </summary>
        internal static void PatchSpawnPoints()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath)
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

            int added = PatchBase(scene, "AlphaBase", Team.Alpha, SiteA, SiteB);
            added += PatchBase(scene, "BetaBase", Team.Beta, SiteB, SiteA);

            if (!EditorSceneManager.SaveScene(scene, ScenePath))
                throw new InvalidOperationException("[SceneForge] Failed saving scene " + ScenePath);

            Forge.Ok($"PatchSpawnPoints ({added} marker(s) added) → {ScenePath}");
        }

        static int PatchBase(Scene scene, string rootName, Team team, Vector2 site, Vector2 toward)
        {
            GameObject root = null;
            foreach (GameObject go in scene.GetRootGameObjects())
                if (go.name == rootName) { root = go; break; }

            if (root == null)
            {
                Debug.LogWarning($"[SceneForge] PatchSpawnPoints: no '{rootName}' in the scene — "
                                 + "skipping. Run ForgeScene to build it.");
                return 0;
            }

            var existing = new List<SpawnPoint>();
            foreach (SpawnPoint sp in root.GetComponentsInChildren<SpawnPoint>(true))
                if (sp.team == team) existing.Add(sp);

            if (existing.Count > 0)
            {
                // Backfill ordinals only. Sorting by authored position first keeps the
                // assignment stable across runs — never by sibling index, which is scene
                // order and not identity (§C8).
                existing.Sort((a, b) =>
                {
                    Vector3 pa = a.transform.position, pb = b.transform.position;
                    int byX = Mathf.RoundToInt(pa.x * 1000f).CompareTo(Mathf.RoundToInt(pb.x * 1000f));
                    return byX != 0
                        ? byX
                        : Mathf.RoundToInt(pa.z * 1000f).CompareTo(Mathf.RoundToInt(pb.z * 1000f));
                });
                for (int i = 0; i < existing.Count; i++)
                {
                    int ordinal = (int)team * 100 + i;
                    if (existing[i].ordinal == ordinal) continue;
                    existing[i].ordinal = ordinal;
                    EditorUtility.SetDirty(existing[i]);
                }
                Forge.Ok($"PatchSpawnPoints: {rootName} already has {existing.Count} "
                         + $"{team} marker(s); ordinals backfilled");
                return 0;
            }

            // Offsets mirror BuildBetaBase / BuildAlphaBase. Only the v2 layout is patched:
            // a scene old enough to be on the v1 kit should be re-forged, not patched.
            Vector2[] offsets = team == Team.Alpha
                ? new[] { new Vector2(46f, -26f), new Vector2(70f, -26f),
                          new Vector2(46f, -4f), new Vector2(70f, -4f) }
                : new[] { new Vector2(-20f, 52f), new Vector2(20f, 52f),
                          new Vector2(-20f, 64f), new Vector2(20f, 64f) };

            BuildSpawnPoints(Frame(site, toward), root.transform, team, offsets);
            EditorSceneManager.MarkSceneDirty(scene);
            Forge.Ok($"PatchSpawnPoints: {rootName} +{offsets.Length} {team} marker(s)");
            return offsets.Length;
        }
    }
}
