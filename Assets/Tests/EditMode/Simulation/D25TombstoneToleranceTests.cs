using System;
using System.Collections.Generic;
using NUnit.Framework;
using Tarsiege;
using Tarsiege.Simulation;
using Tarsiege.SimulationUnity;
using UnityEngine;
using EntityId = Tarsiege.Simulation.EntityId;

namespace Tarsiege.Tests.Simulation
{
    /// <summary>
    /// D-2.5 — R27 §2(b)'s scoped tombstone tolerance, and R27 §4's evidence bar.
    ///
    /// <para><b>THE REPRO, INVERTED.</b> At
    /// <c>Artifacts/d-1-b1-switch/runs/clean-20-01</c> t = 48.7126 s a B1 dummy died, its
    /// <c>ObjectDestroyed</c> reached the commit drain after the victim had been removed,
    /// <c>ObjectDestroyedCommitHandler</c> resolved neither seam, and the host latched FATAL for
    /// the remaining 7.5 s — producing D-1's 456 <c>command_future</c> and 786
    /// <c>command_byte_limit</c>. These tests are that sequence run forwards, asserting the two
    /// outcomes R27 §4 demands: <b>the legitimate death narrates and does not latch</b>, and
    /// <b>a fabricated victim still latches</b>.</para>
    ///
    /// <para><b>WHAT IS NOT HERE, deliberately.</b> R27 §4 also asks for the stage-ordering test
    /// for §2(c). <b>R27bis rules §2(c) DORMANT until D-3</b> — it needs the deferral machinery
    /// that IS the withdrawn F17 pair, and no executor is to half-implement the ordering against
    /// the wrong mechanism before then. There is therefore no ordering test in this bundle and
    /// <c>DeathStateCommitSystem</c>'s stage is untouched. The tombstone governs
    /// <c>Destroy</c>, <c>TryDespawn</c> and session unbind alike today.</para>
    /// </summary>
    public sealed class D25TombstoneToleranceTests
    {
        sealed class NoResolver : IEntityInstanceResolver
        {
            public bool TryResolve(EntityId entity, out IEntityLifecycleInstance instance)
            {
                instance = null;
                return false;
            }
        }

        readonly List<GameObject> _spawned = new List<GameObject>();
        readonly List<(RetiredEntity Victim, DamageInfo Info)> _retiredFeed =
            new List<(RetiredEntity, DamageInfo)>();
        readonly List<Health> _liveFeed = new List<Health>();

        Action<RetiredEntity, DamageInfo> _retiredListener;
        Action<Health, DamageInfo> _liveListener;

        [SetUp]
        public void SetUp()
        {
            HealthTombstones.ResetStatics();
            _retiredFeed.Clear();
            _liveFeed.Clear();

            _retiredListener = (victim, info) => _retiredFeed.Add((victim, info));
            _liveListener = (victim, info) => _liveFeed.Add(victim);
            GameEvents.ObjectDestroyedRetired += _retiredListener;
            GameEvents.ObjectDestroyed += _liveListener;
        }

        [TearDown]
        public void TearDown()
        {
            GameEvents.ObjectDestroyedRetired -= _retiredListener;
            GameEvents.ObjectDestroyed -= _liveListener;
            for (int i = 0; i < _spawned.Count; i++)
                if (_spawned[i] != null) UnityEngine.Object.DestroyImmediate(_spawned[i]);
            _spawned.Clear();
            HealthTombstones.ResetStatics();
        }

        Health NewHealth(string displayName, Team team, HealthCategory category)
        {
            var go = new GameObject(displayName);
            _spawned.Add(go);
            Health health = go.AddComponent<Health>();
            health.displayName = displayName;
            health.team = team;
            health.category = category;
            return health;
        }

        static SimulationEvent Destroyed(ulong victim, ulong attacker, ulong tick) =>
            new SimulationEvent(
                SimulationEventKeys.Create(
                    new EntityId(3UL),
                    new SimTick(tick),
                    new ActionStreamId(SimulationEventStream.ServerAuthoritative, 6UL),
                    0),
                SimulationEventType.ObjectDestroyed,
                SimulationEffectLayer.CommittedEffect,
                SimulationEventPayloads.Encode(
                    new SimulationEventPayloads.ObjectDestroyedPayload(
                        new EntityId(victim), attacker, 1000, 2000, 3000,
                        (byte)DamageType.Explosive, (byte)Team.Beta, false)));

        // ── R27 §4, claim 1: the legitimate death narrates and does NOT latch ─────────────

        /// <summary>
        /// THE B1 DUMMY, EXACTLY. A bound Health is retired (the <c>OnDisable</c> path the dummy
        /// actually took), and only THEN does its own death report reach the drain. Before D-2.5
        /// this returned false and <c>CommitAdapterSystem</c> turned that into a permanent fatal
        /// latch on the simulation host.
        /// </summary>
        [Test]
        public void ADummyDeathWhoseDrainArrivesAfterRemovalNarratesAndDoesNotLatch()
        {
            HealthTombstones.Advance(new SimTick(10UL));
            Health dummy = NewHealth("Static Dummy 1", Team.Beta, HealthCategory.Dummy);
            dummy.BindSimulationEgress(new NullEgress(), 4242UL);

            // The removal, first — this is the ordering R27bis says the tombstone must govern
            // until §2(c) lands at D-3.
            dummy.UnbindSimulationEgress();

            var handler = new ObjectDestroyedCommitHandler(new NoResolver());
            bool applied = handler.TryApply(Destroyed(4242UL, 0UL, 10UL), out string code);

            Assert.That(applied, Is.True,
                "a victim the session KNOWS existed must not latch the host: " + code);
            Assert.That(code, Is.Empty);
            Assert.That(handler.RetiredToleratedCount, Is.EqualTo(1),
                "the tolerance must be COUNTED — a tolerance nobody can count is a catch");

            Assert.That(_retiredFeed.Count, Is.EqualTo(1), "the kill feed must still get a line");
            Assert.That(_liveFeed, Is.Empty, "and it must NOT arrive on the live-victim channel");
        }

        /// <summary>
        /// THE COUNT MUST LEAVE THE PROCESS. D-2.5 registered <c>commit_tolerated</c> and the
        /// <c>commit_victim_retired</c> code that names it as its carrier — and shipped nothing
        /// that emitted either, so across 49 B1 matrix runs the count read 0 and would have read
        /// 0 however many tolerances fired. <c>RetiredToleratedCount</c> alone cannot tell those
        /// two worlds apart; this staged report is what makes the trace able to.
        /// </summary>
        [Test]
        public void ATolerationStagesATakeOnceReportForTheTrace()
        {
            HealthTombstones.Advance(new SimTick(10UL));
            Health dummy = NewHealth("Static Dummy 1", Team.Beta, HealthCategory.Dummy);
            dummy.BindSimulationEgress(new NullEgress(), 4242UL);
            dummy.UnbindSimulationEgress();

            var handler = new ObjectDestroyedCommitHandler(new NoResolver());
            Assert.That(handler.TryApply(Destroyed(4242UL, 0UL, 10UL), out _), Is.True);

            Assert.That(HealthTombstones.PendingReportCount, Is.EqualTo(1));
            Assert.That(HealthTombstones.TryTakeToleratedReport(
                            out ulong entity, out ulong tick), Is.True);
            Assert.That(entity, Is.EqualTo(4242UL), "the report must name the RETIRED victim");
            Assert.That(tick, Is.EqualTo(10UL), "and the tick the event was keyed at");

            Assert.That(HealthTombstones.TryTakeToleratedReport(out _, out _), Is.False,
                        "TAKE-ONCE: a second drain must not re-report the same tolerance, or the "
                        + "trace would count one event twice");
            Assert.That(HealthTombstones.ReportsDroppedCount, Is.Zero);
        }

        /// <summary>
        /// The planted red for the emission: a victim that never existed still latches, and it
        /// must stage NOTHING. A reporter that fired on the refusal path would put a
        /// <c>commit_tolerated</c> line in the trace for an event that was not tolerated — the
        /// count would then measure failures rather than tolerances, which is worse than no count.
        /// </summary>
        [Test]
        public void AFabricatedVictimStagesNoToleranceReport()
        {
            HealthTombstones.Advance(new SimTick(10UL));
            var handler = new ObjectDestroyedCommitHandler(new NoResolver());

            Assert.That(handler.TryApply(Destroyed(999_999UL, 0UL, 10UL), out _), Is.False);

            Assert.That(HealthTombstones.PendingReportCount, Is.Zero);
            Assert.That(HealthTombstones.TryTakeToleratedReport(out _, out _), Is.False);
        }

        /// <summary>
        /// The queue is BOUNDED and refuses the newest rather than growing or evicting silently.
        /// Reaching the bound means nobody is draining — in which case the oldest reports are the
        /// ones a reader can still correlate — and the refusal is counted so the gap is visible.
        /// </summary>
        [Test]
        public void TheToleranceReportQueueIsBoundedAndCountsWhatItRefuses()
        {
            int capacity = HealthTombstones.Capacity;
            for (int i = 1; i <= capacity + 5; i++)
                HealthTombstones.ReportTolerated((ulong)i, 1UL);

            Assert.That(HealthTombstones.PendingReportCount, Is.EqualTo(capacity));
            Assert.That(HealthTombstones.ReportsDroppedCount, Is.EqualTo(5));

            Assert.That(HealthTombstones.TryTakeToleratedReport(out ulong first, out _), Is.True);
            Assert.That(first, Is.EqualTo(1UL), "oldest first — the newest is what was refused");
        }

        /// <summary>
        /// The registered spelling has ONE declaration. <c>registry.py</c> forbids a dot in a
        /// reason code, so R27's <c>commit.victim_retired</c> cannot be registered under that
        /// name (D-2.5 §3 (iv)); a second copy of the underscored spelling anywhere would be the
        /// drift that rename would then miss.
        /// </summary>
        [Test]
        public void TheRetiredReasonCodeMatchesTheRegisteredSpelling()
        {
            Assert.That(HealthTombstones.RetiredReasonCode, Is.EqualTo("commit_victim_retired"));
        }

        /// <summary>
        /// EVERY VICTIM FIELD COMES FROM THE TOMBSTONE, NEVER THE PAYLOAD (R27bis boundary).
        /// The payload here carries <c>Team.Beta</c> as the ATTACKER's team while the victim is
        /// <c>Team.Alpha</c> — so a handler that lifted the victim's team off the wire would
        /// produce Beta, and scoring would credit the wrong side.
        /// </summary>
        [Test]
        public void TheRetiredVictimsFieldsComeFromTheTombstoneAndNotFromTheWire()
        {
            HealthTombstones.Advance(new SimTick(10UL));
            Health turret = NewHealth("Alpha Sentry Turret", Team.Alpha, HealthCategory.BaseObject);
            turret.BindSimulationEgress(new NullEgress(), 77UL);
            turret.UnbindSimulationEgress();

            var handler = new ObjectDestroyedCommitHandler(new NoResolver());
            Assert.That(handler.TryApply(Destroyed(77UL, 0UL, 10UL), out _), Is.True);

            Assert.That(_retiredFeed.Count, Is.EqualTo(1));
            RetiredEntity victim = _retiredFeed[0].Victim;

            Assert.That(victim.Entity, Is.EqualTo(77UL));
            Assert.That(victim.Team, Is.EqualTo(Team.Alpha),
                "the victim's team is the TOMBSTONE's; the payload's team field is the ATTACKER's, " +
                "and R27 §2 rejected putting the victim's own descriptors on the wire");
            Assert.That(victim.Category, Is.EqualTo(HealthCategory.BaseObject),
                "category decides objective credit and exists on no payload");
            Assert.That(victim.DisplayName, Is.EqualTo("Alpha Sentry Turret"));
            Assert.That(_retiredFeed[0].Info.sourceTeam, Is.EqualTo(Team.Beta),
                "the ATTACKER's team still comes from the payload, which is what it describes");
        }

        /// <summary>
        /// The FIRST unbind site, behaviourally.
        /// </summary>
        [Test]
        public void TheEgressUnbindSiteWritesTheTombstone()
        {
            HealthTombstones.Advance(new SimTick(5UL));

            Health viaEgress = NewHealth("A", Team.Alpha, HealthCategory.Dummy);
            viaEgress.BindSimulationEgress(new NullEgress(), 11UL);
            viaEgress.UnbindSimulationEgress();

            Assert.That(
                HealthTombstones.TryFindRetired(11UL, new SimTick(5UL), out RetiredEntity a),
                Is.True, "UnbindSimulationEgress must record");
            Assert.That(a.DisplayName, Is.EqualTo("A"));
            Assert.That(a.Team, Is.EqualTo(Team.Alpha));
            Assert.That(a.Category, Is.EqualTo(HealthCategory.Dummy));
        }

        /// <summary>
        /// The SECOND unbind site — <c>OnDisable</c> — and it is asserted by READING THE SOURCE,
        /// not by driving it.
        ///
        /// <para><b>Why, stated rather than hidden:</b> Unity does not deliver <c>OnEnable</c> or
        /// <c>OnDisable</c> to a plain <c>MonoBehaviour</c> outside play mode, so an EditMode test
        /// that disables a <see cref="Health"/> proves nothing about the site — the first draft of
        /// this test did exactly that and passed for the wrong reason until the suite failed it.
        /// The behavioural half of this claim is the PlayMode/live evidence in the B1 matrix;
        /// this is the cheap structural guardrail that keeps the call from being deleted, the same
        /// device <c>CommandIngressDisciplineTests</c> uses on the RPC body.</para>
        ///
        /// <para>It matters more than the other site: <c>OnDisable</c> is the path the B1 dummy
        /// ACTUALLY took at t = 48.71 s.</para>
        /// </summary>
        [Test]
        public void TheOnDisableUnbindSiteWritesTheTombstone()
        {
            string root = System.IO.Path.GetDirectoryName(Application.dataPath) ?? ".";
            string source = System.IO.File.ReadAllText(
                System.IO.Path.Combine(root, "Assets/Scripts/Runtime/Core/Health.cs"));

            int onDisable = source.IndexOf("void OnDisable()", StringComparison.Ordinal);
            Assert.That(onDisable, Is.GreaterThan(0), "Health.OnDisable is gone");

            int end = source.IndexOf("\n        }", onDisable, StringComparison.Ordinal);
            Assert.That(end, Is.GreaterThan(onDisable), "could not bound OnDisable's body");
            string body = source.Substring(onDisable, end - onDisable);

            Assert.That(body.Contains("RecordTombstone()"), Is.True,
                "OnDisable must write the tombstone — this is the site the B1 dummy went through, " +
                "and without it a despawned victim latches the host (R27 §2(b))");

            int record = body.IndexOf("RecordTombstone()", StringComparison.Ordinal);
            int clear = body.IndexOf("_boundEntity = 0UL", StringComparison.Ordinal);
            Assert.That(clear, Is.GreaterThan(record),
                "the tombstone must be written BEFORE the identity is cleared, or it records nothing");
        }

        // ── R27 §4, claim 2: a fabricated victim STILL latches ────────────────────────────

        /// <summary>
        /// THE LATCH RULE IS UNTOUCHED. An id the session has never seen is refused exactly as
        /// before. This is the assertion that makes the tolerance a scoped tolerance rather than
        /// a catch: R27 §2(b) tolerates "existed and is retired", and a fabricated kill-feed line
        /// is the plausible-result substitution the C2 doctrine forbids.
        /// </summary>
        [Test]
        public void AFabricatedVictimThatNeverExistedStillRaisesVictimUnresolved()
        {
            HealthTombstones.Advance(new SimTick(10UL));
            var handler = new ObjectDestroyedCommitHandler(new NoResolver());

            Assert.That(handler.TryApply(Destroyed(999_999UL, 0UL, 10UL), out string code),
                        Is.False,
                        "an entity the tombstone has NEVER SEEN must still fail closed");
            Assert.That(code, Is.EqualTo("commit.victim_unresolved"));
            Assert.That(handler.RetiredToleratedCount, Is.Zero);
            Assert.That(_retiredFeed, Is.Empty, "and it must narrate NOTHING");
        }

        /// <summary>
        /// The same claim one level up, at the site that actually latches: a refused handler
        /// still throws out of <see cref="CommitAdapterSystem"/>. Without this, a future edit
        /// could soften the adapter and both tests above would still pass.
        /// </summary>
        [Test]
        public void TheCommitAdapterStillLatchesOnAFabricatedVictim()
        {
            HealthTombstones.Advance(new SimTick(10UL));
            var log = new CommittedEventLog();
            var frontier = new ConfirmationFrontier();
            var system = new CommitAdapterSystem(
                log, frontier,
                new ObjectDestroyedCommitHandler(new NoResolver()),
                new PassthroughHandler(SimulationEventType.DamageDealt),
                new PassthroughHandler(SimulationEventType.EntityDespawned),
                new PassthroughHandler(SimulationEventType.ScoreAwarded),
                new PassthroughHandler(SimulationEventType.ObjectiveStateChanged));

            Assert.That(
                log.Record(Destroyed(888_888UL, 0UL, 10UL), new SimTick(10UL),
                           SimulationExecutionMode.Live).Accepted,
                Is.True);

            InvalidOperationException thrown = Assert.Throws<InvalidOperationException>(
                () => system.Tick(Context(new SimTick(10UL), log)),
                "the latch-on-handler-failure rule must be untouched");
            Assert.That(thrown.Message, Is.EqualTo("commit.victim_unresolved"));
        }

        /// <summary>The same adapter, same tick, with a RETIRED victim: no throw at all.</summary>
        [Test]
        public void TheCommitAdapterDoesNotLatchOnARetiredVictim()
        {
            HealthTombstones.Advance(new SimTick(10UL));
            Health dummy = NewHealth("Static Dummy 2", Team.Beta, HealthCategory.Dummy);
            dummy.BindSimulationEgress(new NullEgress(), 5151UL);
            dummy.UnbindSimulationEgress();

            var log = new CommittedEventLog();
            var system = new CommitAdapterSystem(
                log, new ConfirmationFrontier(),
                new ObjectDestroyedCommitHandler(new NoResolver()),
                new PassthroughHandler(SimulationEventType.DamageDealt),
                new PassthroughHandler(SimulationEventType.EntityDespawned),
                new PassthroughHandler(SimulationEventType.ScoreAwarded),
                new PassthroughHandler(SimulationEventType.ObjectiveStateChanged));

            Assert.That(
                log.Record(Destroyed(5151UL, 0UL, 10UL), new SimTick(10UL),
                           SimulationExecutionMode.Live).Accepted,
                Is.True);

            Assert.DoesNotThrow(() => system.Tick(Context(new SimTick(10UL), log)));
            Assert.That(_retiredFeed.Count, Is.EqualTo(1));
        }

        // ── the ring's own bounds ─────────────────────────────────────────────────────────

        /// <summary>
        /// RETENTION IS PINNED TO THE ROLLBACK WINDOW and is not a local literal. A retirement
        /// answers inside the window and is GONE outside it — an event arriving that late is
        /// genuinely unresolvable, and tolerating it would widen the hole R27 §2(b) kept narrow.
        /// </summary>
        [Test]
        public void ARetirementExpiresExactlyAtTheRollbackWindow()
        {
            Assert.That(HealthTombstones.RetentionTicks,
                Is.EqualTo(CommittedEventProtocol.RollbackRetentionTicks));
            Assert.That(HealthTombstones.RetentionTicks,
                Is.EqualTo(SimulationProtocol.MaxRollbackTicks),
                "the pin is the §C2-derived rollback window, not a number declared here");

            int window = HealthTombstones.RetentionTicks;
            HealthTombstones.Advance(new SimTick(100UL));
            HealthTombstones.Record(7UL, Team.Alpha, HealthCategory.Dummy, "D");

            Assert.That(
                HealthTombstones.TryFindRetired(7UL, new SimTick((ulong)(100 + window)), out _),
                Is.True, "inside the window, inclusive");
            Assert.That(
                HealthTombstones.TryFindRetired(7UL, new SimTick((ulong)(100 + window + 1)), out _),
                Is.False, "one tick past it, gone");
        }

        [Test]
        public void TheRingIsBoundedAndARepeatedRetirementDoesNotConsumeASecondSlot()
        {
            HealthTombstones.Advance(new SimTick(1UL));
            for (int i = 1; i <= HealthTombstones.Capacity * 2; i++)
                HealthTombstones.Record((ulong)i, Team.Alpha, HealthCategory.Dummy, "D" + i);

            Assert.That(HealthTombstones.Count, Is.LessThanOrEqualTo(HealthTombstones.Capacity),
                "bounded by construction — nothing a session does can grow it");

            HealthTombstones.ResetStatics();
            HealthTombstones.Advance(new SimTick(1UL));
            HealthTombstones.Record(5UL, Team.Alpha, HealthCategory.Dummy, "first");
            HealthTombstones.Record(5UL, Team.Beta, HealthCategory.BaseObject, "second");

            Assert.That(HealthTombstones.Count, Is.EqualTo(1),
                "an entity that unbinds twice (egress unbind, then OnDisable) must not evict a " +
                "neighbour by occupying two slots");
            Assert.That(HealthTombstones.TryFindRetired(5UL, new SimTick(1UL), out RetiredEntity r),
                        Is.True);
            Assert.That(r.DisplayName, Is.EqualTo("second"), "the later record wins");
        }

        [Test]
        public void ResetStaticsClearsTheRingAcrossPlaySessions()
        {
            HealthTombstones.Advance(new SimTick(3UL));
            HealthTombstones.Record(9UL, Team.Alpha, HealthCategory.Dummy, "D");
            Assert.That(HealthTombstones.Count, Is.EqualTo(1));

            HealthTombstones.ResetStatics();

            Assert.That(HealthTombstones.Count, Is.Zero);
            Assert.That(HealthTombstones.TryFindRetired(9UL, new SimTick(3UL), out _), Is.False,
                "domain reload is disabled on this project, so a retired id from last match " +
                "answering a lookup in this one is exactly the stale-identity failure " +
                "Registries exists to prevent");
        }

        [Test]
        public void AnEntityWithNoIdentityIsNeverRecorded()
        {
            HealthTombstones.Advance(new SimTick(2UL));
            Health unbound = NewHealth("scenery", Team.Neutral, HealthCategory.BaseObject);
            unbound.UnbindSimulationEgress();

            Assert.That(HealthTombstones.Count, Is.Zero);
            Assert.That(HealthTombstones.TryFindRetired(0UL, new SimTick(2UL), out _), Is.False);
        }

        // ── the premise that lets MatchDirector stay out of the retired path ──────────────

        /// <summary>
        /// R27bis asks both kill-feed consumers to handle the retired path. <c>HudScreen</c>
        /// does; <c>MatchDirector</c> deliberately does NOT, and this test pins the fact that
        /// makes that correct rather than convenient.
        ///
        /// <para><b>MatchDirector scores exactly two categories — Player and BaseObject — and
        /// every prefab in both is <c>destroyOnDeath: 0</c>, the disabled-repairable pattern.
        /// They stay in the world at 0 hp, never unbind, and therefore never get a tombstone.</b>
        /// A retired handler there could not be reached by anything, and writing one anyway took
        /// the file from 16 to 18 SIM004 findings and REGRESSED the Roslyn ratchet — a gate a
        /// bundle may not raise.</para>
        ///
        /// <para>IF THIS TEST FAILS, a prefab flipped to <c>destroyOnDeath: 1</c> and objective
        /// credit for it now needs a consumer on the retired channel. That consumer may NOT be a
        /// new static-GameEvents subscription in a simulation-classified file (SIM004: "raise it
        /// on the world instead") — route it through <c>MatchDirector.Core</c> from a
        /// presentation-classified adapter, or reduce the file's existing coupling first.</para>
        /// </summary>
        [Test]
        public void NoScoredCategoryPrefabEverRetires()
        {
            string root = System.IO.Path.GetDirectoryName(Application.dataPath) ?? ".";
            var offenders = new List<string>();

            foreach (string path in System.IO.Directory.GetFiles(
                         System.IO.Path.Combine(root, "Assets/Resources/Prefabs"),
                         "*.prefab", System.IO.SearchOption.AllDirectories))
            {
                string text = System.IO.File.ReadAllText(path);
                int at = 0;
                while (true)
                {
                    int cat = text.IndexOf("  category: ", at, StringComparison.Ordinal);
                    if (cat < 0) break;
                    at = cat + 12;
                    int eol = text.IndexOf('\n', at);
                    if (eol < 0) break;
                    if (!int.TryParse(text.Substring(at, eol - at).Trim(), out int category)) continue;

                    // 0 = Player, 1 = BaseObject — the two MatchDirector scores.
                    if (category != 0 && category != 1) continue;

                    int destroy = text.IndexOf("destroyOnDeath: ", eol, StringComparison.Ordinal);
                    if (destroy < 0) continue;
                    if (destroy - eol > 400) continue;   // a different component's block
                    if (text[destroy + 16] == '1')
                        offenders.Add(System.IO.Path.GetFileName(path) + " (category " + category + ")");
                }
            }

            Assert.That(offenders, Is.Empty,
                "a scored category now despawns on death, so its objective credit needs a " +
                "consumer on the retired channel — and that consumer may not be a new static " +
                "GameEvents subscription in MatchDirector (SIM004 ratchet). Offenders: " +
                string.Join(", ", offenders));
        }

        // ── harness ───────────────────────────────────────────────────────────────────────

        sealed class PassthroughHandler : ICommittedEventHandler
        {
            public PassthroughHandler(ushort eventType) => EventType = eventType;
            public ushort EventType { get; }
            public bool IsReady => true;
            public bool TryApply(in SimulationEvent simulationEvent, out string rejectionCode)
            {
                rejectionCode = string.Empty;
                return true;
            }
        }

        /// <summary>An egress that binds and reports nothing. The tests are about identity.</summary>
        sealed class NullEgress : ISimulationDamageEgress
        {
            public bool IsOpen => false;
            public SimTick ExecutingTick => default;
            public bool CanEmit => false;
            // D-3 M4: false, so a Health bound to this fake keeps the ungoverned immediate
            // removal. These tests are about identity, and nothing here executes despawns.
            public bool DefersDespawn => false;
            public bool TryEmitDamageDealt(EntityId victim, Vector3 hitPoint, float amount, bool lethal) => false;
            public bool TryEmitObjectDestroyed(EntityId victim, EntityId attacker, in DamageInfo info) => false;
            public void BindHealth(EntityId entity, Health health) { }
            public void UnbindHealth(Health health) { }
        }

        sealed class NoopWorld : ISimWorldQuery
        {
            public SimQueryResult Raycast(in SimRaycastQuery q, SimQueryHit[] r) => new SimQueryResult(0, false);
            public SimQueryResult SphereCast(in SimSphereCastQuery q, SimQueryHit[] r) => new SimQueryResult(0, false);
            public SimQueryResult OverlapSphere(in SimOverlapSphereQuery q, SimQueryHit[] r) => new SimQueryResult(0, false);
        }

        sealed class NoopLifecycle : IEntityLifecycle
        {
            public EntityLifecycleResult Apply(in EntityLifecycleRequest request) =>
                new EntityLifecycleResult(false, false, request.Entity, "test.noop");
        }

        sealed class NoopMutations : ISimMutationSink
        {
            public void ComponentMutated(EntityId entity, ComponentTypeId component) { }
        }

        sealed class NoopDiagnostics : ISimDiagnostics
        {
            public void Counter(ushort metricId, long delta) { }
            public void Trace(ushort traceId, EntityId entity, long value) { }
        }

        static SimContext Context(SimTick tick, CommittedEventLog log)
        {
            var config = new SimulationConfig(
                SimulationProtocol.Version,
                SimulationProtocol.AuthoritativeTickRate,
                SimulationProtocol.MovementSubsteps,
                7UL, default, 1);
            return new SimContext(
                new SimTime(tick, config.TickRate, config.MovementSubsteps),
                SimStage.CommitConfirmedEffects,
                SimulationAuthority.Server,
                SimulationExecutionMode.Live,
                new DeterministicRngStreams(config.MatchSeed),
                new NoopWorld(), new NoopLifecycle(), new NoopMutations(),
                new SimulationEventRouter(log),
                config, new NoopDiagnostics());
        }
    }
}
