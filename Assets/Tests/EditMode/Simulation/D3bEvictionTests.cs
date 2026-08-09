using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using Tarsiege.Simulation;
using Tarsiege.SimulationUnity;
using UnityEngine;
using EntityId = Tarsiege.Simulation.EntityId;

namespace Tarsiege.Tests.Simulation
{
    /// <summary>
    /// D-3b M5 — <b>THE EVICTION GENERALIZATION</b> (OQ-7 / R27 §3), the half that is a
    /// DECISION and therefore belongs in EditMode.
    ///
    /// <para><b>What M5 lands, in one sentence:</b> a predicting owner's rollback now calls
    /// <c>CommittedEventLog.EvictPendingAfter</c> with the plan's own restore tick, and the
    /// client's tombstone window is re-derived against the correction envelope instead of the
    /// rollback depth — both against the SAME ledger, which is R27 §3's whole discipline.</para>
    ///
    /// <para><b>Why the replay WALK is not here.</b> A <c>PlayerMotor</c> built in edit mode has
    /// never run <c>Awake</c>, so <c>PlayerMotor.Tick</c> cannot be called — the constraint M3
    /// measured and <c>D3bSequenceAddressingTests</c> restates. Every case below therefore
    /// reaches the eviction call through the RESTORE-WITH-ZERO-REPLAY arm (the planner's rung 5:
    /// a correction addressing the newest retained tick still restores, and
    /// <c>OwnerPredictionController</c> passes it <c>correctionTick</c> as the restore tick
    /// rather than declining — escalate, never strand). That is a real call with a real value;
    /// what it cannot exercise is a rollback with ticks to re-run, which is
    /// <c>D3bEvictionPlayModeTests</c> on a real motor and a real ramp.</para>
    ///
    /// <para><b>The eviction is measured on the log, not on a counter.</b>
    /// <c>OwnerPredictionController.EvictedPendingEventCount</c> is asserted too, but every
    /// claim that matters — pending dropped, key released, ready untouched, re-record promotes —
    /// is read off the <c>CommittedEventLog</c> itself, because a counter agreeing with itself
    /// is not evidence that anything was evicted.</para>
    ///
    /// <para>Zero protocol atoms: nothing under <c>Assets/Scripts/Simulation/</c> is modified by
    /// this milestone, and the two consts this file reads
    /// (<c>CommittedEventProtocol.RollbackRetentionTicks</c>,
    /// <c>SimulationProtocol.MaxRollbackTicks</c>) are read, never moved — the D-3b ledger names
    /// retuning either of them as row 5's trap.</para>
    /// </summary>
    public sealed class D3bEvictionTests
    {
        readonly List<GameObject> _spawned = new List<GameObject>();

        [SetUp]
        public void SetUp() => HealthTombstones.ResetStatics();

        [TearDown]
        public void TearDown()
        {
            // The window selection is process-wide static state and domain reload is disabled on
            // this project, so a client window leaking out of this fixture would change what a
            // later test measures. Reset on the way out as well as the way in.
            HealthTombstones.ResetStatics();
            for (int i = 0; i < _spawned.Count; i++)
                if (_spawned[i] != null) UnityEngine.Object.DestroyImmediate(_spawned[i]);
            _spawned.Clear();
        }

        // ------------------------------------------------------------------ fixture

        const uint FirstTick = 1u;
        const uint LastDrivenTick = 6u;
        const uint ReconcileTick = LastDrivenTick + 1u;

        /// <summary>
        /// The newest tick the history holds AT THE MOMENT THE CORRECTION IS CONSUMED. The
        /// controller appends the outcome of tick T at the top of tick T+1 and does so BEFORE it
        /// consumes the depth-1 slot, so driving 1..<see cref="LastDrivenTick"/> and then
        /// ticking <see cref="ReconcileTick"/> leaves the reconciliation looking at a history
        /// whose newest entry is <see cref="LastDrivenTick"/> — not one less, which is what it
        /// holds in between.
        /// </summary>
        const uint NewestRetained = LastDrivenTick;

        static CorrectionThresholds Thresholds() =>
            new CorrectionThresholds(0.10f, 2.0f, 0.50f, 20f, 8, 2.0f);

        static SimulationConfig Config() => new SimulationConfig(
            SimulationProtocol.Version,
            SimulationProtocol.AuthoritativeTickRate,
            SimulationProtocol.MovementSubsteps,
            1337UL,
            new SimulationContentManifestBuilder().Build().Hash,
            1);

        /// <summary>
        /// A predicting-owner context whose event sink is whatever the case is about. Passing
        /// the session's <see cref="SimulationEventRouter"/> here is not a test hook: it is
        /// exactly what <c>SimulationHostBootstrap.BindSessionCore</c> installs on the context
        /// factory for a session that carries events, and passing
        /// <c>C1UnavailableEventSink</c> is exactly what it installs for one that does not.
        /// </summary>
        static SimContext Context(ulong tick, ISimEventSink events)
        {
            SimulationConfig config = Config();
            return new SimContext(
                new SimTime(new SimTick(tick), config.TickRate, config.MovementSubsteps),
                SimStage.AcceptAndValidateCommands,
                SimulationAuthority.PredictingOwner,
                SimulationExecutionMode.Prediction,
                new DeterministicRngStreams(config.MatchSeed),
                new C1UnavailableWorldQuery(),
                new C1UnavailableEntityLifecycle(),
                new C1UnavailableMutationSink(),
                events,
                config,
                new RuntimeSimDiagnostics("d3b-m5", 0));
        }

        PlayerAvatar BuildOwner()
        {
            var go = new GameObject("D3bM5Owner");
            _spawned.Add(go);
            PlayerMotor motor = go.AddComponent<PlayerMotor>();
            PlayerAvatar avatar = go.AddComponent<PlayerAvatar>();
            avatar.motor = motor;                      // Awake does not run in edit mode
            return avatar;
        }

        static OwnerPredictionController Bind(PlayerAvatar avatar)
        {
            var controller = new OwnerPredictionController(
                SimulationHostBootstrap.OwnerPredictionSystemId);
            controller.BindOwner(avatar, Thresholds(), 0);
            return controller;
        }

        static PlayerCommand Command(uint tick, ushort sequence) =>
            new PlayerCommand(tick, sequence, 0, 100, 0, 0, CommandButton.None, 0);

        static PlayerMovementState StateAt(float z) => new PlayerMovementState
        {
            Position = new SimVec3(0f, 0f, z),
            PreviousPosition = new SimVec3(0f, 0f, z),
            Velocity = new SimVec3(0f, 0f, 0f),
            Acceleration = new SimVec3(0f, 0f, 0f),
            SimulationTick = 0,
            DiveRamp = 0f,
            GroundExemptTimer = 0f,
            SkiExitTimer = 0f,
            ReattachTimer = 0f,
            LastLandingQuality = 0f,
            WasGrounded = false,
            Skiing = false,
            Jetting = false,
            Diving = false,
            Attached = false
        };

        /// <summary>
        /// Drive local ticks <see cref="FirstTick"/>..<see cref="LastDrivenTick"/>, one command
        /// and one distinct outcome each, so the history holds
        /// <see cref="FirstTick"/>..<see cref="NewestRetained"/> keyed by sequence == tick.
        /// </summary>
        static void Drive(
            OwnerPredictionController controller, PlayerAvatar avatar, ISimEventSink events)
        {
            for (uint tick = FirstTick; tick <= LastDrivenTick; tick++)
            {
                controller.SubmitCommand(Command(tick, unchecked((ushort)tick)));
                controller.Tick(Context(tick, events));
                avatar.motor.RestoreSimulationState(StateAt(tick));
            }
        }

        /// <summary>
        /// Deliver a correction addressing <see cref="NewestRetained"/> whose state is 0.5 m off
        /// the prediction — outside the soft band (0.10 m) and inside the hard one (2.0 m), so
        /// the ladder asks for a restore and the planner has nothing to replay. That is the
        /// zero-replay restore arm, and it is the only arm this fixture can reach.
        /// </summary>
        static void ReconcileAtNewest(
            OwnerPredictionController controller, ISimEventSink events)
        {
            controller.EnqueueCorrection(
                new OwnerCorrection(
                    5100u, unchecked((ushort)NewestRetained), StateAt(NewestRetained + 0.5f)));
            controller.SubmitCommand(Command(ReconcileTick, unchecked((ushort)NewestRetained)));
            controller.Tick(Context(ReconcileTick, events));
        }

        static SimulationEvent Death(ulong source, ulong tick) =>
            new SimulationEvent(
                SimulationEventKeys.Create(
                    new EntityId(source),
                    new SimTick(tick),
                    SimulationEventStream.ServerAuthoritative,
                    tick,
                    0),
                SimulationEventType.ObjectDestroyed,
                SimulationEffectLayer.CommittedEffect,
                new byte[] { 1, 2, 3, 4 });

        static void RecordPending(CommittedEventLog log, SimulationEvent e) =>
            Assert.That(
                log.Record(e, new SimTick(ReconcileTick), SimulationExecutionMode.Live).Accepted,
                Is.True,
                "the fixture must really have queued this event, or the assertion is vacuous");

        // ---------------------------------------------------------------- the call itself

        /// <summary>
        /// OQ-7's identity, now with the call attached to it: the value handed to
        /// <c>EvictPendingAfter</c> is the plan's own <c>RestoreTick</c> — the same one
        /// <see cref="OwnerPredictionController.TryGetLastRestoreTick"/> reports — and it is
        /// never computed a second time on the way to the log.
        /// </summary>
        [Test]
        public void EvictionUsesThePlansRestoreTickAndComputesItOnce()
        {
            var log = new CommittedEventLog();
            var router = new SimulationEventRouter(log);
            PlayerAvatar avatar = BuildOwner();
            OwnerPredictionController controller = Bind(avatar);

            Drive(controller, avatar, router);
            Assert.That(controller.History.NewestTick, Is.EqualTo(LastDrivenTick - 1u),
                "the fixture must really have flushed ticks into the history, or nothing below " +
                "is measured; the last driven tick joins it at the top of the reconcile tick");

            // One death on each side of the restore tick, and one on it.
            RecordPending(log, Death(401UL, NewestRetained - 1u));
            RecordPending(log, Death(402UL, NewestRetained));
            RecordPending(log, Death(403UL, NewestRetained + 1u));
            Assert.That(log.PendingCount, Is.EqualTo(3));
            int keysBefore = log.RetainedKeyCount;

            ReconcileAtNewest(controller, router);

            Assert.That(controller.TryGetLastRestoreTick(out uint restoreTick), Is.True,
                "the zero-replay arm must still RESTORE — escalate, never strand");
            Assert.That(restoreTick, Is.EqualTo(NewestRetained));
            Assert.That(controller.Counters.HardSnaps, Is.Zero,
                "a snap would have taken the other arm and this test would measure nothing");

            Assert.That(controller.EvictedPendingEventCount, Is.EqualTo(1));
            Assert.That(log.PendingCount, Is.EqualTo(2),
                "exactly the one event STRICTLY after the plan's restore tick");
            Assert.That(log.RetainedKeyCount, Is.EqualTo(keysBefore - 1),
                "the KEY must go with the event, not only the queue entry");
        }

        /// <summary>
        /// STRICTLY after. An event keyed AT the restore tick was caused by a tick the rollback
        /// KEEPS, so evicting it would drop a death that really happened — the over-eviction
        /// failure <c>EVICTION_NOTE.md</c> calls the worse of the two.
        /// </summary>
        [Test]
        public void EventsAtOrBeforeTheRestoreTickAreUntouched()
        {
            var log = new CommittedEventLog();
            var router = new SimulationEventRouter(log);
            PlayerAvatar avatar = BuildOwner();
            OwnerPredictionController controller = Bind(avatar);

            Drive(controller, avatar, router);

            SimulationEvent older = Death(501UL, NewestRetained - 2u);
            SimulationEvent atRestore = Death(502UL, NewestRetained);
            SimulationEvent after = Death(503UL, NewestRetained + 1u);
            foreach (SimulationEvent e in new[] { older, atRestore, after }) RecordPending(log, e);

            ReconcileAtNewest(controller, router);

            log.AdvanceFrontier(new SimTick(ReconcileTick + 1u));
            log.Promote();

            var drained = new List<SimulationEventKey>();
            while (log.TryDequeueCommitted(out SimulationEvent e)) drained.Add(e.Key);

            Assert.That(drained.Contains(older.Key), Is.True,
                "a death before the restore tick is not affected by the rollback at all");
            Assert.That(drained.Contains(atRestore.Key), Is.True,
                "and neither is the one caused by the tick the rollback KEEPS");
            Assert.That(drained.Contains(after.Key), Is.False,
                "only the rolled-back one is dropped");
        }

        /// <summary>
        /// Ready events are untouched. A promoted event is at or behind the frontier and a
        /// rollback never targets a tick before the frontier, so this is defensive in the same
        /// sense <c>DPreCommittedEventEvictionTests</c> means it — but a rollback that
        /// un-committed history would be <c>ResetToBaseline</c>'s job wearing eviction's name,
        /// and the fixture is arranged so a naive sweep of everything after the restore tick
        /// would visibly fail.
        /// </summary>
        [Test]
        public void ReadyEventsAreUntouched()
        {
            var log = new CommittedEventLog();
            var router = new SimulationEventRouter(log);
            PlayerAvatar avatar = BuildOwner();
            OwnerPredictionController controller = Bind(avatar);

            Drive(controller, avatar, router);

            SimulationEvent promoted = Death(601UL, NewestRetained + 1u);
            RecordPending(log, promoted);
            log.AdvanceFrontier(new SimTick(NewestRetained + 1u));
            log.Promote();
            Assert.That(log.ReadyCount, Is.EqualTo(1),
                "it must be READY before this test means anything");
            Assert.That(log.PendingCount, Is.Zero);

            ReconcileAtNewest(controller, router);

            Assert.That(controller.EvictedPendingEventCount, Is.Zero,
                "a READY event is committed history: eviction is about what is PENDING");
            Assert.That(log.ReadyCount, Is.EqualTo(1));
            Assert.That(log.TryDequeueCommitted(out SimulationEvent drained), Is.True);
            Assert.That(drained.Key, Is.EqualTo(promoted.Key));
        }

        /// <summary>
        /// <b>THE ASSERTION THAT FAILS AGAINST THE NAIVE IMPLEMENTATION</b>, restated at the
        /// call site rather than at the log's API. Dropping the pending event and leaving its
        /// dedup key registered makes the corrected replay's re-recorded event look like a
        /// retransmission: suppressed as a duplicate, never promoted. The mispredicted line
        /// would be "fixed" by silencing the real one — no error, no counter, one missing kill.
        /// </summary>
        [Test]
        public void ALegitimatelyReRecordedEventStillPromotes()
        {
            var log = new CommittedEventLog();
            var router = new SimulationEventRouter(log);
            PlayerAvatar avatar = BuildOwner();
            OwnerPredictionController controller = Bind(avatar);

            Drive(controller, avatar, router);

            SimulationEvent death = Death(701UL, NewestRetained + 1u);
            RecordPending(log, death);

            ReconcileAtNewest(controller, router);
            Assert.That(controller.EvictedPendingEventCount, Is.EqualTo(1));
            Assert.That(log.PendingCount, Is.Zero);

            // The corrected re-simulation produces the SAME event: same key, same type, same
            // payload. It must be accepted, not suppressed.
            CommittedEventOutcome again = log.Record(
                death, new SimTick(ReconcileTick), SimulationExecutionMode.Live);

            Assert.That(again.Decision, Is.Not.EqualTo(CommittedEventDecision.DuplicateSuppressed),
                "the evicted key was not released, so the corrected re-record was silenced");
            Assert.That(again.Accepted, Is.True, again.Code);

            log.AdvanceFrontier(new SimTick(ReconcileTick + 1u));
            log.Promote();
            Assert.That(log.TryDequeueCommitted(out SimulationEvent drained), Is.True);
            Assert.That(drained.Key, Is.EqualTo(death.Key));
            Assert.That(log.TryDequeueCommitted(out _), Is.False, "exactly once, not twice");
        }

        // ---------------------------------------------------------------- the honest no-op

        /// <summary>
        /// <b>THE SEAM IS A DOCUMENTED NO-OP TODAY AND SAYS SO IN A MEASUREMENT.</b> No shipping
        /// session that predicts composes a <c>CommittedEventLog</c>: M2 deliberately omitted the
        /// C4 event block from <c>InstallPredictingOwner</c> and M5 does NOT add one — composing
        /// an event block on a client so the call has something to reach would be exactly the
        /// false feature M2 refused. A client therefore ticks with the
        /// <c>C1UnavailableEventSink</c> placeholder, which THROWS on first use (§C9
        /// fail-closed), and the eviction path must resolve it by TYPE rather than by calling it.
        /// </summary>
        [Test]
        public void ASessionWithNoEventLogEvictsNothingAndDoesNotThrow()
        {
            var sink = new C1UnavailableEventSink();
            PlayerAvatar avatar = BuildOwner();
            OwnerPredictionController controller = Bind(avatar);

            Drive(controller, avatar, sink);
            ReconcileAtNewest(controller, sink);

            Assert.That(controller.TryGetLastRestoreTick(out uint restoreTick), Is.True,
                "the correction must still have been applied — the missing log is not an excuse " +
                "to skip the restore");
            Assert.That(restoreTick, Is.EqualTo(NewestRetained));
            Assert.That(controller.EvictedPendingEventCount, Is.Zero,
                "nothing to evict from, counted honestly as zero rather than assumed");
        }

        // ---------------------------------------------------------------- R27 §3: ONE ledger

        /// <summary>
        /// <b>R27 §3's one-ledger discipline, pinned structurally.</b> The controller reads the
        /// SESSION'S event sink off the <c>SimContext</c> it is already ticking with; it accepts
        /// no log from anybody, because a constructor parameter or a <c>BindEventLog</c> setter
        /// is precisely the door a parallel ledger walks through — and
        /// <c>EVICTION_NOTE.md</c> rejects a parallel ledger on sight.
        ///
        /// <para>Both halves are asserted: that no injection surface exists, and that the log
        /// actually evicted from is the one on the context rather than any other.</para>
        /// </summary>
        [Test]
        public void TheEvictionArgumentComesFromTheSessionsOwnLedgerAndNoOther()
        {
            const BindingFlags All =
                BindingFlags.Public | BindingFlags.NonPublic |
                BindingFlags.Instance | BindingFlags.Static;

            foreach (ConstructorInfo ctor in typeof(OwnerPredictionController).GetConstructors(All))
                foreach (ParameterInfo parameter in ctor.GetParameters())
                    Assert.That(parameter.ParameterType, Is.Not.EqualTo(typeof(CommittedEventLog)),
                        "a log handed in at construction is a log that can differ from the " +
                        "session's — R27 §3 allows exactly one ledger");

            foreach (MethodInfo method in typeof(OwnerPredictionController).GetMethods(All))
            {
                if (method.DeclaringType != typeof(OwnerPredictionController)) continue;
                foreach (ParameterInfo parameter in method.GetParameters())
                    Assert.That(parameter.ParameterType, Is.Not.EqualTo(typeof(CommittedEventLog)),
                        method.Name + " accepts a CommittedEventLog: that is an injection seam " +
                        "for a second ledger, which R27 §3 forbids");
            }

            // And the behavioural half: a second, unrelated log must be untouched.
            var sessionLog = new CommittedEventLog();
            var otherLog = new CommittedEventLog();
            var router = new SimulationEventRouter(sessionLog);
            PlayerAvatar avatar = BuildOwner();
            OwnerPredictionController controller = Bind(avatar);

            Drive(controller, avatar, router);
            RecordPending(sessionLog, Death(801UL, NewestRetained + 1u));
            Assert.That(
                otherLog.Record(
                    Death(802UL, NewestRetained + 1u),
                    new SimTick(ReconcileTick),
                    SimulationExecutionMode.Live).Accepted,
                Is.True);

            ReconcileAtNewest(controller, router);

            Assert.That(sessionLog.PendingCount, Is.Zero, "the session's ledger was evicted from");
            Assert.That(otherLog.PendingCount, Is.EqualTo(1),
                "and nothing else was — there is no way to reach a second one");
        }

        // ---------------------------------------------------------------- OQ-B7's pin

        /// <summary>
        /// <b>OQ-B7 — THE SINGLE-PREDICTOR ASSUMPTION UNSCOPED EVICTION RESTS ON.</b>
        ///
        /// <para>The frontier review ruled session-scoped eviction CORRECT <i>while exactly one
        /// entity predicts</i>: on a predicting client every pending event in a rolled-back
        /// range is owner-sourced, so session-scope and owner-scope coincide. A per-entity index
        /// was refused — it is a scoping change to landed C4 structure and a design act rather
        /// than a D-3b edit. This test is the pin the ruling asks for, and its message carries
        /// the re-review trigger: <b>any second predicted entity, INCLUDING PREDICTED
        /// PROJECTILES, reopens OQ-B7 before it lands.</b></para>
        ///
        /// <para>The assumption is asserted where it actually lives — in the controller's
        /// binding, which holds ONE avatar and replaces rather than accumulates — and the
        /// consequence is asserted too: a non-owner entity's pending event IS evicted today.
        /// Making that visible is the point; an assumption asserted only in prose is one a later
        /// bundle can violate without noticing.</para>
        /// </summary>
        [Test]
        public void TheSingleOwnerAssumptionThatMakesUnscopedEvictionCorrectIsPinned()
        {
            const BindingFlags Fields =
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

            int avatarFields = 0;
            foreach (FieldInfo field in typeof(OwnerPredictionController).GetFields(Fields))
            {
                if (field.FieldType == typeof(PlayerAvatar)) avatarFields++;

                bool avatarCollection =
                    (field.FieldType.IsArray &&
                     field.FieldType.GetElementType() == typeof(PlayerAvatar)) ||
                    (field.FieldType.IsGenericType &&
                     System.Array.IndexOf(
                         field.FieldType.GetGenericArguments(), typeof(PlayerAvatar)) >= 0);
                Assert.That(avatarCollection, Is.False,
                    field.Name + " holds a COLLECTION of predicted avatars: a session that " +
                    "predicts more than one entity is outside OQ-B7's ruling");
            }

            Assert.That(avatarFields, Is.EqualTo(1),
                "exactly one bound avatar — see OQ-B7. RE-REVIEW TRIGGER: any second predicted " +
                "entity, including predicted projectiles, reopens whether unscoped eviction is " +
                "still correct, BEFORE it lands");

            PlayerAvatar first = BuildOwner();
            PlayerAvatar second = BuildOwner();
            OwnerPredictionController controller = Bind(first);
            controller.BindOwner(second, Thresholds(), 0);

            Assert.That(controller.IsBoundTo(first), Is.False,
                "BindOwner REPLACES; a controller that accumulated owners would predict two " +
                "entities and invalidate the ruling");
            Assert.That(controller.IsBoundTo(second), Is.True);

            // The consequence, stated rather than hidden: eviction is session-scoped, so a
            // pending event sourced by an entity that is NOT the owner is dropped too. That is
            // correct only because nothing else on this peer predicts.
            var log = new CommittedEventLog();
            var router = new SimulationEventRouter(log);
            PlayerAvatar soleOwner = BuildOwner();
            OwnerPredictionController owner = Bind(soleOwner);
            Drive(owner, soleOwner, router);
            RecordPending(log, Death(999UL, NewestRetained + 1u));   // not the owner's entity

            ReconcileAtNewest(owner, router);

            Assert.That(owner.EvictedPendingEventCount, Is.EqualTo(1),
                "session-scoped by design (OQ-B7): correct while exactly one entity predicts, " +
                "and a stop the moment a second one does");
        }

        // ---------------------------------------------------------------- the widening seam

        /// <summary>
        /// The restore tick is a <c>uint</c> (the truncated local sim tick) and
        /// <c>SimTick.Value</c> is a <c>ulong</c>: an implicit cast is right for the first 2³²
        /// ticks and silently wrong afterwards. The widening reconstructs the high bits from the
        /// tick being executed, and the wrap case is the one that cannot be reasoned about after
        /// the fact.
        /// </summary>
        [Test]
        public void TheRestoreTickWidensAgainstTheCurrentTickAndHandlesTheWrap()
        {
            const ulong Lap = 1UL << 32;

            // Ordinary case, first lap.
            Assert.That(
                OwnerPredictionController.WidenRestoreTick(40u, new SimTick(45UL)).Value,
                Is.EqualTo(40UL));

            // Second lap, no wrap between the two: the high bits come from the current tick,
            // which a bare cast would have thrown away.
            Assert.That(
                OwnerPredictionController.WidenRestoreTick(1000u, new SimTick(Lap + 1005UL)).Value,
                Is.EqualTo(Lap + 1000UL),
                "a bare (ulong) cast would answer 1000 — an eviction 4.29 billion ticks in the " +
                "past, which drops nothing and lets the phantom promote");

            // ACROSS the wrap: the current tick is just past the boundary and the restore tick
            // is a few ticks behind it, in the previous lap.
            Assert.That(
                OwnerPredictionController.WidenRestoreTick(
                    unchecked((uint)(Lap - 2UL)), new SimTick(Lap + 3UL)).Value,
                Is.EqualTo(Lap - 2UL),
                "five ticks back across the boundary, not four billion forward");

            // The one-lap guard: inside the first lap there is no previous lap to borrow from,
            // so the value is left in the FUTURE, where the strictly-after filter evicts LESS.
            // Under-evicting risks a phantom line; over-evicting silences a real death, and
            // EVICTION_NOTE.md is explicit that the second is worse.
            Assert.That(
                OwnerPredictionController.WidenRestoreTick(4_000_000_000u, new SimTick(7UL)).Value,
                Is.EqualTo(4_000_000_000UL),
                "no underflow into a huge tick, and the safe direction when it is wrong");
        }

        // ---------------------------------------------------------------- OQ-B8's window

        /// <summary>
        /// <b>THE SERVER'S WINDOW IS UNCHANGED</b>, and this test exists because M5's easiest
        /// wrong move was to widen <c>RollbackRetentionTicks</c> instead — which is a protocol
        /// atom (the A2-006 surface prints const VALUES), a §C2 timebase change, and the D-3b
        /// ledger's named trap for row 5, in that order.
        /// </summary>
        [Test]
        public void TheServerRetentionWindowIsUnchanged()
        {
            Assert.That(CommittedEventProtocol.RollbackRetentionTicks, Is.EqualTo(16),
                "the const itself must not have moved");
            Assert.That(
                (int)CommittedEventProtocol.RollbackRetentionTicks,
                Is.EqualTo(SimulationProtocol.MaxRollbackTicks),
                "and it is still the §C2 rollback window, not a second copy of it");

            Assert.That(HealthTombstones.RetentionTicks,
                Is.EqualTo(CommittedEventProtocol.RollbackRetentionTicks),
                "an unbound process keeps the authority's window — the fail-safe default");

            HealthTombstones.BindSessionAuthority(SimulationAuthority.Server);
            Assert.That(HealthTombstones.RetentionTicks,
                Is.EqualTo(CommittedEventProtocol.RollbackRetentionTicks));
            Assert.That(HealthTombstones.ServerRetentionTicks,
                Is.EqualTo(CommittedEventProtocol.RollbackRetentionTicks));

            // The behaviour, not just the number: on the authority a retirement one tick past
            // the rollback window is GONE, exactly as it was before M5.
            HealthTombstones.Advance(new SimTick(100UL));
            HealthTombstones.Record(4242UL, Team.Beta, HealthCategory.Dummy, "Static Dummy 1");

            Assert.That(
                HealthTombstones.TryFindRetired(
                    4242UL, new SimTick(100UL + 16UL), out RetiredEntity _),
                Is.True, "inside the authority's window it still answers");
            Assert.That(
                HealthTombstones.TryFindRetired(
                    4242UL, new SimTick(100UL + 17UL), out RetiredEntity _),
                Is.False, "and one tick past it, it does not — unchanged by M5");
        }

        /// <summary>
        /// <b>OQ-B8 — THE CLIENT'S WINDOW SPANS THE CORRECTION ENVELOPE.</b>
        ///
        /// <para>On the authority "could an event still be in flight" and "how long must the
        /// identity survive" are the same question, so the rollback window answers both. On a
        /// predicting client the frontier lags by a round trip and they come apart: an event
        /// about a retired entity can arrive an RTT AFTER the rollback window has closed, and
        /// the retirement it needs would already be gone — which is the fatal latch R27 §2(b)
        /// exists to make survivable.</para>
        ///
        /// <para>The ruled window is 2 × the rollback window: depth (16) plus the ~9–10-tick RTT
        /// allowance the <c>impaired-150</c> envelope bounds, rounded to the doubling. <b>This
        /// test pins the ARITHMETIC, not the literal 32</b> — so a retune of
        /// <c>RollbackRetentionTicks</c> moves the client window with it rather than silently
        /// diverging, which is the entire reason the value composes instead of being
        /// declared.</para>
        /// </summary>
        [Test]
        public void TheClientRetentionWindowSpansTheCorrectionEnvelope()
        {
            HealthTombstones.BindSessionAuthority(SimulationAuthority.PredictingOwner);

            Assert.That(HealthTombstones.RetentionTicks,
                Is.EqualTo(2 * CommittedEventProtocol.RollbackRetentionTicks),
                "the derivation, not the literal: rollback depth + the RTT allowance, rounded " +
                "to the doubling (OQ-B8, PROVISIONAL-OVERPROVISIONED — M6 measures, a later " +
                "bundle re-pins)");
            Assert.That(HealthTombstones.RetentionTicks, Is.EqualTo(32),
                "and the ruled value today, so a re-pin is a visible change rather than a drift");
            Assert.That(HealthTombstones.RetentionTicks,
                Is.GreaterThan(HealthTombstones.ServerRetentionTicks),
                "the whole point of the generalization: the client's window is the longer one");

            Assert.That(HealthTombstones.Capacity,
                Is.EqualTo(
                    HealthTombstones.RetentionTicks *
                    CommittedEventProtocol.MaxCommittedEventsPerTick),
                "the ring must be sized to the window it answers for, or the longer window " +
                "would silently hold fewer retirements than it promises");

            // THE DISCRIMINATING MEASUREMENT: a retirement that the AUTHORITY's window would
            // have dropped is still answerable on a client, across the whole rollback depth plus
            // the RTT allowance. Against the un-generalized 16 this fails.
            HealthTombstones.Advance(new SimTick(200UL));
            HealthTombstones.Record(7777UL, Team.Alpha, HealthCategory.Player, "Predicted Owner");

            ulong pastTheServerWindow =
                200UL + (ulong)CommittedEventProtocol.RollbackRetentionTicks + 10UL;
            Assert.That(
                HealthTombstones.TryFindRetired(
                    7777UL, new SimTick(pastTheServerWindow), out RetiredEntity retired),
                Is.True,
                "an event arriving a round trip after the rollback window closed must still " +
                "resolve its victim, or the client latches on the legitimate case");
            Assert.That(retired.Entity, Is.EqualTo(7777UL));

            Assert.That(
                HealthTombstones.TryFindRetired(
                    7777UL,
                    new SimTick(200UL + (ulong)HealthTombstones.RetentionTicks + 1UL),
                    out RetiredEntity _),
                Is.False,
                "and the window is still BOUNDED — an over-provisioned window is not an " +
                "unbounded one");
        }

        /// <summary>
        /// The window is selected from the session's own authority at bind, never set at a use
        /// site: a settable "retention ticks" knob would be a second place the window is decided
        /// and a way for it to disagree with the authority that justifies it. The mapping is
        /// total and fails closed onto the authority's window, the same shape
        /// <c>SandboxSimulationSessionInstaller.AuthorityForRole</c> has.
        /// </summary>
        [Test]
        public void TheRetentionWindowIsSelectedByAuthorityAndNeverSetDirectly()
        {
            foreach (PropertyInfo property in typeof(HealthTombstones).GetProperties(
                         BindingFlags.Public | BindingFlags.Static))
            {
                if (!property.Name.Contains("Retention")) continue;
                Assert.That(property.CanWrite, Is.False,
                    property.Name + " is settable: the window must follow the authority, not a " +
                    "caller's opinion of it");
            }

            HealthTombstones.BindSessionAuthority(SimulationAuthority.PredictingOwner);
            Assert.That(HealthTombstones.RetentionTicks,
                Is.EqualTo(HealthTombstones.PredictingOwnerRetentionTicks));

            HealthTombstones.BindSessionAuthority(SimulationAuthority.Server);
            Assert.That(HealthTombstones.RetentionTicks,
                Is.EqualTo(HealthTombstones.ServerRetentionTicks),
                "a session in the same process must not inherit the previous session's window");
        }
    }
}
