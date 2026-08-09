using System.Collections;
using Unity.Netcode;
using Unity.Netcode.Components; // NetworkTransform lives here, not in Unity.Netcode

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
    public sealed class NetworkPlayerOwnership : NetworkBehaviour
    {
        PlayerAvatar _avatar;
        PlayerInputRelay _input;
        PlayerMotor _motor;
        WeaponController _weapons;
        PackController _packs;
        InteractionProbe _interaction;
        CameraModeController _cameraMode;
        CameraDirector _cameraDirector;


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


        public ushort LastSentCommandSequence => _nextCommandSequence;
        public ushort LastServerCommandSequence => _lastServerCommandSequence;

        public byte ServerScenarioClientIndex { get; private set; }

        public double ScenarioStartServerTime => _scenarioStartServerTime.Value;
public byte ServerScenarioPhase { get; private set; }

        NetworkTraceRecorder _trace;

        readonly NetworkVariable<double> _scenarioStartServerTime =
            new NetworkVariable<double>(-1d, NetworkVariableReadPermission.Everyone,
                                        NetworkVariableWritePermission.Server);

        /// <summary>
        /// DEMO SCAFFOLDING — superseded by D-6's baseline/state channel; delete with it
        /// (that deletion is its own version bump, already scheduled).
        ///
        /// <para>The player's CURRENT health, server-write / everyone-read. It exists for
        /// one reason: without it the server could revive a dead player and the owner would
        /// never find out, so a networked death was permanent (measured 2026-08-05). It is a
        /// PRESENTATION FEED per §C6 — the client displays the server's answer and nothing
        /// in the simulation may read it.</para>
        ///
        /// <para>Scope is deliberately one float. <c>maxHealth</c> is NOT replicated (it is
        /// armor content both peers already agree on through the content manifest), which
        /// leaves one accepted residual: an armor change mid-life can briefly scale the
        /// displayed fraction against a stale maximum. Energy is excluded entirely.</para>
        /// </summary>
        readonly NetworkVariable<float> _replicatedHealth =
            new NetworkVariable<float>(0f, NetworkVariableReadPermission.Everyone,
                                       NetworkVariableWritePermission.Server);
NetworkTransform _netTransform;

        static bool s_WarnedOwnerAuthority;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => s_WarnedOwnerAuthority = false;

void Awake()
        {
            _netTransform = GetComponent<NetworkTransform>();
            _avatar = GetComponent<PlayerAvatar>();
            _input = GetComponent<PlayerInputRelay>();
            _motor = GetComponent<PlayerMotor>();
            _weapons = GetComponent<WeaponController>();
            _packs = GetComponent<PackController>();
            _interaction = GetComponent<InteractionProbe>();
            _cameraMode = GetComponent<CameraModeController>();
            _cameraDirector = GetComponentInChildren<CameraDirector>(true);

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
            _trace = FindAnyObjectByType<NetworkTraceRecorder>();

            bool ownsPresentation = IsOwner && IsClient;
            bool simulatesGameplay = IsServer;

            // PHASE 1: movement is OWNER-authoritative (NetworkTransform.AuthorityMode =
            // Owner). If the server also advanced the motor it would drive
            // CharacterController.Move against a transform the interpolator is writing,
            // and the two would fight every frame. Phase 2 flips this back to
            // simulatesGameplay when the server takes the motor.
            bool ownerAuthoritativeMovement =
                _netTransform != null && !_netTransform.IsServerAuthoritative();


bool simulatesMovement = ownerAuthoritativeMovement ? ownsPresentation : simulatesGameplay;

            if (_input != null) _input.enabled = ownsPresentation;
            if (_interaction != null) _interaction.enabled = ownsPresentation;
            if (_cameraMode != null) _cameraMode.enabled = ownsPresentation;
            if (_cameraDirector != null) _cameraDirector.enabled = ownsPresentation;

            // The server retains simulation components. A pure observing client does
            // not advance another player's motor, weapons, or pack state locally.

            if (_motor != null) _motor.enableRenderInterpolation = !IsServer;
if (_motor != null) _motor.enabled = simulatesMovement;

            SubscribeSendCadence();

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
            {
                _avatar.health.Died += OnServerAvatarDied;
                // Seed before subscribing to Changed so a client joining later reads the
                // CURRENT value rather than the constructor's zero — a late joiner seeing a
                // full-health player who is actually nearly dead is the same class of lie
                // this variable exists to end.
                _replicatedHealth.Value = _avatar.health.Current;
                _avatar.health.Changed += OnServerHealthChanged;
            }
            if (!IsServer)
                _replicatedHealth.OnValueChanged += OnReplicatedHealthChanged;
if (_weapons != null) _weapons.enabled = simulatesGameplay;
            if (_packs != null) _packs.enabled = simulatesGameplay;

            SetOwnerPresentation(ownsPresentation);

            // R24: the owning client MIRRORS the server's kit so the HUD, viewmodel and
            // armour tuning stop lying. See MirrorServerLoadoutForPresentation.
            if (ownsPresentation && _avatar != null) MirrorServerLoadoutForPresentation();

            // Placement must happen on whichever side owns the transform, or it does not
            // replicate and the player snaps straight back. Under the default
            // server-authoritative setup that is the server; if the prefab is flipped to
            // owner authority for a bring-up session, it is the owner.
            bool placesSelf = ownerAuthoritativeMovement ? ownsPresentation : IsServer;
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
            }

            WarnIfOwnerAuthoritativeMovement(ownerAuthoritativeMovement);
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
            // THE STAMP. D-1 stamped a free-running 60 Hz counter of the client's own and let the
            // server rebase it once, never correcting afterwards. D-2 stamps an ESTIMATE OF THE
            // SERVER'S TICK with bounded slew, so an authority-side discontinuity becomes a ramp
            // the acceptance window absorbs instead of a step that reads as the client
            // misbehaving. The estimator NEVER revises a stamp it has already issued
            // (C-D2-2): this is the only call site, it runs once per send, and _sendHistory holds
            // the values it returned, not a reference to it.
            _commandTick = NextCommandTick();

            Vector2 move = _syntheticCommand
                ? _syntheticMove
                : (_input != null ? _input.Move : Vector2.zero);
            bool space = _syntheticCommand ? _syntheticSpace : _input != null && _input.SpaceHeld;
            bool ski = _syntheticCommand ? _syntheticSki : _input != null && _input.SkiHeld;
            bool fire = _syntheticCommand ? _syntheticFire : _input != null && _input.FireHeld;
            float yaw = _syntheticCommand
                ? _syntheticYaw
                : (_avatar != null ? _avatar.YawDegrees : transform.eulerAngles.y);
            float pitch = _syntheticCommand
                ? _syntheticPitch
                : (_avatar != null ? _avatar.PitchDegrees : 0f);

            ushort sequence = unchecked(++_nextCommandSequence);

            // WEAPON-SWITCH INTENT, as an ABSOLUTE slot indexed from 1. The owner's local
            // WeaponController is the record of what it has ASKED for: Cycle and SelectSlot are
            // input GESTURES resolved locally, and the resulting absolute slot is what rides the
            // wire. A cycle-shaped intent would be wrong three times out of four under §C2
            // redundancy; an absolute slot is idempotent.
            byte weaponSlot = LocalWeaponSlotIntent();

            var command = new PlayerCommand(
                _commandTick,
                sequence,
                QuantizeAxis(move.x),
                QuantizeAxis(move.y),
                QuantizeYaw(yaw),
                QuantizePitch(pitch),
                (space ? CommandButton.Jet : CommandButton.None) |
                (ski ? CommandButton.Ski : CommandButton.None) |
                (fire ? CommandButton.Fire : CommandButton.None),
                weaponSlot);
            command = ClampMoveMagnitude(command);

            PushSendHistory(command);

            _trace?.RecordEvidence("command_sent",
                ("seq", sequence),
                ("tick", _commandTick),
                ("slot", weaponSlot),
                ("client_index", _syntheticClientIndex),
                ("phase", _syntheticPhase),
                ("move_x", move.x),
                ("move_y", move.y),
                ("space", space),
                ("ski", ski),
                ("fire", fire),
                ("x", transform.position.x),
                ("y", transform.position.y),
                ("z", transform.position.z));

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
                return unchecked(_commandTick + 1u);

            _tickEstimator ??= new ClientTickEstimator(SimulationProtocol.AuthoritativeTickRate);

            double rtt = 0d;
            if (manager.NetworkConfig != null &&
                manager.NetworkConfig.NetworkTransport != null && IsSpawned)
                rtt = manager.NetworkConfig.NetworkTransport
                    .GetCurrentRtt(manager.LocalClientId) / 1000d;

            uint observed = unchecked((uint)manager.NetworkTickSystem.ServerTime.Tick);
            return _tickEstimator.EstimateSendTick(observed, rtt);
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
            if (!_ingress.TryCommit(out byte phase, out byte clientIndex, out ushort newest))
                return;

            _hasServerCommand = true;
            _lastServerCommandSequence = newest;
            ServerScenarioPhase = phase;
            ServerScenarioClientIndex = clientIndex;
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
                ReportIngressCode);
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
        /// <c>command_accepted</c> with its FOURTEEN declared fields, restored. See
        /// <see cref="EnqueueAcceptedCommand"/> for what dropped them and what it cost.
        /// The six-field prefix is byte-order-identical to what D-1 emitted, so archived
        /// traces and new ones stay comparable on the fields they share.
        /// </summary>
        void RecordAcceptedCommand(ushort sequence, int delta)
        {
            if (_trace == null) return;

            if (!_hasStagedCommand || _stagedCommand.Sequence != sequence)
            {
                // A report with no matching enqueue. It is not reachable through Submit's
                // accepted arm, and if it ever becomes reachable the honest record is the one
                // that says nothing about the payload rather than one that names another
                // command's input.
                _trace.RecordEvidence("command_accepted",
                    ("cid", OwnerClientId),
                    ("seq", sequence),
                    ("delta", delta),
                    ("client_index", ServerScenarioClientIndex),
                    ("phase", ServerScenarioPhase));
                return;
            }

            Vector3 position = transform.position;
            _trace.RecordEvidence("command_accepted",
                ("cid", OwnerClientId),
                ("seq", sequence),
                ("delta", delta),
                ("client_index", ServerScenarioClientIndex),
                ("phase", ServerScenarioPhase),
                ("move_x", _stagedCommand.MoveX),
                ("move_y", _stagedCommand.MoveY),
                ("space", _stagedCommand.SpaceHeld),
                ("ski", _stagedCommand.SkiHeld),
                ("fire", _stagedCommand.FireHeld),
                ("x", position.x),
                ("y", position.y),
                ("z", position.z));
            _hasStagedCommand = false;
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
        void OnServerHealthChanged(float current, float max)
        {
            if (!IsServer || !IsSpawned) return;
            _replicatedHealth.Value = current;
        }

        /// <summary>
        /// Client: display the server's answer. Gated on <c>!IsServer</c> so a host — which
        /// is both — never feeds its own authoritative Health back into itself.
        /// </summary>
        void OnReplicatedHealthChanged(float previous, float current)
        {
            if (IsServer || _avatar == null || _avatar.health == null) return;
            _avatar.health.ApplyReplicated(current);
        }

        void OnServerAvatarDied(Health victim, DamageInfo info)
        {
            if (!IsServer || _serverRespawnPending) return;
            _serverRespawnPending = true;
            StartCoroutine(ServerRespawnRoutine());
        }

        IEnumerator ServerRespawnRoutine()
        {
            yield return new WaitForSeconds(ServerRespawnDelaySeconds);
            _serverRespawnPending = false;

            // Fail closed rather than half-respawn: if the avatar or its health went away
            // while the timer ran (despawn, scene change), there is nothing to revive, and
            // pretending otherwise would leave a live object carrying dead-player state.
            if (!IsServer || !IsSpawned || _avatar == null || _avatar.health == null)
                yield break;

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
        /// <para>THE R24 RESIDUAL IS CLOSED AT D-1. It read: "the owning CLIENT's replica still
        /// has an empty <c>WeaponController</c> … the client's HUD and viewmodel have nothing to
        /// show." <see cref="MirrorServerLoadoutForPresentation"/> filled the slot list, and D-1
        /// removed the one-slot truncation that made the list unswitchable, so the owner now has
        /// the full kit locally and its switch intent reaches the server. What remains open is a
        /// DIFFERENT claim, and it is D-6's: the client learns what it ASKED FOR, not what the
        /// server GRANTED.</para>
        /// </summary>
        static Loadout NetworkSpawnLoadout() => new Loadout();

        /// <summary>
        /// R24 SCAFFOLDING — HALF SPENT AT D-1, WITH THE REMAINING TRIGGER NARROWED. The owning
        /// client applies the server's kit locally for PRESENTATION ONLY. It is correct for
        /// exactly one reason: <see cref="NetworkSpawnLoadout"/> is a CONSTANT, so both ends
        /// derive the same kit from the same code with nothing on the wire. **The moment LOADOUT
        /// SELECTION rides the wire, this method and its call site are deleted in that same
        /// change** — a mirror of a value that can differ per player is a lie that looks like a
        /// feature.
        ///
        /// <para>THE TRIGGER WAS A DISJUNCTION AND IS NOW NOT. It read "the moment loadout
        /// selection OR WEAPON-SWITCH INTENT rides the wire". Weapon-switch intent rode the wire
        /// at D-1, and it falsified exactly ONE clause of this method: the one-slot truncation.
        /// It falsified NOTHING ELSE, because a switch is a choice among an ALREADY-FIXED KIT —
        /// <c>SelectSlot</c> and <c>Cycle</c> only index the slot list, and only <c>SetLoadout</c>
        /// (reached solely through <c>PlayerAvatar.ApplyLoadout</c>) can change kit MEMBERSHIP,
        /// which no networked path calls. So the truncation died at D-1 and the derivation did
        /// not, and the surviving trigger names the one event that can still falsify it. Ruling:
        /// R26, <c>docs/proposed/phase-d-pre/CHARTER.md</c>.</para>
        ///
        /// <para>WHAT IT STILL MIRRORS:</para>
        /// <list type="bullet">
        /// <item><b>Armour — the real bug.</b> Without it the client predicts movement with the
        /// prefab's default tuning while the server steps Medium: a live divergence in the one
        /// system the whole project exists for.</item>
        /// <item><b>The FULL kit, no longer truncated.</b> D-1 removed
        /// <c>RemoveRange(1, ...)</c>. With switch intent on the wire the owner asks for slot 2
        /// of a list a truncation had cut to one entry, so the truncation stopped being merely
        /// redundant and became WRONG. The active slot is now driven by the owner's own intent
        /// stream — the same absolute slot it stamps into every command — instead of by removing
        /// the choice.</item>
        /// <item><b>refill: false.</b> No health or energy write — those are replicated, and a
        /// local refill would fight <c>ApplyReplicated</c>. Ammo is never restocked locally
        /// because a locally simulated magazine drifts from the server's within one clip.</item>
        /// <item><b>The client's WeaponController stays DISABLED</b> (<c>_weapons.enabled =
        /// simulatesGameplay</c>). No second firing simulation exists — this fills the slot list
        /// the HUD and viewmodel read, and <c>SelectSlot</c> on a disabled controller is a list
        /// index, not a simulation.</item>
        /// </list>
        ///
        /// <para>THE GAP THIS CANNOT CLOSE, NAMED RATHER THAN LEFT TO BE REDISCOVERED: the client
        /// learns what it ASKED FOR, not what the server GRANTED. A switch refused for ammo,
        /// death or reload state has no return path until authoritative weapon state reaches the
        /// client — which is the baseline/state channel, i.e. <b>D-6</b>.
        /// <c>WeaponControllerState</c> already has a codec; carrying it is that bundle's.</para>
        /// </summary>
        void MirrorServerLoadoutForPresentation()
        {
            _avatar.ApplyLoadout(NetworkSpawnLoadout().Clone(), refill: false);
        }

        void OnAuthoritativeWeaponFired(WeaponDefinition definition)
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
        }









        /// <summary>
        /// PHASE 1 ONLY. Delete together with the owner-authoritative NetworkTransform when
        /// Phase 2 lands. Loud and permanent on purpose: owner authority over position is
        /// acceptable while there is no combat, and unacceptable the moment there is.
        /// </summary>
        void WarnIfOwnerAuthoritativeMovement(bool ownerAuthoritative)
        {
            if (s_WarnedOwnerAuthority || !IsServer || !ownerAuthoritative) return;
            s_WarnedOwnerAuthority = true;
            Debug.LogWarning("[NetworkPlayerOwnership] SCAFFOLDING: player movement is OWNER-"
                + "authoritative — clients are trusted with their own position. This violates "
                + "docs/MULTIPLAYER_DESIGN.md §C15.2 (commands carry input, never displacement) "
                + "and must be replaced by server-authoritative simulation with owner prediction "
                + "before any combat networking ships.", this);
        }

        public override void OnNetworkDespawn()
        {
            UnsubscribeSendCadence();
            if (IsServer && _weapons != null) _weapons.Fired -= OnAuthoritativeWeaponFired;
            if (IsServer && _avatar != null && _avatar.health != null)
            {
                _avatar.health.Died -= OnServerAvatarDied;
                _avatar.health.Changed -= OnServerHealthChanged;
            }
            if (!IsServer)
                _replicatedHealth.OnValueChanged -= OnReplicatedHealthChanged;
            _serverRespawnPending = false;
            SimulationHostBootstrap bootstrap = SimulationHostBootstrap.Instance;
            if (bootstrap != null && bootstrap.IsSessionBound && _avatar != null)
                bootstrap.UnregisterAvatar(_avatar);
            if (IsServer && _avatar != null) _avatar.ClearExternalInput();
            ClearSyntheticCommand();
            LocalPlayerContext.Clear(_avatar);
            SetOwnerPresentation(false);
            base.OnNetworkDespawn();
        }


        void SetOwnerPresentation(bool enabled)
        {
            // The player rig carries no Camera and no AudioListener — those live on the
            // scene's MainCamera (SceneForge). So the two loops below are near no-ops, and
            // the REAL contention is the Cinemachine vcams: PrefabForge gives every player
            // rig an FpsCamera at Priority 20, and a remote player's would steal the single
            // scene CinemachineBrain out from under the local one.
            foreach (Unity.Cinemachine.CinemachineCamera vcam in
                     GetComponentsInChildren<Unity.Cinemachine.CinemachineCamera>(true))
                vcam.enabled = enabled;

            foreach (Camera playerCamera in GetComponentsInChildren<Camera>(true))
                playerCamera.enabled = enabled;

            foreach (AudioListener listener in GetComponentsInChildren<AudioListener>(true))
                listener.enabled = enabled;

            Transform firstPersonRig = FindDeep(transform, "FirstPersonRig") ??
                                       FindDeep(transform, "TerraformerArms_1P");
            if (!enabled && firstPersonRig != null)
            {
                foreach (Renderer renderer in firstPersonRig.GetComponentsInChildren<Renderer>(true))
                    renderer.enabled = false;
            }
        }

        static Transform FindDeep(Transform root, string objectName)
        {
            foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
                if (child.name == objectName) return child;
            return null;
        }
    }
}
