using System;

namespace Tarsiege.Simulation
{
    /// <summary>
    /// One validated input intent; commands never carry displacement or hit results.
    ///
    /// <para>THIS IS THE IN-PROCESS SHAPE, NOT THE WIRE SHAPE. <see cref="PlayerCommand"/> is
    /// what crosses the network — quantized integers, 14 bytes, governed by config.tsv's
    /// state_struct clause. This struct is what the applier consumes: dequantized floats, the
    /// button levels fanned out to three bools, and an <see cref="EntityId"/> the wire does not
    /// carry because the sender's identity is the server's to decide (§C15.7).</para>
    ///
    /// <para>Deliberately NOT governed by config.tsv: the layout clause requires a codec, and a
    /// second serialization of the same input would carry its own golden vector and its own
    /// drift. The coverage that governance would have bought is discharged instead by
    /// <c>PlayerCommandTotalityTests</c>, which asserts the PlayerCommand ↔ SimPlayerCommand
    /// mapping is total in both directions — every wire field consumed, every sim field
    /// sourced.</para>
    /// </summary>
    public readonly struct SimPlayerCommand
    {
        [SimField(SimFieldClass.SimState)]
        public readonly EntityId Entity;

        /// <summary>
        /// The authoritative tick this input belongs to (§C2 / ADR-0003), carried through from
        /// <see cref="PlayerCommand.Tick"/>. NEW at D-1, and it is what makes the tick-keyed
        /// drain possible: before it, "which tick does this input belong to" was unanswerable
        /// inside the simulation, so the drain could only collapse an entity's pending commands
        /// to the last one and had no way to say why.
        /// </summary>
        [SimField(SimFieldClass.SimState)]
        public readonly uint Tick;

        /// <summary>
        /// Per-client send counter. NARROWED from uint to ushort at D-1 to match the wire field.
        /// The narrowing is why <see cref="SequenceMath"/> exists: the old
        /// <c>unchecked((int)(candidate - baseline)) &gt; 0</c> idiom is correct for uint and
        /// silently wrong for ushort, because C# promotes both operands to int before
        /// subtracting so the difference never wraps.
        /// </summary>
        [SimField(SimFieldClass.SimState)]
        public readonly ushort Sequence;

        [SimField(SimFieldClass.SimState)]
        public readonly float MoveX;
        [SimField(SimFieldClass.SimState)]
        public readonly float MoveY;
        [SimField(SimFieldClass.SimState)]
        public readonly float YawDegrees;
        [SimField(SimFieldClass.SimState)]
        public readonly float PitchDegrees;
        [SimField(SimFieldClass.SimState)]
        public readonly bool SpaceHeld;
        [SimField(SimFieldClass.SimState)]
        public readonly bool SkiHeld;
        [SimField(SimFieldClass.SimState)]
        public readonly bool FireHeld;

        /// <summary>
        /// Pack ability LEVEL. NEW AT v13, and it is a level for the reason
        /// <see cref="CommandButton.Pack"/> gives: the consumer is a toggle, and a bit that meant
        /// "pressed" would flip it once per redundant copy and once per held fill.
        /// </summary>
        [SimField(SimFieldClass.SimState)]
        public readonly bool PackHeld;

        /// <summary>Grenade LEVEL. NEW AT v13.</summary>
        [SimField(SimFieldClass.SimState)]
        public readonly bool GrenadeHeld;

        /// <summary>Mine LEVEL. NEW AT v13.</summary>
        [SimField(SimFieldClass.SimState)]
        public readonly bool MineHeld;

        /// <summary>Interact LEVEL. NEW AT v13.</summary>
        [SimField(SimFieldClass.SimState)]
        public readonly bool InteractHeld;

        /// <summary>
        /// Weapon-switch intent as an ABSOLUTE slot, carried through from
        /// <see cref="PlayerCommand.WeaponSlot"/>. 0 means "no intent expressed";
        /// 1..<see cref="PlayerCommand.MaxWeaponSlot"/> name the slot the owner wants active.
        /// Absolute rather than "next weapon" because §C2 sends every command four times and a
        /// cycle-shaped intent would then be wrong three times out of four.
        /// </summary>
        [SimField(SimFieldClass.SimState)]
        public readonly byte WeaponSlot;

        public SimPlayerCommand(
            EntityId entity,
            uint tick,
            ushort sequence,
            float moveX,
            float moveY,
            float yawDegrees,
            float pitchDegrees,
            bool spaceHeld,
            bool skiHeld,
            bool fireHeld,
            bool packHeld,
            bool grenadeHeld,
            bool mineHeld,
            bool interactHeld,
            byte weaponSlot)
        {
            Entity = entity;
            Tick = tick;
            Sequence = sequence;
            MoveX = moveX;
            MoveY = moveY;
            YawDegrees = yawDegrees;
            PitchDegrees = pitchDegrees;
            SpaceHeld = spaceHeld;
            SkiHeld = skiHeld;
            FireHeld = fireHeld;
            PackHeld = packHeld;
            GrenadeHeld = grenadeHeld;
            MineHeld = mineHeld;
            InteractHeld = interactHeld;
            WeaponSlot = weaponSlot;
        }

        /// <summary>
        /// The button LEVELS this command carries, re-assembled from the three bools. The
        /// inverse of the fan-out the wire adapter performs, and the input to
        /// <see cref="ButtonEdges"/> on the consumer side — which is the only sanctioned way to
        /// ask "was fire pressed this tick".
        /// </summary>
        public CommandButton Buttons =>
            (SpaceHeld ? CommandButton.Jet : CommandButton.None) |
            (SkiHeld ? CommandButton.Ski : CommandButton.None) |
            (FireHeld ? CommandButton.Fire : CommandButton.None) |
            (PackHeld ? CommandButton.Pack : CommandButton.None) |
            (GrenadeHeld ? CommandButton.Grenade : CommandButton.None) |
            (MineHeld ? CommandButton.Mine : CommandButton.None) |
            (InteractHeld ? CommandButton.Interact : CommandButton.None);
    }

    public readonly struct SimCommandEnqueueResult
    {
        public readonly bool Accepted;
        public readonly bool DroppedOldest;

        /// <summary>
        /// §C13 diagnostic. Typed since D-1: the queue used to declare its own
        /// <c>"command.duplicate_or_out_of_order"</c> / <c>"command.capacity_overflow"</c> /
        /// <c>"command.reserved_entity"</c> strings, NONE of which was a registered §C13 code —
        /// two vocabularies that merely looked alike. The registered spelling now comes from
        /// <see cref="SimDiagnosticCodes.ToRegisteredCode"/> and cannot drift.
        /// </summary>
        public readonly SimDiagnosticCode Code;

        public SimCommandEnqueueResult(bool accepted, bool droppedOldest, SimDiagnosticCode code)
        {
            Accepted = accepted;
            DroppedOldest = droppedOldest;
            Code = code;
        }
    }

    public enum SimCommandQueueResetReason : byte
    {
        SessionEnded = 1,
        ReconnectBaseline = 2,
        HardSnap = 3
    }

    public readonly struct SimCommandQueueResetResult
    {
        public readonly SimCommandQueueResetReason Reason;
        public readonly int DiscardedCommandCount;

        public SimCommandQueueResetResult(
            SimCommandQueueResetReason reason,
            int discardedCommandCount)
        {
            Reason = reason;
            DiscardedCommandCount = discardedCommandCount;
        }
    }

    /// <summary>
    /// Consumes drained commands, and — since D-2 — owns the MISSING-command decision.
    ///
    /// <para><b>THE TICK BRACKET IS WHY THIS INTERFACE GREW.</b> §C16 needs a named policy for a
    /// tick on which an entity received no command, and the queue cannot supply it: the queue
    /// does not know which entities exist, and teaching it the roster would put an unbounded
    /// per-entity map inside a bounded ring. The applier already holds a roster bounded by
    /// REGISTRATION rather than by traffic, so the drain brackets the apply loop and the applier
    /// fills its own gaps at <see cref="EndApplyTick"/>. The fill never becomes a queued
    /// <see cref="SimPlayerCommand"/> and never reaches the validator (D-2 condition C-D2-4).</para>
    ///
    /// <para>Both bracket methods are called EXACTLY ONCE per drain, including on a tick with
    /// nothing to apply — a tick with an empty queue is precisely the tick a missing-command
    /// policy exists for, so an implementation that only ran when work arrived would be blind to
    /// its own subject.</para>
    /// </summary>
    public interface ISimCommandApplier
    {
        /// <summary>Opens the apply bracket for <paramref name="tick"/>.</summary>
        void BeginApplyTick(uint tick);

        void ApplyCommand(in SimPlayerCommand command);

        /// <summary>
        /// Closes the bracket. Anything the implementor owns that was NOT applied this tick is
        /// its own to resolve here.
        /// </summary>
        void EndApplyTick(uint tick);
    }

    /// <summary>
    /// Receives a §C13 code for every command the DRAIN refuses to apply.
    ///
    /// <para>It exists because the pre-D-1 drain discarded commands with no diagnostic at all —
    /// three of four redundant copies were overwritten in the scratch buffer, counted as applied,
    /// and vanished. A command that disappears without a code is the one outcome §C13 exists to
    /// make impossible, so the replacement reports every non-application by name.</para>
    ///
    /// <para>An interface rather than a delegate: a settable <c>Action</c> field in this assembly
    /// is mutable simulation state that would need a §C6 classification it cannot honestly
    /// carry, and a null-checked interface is the same cost with a name.</para>
    /// </summary>
    public interface ISimCommandDrainReport
    {
        void ReportDrain(EntityId entity, ushort sequence, uint tick, SimDiagnosticCode code);
    }

    /// <summary>
    /// Bounded ingress ring. Enqueue never mutates live simulation state. Only
    /// <see cref="SimCommandIngestSystem"/> can drain it, at the named acceptance stage.
    ///
    /// <para>THE LOCK STAYS, AND IT STAYS DOCUMENTED RATHER THAN DEFENDED. Every operation is
    /// guarded by <c>_gate</c> and this type has always called itself thread-safe. Netcode
    /// delivers RPCs on the main thread and forbidden-apis.tsv id THREAD says the tick is
    /// single-threaded, so the lock is very likely unnecessary — but "very likely" is not a basis
    /// for deleting a lock, and a lock on the ingress path is a place a transport thread can be
    /// made to wait by a full ring. The two callers are: the RPC callback (enqueue) and the
    /// acceptance stage (drain). The thread-safety claim is ASSERTED BY THIS TYPE AND UNMEASURED;
    /// a bundle that wants the lock gone has to measure, not reason. D-1 does not.</para>
    /// </summary>
    public sealed class SimCommandQueue
    {
        // Pending commands can cross a tick boundary and affect the next tick, so they are
        // SimState. Calling this TickScratch would be convenient and false.
        [SimField(SimFieldClass.SimState)]
        readonly SimPlayerCommand[] _ring;
        [SimField(SimFieldClass.TickScratch)]
        readonly SimPlayerCommand[] _drainScratch;
        [SimField(SimFieldClass.TickScratch)]
        readonly SimPlayerCommand[] _retainScratch;
        [SimField(SimFieldClass.DerivedCache)]
        readonly object _gate = new object();
        [SimField(SimFieldClass.SimState)]
        int _head;
        [SimField(SimFieldClass.SimState)]
        int _count;
        [SimField(SimFieldClass.SimConfig)]
        ISimCommandDrainReport _drainReport;
        [SimField(SimFieldClass.Presentation)]
        long _droppedOldest;
        [SimField(SimFieldClass.Presentation)]
        long _duplicates;
        [SimField(SimFieldClass.Presentation)]
        long _applied;
        [SimField(SimFieldClass.Presentation)]
        long _supersededStale;
        [SimField(SimFieldClass.Presentation)]
        long _sameTickDuplicates;
        [SimField(SimFieldClass.Presentation)]
        long _heldForFutureTick;

        public int Capacity => _ring.Length;
        public int Count { get { lock (_gate) return _count; } }
        public long DroppedOldestCount { get { lock (_gate) return _droppedOldest; } }
        public long DuplicateCount { get { lock (_gate) return _duplicates; } }
        public long AppliedCount { get { lock (_gate) return _applied; } }

        /// <summary>Due commands superseded by a newer due command for the same entity.</summary>
        public long SupersededStaleCount { get { lock (_gate) return _supersededStale; } }

        /// <summary>Two commands for one entity stamped with the SAME tick. Keep-last, coded.</summary>
        public long SameTickDuplicateCount { get { lock (_gate) return _sameTickDuplicates; } }

        /// <summary>Commands left in the ring because their tick has not arrived yet.</summary>
        public long HeldForFutureTickCount { get { lock (_gate) return _heldForFutureTick; } }

        /// <summary>
        /// Optional §C13 sink for drain-time refusals. Set once at composition; null is the
        /// silent-but-counted mode the EditMode fixtures use.
        /// </summary>
        public ISimCommandDrainReport DrainReport
        {
            get { lock (_gate) return _drainReport; }
            set { lock (_gate) _drainReport = value; }
        }

        public SimCommandQueue(int capacity)
        {
            if (capacity < 1)
                throw new ArgumentOutOfRangeException(nameof(capacity));
            _ring = new SimPlayerCommand[capacity];
            _drainScratch = new SimPlayerCommand[capacity];
            _retainScratch = new SimPlayerCommand[capacity];
        }

        public SimCommandEnqueueResult TryEnqueue(in SimPlayerCommand command)
        {
            // An entity id of 0 is a command claiming an owner that cannot be its sender.
            if (command.Entity.Value == 0UL)
                return new SimCommandEnqueueResult(
                    false, false, SimDiagnosticCode.CommandSenderMismatch);

            lock (_gate)
            {
                for (int i = 0; i < _count; i++)
                {
                    SimPlayerCommand pending = _ring[Index(i)];
                    if (pending.Entity.Value != command.Entity.Value) continue;
                    if (SequenceMath.IsNewer(command.Sequence, pending.Sequence)) continue;

                    _duplicates++;
                    return new SimCommandEnqueueResult(
                        false, false, SimDiagnosticCode.CommandDuplicate);
                }

                bool droppedOldest = false;
                if (_count == _ring.Length)
                {
                    _ring[_head] = default;
                    _head = _head + 1 == _ring.Length ? 0 : _head + 1;
                    _count--;
                    _droppedOldest++;
                    droppedOldest = true;
                }

                _ring[Index(_count)] = command;
                _count++;
                return new SimCommandEnqueueResult(
                    true,
                    droppedOldest,
                    droppedOldest ? SimDiagnosticCode.CommandQueueOverflow : SimDiagnosticCode.None);
            }
        }

        /// <summary>
        /// THE TICK-KEYED DRAIN. At most ONE command per entity is applied per acceptance stage,
        /// selected by its stamped tick; nothing is replayed and nothing vanishes uncounted.
        ///
        /// <para>WHAT THIS REPLACES, AND WHY THE OBVIOUS REPAIR IS ALSO WRONG. The pre-D-1 drain
        /// collapsed every queued command for an entity to the LAST ONE in arrival order — three
        /// of four redundant copies overwritten in the scratch buffer, counted as applied at
        /// <c>_applied</c>, and reported with no code at all. That was defensible only while
        /// commands carried no tick: with nothing to order them by, there was no other way to
        /// pick. The obvious repair — apply all four in tick order — is BATCH REPLAY and is
        /// rejected: it steps the same tick's input four times, so a held jet burns four ticks of
        /// energy in one, and §C2's redundancy (which exists so a LOST packet is recovered, not
        /// so a DELIVERED one counts four times) becomes an input multiplier.</para>
        ///
        /// <para>THE RULE:</para>
        /// <list type="number">
        /// <item>A command whose tick is AHEAD of this one STAYS QUEUED. It is neither applied
        /// early nor dropped — the ring keeps it until the server reaches its tick. This is the
        /// property the collapse could not express.</item>
        /// <item>Among an entity's DUE commands (tick at or behind the server's), the one with
        /// the greatest tick is applied. Exactly one, so no replay.</item>
        /// <item>An older due command superseded by a newer one is reported
        /// <see cref="SimDiagnosticCode.CommandStale"/> — it missed its tick, and saying so is
        /// the whole point of the change.</item>
        /// <item>Two due commands for one entity at the SAME tick are keep-last by sequence and
        /// the loser is reported <see cref="SimDiagnosticCode.CommandDuplicate"/>. The landed
        /// behaviour was already keep-last; what was missing was the code.</item>
        /// </list>
        ///
        /// <para>Window bounding is the validator's (<c>TickWindow.IsWithin</c> against
        /// StaleTicks/FutureTicks), applied at ingress, so nothing outside the window is ever
        /// enqueued. The drain does not re-derive the window; it acts on what survived it.</para>
        ///
        /// <para>EDGES ARE NOT THIS METHOD'S BUSINESS AND NOTHING HERE SYNTHESIZES ONE. Commands
        /// carry LEVELS; the consumer derives <c>current &amp; ~previous</c> from consecutive
        /// applications (<see cref="ButtonEdges"/> states the arithmetic, and
        /// <c>WeaponController.SetFireHeld</c> is the landed site that performs it). Applying at
        /// most one command per entity per tick is what keeps those applications consecutive —
        /// which is why "no synthesized edge" and "no batch replay" are the same property.</para>
        /// </summary>
        internal int DrainAtAcceptance(
            in SimContext context,
            ISimCommandApplier applier)
        {
            if (context.Stage != SimStage.AcceptAndValidateCommands)
                throw new InvalidOperationException(
                    "Commands may be drained only at AcceptAndValidateCommands.");
            if (applier == null) throw new ArgumentNullException(nameof(applier));

            // The wire tick is the low 32 bits of the authoritative tick. Truncation is the
            // encoding, not a loss: TickMath compares by wrapped difference, so the low word is
            // sufficient for any gap the acceptance window admits.
            uint serverTick = unchecked((uint)context.Time.Tick.Value);

            int pendingCount = 0;
            ISimCommandDrainReport report;
            lock (_gate)
            {
                report = _drainReport;
                int retained = 0;

                for (int i = 0; i < _count; i++)
                {
                    SimPlayerCommand command = _ring[Index(i)];

                    // 1. Future: not this tick's business. Retain in arrival order.
                    if (TickMath.IsAhead(command.Tick, serverTick))
                    {
                        _retainScratch[retained++] = command;
                        _heldForFutureTick++;
                        continue;
                    }

                    // 2. Due. At most one survives per entity.
                    int existing = -1;
                    for (int j = 0; j < pendingCount; j++)
                    {
                        if (_drainScratch[j].Entity.Value != command.Entity.Value) continue;
                        existing = j;
                        break;
                    }

                    if (existing < 0)
                    {
                        _drainScratch[pendingCount++] = command;
                        continue;
                    }

                    SimPlayerCommand incumbent = _drainScratch[existing];
                    int tickDelta = TickMath.Distance(command.Tick, incumbent.Tick);

                    if (tickDelta > 0)
                    {
                        // The incumbent missed its tick and is superseded.
                        _supersededStale++;
                        report?.ReportDrain(
                            incumbent.Entity, incumbent.Sequence, incumbent.Tick,
                            SimDiagnosticCode.CommandStale);
                        _drainScratch[existing] = command;
                    }
                    else if (tickDelta < 0)
                    {
                        // This one missed its tick; the incumbent is newer.
                        _supersededStale++;
                        report?.ReportDrain(
                            command.Entity, command.Sequence, command.Tick,
                            SimDiagnosticCode.CommandStale);
                    }
                    else
                    {
                        // Same tick, twice. Keep-last by SEQUENCE, not by arrival: sequence is
                        // the client's own ordering and is the only one reproducible from a
                        // trace. The loser is REPORTED, which is the half the collapse omitted.
                        _sameTickDuplicates++;
                        if (SequenceMath.IsNewer(command.Sequence, incumbent.Sequence))
                        {
                            report?.ReportDrain(
                                incumbent.Entity, incumbent.Sequence, incumbent.Tick,
                                SimDiagnosticCode.CommandDuplicate);
                            _drainScratch[existing] = command;
                        }
                        else
                        {
                            report?.ReportDrain(
                                command.Entity, command.Sequence, command.Tick,
                                SimDiagnosticCode.CommandDuplicate);
                        }
                    }
                }

                // Rewrite the ring with exactly the retained future commands, oldest first.
                Array.Clear(_ring, 0, _ring.Length);
                for (int i = 0; i < retained; i++) _ring[i] = _retainScratch[i];
                Array.Clear(_retainScratch, 0, _retainScratch.Length);
                _head = 0;
                _count = retained;
            }

            // Deterministic application order, by entity id. Unchanged from the landed drain:
            // the ORDER commands are applied in is protocol-visible through its effects, and
            // arrival order is a transport artifact.
            for (int i = 1; i < pendingCount; i++)
            {
                SimPlayerCommand key = _drainScratch[i];
                int j = i - 1;
                while (j >= 0 && _drainScratch[j].Entity.Value > key.Entity.Value)
                {
                    _drainScratch[j + 1] = _drainScratch[j];
                    j--;
                }
                _drainScratch[j + 1] = key;
            }

            // THE BRACKET. Opened even when pendingCount is 0: a tick on which nothing was
            // applied is exactly the tick §C16's missing-command policy exists for, and an
            // applier that only saw ticks with work would be blind to its own subject. Closed in
            // a finally so a throwing applier cannot leave the bracket open — the next tick would
            // then see a stale "already applied" set and fill nothing.
            applier.BeginApplyTick(serverTick);
            try
            {
                for (int i = 0; i < pendingCount; i++)
                {
                    SimPlayerCommand command = _drainScratch[i];
                    _drainScratch[i] = default;
                    applier.ApplyCommand(command);
                }
            }
            finally
            {
                applier.EndApplyTick(serverTick);
            }

            lock (_gate) _applied += pendingCount;
            return pendingCount;
        }

        public SimCommandQueueResetResult Reset(SimCommandQueueResetReason reason)
        {
            if (!Enum.IsDefined(typeof(SimCommandQueueResetReason), reason))
                throw new ArgumentOutOfRangeException(nameof(reason));

            lock (_gate)
            {
                int discarded = _count;
                Array.Clear(_ring, 0, _ring.Length);
                _head = 0;
                _count = 0;
                return new SimCommandQueueResetResult(reason, discarded);
            }
        }

        int Index(int offset)
        {
            int index = _head + offset;
            return index >= _ring.Length ? index - _ring.Length : index;
        }
    }

    /// <summary>The queue's sole drain point, fixed to the acceptance stage.</summary>
    public sealed class SimCommandIngestSystem : ISimSystem
    {
        [SimField(SimFieldClass.SimConfig)]
        readonly SimCommandQueue _queue;
        [SimField(SimFieldClass.SimConfig)]
        readonly ISimCommandApplier _applier;
        [SimField(SimFieldClass.SimConfig)]
        readonly uint _stableSystemId;

        public uint StableSystemId => _stableSystemId;
        public SimStage Stage => SimStage.AcceptAndValidateCommands;
        public short OrderWithinStage => 0;

        public SimCommandIngestSystem(
            uint stableSystemId,
            SimCommandQueue queue,
            ISimCommandApplier applier)
        {
            if (stableSystemId == 0)
                throw new ArgumentOutOfRangeException(nameof(stableSystemId));
            _stableSystemId = stableSystemId;
            _queue = queue ?? throw new ArgumentNullException(nameof(queue));
            _applier = applier ?? throw new ArgumentNullException(nameof(applier));
        }

        public void Tick(in SimContext context) =>
            _queue.DrainAtAcceptance(context, _applier);
    }
}
