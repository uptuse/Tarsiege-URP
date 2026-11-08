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

            // THE ORDERING TABLE IS SIZED, NOT INHERITED — and this is the one line in the
            // C4 bundle that is deliberately NOT `CommittedEventProtocol.<something>`.
            //
            // It used to be MaxLifecycleJournalEntries, and that number is 2048, and so is
            // the backend's own instance array (SandboxSimulationSessionInstaller passes the
            // same constant). So the guard was asked to hold one slot for every pooled
            // instance the backend can hold AND one for every avatar AND one for every
            // scene-authored health, out of a table exactly the size of the first term
            // alone. 2048 pooled + 64 avatars + 31 scene healths = 2143 concurrently-live
            // identities against 2048 slots: exhaustion was structural, reachable by a
            // saturated 64-player server rather than by bad luck, and the refusal it
            // produces can land on a JOINING AVATAR.
            //
            // The journal constant is not the fix. It is a PROTOCOL ATOM — it appears in the
            // A2-006 surface as `const CommittedEventProtocol.MaxLifecycleJournalEntries` and
            // changing it bumps the wire version — and it means something else besides:
            // spawn/despawn journal depth for late join and replay, which is why it is still
            // the value handed to EntityLifecycleServiceConfig below. How many identities one
            // process may ORDER at once is a composition question with no wire visibility,
            // and it belongs here, derived from the thing it actually has to cover.
            int orderingCapacity =
                backend.TrackedCapacity + LifecycleOrderingPolicy.ReservedIdentityCapacity;
            var ordering = new LifecycleOrderingPolicy(
                orderingCapacity,
                LifecycleOrderingPolicy.ReservedIdentityCapacity);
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
