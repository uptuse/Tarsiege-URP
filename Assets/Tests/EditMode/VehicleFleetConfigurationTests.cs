using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Tarsiege.Tests
{
    public sealed class VehicleFleetConfigurationTests
    {
        const string VehiclePrefabDir = "Assets/Resources/Prefabs/Vehicles/";
        const string VehicleDefinitionDir = "Assets/Resources/Data/Vehicles/";

        [Test]
        public void R35IsSixPersonTetheredDropship()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                VehiclePrefabDir + "Vehicle_R35.prefab");
            Assert.That(prefab, Is.Not.Null);

            VehicleSeat[] seats = prefab.GetComponentsInChildren<VehicleSeat>(true);
            Assert.That(seats.Length, Is.EqualTo(6),
                "six-person means one pilot and five cargo passengers");
            Assert.That(seats.Count(s => s.role == SeatRole.Pilot), Is.EqualTo(1));

            VehicleSeat[] passengers = seats.Where(
                s => s.role == SeatRole.Passenger).ToArray();
            Assert.That(passengers.Length, Is.EqualTo(5));
            foreach (VehicleSeat passenger in passengers)
            {
                Assert.That(passenger.AllowsPassengerMovement, Is.True);
                Assert.That(passenger.seatAnchor, Is.Not.Null);
                Assert.That(passenger.tetherAnchor, Is.Not.Null);
                Assert.That(passenger.tetherLine, Is.Not.Null);
                Assert.That(passenger.tetherLength, Is.GreaterThanOrEqualTo(6f));

                Vector3 bayPosition = prefab.transform.InverseTransformPoint(
                    passenger.seatAnchor.position);
                Assert.That(Mathf.Abs(bayPosition.x), Is.LessThanOrEqualTo(1.05f));
                Assert.That(bayPosition.y, Is.InRange(-1.4f, -1.2f));
                Assert.That(bayPosition.z, Is.InRange(-0.2f, 2.1f));
            }

            Transform cargoBay = prefab.transform.Find("CargoBay");
            Assert.That(cargoBay, Is.Not.Null, "rear ramp must open into a real troop bay");
            Assert.That(cargoBay.Find("Floor"), Is.Not.Null);
            Assert.That(cargoBay.Find("WallLeft"), Is.Not.Null);
            Assert.That(cargoBay.Find("WallRight"), Is.Not.Null);
            Assert.That(cargoBay.Find("ForwardBulkhead"), Is.Not.Null);
            Assert.That(cargoBay.Find("RampSupport"), Is.Not.Null);

            MeshFilter body = prefab.transform.Find("ShipVisual")?.GetComponent<MeshFilter>();
            Assert.That(body, Is.Not.Null);
            Assert.That(AssetDatabase.GetAssetPath(body.sharedMesh),
                Is.EqualTo("Assets/Meshes/Vehicles/R35_OpenCargoHull.asset"),
                "the authored rear ramp needs an open doorway, not a solid bulkhead");

            Vector3 cabinSample = new Vector3(0f, -0.5f, 0f);
            foreach (BoxCollider outerHull in prefab.GetComponents<BoxCollider>())
            {
                Vector3 delta = cabinSample - outerHull.center;
                Vector3 half = outerHull.size * 0.5f;
                bool fillsCabin = Mathf.Abs(delta.x) <= half.x &&
                                  Mathf.Abs(delta.y) <= half.y &&
                                  Mathf.Abs(delta.z) <= half.z;
                Assert.That(fillsCabin, Is.False,
                    "outer flight collision must not fill the walkable troop bay");
            }

            Renderer[] renderers = prefab.GetComponentsInChildren<Renderer>(true);
            Assert.That(renderers.Length, Is.GreaterThan(0));
            Bounds bounds = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++) bounds.Encapsulate(renderers[i].bounds);
            Assert.That(Mathf.Max(bounds.size.x, bounds.size.z), Is.GreaterThanOrEqualTo(17.5f),
                "the dropship visual must be physically scaled for the cargo bay");
        }

        [Test]
        public void SparrowIsFastFragileGroundSkimmer()
        {
            var sparrow = AssetDatabase.LoadAssetAtPath<VehicleDefinition>(
                VehicleDefinitionDir + "Sparrow.asset");
            Assert.That(sparrow, Is.Not.Null);
            Assert.That(sparrow.locomotionMode, Is.EqualTo(VehicleLocomotionMode.GroundSkimmer));

            VehicleDefinition[] fleet = Resources.LoadAll<VehicleDefinition>(
                TarsiegePaths.VehicleDir.TrimEnd('/'));
            Assert.That(fleet.Length, Is.GreaterThan(2));
            Assert.That(sparrow.maxSpeed, Is.EqualTo(fleet.Max(v => v.maxSpeed)));
            Assert.That(sparrow.boostMaxSpeed, Is.EqualTo(fleet.Max(v => v.boostMaxSpeed)));
            Assert.That(sparrow.maxHealth, Is.EqualTo(fleet.Min(v => v.maxHealth)));
        }

        [Test]
        public void FleetCarriesRoleSpecificRuntimeFeedback()
        {
            string[] names = { "Shrike", "Havoc", "Sparrow", "R35" };
            foreach (string name in names)
            {
                GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                    VehiclePrefabDir + "Vehicle_" + name + ".prefab");
                Assert.That(prefab, Is.Not.Null, name);
                Assert.That(prefab.GetComponent<VehicleJetRig>(), Is.Not.Null, name);

                Transform[] thrusts = prefab.GetComponentsInChildren<Transform>(true)
                    .Where(t => t.name.StartsWith("FX_Thrust"))
                    .ToArray();
                Assert.That(thrusts.Length, Is.GreaterThanOrEqualTo(2), name);
                Assert.That(prefab.GetComponentsInChildren<Light>(true).Length,
                    Is.EqualTo(thrusts.Length), name + " engine-light count");
                Assert.That(prefab.GetComponentsInChildren<TrailRenderer>(true).Length,
                    Is.EqualTo(thrusts.Length), name + " boost-trail count");

                Transform damageRig = prefab.transform.Find("FX_VehicleDamage");
                Assert.That(damageRig, Is.Not.Null, name + " damage rig");
                Assert.That(damageRig.Find("DamageSmoke"), Is.Not.Null, name);
                Assert.That(damageRig.Find("DamageSparks"), Is.Not.Null, name);

                AudioSource engine = prefab.GetComponent<AudioSource>();
                Assert.That(engine, Is.Not.Null, name);
                Assert.That(engine.loop, Is.True, name);
                Assert.That(engine.clip, Is.Not.Null, name);

                bool hasSkimmerDust = prefab.transform.Find("FX_GroundSkimmerDust") != null;
                Assert.That(hasSkimmerDust, Is.EqualTo(name == "Sparrow"), name);
            }
        }

        [Test]
        public void DropshipExhaustUsesExternalArticulatedEnginePods()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                VehiclePrefabDir + "Vehicle_R35.prefab");
            Assert.That(prefab, Is.Not.Null);

            VehicleJetRig rig = prefab.GetComponent<VehicleJetRig>();
            Assert.That(rig, Is.Not.Null);
            Assert.That(rig.articulatedMechanisms, Has.Length.EqualTo(2));
            Assert.That(rig.articulatedMechanisms.All(t =>
                t != null && t.name.StartsWith("Dropship_R35-Engine")), Is.True);

            Transform[] thrusts = prefab.GetComponentsInChildren<Transform>(true)
                .Where(t => t.name.StartsWith("FX_Thrust"))
                .ToArray();
            Assert.That(thrusts, Has.Length.EqualTo(2));
            foreach (Transform thrust in thrusts)
            {
                Vector3 pivot = prefab.transform.InverseTransformPoint(thrust.position);
                Assert.That(Mathf.Abs(pivot.x), Is.GreaterThan(4f),
                    thrust.name + " must pivot on an external engine pod, not in the cargo bay");
                Assert.That(pivot.y, Is.GreaterThan(1.5f));

                Transform socket = thrust.Find("NozzleSocket");
                Assert.That(socket, Is.Not.Null, thrust.name + " rear outlet socket");
                Vector3 outlet = prefab.transform.InverseTransformPoint(socket.position);
                Assert.That(Mathf.Abs(outlet.x), Is.GreaterThan(4.5f));
                Assert.That(outlet.z, Is.LessThan(-5f),
                    thrust.name + " exhaust must emerge behind the imported pod");
            }
        }

        [Test]
        public void HavocHasFourArticulatingNozzleAssemblies()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                VehiclePrefabDir + "Vehicle_Havoc.prefab");
            Assert.That(prefab, Is.Not.Null);

            Transform[] thrusts = prefab.GetComponentsInChildren<Transform>(true)
                .Where(t => t.name.StartsWith("FX_Thrust"))
                .ToArray();
            Assert.That(thrusts, Has.Length.EqualTo(4));
            foreach (Transform thrust in thrusts)
            {
                Transform nozzle = thrust.GetComponentsInChildren<Transform>(true)
                    .FirstOrDefault(t => t.name == "GimballedNozzle");
                Assert.That(nozzle, Is.Not.Null,
                    thrust.name + " must carry its visible articulator below the animated root");
            }
        }

        [Test]
        public void EachBaseHasTheCompleteFourVehicleLineup()
        {
            var scene = EditorSceneManager.OpenPreviewScene(
                "Assets/Scenes/TarsiegeSandbox.unity");
            try
            {
                GameObject vehicles = scene.GetRootGameObjects()
                    .FirstOrDefault(go => go.name == "Vehicles");
                Assert.That(vehicles, Is.Not.Null);

                VehicleRoot[] allVehicles = scene.GetRootGameObjects()
                    .SelectMany(go => go.GetComponentsInChildren<VehicleRoot>(true))
                    .ToArray();
                Assert.That(allVehicles, Has.Length.EqualTo(8));

                foreach (Team team in new[] { Team.Alpha, Team.Beta })
                {
                    Transform fleet = vehicles.transform.Find(team + " Fleet");
                    Assert.That(fleet, Is.Not.Null, team + " fleet root");
                    VehicleRoot[] lineup = allVehicles.Where(
                        v => v.GetComponent<Health>().team == team).ToArray();
                    Assert.That(lineup, Has.Length.EqualTo(4), team + " vehicle count");
                    Assert.That(lineup.Select(v => v.def.name), Is.EquivalentTo(
                        new[] { "Sparrow", "Shrike", "Havoc", "R35" }));
                    Assert.That(lineup.All(v => v.GetComponent<Health>().team == team), Is.True);

                    Vector3 forward = Vector3.ProjectOnPlane(
                        lineup[0].transform.forward, Vector3.up).normalized;
                    float[] depth = lineup.Select(v => Vector3.Dot(
                        Vector3.ProjectOnPlane(v.transform.position, Vector3.up), forward)).ToArray();
                    float[] lateral = lineup.Select(v => Vector3.Dot(
                        Vector3.ProjectOnPlane(v.transform.position, Vector3.up),
                        Vector3.Cross(Vector3.up, forward))).ToArray();
                    Assert.That(depth.Max() - depth.Min(), Is.LessThan(0.5f),
                        team + " vehicles must form one side-by-side row");
                    Assert.That(lateral.Max() - lateral.Min(), Is.GreaterThan(50f),
                        team + " lineup needs usable spacing across all four craft");
                }
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }
    }
}
