using System.Collections;

using System.Reflection;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Tarsiege.Simulation;

namespace Tarsiege.Tests
{
    public sealed class FixedStepEquivalenceTests
    {
        const float TickDt = 1f / 120f;
        const float RampAngle = 22f;

        GameObject _ramp;
        GameObject _framePlayer;
        GameObject _directPlayer;

        static float SurfaceY(float z)
        {
            return (0.5f - Mathf.Sin(RampAngle * Mathf.Deg2Rad) * z)
                   / Mathf.Cos(RampAngle * Mathf.Deg2Rad);
        }

        static PlayerMotor BuildPlayer(string name, Vector3 position)
        {
            ArmorDefinition armor =
                Resources.Load<ArmorDefinition>(TarsiegePaths.ArmorDir + "Light");
            Assert.IsNotNull(armor, "real Light armor asset is required");

            var go = new GameObject(name) { layer = GameLayers.Player };
            go.transform.position = position;
            go.AddComponent<CharacterController>();
            go.AddComponent<GroundProbe>().BindWorldQuery(new OfflineWorldQuery());
            EnergyPool energy = go.AddComponent<EnergyPool>();
            PlayerMotor motor = go.AddComponent<PlayerMotor>();
            motor.ApplyArmor(armor);
            energy.SetFull();
            return motor;
        }

        /// <summary>
        /// This file's own course. NOT <see cref="Tarsiege.Simulation.GoldenCourse"/>, and
        /// that is a recorded residual, not an oversight.
        /// </summary>
        /// <remarks>
        /// <para>
        /// C6 Part B unified the golden course into <c>GoldenCourse</c> and migrated
        /// <c>AttachmentDeterminismTests</c> onto it byte-identically. This copy was NOT
        /// migrated, because migrating it would change what this test measures rather than
        /// where it reads it from. The three differences, measured rather than recalled:
        /// </para>
        /// <list type="bullet">
        /// <item>move vector — this course carves left from tick 510 to the end; the golden
        /// course goes forward 450-599, carves left 600-719, then forward to 959;</item>
        /// <item>jet window — this course jets at [780,840); the golden course jets at
        /// [720,780) and holds ski through it;</item>
        /// <item>scene — this fixture uses a 160-wide ramp and sets
        /// <c>Physics.gravity = -20</c>; the golden course's reference geometry is 120 wide
        /// and inherits project gravity.</item>
        /// </list>
        /// <para>
        /// The ski windows do coincide ([300,450) in both). The assertions here — 0.02 m /
        /// 0.02 m/s and <c>attachmentMismatchFrames == 0</c> — are tolerances empirically
        /// tuned to THIS trajectory on THIS ramp, and no golden hash pins them, so a
        /// migration would be a silent re-tune of a passing gate. Unifying it is a deliberate
        /// change with its own re-measurement, not a refactor.
        /// </para>
        /// <para>
        /// <c>PhaseC1SimulationHostPlayModeTests.ApplyGoldenInput</c> is the same stream again
        /// and carries the same residual.
        /// </para>
        /// </remarks>
        static void ApplyCourseInput(PlayerMotor motor, int tick)
        {
            motor.moveInput = tick < 180
                ? new Vector2(0f, 1f)
                : tick < 300
                    ? new Vector2(0.7f, 0.7f)
                    : tick < 510
                        ? new Vector2(0f, 1f)
                        : new Vector2(-0.7f, 0.7f);
            motor.spaceHeld = (tick >= 300 && tick < 360) ||
                              (tick >= 780 && tick < 840);
            motor.skiHeld = !(tick >= 300 && tick < 450);
        }

        [SetUp]
        public void SetUp()
        {
            Time.captureDeltaTime = 1f / 60f;
            Physics.gravity = new Vector3(0f, -20f, 0f);

            _ramp = GameObject.CreatePrimitive(PrimitiveType.Cube);
            _ramp.name = "FixedStepGoldenRamp";
            _ramp.transform.localScale = new Vector3(160f, 1f, 900f);
            _ramp.transform.rotation = Quaternion.Euler(RampAngle, 0f, 0f);
            _ramp.layer = GameLayers.Terrain;
        }

        [TearDown]
        public void TearDown()
        {
            Time.captureDeltaTime = 0f;
            if (_framePlayer != null) Object.DestroyImmediate(_framePlayer);
            if (_directPlayer != null) Object.DestroyImmediate(_directPlayer);
            if (_ramp != null) Object.DestroyImmediate(_ramp);
        }

        [UnityTest]
        public IEnumerator SixtyHertzFrames_WithTwo120HertzTicks_MatchDirectGoldenCourse()
        {
            const float startZ = -300f;
            Vector3 start = new Vector3(0f, SurfaceY(startZ) + 1f, startZ);
            const int frameCount = 480;

            var framePositions = new List<Vector3>(frameCount);
            var frameVelocities = new List<Vector3>(frameCount);
            var frameAttachments = new List<bool>(frameCount);

            PlayerMotor frameMotor = BuildPlayer("FrameAccumulatorMotor", start);
            _framePlayer = frameMotor.gameObject;
            frameMotor.enableRenderInterpolation = false;
            Physics.SyncTransforms();

            long overrunCountBefore = SimulationDiagnostics.TickOverrunObservations;
            for (int frame = 0; frame < frameCount; frame++)
            {
                int firstTick = frame * 2;
                ApplyCourseInput(frameMotor, firstTick);
                yield return null;

                long expectedTicks = (frame + 1L) * 2L;
                Assert.AreEqual(expectedTicks, frameMotor.SimulationTickCount,
                    "render accumulator executed the wrong number of ticks at frame " + frame);
                framePositions.Add(frameMotor.SimulationPosition);
                frameVelocities.Add(frameMotor.Velocity);
                frameAttachments.Add(frameMotor.Attached);
            }

            Object.DestroyImmediate(_framePlayer);
            _framePlayer = null;
            Physics.SyncTransforms();

            PlayerMotor directMotor = BuildPlayer("DirectTickMotor", start);
            _directPlayer = directMotor.gameObject;
            directMotor.enabled = false;
            Physics.SyncTransforms();

            float maxPositionError = 0f;
            float maxVelocityError = 0f;
            int attachmentMismatchFrames = 0;
            for (int frame = 0; frame < frameCount; frame++)
            {
                int firstTick = frame * 2;
                ApplyCourseInput(directMotor, firstTick);
                directMotor.Tick(TickDt);
                ApplyCourseInput(directMotor, firstTick + 1);
                directMotor.Tick(TickDt);

                maxPositionError = Mathf.Max(maxPositionError,
                    Vector3.Distance(framePositions[frame], directMotor.transform.position));
                maxVelocityError = Mathf.Max(maxVelocityError,
                    Vector3.Distance(frameVelocities[frame], directMotor.Velocity));
                if (frameAttachments[frame] != directMotor.Attached)
                    attachmentMismatchFrames++;
            }

            Assert.AreEqual(frameCount * 2L, directMotor.SimulationTickCount);
            Assert.LessOrEqual(maxPositionError, 0.02f,
                "2 x 120 Hz accumulator ticks diverged from the direct golden course");
            Assert.LessOrEqual(maxVelocityError, 0.02f,
                "2 x 120 Hz accumulator velocity diverged from the direct golden course");
            Assert.Zero(attachmentMismatchFrames,
                "attachment threshold disagreed between equivalent golden-course runs");
            Assert.AreEqual(overrunCountBefore, SimulationDiagnostics.TickOverrunObservations,
                "the 60 Hz / 120 Hz golden course reported a tick overrun");
        }
    

[UnityTest]
        public IEnumerator LifecycleTeleport_DiscardsActivationFrameAndFollowingDelta()
        {
            Vector3 start = new Vector3(0f, SurfaceY(0f) + 1f, 0f);
            PlayerMotor motor = BuildPlayer("LifecycleActivationMotor", start);
            _framePlayer = motor.gameObject;
            motor.enableRenderInterpolation = false;
            motor.enabled = false;
            Physics.SyncTransforms();

            motor.Teleport(start, Vector3.zero, discardCurrentFrameDelta: true);
            motor.enabled = true;
            long ticksBeforeActivation = motor.SimulationTickCount;

            MethodInfo update = typeof(PlayerMotor).GetMethod(
                "Update",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(update);
            update.Invoke(motor, null);
            Assert.AreEqual(ticksBeforeActivation, motor.SimulationTickCount,
                "the activation-frame callback consumed pre-activation delta");

            yield return null;
            Assert.AreEqual(ticksBeforeActivation, motor.SimulationTickCount,
                "the next frame consumed delta spanning the activation frame");

            yield return null;
            Assert.Greater(motor.SimulationTickCount, ticksBeforeActivation,
                "simulation did not resume after the lifecycle boundary");
        }


sealed class ComposedStateAdapterRegistryBuilder
        {
            public ulong ExactHash { get; }

            public ComposedStateAdapterRegistryBuilder(IComponentStateAdapter adapter)
            {
                var registry = new ComposedStateAdapterRegistry();
                registry.Register(adapter);
                registry.Seal();
                ExactHash = registry.ExactStateHash();
            }
        }


[Test]
        public void MovementStateAdapter_CaptureMutateRestore_ReturnsExactHash()
        {
            Vector3 start = new Vector3(0f, SurfaceY(0f) + 1f, 0f);
            PlayerMotor motor = BuildPlayer("MovementStateAdapterMotor", start);
            _framePlayer = motor.gameObject;
            motor.enabled = false;
            Physics.SyncTransforms();

            motor.Teleport(start, new Vector3(4f, 5f, 6f));
            var adapter = new PlayerMotorStateAdapter(motor);
            var beforeBuilder = new StateHashBuilder();
            adapter.AppendExactState(ref beforeBuilder);
            ulong before = beforeBuilder.Value;
            byte[] captured = adapter.Capture();

            motor.Teleport(start + new Vector3(50f, 20f, -30f), Vector3.one * 99f);
            var changedBuilder = new StateHashBuilder();
            adapter.AppendExactState(ref changedBuilder);
            Assert.That(changedBuilder.Value, Is.Not.EqualTo(before));

            adapter.Restore(captured);
            var restoredBuilder = new StateHashBuilder();
            adapter.AppendExactState(ref restoredBuilder);
            Assert.That(restoredBuilder.Value, Is.EqualTo(before));
            Assert.That(Vector3.Distance(motor.SimulationPosition, start), Is.LessThan(0.0001f));
            Assert.That(Vector3.Distance(motor.Velocity, new Vector3(4f, 5f, 6f)), Is.LessThan(0.0001f));
        }
}
}
