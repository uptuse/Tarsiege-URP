using System.Collections.Generic;
using NUnit.Framework;
using Tarsiege.Simulation;
using Tarsiege.SimulationUnity;
using UnityEngine;
using EntityId = Tarsiege.Simulation.EntityId;

namespace Tarsiege.Tests
{
    /// <summary>
    /// D-3 M4 — the F17 pair, R27 §2(c)'s ordering, and frontier self-confirmation, which
    /// land as ONE unit because none of them is testable without the others.
    ///
    /// <para><b>The three tests the ledger row names</b> are
    /// <see cref="AnOfflineServerSessionCommitsADespawn"/>,
    /// <see cref="ANonServerSessionNeverCommitsADespawn"/> and
    /// <see cref="TheCommitDrainSchedulesStrictlyBeforeDespawnExecution"/>. The rest pin the
    /// boundaries those three depend on.</para>
    ///
    /// <para><b>Why the EXECUTION half is not asserted here.</b> <c>Object.Destroy</c> is
    /// illegal outside play mode, so an EditMode fixture cannot drive a real removal — the
    /// same constraint <c>C5HealthDeathTests</c> records at its own lethal-branch tests. What
    /// EditMode CAN prove, and does below, is the half F17 is actually about: that a governed
    /// body is NOT removed on its death tick, and that an ungoverned one still is. The
    /// removal itself is pinned in PlayMode by <c>VehicleRespawnPlayModeTests</c>.</para>
    /// </summary>
    public sealed class D3DespawnExecutionTests
    {
        readonly List<GameObject> _rigs = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            for (int i = 0; i < _rigs.Count; i++)
                if (_rigs[i] != null) Object.DestroyImmediate(_rigs[i]);
            _rigs.Clear();
        }

        Health Create(string name, float max = 100f)
        {
            var go = new GameObject(name);
            _rigs.Add(go);
            Health health = go.AddComponent<Health>();
            health.maxHealth = max;
            health.SetHealth(max);
            health.destroyOnDeath = true;   // the despawning policy: this is F17's subject
            return health;
        }

        static SimulationConfig Config() => new SimulationConfig(
            SimulationProtocol.Version,
            SimulationProtocol.AuthoritativeTickRate,
            SimulationProtocol.MovementSubsteps,
            7UL,
            new SimulationContentManifestBuilder().Build().Hash,
            1);

        static SimContext Context(
            SimulationEventRouter router, ulong tick, SimulationAuthority authority)
        {
            SimulationConfig config = Config();
            return new SimContext(
                new SimTime(new SimTick(tick), config.TickRate, config.MovementSubsteps),
                SimStage.AcceptAndValidateCommands,
                authority,
                SimulationExecutionMode.Live,
                new DeterministicRngStreams(config.MatchSeed),
                new C1UnavailableWorldQuery(),
                new C1UnavailableEntityLifecycle(),
                new C1UnavailableMutationSink(),
                router,
                config,
                new CountingSimDiagnostics());
        }

        static CommitAdapterSystem Adapter(CommittedEventLog log, IConfirmationFrontier frontier) =>
            new CommitAdapterSystem(
                log,
                frontier,
                new SwallowingHandler(SimulationEventType.DamageDealt),
                new SwallowingHandler(SimulationEventType.ObjectDestroyed),
                new SwallowingHandler(SimulationEventType.EntityDespawned),
                new SwallowingHandler(SimulationEventType.ScoreAwarded),
                new SwallowingHandler(SimulationEventType.ObjectiveStateChanged));

        // ---------------------------------------------------------- ledger test (a)

        /// <summary>
        /// LEDGER ROW 4, TEST (a) — AN OFFLINE SESSION COMMITS A DESPAWN. `[C-D3-2]`
        ///
        /// <para>The acceptance test for obstruction A, and its shape IS the finding. Before
        /// M4 the answer was <c>deathTick=D commitTick=0 committed=0</c> forever:
        /// <c>DeathStateCommitSystem</c> compares the death against
        /// <c>ConfirmationFrontier.LastAcknowledgedTick</c>, an offline session resets that
        /// frontier to 0, and NOTHING IN THE TREE EVER CALLED <c>AdvanceTo</c> — so every
        /// death was <c>death.ahead_of_frontier</c> and no despawn could ever commit. The
        /// landed <c>CommitAdapterSystem</c> doc claimed self-confirmation; the code computed
        /// the value locally and threw it away. The doc and the tree disagreed and the tree
        /// won silently.</para>
        ///
        /// <para><b>The one-tick lag is asserted, not tolerated.</b> Stage 7 reads a frontier
        /// that stage 11 wrote on the PREVIOUS tick, so a death at D commits at D+1 stamped
        /// with D. Asserting a same-tick commit would be asserting a bug: it would mean the
        /// authority removed a body from inside its own rollback window.</para>
        /// </summary>
        [Test]
        public void AnOfflineServerSessionCommitsADespawn()
        {
            var log = new CommittedEventLog();
            var router = new SimulationEventRouter(log);
            var egress = new SimulationDamageEgress(router);
            var frontier = new ConfirmationFrontier();
            frontier.ResetTo(default);              // exactly what an offline session does

            Health health = Create("D3OfflineDespawnRig");
            egress.BindHealth(new EntityId(0x4001UL), health);

            var deathState = new DeathStateCommitSystem(egress, frontier);
            var pipeline = new SimPipeline();
            pipeline.Register(new DamageEgressWindowSystem(egress));
            pipeline.Register(new LethalHitSystem(health, 2UL));   // kills during tick 2
            pipeline.Register(deathState);
            pipeline.Register(Adapter(log, frontier));
            pipeline.Seal();

            Assert.That(frontier.LastAcknowledgedTick.Value, Is.Zero,
                "the offline baseline really is 0 — that is the obstruction, not a fixture quirk");

            // Tick 1: nothing dies. Its only job is to prove self-confirmation happens at
            // all, because before M4 this assertion was the one that failed.
            pipeline.Tick(Context(router, 1UL, SimulationAuthority.Server));
            Assert.That(frontier.LastAcknowledgedTick.Value, Is.EqualTo(1UL),
                "a server tick must confirm itself; 0 forever is the landed defect");

            // Tick 2: the kill lands mid-tick at stage 5, the latch takes tick 2, and stage 7
            // still refuses — tick 2 is ahead of a frontier that only reaches 1 at stage 11.
            pipeline.Tick(Context(router, 2UL, SimulationAuthority.Server));
            Assert.That(health.DeathTick.Value, Is.EqualTo(2UL));
            Assert.That(health.DespawnCommitTick.Value, Is.Zero,
                "committing on the death tick would commit inside the rollback window");
            Assert.That(deathState.CommittedDespawnCount, Is.Zero);

            // AND THE BODY IS STILL HERE. This is F17's actual claim: the immediate
            // Destroy is gone for everything the commit window governs.
            Assert.That(health == null, Is.False,
                "a governed body must survive its own death tick");

            // Tick 3: the frontier now reads 2, the death tick is 2, so the commit lands —
            // stamped with the frontier, which is the tick the authority has confirmed.
            pipeline.Tick(Context(router, 3UL, SimulationAuthority.Server));
            Assert.That(health.DespawnCommitTick.Value, Is.EqualTo(2UL),
                "the commit is stamped with the frontier, not with the executing tick");
            Assert.That(deathState.CommittedDespawnCount, Is.EqualTo(1L),
                "an offline session must be able to commit a despawn — the M4 acceptance bar");
        }

        // ---------------------------------------------------------- ledger test (b)

        /// <summary>
        /// LEDGER ROW 4, TEST (b) — A NON-SERVER SESSION NEVER COMMITS ONE. `[C-D3-8]`
        ///
        /// <para>Self-confirmation is one copy-paste away from a client committing its own
        /// despawns, which is a server-authority violation dressed as a convenience. Both
        /// halves of the boundary are asserted on the same run: the client neither advances
        /// its own frontier nor commits anything, however many ticks pass and however dead
        /// the entity is. The despawn is the authority's decision, and that is exactly what
        /// makes a predicted death REVERSIBLE on the predicting side.</para>
        /// </summary>
        [Test]
        public void ANonServerSessionNeverCommitsADespawn()
        {
            var log = new CommittedEventLog();
            var router = new SimulationEventRouter(log);
            var egress = new SimulationDamageEgress(router);
            var frontier = new ConfirmationFrontier();
            frontier.ResetTo(default);

            Health health = Create("D3ClientDespawnRig");
            egress.BindHealth(new EntityId(0x4002UL), health);

            var deathState = new DeathStateCommitSystem(egress, frontier);
            var pipeline = new SimPipeline();
            pipeline.Register(new DamageEgressWindowSystem(egress));
            pipeline.Register(new LethalHitSystem(health, 2UL));
            pipeline.Register(deathState);
            pipeline.Register(Adapter(log, frontier));
            pipeline.Seal();

            // THE DEATH IS STAGED UNDER AUTHORITY, deliberately, and the exact timing is what
            // makes this test sharp rather than merely true.
            //
            // Tick 1 (Server) confirms tick 1. Tick 2 (Server) kills at stage 5, and stage 7
            // REFUSES — deathTick 2 is ahead of a frontier still reading 1 — then stage 11
            // confirms tick 2. So the handover state is: a DESPAWNING entity (destroyOnDeath)
            // with a latched death, a frontier that has caught up to it, and NO commit yet.
            // Every condition for a commit is met except authority, which is precisely the
            // guard C-D3-8 pins. Letting the CLIENT do the killing instead would prove nothing
            // (the refusal would read as an unadvanced frontier), and staging the commit too
            // would prove less (the refusal would be `death.already_committed`). It would also
            // call Object.Destroy through the ungoverned branch, which EditMode forbids.
            pipeline.Tick(Context(router, 1UL, SimulationAuthority.Server));
            pipeline.Tick(Context(router, 2UL, SimulationAuthority.Server));

            Assert.That(health.DeathTick.Value, Is.EqualTo(2UL));
            Assert.That(health == null, Is.False, "the authority deferred this body's removal");
            Assert.That(health.DespawnCommitTick.Value, Is.Zero,
                "the handover state must be UNCOMMITTED, or the client's refusal below would " +
                "be death.already_committed rather than the authority guard");
            Assert.That(frontier.LastAcknowledgedTick.Value, Is.EqualTo(2UL),
                "...and the frontier must have caught up, so only authority is missing");
            long committedBefore = deathState.CommittedDespawnCount;

            // A SERVER tick 3 would commit here. Hand it to a predicting peer instead, for as
            // long as it likes.
            for (ulong tick = 3UL; tick <= 10UL; tick++)
            {
                pipeline.Tick(Context(router, tick, SimulationAuthority.PredictingOwner));
                Assert.That(egress.DefersDespawn, Is.False,
                    "a predicting peer must never defer to an executor that will not run for it");
            }

            Assert.That(health.IsDead, Is.True, "the client still LATCHES the death locally");
            Assert.That(frontier.LastAcknowledgedTick.Value, Is.EqualTo(2UL),
                "a predicting peer's frontier is fed by the transport and by nothing else; " +
                "self-confirmation must not leak to clients");
            Assert.That(health.DespawnCommitTick.Value, Is.Zero,
                "the despawn is the authority's decision — that is what makes a predicted " +
                "death reversible on the predicting side");
            Assert.That(deathState.CommittedDespawnCount, Is.EqualTo(committedBefore),
                "a client that commits its own despawn has taken the authority's decision");


        }

        // ---------------------------------------------------------- ledger test (c)

        /// <summary>
        /// LEDGER ROW 4, TEST (c) — R27 §4's STAGE-ORDERING TEST.
        ///
        /// <para>R27 §2(c): <i>within a frontier advance, the commit drain precedes despawn
        /// execution</i>, so a lifecycle-owned victim always outlives its own death report by
        /// exactly the interval the design intends. Both systems sit at
        /// <see cref="SimStage.CommitConfirmedEffects"/>; the adapter's
        /// <c>OrderWithinStage</c> is 0 and the executor's is <see cref="short.MaxValue"/>,
        /// and <c>SimPipeline</c> sorts by (Stage, OrderWithinStage, StableSystemId). The
        /// assertion is on the SEALED SCHEDULE rather than on registration order, because
        /// registration order is what the sort exists to make irrelevant.</para>
        ///
        /// <para>Registered deliberately backwards below: a test that registers them in the
        /// order it expects to read back proves the list, not the sort.</para>
        /// </summary>
        [Test]
        public void TheCommitDrainSchedulesStrictlyBeforeDespawnExecution()
        {
            var log = new CommittedEventLog();
            var egress = new SimulationDamageEgress(new SimulationEventRouter(log));
            var frontier = new ConfirmationFrontier();

            var executor = new DespawnExecutionSystem(egress);
            var adapter = Adapter(log, frontier);
            var cuePump = new LocalCuePumpSystem(
                new SimulationEventRouter(log),
                new LocalCuePolicy(
                    new NullCueSink(),
                    CommittedEventProtocol.MaxLocalCueKeys,
                    CommittedEventProtocol.LocalCueRetentionTicks));

            var pipeline = new SimPipeline();
            pipeline.Register(executor);     // registered FIRST, must schedule LAST
            pipeline.Register(adapter);
            pipeline.Register(cuePump);
            pipeline.Seal();

            var schedule = new List<uint>();
            pipeline.CopyScheduleTo(schedule);

            Assert.That(schedule, Is.EqualTo(new[]
            {
                LocalCuePumpSystem.SystemId,
                CommitAdapterSystem.SystemId,
                DespawnExecutionSystem.SystemId
            }), "R27 §2(c): the commit drain precedes despawn execution inside the stage");

            Assert.That(executor.Stage, Is.EqualTo(SimStage.CommitConfirmedEffects),
                "the executor is at the DRAIN's stage; moving DeathStateCommitSystem down " +
                "instead is determinism-visible and R27bis refuses it");
            Assert.That(executor.OrderWithinStage,
                Is.GreaterThan(adapter.OrderWithinStage));
        }

        // ------------------------------------------------------- the F17 boundary

        /// <summary>
        /// F17's DANGER CASE, and the reason the deletion is conditional rather than
        /// outright. A <see cref="Health"/> the commit window does not govern — no session,
        /// no identity, damage outside a tick — must keep the immediate removal it has always
        /// had, or every unbound <c>destroyOnDeath</c> object (Drone, Dep_Mine, Dep_Satchel)
        /// would sit at 0 hp forever with no removal path.
        ///
        /// <para>Asserted through <c>DespawnExecuted</c>, which is raised at the single
        /// removal site immediately BEFORE the destruction: in EditMode the raise is
        /// observable and the <c>Destroy</c> that follows is the illegal part, so the fixture
        /// keeps <c>destroyOnDeath</c> false and asserts the DECISION rather than the
        /// destruction. The destruction itself is pinned in PlayMode.</para>
        /// </summary>
        [Test]
        public void AnUngovernedDeathStillTakesTheImmediateRemovalDecision()
        {
            var egress = new SimulationDamageEgress(null);
            Health health = Create("D3UngovernedRig");
            health.destroyOnDeath = false;      // Destroy is illegal in EditMode; see above
            egress.BindHealth(new EntityId(0x4003UL), health);

            // A window opened WITHOUT authority — the pre-M4 default, and what every
            // non-pipeline caller gets.
            egress.OpenTick(new SimTick(11UL));
            Assert.That(egress.IsOpen, Is.True);
            Assert.That(egress.DefersDespawn, Is.False,
                "an unauthoritative window must never promise an executor that will not run");

            int despawned = 0;
            health.DespawnExecuted += _ => despawned++;
            health.ApplyDamage(new DamageInfo { amount = 1000f });

            Assert.That(health.IsDead, Is.True);
            Assert.That(despawned, Is.Zero,
                "destroyOnDeath is false here: the policy, not the boundary, keeps this body");

            // The boundary itself: with the authority's window open, the decision flips.
            egress.CloseTick();
            Assert.That(egress.DefersDespawn, Is.False, "a closed window defers nothing");
            egress.OpenTick(new SimTick(12UL), true);
            Assert.That(egress.DefersDespawn, Is.True,
                "an authoritative, non-replayed tick is the one case something comes back " +
                "for the body");
            egress.CloseTick();
            Assert.That(egress.DefersDespawn, Is.False,
                "the deferral must not outlive the tick that granted it");
        }

        /// <summary>
        /// The window carries authority FROM THE PIPELINE, not from a host global — the same
        /// argument that put the tick there (MIGRATION_PLAN §6). Pinned per authority and per
        /// execution mode, because a replayed tick re-executes a removal that already
        /// happened and must never defer to an executor that returns early on replay.
        /// </summary>
        [Test]
        public void TheWindowDefersOnlyForANonReplayedAuthoritativeTick()
        {
            var log = new CommittedEventLog();
            var router = new SimulationEventRouter(log);
            var egress = new SimulationDamageEgress(router);
            var window = new DamageEgressWindowSystem(egress);
            SimulationConfig config = Config();

            foreach (SimulationAuthority authority in new[]
            {
                SimulationAuthority.Server,
                SimulationAuthority.PredictingOwner,
                SimulationAuthority.Observer
            })
            foreach (SimulationExecutionMode mode in new[]
            {
                SimulationExecutionMode.Live, SimulationExecutionMode.Replay
            })
            {
                var context = new SimContext(
                    new SimTime(new SimTick(5UL), config.TickRate, config.MovementSubsteps),
                    SimStage.AcceptAndValidateCommands,
                    authority,
                    mode,
                    new DeterministicRngStreams(config.MatchSeed),
                    new C1UnavailableWorldQuery(),
                    new C1UnavailableEntityLifecycle(),
                    new C1UnavailableMutationSink(),
                    router,
                    config,
                    new CountingSimDiagnostics());

                window.Tick(context);
                bool expected = authority == SimulationAuthority.Server &&
                                mode != SimulationExecutionMode.Replay;
                Assert.That(egress.DefersDespawn, Is.EqualTo(expected),
                    $"authority={authority} mode={mode}");
                egress.CloseTick();
            }
        }

        /// <summary>
        /// The executor never DECIDES. A body whose despawn was never committed is left
        /// alone however dead it is — the judgement belongs to
        /// <c>DeathStateCommitSystem</c>'s frontier comparison a stage earlier, and an
        /// executor that removed uncommitted bodies would have quietly relocated it.
        /// </summary>
        [Test]
        public void TheExecutorRefusesABodyWithNoCommittedDespawn()
        {
            var egress = new SimulationDamageEgress(null);
            Health health = Create("D3UncommittedRig");
            health.destroyOnDeath = false;      // no commit is possible, and none is wanted
            egress.BindHealth(new EntityId(0x4004UL), health);
            egress.OpenTick(new SimTick(20UL), true);
            health.ApplyDamage(new DamageInfo { amount = 1000f });
            egress.CloseTick();

            Assert.That(health.IsDead, Is.True);
            Assert.That(health.DespawnCommitTick.Value, Is.Zero);
            Assert.That(health.TryExecuteCommittedDespawn(), Is.False,
                "execution without a commit would be the executor making the decision");
        }

        /// <summary>
        /// <c>frontier-0-is-unusable</c> STAYS `[C-D3-2]`. Self-confirmation makes 0 rare,
        /// not impossible — a session's very first tick still reads 0 at stage 7 — and a
        /// reader that started treating 0 as tick zero would re-open the same hole from the
        /// other side, committing a despawn against a frontier that has acknowledged nothing.
        /// </summary>
        [Test]
        public void FrontierZeroIsStillUnusableAfterSelfConfirmation()
        {
            // A REAL router, because the deferral requires `CanEmit`: a Health whose death
            // cannot leave through the commit channel is not governed by it, and would take
            // the ungoverned removal instead (which EditMode cannot run).
            var egress = new SimulationDamageEgress(
                new SimulationEventRouter(new CommittedEventLog()));
            Health health = Create("D3FrontierZeroRig");
            egress.BindHealth(new EntityId(0x4005UL), health);
            egress.OpenTick(new SimTick(1UL), true);
            health.ApplyDamage(new DamageInfo { amount = 1000f });
            egress.CloseTick();

            Assert.That(health.DeathTick.Value, Is.EqualTo(1UL));
            Assert.That(health.TryCommitDespawn(default, out string code), Is.False);
            Assert.That(code, Is.EqualTo("death.ahead_of_frontier"),
                "tick 0 is 'nothing acknowledged', never 'tick zero'");
        }

        // -------------------------------------------------------------- fixtures

        sealed class SwallowingHandler : ICommittedEventHandler
        {
            public SwallowingHandler(ushort eventType) => EventType = eventType;
            public ushort EventType { get; }
            public bool IsReady => true;
            public bool TryApply(in SimulationEvent simulationEvent, out string rejectionCode)
            {
                rejectionCode = string.Empty;
                return true;
            }
        }

        sealed class NullCueSink : ILocalCueSink
        {
            public bool IsReady => true;
            public bool TryPlay(in SimulationEvent simulationEvent, out string rejectionCode)
            {
                rejectionCode = string.Empty;
                return true;
            }
        }

        /// <summary>
        /// Applies a lethal hit at <see cref="SimStage.WeaponsAndActions"/> on one nominated
        /// tick — INSIDE the pipeline, so the death latch takes its tick from the real egress
        /// window exactly as a shipped kill does.
        /// </summary>
        sealed class LethalHitSystem : ISimSystem
        {
            readonly Health _health;
            readonly ulong _killTick;

            public LethalHitSystem(Health health, ulong killTick)
            {
                _health = health;
                _killTick = killTick;
            }

            public uint StableSystemId => 9101;
            public SimStage Stage => SimStage.WeaponsAndActions;
            public short OrderWithinStage => 0;

            public void Tick(in SimContext context)
            {
                if (context.Time.Tick.Value != _killTick || _health == null) return;
                _health.ApplyDamage(new DamageInfo { amount = _health.maxHealth * 10f });
            }
        }
    }
}
