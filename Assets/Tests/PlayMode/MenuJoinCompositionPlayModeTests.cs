// No `using System;` here on purpose: this file names UnityEngine.Object unqualified
// (Object.FindObjectsByType / Object.DestroyImmediate), and importing System would make
// the simple name `Object` ambiguous with System.Object (CS0104).
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using Tarsiege.Networking;
using Tarsiege.Simulation;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Tarsiege.Tests
{
    /// <summary>
    /// THE MENU-JOIN COMPOSITION, over the REAL shipping scene.
    ///
    /// <para><b>The defect this fixture exists for.</b>
    /// <c>SandboxSimulationSessionInstaller.Start</c> composes exactly once, at scene load,
    /// from <c>LaunchConfigProvider.Current.Role</c> — argv, parsed once, immutable for the
    /// process. A player who launches the shipped build by double-clicking it and joins from
    /// the MULTIPLAYER screen therefore carries <see cref="LaunchRole.None"/> for the whole
    /// session; <c>AuthorityForRole</c> maps that to <see cref="SimulationAuthority.Server"/>;
    /// and <c>Install</c> deliberately publishes NO <c>PredictionController</c> and NO
    /// <c>BaselineApplier</c>, because an authority has neither. Nothing re-composed on join,
    /// because nothing could: <c>InstallPredictingOwner</c>'s only caller was the
    /// already-executed <c>Start</c>.</para>
    ///
    /// <para><b>What that produced in a live playtest.</b>
    /// <c>NetworkPlayerOwnership.OnNetworkSpawn</c> reads exactly those handles. Null
    /// prediction path ⇒ <c>predictsOwnMovement</c> false ⇒ the owner's motor is DISABLED;
    /// <c>placesSelf</c> is server-only, so the client never places itself; and
    /// <c>BaselineApplier?.Register(this)</c> against null registers the owner with nothing,
    /// so the authoritative transform is never applied. The avatar keeps the transform NGO
    /// instantiated the prefab at — the world origin — at 0 m/s, for the entire session,
    /// while commands, corrections and baselines all flow normally. The server meanwhile has
    /// that player correctly on an authored spawn marker, which is why every trace-side
    /// health check reads green and the SPAWN MARKERS ARE NOT THE BUG.</para>
    ///
    /// <para><b>Why this is a PlayMode fixture over the shipping scene rather than a staged
    /// EditMode one.</b> The bug survived every gate precisely because the existing coverage
    /// stages its own composition — every fixture that exercises a client session calls
    /// <c>InstallPredictingOwner</c> directly, so all of them assert the composition that the
    /// shipped menu-join path never reaches. A fixture that stages the answer cannot observe
    /// a process choosing the wrong one. This one starts from the launch role a shipped
    /// double-click actually carries and asserts what the ownership seam will find.</para>
    ///
    /// <para>Fixture hygiene is duplicated locally rather than shared, per
    /// <c>Assets/Tests/CLAUDE.md</c>: a PlayMode run is one process, the bootstrap is a
    /// singleton that throws on a second instance, and a leaked live session is measured to
    /// have broken ten unrelated tests.</para>
    /// </summary>
    public sealed class MenuJoinCompositionPlayModeTests
    {
        const ulong FixtureMatchSeed = 1337UL;

        /// <summary>
        /// The shipping scene composes its own session on load, and this fixture composes
        /// over the top of that, so the scene's has to go first. Torn out into a helper and
        /// called from both ends: a fixture whose SetUp and TearDown clean up differently is
        /// a fixture that leaks in one direction.
        /// </summary>
        static void DestroyLiveSession()
        {
            foreach (SandboxSimulationSessionInstaller installer in
                     Object.FindObjectsByType<SandboxSimulationSessionInstaller>(
                         FindObjectsInactive.Include, FindObjectsSortMode.None))
                Object.DestroyImmediate(installer);
            SandboxSimulationSessionInstaller.Teardown();
            if (SimulationHostBootstrap.Instance != null)
                Object.DestroyImmediate(SimulationHostBootstrap.Instance.gameObject);
        }

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            SceneManager.LoadScene(MapColliderRevision.SourceScene, LoadSceneMode.Single);
            yield return null;
            yield return null;
            yield return null;

            DestroyLiveSession();

            // The shipping scene auto-plays in a batch process, so its first frame can leave
            // an offline avatar behind. It is not this fixture's subject, and its collider
            // would otherwise be adopted twice by the authoritative composition below.
            var avatars = new List<PlayerAvatar>(RegistryOf<PlayerAvatar>.Items);
            for (int i = 0; i < avatars.Count; i++)
                if (avatars[i] != null)
                    Object.DestroyImmediate(avatars[i].gameObject);
            yield return null;

            Assert.That(SimulationHostBootstrap.Instance, Is.Null,
                "the scene's own session must be gone before this fixture composes, or " +
                "every test here fails in Awake rather than on its subject");
            Assert.That(SandboxSimulationSessionInstaller.Bootstrap, Is.Null,
                "and the installer's static handle with it");
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            DestroyLiveSession();

            Scene fresh = SceneManager.CreateScene(
                "MenuJoinCompositionTeardown" + Time.frameCount);
            SceneManager.SetActiveScene(fresh);
            Scene sandbox = SceneManager.GetSceneByPath(MapColliderRevision.SourceScene);
            if (sandbox.IsValid() && sandbox.isLoaded)
                yield return SceneManager.UnloadSceneAsync(sandbox);
            yield return null;

            Assert.That(SimulationHostBootstrap.Instance, Is.Null,
                "this fixture leaked a live SimulationHostBootstrap into the rest of the run");
            Assert.That(SandboxSimulationSessionInstaller.Bootstrap, Is.Null,
                "this fixture leaked the installer's static host handle");
        }

        /// <summary>
        /// THE REGRESSION. A process that carries no launch role — a double-clicked shipped
        /// build, and the editor itself — composes Server authority at scene load, and that
        /// composition publishes neither of the two handles the ownership seam needs. Joining
        /// as a client must replace it, or the joining player is stranded wherever NGO put
        /// the prefab.
        ///
        /// <para>The first half of the body asserts the DEFECT MECHANISM against the real
        /// shipping composition rather than describing it: null prediction path, null baseline
        /// applier. Those two assertions passed before the fix and pass after it — they are
        /// what makes the third assertion mean something.</para>
        /// </summary>
        [UnityTest]
        public IEnumerator AMenuLaunchedProcessJoiningAsAClientComposesAPredictingOwner()
        {
            Assert.That(LaunchConfigProvider.Current.Role, Is.EqualTo(LaunchRole.None),
                "this fixture only says something about the shipped double-click case when " +
                "the test process itself carries no launch role");
            Assert.That(
                SandboxSimulationSessionInstaller.AuthorityForRole(LaunchRole.None),
                Is.EqualTo(SimulationAuthority.Server),
                "the scene-load mapping for a role-less process — the bug's precondition, " +
                "and correct on its own terms because that process may yet play offline");

            // Exactly what the shipping scene composes for a role-less launch.
            SimulationHostBootstrap offline =
                SandboxSimulationSessionInstaller.Install(
                    SimulationAuthority.Server, FixtureMatchSeed);
            yield return null;

            Assert.That(offline.SessionAuthority, Is.EqualTo(SimulationAuthority.Server));
            Assert.That(SandboxSimulationSessionInstaller.PredictionController, Is.Null,
                "an authoritative composition publishes no prediction path — this is the " +
                "handle NetworkPlayerOwnership reads to decide predictsOwnMovement, and a " +
                "null one DISABLES the joining player's motor");
            Assert.That(SandboxSimulationSessionInstaller.BaselineApplier, Is.Null,
                "and no baseline applier — this is the handle the owner registers with to " +
                "receive the authoritative transform, and a null one is why the avatar " +
                "never leaves the origin NGO instantiated it at");

            // The seam a menu join drives: NetworkSessionBridge.OnSessionStateChanged, on
            // SessionState.Starting with SessionRole.Client.
            bool replaced = SandboxSimulationSessionInstaller.EnsureComposedAsPredictingOwner();
            yield return null;

            Assert.That(replaced, Is.True,
                "a role-less process joining as a client must REPLACE its offline " +
                "authoritative composition, not keep it");
            Assert.That(SandboxSimulationSessionInstaller.Bootstrap, Is.Not.Null);
            Assert.That(
                SandboxSimulationSessionInstaller.Bootstrap.SessionAuthority,
                Is.EqualTo(SimulationAuthority.PredictingOwner),
                "§C11: a pure client predicts, and only a PredictingOwner session may carry " +
                "a prediction path at all");
            Assert.That(SandboxSimulationSessionInstaller.PredictionController, Is.Not.Null,
                "without this the joining player's motor stays disabled");
            Assert.That(SandboxSimulationSessionInstaller.BaselineApplier, Is.Not.Null,
                "without this the joining player is never told where the server put them");
            Assert.That(SandboxSimulationSessionInstaller.CorrectionSender, Is.Null,
                "and the authoritative send side must NOT survive into the client session");
            Assert.That(SandboxSimulationSessionInstaller.BaselineSender, Is.Null);
        }

        /// <summary>
        /// The <c>-role client</c> path reaches the same seam already composed correctly, and
        /// must not be torn down and rebuilt underneath itself — that would destroy a host the
        /// ownership seam may already hold a registration against.
        /// </summary>
        [UnityTest]
        public IEnumerator AnAlreadyPredictingClientIsNotRecomposed()
        {
            SimulationHostBootstrap client =
                SandboxSimulationSessionInstaller.InstallPredictingOwner(FixtureMatchSeed);
            yield return null;

            OwnerPredictionController before =
                SandboxSimulationSessionInstaller.PredictionController;

            bool replaced = SandboxSimulationSessionInstaller.EnsureComposedAsPredictingOwner();
            yield return null;

            Assert.That(replaced, Is.False, "idempotent for a correctly composed client");
            Assert.That(SimulationHostBootstrap.Instance, Is.SameAs(client),
                "the live host must be the same object, not an equivalent replacement");
            Assert.That(SandboxSimulationSessionInstaller.Bootstrap, Is.SameAs(client),
                "and the static handle must name the host that is actually live");
            Assert.That(SandboxSimulationSessionInstaller.PredictionController,
                Is.SameAs(before),
                "and the prediction path the ownership seam may already have bound with it");
        }

        /// <summary>
        /// A JOIN THAT NEVER COMPLETES, TWICE. The two tests above assert what the
        /// re-composition PRODUCES; this one asserts what it must not LEAVE BEHIND when the
        /// session it was composed for dies before it ever connects.
        ///
        /// <para><b>The seam's real interleaving.</b> <c>NetworkSessionBridge</c> calls the
        /// re-composition on <c>SessionState.Starting</c>, and a session can be shut down
        /// while still Starting — the menu's Cancel, a dead address, a transport that never
        /// answers. The terminal path that then runs is
        /// <c>NetworkSessionController.CompleteLogicalSessionContent</c>, whose whole
        /// simulation-side act is <c>SandboxSimulationSessionInstaller.Teardown</c>. So the
        /// property that has to hold is: after a compose → replace → abandon cycle, the
        /// process is exactly as it was before it — ONE host during, ZERO after, every static
        /// handle null, and nothing accumulated.</para>
        ///
        /// <para><b>Two cycles, not one, because the failure class is CUMULATIVE.</b> A
        /// replacement that leaked the host it replaced, or a compose path that subscribed
        /// something teardown does not remove, is invisible in a single pass — it shows up as
        /// residue in whatever runs next, which is how a session-lifecycle regression reaches
        /// unrelated fixtures. <c>RepeatedSessionTests</c> measures that one layer up, over the
        /// NGO session shell; this measures it over the composition itself, which is the half
        /// this fix moved.</para>
        ///
        /// <para><b>What it deliberately does NOT do</b> is stand up a second
        /// <c>NetworkManager</c> to drive the bridge for real. This fixture owns the shipping
        /// scene, which already has the NGO session root, and a duplicate would be a different
        /// bug's fixture. The seam is therefore driven at the installer, which is exactly where
        /// <c>NetworkSessionBridge</c>'s <c>SessionRole.Client</c> arm drives it.</para>
        /// </summary>
        [UnityTest]
        public IEnumerator AJoinAbandonedDuringStartingLeavesNoStaleHostOrSubscriptionGrowth()
        {
            int diagnosticBaseline = DiagnosticHandlerCount();

            for (int cycle = 0; cycle < 2; cycle++)
            {
                string label = "cycle " + cycle;

                // Scene load, for a process that carries no launch role — the bug's
                // precondition, composed exactly as the shipping scene composes it.
                SandboxSimulationSessionInstaller.Install(
                    SimulationAuthority.Server, FixtureMatchSeed);
                yield return null;
                Assert.That(LiveHostCount(), Is.EqualTo(1), label);

                // NetworkSessionBridge, on (Starting, Client).
                Assert.That(
                    SandboxSimulationSessionInstaller.EnsureComposedAsPredictingOwner(),
                    Is.True, label + ": the authoritative composition was not replaced");
                yield return null;

                Assert.That(LiveHostCount(), Is.EqualTo(1),
                    label + ": the replaced host is still standing beside its replacement");
                Assert.That(SandboxSimulationSessionInstaller.Bootstrap, Is.Not.Null, label);
                Assert.That(
                    SandboxSimulationSessionInstaller.Bootstrap,
                    Is.SameAs(SimulationHostBootstrap.Instance),
                    label + ": the static handle names a host that is not the live one");
                Assert.That(SandboxSimulationSessionInstaller.BaselineApplier, Is.Not.Null,
                    label + ": the void-spawn fix itself regressed — without this handle " +
                    "the joining player is never told where the server put them");
                Assert.That(SandboxSimulationSessionInstaller.PredictionController,
                    Is.Not.Null, label);

                // The join is abandoned in Starting: it never connects, and the only
                // simulation-side act of the terminal path is this Teardown.
                SandboxSimulationSessionInstaller.Teardown();
                yield return null;

                Assert.That(LiveHostCount(), Is.Zero,
                    label + ": a host survived the terminal path of an abandoned join");
                Assert.That(SimulationHostBootstrap.Instance, Is.Null, label);
                Assert.That(SandboxSimulationSessionInstaller.Bootstrap, Is.Null, label);
                Assert.That(SandboxSimulationSessionInstaller.PredictionController,
                    Is.Null, label);
                Assert.That(SandboxSimulationSessionInstaller.BaselineApplier, Is.Null, label);
                Assert.That(SandboxSimulationSessionInstaller.CorrectionSender, Is.Null, label);
                Assert.That(SandboxSimulationSessionInstaller.BaselineSender, Is.Null, label);
                Assert.That(SandboxSimulationSessionInstaller.BoundContentManifest,
                    Is.Null, label);

                // Shutdown pressed twice — idempotent, not a second disposal.
                Assert.DoesNotThrow(
                    () => SandboxSimulationSessionInstaller.Teardown(), label);
                Assert.That(LiveHostCount(), Is.Zero, label);

                Assert.That(DiagnosticHandlerCount(), Is.EqualTo(diagnosticBaseline),
                    label + ": a compose/replace/teardown cycle moved the process " +
                    "TickOverrun subscription — the exact growth " +
                    "RepeatedSessionTests.TraceRecorder_DisposesExactlyOnce… measures");
            }
        }

        /// <summary>
        /// Every live bootstrap in the process, inactive included: the singleton handle only
        /// ever names one, so a leaked predecessor is invisible through it.
        /// </summary>
        static int LiveHostCount() =>
            Object.FindObjectsByType<SimulationHostBootstrap>(
                FindObjectsInactive.Include, FindObjectsSortMode.None).Length;

        /// <summary>
        /// The same measurement <c>RepeatedSessionTests.DiagnosticHandlerCount</c> makes,
        /// duplicated locally rather than shared, per <c>Assets/Tests/CLAUDE.md</c>.
        /// </summary>
        static int DiagnosticHandlerCount()
        {
            FieldInfo field = typeof(SimulationDiagnostics).GetField(
                "TickOverrun",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            Assert.That(field, Is.Not.Null, "SimulationDiagnostics.TickOverrun");
            var callback = field.GetValue(null) as System.Delegate;
            return callback?.GetInvocationList().Length ?? 0;
        }
    }
}
