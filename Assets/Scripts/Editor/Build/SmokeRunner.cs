using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UIElements;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Non-playmode smoke gate (batchmode PlayMode is unreliable under HDRP): opens the
    /// sandbox scene and verifies every Resources load the runtime performs, plus core
    /// scene wiring. Logs [Smoke] lines; throws (→ exit 1 via Pipeline.Guard) on failure.
    /// </summary>
    internal static class SmokeRunner
    {
        const string ScenePath = "Assets/Scenes/TarsiegeSandbox.unity";

        // Scene-wide light budget. v3: two BunkerHalls × 12 + Bastion × 2 = 26
        // building lights (per-building cap lives in ArchitectureForge.
        // MaxLightsPerBuilding), plus ~6 of slack for the sun and scene lights.
        // Shadow-map budget is unchanged: 2 shadowed per hall + slack.
        const int MaxSceneLights = 32;
        const int MaxSceneShadowed = 6;

        static readonly List<string> Failures = new List<string>();

        internal static void Run()
        {
            Failures.Clear();

            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) == null)
                throw new InvalidOperationException("[Smoke] Scene missing at " + ScenePath +
                                                    " — run ForgeScene first.");
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            Ok("Scene opened: " + ScenePath);

            CheckSceneObjects();
            CheckResources();
            CheckMissingScripts();
            CheckArchitecture();
            CheckBaseComplex();
            CheckTheme();
            CheckNewResources();
            CheckArmorKits();
            CheckUiContent();

            if (Failures.Count > 0)
            {
                foreach (string f in Failures)
                    Debug.LogError("[Smoke] FAIL " + f);
                throw new InvalidOperationException("[Smoke] " + Failures.Count + " check(s) failed.");
            }
            Debug.Log("[Smoke] ALL CHECKS PASSED");
        }

        static void Ok(string message) => Debug.Log("[Smoke] OK " + message);

        static void Fail(string message) => Failures.Add(message);

        static void Check(bool condition, string label)
        {
            if (condition) Ok(label);
            else Fail(label);
        }

        // ======================================================================= scene

        static void CheckSceneObjects()
        {
            var terrain = UnityEngine.Object.FindAnyObjectByType<Terrain>();
            Check(terrain != null && terrain.terrainData != null, "Terrain present with TerrainData");

            int alphaGens = 0, betaGens = 0;
            foreach (var g in UnityEngine.Object.FindObjectsByType<Generator>(
                         FindObjectsInactive.Include))
            {
                var h = g.GetComponent<Health>();
                if (h == null) continue;
                if (h.team == Team.Alpha) alphaGens++;
                if (h.team == Team.Beta) betaGens++;
            }
            // One per base (SceneForge.PlaceGenerator). Exact, not a floor: a second
            // generator can only come from a duplicate placement, and that is the bug
            // this check is here to catch.
            Check(alphaGens == 1, "exactly 1 Alpha generator (found " + alphaGens + ")");
            Check(betaGens == 1, "exactly 1 Beta generator (found " + betaGens + ")");

            foreach (var t in UnityEngine.Object.FindObjectsByType<BaseTurret>(
                         FindObjectsInactive.Include))
            {
                if (t.barrel == null || t.barrel.projectile == null)
                    Fail("Turret '" + t.name + "' barrel/projectile unwired");
                if (t.muzzle == null)
                    Fail("Turret '" + t.name + "' muzzle unwired");
            }
            Ok("Turret wiring scanned");

            Check(UnityEngine.Object.FindAnyObjectByType<RespawnManager>() != null,
                "RespawnManager in scene");
            Check(UnityEngine.Object.FindAnyObjectByType<UIRouter>() != null, "UIRouter in scene");
            Check(UnityEngine.Object.FindAnyObjectByType<MenuScreen>() != null, "MenuScreen in scene");
            Check(UnityEngine.Object.FindAnyObjectByType<MultiplayerScreen>() != null,
                "MultiplayerScreen in scene");
            Check(UnityEngine.Object.FindAnyObjectByType<CreditsScreen>() != null,
                "CreditsScreen in scene");
            Check(UnityEngine.Object.FindAnyObjectByType<ControlsScreen>() != null,
                "ControlsScreen in scene");
            Check(UnityEngine.Object.FindAnyObjectByType<DeathCamController>() != null,
                "DeathCamController in scene");
            Check(UnityEngine.Object.FindAnyObjectByType<MenuCinematicController>() != null,
                "MenuCinematicController in scene");

            // Both teams must be spawnable, with unique authored ordinals per team —
            // an all-Alpha scene was the regression the spawn workstream started from.
            var spawns = UnityEngine.Object.FindObjectsByType<SpawnPoint>(
                FindObjectsInactive.Include);
            int alphaSpawns = 0, betaSpawns = 0;
            var seenOrdinals = new System.Collections.Generic.HashSet<long>();
            bool ordinalsUnique = true;
            foreach (var sp in spawns)
            {
                if (sp.team == Team.Alpha) alphaSpawns++;
                else if (sp.team == Team.Beta) betaSpawns++;
                if (sp.ordinal != 0 &&
                    !seenOrdinals.Add(((long)sp.team << 32) | (uint)sp.ordinal))
                    ordinalsUnique = false;
            }
            Check(alphaSpawns >= 4, "≥4 Alpha spawn points (" + alphaSpawns + ")");
            Check(betaSpawns >= 4, "≥4 Beta spawn points (" + betaSpawns + ")");
            Check(ordinalsUnique, "spawn ordinals unique per team");

            var course = UnityEngine.Object.FindAnyObjectByType<PracticeCourse>();
            Check(course != null && course.gates != null && course.gates.Length == 6,
                "PracticeCourse with 6 gates");
        }

        // =================================================================== resources

        /// <summary>
        /// Attribution and skin. Credits are a hard failure — they carry the CC-BY notice
        /// into the shipped build, and every licence file in the working tree is gitignored.
        /// The skin is a warning only: absent art is a supported look, matching how the
        /// character prefabs degrade when CharacterFetch has not run.
        /// </summary>
        static void CheckUiContent()
        {
            var credits = Resources.Load<CreditsManifest>(TarsiegePaths.CreditsManifest);
            if (credits == null)
            {
                Fail("CreditsManifest at Resources/" + TarsiegePaths.CreditsManifest
                     + " — run ForgeCredits");
                return;
            }
            Ok("CreditsManifest with " + credits.entries.Length + " entries");

            // A half-filled row ships a credits screen that lies about a licence.
            foreach (var e in credits.entries)
            {
                if (string.IsNullOrEmpty(e.author)) Fail("Credits entry '" + e.id + "' has no author");
                if (string.IsNullOrEmpty(e.license)) Fail("Credits entry '" + e.id + "' has no licence");
                if (e.requiresAttribution && string.IsNullOrEmpty(e.attribution))
                    Fail("Credits entry '" + e.id + "' requires attribution but carries none");
            }

            var skin = Resources.Load<UiSkinManifest>(TarsiegePaths.UiSkinManifest);
            if (skin == null || !skin.available)
                Debug.LogWarning("[Smoke] UI skin absent — procedural Styles fallback in effect "
                                 + "(non-fatal). See THIRD_PARTY.md to install the SunGraphica source.");
            else
                Ok("UI skin manifest (" + skin.entries.Length + " entries)");
        }

        static void CheckResources()
        {
            // Armors — asset name is the loadout key.
            foreach (string armor in new[] { "Light", "Medium", "Heavy" })
                Check(Resources.Load<ArmorDefinition>(TarsiegePaths.ArmorDir + armor) != null,
                    "Armor def '" + armor + "'");

            // Weapons (player + vehicle).
            string[] weapons =
            {
                "Spinfusor", "Chaingun", "Blaster", "Plasma", "GrenadeLauncher", "LaserRifle",
                "Mortar", "MissileLauncher", "Elf", "Shocklance", "HandGrenade", "Mine",
                "RepairTool", "TargetingLaser", "VehicleBlaster", "HavocBomb"
            };
            foreach (string w in weapons)
                Check(Resources.Load<WeaponDefinition>(TarsiegePaths.WeaponDir + w) != null,
                    "Weapon def '" + w + "'");

            // Packs.
            string[] packs =
            {
                "EnergyPack", "ShieldPack", "RepairPack", "AmmoPack", "JammerPack", "CloakPack",
                "DeployInvStation", "DeployTurret", "DeployPulseSensor", "DeployMotionSensor",
                "SatchelPack"
            };
            foreach (string p in packs)
                Check(Resources.Load<PackDefinition>(TarsiegePaths.PackDir + p) != null,
                    "Pack def '" + p + "'");

            foreach (string tier in new[] { "Performance", "High", "Showcase" })
            {
                var profile = Resources.Load<VisualQualityProfile>(
                    "Data/Presentation/VisualQuality_" + tier);
                Check(profile != null && profile.pipelineAsset != null,
                    "Visual quality '" + tier + "' has its URP pipeline asset");
            }

            // Turret barrels + their projectile prefabs.
            foreach (string b in new[] { "AABarrel", "PlasmaBarrel", "MortarBarrel",
                                         "MissileBarrel", "ClampBarrel" })
            {
                var barrel = Resources.Load<TurretBarrelDef>(TarsiegePaths.TurretDir + b);
                if (barrel == null) { Fail("Barrel def '" + b + "'"); continue; }
                if (barrel.projectile == null) { Fail("Barrel '" + b + "' projectile null"); continue; }
                Check(Resources.Load<GameObject>(TarsiegePaths.ProjectilePrefabDir +
                                                 barrel.projectile.projectilePrefabName) != null,
                    "Barrel '" + b + "' → projectile prefab '" +
                    barrel.projectile.projectilePrefabName + "'");
            }

            // Vehicles: def + prefab chain used by VehicleStation.SpawnVehicle.
            foreach (string v in new[] { "Shrike", "Havoc" })
            {
                var def = Resources.Load<VehicleDefinition>(TarsiegePaths.VehicleDir + v);
                if (def == null) { Fail("Vehicle def '" + v + "'"); continue; }
                Check(Resources.Load<GameObject>(TarsiegePaths.VehiclePrefabDir + def.prefabName) != null,
                    "Vehicle '" + v + "' prefab '" + def.prefabName + "'");
            }

            // Player rig — RespawnManager expectations.
            var player = Resources.Load<GameObject>(TarsiegePaths.PlayerPrefabDir + "Player");
            if (player == null)
            {
                Fail("Player prefab at " + TarsiegePaths.PlayerPrefabDir + "Player");
            }
            else
            {
                Ok("Player prefab");
                var health = player.GetComponent<Health>();
                Check(health != null && !health.destroyOnDeath,
                    "Player Health.destroyOnDeath == false");
                var avatar = player.GetComponent<PlayerAvatar>();
                Check(avatar != null && avatar.cameraRig != null, "PlayerAvatar.cameraRig wired");
                var wc = player.GetComponent<WeaponController>();
                Check(wc != null && wc.muzzle != null, "WeaponController.muzzle wired");
                Check(player.GetComponent<PlayerMotor>() != null &&
                      player.GetComponent<CharacterController>() != null,
                    "Player motor + controller");

                // SpawnAllocator sizes its clearance capsule from constants that mirror
                // this controller. A duplicated constant that drifts is a §C8 content
                // hazard, so it is asserted rather than commented.
                var cc = player.GetComponent<CharacterController>();
                Check(cc != null &&
                      Mathf.Approximately(cc.radius, SpawnAllocator.BodyRadius) &&
                      Mathf.Approximately(cc.height, SpawnAllocator.BodyHeight),
                    $"SpawnAllocator capsule matches player controller "
                    + $"(r={SpawnAllocator.BodyRadius}, h={SpawnAllocator.BodyHeight})");
            }

            // UI panel settings.
            Check(Resources.Load<PanelSettings>(TarsiegePaths.PanelSettings) != null,
                "PanelSettings at " + TarsiegePaths.PanelSettings);

            // FX names hardcoded in runtime code.
            foreach (string fx in new[] { "FX_Explosion_S", "FX_Explosion_M", "FX_Explosion_L",
                                          "FX_Sparks", "FX_Tracer", "FX_Impact", "Flare",
                                          "FX_MuzzleFlash" })
                Check(Resources.Load<GameObject>(TarsiegePaths.FxPrefabDir + fx) != null,
                    "FX prefab '" + fx + "'");

            // Deployables referenced by packs/mine.
            foreach (string dep in new[] { "Dep_InvStation", "Dep_Turret", "Dep_PulseSensor",
                                           "Dep_MotionSensor", "Dep_Satchel", "Dep_Mine" })
                Check(Resources.Load<GameObject>(TarsiegePaths.DeployablePrefabDir + dep) != null,
                    "Deployable prefab '" + dep + "'");
        }

        static void CheckMissingScripts()
        {
            int missing = 0;
            foreach (Transform transform in UnityEngine.Object.FindObjectsByType<Transform>(
                         FindObjectsInactive.Include))
            {
                int count = GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(
                    transform.gameObject);
                if (count == 0) continue;
                missing += count;
                Fail($"Scene object '{transform.name}' has {count} missing script(s)");
            }

            foreach (string guid in AssetDatabase.FindAssets("t:Prefab",
                         new[] { "Assets/Resources" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (prefab == null) continue;
                foreach (Transform transform in prefab.GetComponentsInChildren<Transform>(true))
                {
                    int count = GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(
                        transform.gameObject);
                    if (count == 0) continue;
                    missing += count;
                    Fail($"Resource prefab '{path}' object '{transform.name}' has " +
                         $"{count} missing script(s)");
                }
            }

            Check(missing == 0, "No missing scripts in the build scene or Resources prefabs");
        }

        // ================================================================ architecture

        /// <summary>
        /// v3 enterable-building checks: capsule traversal outside → vehicle door →
        /// corridor → generator hall → west flank door → interior ramp → mezzanine
        /// → armory (+ side-room spur), Shrike door clearance, and
        /// the per-building / scene-wide light budgets. Waypoints come from
        /// ArchitectureForge (single source of truth) transformed through the placed
        /// building instance, so SceneForge layout changes never desync this test.
        /// </summary>
        static void CheckArchitecture()
        {
            foreach (string prefab in new[] { "BunkerHall_A", "BunkerHall_B", "Bastion_B" })
                Check(AssetDatabase.LoadAssetAtPath<GameObject>(
                          "Assets/Prefabs/Buildings/" + prefab + ".prefab") != null,
                    "Building prefab '" + prefab + "'");
            Check(Resources.Load<GameObject>(TarsiegePaths.BasePrefabDir + "ForceField_Large") != null,
                "ForceField_Large prefab");

            var powered = UnityEngine.Object.FindObjectsByType<PoweredObject>(
                FindObjectsInactive.Include);
            var buildings = new List<PoweredObject>();
            PoweredObject alphaHall = null;
            foreach (var p in powered)
            {
                // Match by source prefab, not instance name — SceneForge renames
                // placed buildings ("Alpha Bunker" etc.).
                var src = PrefabUtility.GetCorrespondingObjectFromSource(p.gameObject);
                string srcName = src != null ? src.name : p.name;
                bool isHall = srcName.StartsWith("BunkerHall");
                if (!isHall && !srcName.StartsWith("Bastion")) continue;
                buildings.Add(p);
                if (isHall && (alphaHall == null || p.team == Team.Alpha))
                    if (alphaHall == null || alphaHall.team != Team.Alpha)
                        alphaHall = p;
            }
            if (alphaHall == null)
            {
                Fail("BunkerHall building instance in scene (traversal + door checks skipped)");
                return;
            }
            Ok("Buildings in scene: " + buildings.Count + " (traversing '" + alphaHall.name + "')");

            Physics.SyncTransforms();
            Transform bt = alphaHall.transform;
            // Default | Terrain | BaseObject — the ForceField layer is deliberately
            // excluded (the powered door field legitimately blocks hostiles).
            int mask = (1 << 0) | (1 << GameLayers.Terrain) | (1 << GameLayers.BaseObject);

            CastChain("Traversal", bt, ArchitectureForge.TraversalMainLocal);
            CastChain("SideRoom", bt, ArchitectureForge.TraversalSideLocal);
            CastChain("CommandTower", bt, ArchitectureForge.TowerTraversalLocal);

            // Shrike clearance through the 10×6 m vehicle door (wing collider 8.2 m).
            Vector3 door = bt.TransformPoint(ArchitectureForge.VehicleDoorLocal);
            bool doorBlocked = Physics.CheckBox(door + Vector3.up * 3f,
                ArchitectureForge.VehicleDoorClearHalfExtents, bt.rotation, mask,
                QueryTriggerInteraction.Ignore);
            Check(!doorBlocked, "Shrike clearance box through the vehicle door");

            // Reusable VehicleStation bay: authored as roof + two side walls with
            // local +/-Z open. Verify both the prefab wiring and a widest-vehicle
            // volume travelling completely through the live scene instance.
            GameObject stationPrefab = Resources.Load<GameObject>(
                TarsiegePaths.BasePrefabDir + "VehicleStation");
            Check(stationPrefab != null, "VehicleStation prefab");
            if (stationPrefab != null)
            {
                Check(stationPrefab.transform.Find("VehicleBay/Shell") != null,
                    "VehicleStation drive-through bay shell");
                Check(stationPrefab.transform.Find("VehicleBay/BayRoofCollider") != null &&
                      stationPrefab.transform.Find("VehicleBay/BayWallLCollider") != null &&
                      stationPrefab.transform.Find("VehicleBay/BayWallRCollider") != null,
                    "VehicleStation bay roof + two side-wall collider contract");
                Check(stationPrefab.transform.Find("SpawnAnchor") != null,
                    "VehicleStation spawn anchor preserved");
            }

            var stations = UnityEngine.Object.FindObjectsByType<VehicleStation>(
                FindObjectsInactive.Include);
            Check(stations.Length >= 1, "VehicleStation scene instance");
            foreach (VehicleStation station in stations)
            {
                Transform st = station.transform;
                Vector3 start = st.TransformPoint(PrefabForge.VehicleBayTraverseStartLocal);
                Vector3 end = st.TransformPoint(PrefabForge.VehicleBayTraverseEndLocal);
                Vector3 delta = end - start;
                bool startBlocked = Physics.CheckBox(start,
                    PrefabForge.VehicleBayClearHalfExtents, st.rotation, mask,
                    QueryTriggerInteraction.Ignore);
                bool endBlocked = Physics.CheckBox(end,
                    PrefabForge.VehicleBayClearHalfExtents, st.rotation, mask,
                    QueryTriggerInteraction.Ignore);
                bool pathBlocked = Physics.BoxCast(start,
                    PrefabForge.VehicleBayClearHalfExtents, delta.normalized,
                    out RaycastHit bayHit, st.rotation, delta.magnitude, mask,
                    QueryTriggerInteraction.Ignore);
                Check(!startBlocked && !endBlocked && !pathBlocked,
                    "Open-ended widest-vehicle clearance through '" + station.name + "'" +
                    (pathBlocked ? " (hit " + bayHit.collider.name + ")" : ""));
            }

            // Generators actually sit inside the generator hall (local AABB).
            int gensInside = 0;
            foreach (var g in UnityEngine.Object.FindObjectsByType<Generator>(
                         FindObjectsInactive.Include))
            {
                Vector3 l = bt.InverseTransformPoint(g.transform.position);
                if (Mathf.Abs(l.x) <= 20f && l.z >= 4f && l.z <= 31.6f) gensInside++;
            }
            Check(gensInside >= 1, "the generator inside the '" + alphaHall.name +
                                   "' generator hall (found " + gensInside + ")");

            // Per-building light budget.
            foreach (var b in buildings)
            {
                var lights = b.GetComponentsInChildren<Light>(true);
                int shadowed = 0;
                foreach (var l in lights)
                    if (l.shadows != LightShadows.None) shadowed++;
                Check(lights.Length <= ArchitectureForge.MaxLightsPerBuilding &&
                      shadowed <= ArchitectureForge.MaxShadowedPerBuilding,
                    "Light budget on '" + b.name + "' (" + lights.Length + " lights / " +
                    shadowed + " shadowed, max " + ArchitectureForge.MaxLightsPerBuilding +
                    "/" + ArchitectureForge.MaxShadowedPerBuilding + ")");
            }

            // Scene-wide budget (see MaxSceneLights/MaxSceneShadowed above).
            // Counts LIVE lights only: a light authored disabled (vehicle engine lights,
            // the moon, lightning — all event-driven) costs the renderer nothing until its
            // driver enables it, and counting them made the budget unmeetable the moment
            // vehicles parked in the yards. The budget's intent is steady-state render
            // cost, and disabled-at-rest lights are burst cost owned by their drivers.
            var all = UnityEngine.Object.FindObjectsByType<Light>(
                FindObjectsInactive.Include);
            int allLive = 0, allShadowed = 0;
            foreach (var l in all)
            {
                if (!l.enabled || !l.gameObject.activeInHierarchy) continue;
                allLive++;
                if (l.shadows != LightShadows.None) allShadowed++;
            }
            Check(allLive <= MaxSceneLights && allShadowed <= MaxSceneShadowed,
                "Scene light budget (" + allLive + " live lights (" + all.Length +
                " total) / " + allShadowed + " shadowed, max " + MaxSceneLights +
                "/" + MaxSceneShadowed + ")");
        }

        /// <summary>
        /// Capsule mask for every traversal chain: Default | Terrain | BaseObject.
        ///
        /// InteriorSkiable (16) is deliberately EXCLUDED. The base complex's ski
        /// ribbons live on that layer, and a chain that rides them would be blocked by
        /// the very surface it is meant to follow. Excluding it turns the ski chain
        /// into the check that matters: it proves the STRUCTURE — portals, walls,
        /// slabs, parapets — leaves the circuit open, which is the failure a forge
        /// edit can actually introduce. ForceField is excluded for the older reason:
        /// a powered door field legitimately blocks hostiles.
        /// </summary>
        static int TraversalMask =>
            (1 << 0) | (1 << GameLayers.Terrain) | (1 << GameLayers.BaseObject)
            // InteriorSkiable was MISSING, which made every route surface invisible
            // to the traversal probes — the gate certified a circuit whose exit tube
            // was physically blocked by its own crossing leg (a live rider stopped
            // dead at local (58, 52) while this gate stayed green). The probes now
            // collide with the same surfaces the circuit rides.
            | (1 << GameLayers.InteriorSkiable);

        /// <summary>
        /// Names what actually blocked a traversal probe, with its layer and root.
        ///
        /// "waypoint 21 not clear" tells you a chain is wrong; it does not tell you
        /// whether the blocker is a wall you authored, a scattered rock, or the
        /// terrain itself — and those have completely different fixes. Guessing that
        /// distinction from coordinates alone costs a forge round trip each time.
        /// </summary>
        static string Blame(params Collider[] hits)
        {
            if (hits == null || hits.Length == 0) return string.Empty;
            var seen = new List<string>();
            foreach (Collider c in hits)
            {
                if (c == null) continue;
                string root = c.transform.root != null ? c.transform.root.name : "?";
                string entry = c.name + " [layer " + LayerMask.LayerToName(c.gameObject.layer) +
                               ", root " + root + "]";
                if (!seen.Contains(entry)) seen.Add(entry);
                if (seen.Count >= 3) break;
            }
            return seen.Count == 0 ? string.Empty : " — blocked by " + string.Join(", ", seen);
        }

        /// <summary>
        /// Capsule-casts a chain of building-local waypoints through a placed
        /// instance: every waypoint must be standable and every segment passable.
        /// </summary>
        static void CastChain(string label, Transform basis, Vector3[] localPoints)
        {
            if (basis == null || localPoints == null || localPoints.Length == 0)
            {
                Fail(label + " chain has no basis transform or no waypoints");
                return;
            }
            for (int i = 0; i < localPoints.Length; i++)
            {
                Vector3 w = basis.TransformPoint(localPoints[i]);
                Collider[] overlap = Physics.OverlapCapsule(w + Vector3.up * 0.55f,
                    w + Vector3.up * 1.55f, 0.45f, TraversalMask,
                    QueryTriggerInteraction.Ignore);
                Check(overlap.Length == 0, label + " waypoint " + i + " clear at " +
                    localPoints[i] + Blame(overlap));
                if (i == 0) continue;
                Vector3 prev = basis.TransformPoint(localPoints[i - 1]);
                Vector3 delta = w - prev;
                float dist = delta.magnitude;
                if (dist < 0.0001f) continue;
                bool hit = Physics.CapsuleCast(prev + Vector3.up * 0.55f,
                    prev + Vector3.up * 1.55f, 0.45f, delta / dist,
                    out RaycastHit blocker, dist, TraversalMask,
                    QueryTriggerInteraction.Ignore);
                Check(!hit, label + " segment " + (i - 1) + "→" + i + " passable" +
                    (hit ? Blame(blocker.collider) : string.Empty));
            }
        }

        /// <summary>
        /// Site C (BaseComplexForge). Two chains: the walkable circulation loop and
        /// the full ski circuit. Both come from the forge, so moving the site or
        /// re-cutting a room can never leave this gate testing stale coordinates.
        ///
        /// Also asserts the complex's own light budget. It is checked separately from
        /// the per-building budget above because the complex's cap is much tighter (4,
        /// zero shadowed) than a bunker hall's 12 — the scene already runs near
        /// MaxSceneLights and this site is emissive-lit by design.
        /// </summary>
        static void CheckBaseComplex()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(BaseComplexForge.PrefabPath);
            Check(prefab != null, "Base complex prefab '" + BaseComplexForge.PrefabName + "'");

            GameObject instance = null;
            foreach (Transform t in UnityEngine.Object.FindObjectsByType<Transform>(
                         FindObjectsInactive.Include))
            {
                var src = PrefabUtility.GetCorrespondingObjectFromSource(t.gameObject);
                bool fromComplex = src != null && src.name == BaseComplexForge.PrefabName;
                if (!fromComplex && t.name != BaseComplexForge.SceneInstanceName) continue;
                if (t.parent != null &&
                    PrefabUtility.GetCorrespondingObjectFromSource(t.parent.gameObject) != null)
                    continue;                       // a child of the instance, not the root
                instance = t.gameObject;
                break;
            }
            if (instance == null)
            {
                Fail("base complex instance '" + BaseComplexForge.SceneInstanceName +
                     "' in the scene (Site C traversal + ski circuit skipped)");
                return;
            }
            Ok("Base complex instance '" + instance.name + "'");

            Physics.SyncTransforms();
            CastChain("ComplexWalk", instance.transform,
                BaseComplexForge.TraversalComplexLocal);
            CastChain("ComplexSkiLoop", instance.transform,
                BaseComplexForge.TraversalSkiLoopLocal);

            var lights = instance.GetComponentsInChildren<Light>(true);
            int shadowed = 0;
            foreach (Light l in lights)
                if (l.shadows != LightShadows.None) shadowed++;
            Check(lights.Length <= BaseComplexForge.MaxComplexLights &&
                  shadowed <= BaseComplexForge.MaxComplexShadowed,
                "Base complex light budget (" + lights.Length + " lights / " + shadowed +
                " shadowed, max " + BaseComplexForge.MaxComplexLights + "/" +
                BaseComplexForge.MaxComplexShadowed + ")");

            // The ski surfaces must actually BE on layer 16: if this drifts back to
            // BaseObject the glue probe stops seeing them and the chains above still
            // pass, because they would then be blocked-free for a different reason.
            int skiColliders = 0;
            foreach (MeshCollider mc in instance.GetComponentsInChildren<MeshCollider>(true))
                if (mc.gameObject.layer == GameLayers.InteriorSkiable) skiColliders++;
            Check(skiColliders >= 8,
                "Base complex ski MeshColliders on layer InteriorSkiable (" +
                skiColliders + ", expected one per route)");
        }

        // ======================================================================= theme

        /// <summary>ProjectConfigurator now writes a real .tss theme — an empty
        /// ThemeStyleSheet collapses the whole HUD layout to zero height.</summary>
        static void CheckTheme()
        {
            var panel = Resources.Load<PanelSettings>(TarsiegePaths.PanelSettings);
            if (panel == null)
            {
                Fail("PanelSettings missing (theme check skipped)");
                return;
            }
            ThemeStyleSheet theme = panel.themeStyleSheet;
            Check(theme != null, "PanelSettings.themeStyleSheet assigned");
            if (theme == null) return;

            // Non-empty = has rules or imports. Serialized field names are version-
            // sensitive, so probe candidates and warn (not fail) if none resolve.
            var so = new SerializedObject(theme);
            bool found = false, nonEmpty = false;
            foreach (string prop in new[] { "m_Rules", "rules", "imports", "m_Imports",
                                            "m_ImportedStyleSheets" })
            {
                SerializedProperty p = so.FindProperty(prop);
                if (p == null || !p.isArray) continue;
                found = true;
                if (p.arraySize > 0) { nonEmpty = true; break; }
            }
            if (!found)
                Debug.LogWarning("[Smoke] ThemeStyleSheet serialized layout unrecognized; " +
                                 "cannot verify non-empty (non-fatal).");
            else
                Check(nonEmpty, "ThemeStyleSheet non-empty (rules/imports present)");
        }

        // =============================================================== v2 resources

        /// <summary>New v2 assets wired by parallel forges: world-event prefabs,
        /// ghost material, event audio, character visuals (warn-only).</summary>
        /// <summary>
        /// Armor kits: every forged mesh + the plate material exist; the character
        /// body prefab carries the ArmorSocket_*/ARM_* hierarchy with Medium active;
        /// the Player prefab has the runtime controller. Character prefab absence is
        /// warn-only (capsule-fallback convention).
        /// </summary>
        static void CheckArmorKits()
        {
            if (!ArmorKitForge.Enabled)
            {
                Debug.Log("[Smoke] Armor kits soft-disabled — socket/holder/controller " +
                          "checks skipped (meshes/material still verified below).");
            }

            foreach (var piece in ArmorKitForge.Pieces)
                Check(AssetDatabase.LoadAssetAtPath<Mesh>(
                          "Assets/Meshes/" + piece.Mesh + ".asset") != null,
                    "Armor mesh '" + piece.Mesh + "'");
            Check(AssetDatabase.LoadAssetAtPath<Material>(
                      "Assets/Materials/M_ArmorPlate.mat") != null, "M_ArmorPlate material");

            var body = Resources.Load<GameObject>("Prefabs/Character/TerraformerBody_3P");
            if (body == null)
            {
                Debug.LogWarning("[Smoke] TerraformerBody_3P missing — armor socket " +
                                 "checks skipped (capsule fallback).");
            }
            else if (!ArmorKitForge.Enabled)
            {
                // Disabled: Attach() no-ops, so the prefab correctly has zero sockets.
            }
            else
            {
                int sockets = 0, holders = 0, mediumActive = 0, otherActive = 0;
                foreach (var t in body.GetComponentsInChildren<Transform>(true))
                {
                    if (t.name.StartsWith("ArmorSocket_", StringComparison.Ordinal)) sockets++;
                    if (!t.name.StartsWith("ARM_", StringComparison.Ordinal)) continue;
                    holders++;
                    if (t.GetComponentsInChildren<Renderer>(true).Length == 0)
                        Fail("Armor holder '" + t.name + "' has no renderers");
                    if (t.gameObject.activeSelf)
                    {
                        if (t.name == "ARM_Medium") mediumActive++;
                        else otherActive++;
                    }
                }
                Check(sockets >= 6, "≥6 armor sockets on body prefab (found " + sockets + ")");
                Check(holders >= sockets * 2,
                    "armor holders populated (" + holders + " across " + sockets + " sockets)");
                Check(mediumActive > 0 && otherActive == 0,
                    "ARM_Medium default active, others inactive (" +
                    mediumActive + "/" + otherActive + ")");
            }

            if (ArmorKitForge.Enabled)
            {
                var player = Resources.Load<GameObject>(TarsiegePaths.PlayerPrefabDir + "Player");
                Check(player != null && player.GetComponent<ArmorVisualController>() != null,
                    "Player prefab has ArmorVisualController");
            }
        }

        static void CheckNewResources()
        {
            // Gameplay prefabs — probe the canonical dir plus existing prefab dirs so
            // a path choice by the wiring agent downgrades to a note, not a failure.
            string[] prefabDirs =
            {
                "Prefabs/Gameplay/", TarsiegePaths.SandboxPrefabDir,
                TarsiegePaths.BasePrefabDir, TarsiegePaths.DeployablePrefabDir,
                TarsiegePaths.FxPrefabDir,
            };
            foreach (string prefab in new[] { "SupplyCrate", "Drone" })
            {
                string foundIn = null;
                foreach (string dir in prefabDirs)
                    if (Resources.Load<GameObject>(dir + prefab) != null) { foundIn = dir; break; }
                if (foundIn == null)
                    Fail("Gameplay prefab '" + prefab + "' (probed " +
                         string.Join(", ", prefabDirs) + ")");
                else
                    Ok("Gameplay prefab '" + prefab + "' at Resources/" + foundIn +
                       (foundIn == "Prefabs/Gameplay/" ? "" : " (non-canonical path)"));
            }

            Check(AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/M_Ghost.mat") != null,
                "Material M_Ghost");

            foreach (string clip in new[] { "alarm_klaxon", "drone_hum", "ping_blip",
                                            "xp_chime", "thunder_distant", "meteor_rumble" })
                Check(AssetDatabase.LoadAssetAtPath<AudioClip>(
                          "Assets/Audio/Generated/" + clip + ".wav") != null,
                    "Audio clip '" + clip + "'");

            // Character visuals degrade gracefully to the capsule — warn, never fail.
            foreach (string ch in new[] { "TerraformerBody_3P", "TerraformerArms_1P" })
            {
                if (Resources.Load<GameObject>("Prefabs/Character/" + ch) != null)
                    Ok("Character prefab '" + ch + "'");
                else
                    Debug.LogWarning("[Smoke] Character prefab '" + ch + "' missing at " +
                                     "Resources/Prefabs/Character/ — capsule fallback in effect " +
                                     "(non-fatal).");
            }
        }
    }
}
