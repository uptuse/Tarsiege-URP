using System.Collections;
using System.IO;
using NUnit.Framework;
using Tarsiege;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.TestTools;

namespace Tarsiege.Tests
{
    /// <summary>
    /// The soul gates: skiing must gain speed on slopes, jets must lift off flat
    /// ground and drain energy, hops must survive the ground snap, air must preserve
    /// momentum. Uses the REAL forged armor assets (synthetic inline armors let the
    /// v1 grounded-jet bug slip through) and captureDeltaTime for determinism.
    /// </summary>
    public class MovementTests
    {
        /// <summary>
        /// Altitude the whole fixture is staged at, clear of the shared scene.
        ///
        /// PlayMode tests share ONE play session, and earlier fixtures (DemoLoopTests,
        /// VisualHarness) load the real sandbox scene and leave it loaded. This fixture
        /// used to build its ramp at the world origin — which is the middle of the
        /// sandbox base. The rig then came to rest at feet y=0.960 on some base
        /// collider that is NOT in GroundMask: solid enough to stop a CharacterController,
        /// invisible to the masked GroundProbe cast, so `Grounded` stayed false 0.46 m
        /// above a ramp whose top is y=0.500 and the settle assert failed. Diagnosed
        /// 2026-08-03; every test in this file that settles at the origin failed and
        /// every one staged elsewhere (the 30° tests at z=-100, the airborne tests at
        /// y=80) passed — that split IS the bug.
        ///
        /// 2000 m is unambiguously above the world: the forged terrain is 4096 m square
        /// with a 600 m height range (TerrainForge Size/Height). Staging UP rather than
        /// sideways also keeps x/z at the origin, so WorldBounds sees no horizontal
        /// overshoot and the sentinel never counts the forged-prefab rig as out of
        /// bounds. VehicleRespawnPlayModeTests solves the same neighbour problem the
        /// sideways way, at (6000, 0, 6000).
        /// </summary>
        const float StageY = 2000f;

        GameObject _ramp;
        GameObject _player;
        PlayerMotor _motor;
        EnergyPool _energy;

        static ArmorDefinition LoadArmor(string armorName)
        {
            var armor = Resources.Load<ArmorDefinition>(TarsiegePaths.ArmorDir + armorName);
            Assert.IsNotNull(armor, "real armor asset missing — run ForgeGameAssets: " +
                TarsiegePaths.ArmorDir + armorName);
            return armor;
        }

        void BuildRamp(float angleDegrees)
        {
            _ramp = GameObject.CreatePrimitive(PrimitiveType.Cube);
            _ramp.name = "TestRamp";
            _ramp.transform.localScale = new Vector3(60f, 1f, 600f);
            _ramp.transform.rotation = Quaternion.Euler(angleDegrees, 0f, 0f);
            _ramp.transform.position = new Vector3(0f, StageY, 0f);
            _ramp.layer = GameLayers.Terrain;
        }

        GameObject BuildPlayer(Vector3 position, string armorName)
        {
            var armor = LoadArmor(armorName);
            var go = new GameObject("TestPlayer");
            go.layer = GameLayers.Player;
            go.transform.position = position;
            go.AddComponent<CharacterController>();
            // GroundProbe is fail-closed: it has no implicit static-Physics fallback, so a
            // test-built probe must be bound like RespawnManager binds the offline one.
            go.AddComponent<GroundProbe>().BindWorldQuery(new OfflineWorldQuery());
            _energy = go.AddComponent<EnergyPool>();
            _motor = go.AddComponent<PlayerMotor>();
            _motor.ApplyArmor(armor);
            _energy.SetFull(); // capacity changed after Awake — start the pool at the armor's cap
            return go;
        }

        /// <summary>
        /// Why the rig is not standing on the thing it was dropped onto. "Did not
        /// settle" is the least informative failure this file can produce — every
        /// number that would identify the cause (did it fall at all? is it resting
        /// inside the collider? what did the probe see?) is one property away, so
        /// the assert prints them rather than making the next reader re-derive them.
        /// </summary>
        string SettleReport(string where)
        {
            var cc = _player != null ? _player.GetComponent<CharacterController>() : null;
            var probe = _player != null ? _player.GetComponent<GroundProbe>() : null;
            float feet = _player != null ? _player.transform.position.y : float.NaN;

            // What is actually under the feet, unmasked — the masked probe already
            // said "nothing", so the interesting question is what it is not seeing.
            string under = "no hit";
            if (_player != null)
            {
                var hits = Physics.RaycastAll(
                    _player.transform.position + Vector3.up * 0.05f, Vector3.down, 5f,
                    ~0, QueryTriggerInteraction.Collide);
                System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
                var sb = new System.Text.StringBuilder();
                for (int i = 0; i < hits.Length && i < 4; i++)
                    sb.AppendFormat("{0}{1}(layer {2}) d={3:F3}", i > 0 ? ", " : "",
                        hits[i].collider.name, hits[i].collider.gameObject.layer,
                        hits[i].distance);
                if (sb.Length > 0) under = sb.ToString();
            }
            string rampBounds = _ramp != null && _ramp.GetComponent<Collider>() != null
                ? _ramp.GetComponent<Collider>().bounds.ToString("F3")
                : "?";
            return string.Format(
                "player should have settled on {0} — feet y={1:F3} (ramp top y={11:F3}), " +
                "velocity={2}, probe.Grounded={3}, probe.GroundAngle={4:F1}, " +
                "probeDistance={5:F2}, cc.height={6:F2} radius={7:F2} center.y={8:F2} " +
                "skin={9:F3}, armor={10}, under feet=[{12}], ramp collider bounds={13}",
                where, feet,
                _motor != null ? _motor.Velocity.ToString("F2") : "?",
                probe != null ? probe.Grounded.ToString() : "?",
                probe != null ? probe.GroundAngle : float.NaN,
                probe != null ? probe.probeDistance : float.NaN,
                cc != null ? cc.height : float.NaN,
                cc != null ? cc.radius : float.NaN,
                cc != null ? cc.center.y : float.NaN,
                cc != null ? cc.skinWidth : float.NaN,
                _motor != null && _motor.armor != null ? _motor.armor.name : "?",
                SurfaceY(0f, 0f), under, rampBounds);
        }

        /// <summary>
        /// Ramp top-surface height at ramp-local z (plane n·p = 0.5, n = (0, cos a,
        /// sin a)), lifted to where the ramp is actually staged. Callers pass local z
        /// and get a world y, so <see cref="StageY"/> stays an implementation detail.
        /// </summary>
        static float SurfaceY(float angleDegrees, float z)
        {
            return StageY + (0.5f - Mathf.Sin(angleDegrees * Mathf.Deg2Rad) * z)
                   / Mathf.Cos(angleDegrees * Mathf.Deg2Rad);
        }

        [SetUp]
        public void SetUp()
        {
            Time.captureDeltaTime = 1f / 60f;
            Physics.gravity = new Vector3(0f, -20f, 0f);
        }

        [TearDown]
        public void TearDown()
        {
            Time.captureDeltaTime = 0f;
            if (_ramp != null) Object.Destroy(_ramp);
            if (_player != null) Object.Destroy(_player);
            // Armor assets are real project assets — never destroyed here.
        }

        [UnityTest]
        public IEnumerator Ski_On30DegreeSlope_GainsSpeedMonotonically()
        {
            BuildRamp(30f);
            // Start upslope at z = -100, 1 m above the surface, and SETTLE before
            // holding ski (LeftShift only skis while grounded).
            _player = BuildPlayer(new Vector3(0f, SurfaceY(30f, -100f) + 1f, -100f), "Light");

            for (int i = 0; i < 40; i++) yield return null; // fall + land, no input
            Assert.IsTrue(_motor.Grounded, "player should have settled onto the ramp");

            _motor.skiHeld = true; // LeftShift = ski
            float lastSpeed = 0f;
            int decreases = 0;
            int detaches = 0;
            for (int frame = 0; frame < 240; frame++) // 4 s at 60 Hz
            {
                yield return null;
                float speed = _motor.Speed;
                if (frame > 30 && speed < lastSpeed - 0.5f) decreases++;
                if (frame > 30 && !_motor.Attached) detaches++;
                lastSpeed = speed;
            }

            Assert.Greater(lastSpeed, 30f, "skiing 4 s down a 30° slope should reach ~10 m/s² gain");
            Assert.Less(lastSpeed, 55f, "ski gain should stay in the physical envelope");
            // A dead-flat ramp has no curvature to launch off, so the surface constraint
            // must hold for the entire run and speed must climb strictly. The old tolerance
            // here was six drops — that slack WAS the ski chatter, written into the gate.
            Assert.Zero(detaches, "the ski constraint must not detach on a dead-flat ramp");
            Assert.Zero(decreases, "speed should climb monotonically while skiing downhill");
        }

        [UnityTest]
        public IEnumerator Jetpack_GroundedHold_LiftsOffQuickly()
        {
            BuildRamp(0f); // flat ground, top surface at y = 0.5
            _player = BuildPlayer(new Vector3(0f, SurfaceY(0f, 0f) + 1f, 0f), "Medium");
            Assert.Greater(_motor.armor.jetThrust, _motor.gravity,
                "Medium jetThrust must exceed gravity — stale armor asset? re-run ForgeGameAssets");

            for (int i = 0; i < 40; i++) yield return null; // settle onto the ground
            Assert.IsTrue(_motor.Grounded, SettleReport("flat ground"));
            float startY = _player.transform.position.y;

            // Hold space (jet) from a grounded standstill: lift-off → sustained climb.
            _motor.spaceHeld = true;
            float airborneAt = -1f;
            float emptyAt = -1f;
            float apex = 0f;
            float peakClimbRate = 0f;
            float t = 0f;
            for (int frame = 0; frame < 330; frame++) // 5.5 s
            {
                yield return null;
                t += Time.deltaTime;
                float climb = _player.transform.position.y - startY;
                if (climb > apex) apex = climb;   // sample the apex, not where the fall left us
                if (_motor.Velocity.y > peakClimbRate) peakClimbRate = _motor.Velocity.y;
                if (airborneAt < 0f && !_motor.Grounded && climb > 1.0f)
                    airborneAt = t;
                if (emptyAt < 0f && _energy.IsStarved)
                    emptyAt = t;
            }

            Assert.Greater(airborneAt, 0f, "holding space on flat ground should lift off");
            // Glide-jet pass (2026-08-03): thrust 26 vs gravity 20 is a net +6 m/s²
            // airborne, so one metre from a standstill is ~0.6 s rather than the ~0.35 s
            // the old 40 m/s² rocket took. The bound still fails a jet that cannot beat
            // gravity at all — it just no longer encodes the retired thrust number.
            Assert.Less(airborneAt, 1.0f,
                "the jet must still clear one metre promptly from a standstill");
            Assert.Greater(emptyAt, 3.3f, "90 energy / 25 drain ≈ 3.6 s burn");
            Assert.Less(emptyAt, 4.0f, "energy should be exhausted near 3.6 s");

            // The glide-jet contract: a full burn is a controlled climb, not a launch.
            //
            // These bounds are MEASURED, not predicted. They were first written blind
            // on 2026-08-03 (apex 20..70) because this test could never reach them —
            // it failed at the settle assert above, on the GroundProbe reach bug. With
            // that fixed, the first real reading of a Medium full dump was:
            //     apex 19.68 m · peak climb rate 14.00 m/s · burn 3.60 s
            // The peak climb rate sitting exactly on jetVerticalSoftCap is the proof
            // the clamp — not thrust — is what sets the ceiling, which is the whole
            // claim of the glide-jet pass.
            //
            // NOTE FOR THE DESIGN LANE: 19.68 m is well under the ~45 m the pass-2
            // note estimated for Light, and under the ~39 m a naive
            // (climb-to-cap + hold + ballistic-coast) integration predicts for Medium.
            // The jet does reach and hold its cap, so the gap is in the integration,
            // not in a jet that fails to fire. Whether ~20 m is the wanted number is a
            // feel decision, not a defect — F0057.
            //
            // The band is deliberately tight enough to be a regression detector: the
            // pre-pass rocket bought 86-110 m, so a vertical cap that drifts back up
            // leaves the band immediately, and a jet that cannot beat gravity fails
            // the floor.
            string flight = string.Format(
                " (measured apex {0:F2} m, peak climb rate {1:F2} m/s against a " +
                "jetVerticalSoftCap of {2:F2}, burn ended at {3:F2} s)",
                apex, peakClimbRate, _motor.jetVerticalSoftCap, emptyAt);
            Assert.Less(apex, 30f,
                "a full energy dump must not moon-launch — jetVerticalSoftCap drifted?" +
                flight);
            Assert.Greater(apex, 15f,
                "a full energy dump should still buy real altitude" + flight);
            Assert.AreEqual(_motor.jetVerticalSoftCap, peakClimbRate, 0.05f,
                "the climb must be limited by jetVerticalSoftCap, not by thrust — that " +
                "is the glide-jet claim, and it is what makes the apex bounds above " +
                "mean something" + flight);
        }

        [UnityTest]
        public IEnumerator Walk_ReachesFirewolfFourteenMetresPerSecond()
        {
            BuildRamp(0f);
            _player = BuildPlayer(new Vector3(0f, SurfaceY(0f, 0f) + 1f, 0f), "Heavy");
            for (int i = 0; i < 40; i++) yield return null;

            _motor.moveInput = Vector2.up;
            for (int i = 0; i < 30; i++) yield return null;

            float hSpeed = MathsUtil.Horizontal(_motor.Velocity).magnitude;
            Assert.AreEqual(14f, hSpeed, 0.15f,
                "all Tarsiege armors should use Firewolf's 14 m/s walk contract");
        }

        [UnityTest]
        public IEnumerator Dive_IsAvailableWhenEnergyIsEmpty_AndCostsNothing()
        {
            BuildRamp(0f);
            _player = BuildPlayer(new Vector3(0f, StageY + 80f, 0f), "Medium");
            yield return null;
            _energy.DrainUpTo(_energy.Value);
            Assert.IsTrue(_energy.IsStarved);

            _motor.skiHeld = true;
            float startEnergy = _energy.Value;
            for (int i = 0; i < 30; i++) yield return null;

            Assert.IsTrue(_motor.Diving,
                "Firewolf dive is aerodynamic and must work without jet fuel");
            Assert.GreaterOrEqual(_energy.Value, startEnergy,
                "diving must not spend the shared jet pool (normal regen may refill it)");
            Assert.Less(_motor.Velocity.y, -12f,
                "the 2x-gravity dive should commit downward within half a second");
        }

        [UnityTest]
        public IEnumerator SpaceTap_Hop_ReachesApex()
        {
            BuildRamp(0f); // flat ground, top surface at y = 0.5
            _player = BuildPlayer(new Vector3(0f, SurfaceY(0f, 0f) + 1f, 0f), "Medium");

            for (int i = 0; i < 40; i++) yield return null; // settle onto the ground
            Assert.IsTrue(_motor.Grounded, SettleReport("flat ground"));
            float startY = _player.transform.position.y;

            // Tap (no hold): the hop must survive grounded projection + snap.
            _motor.TryJump();
            float apex = 0f;
            for (int frame = 0; frame < 90; frame++) // 1.5 s: up, over, back down
            {
                yield return null;
                apex = Mathf.Max(apex, _player.transform.position.y - startY);
            }

            Assert.GreaterOrEqual(apex, 0.7f, "tap-hop should reach a ballistic apex (~0.9 m)");
            Assert.IsTrue(_motor.Grounded, "player should have re-landed after the hop");
        }

        [UnityTest]
        public IEnumerator Ski_Downhill_ShiftHeld_JetDoesNotFire()
        {
            BuildRamp(30f);
            _player = BuildPlayer(new Vector3(0f, SurfaceY(30f, -100f) + 1f, -100f), "Light");

            for (int i = 0; i < 40; i++) yield return null; // fall + land, no input
            Assert.IsTrue(_motor.Grounded, "player should have settled onto the ramp");

            // SHIFT held while skiing downhill: slope does the work, jets stay cold —
            // the ski key alone must never route into the jet path.
            _motor.skiHeld = true;
            for (int frame = 0; frame < 180; frame++) // 3 s
            {
                yield return null;
                Assert.IsFalse(_motor.Jetting, "jet must not fire while skiing downhill on shift");
            }
            Assert.AreEqual(_energy.capacity, _energy.Value, 0.01f,
                "downhill skiing must not spend energy");
            Assert.Greater(_motor.Speed, 20f, "downhill ski should still be gaining speed");
        }

        [UnityTest]
        public IEnumerator Ski_Downhill_SpaceAlsoHeld_GroundedJetGateHolds()
        {
            BuildRamp(30f);
            _player = BuildPlayer(new Vector3(0f, SurfaceY(30f, -100f) + 1f, -100f), "Light");

            for (int i = 0; i < 40; i++) yield return null; // fall + land, no input
            Assert.IsTrue(_motor.Grounded, "player should have settled onto the ramp");

            // Shift (ski) + space (jet) together while carving downhill: the grounded
            // jet gate (steep slope, moving downhill) must keep the jets cold so the
            // free ski line is never taxed by an accidental space hold.
            _motor.skiHeld = true;
            _motor.spaceHeld = true;
            for (int frame = 0; frame < 180; frame++) // 3 s
            {
                yield return null;
                Assert.IsFalse(_motor.Jetting,
                    "grounded-jet gate must hold while skiing downhill even with space held");
            }
            Assert.AreEqual(_energy.capacity, _energy.Value, 0.01f,
                "downhill ski + held space must not spend energy while grounded");
            Assert.Greater(_motor.Speed, 20f, "downhill ski should still be gaining speed");
        }

        [UnityTest]
        public IEnumerator Airborne_HorizontalMomentumIsPreserved()
        {
            BuildRamp(0f);
            _player = BuildPlayer(new Vector3(0f, StageY + 80f, 0f), "Light"); // high in the air
            yield return null;

            _motor.SetVelocity(new Vector3(40f, 0f, 0f));
            for (int frame = 0; frame < 60; frame++) // 1 s of freefall
                yield return null;

            float hSpeed = MathsUtil.Horizontal(_motor.Velocity).magnitude;
            Assert.Greater(hSpeed, 39.2f, "air should not bleed horizontal momentum (<2% loss)");
        }

        [UnityTest]
        public IEnumerator JetpackPhaseFour_MediumSkiInputsStayGroundCoupledAndFinite()
        {
            BuildRamp(0f);
            var prefab = Resources.Load<GameObject>("Prefabs/Player/Player");
            Assert.IsNotNull(prefab, "forged Player prefab missing");
            _player = Object.Instantiate(prefab, new Vector3(0f, SurfaceY(0f, 0f) + 1f, 0f),
                Quaternion.identity);
            _motor = _player.GetComponent<PlayerMotor>();
            _energy = _player.GetComponent<EnergyPool>();
            // The forged prefab carries a GroundProbe that only a session binds
            // (RespawnManager / SimulationHostBootstrap). Unbound, the probe is
            // fail-closed and every motor tick throws — and because PlayMode tests
            // share one play session, that exception was being attributed to whichever
            // test ran next (VehicleRespawn*, VisualHarness, WorldQuerySharedScene).
            // Bind it here exactly as ArmorTierTests does with the same prefab.
            var probe = _player.GetComponent<GroundProbe>();
            if (probe != null) probe.BindWorldQuery(new OfflineWorldQuery());
            var relay = _player.GetComponent<PlayerInputRelay>();
            // PlayerMotor intentionally reads the relay even while that component is
            // disabled, so remove it to give this deterministic test direct input.
            if (relay != null) Object.Destroy(relay);
            var motion = _player.GetComponent<JetpackMotionState>();
            var controller = _player.GetComponent<JetpackVisualController>();
            var cameraMode = _player.GetComponent<CameraModeController>();
            Assert.IsNotNull(motion);
            Assert.IsNotNull(controller);
            Assert.IsNotNull(cameraMode);

            for (int i = 0; i < 45; i++) yield return null;
            Assert.IsTrue(_motor.Grounded, SettleReport("flat ground (forged prefab)"));
            cameraMode.SetMode(true);
            _motor.skiHeld = true;

            Vector2[] inputs =
            {
                Vector2.up, Vector2.right, Vector2.down, Vector2.left
            };
            foreach (Vector2 input in inputs)
            {
                for (int frame = 0; frame < 42; frame++)
                {
                    _motor.moveInput = input;
                    _motor.skiHeld = true;
                    yield return null;
                }

                Assert.AreEqual(JetpackPosture.Ski, motion.Current.posture,
                    "Ski posture dropped for input " + input);
                int emittingMainRibbons = 0;
                foreach (RibbonTrail ribbon in controller.JetpackRoot
                             .GetComponentsInChildren<RibbonTrail>(true))
                    if (!ribbon.VortexMode && ribbon.Emitting &&
                        ribbon.LivePointCount > 0)
                        emittingMainRibbons++;
                Assert.AreEqual(4, emittingMainRibbons,
                    "All four long ribbons must remain live while skiing.");
                Assert.IsNotNull(motion.Current.nozzleGroundProx);
                Assert.AreEqual(4, motion.Current.nozzleGroundProx.Length);
                Assert.Greater(Mathf.Max(
                        Mathf.Max(motion.Current.nozzleGroundProx[0],
                            motion.Current.nozzleGroundProx[1]),
                        Mathf.Max(motion.Current.nozzleGroundProx[2],
                            motion.Current.nozzleGroundProx[3])),
                    0f, "No nozzle saw the ground for input " + input);

                Transform root = controller.JetpackRoot;
                Assert.IsTrue(IsFinite(root.localRotation));
                foreach (string corner in new[] { "UL", "UR", "LL", "LR" })
                {
                    Transform pivot = FindDeep(root, "JetPivot_Medium_" + corner);
                    Assert.IsNotNull(pivot);
                    Assert.IsTrue(IsFinite(pivot.localPosition));
                    Assert.IsTrue(IsFinite(pivot.localRotation));
                }

                if (input == Vector2.right)
                    CaptureJetpack(_player.transform,
                        "phase4_right_carve.png");
                else if (input == Vector2.left)
                    CaptureJetpack(_player.transform,
                        "phase4_left_carve.png");
            }
        }

[UnityTest]
        public IEnumerator ThirdPersonChaseFraming_UsesThirtyPercentSpeedPinch()
        {
            BuildRamp(0f);
            var prefab = Resources.Load<GameObject>("Prefabs/Player/Player");
            Assert.IsNotNull(prefab, "forged Player prefab missing");
            _player = Object.Instantiate(prefab,
                new Vector3(0f, SurfaceY(0f, 0f) + 1f, 0f),
                Quaternion.identity);
            _motor = _player.GetComponent<PlayerMotor>();
            _energy = _player.GetComponent<EnergyPool>();

            var probe = _player.GetComponent<GroundProbe>();
            if (probe != null) probe.BindWorldQuery(new OfflineWorldQuery());
            var relay = _player.GetComponent<PlayerInputRelay>();
            if (relay != null) Object.Destroy(relay);

            var cameraMode = _player.GetComponent<CameraModeController>();
            Assert.IsNotNull(cameraMode);
            Assert.AreEqual(4.05f, cameraMode.chaseDistance, 0.0001f,
                "3P rest distance must stay 50% farther than the prior 2.7 m framing.");
            Assert.AreEqual(0.105f, cameraMode.chaseHeightBoost, 0.0001f,
                "3P speed height pinch must stay at 30% of the old value.");
            Assert.AreEqual(0.075f, cameraMode.chaseSpeedPullIn, 0.0001f,
                "3P speed boom pinch must stay at 30% of the old value.");

            for (int frame = 0; frame < 45; frame++) yield return null;
            Assert.IsTrue(_motor.Grounded, SettleReport("flat ground (forged prefab)"));
            _motor.SetVelocity(Vector3.zero);

            cameraMode.SetMode(true);
            for (int frame = 0; frame < 10; frame++) yield return null;

            var follow = _player.GetComponentInChildren<CinemachineFollow>(true);
            var deoccluder = _player.GetComponentInChildren<CinemachineDeoccluder>(true);
            var decollider = _player.GetComponentInChildren<CinemachineDecollider>(true);
            Assert.IsNotNull(follow, "PlayerChaseCam has no CinemachineFollow.");
            Assert.IsNotNull(deoccluder, "PlayerChaseCam has no CinemachineDeoccluder.");
            Assert.IsNotNull(decollider, "PlayerChaseCam has no CinemachineDecollider.");
            // Occlusion handling as playtested 2026-09-02: PullCameraForward dollies IN
            // along the boom so the player never leaves frame (PreserveCameraDistance
            // orbited the camera sideways into boulder fields), with the gentler
            // trigger/smoothing that strategy wants.
            Assert.AreEqual(CinemachineDeoccluder.ObstacleAvoidance.ResolutionStrategy.PullCameraForward,
                deoccluder.AvoidObstacles.Strategy,
                "Occlusion must pull the boom in along its axis, not orbit around the obstacle.");
            Assert.AreEqual(0.15f, deoccluder.AvoidObstacles.MinimumOcclusionTime, 0.0001f);
            Assert.AreEqual(0.25f, deoccluder.AvoidObstacles.SmoothingTime, 0.0001f);
            Assert.AreEqual(0.35f, deoccluder.AvoidObstacles.DampingWhenOccluded, 0.0001f);
            Assert.AreEqual(0.20f, decollider.Decollision.SmoothingTime, 0.0001f);
            Assert.AreEqual(0.85f, decollider.TerrainResolution.Damping, 0.0001f,
                "terrain push-up damping must stay heavy or carving a bowl pumps the boom");
            // Follow tuning is authored by PrefabForge and ships SERIALIZED — there is
            // no runtime override any more, so these read the prefab, not a Start()
            // stamp. LockToTarget (not ...WithWorldUp) is what lets the boom swing
            // with mouse pitch.
            Assert.AreEqual(Unity.Cinemachine.TargetTracking.BindingMode.LockToTarget,
                follow.TrackerSettings.BindingMode,
                "PlayerChaseCam must bind LockToTarget so the boom follows aim pitch.");
            Assert.That(follow.TrackerSettings.PositionDamping,
                Is.EqualTo(new Vector3(0.09f, 0.15f, 0.09f)),
                "3P chase position damping must stay at 30% of the old value.");
            Assert.That(follow.TrackerSettings.RotationDamping,
                Is.EqualTo(new Vector3(0f, 0.075f, 0f)),
                "3P chase rotation damping must stay at 30% of the old value.");
            Assert.AreEqual(0.3f, follow.TrackerSettings.QuaternionDamping, 0.0001f,
                "3P chase quaternion damping must stay at 30% of the old value.");
            Vector3 offsetAtRest = follow.FollowOffset;
            Assert.That(offsetAtRest.z, Is.EqualTo(-4.05f).Within(0.0001f));

            _motor.enabled = false;
            _motor.SetVelocity(new Vector3(120f, 35f, 0f));
            for (int frame = 0; frame < 120; frame++) yield return null;
            Vector3 offsetAtSpeed = follow.FollowOffset;

            Assert.That(offsetAtSpeed.x, Is.EqualTo(offsetAtRest.x).Within(0.0001f));
            Assert.That(offsetAtSpeed.y,
                Is.EqualTo(offsetAtRest.y + cameraMode.chaseHeightBoost).Within(0.001f));
            Assert.That(offsetAtSpeed.z,
                Is.EqualTo(offsetAtRest.z * (1f - cameraMode.chaseSpeedPullIn))
                    .Within(0.001f));
        }

        [UnityTest]
        public IEnumerator JetpackSkiLaunchAndMagneticReseatWorkAtFourFourTwoPods()
        {
            BuildRamp(0f);
            var prefab = Resources.Load<GameObject>("Prefabs/Player/Player");
            Assert.IsNotNull(prefab);
            foreach (string tier in new[] { "Light", "Medium", "Heavy" })
            {
                _player = Object.Instantiate(prefab,
                    new Vector3(0f, SurfaceY(0f, 0f) + 1f, 0f),
                    Quaternion.identity);
                _motor = _player.GetComponent<PlayerMotor>();
                var probe = _player.GetComponent<GroundProbe>();
                if (probe != null) probe.BindWorldQuery(new OfflineWorldQuery());
                var relay = _player.GetComponent<PlayerInputRelay>();
                if (relay != null) Object.Destroy(relay);
                _motor.ApplyArmor(LoadArmor(tier));
                var controller = _player.GetComponent<JetpackVisualController>();
                var electricField = _player.GetComponentInChildren<JetpackSkiElectricField>(true);
                Assert.IsNotNull(controller);
                Assert.IsNotNull(electricField);
                bool reseated = false;
                controller.SkiReseated += () => reseated = true;

                for (int frame = 0; frame < 45; frame++) yield return null;
                Assert.IsTrue(_motor.Grounded, tier + " failed to settle.");
                Assert.AreEqual(0, electricField.ActiveBoltCount,
                    tier + " electricity appeared before rotor spin.");
                _motor.skiHeld = true;
                for (int frame = 0; frame < 60; frame++) yield return null;

                Assert.AreEqual(2, controller.SkiRotorCount,
                    tier + " must deploy exactly two ski rails.");
                Assert.IsTrue(controller.SkiDeployed,
                    tier + " ski platform did not finish deploying.");
                Assert.Less(controller.SkiBoardCenter.y,
                    _player.transform.position.y,
                    tier + " ski platform must remain below the feet.");
                Assert.IsTrue(controller.SkiSurfaceContact,
                    tier + " ski suspension did not acquire the terrain.");
                Assert.Greater(electricField.ActiveBoltCount, 0,
                    tier + " ski electricity did not activate with rotor spin.");

                _motor.skiHeld = false;
                for (int frame = 0; frame < 75; frame++) yield return null;
                Assert.That(controller.SkiDeployment01, Is.LessThan(0.001f),
                    tier + " magnetic return did not exactly reseat.");
                Assert.IsTrue(reseated,
                    tier + " did not emit its hard-reseat completion event.");
                Assert.AreEqual(0, electricField.ActiveBoltCount,
                    tier + " electricity remained after magnetic reseat.");

                Object.Destroy(_player);
                _player = null;
                yield return null;
            }
        }

        [UnityTest]
        public IEnumerator ApprovedHeavyWakeIsOneLongBraidedPairFromTwoOpenWings()
        {
            var prefab = Resources.Load<GameObject>("Prefabs/Player/Player");
            Assert.IsNotNull(prefab, "forged Player prefab missing");

            Terrain terrain = Terrain.activeTerrain;
            Vector3 launch = new Vector3(0f, StageY + 35f, 0f);
            if (terrain != null)
            {
                Vector3 terrainPosition = terrain.transform.position;
                Vector3 terrainSize = terrain.terrainData.size;
                launch.x = terrainPosition.x + terrainSize.x * 0.48f;
                launch.z = terrainPosition.z + terrainSize.z * 0.42f;
                launch.y = terrain.SampleHeight(launch) + terrainPosition.y + 55f;
            }

            _player = Object.Instantiate(prefab, launch, Quaternion.identity);
            _motor = _player.GetComponent<PlayerMotor>();
            _energy = _player.GetComponent<EnergyPool>();
            var probe = _player.GetComponent<GroundProbe>();
            if (probe != null) probe.BindWorldQuery(new OfflineWorldQuery());
            var relay = _player.GetComponent<PlayerInputRelay>();
            if (relay != null) Object.Destroy(relay);

            ArmorDefinition heavy = LoadArmor("Heavy");
            _motor.ApplyArmor(heavy);
            _energy.SetFull();
            var controller = _player.GetComponent<JetpackVisualController>();
            Assert.IsNotNull(controller);
            controller.ApplyArmorProfile(heavy);
            controller.RefreshTeamMaterials();
            var cameraMode = _player.GetComponent<CameraModeController>();
            Assert.IsNotNull(cameraMode);
            cameraMode.SetMode(true);

            // Presentation culls Wake work beyond 90 m from its view camera. The
            // shared PlayMode scene's MainCamera can be kilometres from this rig, so
            // bind a tiny tracking camera exactly where a real local player camera is.
            var rangeCameraGo = new GameObject("ApprovedWakeRangeCamera");
            rangeCameraGo.transform.SetParent(_player.transform, false);
            var rangeCamera = rangeCameraGo.AddComponent<Camera>();
            rangeCamera.enabled = false;
            typeof(JetpackVisualController)
                .GetField("_viewCamera", System.Reflection.BindingFlags.Instance |
                    System.Reflection.BindingFlags.NonPublic)
                .SetValue(controller, rangeCamera);
            var ribbonViewField = typeof(RibbonTrail).GetField("_viewCamera",
                System.Reflection.BindingFlags.Instance |
                System.Reflection.BindingFlags.NonPublic);
            foreach (RibbonTrail ribbon in controller.JetpackRoot
                         .GetComponentsInChildren<RibbonTrail>(true))
                ribbonViewField.SetValue(ribbon, rangeCamera);

            _player.transform.rotation = Quaternion.LookRotation(Vector3.forward, Vector3.up);
            _motor.SetVelocity(Vector3.forward * 38f + Vector3.up * 2f);
            _motor.moveInput = Vector2.up;
            _motor.spaceHeld = true;

            // Let the solver fully open the two Heavy wings and lay down enough route
            // to show the approved 4.8-second Wake instead of a short exhaust puff.
            for (int frame = 0; frame < 150; frame++) yield return null;
            cameraMode.SetMode(true); // Start may restore first person after our setup call.
            yield return null;

            RibbonTrail[] live = controller.JetpackRoot
                .GetComponentsInChildren<RibbonTrail>(true);
            int mainCount = 0;
            int emittingCount = 0;
            foreach (RibbonTrail ribbon in live)
            {
                if (ribbon.VortexMode || !ribbon.gameObject.activeInHierarchy) continue;
                mainCount++;
                if (ribbon.Emitting && ribbon.LivePointCount > 0) emittingCount++;
                Assert.Greater(ribbon.LivePointCount, 24,
                    "The Heavy Wake must contain a visibly long route.");
                Assert.Greater(ribbon.EnvelopeMesh.vertexCount, 100,
                    "The Heavy Wake envelope mesh must be renderable.");
                Assert.That(ribbon.Lifetime, Is.EqualTo(4.8f).Within(0.0001f));
                Assert.That(ribbon.EnvelopeWidth, Is.EqualTo(1.15f).Within(0.0001f));
            }
            Assert.AreEqual(2, controller.PodCount,
                "Heavy must have exactly two physical wings.");
            Assert.AreEqual(2, mainCount,
                "Heavy must have exactly one paired Wake, not four strands.");
            Assert.AreEqual(2, emittingCount,
                "Both Heavy back-jet ribbons must remain live in flight.");

            CaptureJetpack(_player.transform, "approved_heavy_rig_close.png");
            // The wide proof camera must step outside the runtime 90 m budget to fit
            // the whole route. Raise only this test instance's cull budget so moving
            // the proof camera cannot clear the very mesh it is about to validate.
            typeof(JetpackVisualController)
                .GetField("maxRibbonDistance", System.Reflection.BindingFlags.Instance |
                    System.Reflection.BindingFlags.NonPublic)
                .SetValue(controller, 10000f);
            rangeCameraGo.transform.SetParent(null, true);
            rangeCamera.enabled = true;
            rangeCameraGo.AddComponent<AudioListener>();
            PositionHeavyWakeCamera(rangeCamera, _player.transform, true);
            yield return null; // rebuild every ribbon billboard toward this view
            AssertPlayerIsInCapture(rangeCamera, _player.transform, "wide");
            CaptureHeavyWake(rangeCamera, "heavy_braided_wake_wide.png");
            PositionHeavyWakeCamera(rangeCamera, _player.transform, false);
            yield return null;
            AssertPlayerIsInCapture(rangeCamera, _player.transform, "close");
            CaptureHeavyWake(rangeCamera, "heavy_braided_wake_close.png");
            Object.Destroy(rangeCameraGo);
        }

        static void CaptureJetpack(Transform player, string fileName)
        {
            string folder = Path.Combine(Application.dataPath,
                "Screenshots", "JetpackPhase4");
            Directory.CreateDirectory(folder);
            var cameraGo = new GameObject("Phase4CaptureCamera");
            var camera = cameraGo.AddComponent<Camera>();
            var target = new RenderTexture(1280, 720, 24,
                RenderTextureFormat.ARGB32);
            var image = new Texture2D(1280, 720, TextureFormat.RGB24, false);
            camera.clearFlags = CameraClearFlags.Skybox;
            camera.fieldOfView = 42f;
            camera.transform.position = player.TransformPoint(
                new Vector3(0f, 1.95f, -4.2f));
            camera.transform.LookAt(player.TransformPoint(
                new Vector3(0f, 1.35f, 0f)), Vector3.up);
            camera.targetTexture = target;
            camera.Render();
            RenderTexture previous = RenderTexture.active;
            RenderTexture.active = target;
            image.ReadPixels(new Rect(0f, 0f, 1280f, 720f), 0, 0, false);
            image.Apply(false, false);
            File.WriteAllBytes(Path.Combine(folder, fileName), image.EncodeToPNG());
            RenderTexture.active = previous;
            camera.targetTexture = null;
            target.Release();
            Object.DestroyImmediate(image);
            Object.DestroyImmediate(target);
            Object.DestroyImmediate(cameraGo);
        }

        static void PositionHeavyWakeCamera(Camera camera, Transform player, bool wide)
        {
            Vector3 travel = Vector3.ProjectOnPlane(
                player.GetComponent<PlayerMotor>().Velocity, Vector3.up).normalized;
            if (travel.sqrMagnitude < 0.01f) travel = player.forward;
            Vector3 side = Vector3.Cross(Vector3.up, travel).normalized;
            camera.fieldOfView = wide ? 52f : 43f;
            camera.aspect = 16f / 9f;


            if (!wide)
            {
                Vector3 closeTarget = player.position - travel * 15f + Vector3.up * 1.5f;
                camera.transform.position = closeTarget + side * 31f + Vector3.up * 8f;
                camera.transform.LookAt(closeTarget, Vector3.up);
                return;
            }

            bool hasBounds = false;
            Bounds liveBounds = new Bounds(player.position, Vector3.zero);
            foreach (Renderer renderer in player.GetComponentsInChildren<Renderer>(true))
            {
                if (!renderer.enabled || !renderer.gameObject.activeInHierarchy ||
                    renderer is ParticleSystemRenderer)
                    continue;
                Bounds candidate = renderer.bounds;
                if (!float.IsFinite(candidate.center.x) ||
                    !float.IsFinite(candidate.extents.magnitude) ||
                    candidate.extents.magnitude > 500f)
                    continue;
                if (!hasBounds)
                {
                    liveBounds = candidate;
                    hasBounds = true;
                }
                else liveBounds.Encapsulate(candidate);
            }

            float radius = Mathf.Max(12f, liveBounds.extents.magnitude);
            float distance = radius / Mathf.Tan(camera.fieldOfView * 0.5f * Mathf.Deg2Rad)
                * 1.18f;
            Vector3 target = liveBounds.center;
            camera.transform.position = target + side * distance +
                Vector3.up * Mathf.Min(radius * 0.24f, 26f);
            camera.transform.LookAt(target, Vector3.up);
        }

        static void AssertPlayerIsInCapture(Camera camera, Transform player, string framing)
        {
            Vector3 viewport = camera.WorldToViewportPoint(
                player.position + Vector3.up * 1.2f);
            Assert.Greater(viewport.z, 0f, framing + " camera points behind the Heavy.");
            Assert.That(viewport.x, Is.InRange(0.02f, 0.98f),
                framing + " camera misses the Heavy horizontally: " + viewport);
            Assert.That(viewport.y, Is.InRange(0.02f, 0.98f),
                framing + " camera misses the Heavy vertically: " + viewport);
        }

        static void CaptureHeavyWake(Camera camera, string fileName)
        {
            string folder = Path.Combine(Application.dataPath,
                "Screenshots", "ApprovedWake");
            Directory.CreateDirectory(folder);
            var target = new RenderTexture(1920, 1080, 24,
                RenderTextureFormat.ARGB32);
            var image = new Texture2D(1920, 1080, TextureFormat.RGB24, false);
            camera.clearFlags = CameraClearFlags.Skybox;
            camera.nearClipPlane = 0.1f;
            camera.farClipPlane = 5000f;
            camera.targetTexture = target;
            camera.Render();
            RenderTexture previous = RenderTexture.active;
            RenderTexture.active = target;
            image.ReadPixels(new Rect(0f, 0f, 1920f, 1080f), 0, 0, false);
            image.Apply(false, false);
            File.WriteAllBytes(Path.Combine(folder, fileName), image.EncodeToPNG());
            RenderTexture.active = previous;
            camera.targetTexture = null;
            target.Release();
            Object.DestroyImmediate(image);
            Object.DestroyImmediate(target);
        }

        static bool IsFinite(Vector3 value) =>
            float.IsFinite(value.x) && float.IsFinite(value.y) &&
            float.IsFinite(value.z);

        static bool IsFinite(Quaternion value) =>
            float.IsFinite(value.x) && float.IsFinite(value.y) &&
            float.IsFinite(value.z) && float.IsFinite(value.w);

        static Transform FindDeep(Transform root, string name)
        {
            foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
                if (child.name == name) return child;
            return null;
        }
    }
}
