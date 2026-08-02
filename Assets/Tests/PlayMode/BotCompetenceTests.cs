using System.Collections;
using NUnit.Framework;
using Tarsiege;
using UnityEngine;
using UnityEngine.TestTools;

namespace Tarsiege.Tests.PlayMode
{
    /// <summary>
    /// Competence floors for the offline bot lane — inequalities, never golden
    /// values, so motor tuning changes fail as "speed 22 &lt; floor" rather than
    /// as bots quietly getting worse. Also the end-to-end proof that a
    /// relay-less avatar driven through BotIntent → DirectAvatarActuator →
    /// SetExternalInput actually moves under a probe bound to OfflineWorldQuery
    /// (the exact composition OfflineBotDirector ships).
    /// </summary>
    public class BotCompetenceTests
    {
        const float TickDt = 1f / 60f;

        GameObject _ground;
        GameObject _ramp;
        GameObject _botGo;
        OfflineWorldQuery _world;

        [SetUp]
        public void SetUp()
        {
            Time.captureDeltaTime = TickDt;
            Physics.gravity = new Vector3(0f, -20f, 0f);
            _world = new OfflineWorldQuery();

            _ground = GameObject.CreatePrimitive(PrimitiveType.Cube);
            _ground.name = "BotTest_Ground";
            _ground.layer = GameLayers.Terrain;
            _ground.transform.position = new Vector3(0f, -0.5f, 0f);
            _ground.transform.localScale = new Vector3(600f, 1f, 600f);

            // 30-degree ski ramp, wide enough that steering wobble stays on it.
            _ramp = GameObject.CreatePrimitive(PrimitiveType.Cube);
            _ramp.name = "BotTest_Ramp";
            _ramp.layer = GameLayers.Terrain;
            _ramp.transform.position = new Vector3(0f, 40f, 120f);
            _ramp.transform.rotation = Quaternion.Euler(-30f, 0f, 0f);
            _ramp.transform.localScale = new Vector3(80f, 1f, 200f);

            Physics.SyncTransforms();
        }

        [TearDown]
        public void TearDown()
        {
            Time.captureDeltaTime = 0f;
            if (_botGo != null) Object.Destroy(_botGo);
            Object.Destroy(_ground);
            Object.Destroy(_ramp);
        }

        PlayerAvatar BuildBotAvatar(Vector3 position)
        {
            var prefab = Resources.Load<GameObject>(TarsiegePaths.PlayerPrefabDir + "Player");
            Assert.That(prefab, Is.Not.Null, "forged Player prefab must exist (run ForgePrefabs)");

            _botGo = Object.Instantiate(prefab, position, Quaternion.identity);

            // The same strip OfflineBotDirector performs: the relay would
            // repossess skiHeld, and a live vcam would steal the camera brain.
            Object.Destroy(_botGo.GetComponent<PlayerInputRelay>());
            foreach (var cam in _botGo.GetComponentsInChildren<Unity.Cinemachine.CinemachineCamera>(true))
                Object.Destroy(cam);

            var avatar = _botGo.GetComponent<PlayerAvatar>();
            var probe = _botGo.GetComponent<GroundProbe>();
            probe.BindWorldQuery(_world);
            avatar.motor.Teleport(position, Vector3.zero);
            if (avatar.energy != null) avatar.energy.SetFull();
            return avatar;
        }

        [UnityTest]
        public IEnumerator Actuator_DrivesRelaylessAvatar_MotorReceivesIntent()
        {
            PlayerAvatar avatar = BuildBotAvatar(new Vector3(0f, 2f, 0f));
            yield return null; // let Awake/OnEnable settle

            var actuator = new DirectAvatarActuator(avatar);
            var intent = new BotIntent
            {
                MoveWorld = Vector3.forward,
                LookAt = avatar.transform.position + Vector3.forward * 50f,
                Ski = false,
                Jet = false,
                Fire = false,
            };
            actuator.Apply(intent);
            yield return null; // PlayerAvatar.Update consumes external input

            Assert.That(avatar.motor.moveInput.y, Is.GreaterThan(0.9f),
                "forward world intent must reach the motor as forward moveInput");
            Assert.That(Mathf.DeltaAngle(avatar.transform.eulerAngles.y, 0f),
                Is.EqualTo(0f).Within(1f), "yaw must face the look direction");
        }

        [UnityTest]
        public IEnumerator SkiFloor_BotRigOnRamp_Exceeds25ms()
        {
            // Spawn standing on the upper end of the 30° ramp face.
            Vector3 start = new Vector3(0f, 92f, 200f);
            PlayerAvatar avatar = BuildBotAvatar(start);
            yield return null;

            var actuator = new DirectAvatarActuator(avatar);
            float best = 0f;
            // 8 simulated seconds skiing down the fall line (-Z, downhill).
            for (int frame = 0; frame < 480; frame++)
            {
                var intent = new BotIntent
                {
                    MoveWorld = Vector3.back,
                    LookAt = avatar.transform.position + Vector3.back * 40f,
                    Ski = true,
                    Jet = false,
                };
                actuator.Apply(intent);
                yield return null;
                best = Mathf.Max(best, avatar.motor.Speed);
            }

            Assert.That(best, Is.GreaterThan(25f),
                $"ski floor: a bot on a 30° ramp must exceed 25 m/s (got {best:F1}). " +
                "If this regressed, ski tuning changed out from under the bots.");
        }
    }
}
