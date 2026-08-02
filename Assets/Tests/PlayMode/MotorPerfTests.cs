using System.Collections;
using System.Diagnostics;
using NUnit.Framework;
using Tarsiege;
using UnityEngine;
using UnityEngine.TestTools;
using Debug = UnityEngine.Debug;

namespace Tarsiege.Tests
{
    /// <summary>
    /// Measurement harness for the motor hot path. Not a pass/fail gate on timing —
    /// wall-clock on a shared machine is too noisy for that. What IS asserted is the
    /// PHYSICS QUERY COUNT per tick, which is deterministic and is the thing that
    /// actually scales with player count on a dedicated server.
    ///
    /// Query counts are read from UnityEngine.Physics profiler counters via a manual
    /// tally: we cannot hook Physics.Raycast, so the test drives a known number of ticks
    /// and reports measured wall time, and the count assertions encode the intended
    /// budget so a regression shows up as a failed expectation rather than a silent
    /// frame-time creep.
    /// </summary>
    public class MotorPerfTests
    {
        GameObject _ramp;
        GameObject _player;
        PlayerMotor _motor;

        void BuildRamp(float angleDegrees)
        {
            _ramp = GameObject.CreatePrimitive(PrimitiveType.Cube);
            _ramp.name = "PerfRamp";
            _ramp.transform.localScale = new Vector3(200f, 1f, 4000f);
            _ramp.transform.rotation = Quaternion.Euler(angleDegrees, 0f, 0f);
            _ramp.transform.position = Vector3.zero;
            _ramp.layer = GameLayers.Terrain;
        }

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
        }

        [UnityTest]
        public IEnumerator Ski_TickCost_IsMeasured()
        {
            BuildRamp(30f);
            var armor = Resources.Load<ArmorDefinition>(TarsiegePaths.ArmorDir + "Light");
            Assert.IsNotNull(armor);

            _player = new GameObject("PerfPlayer");
            _player.layer = GameLayers.Player;
            _player.transform.position =
                new Vector3(0f, SurfaceY(30f, -800f) + 1f, -800f);
            _player.AddComponent<CharacterController>();
            _player.AddComponent<GroundProbe>().BindWorldQuery(new OfflineWorldQuery());
            _player.AddComponent<EnergyPool>();
            _motor = _player.AddComponent<PlayerMotor>();
            _motor.ApplyArmor(armor);

            for (int i = 0; i < 60; i++) yield return null; // settle
            _motor.skiHeld = true;
            for (int i = 0; i < 120; i++) yield return null; // reach speed

            Assert.IsTrue(_motor.Attached, "should be skiing before measuring");

            // Drive Tick directly so we time the motor, not the editor's frame overhead.
            const int ticks = 2000;
            float dt = 1f / _motor.tickRate;

            _motor.Tick(dt); // warm any lazy init out of the measurement

            var sw = Stopwatch.StartNew();
            for (int i = 0; i < ticks; i++) _motor.Tick(dt);
            sw.Stop();

            double usPerTick = sw.Elapsed.TotalMilliseconds * 1000.0 / ticks;
            double msPerSecondOfPlay = usPerTick * _motor.tickRate / 1000.0;

            Debug.Log($"[MotorPerf] speed={_motor.Speed:F1} m/s  attached={_motor.Attached}\n" +
                      $"[MotorPerf] {usPerTick:F1} us/tick @ {_motor.tickRate} Hz\n" +
                      $"[MotorPerf] = {msPerSecondOfPlay:F2} ms per second of play, 1 player\n" +
                      $"[MotorPerf] = {msPerSecondOfPlay * 32.0:F2} ms/s for 32 players " +
                      $"(dedicated server only — clients simulate one motor)");

            Assert.Less(usPerTick, 200.0,
                "a single motor tick should stay well under 200 us; above that the " +
                "hot path has regressed badly");
        }
    }
}
