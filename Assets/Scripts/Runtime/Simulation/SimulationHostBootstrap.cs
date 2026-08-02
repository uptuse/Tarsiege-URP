using System;
using System.Collections.Generic;
using Tarsiege.Simulation;
using Tarsiege.SimulationUnity;
using UnityEngine;
using EntityId = Tarsiege.Simulation.EntityId;

namespace Tarsiege
{
    /// <summary>
    /// Runtime composition root. Callers must supply a complete canonical content
    /// manifest and an explicit role before any Unity bridge is bound.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(SimulationHost))]
    [AddComponentMenu("Tarsiege/Simulation Host Bootstrap")]
    public sealed class SimulationHostBootstrap : MonoBehaviour
    {
        public const uint MovementSubstep1SystemId = 1;
        public const uint MovementSubstep2SystemId = 2;
        public const uint CommandIngestSystemId = 10;
        public const int DefaultCommandQueueCapacity = 32;
        public const ulong LocalEntityIdBase = 1UL << 48;

        [SimField(SimFieldClass.SimConfig)]
        [SerializeField]
        int commandQueueCapacity = DefaultCommandQueueCapacity;

        [SimField(SimFieldClass.SimConfig)]
        [SerializeField]
        ushort distanceQuantumMillimetres;

        [SimField(SimFieldClass.SimConfig)]
        [SerializeField]
        uint simulationQueryLayerMask;

        [SimField(SimFieldClass.DerivedCache)]
        static SimulationHostBootstrap s_Instance;

        [SimField(SimFieldClass.SimConfig)]
        SimulationHost _host;

        [SimField(SimFieldClass.SimState)]
        SimCommandQueue _commands;

        [SimField(SimFieldClass.SimState)]
        PlayerAvatarCommandApplier _applier;

        [SimField(SimFieldClass.SimState)]
        PlayerMotorActorSet _actors;

        [SimField(SimFieldClass.SimState)]
        AvatarGameplayActorSet _gameplayActors;


        [SimField(SimFieldClass.SimConfig)]
        UnityPhysicsWorldQuery _world;

        [SimField(SimFieldClass.DerivedCache)]
        SimColliderClassMask _includedColliderClasses;

        [SimField(SimFieldClass.Presentation)]
        RuntimeSimDiagnostics _diagnostics;

        [SimField(SimFieldClass.SimConfig)]
        UnityFrameClock _clock;

        [SimField(SimFieldClass.SimConfig)]
        SimulationSessionCapabilities _sessionCapabilities;

        [SimField(SimFieldClass.SimState)]
        ulong _nextLocalEntityId = LocalEntityIdBase;

        [SimField(SimFieldClass.SimConfig)]
        bool _sessionBound;

        [SimField(SimFieldClass.SimConfig)]
        bool _worldQueryConfigured;

        public static SimulationHostBootstrap Instance => s_Instance;
        public bool IsSessionBound => _sessionBound;
        public SimulationHost Host => _host;
        public SimCommandQueue Commands => _commands;
        public RuntimeSimDiagnostics Diagnostics => _diagnostics;

        /// <summary>Null exactly when the session was bound with the no-event overload.</summary>
        public SimulationSessionCapabilities SessionCapabilities => _sessionCapabilities;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            s_Instance = null;
        }

        void Awake()
        {
            if (s_Instance != null && s_Instance != this)
                throw new InvalidOperationException(
                    "A process may contain only one SimulationHostBootstrap.");

            s_Instance = this;
            _host = GetComponent<SimulationHost>();
            _host.AdvanceInUpdate = false;
        }

        void Start()
        {
            if (_sessionBound) return;
            Debug.LogError(
                "[SimulationHostBootstrap] No canonical SimulationContentManifest " +
                "was supplied; the production simulation host remains stopped.",
                this);
            enabled = false;
        }

        public void ConfigureWorldQueries(
            ushort distanceQuantum,
            uint queryLayerMask)
        {
            if (_sessionBound || _worldQueryConfigured)
                throw new InvalidOperationException(
                    "World-query configuration is one-shot.");
            if (distanceQuantum == 0)
                throw new ArgumentOutOfRangeException(nameof(distanceQuantum));
            if (queryLayerMask == 0)
                throw new ArgumentOutOfRangeException(nameof(queryLayerMask));

            distanceQuantumMillimetres = distanceQuantum;
            simulationQueryLayerMask = queryLayerMask;
            _worldQueryConfigured = true;
        }

        /// <summary>
        /// The explicit no-event composition: lifecycle and event capabilities are the
        /// C1Unavailable placeholders, which throw on first use (§C9 fail closed). A
        /// session that carries events binds through the
        /// <see cref="SimulationSessionCapabilities"/> overload instead.
        /// </summary>
        public void BindSession(
            SimulationContentManifest canonicalManifest,
            ulong matchSeed,
            SimulationAuthority authority,
            SimulationExecutionMode executionMode) =>
            BindSessionCore(canonicalManifest, matchSeed, authority, executionMode, null);

        /// <summary>
        /// The C4 session composition. The bundle's router becomes the context event
        /// sink (the host calls its BeginTick each tick), its lifecycle service becomes
        /// the context lifecycle capability, and its commit adapter is registered as the
        /// CommitConfirmedEffects system.
        /// </summary>
        public void BindSession(
            SimulationContentManifest canonicalManifest,
            ulong matchSeed,
            SimulationAuthority authority,
            SimulationExecutionMode executionMode,
            SimulationSessionCapabilities capabilities)
        {
            if (capabilities == null)
                throw new ArgumentNullException(
                    nameof(capabilities),
                    "A session that carries events requires the C4 capability bundle; " +
                    "the 4-argument overload is the explicit no-event composition.");
            BindSessionCore(canonicalManifest, matchSeed, authority, executionMode, capabilities);
        }

        void BindSessionCore(
            SimulationContentManifest canonicalManifest,
            ulong matchSeed,
            SimulationAuthority authority,
            SimulationExecutionMode executionMode,
            SimulationSessionCapabilities capabilities)
        {
            if (_sessionBound)
                throw new InvalidOperationException(
                    "The simulation session is already bound.");
            if (canonicalManifest == null)
                throw new ArgumentNullException(nameof(canonicalManifest));
            if (executionMode == SimulationExecutionMode.Live &&
                canonicalManifest.Entries.Count == 0)
                throw new ArgumentException(
                    "A live session cannot use an empty content manifest.",
                    nameof(canonicalManifest));
            if (distanceQuantumMillimetres == 0)
                throw new InvalidOperationException(
                    "Distance quantum must be explicit and nonzero.");
            if (simulationQueryLayerMask == 0)
                throw new InvalidOperationException(
                    "World-query layer mask must be explicit.");
            if (commandQueueCapacity < 1)
                throw new InvalidOperationException(
                    "Command queue capacity must be positive.");

            _includedColliderClasses = authority switch
            {
                SimulationAuthority.Server => SimColliderClassMask.ServerAll,
                SimulationAuthority.PredictingOwner =>
                    SimColliderClassMask.PredictorDefault,
                _ => throw new InvalidOperationException(
                    "Observers may not bind a simulation world-query capability.")
            };

            var config = new SimulationConfig(
                SimulationProtocol.Version,
                SimulationProtocol.AuthoritativeTickRate,
                SimulationProtocol.MovementSubsteps,
                matchSeed,
                canonicalManifest.Hash,
                distanceQuantumMillimetres);

            _clock = new UnityFrameClock();
            _diagnostics = new RuntimeSimDiagnostics(
                name,
                unchecked((int)UnityEngine.EntityId.ToULong(GetEntityId())));
            _commands = new SimCommandQueue(commandQueueCapacity);
            _applier = new PlayerAvatarCommandApplier();
            _actors = new PlayerMotorActorSet();
            _gameplayActors = new AvatarGameplayActorSet();


            SimColliderRegistry registry =
                SimColliderRegistry.BuildFromLoadedObjects(simulationQueryLayerMask);
            _world = new UnityPhysicsWorldQuery(
                registry,
                _diagnostics,
                config,
                _includedColliderClasses);

            GroundProbe[] probes = UnityEngine.Object.FindObjectsByType<GroundProbe>(
                FindObjectsInactive.Include);
            for (int i = 0; i < probes.Length; i++)
                probes[i].BindWorldQuery(_world);

            var contexts = new SimContextFactory(
                config,
                authority,
                executionMode,
                new DeterministicRngStreams(matchSeed),
                _world,
                capabilities != null
                    ? capabilities.Lifecycle
                    : (IEntityLifecycle)new C1UnavailableEntityLifecycle(),
                new C1UnavailableMutationSink(),
                capabilities != null
                    ? capabilities.Router
                    : (ISimEventSink)new C1UnavailableEventSink(),
                _diagnostics);

            _host.Bind(contexts, _commands, _clock, _actors);
            _host.Register(new SimCommandIngestSystem(
                CommandIngestSystemId, _commands, _applier));
            _host.Register(new SimMovementSubstepSystem(
                MovementSubstep1SystemId, SimStage.MovementSubstep1, _actors));
            _host.Register(new SimMovementSubstepSystem(
                MovementSubstep2SystemId, SimStage.MovementSubstep2, _actors));
            _host.Register(new AvatarGameplaySystem(_gameplayActors));
            if (capabilities != null)
            {
                _host.Register(capabilities.CuePump);
                _host.Register(capabilities.CommitSystem);
            }

            _sessionCapabilities = capabilities;
            _sessionBound = true;
            enabled = true;
        }

        public SimCommandEnqueueResult EnqueueCommand(
            in SimPlayerCommand command)
        {
            if (!_sessionBound || _commands == null)
                throw new InvalidOperationException(
                    "Cannot enqueue before a canonical simulation session is bound.");
            return _commands.TryEnqueue(command);
        }

        public bool RegisterAvatar(EntityId entity, PlayerAvatar avatar)
        {
            EnsureBound();
            GroundProbe probe = avatar != null && avatar.motor != null
                ? avatar.motor.GetComponent<GroundProbe>()
                : null;
            if (probe == null)
                throw new InvalidOperationException(
                    "A registered motor requires GroundProbe.");

            probe.BindWorldQuery(_world);
            BindPackLifecycle(entity, avatar);
            bool routed = _applier.Register(entity, avatar);
            bool driven = _actors.Add(entity, avatar.motor);
            bool gameplay = _gameplayActors.Register(entity, avatar);
            return routed || driven || gameplay;
        }

        /// <summary>
        /// C4 item 6: an avatar registered under an event-carrying session gets its
        /// deployables bound to durable lifecycle identity. The no-event composition
        /// leaves packs on the legacy path and its fail-closed capture gate.
        /// </summary>
        void BindPackLifecycle(EntityId entity, PlayerAvatar avatar)
        {
            if (_sessionCapabilities == null ||
                _sessionCapabilities.InstanceResolver == null ||
                avatar == null || avatar.packs == null)
                return;
            avatar.packs.BindEntityLifecycle(
                _sessionCapabilities.Lifecycle,
                _sessionCapabilities.InstanceResolver,
                entity);
        }

        public bool UnregisterAvatar(PlayerAvatar avatar)
        {
            EnsureBound();
            if (avatar == null) throw new ArgumentNullException(nameof(avatar));
            bool routed = _applier.Unregister(avatar);
            bool driven = avatar.motor != null && _actors.Remove(avatar.motor);
            bool gameplay = _gameplayActors.Unregister(avatar);
            return routed || driven || gameplay;
        }

        void Update()
        {
            EnsureBound();
            AdoptOfflineAvatars();
            _actors.PruneDestroyed();
            _gameplayActors.PruneDestroyed();

            _host.Advance(_clock.ElapsedSeconds);
            _actors.ApplyRenderAlpha(_host.InterpolationAlpha);
        }

        void OnDestroy()
        {
            if (_sessionBound && _host != null)
                _host.ResetPending(SimCommandQueueResetReason.SessionEnded);
            _actors?.ReleaseAll();
            _gameplayActors?.ReleaseAll();

            _applier?.ReleaseAll();
            if (s_Instance == this) s_Instance = null;
        }

        void AdoptOfflineAvatars()
        {
            if (Networking.LaunchConfigProvider.Current.Role !=
                Networking.LaunchRole.None)
                return;

            List<PlayerAvatar> avatars = RegistryOf<PlayerAvatar>.Items;
            for (int i = 0; i < avatars.Count; i++)
            {
                PlayerAvatar avatar = avatars[i];
                if (avatar == null || avatar.motor == null ||
                    _actors.Contains(avatar.motor))
                    continue;

                EntityId entity = new EntityId(_nextLocalEntityId++);
                BindPackLifecycle(entity, avatar);
                if (!_actors.Add(entity, avatar.motor))
                    throw new InvalidOperationException(
                        "An offline motor could not be registered with the serial host.");
                if (!_applier.Register(entity, avatar))
                    throw new InvalidOperationException(
                        "An offline avatar could not be routed by stable entity ID.");
                if (!_gameplayActors.Register(entity, avatar))
                    throw new InvalidOperationException(
                        "An offline avatar could not register its gameplay systems.");

            }
        }

        void EnsureBound()
        {
            if (!_sessionBound || _host == null || _commands == null ||
                _applier == null || _actors == null || _gameplayActors == null ||
                _clock == null)
                throw new InvalidOperationException(
                    "The production simulation composition is unbound.");
        }
    }
}
