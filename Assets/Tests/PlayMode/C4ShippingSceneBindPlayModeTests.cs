using System.Collections;
using NUnit.Framework;
using Tarsiege.Networking;
using Tarsiege.Simulation;
using Tarsiege.SimulationUnity;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using EntityId = Tarsiege.Simulation.EntityId;

namespace Tarsiege.Tests
{
    /// <summary>
    /// Manifest closure step 3, deliverable 2: the SHIPPING SCENE binds and ticks.
    ///
    /// <para>This is the gate C1 left open — "runtime composition must not be bound with
    /// a fabricated or partial content hash" — closed from the other side: the real
    /// sandbox scene, the real canonical manifest, the real production capability bundle,
    /// and the real map claim. It deliberately drives
    /// <see cref="SandboxSimulationSessionInstaller.Install"/> rather than a hand-built
    /// composition, so what the test proves is what the scene runs.</para>
    ///
    /// <para><see cref="PhaseC1SimulationHostPlayModeTests"/> is untouched and still owns
    /// the no-event composition's expectations; this fixture asserts the event-carrying
    /// composition adds exactly the cue pump and the commit adapter to those four
    /// systems, so the two files cannot drift apart silently.</para>
    /// </summary>
    public sealed class C4ShippingSceneBindPlayModeTests
    {
        SimulationHostBootstrap _bootstrap;

        /// <summary>
        /// Loads the REAL shipping scene — there is no way to prove "the shipping scene
        /// binds" without it. The matching teardown is not optional politeness: a
        /// PlayMode run shares one process, the bootstrap is deliberately a singleton,
        /// and leaving a live sandbox loaded makes every later fixture fight it for the
        /// world. Measured, not assumed: leaving it loaded broke seven unrelated tests.
        /// </summary>
        [UnitySetUp]
        public IEnumerator SetUp()
        {
            // A fresh-process CLI run uses -batchmode, where MenuScreen deliberately skips
            // the boot menu and GameBootstrap immediately spawns an offline avatar. That
            // avatar legitimately registers dynamic colliders, but this fixture is measuring
            // the scene-authored dynamics before play begins. Recreate the same held-at-menu
            // state the in-editor/MCP run has, explicitly, rather than making the assertion
            // depend on how the runner launched Unity.
            GameBootstrap.HoldForMenu = true;
            SceneManager.LoadScene(MapColliderRevision.SourceScene, LoadSceneMode.Single);
            yield return null;

            // LoadScene completes activation at the next frame boundary in a UnityTest. In
            // batch mode Start has therefore already performed its intentional auto-play by
            // the time the coroutine resumes. Remove that runner-only avatar and let the
            // simulation bootstrap prune its dynamic collider registrations before measuring
            // the authored set.
            GameBootstrap sceneBootstrap = Object.FindAnyObjectByType<GameBootstrap>();
            if (sceneBootstrap != null) sceneBootstrap.enabled = false;
            PlayerAvatar batchAvatar = LocalPlayerContext.Avatar;
            (sceneBootstrap?.SpawnHandler as RespawnManager)?.DespawnLocalAvatar();
            if (batchAvatar != null) Object.DestroyImmediate(batchAvatar.gameObject);
            Object.FindAnyObjectByType<MenuScreen>()?.Open();
            yield return null;
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            _bootstrap = null;

            // SYNCHRONOUS first, unload second. Destroy is deferred to end-of-frame, so
            // relying on scene unload alone leaves the singleton alive across the seam
            // into the next fixture — measured, not theorised: it took ten unrelated
            // tests red (PhaseC1 x3, VehicleRespawn x4, VisualHarness x2,
            // WorldQuerySharedScene x1, all inheriting a live session).
            foreach (SandboxSimulationSessionInstaller installer in
                     Object.FindObjectsByType<SandboxSimulationSessionInstaller>(
                         FindObjectsInactive.Include, FindObjectsSortMode.None))
                Object.DestroyImmediate(installer);
            SandboxSimulationSessionInstaller.Teardown();
            if (SimulationHostBootstrap.Instance != null)
                Object.DestroyImmediate(SimulationHostBootstrap.Instance.gameObject);

            Scene fresh = SceneManager.CreateScene(
                "C4ShippingTeardown" + Time.frameCount);
            SceneManager.SetActiveScene(fresh);
            Scene sandbox = SceneManager.GetSceneByPath(MapColliderRevision.SourceScene);
            if (sandbox.IsValid() && sandbox.isLoaded)
                yield return SceneManager.UnloadSceneAsync(sandbox);
            yield return null;
            GameBootstrap.HoldForMenu = false;

            // The leak is now a NAMED assertion owned by the fixture that can cause it.
            // A future regression fails here, in the test that loaded the scene, instead
            // of somewhere downstream in a test that did nothing wrong.
            Assert.That(SimulationHostBootstrap.Instance, Is.Null,
                "the shipping-scene fixture leaked a live SimulationHostBootstrap into " +
                "the rest of the PlayMode run");
            Assert.That(SandboxSimulationSessionInstaller.Bootstrap, Is.Null,
                "the shipping-scene fixture leaked the installer's static host handle");
        }

        SimulationHostBootstrap InstallOrReuse()
        {
            // The scene's own installer may already have composed the session; that IS
            // the shipping path, so reuse it rather than composing a second one (the
            // bootstrap is deliberately a singleton).
            if (SimulationHostBootstrap.Instance != null)
                return SimulationHostBootstrap.Instance;

            _bootstrap = SandboxSimulationSessionInstaller.Install(
                SimulationAuthority.Server, 1337UL);
            return _bootstrap;
        }

        [UnityTest]
        public IEnumerator TheShippingSceneBindsTheProductionBundleAndTicks()
        {
            SimulationHostBootstrap bootstrap = InstallOrReuse();

            Assert.That(bootstrap.IsSessionBound, Is.True,
                "the shipping scene must reach a bound session");
            Assert.That(bootstrap.SessionCapabilities, Is.Not.Null,
                "the shipping scene binds the EVENT-carrying composition, not the " +
                "no-event placeholder overload");
            Assert.That(bootstrap.Host.Contexts.Authority,
                Is.EqualTo(SimulationAuthority.Server));
            Assert.That(bootstrap.Host.Contexts.ExecutionMode,
                Is.EqualTo(SimulationExecutionMode.Live));

            // Five C1/C3/C5 systems plus the C4 cue pump and commit adapter, plus C5
            // milestone 4's egress-window pair (stage 1 open, stage 7 death state + close),
            // plus D-3 M4's stage-11 despawn executor, plus D-3b M4's stage-10
            // OwnerCorrectionSendSystem. If PhaseC1's count of five ever moves, this
            // assertion moves with it — by failing, which is how C5 milestone 5's new
            // stage-6 system was noticed here, D-3 M4's stage-11 one after it, and D-3b M4's
            // stage-10 one after that.
            //
            // 10 → 11 AT D-3b M4, and the eleventh is named rather than absorbed:
            // OwnerCorrectionSendSystem (SystemId 32) at SimStage.BuildSnapshots = 10, which
            // is after FinalizeStateHash (9) and before CommitConfirmedEffects (11) because a
            // correction reports the AUTHORITATIVE state of a tick and is therefore built once
            // that tick's state is final. It is registered in the SERVER composition only
            // (SandboxSimulationSessionInstaller.Install); the shipping scene composes Server,
            // which is why it appears here and would not on a predicting client.
            // 11 → 12 AT D-6, and 12 → 13 AT D-8; both are named rather than absorbed.
            // D-6 registers BaselineSnapshotSendSystem (SystemId 34), also server-only.
            // D-8 registers LifecycleCommittedEffectsSystem (SystemId 35) at
            // SimStage.CommitConfirmedEffects with OrderWithinStage 1 — after
            // CommitAdapterSystem at order 0, whose success it requires, and before
            // DespawnExecutionSystem (SystemId 31). That order is the §C-D3-8 policy itself:
            // committed effects advance through the CommittedEffects ordinal first, and
            // removal only afterwards. Both guard on Server-and-not-replay, so neither
            // appears on a predicting client.
            Assert.That(bootstrap.Host.SystemCount, Is.EqualTo(13),
                "C1 ingest + two movement substeps + C3 gameplay + the C5 projectile " +
                "system, the C5 M4 window and death-state systems, then the C4 cue pump " +
                "and commit adapter, then D-3 M4's DespawnExecutionSystem, then D-3b M4's " +
                "OwnerCorrectionSendSystem at stage 10, D-6's BaselineSnapshotSendSystem, " +
                "and D-8's LifecycleCommittedEffectsSystem at stage 11 order 1");
            Assert.That(bootstrap.Host.IsSealed, Is.True);

            yield return null;
            yield return null;
            Assert.That(bootstrap.Host.CurrentTick.Value, Is.GreaterThan(0UL),
                "the bound host must advance real ticks in the shipping scene");
        }

        [UnityTest]
        public IEnumerator TheBoundManifestIsTheRealCanonicalContent()
        {
            SimulationHostBootstrap bootstrap = InstallOrReuse();

            SimulationContentManifest canonical = CanonicalManifestSource.Build();
            Assert.That(canonical.Entries.Count, Is.GreaterThan(40),
                "a real manifest, not a fabricated stub");
            Assert.That(bootstrap.Host.Contexts.Config.ContentHash,
                Is.EqualTo(canonical.Hash),
                "the session must carry the canonical hash, rebuilt identically");
            Assert.That(bootstrap.Host.Contexts.Config.ContentHash,
                Is.Not.EqualTo(default(ContentHash256)));

            yield return null;
        }

        [UnityTest]
        public IEnumerator TheSceneAuthoredDynamicsAreAdoptedNotGuessed()
        {
            SimulationHostBootstrap bootstrap = InstallOrReuse();

            Assert.That(bootstrap.AdoptedSceneColliderCount, Is.GreaterThan(0),
                "the force fields, dummies and parked vehicles must gain identity");

            int statics = 0, sceneDynamics = 0, lifecycleDynamics = 0;
            foreach (SimColliderBinding binding in bootstrap.Registry.Bindings)
            {
                if (binding.ColliderClass == SimColliderClass.StaticLevel)
                {
                    statics++;
                    Assert.That(
                        SimColliderIdSpace.IsForgeAuthored(binding.ColliderId.Value),
                        Is.True, "a static id must live in the forge-authored half");
                    Assert.That(binding.EntityId.Value, Is.Zero);
                    continue;
                }

                Assert.That(
                    SimColliderIdSpace.IsLifecycleDerived(binding.ColliderId.Value),
                    Is.True, "a dynamic id must set bit 31");
                if (SceneAuthoredEntityIds.IsSceneAuthored(binding.EntityId))
                    sceneDynamics++;
                else
                    lifecycleDynamics++;
            }

            Assert.That(statics, Is.EqualTo(MapColliderRevision.Entries().Length),
                "every hashed static collider is bound and no other");
            Assert.That(sceneDynamics, Is.EqualTo(bootstrap.AdoptedSceneColliderCount),
                "the scene-adoption count must include only permanent scene dynamics");
            Assert.That(lifecycleDynamics, Is.EqualTo(
                    bootstrap.RegisteredAvatarColliderCount +
                    bootstrap.RegisteredRuntimeSpawnedColliderCount),
                "every non-scene dynamic must be tracked by its lifecycle owner");

            yield return null;
        }

        [UnityTest]
        public IEnumerator ASpawnedDeployableIsResolvableByASimulationQuery()
        {
            SimulationHostBootstrap bootstrap = InstallOrReuse();
            SimulationSessionCapabilities capabilities = bootstrap.SessionCapabilities;
            Assert.That(capabilities, Is.Not.Null);

            // Ski-landing on a deployed turret must RESOLVE, not latch a fatal: the
            // lifecycle backend registers the instance's colliders on the same journal
            // entry that spawned it.
            uint content = 0U;
            foreach (SimulationContentEntry entry in CanonicalManifestSource.Build().Entries)
                if (entry.Kind == SimulationContentKind.Pack) { content = entry.Id.Value; break; }
            Assert.That(content, Is.Not.Zero, "no pack content to deploy");

            var entity = new EntityId(
                SceneAuthoredEntityIds.SceneAuthoredNamespace | 4242UL);
            var request = new EntityLifecycleRequest(
                EntityLifecycleKind.Spawn,
                entity,
                null,
                new StableContentId(content),
                new SimTick(bootstrap.Host.CurrentTick.Value + 1UL),
                99UL);

            EntityLifecycleResult result = capabilities.Lifecycle.Apply(request);

            // A pack id that maps to no deployable prefab is a legitimate refusal by
            // name; what must never happen is a spawn that leaves an unattributable
            // collider in the world.
            if (!result.Applied)
            {
                Assert.That(result.RejectionCode, Is.Not.Empty,
                    "a refused spawn must name its reason");
                yield return null;
                yield break;
            }

            Assert.That(capabilities.InstanceResolver, Is.Not.Null);
            Assert.That(
                capabilities.InstanceResolver.TryResolve(
                    result.Entity, out IEntityLifecycleInstance instance),
                Is.True, "an applied spawn must be resolvable to its instance");

            var behaviour = instance as MonoBehaviour;
            Assert.That(behaviour, Is.Not.Null);
            foreach (Collider collider in
                     behaviour.GetComponentsInChildren<Collider>(true))
            {
                SimColliderBinding binding = bootstrap.Registry.ResolveOrThrow(
                    collider, bootstrap.Diagnostics);
                Assert.That(
                    SimColliderIdSpace.IsLifecycleDerived(binding.ColliderId.Value),
                    Is.True);
                Assert.That(binding.EntityId, Is.EqualTo(result.Entity));
            }

            yield return null;
        }
    }
}
