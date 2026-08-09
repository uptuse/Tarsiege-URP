using System.Collections;
using NUnit.Framework;
using Tarsiege.Networking;
using Tarsiege.Simulation;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Tarsiege.Tests
{
    /// <summary>
    /// D-3b M1, the bound-composition half of the §C11 host-never-predicts guard.
    ///
    /// <para><b>This is where condition C-B1 is discharged.</b> The EditMode fixture
    /// proves the guard's DECISION; this one proves the guard is actually IN the shipping
    /// composition, by taking the real <c>SandboxSimulationSessionInstaller</c> path — the
    /// one the sandbox scene runs, at <c>SimulationAuthority.Server</c> — and registering
    /// a real prediction path into it. A guard that were merely green because nothing
    /// predictive exists yet would pass <see cref="AnAuthoritativeSessionRegistersNoPredictionPath"/>
    /// and FAIL <see cref="ThePlantedPredictionPathIsRefused"/>, which is exactly the
    /// discrimination C-B1 asks for.</para>
    ///
    /// <para><b>Why authority and not an NGO role.</b> §C11 marks Offline, Listen host and
    /// Dedicated server all ❌ for prediction, and all three compose as
    /// <see cref="SimulationAuthority.Server"/>
    /// (<c>SandboxSimulationSessionInstaller.Start</c> installs Server for every role
    /// except a pure client). So driving the offline shipping composition tests the
    /// listen-host case too, by construction — and it does so without a
    /// <c>NetworkManager.StartHost</c>, whose evidence the contract calls developer
    /// convenience rather than evidence anyway. The guard cannot be fooled by a role it
    /// never reads.</para>
    ///
    /// <para>The fixture hygiene below is copied from
    /// <c>C4ShippingSceneBindPlayModeTests</c> deliberately, and it is not politeness:
    /// a PlayMode run shares one process, the bootstrap is a singleton, and leaving a
    /// live sandbox loaded is measured to have broken ten unrelated tests.</para>
    /// </summary>
    public sealed class D3bHostNeverPredictsPlayModeTests
    {
        /// <summary>
        /// The planted prediction path: a do-nothing <see cref="ISimSystem"/> whose only
        /// property is that it IS an <see cref="IOwnerPredictionPath"/>. Its id sits far
        /// outside every production id, so registering it into a real session is a §C11
        /// violation and nothing else.
        /// </summary>
        sealed class PlantedPredictionPath : ISimSystem, IOwnerPredictionPath
        {
            public uint StableSystemId => 90221U;
            public SimStage Stage => SimStage.AcceptAndValidateCommands;
            public short OrderWithinStage => -1;
            public void Tick(in SimContext context) { }
        }

        /// <summary>The negative control — identical, minus the marker.</summary>
        sealed class PlainSystem : ISimSystem
        {
            public uint StableSystemId => 90222U;
            public SimStage Stage => SimStage.ObjectivesAndWorldRules;
            public short OrderWithinStage => 0;
            public void Tick(in SimContext context) { }
        }

        SimulationHostBootstrap _bootstrap;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            SceneManager.LoadScene(MapColliderRevision.SourceScene, LoadSceneMode.Single);
            yield return null;
            yield return null;
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            _bootstrap = null;

            foreach (SandboxSimulationSessionInstaller installer in
                     Object.FindObjectsByType<SandboxSimulationSessionInstaller>(
                         FindObjectsInactive.Include, FindObjectsSortMode.None))
                Object.DestroyImmediate(installer);
            SandboxSimulationSessionInstaller.Teardown();
            if (SimulationHostBootstrap.Instance != null)
                Object.DestroyImmediate(SimulationHostBootstrap.Instance.gameObject);

            Scene fresh = SceneManager.CreateScene(
                "D3bHostNeverPredictsTeardown" + Time.frameCount);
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

        SimulationHostBootstrap InstallOrReuse()
        {
            if (SimulationHostBootstrap.Instance != null)
                return SimulationHostBootstrap.Instance;

            _bootstrap = SandboxSimulationSessionInstaller.Install(
                SimulationAuthority.Server, 1337UL);
            return _bootstrap;
        }

        // ------------------------------------------------------------------ G1

        [UnityTest]
        public IEnumerator AnAuthoritativeSessionRegistersNoPredictionPath()
        {
            SimulationHostBootstrap bootstrap = InstallOrReuse();

            Assert.That(bootstrap.IsSessionBound, Is.True,
                "the shipping composition must reach a bound session, or every " +
                "assertion below is about nothing");
            Assert.That(bootstrap.SessionAuthority, Is.EqualTo(SimulationAuthority.Server),
                "the shipping composition is authoritative — §C11 marks it ❌ for " +
                "prediction");
            Assert.That(bootstrap.Host.Contexts.Authority,
                Is.EqualTo(SimulationAuthority.Server),
                "the recorded authority and the context factory's authority are the " +
                "same fact and must never disagree");

            // Non-vacuity: the guard ran against a REAL registered set, not an empty one.
            Assert.That(bootstrap.Host.SystemCount, Is.GreaterThan(0),
                "a composition that registered nothing would satisfy 'no prediction " +
                "path' for the wrong reason");
            Assert.That(bootstrap.RegisteredPredictionPathCount, Is.Zero,
                "an authoritative session must carry zero IOwnerPredictionPath systems");

            yield return null;
        }

        // ------------------------------------------- the planted red, condition C-B1

        [UnityTest]
        public IEnumerator ThePlantedPredictionPathIsRefused()
        {
            SimulationHostBootstrap bootstrap = InstallOrReuse();
            Assert.That(bootstrap.SessionAuthority,
                Is.EqualTo(SimulationAuthority.Server));

            int systemsBefore = bootstrap.Host.SystemCount;
            Assert.That(systemsBefore, Is.GreaterThan(0));

            HostNeverPredictsException thrown =
                Assert.Throws<HostNeverPredictsException>(
                    () => bootstrap.RegisterSessionSystem(new PlantedPredictionPath()),
                    "registering an IOwnerPredictionPath into the SHIPPING " +
                    "Server-authority composition must fail by name — this is the " +
                    "miscomposition C-B1 requires the guard to detect, not a negative " +
                    "asserted against a tree that has no prediction path in it");

            Assert.That(thrown.Message, Does.Contain("host-never-predicts"));
            Assert.That(thrown.Message,
                Does.Contain(OwnerPredictionPathGuard.ContractAnchor));
            Assert.That(thrown.Message, Does.Contain(typeof(PlantedPredictionPath).FullName));

            // Refused, not half-registered: the pipeline is exactly as it was.
            Assert.That(bootstrap.Host.SystemCount, Is.EqualTo(systemsBefore),
                "a refused registration must leave the pipeline untouched");
            Assert.That(bootstrap.RegisteredPredictionPathCount, Is.Zero);

            // And the guard is not a blanket refusal of late registration: a system
            // WITHOUT the marker is not this guard's business. Without this half, a
            // RegisterSessionSystem that threw unconditionally would pass everything
            // above.
            //
            // It is asserted as "no HostNeverPredictsException" rather than "no
            // exception", and that is measured rather than tidied: by the time this
            // fixture runs, the shipping session has ticked and SimPipeline is SEALED
            // (SimulationPipeline.cs:45), so a late registration of ANY system is
            // refused with "The tick pipeline is sealed." That refusal is legitimate and
            // is not §C11's. The load-bearing fact is WHICH refusal comes first: the
            // guard runs before the pipeline is consulted, so a prediction path is
            // refused by NAME even on a sealed pipeline, and a plain system never
            // reaches §C11 at all.
            HostNeverPredictsException plainRefusal = null;
            try
            {
                bootstrap.RegisterSessionSystem(new PlainSystem());
            }
            catch (HostNeverPredictsException predicted)
            {
                plainRefusal = predicted;
            }
            catch (System.InvalidOperationException)
            {
                // Sealed pipeline — a different, legitimate refusal.
            }

            Assert.That(plainRefusal, Is.Null,
                "the §C11 guard must refuse prediction paths and nothing else; a guard " +
                "that refused every late registration would satisfy every assertion " +
                "above while proving nothing");
            Assert.That(bootstrap.RegisteredPredictionPathCount, Is.Zero);

            yield return null;
        }

        // ------------------------------------------------------------------ G4

        [UnityTest]
        public IEnumerator AHostProcessCarriesNoEnabledPredictionPath()
        {
            SimulationHostBootstrap bootstrap = InstallOrReuse();

            // Let the composition run real ticks and let avatar adoption
            // (AdoptOfflineAvatars / RegisterAvatar) do whatever it does, then look.
            yield return null;
            yield return null;
            Assert.That(bootstrap.Host.CurrentTick.Value, Is.GreaterThan(0UL),
                "the session must have actually ticked, or 'no prediction path ticked' " +
                "is a statement about a session that never ran");

            Assert.That(bootstrap.RegisteredPredictionPathCount, Is.Zero,
                "an authoritative process must not tick a prediction path");

            var offenders = new System.Collections.Generic.List<string>();
            foreach (MonoBehaviour behaviour in
                     Object.FindObjectsByType<MonoBehaviour>(
                         FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (behaviour == null) continue;
                if (!(behaviour is IOwnerPredictionPath)) continue;
                offenders.Add(behaviour.GetType().FullName + " on " + behaviour.name +
                              " (enabled=" + behaviour.enabled + ")");
            }

            Assert.That(
                offenders,
                Is.Empty,
                "no avatar in an authoritative process may carry a prediction-path " +
                "behaviour — §C11: a host has authority, so it must not also predict. " +
                "Found:\n  " + string.Join("\n  ", offenders.ToArray()));

            yield return null;
        }
    }
}
