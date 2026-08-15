using System.Collections;
using System.IO;
using NUnit.Framework;
using Tarsiege.Networking;
using Tarsiege.SimulationUnity;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Tarsiege.Tests
{
    /// <summary>
    /// The vertical slice's spine, end to end in play mode: boot menu → PLAY →
    /// match auto-start → death → respawn → return to the front end → PLAY again
    /// starting a fresh raid. This is the loop a demo player actually lives in, and
    /// the regression net over the loop-closure work. Bots are removed for
    /// determinism; settings and profile are isolated through the store override
    /// hooks so the test never touches a real profile.
    /// </summary>
    public class DemoLoopTests
    {
        string _tmp;

        [SetUp]
        public void SetUp()
        {
            _tmp = Path.Combine(Path.GetTempPath(),
                "tarsiege-demo-loop-" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tmp);
            SettingsStore.OverridePath = Path.Combine(_tmp, "settings.json");
            ProfileStore.OverridePath = Path.Combine(_tmp, "profile.json");
            SettingsStore.ResetCache();
            ProfileStore.ResetCache();
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            // PlayMode tests share one play session and this test leaves the sandbox
            // scene loaded. Anything with a bound GroundProbe MUST NOT survive into
            // the simulation fixtures that run later — they demand unbound probes and
            // rebinding throws by design.
            var avatars = new System.Collections.Generic.List<PlayerAvatar>(
                RegistryOf<PlayerAvatar>.Items);
            foreach (var avatar in avatars)
                if (avatar != null) Object.DestroyImmediate(avatar.gameObject);
            if (OfflineBotDirector.Instance != null)
                Object.DestroyImmediate(OfflineBotDirector.Instance.gameObject);

            // Since manifest closure step 3 the sandbox scene IS a bound simulation
            // session, and the process permits exactly one serial host. A fixture that
            // loads the shipping scene therefore owns tearing it down; leaving it up
            // made PhaseC1 and six other fixtures fail for something this test did.
            // (Inlined rather than shared: this suite deliberately has no test helper
            // library, and one is not being invented here.)
            SandboxSimulationSessionInstaller.Teardown();
            if (SimulationHostBootstrap.Instance != null)
                Object.DestroyImmediate(SimulationHostBootstrap.Instance.gameObject);

            Scene sandbox = SceneManager.GetSceneByName("TarsiegeSandbox");
            if (sandbox.IsValid() && sandbox.isLoaded)
            {
                SceneManager.SetActiveScene(
                    SceneManager.CreateScene("DemoLoopTeardown" + Time.frameCount));
                yield return SceneManager.UnloadSceneAsync(sandbox);
            }
            yield return null;
            GameBootstrap.HoldForMenu = false;

            Assert.That(SimulationHost.IsBoundInProcess, Is.False,
                "this fixture left a serial SimulationHost bound in the process");
            Assert.That(SimulationHostBootstrap.Instance, Is.Null,
                "this fixture left a live SimulationHostBootstrap behind");
            Assert.That(SandboxSimulationSessionInstaller.Bootstrap, Is.Null,
                "this fixture left the installer's static host handle set");

            SettingsStore.OverridePath = null;
            ProfileStore.OverridePath = null;
            SettingsStore.ResetCache();
            ProfileStore.ResetCache();
            try { Directory.Delete(_tmp, true); } catch { /* best effort */ }
        }

        [UnityTest]
        public IEnumerator MenuPlayDeathRespawnReturnReplay()
        {
            // MenuScreen intentionally does not hold batch-mode processes at its menu. A
            // fresh-process CLI test run is batch mode, while an MCP/in-editor run is not,
            // so relying on the runtime default makes this fixture test two different boot
            // paths. Load synchronously so the fixture can set the gate before Start and
            // open the menu after Awake but before GameBootstrap's first Update.
            GameBootstrap.HoldForMenu = true;
            SceneManager.LoadScene("TarsiegeSandbox", LoadSceneMode.Single);
            yield return null;

            // Scene activation happens at the frame boundary above. A CLI batch runner has
            // already exercised the runtime's deliberate auto-play path, so normalize back to
            // the front end this fixture owns before asserting its loop.
            GameBootstrap sceneBootstrap = Object.FindAnyObjectByType<GameBootstrap>();
            if (sceneBootstrap != null) sceneBootstrap.enabled = false;
            PlayerAvatar batchAvatar = LocalPlayerContext.Avatar;
            (sceneBootstrap?.SpawnHandler as RespawnManager)?.DespawnLocalAvatar();
            if (batchAvatar != null) Object.DestroyImmediate(batchAvatar.gameObject);
            MatchDirector.Instance?.AbandonMatch();
            Object.FindAnyObjectByType<MenuScreen>()?.Open();
            yield return null;   // let Awakes and the boot gate settle

            // Determinism: this test exercises the loop, not the opposition. The
            // director stays alive (it also provides world-query binding services);
            // zero populations just keep the field empty.
            if (OfflineBotDirector.Instance != null)
            {
                OfflineBotDirector.Instance.alphaBots = 0;
                OfflineBotDirector.Instance.betaBots = 0;
            }

            var menu = MenuScreen.Instance;
            Assert.That(menu, Is.Not.Null, "MenuScreen must exist in the forged scene.");
            Assert.That(menu.IsOpen, Is.True, "Boot must hold for the menu.");
            Assert.That(LocalPlayerContext.Avatar, Is.Null,
                "No avatar may exist while the menu holds the boot gate.");

            menu.StartPlay();
            yield return null;
            var firstLife = LocalPlayerContext.Avatar;
            Assert.That(firstLife, Is.Not.Null, "PLAY must spawn the local avatar.");

            var menuDocument = menu.GetComponent<UnityEngine.UIElements.UIDocument>();
            Assert.That(menuDocument, Is.Not.Null);
            Assert.That(menuDocument.rootVisualElement.childCount, Is.Zero,
                "PLAY must remove the live menu visual tree, not only release its state bit.");

            float t = 0f;
            while ((MatchDirector.Instance == null ||
                    MatchDirector.Instance.Core == null ||
                    MatchDirector.Instance.Core.State != MatchState.Active) && t < 5f)
            {
                t += Time.deltaTime;
                yield return null;
            }
            Assert.That(MatchDirector.Instance.Core.State,
                Is.EqualTo(MatchState.Active), "The raid must auto-start on spawn.");

            // Death beat: lethal self-damage → the scene death cam takes the view →
            // RespawnManager brings a fresh life back.
            firstLife.health.ApplyDamage(new DamageInfo
            {
                amount = 99999f,
                type = DamageType.Explosive,
                hitPoint = firstLife.transform.position,
                selfInflicted = true,
            });
            yield return null;
            // The corpse persists for the death beat (context clears at cleanup);
            // what must be true immediately is that the scene death camera exists.
            Assert.That(Object.FindAnyObjectByType<DeathCamController>(), Is.Not.Null,
                "The forged scene must carry the death camera.");

            t = 0f;
            while ((LocalPlayerContext.Avatar == null ||
                    ReferenceEquals(LocalPlayerContext.Avatar, firstLife)) && t < 8f)
            {
                t += Time.deltaTime;
                yield return null;
            }
            var secondLife = LocalPlayerContext.Avatar;
            Assert.That(secondLife, Is.Not.Null, "Death must be followed by a respawn.");
            Assert.That(secondLife, Is.Not.SameAs(firstLife));

            // Close the loop: back to the front end, then straight into a new raid.
            MatchDirector.Instance.AbandonMatch();
            (GameBootstrap.Instance.SpawnHandler as RespawnManager)?.DespawnLocalAvatar();
            MenuScreen.Instance.Open();
            yield return null;
            Assert.That(LocalPlayerContext.Avatar, Is.Null,
                "MAIN MENU must release the avatar.");
            Assert.That(MenuScreen.Instance.IsOpen, Is.True);

            MenuScreen.Instance.StartPlay();
            t = 0f;
            while (LocalPlayerContext.Avatar == null && t < 5f)
            {
                t += Time.deltaTime;
                yield return null;
            }
            Assert.That(LocalPlayerContext.Avatar, Is.Not.Null,
                "PLAY from a reopened menu must respawn (BeginPlay latched long ago).");

            t = 0f;
            while (MatchDirector.Instance.Core.State != MatchState.Active && t < 10f)
            {
                t += Time.deltaTime;
                yield return null;
            }
            Assert.That(MatchDirector.Instance.Core.State, Is.EqualTo(MatchState.Active),
                "Replay must start a fresh raid.");
            Assert.That(MatchDirector.Instance.Core.Elapsed, Is.LessThan(5f),
                "The fresh raid must begin from a reset clock.");

            // OnDisable is the other lifecycle edge that used to clear only the state bit
            // and leave the UIDocument's live tree covering the running world.
            menu.Open();
            yield return null;
            Assert.That(menuDocument.rootVisualElement.childCount, Is.GreaterThan(0));
            menu.enabled = false;
            yield return null;
            Assert.That(menu.IsOpen, Is.False);
            Assert.That(menuDocument.rootVisualElement.childCount, Is.Zero,
                "Disabling MenuScreen must remove every visual from its owned UIDocument.");
            menu.enabled = true;
        }
    }
}
