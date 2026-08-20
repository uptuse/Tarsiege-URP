using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Wires the CGPitbull ship packs into the vehicle fleet. Existing vehicles
    /// (Shrike, Havoc) keep their forged physics/colliders/seats/muzzles and only
    /// swap their visual children for the imported ship prefabs; two NEW vehicles
    /// (Sparrow fighter, R35 dropship) are cloned from the Shrike rig with their
    /// own tuned VehicleDefinitions, which makes them appear automatically in the
    /// VehicleStation menu (it Resources.LoadAll's every definition).
    ///
    /// The imported packs' materials are already URP (Lit / Autodesk Interactive
    /// via the batch converter). Ship visuals are auto-scaled so their longest
    /// horizontal axis matches the rig's target length, yawed to +Z if the mesh
    /// is authored along X.
    ///
    /// Idempotent: visual children are rebuilt under "ShipVisual" each run; cloned
    /// prefabs and definitions are overwritten in place.
    /// </summary>
    internal static class ShipVisualForge
    {
        const string VehicleDir = "Assets/Resources/Prefabs/Vehicles/";
        const string DefDir = "Assets/Resources/Data/Vehicles/";

        class Job
        {
            public string vehicle;      // Vehicle_* prefab name (existing or clone target)
            public string cloneOf;      // null = modify existing; else source rig to clone
            public string shipPrefab;   // imported pack prefab path
            public float targetLength;  // meters along +Z after scaling
            public float lift;          // extra Y offset for belly clearance
            // definition for NEW vehicles (null = keep existing def)
            public string defName;
            public string displayName;
            public Action<Tarsiege.VehicleDefinition> tune;
        }

        static readonly Job[] Jobs =
        {
            new Job { vehicle = "Vehicle_Shrike",
                shipPrefab = "Assets/SF_Fighter/SF_Free-Fighter.prefab",
                targetLength = 8.5f, lift = 0.1f },
            new Job { vehicle = "Vehicle_Havoc",
                shipPrefab = "Assets/F3_Corvette/Prefabs/F3_Grey Variant.prefab",
                targetLength = 15f, lift = 0.2f },
            new Job { vehicle = "Vehicle_Sparrow", cloneOf = "Vehicle_Shrike",
                shipPrefab = "Assets/Sparrow_Fighter/Prefabs/Sparrow_blue Variant.prefab",
                targetLength = 7.5f, lift = 0.1f,
                defName = "Sparrow", displayName = "Sparrow",
                tune = d => { d.locomotionMode = Tarsiege.VehicleLocomotionMode.GroundSkimmer;
                              d.maxSpeed = 125f; d.boostMaxSpeed = 165f; d.thrustAccel = 55f;
                              d.boostAccel = 90f; d.maxHealth = 150f; d.mass = 450f;
                              d.strafeFactor = 0.78f; d.pitchYawSpeed = 160f; d.maxBank = 0f;
                              d.vertUpAccel = 0f; d.vertDownAccel = 0f;
                              d.crashMinSpeed = 8f; d.crashDamageK = 0.07f;
                              d.flares = 4; d.flareCooldown = 1.6f;
                              d.explosionDamage = 85f; d.explosionRadius = 6f; } },
            new Job { vehicle = "Vehicle_R35", cloneOf = "Vehicle_Shrike",
                shipPrefab = "Assets/R35/Dropship_R35.prefab",
                targetLength = 18f, lift = 0.45f,
                defName = "R35", displayName = "Dropship R35",
                tune = d => { d.maxSpeed = 60f; d.boostMaxSpeed = 80f; d.thrustAccel = 22f;
                              d.boostAccel = 38f; d.boostEnergyPerSecond = 30f;
                              d.maxHealth = 1100f; d.mass = 3400f; d.pitchYawSpeed = 65f;
                              d.strafeFactor = 0.35f; d.vertUpAccel = 18f;
                              d.vertDownAccel = 14f; d.maxBank = 35f;
                              d.energyCapacity = 120f; d.energyRegen = 18f;
                              d.flares = 10; d.flareCooldown = 1.8f;
                              d.crashMinSpeed = 16f; d.crashDamageK = 0.022f;
                              d.explosionDamage = 220f; d.explosionRadius = 14f; } },
        };

        internal static void Run()
        {
            var newPrefabs = new List<GameObject>();
            foreach (Job j in Jobs)
            {
                string path = VehicleDir + j.vehicle + ".prefab";
                if (j.cloneOf != null)
                {
                    string srcPath = VehicleDir + j.cloneOf + ".prefab";
                    if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null &&
                        !AssetDatabase.CopyAsset(srcPath, path))
                        throw new InvalidOperationException("[ShipVisualForge] clone failed " + path);
                }
                SwapVisual(path, j);
                if (j.defName != null) ForgeDefinition(j, path);
                if (j.vehicle == "Vehicle_R35") ConfigureR35Dropship(path);
                if (j.cloneOf != null)
                {
                    var pf = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                    if (pf != null) newPrefabs.Add(pf);
                }
            }
            // Identity BEFORE registration, and both only for prefabs the §C11 ledger
            // declares. Registering without a NetworkObject is what produced the
            // "invalid network prefab" drops for Vehicle_R35 / Vehicle_Sparrow: the
            // clone source (Vehicle_Shrike) has no NetworkObject to inherit, and
            // AssetDatabase.CopyAsset above only runs the first time, so a clone never
            // picks up components added to the donor afterwards either.
            foreach (var pf in newPrefabs) NetworkIdentityForge.EnsureDeclared(pf);
            AssetDatabase.SaveAssets();
            Forge.Ok("ShipVisualForge: " + Jobs.Length + " vehicles wired");
        }

        static void SwapVisual(string prefabPath, Job j)
        {
            var ship = AssetDatabase.LoadAssetAtPath<GameObject>(j.shipPrefab);
            if (ship == null)
            {
                Debug.LogWarning("[ShipVisualForge] missing ship prefab " + j.shipPrefab);
                return;
            }
            GameObject root = PrefabUtility.LoadPrefabContents(prefabPath);
            try
            {
                // Remove previous swap and the forged placeholder visuals (mesh
                // children only — colliders live on their own Box children).
                var kill = new List<GameObject>();
                foreach (Transform c in root.transform)
                    if (c.name == "ShipVisual" || c.name == "Hull" ||
                        c.name == "Cockpit" || c.name == "Canopy")
                        kill.Add(c.gameObject);
                foreach (var k in kill) UnityEngine.Object.DestroyImmediate(k);

                var visual = (GameObject)PrefabUtility.InstantiatePrefab(ship);
                PrefabUtility.UnpackPrefabInstance(visual, PrefabUnpackMode.Completely,
                    InteractionMode.AutomatedAction);
                visual.name = "ShipVisual";
                visual.transform.SetParent(root.transform, false);
                visual.transform.localPosition = Vector3.zero;
                visual.transform.localRotation = Quaternion.identity;
                visual.transform.localScale = Vector3.one;

                Bounds b = RenderBounds(visual);
                // Ships authored along X get yawed to the rig's +Z forward.
                if (b.size.x > b.size.z * 1.15f)
                {
                    visual.transform.localRotation = Quaternion.Euler(0f, 90f, 0f);
                    b = RenderBounds(visual);
                }
                float length = Mathf.Max(b.size.z, 0.01f);
                float s = j.targetLength / length;
                visual.transform.localScale = Vector3.one * s;
                b = RenderBounds(visual);
                // Center on the rig, belly slightly above the collider floor.
                Vector3 delta = root.transform.position - b.center;
                visual.transform.localPosition += new Vector3(delta.x, delta.y + j.lift, delta.z);

                foreach (var tr in visual.GetComponentsInChildren<Transform>(true))
                    tr.gameObject.layer = root.layer;
                // Visuals must not add colliders or their own rigidbodies.
                foreach (var col in visual.GetComponentsInChildren<Collider>(true))
                    UnityEngine.Object.DestroyImmediate(col);
                foreach (var rb in visual.GetComponentsInChildren<Rigidbody>(true))
                    UnityEngine.Object.DestroyImmediate(rb);
                foreach (var anim in visual.GetComponentsInChildren<Animator>(true))
                    anim.enabled = false;

                PrefabUtility.SaveAsPrefabAsset(root, prefabPath, out bool ok);
                if (!ok) Debug.LogWarning("[ShipVisualForge] save failed " + prefabPath);
                else Forge.Ok(prefabPath + " <- " + System.IO.Path.GetFileName(j.shipPrefab)
                              + " (scale " + s.ToString("F2") + ")");
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        static Bounds RenderBounds(GameObject go)
        {
            var rs = go.GetComponentsInChildren<Renderer>(true);
            if (rs.Length == 0) return new Bounds(go.transform.position, Vector3.one);
            Bounds b = rs[0].bounds;
            for (int i = 1; i < rs.Length; i++) b.Encapsulate(rs[i].bounds);
            return b;
        }

        /// <summary>
        /// The R35 is the six-person dropship: one inherited pilot plus five visible,
        /// freely moving cargo tethers. Heavy armor fits in the widened bay and may move
        /// outside up to the cord limit; VehicleSeat snaps the cord on jet input.
        /// </summary>
        static void ConfigureR35Dropship(string prefabPath)
        {
            const string tetherMaterialPath = "Assets/Materials/M_R35TetherCable.mat";
            const string cargoMaterialPath = "Assets/Materials/M_R35CargoBay.mat";
            const string cargoLightMaterialPath = "Assets/Materials/M_R35CargoLight.mat";
            var tetherMaterial = AssetDatabase.LoadAssetAtPath<Material>(tetherMaterialPath);
            if (tetherMaterial == null)
            {
                Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
                if (shader == null) shader = Shader.Find("Sprites/Default");
                tetherMaterial = new Material(shader) { name = "M_R35TetherCable" };
                tetherMaterial.color = new Color(0.18f, 0.24f, 0.27f, 1f);
                tetherMaterial = Forge.CreateAsset(tetherMaterial, tetherMaterialPath);
            }

            var cargoMaterial = AssetDatabase.LoadAssetAtPath<Material>(cargoMaterialPath);
            if (cargoMaterial == null)
            {
                Shader shader = Shader.Find("Universal Render Pipeline/Lit");
                if (shader == null) shader = Shader.Find("Standard");
                cargoMaterial = new Material(shader) { name = "M_R35CargoBay" };
                cargoMaterial.color = new Color(0.085f, 0.12f, 0.15f, 1f);
                if (cargoMaterial.HasProperty("_Metallic")) cargoMaterial.SetFloat("_Metallic", 0.65f);
                if (cargoMaterial.HasProperty("_Smoothness")) cargoMaterial.SetFloat("_Smoothness", 0.3f);
                cargoMaterial = Forge.CreateAsset(cargoMaterial, cargoMaterialPath);
            }

            var cargoLightMaterial = AssetDatabase.LoadAssetAtPath<Material>(cargoLightMaterialPath);
            if (cargoLightMaterial == null)
            {
                Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
                if (shader == null) shader = Shader.Find("Sprites/Default");
                cargoLightMaterial = new Material(shader) { name = "M_R35CargoLight" };
                cargoLightMaterial.color = new Color(0.12f, 0.8f, 1f, 1f);
                cargoLightMaterial = Forge.CreateAsset(cargoLightMaterial, cargoLightMaterialPath);
            }

            GameObject root = PrefabUtility.LoadPrefabContents(prefabPath);
            try
            {
                BuildR35OpenCargoHull(root);

                // Remove only the generated cargo rig. The inherited pilot and all
                // authored user content remain untouched.
                Transform oldRig = root.transform.Find("PassengerTethers");
                if (oldRig != null) UnityEngine.Object.DestroyImmediate(oldRig.gameObject);
                Transform oldBay = root.transform.Find("CargoBay");
                if (oldBay != null) UnityEngine.Object.DestroyImmediate(oldBay.gameObject);

                BuildR35CargoBay(root, cargoMaterial, cargoLightMaterial);

                var pilot = Array.Find(root.GetComponentsInChildren<Tarsiege.VehicleSeat>(true),
                    s => s != null && s.role == Tarsiege.SeatRole.Pilot);

                var rig = new GameObject("PassengerTethers");
                rig.transform.SetParent(root.transform, false);
                rig.layer = root.layer;

                // Two forward, two amidships, one by the forward bulkhead. Every Heavy
                // starts inside the troop bay and may walk down the rear ramp while the
                // overhead cord remains attached.
                Vector3[] starts =
                {
                    new Vector3(-0.95f, -1.30f, -0.10f),
                    new Vector3( 0.95f, -1.30f, -0.10f),
                    new Vector3(-0.95f, -1.30f,  1.25f),
                    new Vector3( 0.95f, -1.30f,  1.25f),
                    new Vector3( 0.00f, -1.30f,  2.00f),
                };

                for (int i = 0; i < starts.Length; i++)
                {
                    var seatGo = new GameObject("SeatPassenger" + (i + 1));
                    seatGo.transform.SetParent(rig.transform, false);
                    seatGo.transform.localPosition = starts[i];
                    seatGo.layer = root.layer;

                    var trigger = seatGo.AddComponent<SphereCollider>();
                    trigger.isTrigger = true;
                    trigger.radius = 1.35f;

                    var passengerStart = new GameObject("PassengerStart");
                    passengerStart.transform.SetParent(seatGo.transform, false);
                    passengerStart.layer = root.layer;

                    var mount = new GameObject("TetherMount");
                    mount.transform.SetParent(seatGo.transform, false);
                    mount.transform.localPosition = new Vector3(0f, 2.20f, 0f);
                    mount.layer = root.layer;

                    var line = seatGo.AddComponent<LineRenderer>();
                    line.useWorldSpace = true;
                    line.positionCount = 2;
                    line.startWidth = 0.055f;
                    line.endWidth = 0.035f;
                    line.numCapVertices = 3;
                    line.sharedMaterial = tetherMaterial;
                    line.enabled = false;

                    var seat = seatGo.AddComponent<Tarsiege.VehicleSeat>();
                    seat.role = Tarsiege.SeatRole.Passenger;
                    seat.seatAnchor = passengerStart.transform;
                    seat.exitPoints = pilot != null ? pilot.exitPoints : Array.Empty<Transform>();
                    seat.flexibleTether = true;
                    seat.tetherAnchor = mount.transform;
                    seat.tetherLength = 6.5f;
                    seat.tetherLine = line;
                }

                // The flight hull surrounds, rather than fills, the walkable troop bay.
                // CargoBay supplies its own floor/wall/ceiling and ramp colliders.
                foreach (BoxCollider oldHull in root.GetComponents<BoxCollider>())
                    UnityEngine.Object.DestroyImmediate(oldHull);
                AddHullCollider(root, new Vector3(-4.65f, 0f, -0.4f), new Vector3(3.5f, 4.2f, 10f));
                AddHullCollider(root, new Vector3( 4.65f, 0f, -0.4f), new Vector3(3.5f, 4.2f, 10f));
                AddHullCollider(root, new Vector3(0f, -0.1f, 4.25f), new Vector3(4.2f, 3.5f, 3.2f));

                PrefabUtility.SaveAsPrefabAsset(root, prefabPath, out bool ok);
                if (!ok) Debug.LogWarning("[ShipVisualForge] R35 cargo rig save failed");
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        /// <summary>
        /// The bought R35 model includes a separate rear ramp but closes the opening
        /// with triangles in the main body mesh. Clone the imported mesh and remove
        /// only those doorway triangles so the source art remains untouched.
        /// </summary>
        static void BuildR35OpenCargoHull(GameObject root)
        {
            const string meshPath = "Assets/Meshes/Vehicles/R35_OpenCargoHull.asset";
            Transform visual = root.transform.Find("ShipVisual");
            MeshFilter body = visual != null ? visual.GetComponent<MeshFilter>() : null;
            if (body == null || body.sharedMesh == null)
            {
                Debug.LogWarning("[ShipVisualForge] R35 body mesh was not found");
                return;
            }

            Mesh source = body.sharedMesh;
            Mesh openHull = UnityEngine.Object.Instantiate(source);
            openHull.name = "R35_OpenCargoHull";
            Vector3[] vertices = openHull.vertices;
            for (int subMesh = 0; subMesh < openHull.subMeshCount; subMesh++)
            {
                int[] sourceTriangles = source.GetTriangles(subMesh);
                var kept = new List<int>(sourceTriangles.Length);
                for (int i = 0; i < sourceTriangles.Length; i += 3)
                {
                    Vector3 centroid = (vertices[sourceTriangles[i]] +
                                        vertices[sourceTriangles[i + 1]] +
                                        vertices[sourceTriangles[i + 2]]) / 3f;
                    bool closesDoorway = Mathf.Abs(centroid.x) < 1.52f &&
                                         centroid.y > 0.72f && centroid.y < 2.72f &&
                                         centroid.z > -0.86f && centroid.z < -0.18f;
                    if (closesDoorway) continue;
                    kept.Add(sourceTriangles[i]);
                    kept.Add(sourceTriangles[i + 1]);
                    kept.Add(sourceTriangles[i + 2]);
                }
                openHull.SetTriangles(kept, subMesh, false);
            }
            openHull.RecalculateBounds();
            body.sharedMesh = Forge.CreateAsset(openHull, meshPath);
        }

        static void BuildR35CargoBay(GameObject root, Material wallMaterial, Material lightMaterial)
        {
            var bay = new GameObject("CargoBay");
            bay.transform.SetParent(root.transform, false);
            bay.layer = root.layer;

            AddCargoPanel(bay.transform, "Floor", new Vector3(0f, -1.43f, -0.75f),
                new Vector3(3.55f, 0.12f, 6.3f), wallMaterial, root.layer);
            AddCargoPanel(bay.transform, "Ceiling", new Vector3(0f, 1.03f, -0.75f),
                new Vector3(3.55f, 0.10f, 6.3f), wallMaterial, root.layer);
            AddCargoPanel(bay.transform, "WallLeft", new Vector3(-1.75f, -0.2f, -0.75f),
                new Vector3(0.12f, 2.55f, 6.3f), wallMaterial, root.layer);
            AddCargoPanel(bay.transform, "WallRight", new Vector3(1.75f, -0.2f, -0.75f),
                new Vector3(0.12f, 2.55f, 6.3f), wallMaterial, root.layer);
            AddCargoPanel(bay.transform, "ForwardBulkhead", new Vector3(0f, -0.2f, 2.38f),
                new Vector3(3.55f, 2.55f, 0.12f), wallMaterial, root.layer);

            AddCargoLight(bay.transform, "LightLeft", new Vector3(-1.48f, 0.84f, -0.75f),
                new Vector3(0.08f, 0.08f, 5.3f), lightMaterial, root.layer);
            AddCargoLight(bay.transform, "LightRight", new Vector3(1.48f, 0.84f, -0.75f),
                new Vector3(0.08f, 0.08f, 5.3f), lightMaterial, root.layer);

            var rampSupport = new GameObject("RampSupport");
            rampSupport.transform.SetParent(bay.transform, false);
            rampSupport.transform.localPosition = new Vector3(0f, -2.0f, -5.15f);
            rampSupport.transform.localRotation = Quaternion.Euler(-15f, 0f, 0f);
            rampSupport.layer = root.layer;
            rampSupport.AddComponent<BoxCollider>().size = new Vector3(3.45f, 0.18f, 3.1f);
        }

        static void AddCargoPanel(Transform parent, string name, Vector3 position,
            Vector3 scale, Material material, int layer)
        {
            GameObject panel = GameObject.CreatePrimitive(PrimitiveType.Cube);
            panel.name = name;
            panel.transform.SetParent(parent, false);
            panel.transform.localPosition = position;
            panel.transform.localScale = scale;
            panel.layer = layer;
            panel.GetComponent<MeshRenderer>().sharedMaterial = material;
        }

        static void AddCargoLight(Transform parent, string name, Vector3 position,
            Vector3 scale, Material material, int layer)
        {
            AddCargoPanel(parent, name, position, scale, material, layer);
            GameObject light = parent.Find(name).gameObject;
            UnityEngine.Object.DestroyImmediate(light.GetComponent<BoxCollider>());
        }

        static void AddHullCollider(GameObject root, Vector3 center, Vector3 size)
        {
            BoxCollider collider = root.AddComponent<BoxCollider>();
            collider.center = center;
            collider.size = size;
        }

        /// <summary>Definition asset (menu row + physics tuning) for a new vehicle.</summary>
        static void ForgeDefinition(Job j, string prefabPath)
        {
            var baseDef = AssetDatabase.LoadAssetAtPath<Tarsiege.VehicleDefinition>(
                DefDir + "Shrike.asset");
            var def = baseDef != null
                ? UnityEngine.Object.Instantiate(baseDef)
                : ScriptableObject.CreateInstance<Tarsiege.VehicleDefinition>();
            def.name = j.defName;
            def.displayName = j.displayName;
            // vehicleId must match the asset name exactly: VehicleStation resolves ids via
            // Resources.Load path lookup, and the old lowercased id ("r35") silently failed
            // against the "R35.asset" file (playtest: station could not spawn R35/Sparrow).
            def.vehicleId = j.defName;
            def.prefabName = j.vehicle;
            if (j.tune != null) j.tune(def);
            Forge.CreateAsset(def, DefDir + j.defName + ".asset");

            // The prefab's runtime components must point at the new definition.
            GameObject root = PrefabUtility.LoadPrefabContents(prefabPath);
            try
            {
                var loaded = AssetDatabase.LoadAssetAtPath<Tarsiege.VehicleDefinition>(
                    DefDir + j.defName + ".asset");
                var motor = root.GetComponent<Tarsiege.FlyerMotor>();
                if (motor != null) motor.def = loaded;
                var vroot = root.GetComponent<Tarsiege.VehicleRoot>();
                if (vroot != null) vroot.def = loaded;
                // Cloned rigs keep the donor's serialized Health identity ("Shrike"),
                // which leaks into prompts and the kill feed. Re-brand the clone.
                var health = root.GetComponent<Tarsiege.Health>();
                if (health != null)
                {
                    health.displayName = j.displayName;
                    health.maxHealth = loaded != null ? loaded.maxHealth : health.maxHealth;
                }
                PrefabUtility.SaveAsPrefabAsset(root, prefabPath, out _);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }
    }
}
