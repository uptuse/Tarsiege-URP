using System;
using Tarsiege.Simulation;
using Tarsiege.SimulationUnity;

namespace Tarsiege
{
    /// <summary>
    /// The single construction site for the C4 event/lifecycle capability set of one
    /// session (§C5): one <see cref="CommittedEventLog"/>, one
    /// <see cref="SimulationEventRouter"/> over it, one
    /// <see cref="EntityLifecycleService"/> sharing one backend with the predicted
    /// registry, one <see cref="CommitAdapterSystem"/> draining the same log, and one
    /// <see cref="LocalCuePolicy"/> for layer 2b. Because every seam is wired in this
    /// constructor from the instances built here, "the commit adapter reads a different
    /// log than the router records into" is not a bug this type can express — the
    /// injection guarantee is constructive, not asserted.
    ///
    /// <para><see cref="SimulationHostBootstrap.BindSession(SimulationContentManifest,
    /// ulong, SimulationAuthority, SimulationExecutionMode, SimulationSessionCapabilities)"/>
    /// requires one of these for any session that carries events. The 4-argument
    /// overload remains the explicit no-event composition: its
    /// <c>C1Unavailable*</c> placeholders throw on first use rather than absorbing
    /// work, which is the §C9 fail-closed behaviour, not a fallback.</para>
    ///
    /// <para>Cue bounds are derived from <see cref="CommittedEventProtocol"/> rather
    /// than chosen here; a bundle cannot silently substitute an unmeasured budget.</para>
    /// </summary>
    public sealed class SimulationSessionCapabilities
    {
        [SimField(SimFieldClass.SimConfig)]
        readonly CommittedEventLog _log;
        [SimField(SimFieldClass.SimConfig)]
        readonly SimulationEventRouter _router;
        [SimField(SimFieldClass.SimConfig)]
        readonly PredictedArtifactRegistry _predictedArtifacts;
        [SimField(SimFieldClass.SimConfig)]
        readonly EntityLifecycleService _lifecycle;
        [SimField(SimFieldClass.SimConfig)]
        readonly ConfirmationFrontier _frontier;
        [SimField(SimFieldClass.SimConfig)]
        readonly CommitAdapterSystem _commitSystem;
        [SimField(SimFieldClass.SimConfig)]
        readonly LocalCuePolicy _cues;
        [SimField(SimFieldClass.SimConfig)]
        readonly LocalCuePumpSystem _cuePump;
        [SimField(SimFieldClass.SimConfig)]
        readonly IEntityInstanceResolver _instanceResolver;
        [SimField(SimFieldClass.SimConfig)]
        readonly IAuthoritativeLifecycleOrdering _lifecycleOrdering;

        [SimField(SimFieldClass.SimConfig)]
        readonly IDynamicColliderRegistrar _colliderRegistrar;

        public CommittedEventLog Log => _log;

        /// <summary>The session's only <see cref="ISimEventSink"/>. Install on the context factory.</summary>
        public SimulationEventRouter Router => _router;

        public PredictedArtifactRegistry PredictedArtifacts => _predictedArtifacts;

        /// <summary>The session's only <see cref="IEntityLifecycle"/>. Install on the context factory.</summary>
        public EntityLifecycleService Lifecycle => _lifecycle;

        /// <summary>Acknowledgement frontier the transport advances; the commit adapter reads it.</summary>
        public ConfirmationFrontier Frontier => _frontier;

        /// <summary>Register on the host as the CommitConfirmedEffects system.</summary>
        public CommitAdapterSystem CommitSystem => _commitSystem;

        /// <summary>Layer 2b at-most-once policy. <see cref="CuePump"/> drains into it.</summary>
        public LocalCuePolicy Cues => _cues;

        /// <summary>
        /// Register on the host alongside <see cref="CommitSystem"/>. Runs at the same
        /// stage, order −1, so speculative cues drain before committed effects.
        /// </summary>
        public LocalCuePumpSystem CuePump => _cuePump;

        /// <summary>
        /// The backend's entity→instance resolution seam, or null when the injected
        /// backend does not resolve (test fakes). The bootstrap binds pack controllers
        /// to it so deployables carry durable identity.
        /// </summary>
        public IEntityInstanceResolver InstanceResolver => _instanceResolver;

        /// <summary>
        /// The backend's dynamic-collider registration seam, or null when the injected
        /// backend does not register colliders (test fakes). The bootstrap hands it the
        /// registry's single registration token at bind (ADR-0007 R2), so a spawned
        /// entity's colliders gain query identity on the same journal entry that created
        /// the entity.
        /// </summary>

        /// <summary>
        /// D-8's one production ordering guard, shared by final-state commit,
        /// committed-effect drain and removal.
        /// </summary>
        public IAuthoritativeLifecycleOrdering LifecycleOrdering => _lifecycleOrdering;

        public IDynamicColliderRegistrar ColliderRegistrar => _colliderRegistrar;

        public SimulationSessionCapabilities(
            SimulationAuthority authority,
            IEntityLifecycleBackend lifecycleBackend,
            EntityLifecycleServiceConfig lifecycleConfig,
            PredictedArtifactRegistryConfig predictedConfig,
            ICommittedEventHandler[] committedHandlers,
            ILocalCueSink localCueSink,
            SimTick baseline,
            ISimDiagnostics diagnostics = null,
            IAuthoritativeLifecycleOrdering lifecycleOrdering = null)
        {
            if (lifecycleBackend == null)
                throw new ArgumentNullException(nameof(lifecycleBackend));
            if (committedHandlers == null)
                throw new ArgumentNullException(nameof(committedHandlers));
            if (localCueSink == null)
                throw new ArgumentNullException(nameof(localCueSink));

            _log = new CommittedEventLog(diagnostics);
            _router = new SimulationEventRouter(_log, diagnostics);

            // EntityLifecycleService's constructor enforces the shared backend and the
            // complete capability flag set; a partial backend cannot reach a bound session.
            _predictedArtifacts = new PredictedArtifactRegistry(lifecycleBackend, predictedConfig);
            _lifecycle = new EntityLifecycleService(
                authority, lifecycleBackend, _predictedArtifacts, lifecycleConfig);
            if (!_lifecycle.TryResetSession(baseline, out string resetCode))
                throw new InvalidOperationException(
                    "The lifecycle backend refused its session reset: " + resetCode);

            _frontier = new ConfirmationFrontier();
            _frontier.ResetTo(baseline);

            // CommitAdapterSystem's constructor validates handler readiness, uniqueness,
            // ordering, and the five required committed event types.
            _commitSystem = new CommitAdapterSystem(_log, _frontier, committedHandlers);

            _cues = new LocalCuePolicy(
                localCueSink,
                CommittedEventProtocol.MaxLocalCueKeys,
                CommittedEventProtocol.LocalCueRetentionTicks);
            _cuePump = new LocalCuePumpSystem(_router, _cues);
            _instanceResolver = lifecycleBackend as IEntityInstanceResolver;
            _lifecycleOrdering = lifecycleOrdering;

            _colliderRegistrar = lifecycleBackend as IDynamicColliderRegistrar;

            if (baseline.Value != 0UL)
                _log.ResetToBaseline(baseline);
        }
    }
}
