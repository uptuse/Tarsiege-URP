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
    [AddComponentMenu("Let Gravity Wait/Simulation/Sandbox Session Installer")]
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

        /// <summary>
        /// The authored seed, mirrored off the scene component so a composition triggered by
        /// the SESSION rather than by this component's own <see cref="Start"/> seeds
        /// identically. Captured in <c>Awake</c> — a plain field read with no dependency on
        /// sibling order — and reset with every other static, because a seed surviving one
        /// play session into the next is the same class of leak
        /// <see cref="PredictionController"/>'s note describes.
        /// </summary>
        static ulong _sessionMatchSeed = 1337UL;

        public static SimulationHostBootstrap Bootstrap { get; private set; }
        public static string LastRefusal { get; private set; }
        internal static SimulationContentManifest BoundContentManifest { get; private set; }

        /// <summary>
        /// D-3b M3 — the session's owner-prediction path, or null in every composition that
        /// is not a predicting client.
        ///
        /// <para><b>Published because REGISTRATION and BINDING are separated by the seam.</b>
        /// <c>SimPipeline</c> seals on the host's first <c>Advance</c>, so a system may only be
        /// registered between <c>BindSession</c> and the first <c>Update</c> — while the
        /// owner's avatar does not exist until NGO spawns it, many frames later. The
        /// composition therefore registers the controller with no owner and the ownership seam
        /// finds it here to bind one and to feed it corrections. A static handle beside
        /// <see cref="Bootstrap"/>, cleared everywhere <see cref="Bootstrap"/> is: a live
        /// handle outliving its session is the leak that once made ten unrelated PlayMode
        /// tests inherit a session.</para>
        /// </summary>
        public static OwnerPredictionController PredictionController { get; private set; }

        /// <summary>
        /// D-3b M4 — the session's owner-correction send side, or null in every composition
        /// that is not authoritative.
        ///
        /// <para>Published for the same reason <see cref="PredictionController"/> is, and it is
        /// the MIRROR IMAGE of it: registration and per-owner binding are separated by the
        /// pipeline seal, so the composition registers the system with NO owners and the
        /// ownership seam adds one when NGO spawns an avatar. The two handles are never both
        /// non-null — a process either has authority or predicts, never both (§C11) — and
        /// <see cref="Install"/> and <see cref="InstallPredictingOwner"/> each clear the
        /// other's.</para>
        /// </summary>
        public static OwnerCorrectionSendSystem CorrectionSender { get; private set; }

        /// <summary>D6 client ingress/apply path; null on authority.</summary>
        public static BaselineApplySystem BaselineApplier { get; private set; }

        /// <summary>D6 authoritative snapshot/recovery path; null on clients.</summary>
        public static BaselineSnapshotSendSystem BaselineSender { get; private set; }

        /// <summary>
        /// D-3b row 4b — the correction policy the owner binds with. <b>PROVISIONAL AND
        /// UNPREREGISTERED, and it is labelled so rather than quietly shipped.</b>
        ///
        /// <para><b>The tension this resolves, stated instead of hidden.</b>
        /// <see cref="CorrectionThresholds"/> deliberately ships no default — <i>"a default
        /// written into a type would be a threshold nobody preregistered"</i> — and
        /// <c>OwnerPredictionController</c> owns none of its own (C-D3-4). But
        /// <c>BindOwner</c> cannot be called without one, and row 4b's job is to call it. The
        /// shipping numbers are D-3 MATRIX PARAMETERS and belong in
        /// <c>docs/MULTIPLAYER_D3_PREREGISTRATION.md</c>, which <b>M6 writes</b>. So the values
        /// live HERE — in the composition root, one assembly below the type that refuses to
        /// carry them, where they are configuration rather than a default — and M6 re-pins them
        /// from the matrix. That is OQ-B8's landed shape (a PROVISIONAL value with its
        /// derivation stated at the site and a named re-pin), not a new liberty.</para>
        ///
        /// <para><b>Every number is derived from something already frozen; none is invented to
        /// taste.</b></para>
        /// <list type="bullet">
        /// <item><description><b>Hard position = <see cref="CorrectionBudgets.FrozenHardCorrectionMetres"/></b>
        /// (2.0 m). The B1-preregistered allowance for maximum unexpected authoritative
        /// discontinuity, and the CEILING <c>Validate</c> already enforces. Taking the ceiling
        /// itself is the least-inventive choice available and makes the value traceable to a
        /// document rather than to an executor.</description></item>
        /// <item><description><b>Soft position = 0.25 m</b>, one twentieth of the ~5 m the
        /// impaired-150 runs failed at and above the millimetre quantum every payload in this
        /// project uses. THIS IS THE ONE FREE NUMBER and M6 is what settles it.</description></item>
        /// <item><description><b>Hard velocity = 20 m/s, soft = 0.5 m/s.</b> The pair the M3
        /// PlayMode fixture already drives the landed controller with, kept identical so the
        /// shipping composition and the measured one are not two different experiments.</description></item>
        /// <item><description><b>Blend = 8 ticks</b> (133 ms), half
        /// <c>SimulationProtocol.MaxRollbackTicks</c>, which <c>Validate</c> caps it by — a blend
        /// longer than the rollback window would still be decaying one error when the next
        /// arrives.</description></item>
        /// <item><description><b>Offset cap = the hard threshold</b>, its validated floor: every
        /// error a soft correction can carry is below the hard threshold by definition.</description></item>
        /// </list>
        ///
        /// <para>A static property rather than a <c>const</c>, and in <c>Tarsiege.Networking</c>
        /// rather than <c>Assets/Scripts/Simulation/</c> — both for the reason
        /// <c>CommandAcceptanceWindow.Default</c> is shaped that way: the A2-006 surface prints a
        /// <c>const</c>'s name AND value, so a tuning value one rung up would cost a protocol
        /// version to retune.</para>
        /// </summary>
        public static CorrectionThresholds ProvisionalOwnerCorrectionThresholds =>
            new CorrectionThresholds(
                0.25f,
                CorrectionBudgets.FrozenHardCorrectionMetres,
                0.5f,
                20f,
                8,
                CorrectionBudgets.FrozenHardCorrectionMetres);

        /// <summary>
        /// Consecutive ticks of branch disagreement tolerated before the ladder escalates.
        /// PROVISIONAL on the same terms as <see cref="ProvisionalOwnerCorrectionThresholds"/>
        /// and re-pinned by the same milestone.
        ///
        /// <para>2, and the derivation is the branch itself rather than a feel: an attachment
        /// disagreement that survives two whole ticks (33 ms) is no longer a one-tick input
        /// timing difference, and a bifurcation's error GROWS at the rate of gravity. Zero would
        /// snap on every transient edge; anything near the 16-tick rollback window would let a
        /// real bifurcation run for a quarter of a second before it was answered.</para>
        /// </summary>
        public static int ProvisionalBranchDisagreementGraceTicks => 2;

[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            Bootstrap = null;
            LastRefusal = null;
            BoundContentManifest = null;
            PredictionController = null;
            CorrectionSender = null;
            BaselineApplier = null;
            BaselineSender = null;
            _sessionMatchSeed = 1337UL;
        }

        void Awake() => _sessionMatchSeed = matchSeed;

        /// <summary>
        /// THE SESSION, NOT ARGV, DECIDES WHETHER THIS PROCESS PREDICTS.
        ///
        /// <para><b>The defect this closes.</b> <see cref="Start"/> composes once, at scene
        /// load, from <c>LaunchConfigProvider.Current.Role</c> — which is parsed from argv
        /// ONCE and is immutable for the process. A player who launches the shipped build by
        /// double-clicking it and joins from the MULTIPLAYER screen therefore carries
        /// <see cref="LaunchRole.None"/> forever, <see cref="AuthorityForRole"/> maps that to
        /// <see cref="SimulationAuthority.Server"/>, and the process composes
        /// <see cref="Install"/> — which sets <see cref="PredictionController"/> AND
        /// <see cref="BaselineApplier"/> to null by design, because an authority has neither.
        /// Nothing ever re-composed, because nothing could: the only other caller of
        /// <see cref="InstallPredictingOwner"/> was <see cref="Start"/>, which had already
        /// run.</para>
        ///
        /// <para><b>What that cost, measured against the live server.</b>
        /// <c>NetworkPlayerOwnership.OnNetworkSpawn</c> reads all three handles. A null
        /// prediction path makes <c>predictsOwnMovement</c> false, which DISABLES the owner's
        /// motor; <c>placesSelf</c> is server-only, so the client never places itself; and
        /// <c>BaselineApplier?.Register(this)</c> against a null applier registers the owner
        /// with nothing, so the authoritative transform is never applied. The avatar keeps the
        /// position NGO instantiated the prefab at — the world origin — at 0 m/s, for the whole
        /// session, while commands, corrections and baselines all flow perfectly. That is the
        /// "spawned outside the map, 1.3–4.4 km from both bases" playtest report: 1.3 km and
        /// 4.4 km are exactly the distances from the origin to the authored Alpha and Beta
        /// spawn markers. A <c>-role client</c> launch never saw it, because argv agreed with
        /// the session.</para>
        ///
        /// <para><b>Why here and why only the Client role.</b> A menu HOST and every
        /// command-line role already compose the authority §C11 assigns them; the pure
        /// menu-joined client is the one case where argv and the session disagree, so it is
        /// the only case that recomposes. Called at <c>Starting</c> — before NGO has spawned
        /// any player object and after <c>RespawnManager</c> has retired the offline avatar on
        /// the <see cref="MatchAuthority"/> transition — so no avatar is registered with the
        /// host being replaced. Idempotent: a process already composed as
        /// <see cref="SimulationAuthority.PredictingOwner"/> (the <c>-role client</c> path,
        /// which reaches the same seam) returns false and touches nothing.</para>
        ///
        /// <para><see cref="SessionContentSnapshot.GetOrFreeze"/> is idempotent and returns
        /// the same frozen instance, so the replacement session binds the manifest the
        /// approval payload was built from rather than a second build of it. Zero protocol
        /// atoms: no message, no enum member, no <c>SimulationConfig</c> field.</para>
        /// </summary>
        /// <returns>True when a composition was actually replaced.</returns>
        public static bool EnsureComposedAsPredictingOwner()
        {
            // Bootstrap-or-Instance, the same idiom Teardown uses: the static handle and the
            // singleton are set by different paths, and the question here is whether a
            // correctly composed host is LIVE, not which handle happens to name it.
            SimulationHostBootstrap live =
                Bootstrap != null ? Bootstrap : SimulationHostBootstrap.Instance;
            if (live != null &&
                live.SessionAuthority == SimulationAuthority.PredictingOwner)
            {
                Bootstrap = live;
                return false;
            }

            Teardown();
            Bootstrap = InstallPredictingOwner(_sessionMatchSeed);
            LastRefusal = null;
            return true;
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
            // WHO COMPOSES A SESSION, AND AS WHAT: every process composes one, and the
            // AUTHORITY is what differs. Every process that OWNS the simulation — the
            // offline sandbox, a listen host, a dedicated server — composes
            // SimulationAuthority.Server; a pure client composes
            // SimulationAuthority.PredictingOwner. AuthorityForRole is that mapping,
            // pure and total, so §C11's Predicts column is a fact of the code.
            //
            // This was originally offline-only, and the two-process smoke found the
            // consequence immediately: a launched server bound nothing, so every one of
            // the client's 1426 commands came back `simulation_host_unavailable`
            // (Artifacts/multiplayer-smoke, 2026-08-05). "The network path binds
            // elsewhere" was true of nowhere.
            //
            // D-3b M2 ENDS THE `client_role` REFUSAL. It stood here with the reason "a
            // predicting client's session is PredictingOwner authority with rollback …
            // and must not be faked here as a second server", and the reason is kept
            // rather than discarded: composing PredictingOwner is the OPPOSITE of faking
            // a server. The refusal's measured consequence was that a pure client bound
            // nothing at all, so NetworkPlayerOwnership found no host, switched the motor
            // off and logged an error — and prediction had no pipeline to hook into.
            LaunchRole role = LaunchConfigProvider.Current.Role;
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

            SimulationAuthority authority = AuthorityForRole(role);
            Bootstrap = authority == SimulationAuthority.PredictingOwner
                ? InstallPredictingOwner(matchSeed)
                : Install(authority, matchSeed);

            if (role == LaunchRole.Host || role == LaunchRole.Server)
            {
                NetworkSessionController session =
                    NetworkManager.Singleton.GetComponent<NetworkSessionController>();
                if (session == null)
                    throw new InvalidOperationException(
                        "A live server requires NetworkSessionController for E8.");
                MatchDirector match = MatchDirector.Instance;
                if (match == null)
                    throw new InvalidOperationException(
                        "A live server requires MatchDirector for reason-bearing E8 abort.");
                session.ConfigureAuthoritativeOverrun(
                    Bootstrap.Host,
                    match,
                    new NoNonessentialServerWork());
            }

            LastRefusal = null;
        }

        /// <summary>
        /// D-3b M2 — the §C11 role→authority mapping, stated as a pure function so it
        /// can be asserted TOTALLY over <see cref="LaunchRole"/> instead of being
        /// inferred from a branch inside <see cref="Start"/>.
        ///
        /// <para>§C11's Predicts column is ✅ for exactly one role — the owning client —
        /// and this process spells that
        /// <see cref="SimulationAuthority.PredictingOwner"/>. Every other role OWNS the
        /// simulation: the offline sandbox, a listen host and a dedicated server all
        /// compose as <see cref="SimulationAuthority.Server"/>, which §C11 marks ❌.</para>
        ///
        /// <para>The mapping is deliberately TOTAL and fails closed — a role added later
        /// maps to <c>Server</c>, the authority for which the host-never-predicts guard
        /// refuses a prediction path, so a new role cannot acquire prediction by being
        /// forgotten here. It has to be granted on purpose, under review.</para>
        /// </summary>
        public static SimulationAuthority AuthorityForRole(LaunchRole role) =>
            role == LaunchRole.Client
                ? SimulationAuthority.PredictingOwner
                : SimulationAuthority.Server;

void OnDestroy()
        {
            // Destroying the scene consumer must never release the controller-owned
            // snapshot. It only tears down and forgets its own bound host/reference.
            SimulationHostBootstrap host = Bootstrap;
            Bootstrap = null;
            LastRefusal = null;
            BoundContentManifest = null;
            PredictionController = null;
            CorrectionSender = null;
            BaselineApplier = null;
            BaselineSender = null;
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
            BoundContentManifest = null;
            PredictionController = null;
            CorrectionSender = null;
            BaselineApplier = null;
            BaselineSender = null;
            if (host != null) DestroyImmediate(host.gameObject);
        }

        /// <summary>
        /// The composition itself, static so a PlayMode test can drive the exact shipping
        /// path without a scene object of its own.
        /// </summary>
        public static SimulationHostBootstrap Install(
            SimulationAuthority authority, ulong matchSeed)
        {
            // An authoritative session carries no prediction path — §C11, and the guard at
            // every registration seam enforces it. Clearing the handle here keeps the static
            // from surviving a client session into a server one in the same process.
            PredictionController = null;
            CorrectionSender = null;
            BaselineApplier = null;
            BaselineSender = null;

            NetworkManager manager = NetworkManager.Singleton;
            if (manager == null)
                throw new InvalidOperationException(
                    "The sandbox session needs the scene's NetworkManager for the " +
                    "lifecycle backend's content catalog; composing without it would " +
                    "mean a backend that cannot spawn what the match contains.");

            SimulationContentManifest manifest = SessionContentSnapshot.GetOrFreeze();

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

            // D-3b M4 — THE SERVER SEND SIDE, registered through the ONE public seam and
            // inside the bind→first-Update window, exactly as M3's controller is on the other
            // side. It is registered with NO owners: the pipeline seals on the host's first
            // Advance and the avatars NGO will own do not exist for many frames yet, so the
            // ownership seam adds each one through CorrectionSender when it spawns.
            //
            // Registered here rather than in BindSessionCore because the send is a TRANSPORT
            // act: Tarsiege.Runtime sits below the assembly that owns the RPC, so the
            // authoritative composition root is the lowest place that can name it. That is the
            // same split the trace drains already follow.
            var sender = new OwnerCorrectionSendSystem();
            bootstrap.RegisterSessionSystem(sender);
            CorrectionSender = sender;
            var baselineSender = new BaselineSnapshotSendSystem();
            bootstrap.RegisterSessionSystem(baselineSender);
            BaselineSender = baselineSender;
            BoundContentManifest = manifest;
            return bootstrap;
        }

        /// <summary>
        /// D-3b M2 — THE CLIENT-SIDE SESSION. Static for the same reason
        /// <see cref="Install"/> is: a test drives the exact shipping path without a
        /// scene object of its own.
        ///
        /// <para><b>WHAT IT COMPOSES — five systems, and the OMISSION is the design.</b>
        /// It binds through the FOUR-argument
        /// <see cref="SimulationHostBootstrap.BindSession(SimulationContentManifest,
        /// ulong, SimulationAuthority, SimulationExecutionMode)"/> overload, so the
        /// registered set is exactly command ingest, both movement substeps, avatar
        /// gameplay and projectiles — the systems that advance an avatar. The C4
        /// event/lifecycle block (<c>DamageEgressWindowSystem</c>,
        /// <c>DeathStateCommitSystem</c>, the cue pump, <c>CommitAdapterSystem</c>,
        /// <c>DespawnExecutionSystem</c>) registers only for a capability-carrying
        /// session and is therefore ABSENT here, on two grounds:</para>
        /// <list type="bullet">
        /// <item><description><b>Every one of them is a Server-authority mechanism.</b>
        /// <c>DamageEgressSystems</c> returns early unless
        /// <c>context.Authority == SimulationAuthority.Server</c>, and the commit
        /// adapter's handlers are the authority's. Composing them on a client would add
        /// systems that do nothing while reading as if they did — the shape of a
        /// mechanism that "looks live and drops kills".</description></item>
        /// <item><description><b>A client has no committed-event INGRESS.</b> The
        /// <c>ConfirmationFrontier</c> is advanced by the transport ON THE AUTHORITY; a
        /// commit adapter draining a log nothing records into is not a partial feature,
        /// it is a false one. Committed effects reaching a client is D-6's snapshot
        /// channel (§C15.3), not D-3b's.</description></item>
        /// </list>
        /// <para>The <c>C1Unavailable*</c> lifecycle/event placeholders the 4-argument
        /// overload installs THROW on first use, and that is the property this
        /// composition wants rather than a gap it tolerates (§C9 fail-closed): a client
        /// that tried to spawn or commit authoritatively must fail loudly instead of
        /// absorbing the work. Nothing in the five registered systems reaches them —
        /// they take commands, motors, energy, packs and projectile lists, never
        /// <c>context.Events</c> or <c>context.Lifecycle</c>.</para>
        ///
        /// <para><b>The execution mode is <see cref="SimulationExecutionMode.Prediction"/>,
        /// FIXED for the session's lifetime</b> (OQ-B4). <c>BindSessionCore</c> takes one
        /// mode per session and the ruling keeps it that way: a per-tick rollback rides
        /// the existing <c>context.IsReplay</c> seam rather than widening
        /// <c>SimContext</c>'s capability set or the
        /// <see cref="SimulationExecutionMode"/> enum, either of which would be a
        /// protocol atom in a bundle that pre-declares ZERO. No member is spent —
        /// <c>Prediction</c> has existed since the enum was written.</para>
        ///
        /// <para><b>D-3b M3 REGISTERS THE PREDICTION PATH, and it registers it HERE.</b> M2's
        /// note said "M2 composes; M3's <c>OwnerPredictionController</c> predicts" — this is
        /// M3, and the sixth system is that controller. It is registered at COMPOSITION rather
        /// than when the owner's avatar spawns because the seam allows nothing else:
        /// <c>SimPipeline</c> seals on the host's first <c>Advance</c> and a sealed pipeline
        /// refuses every registration by name, so the window is bind→first-<c>Update</c> and
        /// an avatar that appears many frames later has missed it. The controller is therefore
        /// registered with NO owner — its <c>Tick</c> is a no-op until
        /// <c>BindOwner</c> — and the ownership seam binds one through
        /// <see cref="PredictionController"/>.</para>
        ///
        /// <para>Every registration — this composition's own systems and anything a later
        /// milestone adds through <c>SimulationHostBootstrap.RegisterSessionSystem</c> —
        /// passes the §C11 host-never-predicts guard, which is permissive ONLY for
        /// <c>PredictingOwner</c>. That is what makes this authority load-bearing rather
        /// than decorative: the same composition miscomposed as <c>Server</c> refuses a
        /// prediction path BY NAME (<c>HostNeverPredictsException</c>), which
        /// <c>D3bClientSessionPlayModeTests.AMiscomposedClientSessionIsRefusedByTheM1Guard</c>
        /// measures against a real miscomposition fixture.</para>
        ///
        /// <para><b>The manifest, the mask, the map claim and the seed are the SERVER'S.</b>
        /// Same <see cref="CanonicalManifestSource"/> build, same
        /// <see cref="SimulationQueryLayerMask"/>, same
        /// <c>RequireMapColliderRevisionMatch</c>, same seed. A client that hashed a
        /// different map or seeded a different RNG than the authority is exactly the
        /// §C8 desync the manifest exists to prevent, and §C15.1's "one integrator" is a
        /// claim about the same content on both sides, not just the same code.</para>
        ///
        /// <para><b>Collider classes come out as
        /// <c>SimColliderClassMask.PredictorDefault</c></b> — written into
        /// <c>BindSessionCore</c>'s authority switch long before anything exercised it,
        /// and exercised for the first time here. The client's queries therefore resolve
        /// static level, remote authoritative proxies and deterministic dynamics, and
        /// filter out <c>ServerOnlyDynamic</c>.</para>
        ///
        /// <para><b>No <c>NetworkManager</c> is required.</b> The server path needs one
        /// for the lifecycle backend's content catalog; this composition installs no
        /// backend and so asks for nothing it does not use. <see cref="Start"/> still
        /// requires one before dispatching, because a client process without a
        /// <c>NetworkManager</c> was never going to connect either.</para>
        ///
        /// <para>Zero protocol atoms: no const, no enum member, no governed field, and
        /// nothing under <c>Assets/Scripts/Simulation/</c> is touched.</para>
        /// </summary>
        public static SimulationHostBootstrap InstallPredictingOwner(ulong matchSeed)
        {
            // D-3b M4's mirror of Install's own line: a predicting client has no authority, so
            // it publishes no corrections. Clearing keeps a server session's sender from
            // surviving into a client one in the same process (a PlayMode run is one process).
            CorrectionSender = null;
            BaselineSender = null;
            BaselineApplier = null;

            SimulationContentManifest manifest = SessionContentSnapshot.GetOrFreeze();

            var hostObject = new GameObject("SimulationHost");
            SimulationHostBootstrap bootstrap =
                hostObject.AddComponent<SimulationHostBootstrap>();
            bootstrap.ConfigureWorldQueries(
                DistanceQuantumMillimetres, SimulationQueryLayerMask);
            bootstrap.RequireMapColliderRevisionMatch();
            bootstrap.BindSession(
                manifest,
                matchSeed,
                SimulationAuthority.PredictingOwner,
                SimulationExecutionMode.Prediction);

            // D-3b M3. Inside the bind→first-Update window, through the ONE public
            // registration seam, so the §C11 guard stands in front of it: this exact call
            // against a Server-authority session throws HostNeverPredictsException.
            var controller = new OwnerPredictionController(
                SimulationHostBootstrap.OwnerPredictionSystemId);
            bootstrap.RegisterSessionSystem(controller);
            var baselineApplier = new BaselineApplySystem();
            bootstrap.RegisterSessionSystem(baselineApplier);
            BaselineApplier = baselineApplier;
            PredictionController = controller;
            BoundContentManifest = manifest;
            return bootstrap;
        }
    }
}
