using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Tarsiege.Tests
{
    /// <summary>
    /// Two regressions the 2026-08-02 play session found, pinned against the real Shrike
    /// prefab so they cannot quietly come back:
    ///
    /// <list type="bullet">
    /// <item>F0024 — standing a couple of metres from the pilot seat produced no interact
    /// prompt. The eye probe was a hairline ray that stopped on the hull collider, whose
    /// parent chain carries no <see cref="IInteractable"/>, so boarding only worked by
    /// calling <c>seat.Interact()</c> directly.</item>
    /// <item>F0027 — <see cref="FlyerMotor.Altitude"/> was never assigned, sat at its -1
    /// sentinel for the whole flight, and the HUD rendered "ALT 0 m" at altitude.</item>
    /// </list>
    ///
    /// Both are geometry-dependent, which is exactly why they are tested against the
    /// shipped prefab rather than a hand-built stand-in: a synthetic hull would not
    /// reproduce the occlusion that caused F0024 in the first place.
    /// </summary>
    public sealed class VehiclePlaytestRegressionPlayModeTests
    {
        /// <summary>
        /// PlayMode fixtures share one scene and the neighbours build around the origin.
        /// The altimeter casts a 500 m ray straight down and the probe sweeps whatever is
        /// in front of it, so both are staged out here instead — counting on an empty
        /// origin made these pass alone and fail in a full run.
        /// </summary>
        static readonly Vector3 Pad = new Vector3(6000f, 0f, 6000f);

        readonly List<GameObject> _created = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            foreach (GameObject go in _created)
                if (go != null) Object.DestroyImmediate(go);
            _created.Clear();
            // Deliberately not clearing the Health / PlayerAvatar registries: they are
            // shared with every other PlayMode fixture, and ours unregister themselves.
        }

        GameObject Track(GameObject go)
        {
            _created.Add(go);
            return go;
        }

        GameObject SpawnShrike(Vector3 position)
        {
            var prefab = Resources.Load<GameObject>(TarsiegePaths.VehiclePrefabDir + "Vehicle_Shrike");
            Assert.That(prefab, Is.Not.Null, "fixture needs the shipped Shrike prefab");
            GameObject go = Track(Object.Instantiate(prefab, position, Quaternion.identity));

            // Park it: these tests are about probing and altitude, not flight dynamics.
            var rb = go.GetComponent<Rigidbody>();
            if (rb != null)
            {
                rb.useGravity = false;
                rb.linearVelocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
            }
            return go;
        }

        GameObject SpawnVehicle(string name, Vector3 position)
        {
            var prefab = Resources.Load<GameObject>(
                TarsiegePaths.VehiclePrefabDir + "Vehicle_" + name);
            Assert.That(prefab, Is.Not.Null, "fixture needs the shipped " + name + " prefab");
            GameObject go = Track(Object.Instantiate(prefab, position, Quaternion.identity));
            Rigidbody body = go.GetComponent<Rigidbody>();
            if (body != null)
            {
                body.useGravity = false;
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
            }
            return go;
        }

        // ------------------------------------------------------------------- F0024

        [UnityTest]
        public IEnumerator SeatPromptIsReachableStandingOutsideTheHull()
        {
            GameObject shrike = SpawnShrike(Pad);
            yield return null; // Awake/Start across the vehicle hierarchy

            VehicleSeat pilot = null;
            foreach (VehicleSeat seat in shrike.GetComponentsInChildren<VehicleSeat>(true))
                if (seat.role == SeatRole.Pilot) { pilot = seat; break; }
            Assert.That(pilot, Is.Not.Null, "the Shrike should carry a pilot seat");

            Vector3 seatPos = pilot.seatAnchor != null
                ? pilot.seatAnchor.position
                : pilot.transform.position;

            // The reported repro: 2.7 m away, at seat height, looking straight at it.
            // Deliberately outside the hull so the probe must cross a hull collider —
            // that crossing is what used to swallow the prompt.
            const float standoff = 2.7f;
            var approach = new Vector3(1f, 0f, 0f);
            Vector3 eyePos = seatPos + approach * standoff;

            var interactor = Track(new GameObject("Interactor"));
            interactor.transform.position = eyePos;
            // Yaw set before PlayerAvatar is added: its Awake latches the current yaw and
            // re-applies it every Update, which would otherwise spin the probe off target.
            interactor.transform.rotation = Quaternion.LookRotation(-approach, Vector3.up);

            var probe = interactor.AddComponent<InteractionProbe>();
            interactor.AddComponent<PlayerAvatar>();
            probe.viewOrigin = interactor.transform; // no camera rig in this fixture

            yield return null; // one Update: the probe casts

            Assert.That(probe.Current, Is.Not.Null,
                $"no interactable found from {standoff} m — F0024 has regressed");
            Assert.That(probe.Current, Is.InstanceOf<VehicleSeat>(),
                "the hull hit should resolve to a seat, not to some other interactable");
            Assert.That(probe.CurrentPrompt, Does.Contain("Enter"),
                "the HUD prompt should invite boarding");
        }

        [UnityTest]
        public IEnumerator SeatPromptIsNotOfferedFromAcrossTheMap()
        {
            // The counterpart to the test above. Resolving hull hits to seats widened what
            // the probe accepts, so this pins that it did not become unconditional: out of
            // range must still mean no prompt, or the HUD would offer a permanent "Enter".
            GameObject shrike = SpawnShrike(Pad);
            yield return null;

            VehicleSeat pilot = null;
            foreach (VehicleSeat seat in shrike.GetComponentsInChildren<VehicleSeat>(true))
                if (seat.role == SeatRole.Pilot) { pilot = seat; break; }
            Assert.That(pilot, Is.Not.Null);

            Vector3 seatPos = pilot.seatAnchor != null
                ? pilot.seatAnchor.position
                : pilot.transform.position;

            var approach = new Vector3(1f, 0f, 0f);
            var interactor = Track(new GameObject("DistantInteractor"));
            interactor.transform.position = seatPos + approach * 40f; // >> probe range 3.5
            interactor.transform.rotation = Quaternion.LookRotation(-approach, Vector3.up);

            var probe = interactor.AddComponent<InteractionProbe>();
            interactor.AddComponent<PlayerAvatar>();
            probe.viewOrigin = interactor.transform;

            yield return null;

            Assert.That(probe.Current, Is.Null,
                "a vehicle 40 m away must not produce a boarding prompt");
            Assert.That(probe.CurrentPrompt, Is.Null);
        }

        // ------------------------------------------------------------------- F0027

        [UnityTest]
        public IEnumerator FlyerMotorTracksAltitudeWhileClimbing()
        {
            var ground = Track(GameObject.CreatePrimitive(PrimitiveType.Cube));
            ground.name = "Ground";
            ground.layer = GameLayers.Terrain;
            ground.transform.position = Pad + new Vector3(0f, -0.5f, 0f);
            ground.transform.localScale = new Vector3(2000f, 1f, 2000f);

            // Well clear of hoverAssistFadeHeight (6 m on the Shrike), so hover assist
            // contributes no acceleration and the parked vehicle stays where it is put.
            GameObject shrike = SpawnShrike(Pad + new Vector3(0f, 50f, 0f));
            var motor = shrike.GetComponent<FlyerMotor>();
            Assert.That(motor, Is.Not.Null, "the Shrike should carry a FlyerMotor");

            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();

            Assert.That(motor.Altitude, Is.Not.EqualTo(-1f),
                "Altitude is still parked on its sentinel — F0027 has regressed");
            Assert.That(motor.Altitude, Is.EqualTo(50f).Within(5f),
                "Altitude should read the distance to the ground below");

            // The user-visible check from the finding: it must track a climb, not latch.
            float low = motor.Altitude;
            var rb = shrike.GetComponent<Rigidbody>();
            rb.position = Pad + new Vector3(0f, 120f, 0f);

            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();

            Assert.That(motor.Altitude, Is.EqualTo(120f).Within(5f));
            Assert.That(motor.Altitude, Is.GreaterThan(low + 50f),
                "climbing 70 m should move the altimeter");
        }

        [UnityTest]
        public IEnumerator FlyerMotorReportsNoAltitudeOverTheVoid()
        {
            // Off the map there is no ground under the ray, and the sentinel is the honest
            // answer — the HUD renders it as "ALT — m" rather than a confident zero.
            GameObject shrike = SpawnShrike(Pad + new Vector3(0f, 400f, 0f));
            var motor = shrike.GetComponent<FlyerMotor>();

            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();

            Assert.That(motor.Altitude, Is.EqualTo(-1f),
                "with no ground in probe range the altimeter should report unknown");
        }

        [UnityTest]
        public IEnumerator FinalEnergySliverProducesProportionalBoost()
        {
            GameObject shrike = SpawnShrike(Pad + new Vector3(0f, 80f, 0f));
            FlyerMotor motor = shrike.GetComponent<FlyerMotor>();
            EnergyPool energy = shrike.GetComponent<EnergyPool>();
            Assert.That(motor, Is.Not.Null);
            Assert.That(energy, Is.Not.Null);

            yield return null;
            energy.SetFull();
            energy.ForceDrain(energy.capacity - 0.1f);
            motor.PilotPresent = true;
            motor.boostHeld = true;

            yield return new WaitForFixedUpdate();

            Assert.That(motor.Boosting, Is.True,
                "a partial final energy tick should scale boost, not consume it silently");
            Assert.That(energy.Value, Is.LessThanOrEqualTo(EnergyPool.StarvedEpsilon));
        }

        [UnityTest]
        public IEnumerator FleetFeedbackRespondsToMassAndDamage()
        {
            GameObject shrike = SpawnShrike(Pad + new Vector3(-15f, 80f, 0f));
            var r35Prefab = Resources.Load<GameObject>(
                TarsiegePaths.VehiclePrefabDir + "Vehicle_R35");
            Assert.That(r35Prefab, Is.Not.Null);
            GameObject r35 = Track(Object.Instantiate(
                r35Prefab, Pad + new Vector3(15f, 80f, 0f), Quaternion.identity));
            Rigidbody r35Body = r35.GetComponent<Rigidbody>();
            r35Body.useGravity = false;
            r35Body.linearVelocity = Vector3.zero;

            // Let the mass-derived engine registers damp away from their shared
            // imported clip pitch, then damage the dropship below its smoke threshold.
            for (int i = 0; i < 30; i++) yield return null;
            AudioSource shrikeEngine = shrike.GetComponent<AudioSource>();
            AudioSource r35Engine = r35.GetComponent<AudioSource>();
            Assert.That(shrikeEngine.pitch, Is.GreaterThan(r35Engine.pitch + 0.25f),
                "light and heavy craft should not share the same engine register");

            Health health = r35.GetComponent<Health>();
            health.SetHealth(health.maxHealth * 0.4f);
            yield return null;

            ParticleSystem smoke = r35.GetComponentsInChildren<ParticleSystem>(true)
                .FirstOrDefault(p => p.name == "DamageSmoke");
            Assert.That(smoke, Is.Not.Null);
            Assert.That(smoke.emission.enabled, Is.True,
                "a vehicle below 65% health should visibly smoke");
        }


        [UnityTest]
        public IEnumerator R35PodsAndAllFourHavocArticulatorsFollowThrustInput()
        {
            GameObject r35 = SpawnVehicle("R35", Pad + new Vector3(-25f, 120f, 0f));
            GameObject havoc = SpawnVehicle("Havoc", Pad + new Vector3(25f, 120f, 0f));
            yield return null;

            VehicleJetRig r35Rig = r35.GetComponent<VehicleJetRig>();
            FlyerMotor r35Motor = r35.GetComponent<FlyerMotor>();
            Assert.That(r35Rig.articulatedMechanisms, Has.Length.EqualTo(2));
            Quaternion[] podRest = r35Rig.articulatedMechanisms
                .Select(t => t.localRotation).ToArray();

            Transform[] r35Thrusts = r35.GetComponentsInChildren<Transform>(true)
                .Where(t => t.name.StartsWith("FX_Thrust")).ToArray();
            Quaternion[] r35ThrustRest = r35Thrusts.Select(t => t.localRotation).ToArray();

            Transform[] havocThrusts = havoc.GetComponentsInChildren<Transform>(true)
                .Where(t => t.name.StartsWith("FX_Thrust")).ToArray();
            Assert.That(havocThrusts, Has.Length.EqualTo(4));
            Quaternion[] havocThrustRest = havocThrusts.Select(t => t.localRotation).ToArray();
            Transform[] havocNozzles = havocThrusts.Select(t =>
                t.GetComponentsInChildren<Transform>(true)
                    .First(child => child.name == "GimballedNozzle")).ToArray();
            Quaternion[] havocNozzleRest = havocNozzles.Select(t => t.rotation).ToArray();

            FlyerMotor havocMotor = havoc.GetComponent<FlyerMotor>();
            r35Motor.PilotPresent = true;
            r35Motor.moveInput = Vector2.right;
            r35Motor.liftInput = 1f;
            havocMotor.PilotPresent = true;
            havocMotor.moveInput = Vector2.right;
            havocMotor.liftInput = 1f;

            for (int frame = 0; frame < 12; frame++) yield return null;

            for (int i = 0; i < podRest.Length; i++)
                Assert.That(Quaternion.Angle(podRest[i],
                    r35Rig.articulatedMechanisms[i].localRotation), Is.GreaterThan(0.5f),
                    "R35 imported engine pod " + i + " did not articulate");
            for (int i = 0; i < r35ThrustRest.Length; i++)
                Assert.That(Quaternion.Angle(r35ThrustRest[i],
                    r35Thrusts[i].localRotation), Is.GreaterThan(0.5f),
                    "R35 exhaust " + i + " did not follow the pod gimbal");

            for (int i = 0; i < havocThrustRest.Length; i++)
            {
                Assert.That(Quaternion.Angle(havocThrustRest[i],
                    havocThrusts[i].localRotation), Is.GreaterThan(0.5f),
                    "Havoc thrust root " + i + " did not articulate");
                Assert.That(Quaternion.Angle(havocNozzleRest[i],
                    havocNozzles[i].rotation), Is.GreaterThan(0.5f),
                    "Havoc visible nozzle " + i + " did not follow its animated root");
            }
        }
    }
}
