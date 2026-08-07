using System;

namespace Tarsiege.Simulation
{
    /// <summary>
    /// Estimates which server tick the client should STAMP on the command it sends now, so the
    /// command arrives at or just before the server reaches that tick.
    ///
    /// <para>REPLACES D-1's REBASE-ONCE BRIDGE (<c>PlayerCommandIngress</c>'s
    /// <c>_tickBase</c>/<c>RebaseInverse</c> pair), which is marked in its own code as the
    /// interim shape and whose two accepted consequences were named there: rate drift between two
    /// wall clocks over a long match, and a base established one tick late if the client hitches
    /// at connect.</para>
    ///
    /// <para><b>WHAT THIS TYPE IS FOR, IN THE ORDER THE EVIDENCE SUPPORTS.</b> The D-2 proposal
    /// argued this type from D-1's 456 <c>command_future</c> rejections, read as one-sided
    /// accumulating drift. <b>That reading was FALSIFIED by re-deriving the number from the
    /// archived trace</b> (<c>docs/proposed/phase-d-2/BUNDLE_PLAN.md</c> §3): all 456 came from a
    /// 0.97 s window in which the server's simulation host was LATCHED FATAL, and the client's own
    /// stamp is flat to ±0.5 ticks across 55 s. So the argument is re-ordered and stated honestly:
    /// <list type="number">
    /// <item><b>Survive an authority discontinuity without the stamp running away.</b> A stall, a
    /// rebind or a host migration steps the observed server tick. A rebase-once bridge turns that
    /// step into an unbounded, permanent rejection run — measured, at 456 then 786. Bounded slew
    /// turns it into a ramp the acceptance window absorbs, and the only visible signal is the
    /// reported slew magnitude.</item>
    /// <item><b>Jitter absorption.</b> Ordinary sample noise in the observed tick.</item>
    /// <item><b>Drift correction.</b> Designed for, and <b>UNOBSERVED</b> in any archived
    /// evidence. Kept because two independent wall clocks do drift eventually, not because
    /// anything measured says they have.</item>
    /// </list></para>
    ///
    /// <para>SLEW, NEVER JUMP. A jump to a newly observed offset re-stamps in-flight commands'
    /// successors into a different window and produces a burst of CommandFuture or CommandStale
    /// rejections that look exactly like packet loss in a trace.</para>
    ///
    /// <para>IT MUST MOVE IN BOTH DIRECTIONS, which the rebase bridge cannot. That is why
    /// <see cref="EstimateSendTick"/> returns a TARGET rather than a delta: a one-sided corrector
    /// would fix one failure and create its mirror image.</para>
    ///
    /// <para><b>⚠ THE ESTIMATOR NEVER RESTAMPS A QUEUED OR SENT COMMAND. IT MOVES ONLY THE NEXT
    /// SEND.</b> (Review condition C-D2-2.) This is a contract, not a convention, and the reason
    /// is D-3's: the client's command history ring is keyed by <i>the stamps actually sent</i>,
    /// and D-3's reconciliation REPLAYS them. A history entry whose stamp was revised after the
    /// fact replays against a tick the server never saw that command at, so a corrector that
    /// "fixes up" the ring would silently corrupt every prediction built on it. The contract is
    /// discharged STRUCTURALLY rather than by discipline: this type's entire state is three
    /// scalars, it holds no reference to any command or ring, and no member of its public surface
    /// accepts or returns a command type — so there is no channel through which an already-issued
    /// stamp could be revised. <c>ClientTickEstimatorTests</c> asserts that by reflection over the
    /// public surface, and asserts stamp stability across later observations, rather than trusting
    /// this paragraph.</para>
    ///
    /// <para>Only the STAMP lives in this assembly. The send CADENCE is a different problem with
    /// the same cause and rides <c>NetworkTickSystem.Tick</c> in the Networking assembly, because
    /// A2-001 forbids <c>Time.</c> and <c>NetworkManager</c> inside the simulation boundary
    /// (Tools/boundary/a2/forbidden-apis.tsv, id TIME).</para>
    ///
    /// <para><b>Q5, RULED: this is a FIRST-CLASS type, not a thin adapter over NGO's estimate.</b>
    /// Moving the cadence onto <c>NetworkTickSystem.Tick</c> hands the client a tick counter NGO
    /// already estimates against the server, and the proposal left open whether the stamp should
    /// then come from NGO instead. It must not. <b>NGO's tick is a metronome, never a clock:</b>
    /// it answers "when do I send", which is scheduling, and this type answers "what tick do I
    /// claim", which is protocol. Taking the stamp from NGO would make every acceptance decision
    /// on the server a function of a third party's sync quality, with no bound this project
    /// declares and no diagnostic when it moves.</para>
    /// </summary>
    public sealed class ClientTickEstimator
    {
        /// <summary>
        /// Maximum estimate movement per update, in ticks.
        ///
        /// <para><b>PROPOSED-UNMEASURED.</b> The D-2 proposal claimed this was "now argued from
        /// data rather than chosen", on the strength of D-1's 456 <c>command_future</c>. That
        /// argument is WITHDRAWN: the 456 were produced by a latched simulation host, not by
        /// drift, so they say nothing about how fast a corrector must move (BUNDLE_PLAN.md §3.3).
        /// What remains is the §C2 window geometry, which is real but weaker: 1 tick per update
        /// converges at 60 ticks/s, retiring a full 12-tick rewind window's worth of error in
        /// 200 ms. No evidence says 1 RATHER THAN 2, and the cost of being wrong at 1 is slower
        /// convergence rather than rejected commands, so the conservative end is taken.</para>
        ///
        /// <para>This const IS a surface atom — the fourth of D-2's four. It is a const rather
        /// than a constructor argument because it is a CONTRACT: a peer that slews faster than
        /// its counterpart is a peer whose stamps mean something different. Tuning values stay
        /// constructor arguments; see <c>MissingCommandResolver</c>'s bound.</para>
        /// </summary>
        public const int MaxSlewTicksPerUpdate = 1;

        [SimField(SimFieldClass.SimConfig)] readonly ushort _tickRate;

        [SimField(SimFieldClass.SimState)] uint _estimate;
        [SimField(SimFieldClass.SimState)] bool _seeded;
        [SimField(SimFieldClass.SimState)] int _lastSlewTicks;
        [SimField(SimFieldClass.SimState)] long _stampsIssued;
        [SimField(SimFieldClass.SimState)] long _slewTicksTotal;

        public ClientTickEstimator(ushort tickRate)
        {
            if (tickRate == 0) throw new ArgumentOutOfRangeException(nameof(tickRate));
            _tickRate = tickRate;
        }

        /// <summary>
        /// Ticks the last update moved the estimate. Report through the trace — it is the signal
        /// that distinguishes "the link is bad" from "our clock estimate is moving", which a
        /// rejection count alone cannot, and which the D-1 bridge could not produce at all.
        /// </summary>
        public int LastSlewTicks => _lastSlewTicks;

        public bool IsSeeded => _seeded;

        /// <summary>How many stamps this estimator has issued. One per send, never revised.</summary>
        public long StampsIssued => _stampsIssued;

        /// <summary>Cumulative absolute slew, in ticks. The run-level convergence signal.</summary>
        public long SlewTicksTotal => _slewTicksTotal;

        /// <summary>
        /// The stamp most recently ISSUED. Exposed for tracing only: reading it cannot change it,
        /// and nothing in this type can revise it once <see cref="EstimateSendTick"/> has
        /// returned. See the type's C-D2-2 paragraph.
        /// </summary>
        public uint LastIssuedTick => _estimate;

        /// <summary>
        /// Folds one observation into the estimate and returns the tick to stamp on THE NEXT
        /// COMMAND. Never on a command already produced (C-D2-2).
        ///
        /// <para>The target is <c>observedServerTick + ceil(rtt/2 in ticks) + 1</c>: half the
        /// round trip is the one-way delay the command still has to travel, and the +1 is the
        /// tick boundary it must not miss. CEILING rather than rounding, because under-shooting
        /// produces a STALE command (rejected, input lost) while over-shooting produces a command
        /// that WAITS ONE TICK IN THE QUEUE — and since D-1 the wait is real rather than
        /// hypothetical: the tick-keyed drain retains a future command in the ring instead of
        /// applying it early or dropping it (SimCommandQueue.cs:356-362). The asymmetry of the two
        /// failures is the whole argument, and D-1 made the cheap side genuinely cheap.</para>
        ///
        /// <para>A non-finite or negative <paramref name="rttSeconds"/> contributes ZERO lead
        /// rather than throwing: this runs on the client, off a transport-supplied number, and an
        /// exception here would take out the send path over a bad sample.</para>
        /// </summary>
        public uint EstimateSendTick(uint observedServerTick, double rttSeconds)
        {
            int leadTicks = 0;
            if (rttSeconds > 0d && !double.IsNaN(rttSeconds) && !double.IsInfinity(rttSeconds))
            {
                double halfTripTicks = rttSeconds * 0.5d * _tickRate;

                // Clamp before casting: a transport reporting an absurd RTT must not be able to
                // produce an int overflow in the cast, which is unspecified for out-of-range
                // doubles in an unchecked context.
                if (halfTripTicks > _tickRate) halfTripTicks = _tickRate; // cap the lead at 1 s
                leadTicks = (int)Math.Ceiling(halfTripTicks);
            }

            uint target = unchecked(observedServerTick + (uint)leadTicks + 1u);

            if (!_seeded)
            {
                // The first observation is a SEED, not a slew. Slewing from an arbitrary initial
                // value would take (target / MaxSlewTicksPerUpdate) updates to reach a usable
                // estimate, during which every command is rejected. This is the one thing D-1's
                // rebase bridge got right and this type must not lose.
                _seeded = true;
                _estimate = target;
                _lastSlewTicks = 0;
                _stampsIssued++;
                return _estimate;
            }

            int error = TickMath.Distance(target, _estimate);
            int step = error > MaxSlewTicksPerUpdate ? MaxSlewTicksPerUpdate
                     : error < -MaxSlewTicksPerUpdate ? -MaxSlewTicksPerUpdate
                     : error;

            _estimate = unchecked((uint)((long)_estimate + step));
            _lastSlewTicks = step;
            _slewTicksTotal += step < 0 ? -step : step;
            _stampsIssued++;
            return _estimate;
        }

        /// <summary>
        /// Advances the estimate by one tick without an observation, for the ticks between
        /// samples. Separate from <see cref="EstimateSendTick"/> so that "I observed the server"
        /// and "time passed" cannot be confused — conflating them is how an estimator drifts by
        /// exactly one tick per missing sample and never reports it.
        ///
        /// <para>Does NOT count as an issued stamp: nothing is sent here.</para>
        /// </summary>
        public uint AdvanceOneTick()
        {
            if (!_seeded) return 0u;
            _estimate = unchecked(_estimate + 1u);
            _lastSlewTicks = 0;
            return _estimate;
        }
    }
}
