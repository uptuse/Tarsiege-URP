using System;
using Tarsiege.Simulation;
using Tarsiege.SimulationUnity;
using Unity.Netcode;

namespace Tarsiege.Networking
{
    /// <summary>
    /// The production composition site for the C4 capability bundle: one
    /// <see cref="PooledEntityLifecycleBackend"/> shared by lifecycle and prediction,
    /// the five concrete committed-event handlers wired over that same backend's
    /// resolver seam, and every bound derived from <see cref="CommittedEventProtocol"/>
    /// — never chosen here.
    ///
    /// <para>The shipping-scene call site arrives with the canonical-manifest closure
    /// (`SimulationHostBootstrap.BindSession` is gated on a complete manifest); until
    /// then this is the single place tests and future session code build the production
    /// composition from, so the wiring under test is the wiring that ships.</para>
    /// </summary>
    public static class SessionCapabilitiesInstaller
    {
        /// <summary>
        /// Builds the production bundle over an existing backend. The caller supplies
        /// the layer-2b sink — presentation owns what a cue looks like; this composer
        /// refuses to invent a silent one.
        /// </summary>
public static SimulationSessionCapabilities Build(
            SimulationAuthority authority,
            PooledEntityLifecycleBackend backend,
            ILocalCueSink cueSink,
            SimTick baseline,
            ISimDiagnostics diagnostics = null)
        {
            if (backend == null) throw new ArgumentNullException(nameof(backend));
            if (cueSink == null) throw new ArgumentNullException(nameof(cueSink));

            var ordering = new LifecycleOrderingPolicy(
                CommittedEventProtocol.MaxLifecycleJournalEntries);
            backend.BindLifecycleOrdering(ordering);

            var handlers = new ICommittedEventHandler[]
            {
                new DamageDealtCommitHandler(),
                new ObjectDestroyedCommitHandler(backend),
                new EntityDespawnedCommitHandler(),
                new ScoreAwardedCommitHandler(),
                new ObjectiveStateChangedCommitHandler()
            };

            return new SimulationSessionCapabilities(
                authority,
                backend,
                new EntityLifecycleServiceConfig(
                    CommittedEventProtocol.RetentionTicks,
                    CommittedEventProtocol.MaxCommittedEventsPerTick,
                    CommittedEventProtocol.MaxLifecycleJournalEntries),
                new PredictedArtifactRegistryConfig(
                    CommittedEventProtocol.MaxPredictedArtifacts,
                    CommittedEventProtocol.PredictedArtifactTimeoutTicks),
                handlers,
                cueSink,
                baseline,
                diagnostics,
                ordering);
        }

        /// <summary>
        /// Convenience for the NGO composition: catalog from the manager's registered
        /// network prefabs, bounds from the protocol.
        /// </summary>
public static SimulationSessionCapabilities BuildFromNetworkPrefabs(
            SimulationAuthority authority,
            NetworkManager manager,
            ILocalCueSink cueSink,
            SimTick baseline,
            ISimDiagnostics diagnostics = null)
        {
            return Build(
                authority,
                PooledEntityLifecycleBackend.FromNetworkPrefabs(manager),
                cueSink,
                baseline,
                diagnostics);
        }
    }
}
