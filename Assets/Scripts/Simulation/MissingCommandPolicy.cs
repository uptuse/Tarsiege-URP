using System;

namespace Tarsiege.Simulation
{
    /// <summary>
    /// What the simulation consumes on a tick with no command. §C16: "Held input may be repeated
    /// for a missing command only under an explicit bounded rule."
    ///
    /// <para>Protocol-visible values; append-only, never renumbered — the same rule
    /// <see cref="SimStage"/>, <see cref="SimDiagnosticCode"/> and <see cref="CommandButton"/>
    /// state, for the same reason: an archived trace carries the number.</para>
    ///
    /// <para><b>THESE THREE LINES ARE WHY D-2 IS NOT LANE-FREE.</b> A protocol-visible enum in
    /// <c>Assets/Scripts/Simulation</c> IS an A2-006 surface atom. D-1 deliberately did not carry
    /// this enum — it had no consumer there, and landing it would have spent three of D-1's atoms
    /// on a type D-1 did not use — and map §5's sixth annotation records the consequence:
    /// whichever bundle lands it spends a version, and that bundle is D-2.</para>
    ///
    /// <para>The members are PLAIN INTEGERS. Written <c>1 &lt;&lt; 0</c> the A2 scanner prints the
    /// text unnormalised and A2-004's duplicate-value check goes blind — the hazard D-1 hit with
    /// <see cref="CommandButton"/>. Recorded so a later editor does not "tidy" them into
    /// shifts.</para>
    /// </summary>
    public enum MissingCommandPolicy : byte
    {
        /// <summary>
        /// Repeat the last accepted command's LEVEL bits for at most the resolver's bounded hold,
        /// then fall to neutral.
        ///
        /// <para>THE NEW BEHAVIOUR, and the only arm that needs an argument. It exists because
        /// zeroing a held input on a single dropped packet is a visible fault: a player holding
        /// jet across a 1-packet loss gets a one-tick thrust cut, which at 60 Hz reads as a
        /// stutter in the one system this project exists for. Holding the LEVEL bridges that
        /// without inventing input — and cannot fire a second shot, because
        /// <see cref="ButtonEdges.Pressed"/> of a repeated level is zero by arithmetic.</para>
        ///
        /// <para>Bounded, per §C16. The bound is a CONSTRUCTOR ARGUMENT and not a
        /// <c>public const</c>, deliberately: a const here would be a fifth surface atom spent on
        /// a tuning value, and re-tuning it would then cost a protocol version.</para>
        /// </summary>
        HoldLastInput = 1,

        /// <summary>
        /// Substitute a neutral command immediately.
        ///
        /// <para>WHAT THE SERVER DID BEFORE D-2, as D-1's bridge: <c>ClearExternalInput()</c>
        /// after a 250 ms wall-clock timeout. Naming it here is most of what this enum is for —
        /// the behaviour already shipped, it simply had no name and no tick-based trigger. That
        /// bridge is DELETED in the change that lands this enum (review condition C-D2-6): two
        /// missing-command policies with different triggers is worse than either.</para>
        /// </summary>
        ZeroInput = 2
    }

    /// <summary>
    /// Resolves what the simulation consumes on a tick where the drain applied nothing for an
    /// entity. Pure and stateless except for the hold counter and the run length, so §C16's
    /// "never synthesizes a pressed edge" is testable without a session.
    ///
    /// <para><b>IT COMPOSES AT THE APPLIER</b> (<c>PlayerAvatarCommandApplier</c>,
    /// Runtime/Simulation/SimulationRuntimeBridges.cs), because that is the only site that knows
    /// BOTH which entities exist — a list bounded by registration, not by traffic — and which of
    /// them the drain applied to this tick. The alternative, teaching
    /// <see cref="SimCommandQueue"/> the roster, would put an unbounded per-entity map inside a
    /// bounded ring, which is precisely the attack surface
    /// <see cref="PlayerCommandValidator"/>'s 64-bit shift register was designed to avoid.</para>
    ///
    /// <para><b>⚠ A FILL IS A SIMULATION INPUT, NOT AN INGRESS EVENT, AND IT ENTERS NEITHER THE
    /// VALIDATOR NOR THE QUEUE</b> (review condition C-D2-4, which hardened the original
    /// validator-only rule). The fill is produced HERE, at apply time, and handed straight to the
    /// avatar. It is never enqueued as a <see cref="SimPlayerCommand"/>, so no sequence a trace
    /// could mistake for a client's is ever minted; and it is never offered to
    /// <see cref="PlayerCommandValidator.Accept"/>, which — because a fill carries the LAST
    /// ACCEPTED sequence — would read as a duplicate and be refused by the landed shift register.
    /// That second outcome is CERTAIN, and it is exactly the defect that killed D-1's timeout
    /// fabricator. Asserted by <c>MissingCommandResolverTests</c>, both halves.</para>
    ///
    /// <para>ONE INSTANCE PER ENTITY. Nothing here knows what a client id is, and nothing here
    /// grows: one <see cref="SimPlayerCommand"/>, two bools, two bytes.</para>
    /// </summary>
    public sealed class MissingCommandResolver
    {
        [SimField(SimFieldClass.SimConfig)] readonly MissingCommandPolicy _policy;

        /// <summary>
        /// §C16's bounded hold, in ticks. <b>PROPOSED-UNMEASURED (Q4, ruled to stay so).</b> The
        /// 2026-08-01 draft used 6, borrowed from §C2's 100 ms remote interpolation delay — a
        /// RELATED number and not the same number, and borrowing it is a convenience rather than a
        /// derivation. What settles it: the observed run-length distribution of CONSECUTIVE
        /// missing ticks per client, which the <c>command_missing</c> trace event this bundle
        /// lands now carries on every fill. Zero means "never hold", reducing
        /// <see cref="MissingCommandPolicy.HoldLastInput"/> to
        /// <see cref="MissingCommandPolicy.ZeroInput"/>.
        /// </summary>
        [SimField(SimFieldClass.SimConfig)] readonly byte _maxHeldRepeatTicks;

        [SimField(SimFieldClass.SimState)] SimPlayerCommand _lastAccepted;
        [SimField(SimFieldClass.SimState)] bool _hasLastAccepted;
        [SimField(SimFieldClass.SimState)] byte _heldTicks;
        [SimField(SimFieldClass.SimState)] int _runLength;

        /// <summary>The interim bound, per Q4. Not a const: see <see cref="_maxHeldRepeatTicks"/>.</summary>
        public static MissingCommandResolver Default(MissingCommandPolicy policy) =>
            new MissingCommandResolver(policy, 6);

        public MissingCommandResolver(MissingCommandPolicy policy, byte maxHeldRepeatTicks)
        {
            if (!Enum.IsDefined(typeof(MissingCommandPolicy), policy))
                throw new ArgumentOutOfRangeException(nameof(policy));

            _policy = policy;
            _maxHeldRepeatTicks = maxHeldRepeatTicks;
        }

        public MissingCommandPolicy Policy => _policy;
        public byte MaxHeldRepeatTicks => _maxHeldRepeatTicks;

        /// <summary>Consecutive ticks currently served from the held command.</summary>
        public byte HeldTicks => _heldTicks;

        /// <summary>
        /// Consecutive ticks currently served by ANY arm — held or neutral. This is the quantity
        /// Q4 needs and <see cref="HeldTicks"/> is not: the hold saturates at the bound while the
        /// run keeps growing, so reporting the hold alone would truncate every distribution at
        /// <see cref="MaxHeldRepeatTicks"/> and make the bound look self-confirming.
        /// </summary>
        public int RunLength => _runLength;

        public bool HasLastAccepted => _hasLastAccepted;

        /// <summary>A real command arrived. Resets the hold budget and the run.</summary>
        public SimPlayerCommand Observe(in SimPlayerCommand command)
        {
            _lastAccepted = command;
            _hasLastAccepted = true;
            _heldTicks = 0;
            _runLength = 0;
            return command;
        }

        /// <summary>
        /// No command for <paramref name="tick"/>. Returns what to simulate, sets
        /// <paramref name="code"/> to <see cref="SimDiagnosticCode.CommandMissing"/> EVERY TIME —
        /// the tick is missing whether or not the policy papers over it, and a diagnostic that
        /// fired only when the hold expired would under-report the condition by
        /// <see cref="MaxHeldRepeatTicks"/> — and reports which arm ran.
        ///
        /// <para>THE HELD COMMAND KEEPS ITS ORIGINAL SEQUENCE and takes the CURRENT tick. It is
        /// not a new command and must NEVER be enqueued or offered to
        /// <see cref="PlayerCommandValidator"/> — see this type's C-D2-4 paragraph.</para>
        ///
        /// <para>WEAPON SLOT IS HELD, NOT ZEROED, and the reason is D-1's: the slot is an ABSOLUTE
        /// LEVEL, not an edge. Zeroing it on a dropped packet would deselect the player's weapon
        /// for a tick, which is a far larger visible fault than the missing input — the same
        /// argument that keeps yaw held below.</para>
        /// </summary>
        public SimPlayerCommand ResolveMissing(
            EntityId entity, uint tick, out SimDiagnosticCode code, out MissingCommandPolicy arm)
        {
            code = SimDiagnosticCode.CommandMissing;
            if (_runLength < int.MaxValue) _runLength++;

            bool canHold =
                _policy == MissingCommandPolicy.HoldLastInput &&
                _hasLastAccepted &&
                _heldTicks < _maxHeldRepeatTicks;

            if (!canHold)
            {
                arm = MissingCommandPolicy.ZeroInput;

                // Neutral: zero movement, buttons RELEASED, ORIENTATION AND SLOT PRESERVED.
                // Zeroing yaw would snap the avatar's facing to due north on a dropped packet,
                // which is a far larger visible fault than the missing input itself. This is what
                // D-1's bridge already did through ClearExternalInput, which left the transform
                // alone and only cleared move/space/ski/fire.
                return new SimPlayerCommand(
                    entity,
                    tick,
                    _hasLastAccepted ? _lastAccepted.Sequence : (ushort)0,
                    0f,
                    0f,
                    _hasLastAccepted ? _lastAccepted.YawDegrees : 0f,
                    _hasLastAccepted ? _lastAccepted.PitchDegrees : 0f,
                    false,
                    false,
                    false,
                    // v13 action levels are RELEASED by the zero arm, exactly like fire. A
                    // released level can only ever produce a RELEASE edge on the consumer side,
                    // never a press, so the neutral arm cannot toggle a pack or throw a grenade.
                    false,
                    false,
                    false,
                    false,
                    _hasLastAccepted ? _lastAccepted.WeaponSlot : (byte)0);
            }

            arm = MissingCommandPolicy.HoldLastInput;
            _heldTicks++;

            // Same LEVEL bits, so the derived pressed edge is NECESSARILY zero: the landed
            // deriver is `if (held && !_fireHeld) _triggerQueued = true`, and ButtonEdges.Pressed
            // states the same arithmetic over CommandButton. §C16's "pressed edges are never
            // synthesized and never repeated" is discharged by the representation; there is no
            // masking step here that could be omitted, and no test that could pass while the
            // property is false.
            return new SimPlayerCommand(
                entity,
                tick,
                _lastAccepted.Sequence,
                _lastAccepted.MoveX,
                _lastAccepted.MoveY,
                _lastAccepted.YawDegrees,
                _lastAccepted.PitchDegrees,
                _lastAccepted.SpaceHeld,
                _lastAccepted.SkiHeld,
                _lastAccepted.FireHeld,
                // v13: the four action levels are REPEATED, not zeroed, for the same reason the
                // fire level is. Repeating them yields a pressed edge of exactly zero; ZEROING
                // one and then seeing the real level return high would manufacture a SECOND
                // press, which is the toggle-spam failure §C16 forbids.
                _lastAccepted.PackHeld,
                _lastAccepted.GrenadeHeld,
                _lastAccepted.MineHeld,
                _lastAccepted.InteractHeld,
                _lastAccepted.WeaponSlot);
        }
    }
}
