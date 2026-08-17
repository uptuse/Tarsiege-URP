using System.Collections.Generic;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using Tarsiege.Simulation;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Tarsiege.Tests.Simulation
{
    /// <summary>
    /// THE PRESENTATION-SIDE REPLICATION SEAM — what a replicated health value MEANS.
    ///
    /// <para><b>The gap this covers.</b> Wave 2 put the damage ingress behind
    /// <c>TurretBrain.IsFiringAuthority</c>, so on a client nothing local decides health any
    /// more and <c>Health.RestoreSimulationState</c> became the only way a number reaches the
    /// component. That restore raised nothing at all. The health BAR survived, because
    /// <c>HudScreen</c> polls <c>Fraction</c> — everything driven by a TRANSITION did not: a
    /// remote player's death animation never played and a revive never cleared it. A doc block
    /// describing this seam had been sitting above <c>Health.SetHealth</c>, attached to the
    /// wrong member, describing behaviour no code performed.</para>
    ///
    /// <para><b>Why the announcement is a separate call from the restore, and why that is not
    /// bureaucracy.</b> <c>RestoreSimulationState</c> has three callers that cannot be told
    /// apart from inside it: the wire apply, that apply's ROLLBACK when it faults, and tick-0
    /// divergence seeding. A Died raised from inside would also fire on the rollback of a
    /// REJECTED baseline — a death the authority never sent, undone one line later — which is
    /// what <c>C5HealthDeathTests.ADeathSurvivesCaptureAndRestoreWithNoPresentationNotification</c>
    /// pins against and which this fixture pins again from the other side. So the caller that
    /// KNOWS it is applying the authority's answer says so afterwards.</para>
    ///
    /// <para><b>What is deliberately NOT claimed here.</b> That a real baseline arriving over a
    /// real transport produces the announcement — that needs a live NGO session and two
    /// processes, and belongs to the two-process lane. The wiring between the two is held by a
    /// SOURCE pin below, in the same shape and for the same reason as
    /// <c>DamageIngressAuthorityTests</c>'s ingress inventory: reflection cannot see a call
    /// site.</para>
    /// </summary>
    [TestFixture]
    public sealed class ReplicatedHealthTransitionTests
    {
        readonly List<GameObject> _cleanup = new List<GameObject>();
        readonly List<Component> _enabled = new List<Component>();
        readonly List<string> _notifications = new List<string>();

        int _objectDestroyed;

        [SetUp]
        public void SetUp()
        {
            // No EditMode fixture may inherit a session from a neighbour: a leaked bootstrap
            // would make every composition assertion below measure someone else's, and
            // SimulationHostBootstrap.Awake throws outright on a second instance.
            ClearHostInstance();
            Assert.That(SimulationHostBootstrap.Instance, Is.Null);

            _notifications.Clear();
            _objectDestroyed = 0;
            GameEvents.Notification += OnNotification;
            GameEvents.ObjectDestroyed += OnObjectDestroyed;
        }

        [TearDown]
        public void TearDown()
        {
            GameEvents.Notification -= OnNotification;
            GameEvents.ObjectDestroyed -= OnObjectDestroyed;
            GameEvents.NotificationsMuted = false;

            for (int i = _enabled.Count - 1; i >= 0; i--)
                if (_enabled[i] != null) Invoke(_enabled[i], "OnDisable");
            _enabled.Clear();

            // Unbind BEFORE destruction: OnDestroy reaches into the host to reset a pending
            // command queue when it believes a session is live, and this fixture's session is
            // a reflective fiction with no queue behind it.
            SimulationHostBootstrap host = SimulationHostBootstrap.Instance;
            if (host != null) SetPrivate(host, "_sessionBound", false);

            for (int i = _cleanup.Count - 1; i >= 0; i--)
                if (_cleanup[i] != null) Object.DestroyImmediate(_cleanup[i]);
            _cleanup.Clear();
            ClearHostInstance();
        }

        void OnNotification(string message) => _notifications.Add(message);
        void OnObjectDestroyed(Health victim, DamageInfo info) => _objectDestroyed++;

        // ------------------------------------------------------------------ fixture plumbing

        GameObject New(string name)
        {
            var go = new GameObject(name);
            _cleanup.Add(go);
            return go;
        }

        /// <summary>
        /// <b>EDIT MODE DOES NOT RUN <c>Awake</c> OR <c>OnEnable</c>.</b> <see cref="Health"/>
        /// is not <c>[ExecuteAlways]</c>, so <c>AddComponent</c> yields a component whose
        /// <c>Current</c> is 0 and which never entered <c>RegistryOf&lt;Health&gt;</c> — every
        /// crossing assertion below would then be measuring an already-dead object. Duplicated
        /// from <c>DamageIngressAuthorityTests</c> rather than shared: Assets/Tests/CLAUDE.md
        /// forbids inventing a base class.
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

        static void ClearHostInstance()
        {
            FieldInfo field = typeof(SimulationHostBootstrap).GetField(
                "s_Instance", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.That(field, Is.Not.Null,
                "SimulationHostBootstrap.s_Instance is gone or renamed; this fixture can no " +
                "longer isolate itself and would leak a fake session into every test after it");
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
        /// A BOUND SESSION, COMPOSED REFLECTIVELY — the concession is named rather than hidden,
        /// exactly as <c>DamageIngressAuthorityTests.BindFakeSession</c> names it. A real bind
        /// needs a canonical manifest, a collider registry and a lifecycle backend; what is
        /// needed here is the two fields the ingress predicate reads. Nothing below claims to
        /// have started a session — it claims that a peer REPORTING a bound session at a given
        /// authority takes the documented branch.
        /// </summary>
        SimulationHostBootstrap BindFakeSession(SimulationAuthority authority)
        {
            GameObject go = New("ReplicatedHealthHostRig");
            var bootstrap = go.AddComponent<SimulationHostBootstrap>();
            Invoke(bootstrap, "Awake");   // publishes s_Instance

            Assert.That(SimulationHostBootstrap.Instance, Is.SameAs(bootstrap),
                "Awake did not publish the singleton; the predicate under test reads it " +
                "statically and would still be answering 'unbound'");
            SetPrivate(bootstrap, "_sessionAuthority", authority);
            SetPrivate(bootstrap, "_sessionBound", true);
            Assert.That(bootstrap.IsSessionBound, Is.True);
            return bootstrap;
        }

        Health MakeBody(string name, float max = 100f)
        {
            GameObject go = New(name);
            var health = go.AddComponent<Health>();
            health.maxHealth = max;
            health.destroyOnDeath = false;   // Destroy is illegal in EditMode
            health.category = HealthCategory.Player;
            health.team = Team.Alpha;
            EnableInEditMode(health);
            Assert.That(health.Current, Is.EqualTo(max),
                "Health.Awake did not seed Current — every crossing assertion below would " +
                "then be measuring an already-dead object");
            return health;
        }

        /// <summary>
        /// The wire arrival, spelled the way the production path spells it: capture what is
        /// there, restore the authority's bytes, then announce what the change MEANT. The
        /// fixture performs both halves because <c>BaselineApplySystem</c> does, and a test that
        /// called only the second would prove the announcement fires without proving the state
        /// it announces is the state that landed.
        /// </summary>
        static void ApplyFromAuthority(Health health, float authoritativeCurrent,
            ulong deathTick = 0UL)
        {
            HealthState before = health.CaptureSimulationState();

            HealthState arriving = before;
            arriving.Current = authoritativeCurrent;
            arriving.DeathTick = deathTick;
            arriving.DespawnCommitTick = 0UL;
            health.RestoreSimulationState(arriving);

            health.AnnounceReplicatedTransition(before);
        }

        sealed class Tally
        {
            public int Damaged, Died, Revived, Changed;
            public float LastCurrent = float.NaN, LastMax = float.NaN;

            public Tally(Health health)
            {
                health.Damaged += _ => Damaged++;
                health.Died += (_, __) => Died++;
                health.Revived += _ => Revived++;
                health.Changed += (current, max) =>
                {
                    Changed++;
                    LastCurrent = current;
                    LastMax = max;
                };
            }
        }

        // ------------------------------------------------- the rewind stays silent

        /// <summary>
        /// THE CONTROL FOR EVERYTHING BELOW, and a second lock on the same door
        /// <c>C5HealthDeathTests</c> holds. <c>RestoreSimulationState</c> is the REWIND — the
        /// baseline rollback and the divergence seeder both go through it — so it must announce
        /// nothing on its own. A future "simplification" that folds the announcement into the
        /// restore turns this red as well as C5's, which is the point of having both.
        /// </summary>
        [Test]
        public void TheRestoreOnItsOwnAnnouncesNothing()
        {
            Health health = MakeBody("SilentRewind");
            var tally = new Tally(health);

            HealthState dead = health.CaptureSimulationState();
            dead.Current = 0f;
            dead.DeathTick = 12UL;
            health.RestoreSimulationState(dead);

            Assert.That(health.Current, Is.Zero, "the state itself must still have landed");
            Assert.That(tally.Changed, Is.Zero);
            Assert.That(tally.Died, Is.Zero,
                "a Died raised from the rewind would also fire on the rollback of a REJECTED " +
                "baseline — a kill the authority never sent, undone one line later.");
            Assert.That(tally.Revived, Is.Zero);
        }

        // ------------------------------------------------- the client-side crossings

        /// <summary>
        /// THE MISSION. On a client the replicated restore is now the ONLY health ingress —
        /// asserted here rather than assumed — and a crossing to zero has to reach the
        /// listeners, once.
        /// </summary>
        [Test]
        public void AClientCrossingToZeroRaisesDiedExactlyOnce()
        {
            BindFakeSession(SimulationAuthority.PredictingOwner);
            Health health = MakeBody("ClientVictim");
            var tally = new Tally(health);

            // THE NON-VACUITY CLAUSE: if local damage still landed on a client, the "restore is
            // the only ingress" premise this seam exists for would be false and the assertion
            // below could be passing for a different reason.
            health.ApplyDamage(new DamageInfo { amount = 1000f, type = DamageType.Explosive });
            Assert.That(health.Current, Is.EqualTo(100f),
                "a bound client resolved damage locally; wave 2's ingress gate is open");
            Assert.That(tally.Died, Is.Zero);

            ApplyFromAuthority(health, 0f, deathTick: 88UL);

            Assert.That(tally.Died, Is.EqualTo(1),
                "the authority said this body is dead and no listener was told. This is the " +
                "defect: the death animation, the corpse handling and the destroyed tint all " +
                "hang off Died, and on a client nothing raises it any more.");
            Assert.That(tally.Revived, Is.Zero);
            Assert.That(tally.Changed, Is.EqualTo(1));
            Assert.That(tally.LastCurrent, Is.Zero);
            Assert.That(tally.LastMax, Is.EqualTo(100f),
                "Changed carries the same (current, max) pair a local write carries");
            Assert.That(health.IsAlive, Is.False);
        }

        [Test]
        public void AClientCrossingBackRaisesRevivedExactlyOnce()
        {
            BindFakeSession(SimulationAuthority.PredictingOwner);
            Health health = MakeBody("ClientRevived");
            ApplyFromAuthority(health, 0f, deathTick: 88UL);

            var tally = new Tally(health);
            ApplyFromAuthority(health, 100f);

            Assert.That(tally.Revived, Is.EqualTo(1));
            Assert.That(tally.Died, Is.Zero);
            Assert.That(tally.Changed, Is.EqualTo(1));
            Assert.That(health.IsAlive, Is.True);
        }

        /// <summary>
        /// The revive deliberately does NOT re-apply <c>Repair</c>'s 0.2 revive threshold. The
        /// authority already applied its own revive policy before it sent this number; a client
        /// re-deciding would be a second opinion about the authority's answer, and the peer
        /// holding the second opinion is the one that is wrong by construction.
        /// </summary>
        [Test]
        public void AReviveToASliverStillAnnouncesTheRevive()
        {
            BindFakeSession(SimulationAuthority.PredictingOwner);
            Health health = MakeBody("SliverRevive");
            ApplyFromAuthority(health, 0f, deathTick: 5UL);

            var tally = new Tally(health);
            ApplyFromAuthority(health, 1f);   // 1% — far under Repair's local threshold

            Assert.That(tally.Revived, Is.EqualTo(1),
                "a client that re-ran the local revive threshold against a replicated number " +
                "would leave a living player displayed as a corpse.");
        }

        /// <summary>
        /// Deltas repeat unchanged components constantly, and a full baseline can re-arrive at
        /// any time. An announcement that fired on a repeat would replay the death animation on
        /// every packet.
        /// </summary>
        [Test]
        public void ARepeatedBaselineAnnouncesNothing()
        {
            BindFakeSession(SimulationAuthority.PredictingOwner);
            Health health = MakeBody("RepeatedBaseline");
            ApplyFromAuthority(health, 0f, deathTick: 88UL);

            var tally = new Tally(health);
            for (int i = 0; i < 20; i++) ApplyFromAuthority(health, 0f, deathTick: 88UL);

            Assert.That(tally.Died, Is.Zero, "no crossing, no transition");
            Assert.That(tally.Revived, Is.Zero);
            Assert.That(tally.Changed, Is.Zero, "and no change, no Changed");
        }

        [Test]
        public void AScratchAnnouncesTheNumberAndNoTransition()
        {
            BindFakeSession(SimulationAuthority.PredictingOwner);
            Health health = MakeBody("Scratched");
            var tally = new Tally(health);

            ApplyFromAuthority(health, 62f);

            Assert.That(tally.Changed, Is.EqualTo(1));
            Assert.That(tally.LastCurrent, Is.EqualTo(62f));
            Assert.That(tally.Died, Is.Zero, "a scratch is not a death");
            Assert.That(tally.Revived, Is.Zero);
        }

        /// <summary>
        /// <b>Damaged is deliberately NOT raised.</b> A replicated value carries no attacker, no
        /// hit point and no damage type. <c>HudScreen.OnLocalDamaged</c> reads
        /// <c>info.hitPoint</c> to aim the directional hit indicator, so an empty
        /// <c>DamageInfo</c> would not be "no information" — it would be an arrow confidently
        /// pointing at the world origin, and a flash sized from <c>info.amount</c> of zero.
        /// <c>Health.ApplyDamage</c>'s own note already rules that the honest fix for the damage
        /// cues is a replicated damage cue beside the existing beam and tracer ones; this test
        /// keeps that ruling rather than letting it be rediscovered.
        /// </summary>
        [Test]
        public void TheReplicatedPathNeverRaisesDamaged()
        {
            BindFakeSession(SimulationAuthority.PredictingOwner);
            Health health = MakeBody("NoFakeDamageInfo");
            var tally = new Tally(health);

            ApplyFromAuthority(health, 40f);
            ApplyFromAuthority(health, 0f, deathTick: 3UL);

            Assert.That(tally.Damaged, Is.Zero,
                "a fabricated DamageInfo is worse than silence: the HUD would point the hit " +
                "indicator at the world origin.");
        }

        // ------------------------------------------------- the listen host cannot double-fire

        /// <summary>
        /// THE LISTEN-HOST CLAIM. A host is both server and client, and the failure mode worth
        /// pinning is a death announced twice — once by the local <c>ApplyDamage</c> that
        /// resolved it and once by an echo of the authority's own answer.
        ///
        /// <para>Two independent things prevent it, and this covers the one that is a property
        /// of THIS code: the crossing predicate. A body already at zero cannot cross to zero
        /// again, so re-applying the authority's own state announces nothing however often it
        /// arrives. The second guard is structural and is pinned by the source test below —
        /// only NON-server player objects register with the baseline applier, and the publisher
        /// refuses on <c>IsServer</c> anyway.</para>
        /// </summary>
        [Test]
        public void AListenHostRaisesDiedOnceAndTheEchoAddsNothing()
        {
            BindFakeSession(SimulationAuthority.Server);
            Assert.That(TurretBrain.IsFiringAuthority, Is.True,
                "a bound server lost firing authority; the local kill below would not happen " +
                "and this test would prove nothing about doubling");

            Health health = MakeBody("HostVictim");
            var tally = new Tally(health);

            health.ApplyDamage(new DamageInfo { amount = 1000f, type = DamageType.Explosive });
            Assert.That(tally.Died, Is.EqualTo(1), "the server resolved its own kill, as ever");
            Assert.That(health.IsAlive, Is.False);

            // The echo: the authority's own answer, arriving as if replicated.
            ApplyFromAuthority(health, 0f);
            ApplyFromAuthority(health, 0f);

            Assert.That(tally.Died, Is.EqualTo(1),
                "the death was announced twice on a host — two kill lines, two death " +
                "animations, and two respawn timers if a subscriber ever starts one.");
            Assert.That(tally.Revived, Is.Zero);
        }

        // ------------------------------------------------- the negative control

        /// <summary>
        /// THE NEGATIVE CONTROL, and the reason it is not optional: an announcement that also
        /// MUTATED something would pass every test above while quietly making a client an
        /// authority. This asserts the announcement is exactly what its name says — a
        /// notification — and that nothing authority-shaped comes out of it.
        ///
        /// <para><c>GameEvents.ObjectDestroyed</c> is the kill feed's publisher and
        /// <c>GameEvents.Notification</c> is the message bus; both are statics that reach the
        /// whole process, and both carry attribution a replicated value does not have. The
        /// committed-event channel owns that crossing, not this one.</para>
        /// </summary>
        [Test]
        public void AReplicatedDeathPerformsNoAuthorityAction()
        {
            BindFakeSession(SimulationAuthority.PredictingOwner);
            Health health = MakeBody("NoSideEffects");
            GameObject body = health.gameObject;

            // Zeroed HERE rather than in SetUp: the fixture's own staging (a reflective
            // session bind, a Health waking up) is not what this test is measuring.
            _notifications.Clear();
            _objectDestroyed = 0;

            HealthState before = health.CaptureSimulationState();
            HealthState arriving = before;
            arriving.Current = 0f;
            arriving.DeathTick = 41UL;
            health.RestoreSimulationState(arriving);

            HealthState afterRestore = health.CaptureSimulationState();
            health.AnnounceReplicatedTransition(before);
            HealthState afterAnnounce = health.CaptureSimulationState();

            Assert.That(afterAnnounce.Current, Is.EqualTo(afterRestore.Current),
                "the announcement wrote health. It announces; it never decides.");
            Assert.That(afterAnnounce.DeathTick, Is.EqualTo(afterRestore.DeathTick),
                "the announcement moved the death LATCH — which keys committed events and the " +
                "kill feed, and on a client is the authority's value, not this peer's to set.");
            Assert.That(afterAnnounce.DespawnCommitTick,
                Is.EqualTo(afterRestore.DespawnCommitTick),
                "a client committed a despawn. Only authority may, at or before the frontier.");
            Assert.That(afterAnnounce.Team, Is.EqualTo(afterRestore.Team));

            Assert.That(_objectDestroyed, Is.Zero,
                "the kill feed gained a line from a peer that resolved no kill and can name no " +
                "killer.");
            Assert.That(_notifications, Is.Empty,
                "a replicated value announced itself on the process-wide message bus.");
            Assert.That(body == null, Is.False,
                "a client removed a body. Governed removal is DespawnExecutionSystem's, after " +
                "the authority has committed it.");
        }

        // ------------------------------------------------- the wiring, pinned in source

        /// <summary>
        /// WHERE THE ANNOUNCEMENT IS CALLED FROM, pinned by a source scan because reflection
        /// cannot see a call site — the same idiom, and the same reason, as
        /// <c>DamageIngressAuthorityTests</c>'s ingress inventory.
        ///
        /// <para>Two properties, and both are load-bearing. It is called ONCE, so it cannot
        /// double-announce; and it is called AFTER <c>PublishWeaponFireCue</c>, which is itself
        /// documented as sitting outside <c>Apply</c>'s try/catch. That places it on the
        /// success path only — a REJECTED baseline rolls the avatar back to its previous
        /// component payloads inside that catch, and a Died raised on the way in and undone on
        /// the way out is a kill the authority never sent.</para>
        /// </summary>
        [Test]
        public void TheAnnouncementIsWiredOnlyToTheSuccessfulApplyPath()
        {
            string source = ReadShippingSource(
                "Networking/Simulation/BaselineApplySystem.cs");

            int calls = CountOccurrences(source, "PublishReplicatedHealthTransition(");
            Assert.That(calls, Is.EqualTo(1),
                "the replicated health announcement is called " + calls + " times in the " +
                "baseline apply path. One arrival is one announcement; a second call site is " +
                "a second death for one packet.");

            int cue = source.IndexOf("PublishWeaponFireCue(weaponState)", System.StringComparison.Ordinal);
            int announce = source.IndexOf(
                "PublishReplicatedHealthTransition(", System.StringComparison.Ordinal);
            Assert.That(cue, Is.GreaterThan(0),
                "the fire cue moved; this test located the success path by sitting next to it");
            Assert.That(announce, Is.GreaterThan(cue),
                "the announcement moved above the weapon fire cue — i.e. plausibly back inside " +
                "Apply's try block, where a rejected baseline's rollback would run it.");

            int catchAt = source.IndexOf("catch", System.StringComparison.Ordinal);
            Assert.That(catchAt, Is.GreaterThan(0), "Apply's rollback scope is gone");
            Assert.That(announce, Is.GreaterThan(catchAt),
                "the announcement is inside or above the rollback scope.");
        }

        /// <summary>
        /// The publisher's own refusal. Only non-server player objects register with the
        /// baseline applier, so a host never reaches it — but a composition that one day did
        /// would double every death, because the host's <c>ApplyDamage</c> has already raised
        /// these events. Belt and braces, on the same terms as <c>PublishWeaponFireCue</c>.
        /// </summary>
        [Test]
        public void ThePublisherRefusesOnTheServer()
        {
            string source = ReadShippingSource("Networking/Players/NetworkPlayerOwnership.cs");

            int method = source.IndexOf(
                "void PublishReplicatedHealthTransition(", System.StringComparison.Ordinal);
            Assert.That(method, Is.GreaterThan(0),
                "the publisher is gone or renamed; the replicated transition seam has no " +
                "caller and is silently dead again");

            string body = source.Substring(method, System.Math.Min(400, source.Length - method));
            Assert.That(body, Does.Contain("if (IsServer) return;"),
                "the publisher lost its server refusal. A host raises Died from ApplyDamage " +
                "already; a second raise from the replication path is one death announced " +
                "twice.");
        }

        static string ReadShippingSource(string relative)
        {
            string path = Path.Combine(
                Application.dataPath, "Scripts", relative.Replace('/', Path.DirectorySeparatorChar));
            Assert.That(File.Exists(path), Is.True,
                "the shipping source moved (" + relative + "); an unfound file would make " +
                "every scan below pass or fail for the wrong reason");
            return File.ReadAllText(path);
        }

        static int CountOccurrences(string haystack, string needle)
        {
            int count = 0, at = 0;
            while ((at = haystack.IndexOf(needle, at, System.StringComparison.Ordinal)) >= 0)
            {
                count++;
                at += needle.Length;
            }
            return count;
        }
    }
}
