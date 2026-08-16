using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using Tarsiege.Networking;
using Tarsiege.Simulation;
using Unity.Netcode;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Tarsiege.Tests.Networking
{
    /// <summary>
    /// Launch track — THE REMOTE EXPLOSION. Every projectile, mine, satchel and turret
    /// shell in this repo spawns its impact FX inline inside
    /// <c>Projectile.Detonate</c>/<c>DetonateBound</c>, which runs on the peer that owns
    /// the authoritative tick. A listen host is also a renderer, so host-mode play looked
    /// correct; a DEDICATED server renders nothing, so in a real match the blast landed
    /// where no one could see it. <see cref="ReplicatedImpactCue"/> is the remote half.
    ///
    /// <para>Two claims are worth testing and they pull in opposite directions:</para>
    /// <list type="number">
    /// <item><description><b>It must draw</b> when the server ends a projectile that this
    /// peer was watching — otherwise the whole piece is decorative.</description></item>
    /// <item><description><b>It must NOT draw</b> when a despawn is a teardown. NGO
    /// despawns every spawned object on shutdown, on a dropped connection, on application
    /// quit and on a scene unload — hundreds in one frame. An explosion volley on
    /// disconnect is worse than the bug being fixed, so the refusal is tested at the same
    /// resolution as the cue.</description></item>
    /// </list>
    ///
    /// <para>The third group is the COST claim: zero protocol bytes. That is not a comment
    /// here, it is asserted — no NetworkVariable, no RPC, and no change to the D-9
    /// canonical digest, which is what would otherwise force a content-approval
    /// re-blessing for a cosmetic explosion.</para>
    ///
    /// <para><b>The prefab assertions are red until the forge runs.</b> They read forge
    /// output on disk, so after any change here the sequence is ForgePrefabs →
    /// <c>Tarsiege/Build/Forge Network Prefab Content</c> → tests, exactly as
    /// <c>L2ProjectileNetworkIdentityTests</c> documents for the identity half.</para>
    /// </summary>
    [TestFixture]
    public sealed class L3RemoteImpactCueTests
    {
        const string ProjectileDir = "Assets/Resources/Prefabs/Projectiles";
        const string LedgerPath = "Tools/boundary/a2/network-prefabs.tsv";

        readonly List<Object> _created = new List<Object>();

        [SetUp]
        public void SetUp() => ReplicatedImpactCue.ResetCounters();

        [TearDown]
        public void TearDown()
        {
            for (int i = _created.Count - 1; i >= 0; i--)
                if (_created[i] != null) Object.DestroyImmediate(_created[i]);
            _created.Clear();
            ReplicatedImpactCue.ResetCounters();
        }

        // ------------------------------------------------------------ the decision

        /// <summary>
        /// The one shape that draws: this peer watched the projectile spawn, the session
        /// is live and settled, the scene is loaded, this peer is NOT the one that
        /// detonated it, and the prefab authored an effect. Every other input combination
        /// below is a refusal, so this is the sole positive.
        /// </summary>
        [Test]
        public void ARemoteDetonationInALiveSessionDraws()
        {
            Assert.That(
                ReplicatedImpactCue.Evaluate(
                    sawNetworkSpawn: true, sessionLive: true, sessionShuttingDown: false,
                    sceneLoaded: true, isServer: false, hasAuthoredEffect: true),
                Is.EqualTo(ImpactCueRefusal.None));
        }

        /// <summary>
        /// The teardown shapes, one per way a session can end. These are the cases that
        /// make the difference between a fix and a griefing tool, so each is named rather
        /// than folded into one "not live" boolean:
        ///
        /// <list type="bullet">
        /// <item><description><c>ShutdownInProgress</c> — NGO sets it before its teardown
        /// despawn sweep and clears it only after, and <c>OnApplicationQuit</c> sets it by
        /// hand, so it covers Shutdown(), a dropped connection, quit and play-mode
        /// exit.</description></item>
        /// <item><description>Manager gone or not listening — the same end state reached
        /// from the far side.</description></item>
        /// <item><description>Scene unloading — the ONE teardown the shutdown flag misses.
        /// A scene unload destroys the instance and reaches OnNetworkDespawn through
        /// <c>NetworkObject.OnDestroy</c> while the manager is still listening and
        /// ShutdownInProgress is false.</description></item>
        /// </list>
        /// </summary>
        [Test]
        public void EveryTeardownShapeRefuses()
        {
            Assert.That(
                ReplicatedImpactCue.Evaluate(true, true, true, true, false, true),
                Is.EqualTo(ImpactCueRefusal.SessionEnding), "shutdown in progress");
            Assert.That(
                ReplicatedImpactCue.Evaluate(true, false, false, true, false, true),
                Is.EqualTo(ImpactCueRefusal.SessionEnding), "manager gone or stopped");
            Assert.That(
                ReplicatedImpactCue.Evaluate(true, true, false, false, false, true),
                Is.EqualTo(ImpactCueRefusal.SceneUnloading), "scene unloading");
        }

        /// <summary>
        /// A teardown outranks the role check. A shutting-down SERVER reports the
        /// teardown, not <see cref="ImpactCueRefusal.LocalAuthority"/>, because
        /// <see cref="ReplicatedImpactCue.TeardownRefusalCount"/> is the number that has
        /// to mean the same thing on every peer — "how many explosions did we suppress on
        /// the way out" is useless if a host counts them under a different name.
        /// </summary>
        [Test]
        public void TeardownOutranksTheAuthorityRefusal()
        {
            Assert.That(
                ReplicatedImpactCue.Evaluate(true, true, true, true, true, true),
                Is.EqualTo(ImpactCueRefusal.SessionEnding));
            Assert.That(
                ReplicatedImpactCue.Evaluate(true, true, false, false, true, true),
                Is.EqualTo(ImpactCueRefusal.SceneUnloading));
        }

        /// <summary>
        /// The detonating peer stands down: it already ran <c>SpawnImpactCue</c> inline. A
        /// listen host would otherwise draw two explosions on top of each other, and a
        /// dedicated server would load FX prefabs it never renders.
        /// </summary>
        [Test]
        public void TheDetonatingPeerDoesNotDrawASecondExplosion()
        {
            Assert.That(
                ReplicatedImpactCue.Evaluate(true, true, false, true, true, true),
                Is.EqualTo(ImpactCueRefusal.LocalAuthority));
        }

        [Test]
        public void ADespawnWithNoSpawnOnThisPeerDrawsNothing()
        {
            Assert.That(
                ReplicatedImpactCue.Evaluate(false, true, false, true, false, true),
                Is.EqualTo(ImpactCueRefusal.NeverSpawned));
        }

        [Test]
        public void AProjectileWithNoAuthoredEffectDegradesRatherThanSpawningNull()
        {
            Assert.That(
                ReplicatedImpactCue.Evaluate(true, true, false, true, false, false),
                Is.EqualTo(ImpactCueRefusal.NoAuthoredEffect));
        }

        // ------------------------------------------------------------- the counters

        /// <summary>
        /// THE VOLLEY, as a number. A disconnect despawns everything the client had
        /// spawned; this drives the shutdown shape through the same latch the component
        /// uses and asserts that a full map's worth of live projectiles produces exactly
        /// zero explosions — and that the suppression is counted rather than silent, so
        /// "the fix is holding" is measurable instead of assumed.
        /// </summary>
        [Test]
        public void AShutdownVolleyDrawsNothingAndIsCounted()
        {
            const int LiveProjectiles = 200;
            for (int i = 0; i < LiveProjectiles; i++)
            {
                ImpactCueRefusal refusal = ReplicatedImpactCue.Evaluate(
                    sawNetworkSpawn: true, sessionLive: true, sessionShuttingDown: true,
                    sceneLoaded: true, isServer: false, hasAuthoredEffect: true);
                Assert.That(ReplicatedImpactCue.Accept(refusal), Is.False);
            }

            Assert.That(ReplicatedImpactCue.PlayedCount, Is.EqualTo(0));
            Assert.That(ReplicatedImpactCue.RefusedCount, Is.EqualTo(LiveProjectiles));
            Assert.That(
                ReplicatedImpactCue.TeardownRefusalCount, Is.EqualTo(LiveProjectiles));
            Assert.That(
                ReplicatedImpactCue.LastRefusal,
                Is.EqualTo(ImpactCueRefusal.SessionEnding));
        }

        /// <summary>
        /// The non-teardown refusals are counted separately. A dedicated server refusing
        /// every despawn as <see cref="ImpactCueRefusal.LocalAuthority"/> must not inflate
        /// the teardown number, or the volley metric reads as permanently broken.
        /// </summary>
        [Test]
        public void AuthorityRefusalsDoNotInflateTheTeardownCounter()
        {
            for (int i = 0; i < 5; i++)
                ReplicatedImpactCue.Accept(ImpactCueRefusal.LocalAuthority);
            ReplicatedImpactCue.Accept(ImpactCueRefusal.None);

            Assert.That(ReplicatedImpactCue.PlayedCount, Is.EqualTo(1));
            Assert.That(ReplicatedImpactCue.RefusedCount, Is.EqualTo(5));
            Assert.That(ReplicatedImpactCue.TeardownRefusalCount, Is.EqualTo(0));
        }

        // --------------------------------------------------------------- the cost

        /// <summary>
        /// ZERO PROTOCOL BYTES, asserted rather than claimed. The whole reason this cue
        /// rides the despawn NGO already sends is that v12 is frozen: a NetworkVariable
        /// would cost an initial sync per projectile and an RPC would cost a message, and
        /// either would be a protocol change requiring a version bump and blessed goldens.
        /// Reflection is the only way to keep that promise honest as the class changes.
        /// </summary>
        [Test]
        public void TheCueDeclaresNoNetworkVariableAndNoRpc()
        {
            Type type = typeof(ReplicatedImpactCue);

            FieldInfo[] fields = type.GetFields(
                BindingFlags.Instance | BindingFlags.Static |
                BindingFlags.Public | BindingFlags.NonPublic |
                BindingFlags.DeclaredOnly);
            foreach (FieldInfo field in fields)
                Assert.That(
                    typeof(NetworkVariableBase).IsAssignableFrom(field.FieldType), Is.False,
                    "NetworkVariable field would put this cue on the wire: " + field.Name);

            MethodInfo[] methods = type.GetMethods(
                BindingFlags.Instance | BindingFlags.Static |
                BindingFlags.Public | BindingFlags.NonPublic |
                BindingFlags.DeclaredOnly);
            foreach (MethodInfo method in methods)
            {
                object[] attributes = method.GetCustomAttributes(true);
                foreach (object attribute in attributes)
                {
                    string name = attribute.GetType().Name;
                    Assert.That(
                        name.EndsWith("RpcAttribute", StringComparison.Ordinal), Is.False,
                        "RPC would put this cue on the wire: " + method.Name);
                }
            }
        }

        /// <summary>
        /// The cue is PRESENTATION to the canonicalizer, not composition-only like
        /// NetworkTransform, so adding it to a registered network prefab leaves the D-9
        /// canonical digest exactly where it was. That is the difference between a
        /// cosmetic explosion and a content-approval re-blessing across every built
        /// client — and the property is easy to break by tagging a field
        /// <c>SimFieldClass.SimConfig</c>, which would pull the whole component into the
        /// hash through <c>HasSimConfigField</c> regardless of the presentation listing.
        /// </summary>
        [Test]
        public void AddingTheCueDoesNotMoveTheCanonicalDigest()
        {
            GameObject root = NewGameObject("projectile");
            root.AddComponent<Health>();
            ContentHash256 baseline = Digest(root);

            root.AddComponent<ReplicatedImpactCue>();

            Assert.That(Digest(root), Is.EqualTo(baseline));
        }

        /// <summary>
        /// And it is CLASSIFIED, which is the other half: an unclassified component on a
        /// registered network prefab fails the content forge closed by design, so a cue
        /// that had never been listed would take ForgeNetworkPrefabContent down rather
        /// than quietly shipping.
        /// </summary>
        [Test]
        public void TheCueIsClassifiedSoTheContentForgeAcceptsIt()
        {
            GameObject root = NewGameObject("projectile");
            root.AddComponent<ReplicatedImpactCue>();

            Assert.DoesNotThrow(() => NetworkPrefabCanonicalizer.ValidateCoverage(root));
        }

        /// <summary>
        /// THE SERVER-BUILD TRAP, pinned. The obvious way to write a presentation
        /// component in this repo is to put it in <c>Tarsiege.Presentation</c> or
        /// <c>Tarsiege.Presentation.Networking</c> — both of which carry
        /// <c>"defineConstraints": ["!UNITY_SERVER"]</c> and therefore do not exist in a
        /// dedicated server build. A NetworkBehaviour stripped that way leaves a MISSING
        /// SCRIPT on a prefab the server spawns, which is an editor warning and a player
        /// fatal. This asserts the assembly that actually contains the type compiles for
        /// the server, so a future file move that "tidies" it into the presentation
        /// assembly fails here instead of in a Linux server log.
        /// </summary>
        [Test]
        public void TheCueLivesInAnAssemblyServerBuildsCompile()
        {
            string assemblyName = typeof(ReplicatedImpactCue).Assembly.GetName().Name;
            string asmdefPath =
                CompilationPipeline.GetAssemblyDefinitionFilePathFromAssemblyName(
                    assemblyName);

            Assert.That(asmdefPath, Is.Not.Null.And.Not.Empty,
                "no asmdef found for " + assemblyName);
            string json = File.ReadAllText(asmdefPath);
            Assert.That(json, Does.Not.Contain("UNITY_SERVER"),
                asmdefPath + " is stripped from server builds; a NetworkBehaviour there " +
                "becomes a missing script on a server-spawned prefab.");
        }

        // ------------------------------------------------------------ forge output

        /// <summary>
        /// The forge wiring, both directions. <c>PrefabForge.SaveProjectile</c> adds the
        /// cue inside the SAME ledger-gated branch that adds the NetworkObject and the
        /// NetworkTransform, so the component follows the §C11 ledger and nothing else:
        /// a projectile becomes multiplayer-visible — flight AND explosion — by gaining a
        /// row, with no forge edit.
        ///
        /// <para>The negative direction is the one that catches a mistake: an unledgered
        /// projectile never despawns over the network, so a cue there would be dead
        /// weight AND a NetworkBehaviour on a prefab with no NetworkObject, which NGO
        /// complains about at runtime.</para>
        /// </summary>
        [Test]
        public void EveryLedgeredProjectileCarriesTheCueAndNoUnledgeredOneDoes()
        {
            HashSet<string> ledgered = LedgeredProjectilePaths();
            Assert.That(ledgered.Count, Is.GreaterThan(0),
                "no projectile rows in " + LedgerPath + "; the ledger parse is wrong");

            string[] guids = AssetDatabase.FindAssets("t:Prefab", new[] { ProjectileDir });
            Assert.That(guids.Length, Is.GreaterThan(0), "no projectile prefabs found");

            int withCue = 0;
            foreach (string guid in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (prefab == null) continue;

                bool hasCue = prefab.GetComponent<ReplicatedImpactCue>() != null;
                bool declared = ledgered.Contains(path);

                Assert.That(hasCue, Is.EqualTo(declared),
                    declared
                        ? path + " has a §C11 row but no ReplicatedImpactCue — re-run " +
                          "ForgePrefabs; its explosion is invisible to every client."
                        : path + " carries a ReplicatedImpactCue with no §C11 row; it " +
                          "never despawns over the network, so the component is dead " +
                          "weight on a prefab with no NetworkObject.");
                if (hasCue) withCue++;
            }

            Assert.That(withCue, Is.EqualTo(ledgered.Count),
                "a ledgered projectile prefab is missing from " + ProjectileDir);
        }

        /// <summary>
        /// The cue reads the projectile's OWN authored effect, which is the reason it
        /// needs no new content and no new data: a disc reads as a disc blast and a bomb
        /// as a bomb blast. A ledgered projectile whose <c>explosionFxName</c> were blank
        /// would degrade to <see cref="ImpactCueRefusal.NoAuthoredEffect"/> and silently
        /// draw nothing, which is the failure this catches at forge time instead.
        /// </summary>
        [Test]
        public void EveryLedgeredProjectileAuthorsAnExplosionEffect()
        {
            foreach (string path in LedgeredProjectilePaths())
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                Assert.That(prefab, Is.Not.Null, path);

                var projectile = prefab.GetComponent<Projectile>();
                var missile = prefab.GetComponent<HomingMissile>();
                string fx = projectile != null
                    ? projectile.explosionFxName
                    : missile != null ? missile.explosionFxName : null;

                Assert.That(fx, Is.Not.Null.And.Not.Empty,
                    path + " authors no explosionFxName, so its remote cue draws nothing");
                Assert.That(
                    Resources.Load<GameObject>(TarsiegePaths.FxPrefabDir + fx),
                    Is.Not.Null,
                    path + " names FX prefab '" + fx + "' which does not exist");
            }
        }

        // ----------------------------------------------------------------- helpers

        /// <summary>
        /// Reads the §C11 ledger directly rather than a name list in code, for the same
        /// reason <c>NetworkIdentityForge</c> does: the ledger is the authority for which
        /// prefabs are network relevant, so a row added tomorrow tightens this test
        /// without touching it.
        /// </summary>
        static HashSet<string> LedgeredProjectilePaths()
        {
            var paths = new HashSet<string>(StringComparer.Ordinal);
            string full = Path.Combine(
                Path.GetDirectoryName(Application.dataPath) ?? ".", LedgerPath);
            if (!File.Exists(full)) return paths;

            foreach (string line in File.ReadAllLines(full))
            {
                if (line.Length == 0 || line[0] == '#') continue;
                string[] cells = line.Split('\t');
                if (cells.Length < 2) continue;
                string path = cells[0].Trim();
                if (path.StartsWith(ProjectileDir + "/", StringComparison.Ordinal))
                    paths.Add(path);
            }
            return paths;
        }

        GameObject NewGameObject(string name)
        {
            var go = new GameObject(name);
            _created.Add(go);
            return go;
        }

        static ContentHash256 Digest(GameObject root)
        {
            return NetworkPrefabCanonicalizer.ComputeDigest(
                root,
                asset => 1U,
                material => material == null
                    ? null : "0123456789abcdef0123456789abcdef");
        }
    }
}
