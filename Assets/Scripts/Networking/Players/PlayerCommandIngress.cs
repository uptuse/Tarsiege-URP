using System;
using Tarsiege.Simulation;

namespace Tarsiege.Networking
{
    /// <summary>
    /// Everything <c>SubmitInputRpc</c> is allowed to do, in one testable object.
    ///
    /// <para>THE POINT OF THIS TYPE IS THE TEST, NOT THE ABSTRACTION. §C16 says a transport
    /// callback may "validate, parse, and enqueue. No exceptions", and an EditMode test cannot
    /// spawn a <c>NetworkBehaviour</c> to observe what the real callback touches. By giving the
    /// callback a body that is one delegated call, "the RPC mutates nothing outside the queue"
    /// and "this class mutates nothing outside the queue" become the same claim, and the second
    /// is provable in EditMode with no Netcode at all.</para>
    ///
    /// <para>BE PRECISE ABOUT WHAT THAT DOES AND DOES NOT PROVE. It proves this class is clean,
    /// and it proves the RPC is clean IF the RPC's body stays one call. Nothing stops a later
    /// edit from adding a line back — so <c>CommandIngressDisciplineTests</c> reads the source
    /// and asserts the call shape, the same cheap guardrail D-0 shipped for its refusal sites.</para>
    ///
    /// <para>THE §C16 RESIDUE THIS CLOSES, measured rather than quoted. The pre-D-1 callback
    /// wrote six fields of ingress bookkeeping straight onto the MonoBehaviour after the enqueue
    /// succeeded, plus three <c>transform.position</c> reads for a trace record — a transform
    /// sampled at an arbitrary point inside a tick, i.e. a value mid-mutation. That is a SMALLER
    /// violation than the execution map describes (the map's <c>SetExternalInput</c> anchor has
    /// been dead since the applier moved), and it is still a violation: the last accepted
    /// sequence is the server's acceptance state. It is STAGED here and COMMITTED at the tick
    /// boundary.</para>
    /// </summary>
    public sealed class PlayerCommandIngress
    {
        readonly PlayerCommandValidator _validator;
        readonly EntityId _owner;

        // Ingress bookkeeping the callback used to write straight onto the MonoBehaviour.
        // STAGED here, COMMITTED at the tick boundary. Nothing below is read by the simulation;
        // it is the server's own acceptance state.
        byte _pendingScenarioPhase;
        byte _pendingScenarioClientIndex;
        bool _hasPendingScenario;
        ushort _pendingNewestSequence;
        bool _hasPendingSequence;

        // THE D-1 TICK BRIDGE, and it is explicitly the interim shape.
        //
        // The client stamps a monotonic 60 Hz counter of its own; the server's simulation tick
        // is a free-running counter that started when the host bound. The two are in different
        // spaces, and reconciling them properly is CLOCK SYNC — D-2's `ClientTickEstimator`,
        // with bounded slew. D-1 needs the tick field to be REAL rather than decorative, so it
        // rebases once, on the first accepted command, and never slews:
        //
        //     simTick = commandTick + (firstServerTick - firstCommandTick)
        //
        // PROPOSED-UNMEASURED. Two consequences are known and accepted for this bundle: a client
        // whose wall clock runs at a slightly different rate drifts within the ±(8,12) window
        // over a long match, and a client that hitches at connect establishes its base one tick
        // late. Both are exactly what D-2's slew exists to remove, and neither can be measured
        // before commands carry a tick — which is what this bundle ships.
        uint _tickBase;
        bool _hasTickBase;

        // Rate grants are per SERVER TICK, granted on demand rather than from an Update hook, so
        // "BeginTick is called exactly once per tick" is a property of the arithmetic instead of
        // a scheduling assumption.
        uint _lastGrantedTick;
        bool _hasGranted;

        // ─────────────────────────────────────────────────────────────────────────────────────
        // D-2: THE GRANT/SPEND INSTRUMENT, and the defect it was built to localize.
        //
        // ***THE MEASUREMENT THAT PUT IT HERE.*** D-1 handed D-2 786 command_byte_limit
        // rejections against an 8192 B/s ceiling and a 3660 B/s steady state, and the plan's
        // leading hypothesis was that GrantThrough under-grants on bursty arrival. It does not:
        // it grants exactly `elapsed` ticks and then advances _lastGrantedTick, so burstiness
        // moves WHEN grants happen and never HOW MANY. Re-deriving the number from
        // Artifacts/d-1-b1-switch/runs/clean-20-01 found the real cause, and the arithmetic
        // closes to a third of a tick:
        //
        //   t=48.7126  the server's simulation host LATCHES FATAL (commit.victim_unresolved)
        //              and the authoritative tick stops. Nothing reports this.
        //   t=48.8626  every command is CommandFuture — the window is measured against a frozen
        //              serverTick while the client's stamp keeps advancing (9 ticks later,
        //              FutureTicks=8 inclusive).
        //   t=49.8318  PREDICTED bucket exhaustion: elapsed is 0 forever so BeginTick is never
        //              called again, while spends continue at 60 x 61 B. capacity 4096x60
        //              credits / (60 x 61 x 60) credits per second = 1.1191 s.
        //   t=49.8376  OBSERVED first command_byte_limit. Residual 0.0058 s = 0.35 ticks.
        //
        // SO THE DEFECT IS NOT THE CEILING AND NOT THE BURST. It is that GRANTS AND SPENDS ARE
        // METERED BY DIFFERENT CLOCKS — grants by the authoritative sim tick, spends by packet
        // arrival — and the ingress path cannot tell "no time has passed" from "the clock
        // stopped". A frozen authority silently becomes a per-client rate-limit storm attributed
        // to the client, and the trace's own `tick` event samples the transport timebase and
        // reported a healthy 60.0/s throughout. The budget numbers do not move; the SILENCE does.
        //
        // Two repairs, both here, neither a number:
        //   1. A TICK-SOURCE REGRESSION IS REPAIRED RATHER THAN LATCHED. `elapsed < 0` used to
        //      return without updating _lastGrantedTick, so a source that restarted its counter
        //      poisoned the grant path permanently. It now re-seeds and counts.
        //   2. A STALL IS REPORTED. Consecutive arrivals that observe no tick advance are counted
        //      and surfaced through the `command_budget` trace event, so the next reader gets the
        //      authority's state instead of the client's rejection count.
        // ─────────────────────────────────────────────────────────────────────────────────────
        long _grantedTicks;
        long _spentBytes;
        long _arrivals;
        int _consecutiveStalledArrivals;
        int _maxConsecutiveStalledArrivals;
        long _tickSourceRegressions;

        public PlayerCommandIngress(PlayerCommandValidator validator, EntityId owner)
        {
            _validator = validator ?? throw new ArgumentNullException(nameof(validator));
            _owner = owner;
        }

        public bool HasPendingScenario => _hasPendingScenario;
        public byte PendingScenarioPhase => _pendingScenarioPhase;
        public byte PendingScenarioClientIndex => _pendingScenarioClientIndex;
        public bool HasTickBase => _hasTickBase;
        public uint TickBase => _tickBase;

        /// <summary>
        /// Grants one tick of rate allowance for every server tick that has elapsed since the
        /// last grant, capped so a long gap cannot hand a client an unbounded windfall (the
        /// bucket clamps at capacity anyway; the cap keeps the loop bounded).
        /// </summary>
        void GrantThrough(uint serverTick)
        {
            if (!_hasGranted)
            {
                _hasGranted = true;
                _lastGrantedTick = serverTick;
                _validator.BeginTick();
                _grantedTicks++;
                return;
            }

            int elapsed = TickMath.Distance(serverTick, _lastGrantedTick);

            if (elapsed < 0)
            {
                // THE TICK SOURCE WENT BACKWARDS. Before D-2 this arm fell through the
                // `elapsed <= 0` guard WITHOUT updating _lastGrantedTick, so a source that
                // restarted its counter — a rebind, a host migration, an unbound host answering
                // 0 — left the grant path dead for the rest of the session while spends
                // continued. Re-seeding is the only outcome that is not a permanent lie: the
                // authority is where it says it is, and this client's allowance is not the place
                // to argue about it. Counted, because a regressing authority is a fact worth
                // seeing.
                _tickSourceRegressions++;
                _lastGrantedTick = serverTick;
                _consecutiveStalledArrivals = 0;
                return;
            }

            if (elapsed == 0)
            {
                // No tick has passed SINCE THE LAST ARRIVAL. Ordinary at any send rate above the
                // tick rate, and indistinguishable from a stopped authority in one sample —
                // which is the whole defect. The RUN is the discriminator, and the run is what
                // the trace now carries.
                _consecutiveStalledArrivals++;
                if (_consecutiveStalledArrivals > _maxConsecutiveStalledArrivals)
                    _maxConsecutiveStalledArrivals = _consecutiveStalledArrivals;
                return;
            }

            _consecutiveStalledArrivals = 0;
            if (elapsed > 256) elapsed = 256;
            for (int i = 0; i < elapsed; i++) _validator.BeginTick();
            _grantedTicks += elapsed;
            _lastGrantedTick = serverTick;
        }

        /// <summary>Ticks of rate allowance granted since this ingress was created.</summary>
        public long GrantedTicks => _grantedTicks;

        /// <summary>Packet bytes charged against the byte budget, accepted or not.</summary>
        public long SpentBytes => _spentBytes;

        /// <summary>Packets that reached the budget, i.e. survived the sender check.</summary>
        public long Arrivals => _arrivals;

        /// <summary>
        /// Arrivals in the CURRENT run that observed no tick advance. A healthy client at 60 Hz
        /// against a 60 Hz authority runs at 0 or 1; a stopped authority runs without bound, and
        /// that unbounded run is the signal the D-1 evidence had no way to show.
        /// </summary>
        public int ConsecutiveStalledArrivals => _consecutiveStalledArrivals;

        /// <summary>The longest such run seen. Survives the recovery, so a post-hoc read still sees it.</summary>
        public int MaxConsecutiveStalledArrivals => _maxConsecutiveStalledArrivals;

        /// <summary>Times the observed tick source moved BACKWARDS. Repaired, not latched.</summary>
        public long TickSourceRegressions => _tickSourceRegressions;

        /// <summary>Byte-budget credits remaining, and capacity. The instrument's live half.</summary>
        public ulong ByteBudgetCredits => _validator.ByteBudgetCredits;

        public ulong ByteBudgetCapacityCredits => _validator.ByteBudgetCapacityCredits;

        /// <summary>
        /// The whole of the ingress path. One call per arriving packet.
        ///
        /// <para><paramref name="senderMatchesOwner"/> is passed in rather than derived, because
        /// deriving it needs <c>RpcParams.Receive.SenderClientId</c> and <c>OwnerClientId</c> —
        /// both Netcode-side. Keeping the comparison at the call site and the CONSEQUENCE here
        /// means this class is testable without a NetworkManager while the check itself stays
        /// first, where §C15.7 ("authority is declared, never inferred") wants it.</para>
        ///
        /// <para><paramref name="report"/> receives every code, accepted or not, exactly once per
        /// command plus at most one packet-level code. It must not mutate simulation state; its
        /// only sanctioned implementation writes a trace record. Note the CODE, not the string:
        /// the caller resolves it through <see cref="SimDiagnosticCodes.ToRegisteredCode"/>,
        /// which is the one place the registered spelling lives.</para>
        ///
        /// <para>Returns the number of commands handed to <paramref name="enqueue"/> and
        /// accepted.</para>
        /// </summary>
        /// <param name="tickSourceBound">
        /// Whether <paramref name="serverTick"/> is a REAL observation of the authoritative
        /// clock. D-3b row 4b, recon (a): <c>NetworkPlayerOwnership.ServerSimTick()</c> answers
        /// <c>0</c> when no session is bound — a legal tick value and an unusable one — and the
        /// rebase below is REBASE-ONCE, so a packet arriving in that window latched
        /// <c>_tickBase = 0 - commandTick</c> and every acceptance decision for the rest of the
        /// session was measured against a base taken from nothing. The same discipline the
        /// confirmation frontier already states: <b>0 is unusable, not tick zero</b>.
        ///
        /// <para>Defaulted <c>true</c> because every other caller is a test that supplies a real
        /// tick; the one production call site passes the answer explicitly rather than relying
        /// on the default.</para>
        /// </param>
        public int Submit(
            in PlayerCommandPacketMessage message,
            bool senderMatchesOwner,
            uint serverTick,
            Func<SimPlayerCommand, SimCommandEnqueueResult> enqueue,
            Action<SimDiagnosticCode, ushort, int> report,
            bool tickSourceBound = true)
        {
            if (enqueue == null) throw new ArgumentNullException(nameof(enqueue));

            // 1. Sender identity, before anything is parsed or charged. A packet from the wrong
            //    client is not this client's traffic and must not touch this client's budget —
            //    otherwise a third party throttles a victim by spoofing volume.
            if (!senderMatchesOwner)
            {
                report?.Invoke(SimDiagnosticCode.CommandSenderMismatch, 0, 0);
                return 0;
            }

            _arrivals++;
            GrantThrough(serverTick);

            // 2. Bytes, charged whether or not the payload parses. This is the denial-of-service
            //    edge: a byte budget charged only on successful parse is a budget an attacker
            //    never touches.
            SimDiagnosticCode byteCode =
                _validator.ChargePacketBytes((uint)PlayerCommandPacketCodec.ByteSize);
            if (byteCode != SimDiagnosticCode.None)
            {
                report?.Invoke(byteCode, 0, 0);
                return 0;
            }
            _spentBytes += PlayerCommandPacketCodec.ByteSize;

            // 3. Structural decode, already performed by the serializer.
            if (message.DecodeCode != SimDiagnosticCode.None)
            {
                report?.Invoke(message.DecodeCode, 0, 0);
                return 0;
            }

            PlayerCommandPacket packet = message.Packet;

            // 4. Scenario metadata: staged, never committed here. The monotonicity and
            //    client-index checks compare against the COMMITTED server values, which live on
            //    the MonoBehaviour, so the comparison stays at the call site and this method
            //    takes the already-checked result. Left as a seam rather than re-homed, because
            //    E4 retires B1ScenarioCoordinator entirely and moving this logic now is work
            //    with a deletion date.
            _pendingScenarioPhase = packet.ScenarioPhase;
            _pendingScenarioClientIndex = packet.ScenarioClientIndex;
            _hasPendingScenario = true;

            // The tick base is established from the NEWEST command in the first packet that gets
            // this far, so a burst of redundant copies cannot rebase from an old one.
            //
            // AND ONLY FROM A BOUND TICK SOURCE (D-3b row 4b, OQ-B12bis §12(5)). The rebase is
            // REBASE-ONCE by design — nothing re-rebases on drift — so latching it from an
            // unbound host's 0 poisons every acceptance decision for the rest of the session,
            // silently and permanently. Refusing to latch costs this packet nothing that is not
            // already lost: with no bound host the enqueue below answers
            // `simulation_host_unavailable` anyway, so the commands were never going to be
            // simulated. What it buys is that the FIRST packet after the host binds establishes
            // the base, which is the packet whose serverTick means something.
            if (!_hasTickBase && tickSourceBound)
            {
                _hasTickBase = true;
                _tickBase = unchecked(serverTick - packet.C0.Tick);
            }

            // 5. Commands, OLDEST FIRST.
            //
            //    The packet is newest-first on the wire (C0 is current) and the queue must come
            //    out in tick order, so the loop runs backwards. Enqueueing newest-first would put
            //    a 4-command recovery burst into the queue in reverse and every idempotence
            //    property would still hold — which is what makes it the kind of bug that survives
            //    a test suite and shows up as jitter.
            int enqueued = 0;
            for (int i = packet.Count - 1; i >= 0; i--)
            {
                PlayerCommand command = packet[i];
                uint simTick = unchecked(command.Tick + _tickBase);

                // THE Q7 INSTRUMENT, in one line. TickWindow.IsWithin already computes exactly
                // this signed delta and throws it away; carrying it onto command_accepted and
                // command_rejected is what makes the (commandTick - serverTick) distribution
                // measurable at all. It is a TRACE-SCHEMA bump on two events, not a protocol
                // atom — no wire field moves.
                int delta = TickMath.Distance(command.Tick, RebaseInverse(serverTick));
                CommandValidationResult result = _validator.Accept(command, RebaseInverse(serverTick));

                if (!result.Accepted)
                {
                    // A duplicate is REPORTED, not silently swallowed: under §C2 redundancy it is
                    // the expected case, and its rate is the health signal for how much of the
                    // redundancy is doing work. reason-codes.tsv rates command_duplicate `info`
                    // for exactly this reason.
                    report?.Invoke(result.Code, command.Sequence, delta);
                    continue;
                }

                SimCommandEnqueueResult enqueueResult = enqueue(ToSimCommand(_owner, command, simTick));

                if (!enqueueResult.Accepted)
                {
                    // A refusal with Code == None means the ENQUEUE SITE already reported it
                    // under a name that is not a §C13 code (the harness-only
                    // `simulation_host_unavailable`). Reporting None here would resolve to
                    // "accepted", which is the exact silent-success this bundle exists to make
                    // impossible — so the one honest thing is to say nothing twice.
                    if (enqueueResult.Code != SimDiagnosticCode.None)
                        report?.Invoke(enqueueResult.Code, command.Sequence, delta);
                    continue;
                }

                report?.Invoke(
                    enqueueResult.DroppedOldest
                        ? SimDiagnosticCode.CommandQueueOverflow
                        : SimDiagnosticCode.None,
                    command.Sequence,
                    delta);

                enqueued++;
                _pendingNewestSequence = command.Sequence;
                _hasPendingSequence = true;
            }

            return enqueued;
        }

        /// <summary>
        /// The server tick expressed in the CLIENT's tick space, which is the space the window
        /// test must run in because that is the space the command was stamped in. Inverse of the
        /// rebase, and separate from it so the two directions cannot be confused.
        /// </summary>
        uint RebaseInverse(uint serverTick) => unchecked(serverTick - _tickBase);

        /// <summary>
        /// Applies staged ingress bookkeeping. Called from the tick, never from the callback.
        /// This is the method whose existence closes the §C16 residue: the six fields the
        /// callback used to write are written HERE instead.
        /// </summary>
        public bool TryCommit(out byte phase, out byte clientIndex, out ushort newestSequence)
        {
            phase = _pendingScenarioPhase;
            clientIndex = _pendingScenarioClientIndex;
            newestSequence = _pendingNewestSequence;
            bool had = _hasPendingScenario || _hasPendingSequence;
            _hasPendingScenario = false;
            _hasPendingSequence = false;
            return had;
        }

        /// <summary>
        /// Dequantizes into the simulation command type. This adapter is the whole reason D-1
        /// does not have to rewrite the applier or the ingest system.
        ///
        /// <para>TOTAL IN BOTH DIRECTIONS, and asserted so by <c>PlayerCommandTotalityTests</c>:
        /// every wire field of <see cref="PlayerCommand"/> is consumed here, and every field of
        /// <see cref="SimPlayerCommand"/> is sourced here. Two mappings are deliberately not 1:1
        /// and are named in the test's exemption list: <c>Buttons</c> fans out to three bools,
        /// and <c>Entity</c> is supplied by this facade rather than by the wire, because the
        /// sender's identity is the server's to decide (§C15.7).</para>
        /// </summary>
        internal static SimPlayerCommand ToSimCommand(
            EntityId owner, in PlayerCommand command, uint simTick) =>
            new SimPlayerCommand(
                owner,
                simTick,
                command.Sequence,
                command.MoveXUnit,
                command.MoveYUnit,
                command.YawDegrees,
                command.PitchDegrees,
                command.IsHeld(CommandButton.Jet),
                command.IsHeld(CommandButton.Ski),
                command.IsHeld(CommandButton.Fire),
                // v13 action levels. No extra validation lives here on purpose: the ONLY legal
                // values of Buttons are the ones PlayerCommand.ValidateFields already admitted
                // (anything outside DefinedMask is CommandRangeInvalid and never reaches this
                // adapter), so a per-bit check here would be a second, drifting copy of a rule
                // the codec already enforces on the bytes.
                command.IsHeld(CommandButton.Pack),
                command.IsHeld(CommandButton.Grenade),
                command.IsHeld(CommandButton.Mine),
                command.IsHeld(CommandButton.Interact),
                command.WeaponSlot);
    }
}
