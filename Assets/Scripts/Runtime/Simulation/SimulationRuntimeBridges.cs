using System;
using System.Collections.Generic;
using Tarsiege.Simulation;

using EntityId = Tarsiege.Simulation.EntityId;
using Tarsiege.SimulationUnity;
using UnityEngine;

namespace Tarsiege
{
    public sealed class UnityFrameClock : ISimFrameClock
    {
        public double ElapsedSeconds => Time.deltaTime;
    }

    public sealed class RuntimeSimDiagnostics : ISimDiagnostics
    {
        [SimField(SimFieldClass.Presentation)]
        readonly Dictionary<ushort, long> _counters = new Dictionary<ushort, long>();
        [SimField(SimFieldClass.SimConfig)]
        readonly string _reporterName;
        [SimField(SimFieldClass.SimConfig)]
        readonly int _reporterInstanceId;

        public long TraceCount { get; private set; }

        public RuntimeSimDiagnostics(string reporterName, int reporterInstanceId)
        {
            _reporterName = reporterName ?? string.Empty;
            _reporterInstanceId = reporterInstanceId;
        }

        public void Counter(ushort metricId, long delta)
        {
            _counters.TryGetValue(metricId, out long current);
            _counters[metricId] = current + delta;

            if (metricId == SimMetrics.TickOverrunBacklogTicks && delta > 0L)
                SimulationDiagnostics.ReportTickOverrun(
                    delta > int.MaxValue ? int.MaxValue : (int)delta,
                    _reporterInstanceId,
                    _reporterName);
        }

        public void Trace(ushort traceId, EntityId entity, long value) => TraceCount++;

        public long Total(ushort metricId)
        {
            _counters.TryGetValue(metricId, out long current);
            return current;
        }
    }

    public sealed class PlayerMotorMovementActor : ISimMovementActor
    {
        [SimField(SimFieldClass.SimConfig)]
        readonly PlayerMotor _motor;
        [SimField(SimFieldClass.TickScratch)]
        bool _tickOpen;
        [SimField(SimFieldClass.SimConfig)]
        readonly EntityId _entity;

        public EntityId Entity => _entity;
        public PlayerMotor Motor => _motor;

        public bool IsTickOpen => _tickOpen;
        public bool IsAlive => _motor != null;
        public bool IsActive =>
            _motor != null &&
            _motor.isActiveAndEnabled &&
            _motor.DrivenExternally &&
            _motor.armor != null;

        public PlayerMotorMovementActor(EntityId entity, PlayerMotor motor)
        {
            _entity = entity;
            _motor = motor != null ? motor : throw new ArgumentNullException(nameof(motor));
        }

        public void BeginTick()
        {
            if (_tickOpen)
                throw new InvalidOperationException("The motor tick bracket is already open.");
            _motor.BeginExternalTick();
            _tickOpen = true;
        }
        public void AdvanceSubstep(float deltaSeconds)
        {
            if (!_tickOpen)
                throw new InvalidOperationException("A motor substep ran outside its tick bracket.");
            _motor.Tick(deltaSeconds);
        }
        public void EndTick()
        {
            if (!_tickOpen)
                throw new InvalidOperationException("The motor tick bracket is not open.");
            try
            {
                _motor.EndExternalTick();
            }
            finally
            {
                _tickOpen = false;
            }
        }
        public void ApplyRenderAlpha(float alpha) => _motor.ApplyExternalRenderAlpha(alpha);
    }

    public sealed class PlayerMotorActorSet : ISimMovementActorSet, ISimRenderInterpolator
    {
        [SimField(SimFieldClass.SimState)]
        readonly List<PlayerMotorMovementActor> _actors =
            new List<PlayerMotorMovementActor>(16);

        public int Count => _actors.Count;
        public ISimMovementActor Actor(int index) => _actors[index];

        public bool Contains(PlayerMotor motor)
        {
            for (int i = 0; i < _actors.Count; i++)
                if (ReferenceEquals(_actors[i].Motor, motor)) return true;
            return false;
        }

        /// <summary>
        /// Whether the movement stage would tick this motor at the next tick boundary.
        /// "Registered" and "ticked" are different claims — an actor can sit in the set
        /// with <see cref="ISimMovementActor.IsActive"/> false and be silently skipped,
        /// which is indistinguishable from a dropped command unless something can ask.
        /// </summary>
        public bool IsActive(PlayerMotor motor)
        {
            for (int i = 0; i < _actors.Count; i++)
                if (ReferenceEquals(_actors[i].Motor, motor)) return _actors[i].IsActive;
            return false;
        }

        public bool Add(EntityId entity, PlayerMotor motor)
        {
            if (motor == null) throw new ArgumentNullException(nameof(motor));
            if (Contains(motor)) return false;

            for (int i = 0; i < _actors.Count; i++)
                if (_actors[i].Entity.Value == entity.Value) return false;

            var actor = new PlayerMotorMovementActor(entity, motor);
            int insertAt = _actors.Count;
            for (int i = 0; i < _actors.Count; i++)
            {
                if (_actors[i].Entity.Value <= entity.Value) continue;
                insertAt = i;
                break;
            }

            _actors.Insert(insertAt, actor);
            motor.DrivenExternally = true;
            return true;
        }

        public bool Remove(PlayerMotor motor)
        {
            for (int i = 0; i < _actors.Count; i++)
            {
                if (!ReferenceEquals(_actors[i].Motor, motor)) continue;
                _actors.RemoveAt(i);
                if (motor != null) motor.DrivenExternally = false;
                return true;
            }
            return false;
        }

        public int PruneDestroyed()
        {
            int removed = 0;
            for (int i = _actors.Count - 1; i >= 0; i--)
            {
                if (_actors[i].IsAlive) continue;
                _actors.RemoveAt(i);
                removed++;
            }
            return removed;
        }

        public void ReleaseAll()
        {
            for (int i = 0; i < _actors.Count; i++)
            {
                PlayerMotor motor = _actors[i].Motor;
                if (motor != null) motor.DrivenExternally = false;
            }
            _actors.Clear();
        }

        public void ApplyRenderAlpha(float alpha)
        {
            for (int i = 0; i < _actors.Count; i++)
                _actors[i].ApplyRenderAlpha(alpha);
        }
    }

    public sealed class PlayerAvatarCommandApplier : ISimCommandApplier
    {
        [SimField(SimFieldClass.SimState)]
        readonly List<ulong> _entities = new List<ulong>(16);
        [SimField(SimFieldClass.SimState)]
        readonly List<PlayerAvatar> _avatars = new List<PlayerAvatar>(16);
        /// <summary>
        /// Entities whose route was DELIBERATELY removed (a player disconnected, an
        /// avatar despawned). Bounded and ordered oldest-first.
        /// </summary>
        [SimField(SimFieldClass.SimState)]
        readonly List<ulong> _retiredEntities = new List<ulong>(MaxRetiredEntities);

        // ── D-2: the MISSING-command seam. One resolver per registered entity, index-parallel
        //    with _entities/_avatars, so it is bounded by REGISTRATION and cannot be grown by
        //    anything a client sends. _appliedThisTick is the drain's own record of who was
        //    served, reset at BeginApplyTick and read at EndApplyTick.
        [SimField(SimFieldClass.SimState)]
        readonly List<MissingCommandResolver> _resolvers = new List<MissingCommandResolver>(16);

        // ── D-3b M4: the sequence the owner correction reports, per entity.
        //
        //    THE SEAM WAS VERIFIED RATHER THAN ASSUMED, and the verification moved it.
        //    BUNDLE_PLAN §3.4 named `NetworkPlayerOwnership._lastServerCommandSequence` as the
        //    source for OwnerCorrection.LastAcceptedSequence. That field is the NEWEST sequence
        //    the ingress ACCEPTED, which under §C2 redundancy and a FutureTicks=12 acceptance
        //    window runs ahead of the command actually applied at the tick being published —
        //    typically by several sequences, and never behind. The consumer compares it against
        //    the sequence the owner recorded FOR THAT TICK
        //    (OwnerPredictionController.Reconcile: `_history.TryGetSequence(correctionTick,
        //    out recorded) && recorded == correction.LastAcceptedSequence`), so publishing the
        //    newest-accepted value would report a mismatch on essentially every correction and
        //    drive the ladder's rung 3 into a permanent hard snap.
        //
        //    DESIGN §C15's wording is the binding one — "the last accepted command sequence, so
        //    the client knows exactly what to replay from" — and "what to replay from" is a
        //    per-tick pairing. This list is that pairing: the sequence of the command APPLIED at
        //    the last tick this entity was served.
        //
        //    A MISSING TICK DOES NOT MOVE IT. EndApplyTick serves a fill, and a fill carries the
        //    last accepted sequence by construction (see its own note on why a fill is never
        //    offered to the validator). So a held tick reports the same sequence as the tick it
        //    holds, which is exactly what the owner recorded for it.
        [SimField(SimFieldClass.SimState)]
        readonly List<ushort> _lastAppliedSequence = new List<ushort>(16);
        [SimField(SimFieldClass.SimState)]
        readonly List<bool> _hasAppliedSequence = new List<bool>(16);

        // ── v13: THE ACTION-EDGE LATCH. One previous LEVEL sample per registered entity,
        //    index-parallel with _entities, so the press edge is `current & ~previous` — the same
        //    arithmetic ButtonEdges states and WeaponController.SetFireHeld already performs for
        //    fire. It lives here rather than on the avatar because this is the only object that
        //    sees CONSECUTIVE authoritative levels: the drain applies at most one command per
        //    entity per tick, and EndApplyTick supplies a fill for every tick it did not.
        //
        //    IT IS UPDATED ON BOTH PATHS — applied command and missing-command fill — and that
        //    is what makes the toggle safe rather than merely usually-safe. Both fill arms are
        //    monotone with respect to the previous level (HoldLastInput repeats it exactly;
        //    ZeroInput releases every action bit), so a fill can only ever produce a RELEASE
        //    edge, never a press. Edges are therefore derived only on the applied path, and the
        //    fill path records the level so the NEXT real command's edge is computed against
        //    what the simulation actually ran, not against a level six ticks stale.
        [SimField(SimFieldClass.SimState)]
        readonly List<CommandButton> _lastActionLevels = new List<CommandButton>(16);
        [SimField(SimFieldClass.TickScratch)]
        readonly List<bool> _appliedThisTick = new List<bool>(16);
        [SimField(SimFieldClass.Presentation)]
        readonly List<bool> _pendingReport = new List<bool>(16);
        [SimField(SimFieldClass.Presentation)]
        readonly List<MissingCommandPolicy> _pendingArm = new List<MissingCommandPolicy>(16);
        [SimField(SimFieldClass.Presentation)]
        readonly List<uint> _pendingTick = new List<uint>(16);
        [SimField(SimFieldClass.SimState)]
        bool _tickOpen;
        [SimField(SimFieldClass.SimConfig)]
        MissingCommandPolicy _policy = MissingCommandPolicy.HoldLastInput;
        [SimField(SimFieldClass.SimConfig)]
        byte _maxHeldRepeatTicks = DefaultMaxHeldRepeatTicks;
        [SimField(SimFieldClass.Presentation)]
        long _missingCommandCount;
        [SimField(SimFieldClass.Presentation)]
        long _heldFillCount;
        [SimField(SimFieldClass.Presentation)]
        long _zeroFillCount;

        /// <summary>
        /// §C16's bounded hold, in ticks — Q4's interim value, PROPOSED-UNMEASURED and settled
        /// from the run-length distribution <c>command_missing</c> now carries. A private const
        /// in the RUNTIME assembly, deliberately: the same literal in
        /// <c>Assets/Scripts/Simulation</c> would be an A2-006 surface atom, so re-tuning a
        /// tuning value would cost a protocol version.
        /// </summary>
        const byte DefaultMaxHeldRepeatTicks = 6;

        [SimField(SimFieldClass.Presentation)]
        long _unroutedCommandCount;
        [SimField(SimFieldClass.Presentation)]
        long _retiredCommandCount;
        [SimField(SimFieldClass.Presentation)]
        long _appliedCommandCount;
        [SimField(SimFieldClass.Presentation)]
        long _appliedWeaponSlotCount;
        [SimField(SimFieldClass.Presentation)]
        long _refusedWeaponSlotCount;
        [SimField(SimFieldClass.Presentation)]
        long _packEdgeCount;
        [SimField(SimFieldClass.Presentation)]
        long _grenadeEdgeCount;
        [SimField(SimFieldClass.Presentation)]
        long _mineEdgeCount;
        [SimField(SimFieldClass.Presentation)]
        long _interactEdgeCount;

        /// <summary>
        /// How many retirements are remembered. A command already in the queue when its
        /// owner disconnects has at most a queue's worth of ticks to arrive, so this only
        /// has to outlive the in-flight window, not the match.
        /// </summary>
        const int MaxRetiredEntities = 64;

        public long UnroutedCommandCount => _unroutedCommandCount;

        /// <summary>
        /// Commands that actually reached an avatar's input seam. The queue's
        /// "accepted" counter proves only that a command was admitted; this is the
        /// only counter that proves the applier ran. The two disagreeing is exactly
        /// the failure mode that cost a session to diagnose (2026-08-06).
        /// </summary>
        public long AppliedCommandCount => _appliedCommandCount;

        /// <summary>
        /// Commands dropped because their owner had already left. Not failures — the
        /// count exists so "players are disconnecting constantly" is visible rather than
        /// silent.
        /// </summary>
        public long RetiredCommandCount => _retiredCommandCount;

        /// <summary>Weapon-switch intents the authority honoured. The live half of D-1's
        /// round-trip claim: the client asked for a slot and the server took it.</summary>
        public long AppliedWeaponSlotCount => _appliedWeaponSlotCount;

        /// <summary>Weapon-switch intents the authority REFUSED — a slot outside this player's
        /// kit. Counted rather than thrown: the wire field is bounded by MaxWeaponSlot and the
        /// kit is bounded by the loadout, and the two are different bounds on purpose.</summary>
        public long RefusedWeaponSlotCount => _refusedWeaponSlotCount;

        /// <summary>
        /// v13 action PRESS EDGES the authority honoured, one counter per action. These are the
        /// live half of the action-pulse claim: a client asked, and the server acted exactly
        /// once. A held button that produced more edges than presses would show up here as a
        /// count that outruns the player's fingers, which is why they are counted separately
        /// rather than rolled into AppliedCommandCount.
        /// </summary>
        public long PackEdgeCount => _packEdgeCount;

        /// <summary>Grenade press edges honoured. See <see cref="PackEdgeCount"/>.</summary>
        public long GrenadeEdgeCount => _grenadeEdgeCount;

        /// <summary>Mine press edges honoured. See <see cref="PackEdgeCount"/>.</summary>
        public long MineEdgeCount => _mineEdgeCount;

        /// <summary>Interact press edges honoured. See <see cref="PackEdgeCount"/>.</summary>
        public long InteractEdgeCount => _interactEdgeCount;

        /// <summary>Ticks on which some registered entity received no command. §C16.</summary>
        public long MissingCommandCount => _missingCommandCount;

        /// <summary>Missing ticks served by <see cref="MissingCommandPolicy.HoldLastInput"/>.</summary>
        public long HeldFillCount => _heldFillCount;

        /// <summary>Missing ticks served by <see cref="MissingCommandPolicy.ZeroInput"/>.</summary>
        public long ZeroFillCount => _zeroFillCount;

        /// <summary>
        /// The arm and the bound this applier resolves missing ticks with. Set once at bind time;
        /// both are configuration, and neither is a surface atom (Q4).
        /// </summary>
        public void ConfigureMissingCommandPolicy(
            MissingCommandPolicy policy, byte maxHeldRepeatTicks)
        {
            if (_tickOpen)
                throw new InvalidOperationException(
                    "The missing-command policy may not change inside an open apply bracket.");
            _policy = policy;
            _maxHeldRepeatTicks = maxHeldRepeatTicks;
            for (int i = 0; i < _resolvers.Count; i++)
                _resolvers[i] = new MissingCommandResolver(policy, maxHeldRepeatTicks);
        }

        /// <summary>
        /// The latest fill for <paramref name="entity"/>, taken ONCE. The Networking layer polls
        /// this at its tick boundary and writes <c>command_missing</c>; take-once is what keeps
        /// one fill from being reported twice when a frame spans two ticks.
        /// </summary>
        public bool TryTakeMissingReport(
            EntityId entity, out MissingCommandPolicy arm, out int runLength, out uint tick)
        {
            arm = MissingCommandPolicy.ZeroInput;
            runLength = 0;
            tick = 0u;
            for (int i = 0; i < _entities.Count; i++)
            {
                if (_entities[i] != entity.Value) continue;
                if (!_pendingReport[i]) return false;
                _pendingReport[i] = false;
                arm = _pendingArm[i];
                runLength = _resolvers[i].RunLength;
                tick = _pendingTick[i];
                return true;
            }
            return false;
        }

        /// <summary>
        /// D-3b M4 — the sequence of the command this entity's last SERVED tick actually
        /// applied, or <c>false</c> when it has never been served one.
        ///
        /// <para>This is what <c>OwnerCorrection.LastAcceptedSequence</c> publishes. See the
        /// <c>_lastAppliedSequence</c> field note for why the newest-accepted sequence — which
        /// is what BUNDLE_PLAN §3.4 named — is a different quantity and the wrong one.</para>
        ///
        /// <para><c>false</c> on an entity that has never had a command applied is a real
        /// state, not a lookup failure: a freshly spawned avatar before its owner's first
        /// packet. The caller publishes no correction for it rather than publishing 0, because
        /// 0 is a legal sequence and would read as "we replayed from your first command".</para>
        /// </summary>
        public bool TryGetLastAppliedSequence(EntityId entity, out ushort sequence)
        {
            sequence = 0;
            for (int i = 0; i < _entities.Count; i++)
            {
                if (_entities[i] != entity.Value) continue;
                if (i >= _hasAppliedSequence.Count || !_hasAppliedSequence[i]) return false;
                sequence = _lastAppliedSequence[i];
                return true;
            }
            return false;
        }

        public bool Register(EntityId entity, PlayerAvatar avatar)
        {
            if (avatar == null) throw new ArgumentNullException(nameof(avatar));
            for (int i = 0; i < _entities.Count; i++)
                if (_entities[i] == entity.Value) return false;

            _entities.Add(entity.Value);
            _avatars.Add(avatar);
            _resolvers.Add(new MissingCommandResolver(_policy, _maxHeldRepeatTicks));
            _lastAppliedSequence.Add(0);
            _hasAppliedSequence.Add(false);
            // A fresh registration starts with every action level RELEASED, so the owner's first
            // command carrying a held action reads as a genuine press. Starting from "unknown"
            // and suppressing the first edge would eat a legitimate press on every respawn.
            _lastActionLevels.Add(CommandButton.None);
            _appliedThisTick.Add(false);
            _pendingReport.Add(false);
            _pendingArm.Add(MissingCommandPolicy.ZeroInput);
            _pendingTick.Add(0u);
            _retiredEntities.Remove(entity.Value);   // a respawn un-retires the id
            return true;
        }

        public bool Unregister(PlayerAvatar avatar)
        {
            for (int i = 0; i < _avatars.Count; i++)
            {
                if (!ReferenceEquals(_avatars[i], avatar)) continue;
                Retire(_entities[i]);
                _entities.RemoveAt(i);
                _avatars.RemoveAt(i);
                _resolvers.RemoveAt(i);
                _lastAppliedSequence.RemoveAt(i);
                _hasAppliedSequence.RemoveAt(i);
                _lastActionLevels.RemoveAt(i);
                _appliedThisTick.RemoveAt(i);
                _pendingReport.RemoveAt(i);
                _pendingArm.RemoveAt(i);
                _pendingTick.RemoveAt(i);
                return true;
            }
            return false;
        }

        /// <summary>
        /// Retire an identity whose registration FAILED — the third case beside "left" and
        /// "never existed", and the one that had no answer.
        ///
        /// <para>The comment in <c>ApplyCommand</c> draws the line this method sits on: a
        /// command for an owner that has LEFT is a normal race and is dropped counted; a
        /// command for an entity that was NEVER registered is the transport naming someone
        /// who does not exist and stays fail-closed. A spawn whose registration threw
        /// partway is NEITHER. The server was asked for that identity and refused it, so
        /// the identity is known and its route is deliberately absent — which is the "left"
        /// case, not the "never existed" one. Classifying it as never-existed is what turned
        /// ONE client's failed spawn into a fatally latched host for everybody in the match
        /// (2026-08-17: a late joiner's avatar refused by the D-8 guard, then the first
        /// input packet latched the host).</para>
        ///
        /// <para>This does NOT soften the fail-closed throw and is not reachable from it:
        /// the caller is the registration seam's own unwind, which retires the id and then
        /// lets its exception propagate. An identity that later registers successfully is
        /// un-retired by <see cref="Register"/>, exactly as a respawn already is.</para>
        /// </summary>
        public void RetireEntity(EntityId entity)
        {
            if (entity.Value == 0UL) return;
            Retire(entity.Value);
        }

        void Retire(ulong entity)
        {
            if (_retiredEntities.Contains(entity)) return;
            if (_retiredEntities.Count >= MaxRetiredEntities)
                _retiredEntities.RemoveAt(0);
            _retiredEntities.Add(entity);
        }

        /// <summary>
        /// Opens the drain's apply bracket. Clears the per-entity served flags; nothing else.
        /// </summary>
        public void BeginApplyTick(uint tick)
        {
            for (int i = 0; i < _appliedThisTick.Count; i++) _appliedThisTick[i] = false;
            _tickOpen = true;
        }

        /// <summary>
        /// Closes the bracket and RESOLVES EVERY ENTITY THE DRAIN DID NOT SERVE.
        ///
        /// <para><b>This is §C16's missing-command policy, and it is the whole of it.</b> The
        /// fill is produced here, at apply time, and handed straight to the avatar through the
        /// same seam a real command uses. It is never enqueued and never offered to the validator
        /// (D-2 condition C-D2-4) — a fill carries the last accepted SEQUENCE, so offering it to
        /// the landed dedup register would be refused as a duplicate with certainty, which is
        /// precisely the defect that killed D-1's timeout fabricator.</para>
        ///
        /// <para>An entity with NO accepted command yet is skipped by the hold arm and served
        /// neutral by the zero arm, which is the same thing a fresh avatar already sees; either
        /// way the tick is COUNTED, because "we have never heard from this client" is exactly the
        /// condition §C16 wants countable.</para>
        /// </summary>
        public void EndApplyTick(uint tick)
        {
            _tickOpen = false;
            for (int i = 0; i < _entities.Count; i++)
            {
                if (i < _appliedThisTick.Count && _appliedThisTick[i]) continue;
                PlayerAvatar avatar = _avatars[i];
                if (avatar == null) continue;

                SimPlayerCommand fill = _resolvers[i].ResolveMissing(
                    new EntityId(_entities[i]), tick,
                    out SimDiagnosticCode code, out MissingCommandPolicy arm);

                _missingCommandCount++;
                if (arm == MissingCommandPolicy.HoldLastInput) _heldFillCount++;
                else _zeroFillCount++;

                _pendingReport[i] = true;
                _pendingArm[i] = arm;
                _pendingTick[i] = tick;

                // LEVELS, exactly as a real command would supply them. A held fill repeats the
                // previous level, so the consumer's own edge derivation
                // (`if (held && !_fireHeld) _triggerQueued = true`) yields nothing — the property
                // is arithmetic, not a masking step this method could forget. The weapon slot is
                // NOT re-selected on a fill: SelectSlot is idempotent but re-running it every
                // missing tick would make a stalled link indistinguishable from a switch storm in
                // the applied/refused counters.
                avatar.SetExternalInput(
                    new Vector2(fill.MoveX, fill.MoveY),
                    fill.SpaceHeld,
                    fill.SkiHeld,
                    fill.FireHeld,
                    fill.YawDegrees,
                    fill.PitchDegrees);

                // v13. NO ACTION EDGE IS DISPATCHED FROM A FILL, and the level is still recorded.
                // Neither arm can produce a press — HoldLastInput repeats the previous level and
                // ZeroInput releases it — so dispatching would be dead code that looked live.
                // Recording is not optional: without it a held pack would be re-pressed the
                // moment a real command resumed after a zero-arm fill.
                if (i < _lastActionLevels.Count) _lastActionLevels[i] = fill.Buttons;

                // The code is CommandMissing every time, by contract. Referenced so a reader can
                // see the resolver's diagnosis is not discarded, and so the compiler proves the
                // out parameter is consumed.
                if (code != SimDiagnosticCode.CommandMissing)
                    throw new InvalidOperationException(
                        "The missing-command resolver reported a code other than CommandMissing.");
            }
        }

        public void ApplyCommand(in SimPlayerCommand command)
        {
            for (int i = 0; i < _entities.Count; i++)
            {
                if (_entities[i] != command.Entity.Value) continue;
                PlayerAvatar avatar = _avatars[i];
                if (avatar == null) break;

                if (i < _appliedThisTick.Count) _appliedThisTick[i] = true;
                _resolvers[i].Observe(command);

                // D-3b M4. Recorded HERE, on the applied path, and nowhere else: this is the
                // one site that knows which command produced this tick's input, which is the
                // pairing OwnerCorrection.LastAcceptedSequence has to publish.
                if (i < _lastAppliedSequence.Count)
                {
                    _lastAppliedSequence[i] = command.Sequence;
                    _hasAppliedSequence[i] = true;
                }

                // WEAPON-SWITCH INTENT, BEFORE the input so a switch and a trigger arriving in
                // the same command fire the weapon the owner asked for rather than the one it
                // was holding. The intent is an ABSOLUTE 1-based slot; 0 means "no intent
                // expressed" and is the pre-spawn / no-kit value. Out-of-kit slots are refused
                // by SelectSlot's own bounds check, which is a GAMEPLAY outcome at the tick
                // boundary — not an ingress rejection, because the ingress path deliberately
                // does not read per-player state to find out how many slots this player has.
                if (command.WeaponSlot > 0 && avatar.weapons != null)
                {
                    avatar.weapons.SelectSlot(command.WeaponSlot - 1);
                    if (avatar.weapons.CurrentSlot == command.WeaponSlot - 1)
                        _appliedWeaponSlotCount++;
                    else
                        _refusedWeaponSlotCount++;
                }

                // LEVELS, never edges. The edge is derived on this side from CONSECUTIVE
                // applications — WeaponController.SetFireHeld is the landed deriver
                // (`if (held && !_fireHeld) _triggerQueued = true`) and ButtonEdges states the
                // same arithmetic in the Simulation assembly. Nothing synthesizes one, and the
                // tick-keyed drain is what keeps these applications consecutive: at most one
                // command per entity per tick means a re-sent command cannot re-arm a trigger.
                avatar.SetExternalInput(
                    new Vector2(command.MoveX, command.MoveY),
                    command.SpaceHeld,
                    command.SkiHeld,
                    command.FireHeld,
                    command.YawDegrees,
                    command.PitchDegrees);

                // v13 ACTION EDGES, derived from CONSECUTIVE authoritative levels and dispatched
                // AFTER the input so a pack toggled in the same command as a look already has the
                // avatar facing where the owner asked. `current & ~previous` is the whole
                // machinery: four redundant copies of one command are collapsed to one
                // application by the tick-keyed drain, and a held level therefore yields exactly
                // one press no matter how many times it is re-sent or re-held.
                if (i < _lastActionLevels.Count)
                {
                    CommandButton levels = command.Buttons;
                    CommandButton pressed = ButtonEdges.Pressed(levels, _lastActionLevels[i]);
                    _lastActionLevels[i] = levels;

                    bool pack = (pressed & CommandButton.Pack) != 0;
                    bool grenade = (pressed & CommandButton.Grenade) != 0;
                    bool mine = (pressed & CommandButton.Mine) != 0;
                    bool interact = (pressed & CommandButton.Interact) != 0;
                    if (pack) _packEdgeCount++;
                    if (grenade) _grenadeEdgeCount++;
                    if (mine) _mineEdgeCount++;
                    if (interact) _interactEdgeCount++;
                    if (pack || grenade || mine || interact)
                        avatar.ApplyExternalActionEdges(pack, grenade, mine, interact);
                }

                _appliedCommandCount++;
                return;
            }

            // A command whose owner has LEFT is a normal race, not a defect: the client
            // disconnects while its last commands are still in the queue, and the route
            // is torn down before they are drained. Dropping it counted is the honest
            // answer — throwing here latched the host fatal on the server every time a
            // player quit, which is a whole match killed by one person leaving
            // (Artifacts/multiplayer-demo-long/server.log, 2026-08-05).
            //
            // A command for an entity that was NEVER registered still throws. That is a
            // different claim — the transport delivered a command for someone who does
            // not exist — and it stays fail-closed.
            if (_retiredEntities.Contains(command.Entity.Value))
            {
                _retiredCommandCount++;
                return;
            }

            _unroutedCommandCount++;
            throw new InvalidOperationException(
                "A command reached acceptance without a registered avatar route.");
        }

        public void ReleaseAll()
        {
            _entities.Clear();
            _avatars.Clear();
            _resolvers.Clear();
            _lastAppliedSequence.Clear();
            _hasAppliedSequence.Clear();
            _lastActionLevels.Clear();
            _appliedThisTick.Clear();
            _pendingReport.Clear();
            _pendingArm.Clear();
            _pendingTick.Clear();
            _tickOpen = false;
        }
    }
}
