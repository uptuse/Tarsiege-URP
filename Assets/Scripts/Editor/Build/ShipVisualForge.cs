using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Unity.Netcode;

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
        const string NetListPath = "Assets/DefaultNetworkPrefabs.asset";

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
                tune = d => { d.maxSpeed = 95f; d.boostMaxSpeed = 135f; d.thrustAccel = 42f;
                              d.maxHealth = 240f; d.mass = 700f; d.pitchYawSpeed = 140f; } },
            new Job { vehicle = "Vehicle_R35", cloneOf = "Vehicle_Shrike",
                shipPrefab = "Assets/R35/Dropship_R35.prefab",
                targetLength = 14f, lift = 0.3f,
                defName = "R35", displayName = "Dropship R35",
                tune = d => { d.maxSpeed = 60f; d.boostMaxSpeed = 80f; d.thrustAccel = 22f;
                              d.maxHealth = 900f; d.mass = 2800f; d.pitchYawSpeed = 70f;
                              d.maxBank = 35f; d.explosionDamage = 220f; d.explosionRadius = 14f; } },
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
                if (j.cloneOf != null)
                {
                    var pf = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                    if (pf != null) newPrefabs.Add(pf);
                }
            }
            RegisterNetworkPrefabs(newPrefabs);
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

        /// <summary>New vehicles join the netcode prefab list (idempotent).</summary>
        static void RegisterNetworkPrefabs(List<GameObject> prefabs)
        {
            var list = AssetDatabase.LoadAssetAtPath<NetworkPrefabsList>(NetListPath);
            if (list == null)
            {
                Debug.LogWarning("[ShipVisualForge] no NetworkPrefabsList at " + NetListPath);
                return;
            }
            foreach (var go in prefabs)
            {
                bool present = false;
                foreach (var np in list.PrefabList)
                    if (np != null && np.Prefab == go) { present = true; break; }
                if (!present)
                {
                    list.Add(new NetworkPrefab { Prefab = go });
                    Forge.Ok("net-registered " + go.name);
                }
            }
            EditorUtility.SetDirty(list);
        }
    }
}
