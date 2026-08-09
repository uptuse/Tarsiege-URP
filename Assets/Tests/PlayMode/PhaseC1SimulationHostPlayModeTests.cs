using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using Tarsiege.Simulation;
using Tarsiege.SimulationUnity;
using UnityEngine;
using UnityEngine.TestTools;
using EntityId = Tarsiege.Simulation.EntityId;

namespace Tarsiege.Tests
{
    public sealed class PhaseC1SimulationHostPlayModeTests
    {
        sealed class FixedClock : ISimFrameClock
        {
            public double ElapsedSeconds => 0d;
        }

        sealed class NoopWorld : ISimWorldQuery
        {
            public SimQueryResult Raycast(in SimRaycastQuery query, SimQueryHit[] results) => new SimQueryResult(0, false);
            public SimQueryResult SphereCast(in SimSphereCastQuery query, SimQueryHit[] results) => new SimQueryResult(0, false);
            public SimQueryResult OverlapSphere(in SimOverlapSphereQuery query, SimQueryHit[] results) => new SimQueryResult(0, false);
        }

        sealed class NoopLifecycle : IEntityLifecycle
        {
            public EntityLifecycleResult Apply(in EntityLifecycleRequest request) =>
                new EntityLifecycleResult(false, false, request.Entity, "test.noop");
        }

        sealed class NoopMutations : ISimMutationSink
        {
            public void ComponentMutated(EntityId entity, ComponentTypeId component) { }
        }

        sealed class NoopEvents : ISimEventSink
        {
            public void Emit(in SimulationEvent simulationEvent) { }
        }

        sealed class NoopApplier : ISimCommandApplier
        {
            public void BeginApplyTick(uint tick) { }
            public void ApplyCommand(in SimPlayerCommand command) { }
            public void EndApplyTick(uint tick) { }
        }

        static SimulationContentManifest TestManifest()
        {
            var builder = new SimulationContentManifestBuilder();
            builder.Add(new SimulationContentEntry(
                new StableContentId(900002),
                SimulationContentKind.MovementTuning,
                1,
                new byte[] { 9, 8, 7, 6 }));
            return builder.Build();
        }

        static SimContextFactory Contexts(ISimDiagnostics diagnostics)
        {
            SimulationContentManifest manifest = TestManifest();
            var config = new SimulationConfig(
                SimulationProtocol.Version,
                SimulationProtocol.AuthoritativeTickRate,
                SimulationProtocol.MovementSubsteps,
                77UL,
                manifest.Hash,
                1);
            return new SimContextFactory(
                config,
                SimulationAuthority.Server,
                SimulationExecutionMode.Live,
                new DeterministicRngStreams(config.MatchSeed),
                new NoopWorld(),
                new NoopLifecycle(),
                new NoopMutations(),
                new NoopEvents(),
                diagnostics);
        }

        const float GoldenSubstepSeconds = 1f / 120f;
        const float GoldenRampAngle = 22f;
        const int GoldenFrameCount = 480;

        static float GoldenSurfaceY(float z) =>
            (0.5f - Mathf.Sin(GoldenRampAngle * Mathf.Deg2Rad) * z) /
            Mathf.Cos(GoldenRampAngle * Mathf.Deg2Rad);

        static PlayerMotor BuildGoldenPlayer(string name, Vector3 position)
        {
            ArmorDefinition armor =
                Resources.Load<ArmorDefinition>(TarsiegePaths.ArmorDir + "Light");
            Assert.That(armor, Is.Not.Null, "real Light armor asset is required");

            var player = new GameObject(name) { layer = GameLayers.Player };
            player.transform.position = position;
            player.AddComponent<CharacterController>();
            GroundProbe probe = player.AddComponent<GroundProbe>();
            probe.BindWorldQuery(new NoopWorld());
            EnergyPool energy = player.AddComponent<EnergyPool>();
            PlayerMotor motor = player.AddComponent<PlayerMotor>();
            motor.ApplyArmor(armor);
            motor.enableRenderInterpolation = false;
            energy.SetFull();
            return motor;
        }

        /// <summary>
        /// This file's own course — the same stream as
        /// <c>FixedStepEquivalenceTests.ApplyCourseInput</c>, and NOT
        /// <see cref="Tarsiege.Simulation.GoldenCourse"/>. Recorded residual, not oversight:
        /// see that method's remarks for the three measured differences and why migrating it
        /// would be a silent re-tune of a passing gate rather than a refactor.
        /// </summary>
        static void ApplyGoldenInput(PlayerMotor motor, int substep)
        {
            motor.moveInput = substep < 180
                ? new Vector2(0f, 1f)
                : substep < 300
                    ? new Vector2(0.7f, 0.7f)
                    : substep < 510
                        ? new Vector2(0f, 1f)
                        : new Vector2(-0.7f, 0.7f);
            motor.spaceHeld = (substep >= 300 && substep < 360) ||
                              (substep >= 780 && substep < 840);
            motor.skiHeld = !(substep >= 300 && substep < 450);
        }

        [UnityTest]
        public IEnumerator HostDrivesRealPlayerMotorExactlyTwicePerAuthoritativeTick()
        {
            GameObject hostObject = null;
            GameObject playerObject = null;
            PlayerMotorActorSet actors = null;
            try
            {
                ArmorDefinition armor =
                    Resources.Load<ArmorDefinition>(TarsiegePaths.ArmorDir + "Light");
                Assert.That(armor, Is.Not.Null);

                playerObject = new GameObject("C1RealMotor");
                playerObject.transform.position = new Vector3(0f, 20f, 0f);
                playerObject.AddComponent<CharacterController>();
                GroundProbe probe = playerObject.AddComponent<GroundProbe>();
                probe.BindWorldQuery(new NoopWorld());
                EnergyPool energy = playerObject.AddComponent<EnergyPool>();
                PlayerMotor motor = playerObject.AddComponent<PlayerMotor>();
                motor.ApplyArmor(armor);
                motor.enableRenderInterpolation = false;
                energy.SetFull();

                hostObject = new GameObject("C1SerialHost");
                SimulationHost host = hostObject.AddComponent<SimulationHost>();
                host.AdvanceInUpdate = false;
                var queue = new SimCommandQueue(8);
                actors = new PlayerMotorActorSet();
                Assert.That(actors.Add(new EntityId(1), motor), Is.True);

                host.Bind(
                    Contexts(new CountingSimDiagnostics()),
                    queue,
                    new FixedClock(),
                    actors);
                host.Register(new SimCommandIngestSystem(10, queue, new NoopApplier()));
                host.Register(new SimMovementSubstepSystem(
                    1, SimStage.MovementSubstep1, actors));
                host.Register(new SimMovementSubstepSystem(
                    2, SimStage.MovementSubstep2, actors));

                Physics.SyncTransforms();
                yield return null;

                long before = motor.SimulationTickCount;
                const int authoritativeTicks = 240;
                for (int i = 0; i < authoritativeTicks; i++)
                    Assert.That(host.Advance(SimulationHost.TickSeconds), Is.EqualTo(1));

                Assert.That(
                    motor.SimulationTickCount - before,
                    Is.EqualTo(authoritativeTicks * 2L));
                Assert.That(host.CompletedTickCount, Is.EqualTo(authoritativeTicks));
                Assert.That(host.IsFatal, Is.False);
            }
            finally
            {
                actors?.ReleaseAll();
                if (playerObject != null) UnityEngine.Object.DestroyImmediate(playerObject);
                if (hostObject != null) UnityEngine.Object.DestroyImmediate(hostObject);
            }
        }

        [UnityTest]
        public IEnumerator HostDrivenGoldenCourseMatchesDirectMotorTicks()
        {
            GameObject ramp = null;
            GameObject hostObject = null;
            GameObject hostPlayer = null;
            GameObject directPlayer = null;
            PlayerMotorActorSet actors = null;
            Vector3 originalGravity = Physics.gravity;
            try
            {
                Assert.That(
                    (float)(SimulationHost.TickSeconds / SimulationProtocol.MovementSubsteps),
                    Is.EqualTo(GoldenSubstepSeconds),
                    "host cadence no longer matches PlayerMotor's shipped integrator cadence");

                Physics.gravity = new Vector3(0f, -20f, 0f);
                ramp = GameObject.CreatePrimitive(PrimitiveType.Cube);
                ramp.name = "C1GoldenRamp";
                ramp.transform.localScale = new Vector3(160f, 1f, 900f);
                ramp.transform.rotation = Quaternion.Euler(GoldenRampAngle, 0f, 0f);
                ramp.layer = GameLayers.Terrain;

                const float startZ = -300f;
                Vector3 start = new Vector3(0f, GoldenSurfaceY(startZ) + 1f, startZ);
                PlayerMotor hostMotor = BuildGoldenPlayer("C1HostGoldenMotor", start);
                hostPlayer = hostMotor.gameObject;

                hostObject = new GameObject("C1GoldenHost");
                SimulationHost host = hostObject.AddComponent<SimulationHost>();
                host.AdvanceInUpdate = false;
                var queue = new SimCommandQueue(8);
                actors = new PlayerMotorActorSet();
                Assert.That(actors.Add(new EntityId(1), hostMotor), Is.True);
                host.Bind(
                    Contexts(new CountingSimDiagnostics()),
                    queue,
                    new FixedClock(),
                    actors);
                host.Register(new SimCommandIngestSystem(10, queue, new NoopApplier()));
                host.Register(new SimMovementSubstepSystem(
                    1, SimStage.MovementSubstep1, actors));
                host.Register(new SimMovementSubstepSystem(
                    2, SimStage.MovementSubstep2, actors));

                Physics.SyncTransforms();
                yield return null;

                var hostPositions = new List<Vector3>(GoldenFrameCount);
                var hostVelocities = new List<Vector3>(GoldenFrameCount);
                var hostAttachments = new List<bool>(GoldenFrameCount);

                for (int frame = 0; frame < GoldenFrameCount; frame++)
                {
                    ApplyGoldenInput(hostMotor, frame * 2);
                    Assert.That(host.Advance(SimulationHost.TickSeconds), Is.EqualTo(1));
                    hostPositions.Add(hostMotor.SimulationPosition);
                    hostVelocities.Add(hostMotor.Velocity);
                    hostAttachments.Add(hostMotor.Attached);
                }

                Assert.That(hostMotor.SimulationTickCount, Is.EqualTo(GoldenFrameCount * 2L));
                Assert.That(host.CompletedTickCount, Is.EqualTo(GoldenFrameCount));
                Assert.That(host.IsFatal, Is.False);

                actors.ReleaseAll();
                UnityEngine.Object.DestroyImmediate(hostPlayer);
                hostPlayer = null;
                Physics.SyncTransforms();

                PlayerMotor directMotor = BuildGoldenPlayer("C1DirectGoldenMotor", start);
                directPlayer = directMotor.gameObject;
                directMotor.enabled = false;
                Physics.SyncTransforms();

                float maxPositionError = 0f;
                float maxVelocityError = 0f;
                int attachmentMismatchFrames = 0;

                for (int frame = 0; frame < GoldenFrameCount; frame++)
                {
                    int firstSubstep = frame * 2;
                    ApplyGoldenInput(directMotor, firstSubstep);
                    directMotor.Tick(GoldenSubstepSeconds);
                    ApplyGoldenInput(directMotor, firstSubstep + 1);
                    directMotor.Tick(GoldenSubstepSeconds);

                    maxPositionError = Mathf.Max(
                        maxPositionError,
                        Vector3.Distance(hostPositions[frame], directMotor.SimulationPosition));
                    maxVelocityError = Mathf.Max(
                        maxVelocityError,
                        Vector3.Distance(hostVelocities[frame], directMotor.Velocity));
                    if (hostAttachments[frame] != directMotor.Attached)
                        attachmentMismatchFrames++;
                }

                Assert.That(directMotor.SimulationTickCount, Is.EqualTo(GoldenFrameCount * 2L));
                Assert.That(maxPositionError, Is.LessThanOrEqualTo(0.02f),
                    "host-driven course diverged in position from direct motor ticks");
                Assert.That(maxVelocityError, Is.LessThanOrEqualTo(0.02f),
                    "host-driven course diverged in velocity from direct motor ticks");
                Assert.That(attachmentMismatchFrames, Is.Zero,
                    "attachment threshold disagreed between host and direct courses");
            }
            finally
            {
                actors?.ReleaseAll();
                Physics.gravity = originalGravity;
                if (hostPlayer != null) UnityEngine.Object.DestroyImmediate(hostPlayer);
                if (directPlayer != null) UnityEngine.Object.DestroyImmediate(directPlayer);
                if (hostObject != null) UnityEngine.Object.DestroyImmediate(hostObject);
                if (ramp != null) UnityEngine.Object.DestroyImmediate(ramp);
            }
        }

        [UnityTest]
        public IEnumerator RuntimeCompositionRequiresExternalManifestAndExplicitRole()
        {
            GameObject compositionObject = null;
            try
            {
                compositionObject = new GameObject("C1RuntimeComposition");
                SimulationHostBootstrap bootstrap =
                    compositionObject.AddComponent<SimulationHostBootstrap>();
                bootstrap.ConfigureWorldQueries(1, 1u << 31);

                var empty = new SimulationContentManifestBuilder().Build();
                Assert.Throws<ArgumentException>(() => bootstrap.BindSession(
                    empty,
                    1UL,
                    SimulationAuthority.Server,
                    SimulationExecutionMode.Live));

                SimulationContentManifest manifest = TestManifest();
                bootstrap.BindSession(
                    manifest,
                    42UL,
                    SimulationAuthority.Server,
                    SimulationExecutionMode.Live);
                bootstrap.enabled = false;

                Assert.That(bootstrap.IsSessionBound, Is.True);
                Assert.That(bootstrap.Host.Contexts.Authority,
                    Is.EqualTo(SimulationAuthority.Server));
                Assert.That(bootstrap.Host.Contexts.Config.ContentHash,
                    Is.EqualTo(manifest.Hash));
                Assert.That(bootstrap.Host.Contexts.Config.ContentHash,
                    Is.Not.EqualTo(default(ContentHash256)));
                // 5 since C5 milestone 5: C1 ingest + two movement substeps + C3
                // WeaponsAndActions + the C5 ProjectileSystem at stage 6. The count is
                // pinned deliberately — a system appearing in the sealed pipeline without
                // a reader noticing is exactly what this assertion exists to prevent.
                Assert.That(bootstrap.Host.SystemCount, Is.EqualTo(5),
                    "C1 movement systems, the C3 WeaponsAndActions system, and the C5 " +
                    "projectile system");
                Assert.That(
                    bootstrap.Host.Advance(SimulationHost.TickSeconds),
                    Is.EqualTo(1));
                Assert.That(bootstrap.Host.IsSealed, Is.True);

                yield return null;
            }
            finally
            {
                if (compositionObject != null)
                    UnityEngine.Object.DestroyImmediate(compositionObject);
            }
        }
    }
}
