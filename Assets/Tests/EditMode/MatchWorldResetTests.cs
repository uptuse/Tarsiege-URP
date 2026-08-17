using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using Tarsiege;
using UnityEngine;

namespace Tarsiege.Tests
{
    /// <summary>
    /// Guards the "play it twice" property: a restarted match must not begin in the
    /// previous match's rubble.
    ///
    /// This is the half of the match lifecycle <see cref="MatchCore"/> deliberately does
    /// not own — its own docs note that capturing a flag heals nothing — so it is tested
    /// here against real components rather than against the rules object.
    /// </summary>
    public class MatchWorldResetTests
    {
        readonly List<GameObject> _created = new List<GameObject>();
        readonly List<string> _notifications = new List<string>();

        [SetUp]
        public void SetUp()
        {
            RegistryOf<Health>.Items.Clear();
            RegistryOf<SpawnPoint>.Items.Clear();
            _notifications.Clear();

            // Destroy is play-mode only; the seam exists partly for this.
            MatchWorldReset.Despawn = go => Object.DestroyImmediate(go);
            GameEvents.Notification += OnNotification;

            SpawnAllocator.Probe = null; // PhysX-backed default against an empty scene
            SpawnAllocator.Reset(0UL);

            // The scene-vehicle snapshot is a static that MatchWorldReset.ResetStatics only
            // clears from a RuntimeInitializeOnLoadMethod — which never fires in EditMode. A
            // snapshot another fixture left behind would be restored into this test's report
            // and inflate VehiclesRestored. Re-capturing against the (empty) test scene is
            // exactly what the seam is public for.
            MatchWorldReset.CaptureSceneVehicles();
        }

        [TearDown]
        public void TearDown()
        {
            // Down before the objects die, and in mirror order: OnDisable does not run in
            // EditMode either, so a component this fixture hand-enabled has to be
            // hand-disabled or it stays in RegistryOf<Health> / PowerNetwork after its
            // GameObject is gone.
            for (int i = _enabled.Count - 1; i >= 0; i--)
                if (_enabled[i] != null) Invoke(_enabled[i], "OnDisable");
            _enabled.Clear();

            GameEvents.Notification -= OnNotification;
            MatchWorldReset.Despawn = null;
            GameEvents.NotificationsMuted = false;

            foreach (GameObject go in _created)
                if (go != null) Object.DestroyImmediate(go);
            _created.Clear();

            RegistryOf<Health>.Items.Clear();
            RegistryOf<SpawnPoint>.Items.Clear();
            MatchWorldReset.CaptureSceneVehicles(); // leave no snapshot of ours behind
        }

        void OnNotification(string message) => _notifications.Add(message);

        // ------------------------------------------- the EditMode lifecycle seam

        readonly List<Component> _enabled = new List<Component>();

        /// <summary>
        /// <b>EDIT MODE DOES NOT RUN <c>Awake</c> OR <c>OnEnable</c>.</b> Neither
        /// <see cref="Health"/> nor <see cref="SpawnPoint"/> nor <see cref="Generator"/> is
        /// marked <c>[ExecuteAlways]</c>, so <c>AddComponent</c> in an EditMode fixture
        /// produces a component whose constructor-equivalent never ran: <c>Health.Current</c>
        /// is 0 and — the part that mattered here — <c>RegistryOf&lt;Health&gt;.Register</c>
        /// was never called at all.
        ///
        /// <para>That is the whole of this fixture's former red set.
        /// <see cref="MatchWorldReset.Run"/> sweeps <c>RegistryOf&lt;Health&gt;.Items</c>, so
        /// every object staged here was invisible to the code under test: the reset restored
        /// nothing, cleared nothing and reported zeroes, and the five tests that "passed" did
        /// so vacuously — asserting that a dead object stayed dead and that no notification
        /// was sent, against a world the reset could not see. The earlier comment on
        /// <c>Make</c> claiming "Awake already ran on AddComponent" was simply wrong; its
        /// <c>SetHealth</c> call happened to supply the one thing Awake would have, which is
        /// what kept the misdiagnosis alive.</para>
        ///
        /// <para>This is a FIXTURE concession, not a production claim — the shipping path
        /// gets these calls from Unity. Both callbacks are idempotent by construction
        /// (<c>RegistryOf&lt;T&gt;.Register</c> and <c>PowerNetwork.Register</c> both guard
        /// with <c>Contains</c>), so it stays safe even if a future Unity does run them here.
        /// Same seam as <c>L2SceneAuthoredBaseObjectBindingTests.EnableInEditMode</c> and
        /// <c>MatchLifecycleTests.Lifecycle</c>.</para>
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

        Health Make(string name, HealthCategory category, bool destroyOnDeath, float maxHealth = 100f)
        {
            var go = new GameObject(name);
            _created.Add(go);

            var health = go.AddComponent<Health>();
            health.maxHealth = maxHealth;
            health.category = category;
            health.destroyOnDeath = destroyOnDeath;
            health.displayName = name;
            // Fields first, THEN the lifecycle: Health.Awake seeds Current from maxHealth and
            // OnEnable files it in the registry the reset sweeps.
            EnableInEditMode(health);
            return health;
        }

        static void Kill(Health health) => health.ApplyDamage(new DamageInfo
        {
            amount = health.maxHealth * 10f,
            type = DamageType.Explosive,
            sourceTeam = Team.Beta
        });

        // ------------------------------------------------------------------ restoration

        [Test]
        public void DestroyedBaseObjectsComeBack()
        {
            Health generator = Make("Alpha Generator", HealthCategory.BaseObject, false);
            Health turret = Make("Alpha Turret", HealthCategory.BaseObject, false);

            Kill(generator);
            Kill(turret);
            Assert.That(generator.IsAlive, Is.False);
            Assert.That(turret.IsAlive, Is.False);

            MatchWorldReset.Report report = MatchWorldReset.Run(0UL);

            Assert.That(generator.IsAlive, Is.True);
            Assert.That(turret.IsAlive, Is.True);
            Assert.That(generator.Current, Is.EqualTo(generator.maxHealth));
            Assert.That(report.BaseObjectsRestored, Is.EqualTo(2));
        }

        [Test]
        public void RestorationRaisesRevived_NotJustTheNumber()
        {
            // The distinction matters: Health.SetHealth restores the value silently, while
            // only Repair raises Revived — and Revived is what re-enables a dead turret,
            // re-powers the force field and lifts the destroyed tint.
            Health baseObject = Make("Beta Generator", HealthCategory.BaseObject, false);
            bool revived = false;
            baseObject.Revived += _ => revived = true;

            Kill(baseObject);
            MatchWorldReset.Run(0UL);

            Assert.That(revived, Is.True);
        }

        [Test]
        public void DamagedButLivingBaseObjectsAreToppedUp()
        {
            Health station = Make("Inventory Station", HealthCategory.BaseObject, false);
            station.ApplyDamage(new DamageInfo { amount = 30f, type = DamageType.Kinetic });
            Assert.That(station.Current, Is.LessThan(station.maxHealth));

            MatchWorldReset.Run(0UL);

            Assert.That(station.Current, Is.EqualTo(station.maxHealth));
        }

        [Test]
        public void FullyHealthyObjectsDoNotRaiseRevived()
        {
            Health station = Make("Intact Station", HealthCategory.BaseObject, false);
            bool revived = false;
            station.Revived += _ => revived = true;

            MatchWorldReset.Run(0UL);

            Assert.That(revived, Is.False, "A reset must not announce repairs it did not make.");
        }

        [Test]
        public void DummiesAndVehiclesAreRestored()
        {
            Health dummy = Make("Target Dummy", HealthCategory.Dummy, false);
            Health vehicle = Make("Shrike", HealthCategory.Vehicle, false);
            Kill(dummy);
            vehicle.ApplyDamage(new DamageInfo { amount = 50f, type = DamageType.Kinetic });

            MatchWorldReset.Report report = MatchWorldReset.Run(0UL);

            Assert.That(dummy.IsAlive, Is.True);
            Assert.That(vehicle.Current, Is.EqualTo(vehicle.maxHealth));
            Assert.That(report.DummiesRestored, Is.EqualTo(1));
            Assert.That(report.VehiclesRestored, Is.EqualTo(1));
        }

        // ------------------------------------------------------------------ clearing

        [Test]
        public void PlayerPlacedDeployablesAreCleared()
        {
            Health mine = Make("Mine", HealthCategory.Deployable, true);
            Health depTurret = Make("Deployed Turret", HealthCategory.Deployable, true);
            GameObject mineObject = mine.gameObject, turretObject = depTurret.gameObject;

            MatchWorldReset.Report report = MatchWorldReset.Run(0UL);

            Assert.That(mineObject == null, Is.True, "A restart must not begin in the last "
                                                     + "match's minefield.");
            Assert.That(turretObject == null, Is.True);
            Assert.That(report.DeployablesCleared, Is.EqualTo(2));
        }

        [Test]
        public void ThePlayerIsLeftToTheSpawnHandler()
        {
            // Healing the player in place would leave a live avatar standing where they
            // died, instead of putting a fresh one on a spawn point.
            Health player = Make("Player", HealthCategory.Player, false, 150f);
            Kill(player);

            MatchWorldReset.Run(0UL);

            Assert.That(player.IsAlive, Is.False);
            Assert.That(player.gameObject == null, Is.False, "The corpse is not destroyed here.");
        }

        // ------------------------------------------------------------------ reporting

        [Test]
        public void AlreadyDestroyedObjectsAreReportedAsMissing()
        {
            // Stands in for an object a previous match destroyed outright: Health with
            // destroyOnDeath calls Destroy, which leaves the registry holding a hole.
            // Simulated rather than performed, because Object.Destroy is play-mode only.
            Make("Survivor", HealthCategory.BaseObject, false);
            RegistryOf<Health>.Items.Add(null);

            MatchWorldReset.Report report = MatchWorldReset.Run(0UL);

            Assert.That(report.Missing, Is.GreaterThanOrEqualTo(1),
                "Objects that cannot be restored are stated, not silently skipped — "
                + "resurrecting them needs the §C6 entity lifecycle service.");
        }

        [Test]
        public void RepairsDoNotSpamTheKillFeed()
        {
            // §C5 makes mutation notifications suppressible for exactly this: each repair
            // legitimately announces itself during play, and a restart would otherwise
            // produce a wall of "back online".
            for (int i = 0; i < 5; i++)
            {
                Health h = Make("Generator " + i, HealthCategory.BaseObject, false);
                // Enabled, and enabled AFTER its Health: Generator.Awake caches the sibling
                // and OnEnable subscribes to Revived. Without that subscription this test
                // proved nothing — the "back online" line it exists to keep out of the kill
                // feed had no publisher.
                EnableInEditMode(h.gameObject.AddComponent<Generator>());
                Kill(h);
            }
            _notifications.Clear();

            MatchWorldReset.Run(0UL);

            Assert.That(_notifications, Is.Empty);
        }

        [Test]
        public void NotificationsResumeAfterTheReset()
        {
            MatchWorldReset.Run(0UL);

            GameEvents.Notify("after");

            Assert.That(_notifications, Does.Contain("after"),
                "The mute is scoped — leaving the bus muted would silence the whole match.");
            Assert.That(GameEvents.NotificationsMuted, Is.False);
        }

        // ------------------------------------------------------------------ spawn epoch

        [Test]
        public void ResetStartsAFreshSpawnEpoch()
        {
            var markerObject = new GameObject("SpawnPoint");
            _created.Add(markerObject);
            SpawnPoint marker = markerObject.AddComponent<SpawnPoint>();
            marker.team = Team.Alpha;
            // Team first: SpawnPoint.OnEnable files the marker, and SpawnAllocator gathers
            // candidates from that registry. Unregistered, both allocations below fall
            // through to the no-markers path, serve nobody, and leave the counter at zero —
            // which is the "expected 2, was 0" this test used to be blessed red for.
            EnableInEditMode(marker);

            SpawnAllocator.TryAllocate(Team.Alpha, 0f, out _);
            SpawnAllocator.TryAllocate(Team.Alpha, 10f, out _);
            Assert.That(SpawnAllocator.RequestsServed(Team.Alpha), Is.EqualTo(2));

            MatchWorldReset.Run(4242UL);

            Assert.That(SpawnAllocator.RequestsServed(Team.Alpha), Is.Zero);
            Assert.That(SpawnAllocator.MatchSeed, Is.EqualTo(4242UL),
                "A restarted match must be replayable from its own seed (§C7).");
        }

        [Test]
        public void RunIsIdempotent()
        {
            Health generator = Make("Generator", HealthCategory.BaseObject, false);
            Kill(generator);

            MatchWorldReset.Run(0UL);
            MatchWorldReset.Report second = MatchWorldReset.Run(0UL);

            Assert.That(generator.IsAlive, Is.True);
            Assert.That(second.DeployablesCleared, Is.Zero);
        }
    }
}
