using System;
using Tarsiege.Simulation;

namespace Tarsiege.SimulationUnity
{
    /// <summary>The single construction site for every capability visible to a tick.</summary>
    public sealed class SimContextFactory
    {
        [SimField(SimFieldClass.SimConfig)]
        readonly SimulationConfig _config;
        [SimField(SimFieldClass.SimConfig)]
        readonly SimulationAuthority _authority;
        [SimField(SimFieldClass.SimConfig)]
        readonly SimulationExecutionMode _executionMode;
        [SimField(SimFieldClass.SimConfig)]
        readonly IDeterministicRngStreams _rng;
        [SimField(SimFieldClass.SimConfig)]
        readonly ISimWorldQuery _world;
        [SimField(SimFieldClass.SimConfig)]
        readonly IEntityLifecycle _lifecycle;
        [SimField(SimFieldClass.SimConfig)]
        readonly ISimMutationSink _mutations;
        [SimField(SimFieldClass.SimConfig)]
        readonly ISimEventSink _events;
        [SimField(SimFieldClass.SimConfig)]
        readonly ISimDiagnostics _diagnostics;

        public SimulationConfig Config => _config;
        public SimulationAuthority Authority => _authority;
        public SimulationExecutionMode ExecutionMode => _executionMode;
        public ISimDiagnostics Diagnostics => _diagnostics;
        public IEntityLifecycle Lifecycle => _lifecycle;
        public ISimEventSink Events => _events;

        public SimContextFactory(
            SimulationConfig config,
            SimulationAuthority authority,
            SimulationExecutionMode executionMode,
            IDeterministicRngStreams rng,
            ISimWorldQuery world,
            IEntityLifecycle lifecycle,
            ISimMutationSink mutations,
            ISimEventSink events,
            ISimDiagnostics diagnostics)
        {
            if (!Enum.IsDefined(typeof(SimulationAuthority), authority))
                throw new ArgumentOutOfRangeException(
                    nameof(authority), "Authority must be declared explicitly.");
            if (!Enum.IsDefined(typeof(SimulationExecutionMode), executionMode))
                throw new ArgumentOutOfRangeException(
                    nameof(executionMode), "Execution mode must be declared explicitly.");
            if (config.ProtocolVersion != SimulationProtocol.Version)
                throw new ArgumentException("Simulation protocol version mismatch.", nameof(config));
            if (config.TickRate != SimulationProtocol.AuthoritativeTickRate)
                throw new ArgumentException("The live host must run at the authoritative 60 Hz rate.", nameof(config));
            if (config.MovementSubsteps != SimulationProtocol.MovementSubsteps)
                throw new ArgumentException("The live host requires exactly two movement substeps.", nameof(config));
            if (executionMode == SimulationExecutionMode.Live && IsZero(config.ContentHash))
                throw new ArgumentException(
                    "A live SimulationConfig requires an explicit nonzero content hash.",
                    nameof(config));

            _config = config;
            _authority = authority;
            _executionMode = executionMode;
            _rng = rng ?? throw new ArgumentNullException(nameof(rng));
            _world = world ?? throw new ArgumentNullException(nameof(world));
            _lifecycle = lifecycle ?? throw new ArgumentNullException(nameof(lifecycle));
            _mutations = mutations ?? throw new ArgumentNullException(nameof(mutations));
            _events = events ?? throw new ArgumentNullException(nameof(events));
            _diagnostics = diagnostics ?? throw new ArgumentNullException(nameof(diagnostics));
        }

        public SimContext Create(SimTick tick) =>
            new SimContext(
                new SimTime(tick, _config.TickRate, _config.MovementSubsteps),
                SimStage.AcceptAndValidateCommands,
                _authority,
                _executionMode,
                _rng,
                _world,
                _lifecycle,
                _mutations,
                _events,
                _config,
                _diagnostics);

        static bool IsZero(ContentHash256 hash) =>
            hash.A == 0UL && hash.B == 0UL && hash.C == 0UL && hash.D == 0UL;
    }
}
