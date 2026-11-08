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
    [AddComponentMenu("Let Gravity Wait/Simulation Host Bootstrap")]
    public sealed class SimulationHostBootstrap : MonoBehaviour
    {
        public const uint MovementSubstep1SystemId = 1;
        public const uint MovementSubstep2SystemId = 2;
        public const uint CommandIngestSystemId = 10;

        /// <summary>
        /// D-3b M3 — <c>OwnerPredictionController</c>'s stable id. A <c>const</c> in
        /// <c>Tarsiege.Runtime</c>, deliberately: the A2-006 surface prints every
        /// <c>const</c>'s name AND value, but it is rooted at
        /// <c>Assets/Scripts/Simulation/</c>, so the same literal one rung up would be a
        /// protocol atom in a bundle that pre-declares zero. Every other system id on this
        /// type is here for the same reason.
        /// </summary>
        public const uint OwnerPredictionSystemId = 11;

        // 512, not 32: the queue is ONE ring shared by every connected client, drained
        // once per authoritative tick. At the 64-player design point 32 was oversubscribed
        // before redundant command copies were even counted, so the oldest players' inputs
        // were silently evicted every tick (CommandQueueOverflow) — a launch-killing input
        // loss the ceiling audit caught before any native 64 run existed. 512 covers 64
        // clients at 4x submit redundancy with 2x headroom, and the c128 ceiling probe
        // besides. The field stays serialized/SimConfig so a future installer can tune it.
        public const int DefaultCommandQueueCapacity = 512;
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

        /// <summary>
        /// D-3b M1. The authority this session bound with, retained so the §C11
        /// host-never-predicts guard has something to key on AFTER the bind — the
        /// public registration seam is used by later milestones, long after
        /// <c>BindSessionCore</c>'s local has gone out of scope. Default 0 is not a
        /// defined <see cref="SimulationAuthority"/> member, which is the fail-closed
        /// direction: an unbound session is treated as authoritative by the guard.
        /// </summary>
        [SimField(SimFieldClass.SimConfig)]
        SimulationAuthority _sessionAuthority;

        /// <summary>
        /// D-3b M1. How many <see cref="IOwnerPredictionPath"/> systems this session
        /// registered. It is the guard's evidence rather than the guard itself: G1
        /// asserts it is ZERO for a <see cref="SimulationAuthority.Server"/> session
        /// against the ACTUAL registered set, not against a promise.
        /// </summary>
        [SimField(SimFieldClass.DerivedCache)]
        int _registeredPredictionPaths;

        [SimField(SimFieldClass.SimConfig)]
        bool _worldQueryConfigured;

        [SimField(SimFieldClass.SimConfig)]
        bool _requireMapRevisionMatch;

        [SimField(SimFieldClass.DerivedCache)]
        int _adoptedSceneColliders;

        [SimField(SimFieldClass.SimConfig)]
        SimColliderRegistry _registry;

        [SimField(SimFieldClass.SimConfig)]
        SimColliderRegistrationToken _colliderToken;

        /// <summary>
        /// The colliders registered for each live avatar, so unregistration is exact
        /// rather than a re-scan of a rig that may have changed. DerivedCache: rebuilt
        /// from registration, never captured.
        /// </summary>
        [SimField(SimFieldClass.DerivedCache)]
        readonly Dictionary<PlayerAvatar, Collider[]> _avatarColliders =
            new Dictionary<PlayerAvatar, Collider[]>();

        /// <summary>
        /// Scratch for <see cref="PruneDestroyedAvatarColliders"/> — a dictionary cannot be
        /// mutated while enumerated. Reused rather than allocated per frame, and cleared on
        /// both ends so it never holds a destroyed avatar across frames.
        /// </summary>
        [SimField(SimFieldClass.TickScratch)]
        readonly List<PlayerAvatar> _prunedAvatars = new List<PlayerAvatar>();

        /// <summary>
        /// D-3 M4: colliders registered for each runtime-spawned body (station vehicles,
        /// world-reset restorations), so reclamation is exact. Same shape and same
        /// classification as <see cref="_avatarColliders"/>, for the same reasons.
        /// </summary>
        [SimField(SimFieldClass.DerivedCache)]
        readonly Dictionary<GameObject, Collider[]> _runtimeSpawnedColliders =
            new Dictionary<GameObject, Collider[]>();

        [SimField(SimFieldClass.TickScratch)]
        readonly List<GameObject> _prunedSpawns = new List<GameObject>();

        /// <summary>
        /// D-3 M4: the per-session monotonic spawn sequence the runtime-spawn door salts its
        /// entity ids with. Monotonic is the whole point — it is what makes a respawn unable
        /// to re-mint its dead predecessor's id while that id is still tombstoned.
        /// </summary>
        [SimField(SimFieldClass.SimState)]
        ulong _nextRuntimeSpawnSequence;

        /// <summary>
        /// Avatars already warned about as foreign-bound, so the R23bis warning is once per
        /// avatar and not once per frame. DerivedCache: it records what was reported, and a
        /// restore that lost it would only re-report.
        /// </summary>
        [SimField(SimFieldClass.DerivedCache)]
        readonly HashSet<PlayerAvatar> _foreignBoundAvatars = new HashSet<PlayerAvatar>();

        [SimField(SimFieldClass.DerivedCache)]
        int _adoptedOfflineAvatarCount;

        [SimField(SimFieldClass.DerivedCache)]
        int _refusedForeignBoundCount;

        public static SimulationHostBootstrap Instance => s_Instance;
        public bool IsSessionBound => _sessionBound;

        /// <summary>
        /// D-3b M1. The authority this session bound with. Before the bind it is the
        /// undefined default, which the §C11 guard treats as authoritative — the safe
        /// direction, since only an explicit
        /// <see cref="SimulationAuthority.PredictingOwner"/> permits a prediction path.
        /// </summary>
        public SimulationAuthority SessionAuthority => _sessionAuthority;

        /// <summary>
        /// D-3b M1. The number of <see cref="IOwnerPredictionPath"/> systems actually
        /// registered into this session. Zero on every authoritative composition, by
        /// <see cref="OwnerPredictionPathGuard"/> — asserted over the real set rather
        /// than assumed.
        /// </summary>
        public int RegisteredPredictionPathCount => _registeredPredictionPaths;

        /// <summary>
        /// D-3b M2. The collider classes this session's world query may RESOLVE, chosen
        /// from the authority at bind (<c>ServerAll</c> for
        /// <see cref="SimulationAuthority.Server"/>, <c>PredictorDefault</c> for
        /// <see cref="SimulationAuthority.PredictingOwner"/>). Exposed so the client
        /// composition's class selection is asserted rather than assumed — it was
        /// written into the bind switch long before anything exercised it.
        /// <see cref="SimColliderClassMask.None"/> before a bind, which is not a legal
        /// query mask and therefore cannot be mistaken for one.
        /// </summary>
        public SimColliderClassMask IncludedColliderClasses =>
            _sessionBound ? _includedColliderClasses : SimColliderClassMask.None;
        public SimulationHost Host => _host;
        public SimCommandQueue Commands => _commands;
        public RuntimeSimDiagnostics Diagnostics => _diagnostics;

        /// <summary>
        /// The session's sealed collider registry. Exposed for composition-time
        /// verification and gates; the query path reaches it through the world query.
        /// </summary>
        public SimColliderRegistry Registry => _registry;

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
        /// Declares that this session composes the AUTHORED MAP: at bind, the static
        /// collider identity the registry actually carries must equal the generated
        /// <see cref="MapColliderRevision"/> table that manifest row 6101 hashes, or the
        /// bind fails by name (<see cref="MapColliderRevisionDriftException"/>).
        ///
        /// <para>Only the shipping-scene call site may assert this, and only at the full
        /// static-map layer mask — a partial mask legitimately binds fewer colliders and
        /// would read as drift. One-shot, like
        /// <see cref="ConfigureWorldQueries"/>: a session cannot drop the claim later.</para>
        /// </summary>
        public void RequireMapColliderRevisionMatch()
        {
            if (_sessionBound)
                throw new InvalidOperationException(
                    "The map-revision claim must be made before the session binds.");
            _requireMapRevisionMatch = true;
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

            _manifestHashHex = canonicalManifest.Hash.ToString();

            _clock = new UnityFrameClock();
            _diagnostics = new RuntimeSimDiagnostics(
                name,
                unchecked((int)UnityEngine.EntityId.ToULong(GetEntityId())));
            _commands = new SimCommandQueue(commandQueueCapacity);
            _applier = new PlayerAvatarCommandApplier();
            _actors = new PlayerMotorActorSet();
            _gameplayActors = new AvatarGameplayActorSet();


            SimColliderRegistry registry = BuildRegistryAndAdoptSceneEntities(
                capabilities, out int adoptedSceneColliders);
            _adoptedSceneColliders = adoptedSceneColliders;
            _registry = registry;

            // Manifest-closure step 3, deliverable 3: the registry is built from the
            // LOADED SCENE while row 6101 hashes the GENERATED table. Both are outputs
            // of one forge run, so a disagreement means one is stale or hand-edited —
            // a session that hashes a map it is not simulating is exactly the desync
            // this manifest exists to prevent, so it is a named bind failure.
            //
            // Opt-in rather than inferred: only a call site that KNOWS it is composing
            // the authored map at the full static-map layer mask may make that claim.
            // Keying it off the loaded scene path instead was tried and is wrong —
            // PlayMode tests enter play in whatever scene the editor has open, so an
            // unrelated 4-argument composition with its own one-bit mask inherited a
            // 623-entry claim it never made.
            if (_requireMapRevisionMatch)
                MapColliderRevisionGuard.VerifyOrThrow(registry);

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

            // D-3b M1. The authority is recorded BEFORE the first registration, because
            // every registration below routes through RegisterGuarded and the §C11
            // host-never-predicts guard reads it. Recording it afterwards would leave
            // the composition's own systems ungoverned — the exact window §7.1 names.
            _sessionAuthority = authority;
            _registeredPredictionPaths = 0;

            // D-3b M5 (ruling OQ-B8). The tombstone window is selected from the SAME assignment
            // the §C11 guard reads, at the same moment, so the identity-survival window and the
            // authority that justifies it cannot disagree: an authority retains for the rollback
            // depth, a predicting owner for the correction envelope. Neither const moves — see
            // HealthTombstones.PredictingOwnerRetentionTicks for the derivation.
            HealthTombstones.BindSessionAuthority(authority);

            _host.Bind(contexts, _commands, _clock, _actors);
            RegisterGuarded(new SimCommandIngestSystem(
                CommandIngestSystemId, _commands, _applier));
            RegisterGuarded(new SimMovementSubstepSystem(
                MovementSubstep1SystemId, SimStage.MovementSubstep1, _actors));
            RegisterGuarded(new SimMovementSubstepSystem(
                MovementSubstep2SystemId, SimStage.MovementSubstep2, _actors));
            RegisterGuarded(new AvatarGameplaySystem(_gameplayActors));
            // C5 milestone 5. Stage 6 (ProjectilesAndCollisions) has carried this name
            // since the pipeline was sealed and has had nothing registered in it: a
            // projectile was a MonoBehaviour whose Update ran outside the tick entirely.
            // It runs AFTER stage 5, so a shot fired this tick is spawned by the weapon
            // stage and takes its first step on the NEXT tick — which is the pre-C5
            // ordering too (Update never ran in the same frame as the spawn).
            _projectiles = new ProjectileSystem(_gameplayActors);
            RegisterGuarded(_projectiles);
            if (capabilities != null)
            {
                // C5 milestone 4. Two systems, and the pair is the mechanism: the window
                // opens at stage 1 (before movement, weapons and projectiles — every stage
                // that can reach Health.ApplyDamage) and closes at the end of stage 7, so
                // "is this damage inside the executing tick, and which tick is it" is
                // answered by the PIPELINE rather than by SimTickScope or a host global.
                // They are registered only for an event-carrying session: without a router
                // there is nothing to emit into, and a window with no egress would be a
                // mechanism that looks live and drops kills.
                // D-8. The session's own diagnostics sink is handed in HERE, where the
                // ordering guard is, so a lifecycle-ordering refusal is counted on the same
                // instrument the tick overruns and command drops already use. It is the
                // very sink already handed to the context factory above — one per session,
                // not a second one opened for this seam.
                _damageEgress = new SimulationDamageEgress(
                    capabilities.Router,
                    capabilities.LifecycleOrdering,
                    _diagnostics);
                RegisterGuarded(new DamageEgressWindowSystem(_damageEgress));
                _deathState = new DeathStateCommitSystem(_damageEgress, capabilities.Frontier);
                RegisterGuarded(_deathState);
                RegisterGuarded(capabilities.CuePump);
                _lifecycleCommittedEffects =
                    new LifecycleCommittedEffectsSystem(_damageEgress);
                RegisterGuarded(_lifecycleCommittedEffects);

                RegisterGuarded(capabilities.CommitSystem);
                // D-3 M4. Registered in the SAME block as the window and the death state,
                // because the three are one mechanism: without the executor, Health defers a
                // removal nothing performs. Ordering inside stage 11 is data
                // (OrderWithinStage short.MaxValue vs the adapter's 0), not this call's
                // position — see DespawnExecutionSystem's own docs and R27 §2(c).
                _despawnExecution = new DespawnExecutionSystem(_damageEgress);
                RegisterGuarded(_despawnExecution);
            }

            // D-3b M1. The composition-level twin of the per-registration guard: what
            // the session ACTUALLY ended up carrying, re-checked once against §C11. It
            // is redundant with RegisterGuarded by construction, and that is the point —
            // a future registration that finds some other route into the pipeline still
            // has to survive this line.
            OwnerPredictionPathGuard.VerifyCompositionOrThrow(
                _sessionAuthority, _registeredPredictionPaths);

            _sessionCapabilities = capabilities;
            _sessionBound = true;
            BindSceneAuthoredTurrets();
            BindSceneAuthoredBaseObjects();
            enabled = true;
        }

        /// <summary>
        /// Hands every SCENE-AUTHORED turret its durable identity and the session's
        /// lifecycle, so its shots become lifecycle entities that NGO can replicate.
        ///
        /// <para><b>Why the turrets need a sweep of their own when the avatars do not.</b>
        /// An avatar arrives through <see cref="RegisterAvatar"/> because NGO spawns it and
        /// the ownership layer calls in. A base turret arrives with the SCENE: it exists
        /// before any spawn request, on both peers, and nothing was ever going to call in
        /// on its behalf. Before this sweep the six forged base turrets had no entity id at
        /// all as far as their weapon path was concerned, so every round they fired went
        /// through <c>ObjectPool.Rent</c> and existed on the server alone.</para>
        ///
        /// <para><b>The id is derived, never allocated.</b> It is
        /// <c>SceneAuthoredEntityIds.Derive</c> over the SAME stable scene key the collider
        /// forge and <see cref="AdoptSceneAuthoredColliders"/> use, so a turret's id is a
        /// pure function of where it sits in the scene graph, identical on every peer
        /// without a byte exchanged, and unchanged by inserting an unrelated object
        /// elsewhere. That is ADR-0007's rule applied one component over.</para>
        ///
        /// <para><b>Order-independent by construction.</b> The enumeration is
        /// <c>MapColliderIdentity.EnumerateColliderObjects</c>, a deterministic depth-first
        /// walk of the active scene — deliberately NOT
        /// <c>RegistryOf&lt;BaseTurret&gt;.Items</c>, which is enable order. Nothing here
        /// depends on the order anyway (each turret's id comes from its own key), and using
        /// the ordered walk keeps it that way if a future edit ever adds something that
        /// does.</para>
        ///
        /// <para><b>Authority-scoped.</b> A predicting client binds NOTHING: a bound turret
        /// on a client would mint identity and ask a lifecycle whose capability is the
        /// C1Unavailable placeholder — the same stand-down <see cref="RegisterAvatar"/>
        /// makes for weapons, and for the same reason. A client's turrets stay on the
        /// legacy path and, since <c>TurretBrain</c> now gates the trigger on authority,
        /// never fire at all.</para>
        ///
        /// <para>Degrades, never throws: a composition with no lifecycle capability (every
        /// EditMode fixture) binds nothing and every turret keeps the legacy path.</para>
        /// </summary>
        void BindSceneAuthoredTurrets()
        {
            if (_sessionAuthority != SimulationAuthority.Server) return;
            if (_sessionCapabilities == null ||
                _sessionCapabilities.Lifecycle == null ||
                _sessionCapabilities.InstanceResolver == null)
                return;

            foreach ((string key, GameObject go) in
                     MapColliderIdentity.EnumerateColliderObjects(
                         UnityEngine.SceneManagement.SceneManager.GetActiveScene()))
            {
                if (go == null) continue;
                var turret = go.GetComponent<BaseTurret>();
                if (turret == null) continue;
                turret.BindEntityLifecycle(
                    _sessionCapabilities.Lifecycle,
                    _sessionCapabilities.InstanceResolver,
                    SceneAuthoredEntityIds.Derive(key));
                _boundSceneTurretCount++;
            }
        }

        /// <summary>Scene-authored turrets bound at session bind. Diagnostic, read by tests.</summary>
        public int BoundSceneTurretCount => _boundSceneTurretCount;

        [SimField(SimFieldClass.Presentation)]
        int _boundSceneTurretCount;

        /// <summary>
        /// The turret sweep's sibling, for the OTHER scene-authored gameplay objects: the
        /// generators, force fields, inventory and vehicle stations and sensor masts under
        /// <c>Resources/Prefabs/BaseObjects</c>. It hands each one's <see cref="Health"/> the
        /// same derived scene identity, so damage and death leave through the COMMITTED
        /// channel and are ordered by D-8 instead of raising a static directly.
        ///
        /// <para><b>Why this is needed when <see cref="BindUnattributedHealths"/> exists and
        /// its own summary already names "scene-authored generators, switches, turrets".</b>
        /// That sweep binds a Health from what the COLLIDER REGISTRY attributed, and for a
        /// base object the registry attributes nothing: <c>ColliderIdentityForge</c>
        /// classifies the <c>BaseObject</c> layer as a STATIC MAP layer, so every generator,
        /// station, mast and base turret is stamped with a <c>SimColliderAuthoring</c>
        /// carrying entity <c>0</c> and class <c>StaticLevel</c>, and the sweep's
        /// <c>binding.EntityId.Value == 0UL</c> guard skips it forever. The intent was
        /// written down and the layer table quietly defeated it. The FORCE FIELDS are the
        /// accidental control that proves it: they sit on the <c>ForceField</c> layer, which
        /// is a DYNAMIC sim layer, so they were never stamped, were adopted as scene
        /// entities, and are the only base object whose deaths already commit.
        ///
        /// Re-classifying the layer would have been the other fix and is deliberately NOT
        /// taken here: <c>StaticMapLayers</c> feeds the map collider digest, so moving a
        /// layer between the two sets moves manifest 6101 and forces every peer to re-approve
        /// content — a large, content-hash-moving change to fix a binding, when a sweep that
        /// derives the SAME id costs nothing on the wire.</para>
        ///
        /// <para><b>This does not despawn anything, by policy rather than by luck.</b> Every
        /// one of these prefabs is authored <c>destroyOnDeath=false</c> (the
        /// disabled-repairable pattern — a dead generator stays in the world so it can be
        /// repaired), and <see cref="Health.TryCommitDespawn"/> answers
        /// <c>death.policy_keeps_entity</c> for exactly that case. So a bound generator's
        /// death emits an <c>ObjectDestroyed</c> commit and asks the lifecycle backend for
        /// NOTHING — which matters, because these objects were never spawned through the
        /// backend and a despawn request naming one would be the ordering violation D-8
        /// fails closed on. <c>DeadUncommittedCount</c> is where they show up, and its own
        /// docs call that "the ordinary shape, not a stall".</para>
        ///
        /// <para><b>What this deliberately does NOT buy, so the row can be read honestly.</b>
        /// A CLIENT still learns nothing. There is no event-send system in the session — the
        /// only server→client channels are the baseline/delta snapshot and owner corrections
        /// — so a committed <c>ObjectDestroyed</c> for a generator never leaves the server.
        /// The client keeps computing <c>PowerNetwork.IsPowered</c> from its own local copy,
        /// which means its force fields stay solid after the server has dropped them. That is
        /// scene-entity state replication, it is a protocol atom, and it is recorded as a v14
        /// prerequisite rather than faked with a one-shot marker that would flash an
        /// explosion and leave the collider standing.</para>
        ///
        /// <para>Authority-scoped and degrading exactly as the turret sweep is: a predicting
        /// client binds nothing, and a composition with no damage egress (every EditMode
        /// fixture) binds nothing and every object keeps the legacy static raise.</para>
        /// </summary>
        void BindSceneAuthoredBaseObjects()
        {
            if (_sessionAuthority != SimulationAuthority.Server) return;
            if (_damageEgress == null) return;

            foreach ((string key, GameObject go) in
                     MapColliderIdentity.EnumerateColliderObjects(
                         UnityEngine.SceneManagement.SceneManager.GetActiveScene()))
            {
                if (go == null) continue;
                var health = go.GetComponent<Health>();
                // Already-bound is the normal case for a force field (the collider
                // registry got there first with the SAME derived id) and BindHealthIdentity
                // refuses a rebind anyway; skipping early keeps the count honest.
                if (health == null || health.BoundEntity != 0UL) continue;
                BindHealthIdentity(SceneAuthoredEntityIds.Derive(key), health);
                if (health.BoundEntity != 0UL) _boundSceneBaseObjectCount++;
            }
        }

        /// <summary>
        /// Scene-authored base objects whose Health this sweep bound. Diagnostic, read by
        /// tests and by the live runs: a ZERO here on a server means every generator and
        /// station is back on the legacy static-raise path, which is the silent regression
        /// this counter exists to make loud.
        /// </summary>
        public int BoundSceneBaseObjectCount => _boundSceneBaseObjectCount;

        [SimField(SimFieldClass.Presentation)]
        int _boundSceneBaseObjectCount;

        /// <summary>
        /// D-3b M1 — the session's ONE public registration seam, and the only route by
        /// which a later milestone may add a system to a bound session.
        ///
        /// <para>It exists so the §C11 host-never-predicts guard has a single door to
        /// stand in. M3's <c>OwnerPredictionController</c> registers through here; an
        /// authoritative session that is asked to carry an
        /// <see cref="IOwnerPredictionPath"/> refuses BY NAME
        /// (<see cref="HostNeverPredictsException"/>) rather than skipping the
        /// registration — a silently skipped system is indistinguishable from one that
        /// never existed, which is the false green this guard exists to prevent.</para>
        ///
        /// <para><b>The window is bind-to-first-tick, measured not assumed.</b>
        /// <c>SimPipeline</c> seals itself on the host's first <c>Advance</c>
        /// (<c>SimulationPipeline.cs</c>) and a sealed pipeline refuses every
        /// registration by name. So a later milestone registers here between
        /// <see cref="BindSession(SimulationContentManifest, ulong, SimulationAuthority,
        /// SimulationExecutionMode, SimulationSessionCapabilities)"/> and the first
        /// <c>Update</c> — which is the shipping order already
        /// (<c>SandboxSimulationSessionInstaller</c> composes in <c>Start</c>). The §C11
        /// guard deliberately runs BEFORE the pipeline is consulted, so a prediction
        /// path offered to an authoritative session is refused as a §C11 violation
        /// rather than as a sealing error, whichever comes first in time.</para>
        /// </summary>
        public void RegisterSessionSystem(ISimSystem system)
        {
            if (system == null) throw new ArgumentNullException(nameof(system));
            if (!_sessionBound)
                throw new InvalidOperationException(
                    "A system may only be registered into a BOUND session; the " +
                    "composition's own systems are registered by BindSession.");
            RegisterGuarded(system);
        }

        /// <summary>
        /// Every registration this session performs goes through here — the ones
        /// <see cref="BindSessionCore"/> installs and the ones
        /// <see cref="RegisterSessionSystem"/> adds later. The guard runs BEFORE the
        /// pipeline sees the system, so a refused prediction path leaves the pipeline
        /// exactly as it was.
        /// </summary>
        void RegisterGuarded(ISimSystem system)
        {
            OwnerPredictionPathGuard.VerifyRegistrationOrThrow(_sessionAuthority, system);
            _host.Register(system);
            if (OwnerPredictionPathGuard.IsPredictionPath(system))
                _registeredPredictionPaths++;
        }

        /// <summary>
        /// How many scene-authored dynamic colliders this bind adopted (ADR-0007 R2).
        /// Diagnostic only — the registry is the authority.
        /// </summary>
        public int AdoptedSceneColliderCount => _adoptedSceneColliders;

        [SimField(SimFieldClass.SimConfig)]
        ProjectileSystem _projectiles;

        [SimField(SimFieldClass.SimConfig)]
        SimulationDamageEgress _damageEgress;
        [SimField(SimFieldClass.SimConfig)]
        DeathStateCommitSystem _deathState;
        [SimField(SimFieldClass.SimConfig)]
        LifecycleCommittedEffectsSystem _lifecycleCommittedEffects;

        DespawnExecutionSystem _despawnExecution;

        /// <summary>
        /// The session's damage/death egress (C5 milestone 4), or null in a
        /// bound-but-eventless composition. Read-only surface for the live evidence runs
        /// and for tests; nothing rebinds through here.
        /// </summary>
        public SimulationDamageEgress DamageEgressOrNull => _sessionBound ? _damageEgress : null;

        /// <summary>
        /// Committed <c>ObjectDestroyed</c> events this session recorded, or −1 when the
        /// composition carries no egress. A live kill that reports zero here took the
        /// legacy static raise, which is exactly the failure this milestone removed.
        /// </summary>
        public long CommittedObjectDestroyedCount =>
            _damageEgress != null ? _damageEgress.ObjectDestroyedEventCount : -1L;

        /// <summary>Despawn commits latched by the stage-7 death system, or −1.</summary>
        public long CommittedDespawnCount =>
            _deathState != null ? _deathState.CommittedDespawnCount : -1L;

        /// <summary>
        /// Bodies actually removed by the stage-11 executor (D-3 M4), or −1. A session
        /// reporting commits here but no executions has deferred a removal nothing performs,
        /// which is the exact failure F17's pair exists to make visible rather than silent.
        /// </summary>
        public long ExecutedDespawnCount =>
            _despawnExecution != null ? _despawnExecution.ExecutedDespawnCount : -1L;

        /// <summary>Healths carrying simulation identity in this session, or −1.</summary>
        public int BoundHealthCount =>
            _damageEgress != null ? _damageEgress.BoundHealthCount : -1;

        /// <summary>
        /// Gives a <see cref="Health"/> the identity its colliders already carry, so damage
        /// and death can leave through the commit channel instead of a static raise.
        ///
        /// <para>Two callers, matching the two ways an entity gets identity here: the avatar
        /// seams (<see cref="RegisterAvatar"/> / offline adoption), which KNOW the entity,
        /// and the per-frame sweep below for everything the collider registry attributed —
        /// scene-authored generators, switches, turrets, vehicles. A Health the registry
        /// cannot attribute keeps the legacy path, which is the same fail-closed answer the
        /// deterministic splash selection already gives it.</para>
        /// </summary>
        void BindHealthIdentity(EntityId entity, Health health)
        {
            if (_damageEgress == null || health == null || entity.Value == 0UL) return;
            if (health.BoundEntity == entity.Value) return;
            if (health.BoundEntity != 0UL) return;
            _damageEgress.BindHealth(entity, health);
        }

        void BindUnattributedHealths()
        {
            if (_damageEgress == null || _registry == null) return;

            List<Health> healths = RegistryOf<Health>.Items;
            for (int i = 0; i < healths.Count; i++)
            {
                Health health = healths[i];
                if (health == null || health.BoundEntity != 0UL) continue;

                Collider[] colliders = health.GetComponentsInChildren<Collider>(true);
                for (int c = 0; c < colliders.Length; c++)
                {
                    if (!_registry.TryResolveBinding(colliders[c], out SimColliderBinding binding))
                        continue;
                    if (binding.EntityId.Value == 0UL) continue;
                    BindHealthIdentity(binding.EntityId, health);
                    break;
                }
            }
        }

        /// <summary>
        /// Bound projectile steps since bind (C5 milestone 5). Diagnostic surface for the
        /// live evidence runs: a session that reports zero here while projectiles are in
        /// the air is running the legacy driver, which is the failure the branch
        /// discipline exists to make visible rather than plausible.
        /// </summary>
        public long SteppedProjectileCount =>
            _projectiles != null ? _projectiles.SteppedProjectileCount : -1L;

        /// <summary>
        /// Runtime avatars are lifecycle-owned even when they already exist at session bind.
        /// Their colliders must enter through RegisterAvatarColliders, never through the
        /// permanent scene-furniture adoption pass.
        /// </summary>
        internal static bool IsLifecycleOwnedAvatarCollider(Collider collider) =>
            collider != null &&
            collider.GetComponentInParent<PlayerAvatar>(true) != null;

        /// <summary>
        /// Builds the collider registry in the one order that is honest about what the
        /// world contains (ADR-0007 R2/R3):
        ///
        /// <list type="number">
        /// <item>partition the loaded in-mask colliders into FORGE-AUTHORED (they carry
        /// <see cref="SimColliderAuthoring"/>) and SCENE-AUTHORED DYNAMIC (they do
        /// not — the force fields, target dummies and parked vehicles the map forge
        /// deliberately never stamped, because they are entities, not map);</item>
        /// <item>build the sealed static registry from the authored set, which keeps its
        /// fail-closed rule intact for anything genuinely missing identity;</item>
        /// <item>take the registry's ONE registration token, adopt the scene-authored
        /// dynamics through it with ids derived from their permanent scene keys, and
        /// hand the same token on to the entity lifecycle backend, which owns every
        /// subsequent registration.</item>
        /// </list>
        ///
        /// <para>The adopted entities are permanent: they are registered once and never
        /// unregistered, because a dummy dying disables its collider, it does not cease
        /// to be that dummy. Nothing here rides the wire — adoption is a pure function of
        /// the loaded scene, so every peer performs it identically without a message.</para>
        /// </summary>
        SimColliderRegistry BuildRegistryAndAdoptSceneEntities(
            SimulationSessionCapabilities capabilities, out int adopted)
        {
            Collider[] loaded = UnityEngine.Object.FindObjectsByType<Collider>(
                FindObjectsInactive.Include);
            var authored = new List<Collider>(loaded.Length);
            var sceneDynamic = new List<Collider>();
            for (int i = 0; i < loaded.Length; i++)
            {
                Collider collider = loaded[i];
                if (collider == null) continue;
                // GameBootstrap may spawn the offline player before the session binds.
                // It is still a lifecycle entity, not permanent scene furniture; adopting
                // it here would pre-register its collider under a scene-derived id and make
                // the real avatar registration throw every frame.
                if (IsLifecycleOwnedAvatarCollider(collider)) continue;
                if ((simulationQueryLayerMask & (1u << collider.gameObject.layer)) == 0)
                {
                    authored.Add(collider);
                    continue;
                }
                if (collider.GetComponents<SimColliderAuthoring>().Length == 0)
                    sceneDynamic.Add(collider);
                else
                    authored.Add(collider);
            }

            SimColliderRegistry registry =
                SimColliderRegistry.Build(authored, simulationQueryLayerMask);
            SimColliderRegistrationToken token = registry.AcquireRegistrationToken();
            adopted = AdoptSceneAuthoredColliders(registry, token, sceneDynamic);

            // The bootstrap RETAINS the one token as well as handing it on. Avatars enter
            // and leave the simulation through RegisterAvatar/UnregisterAvatar here, not
            // through the lifecycle backend — they are NGO-spawned player objects, not
            // pooled content — so their colliders must be registered from the same seam
            // that binds their world query, and that seam needs the token.
            _colliderToken = token;
            capabilities?.ColliderRegistrar?.BindColliderRegistry(registry, token);
            return registry;
        }

        int AdoptSceneAuthoredColliders(
            SimColliderRegistry registry,
            SimColliderRegistrationToken token,
            List<Collider> sceneDynamic)
        {
            if (sceneDynamic.Count == 0) return 0;

            var keysByObject = new Dictionary<GameObject, string>();
            foreach ((string key, GameObject go) in
                     MapColliderIdentity.EnumerateColliderObjects(
                         UnityEngine.SceneManagement.SceneManager.GetActiveScene()))
                keysByObject[go] = key;

            var ordinals = new Dictionary<GameObject, int>();
            var entitiesByKey = new Dictionary<ulong, string>();
            int adopted = 0;
            for (int i = 0; i < sceneDynamic.Count; i++)
            {
                Collider collider = sceneDynamic[i];
                GameObject owner = collider.gameObject;
                if (!keysByObject.TryGetValue(owner, out string key))
                    throw new SimColliderRegistryException(
                        owner.name + ": an in-mask collider with no SimColliderAuthoring " +
                        "and no stable key in the active scene cannot be given identity. " +
                        "Missing identity is a scene-registration failure, never a " +
                        "runtime guess — forge the object into the scene or stamp it.");

                EntityId entity = SceneAuthoredEntityIds.Derive(key);
                if (entitiesByKey.TryGetValue(entity.Value, out string previous) &&
                    !string.Equals(previous, key, StringComparison.Ordinal))
                    throw new SimColliderRegistryException(
                        "Scene-authored entity id " + entity.Value + " collides: " +
                        previous + " and " + key + ".");
                entitiesByKey[entity.Value] = key;

                ordinals.TryGetValue(owner, out int ordinal);
                ordinals[owner] = ordinal + 1;

                registry.RegisterDynamic(
                    token,
                    collider,
                    new SimColliderBinding(
                        new StableColliderId(
                            SimColliderIdSpace.DeriveDynamic(entity, ordinal)),
                        entity,
                        SimColliderClass.ServerOnlyDynamic));
                adopted++;
            }

            return adopted;
        }

        /// <summary>
        /// The bound world query, or null when no session is bound. C5 milestone 3:
        /// <c>Explosion.Apply</c> reads it to resolve splash deterministically instead of
        /// calling static <c>Physics</c>. Read-only — nothing may rebind through here.
        /// </summary>
        public ISimWorldQuery WorldOrNull => _sessionBound ? _world : null;

        /// <summary>
        /// The bound collider registry, or null when no session is bound. C5 milestone 6:
        /// <c>WeaponHitOrdering</c> reads it for the <c>StableColliderId</c> half of the §C6
        /// tie-break. Read-only — nothing registers through here; the one registration door
        /// is the token, and it stays where ADR-0007 R2 put it.
        /// </summary>
        public SimColliderRegistry ColliderRegistryOrNull => _sessionBound ? _registry : null;

        /// <summary>
        /// The distance quantum the bound world query orders by. Splash reads it so its
        /// tie-breaks use the SAME buckets every other query does; a second quantum would
        /// be a second determinism surface.
        /// </summary>
        public ushort DistanceQuantum => distanceQuantumMillimetres;

        /// <summary>
        /// The bound manifest's content hash as 64 lowercase hex digits, or empty when no
        /// session is bound. Read-only, and read by exactly one caller: the discovery
        /// heartbeat, which advertises it as DATA. Nothing gates on it — POSTURE.md is
        /// explicit that the content hash is not §C8-complete.
        /// </summary>
        public string ContentHashHex =>
            _sessionBound && _manifestHashHex != null ? _manifestHashHex : string.Empty;

        [SimField(SimFieldClass.Presentation)]
        string _manifestHashHex;

        /// <summary>
        /// Commands the applier actually delivered to an avatar (not the queue's
        /// acceptance count). Diagnostic read-only surface; see
        /// <see cref="PlayerAvatarCommandApplier.AppliedCommandCount"/>.
        /// </summary>
        public long AppliedCommandCount => _applier != null ? _applier.AppliedCommandCount : -1L;

        /// <summary>
        /// The command applier, exposed so the Networking layer can drain its §C16 missing-command
        /// reports at ITS tick boundary. Read-only access to an object whose mutating surface is
        /// the drain's; nothing outside the drain may call the apply bracket, and nothing does.
        /// Null before a session is bound.
        /// </summary>
        public PlayerAvatarCommandApplier CommandApplier => _applier;

        /// <summary>
        /// The authoritative tick, and whether it is ADVANCING.
        ///
        /// <para>D-2, and it exists because of a measured incident: at
        /// <c>Artifacts/d-1-b1-switch/runs/clean-20-01</c> t ≈ 48.71 s the host latched fatal, the
        /// tick froze, and the ingress path — which meters rate grants by this tick and spends by
        /// packet arrival — produced 786 <c>command_byte_limit</c> rejections attributed to the
        /// CLIENTS. Nothing reported that the authority had stopped. <c>CurrentSimTickLow32</c>
        /// alone cannot say so, because "no time has passed" and "the clock stopped" are the same
        /// observation from one sample.</para>
        /// </summary>
        public bool IsSimulationAdvancing =>
            _sessionBound && _host != null && !_host.IsFatal;

        /// <summary>
        /// Whether the movement stage would tick this motor. Registration and activity
        /// are different claims; an inactive actor is skipped in silence.
        /// </summary>
        public bool IsMovementActive(PlayerMotor motor) =>
            _actors != null && motor != null && _actors.IsActive(motor);

        /// <summary>
        /// The authoritative simulation tick, truncated to the 32 bits the wire carries
        /// (<see cref="PlayerCommand.Tick"/>). Truncation is the ENCODING, not a loss:
        /// <see cref="TickMath"/> compares by wrapped difference, so the low word is sufficient
        /// for any gap the acceptance window admits. Zero before a session is bound, which is the
        /// same answer the ingress path would have reached anyway — nothing can be enqueued then.
        /// </summary>
        public uint CurrentSimTickLow32 =>
            _sessionBound && _host != null ? unchecked((uint)_host.CurrentTick.Value) : 0u;

        /// <summary>
        /// The host's last COMMITTED tick, full width. Zero before a session is bound.
        ///
        /// <para><b>Read this only from outside the pipeline.</b> A system inside the tick
        /// must read <c>context.Time.Tick</c> — the EXECUTING tick — because
        /// <c>SimulationHost.Advance</c> commits its own tick only after the whole pipeline
        /// succeeds, so this value is one behind for the entire pipeline. The one caller
        /// today is <c>BaseTurret</c>, which is honestly outside the pipeline: turret fire
        /// is <c>Update</c>-driven and has no executing tick of its own, and it uses this
        /// value only as a freshness salt inside a lifecycle request sequence whose
        /// uniqueness comes from the turret's own monotonic shot counter.</para>
        /// </summary>
        public ulong CurrentSimTick =>
            _sessionBound && _host != null ? _host.CurrentTick.Value : 0UL;

        public SimCommandEnqueueResult EnqueueCommand(
            in SimPlayerCommand command)
        {
            if (!_sessionBound || _commands == null)
                throw new InvalidOperationException(
                    "Cannot enqueue before a canonical simulation session is bound.");
            return _commands.TryEnqueue(command);
        }

        /// <summary>
        /// Registers one avatar with this session. ALL OR NOTHING, and the reason is the
        /// caller: this runs inside <c>NetworkBehaviour.OnNetworkSpawn</c>, and Netcode
        /// LOGS-AND-SWALLOWS anything thrown out of a spawn callback. So a throw partway
        /// down this method used to leave an avatar that was half-registered and looked
        /// alive — collider identity and health identity in place, no command route — and
        /// the very next input packet for it reached <c>PlayerAvatarCommandApplier</c> with
        /// no route to apply to and latched the host fatal FOR EVERY PLAYER IN THE MATCH.
        /// One client's failed spawn, everybody's match (2026-08-17, entity 106).
        ///
        /// <para><b>The unwind is a <c>finally</c>, never a <c>catch</c>.</b> The exception
        /// is not observed, not softened and not counted as handled — it propagates exactly
        /// as it did before. What changes is only what it leaves behind: nothing registered,
        /// and the identity RETIRED in the command applier, so a command that arrives for an
        /// avatar this session refused is dropped-and-counted (the existing answer for "the
        /// route is deliberately gone") instead of read as "the transport named someone who
        /// does not exist" and killing the host. The blast radius was the defect; the throw
        /// was correct and stays.</para>
        /// </summary>
        public bool RegisterAvatar(EntityId entity, PlayerAvatar avatar)
        {
            EnsureBound();
            GroundProbe probe = avatar != null && avatar.motor != null
                ? avatar.motor.GetComponent<GroundProbe>()
                : null;
            if (probe == null)
                throw new InvalidOperationException(
                    "A registered motor requires GroundProbe.");

            bool completed = false;
            try
            {
                bool registered = RegisterAvatarUnguarded(entity, avatar, probe);
                completed = true;
                return registered;
            }
            finally
            {
                if (!completed) AbandonAvatarRegistration(entity, avatar);
            }
        }

        /// <summary>
        /// The registration itself. Split out so the guarded entry point above owns the
        /// unwind and this body stays a straight-line sequence of registrations — a
        /// try/finally wrapped around fifty lines of commentary hides which statements are
        /// inside it.
        /// </summary>
        bool RegisterAvatarUnguarded(EntityId entity, PlayerAvatar avatar, GroundProbe probe)
        {
            probe.BindWorldQuery(_world);
            RegisterAvatarColliders(entity, avatar);
            BindPackLifecycle(entity, avatar);
            BindHealthIdentity(entity, avatar.health);

            // D-3b M2. REGISTRATION SCOPE vs SIMULATION SCOPE — the distinction
            // SandboxSimulationSessionInstaller's own layer-mask doc already draws:
            // "registering more than any query asks for is free; registering less than a
            // query can return is FATAL." Everything above is registration — collider
            // identity, health identity, the probe's world binding — and a PredictingOwner
            // session needs all of it, because its world query resolves through the same
            // registry and an unattributable collider is a SimWorldQueryException, not a
            // miss. That gap is not hypothetical: it is the 66 587-exception splash fatal
            // recorded at RegisterAvatarColliders.
            //
            // Everything BELOW is simulation, and a client session takes none of it at M2:
            //
            //   _applier   — command routing. A client sends its commands to the
            //                authority; nothing enqueues locally until M3's controller
            //                does, and routing without a predictor routes nowhere.
            //   _actors    — the movement integrator. Driving it here would be prediction
            //                without a correction path, which is the mirror image of the
            //                §C11 violation the host guard refuses: simulate, never
            //                reconcile. M3 registers the owner's motor together with the
            //                OwnerPredictionController that corrects it.
            //   _gameplay  — energy, packs and WEAPONS. AvatarGameplaySystem calls
            //                WeaponController.StepWeaponsAndActions unconditionally, and
            //                the owning client mirrors the server's loadout for
            //                presentation (R24), so a registered client gameplay actor
            //                would FIRE locally — spawning projectiles into a session
            //                whose lifecycle capability is the C1Unavailable placeholder,
            //                on top of the server's own replicated shot.
            //
            // §C15.3 is the outer bound: D-3b predicts the owner's own avatar and nothing
            // else, so remote proxies must never reach the sets below either. Returning
            // true is not a courtesy — the avatar IS registered with this session, and
            // NetworkPlayerOwnership treats false as a hard failure.
            if (_sessionAuthority == SimulationAuthority.PredictingOwner)
                return true;

            bool routed = _applier.Register(entity, avatar);
            bool driven = _actors.Add(entity, avatar.motor);
            bool gameplay = _gameplayActors.Register(entity, avatar);
            return routed || driven || gameplay;
        }

        /// <summary>
        /// Undoes a registration that threw partway, then gets out of the exception's way.
        ///
        /// <para>Every call here is a no-op on something that was never registered, which
        /// is what lets one unwind serve a failure at any point in the sequence. It runs
        /// with an exception in flight, so it deliberately contains nothing that can throw
        /// on its own — no allocation, no component lookup on a possibly-destroyed avatar —
        /// because an exception raised inside a <c>finally</c> REPLACES the real one and
        /// the real one is the diagnosis.</para>
        ///
        /// <para><see cref="PlayerAvatarCommandApplier.RetireEntity"/> is the load-bearing
        /// line and it is last: the applier's own <c>Unregister</c> retires the id only if
        /// the route had been added, and the failure this exists for happens BEFORE that.
        /// Retiring explicitly is what makes a command for this avatar a counted drop
        /// instead of a host-wide fatal.</para>
        ///
        /// <para>Two things are deliberately NOT undone. <c>GroundProbe.BindWorldQuery</c>
        /// has no unbind that is safe to call from here — the probe refuses rebinding to a
        /// foreign live world on purpose, and teardown owns that. Pack lifecycle binding
        /// lives on the avatar and dies with it. Neither is host state: neither can be
        /// walked by a tick, so neither can corrupt a session the way a routeless avatar
        /// in the command applier does.</para>
        /// </summary>
        void AbandonAvatarRegistration(EntityId entity, PlayerAvatar avatar)
        {
            if (avatar != null)
            {
                UnregisterAvatarColliders(avatar);
                _applier?.Unregister(avatar);
                if (avatar.motor != null) _actors?.Remove(avatar.motor);
                _gameplayActors?.Unregister(avatar);
            }

            _applier?.RetireEntity(entity);
        }

        /// <summary>
        /// D-3b row 4b — THE ONE AVATAR A PREDICTING CLIENT DRIVES: its own owner's.
        ///
        /// <para><b>Why this is a second door and not a flag on <see cref="RegisterAvatar"/>.</b>
        /// Ownership is a Netcode fact and <see cref="RegisterAvatar"/> has no way to see it; a
        /// bool parameter would make "predict this one" the caller's word against a method whose
        /// every other caller passes false. A named entry point makes the §C15.3 bound —
        /// <i>D-3b predicts the OWNER's own avatar and nothing else</i> — visible at the call
        /// site and greppable, and it makes a remote proxy reaching the movement integrator a
        /// compile-time impossibility rather than an argument.</para>
        ///
        /// <para><b>It adds the motor to the movement actors and NOTHING else</b>, which is the
        /// exact half <see cref="RegisterAvatar"/>'s <c>PredictingOwner</c> stand-down withheld
        /// at M2 and named as M3's to claim. The other two stay withheld and the reasons are
        /// unchanged: the applier would route commands a client never receives (the owner's own
        /// input arrives through <c>OwnerPredictionController.SubmitCommand</c>, not through a
        /// queue), and a registered gameplay actor would FIRE the owner's mirrored loadout
        /// locally into a session whose lifecycle capability is the <c>C1Unavailable</c>
        /// placeholder.</para>
        ///
        /// <para>Adding the motor is what sets <c>PlayerMotor.DrivenExternally</c>, and that is
        /// load-bearing twice over: it stops the motor's own <c>Update</c> from advancing a
        /// second, unaligned integrator, and it is what makes the controller's replay bracket
        /// legal — <c>BeginExternalTick</c> THROWS on a motor the host does not own.</para>
        ///
        /// <para>Refuses on any authority but <see cref="SimulationAuthority.PredictingOwner"/>,
        /// fail-closed in the same direction the §C11 guard is: a host or a dedicated server
        /// reaching this method is a composition error, not a case to absorb.</para>
        /// </summary>
        /// <returns><c>false</c> when the motor was already registered — a recycled
        /// <c>NetworkObject</c> can spawn twice, and a second registration is a no-op by
        /// contract rather than a failure.</returns>
        public bool RegisterPredictedOwner(EntityId entity, PlayerAvatar avatar)
        {
            EnsureBound();
            if (_sessionAuthority != SimulationAuthority.PredictingOwner)
                throw new InvalidOperationException(
                    "Only a PredictingOwner session may drive an avatar's motor locally; §C11 " +
                    "marks every authoritative role ❌ for prediction.");
            if (avatar == null) throw new ArgumentNullException(nameof(avatar));
            if (avatar.motor == null)
                throw new InvalidOperationException(
                    "A predicted owner requires a PlayerMotor: §C15.1 confines prediction to " +
                    "the motor's own integrator.");

            return _actors.Add(entity, avatar.motor);
        }

        /// <summary>
        /// ADR-0007 identity for the avatar's own colliders.
        ///
        /// <para>WHY THIS EXISTS, and why it did not until now: an avatar's
        /// <c>CharacterController</c> sits on the Damageable layer and had no registry
        /// binding, so any query sweeping that layer resolved an unknown collider and
        /// latched the host fatal. Nothing swept it until C5 splash — <c>GroundProbe</c>
        /// uses <c>GroundMask</c>, which excludes it — so the gap has been present since
        /// C2 and invisible for exactly as long. Measured:
        /// <c>Artifacts/c5-m3-splash-live/</c>, 66 587 exceptions from one turret blast.</para>
        ///
        /// <para>Ids come from <see cref="SimColliderIdSpace.DeriveDynamic"/> (bit 31 set,
        /// the lifecycle-derived half) over the avatar's ENTITY id, which already exists
        /// in the bit-48 avatar namespace. Nothing new is invented: this is the same
        /// derivation the lifecycle backend uses for pooled content, one call site over.</para>
        ///
        /// <para>Class is <see cref="SimColliderClass.ServerOnlyDynamic"/>, matching
        /// vehicles. Promoting the avatar to a predicted class is B2/D's decision, not
        /// C5's — a predicting client that could see its own avatar in a query would need
        /// the rollback story for that query first.</para>
        ///
        /// <para>REGISTRATION SURVIVES DEATH — NETWORKED. Respawn recycles the NetworkObject
        /// and keeps the entity id, and death toggles collider ENABLEMENT, not registration
        /// — the target-dummy precedent. So there is no churn there across a death/revive,
        /// and the live check verifies exactly that.</para>
        ///
        /// <para>OFFLINE IS THE OTHER SHAPE, and the difference is load-bearing:
        /// <c>RespawnManager</c> destroys the avatar and instantiates a new one, so a death
        /// produces a NEW avatar under a NEW bit-48 id and the dead one's entry set must be
        /// reclaimed — <see cref="PruneDestroyedAvatarColliders"/>. Two lifetimes, one
        /// registration seam.</para>
        ///
        /// <para>TWO ENTITY-ID ALLOCATORS, deliberately (R23). Networked avatars carry NGO's
        /// <c>NetworkObjectId</c> (low band); offline avatars get
        /// <see cref="LocalEntityIdBase"/>-based session-local ids. Both are landed and
        /// correct, and <see cref="SimColliderIdSpace.DeriveDynamic"/> is indifferent to
        /// which produced the entity. Unifying them is B2/D's question, not C5's — it is
        /// recorded in the D-prediction preconditions, not answered here.</para>
        /// </summary>
        void RegisterAvatarColliders(EntityId entity, PlayerAvatar avatar)
        {
            if (_colliderToken == null || _registry == null || avatar == null) return;
            if (_avatarColliders.ContainsKey(avatar)) return;   // already registered; a revive is not a re-entry

            Collider[] all = avatar.GetComponentsInChildren<Collider>(true);
            var registered = new List<Collider>(all.Length);
            int ordinal = 0;
            for (int i = 0; i < all.Length; i++)
            {
                Collider collider = all[i];
                if (collider == null) continue;

                // NOT filtered by simulationQueryLayerMask. Three scopes, deliberately
                // distinct (C5 milestone 3):
                //   registration scope — here: every collider on the rig gets identity;
                //   query scope        — SandboxSimulationSessionInstaller
                //                        .SimulationQueryLayerMask: what MAY be resolved;
                //   caller scope       — the mask an individual query passes: what a
                //                        given query actually wants.
                // Filtering registration by the query mask was a real bug for one live
                // run (Artifacts/c5-m3-splash-live-2): splash asks for
                // GameLayers.DamageableMask, so PhysX handed back the avatar collider,
                // and the one collider the blast was about to hit had no identity —
                // 69,648 SimWorldQueryException. Registering wider than any query asks
                // is free; registering narrower than a query can return is fatal.

                _registry.RegisterDynamic(
                    _colliderToken,
                    collider,
                    new SimColliderBinding(
                        new StableColliderId(
                            SimColliderIdSpace.DeriveDynamic(entity, ordinal)),
                        entity,
                        SimColliderClass.ServerOnlyDynamic));
                registered.Add(collider);
                ordinal++;
            }

            if (registered.Count > 0) _avatarColliders[avatar] = registered.ToArray();
        }

        /// <summary>
        /// D-3 M4 `[C-D3-3]` — THE REGISTRATION DOOR FOR RUNTIME-SPAWNED SCENE FURNITURE,
        /// and the answer to the enumeration gap that made the other three items of M4
        /// unsatisfiable.
        ///
        /// <para><b>The gap.</b> A vehicle a <c>VehicleStation</c> summons, or one
        /// <c>MatchWorldReset</c> re-instantiates, entered NO service at all: no lifecycle,
        /// no entity id, no collider identity. Its <c>Health</c> never appeared in
        /// <c>SimulationDamageEgress.BoundEntitiesAscending</c>, so the death→commit→despawn
        /// discipline could not govern it — and its in-mask colliders had no identity, which
        /// is the R23 class: not working-but-ugly, a latched fatal one splash sweep away
        /// (<c>SimWorldQueryException</c>, measured at 66 587 exceptions from one turret
        /// blast in <c>Artifacts/c5-m3-splash-live/</c>).</para>
        ///
        /// <para><b>Why the door and not backend spawn-by-content-id.</b> The plan's fuller
        /// option is a lifecycle spawn keyed on a <c>StableContentId</c>, and it is not
        /// available here: <c>Vehicle_Shrike</c> and <c>Vehicle_Havoc</c> carry no content id
        /// and are absent from <c>DefaultNetworkPrefabs</c> (only <c>Vehicle_R35</c> = 7002
        /// and <c>Vehicle_Sparrow</c> = 7003 exist), and allocating ids is an a2 inventory act
        /// this zero-atom milestone may not take. §4.1 names the registration door as the
        /// sanctioned MINIMAL option, and this is it.</para>
        ///
        /// <para><b>THE NAMESPACE, AND THE ARGUMENT FOR IT.</b> The id is minted in the
        /// SIMULATION-SPAWNED band (<c>SimulationSpawnedEntityIds</c>, bit 50) via the same
        /// <c>DeriveDeployable</c> derivation pack deployables use. Each of the three
        /// alternatives was rejected for a reason, not by elimination:
        /// <list type="bullet">
        /// <item><b>Scene-authored (bit 49) — REJECTED.</b> Re-deriving the predecessor's
        /// scene key would hand the replacement the DEAD BODY'S id. For
        /// <c>HealthTombstones.ServerRetentionTicks</c> (= 16) ticks that id still resolves to a
        /// retired victim, so a kill-feed line drained after the respawn would name the new
        /// vehicle as the thing that just died — exactly the reuse <c>Health.OnDisable</c>
        /// warns about ("a reused entity id resolve to last life's body in the commit
        /// window"). A station-summoned vehicle also has no scene key at all.</item>
        /// <item><b>Avatar band (bit 48 upward) — REJECTED.</b> D-3 is in the middle of
        /// DECLARING that band (OQ-8: the guard, the predicate, the ladder comment, ADR-0008).
        /// Putting vehicles in it while it is being named is how a namespace acquires a
        /// second meaning nobody wrote down.</item>
        /// <item><b>Simulation-spawned (bit 50) — CHOSEN.</b> It is what this entity IS: it
        /// did not exist at scene load, the session created it, and it is not an avatar.</item>
        /// </list></para>
        ///
        /// <para><b>Why the owner is the SPAWNER's scene identity.</b> <c>DeriveDeployable</c>
        /// hashes (owner, sequence), and every other caller passes an AVATAR id as the owner.
        /// A bit-49 owner therefore cannot collide with any deployable derivation in the
        /// tree, which is a property of the input space rather than of hash luck. The
        /// sequence is a session-monotonic counter, so a respawn can never re-mint its dead
        /// predecessor's id however many times a pad recycles.</para>
        ///
        /// <para>Returns the minted id, or <c>default</c> when there is no session to
        /// register into — an unbound composition, or the offline-stepping fallback with no
        /// sim host. That is not a silent failure: the caller's object then has no identity,
        /// its <c>Health</c> stays unbound, and <c>Health.ApplyDamage</c>'s ungoverned branch
        /// removes it immediately, exactly as it did before M4.</para>
        /// </summary>
        public EntityId RegisterRuntimeSpawnedEntity(GameObject spawned, GameObject spawner)
        {
            if (spawned == null || !_sessionBound ||
                _registry == null || _colliderToken == null)
                return default;
            if (_runtimeSpawnedColliders.ContainsKey(spawned)) return default;

            EntityId owner = SceneAuthoredEntityIds.Derive(
                StableSpawnerKey(spawner != null ? spawner : gameObject));
            EntityId entity = SimulationSpawnedEntityIds.DeriveDeployable(
                owner, ++_nextRuntimeSpawnSequence);

            Collider[] all = spawned.GetComponentsInChildren<Collider>(true);
            var registered = new List<Collider>(all.Length);
            int ordinal = 0;
            for (int i = 0; i < all.Length; i++)
            {
                Collider collider = all[i];
                if (collider == null) continue;

                // Registration scope is deliberately wider than any query mask, for the
                // reason RegisterAvatarColliders records at length: registering narrower
                // than a query can return is fatal, registering wider is free.
                _registry.RegisterDynamic(
                    _colliderToken,
                    collider,
                    new SimColliderBinding(
                        new StableColliderId(
                            SimColliderIdSpace.DeriveDynamic(entity, ordinal)),
                        entity,
                        SimColliderClass.ServerOnlyDynamic));
                registered.Add(collider);
                ordinal++;
            }

            _runtimeSpawnedColliders[spawned] = registered.ToArray();

            // Bind the Health here rather than waiting for BindUnattributedHealths' sweep:
            // the sweep would find it next Update anyway, and a vehicle that took a hit in
            // the frame it spawned would otherwise emit through the legacy path for one
            // frame. Same method, same guards — this is the "seams that KNOW the entity"
            // caller BindHealthIdentity's own docs describe.
            BindHealthIdentity(entity, spawned.GetComponent<Health>());
            return entity;
        }

        /// <summary>
        /// A stable, hierarchy-derived key for the spawner. Not the collider forge's exact
        /// scene key — it does not have to be: this value is a SALT that separates one
        /// spawner's sequence space from another's, never an id anyone resolves against.
        /// </summary>
        static string StableSpawnerKey(GameObject spawner)
        {
            string path = spawner.name;
            for (Transform t = spawner.transform.parent; t != null; t = t.parent)
                path = t.name + "/" + path;
            return "/runtime-spawn/" + path;
        }

        /// <summary>
        /// The reclamation half, and it exists for the same reason
        /// <see cref="PruneDestroyedAvatarColliders"/> does: a destroyed body's colliders
        /// would otherwise pin registry entries for the life of the session — one leak per
        /// vehicle death. Called off the same per-frame signal, and it uses
        /// <c>ReferenceEquals</c> for the same reason: Unity reports a DESTROYED object as
        /// null, and a destroyed object is precisely what a prune arrives holding.
        /// </summary>
        void PruneDestroyedRuntimeSpawnedColliders()
        {
            if (_colliderToken == null || _registry == null ||
                _runtimeSpawnedColliders.Count == 0) return;

            _prunedSpawns.Clear();
            foreach (KeyValuePair<GameObject, Collider[]> pair in _runtimeSpawnedColliders)
                if (pair.Key == null) _prunedSpawns.Add(pair.Key);

            for (int i = 0; i < _prunedSpawns.Count; i++)
            {
                GameObject dead = _prunedSpawns[i];
                if (!_runtimeSpawnedColliders.TryGetValue(dead, out Collider[] colliders))
                    continue;
                for (int j = 0; j < colliders.Length; j++)
                {
                    if (ReferenceEquals(colliders[j], null)) continue;
                    _registry.UnregisterDynamic(_colliderToken, colliders[j]);
                }
                _runtimeSpawnedColliders.Remove(dead);
            }

            _prunedSpawns.Clear();
        }

        /// <summary>Live runtime-spawned collider registrations. Diagnostic; read by tests.</summary>
        public int RegisteredRuntimeSpawnedColliderCount
        {
            get
            {
                int n = 0;
                foreach (KeyValuePair<GameObject, Collider[]> pair in _runtimeSpawnedColliders)
                    n += pair.Value != null ? pair.Value.Length : 0;
                return n;
            }
        }

        void UnregisterAvatarColliders(PlayerAvatar avatar)
        {
            if (_colliderToken == null || _registry == null || avatar == null) return;
            if (!_avatarColliders.TryGetValue(avatar, out Collider[] colliders)) return;

            for (int i = 0; i < colliders.Length; i++)
            {
                if (colliders[i] == null) continue;   // destroyed with the rig; nothing to unbind
                _registry.UnregisterDynamic(_colliderToken, colliders[i]);
            }
            _avatarColliders.Remove(avatar);
        }

        /// <summary>
        /// R23 §2. Offline respawn does NOT recycle: <c>RespawnManager</c> destroys the
        /// avatar's GameObject and instantiates a fresh one, which the adopt loop then
        /// takes under a NEW bit-48 id. So the networked assumption behind
        /// <see cref="RegisterAvatarColliders"/> — "registration survives death because the
        /// NetworkObject is recycled" — does not hold offline, and without this pass every
        /// offline death would leave a dead avatar's entry set in the map forever.
        ///
        /// <para>It runs beside the actor prunes, off the same signal, because that is
        /// where "this avatar is gone" is already known. It cannot delegate to
        /// <see cref="UnregisterAvatarColliders"/>: that method guards on
        /// <c>avatar == null</c>, and Unity's overloaded <c>==</c> reports a DESTROYED
        /// avatar as null, so the one case this pass exists for is the one case that guard
        /// rejects. Dictionary lookup is by reference identity and still finds the entry.</para>
        /// </summary>
        void PruneDestroyedAvatarColliders()
        {
            // Destroyed avatars must not pin a warning record either, or a respawn loop
            // would grow the set for the lifetime of the session.
            if (_foreignBoundAvatars.Count != 0)
                _foreignBoundAvatars.RemoveWhere(a => a == null);

            if (_colliderToken == null || _registry == null ||
                _avatarColliders.Count == 0) return;

            _prunedAvatars.Clear();
            foreach (KeyValuePair<PlayerAvatar, Collider[]> pair in _avatarColliders)
                if (pair.Key == null) _prunedAvatars.Add(pair.Key);   // destroyed, not absent

            for (int i = 0; i < _prunedAvatars.Count; i++)
            {
                PlayerAvatar dead = _prunedAvatars[i];
                if (!_avatarColliders.TryGetValue(dead, out Collider[] colliders)) continue;
                for (int j = 0; j < colliders.Length; j++)
                {
                    // NOT `colliders[j] == null`: the rig is destroyed, so Unity's operator
                    // says null for every one of them, and skipping on that basis leaks the
                    // registry entry the prune exists to reclaim. ReferenceEquals separates
                    // "destroyed" from "never there"; UnregisterDynamic accepts the former.
                    if (ReferenceEquals(colliders[j], null)) continue;
                    _registry.UnregisterDynamic(_colliderToken, colliders[j]);
                }
                _avatarColliders.Remove(dead);
            }

            // Do not hold destroyed references between frames.
            _prunedAvatars.Clear();
        }

        /// <summary>Live avatar-collider registrations. Read by the live check for churn.</summary>
        public int RegisteredAvatarColliderCount
        {
            get
            {
                int n = 0;
                foreach (KeyValuePair<PlayerAvatar, Collider[]> pair in _avatarColliders)
                    n += pair.Value != null ? pair.Value.Length : 0;
                return n;
            }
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

        /// <summary>
        /// The avatar leaves the session — a disconnect, or the despawn half of a recycle.
        ///
        /// <para><b>The identity is released FIRST, and that line is the whole fix for the
        /// disconnect leak.</b> Everything below it drops something the session can rebuild:
        /// collider registrations, a command route, actor membership. The D-8 ordering slot
        /// is the one thing that could not be rebuilt, because a LIVE generation is never
        /// evictable — that is what makes reclaim safe — so an avatar that left without ever
        /// completing its chain held a slot for the life of the process. Death already
        /// completed the chain and reused the slot at the next generation; disconnect
        /// completed nothing, and every disconnected player cost one slot permanently.</para>
        ///
        /// <para>It is a synthetic despawn rather than a "forget this identity" door, for
        /// the reason <c>SimulationDamageEgress.ReleaseBoundIdentity</c> sets out at length:
        /// a player who disconnected genuinely HAS left the world, so walking their lifecycle
        /// to its declared end describes what happened, while a forget-door would be able to
        /// erase an ordering violation in flight.</para>
        ///
        /// <para><b>It cannot double-fire.</b> The release is idempotent twice over — the
        /// egress drops the binding before it completes anything, so a second call finds no
        /// binding, and the guard's walk is empty on an identity already at <c>Despawn</c>.
        /// A player who disconnects in the same tick they die therefore takes the death
        /// chain, and this call changes nothing.</para>
        /// </summary>
        public bool UnregisterAvatar(PlayerAvatar avatar)
        {
            EnsureBound();
            if (avatar == null) throw new ArgumentNullException(nameof(avatar));
            if (_damageEgress != null && avatar.health != null)
                _damageEgress.ReleaseBoundIdentity(avatar.health);
            UnregisterAvatarColliders(avatar);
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
            PruneDestroyedAvatarColliders();
            PruneDestroyedRuntimeSpawnedColliders();
            BindUnattributedHealths();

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

            // A scene can outlive its serial simulation session (role transitions,
            // reconnect and repeated-session tests all do this). Release only bindings
            // owned by this host's world; GroundProbe deliberately refuses rebinding to
            // a foreign live world, and teardown must not weaken that guard.
            if (_world != null)
            {
                GroundProbe[] probes = UnityEngine.Object.FindObjectsByType<GroundProbe>(
                    FindObjectsInactive.Include);
                for (int i = 0; i < probes.Length; i++)
                {
                    if (!ReferenceEquals(probes[i].WorldOrNull, _world)) continue;

                    // The actor set has just released this motor, which would otherwise
                    // resume its local Update loop against an intentionally unbound probe
                    // during the session-handoff frame. An ended session may neither keep
                    // driving nor hand simulation back implicitly. The next ownership or
                    // session composition explicitly enables/drives the motor it owns.
                    PlayerMotor motor = probes[i].GetComponent<PlayerMotor>();
                    if (motor != null) motor.enabled = false;
                    probes[i].UnbindWorldQuery(_world);
                }
            }

            // The turret half of the same rule the probe block above states: a scene
            // outlives its serial session, and a base turret holding a dead lifecycle
            // would spawn a round into a torn-down backend during the handoff frame and
            // would make the NEXT session's bind throw. Release only what THIS host
            // installed — UnbindEntityLifecycle no-ops on anyone else's binding.
            if (_sessionCapabilities != null && _sessionCapabilities.Lifecycle != null)
            {
                BaseTurret[] turrets = UnityEngine.Object.FindObjectsByType<BaseTurret>(
                    FindObjectsInactive.Include);
                for (int i = 0; i < turrets.Length; i++)
                    turrets[i].UnbindEntityLifecycle(_sessionCapabilities.Lifecycle);
            }

            if (s_Instance == this) s_Instance = null;
        }

        void AdoptOfflineAvatars()
        {
            // D-3b M2. A PredictingOwner session NEVER adopts. Adoption reaches past
            // RegisterAvatar straight into the applier, the motor actors and the gameplay
            // actors, so the §C15.3 bound stated there — D-3b predicts the owner's own
            // avatar and nothing else — has to be restated at this second door or it is
            // only half a rule. In a real client process the role check below already
            // stands the loop down (a client is LaunchRole.Client, not None); this line
            // is what makes that a property of the AUTHORITY rather than a coincidence of
            // the launch argument, and it is what a Role==None harness composing a
            // predicting session depends on.
            if (_sessionAuthority == SimulationAuthority.PredictingOwner) return;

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

                // Bind the world query, exactly as RegisterAvatar does. BindSessionCore
                // binds every probe that EXISTS AT BIND; a bot or a respawned player
                // arrives afterwards, and an adopted motor whose probe was never bound
                // throws on its first substep and latches the whole host fatal. Measured:
                // 35 590 "GroundProbe has no ISimWorldQuery binding" in a 150 s offline
                // bot run before this line existed (2026-08-05).
                GroundProbe probe = avatar.motor.GetComponent<GroundProbe>();
                if (probe == null)
                    throw new InvalidOperationException(
                        "An offline motor was adopted without a GroundProbe.");

                // An avatar bound to a DIFFERENT world is not this session's to drive, and
                // rebinding is refused by design. R23bis makes that case LOUD rather than
                // silent: in a Role==None session with a bound host, nothing else should be
                // binding offline probes (OfflineBotDirector.BindUnboundProbes stands down),
                // so a refusal means a second binder exists — which is precisely the defect
                // that made this whole loop dead code for four attempts, unnoticed because
                // `continue` says nothing. Warn once per avatar, and count it: the census is
                // what the live gate asserts on.
                ISimWorldQuery boundWorld = probe.WorldOrNull;
                if (boundWorld != null && !ReferenceEquals(boundWorld, _world))
                {
                    if (_foreignBoundAvatars.Add(avatar))
                    {
                        _refusedForeignBoundCount++;
                        Debug.LogWarning(
                            "[SimulationHostBootstrap] Offline adoption REFUSED " +
                            avatar.name + ": its GroundProbe is bound to a foreign world (" +
                            boundWorld.GetType().Name + "), not this session's " +
                            (_world != null ? _world.GetType().Name : "<null>") +
                            ". It will not be driven, routed, or given collider identity, " +
                            "and any query that returns its colliders will fail closed. " +
                            "A refused avatar in an offline BOUND session is never routine — " +
                            "something else is binding probes (R23bis).",
                            avatar);
                    }
                    continue;
                }
                if (boundWorld == null) probe.BindWorldQuery(_world);

                // R23bis §2: the id is minted HERE, after every refusal path, immediately
                // before first use. Minting at the top of the body burned one bit-48 id per
                // skipped avatar per frame — 87 585 of them by frame 11 211 of a single
                // three-minute session — which made every id the loop handed out unstable
                // frame to frame. The census asserts the counter advances by exactly the
                // adopted count, so a regression here is measured, not argued.
                EntityId entity = new EntityId(_nextLocalEntityId++);

                // R23. The offline half of the SAME step RegisterAvatar performs. Without
                // it, a session binds for every role except pure client, but only
                // NGO-spawned avatars ever got collider identity: the offline sandbox
                // instantiates its player through RespawnManager and its bots through
                // OfflineBotDirector (which destroys NetworkPlayerOwnership outright), so
                // every offline avatar was invisible to the registry and the first splash
                // sweeping the Damageable layer failed closed on it. The ContainsKey guard
                // inside makes this idempotent across the adopt loop's re-entry.
                RegisterAvatarColliders(entity, avatar);

                BindPackLifecycle(entity, avatar);
                BindHealthIdentity(entity, avatar.health);
                // Offline avatars have no transport command producer. Registering them
                // with the network command applier makes its missing-command policy write
                // neutral external input every tick. That steals the local avatar from
                // PlayerInputRelay: WASD and mouse look are ignored, while event-driven
                // jump and weapon switching still appear to work.
                //
                // The serial host still owns movement and gameplay stepping. Local players
                // feed those actors from PlayerAvatar.Update; bots feed them through
                // BotIntent.SetExternalInput. Only network-owned avatars belong in the
                // command applier.
                if (!_actors.Add(entity, avatar.motor))
                    throw new InvalidOperationException(
                        "An offline motor could not be registered with the serial host.");
                if (!_gameplayActors.Register(entity, avatar))
                    throw new InvalidOperationException(
                        "An offline avatar could not register its gameplay systems.");

                _adoptedOfflineAvatarCount++;
            }
        }

        /// <summary>
        /// Offline adoption census, read by the live gate. Three numbers that must agree:
        /// every avatar is adopted, none refused, and the id counter advanced by exactly
        /// the adopted count. Any other combination is the defect this census exists for.
        /// </summary>
        public int AdoptedOfflineAvatarCount => _adoptedOfflineAvatarCount;

        /// <summary>Offline avatars refused because a foreign world holds their probe.</summary>
        public int RefusedForeignBoundAvatarCount => _refusedForeignBoundCount;

        /// <summary>bit-48 ids minted since bind. Must equal <see cref="AdoptedOfflineAvatarCount"/>.</summary>
        public ulong MintedLocalEntityIdCount => _nextLocalEntityId - LocalEntityIdBase;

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
