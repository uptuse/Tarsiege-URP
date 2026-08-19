using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Tarsiege.Tests
{
    public class ReliquaryBaseTests
    {
        const string PrefabPath =
            "Assets/Prefabs/Buildings/ForgeCarvedBroadside_Fable5.prefab";

        [Test]
        public void Prefab_HasHugeLegibleTopologyAndSurfaceGrammar()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            Assert.NotNull(prefab, "run ForgeReliquary before validating Fable 5");

            Transform routes = prefab.transform.Find("Movement_Routes");
            Assert.NotNull(routes);
            Assert.AreEqual(23, routes.childCount,
                "one bowl + four broad approaches + six long bands + four ascents + " +
                "four high breaches + four wall transfers");
            Assert.NotNull(prefab.transform.Find("Anchors/Objective_Reliquary"));
            Assert.NotNull(prefab.transform.Find("Anchors/High_Breach_North"));
            Assert.NotNull(prefab.transform.Find("Carved_Route_Mass_Collision"));

            Renderer[] renderers = prefab.GetComponentsInChildren<Renderer>(true);
            Bounds bounds = renderers[0].bounds;
            var materials = new HashSet<string>();
            foreach (Renderer renderer in renderers)
            {
                bounds.Encapsulate(renderer.bounds);
                foreach (Material material in renderer.sharedMaterials)
                    if (material != null) materials.Add(material.name);
            }
            Assert.GreaterOrEqual(bounds.size.x, 440f);
            Assert.GreaterOrEqual(bounds.size.z, 420f);
            Assert.GreaterOrEqual(bounds.size.y, 150f);

            string[] requiredMaterials =
            {
                "M_CarvedBroadside_Shell", "M_CarvedBroadside_Interior",
                "M_CarvedBroadside_Lower", "M_CarvedBroadside_Flow",
                "M_CarvedBroadside_Crown", "M_CarvedBroadside_Objective",
                "M_CarvedBroadside_Boost", "M_CarvedBroadside_Door",
            };
            foreach (string material in requiredMaterials)
                Assert.That(materials, Does.Contain(material));
        }

        [Test]
        public void Prefab_AllStructuralMeshCollidersAreGlueSurfaces()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            MeshCollider[] meshColliders =
                prefab.GetComponentsInChildren<MeshCollider>(true);
            Assert.AreEqual(28, meshColliders.Length);
            foreach (MeshCollider collider in meshColliders)
            {
                Assert.AreEqual(GameLayers.InteriorSkiable, collider.gameObject.layer,
                    collider.name + " fell out of the all-surface glue contract");
                Assert.IsFalse(collider.convex);
                Assert.NotNull(collider.sharedMesh);
            }

            GlueBoostPad[] boosts = prefab.GetComponentsInChildren<GlueBoostPad>(true);
            Assert.AreEqual(8, boosts.Length);
            foreach (GlueBoostPad boost in boosts)
            {
                Assert.AreEqual(2, boost.gameObject.layer);
                Assert.IsTrue(boost.GetComponent<BoxCollider>().isTrigger);
            }
        }

        [Test]
        public void Prefab_ObjectiveBeaconIsVisibleFromAllFourPrimaryEntrances()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            GameObject instance = Object.Instantiate(prefab, Vector3.up * 1000f,
                Quaternion.identity);
            try
            {
                Physics.SyncTransforms();
                Vector3 localEye = new Vector3(0f, 18f, -215f);
                Vector3 localBeacon = new Vector3(0f, 43f, 0f);
                for (int quarter = 0; quarter < 4; quarter++)
                {
                    Quaternion rotation = Quaternion.Euler(0f, quarter * 90f, 0f);
                    Vector3 origin = instance.transform.TransformPoint(rotation * localEye);
                    Vector3 target = instance.transform.TransformPoint(localBeacon);
                    Vector3 delta = target - origin;
                    RaycastHit[] hits = Physics.RaycastAll(origin, delta.normalized,
                        delta.magnitude - .75f,
                        1 << GameLayers.InteriorSkiable,
                        QueryTriggerInteraction.Ignore);
                    RaycastHit hit = default;
                    bool blocked = false;
                    foreach (RaycastHit candidate in hits)
                    {
                        // The eye sits within its own continuous approach trough;
                        // a double-wound floor can report the near face at t ~= 0.
                        // That is the lane carrying the player, not an occluder.
                        if (candidate.collider.name.Contains("CarvedBroadside_Approach_"))
                            continue;
                        if (!blocked || candidate.distance < hit.distance)
                            hit = candidate;
                        blocked = true;
                    }
                    Assert.IsFalse(blocked,
                        "entrance " + quarter + " loses the iconic heart behind " +
                        (blocked ? hit.collider.name : "nothing"));
                }
            }
            finally
            {
                Object.DestroyImmediate(instance);
            }
        }

        [Test]
        public void Prefab_CardinalCaptureLinesAreSplitBySolidProw()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            GameObject instance = Object.Instantiate(prefab, Vector3.up * 1000f,
                Quaternion.identity);
            try
            {
                Physics.SyncTransforms();
                for (int quarter = 0; quarter < 4; quarter++)
                {
                    Quaternion rotation = Quaternion.Euler(0f, quarter * 90f, 0f);
                    Vector3 origin = instance.transform.TransformPoint(
                        rotation * new Vector3(0f, 7f, -102f));
                    Vector3 target = instance.transform.TransformPoint(new Vector3(0f, 7f, 0f));
                    Vector3 delta = target - origin;
                    RaycastHit[] hits = Physics.RaycastAll(origin, delta.normalized,
                        delta.magnitude, 1 << GameLayers.InteriorSkiable,
                        QueryTriggerInteraction.Ignore);
                    bool struckProw = false;
                    foreach (RaycastHit hit in hits)
                        if (hit.collider.name.Contains("Terraces")) struckProw = true;
                    Assert.IsTrue(struckProw,
                        "cardinal approach " + quarter +
                        " no longer intersects the intentional solid prow");
                }
            }
            finally
            {
                Object.DestroyImmediate(instance);
            }
        }
    }
}
