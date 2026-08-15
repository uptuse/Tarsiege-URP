using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using Tarsiege.Networking;
using Tarsiege.Simulation;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Tarsiege.Tests
{
    /// <summary>
    /// D-3b M2 — the client-side session composition, BOUND. Everything here needs a
    /// live <c>SimulationHostBootstrap</c>, which edit mode cannot produce
    /// (<c>Awake</c> does not run for a non-<c>ExecuteAlways</c> MonoBehaviour outside
    /// play mode), so this fixture carries three of the four test names §3.2 pre-declared
    /// for <c>D3bClientSessionCompositionTests</c> plus the one it declared here. The
    /// names are kept verbatim; only their assembly moved, under M1's measured precedent.
    ///
    /// <para><b>What M2 is, stated once so the assertions below are readable as a set.</b>
    /// A pure client used to compose NOTHING — the installer refused with
    /// <c>LastRefusal = "client_role"</c>, so <c>SimulationHostBootstrap.Instance</c> was
    /// null on every client, the motor was switched off and an error was logged. M2
    /// composes a real <see cref="SimulationAuthority.PredictingOwner"/> session in its
    /// place. It composes and NOTHING ELSE: no prediction path, no correction
    /// consumption, no motor re-enable — those are M3's, and
    /// <see cref="APredictingOwnerSessionRegistersNoPredictionPathAtM2"/> is what stops
    /// M2 from quietly becoming M3.</para>
    ///
    /// <para><b>OQ-B11's acceptance condition has two halves and both are here:</b>
    /// (a) a client session that BINDS AND TICKS as <c>PredictingOwner</c> — real ticks,
    /// <c>CurrentTick &gt; 0</c>, over a non-empty system set; and (b) the M1 guard
    /// FIRING against a deliberately miscomposed session, which is
    /// <see cref="AMiscomposedClientSessionIsRefusedByTheM1Guard"/>. Half (b) is what
    /// makes the authority in half (a) load-bearing instead of decorative.</para>
    ///
    /// <para>The fixture hygiene is copied from
    /// <c>D3bHostNeverPredictsPlayModeTests</c> deliberately: a PlayMode run shares one
    /// process, the bootstrap is a singleton that THROWS on a second instance, and
    /// leaving a live sandbox loaded is measured to have broken ten unrelated tests.</para>
    /// </summary>
    public sealed class D3bClientSessionPlayModeTests
    {
        /// <summary>
        /// A real <see cref="ISimSystem"/> whose only property is that it IS an
        /// <see cref="IOwnerPredictionPath"/>. Its id sits far outside every production
        /// id, so registering it is a §C11 question and nothing else.
        /// </summary>
        sealed class PlantedPredictionPath : ISimSystem, IOwnerPredictionPath
        {
            public uint StableSystemId => 90231U;
            public SimStage Stage => SimStage.AcceptAndValidateCommands;
            public short OrderWithinStage => -1;
            public void Tick(in SimContext context) { }
        }

        /// <summary>
        /// The SHIPPING server schedule, pinned as the sealed pipeline reports it —
        /// <c>SimPipeline</c> sorts by (Stage, OrderWithinStage, StableSystemId), so this
        /// is the execution order, not a set. Every id is a named public const rather
        /// than a magic number, so a renumbering fails to compile instead of failing
        /// mysteriously.
        ///
        /// <para>M2 must not move this. The client session is composed through a
        /// DIFFERENT overload rather than by subtracting systems from this one, which is
        /// why "unchanged" is a claim worth asserting rather than an obvious one.</para>
        ///
        /// <para><b>MOVED BY D-3b M4, deliberately — and it is the AUTHORITATIVE schedule's
        /// first change in this bundle.</b> M4 lands §C16's server send side, so the
        /// authoritative composition gains exactly one row:
        /// <c>OwnerCorrectionSendSystem</c> at stage 10 (<c>BuildSnapshots</c>), between
        /// <c>DeathStateCommitSystem</c> (stage 7) and the stage-11 commit block. The
        /// position is the claim: a correction reports the AUTHORITATIVE state of a tick, so
        /// it is built after <c>FinalizeStateHash</c> (9) and before
        /// <c>CommitConfirmedEffects</c> (11). M2's assertion that it must not perturb the
        /// server composition stands for M2; M4's perturbation is pre-declared in
        /// FINGERPRINT_LEDGER row 4 rather than discovered here.</para>
        ///
        /// <para><b>MOVED AGAIN BY D-8, deliberately.</b> The authoritative composition gains
        /// exactly one more row: <c>LifecycleCommittedEffectsSystem</c> (SystemId 35) at stage 11
        /// (<c>CommitConfirmedEffects</c>), <c>OrderWithinStage</c> 1. The position is again the
        /// claim, and it is D-8's ordering policy expressed as a schedule: it sits AFTER
        /// <c>CommitAdapterSystem</c> (order 0), whose successful completion it requires before it
        /// will advance a committed death through the CommittedEffects ordinal, and BEFORE
        /// <c>DespawnExecutionSystem</c> (order <c>short.MaxValue</c>), because removal is the last
        /// act. It guards on Server-and-not-replay like the rest of the block, so the client
        /// schedule below is unmoved — which is once more a claim worth asserting rather than an
        /// obvious one.</para>
        /// </summary>
        static readonly uint[] ExpectedServerSchedule =
        {
            DamageEgressWindowSystem.SystemId,          // stage 1, order short.MinValue
            SimulationHostBootstrap.CommandIngestSystemId,   // stage 1, order 0
            SimulationHostBootstrap.MovementSubstep1SystemId,// stage 3
            SimulationHostBootstrap.MovementSubstep2SystemId,// stage 4
            AvatarGameplaySystem.SystemId,              // stage 5
            ProjectileSystem.SystemId,                  // stage 6
            DeathStateCommitSystem.SystemId,            // stage 7, order short.MaxValue
            OwnerCorrectionSendSystem.SystemId,         // stage 10, order 0
            BaselineSnapshotSendSystem.SystemId,        // stage 10, order 1 (D6)
            LocalCuePumpSystem.SystemId,                // stage 11, order -1
            CommitAdapterSystem.SystemId,               // stage 11, order 0
            LifecycleCommittedEffectsSystem.SystemId,   // stage 11, order 1 (D8)
            DespawnExecutionSystem.SystemId             // stage 11, order short.MaxValue
        };

        /// <summary>
        /// The client schedule: the owner-prediction path, command ingest, both movement
        /// substeps, avatar gameplay, projectiles. Exactly the systems that advance an avatar,
        /// and none of the Server-authority event/lifecycle block — see
        /// <c>SandboxSimulationSessionInstaller.InstallPredictingOwner</c> for why each
        /// omission is a decision rather than an oversight.
        ///
        /// <para><b>MOVED BY D-3b M3, deliberately.</b> M2 pinned five systems and asserted
        /// zero prediction paths, which is what stopped M2 from quietly becoming M3. M3 is now
        /// landing, and it adds exactly one row: <c>OwnerPredictionController</c> at stage 1,
        /// <c>OrderWithinStage</c> -1 — <b>before</b> <c>SimCommandIngestSystem</c> (order 0),
        /// because a tick that consumes a correction must roll back and replay before it
        /// ingests this tick's command (§C16). The schedule is the SEALED execution order, so
        /// that "before" is asserted here rather than asserted about a set.</para>
        /// </summary>
        static readonly uint[] ExpectedClientSchedule =
        {
            BaselineApplySystem.SystemId,                     // stage 1, order -2 (D6)
            SimulationHostBootstrap.OwnerPredictionSystemId, // stage 1, order -1
            SimulationHostBootstrap.CommandIngestSystemId,   // stage 1, order 0
            SimulationHostBootstrap.MovementSubstep1SystemId,
            SimulationHostBootstrap.MovementSubstep2SystemId,
            AvatarGameplaySystem.SystemId,
            ProjectileSystem.SystemId
        };

        SimulationHostBootstrap _bootstrap;
        readonly List<GameObject> _spawned = new List<GameObject>();

        /// <summary>
        /// <b>The sandbox scene composes its own SERVER session, and M2 cannot reuse it.</b>
        /// <c>SandboxSimulationSessionInstaller.Start</c> runs during the load frames
        /// below and installs <see cref="SimulationAuthority.Server"/>, so
        /// <c>SimulationHostBootstrap.Instance</c> is already live before any test body
        /// runs — and the bootstrap's <c>Awake</c> throws <i>"A process may contain only
        /// one SimulationHostBootstrap"</i> on the second one. Measured: all five tests
        /// here failed on exactly that, first run.
        ///
        /// <para><b>Why this fixture cannot do what M1's did.</b>
        /// <c>D3bHostNeverPredictsPlayModeTests.InstallOrReuse</c> REUSES the scene's
        /// instance, which is correct there — its subject IS the shipping Server
        /// composition. M2's subject is a <see cref="SimulationAuthority.PredictingOwner"/>
        /// session, and authority is fixed at bind, so reuse is not available: the
        /// scene's session has to GO before a client one can exist.</para>
        ///
        /// <para>The teardown is torn out into this helper and called from both ends
        /// rather than duplicated — a fixture whose SetUp and TearDown clean up
        /// differently is a fixture that leaks in one direction.</para>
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

            // Everything is destroyed with DestroyImmediate, so the process is clean
            // synchronously; the frame is yielded anyway so any Update that observes the
            // absence runs BEFORE a test body composes over it rather than during.
            DestroyLiveSession();

            // The shipping scene intentionally auto-plays in a batch process, so its
            // first frame can create an offline avatar even though an in-editor run is
            // held at the menu. That avatar is not the subject of this composition
            // fixture and its collider would otherwise be adopted once as a scene
            // dynamic and again as an offline avatar by the authoritative case. Normalize
            // both runners to the same no-player session boundary before composing.
            var avatars = new List<PlayerAvatar>(RegistryOf<PlayerAvatar>.Items);
            for (int i = 0; i < avatars.Count; i++)
                if (avatars[i] != null)
                    Object.DestroyImmediate(avatars[i].gameObject);
            yield return null;

            Assert.That(SimulationHostBootstrap.Instance, Is.Null,
                "the scene's own Server session must be gone before a client session " +
                "can be composed — a leftover host makes every test here fail in Awake " +
                "rather than on its subject");
            Assert.That(SandboxSimulationSessionInstaller.Bootstrap, Is.Null,
                "and the installer's static handle with it");
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            _bootstrap = null;

            for (int i = 0; i < _spawned.Count; i++)
                if (_spawned[i] != null) Object.DestroyImmediate(_spawned[i]);
            _spawned.Clear();

            DestroyLiveSession();

            Scene fresh = SceneManager.CreateScene(
                "D3bClientSessionTeardown" + Time.frameCount);
            SceneManager.SetActiveScene(fresh);
            Scene sandbox = SceneManager.GetSceneByPath(MapColliderRevision.SourceScene);
            if (sandbox.IsValid() && sandbox.isLoaded)
                yield return SceneManager.UnloadSceneAsync(sandbox);
            yield return null;

            Assert.That(SimulationHostBootstrap.Instance, Is.Null,
                "this fixture leaked a live SimulationHostBootstrap into the rest of " +
                "the PlayMode run");
            Assert.That(SandboxSimulationSessionInstaller.Bootstrap, Is.Null,
                "this fixture leaked the installer's static host handle");
        }

        SimulationHostBootstrap InstallClient()
        {
            _bootstrap = SandboxSimulationSessionInstaller.InstallPredictingOwner(1337UL);
            return _bootstrap;
        }

        /// <summary>
        /// Yields until the session has actually committed a tick, or gives up.
        ///
        /// <para><b>A frame is not a tick.</b> <c>SimulationHost.Advance</c> accumulates
        /// real elapsed seconds and commits only when the accumulator reaches
        /// <c>1/60</c> s, so in the editor a rendered frame can be shorter than one
        /// authoritative tick. Measured rather than reasoned about: a single
        /// <c>yield return null</c> left <c>CurrentTick</c> at 0 and failed
        /// <see cref="AConnectedClientNoLongerLogsNoBoundCanonicalSimulationHost"/>
        /// (job <c>b33f85bf</c>).</para>
        ///
        /// <para>Waiting on the CONDITION is the honest form and not a weakening: the
        /// claim under test is that the session ticks, never that it ticks within some
        /// frame count. The bound is what keeps a session that will NEVER tick — the
        /// failure this fixture must still catch — from hanging the run instead of
        /// failing it. At 60 Hz the cap is four seconds of slack.</para>
        /// </summary>
        static IEnumerator TicksAtLeastOnce(SimulationHostBootstrap bootstrap)
        {
            const int MaxFrames = 240;
            for (int frame = 0;
                 frame < MaxFrames && bootstrap.Host.CurrentTick.Value == 0UL;
                 frame++)
                yield return null;
        }

        // -------------------------------------- OQ-B11 acceptance (a): binds and ticks

        /// <summary>
        /// <b>THE NAME DATES FROM M2, WHEN THE ANSWER WAS ZERO.</b> M2's own note said it: this
        /// test <i>"is what stops M2 from quietly becoming M3"</i>, and the pre-declared name
        /// is kept because renaming an acceptance test churns the ledger row it is named in
        /// (the same correction <c>EveryCompositionEntryPointYieldsServerAuthority</c> carries
        /// after M2 moved its tables). D-3b M3 has now landed the controller, so the count is
        /// <b>exactly one</b> — and the assertion is strictly stronger than the old one rather
        /// than weaker: "zero" would pass for a session that registered nothing at all, while
        /// "exactly one, at this position in the sealed schedule, and it is a prediction path
        /// the §C11 guard recognises" cannot.
        /// </summary>
        [UnityTest]
        public IEnumerator APredictingOwnerSessionRegistersNoPredictionPathAtM2()
        {
            SimulationHostBootstrap bootstrap = InstallClient();

            Assert.That(bootstrap.IsSessionBound, Is.True,
                "the client composition must reach a BOUND session — the whole point of " +
                "M2 is that a pure client stops composing nothing");
            Assert.That(bootstrap.SessionAuthority,
                Is.EqualTo(SimulationAuthority.PredictingOwner),
                "a pure client is the one role §C11 marks ✅ for prediction, and this " +
                "process spells that PredictingOwner");
            Assert.That(bootstrap.Host.Contexts.Authority,
                Is.EqualTo(SimulationAuthority.PredictingOwner),
                "the recorded authority and the context factory's authority are one " +
                "fact and must never disagree");
            Assert.That(bootstrap.Host.Contexts.ExecutionMode,
                Is.EqualTo(SimulationExecutionMode.Prediction),
                "OQ-B4: the session's execution mode is FIXED for its lifetime and is " +
                "an EXISTING enum member — a new one would be an enumv atom in a bundle " +
                "that pre-declares zero, which is a stop, not an append");

            // The system set, exactly. Non-vacuity comes first: a composition that
            // registered nothing would satisfy "no prediction path" for the wrong reason.
            Assert.That(bootstrap.Host.SystemCount, Is.EqualTo(ExpectedClientSchedule.Length),
                "the client composes the systems that advance an avatar plus M3's one " +
                "prediction path, and none of the Server-authority event/lifecycle block");
            Assert.That(bootstrap.RegisteredPredictionPathCount, Is.EqualTo(1),
                "M2 composed; M3 predicts. EXACTLY ONE prediction path — a second would be " +
                "a stop, and zero would mean M3's registration silently missed the " +
                "bind→first-Update window the seam is only open in");
            Assert.That(
                SandboxSimulationSessionInstaller.PredictionController, Is.Not.Null,
                "the composition must publish its controller: registration and owner " +
                "BINDING are separated by the sealing seam, so the ownership seam has to be " +
                "able to find it later");
            Assert.That(
                SandboxSimulationSessionInstaller.PredictionController.IsOwnerBound, Is.False,
                "and it must arrive with NO owner bound — the avatar does not exist yet, and " +
                "a controller that predicted something at composition time would be " +
                "predicting a body nobody owns");
            Assert.That(SandboxSimulationSessionInstaller.CorrectionSender, Is.Null,
                "D-3b M4, §C11 on the EGRESS side: a predicting client has no authority, so " +
                "it composes no owner-correction send side. A client publishing corrections " +
                "would be telling its peers what its own prediction thinks");
            Assert.That(SandboxSimulationSessionInstaller.BaselineApplier, Is.Not.Null,
                "D6 client composition must publish its stage-1 bounded baseline applier");
            Assert.That(SandboxSimulationSessionInstaller.BaselineSender, Is.Null,
                "a predicting client has no authoritative baseline sender");

            // Now let it actually run. A session asserted about but never ticked is a
            // session nothing has been proven about.
            yield return TicksAtLeastOnce(bootstrap);

            Assert.That(bootstrap.Host.CurrentTick.Value, Is.GreaterThan(0UL),
                "the client session must TICK, not merely bind — this is the half of " +
                "the acceptance condition that a bind-only assertion cannot reach");
            Assert.That(bootstrap.Host.IsFatal, Is.False,
                "a client session that latched fatal on its own first ticks would be a " +
                "composition that binds and cannot run: " +
                (bootstrap.Host.FatalException != null
                    ? bootstrap.Host.FatalException.ToString()
                    : "<none>"));

            var schedule = new List<uint>();
            bootstrap.Host.Pipeline.CopyScheduleTo(schedule);
            Assert.That(schedule, Is.EqualTo(new List<uint>(ExpectedClientSchedule)),
                "the client's sealed schedule, in execution order. Found: " +
                string.Join(",", schedule.ConvertAll(id => id.ToString()).ToArray()));

            Assert.That(bootstrap.RegisteredPredictionPathCount, Is.EqualTo(1),
                "still exactly one after real ticks");
            Assert.That(
                SandboxSimulationSessionInstaller.PredictionController.PredictedTickCount,
                Is.Zero,
                "and it predicted NOTHING across those ticks, because no owner is bound — a " +
                "controller that predicted without an avatar would be predicting a default " +
                "struct and appending it to a history the next correction would replay");

            // §C15.3 — D-3b predicts the owner's own avatar and NOTHING else. Offline
            // adoption reaches past RegisterAvatar into the applier, the motor actors and
            // the gameplay actors, so a PredictingOwner session stands it down. That the
            // adopting Update ran at all is proved by CurrentTick above.
            Assert.That(bootstrap.AdoptedOfflineAvatarCount, Is.Zero,
                "a predicting client session must adopt no avatar — remote gameplay " +
                "prediction is forbidden outright by §C15.3, and the owner's own motor " +
                "arrives with M3's controller, not before it");
        }

        // ------------------------------------------------------------ collider classes

        [UnityTest]
        public IEnumerator AClientSessionSelectsPredictorColliderClasses()
        {
            SimulationHostBootstrap bootstrap = InstallClient();

            // The classes are chosen at bind, over a registry built from the LOADED
            // SCENE — so this assertion is only about something if the scene was really
            // scanned. It was: InstallPredictingOwner calls
            // RequireMapColliderRevisionMatch, and MapColliderRevisionGuard compares the
            // built registry against the generated revision table at bind. A session that
            // scanned an empty world would have thrown MapColliderRevisionDriftException
            // instead of reaching this line, so "it bound" IS the scan evidence — and the
            // registry is asserted live rather than inferred.
            Assert.That(bootstrap.IsSessionBound, Is.True,
                "the client bind must survive the map-revision claim, which is what " +
                "proves it built its registry from the sandbox scene");
            Assert.That(bootstrap.ColliderRegistryOrNull, Is.Not.Null,
                "a bound session with no collider registry would make the class mask a " +
                "statement about nothing");

            Assert.That(bootstrap.IncludedColliderClasses,
                Is.EqualTo(SimColliderClassMask.PredictorDefault),
                "PredictorDefault was written into BindSessionCore's authority switch " +
                "long before anything exercised it; M2 is the first composition that does");

            Assert.That(
                bootstrap.IncludedColliderClasses & SimColliderClassMask.ServerOnlyDynamic,
                Is.EqualTo(SimColliderClassMask.None),
                "a predicting client must not resolve server-only dynamics — an avatar " +
                "it could see in a query would need the rollback story for that query " +
                "first (RegisterAvatarColliders' own note)");
            Assert.That(
                bootstrap.IncludedColliderClasses & SimColliderClassMask.StaticLevel,
                Is.Not.EqualTo(SimColliderClassMask.None),
                "and it MUST resolve the static level, or ski and jet — which are ground " +
                "queries — would predict against nothing");

            yield return null;
        }

        // ---------------------------------------------- the server composition is intact

        [UnityTest]
        public IEnumerator TheServerCompositionIsUnchangedByteForByteInItsSystemSet()
        {
            _bootstrap = SandboxSimulationSessionInstaller.Install(
                SimulationAuthority.Server, 1337UL);

            yield return TicksAtLeastOnce(_bootstrap);

            Assert.That(_bootstrap.Host.CurrentTick.Value, Is.GreaterThan(0UL),
                "the pipeline seals on the first Advance, and an unsealed pipeline " +
                "refuses to report its schedule at all");

            var schedule = new List<uint>();
            _bootstrap.Host.Pipeline.CopyScheduleTo(schedule);
            Assert.That(schedule, Is.EqualTo(new List<uint>(ExpectedServerSchedule)),
                "M2 adds a client composition; it must not perturb the authoritative " +
                "one by a single system or a single position. M4 adds exactly ONE row to " +
                "the authoritative schedule — the §C16 send side at stage 10 — and it is " +
                "pinned by position, not merely by presence. Found: " +
                string.Join(",", schedule.ConvertAll(id => id.ToString()).ToArray()));

            Assert.That(SandboxSimulationSessionInstaller.CorrectionSender, Is.Not.Null,
                "D-3b M4: an authoritative session publishes the handle the ownership seam " +
                "registers owners into. A null handle means every avatar spawns into a " +
                "silent skip and the send side is composed but unreachable");
            Assert.That(
                SandboxSimulationSessionInstaller.CorrectionSender.SourceCount, Is.Zero,
                "and it is composed with NO owners: the pipeline seals on the first Advance " +
                "while the avatars it will publish do not exist for many frames yet");
            Assert.That(SandboxSimulationSessionInstaller.PredictionController, Is.Null,
                "§C11: the two handles are never both non-null — a process either has " +
                "authority or predicts");
            Assert.That(SandboxSimulationSessionInstaller.BaselineSender, Is.Not.Null,
                "D6 authority must compose its baseline snapshot and recovery sender");
            Assert.That(SandboxSimulationSessionInstaller.BaselineApplier, Is.Null,
                "an authoritative process does not apply transport baselines");

            Assert.That(_bootstrap.SessionAuthority,
                Is.EqualTo(SimulationAuthority.Server));
            Assert.That(_bootstrap.Host.Contexts.ExecutionMode,
                Is.EqualTo(SimulationExecutionMode.Live),
                "the authoritative session stays Live — the client's Prediction mode is " +
                "the client's");
            Assert.That(_bootstrap.IncludedColliderClasses,
                Is.EqualTo(SimColliderClassMask.ServerAll));
            Assert.That(_bootstrap.RegisteredPredictionPathCount, Is.Zero,
                "§C11: a host has authority, so it must not also predict");

            // And the two sets are genuinely different, which is what makes the pin above
            // a pin rather than a tautology.
            Assert.That(ExpectedServerSchedule.Length,
                Is.GreaterThan(ExpectedClientSchedule.Length));
        }

        // ------------------------------------------- the error this milestone removes

        [UnityTest]
        public IEnumerator AConnectedClientNoLongerLogsNoBoundCanonicalSimulationHost()
        {
            // The precondition of the error, quoted from NetworkPlayerOwnership: it logs
            // "No bound canonical simulation host" and disables the motor when
            // `simulationHost == null || !simulationHost.IsSessionBound`. On a pure client
            // that was ALWAYS true, because the installer refused. Assert the branch
            // condition, not the absence of a string — the condition is what changed.
            Assert.That(
                SandboxSimulationSessionInstaller.AuthorityForRole(LaunchRole.Client),
                Is.EqualTo(SimulationAuthority.PredictingOwner),
                "a client process now dispatches to a composition instead of a refusal");

            SimulationHostBootstrap bootstrap = InstallClient();
            yield return TicksAtLeastOnce(bootstrap);

            Assert.That(SimulationHostBootstrap.Instance, Is.Not.Null,
                "the first half of the error's condition is now false");
            Assert.That(SimulationHostBootstrap.Instance.IsSessionBound, Is.True,
                "and so is the second — which together is the whole condition");
            Assert.That(ReferenceEquals(SimulationHostBootstrap.Instance, bootstrap),
                Is.True,
                "the client's session is THE process singleton the ownership seam reads, " +
                "not a second host beside it");

            // RegisterAvatar's client contract: it registers for QUERY RESOLVABILITY and
            // reports success. NetworkPlayerOwnership treats a false return as a hard
            // failure and throws, so "registered nothing and said so" would replace one
            // client-side fatal with another.
            Assert.That(bootstrap.Host.CurrentTick.Value, Is.GreaterThan(0UL),
                "and the session the ownership seam finds is a RUNNING one");

            LogAssert.NoUnexpectedReceived();
        }

        // ------------------------------- OQ-B11 acceptance (b): the guard FIRES on a
        // ------------------------------- deliberately miscomposed client session

        [UnityTest]
        public IEnumerator AMiscomposedClientSessionIsRefusedByTheM1Guard()
        {
            // The miscomposition OQ-B11 names: a session composed as Server where a
            // CLIENT composition was intended. Everything is held equal — same manifest,
            // same quantum, same layer mask, same Prediction execution mode, same
            // registration seam, same fixture — and ONE literal differs. That is what
            // makes this a discrimination rather than a demonstration.
            SimulationHostBootstrap miscomposed = BindStandalone(
                "D3bMiscomposedClientSession", SimulationAuthority.Server);

            HostNeverPredictsException thrown =
                Assert.Throws<HostNeverPredictsException>(
                    () => miscomposed.RegisterSessionSystem(new PlantedPredictionPath()),
                    "a session that HAS authority may not carry a prediction path, and " +
                    "composing it with a client's execution mode does not make it a " +
                    "client — §C11 keys on AUTHORITY");

            Assert.That(thrown.Message, Does.Contain("host-never-predicts"));
            Assert.That(thrown.Message,
                Does.Contain(OwnerPredictionPathGuard.ContractAnchor));
            Assert.That(thrown.Message, Does.Contain(typeof(PlantedPredictionPath).FullName));
            Assert.That(thrown.Message, Does.Contain("PredictingOwner"),
                "the refusal must name the fix — compose the client session as " +
                "PredictingOwner — not merely the violation");
            Assert.That(miscomposed.RegisteredPredictionPathCount, Is.Zero,
                "refused, not half-registered");

            Object.DestroyImmediate(miscomposed.gameObject);
            _spawned.Clear();
            yield return null;

            // The other direction, and it is the half that stops this from being a guard
            // that simply refuses everything: the SAME registration into a correctly
            // composed client session is permitted.
            SimulationHostBootstrap correct = BindStandalone(
                "D3bCorrectlyComposedClientSession",
                SimulationAuthority.PredictingOwner);

            Assert.DoesNotThrow(
                () => correct.RegisterSessionSystem(new PlantedPredictionPath()),
                "PredictingOwner is the one authority §C11 marks ✅; a guard that " +
                "refused here too would satisfy every assertion above and prove nothing");
            Assert.That(correct.RegisteredPredictionPathCount, Is.EqualTo(1),
                "and the session must COUNT what it accepted, or the composition-level " +
                "re-check has nothing to re-check");

            yield return null;
        }

        // ------------------------------------------------------------------ helpers

        /// <summary>
        /// A bare bound session over a one-bit layer mask, so the registry build is
        /// trivial and the assertion is about the composition rather than about the
        /// sandbox scene. <c>enabled = false</c> immediately after the bind keeps the
        /// pipeline UNSEALED: <c>SimPipeline</c> seals on the host's first
        /// <c>Advance</c>, and the registration seam M3 uses is only open in the
        /// bind→first-<c>Update</c> window (measured at M1).
        /// </summary>
        SimulationHostBootstrap BindStandalone(string name, SimulationAuthority authority)
        {
            var hostObject = new GameObject(name);
            _spawned.Add(hostObject);
            SimulationHostBootstrap bootstrap =
                hostObject.AddComponent<SimulationHostBootstrap>();
            bootstrap.ConfigureWorldQueries(1, 1u << 31);
            bootstrap.BindSession(
                TestManifest(),
                1337UL,
                authority,
                SimulationExecutionMode.Prediction);
            bootstrap.enabled = false;
            return bootstrap;
        }

        static SimulationContentManifest TestManifest()
        {
            var builder = new SimulationContentManifestBuilder();
            builder.Add(new SimulationContentEntry(
                new StableContentId(900031),
                SimulationContentKind.MovementTuning,
                1,
                new byte[] { 3, 1, 4, 1 }));
            return builder.Build();
        }
    }
}
