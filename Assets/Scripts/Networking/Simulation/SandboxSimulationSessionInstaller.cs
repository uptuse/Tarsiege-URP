using System;
using System.Collections.Generic;
using Tarsiege.Simulation;
using Tarsiege.SimulationUnity;
using Unity.Netcode;
using UnityEngine;

namespace Tarsiege.Networking
{
    /// <summary>
    /// Manifest closure step 3, deliverable 1: the SHIPPING-SCENE composition root. This
    /// is the one place the sandbox turns into a bound simulation session — canonical
    /// content manifest, production C4 capability bundle, five committed-event handlers,
    /// cue pump, commit adapter, and the row-6101 map claim — through the ordinary
    /// 5-argument <see cref="SimulationHostBootstrap.BindSession(SimulationContentManifest,
    /// ulong, SimulationAuthority, SimulationExecutionMode, SimulationSessionCapabilities)"/>.
    ///
    /// <para><b>It builds the host itself rather than sitting next to one.</b> Unity does
    /// not order <c>Awake</c> between sibling components, and a bootstrap whose
    /// <c>Start</c> runs before this installer would log its fail-closed "no manifest"
    /// error and disable itself. Creating the host here makes the ordering a fact of the
    /// code instead of a hope about execution order.</para>
    ///
    /// <para><b>Offline sandbox only.</b> A launched network session composes through
    /// <c>NetworkSessionController</c>, and connection-time manifest comparison is step 4
    /// — the hash built here is still NOT §C8-complete (collider shape, board item 7;
    /// player fields, step 5) and gates nothing.</para>
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("Tarsiege/Simulation/Sandbox Session Installer")]
    public sealed class SandboxSimulationSessionInstaller : MonoBehaviour
    {
        /// <summary>
        /// <para>The layers the simulation may be asked about — the RESOLVABILITY scope.
        /// Every collider on these layers must be attributable by the registry, because
        /// a query that returns an unattributable collider is a fatal
        /// <c>SimWorldQueryException</c>, by design.</para>
        ///
        /// <para><b>Three scopes, deliberately distinct</b> (C5 milestone 3 ruling):</para>
        /// <list type="bullet">
        /// <item><description><b>Registration scope</b> — which colliders get a stable id.
        /// Avatars register as <c>ServerOnlyDynamic</c> in <c>SimulationHostBootstrap</c>
        /// and are NOT filtered by this mask. Registering more than any query asks for is
        /// free; registering less than a query can return is fatal.</description></item>
        /// <item><description><b>Query scope</b> — this mask: what the session permits a
        /// query to resolve. It is a SUPERSET of every caller mask below.</description></item>
        /// <item><description><b>Caller scope</b> — the mask an individual query passes
        /// (F3: caller-owned). This is where behaviour is decided.</description></item>
        /// </list>
        ///
        /// <para><b>Player is in the query scope; it is NOT in
        /// <see cref="GameLayers.GroundMask"/> and must never be.</b> Splash selection
        /// (<c>ExplosionSplashSelection</c>, <c>DamageableMask</c>) must resolve avatars.
        /// Ground/ski/jet queries must not — and they don't, because the CALLER doesn't
        /// ask, not because the registry can't see them. Players standing on players stays
        /// impossible by the honest mechanism. Widening this mask changes what CAN be
        /// resolved; it changes no caller's mask and therefore no movement behaviour.</para>
        /// </summary>
        public static readonly uint SimulationQueryLayerMask = unchecked((uint)(
            GameLayers.GroundMask |
            (1 << GameLayers.Player) |
            (1 << GameLayers.Vehicle) |
            (1 << GameLayers.ForceField)));

        /// <summary>Millimetres — the same quantum the event payloads use.</summary>
        public const ushort DistanceQuantumMillimetres = 1;

        [SerializeField] ulong matchSeed = 1337UL;

        public static SimulationHostBootstrap Bootstrap { get; private set; }
        public static string LastRefusal { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            Bootstrap = null;
            LastRefusal = null;
        }

        /// <summary>
        /// Start, not Awake: <c>NetworkManager</c> publishes its singleton in its own
        /// Awake and sibling Awake order is undefined, so composing in Awake would be a
        /// coin flip on whether the lifecycle backend can see the content catalog.
        /// Everything downstream tolerates this — the bootstrap this creates has its own
        /// Awake run synchronously by <c>AddComponent</c>, so it is bound before its
        /// first Start.
        /// </summary>
        void Start()
        {
            // WHO COMPOSES AN AUTHORITATIVE SESSION: every process that OWNS the
            // simulation — the offline sandbox, a listen host, and a dedicated server.
            // Only a pure client is excluded, because a predicting client's session is
            // PredictingOwner authority with rollback, which is B2/C5 work and must not
            // be faked here as a second server.
            //
            // This was originally offline-only, and the two-process smoke found the
            // consequence immediately: a launched server bound nothing, so every one of
            // the client's 1426 commands came back `simulation_host_unavailable`
            // (Artifacts/multiplayer-smoke, 2026-08-05). "The network path binds
            // elsewhere" was true of nowhere.
            LaunchRole role = LaunchConfigProvider.Current.Role;
            if (role == LaunchRole.Client)
            {
                LastRefusal = "client_role";
                return;
            }
            if (SimulationHostBootstrap.Instance != null)
            {
                LastRefusal = "already_composed";
                return;
            }
            if (NetworkManager.Singleton == null)
            {
                // Refuse by name rather than throw: an exception from a scene object's
                // Start is collateral damage to whatever else is in the process. The
                // explicit Install() below still throws, because a caller that ASKED to
                // compose deserves the failure rather than a null.
                LastRefusal = "no_network_manager";
                Debug.LogError(
                    "[SandboxSimulationSessionInstaller] No NetworkManager in the " +
                    "scene; the simulation session is NOT bound and the sandbox falls " +
                    "back to its offline stepping.", this);
                return;
            }

            Bootstrap = Install(SimulationAuthority.Server, matchSeed);
            LastRefusal = null;
        }

        void OnDestroy()
        {
            // The statics are cleared HERE, synchronously, rather than being left to the
            // host object's own death: Destroy is deferred to end-of-frame, and a
            // half-torn-down singleton that outlives its scene is exactly the leak that
            // made ten unrelated PlayMode tests inherit a live session.
            SimulationHostBootstrap host = Bootstrap;
            Bootstrap = null;
            LastRefusal = null;
            if (host != null) Destroy(host.gameObject);
        }

        /// <summary>
        /// SYNCHRONOUS teardown of the shipping composition, for callers that must know
        /// the world is clean before the next line runs — a PlayMode fixture between
        /// tests, or a harness tearing a session down inside one frame.
        /// <see cref="Object.DestroyImmediate"/> is deliberate: deferred destruction
        /// would leave <see cref="SimulationHostBootstrap.Instance"/> live for a frame,
        /// and the next composition would refuse as "already_composed".
        /// </summary>
        public static void Teardown()
        {
            SimulationHostBootstrap host =
                Bootstrap != null ? Bootstrap : SimulationHostBootstrap.Instance;
            Bootstrap = null;
            LastRefusal = null;
            if (host != null) DestroyImmediate(host.gameObject);
        }

        /// <summary>
        /// The composition itself, static so a PlayMode test can drive the exact shipping
        /// path without a scene object of its own.
        /// </summary>
        public static SimulationHostBootstrap Install(
            SimulationAuthority authority, ulong matchSeed)
        {
            NetworkManager manager = NetworkManager.Singleton;
            if (manager == null)
                throw new InvalidOperationException(
                    "The sandbox session needs the scene's NetworkManager for the " +
                    "lifecycle backend's content catalog; composing without it would " +
                    "mean a backend that cannot spawn what the match contains.");

            SimulationContentManifest manifest = CanonicalManifestSource.Build();

            // The lifecycle backend's content catalog: pack/weapon deployables (C4 item 6)
            // plus, since C5 milestone 5, every migrated projectile weapon's prefab keyed
            // by that weapon's protocol id. One catalog, because one backend spawns both
            // and a second registry would be a second place for a content id to be wrong.
            Dictionary<uint, GameObject> content = PackDeployableCatalog.Build();
            ProjectileCatalog.AddTo(content);

            var backend = PooledEntityLifecycleBackend.FromNetworkPrefabs(
                manager,
                CommittedEventProtocol.MaxLifecycleJournalEntries,
                (IReadOnlyDictionary<uint, GameObject>)content);

            SimulationSessionCapabilities capabilities =
                SessionCapabilitiesInstaller.Build(
                    authority,
                    backend,
                    new ServerAuthorityCueSink(),
                    new SimTick(0UL));

            var hostObject = new GameObject("SimulationHost");
            SimulationHostBootstrap bootstrap =
                hostObject.AddComponent<SimulationHostBootstrap>();
            bootstrap.ConfigureWorldQueries(
                DistanceQuantumMillimetres, SimulationQueryLayerMask);
            bootstrap.RequireMapColliderRevisionMatch();
            bootstrap.BindSession(
                manifest,
                matchSeed,
                authority,
                SimulationExecutionMode.Live,
                capabilities);
            return bootstrap;
        }
    }
}
