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
                return;
            }

            int elapsed = TickMath.Distance(serverTick, _lastGrantedTick);
            if (elapsed <= 0) return;
            if (elapsed > 256) elapsed = 256;
            for (int i = 0; i < elapsed; i++) _validator.BeginTick();
            _lastGrantedTick = serverTick;
        }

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
        public int Submit(
            in PlayerCommandPacketMessage message,
            bool senderMatchesOwner,
            uint serverTick,
            Func<SimPlayerCommand, SimCommandEnqueueResult> enqueue,
            Action<SimDiagnosticCode, ushort> report)
        {
            if (enqueue == null) throw new ArgumentNullException(nameof(enqueue));

            // 1. Sender identity, before anything is parsed or charged. A packet from the wrong
            //    client is not this client's traffic and must not touch this client's budget —
            //    otherwise a third party throttles a victim by spoofing volume.
            if (!senderMatchesOwner)
            {
                report?.Invoke(SimDiagnosticCode.CommandSenderMismatch, 0);
                return 0;
            }

            GrantThrough(serverTick);

            // 2. Bytes, charged whether or not the payload parses. This is the denial-of-service
            //    edge: a byte budget charged only on successful parse is a budget an attacker
            //    never touches.
            SimDiagnosticCode byteCode =
                _validator.ChargePacketBytes((uint)PlayerCommandPacketCodec.ByteSize);
            if (byteCode != SimDiagnosticCode.None)
            {
                report?.Invoke(byteCode, 0);
                return 0;
            }

            // 3. Structural decode, already performed by the serializer.
            if (message.DecodeCode != SimDiagnosticCode.None)
            {
                report?.Invoke(message.DecodeCode, 0);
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
            if (!_hasTickBase)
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
                CommandValidationResult result = _validator.Accept(command, RebaseInverse(serverTick));

                if (!result.Accepted)
                {
                    // A duplicate is REPORTED, not silently swallowed: under §C2 redundancy it is
                    // the expected case, and its rate is the health signal for how much of the
                    // redundancy is doing work. reason-codes.tsv rates command_duplicate `info`
                    // for exactly this reason.
                    report?.Invoke(result.Code, command.Sequence);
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
                        report?.Invoke(enqueueResult.Code, command.Sequence);
                    continue;
                }

                report?.Invoke(
                    enqueueResult.DroppedOldest
                        ? SimDiagnosticCode.CommandQueueOverflow
                        : SimDiagnosticCode.None,
                    command.Sequence);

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
                command.WeaponSlot);
    }
}
