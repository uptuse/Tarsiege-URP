using System.Collections;
using System.Collections.Generic;
using Unity.Netcode;

using Tarsiege.Simulation;
using EntityId = Tarsiege.Simulation.EntityId;
using UnityEngine;

namespace Tarsiege.Networking
{
    /// <summary>
    /// Enforces the owner/server/remote component boundary on the existing player
    /// prefab. This is presentation and input gating only; movement snapshots and
    /// prediction are implemented separately.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(NetworkObject))]
    [RequireComponent(typeof(PlayerAvatar))]
    public sealed class NetworkPlayerOwnership : NetworkBehaviour, IOwnerCorrectionSource, ILateJoinBaselineSource
    {
        PlayerAvatar _avatar;
        PlayerInputRelay _input;
        PlayerMotor _motor;
        WeaponController _weapons;
        PackController _packs;
        InteractionProbe _interaction;
        INetworkOwnerPresentationGate _presentationGate;
        sealed class BaselineObserverSlot
        {
            public bool Occupied;
            public ulong ClientId;
            public uint LastSeenTick;
            public uint BaselineTick;
            public uint AcknowledgedBaselineTick;
            public bool HasAcknowledgedBaseline;
            public ulong ConfigSignature;
            public float LastHeading;
            /// <summary>v13 aim pitch last sent to this observer, in command pitch units.</summary>
            public short LastPitchUnits;
            public bool ForceFull;
            public byte[][] LastComponents;

            public void Clear()
            {
                Occupied = false;
                ClientId = 0UL;
                LastSeenTick = 0U;
                BaselineTick = 0U;
                AcknowledgedBaselineTick = 0U;
                HasAcknowledgedBaseline = false;
                ConfigSignature = 0UL;
                LastHeading = 0f;
                LastPitchUnits = 0;
                ForceFull = false;
                LastComponents = null;
            }
        }

        readonly BaselineObserverSlot[] _baselineObservers =
            new BaselineObserverSlot[BaselineSnapshotSendSystem.SourceCapacity];
        readonly ulong[] _baselineObserverScratch =
            new ulong[BaselineSnapshotSendSystem.SourceCapacity];
        AvatarStateAdapterSet _baselineAdapters;
        RemoteSnapshotPresenter _remoteSnapshotPresenter;
        ReplicatedWeaponFireCue _weaponFireCue;
        uint _baselineGeneration;



        const double CommandSendInterval = 1d / NetworkSessionController.AuthoritativeTickRate;

        /// <summary>
        /// How many consecutive arrivals may observe a frozen authoritative tick before the
        /// ingress budget is reported as stalled. 30 is half a second at the send rate — long
        /// enough that a client sending faster than the tick rate never trips it, short enough
        /// that the 1.12 s it takes a starved byte bucket to empty is reported BEFORE the first
        /// rejection rather than after 786 of them. A private const in the NETWORKING assembly:
        /// the same literal under Assets/Scripts/Simulation would be a surface atom.
        /// </summary>
        const int AuthorityStallArrivals = 30;

        /// <summary>How often the grant/spend instrument samples, in arrivals. ~1 s at 60 Hz.</summary>
        const int BudgetSampleArrivals = 60;

        double _nextCommandSendAt;
        ushort _nextCommandSequence;
        ushort _lastServerCommandSequence;

        /// <summary>
        /// D-2's stamper. Owner-client only; the server never constructs one.
        ///
        /// <para>REPLACES NOTHING ON THE SERVER. D-1's rebase-once bridge still lives in
        /// <see cref="PlayerCommandIngress"/> and still maps the client's tick space into the
        /// server's; what changes is that the client's stamp is now an ESTIMATE OF THE SERVER'S
        /// TICK with bounded slew, rather than a free-running counter of its own that the server
        /// rebases once and never corrects.</para>
        ///
        /// <para><b>NGO'S TICK IS A METRONOME, NEVER A CLOCK (Q5).</b> The send CADENCE rides
        /// <c>NetworkTickSystem.Tick</c>; the STAMP comes from here. Taking the stamp from NGO's
        /// own server-time estimate would make every server-side acceptance decision a function
        /// of a third party's sync quality, with no bound this project declares and no diagnostic
        /// when it moves.</para>
        /// </summary>
        ClientTickEstimator _tickEstimator;
        LoadDriver _loadDriver;
        bool _loadProfileActiveRecorded;
        readonly LoadDriverCadence _loadCadence = new LoadDriverCadence();

        bool _tickSubscribed;
        int _budgetSampleCountdown;
        bool _authorityStallReported;

        /// <summary>
        /// The client's own monotonic 60 Hz command tick. Advanced by ELAPSED PERIODS, not by
        /// sends: a frame that spans three intervals must advance this by three, or a hitching
        /// client falls permanently behind the server and every command it sends afterwards
        /// reads as stale. Rebased into simulation-tick space by
        /// <see cref="PlayerCommandIngress"/> on first contact — see its D-1 tick-bridge note.
        /// </summary>
        uint _commandTick;

        /// <summary>
        /// §C2's "command packet redundancy: current + previous 3", newest first. Fixed size,
        /// because the wire's shape is fixed.
        /// </summary>
        readonly PlayerCommand[] _sendHistory = new PlayerCommand[PlayerCommandPacket.MaxCommands];
        int _sendHistoryCount;

        /// <summary>
        /// Server-side per-client admission. One validator, one ingress facade; both exist only
        /// on the server, and the RPC body is one delegated call into the facade.
        /// </summary>
        PlayerCommandValidator _validator;
        PlayerCommandIngress _ingress;

        // _serverCommandTimedOut / _lastServerCommandAt / CommandTimeoutSeconds ARE GONE (D-2,
        // review condition C-D2-6). They were the LAST WALL-CLOCK ACCEPTANCE DECISION in the
        // ingress path, and they are circular for the reason §C16 gives: the clock they measured
        // is the thing under test. The replacement is tick-triggered and lives where it can see
        // the roster — MissingCommandResolver, composed at PlayerAvatarCommandApplier — and the
        // bridge is DELETED rather than left beside it, because two missing-command policies with
        // different triggers is worse than either alone. `command_timeout` retires into
        // `command_missing` in this same change; writing the old spelling is now a hard error in
        // registry.py, exactly as duplicate_or_out_of_order became at D-1.
        bool _hasServerCommand;
        bool _syntheticCommand;
        Vector2 _syntheticMove;
        bool _syntheticSpace;
        bool _syntheticSki;
        bool _syntheticFire;
        float _syntheticYaw;
        float _syntheticPitch;

        byte _syntheticClientIndex;
byte _syntheticPhase;

        /// <summary>
        /// Harness-driven weapon-switch intent, 1-based; 0 = "use the real local intent".
        /// Exists so the two-process evidence run can prove the ROUND TRIP — the client asks
        /// for a slot and the server fires that slot's weapon — without a human at a keyboard.
        /// It feeds the same field of the same command as a real switch; there is no second
        /// path.
        /// </summary>
        byte _syntheticWeaponSlot;


        public bool HasRemoteBaselineWriter =>
            _remoteSnapshotPresenter != null && _remoteSnapshotPresenter.IsSeeded;

        public ushort LastSentCommandSequence => _nextCommandSequence;
        public ushort LastServerCommandSequence => _lastServerCommandSequence;

        public byte ServerScenarioClientIndex { get; private set; }

        public double ScenarioStartServerTime => _scenarioStartServerTime.Value;
public byte ServerScenarioPhase { get; private set; }

        NetworkTraceRecorder _trace;

        readonly NetworkVariable<double> _scenarioStartServerTime =
            new NetworkVariable<double>(-1d, NetworkVariableReadPermission.Everyone,
                                        NetworkVariableWritePermission.Server);





void Awake()
        {
            _avatar = GetComponent<PlayerAvatar>();
            _input = GetComponent<PlayerInputRelay>();
            _motor = GetComponent<PlayerMotor>();
            _weapons = GetComponent<WeaponController>();
            _packs = GetComponent<PackController>();
            _interaction = GetComponent<InteractionProbe>();
            _presentationGate = GetComponent<INetworkOwnerPresentationGate>();

            // The same prefab remains valid for the offline sandbox. The immutable launch
            // role is available before NetworkManager starts listening, so it is the
            // durable lifecycle boundary for pre-gating network-instantiated components.
            if (LaunchConfigProvider.Current.Role != LaunchRole.None)
            {
                if (_input != null) _input.enabled = false;
                if (_motor != null) _motor.enabled = false;
                SetOwnerPresentation(false);
            }
        }
        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            if (IsServer)
            {
                _baselineGeneration = unchecked(_baselineGeneration + 1U);
                if (_baselineGeneration == 0U) _baselineGeneration = 1U;
            }
            for (int i = 0; i < _baselineObservers.Length; i++)
            {
                _baselineObservers[i] ??= new BaselineObserverSlot();
                _baselineObservers[i].Clear();
            }
            _trace = FindAnyObjectByType<NetworkTraceRecorder>();

            // TEAM ASSIGNMENT — the authority decides, the state channel carries it (T1.4).
            //
            // THIS REPLACES the OwnerClientId-parity stopgap, and the shape of the replacement
            // is the whole point. The stopgap ran on EVERY peer and had each of them re-derive
            // the same guess, because that cost nothing on the wire. It also could not be
            // wrong in any way a client could detect, could not rebalance after a disconnect,
            // and made "team" something no authority owned.
            //
            //   SERVER: TeamRoster is the single source of truth. It picks the smaller side,
            //   records the seat, and applies through PlayerAvatar.SetTeam — which is the
            //   existing fan-out to health, targetable, weapon controller and missile lock.
            //   Applied HERE, before ApplyLoadout and before the spawn placement below reads
            //   _avatar.team, which is BOT_PLAN T1.4's "applied before activation".
            //
            //   CLIENT: does not guess at all. Team arrives on the carrier that already
            //   exists — HealthState.Team, baseline component 3, restored on every full and
            //   every masked delta — and Health.TeamChanged fans it out to the four SimConfig
            //   copies that are not replicated. Zero new protocol atoms: the byte was on the
            //   wire before this change, nothing was listening to it.
            //
            // The window between spawn and the first baseline leaves a proxy on the prefab's
            // authored default. That is a visibly wrong colour for a few frames; a guess that
            // disagrees with the authority is a wrong colour that never corrects itself, which
            // is why there is no guess here any more.
            if (_avatar == null) _avatar = GetComponent<PlayerAvatar>();
            if (IsServer)
                TeamRoster.AdmitAndApply(OwnerClientId, ParticipantKind.Human, _avatar);
            else
                SubscribeReplicatedTeam();

            bool ownsPresentation = IsOwner && IsClient;
            bool simulatesGameplay = IsServer;

            // D-3b row 4b — DOES THIS PROCESS PREDICT THIS AVATAR? Exactly one avatar in one
            // process may answer yes: the owner's own, on a pure client whose composition
            // actually built a prediction path. The controller handle is the single source —
            // SandboxSimulationSessionInstaller publishes it ONLY from InstallPredictingOwner
            // and clears it in Install — so "the session predicts" and "this component predicts"
            // cannot drift apart. `!IsServer` is belt AND braces on top of that: §C11 marks a
            // host ❌ for prediction, and the M1 guard would have refused the registration in the
            // first place.
            //
            // FAIL CLOSED. No controller means no correction path, and a motor advanced without
            // one is prediction that can never be reconciled — the mirror image of the §C11
            // violation the host guard refuses. The answer then is the pre-D-3b behaviour:
            // the client does not simulate, and it interpolates the server's transform.
            OwnerPredictionController predictionPath =
                SandboxSimulationSessionInstaller.PredictionController;
            bool predictsOwnMovement = ownsPresentation && !IsServer && predictionPath != null;

            // The authority simulates every avatar; a pure client simulates only its bound
            // predicting owner. Remote transforms are written solely by D-6 snapshots.
bool simulatesMovement = simulatesGameplay || predictsOwnMovement;

            if (_input != null) _input.enabled = ownsPresentation;

            // v13: THE SERVER PROBES TOO. The owner's client keeps its probe for the HUD prompt,
            // but the authority now needs one as well — the Interact command bit arrives as a
            // press edge with no target attached (§C15.7: the peer names its intent, never its
            // result), and InteractionProbe.Update is what resolves "what is this player looking
            // at" from the avatar's own authoritative transform and camera rig. Disabled, its
            // Current is permanently null and every networked Interact would resolve to nothing
            // while looking correct in a host-mode editor, where the client probe happens to be
            // in the same process. One spherecast per player per frame is the cost.
            if (_interaction != null) _interaction.enabled = ownsPresentation || IsServer;

            // The server retains simulation components. A pure observing client does
            // not advance another player's motor, weapons, or pack state locally.

            if (_motor != null) _motor.enableRenderInterpolation = !IsServer;
if (_motor != null) _motor.enabled = simulatesMovement;

            ConfigureLoadDriver();
            SubscribeSendCadence();

            // v13. The owner's device pulses become command levels; nobody else has a device.
            if (ownsPresentation) SubscribeActionPulses();

            if (IsServer && _weapons != null) _weapons.Fired += OnAuthoritativeWeaponFired;

            // THE SERVER EQUIPS THE AVATAR. Nothing else in a networked session ever did,
            // and the consequence was total: `WeaponController._slots` is populated only by
            // ApplyLoadout, `Current` is null while it is empty, and StepWeaponsAndActions
            // returns without firing for a null definition. So every networked player was
            // unarmed on the authority that decides shooting. Measured before this line
            // existed: 370 accepted commands carrying fire=true and not one projectile;
            // 14 point-blank spinfusor shots for 0.0 damage
            // (Artifacts/c5-m3-splash-live-5-networked/README.txt §3).
            //
            // Every OTHER composition equips its avatars — RespawnManager offline,
            // OfflineBotDirector for bots, InventoryStation at a station, the B1 scenario
            // coordinator in its harness — and the networked spawn seam was the one that
            // did not. This is the missing call, not new machinery.
            //
            // BEFORE the health seed below on purpose: ApplyLoadout refills health and
            // energy, and seeding the replicated value first would publish the pre-refill
            // number to every late joiner.
            if (IsServer && _avatar != null) _avatar.ApplyLoadout(NetworkSpawnLoadout());

            if (IsServer && _avatar != null && _avatar.health != null)
                _avatar.health.Died += OnServerAvatarDied;
if (_weapons != null) _weapons.enabled = simulatesGameplay;
            if (_packs != null) _packs.enabled = simulatesGameplay;

            SetOwnerPresentation(ownsPresentation);

            // Initial placement is authoritative and enters the next full baseline.
            bool placesSelf = IsServer;
            if (placesSelf && SpawnPoints.TryPick(_avatar != null ? _avatar.team : Team.Alpha,
                                                 out Vector3 pos, out Quaternion rot))
            {
                transform.SetPositionAndRotation(pos, rot);
                if (_motor != null) _motor.Teleport(pos, Vector3.zero, discardCurrentFrameDelta: true);
            }

            if (ownsPresentation)
            {
                LocalPlayerContext.Set(_avatar);

                // UIRouter, MatchDirector and BaseAlarmSystem all bind on this event.
                // Without it the HUD, alarm and match wiring are simply dead in a session.
                // Only the owner raises it — PlayerSpawned means "the LOCAL player spawned".
                GameEvents.RaisePlayerSpawned(gameObject);
            }

            SimulationHostBootstrap simulationHost = SimulationHostBootstrap.Instance;
            if (simulationHost == null || !simulationHost.IsSessionBound)
            {
                if (_motor != null) _motor.enabled = false;
                Debug.LogError(
                    "[NetworkPlayerOwnership] No bound canonical simulation host; " +
                    "network gameplay simulation is stopped.", this);
            }
            else
            {
                var entity = new EntityId(NetworkObjectId);
                if (!simulationHost.RegisterAvatar(entity, _avatar))
                    throw new System.InvalidOperationException(
                        "The network avatar could not be registered with the serial host.");

                // D-3b row 4b — THE LIVE LOOP CLOSES HERE, and the three calls are one act.
                //
                // RegisterPredictedOwner hands the owner's motor to the movement substeps
                // (and sets DrivenExternally); BindOwner gives the controller the avatar and
                // client-local policy. D-6 owns the only remote transform writer.
                //
                // The thresholds are the COMPOSITION's, not this component's, for the reason
                // CorrectionThresholds ships no default: see
                // SandboxSimulationSessionInstaller.ProvisionalOwnerCorrectionThresholds, which
                // states its own provisional status and names M6 as the milestone that re-pins
                // it from the preregistered matrix.
                if (predictsOwnMovement)
                {
                    simulationHost.RegisterPredictedOwner(entity, _avatar);
                    predictionPath.BindOwner(
                        _avatar,
                        SandboxSimulationSessionInstaller.ProvisionalOwnerCorrectionThresholds,
                        SandboxSimulationSessionInstaller.ProvisionalBranchDisagreementGraceTicks);
                }
            }

            // Keyed on the BIND having happened, not on the intent to bind: the block above can
            // be skipped entirely (no bound host), and suppressing the interpolator for an owner
            // that is not predicting would leave an avatar with no writer at all.

            // D-3b M4 — THE SERVER SEND SIDE's per-owner registration.
            //
            // EVERY server-side player object registers, INCLUDING a listen host's own. The
            // §C11 refusal lives in TryBuildCorrection rather than here on purpose: a filter
            // applied at registration would make "a host sends itself no correction" a property
            // of a line nobody tests, while a refusal in the build path is the tested one.
            //
            // The sender is null in every composition that is not authoritative (a pure client
            // publishes nothing) and in an offline sandbox with no session, and a null handle
            // is the ordinary case rather than a failure — which is why this is a silent skip
            // and the block above is a throw.
            if (IsServer)
                SandboxSimulationSessionInstaller.CorrectionSender?.Register(this);
            if (IsServer)
                SandboxSimulationSessionInstaller.BaselineSender?.Register(this);
            else
                SandboxSimulationSessionInstaller.BaselineApplier?.Register(this);
        }

        /// <summary>
        /// THE SEND CADENCE, moved off the wall clock (D-2).
        ///
        /// <para>The pre-D-2 send loop lived in <c>Update</c> and paced on
        /// <c>Time.realtimeSinceStartupAsDouble</c>, which made the send rate a function of the
        /// render frame rate: below 60 fps a frame spanning three intervals produced ONE packet,
        /// and above it the loop still sent at most one per frame. Riding
        /// <c>NetworkTickSystem.Tick</c> makes "one command per tick" a property of the transport's
        /// own metronome instead of an approximation of it — which is also the only cadence that
        /// composes with the tick-keyed drain, since the drain applies at most one command per
        /// entity per tick.</para>
        ///
        /// <para><b>THIS IS SCHEDULING, NOT PROTOCOL.</b> The tick this handler fires on decides
        /// WHEN to send. What tick the command CLAIMS comes from
        /// <see cref="ClientTickEstimator"/> — see the field's Q5 note. Nothing about the packet
        /// changes shape; this move contributes no surface atom.</para>
        /// </summary>
        void OnClientNetworkTick()
        {
            if (!IsSpawned || !IsOwner || !IsClient || IsServer) return;
            SendOneCommand();
        }

        void Update()
        {
            if (!IsSpawned) return;

            // Row 11 (BUNDLE_PLAN §18): clock_phase_sample — one per frame, owner client only.
            // The per-connection phase relation between the sim accumulator, NGO's network
            // tick, and NGO's view of the server tick is the draw R4's bimodal margins key on;
            // no event carried it. Reconstructed offline by analyze-d3-estimator.py.
            RecordClockPhaseSample();

            // THE TIMEOUT BRIDGE IS GONE. See the _hasServerCommand field comment: D-2 deletes
            // the 250 ms wall-clock timeout and its ClearExternalInput consumer-zeroing, and the
            // tick-triggered MissingCommandResolver at the applier replaces both arms.

            // FALLBACK CADENCE ONLY. When NetworkTickSystem is unavailable — no NetworkManager,
            // or a harness that never starts one — the wall clock still drives sends so an
            // offline or editor session is not silently mute. A live session subscribes and this
            // arm never runs, which _tickSubscribed makes explicit rather than incidental.
            if (_tickSubscribed) return;
            if (!IsOwner || !IsClient || IsServer) return;

            double now = Time.realtimeSinceStartupAsDouble;
            if (now < _nextCommandSendAt) return;
            int periods = 0;
            while (now >= _nextCommandSendAt && periods < 240)
            {
                _nextCommandSendAt += CommandSendInterval;
                periods++;
            }
            if (periods >= 240) _nextCommandSendAt = now + CommandSendInterval;
            SendOneCommand();
        }

        /// <summary>
        /// Builds and submits exactly one command packet. One call = one packet = one sequence.
        /// </summary>
        void SendOneCommand()
        {
            // THE CADENCE DECISION COMES FIRST, and it is the whole of both defects here.
            // A duplicate observation must cost nothing, and the mint below is not free: it
            // drives ClientTickEstimator, whose StampsIssued contract is "one per send,
            // never revised". Deciding after minting burns a slew step on a command that
            // will never exist, so slew_total stops equalling the sum of the slews.
            uint driverTick = 0u;
            if (_loadDriver != null && !TryTakeLoadDriverTick(out driverTick)) return;

            _commandTick = NextCommandTick();
            ushort sequence = unchecked((ushort)(_nextCommandSequence + 1));

            PlayerCommand command;
            if (_loadDriver != null)
            {
                if (!_loadDriver.TryBuild(
                        driverTick, _commandTick, sequence, out command))
                    return;
            }
            else
            {
                Vector2 move = _syntheticCommand
                    ? _syntheticMove
                    : (_input != null ? _input.Move : Vector2.zero);
                bool space = _syntheticCommand
                    ? _syntheticSpace
                    : _input != null && _input.SpaceHeld;
                bool ski = _syntheticCommand
                    ? _syntheticSki
                    : _input != null && _input.SkiHeld;
                bool fire = _syntheticCommand
                    ? _syntheticFire
                    : _input != null && _input.FireHeld;
                float yaw = _syntheticCommand
                    ? _syntheticYaw
                    : (_avatar != null ? _avatar.YawDegrees : transform.eulerAngles.y);
                float pitch = _syntheticCommand
                    ? _syntheticPitch
                    : (_avatar != null ? _avatar.PitchDegrees : 0f);

                command = new PlayerCommand(
                    _commandTick,
                    sequence,
                    QuantizeAxis(move.x),
                    QuantizeAxis(move.y),
                    QuantizeYaw(yaw),
                    QuantizePitch(pitch),
                    (space ? CommandButton.Jet : CommandButton.None) |
                    (ski ? CommandButton.Ski : CommandButton.None) |
                    (fire ? CommandButton.Fire : CommandButton.None) |
                    // v13: the four action levels, taken once per built command. A synthetic
                    // (harness-driven) command carries none — the harness drives the fields it
                    // declares, and inventing action pulses for it would put presses on the wire
                    // no test asked for.
                    (_syntheticCommand ? CommandButton.None : TakeActionLevels()),
                    LocalWeaponSlotIntent());
                command = ClampMoveMagnitude(command);
            }

            _nextCommandSequence = sequence;
            SubmitBuiltCommand(in command);
        }

        /// <summary>
        /// The sole post-build owner command path. Human input and E4 load input join here
        /// after producing one already-quantized value; history, prediction, evidence and RPC
        /// therefore cannot diverge by producer.
        /// </summary>
        void SubmitBuiltCommand(in PlayerCommand command)
        {
            if (command.Tick != _commandTick ||
                command.Sequence != _nextCommandSequence ||
                command.ValidateFields() != SimDiagnosticCode.None)
                throw new System.InvalidOperationException(
                    "The owner command builder returned a non-canonical command.");

            PushSendHistory(command);

            if (IsOwner && !IsServer)
                SandboxSimulationSessionInstaller.PredictionController?.SubmitCommand(command);

            bool space = command.IsHeld(CommandButton.Jet);
            bool ski = command.IsHeld(CommandButton.Ski);
            bool fire = command.IsHeld(CommandButton.Fire);
            _trace?.RecordEvidence("command_sent",
                ("seq", command.Sequence),
                ("tick", command.Tick),
                ("slot", command.WeaponSlot),
                ("client_index", _syntheticClientIndex),
                ("phase", _syntheticPhase),
                ("move_x", command.MoveXUnit),
                ("move_y", command.MoveYUnit),
                ("space", space),
                ("ski", ski),
                ("fire", fire),
                ("x", transform.position.x),
                ("y", transform.position.y),
                ("z", transform.position.z));

            if (_hasMintSample)
            {
                _hasMintSample = false;
                _trace?.RecordEvidence("estimator_sample",
                    ("seq", command.Sequence),
                    ("stamp", command.Tick),
                    ("observed", _mintObserved),
                    ("rtt_ms", _mintRttMs),
                    ("lead", _mintLead),
                    ("slew", _mintSlew),
                    ("slew_total", _mintSlewTotal),
                    ("seeded", _mintSeeded));
            }

            SubmitInputRpc(
                new PlayerCommandPacketMessage
                {
                    Packet = new PlayerCommandPacket(
                        (byte)_sendHistoryCount,
                        _syntheticPhase,
                        _syntheticClientIndex,
                        _sendHistory[0], _sendHistory[1], _sendHistory[2], _sendHistory[3])
                });
        }


        /// <summary>
        /// The tick to stamp on the command being built now.
        ///
        /// <para>Folds one observation of the server's tick into <see cref="_tickEstimator"/> and
        /// returns its answer. The observation is NGO's <c>ServerTime.Tick</c> — the only view of
        /// the authority's tick a client has — and the RTT is NGO's own transport sample. The
        /// estimator is what turns a noisy, possibly discontinuous observation into a stamp that
        /// moves by at most <see cref="ClientTickEstimator.MaxSlewTicksPerUpdate"/> per send.</para>
        ///
        /// <para>Without a NetworkTickSystem — an offline or harness session — the estimator is
        /// not consulted at all and the free-running counter is kept, which is exactly D-1's
        /// behaviour and the only honest answer when there is no authority to estimate.</para>
        /// </summary>
        uint NextCommandTick()
        {
            NetworkManager manager = NetworkManager;
            if (manager == null || manager.NetworkTickSystem == null)
            {
                _hasMintSample = false;
                return unchecked(_commandTick + 1u);
            }

            _tickEstimator ??= new ClientTickEstimator(SimulationProtocol.AuthoritativeTickRate);

            double rtt = 0d;
            if (manager.NetworkConfig != null &&
                manager.NetworkConfig.NetworkTransport != null && IsSpawned)
                rtt = manager.NetworkConfig.NetworkTransport
                    .GetCurrentRtt(manager.LocalClientId) / 1000d;

            uint observed = unchecked((uint)manager.NetworkTickSystem.ServerTime.Tick);

            // Rows 12–14 (BUNDLE_PLAN §§19–21) ATTEMPTED AND REVERTED here. R6 proved
            // paired convergence but raw observation jitter became stamp jitter. R7's
            // symmetric deadband made stamps quiet but preserved wrong +2 modes. R8's
            // one-sided ceiling eliminated those modes (H1 passed) and all correction bars
            // passed (H3), yet future admission still failed in nine rows: NGO ServerTime's
            // observed tick is not an absolute server authority reference. The §21 refusal
            // restores row 11's standing path. See the frozen
            // MULTIPLAYER_D3_OBSERVATION_CEILING_RESULT.md; D-11a/D-11b remain open defects.
            uint stamp = _tickEstimator.EstimateSendTick(observed, rtt);

            // Row 11 (BUNDLE_PLAN §18): the estimator's whole visible state at the moment a
            // stamp is issued, stashed for the estimator_sample emission beside command_sent.
            // R4 refuted the ship-latency mechanism and left the stamp path as the surviving
            // candidate for the bimodal margin collapse — this is the instrument that makes it
            // measurable per mint. Stash-then-emit rather than emit-here so the fallback
            // (free-running counter, no estimator) emits nothing instead of a zeroed row.
            _hasMintSample = true;
            _mintObserved = observed;
            _mintRttMs = rtt * 1000d;
            _mintLead = unchecked((int)(stamp - observed));
            _mintSlew = _tickEstimator.LastSlewTicks;
            _mintSlewTotal = _tickEstimator.SlewTicksTotal;
            _mintSeeded = _tickEstimator.IsSeeded;
            return stamp;
        }

        // Row 11 mint-sample stash — written by NextCommandTick, read once by SendOneCommand.
        bool _hasMintSample;
        uint _mintObserved;
        double _mintRttMs;
        int _mintLead;
        int _mintSlew;
        long _mintSlewTotal;
        bool _mintSeeded;
        long _phaseSampleIndex;

        // ── v13 ACTION-PULSE LATCH (owner client only) ──────────────────────────────────────
        //
        // THE DEVICE GIVES AN EDGE AND THE WIRE TAKES A LEVEL, so something has to convert, and
        // this is the only place that can: PlayerInputRelay raises GrenadeThrown / MineDropped /
        // PackActivated / Interacted as one-frame PULSES, while CommandButton is defined as a
        // held level (§C16). A pulse sets a small countdown; every command built while the
        // countdown is positive carries the bit and decrements it.
        //
        // TWO COMMANDS, NOT ONE, AND NOT "UNTIL RELEASED". Holding the bit for exactly one
        // command would lose the press if that command's four redundant copies were all lost;
        // holding it while the physical key is down would be an unbounded level whose release
        // the server must wait for. Two consecutive commands is the smallest window that
        // survives losing the newest one, and it still yields EXACTLY ONE server-side press
        // edge, because the edge is current & ~previous and the second command repeats a level
        // the first already asserted.
        //
        // A TUNING VALUE IN THE NETWORKING ASSEMBLY, DELIBERATELY: the same literal under
        // Assets/Scripts/Simulation would be an A2-006 surface atom, so re-tuning the client's
        // pulse width would cost a protocol version. This is the same reasoning that keeps
        // DefaultMaxHeldRepeatTicks out of the Simulation assembly (Q4).
        const int ActionPulseHoldCommands = 2;

        int _packPulseHold;
        int _grenadePulseHold;
        int _minePulseHold;
        int _interactPulseHold;
        bool _actionPulsesSubscribed;

        void SubscribeActionPulses()
        {
            if (_actionPulsesSubscribed || _input == null) return;
            _input.PackActivated += OnPackPulse;
            _input.GrenadeThrown += OnGrenadePulse;
            _input.MineDropped += OnMinePulse;
            _input.Interacted += OnInteractPulse;
            _actionPulsesSubscribed = true;
        }

        void UnsubscribeActionPulses()
        {
            if (!_actionPulsesSubscribed) return;
            if (_input != null)
            {
                _input.PackActivated -= OnPackPulse;
                _input.GrenadeThrown -= OnGrenadePulse;
                _input.MineDropped -= OnMinePulse;
                _input.Interacted -= OnInteractPulse;
            }
            _actionPulsesSubscribed = false;
            _packPulseHold = 0;
            _grenadePulseHold = 0;
            _minePulseHold = 0;
            _interactPulseHold = 0;
        }

        void OnPackPulse() => _packPulseHold = ActionPulseHoldCommands;
        void OnGrenadePulse() => _grenadePulseHold = ActionPulseHoldCommands;
        void OnMinePulse() => _minePulseHold = ActionPulseHoldCommands;
        void OnInteractPulse() => _interactPulseHold = ActionPulseHoldCommands;

        /// <summary>
        /// The v13 action LEVELS for the command being built, consuming one tick of each
        /// countdown. Called exactly once per command, from the single build site, so a command
        /// that is never sent cannot silently eat a press.
        /// </summary>
        CommandButton TakeActionLevels()
        {
            CommandButton levels = CommandButton.None;
            if (_packPulseHold > 0) { _packPulseHold--; levels |= CommandButton.Pack; }
            if (_grenadePulseHold > 0) { _grenadePulseHold--; levels |= CommandButton.Grenade; }
            if (_minePulseHold > 0) { _minePulseHold--; levels |= CommandButton.Mine; }
            if (_interactPulseHold > 0) { _interactPulseHold--; levels |= CommandButton.Interact; }
            return levels;
        }

        void SubscribeSendCadence()
        {
            if (_tickSubscribed) return;
            NetworkManager manager = NetworkManager;
            if (manager == null || manager.NetworkTickSystem == null) return;
            if (!IsOwner || !IsClient || IsServer) return;
            manager.NetworkTickSystem.Tick += OnClientNetworkTick;
            _tickSubscribed = true;
        }

        void UnsubscribeSendCadence()
        {
            if (!_tickSubscribed) return;
            NetworkManager manager = NetworkManager;
            if (manager != null && manager.NetworkTickSystem != null)
                manager.NetworkTickSystem.Tick -= OnClientNetworkTick;
            _tickSubscribed = false;
        }

        /// <summary>
        /// Commits the ingress bookkeeping the transport callback STAGED. LateUpdate, because
        /// <c>SimulationHostBootstrap.Update</c> is what advances the host: by LateUpdate this
        /// frame's ticks have run, so this is the tick boundary as seen from a MonoBehaviour.
        /// The §C16 rule is that a transport callback validates, parses and enqueues and nothing
        /// else; this is the "and nothing else" made structural.
        /// </summary>
        void LateUpdate()
        {
            if (!IsSpawned) return;

            // D-3b M3. The owner's own prediction reports, gated exactly as the send cadence
            // is (OnClientNetworkTick): a pure owning client and nothing else. A host is
            // excluded by §C11 and carries no prediction path to drain in the first place.
            if (IsOwner && IsClient && !IsServer) ReportOwnerPrediction();

            if (!IsServer) return;

            ReportMissingCommands();
            ReportIngressBudget();

            if (_ingress == null) return;
            if (_ingress.TryCommit(out byte phase, out byte clientIndex, out ushort newest))
            {
                _hasServerCommand = true;
                _lastServerCommandSequence = newest;
                ServerScenarioPhase = phase;
                ServerScenarioClientIndex = clientIndex;
            }

            // D-3b M7: AFTER the commit, so each record's phase/client_index are the ones the
            // packet that carried it staged, and the position is the tick boundary's — the
            // OQ-B9 site fix. See ReportAcceptedCommands.
            ReportAcceptedCommands();
        }

        /// <summary>
        /// Drains the applier's §C16 missing-command reports and writes <c>command_missing</c>.
        ///
        /// <para>THE SUCCESSOR TO <c>command_timeout</c>, retired in this same change. The old
        /// event carried an <c>age_ms</c> off a wall clock; this one carries <b>the arm that ran
        /// and the run length in ticks</b>, which are the two facts §C16 actually asks for and
        /// the exact distribution Q4's <c>MaxHeldRepeatTicks</c> must be settled from. Reported
        /// from the Networking layer because that is where the trace lives; DECIDED at the
        /// applier, because that is the only site that knows the roster.</para>
        ///
        /// <para>Take-once per fill, so a frame spanning two ticks reports two events and a frame
        /// spanning none reports zero — the run length, not the event count, is the measurement.</para>
        /// </summary>
        void ReportMissingCommands()
        {
            if (_avatar == null || _trace == null) return;
            SimulationHostBootstrap bootstrap = SimulationHostBootstrap.Instance;
            PlayerAvatarCommandApplier applier = bootstrap != null ? bootstrap.CommandApplier : null;
            if (applier == null) return;

            if (!applier.TryTakeMissingReport(
                    new EntityId(NetworkObjectId),
                    out MissingCommandPolicy arm, out int runLength, out uint tick))
                return;

            _trace.RecordEvidence("command_missing",
                ("cid", OwnerClientId),
                ("seq", _lastServerCommandSequence),
                // REGISTERED-STRING-WINS. Derived from the code, never retyped — the same
                // discipline D-1's typed RejectCommand overload exists for.
                ("reason", SimDiagnosticCodes.ToRegisteredCode(SimDiagnosticCode.CommandMissing)),
                ("arm", arm == MissingCommandPolicy.HoldLastInput ? "hold_last_input" : "zero_input"),
                ("run", runLength),
                ("tick", tick));
        }

        /// <summary>
        /// The grant/spend instrument (D-2 review condition C-D2-1), sampled rather than streamed.
        ///
        /// <para><b>WHY THIS EXISTS AT ALL.</b> D-1 handed forward 786 <c>command_byte_limit</c>
        /// rejections that could not be diagnosed from the trace, because a rejection count says
        /// the bucket was empty and says nothing about which side of the arithmetic emptied it.
        /// The re-derivation found the cause — grants metered by the authoritative tick, spends by
        /// packet arrival, and a latched host froze the first while the second continued — but it
        /// found it by reading a stack trace out of a log, which is not a mechanism. This event
        /// is the mechanism: granted ticks, spent bytes, remaining credits, and the stalled-arrival
        /// run, so the same diagnosis is one query rather than one inference.</para>
        ///
        /// <para>Sampled once per <see cref="BudgetSampleArrivals"/> arrivals (~1 s), and emitted
        /// IMMEDIATELY the first time the stalled run crosses
        /// <see cref="AuthorityStallArrivals"/> — which is 0.5 s, i.e. before a starved bucket can
        /// empty rather than after 786 rejections have been attributed to the client.</para>
        /// </summary>
        void ReportIngressBudget()
        {
            if (_ingress == null || _trace == null) return;

            bool stalled = _ingress.ConsecutiveStalledArrivals >= AuthorityStallArrivals;
            if (!stalled) _authorityStallReported = false;

            bool sampleDue = --_budgetSampleCountdown <= 0;
            bool stallEdge = stalled && !_authorityStallReported;
            if (!sampleDue && !stallEdge) return;

            if (sampleDue) _budgetSampleCountdown = BudgetSampleArrivals;
            if (stallEdge) _authorityStallReported = true;

            SimulationHostBootstrap bootstrap = SimulationHostBootstrap.Instance;
            _trace.RecordEvidence("command_budget",
                ("cid", OwnerClientId),
                ("tick", ServerSimTick()),
                ("granted_ticks", _ingress.GrantedTicks),
                ("spent_bytes", _ingress.SpentBytes),
                ("arrivals", _ingress.Arrivals),
                ("credits", _ingress.ByteBudgetCredits),
                ("capacity", _ingress.ByteBudgetCapacityCredits),
                ("stalled_arrivals", _ingress.ConsecutiveStalledArrivals),
                ("max_stalled_arrivals", _ingress.MaxConsecutiveStalledArrivals),
                ("tick_regressions", _ingress.TickSourceRegressions),
                ("advancing", bootstrap != null && bootstrap.IsSimulationAdvancing));
        }

        /// <summary>
        /// The slot the owner wants active, 1-based, 0 meaning "no intent expressed". Reads the
        /// owner's own WeaponController, which is the local record of every SelectSlot/Cycle
        /// gesture the player has made.
        /// </summary>
        byte LocalWeaponSlotIntent()
        {
            if (_syntheticWeaponSlot > 0 && _syntheticWeaponSlot <= PlayerCommand.MaxWeaponSlot)
                return _syntheticWeaponSlot;
            if (_weapons == null || _weapons.Slots == null || _weapons.Slots.Count == 0) return 0;
            int oneBased = _weapons.CurrentSlot + 1;
            if (oneBased < 1 || oneBased > PlayerCommand.MaxWeaponSlot) return 0;
            return (byte)oneBased;
        }

        void PushSendHistory(in PlayerCommand command)
        {
            for (int i = _sendHistory.Length - 1; i > 0; i--)
                _sendHistory[i] = _sendHistory[i - 1];
            _sendHistory[0] = command;
            if (_sendHistoryCount < _sendHistory.Length) _sendHistoryCount++;
        }

        static sbyte QuantizeAxis(float value)
        {
            if (float.IsNaN(value)) return 0;
            int units = Mathf.RoundToInt(Mathf.Clamp(value, -1f, 1f) * PlayerCommand.MoveUnit);
            if (units > PlayerCommand.MoveUnit) units = PlayerCommand.MoveUnit;
            if (units < -PlayerCommand.MoveUnit) units = -PlayerCommand.MoveUnit;
            return (sbyte)units;
        }

        static ushort QuantizeYaw(float degrees)
        {
            if (float.IsNaN(degrees) || float.IsInfinity(degrees)) degrees = 0f;
            float wrapped = Mathf.Repeat(degrees, 360f);
            int units = Mathf.RoundToInt(wrapped / PlayerCommand.YawDegreesPerUnit);
            return (ushort)(units & 0xFFFF);
        }

        static short QuantizePitch(float degrees)
        {
            if (float.IsNaN(degrees) || float.IsInfinity(degrees)) degrees = 0f;
            int units = Mathf.RoundToInt(
                Mathf.Clamp(degrees, -89f, 89f) / PlayerCommand.PitchDegreesPerUnit);
            if (units > PlayerCommand.MaxPitchUnits) units = PlayerCommand.MaxPitchUnits;
            if (units < -PlayerCommand.MaxPitchUnits) units = -PlayerCommand.MaxPitchUnits;
            return (short)units;
        }

        /// <summary>
        /// Independent per-axis rounding can push a legal unit-circle input OUTSIDE the integer
        /// magnitude bound: (0.71, 0.71) rounds to (90, 90) and 90² + 90² = 16200 &gt; 127² =
        /// 16129, which the validator rejects as out of range. Shrinking the larger component
        /// until the bound holds is at most a two-step correction and keeps the direction.
        /// Doing this on the CLIENT is the point: the server's rejection is a protocol
        /// statement, not a rounding negotiation.
        /// </summary>
        static PlayerCommand ClampMoveMagnitude(in PlayerCommand command)
        {
            int x = command.MoveX;
            int y = command.MoveY;
            int limit = PlayerCommand.MoveUnit * PlayerCommand.MoveUnit;
            int guard = 0;
            while (x * x + y * y > limit && guard++ < 8)
            {
                if (Mathf.Abs(x) >= Mathf.Abs(y)) x -= x > 0 ? 1 : -1;
                else y -= y > 0 ? 1 : -1;
            }
            if (x == command.MoveX && y == command.MoveY) return command;
            return new PlayerCommand(
                command.Tick, command.Sequence, (sbyte)x, (sbyte)y,
                command.Yaw, command.Pitch, command.Buttons, command.WeaponSlot);
        }

        /// <summary>
        /// §C16: a transport callback VALIDATES, PARSES AND ENQUEUES. Nothing else.
        ///
        /// <para>The body is one delegated call plus the two checks that genuinely need Netcode
        /// state — the sender comparison (§C15.7: authority is declared, never inferred) and the
        /// B1 scenario-metadata monotonicity, which compares against COMMITTED server values that
        /// live on this MonoBehaviour. Everything the callback used to write onto this component
        /// after a successful enqueue is now STAGED in <see cref="PlayerCommandIngress"/> and
        /// COMMITTED in <see cref="LateUpdate"/>.</para>
        ///
        /// <para>THE PARAMETER LIST IS ONE STRUCT, and that is what moves the §C8 message
        /// fingerprint: A2-006 hashes the declared parameter types, so this row goes from ten
        /// scalars to <c>PlayerCommandPacketMessage;RpcParams</c>.</para>
        /// </summary>
        [Rpc(SendTo.Server, Delivery = RpcDelivery.Unreliable)]
        void SubmitInputRpc(PlayerCommandPacketMessage message, RpcParams rpcParams = default)
        {
            if (!IsServer) return;

            byte scenarioPhase = message.Packet.ScenarioPhase;
            byte scenarioClientIndex = message.Packet.ScenarioClientIndex;
            if (message.DecodeCode == SimDiagnosticCode.None)
            {
                if (scenarioPhase > B1ScenarioCoordinator.CompletePhase ||
                    (scenarioPhase > 0 && scenarioClientIndex != 1 && scenarioClientIndex != 2))
                {
                    RejectCommand(message.Packet.C0.Sequence, "scenario_metadata");
                    return;
                }
                if (ServerScenarioClientIndex != 0 &&
                    scenarioClientIndex != ServerScenarioClientIndex)
                {
                    RejectCommand(message.Packet.C0.Sequence, "scenario_client_changed");
                    return;
                }
                if (ServerScenarioClientIndex != 0 &&
                    !B1ScenarioTimeline.IsMonotonicPhase(ServerScenarioPhase, scenarioPhase))
                {
                    RejectCommand(message.Packet.C0.Sequence, "scenario_phase_regression");
                    return;
                }
            }

            EnsureIngress();
            _ingress.Submit(
                message,
                rpcParams.Receive.SenderClientId == OwnerClientId,
                ServerSimTick(),
                EnqueueAcceptedCommand,
                ReportIngressCode,
                ServerSimTickIsBound());
        }

        void EnsureIngress()
        {
            if (_ingress != null) return;
            _validator = new PlayerCommandValidator(
                SimulationProtocol.AuthoritativeTickRate,
                CommandAcceptanceWindow.Default,
                CommandAcceptanceLimits.Default);
            _ingress = new PlayerCommandIngress(_validator, new EntityId(NetworkObjectId));
        }

        static uint ServerSimTick()
        {
            SimulationHostBootstrap bootstrap = SimulationHostBootstrap.Instance;
            return bootstrap != null ? bootstrap.CurrentSimTickLow32 : 0u;
        }

        /// <summary>
        /// Whether <see cref="ServerSimTick"/>'s answer is an OBSERVATION rather than a
        /// placeholder. <c>CurrentSimTickLow32</c> answers 0 for "no session bound" and 0 is
        /// also a legal tick, so the two are indistinguishable at the reading — which is
        /// precisely why <see cref="PlayerCommandIngress"/> is told, and does not guess.
        /// </summary>
        static bool ServerSimTickIsBound()
        {
            SimulationHostBootstrap bootstrap = SimulationHostBootstrap.Instance;
            return bootstrap != null && bootstrap.IsSessionBound;
        }

        /// <summary>
        /// THE ACCEPTED COMMAND, STAGED FOR ITS OWN TRACE RECORD.
        ///
        /// <para><b>Why a one-slot stash and not a wider callback.</b> D-1 moved acceptance
        /// reporting into <see cref="ReportIngressCode"/>, whose parameters are a code, a sequence
        /// and a delta — and in doing so it silently took <c>command_accepted</c> from FOURTEEN
        /// fields to SIX, dropping <c>move_x</c>, <c>move_y</c>, <c>space</c>, <c>ski</c>,
        /// <c>fire</c>, <c>x</c>, <c>y</c>, <c>z</c>. Two analyzer gates died with them:
        /// <c>input_motion_latency</c> (null in all 8 conditions of both full matrices, because
        /// <c>first_input</c> needs <c>move_*</c>) and <c>scheduled_fire_acceptance</c>
        /// (<c>accepted_windows</c> 0 everywhere, because window edges are counted off
        /// <c>fire</c>). Nothing announced it; the analyzer simply stopped being able to measure.</para>
        ///
        /// <para><b>The pairing is exact, not hopeful.</b> <see cref="PlayerCommandIngress.Submit"/>
        /// calls <c>enqueue</c> and then reports THE SAME command, per command, in that order —
        /// the accepted and queue-overflow arms are the only ones reached after an enqueue. The
        /// stash is therefore read only when the reported sequence MATCHES what was staged; on a
        /// mismatch the event is written without the payload fields rather than with another
        /// command's. `IngressReportsPairWithTheirEnqueuedCommand` pins the ordering so a future
        /// reordering of Submit fails a test instead of quietly mislabelling a trace.</para>
        ///
        /// <para>This keeps the ingress delegate, its "single §C13 sink" contract and every test
        /// that uses it untouched: the command never leaves the file that already owns it.</para>
        /// </summary>
        [SimField(SimFieldClass.Presentation)]
        bool _hasStagedCommand;
        [SimField(SimFieldClass.Presentation)]
        SimPlayerCommand _stagedCommand;

        SimCommandEnqueueResult EnqueueAcceptedCommand(SimPlayerCommand command)
        {
            _hasStagedCommand = true;
            _stagedCommand = command;

            SimulationHostBootstrap bootstrap = SimulationHostBootstrap.Instance;
            if (bootstrap == null || !bootstrap.IsSessionBound)
            {
                RejectCommand(command.Sequence, "simulation_host_unavailable");
                return new SimCommandEnqueueResult(false, false, SimDiagnosticCode.None);
            }
            return bootstrap.EnqueueCommand(command);
        }

        /// <summary>
        /// The single §C13 sink for the ingress path. Every outcome is named, including the
        /// accepted one — which is how "a command vanished with no diagnostic", the defect the
        /// pre-D-1 drain shipped, becomes impossible to reintroduce quietly.
        /// </summary>
        /// <param name="delta">
        /// THE Q7 INSTRUMENT, AND IT DELIVERED. The signed <c>(commandTick − serverTick)</c> the
        /// window test computed, in ticks, carried onto both events. <c>FutureTicks</c> had been
        /// PROPOSED-UNMEASURED since it was written for a stated reason — the distribution did not
        /// exist in any archived trace, because commands carried no tick — D-1 made it measurable
        /// and this field is what measured it. <b>Carrying the delta on the REJECTED event too is
        /// the half that mattered:</b> the accepted population is right-censored at the window, so
        /// without the rejected tail the estimator can only ever echo the bound. With it, D-3 M2
        /// retuned <c>FutureTicks</c> 8 → 12 against an observed max of 11. A trace-schema bump on
        /// two events; no wire field moves and no protocol atom is spent.
        /// </param>
        void ReportIngressCode(SimDiagnosticCode code, ushort sequence, int delta)
        {
            switch (code)
            {
                case SimDiagnosticCode.None:
                    RecordAcceptedCommand(sequence, delta);
                    return;
                case SimDiagnosticCode.CommandQueueOverflow:
                    _trace?.RecordEvidence("command_rejected",
                        ("cid", OwnerClientId),
                        ("seq", sequence),
                        ("delta", delta),
                        ("reason", SimDiagnosticCodes.ToRegisteredCode(code)));
                    return;
                default:
                    RejectCommand(sequence, code, delta);
                    return;
            }
        }

        /// <summary>
        /// D-3b M7, OQ-B9's site verdict applied. The acceptance record is STAGED here — inside
        /// the transport callback, where the sequence, delta and command payload are facts the
        /// callback legitimately owns — and EMITTED from <see cref="ReportAcceptedCommands"/> at
        /// the LateUpdate tick boundary, which is where <c>transform.position</c> stops being a
        /// value mid-mutation. The registry's SCHEMA 2 note said this read was removed to close
        /// the §C16 residue; the tree had restored it in the callback proper. M7 resolves the
        /// contradiction the way the ruling ordered: fix the site, THEN require the fields.
        /// </summary>
        void RecordAcceptedCommand(ushort sequence, int delta)
        {
            if (_trace == null) return;

            bool matched = _hasStagedCommand && _stagedCommand.Sequence == sequence;
            _stagedAcceptedRecords.Add(new StagedAcceptedRecord
            {
                Sequence = sequence,
                Delta = delta,
                HasPayload = matched,
                Command = matched ? _stagedCommand : default,
            });
            if (matched) _hasStagedCommand = false;
        }

        /// <summary>
        /// One staged <c>command_accepted</c> record. The payload is the command the ingress
        /// pairing matched to this sequence; a record without one is the defensive arm — a
        /// report with no matching enqueue, honest about saying nothing rather than naming
        /// another command's input.
        /// </summary>
        struct StagedAcceptedRecord
        {
            public ushort Sequence;
            public int Delta;
            public bool HasPayload;
            public SimPlayerCommand Command;
        }

        readonly List<StagedAcceptedRecord> _stagedAcceptedRecords =
            new List<StagedAcceptedRecord>(8);

        /// <summary>
        /// <c>command_accepted</c> with its FOURTEEN restored fields (fifteen with D-2's
        /// <c>delta</c>), schema 4: every field REQUIRED, so the D-1 regression — the field
        /// list quietly shrinking while the registry said nothing — fails a gate instead of
        /// nulling two analyzer measurements. The six-field prefix stays byte-order-identical
        /// to what D-1 emitted, so archived traces and new ones compare on shared fields.
        ///
        /// <para>Called from <see cref="LateUpdate"/> AFTER the ingress commit, for the same
        /// reason <see cref="ReportOwnerPrediction"/> drains there: by LateUpdate this frame's
        /// ticks have run, so the position sampled is the tick boundary's, and the committed
        /// scenario phase/index are the ones the packet that carried these commands staged.
        /// A frame that spans several packets drains several records; the position is one
        /// sample because there is one boundary.</para>
        /// </summary>
        void ReportAcceptedCommands()
        {
            if (_stagedAcceptedRecords.Count == 0) return;
            if (_trace == null)
            {
                _stagedAcceptedRecords.Clear();
                return;
            }

            Vector3 position = transform.position;
            for (int i = 0; i < _stagedAcceptedRecords.Count; i++)
            {
                StagedAcceptedRecord record = _stagedAcceptedRecords[i];
                if (!record.HasPayload)
                {
                    _trace.RecordEvidence("command_accepted",
                        ("cid", OwnerClientId),
                        ("seq", record.Sequence),
                        ("delta", record.Delta),
                        ("client_index", ServerScenarioClientIndex),
                        ("phase", ServerScenarioPhase));
                    continue;
                }

                _trace.RecordEvidence("command_accepted",
                    ("cid", OwnerClientId),
                    ("seq", record.Sequence),
                    ("delta", record.Delta),
                    ("client_index", ServerScenarioClientIndex),
                    ("phase", ServerScenarioPhase),
                    ("move_x", record.Command.MoveX),
                    ("move_y", record.Command.MoveY),
                    ("space", record.Command.SpaceHeld),
                    ("ski", record.Command.SkiHeld),
                    ("fire", record.Command.FireHeld),
                    ("x", position.x),
                    ("y", position.y),
                    ("z", position.z));
            }
            _stagedAcceptedRecords.Clear();
        }

/// <summary>
        /// The typed refusal. The trace still carries the REGISTERED STRING — a code is
        /// permanent once archived traces contain it, so renaming one to match a C# member
        /// would silently reclassify history — but the call site now names the diagnostic
        /// instead of retyping its wire spelling, and the two cannot drift because the
        /// string comes from <see cref="SimDiagnosticCodes"/>.
        /// </summary>
        void RejectCommand(ushort sequence, SimDiagnosticCode code, int delta) =>
            RejectCommand(sequence, SimDiagnosticCodes.ToRegisteredCode(code), delta);

        /// <summary>
        /// The string form, now used ONLY by the three <c>scenario_*</c> harness codes and
        /// <c>simulation_host_unavailable</c> — B1 evidence plumbing rather than §C13 diagnoses.
        ///
        /// <para><c>duplicate_or_out_of_order</c> IS GONE FROM THIS FILE. D-1 is the change that
        /// splits it into <c>command_duplicate</c> and <c>command_stale</c>, which is the exact
        /// condition reason-codes.tsv attaches to its retirement — "retired in the same change
        /// that splits it, never before". Nothing writes the old spelling any more, and
        /// registry.py's `retired` semantics turn any future write of it into a hard error.</para>
        /// </summary>
        void RejectCommand(ushort sequence, string reason) => RejectCommand(sequence, reason, 0);

        void RejectCommand(ushort sequence, string reason, int delta)
        {
            _trace?.RecordEvidence("command_rejected",
                ("cid", OwnerClientId),
                ("seq", sequence),
                ("delta", delta),
                ("reason", reason ?? "unknown"));
        }


// The local IsSequenceNewer / Finite helpers are GONE. The first was one of two
// byte-identical copies of `unchecked((int)(candidate - baseline)) > 0`, correct for uint
// and silently wrong once Sequence narrowed to ushort — replaced by SequenceMath, which
// carries the width in its contract. The second existed because the RPC took floats; the
// quantized wire has no bit pattern that is NaN or infinity, so the check has nothing left
// to reject and SimDiagnosticCode.CommandNonFinite is unreachable from a decoded packet.

/// <summary>Test-harness command source; shipping input continues through PlayerInputRelay.</summary>
/// <summary>Test-harness command source; shipping input continues through PlayerInputRelay.</summary>
        public void SetSyntheticCommand(Vector2 move, bool space, bool ski, bool fire,
                                        float yaw, float pitch, byte scenarioPhase,
                                        byte scenarioClientIndex)
        {
            _syntheticCommand = true;
            _syntheticMove = Vector2.ClampMagnitude(move, 1f);
            _syntheticSpace = space;
            _syntheticSki = ski;
            _syntheticFire = fire;
            _syntheticYaw = Mathf.Repeat(yaw, 360f);
            _syntheticPitch = Mathf.Clamp(pitch, -89f, 89f);
            _syntheticPhase = scenarioPhase;
            _syntheticClientIndex = scenarioClientIndex;
        }

/// <summary>Harness weapon-switch intent. 0 restores the real local intent.</summary>
        public void SetSyntheticWeaponSlot(byte oneBasedSlot) =>
            _syntheticWeaponSlot = oneBasedSlot > PlayerCommand.MaxWeaponSlot ? (byte)0 : oneBasedSlot;

public void ClearSyntheticCommand()
        {
            _syntheticCommand = false;
            _syntheticWeaponSlot = 0;
            _syntheticMove = Vector2.zero;
            _syntheticSpace = false;
            _syntheticSki = false;
            _syntheticFire = false;
            _syntheticPhase = 0;
            _syntheticClientIndex = 0;
        }

public void ConfirmAuthoritativeHitForEvidence(float damage)
        {
            if (!IsServer || damage <= 0f) return;
            uint sequence = _lastServerCommandSequence;
            _trace?.RecordEvidence("b1_target_hit",
                ("cid", OwnerClientId),
                ("client_index", ServerScenarioClientIndex),
                ("seq", sequence),
                ("hits", 1),
                ("damage", damage));
            HitConfirmedRpc(sequence, damage);
        }

        public void ArmScenarioForEvidence(double serverStartTime)
        {
            if (!IsServer || _scenarioStartServerTime.Value >= 0d) return;
            _scenarioStartServerTime.Value = serverStartTime;
            _trace?.RecordEvidence("b1_scenario_armed",
                ("cid", OwnerClientId),
                ("client_index", ServerScenarioClientIndex),
                ("start_server_time", serverStartTime));
        }

        /// <summary>
        /// Matches <c>RespawnManager.respawnDelay</c>, the offline value. The two loops are
        /// deliberately separate — the offline one owns a LOCAL avatar it instantiates and
        /// destroys, this one recycles a NETWORKED one it must not destroy — but the beat
        /// a player waits should not depend on which one they are in.
        /// </summary>
        public const float ServerRespawnDelaySeconds = 3f;

        bool _serverRespawnPending;

        /// <summary>
        /// The death-respawn timer's handle, kept so a MATCH-START respawn can cancel it.
        ///
        /// <para>Without it, a player who died two seconds before the horn would be placed on
        /// a spawn point by <see cref="ServerRespawnForMatchStart"/> and then placed AGAIN a
        /// second into match two by the stale timer — a body that teleports off its own spawn
        /// point for no reason a player could explain.</para>
        /// </summary>
        Coroutine _serverRespawnRoutine;

        /// <summary>
        /// SERVER-OWNED RESPAWN. Spawning for a network role is already the server's job —
        /// <c>GameBootstrap.BeginPlay(spawnLocalPlayer: false)</c> hands it over and NGO
        /// creates the player object — but nothing ever completed the other half, so a
        /// networked player who died stayed dead for the rest of the session (measured
        /// 2026-08-05: alive:false, hp 0, corpse drifting). This is that half.
        ///
        /// <para>It RECYCLES the existing NetworkObject rather than destroying and
        /// respawning one: the object is the player's, owned by their client and created at
        /// connect, so re-placing and healing it costs no despawn/spawn round trip and no
        /// ownership dance. Placement reuses the exact seam <see cref="OnNetworkSpawn"/>
        /// already uses.</para>
        ///
        /// <para>NO WIRE SURFACE. There is no respawn request, no [Rpc], no
        /// NetworkVariable, no message: death is observed server-side, the timer runs
        /// server-side, and the result reaches the owner through the health and transform
        /// replication that already existed. A client cannot ask to respawn, so it cannot
        /// ask early, ask twice, or ask on another player's behalf — the authority question
        /// is answered by there being nothing to authorise.</para>
        /// </summary>
        /// <summary>Server: publish the authoritative value. Write side of the NV.</summary>


        /// <summary>
        /// Client: display the server's answer. Gated on <c>!IsServer</c> so a host — which
        /// is both — never feeds its own authoritative Health back into itself.
        /// </summary>


        void OnServerAvatarDied(Health victim, DamageInfo info)
        {
            if (!IsServer || _serverRespawnPending) return;
            _serverRespawnPending = true;
            _serverRespawnRoutine = StartCoroutine(ServerRespawnRoutine());
        }

        IEnumerator ServerRespawnRoutine()
        {
            yield return new WaitForSeconds(ServerRespawnDelaySeconds);
            _serverRespawnPending = false;
            _serverRespawnRoutine = null;

            // Fail closed rather than half-respawn: if the avatar or its health went away
            // while the timer ran (despawn, scene change), there is nothing to revive, and
            // pretending otherwise would leave a live object carrying dead-player state.
            if (!IsServer || !IsSpawned || _avatar == null || _avatar.health == null)
                yield break;

            ServerPlaceAndRevive();
        }

        /// <summary>
        /// THE AUTHORITATIVE RESPAWN ACT — one body, one place, one revive.
        ///
        /// <para>Extracted from <see cref="ServerRespawnRoutine"/> so the match-start respawn
        /// (<see cref="ServerRespawnForMatchStart"/>) can perform the SAME act rather than a
        /// second spelling of it. The two triggers differ — a death timer, or the horn — and
        /// the act does not; a second copy would drift on the first tuning change and leave
        /// "respawned after dying" and "respawned for match two" subtly different states.</para>
        ///
        /// <para>Callers guarantee <c>IsServer</c>, <c>IsSpawned</c> and a live avatar with
        /// health. No wire surface: placement rides the transform and correction channels,
        /// health rides the baseline, and there is nothing for a client to request.</para>
        /// </summary>
        void ServerPlaceAndRevive()
        {
            if (SpawnPoints.TryPick(_avatar.team, out Vector3 pos, out Quaternion rot))
            {
                transform.SetPositionAndRotation(pos, rot);
                if (_motor != null)
                    _motor.Teleport(pos, Vector3.zero, discardCurrentFrameDelta: true);
            }

            // Re-equip on the same terms as the spawn seam. Slots survive death, but ammo
            // and grenades do not refill themselves, so without this a respawned player
            // comes back holding an empty gun — the same "accepted fire, no projectile"
            // symptom as an unequipped spawn, just delayed by one life. Every offline
            // respawn already re-applies its loadout; this is the networked counterpart.
            // ApplyLoadout refills health too, so it runs BEFORE Repair, which is the call
            // that raises Revived and that presentation listens for.
            _avatar.ApplyLoadout(NetworkSpawnLoadout());

            // Repair, not SetHealth: Repair is the path that raises Revived, and the
            // presentation side (HUD, corpse state, alarm) listens for that. A silent
            // SetHealth would leave a full-health player everything still thinks is dead.
            _avatar.health.Repair(_avatar.health.maxHealth);
            _avatar.ClearExternalInput();
        }

        /// <summary>
        /// MATCH-START RESPAWN, server side. The act <c>MatchWorldReset</c> could not perform
        /// and now asks for through <see cref="IAuthoritativeMatchRespawn"/>.
        ///
        /// <para><b>Immediate, with no death beat.</b> The three-second delay belongs to
        /// dying — it is the corpse-camera pause — and match two starts now. This is the
        /// networked twin of <c>RespawnManager.RespawnLocalPlayer</c>, whose header says the
        /// same thing for the same reason: back at your base, full loadout, no corpse camera.
        /// </para>
        ///
        /// <para><b>It cancels a pending death respawn rather than racing it.</b> A player who
        /// died just before the horn has a timer in flight; left running it fires a second into
        /// match two and moves them off the spawn point this call just gave them.</para>
        ///
        /// <para>Alive or dead makes no difference to the caller: <see cref="ServerPlaceAndRevive"/>
        /// repairs unconditionally, so a corpse comes back and a survivor is simply topped up
        /// — which is what a fresh match means for both of them.</para>
        /// </summary>
        /// <returns>
        /// False when this process is not the authority, the object is not spawned, or the
        /// avatar is gone — a REFUSAL the caller counts as skipped, never a silent success.
        /// </returns>
        public bool ServerRespawnForMatchStart()
        {
            if (!IsServer || !IsSpawned || _avatar == null || _avatar.health == null) return false;

            if (_serverRespawnRoutine != null)
            {
                StopCoroutine(_serverRespawnRoutine);
                _serverRespawnRoutine = null;
            }
            _serverRespawnPending = false;

            ServerPlaceAndRevive();
            return true;
        }

/// <summary>
        /// The loadout a networked spawn gets, decided by the SERVER.
        ///
        /// <para>It is the class default — Medium, Spinfusor/Chaingun/RepairTool,
        /// EnergyPack, 4 grenades, 3 mines — and deliberately NOT
        /// <c>LoadoutStore.Load()</c>: that reads this process's own PlayerPrefs, which on
        /// a dedicated server belongs to nobody and on a listen host would silently arm
        /// every connecting player with the host's personal loadout. A player's CHOSEN
        /// loadout is a wire message that does not exist yet; until it does everyone spawns
        /// with the same known kit and the authority is unambiguous.</para>
        ///
        /// </summary>
        static Loadout NetworkSpawnLoadout() => new Loadout();void OnAuthoritativeWeaponFired(WeaponDefinition definition)
        {
            if (!IsServer) return;
            _trace?.RecordEvidence("b1_shot_fired",
                ("cid", OwnerClientId),
                ("client_index", ServerScenarioClientIndex),
                ("seq", _lastServerCommandSequence),
                ("weapon", definition != null ? definition.name : ""));
        }

[Rpc(SendTo.Owner, Delivery = RpcDelivery.Reliable)]
        void HitConfirmedRpc(uint commandSequence, float damage)
        {
            _trace?.RecordEvidence("hit_confirmed",
                ("seq", commandSequence),
                ("damage", damage));
        }

        /// <summary>
        /// D-3b M4 — THE SERVER SIDE OF §C16's correction channel, built at the one moment the
        /// state it reports is final.
        ///
        /// <para><b>Every field comes from an existing seam and nothing is invented here.</b>
        /// <paramref name="authoritativeTick"/> is the tick the pipeline is building, handed in
        /// by <see cref="OwnerCorrectionSendSystem"/> at <c>SimStage.BuildSnapshots</c>;
        /// <c>MovementState</c> is <c>PlayerMotor.CaptureSimulationState()</c>, the same capture
        /// the rollback seam uses; and the sequence is the one the applier actually applied for
        /// this entity — see below.</para>
        ///
        /// <para><b>THE SEQUENCE SEAM WAS MOVED, AND THE MOVE IS THE POINT.</b> BUNDLE_PLAN
        /// §3.4 named <see cref="_lastServerCommandSequence"/>. That field is the NEWEST
        /// sequence the ingress ACCEPTED, committed at the frame boundary — and with §C2's
        /// four-command redundancy and a future acceptance window it runs AHEAD of the command
        /// this tick applied. The consumer compares the published value against the sequence
        /// the owner recorded FOR THIS TICK
        /// (<c>OwnerPredictionController.Reconcile</c>), so publishing newest-accepted would
        /// report a mismatch on essentially every correction and drive the ladder's rung 3 into
        /// a permanent hard snap. DESIGN §C15 is the binding statement — <i>"the last accepted
        /// command sequence, so the client knows exactly what to replay from"</i> — and "what
        /// to replay from" is a per-tick pairing. <c>PlayerAvatarCommandApplier</c> is the only
        /// site that holds it.</para>
        ///
        /// <para><b>§C11's send-side twin, and it is the reason a listen host is safe.</b> An
        /// avatar this process OWNS gets no correction: a host has authority, §C11 marks it ❌
        /// for prediction, and M1's guard means it carries no <c>IOwnerPredictionPath</c> for a
        /// self-correction to feed. The refusal is here rather than at registration so it is on
        /// the tested path (<c>D3bOwnerCorrectionSendTests.AHostSendsItselfNoCorrection</c>).
        /// It is belt AND braces: were this line absent, the loopback would still find
        /// <c>SandboxSimulationSessionInstaller.PredictionController</c> null on an
        /// authoritative process and <c>OwnerCorrectionIngress.Accept</c> would refuse — but a
        /// host publishing corrections to itself at 60 Hz would still be paying the bandwidth
        /// and writing <c>correction_received</c> for work nothing does.</para>
        ///
        /// <para>Returns <c>false</c>, and publishes nothing, when this process is not the
        /// authority, the object is not spawned, there is no motor to capture, the owner is
        /// this process, or the applier has never served this entity a command. The last is a
        /// real state rather than an error — a freshly spawned avatar before its owner's first
        /// packet — and publishing sequence 0 for it would read as "replay from your first
        /// command", which is a lie the owner would act on.</para>
        /// </summary>
        bool IOwnerCorrectionSource.TryBuildCorrection(
            uint authoritativeTick, out OwnerCorrection correction)
        {
            correction = default;
            if (!IsServer || !IsSpawned) return false;
            if (IsOwner) return false;                     // §C11: a host corrects no self
            if (_motor == null) return false;

            SimulationHostBootstrap bootstrap = SimulationHostBootstrap.Instance;
            PlayerAvatarCommandApplier applier =
                bootstrap != null ? bootstrap.CommandApplier : null;
            if (applier == null) return false;
            if (!applier.TryGetLastAppliedSequence(
                    new EntityId(NetworkObjectId), out ushort sequence))
                return false;

            correction = new OwnerCorrection(
                authoritativeTick, sequence, _motor.CaptureSimulationState());
            return true;
        }

        /// <summary>
        /// One correction, to one owner, over the landed message id 5. The RPC's own
        /// <c>SendTo.Owner</c> attribute is what makes "only the owner receives it" a property
        /// of the declaration rather than of this call — see
        /// <see cref="OwnerCorrectionRpc"/>.
        /// </summary>
        void IOwnerCorrectionSource.SendCorrection(in OwnerCorrection correction) =>
            OwnerCorrectionRpc(new OwnerCorrectionMessage { Correction = correction });

        /// <summary>
        /// §C16's server-to-owner correction channel. D-3a landed the TRANSPORT and the payload;
        /// <b>D-3b M3 turns this body from a recorder into an ENQUEUE, and into nothing more.</b>
        ///
        /// <para><b>IT STILL APPLIES NOTHING.</b> §C16 permits a transport callback exactly three
        /// things — <i>validate, parse, enqueue</i> — and the simulation consumes the result at a
        /// named §C3 tick boundary, which for a correction is <c>accept commands</c> (stage 1).
        /// The parse happened inside <see cref="OwnerCorrectionMessage"/>; the validate-and-enqueue
        /// half is <see cref="OwnerCorrectionIngress.Accept"/>, a facade with no motor to reach.
        /// <c>OwnerPredictionController</c> drains the slot INSIDE its own tick.</para>
        ///
        /// <para><b>The queue is a depth-1 latest-wins slot</b> (ruling OQ-B6): a newer correction
        /// supersedes an unprocessed older one and the supersession is counted on the controller.
        /// Under sustained impairment a Reliable 60 Hz stream would otherwise accumulate.</para>
        ///
        /// <para><b>RELIABLE, per the pre-declared message row</b> (protocol-messages.tsv id 5,
        /// max 192 = 85-byte payload + 48-byte framing allowance, with headroom). Ruling OQ-B2:
        /// D-3b MEASURES retransmission cost under impairment and DEFERS any delivery change —
        /// the delivery column is protocol surface and this bundle pre-declares zero atoms.</para>
        ///
        /// <para><c>correction_received</c> is still written, and it is still a SEPARATE EVENT
        /// from <c>correction_applied</c>: receipt and application are different facts, and a
        /// correction that arrives, supersedes another and is then found to be an echo has been
        /// received and has applied nothing. <c>DecodeCode</c> is read rather than ignored — a
        /// payload that failed to decode never reaches the slot.</para>
        /// </summary>
        [Rpc(SendTo.Owner, Delivery = RpcDelivery.Reliable)]
        void OwnerCorrectionRpc(OwnerCorrectionMessage message)
        {
            if (message.DecodeCode != SimDiagnosticCode.None)
            {
                _trace?.RecordEvidence("correction_received",
                    ("accepted", false),
                    ("code", message.DecodeCode.ToString()),
                    ("validation", message.DecodeValidationCode ?? ""));
                return;
            }

            OwnerCorrectionIngress.Accept(
                in message, SandboxSimulationSessionInstaller.PredictionController);

            _trace?.RecordEvidence("correction_received",
                ("accepted", true),
                ("tick", message.Correction.AuthoritativeTick),
                ("seq", message.Correction.LastAcceptedSequence));
        }

        /// <summary>
        /// Drains the owner-prediction path's two staged trace events and writes them.
        ///
        /// <para><b>Reported from Networking, DECIDED in Runtime</b> — the same split
        /// <see cref="ReportMissingCommands"/> follows, and for the same structural reason:
        /// <c>Tarsiege.Runtime</c> sits below the assembly the NDJSON trace lives in, so the
        /// controller stages and this drains. Both are drains rather than levels, so a rate is a
        /// rate rather than a function of how often anyone looked.</para>
        ///
        /// <para>Called from <see cref="LateUpdate"/>: <c>SimulationHostBootstrap.Update</c> is
        /// what advances the host, so by LateUpdate this frame's ticks have run. A frame can span
        /// several ticks, which is why the correction drain is a loop and not a single take.</para>
        /// </summary>
        /// <summary>
        /// Row 11 (BUNDLE_PLAN §18): the per-frame clock-phase instrument. Owner client only;
        /// silent without a trace, a NetworkTickSystem, or a bound sim session — a zeroed row
        /// would poison the phase reconstruction, so absence is the honest emission.
        /// </summary>
        void RecordClockPhaseSample()
        {
            if (_trace == null) return;
            if (!IsOwner || !IsClient || IsServer) return;
            NetworkManager manager = NetworkManager;
            if (manager == null || manager.NetworkTickSystem == null) return;
            SimulationHostBootstrap bootstrap = SimulationHostBootstrap.Instance;
            if (bootstrap == null) return;

            _trace.RecordEvidence("clock_phase_sample",
                ("sample", _phaseSampleIndex++),
                ("server_time_tick", unchecked((uint)manager.NetworkTickSystem.ServerTime.Tick)),
                ("network_time_tick", unchecked((uint)manager.NetworkTickSystem.LocalTime.Tick)),
                ("sim_tick", bootstrap.CurrentSimTickLow32),
                ("estimator_last", _tickEstimator != null ? _tickEstimator.LastIssuedTick : 0u));
        }

        void ReportOwnerPrediction()
        {
            if (_trace == null) return;
            OwnerPredictionController controller =
                SandboxSimulationSessionInstaller.PredictionController;
            if (controller == null) return;

            while (controller.TryTakeCorrectionReport(
                       out bool blend, out float magnitude, out string reason, out uint tick))
            {
                _trace.RecordEvidence("correction_applied",
                    ("blend", blend),
                    ("magnitude", magnitude),
                    // REGISTERED-STRING-WINS: the spelling is resolved from the diagnostic code
                    // by SimDiagnosticCodes.ToRegisteredCode at the decision site and carried
                    // here, never retyped.
                    ("reason", reason),
                    ("tick", tick));
            }

            if (controller.TryTakeOverflowReport(
                    out int dropped, out uint newestTick, out int unackedTicks))
            {
                _trace.RecordEvidence("prediction_history_overflow",
                    ("dropped", dropped),
                    ("newest_tick", newestTick),
                    ("reason", SimDiagnosticCodes.ToRegisteredCode(
                        SimDiagnosticCode.PredictionHistoryOverflow)),
                    ("unacked_ticks", unackedTicks));
            }

            // Row 11 (BUNDLE_PLAN §18): drain the controller's branch-sample ring — the recon
            // §4.3 instrument, one event per predicted (or replayed) tick.
            while (controller.TryTakeBranchSample(
                       out uint branchTick, out bool attached, out bool replayed))
            {
                _trace.RecordEvidence("prediction_branch_sample",
                    ("tick", branchTick),
                    ("attached", attached),
                    ("replayed", replayed));
            }
        }


[Rpc(SendTo.SpecifiedInParams, Delivery = RpcDelivery.Reliable)]
        void BaselineFullRpc(BaselineFullMessage message, RpcParams rpcParams = default)
        {
            if (message.DecodeCode != SimDiagnosticCode.None)
            {
                RecordBaselineStageTrace(false, true, 0U, message.DecodeCode);
                return;
            }

            EntityBaselineStageResult result =
                SandboxSimulationSessionInstaller.BaselineApplier != null
                    ? SandboxSimulationSessionInstaller.BaselineApplier.StageFull(
                        this, message.Baseline)
                    : EntityBaselineStageResult.Reject(SimDiagnosticCode.BaselineInvalid);
            RecordBaselineStageTrace(
                result.Accepted, true, message.Baseline.AuthoritativeTick, result.Code);
        }

[Rpc(SendTo.SpecifiedInParams, Delivery = RpcDelivery.Unreliable)]
        void StateDeltaRpc(StateDeltaMessage message, RpcParams rpcParams = default)
        {
            if (message.DecodeCode != SimDiagnosticCode.None)
            {
                RecordBaselineStageTrace(false, false, 0U, message.DecodeCode);
                return;
            }

            EntityBaselineStageResult result =
                SandboxSimulationSessionInstaller.BaselineApplier != null
                    ? SandboxSimulationSessionInstaller.BaselineApplier.StageDelta(
                        this, message.Delta, LatestAllowedBaselineTick())
                    : EntityBaselineStageResult.Reject(SimDiagnosticCode.BaselineInvalid);
            RecordBaselineStageTrace(
                result.Accepted, false, message.Delta.AuthoritativeTick, result.Code);
        }

[Rpc(SendTo.Server, Delivery = RpcDelivery.Reliable)]
        void BaselineControlRpc(
            BaselineControlMessage message,
            RpcParams rpcParams = default)
        {
            if (!IsServer || message.DecodeCode != SimDiagnosticCode.None) return;
            BaselineSnapshotSendSystem sender =
                SandboxSimulationSessionInstaller.BaselineSender;
            BaselineRecoveryResult result = sender != null
                ? sender.HandleControl(
                    this,
                    rpcParams.Receive.SenderClientId,
                    message.Control,
                    ServerSimTick())
                : BaselineRecoveryResult.Reject(SimDiagnosticCode.BaselineInvalid);
            if (!result.Accepted)
            {
                _trace?.RecordEvidence(
                    "baseline_rejected",
                    ("full", true),
                    ("tick", message.Control.BaselineTick),
                    ("reason", SimDiagnosticCodes.ToRegisteredCode(result.Code)));
            }
        }

void RecordBaselineStageTrace(
            bool accepted,
            bool full,
            uint tick,
            SimDiagnosticCode code)
        {
            if (accepted)
            {
                _trace?.RecordEvidence(
                    "baseline_received",
                    ("full", full),
                    ("tick", tick));
                return;
            }

            _trace?.RecordEvidence(
                "baseline_rejected",
                ("full", full),
                ("tick", tick),
                ("reason", SimDiagnosticCodes.ToRegisteredCode(code)));
        }


        internal EntityId BaselineEntityId => new EntityId(NetworkObjectId);
        internal uint BaselineGeneration => _baselineGeneration;
        internal PlayerAvatar BaselineAvatar => _avatar;
        internal bool BaselineIsPredictingOwner =>
            IsOwner && IsClient && !IsServer;

        public bool IsBaselineVisibleTo(ulong clientId) =>
            IsServer && IsSpawned && NetworkObject != null &&
            NetworkObject.IsNetworkVisibleTo(clientId);

public bool HasAcknowledgedCurrentBaseline(ulong clientId)
        {
            for (int i = 0; i < _baselineObservers.Length; i++)
            {
                BaselineObserverSlot slot = _baselineObservers[i];
                if (slot == null || !slot.Occupied || slot.ClientId != clientId)
                    continue;
                return IsCurrentBaselineAcknowledgement(
                    slot.LastComponents != null,
                    slot.HasAcknowledgedBaseline,
                    slot.BaselineTick,
                    slot.AcknowledgedBaselineTick);
            }
            return false;
        }

public static bool IsCurrentBaselineAcknowledgement(
            bool fullBaselineWasSent,
            bool acknowledgementWasReceived,
            uint baselineTick,
            uint acknowledgedBaselineTick)
        {
            return fullBaselineWasSent &&
                   acknowledgementWasReceived &&
                   acknowledgedBaselineTick == baselineTick;
        }



        internal void ResetPredictionForBaseline()
        {
            OwnerPredictionController controller =
                SandboxSimulationSessionInstaller.PredictionController;
            if (controller == null || !controller.IsBoundTo(_avatar))
                throw new System.InvalidOperationException(
                    "A full owner baseline arrived without the bound prediction path.");
            controller.ResetForAuthoritativeBaseline();
        }

        /// <summary>
        /// v13. <paramref name="pitchUnits"/> is the SAME quantized value
        /// <see cref="QuantizePitch"/> put on the wire, dequantized through the one shared
        /// constant rather than converted through a second one. Callers that predate v13 pass
        /// nothing and get the pre-v13 flat aim.
        ///
        /// <para>The owner guard on the first line is load-bearing for more than efficiency: the
        /// predicting owner authors its own pitch and sends it, and feeding the server's echo back
        /// into its avatar would close a loop between the command it sends and the command it
        /// builds next. Remote proxies only.</para>
        /// </summary>
        /// <param name="velocity">
        /// The authority's velocity and locomotion flags from the SAME
        /// <c>PlayerMovementState</c> the position came from — see
        /// <c>PlayerAvatar.SetReplicatedBodyMotion</c> for why presentation needs them and why
        /// they cost no protocol. Defaulted, so every pre-existing caller keeps the old
        /// (animation-blind) behaviour.
        /// </param>
        internal void PublishRemoteBaselineSample(
            uint tick,
            SimVec3 position,
            float headingDegrees,
            short pitchUnits = 0,
            SimVec3 velocity = default,
            bool grounded = false,
            bool skiing = false,
            bool jetting = false)
        {
            if (BaselineIsPredictingOwner || IsServer) return;
            if (_remoteSnapshotPresenter == null)
            {
                _remoteSnapshotPresenter =
                    GetComponent<RemoteSnapshotPresenter>() ??
                    gameObject.AddComponent<RemoteSnapshotPresenter>();
            }

            RemoteSnapshotInsertResult result = _remoteSnapshotPresenter.Publish(
                tick, position, headingDegrees,
                pitchUnits * PlayerCommand.PitchDegreesPerUnit,
                velocity, grounded, skiing, jetting);
            if (!result.Accepted)
                throw new System.InvalidOperationException(
                    "A validated remote baseline sample was refused by its buffer.");
        }

        /// <summary>
        /// Client-side fire cue for a weapon this peer does not step. Only the server registers
        /// <c>AvatarGameplaySystem</c>, so <c>PostFire</c>'s flash and audio never run here; the cue
        /// is rebuilt from the weapon component of the baseline that was just applied.
        ///
        /// <para>Unlike <see cref="PublishRemoteBaselineSample"/> this runs for the predicting OWNER
        /// too. Firing is deliberately unpredicted (a client that stepped its own weapon would spawn
        /// a shot on top of the server's), so without this the shooter's own gun is silent. The cue
        /// therefore lands one round trip late for the owner — that is the honest consequence of an
        /// unpredicted weapon, not a defect to paper over with a local guess.</para>
        ///
        /// <para>Fail-soft on purpose. <c>BaselineApplySystem.Apply</c> rolls the whole avatar back
        /// to its previous component payloads if anything inside its <c>try</c> faults, so this is
        /// called deliberately AFTER that block: a cosmetic cue is structurally incapable of
        /// reverting committed state, whatever it does. Every dereference on the cue path is
        /// guarded besides, so the ordinary case is silent rather than merely harmless.</para>
        /// </summary>
        internal void PublishWeaponFireCue(in WeaponControllerState weaponState)
        {
            if (IsServer) return;
            if (_weaponFireCue == null)
            {
                _weaponFireCue =
                    GetComponent<ReplicatedWeaponFireCue>() ??
                    gameObject.AddComponent<ReplicatedWeaponFireCue>();
            }

            _weaponFireCue.Observe(weaponState);
        }

        /// <summary>
        /// Client-side death/revive announcement for a body this peer does not resolve damage
        /// for. Wave 2 gated <c>Health.ApplyDamage</c> on the firing authority, so on a client
        /// the replicated restore is the ONLY thing that writes health — and it writes it
        /// silently, which left every remote death, revive and hit cue dead on this peer.
        /// <c>Health.AnnounceReplicatedTransition</c> carries the full reasoning and the
        /// subscriber audit.
        ///
        /// <para><c>IsServer</c> first, on the same belt-and-braces terms as
        /// <see cref="PublishWeaponFireCue"/>: only non-server player objects register with
        /// the baseline applier, so a host never reaches this — and if a future composition
        /// ever did, the host's own <c>ApplyDamage</c> has already raised these events and a
        /// second raise would double every death.</para>
        ///
        /// <para>Called from <c>BaselineApplySystem.Apply</c> AFTER its try block, for the
        /// same reason the cue is: a rejected apply rolls the avatar back to its previous
        /// component payloads, and a Died/Revived pair straddling that rollback would announce
        /// a kill the authority never sent.</para>
        /// </summary>
        internal void PublishReplicatedHealthTransition(in HealthState previous)
        {
            if (IsServer) return;
            if (_avatar == null || _avatar.health == null) return;

            _avatar.health.AnnounceReplicatedTransition(previous);
        }

internal void RecordBaselineApplied(uint tick, bool full)
        {
            _trace?.RecordEvidence(
                "baseline_applied",
                ("entity", NetworkObjectId),
                ("full", full),
                ("owner", BaselineIsPredictingOwner),
                ("remote_writer", !BaselineIsPredictingOwner &&
                    _remoteSnapshotPresenter != null),
                ("tick", tick));
        }


        internal void SendBaselineControl(
            BaselineControlOperation operation,
            uint generation,
            uint baselineTick)
        {
            if (!IsClient || IsServer || !IsSpawned) return;
            BaselineControlRpc(new BaselineControlMessage
            {
                Control = new BaselineControl
                {
                    Operation = operation,
                    EntityId = NetworkObjectId,
                    Generation = generation,
                    BaselineTick = baselineTick
                }
            });
        }

        internal void PublishBaselineSnapshotTick(uint authoritativeTick)
        {
            if (!IsServer || !IsSpawned || NetworkObject == null) return;
            NetworkManager manager = NetworkManager;
            if (manager == null) return;

            int observerCount = 0;
            var observers = NetworkObject.GetObservers();
            while (observers.MoveNext())
            {
                ulong clientId = observers.Current;
                if (clientId == manager.LocalClientId) continue;
                if (observerCount >= _baselineObserverScratch.Length)
                    throw new System.InvalidOperationException(
                        "The baseline observer scratch table is full.");
                _baselineObserverScratch[observerCount++] = clientId;
                BaselineObserverSlot slot = GetOrCreateBaselineObserver(clientId);
                slot.LastSeenTick = authoritativeTick;
            }

            for (int i = 0; i < _baselineObservers.Length; i++)
            {
                BaselineObserverSlot slot = _baselineObservers[i];
                if (slot.Occupied && slot.LastSeenTick != authoritativeTick)
                    slot.Clear();
            }
            if (observerCount == 0) return;

            _baselineAdapters ??= AvatarStateAdapterSet.Build(gameObject);
            byte[][] components = _baselineAdapters.Registry.CaptureAll();
            if (!TryCaptureBaselineConfiguration(
                    out uint armourId, out uint[] weaponIds, out ulong configSignature))
                throw new System.InvalidOperationException(
                    "The authoritative avatar has no canonical baseline configuration.");

            float heading = Mathf.Repeat(_avatar.YawDegrees, 360f);

            // v13. The SAME quantizer the owner's command used, applied to the value the server
            // wrote from that command (PlayerAvatar.PitchDegrees returns the external pitch while
            // external input is bound), so the pitch that leaves the server is the pitch that
            // arrived — re-quantized through one function, not converted through two.
            short pitchUnits = QuantizePitch(_avatar.PitchDegrees);
            for (int i = 0; i < observerCount; i++)
            {
                ulong clientId = _baselineObserverScratch[i];
                BaselineObserverSlot slot = GetOrCreateBaselineObserver(clientId);
                bool full = slot.ForceFull || slot.LastComponents == null ||
                            slot.ConfigSignature != configSignature;
                if (full)
                {
                    AvatarBaselineFull baseline = BuildFullBaseline(
                        authoritativeTick, armourId, weaponIds, components, heading, pitchUnits);
                    slot.HasAcknowledgedBaseline = false;
                    BaselineFullRpc(
                        new BaselineFullMessage { Baseline = baseline },
                        RpcTarget.Single(clientId, RpcTargetUse.Temp));
                    _trace?.RecordEvidence(
                        "baseline_full_sent",
                        ("cid", clientId),
                        ("entity", NetworkObjectId),
                        ("full", true),
                        ("tick", authoritativeTick));
                    slot.BaselineTick = authoritativeTick;
                    slot.ConfigSignature = configSignature;
                    slot.ForceFull = false;
                    slot.LastComponents = components;
                    slot.LastHeading = heading;
                    slot.LastPitchUnits = pitchUnits;
                    continue;
                }

                byte mask = ChangedComponentMask(slot.LastComponents, components);
                if (!Mathf.Approximately(slot.LastHeading, heading)) mask |= 1;
                // v13. Pitch rides OUTSIDE the component mask, exactly as heading does, so a
                // pitch-only change would otherwise produce mask == 0 and never be sent: a
                // player looking up while standing still would stay frozen at the last elevation
                // every remote peer saw. Integer comparison, not Approximately — the value is
                // already quantized, so "changed" is exact and a re-send is never a rounding
                // artifact.
                if (slot.LastPitchUnits != pitchUnits) mask |= 1;
                if (mask == 0) continue;

                AvatarStateDelta delta = BuildDelta(
                    authoritativeTick,
                    slot.BaselineTick,
                    components,
                    mask,
                    heading,
                    pitchUnits);
                StateDeltaRpc(
                    new StateDeltaMessage { Delta = delta },
                    RpcTarget.Single(clientId, RpcTargetUse.Temp));
                slot.LastComponents = components;
                slot.LastHeading = heading;
                slot.LastPitchUnits = pitchUnits;
            }
        }

        internal void RequestFullBaseline(ulong clientId)
        {
            for (int i = 0; i < _baselineObservers.Length; i++)
            {
                BaselineObserverSlot slot = _baselineObservers[i];
                if (!slot.Occupied || slot.ClientId != clientId) continue;
                slot.ForceFull = true;
                slot.HasAcknowledgedBaseline = false;
                return;
            }
        }

        internal void AcknowledgeBaseline(
            ulong clientId,
            uint generation,
            uint baselineTick)
        {
            for (int i = 0; i < _baselineObservers.Length; i++)
            {
                BaselineObserverSlot slot = _baselineObservers[i];
                if (!slot.Occupied || slot.ClientId != clientId ||
                    generation != _baselineGeneration ||
                    baselineTick != slot.BaselineTick)
                    continue;
                slot.AcknowledgedBaselineTick = baselineTick;
                slot.HasAcknowledgedBaseline = true;
                return;
            }
        }

        uint LatestAllowedBaselineTick()
        {
            NetworkManager manager = NetworkManager;
            if (manager == null || manager.NetworkTickSystem == null)
                return SimulationHostBootstrap.Instance != null
                    ? SimulationHostBootstrap.Instance.CurrentSimTickLow32
                    : 0U;
            return unchecked((uint)manager.NetworkTickSystem.ServerTime.Tick);
        }

        AvatarBaselineFull BuildFullBaseline(
            uint tick,
            uint armourId,
            uint[] weapons,
            byte[][] components,
            float heading,
            short pitchUnits)
        {
            return new AvatarBaselineFull
            {
                EntityId = NetworkObjectId,
                AuthoritativeTick = tick,
                Generation = _baselineGeneration,
                LayoutFingerprint = _baselineAdapters.LayoutFingerprint,
                ArmourManifestContentId = armourId,
                WeaponCount = (byte)weapons.Length,
                Weapon0 = weapons.Length > 0 ? weapons[0] : 0U,
                Weapon1 = weapons.Length > 1 ? weapons[1] : 0U,
                Weapon2 = weapons.Length > 2 ? weapons[2] : 0U,
                Weapon3 = weapons.Length > 3 ? weapons[3] : 0U,
                HeadingDegrees = heading,
                PitchUnits = pitchUnits,
                ComponentMask = 0x7f,
                ComponentPayloads = Flatten(components, 0x7f)
            };
        }

        AvatarStateDelta BuildDelta(
            uint tick,
            uint baselineTick,
            byte[][] components,
            byte mask,
            float heading,
            short pitchUnits)
        {
            byte[] payload = Flatten(components, mask);
            return new AvatarStateDelta
            {
                EntityId = NetworkObjectId,
                AuthoritativeTick = tick,
                Generation = _baselineGeneration,
                BaselineTick = baselineTick,
                LayoutFingerprint = _baselineAdapters.LayoutFingerprint,
                HeadingDegrees = heading,
                PitchUnits = pitchUnits,
                ComponentMask = mask,
                PayloadLength = (ushort)payload.Length,
                ComponentPayloads = payload
            };
        }

        bool TryCaptureBaselineConfiguration(
            out uint armourId,
            out uint[] weaponIds,
            out ulong signature)
        {
            armourId = 0U;
            weaponIds = null;
            signature = 0UL;
            Loadout loadout = _avatar != null ? _avatar.CurrentLoadout : null;
            if (loadout == null ||
                !ContentManifestIds.Armor.TryGetValue(loadout.armor, out armourId) ||
                _weapons == null || _weapons.Slots == null ||
                _weapons.Slots.Count > 4)
                return false;

            weaponIds = new uint[_weapons.Slots.Count];
            unchecked
            {
                signature = 1469598103934665603UL;
                signature = (signature ^ armourId) * 1099511628211UL;
                for (int i = 0; i < weaponIds.Length; i++)
                {
                    WeaponDefinition weapon = _weapons.Slots[i];
                    if (weapon == null ||
                        !WeaponTypeIds.TryFromLegacyWeaponId(
                            weapon.weaponId, out StableContentId stable))
                        return false;
                    weaponIds[i] = stable.Value;
                    signature = (signature ^ stable.Value) * 1099511628211UL;
                }
            }
            return true;
        }

        BaselineObserverSlot GetOrCreateBaselineObserver(ulong clientId)
        {
            for (int i = 0; i < _baselineObservers.Length; i++)
                if (_baselineObservers[i].Occupied &&
                    _baselineObservers[i].ClientId == clientId)
                    return _baselineObservers[i];

            for (int i = 0; i < _baselineObservers.Length; i++)
            {
                if (_baselineObservers[i].Occupied) continue;
                _baselineObservers[i].Occupied = true;
                _baselineObservers[i].ClientId = clientId;
                _baselineObservers[i].ForceFull = true;
                return _baselineObservers[i];
            }
            throw new System.InvalidOperationException(
                "The baseline observer table is full.");
        }

        static byte ChangedComponentMask(byte[][] previous, byte[][] current)
        {
            byte mask = 0;
            for (int component = 0; component < current.Length; component++)
            {
                byte[] left = previous[component];
                byte[] right = current[component];
                if (left.Length != right.Length)
                {
                    mask |= (byte)(1 << component);
                    continue;
                }
                for (int i = 0; i < right.Length; i++)
                {
                    if (left[i] == right[i]) continue;
                    mask |= (byte)(1 << component);
                    break;
                }
            }
            return mask;
        }

        static byte[] Flatten(byte[][] components, byte mask)
        {
            int size = AvatarBaselineComponentLayout.SparsePayloadSize(mask);
            var payload = new byte[size];
            int offset = 0;
            for (int component = 0; component < components.Length; component++)
            {
                if ((mask & (1 << component)) == 0) continue;
                byte[] source = components[component];
                System.Buffer.BlockCopy(source, 0, payload, offset, source.Length);
                offset += source.Length;
            }
            return payload;
        }

        public override void OnNetworkDespawn()
        {
            UnsubscribeSendCadence();
            UnsubscribeActionPulses();
            UnsubscribeReplicatedTeam();

            // T1.4 — the seat is freed on the authority so the balance rule sees the departure.
            // Without it a disconnect leaves the sides permanently uneven, which is exactly the
            // defect the OwnerClientId-parity stopgap had and could not fix.
            if (IsServer) TeamRoster.Release(OwnerClientId);

            if (IsServer && _weapons != null) _weapons.Fired -= OnAuthoritativeWeaponFired;
            if (IsServer && _avatar != null && _avatar.health != null)
                _avatar.health.Died -= OnServerAvatarDied;
            _serverRespawnPending = false;
            // The handle, not the coroutine: OnNetworkDespawn can run while the component is
            // being disabled, when StopCoroutine is a no-op anyway, and the routine already
            // fails closed on !IsSpawned. Leaving a stale handle would make the next
            // ServerRespawnForMatchStart stop a coroutine that has since been recycled.
            _serverRespawnRoutine = null;
            // D-3b M4. Unregistered unconditionally rather than under `IsServer`: the flags a
            // despawn observes are not guaranteed to be the ones the spawn registered under,
            // and an unregister that finds nothing is a no-op by contract. A source left behind
            // is a destroyed component the send system would call into every tick.
            SandboxSimulationSessionInstaller.CorrectionSender?.Unregister(this);
            SandboxSimulationSessionInstaller.BaselineSender?.Unregister(this);
            SandboxSimulationSessionInstaller.BaselineApplier?.Unregister(this);

            // D-3b row 4b — the mirror of the bind, and unconditional for the same reason the
            // unregister above is: the flags a despawn observes are not guaranteed to be the
            // ones the spawn bound under. ReleaseOwner on a controller that never held this
            // avatar is not a no-op, so it is gated on the avatar identity the controller
            // actually holds — otherwise a second player's despawn would unbind the first.
            // Release the one predicting owner binding, if this was that avatar.
            OwnerPredictionController predictionPath =
                SandboxSimulationSessionInstaller.PredictionController;
            if (predictionPath != null && predictionPath.IsBoundTo(_avatar))
                predictionPath.ReleaseOwner();

            SimulationHostBootstrap bootstrap = SimulationHostBootstrap.Instance;
            if (bootstrap != null && bootstrap.IsSessionBound && _avatar != null)
                bootstrap.UnregisterAvatar(_avatar);
            if (IsServer && _avatar != null) _avatar.ClearExternalInput();
            ClearSyntheticCommand();
            _loadDriver = null;
            _loadProfileActiveRecorded = false;
            LocalPlayerContext.Clear(_avatar);
            SetOwnerPresentation(false);
            base.OnNetworkDespawn();
        }


        /// <summary>
        /// A non-authority peer adopts the team the authority sent, instead of guessing one.
        ///
        /// <para><c>Health.team</c> is the only team that crosses the wire (HealthState.Team,
        /// baseline component 3). The avatar's, the targetable's, the weapon controller's and
        /// the missile lock's copies are SimConfig and are not replicated, so without this they
        /// keep whatever the prefab authored — and <c>TeamMarkers</c>, which reads
        /// <c>TargetableEntity.team</c> against <c>PlayerAvatar.team</c>, paints every enemy as
        /// a friend. <c>SetTeam</c> is the existing fan-out and writes the same value back into
        /// <c>Health.team</c>, which is a no-op that cannot re-raise the event.</para>
        ///
        /// <para>Idempotent by construction: the event fires only on an actual change.</para>
        /// </summary>
        void SubscribeReplicatedTeam()
        {
            if (_avatar == null || _avatar.health == null) return;
            _avatar.health.TeamChanged -= OnReplicatedTeamChanged;
            _avatar.health.TeamChanged += OnReplicatedTeamChanged;
        }

        void UnsubscribeReplicatedTeam()
        {
            if (_avatar == null || _avatar.health == null) return;
            _avatar.health.TeamChanged -= OnReplicatedTeamChanged;
        }

        void OnReplicatedTeamChanged(Team team)
        {
            if (_avatar != null) _avatar.SetTeam(team);
        }

        void SetOwnerPresentation(bool enabled)
        {
            _presentationGate?.SetOwnerPresentation(enabled);
        }

        void ConfigureLoadDriver()
        {
            if (!IsOwner || !IsClient || IsServer) return;

            if (!LoadDriverConfig.TryParse(
                    LaunchConfigProvider.Arguments,
                    out LoadDriverConfig config,
                    out string error))
                throw new System.InvalidOperationException(
                    "Invalid E4 load-driver command line: " + error);

            if (!config.Enabled) return;
            if (LaunchConfigProvider.Current.Role != LaunchRole.Client)
                throw new System.InvalidOperationException(
                    "The E4 load driver requires a standalone client role.");

            if (_trace == null)
                throw new System.InvalidOperationException(
                    "The E4 load driver requires a NetworkTraceRecorder for its profile echo.");
            if (_loadProfileActiveRecorded)
                throw new System.InvalidOperationException(
                    "The E4 load profile was configured more than once in one network spawn.");

            _loadDriver = new LoadDriver(
                LoadProfile.ForProfile(config.Profile), config.Seed, _nextCommandSequence);
            _loadCadence.Reset();
            _syntheticClientIndex = config.ClientIndex;
            _syntheticPhase = 0;
            _trace.RecordEvidence("load_profile_active",
                ("profile", config.Profile),
                ("condition", config.Condition),
                ("client_index", config.ClientIndex),
                ("seed", config.Seed));
            _loadProfileActiveRecorded = true;
        }

        /// <summary>
        /// Reads the cadence clock that actually gated this call and hands it to
        /// <see cref="LoadDriverCadence"/>. <c>_tickSubscribed</c> is in the condition on
        /// purpose: Update's fallback arm and the NGO tick handler are mutually exclusive
        /// (Update returns early when subscribed), so the clock that decided WHEN must be the
        /// clock that decides WHICH TICK. Reading LocalTime while the wall clock was driving
        /// is what made a legitimate cadence switch throw out of the send path.
        /// </summary>
        bool TryTakeLoadDriverTick(out uint driverTick)
        {
            NetworkManager manager = NetworkManager;
            bool fromNetworkTick = _tickSubscribed &&
                                   manager != null && manager.NetworkTickSystem != null;
            uint observed = fromNetworkTick
                ? unchecked((uint)manager.NetworkTickSystem.LocalTime.Tick)
                : unchecked(_loadCadence.DriverTick + 1u);
            return _loadCadence.TryAdvance(fromNetworkTick, observed, out driverTick);
        }
    }
}
