using System.Collections.Generic;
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
        }

        [TearDown]
        public void TearDown()
        {
            GameEvents.Notification -= OnNotification;
            MatchWorldReset.Despawn = null;
            GameEvents.NotificationsMuted = false;

            foreach (GameObject go in _created)
                if (go != null) Object.DestroyImmediate(go);
            _created.Clear();

            RegistryOf<Health>.Items.Clear();
            RegistryOf<SpawnPoint>.Items.Clear();
        }

        void OnNotification(string message) => _notifications.Add(message);

        Health Make(string name, HealthCategory category, bool destroyOnDeath, float maxHealth = 100f)
        {
            var go = new GameObject(name);
            _created.Add(go);

            var health = go.AddComponent<Health>();
            health.maxHealth = maxHealth;
            health.category = category;
            health.destroyOnDeath = destroyOnDeath;
            health.displayName = name;
            // Awake already ran on AddComponent and set Current = the default maxHealth, so
            // re-seed after changing it.
            health.SetHealth(maxHealth);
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
                h.gameObject.AddComponent<Generator>();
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
