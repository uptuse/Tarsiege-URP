using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using Tarsiege.Simulation;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Tarsiege.Tests.Lifecycle
{
    /// <summary>
    /// Launch track, TRACK 2 BREADTH — the SCENE-AUTHORED half. Its subject is the seven
    /// prefabs under <c>Resources/Prefabs/BaseObjects</c>, which are the exact complement of
    /// <c>L2TurretAndDeployableNetworkIdentityTests</c>'s: a deployable is spawned and
    /// therefore replicated, a base object is loaded from the scene by both peers and
    /// therefore is not.
    ///
    /// <para><b>What this fixture claims, and — just as important — what it does not.</b> It
    /// claims that the generator's power cascade is a real, deterministic chain that a test
    /// can drive end to end, and that the server-side binding which puts base-object damage
    /// on the COMMITTED path is safe to have added: safe because every one of these prefabs
    /// is authored <c>destroyOnDeath=false</c>, so the despawn half of the committed path
    /// declines by policy and never asks the lifecycle backend about an entity it never
    /// spawned.</para>
    ///
    /// <para>It claims NOTHING about a client seeing any of it, because a client does not.
    /// There is no event-send system in the session — the server→client channels are the
    /// baseline/delta snapshot and owner corrections, and neither carries a scene object's
    /// health or power. A generator the server destroyed is still online on every client,
    /// whose force fields therefore stay SOLID. That is a protocol atom (scene-entity state)
    /// and a v14 prerequisite, and writing a test that pretended otherwise would be the
    /// false green this whole fixture family exists to prevent.</para>
    /// </summary>
    [TestFixture]
    public sealed class L2SceneAuthoredBaseObjectBindingTests
    {
        const string BaseObjectDir = "Assets/Resources/Prefabs/BaseObjects/";

        static readonly string[] BaseObjectPrefabs =
        {
            "Generator", "ForceField", "ForceField_Large", "InventoryStation",
            "PulseSensorMast", "VehicleStation", "BaseTurret"
        };

        readonly List<GameObject> _cleanup = new List<GameObject>();

        /// <summary>
        /// <c>PowerNetwork</c> keeps its registrations in a private static dictionary reset
        /// by <c>RuntimeInitializeOnLoadMethod</c> — which never fires in EditMode. So a
        /// generator another fixture forgot to destroy would keep this base powered and turn
        /// the cascade assertions into coin flips. Cleared before AND after, so this fixture
        /// neither inherits residue nor leaves any.
        /// </summary>
        static void ResetPowerNetwork()
        {
            FieldInfo field = typeof(PowerNetwork).GetField(
                "Generators", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.That(field, Is.Not.Null,
                "PowerNetwork.Generators is gone or renamed; this fixture's isolation " +
                "depended on it and would now be silently sharing state with every other " +
                "test that builds a generator");
            (field.GetValue(null) as System.Collections.IDictionary)?.Clear();
        }

        [SetUp]
        public void SetUp() => ResetPowerNetwork();

        [TearDown]
        public void TearDown()
        {
            // Symmetry with EnableInEditMode: OnDisable does not run in EditMode either, so
            // a generator that was hand-enabled has to be hand-disabled or it stays in
            // PowerNetwork and in RegistryOf<Health> after its GameObject is gone.
            for (int i = _enabled.Count - 1; i >= 0; i--)
                if (_enabled[i] != null) Invoke(_enabled[i], "OnDisable");
            _enabled.Clear();

            for (int i = _cleanup.Count - 1; i >= 0; i--)
                if (_cleanup[i] != null) Object.DestroyImmediate(_cleanup[i]);
            _cleanup.Clear();
            ResetPowerNetwork();
        }

        GameObject New(string name)
        {
            var go = new GameObject(name);
            _cleanup.Add(go);
            return go;
        }

        // ------------------------------------------- the EditMode lifecycle seam

        readonly List<Component> _enabled = new List<Component>();

        /// <summary>
        /// <b>EDIT MODE DOES NOT RUN <c>Awake</c> OR <c>OnEnable</c>.</b> Neither
        /// <see cref="Health"/> nor <see cref="Generator"/> is marked
        /// <c>[ExecuteAlways]</c>, so <c>AddComponent</c> in an EditMode fixture produces a
        /// component whose constructor-equivalent never ran: <c>Health.Current</c> is 0
        /// (so <c>IsAlive</c> is false), <c>Generator._health</c> is null (so
        /// <c>Generator.Team</c> answers <c>Neutral</c>), and
        /// <c>PowerNetwork.Register</c> was never called at all. A cascade test built on
        /// that is measuring an empty registry, which is exactly how the first version of
        /// this fixture failed on its own premise.
        ///
        /// <para>So the lifecycle is driven explicitly and in the real order. This is a
        /// FIXTURE concession, not a production claim — the shipping path gets these calls
        /// from Unity — and it is written as one helper so that a reader can see the
        /// concession in one place rather than inferring it from a scatter of manual
        /// <c>SetHealth</c> calls. (The neighbouring <c>MatchWorldResetTests.Make</c>
        /// carries a comment asserting "Awake already ran on AddComponent"; it did not, and
        /// that fixture works only because its own <c>SetHealth</c> call happens to supply
        /// the one thing Awake would have.)</para>
        ///
        /// <para>Both callbacks are idempotent by construction —
        /// <c>RegistryOf&lt;T&gt;.Register</c> and <c>PowerNetwork.Register</c> both guard
        /// with <c>Contains</c> — so this is safe even if a future Unity does start running
        /// them here.</para>
        /// </summary>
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

        /// <summary>
        /// A live generator, assembled in the order the scene path assembles one: Health
        /// configured and enabled FIRST, because <c>Generator.Awake</c> caches it and
        /// <c>Generator.OnEnable</c> files the generator under <c>_health.team</c>.
        /// </summary>
        Health MakeGenerator(string name, Team team, float maxHealth = 300f)
        {
            var go = New(name);
            Health health = go.AddComponent<Health>();
            health.maxHealth = maxHealth;
            health.team = team;
            health.category = HealthCategory.BaseObject;
            health.destroyOnDeath = false;
            health.displayName = name;
            EnableInEditMode(health);

            EnableInEditMode(go.AddComponent<Generator>());
            return health;
        }

        // ------------------------------------------------ the safety precondition

        /// <summary>
        /// THE PRECONDITION THE NEW BINDING RESTS ON, asserted rather than assumed.
        ///
        /// <para>Binding a base object's Health to the damage egress makes its death emit a
        /// committed <c>ObjectDestroyed</c>. The dangerous neighbour of that is the committed
        /// DESPAWN: these objects were never spawned through
        /// <c>PooledEntityLifecycleBackend</c>, so a despawn request naming one would be the
        /// ordering violation D-8 fails closed on — a latched fatal, mid-match, on the
        /// server. It cannot happen, and the reason is one authored bool:
        /// <c>Health.TryCommitDespawn</c> answers <c>death.policy_keeps_entity</c> before it
        /// asks anything else when <c>destroyOnDeath</c> is false, and all seven prefabs are
        /// authored false because they are the disabled-repairable pattern.</para>
        ///
        /// <para>So the day someone forges a base object with <c>destroyOnDeath=true</c>,
        /// this test goes red BEFORE the server does.</para>
        /// </summary>
        [Test]
        public void EveryBaseObjectStaysInTheWorldOnDeathSoNoDespawnIsEverCommitted()
        {
            foreach (string name in BaseObjectPrefabs)
            {
                string path = BaseObjectDir + name + ".prefab";
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                Assert.That(prefab, Is.Not.Null, path + " is missing");

                var health = prefab.GetComponent<Health>();
                Assert.That(health, Is.Not.Null,
                    path + " has no Health; a base object with no health cannot be damaged, " +
                    "repaired or bound, and this fixture would pass vacuously about it");
                Assert.That(health.destroyOnDeath, Is.False,
                    path + " is authored destroyOnDeath=true. Its Health is bound to the " +
                    "damage egress on the server, so a committed despawn would now be " +
                    "requested for an entity the lifecycle backend never spawned — the " +
                    "D-8 ordering violation, which throws. Either keep the " +
                    "disabled-repairable policy or spawn the object through the backend.");
            }
        }

        [Test]
        public void ADestroyOnDeathFalseHealthDeclinesTheDespawnCommitByName()
        {
            // The other end of the same fact, at the code rather than at the asset: the
            // refusal is by NAME, so a future reader can tell "policy kept it" apart from
            // "the frontier had not reached it yet", which is a different answer with a
            // different fix.
            var go = New("L2BaseObjectHealth");
            var health = go.AddComponent<Health>();
            health.maxHealth = 100f;
            health.destroyOnDeath = false;

            Assert.That(health.TryCommitDespawn(new SimTick(1UL), out string code), Is.False);
            Assert.That(code, Is.EqualTo("death.policy_keeps_entity"));
        }

        // ------------------------------------------------- the generator cascade

        /// <summary>
        /// THE EXEMPLAR CASCADE, driven end to end: a generator dies, the team loses power,
        /// and every <c>PoweredObject</c> on that team goes dark. This is the chain the
        /// force fields, the turrets and the stations all hang off, and it is asserted here
        /// because it is the one piece of base-object gameplay whose ORDER matters —
        /// <c>Health.Died</c> fires inside the death, <c>PowerNetwork</c> recomputes from
        /// live registrations, and the broadcast reaches subscribers synchronously.
        ///
        /// <para>Note what the test is careful to do: it drives the cascade through
        /// <c>ApplyDamage</c> rather than by calling <c>RaiseChanged</c> directly. Poking
        /// the middle of a chain proves the middle works; the claim worth pinning is that
        /// DAMAGE reaches the end of it.</para>
        /// </summary>
        [Test]
        public void AGeneratorsDeathTakesItsTeamsPowerDownThroughTheWholeChain()
        {
            Health health = MakeGenerator("L2Generator", Team.Alpha);

            Assert.That(health.IsAlive, Is.True,
                "the generator is already dead before the test starts — Health.Awake did " +
                "not seed Current, so EnableInEditMode is no longer driving the lifecycle");
            Assert.That(PowerNetwork.IsPowered(Team.Alpha), Is.True,
                "a live generator must power its team, or the rest of this test is measuring " +
                "an already-dark base");

            var observed = new List<bool>();
            Action<Team, bool> onPower = (team, powered) =>
            {
                if (team == Team.Alpha) observed.Add(powered);
            };
            GameEvents.PowerChanged += onPower;
            try
            {
                health.ApplyDamage(new DamageInfo
                {
                    amount = 1000f,
                    type = DamageType.Explosive,
                    hitPoint = Vector3.zero,
                    sourceTeam = Team.Beta,
                });

                Assert.That(health.IsAlive, Is.False);
                Assert.That(PowerNetwork.IsPowered(Team.Alpha), Is.False,
                    "the generator died and the team is still powered — Generator.OnDied is " +
                    "no longer reaching PowerNetwork, and every force field in the base " +
                    "would stay up with nothing holding it there");
                Assert.That(observed, Does.Contain(false),
                    "nothing was BROADCAST. PoweredObject, ForceField and FlagShieldVisual " +
                    "all react to the event rather than polling, so a recomputed-but-silent " +
                    "power state darkens nothing at all");
            }
            finally
            {
                GameEvents.PowerChanged -= onPower;
            }
        }

        [Test]
        public void ASecondLiveGeneratorKeepsTheBasePoweredWhenTheFirstDies()
        {
            // The predicate is ANY generator alive, not the last one that changed. Without
            // this, a two-generator base would go dark on the first kill — and with a
            // committed-effect path now carrying those deaths, the difference between
            // "recompute" and "latch" stops being academic.
            Health firstHealth = MakeGenerator("L2GeneratorA", Team.Alpha);
            Health secondHealth = MakeGenerator("L2GeneratorB", Team.Alpha);

            Assert.That(PowerNetwork.IsPowered(Team.Alpha), Is.True,
                "two live generators must power the team before either is killed");

            firstHealth.ApplyDamage(new DamageInfo { amount = 1000f });
            Assert.That(firstHealth.IsAlive, Is.False);
            Assert.That(PowerNetwork.IsPowered(Team.Alpha), Is.True,
                "one generator down out of two must NOT darken the base");

            secondHealth.ApplyDamage(new DamageInfo { amount = 1000f });
            Assert.That(PowerNetwork.IsPowered(Team.Alpha), Is.False);
        }

        // --------------------------------------------- the binding seam's shape

        /// <summary>
        /// The sweep exists, is authority-scoped, and publishes a count. All three are the
        /// shape <c>BindSceneAuthoredTurrets</c> established, and the COUNT is the part that
        /// matters operationally: a zero on a live server means every generator and station
        /// silently fell back to the legacy static raise, which is indistinguishable from
        /// working right up until someone reads a kill feed.
        /// </summary>
        [Test]
        public void TheBaseObjectBindingSweepIsServerScopedAndCounted()
        {
            Type host = typeof(SimulationHostBootstrap);

            MethodInfo sweep = host.GetMethod(
                "BindSceneAuthoredBaseObjects",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(sweep, Is.Not.Null,
                "SimulationHostBootstrap.BindSceneAuthoredBaseObjects is gone. Without it " +
                "no base object's Health is ever bound: ColliderIdentityForge classifies " +
                "the BaseObject layer as a STATIC map layer, so the collider registry " +
                "attributes entity 0 to every one of them and BindUnattributedHealths " +
                "skips them forever.");

            PropertyInfo count = host.GetProperty(
                "BoundSceneBaseObjectCount", BindingFlags.Instance | BindingFlags.Public);
            Assert.That(count, Is.Not.Null,
                "the sweep must publish an observable; an unobservable bind cannot be " +
                "distinguished from no bind at all on a live server");
            Assert.That(count.PropertyType, Is.EqualTo(typeof(int)));

            // The turret sweep is the sibling this one was built from; if it ever
            // disappears, the pattern reference in the new sweep's docs is stale and the
            // two are no longer being kept in step.
            Assert.That(
                host.GetMethod(
                    "BindSceneAuthoredTurrets",
                    BindingFlags.Instance | BindingFlags.NonPublic),
                Is.Not.Null);
        }
    }
}
