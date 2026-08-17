using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Tarsiege.Simulation;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Tarsiege.Tests.Simulation
{
    /// <summary>
    /// THE DAMAGE INGRESS — the ceiling on every server-authority claim this project makes.
    ///
    /// <para><b>What the wave-1 breadth report found.</b> Five sites call
    /// <c>Health.ApplyDamage</c> — <c>Projectile</c>, <c>Explosion</c>,
    /// <c>HitscanWeaponDef</c>, <c>HomingMissile</c>, <c>DeployableMine</c> — and not one of
    /// them asked whether this peer may decide that someone was hit. The whole of
    /// "server-authoritative damage" rested on the assumption that every caller is reached
    /// only from a server-stepped path. That is an argument about today's call graph, not a
    /// property of the code: the report's phrase was that the egress is <i>"a channel, not a
    /// gate"</i>. This fixture is the gate, and the inventory that keeps it one.</para>
    ///
    /// <para><b>Where the gate is, and why it is not at the five callers.</b> It is inside
    /// <c>Health.ApplyDamage</c>. Each of those five deals IMPULSE beside the damage, on a
    /// path that never passes through <c>ApplyDamage</c> (<c>IImpulseReceiver</c> and
    /// <c>Rigidbody.AddForce</c>). A gate at the call sites would have taken the shove with
    /// the hit, and the shove is the game: a client that stopped feeling its own disc jump
    /// until the server's correction landed is an input-latency regression, which the
    /// contract calls a design regression rather than a fix. Gating the health arithmetic in
    /// the one place all five converge leaves every impulse exactly where it was.</para>
    ///
    /// <para><b>Fail-open unbound, Server-only bound.</b> Offline, the listen host and the
    /// dedicated server all compose as <c>SimulationAuthority.Server</c>, so the only peer
    /// this stops is a client. Every EditMode fixture, the offline sandbox, the bot soak and
    /// the gun-feel harness have no bound session at all and are untouched — which the first
    /// test below asserts rather than assumes.</para>
    ///
    /// <para><b>Zero new authority literals.</b> The gate reuses
    /// <c>TurretBrain.IsFiringAuthority</c>, the predicate turrets, mines and inventory
    /// stations already fire through, so the §C11 inventory in
    /// <c>D3bHostNeverPredictsTests</c> does not move. This fixture writes
    /// <c>SimulationAuthority</c> values freely because that inventory scans
    /// <c>Assets/Scripts</c> only.</para>
    /// </summary>
    [TestFixture]
    public sealed class DamageIngressAuthorityTests
    {
        readonly List<GameObject> _cleanup = new List<GameObject>();
        readonly List<Component> _enabled = new List<Component>();

        [SetUp]
        public void SetUp()
        {
            // No EditMode fixture may inherit a session from a neighbour: a leaked
            // bootstrap would make every assertion below measure someone else's
            // composition, and SimulationHostBootstrap.Awake throws outright on a second
            // instance.
            ClearHostInstance();
            Assert.That(SimulationHostBootstrap.Instance, Is.Null);
        }

        [TearDown]
        public void TearDown()
        {
            for (int i = _enabled.Count - 1; i >= 0; i--)
                if (_enabled[i] != null) Invoke(_enabled[i], "OnDisable");
            _enabled.Clear();

            // Unbind BEFORE destruction: OnDestroy reaches into the host to reset a
            // pending command queue when it believes a session is live, and this fixture's
            // session is a reflective fiction with no queue behind it.
            SimulationHostBootstrap host = SimulationHostBootstrap.Instance;
            if (host != null) SetPrivate(host, "_sessionBound", false);

            for (int i = _cleanup.Count - 1; i >= 0; i--)
                if (_cleanup[i] != null) Object.DestroyImmediate(_cleanup[i]);
            _cleanup.Clear();
            ClearHostInstance();
        }

        GameObject New(string name)
        {
            var go = new GameObject(name);
            _cleanup.Add(go);
            return go;
        }

        void EnableInEditMode(Component component)
        {
            Invoke(component, "Awake");
            Invoke(component, "OnEnable");
            _enabled.Add(component);
        }

        static void Invoke(Component component, string method)
        {
            MethodInfo info = component.GetType().GetMethod(
                method, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (info != null && info.GetParameters().Length == 0)
                info.Invoke(component, null);
        }

        static void ClearHostInstance()
        {
            FieldInfo field = typeof(SimulationHostBootstrap).GetField(
                "s_Instance", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.That(field, Is.Not.Null,
                "SimulationHostBootstrap.s_Instance is gone or renamed; this fixture can " +
                "no longer isolate itself and would leak a fake session into every test " +
                "that runs after it");
            field.SetValue(null, null);
        }

        static void SetPrivate(object target, string field, object value)
        {
            FieldInfo info = target.GetType().GetField(
                field, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(info, Is.Not.Null,
                target.GetType().Name + "." + field + " is gone or renamed; this fixture " +
                "composed its session through it");
            info.SetValue(target, value);
        }

        /// <summary>
        /// A BOUND SESSION, COMPOSED REFLECTIVELY — and the concession is named rather than
        /// hidden.
        ///
        /// <para>EditMode runs no <c>Awake</c>, and a real bind needs a canonical content
        /// manifest, a collider registry and a lifecycle backend; <c>D3bHostNeverPredicts</c>
        /// says as much and pushes its own bound-composition assertions to PlayMode for
        /// exactly this reason. What THIS fixture needs is far narrower: the two fields the
        /// ingress predicate reads, <c>_sessionBound</c> and <c>_sessionAuthority</c>. So
        /// they are supplied directly, and nothing here claims to have started a session —
        /// it claims that a peer reporting a bound session at a given authority takes the
        /// documented branch.</para>
        /// </summary>
        SimulationHostBootstrap BindFakeSession(SimulationAuthority authority)
        {
            GameObject go = New("IngressHostRig");
            var bootstrap = go.AddComponent<SimulationHostBootstrap>();
            Invoke(bootstrap, "Awake");   // publishes s_Instance and caches the host

            Assert.That(SimulationHostBootstrap.Instance, Is.SameAs(bootstrap),
                "Awake did not publish the singleton; the predicate under test reads it " +
                "statically and would still be answering 'unbound'");

            SetPrivate(bootstrap, "_sessionAuthority", authority);
            SetPrivate(bootstrap, "_sessionBound", true);

            Assert.That(bootstrap.IsSessionBound, Is.True);
            Assert.That(bootstrap.SessionAuthority, Is.EqualTo(authority));
            return bootstrap;
        }

        Health MakeVictim(string name)
        {
            GameObject go = New(name);
            var health = go.AddComponent<Health>();
            health.maxHealth = 100f;
            health.destroyOnDeath = false;   // Destroy is illegal in EditMode
            health.category = HealthCategory.BaseObject;
            health.team = Team.Alpha;
            EnableInEditMode(health);
            Assert.That(health.Current, Is.EqualTo(100f),
                "Health.Awake did not seed Current — every damage assertion below would " +
                "then be measuring an already-dead object");
            return health;
        }

        // -------------------------------------------------------- fail-open (unbound)

        [Test]
        public void WithNoBoundSessionDamageStillLands()
        {
            // THE NON-VACUITY CLAUSE. If a session leaked in from somewhere, the assertion
            // below would pass or fail for a reason that has nothing to do with the gate.
            Assert.That(SimulationHostBootstrap.Instance, Is.Null);
            Assert.That(TurretBrain.IsFiringAuthority, Is.True,
                "the ingress predicate must fail OPEN with no session. Offline play, the " +
                "bot soak, the gun-feel harness and every EditMode fixture in this " +
                "repository compose no session and must keep dealing damage exactly as " +
                "they always have.");

            Health health = MakeVictim("IngressUnbound");
            health.ApplyDamage(new DamageInfo { amount = 40f, type = DamageType.Kinetic });

            Assert.That(health.Current, Is.EqualTo(80f),
                "BaseObject halves Kinetic, so 40 lands as 20 — asserting the existing " +
                "arithmetic still ran, not merely that something was subtracted");
        }

        // ------------------------------------------------------ fail-closed (a client)

        [Test]
        public void APredictingClientDecidesNoDamageAtAll()
        {
            BindFakeSession(SimulationAuthority.PredictingOwner);
            Assert.That(TurretBrain.IsFiringAuthority, Is.False,
                "a bound client claimed firing authority — the gate below is then open on " +
                "every peer and this fixture proves nothing");

            Health health = MakeVictim("IngressClient");

            int damaged = 0, died = 0, changed = 0;
            health.Damaged += _ => damaged++;
            health.Died += (_, __) => died++;
            health.Changed += (_, __) => changed++;

            health.ApplyDamage(new DamageInfo { amount = 1000f, type = DamageType.Explosive });

            Assert.That(health.Current, Is.EqualTo(100f),
                "a client wrote its own health from a locally-resolved hit. Health is the " +
                "authority's answer, carried in baseline component 3; a peer that computes " +
                "it locally is guessing, and the guess wins until the next delta.");
            Assert.That(health.IsDead, Is.False,
                "a client latched a DEATH. The latch keys committed events and the kill " +
                "feed, and a death invented on one peer is a kill nobody else agrees " +
                "happened.");
            Assert.That(damaged, Is.Zero, "no local damage notification may be raised");
            Assert.That(died, Is.Zero, "seven subscribers act on Died; none may be told");
            Assert.That(changed, Is.Zero, "the HUD must not be told a number nobody sent");
        }

        [Test]
        public void AnObserverDecidesNoDamageEither()
        {
            // Observer is a spectating peer. PooledEntityLifecycleBackend.IsAuthorized
            // refuses it outright for the same reason: an observer creates nothing and
            // decides nothing.
            BindFakeSession(SimulationAuthority.Observer);
            Health health = MakeVictim("IngressObserver");

            health.ApplyDamage(new DamageInfo { amount = 1000f });

            Assert.That(health.Current, Is.EqualTo(100f));
            Assert.That(health.IsDead, Is.False);
        }

        // ------------------------------------------------------------ the server still acts

        [Test]
        public void ABoundServerStillResolvesDamageAndDeath()
        {
            // The negative control, and the reason it is not optional: a gate that refused
            // EVERY bound peer would pass both tests above and silently make the dedicated
            // server invulnerable — a change nobody could distinguish from "damage works"
            // in a listen-host playtest, which is exactly the evidence class the contract
            // says is never evidence for an authority claim.
            BindFakeSession(SimulationAuthority.Server);
            Assert.That(TurretBrain.IsFiringAuthority, Is.True);

            Health health = MakeVictim("IngressServer");
            int died = 0;
            health.Died += (_, __) => died++;

            health.ApplyDamage(new DamageInfo { amount = 30f, type = DamageType.Kinetic });
            Assert.That(health.Current, Is.EqualTo(85f),
                "BaseObject halves Kinetic — 30 becomes 15 — so this is asserting the " +
                "existing arithmetic ran, not merely that something was subtracted");

            health.ApplyDamage(new DamageInfo { amount = 1000f, type = DamageType.Explosive });
            Assert.That(health.IsAlive, Is.False);
            Assert.That(died, Is.EqualTo(1));
        }

        [Test]
        public void TheGateReleasesWhenTheSessionEnds()
        {
            SimulationHostBootstrap bootstrap = BindFakeSession(SimulationAuthority.Observer);
            Health health = MakeVictim("IngressHandoff");

            health.ApplyDamage(new DamageInfo { amount = 50f });
            Assert.That(health.Current, Is.EqualTo(100f));

            // A scene outlives its serial session (role transitions, reconnect and the
            // repeated-session tests all do this). The composition that follows must not
            // inherit a closed gate.
            SetPrivate(bootstrap, "_sessionBound", false);

            health.ApplyDamage(new DamageInfo { amount = 50f });
            Assert.That(health.Current, Is.EqualTo(75f),
                "damage stayed gated after the session ended — BaseObject halves the " +
                "default Kinetic type, so 50 lands as 25");
        }

        // ------------------------------------------------- the inventory that keeps it a gate

        /// <summary>
        /// EVERY FILE IN SHIPPING CODE THAT NAMES <c>ApplyDamage</c>, with counts.
        ///
        /// <para>The gate is worth exactly as much as the guarantee that damage has one
        /// door. This is that guarantee, in the same shape and for the same reason as
        /// <c>D3bHostNeverPredictsTests</c>'s authority-literal table: reflection cannot see
        /// a call site, so the inventory is a source scan and a NEW damage ingress fails
        /// here rather than escaping. Two of the eleven rows are the declarations
        /// (<c>IDamageable.ApplyDamage</c> and <c>Health.ApplyDamage</c>, both in
        /// Health.cs); the other nine are callers, and every one of them now passes through
        /// the gate.</para>
        ///
        /// <para>Update this table in the milestone that adds an ingress, never as a
        /// drive-by, and say in the diff why the new caller is allowed to deal damage.</para>
        /// </summary>
        static readonly string[] ExpectedDamageIngressSites =
        {
            "Assets/Scripts/Runtime/Core/Health.cs|2",
            "Assets/Scripts/Runtime/Movement/PlayerMotor.cs|1",
            "Assets/Scripts/Runtime/Playtest/PlayBridge.cs|1",
            "Assets/Scripts/Runtime/Sandbox/RespawnManager.cs|1",
            "Assets/Scripts/Runtime/Sandbox/WorldBoundsSentinel.cs|1",
            "Assets/Scripts/Runtime/Vehicles/FlyerMotor.cs|1",
            "Assets/Scripts/Runtime/Weapons/DeployableMine.cs|1",
            "Assets/Scripts/Runtime/Weapons/Explosion.cs|1",
            "Assets/Scripts/Runtime/Weapons/HitscanWeaponDef.cs|1",
            "Assets/Scripts/Runtime/Weapons/HomingMissile.cs|1",
            "Assets/Scripts/Runtime/Weapons/Projectile.cs|1"
        };

        [Test]
        public void TheDamageIngressInventoryIsPinned()
        {
            List<string> found = Scan(new Regex(@"ApplyDamage\s*\("));
            Assert.That(found, Is.Not.Empty,
                "the source scan found nothing at all — check the scan root before " +
                "trusting this result, because an empty inventory passes vacuously");
            Assert.That(
                found,
                Is.EqualTo(new List<string>(ExpectedDamageIngressSites)),
                "a damage ingress appeared, moved or vanished. Every caller of " +
                "Health.ApplyDamage inherits the authority gate inside it, so a new one is " +
                "not unsafe — but it IS a new way for this peer to decide someone was hit, " +
                "and that is a §C11 review, not a merge. Found:\n  " +
                string.Join("\n  ", found.ToArray()));
        }

        /// <summary>
        /// THE MOMENTUM PIN — the gate must not migrate to the callers.
        ///
        /// <para>Someone reading "damage must be server-only" will reasonably reach for
        /// <c>if (!TurretBrain.IsFiringAuthority) return;</c> at the top of
        /// <c>Explosion.Apply</c> or <c>Projectile.Detonate</c>. That change passes every
        /// behavioural test above and silently deletes the client's local impulse with it:
        /// no shove from a teammate's blast, and no predicted disc jump. This asserts the
        /// four splash/hit resolvers stay free of the predicate.</para>
        ///
        /// <para><c>DeployableMine</c> is the one weapon file that legitimately carries it,
        /// and for a different job: its PROXIMITY SCAN is gated, so a replicated mine
        /// detonates once on the server instead of once per peer that happened to be
        /// looking. Pinned at exactly one so that adding a second use there is also a
        /// decision.</para>
        /// </summary>
        [Test]
        public void TheAuthorityPredicateStaysOutOfTheImpulsePaths()
        {
            List<string> found = Scan(new Regex(@"IsFiringAuthority"));
            Assert.That(found, Is.Not.Empty, "the scan measured nothing");

            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (string row in found)
            {
                int bar = row.LastIndexOf('|');
                counts[row.Substring(0, bar)] = int.Parse(row.Substring(bar + 1));
            }

            foreach (string resolver in new[]
            {
                "Assets/Scripts/Runtime/Weapons/Projectile.cs",
                "Assets/Scripts/Runtime/Weapons/Explosion.cs",
                "Assets/Scripts/Runtime/Weapons/HitscanWeaponDef.cs",
                "Assets/Scripts/Runtime/Weapons/HomingMissile.cs"
            })
                Assert.That(counts.ContainsKey(resolver), Is.False,
                    resolver + " now gates on the firing authority. Impulse leaves that " +
                    "file OUTSIDE Health.ApplyDamage — through IImpulseReceiver and " +
                    "Rigidbody.AddForce — so an early return here takes the shove with " +
                    "the damage: no blast knockback and no predicted disc jump on any " +
                    "client. The gate belongs in Health.ApplyDamage, where damage is the " +
                    "only thing it can reach.");

            Assert.That(counts.TryGetValue(
                    "Assets/Scripts/Runtime/Weapons/DeployableMine.cs", out int mine), Is.True,
                "DeployableMine lost its proximity-scan gate; a replicated mine would " +
                "detonate once per peer again, each with its own local blast");
            Assert.That(mine, Is.EqualTo(1));

            Assert.That(counts.TryGetValue(
                    "Assets/Scripts/Runtime/Core/Health.cs", out int ingress), Is.True,
                "Health.cs no longer names the ingress predicate at all — the gate is " +
                "gone and every behavioural test above is passing on an unbound fixture");
            Assert.That(ingress, Is.EqualTo(1),
                "one gate, one reference. A second would be a second place the question " +
                "is answered.");
        }

        // ------------------------------------------------------------------ scan helper

        static readonly Regex BlockComment =
            new Regex(@"/\*.*?\*/", RegexOptions.Compiled | RegexOptions.Singleline);

        /// <summary>
        /// Counts matches per shipping source file, comments stripped — the same idiom, and
        /// the same reason, as <c>D3bHostNeverPredictsTests.AuthorityLiteralSites</c>:
        /// a pin that fired on a doc comment mentioning the token would cry wolf, and a gate
        /// that cries wolf gets loosened.
        /// </summary>
        static List<string> Scan(Regex token)
        {
            string scripts = Path.Combine(Application.dataPath, "Scripts");
            Assert.That(Directory.Exists(scripts), Is.True,
                "the shipping-script root moved; the scan would report an empty inventory " +
                "and pass for the wrong reason");

            var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
            foreach (string file in
                     Directory.GetFiles(scripts, "*.cs", SearchOption.AllDirectories))
            {
                int n = token.Matches(StripComments(File.ReadAllText(file))).Count;
                if (n == 0) continue;

                string relative =
                    "Assets/Scripts/" +
                    file.Substring(scripts.Length).TrimStart(Path.DirectorySeparatorChar, '/')
                        .Replace(Path.DirectorySeparatorChar, '/');
                counts[relative] = n;
            }

            var rows = new List<string>();
            foreach (KeyValuePair<string, int> entry in counts)
                rows.Add(entry.Key + "|" + entry.Value);
            return rows;
        }

        static string StripComments(string source)
        {
            string withoutBlocks = BlockComment.Replace(source, string.Empty);
            var kept = new List<string>();
            foreach (string line in withoutBlocks.Split('\n'))
            {
                if (line.TrimStart().StartsWith("//", StringComparison.Ordinal)) continue;
                int slashes = line.IndexOf("//", StringComparison.Ordinal);
                kept.Add(slashes >= 0 ? line.Substring(0, slashes) : line);
            }
            return string.Join("\n", kept.ToArray());
        }
    }
}
