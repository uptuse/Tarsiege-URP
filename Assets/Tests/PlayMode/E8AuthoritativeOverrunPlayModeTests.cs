using System;
using System.Net;
using System.Net.Sockets;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using Tarsiege.Networking;
using Tarsiege.Simulation;
using Tarsiege.SimulationUnity;
using UnityEngine;
using UnityEngine.TestTools;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;

using EntityId = Tarsiege.Simulation.EntityId;

namespace Tarsiege.Tests
{
    public sealed class E8AuthoritativeOverrunPlayModeTests
    {
        sealed class Clock : ISimFrameClock
        {
            public double ElapsedSeconds => 0d;
        }

        sealed class Diagnostics : ISimDiagnostics
        {
            public void Counter(ushort metricId, long delta) { }
            public void Trace(ushort traceId, EntityId entity, long value) { }
        }

        sealed class World : ISimWorldQuery
        {
            public SimQueryResult Raycast(
                in SimRaycastQuery query, SimQueryHit[] results) => new SimQueryResult(0, false);
            public SimQueryResult SphereCast(
                in SimSphereCastQuery query, SimQueryHit[] results) => new SimQueryResult(0, false);
            public SimQueryResult OverlapSphere(
                in SimOverlapSphereQuery query, SimQueryHit[] results) => new SimQueryResult(0, false);
        }

        sealed class Lifecycle : IEntityLifecycle
        {
            public EntityLifecycleResult Apply(in EntityLifecycleRequest request) =>
                new EntityLifecycleResult(false, false, request.Entity, "test.noop");
        }

        sealed class Mutations : ISimMutationSink
        {
            public void ComponentMutated(EntityId entity, ComponentTypeId component) { }
        }

        sealed class Events : ISimEventSink
        {
            public void Emit(in SimulationEvent simulationEvent) { }
        }

        sealed class Applier : ISimCommandApplier
        {
            public void BeginApplyTick(uint tick) { }
            public void ApplyCommand(in SimPlayerCommand command) { }
            public void EndApplyTick(uint tick) { }
        }

        sealed class Actors : ISimMovementActorSet
        {
            public int Count => 0;
            public ISimMovementActor Actor(int index) => null;
        }

        sealed class Termination : IAuthoritativeMatchTermination
        {
            public int Calls;

            public bool TryAbort(
                SimTick completedTick,
                string reasonCode,
                out MatchAbortReceipt receipt)
            {
                Calls++;
                
receipt = new MatchAbortReceipt(
                    completedTick, reasonCode, true, true);
                return true;
            }
        }

        sealed class Sink : IServerOverrunActionSink
        {
            public readonly List<ServerOverrunAction> Actions =
                new List<ServerOverrunAction>();
            public void Record(
                in ServerOverrunDecision decision,
                int backlogTicks,
                ulong sessionGeneration) => Actions.Add(decision.Action);
        }

        static SimContextFactory Contexts()
        {
            var config = new SimulationConfig(
                SimulationProtocol.Version,
                SimulationProtocol.AuthoritativeTickRate,
                SimulationProtocol.MovementSubsteps,
                77,
                new ContentHash256(1, 2, 3, 4),
                1);
            return new SimContextFactory(
                config,
                SimulationAuthority.Server,
                SimulationExecutionMode.Live,
                new DeterministicRngStreams(77),
                new World(),
                new Lifecycle(),
                new Mutations(),
                new Events(),
                new Diagnostics());
        }

        static void RegisterRequiredSystems(SimulationHost host, SimCommandQueue queue)
        {
            var actors = new Actors();
            host.Register(new SimCommandIngestSystem(10, queue, new Applier()));
            host.Register(new SimMovementSubstepSystem(
                11, SimStage.MovementSubstep1, actors));
            host.Register(new SimMovementSubstepSystem(
                12, SimStage.MovementSubstep2, actors));
        }

        [UnityTest]
        public IEnumerator SerialHostDrivesExactOrderedTerminalLadderWithoutSkippingTicks()
        {
            var root = new GameObject("E8AuthoritativeHost");
            try
            {
                SimulationHost host = root.AddComponent<SimulationHost>();
                host.AdvanceInUpdate = false;
                host.MaxCatchUpTicks = 1;
                var queue = new SimCommandQueue(8);
                host.Bind(Contexts(), queue, new Clock());
                RegisterRequiredSystems(host, queue);

                var sink = new Sink();
                // ADR-0010: E8's tight ladder expressed as a window. Overruns on adjacent ticks
                // count the same way they always did, so the serial host's ordering contract is
                // still tested at three ticks rather than three hundred.
                // window 16 · shed 1 · refuse 2 · reopen 0 · abort 3
                var runtime = new ServerOverrunRuntime(
                    host.SessionGeneration, 16, 1, 2, 0, 3,
                    new NoNonessentialServerWork(),
                    new Termination(),
                    sink);
                host.BindCompletedTickObserver(runtime);

                Assert.That(host.Advance(SimulationHost.TickSeconds * 4.1), Is.EqualTo(1));
                Assert.That(host.CurrentTick.Value, Is.EqualTo(1UL));
                Assert.That(host.Advance(0), Is.EqualTo(1));
                Assert.That(host.CurrentTick.Value, Is.EqualTo(2UL));
                Assert.That(host.Advance(0), Is.EqualTo(1));
                Assert.That(host.CurrentTick.Value, Is.EqualTo(3UL));

                Assert.That(sink.Actions, Is.EqualTo(new[]
                {
                    ServerOverrunAction.ShedNonessentialWork,
                    ServerOverrunAction.RefuseAdmissions,
                    ServerOverrunAction.AbortMatch
                }));
                Assert.That(runtime.ShutdownRequested, Is.True);
                Assert.That(host.PendingSeconds, Is.GreaterThanOrEqualTo(
                    SimulationHost.TickSeconds),
                    "E8 must retain accumulator debt; it never resets or skips logical time");
                yield return null;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [UnityTest]
        public IEnumerator PlayerMotorLegacyOverrunSignalCannotDriveE8()
        {
            var runtime = new ServerOverrunRuntime(
                55, 16, 1, 2, 0, 3,
                new NoNonessentialServerWork(),
                new Termination(),
                new Sink());

            SimulationDiagnostics.ReportTickOverrun(
                38, reporterInstanceId: 123, reporterName: "PlayerMotor");
            yield return null;

            Assert.That(runtime.State, Is.EqualTo(ServerOverrunState.Healthy));
            Assert.That(runtime.ShutdownRequested, Is.False);
            SimulationDiagnostics.ResetSessionObservations();
        }
    

[UnityTest]
        public IEnumerator ControllerWiresRefusalAbortAndTransportShutdown()
        {
            GameObject sessionRoot = null;
            GameObject hostRoot = null;
            NetworkManager manager = null;
            try
            {
                sessionRoot = new GameObject("E8NetworkSession");
                manager = sessionRoot.AddComponent<NetworkManager>();
                UnityTransport transport = sessionRoot.AddComponent<UnityTransport>();
                manager.NetworkConfig = new NetworkConfig
                {
                    NetworkTransport = transport,
                    EnableSceneManagement = false
                };
                NetworkSessionController session =
                    sessionRoot.AddComponent<NetworkSessionController>();

                hostRoot = new GameObject("E8ControllerHost");
                SimulationHost host = hostRoot.AddComponent<SimulationHost>();
                host.AdvanceInUpdate = false;
                host.MaxCatchUpTicks = 1;
                var queue = new SimCommandQueue(8);
                host.Bind(Contexts(), queue, new Clock());
                RegisterRequiredSystems(host, queue);

                var termination = new Termination();
                session.ConfigureAuthoritativeOverrun(
                    host, termination, new NoNonessentialServerWork());
                session.ConfigureDirectConnection("127.0.0.1", FreeLoopbackPort());
                Assert.That(session.StartHost(), Is.True);

                int frames = 0;
                while (frames++ < 120 &&
                       session.State != NetworkSessionController.SessionState.Connected)
                    yield return null;
                Assert.That(session.State,
                    Is.EqualTo(NetworkSessionController.SessionState.Connected));

                // ADR-0010: the controller arms the LIVE windowed ladder, so this test walks the
                // production thresholds rather than a three-tick stand-in. Seeding the
                // accumulator past the abort threshold makes every catch-up tick an overrun,
                // which is what sustained overload looks like to the policy.
                ulong refuseAt = NetworkSessionController.RefuseAdmissionAtWindowedOverruns;
                ulong abortAt = NetworkSessionController.AbortAtWindowedOverruns;
                host.Advance(SimulationHost.TickSeconds * (abortAt + 2.1));
                Assert.That(session.TryGetServerOverrunAdmissionRefusal(out _), Is.False,
                    "one overrunning tick may not close admissions");

                while (host.CurrentTick.Value < refuseAt - 1UL) host.Advance(0);
                Assert.That(session.TryGetServerOverrunAdmissionRefusal(out _), Is.False,
                    "admissions stay open until the window actually reaches the threshold");

                host.Advance(0);
                Assert.That(host.CurrentTick.Value, Is.EqualTo(refuseAt));
                Assert.That(session.TryGetServerOverrunAdmissionRefusal(
                    out string refusal), Is.True);
                Assert.That(refusal, Is.EqualTo(
                    ServerOverrunTerminalPolicy.RefusedAdmissionReasonCode));

                while (host.CurrentTick.Value < abortAt) host.Advance(0);
                Assert.That(termination.Calls, Is.EqualTo(1));
                Assert.That(session.ServerOverrunState,
                    Is.EqualTo(ServerOverrunState.MatchAborted));

                frames = 0;
                while (frames++ < 120 &&
                       (manager.IsListening || manager.ShutdownInProgress ||
                        session.State != NetworkSessionController.SessionState.Offline))
                    yield return null;

                Assert.That(manager.IsListening, Is.False);
                Assert.That(manager.ShutdownInProgress, Is.False);
                Assert.That(session.State,
                    Is.EqualTo(NetworkSessionController.SessionState.Offline));
            }
            finally
            {
                if (manager != null &&
                    (manager.IsListening || manager.ShutdownInProgress))
                    manager.Shutdown(true);
                if (hostRoot != null) UnityEngine.Object.DestroyImmediate(hostRoot);
                if (sessionRoot != null) UnityEngine.Object.DestroyImmediate(sessionRoot);
            }
        }

        static ushort FreeLoopbackPort()
        {
            using (var socket = new UdpClient(
                       new IPEndPoint(IPAddress.Loopback, 0)))
                return checked((ushort)
                    ((IPEndPoint)socket.Client.LocalEndPoint).Port);
        }
}
}
