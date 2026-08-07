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
        const double CommandTimeoutSeconds = 0.25d;
        double _nextCommandSendAt;
        uint _nextCommandSequence;
        uint _lastServerCommandSequence;

        bool _serverCommandTimedOut;
        double _lastServerCommandAt;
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


        public uint LastSentCommandSequence => _nextCommandSequence;
        public uint LastServerCommandSequence => _lastServerCommandSequence;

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

void Update()
        {
            if (!IsSpawned) return;

            double now = Time.realtimeSinceStartupAsDouble;
            if (IsServer && _hasServerCommand && !_serverCommandTimedOut &&
                now - _lastServerCommandAt > CommandTimeoutSeconds)
            {
                _serverCommandTimedOut = true;
                TryEnqueueSimulationCommand(
                    _lastServerCommandSequence,
                    0f,
                    0f,
                    false,
                    false,
                    false,
                    transform.eulerAngles.y,
                    0f);
                _trace?.RecordEvidence("command_timeout",
                    ("cid", OwnerClientId),
                    ("seq", _lastServerCommandSequence),
                    ("age_ms", (now - _lastServerCommandAt) * 1000d));
            }

            if (!IsOwner || !IsClient || IsServer) return;
            if (now < _nextCommandSendAt) return;
            _nextCommandSendAt = now + CommandSendInterval;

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

            uint sequence = ++_nextCommandSequence;
            _trace?.RecordEvidence("command_sent",
                ("seq", sequence),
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
            SubmitInputRpc(sequence, move.x, move.y, space, ski, fire,
                           yaw, pitch, _syntheticPhase, _syntheticClientIndex);
        }

[Rpc(SendTo.Server, Delivery = RpcDelivery.Unreliable)]
        void SubmitInputRpc(
            uint sequence,
            float moveX,
            float moveY,
            bool space,
            bool ski,
            bool fire,
            float yaw,
            float pitch,
            byte scenarioPhase,
            byte scenarioClientIndex,
            RpcParams rpcParams = default)
        {
            if (!IsServer) return;
            if (rpcParams.Receive.SenderClientId != OwnerClientId)
            {
                RejectCommand(sequence, SimDiagnosticCode.CommandSenderMismatch);
                return;
            }
            if (_hasServerCommand && !IsSequenceNewer(sequence, _lastServerCommandSequence))
            {
                RejectCommand(sequence, "duplicate_or_out_of_order");
                return;
            }
            if (!Finite(moveX) || !Finite(moveY) || !Finite(yaw) || !Finite(pitch))
            {
                RejectCommand(sequence, SimDiagnosticCode.CommandNonFinite);
                return;
            }
            if (Mathf.Abs(moveX) > 1f || Mathf.Abs(moveY) > 1f ||
                moveX * moveX + moveY * moveY > 1.0001f ||
                pitch < -89f || pitch > 89f)
            {
                RejectCommand(sequence, SimDiagnosticCode.CommandRangeInvalid);
                return;
            }
            if (scenarioPhase > B1ScenarioCoordinator.CompletePhase ||
                (scenarioPhase > 0 && scenarioClientIndex != 1 && scenarioClientIndex != 2))
            {
                RejectCommand(sequence, "scenario_metadata");
                return;
            }
            if (ServerScenarioClientIndex != 0 &&
                scenarioClientIndex != ServerScenarioClientIndex)
            {
                RejectCommand(sequence, "scenario_client_changed");
                return;
            }
            if (ServerScenarioClientIndex != 0 &&
                !B1ScenarioTimeline.IsMonotonicPhase(ServerScenarioPhase, scenarioPhase))
            {
                RejectCommand(sequence, "scenario_phase_regression");
                return;
            }

            Vector2 move = new Vector2(moveX, moveY);
            float safeYaw = Mathf.Repeat(yaw, 360f);
            if (!TryEnqueueSimulationCommand(
                    sequence,
                    move.x,
                    move.y,
                    space,
                    ski,
                    fire,
                    safeYaw,
                    pitch))
                return;

            _hasServerCommand = true;
            _serverCommandTimedOut = false;
            _lastServerCommandAt = Time.realtimeSinceStartupAsDouble;
            _lastServerCommandSequence = sequence;
            ServerScenarioPhase = scenarioPhase;
            ServerScenarioClientIndex = scenarioClientIndex;
            _trace?.RecordEvidence("command_accepted",
                ("cid", OwnerClientId),
                ("seq", sequence),
                ("client_index", scenarioClientIndex),
                ("phase", scenarioPhase),
                ("move_x", move.x),
                ("move_y", move.y),
                ("space", space),
                ("ski", ski),
                ("fire", fire),
                ("x", transform.position.x),
                ("y", transform.position.y),
                ("z", transform.position.z));
        }

        bool TryEnqueueSimulationCommand(
            uint sequence,
            float moveX,
            float moveY,
            bool space,
            bool ski,
            bool fire,
            float yaw,
            float pitch)
        {
            SimulationHostBootstrap bootstrap = SimulationHostBootstrap.Instance;
            if (bootstrap == null || !bootstrap.IsSessionBound)
            {
                RejectCommand(sequence, "simulation_host_unavailable");
                return false;
            }

            var command = new SimPlayerCommand(
                new EntityId(NetworkObjectId),
                sequence,
                moveX,
                moveY,
                yaw,
                pitch,
                space,
                ski,
                fire);
            SimCommandEnqueueResult result = bootstrap.EnqueueCommand(command);
            if (!result.Accepted)
            {
                RejectCommand(sequence, result.Code);
                return false;
            }

            if (result.DroppedOldest)
                _trace?.RecordEvidence(
                    "command_queue_overflow",
                    ("cid", OwnerClientId),
                    ("seq", sequence),
                    ("reason", SimCommandQueue.CodeCapacityOverflow));
            return true;
        }

/// <summary>
        /// The typed refusal. The trace still carries the REGISTERED STRING — a code is
        /// permanent once archived traces contain it, so renaming one to match a C# member
        /// would silently reclassify history — but the call site now names the diagnostic
        /// instead of retyping its wire spelling, and the two cannot drift because the
        /// string comes from <see cref="SimDiagnosticCodes"/>.
        /// </summary>
        void RejectCommand(uint sequence, SimDiagnosticCode code) =>
            RejectCommand(sequence, SimDiagnosticCodes.ToRegisteredCode(code));

        /// <summary>
        /// The string form, still used by the refusals whose registered code has no
        /// <see cref="SimDiagnosticCode"/> member: <c>duplicate_or_out_of_order</c>, which is
        /// retired by the same change that splits it into CommandDuplicate/CommandStale and
        /// must not be retired one bundle early, and the three <c>scenario_*</c> harness
        /// codes, which are B1 evidence plumbing rather than §C13 diagnoses.
        /// </summary>
        void RejectCommand(uint sequence, string reason)
        {
            _trace?.RecordEvidence("command_rejected",
                ("cid", OwnerClientId),
                ("seq", sequence),
                ("reason", reason ?? "unknown"));
        }


static bool IsSequenceNewer(uint candidate, uint baseline) =>
            unchecked((int)(candidate - baseline)) > 0;

static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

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

public void ClearSyntheticCommand()
        {
            _syntheticCommand = false;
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
        /// <para>KNOWN RESIDUAL, reported not fixed: the owning CLIENT's replica still has
        /// an empty <c>WeaponController</c>, because its copy is disabled
        /// (<c>_weapons.enabled = simulatesGameplay</c>) and nothing replicates the slot
        /// list. Shooting works — the server decides it — but the client's HUD and
        /// viewmodel have nothing to show. Closing that is presentation replication and
        /// wire movement, which this fix is explicitly not.</para>
        /// </summary>
        static Loadout NetworkSpawnLoadout() => new Loadout();

        /// <summary>
        /// R24 — SCAFFOLDING, WITH ITS DELETION TRIGGER NAMED. The owning client applies the
        /// server's kit locally for PRESENTATION ONLY. It is correct for exactly one reason:
        /// <see cref="NetworkSpawnLoadout"/> is a CONSTANT, so both ends derive the same kit
        /// from the same code with nothing on the wire. **The moment loadout selection or
        /// weapon-switch intent rides the wire, this method and its call site are deleted in
        /// that same change** — a mirror of a value that can differ per player is a lie that
        /// looks like a feature.
        ///
        /// <para>WHAT IT MIRRORS, and what it deliberately does not:</para>
        /// <list type="bullet">
        /// <item><b>Armour — the real bug.</b> Until now the client predicted movement with
        /// the prefab's default tuning while the server stepped Medium. That is a live
        /// divergence in the one system the whole project exists for, and this closes
        /// it.</item>
        /// <item><b>One weapon slot, not three.</b> The server fires slot 0; the client is
        /// given slot 0 and nothing else. R24 asked for a greyed three-slot list, and a
        /// one-entry list reaches the same honesty with no HUD work and a stronger property:
        /// there is no switch to render, so <c>SelectSlot</c>/<c>Cycle</c> become no-ops by
        /// arithmetic (both early-return on a single slot) rather than by a flag someone can
        /// forget. Recorded as a deviation, not slipped in.</item>
        /// <item><b>refill: false.</b> No health or energy write — those are replicated, and
        /// a local refill would fight <c>ApplyReplicated</c>. Grenade and mine counts are set
        /// once and shown static; ammo is never restocked locally because a locally simulated
        /// magazine drifts from the server's within one clip.</item>
        /// <item><b>The client's WeaponController stays DISABLED</b> (<c>_weapons.enabled =
        /// simulatesGameplay</c>, set above). No second firing simulation exists — this only
        /// fills the slot list the HUD and viewmodel read.</item>
        /// </list>
        /// </summary>
        void MirrorServerLoadoutForPresentation()
        {
            Loadout server = NetworkSpawnLoadout();
            var mirror = server.Clone();
            if (mirror.weapons.Count > 1) mirror.weapons.RemoveRange(1, mirror.weapons.Count - 1);
            _avatar.ApplyLoadout(mirror, refill: false);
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
