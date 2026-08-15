using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using NUnit.Framework;


using Tarsiege.SimulationUnity;
using Tarsiege.Simulation;
using Tarsiege.Networking;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Tarsiege.Tests
{
    public sealed class RepeatedSessionTests
    {
        const int WaitFrameCap = 600;

        GameObject _root;
        NetworkManager _manager;
        NetworkSessionController _session;
        NetworkSessionBridge _bridge;
        NetworkTraceRecorder _recorder;
        string _tracePath;
        int _networkObjectBaseline;
        int _diagnosticHandlerBaseline;
        Dictionary<string, int> _gameEventBaseline;
        Scene _createdScene;
        Scene _previousScene;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            DestroyFixtureImmediate();
            DestroyForeignSessionRoots();
            LocalPlayerContext.Reset();
            MatchAuthority.Reset();
            SessionControl.Reset();

            _previousScene = SceneManager.GetActiveScene();
            Assert.That(_previousScene.IsValid() && _previousScene.isLoaded, Is.True,
                "the test runner must provide a loaded scene to restore after the fixture");
            _createdScene = SceneManager.CreateScene("D10RepeatedSession" + Time.frameCount);
            Assert.That(SceneManager.SetActiveScene(_createdScene), Is.True,
                "the isolated D-10 scene could not be made active");
            BuildFixture(null);
            yield return null;

            CaptureBaselines();
            Assert.That(_networkObjectBaseline, Is.Zero,
                "the isolated fixture must begin without a spawned NetworkObject");
            Assert.That(LocalPlayerContext.Avatar, Is.Null);
            Assert.That(MatchAuthority.Current, Is.TypeOf<LocalMatchAuthority>());
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (_manager != null && (_manager.IsListening || _manager.ShutdownInProgress))
                _manager.Shutdown(true);

            int frame = 0;
            while (frame++ < WaitFrameCap && _manager != null && _manager.ShutdownInProgress)
                yield return null;

            DestroyFixtureImmediate();
            LocalPlayerContext.Reset();
            MatchAuthority.Reset();
            SessionControl.Reset();

            if (!string.IsNullOrEmpty(_tracePath) && File.Exists(_tracePath))
                File.Delete(_tracePath);
            _tracePath = null;

            if (_previousScene.IsValid() && _previousScene.isLoaded)
                SceneManager.SetActiveScene(_previousScene);
            if (_createdScene.IsValid() && _createdScene.isLoaded)
            {
                AsyncOperation unload = SceneManager.UnloadSceneAsync(_createdScene);
                while (unload != null && !unload.isDone)
                    yield return null;
            }
            _createdScene = default;
            _previousScene = default;
            yield return null;
        }

[UnityTest]
        public IEnumerator FiveSessionCycles_LeaveNoSessionShellResidue()
        {
            SimulationContentManifest previousManifest = null;
            byte[] previousPayload = null;

            for (int cycle = 0; cycle < 5; cycle++)
            {
                AssertInitialOffline(cycle);

                var transitions = new List<StateRecord>();
                Action<NetworkSessionController.SessionState, NetworkSessionController.SessionRole> capture =
                    (state, role) => transitions.Add(new StateRecord(state, role));
                _session.StateChanged += capture;

                Assert.That(_bridge.StartHost(FreeLoopbackPort()), Is.True,
                    "cycle " + cycle + " failed to start a real host");

                SimulationContentManifest manifest =
                    Private<SimulationContentManifest>(_session, "_sessionContentManifest");
                byte[] payload = Private<byte[]>(_session, "_connectionApprovalPayload");
                Assert.That(manifest, Is.SameAs(SessionContentSnapshot.Current));
                Assert.That(_manager.NetworkConfig.ConnectionData, Is.SameAs(payload));
                if (previousManifest != null)
                {
                    Assert.That(manifest, Is.Not.SameAs(previousManifest),
                        "the next logical session reused a released manifest identity");
                    Assert.That(payload, Is.Not.SameAs(previousPayload),
                        "the next logical session reused a released approval payload");
                }
                previousManifest = manifest;
                previousPayload = payload;

                yield return WaitFor(
                    () => _session.State == NetworkSessionController.SessionState.Connected &&
                          _manager.IsHost && _manager.IsListening,
                    "cycle " + cycle + " never self-connected");

                SpawnTestNetworkObject(cycle);
                Assert.That(CountNetworkObjects(), Is.GreaterThan(_networkObjectBaseline));
                PlantSessionResidue();

                _bridge.Shutdown();
                Assert.That(_session.State,
                    Is.EqualTo(NetworkSessionController.SessionState.ShuttingDown));

                yield return WaitFor(
                    () => !_manager.IsListening && !_manager.ShutdownInProgress,
                    "cycle " + cycle + " NGO shutdown did not complete");
                yield return WaitFor(
                    () => _session.State == NetworkSessionController.SessionState.Offline,
                    "cycle " + cycle + " never published causal Offline");

                _session.StateChanged -= capture;
                AssertExpectedHostTransitions(transitions, cycle);
                AssertOfflineResidue(cycle);
            }
        }

        [UnityTest]
        public IEnumerator ShutdownDuringStarting_IsSafe()
        {
            var transitions = new List<StateRecord>();
            _session.StateChanged += (state, role) => transitions.Add(new StateRecord(state, role));

            Assert.That(_bridge.StartClient("127.0.0.1", FreeLoopbackPort()), Is.True,
                "the real client must enter Starting before it can be shut down there");
            Assert.That(_session.State,
                Is.EqualTo(NetworkSessionController.SessionState.Starting));

            _bridge.Shutdown();
            Assert.That(_session.State,
                Is.EqualTo(NetworkSessionController.SessionState.ShuttingDown),
                "Shutdown during Starting published Offline before NGO completed");

            yield return WaitFor(
                () => !_manager.IsListening && !_manager.ShutdownInProgress,
                "the starting client retained its transport after explicit shutdown");
            yield return WaitFor(
                () => _session.State == NetworkSessionController.SessionState.Offline,
                "the starting client never reached causal Offline");

            // Two post-terminal frames prove a stopped initial connection cannot resurrect a retry.
            yield return null;
            yield return null;

            Assert.That(transitions.Select(t => t.State), Is.EqualTo(new[]
            {
                NetworkSessionController.SessionState.Starting,
                NetworkSessionController.SessionState.ShuttingDown,
                NetworkSessionController.SessionState.Offline
            }));
            AssertOfflineResidue("starting-shutdown");
        }

        [UnityTest]
        public IEnumerator ShutdownTwice_IsIdempotent()
        {
            var transitions = new List<StateRecord>();
            _session.StateChanged += (state, role) => transitions.Add(new StateRecord(state, role));

            Assert.That(_bridge.StartHost(FreeLoopbackPort()), Is.True);
            yield return WaitFor(
                () => _session.State == NetworkSessionController.SessionState.Connected,
                "host never connected before the idempotence check");

            Assert.DoesNotThrow(() => _bridge.Shutdown());
            Assert.That(_session.State,
                Is.EqualTo(NetworkSessionController.SessionState.ShuttingDown));
            int transitionCountAfterFirstShutdown = transitions.Count;
            Assert.DoesNotThrow(() => _bridge.Shutdown());
            Assert.That(transitions.Count, Is.EqualTo(transitionCountAfterFirstShutdown),
                "a second shutdown must not publish another state transition");

            yield return WaitFor(
                () => !_manager.IsListening && !_manager.ShutdownInProgress &&
                      _session.State == NetworkSessionController.SessionState.Offline,
                "double shutdown never reached a clean Offline state");

            Assert.That(transitions.Count(t =>
                t.State == NetworkSessionController.SessionState.ShuttingDown), Is.EqualTo(1));
            Assert.That(transitions.Count(t =>
                t.State == NetworkSessionController.SessionState.Offline), Is.EqualTo(1));
            AssertOfflineResidue("double-shutdown");
        }

        [UnityTest]
        public IEnumerator TraceRecorder_DisposesExactlyOnceWithoutSubscriptionGrowth()
        {
            DestroyFixtureImmediate();
            _tracePath = Path.Combine(
                Path.GetTempPath(), "tarsiege-d10-" + Guid.NewGuid().ToString("N") + ".ndjson");
            BuildFixture(_tracePath);
            yield return null;

            CaptureBaselines();
            Assert.That(TraceWriter(), Is.Not.Null,
                "the planted trace path must open a real writer or disposal is vacuous");

            PublishSessionState(
                NetworkSessionController.SessionState.Starting,
                NetworkSessionController.SessionRole.Client);
            PublishSessionState(
                NetworkSessionController.SessionState.Offline,
                NetworkSessionController.SessionRole.None);
            Assert.That(TraceWriter(), Is.Not.Null,
                "a transient retry Offline closed the process trace");
            Assert.That(Private<bool>(_recorder, "_ended"), Is.False,
                "a transient retry Offline emitted a terminal session_end");

            Assert.That(_bridge.StartHost(FreeLoopbackPort()), Is.True);
            yield return WaitFor(
                () => _session.State == NetworkSessionController.SessionState.Connected &&
                      TraceTickSubscribed(),
                "trace recorder never subscribed to the live NGO tick");

            _bridge.Shutdown();
            Assert.That(_session.State,
                Is.EqualTo(NetworkSessionController.SessionState.ShuttingDown));
            yield return WaitFor(
                () => !_manager.IsListening && !_manager.ShutdownInProgress &&
                      _session.State == NetworkSessionController.SessionState.Offline,
                "traced session never reached causal Offline");

            Assert.That(TraceWriter(), Is.Null,
                "the terminal session left its trace file writer open");
            Assert.That(TraceTickSubscribed(), Is.False,
                "the terminal session left its old NetworkTickSystem callback installed");
            Assert.That(TraceTickSystem(), Is.Null,
                "the terminal session retained its old NetworkTickSystem instance");
            Assert.That(Private<bool>(_recorder, "_ended"), Is.True);
            Assert.That(DiagnosticHandlerCount(), Is.EqualTo(_diagnosticHandlerBaseline),
                "terminal disposal changed the recorder's process diagnostic subscription");

            Assert.DoesNotThrow(() => _bridge.Shutdown());
            Assert.That(TraceWriter(), Is.Null);
            Assert.That(DiagnosticHandlerCount(), Is.EqualTo(_diagnosticHandlerBaseline),
                "double shutdown duplicated or removed the recorder's process subscription");

            _recorder.enabled = false;
            Assert.That(DiagnosticHandlerCount(), Is.EqualTo(_diagnosticHandlerBaseline - 1),
                "disabling the recorder did not remove exactly its diagnostic subscription");
            Assert.That(TraceWriter(), Is.Null,
                "disabling an ended recorder reopened its writer");
            Assert.That(TraceTickSubscribed(), Is.False);
            Assert.That(TraceTickSystem(), Is.Null);

            _recorder.enabled = true;
            yield return null;
            Assert.That(DiagnosticHandlerCount(), Is.EqualTo(_diagnosticHandlerBaseline),
                "re-enabling the recorder duplicated its diagnostic subscription");
            Assert.That(TraceWriter(), Is.Null,
                "re-enabling an ended recorder reopened its writer");
            Assert.That(TraceTickSubscribed(), Is.False,
                "re-enabling an ended recorder restored its old tick subscription");
            Assert.That(TraceTickSystem(), Is.Null,
                "re-enabling an ended recorder restored its old tick system");

            AssertSingleSessionShutdownTrace();
        }

        void BuildFixture(string tracePath)
        {
            _root = new GameObject("D10NetworkSession");
            _manager = _root.AddComponent<NetworkManager>();
            UnityTransport transport = _root.AddComponent<UnityTransport>();
            _manager.NetworkConfig = new NetworkConfig
            {
                NetworkTransport = transport,
                EnableSceneManagement = false
            };
            _session = _root.AddComponent<NetworkSessionController>();
            _bridge = _root.AddComponent<NetworkSessionBridge>();
            _recorder = _root.AddComponent<NetworkTraceRecorder>();

            if (!string.IsNullOrEmpty(tracePath))
            {
                var config = new LaunchConfig(
                    LaunchRole.None,
                    "127.0.0.1",
                    LaunchConfig.DefaultPort,
                    "0.0.0.0",
                    tracePath,
                    0,
                    0,
                    0,
                    0,
                    0);
                SetPrivate(_session, "_launchConfig", config);
            }
        }

        void CaptureBaselines()
        {
            _networkObjectBaseline = CountNetworkObjects();
            _diagnosticHandlerBaseline = DiagnosticHandlerCount();
            _gameEventBaseline = GameEventCounts();
        }

        void PlantSessionResidue()
        {
            SimulationDiagnostics.ReportTickOverrun(3, 1010, "D10 planted observation");
            SetPrivate(_session, "_initialClientRetryCount", 1);
            SetAutoProperty(_session, "LastRejectionReasonCode", "d10_planted");
            SetAutoProperty(_session, "LastError", "d10_planted");
        }

void AssertOfflineResidue(object cycle)
        {
            string label = "offline checkpoint " + cycle;
            Assert.That(_manager.IsListening, Is.False, label);
            Assert.That(_manager.ShutdownInProgress, Is.False, label);
            Assert.That(_session.State,
                Is.EqualTo(NetworkSessionController.SessionState.Offline), label);
            Assert.That(_session.Role,
                Is.EqualTo(NetworkSessionController.SessionRole.None), label);
            Assert.That(_session.EffectiveRole, Is.EqualTo(LaunchRole.None), label);
            Assert.That(_session.LastError, Is.Empty, label);
            Assert.That(_session.LastRejectionReasonCode, Is.Empty, label);
            Assert.That(Private<bool>(_session, "_hasEverConnected"), Is.False, label);
            Assert.That(Private<bool>(_session, "_explicitShutdown"), Is.False, label);
            Assert.That(Private<int>(_session, "_initialClientRetryCount"), Is.Zero, label);
            Assert.That(Private<object>(_session, "_initialClientRetryRoutine"), Is.Null, label);
            Assert.That(Private<object>(_session, "_shutdownRoutine"), Is.Null, label);
            Assert.That(Private<object>(_session, "_sessionContentManifest"), Is.Null, label);
            Assert.That(Private<object>(_session, "_connectionApprovalPayload"), Is.Null, label);
            Assert.That(Private<bool>(_session, "_logicalSessionTerminal"), Is.True, label);
            Assert.That(SessionContentSnapshot.Current, Is.Null, label);
            Assert.That(_manager.ConnectionApprovalCallback, Is.Null, label);
            Assert.That(_manager.NetworkConfig.ConnectionData, Is.Empty, label);
            Assert.That(_manager.NetworkConfig.ConnectionApproval, Is.False, label);
            Assert.That(CountNetworkObjects(), Is.EqualTo(_networkObjectBaseline), label);
            Assert.That(LocalPlayerContext.Avatar, Is.Null, label);
            Assert.That(MatchAuthority.Current, Is.TypeOf<LocalMatchAuthority>(), label);
            Assert.That(SessionControl.Current, Is.SameAs(_bridge), label);
            Assert.That(GameEventCounts(), Is.EqualTo(_gameEventBaseline), label);
            AssertNoDestroyedGameEventTargets(label);
            Assert.That(DiagnosticHandlerCount(), Is.EqualTo(_diagnosticHandlerBaseline), label);
            Assert.That(SimulationDiagnostics.TickOverrunObservations, Is.Zero, label);
            Assert.That(SimulationDiagnostics.MaximumBacklogTicks, Is.Zero, label);
            Assert.That(TraceWriter(), Is.Null, label);
            Assert.That(TraceTickSubscribed(), Is.False, label);
            Assert.That(TraceTickSystem(), Is.Null, label);
        }

        void AssertInitialOffline(object cycle)
        {
            string label = "initial checkpoint " + cycle;
            Assert.That(_session.State,
                Is.EqualTo(NetworkSessionController.SessionState.Offline), label);
            Assert.That(_session.Role,
                Is.EqualTo(NetworkSessionController.SessionRole.None), label);
            Assert.That(_session.EffectiveRole, Is.EqualTo(LaunchRole.None), label);
        }

        void AssertSingleSessionShutdownTrace()
        {
            Assert.That(File.Exists(_tracePath), Is.True,
                "the traced lifecycle did not leave an NDJSON artifact to inspect");
            string[] lines = File.ReadAllLines(_tracePath);
            string[] sessionEnds = lines
                .Where(line => line.Contains("\"ev\":\"session_end\""))
                .ToArray();

            Assert.That(sessionEnds, Has.Length.EqualTo(1),
                "the real lifecycle must emit exactly one terminal trace record");
            Assert.That(sessionEnds[0], Does.Contain("\"reason\":\"session_shutdown\""));
            Assert.That(lines.Any(line =>
                    line.Contains("\"reason\":\"component_disabled\"") ||
                    line.Contains("\"reason\":\"application_quit\"")),
                Is.False,
                "terminal disposal or recorder re-enable emitted a second terminal reason");
        }

        static void AssertExpectedHostTransitions(List<StateRecord> actual, int cycle)
        {
            Assert.That(actual.Select(t => t.State), Is.EqualTo(new[]
            {
                NetworkSessionController.SessionState.Starting,
                NetworkSessionController.SessionState.Connected,
                NetworkSessionController.SessionState.ShuttingDown,
                NetworkSessionController.SessionState.Offline
            }), "cycle " + cycle);
            Assert.That(actual.Select(t => t.Role), Is.EqualTo(new[]
            {
                NetworkSessionController.SessionRole.Host,
                NetworkSessionController.SessionRole.Host,
                NetworkSessionController.SessionRole.Host,
                NetworkSessionController.SessionRole.None
            }), "cycle " + cycle);
        }

        static IEnumerator WaitFor(Func<bool> predicate, string failure)
        {
            int frame = 0;
            while (frame++ < WaitFrameCap && !predicate())
                yield return null;
            Assert.That(predicate(), Is.True, failure);
        }

        static ushort FreeLoopbackPort()
        {
            using (var socket = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
                return checked((ushort)((IPEndPoint)socket.Client.LocalEndPoint).Port);
        }

        static int CountNetworkObjects()
        {
            return UnityEngine.Object.FindObjectsByType<NetworkObject>(
                    FindObjectsInactive.Include,
                    FindObjectsSortMode.None)
                .Count(networkObject => networkObject.IsSpawned);
        }

        static void SpawnTestNetworkObject(int cycle)
        {
            new GameObject("D10SpawnedObject" + cycle)
                .AddComponent<NetworkObject>()
                .Spawn(false);
        }

        static Dictionary<string, int> GameEventCounts()
        {
            return typeof(GameEvents)
                .GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
                .Where(field => typeof(Delegate).IsAssignableFrom(field.FieldType))
                .ToDictionary(
                    field => field.Name,
                    field => ((Delegate)field.GetValue(null))?.GetInvocationList().Length ?? 0,
                    StringComparer.Ordinal);
        }

        static void AssertNoDestroyedGameEventTargets(string label)
        {
            FieldInfo[] fields = typeof(GameEvents).GetFields(
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            foreach (FieldInfo field in fields)
            {
                if (!typeof(Delegate).IsAssignableFrom(field.FieldType)) continue;
                var callback = field.GetValue(null) as Delegate;
                if (callback == null) continue;
                foreach (Delegate invocation in callback.GetInvocationList())
                {
                    var target = invocation.Target as UnityEngine.Object;
                    if (ReferenceEquals(target, null)) continue;
                    Assert.That(target != null, Is.True,
                        label + ": " + field.Name + " targets a destroyed Unity object");
                }
            }
        }

        static int DiagnosticHandlerCount()
        {
            Delegate callback = Static<Delegate>(typeof(SimulationDiagnostics), "TickOverrun");
            return callback?.GetInvocationList().Length ?? 0;
        }

        object TraceWriter() => Private<object>(_recorder, "_writer");

        bool TraceTickSubscribed() => Private<bool>(_recorder, "_tickSubscribed");

        object TraceTickSystem() => Private<object>(_recorder, "_tickSystem");

        void PublishSessionState(
            NetworkSessionController.SessionState state,
            NetworkSessionController.SessionRole role)
        {
            MethodInfo method = typeof(NetworkSessionController).GetMethod(
                "SetState", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(method, Is.Not.Null);
            method.Invoke(_session, new object[] { state, role });
        }

        static T Private<T>(object owner, string fieldName)
        {
            FieldInfo field = owner.GetType().GetField(
                fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null, owner.GetType().Name + "." + fieldName);
            return (T)field.GetValue(owner);
        }

        static T Static<T>(Type owner, string fieldName)
        {
            FieldInfo field = owner.GetField(
                fieldName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            Assert.That(field, Is.Not.Null, owner.Name + "." + fieldName);
            return (T)field.GetValue(null);
        }

        static void SetPrivate<T>(object owner, string fieldName, T value)
        {
            FieldInfo field = owner.GetType().GetField(
                fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null, owner.GetType().Name + "." + fieldName);
            field.SetValue(owner, value);
        }

        static void SetStatic<T>(Type owner, string fieldName, T value)
        {
            FieldInfo field = owner.GetField(
                fieldName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            Assert.That(field, Is.Not.Null, owner.Name + "." + fieldName);
            field.SetValue(null, value);
        }

        static void SetAutoProperty<T>(object owner, string propertyName, T value)
        {
            SetPrivate(owner, "<" + propertyName + ">k__BackingField", value);
        }

        static void DestroyForeignSessionRoots()
        {
            NetworkManager[] managers = UnityEngine.Object.FindObjectsByType<NetworkManager>(
                FindObjectsInactive.Include,
                FindObjectsSortMode.None);
            foreach (NetworkManager manager in managers)
            {
                if (manager != null)
                    UnityEngine.Object.DestroyImmediate(manager.gameObject);
            }
        }

        void DestroyFixtureImmediate()
        {
            _recorder = null;
            _bridge = null;
            _session = null;
            _manager = null;
            if (_root != null)
                UnityEngine.Object.DestroyImmediate(_root);
            _root = null;
        }

        readonly struct StateRecord
        {
            public readonly NetworkSessionController.SessionState State;
            public readonly NetworkSessionController.SessionRole Role;

            public StateRecord(
                NetworkSessionController.SessionState state,
                NetworkSessionController.SessionRole role)
            {
                State = state;
                Role = role;
            }
        }

        [UnityTest]
        public IEnumerator DisableHardTerminalStopsNgoBeforeReleasingContent()
        {
            Assert.That(_bridge.StartHost(FreeLoopbackPort()), Is.True);
            yield return WaitFor(
                () => _session.State == NetworkSessionController.SessionState.Connected,
                "host never connected before disable");

            SimulationContentManifest owned = SessionContentSnapshot.Current;
            _session.enabled = false;

            bool releasedWhileNgoActive = false;
            int frame = 0;
            while (frame++ < WaitFrameCap &&
                   (_manager.IsListening || _manager.ShutdownInProgress))
            {
                if (SessionContentSnapshot.Current == null)
                    releasedWhileNgoActive = true;
                yield return null;
            }

            Assert.That(releasedWhileNgoActive, Is.False,
                "disable released content while NGO still owned transport state");
            Assert.That(_manager.IsListening, Is.False);
            Assert.That(_manager.ShutdownInProgress, Is.False);
            yield return WaitFor(
                () => SessionContentSnapshot.Current == null,
                "external terminal finalizer did not release content after NGO stopped");
            Assert.That(owned, Is.Not.Null);
            Assert.That(_manager.ConnectionApprovalCallback, Is.Null);
            Assert.That(_manager.NetworkConfig.ConnectionData, Is.Empty);
            Assert.That(_manager.NetworkConfig.ConnectionApproval, Is.False);
            Assert.That(_session.State,
                Is.EqualTo(NetworkSessionController.SessionState.Offline));
        }


[UnityTest]
        public IEnumerator StaleControllerRefusesBeforeTouchingNewerHostOrApproval()
        {
            SimulationContentManifest stale =
                Private<SimulationContentManifest>(_session, "_sessionContentManifest");
            Assert.That(SessionContentSnapshot.Release(stale), Is.True);

            SimulationContentManifest current = CanonicalManifestSource.Build();
            SessionContentSnapshot.GetOrFreeze(() => current);

            var hostObject = new GameObject("D10NewerBoundHost");
            SimulationHostBootstrap currentHost =
                hostObject.AddComponent<SimulationHostBootstrap>();
            currentHost.enabled = false;
            SetStatic(
                typeof(SandboxSimulationSessionInstaller),
                "<Bootstrap>k__BackingField",
                currentHost);
            SetStatic(
                typeof(SandboxSimulationSessionInstaller),
                "<BoundContentManifest>k__BackingField",
                current);

            byte[] sentinel = { 9, 8 };
            _manager.NetworkConfig.ConnectionData = sentinel;
            _manager.NetworkConfig.ConnectionApproval = true;

            MethodInfo complete = typeof(NetworkSessionController).GetMethod(
                "CompleteLogicalSessionContent",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(complete, Is.Not.Null);
            TargetInvocationException wrapper = Assert.Throws<TargetInvocationException>(
                () => complete.Invoke(_session, null));
            Assert.That(wrapper.InnerException, Is.TypeOf<InvalidOperationException>());
            Assert.That(wrapper.InnerException.Message, Does.Contain("stale"));
            Assert.That(SessionContentSnapshot.Current, Is.SameAs(current));
            Assert.That(SandboxSimulationSessionInstaller.BoundContentManifest,
                Is.SameAs(current));
            Assert.That(SandboxSimulationSessionInstaller.Bootstrap, Is.SameAs(currentHost));
            Assert.That(currentHost, Is.Not.Null,
                "stale owner destroyed the newer bound host");
            Assert.That(_manager.NetworkConfig.ConnectionData, Is.SameAs(sentinel));
            Assert.That(_manager.NetworkConfig.ConnectionApproval, Is.True);

            SetPrivate(_session, "_logicalSessionTerminal", true);
            SetPrivate<SimulationContentManifest>(_session, "_sessionContentManifest", null);
            SetPrivate<byte[]>(_session, "_connectionApprovalPayload", null);
            SandboxSimulationSessionInstaller.Teardown();
            Assert.That(SessionContentSnapshot.Release(current), Is.True);
            _manager.NetworkConfig.ConnectionData = Array.Empty<byte>();
            _manager.NetworkConfig.ConnectionApproval = false;
            yield return null;
        }


[UnityTest]
        public IEnumerator StartFalseRunsFullTerminalCleanupAndPublishesFailed()
        {
            LogAssert.Expect(LogType.Error, "[NetworkSession] expected-start-failure");
            MethodInfo complete = typeof(NetworkSessionController).GetMethod(
                "CompleteStart", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(complete, Is.Not.Null);

            bool started = (bool)complete.Invoke(
                _session, new object[] { false, "expected-start-failure" });

            Assert.That(started, Is.False);
            Assert.That(_session.State,
                Is.EqualTo(NetworkSessionController.SessionState.Failed));
            Assert.That(_session.Role,
                Is.EqualTo(NetworkSessionController.SessionRole.None));
            Assert.That(_session.LastError, Is.EqualTo("expected-start-failure"));
            Assert.That(SessionContentSnapshot.Current, Is.Null);
            Assert.That(Private<object>(_session, "_sessionContentManifest"), Is.Null);
            Assert.That(Private<object>(_session, "_connectionApprovalPayload"), Is.Null);
            Assert.That(Private<bool>(_session, "_logicalSessionTerminal"), Is.True);
            yield return null;
        }


[UnityTest]
        public IEnumerator RetryDelayShutdownStopsRetryAndReleasesCachedPayload()
        {
            MethodInfo apply = typeof(NetworkSessionController).GetMethod(
                "ApplyConnectionApproval",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(apply, Is.Not.Null);

            byte[] cached = Private<byte[]>(_session, "_connectionApprovalPayload");
            apply.Invoke(_session, null);
            Assert.That(_manager.NetworkConfig.ConnectionData, Is.SameAs(cached));
            apply.Invoke(_session, null);
            Assert.That(_manager.NetworkConfig.ConnectionData, Is.SameAs(cached),
                "an initial retry rebuilt its approval payload");

            Coroutine pending = _session.StartCoroutine(PendingRetryMarker());
            SetPrivate(_session, "_initialClientRetryRoutine", pending);
            _session.Shutdown();

            Assert.That(Private<object>(_session, "_initialClientRetryRoutine"), Is.Null);
            AssertOfflineResidue("retry-delay-shutdown");
            yield return null;
            yield return null;
            AssertOfflineResidue("retry-delay-post-terminal");
        }


[UnityTest]
        public IEnumerator OfflineCompositionSharesControllerIdentityAndReleasesOnShutdown()
        {
            SimulationContentManifest owned =
                Private<SimulationContentManifest>(_session, "_sessionContentManifest");
            Assert.That(owned, Is.SameAs(SessionContentSnapshot.Current));

            SetStatic(
                typeof(SandboxSimulationSessionInstaller),
                "<BoundContentManifest>k__BackingField",
                owned);
            Assert.That(
                SandboxSimulationSessionInstaller.BoundContentManifest,
                Is.SameAs(owned),
                "offline composition did not retain the controller-owned identity");

            _session.Shutdown();

            Assert.That(SessionContentSnapshot.Current, Is.Null);
            Assert.That(SandboxSimulationSessionInstaller.BoundContentManifest, Is.Null);
            AssertOfflineResidue("offline-composition");
            yield return null;
        }


static IEnumerator PendingRetryMarker()
        {
            while (true)
                yield return null;
        }


[UnityTest]
        public IEnumerator DestroyConnectedRootFinalizesOnceAndAllowsDistinctNextSnapshot()
        {
            Assert.That(_bridge.StartHost(FreeLoopbackPort()), Is.True);
            yield return WaitFor(
                () => _session.State == NetworkSessionController.SessionState.Connected,
                "host never connected before root destruction");

            SimulationContentManifest first = SessionContentSnapshot.Current;
            Assert.That(first, Is.Not.Null);

            UnityEngine.Object.Destroy(_root);
            _root = null;

            bool releasedWhileNgoActive = false;
            int frame = 0;
            while (frame++ < WaitFrameCap)
            {
                bool ngoActive = _manager != null &&
                    (_manager.IsListening || _manager.ShutdownInProgress);
                bool released = SessionContentSnapshot.Current == null;
                if (released && ngoActive)
                    releasedWhileNgoActive = true;
                if (released && !ngoActive)
                    break;
                yield return null;
            }

            Assert.That(releasedWhileNgoActive, Is.False);
            Assert.That(SessionContentSnapshot.Current, Is.Null,
                "destroyed-root finalizer never released its snapshot");
            Assert.That(SessionContentSnapshot.Release(first), Is.False,
                "destroyed-root finalization released the same identity more than once");

            yield return null;
            Assert.That(
                UnityEngine.Object.FindObjectsByType<NetworkSessionTerminalFinalizer>(
                    FindObjectsInactive.Include,
                    FindObjectsSortMode.None),
                Is.Empty,
                "destroyed-root finalization left an orphan enabled owner");

            SimulationContentManifest next = CanonicalManifestSource.Build();
            Assert.That(
                SessionContentSnapshot.GetOrFreeze(() => next), Is.SameAs(next));
            Assert.That(next, Is.Not.SameAs(first));
            Assert.That(SessionContentSnapshot.Release(next), Is.True);
        }
}
}
