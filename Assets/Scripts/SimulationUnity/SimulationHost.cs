using System;
using Tarsiege.Simulation;
using UnityEngine;

namespace Tarsiege.SimulationUnity
{
    /// <summary>
    /// The process's serial 60 Hz simulation host. One pipeline pass contains two explicit
    /// movement substep systems. Accumulator debt is retained; partial-tick failures latch
    /// fatal and can never be retried or skipped.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("Let Gravity Wait/Simulation Host")]
    public sealed class SimulationHost : MonoBehaviour
    {
        [SimField(SimFieldClass.SimConfig)]
        [SerializeField] int maxCatchUpTicks = 8;
        [SimField(SimFieldClass.SimConfig)]
        [SerializeField] bool advanceInUpdate = true;
        [SimField(SimFieldClass.SimConfig)]
        [SerializeField] ulong matchSeed = 1UL;

        [SimField(SimFieldClass.SimConfig)]
        readonly SimPipeline _pipeline = new SimPipeline();

        [SimField(SimFieldClass.SimConfig)]
        SimContextFactory _contexts;
        [SimField(SimFieldClass.SimConfig)]
        SimCommandQueue _commands;
        [SimField(SimFieldClass.SimConfig)]
        ISimFrameClock _clock;
        [SimField(SimFieldClass.Presentation)]
        ISimRenderInterpolator _interpolator;

        [SimField(SimFieldClass.SimState)]
        double _accumulator;
        [SimField(SimFieldClass.SimState)]
        SimTick _tick;
        [SimField(SimFieldClass.DerivedCache)]
        long _completedTicks;
        [SimField(SimFieldClass.Presentation)]
        long _publishedDrops;
        [SimField(SimFieldClass.Presentation)]
        long _publishedDuplicates;
        [SimField(SimFieldClass.Presentation)]
        Exception _fatalException;
        [SimField(SimFieldClass.DerivedCache)]
        int _ingestSystemCount;
        [SimField(SimFieldClass.DerivedCache)]
        int _firstMovementSystemCount;
        [SimField(SimFieldClass.DerivedCache)]
        int _secondMovementSystemCount;

        [SimField(SimFieldClass.DerivedCache)]
        static SimulationHost s_BoundHost;
        [SimField(SimFieldClass.Presentation)]
        IAuthoritativeCompletedTickObserver _completedTickObserver;
        [SimField(SimFieldClass.DerivedCache)]
        ulong _sessionGeneration;
        [SimField(SimFieldClass.DerivedCache)]
        static ulong s_NextSessionGeneration;


        /// <summary>
        /// Whether ANY serial host is currently bound in this process. Exposed so a test
        /// fixture that loads the shipping scene can assert, by name, that it left the
        /// world as it found it — the alternative is that the next fixture discovers the
        /// leak by throwing "A process may bind exactly one serial SimulationHost" and
        /// the failure lands on innocent code.
        /// </summary>
        public static bool IsBoundInProcess => s_BoundHost != null;

        public SimPipeline Pipeline => _pipeline;
        public SimCommandQueue Commands => _commands;
        public SimContextFactory Contexts => _contexts;
        public bool IsBound => _contexts != null;
        public int SystemCount => _pipeline.SystemCount;
        public bool IsSealed => _pipeline.IsSealed;
        public bool IsFatal => _fatalException != null;
        public Exception FatalException => _fatalException;
        public SimTick CurrentTick => _tick;
        public long CompletedTickCount => _completedTicks;
        public double PendingSeconds => _accumulator;
        public ulong MatchSeed => matchSeed;

        public ulong SessionGeneration => _sessionGeneration;


        public int MaxCatchUpTicks
        {
            get => maxCatchUpTicks;
            set
            {
                if (value < 1) throw new ArgumentOutOfRangeException(nameof(value));
                maxCatchUpTicks = value;
            }
        }

        public bool AdvanceInUpdate
        {
            get => advanceInUpdate;
            set => advanceInUpdate = value;
        }

        public static double TickSeconds =>
            1.0 / SimulationProtocol.AuthoritativeTickRate;

        public float InterpolationAlpha =>
            Mathf.Clamp01((float)(_accumulator / TickSeconds));

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            s_BoundHost = null;
            s_NextSessionGeneration = 0UL;
            SimTickScope.ResetStatics();
        }

        void OnDestroy()
        {
            if (s_BoundHost == this) s_BoundHost = null;
        }

        public void Bind(
            SimContextFactory contexts,
            SimCommandQueue commands,
            ISimFrameClock clock,
            ISimRenderInterpolator interpolator = null)
        {
            if (_pipeline.IsSealed)
                throw new InvalidOperationException("A sealed host cannot be rebound.");
            if (_contexts != null)
                throw new InvalidOperationException("The simulation host is already bound.");
            if (s_BoundHost != null && s_BoundHost != this)
                throw new InvalidOperationException(
                    "A process may bind exactly one serial SimulationHost.");

            _contexts = contexts ?? throw new ArgumentNullException(nameof(contexts));
            _commands = commands ?? throw new ArgumentNullException(nameof(commands));
            _clock = clock ?? throw new ArgumentNullException(nameof(clock));
            _interpolator = interpolator;
            s_BoundHost = this;
            _sessionGeneration = unchecked(++s_NextSessionGeneration);
            if (_sessionGeneration == 0UL)
                _sessionGeneration = unchecked(++s_NextSessionGeneration);

        }

public void BindCompletedTickObserver(
            IAuthoritativeCompletedTickObserver observer)
        {
            if (_contexts == null)
                throw new InvalidOperationException(
                    "A completed-tick observer may only bind after the host session.");
            if (_completedTicks != 0L)
                throw new InvalidOperationException(
                    "A completed-tick observer must bind before the first logical tick.");
            if (_contexts.Authority != SimulationAuthority.Server ||
                _contexts.ExecutionMode != SimulationExecutionMode.Live)
                throw new InvalidOperationException(
                    "Only a live server host may publish authoritative completed ticks.");
            _completedTickObserver = observer ??
                throw new ArgumentNullException(nameof(observer));
        }


        public void Register(ISimSystem system)
        {
            if (system == null) throw new ArgumentNullException(nameof(system));
            _pipeline.Register(system);

            if (system is SimCommandIngestSystem) _ingestSystemCount++;
            if (system is SimMovementSubstepSystem)
            {
                if (system.Stage == SimStage.MovementSubstep1) _firstMovementSystemCount++;
                if (system.Stage == SimStage.MovementSubstep2) _secondMovementSystemCount++;
            }
        }

        void Update()
        {
            if (!advanceInUpdate) return;
            if (_contexts == null)
                throw new InvalidOperationException("An enabled production host is unbound.");

            Advance(_clock.ElapsedSeconds);
            _interpolator?.ApplyRenderAlpha(InterpolationAlpha);
        }

public int Advance(double elapsedSeconds)
        {
            if (double.IsNaN(elapsedSeconds) ||
                double.IsInfinity(elapsedSeconds) ||
                elapsedSeconds < 0d)
                throw new ArgumentOutOfRangeException(
                    nameof(elapsedSeconds), "Elapsed time must be finite and nonnegative.");
            if (_fatalException != null)
                throw new InvalidOperationException(
                    "The simulation host is fatally latched after a partial tick.",
                    _fatalException);
            EnsureReadyAndSealed();

            double accumulated = _accumulator + elapsedSeconds;
            if (double.IsNaN(accumulated) || double.IsInfinity(accumulated))
                throw new ArgumentOutOfRangeException(
                    nameof(elapsedSeconds), "Elapsed time overflowed the accumulator.");
            _accumulator = accumulated;

            SimTick tickBeforeAdvance = _tick;
            int ran = 0;
            while (_accumulator >= TickSeconds && ran < maxCatchUpTicks)
            {
                SimTick candidateTick = _tick.Next();
                try
                {
                    SimContext context = _contexts.Create(candidateTick);
                    if (_contexts.Events is SimulationEventRouter eventRouter)
                        eventRouter.BeginTick(context);
                    using (SimTickScope.Enter())
                        _pipeline.Tick(context);
                }
                catch (Exception exception)
                {
                    _fatalException = exception;
                    try
                    {
                        _contexts.Diagnostics.Counter(SimMetrics.FatalTickExceptions, 1L);
                    }
                    catch
                    {
                        // The original tick failure is the fatal cause.
                    }

                    throw new InvalidOperationException(
                        "A partial simulation tick failed; the host is now latched fatal.",
                        exception);
                }

                // Commit the logical clock only after the entire pipeline succeeds.
                _tick = candidateTick;
                _accumulator -= TickSeconds;
                _completedTicks++;
                ran++;
            }

            ISimDiagnostics diagnostics = _contexts.Diagnostics;
            if (ran > 0) diagnostics.Counter(SimMetrics.TicksCompleted, ran);

            int backlog = 0;
            if (_accumulator >= TickSeconds)
            {
                double owed = Math.Floor(_accumulator / TickSeconds);
                backlog = owed > int.MaxValue ? int.MaxValue : (int)owed;
                diagnostics.Counter(SimMetrics.TickOverrunBacklogTicks, backlog);
            }

            // E8 consumes every committed logical tick in order. Backlog belongs only to
            // the final tick of this Advance: the catch-up cap is known to be exhausted only
            // after the batch finishes. Earlier ticks are still reported as healthy, so the
            // policy never infers a skipped logical tick or aborts at a tick the host ran past.
            if (_completedTickObserver != null && ran > 0)
            {
                for (int i = 1; i <= ran; i++)
                {
                    SimTick completed = new SimTick(
                        unchecked(tickBeforeAdvance.Value + (ulong)i));
                    _completedTickObserver.OnAuthoritativeCompletedTick(
                        completed,
                        i == ran ? backlog : 0,
                        _contexts.Authority,
                        _contexts.ExecutionMode,
                        _sessionGeneration);
                }
            }

            PublishCommandCounters(diagnostics);
            return ran;
        }

public SimCommandQueueResetResult ResetPending(SimCommandQueueResetReason reason)
        {
            _accumulator = 0d;
            if (_commands == null)
                throw new InvalidOperationException("Cannot reset an unbound command queue.");

            SimCommandQueueResetResult reset = _commands.Reset(reason);
            if (_contexts != null && reset.DiscardedCommandCount > 0)
                _contexts.Diagnostics.Counter(
                    SimMetrics.CommandsDiscardedByReset,
                    reset.DiscardedCommandCount);
            return reset;
        }

        void EnsureReadyAndSealed()
        {
            if (_contexts == null || _commands == null || _clock == null)
                throw new InvalidOperationException("The production SimulationHost is unbound.");
            if (maxCatchUpTicks < 1)
                throw new InvalidOperationException("maxCatchUpTicks must be positive.");

            if (!_pipeline.IsSealed)
            {
                if (_pipeline.SystemCount == 0)
                    throw new InvalidOperationException(
                        "A production SimulationHost cannot seal a zero-system pipeline.");
                if (_ingestSystemCount != 1)
                    throw new InvalidOperationException(
                        "The pipeline requires exactly one command-ingest system.");
                if (_firstMovementSystemCount != 1 || _secondMovementSystemCount != 1)
                    throw new InvalidOperationException(
                        "The pipeline requires exactly one system at each movement substep.");
                _pipeline.Seal();
            }
        }

        void PublishCommandCounters(ISimDiagnostics diagnostics)
        {
            long drops = _commands.DroppedOldestCount;
            if (drops != _publishedDrops)
            {
                diagnostics.Counter(SimMetrics.CommandsDroppedOldest, drops - _publishedDrops);
                _publishedDrops = drops;
            }

            long duplicates = _commands.DuplicateCount;
            if (duplicates != _publishedDuplicates)
            {
                diagnostics.Counter(SimMetrics.CommandsDuplicate, duplicates - _publishedDuplicates);
                _publishedDuplicates = duplicates;
            }
        }
    }
}
