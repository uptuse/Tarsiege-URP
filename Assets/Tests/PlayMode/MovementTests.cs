using System.Collections;
using NUnit.Framework;
using Tarsiege;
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
            _ramp.transform.position = Vector3.zero;
            _ramp.layer = GameLayers.Terrain;
        }

        GameObject BuildPlayer(Vector3 position, string armorName)
        {
            var armor = LoadArmor(armorName);
            var go = new GameObject("TestPlayer");
            go.layer = GameLayers.Player;
            go.transform.position = position;
            go.AddComponent<CharacterController>();
            go.AddComponent<GroundProbe>();
            _energy = go.AddComponent<EnergyPool>();
            _motor = go.AddComponent<PlayerMotor>();
            _motor.ApplyArmor(armor);
            _energy.SetFull(); // capacity changed after Awake — start the pool at the armor's cap
            return go;
        }

        /// <summary>Ramp top-surface height at z (plane n·p = 0.5, n = (0, cos a, sin a)).</summary>
        static float SurfaceY(float angleDegrees, float z)
        {
            return (0.5f - Mathf.Sin(angleDegrees * Mathf.Deg2Rad) * z)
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
            for (int frame = 0; frame < 240; frame++) // 4 s at 60 Hz
            {
                yield return null;
                float speed = _motor.Speed;
                if (frame > 30 && speed < lastSpeed - 0.5f) decreases++;
                lastSpeed = speed;
            }

            Assert.Greater(lastSpeed, 30f, "skiing 4 s down a 30° slope should reach ~10 m/s² gain");
            Assert.Less(lastSpeed, 55f, "ski gain should stay in the physical envelope");
            Assert.LessOrEqual(decreases, 6, "speed should climb monotonically while skiing downhill");
        }

        [UnityTest]
        public IEnumerator Jetpack_GroundedHold_LiftsOffQuickly()
        {
            BuildRamp(0f); // flat ground, top surface at y = 0.5
            _player = BuildPlayer(new Vector3(0f, 1.5f, 0f), "Medium");
            Assert.Greater(_motor.armor.jetThrust, _motor.gravity,
                "Medium jetThrust must exceed gravity — stale armor asset? re-run ForgeGameAssets");

            for (int i = 0; i < 40; i++) yield return null; // settle onto the ground
            Assert.IsTrue(_motor.Grounded, "player should have settled on flat ground");
            float startY = _player.transform.position.y;

            // Hold space (jet) from a grounded standstill: lift-off → sustained climb.
            _motor.spaceHeld = true;
            float airborneAt = -1f;
            float emptyAt = -1f;
            float t = 0f;
            for (int frame = 0; frame < 330; frame++) // 5.5 s
            {
                yield return null;
                t += Time.deltaTime;
                if (airborneAt < 0f && !_motor.Grounded &&
                    _player.transform.position.y - startY > 1.0f)
                    airborneAt = t;
                if (emptyAt < 0f && _energy.IsStarved)
                    emptyAt = t;
            }

            Assert.Greater(airborneAt, 0f, "holding space on flat ground should lift off");
            Assert.Less(airborneAt, 0.75f,
                "Firewolf's 40 m/s² jet should clear one metre promptly");
            Assert.Greater(emptyAt, 3.3f, "90 energy / 25 drain ≈ 3.6 s burn");
            Assert.Less(emptyAt, 4.0f, "energy should be exhausted near 3.6 s");
        }

        [UnityTest]
        public IEnumerator Walk_ReachesFirewolfFourteenMetresPerSecond()
        {
            BuildRamp(0f);
            _player = BuildPlayer(new Vector3(0f, 1.5f, 0f), "Heavy");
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
            _player = BuildPlayer(new Vector3(0f, 80f, 0f), "Medium");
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
            _player = BuildPlayer(new Vector3(0f, 1.5f, 0f), "Medium");

            for (int i = 0; i < 40; i++) yield return null; // settle onto the ground
            Assert.IsTrue(_motor.Grounded, "player should have settled on flat ground");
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
            _player = BuildPlayer(new Vector3(0f, 80f, 0f), "Light"); // high in the air
            yield return null;

            _motor.SetVelocity(new Vector3(40f, 0f, 0f));
            for (int frame = 0; frame < 60; frame++) // 1 s of freefall
                yield return null;

            float hSpeed = MathsUtil.Horizontal(_motor.Velocity).magnitude;
            Assert.Greater(hSpeed, 39.2f, "air should not bleed horizontal momentum (<2% loss)");
        }
    }
}
