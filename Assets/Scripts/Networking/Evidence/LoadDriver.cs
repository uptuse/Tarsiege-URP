using System;
using Tarsiege.Simulation;

namespace Tarsiege.Networking
{
    /// <summary>
    /// The single command-boundary seam used by <see cref="LoadDriver"/>. Production
    /// composition must bind this to the same owner command enqueue used by human input; it
    /// must not bind directly to an RPC, motor, weapon, or simulation queue.
    /// </summary>
    public delegate void PlayerCommandEnqueue(in PlayerCommand command);

    /// <summary>
    /// Translates ONE owner-side cadence observation into the contiguous driver tick that
    /// <see cref="LoadDriver.TryBuild"/> requires.
    ///
    /// <para>The owner has two cadence clocks and which one is live is NOT fixed for the
    /// object's lifetime: NGO's <c>NetworkTickSystem.LocalTime</c> while the tick cadence is
    /// subscribed, and the send counter behind <c>Update</c>'s wall-clock fallback otherwise.
    /// The difference between those two clocks is not a number of missed commands, so handing
    /// it to the driver's gap detector asks a correct refusal the wrong question. NGO also
    /// resets its own tick system on its own: <c>NetworkTimeSystem.Advance</c> past the 200 ms
    /// hard-reset threshold calls <c>NetworkTickSystem.Reset</c>, after which LocalTime.Tick
    /// jumps forward or backward — on a shipping client, with the subscription healthy.</para>
    ///
    /// <para>Every such jump is a REBASE, and every rebase is COUNTED, so "the clock jumped"
    /// stays observable instead of being swallowed. What is NOT relaxed: a duplicate
    /// observation still mints nothing, and the driver tick is still strictly +1 per emitted
    /// command, so <see cref="LoadDriver"/>'s skip/regression refusal keeps policing the
    /// caller it exists to police — one that mis-drives its own cadence.</para>
    /// </summary>
    public sealed class LoadDriverCadence
    {
        uint _driverTick;
        uint _observed;
        bool _fromNetworkTick;
        bool _hasObservation;

        /// <summary>Rebases caused by the cadence clock changing which clock it is.</summary>
        public int SourceChangeCount { get; private set; }

        /// <summary>Rebases caused by one clock jumping (an NGO reset) rather than ticking.</summary>
        public int DiscontinuityCount { get; private set; }

        /// <summary>The driver tick last handed out. Contiguous by construction.</summary>
        public uint DriverTick => _driverTick;

        /// <summary>
        /// False for a duplicate observation — the render-frame repeat, answered BEFORE the
        /// caller mints anything.
        /// </summary>
        public bool TryAdvance(bool fromNetworkTick, uint observed, out uint driverTick)
        {
            if (_hasObservation)
            {
                if (fromNetworkTick != _fromNetworkTick)
                {
                    SourceChangeCount++;
                }
                else if (observed == _observed)
                {
                    driverTick = _driverTick;
                    return false;
                }
                else if (TickMath.Distance(observed, _observed) != 1)
                {
                    DiscontinuityCount++;
                }
            }

            _hasObservation = true;
            _fromNetworkTick = fromNetworkTick;
            _observed = observed;
            _driverTick = unchecked(_driverTick + 1u);
            driverTick = _driverTick;
            return true;
        }

        /// <summary>Forgets the observation history so a respawned owner does not read the
        /// previous life's clock as a duplicate.</summary>
        public void Reset()
        {
            _hasObservation = false;
            SourceChangeCount = 0;
            DiscontinuityCount = 0;
        }
    }

    /// <summary>
    /// Tick-driven E4 scripted command agent. It has no render-frame update and no alternate
    /// command-returning API: advancing a tick necessarily emits through the supplied command
    /// enqueue seam.
    /// </summary>
    public sealed class LoadDriver
    {
        readonly LoadProfile _profile;
        readonly PlayerCommandEnqueue _enqueue;
        readonly ulong _seed;
        ulong _emittedCount;
        ushort _sequence;
        bool _hasEmitted;
        bool _isEmitting;
        uint _lastTick;
        PlayerCommand _lastCommand;
        CommandButton _previousButtons;
        CommandButton _lastPressedButtons;

        /// <summary>
        /// E4 cannot retire <c>B1ScenarioCoordinator</c> until the archived B1 matrix can be
        /// replayed against this replacement and shown equivalent. That frozen archive
        /// reproduction is unavailable in this workspace, so the legacy producer deliberately
        /// remains present. This is a measured-evidence blocker, not an invitation to keep two
        /// producers indefinitely.
        /// </summary>
        public static bool LegacyB1RetirementBlocked => true;

        public static string LegacyB1RetirementReason =>
            "Frozen B1 archive reproduction is unavailable; equivalence is not yet proven.";

        public LoadDriver(
            LoadProfile profile, ulong seed, PlayerCommandEnqueue enqueue,
            ushort initialSequence = 0)
            : this(profile, seed, initialSequence)
        {
            _enqueue = enqueue ?? throw new ArgumentNullException(nameof(enqueue));
        }

        /// <summary>
        /// Production builder mode. The owner command path supplies the canonical command
        /// tick and sequence, then sends the returned value through its one shared pipeline.
        /// </summary>
        public LoadDriver(
            LoadProfile profile, ulong seed, ushort initialSequence = 0)
        {
            _profile = profile ?? throw new ArgumentNullException(nameof(profile));
            _seed = seed;
            _sequence = initialSequence;
        }

        public ulong Seed => _seed;
        public ulong EmittedCount => _emittedCount;
        public bool HasEmitted => _hasEmitted;
        public uint LastTick => _lastTick;
        public PlayerCommand LastCommand => _lastCommand;
        public CommandButton PreviousButtons => _previousButtons;
        public CommandButton LastPressedButtons => _lastPressedButtons;

        /// <summary>
        /// Emits exactly one command for a new, consecutive simulation tick. A repeated call
        /// for the same tick is a render-frame duplicate and returns false without invoking the
        /// enqueue seam. A skipped or regressed tick fails closed instead of silently inventing
        /// commands for ticks the driver did not observe.
        /// </summary>
        public bool TryAdvance(uint simulationTick)
        {
            if (_enqueue == null)
                throw new InvalidOperationException(
                    "This LoadDriver was created in production builder mode.");

            ushort nextSequence = unchecked((ushort)(_sequence + 1));
            if (!TryBuild(
                    simulationTick, simulationTick, nextSequence,
                    out PlayerCommand command))
                return false;

            _isEmitting = true;
            try
            {
                _enqueue(in command);
            }
            finally
            {
                _isEmitting = false;
            }

            return true;
        }

        /// <summary>
        /// Builds at most one command for each contiguous driver tick while preserving the
        /// separately supplied authoritative stamp and owner-minted sequence. The driver tick
        /// is NGO's local cadence; it is deliberately not written onto the wire.
        /// </summary>
        public bool TryBuild(
            uint driverTick,
            uint commandTick,
            ushort sequence,
            out PlayerCommand command)
        {
            if (_isEmitting)
                throw new InvalidOperationException("LoadDriver cannot be advanced re-entrantly.");

            if (_hasEmitted)
            {
                int distance = TickMath.Distance(driverTick, _lastTick);
                if (distance == 0)
                {
                    command = default;
                    return false;
                }
                if (distance != 1)
                    throw new InvalidOperationException(
                        $"LoadDriver expected driver tick {unchecked(_lastTick + 1U)}, " +
                        $"but received {driverTick}.");
            }

            PlayerCommand candidate = _profile.CreateCommand(
                _seed, _emittedCount, commandTick, sequence);
            SimDiagnosticCode validation = candidate.ValidateFields();
            if (validation != SimDiagnosticCode.None)
                throw new InvalidOperationException(
                    $"LoadProfile produced an invalid PlayerCommand: {validation}.");

            CommandButton pressed = ButtonEdges.Pressed(candidate.Buttons, _previousButtons);
            _sequence = sequence;
            _lastTick = driverTick;
            _lastCommand = candidate;
            _lastPressedButtons = pressed;
            _previousButtons = candidate.Buttons;
            _emittedCount++;
            _hasEmitted = true;
            command = candidate;
            return true;
        }
    }
}
