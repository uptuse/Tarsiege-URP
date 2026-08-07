using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace Tarsiege.Networking
{
    /// <summary>
    /// Deterministic Phase B1 load driver. It is installed only by -b1Scenario=course-combat,
    /// drives the normal intent RPC on two standalone clients, and owns no shipping gameplay.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class B1ScenarioCoordinator : MonoBehaviour
    {
        public const string ScenarioName = "course-combat";
        public const byte WarmupPhase = B1ScenarioTimeline.WarmupPhase;
        public const byte CoursePhase = B1ScenarioTimeline.CoursePhase;
        public const byte CombatPhase = B1ScenarioTimeline.CombatPhase;
        public const byte CompletePhase = B1ScenarioTimeline.CompletePhase;

        const double WarmupSeconds = B1ScenarioTimeline.WarmupSeconds;
        const double CourseEndSeconds = B1ScenarioTimeline.CourseEndSeconds;
        const double CombatEndSeconds = B1ScenarioTimeline.CombatEndSeconds;
        const float CourseYaw = 41.18593f;
        const double SampleInterval = 1d / NetworkSessionController.AuthoritativeTickRate;
        const double DiscoveryInterval = 0.25d;
        const double StartLeadSeconds = 2d;
        const int ExpectedClients = 2;

        readonly Dictionary<ulong, byte> _serverPhases = new Dictionary<ulong, byte>();
        readonly B1ScenarioTimeline _timeline = new B1ScenarioTimeline();

        
        
        readonly Dictionary<int, Health> _targetsByIndex = new Dictionary<int, Health>();
readonly Dictionary<ulong, NetworkPlayerOwnership> _serverPlayers =
            new Dictionary<ulong, NetworkPlayerOwnership>();
readonly HashSet<Health> _boundTargets = new HashSet<Health>();

        NetworkManager _manager;
        NetworkTraceRecorder _trace;
        NetworkPlayerOwnership _owner;
        B1Config _config;
        double _startedAt = -1d;
        double _nextSampleAt;
        byte _clientPhase = byte.MaxValue;
        
        bool _runStarted;
        bool _readyRecorded;
        bool _lastFire;
        byte _lastWeaponSlot;
        bool _serverArmed;
        bool _scenarioPlayerCollisionsDisabled;

        
        bool _traceConfigured;
bool _tickSubscribed;
        
        double _completionObservedAt = -1d;
double _nextDiscoveryAt;
bool _completed;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install()
        {
            B1Config config = B1Config.Parse(LaunchConfigProvider.Arguments);
            if (!config.Enabled) return;

            NetworkSessionController session = FindAnyObjectByType<NetworkSessionController>();
            if (session == null)
            {
                Debug.LogError("[B1] Scenario requested without NetworkSessionController.");
                if (Application.isBatchMode) Application.Quit(4);
                return;
            }

            if (session.GetComponent<B1ScenarioCoordinator>() == null)
                session.gameObject.AddComponent<B1ScenarioCoordinator>();
        }

void Awake()
        {
            _config = B1Config.Parse(LaunchConfigProvider.Arguments);
            _manager = GetComponent<NetworkManager>();
            _trace = GetComponent<NetworkTraceRecorder>();
        }

void Update()
        {
            if (!_config.Enabled || _manager == null || !_manager.IsListening) return;
            
            if (_manager.IsServer && !_traceConfigured && _trace != null)
            {
                _trace.ConfigureExpectedRemoteClients(ExpectedClients);
                _traceConfigured = true;
            }
if (_trace == null) _trace = GetComponent<NetworkTraceRecorder>();

            if (_manager.IsServer)
            {
                TrySubscribeTick();
                DriveServer();
            }
            if (_manager.IsClient && !_manager.IsServer) DriveClient();
        }

void DriveClient()
        {
            if (_completed)
            {
                if (_completionObservedAt >= 0d &&
                    Time.realtimeSinceStartupAsDouble - _completionObservedAt >= 1d)
                    Application.Quit(0);
                return;
            }
            if (_owner == null)
            {
                NetworkPlayerOwnership[] players =
                    FindObjectsByType<NetworkPlayerOwnership>(FindObjectsInactive.Exclude,
                                                              FindObjectsSortMode.None);
                for (int i = 0; i < players.Length; i++)
                {
                    if (players[i] == null || !players[i].IsSpawned || !players[i].IsOwner)
                        continue;
                    _owner = players[i];
                    _nextSampleAt = Time.realtimeSinceStartupAsDouble;
                    break;
                }
                if (_owner == null) return;
            }

            if (!_readyRecorded)
            {
                _readyRecorded = true;
                _trace?.RecordEvidence("b1_client_ready",
                    ("client_index", _config.ClientIndex),
                    ("scenario", ScenarioName));
            }

            double start = _owner.ScenarioStartServerTime;
            if (start < 0d)
            {
                _owner.SetSyntheticCommand(Vector2.zero, false, false, false, 0f, 0f,
                                           WarmupPhase, (byte)_config.ClientIndex);
                return;
            }

            if (!_timeline.TryAdvance(start, _manager.ServerTime.Time, out double elapsed))
            {
                _owner.SetSyntheticCommand(Vector2.zero, false, false, false, 0f, 0f,
                                           WarmupPhase, (byte)_config.ClientIndex);
                return;
            }

            if (!_runStarted)
            {
                _runStarted = true;
                _startedAt = start;
                _trace?.RecordEvidence("b1_run_start",
                    ("client_index", _config.ClientIndex),
                    ("scenario", ScenarioName),
                    ("start_server_time", start));
            }

            byte phase = _timeline.Phase;
            if (phase != _clientPhase) OnClientPhaseChanged(phase, elapsed);

            Vector2 move = Vector2.zero;
            bool space = false;
            bool ski = false;
            bool fire = false;
            float yaw = phase == CoursePhase ? CourseYaw : 0f;
            float pitch = 0f;

            if (phase == CoursePhase)
            {
                double t = elapsed - WarmupSeconds;
                float mirror = _config.ClientIndex == 2 ? -1f : 1f;
                move = Vector2.up;
                if (t >= 4d && t < 9d) space = true;
                if (t >= 9d) ski = true;
                if (t >= 13d && t < 18d) move = new Vector2(0.45f * mirror, 1f);
                if (t >= 18d && t < 23d) move = new Vector2(-0.45f * mirror, 1f);
                move = Vector2.ClampMagnitude(move, 1f);
            }
            else if (phase == CombatPhase)
            {
                double combatTime = elapsed - CourseEndSeconds;
                fire = combatTime % 1d < 0.75d;
                if (fire && !_lastFire)
                    _trace?.RecordEvidence("b1_shot_window_start",
                        ("client_index", _config.ClientIndex),
                        ("window", Mathf.FloorToInt((float)combatTime)),
                        ("elapsed", elapsed));
                else if (!fire && _lastFire)
                    _trace?.RecordEvidence("b1_shot_window_end",
                        ("client_index", _config.ClientIndex),
                        ("elapsed", elapsed));
            }
            _lastFire = fire;

            // D-1 EVIDENCE: drive a real weapon-switch INTENT across the combat phase so the
            // two-process run can prove the round trip — the client asks for a slot, and the
            // server's own b1_shot_fired record names the weapon it actually fired. The kit is
            // three, so this walks 1 -> 2 -> 3 on a 4-second cycle. It feeds the same wire
            // field a human switch would; there is no evidence-only path.
            if (phase == CombatPhase)
            {
                byte slot = (byte)(1 + (((int)(elapsed - CourseEndSeconds) / 4) % 3));
                if (slot != _lastWeaponSlot)
                {
                    _lastWeaponSlot = slot;
                    _owner.SetSyntheticWeaponSlot(slot);
                    _trace?.RecordEvidence("b1_switch_intent",
                        ("client_index", _config.ClientIndex),
                        ("slot", slot),
                        ("elapsed", elapsed));
                }
            }

            _owner.SetSyntheticCommand(move, space, ski, fire, yaw, pitch, phase,
                                       (byte)_config.ClientIndex);

            double realtime = Time.realtimeSinceStartupAsDouble;
            if (realtime >= _nextSampleAt)
            {
                _nextSampleAt = realtime + SampleInterval;
                Vector3 p = _owner.transform.position;
                _trace?.RecordEvidence("b1_client_observation",
                    ("client_index", _config.ClientIndex),
                    ("phase", phase),
                    ("seq", _owner.LastSentCommandSequence),
                    ("server_time", _manager.ServerTime.Time),
                    ("x", p.x), ("y", p.y), ("z", p.z));
            }

            if (phase != CompletePhase) return;
            
            _completionObservedAt = Time.realtimeSinceStartupAsDouble;
_completed = true;
            _trace?.RecordEvidence("b1_run_complete",
                ("client_index", _config.ClientIndex),
                ("elapsed", elapsed));
        }

        void OnClientPhaseChanged(byte phase, double elapsed)
        {
            if (_clientPhase == CoursePhase)
                _trace?.RecordEvidence("b1_task_end", ("task", "course"), ("elapsed", elapsed));
            else if (_clientPhase == CombatPhase)
                _trace?.RecordEvidence("b1_task_end", ("task", "combat"), ("elapsed", elapsed));

            _clientPhase = phase;
            if (phase == CoursePhase)
                _trace?.RecordEvidence("b1_task_start", ("task", "course"), ("elapsed", elapsed));
            else if (phase == CombatPhase)
                _trace?.RecordEvidence("b1_task_start", ("task", "combat"), ("elapsed", elapsed));
        }

void DriveServer()
        {
            double realtime = Time.realtimeSinceStartupAsDouble;
            if (realtime >= _nextDiscoveryAt)
            {
                _nextDiscoveryAt = realtime + DiscoveryInterval;
                DiscoverServerPlayers();
                BindTargets();
                SampleCombatLineOfSight();
            }

            // OUTSIDE the 0.25 s discovery beat, deliberately: every frame a shooter stands on an
            // unverified lane is a frame it may be firing down one.
            AdvanceLaneVerification();

            if (!_serverArmed)
            {
                NetworkPlayerOwnership first = null;
                NetworkPlayerOwnership second = null;
                foreach (NetworkPlayerOwnership player in _serverPlayers.Values)
                {
                    if (player.ServerScenarioClientIndex == 1) first = player;
                    else if (player.ServerScenarioClientIndex == 2) second = player;
                }

                if (first != null && second != null && _serverPlayers.Count == ExpectedClients)
                {
                    DisableScenarioPlayerCollisions(first, second);

                    double start = _manager.ServerTime.Time + StartLeadSeconds;
                    first.ArmScenarioForEvidence(start);
                    second.ArmScenarioForEvidence(start);
                    _serverArmed = true;
                    _trace?.RecordEvidence("b1_server_barrier_released",
                        ("expected_clients", ExpectedClients),
                        ("connected_clients", _serverPlayers.Count),
                        ("start_server_time", start));
                }
            }

            foreach (NetworkPlayerOwnership player in _serverPlayers.Values)
            {
                if (player == null || !player.IsSpawned || !player.IsServer) continue;
                byte phase = player.ServerScenarioPhase;
                if (_serverPhases.TryGetValue(player.OwnerClientId, out byte previous))
                {
                    if (previous == phase) continue;
                    if (!B1ScenarioTimeline.IsMonotonicPhase(previous, phase))
                    {
                        _trace?.RecordEvidence("b1_phase_regression_rejected",
                            ("cid", player.OwnerClientId),
                            ("client_index", player.ServerScenarioClientIndex),
                            ("committed_phase", previous),
                            ("candidate_phase", phase));
                        continue;
                    }
                }

                _serverPhases[player.OwnerClientId] = phase;
                if (phase == CoursePhase) SetupCourse(player);
                
                else if (phase == CompletePhase) _trace?.MarkRemoteClientCompleted(player.OwnerClientId);
else if (phase == CombatPhase) SetupCombat(player);
                _trace?.RecordEvidence("b1_server_phase",
                    ("cid", player.OwnerClientId),
                    ("client_index", player.ServerScenarioClientIndex),
                    ("phase", phase));
            }
        }

void OnDisable()
        {
            if (_tickSubscribed && _manager != null && _manager.NetworkTickSystem != null)
                _manager.NetworkTickSystem.Tick -= OnServerTick;
            _tickSubscribed = false;
            foreach (Health target in _boundTargets)
                if (target != null) target.Damaged -= OnDummyDamaged;
            _boundTargets.Clear();
        }


void OnServerTick()
        {
            if (!_manager.IsServer || !_serverArmed) return;
            foreach (NetworkPlayerOwnership player in _serverPlayers.Values)
            {
                if (player == null || !player.IsSpawned) continue;

                // An unreliable command can announce a new phase immediately before this
                // tick, while DriveServer has not yet applied its setup teleport. Sample
                // only phases the server has committed so setup never appears as gameplay
                // discontinuity and evidence ordering is independent of callback order.
                byte announcedPhase = player.ServerScenarioPhase;
                if (!_serverPhases.TryGetValue(player.OwnerClientId, out byte committedPhase) ||
                    committedPhase != announcedPhase)
                    continue;

                PlayerMotor motor = player.GetComponent<PlayerMotor>();
                if (motor == null) continue;
                Vector3 p = motor.SimulationPosition;
                Vector3 v = motor.Velocity;
                _trace?.RecordEvidence("b1_authoritative_sample",
                    ("cid", player.OwnerClientId),
                    ("client_index", player.ServerScenarioClientIndex),
                    ("phase", committedPhase),
                    ("seq", player.LastServerCommandSequence),
                    ("tick", _manager.ServerTime.Tick),
                    ("server_time", _manager.ServerTime.Time),
                    ("scenario_elapsed", Math.Max(0d,
                        _manager.ServerTime.Time - player.ScenarioStartServerTime)),

                    ("x", p.x), ("y", p.y), ("z", p.z),
                    ("vx", v.x), ("vy", v.y), ("vz", v.z),
                    ("speed", motor.Speed),
                    ("attached", motor.Attached));
            }
        }


void TrySubscribeTick()
        {
            if (_tickSubscribed || _manager == null || !_manager.IsListening ||
                _manager.NetworkTickSystem == null)
                return;
            _manager.NetworkTickSystem.Tick += OnServerTick;
            _tickSubscribed = true;
        }


void DiscoverServerPlayers()
        {
            _serverPlayers.Clear();
            NetworkPlayerOwnership[] players =
                FindObjectsByType<NetworkPlayerOwnership>(FindObjectsInactive.Exclude,
                                                          FindObjectsSortMode.None);
            for (int i = 0; i < players.Length; i++)
            {
                NetworkPlayerOwnership player = players[i];
                if (player == null || !player.IsSpawned || !player.IsServer ||
                    player.OwnerClientId == NetworkManager.ServerClientId)
                    continue;
                _serverPlayers[player.OwnerClientId] = player;
            }
        }


void SetupCourse(NetworkPlayerOwnership player)
        {
            const float gateX = 1208.77576f;
            const float gateZ = 1352.88647f;
            int clientIndex = ClientIndexFor(player);
            PlayerMotor motor = player != null ? player.GetComponent<PlayerMotor>() : null;
            if ((clientIndex != 1 && clientIndex != 2) || motor == null)
            {
                FailEvidenceRun("course_player_components", player);
                return;
            }

            Quaternion rotation = Quaternion.Euler(0f, CourseYaw, 0f);
            Vector3 forward = rotation * Vector3.forward;
            Vector3 right = rotation * Vector3.right;
            float lane = clientIndex == 2 ? 4f : -4f;
            Vector3 position = new Vector3(gateX, 0f, gateZ) - forward * 30f + right * lane;
            if (!TrySampleGround(position, out float ground))
            {
                FailEvidenceRun("course_terrain_missing", player);
                return;
            }

            position.y = ground + 1f;
            motor.Teleport(position, Vector3.zero);
            player.transform.rotation = rotation;
            _trace?.RecordEvidence("b1_course_setup",
                ("cid", player.OwnerClientId), ("client_index", clientIndex),
                ("x", position.x), ("y", position.y), ("z", position.z),
                ("yaw", CourseYaw));
        }

void SetupCombat(NetworkPlayerOwnership player)
        {
            int clientIndex = ClientIndexFor(player);
            if (clientIndex != 1 && clientIndex != 2 ||
                !_targetsByIndex.TryGetValue(clientIndex, out Health target) || target == null)
            {
                FailEvidenceRun("combat_target_missing", player);
                return;
            }

            PlayerMotor motor = player.GetComponent<PlayerMotor>();
            PlayerAvatar avatar = player.GetComponent<PlayerAvatar>();
            if (motor == null || avatar == null || avatar.weapons == null)
            {
                FailEvidenceRun("combat_player_components", player);
                return;
            }

            avatar.ApplyLoadout(new Loadout());
            if (avatar.weapons.Slots.Count <= 1)
            {
                FailEvidenceRun("combat_loadout_missing_chaingun", player);
                return;
            }
            avatar.weapons.SelectSlot(1);
            if (avatar.weapons.Current is not HitscanWeaponDef)
            {
                FailEvidenceRun("combat_weapon_selection_failed", player);
                return;
            }
            avatar.weapons.SetDeterministicSpreadOverrideForTests(0f);

            Vector3 targetPosition = target.transform.position + Vector3.up;
            avatar.weapons.SetDeterministicAimPointForTests(targetPosition);

            // PLACE, THEN VERIFY AFTER THE BODY SETTLES. b1_combat_setup is emitted by
            // AdvanceLaneVerification once the lane is confirmed from the settled pose — never
            // here — so the record says where the shooter ACTUALLY stood, and stays exactly one
            // per client (the integrity check counts it).
            var pending = new PendingLane
            {
                Player = player, Motor = motor, Avatar = avatar, Target = target,
                ClientIndex = clientIndex, AimPoint = targetPosition, Bearing = 0,
            };
            if (!TryPlaceAtBearing(pending, 0, out pending.Placed))
            {
                FailEvidenceRun("combat_terrain_missing", player);
                return;
            }
            pending.LastPosition = player.transform.position;
            _pendingLanes[player.OwnerClientId] = pending;
        }

        /// <summary>
        /// ATTEMPT 3, AND THE ONE THE MEASUREMENT ASKED FOR. Attempts 1 and 2 both probed the
        /// lane at teleport time and both reported CLEAR while client 1 went on to land 0 of 48:
        /// between the teleport and the first shot the muzzle moves −0.46 m in Y <b>and
        /// +0.22/+0.25 m in X/Z</b> (measured, <c>Artifacts/d25b-verify</c>), and it is the
        /// lateral drift — not the drop, which a vertical band already covered — that brings
        /// <c>Wall_7</c>'s edge into the lane. No probe taken before the body settles is sound.
        ///
        /// <para><b>SETTLED IS ASSERTED, NOT WAITED OUT.</b> A frame-count guess is the same
        /// class of error as the height guess: it happens to work on this rig at this frame rate.
        /// The body counts as settled only when its own velocity is under
        /// <see cref="SettleSpeed"/> AND it has moved less than <see cref="SettleDelta"/> since
        /// the previous frame, for <see cref="SettleFrames"/> consecutive frames — the two
        /// together, because a body sliding at constant speed passes the first and a body at the
        /// top of a bounce passes the second.</para>
        ///
        /// <para>Blocked ⇒ re-place at the next bearing and start the settle over. Bearings
        /// exhausted ⇒ <c>combat_lane_blocked</c>, loud, per the standing instruction. Runs every
        /// frame rather than on the 0.25 s discovery beat, because every frame spent unverified is
        /// a shot fired down an unproven lane.</para>
        /// </summary>
        void AdvanceLaneVerification()
        {
            if (_pendingLanes.Count == 0) return;
            _laneScratch.Clear();
            foreach (ulong key in _pendingLanes.Keys) _laneScratch.Add(key);

            for (int i = 0; i < _laneScratch.Count; i++)
            {
                ulong key = _laneScratch[i];
                PendingLane lane = _pendingLanes[key];
                if (lane.Player == null || lane.Motor == null || lane.Target == null)
                {
                    _pendingLanes.Remove(key);
                    continue;
                }

                Vector3 position = lane.Player.transform.position;
                bool still = lane.Motor.Velocity.magnitude < SettleSpeed &&
                             (position - lane.LastPosition).magnitude < SettleDelta;
                lane.LastPosition = position;
                lane.SettleFrames = still ? lane.SettleFrames + 1 : 0;
                if (lane.SettleFrames < SettleFrames)
                {
                    _pendingLanes[key] = lane;
                    continue;
                }

                if (IsLaneClear(lane.Avatar, lane.Target, lane.AimPoint))
                {
                    RecordCombatLineOfSight(lane.ClientIndex, lane.Avatar, lane.Target, lane.AimPoint);
                    _trace?.RecordEvidence("b1_combat_setup",
                        ("cid", lane.Player.OwnerClientId), ("client_index", lane.ClientIndex),
                        ("standoff_yaw", lane.Bearing * BearingStepDegrees),
                        ("target", lane.Target.gameObject.name),
                        ("x", position.x), ("y", position.y), ("z", position.z),
                        ("target_x", lane.AimPoint.x), ("target_y", lane.AimPoint.y),
                        ("target_z", lane.AimPoint.z),
                        ("weapon", lane.Avatar.weapons.Current.name),
                        ("spread_degrees", lane.Avatar.weapons.CurrentSpreadDegrees),
                        ("aim_override", true));
                    _pendingLanes.Remove(key);
                    continue;
                }

                // Blocked from the settled pose — record WHAT blocked it before moving, so the
                // rejected bearing is in the trace and not just the accepted one.
                RecordCombatLineOfSight(lane.ClientIndex, lane.Avatar, lane.Target, lane.AimPoint);

                int next = lane.Bearing + 1;
                while (next < BearingCount && !TryPlaceAtBearing(lane, next, out lane.Placed)) next++;
                if (next >= BearingCount)
                {
                    _pendingLanes.Remove(key);
                    FailEvidenceRun("combat_lane_blocked", lane.Player);
                    continue;
                }

                lane.Bearing = next;
                lane.SettleFrames = 0;
                lane.LastPosition = lane.Player.transform.position;
                _pendingLanes[key] = lane;
            }
        }

        bool TryPlaceAtBearing(PendingLane lane, int bearing, out Vector3 placed)
        {
            placed = Vector3.zero;
            Vector3 offset = Quaternion.Euler(0f, bearing * BearingStepDegrees, 0f) *
                             (-Vector3.forward * 30f);
            Vector3 candidate = lane.AimPoint + offset;
            if (!TrySampleGround(candidate, out float ground)) return false;

            candidate.y = ground + 1f;
            lane.Motor.Teleport(candidate, Vector3.zero);
            lane.Player.transform.rotation = Quaternion.identity;
            placed = candidate;
            return true;
        }

        const float SettleSpeed = 0.05f;
        const float SettleDelta = 0.002f;
        const int SettleFrames = 3;
        const int BearingCount = 12;
        const float BearingStepDegrees = 30f;

        struct PendingLane
        {
            public NetworkPlayerOwnership Player;
            public PlayerMotor Motor;
            public PlayerAvatar Avatar;
            public Health Target;
            public int ClientIndex;
            public Vector3 AimPoint;
            public Vector3 Placed;
            public Vector3 LastPosition;
            public int Bearing;
            public int SettleFrames;
        }

        readonly Dictionary<ulong, PendingLane> _pendingLanes = new Dictionary<ulong, PendingLane>();
        readonly List<ulong> _laneScratch = new List<ulong>();

/// <summary>
        /// WHY THE STAND-OFF IS SEARCHED RATHER THAN ASSUMED.
        ///
        /// <para>The stand-off used to be <c>targetPosition - Vector3.forward * 30f</c>,
        /// unconditionally. For Static Dummy 1 that lands the shooter behind <b>Wall_7</b>, 9.93 m
        /// out: across two full B1 matrices and every calibration run, <b>client 1 landed 0 hits
        /// from 48 shots</b> while client 2 — whose lane happens to be empty — landed 48 of 48.
        /// Nothing in the trace said so. The harness reported a blocked lane and a broken weapon
        /// identically, and <c>stationary_target_hits</c> failed 7 of 8 conditions for a reason
        /// that was never a networking result at all.</para>
        ///
        /// <para>Twelve bearings at 30° around the target, the original -Z FIRST so an
        /// unobstructed target keeps its historical placement byte-for-byte. Hard-coding a
        /// corrected offset for Dummy 1 would fit today's scene and rot the next time the forge
        /// moves a wall; the requirement is "a clear 30 m lane", so that is what is solved for.
        /// The verification itself is DEFERRED — see <see cref="AdvanceLaneVerification"/> for why
        /// no check taken before the body settles can be trusted.</para>
        /// </summary>

        /// <summary>
        /// True when the shooter's own query reaches <paramref name="target"/> from every height
        /// the muzzle occupies while the body settles onto the ground. Three samples over the 1 m
        /// teleport lift: a lane clear at the top and blocked at the bottom is a lane that
        /// produces 0 hits and a clean-looking setup record.
        /// </summary>
        bool IsLaneClear(PlayerAvatar avatar, Health target, Vector3 aimPoint)
        {
            Transform muzzle = avatar.weapons.muzzle != null
                ? avatar.weapons.muzzle : avatar.weapons.transform;
            for (int i = 0; i < 3; i++)
            {
                Vector3 origin = muzzle.position - Vector3.up * (i * 0.5f);
                Vector3 delta = aimPoint - origin;
                float distance = delta.magnitude;
                if (distance <= 0.0001f) return false;

                RaycastHit[] hits = Physics.RaycastAll(
                    origin, delta / distance, distance,
                    GameLayers.ProjectileHitMask, QueryTriggerInteraction.Ignore);
                WeaponHitOrdering.SortCanonical(hits);

                Transform ownerRoot = avatar.transform.root;
                bool reached = false;
                for (int h = 0; h < hits.Length; h++)
                {
                    Collider collider = hits[h].collider;
                    if (collider == null) continue;
                    if (ownerRoot != null && collider.transform.root == ownerRoot) continue;
                    reached = collider.GetComponentInParent<Health>() == target;
                    break;
                }
                if (!reached) return false;
            }
            return true;
        }

        /// <summary>
        /// The same probe again DURING the combat phase, bounded to a handful of samples.
        ///
        /// <para>The setup-time sample alone proved too weak: it showed BOTH clients clear at
        /// t = 35.59 s (<c>first_hit</c> the intended dummy, <c>mask_hits</c> 1, target alive and
        /// not death-latched, and Static Dummy 1 visibly taking turret damage), and client 1 still
        /// landed 0 of 41 Chaingun rounds over the next twenty seconds. Whatever separates the two
        /// clients therefore appears AFTER setup, and a probe that only runs at setup cannot see
        /// it.</para>
        /// </summary>
        void SampleCombatLineOfSight()
        {
            if (_trace == null || _lineOfSightSamples >= MaxLineOfSightSamples) return;
            foreach (NetworkPlayerOwnership player in _serverPlayers.Values)
            {
                if (player == null) continue;
                if (!_serverPhases.TryGetValue(player.OwnerClientId, out byte phase) ||
                    phase != CombatPhase) continue;
                int index = ClientIndexFor(player);
                if ((index != 1 && index != 2) ||
                    !_targetsByIndex.TryGetValue(index, out Health target) || target == null)
                    continue;
                var avatar = player.GetComponent<PlayerAvatar>();
                if (avatar == null) continue;
                _lineOfSightSamples++;
                RecordCombatLineOfSight(index, avatar, target, target.transform.position + Vector3.up);
            }
        }

        const int MaxLineOfSightSamples = 24;
        int _lineOfSightSamples;

        /// <summary>
        /// WHAT THE SHOT ACTUALLY MEETS, recorded once per client at combat setup.
        ///
        /// <para><b>Why this exists.</b> Across two full B1 matrices client 1 landed
        /// <b>0 hits from 48 shots</b> while client 2 landed 48 of 48 — same weapon, same
        /// 0° spread, same aim override, same 30 m stand-off, and setup coordinates that
        /// differ only by where their dummies stand. The trace could not say why, because it
        /// recorded that a shot was fired and that damage was (not) confirmed, and nothing in
        /// between. A harness that measures hit ratio without ever asserting line of sight
        /// reports a blocked lane and a broken weapon identically.</para>
        ///
        /// <para>It replays the shooter's OWN query — <see cref="Physics.RaycastAll"/> over
        /// <see cref="GameLayers.ProjectileHitMask"/> with triggers ignored, canonically sorted,
        /// skipping the owner's hierarchy — so the first row here is the collider the next
        /// Chaingun round will actually meet. Diagnostic only: it records and never refuses,
        /// because a harness that fails a run on its own new check cannot be introduced
        /// mid-evidence.</para>
        /// </summary>
        void RecordCombatLineOfSight(
            int clientIndex, PlayerAvatar avatar, Health target, Vector3 aimPoint)
        {
            if (_trace == null || avatar == null || avatar.weapons == null || target == null) return;

            Transform muzzle = avatar.weapons.muzzle != null
                ? avatar.weapons.muzzle : avatar.weapons.transform;
            Vector3 origin = muzzle.position;
            Vector3 delta = aimPoint - origin;
            float targetDistance = delta.magnitude;
            if (targetDistance <= 0.0001f) return;

            Transform ownerRoot = avatar.transform.root;
            RaycastHit[] hits = Physics.RaycastAll(
                origin, delta / targetDistance, targetDistance + 5f,
                GameLayers.ProjectileHitMask, QueryTriggerInteraction.Ignore);
            WeaponHitOrdering.SortCanonical(hits);

            string firstName = "";
            float firstDistance = -1f;
            bool firstIsTarget = false;
            int firstTeam = -1;
            for (int i = 0; i < hits.Length; i++)
            {
                Collider collider = hits[i].collider;
                if (collider == null) continue;
                if (ownerRoot != null && collider.transform.root == ownerRoot) continue;
                Health health = collider.GetComponentInParent<Health>();
                firstName = collider.gameObject.name;
                firstDistance = hits[i].distance;
                firstIsTarget = health == target;
                firstTeam = health != null ? (int)health.team : -1;
                break;
            }

            string weapon = avatar.weapons.Current != null ? avatar.weapons.Current.name : "";
            _trace.RecordEvidence("b1_combat_line_of_sight",
                ("client_index", clientIndex),
                ("weapon", weapon),
                ("origin_x", origin.x), ("origin_y", origin.y), ("origin_z", origin.z),
                ("aim_x", aimPoint.x), ("aim_y", aimPoint.y), ("aim_z", aimPoint.z),
                ("target", target.gameObject.name),
                ("target_team", (int)target.team),
                ("target_health", target.Current),
                ("target_max", target.maxHealth),
                ("target_alive", target.IsAlive),
                ("target_dead_latched", target.IsDead),
                ("target_layer", target.gameObject.layer),
                ("target_distance", targetDistance),
                ("mask_hits", hits.Length),
                ("first_hit", firstName),
                ("first_hit_team", firstTeam),
                ("first_hit_distance", firstDistance),
                ("clear", firstIsTarget));
        }

void BindTargets()
        {
            if (_targetsByIndex.Count >= ExpectedClients) return;
            Health[] healths =
                FindObjectsByType<Health>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            for (int i = 0; i < healths.Length; i++)
            {
                Health health = healths[i];
                if (health == null || health.category != HealthCategory.Dummy) continue;
                int index = health.gameObject.name == "Static Dummy 1" ? 1 :
                            health.gameObject.name == "Static Dummy 2" ? 2 : 0;
                if (index == 0) continue;
                _targetsByIndex[index] = health;
                if (!_boundTargets.Add(health)) continue;
                health.destroyOnDeath = false;
                health.maxHealth = 100000f;
                health.SetHealth(health.maxHealth);
                health.Damaged += OnDummyDamaged;
            }
        }

void OnDummyDamaged(DamageInfo info)
        {
            NetworkPlayerOwnership source = info.source != null
                ? info.source.GetComponentInParent<NetworkPlayerOwnership>()
                : null;
            if (source == null)
            {
                _trace?.RecordEvidence("b1_external_damage_ignored",
                    ("damage", info.amount));
                return;
            }
            source.ConfirmAuthoritativeHitForEvidence(info.amount);
        }

void FailEvidenceRun(string reason, NetworkPlayerOwnership player)
        {
            _trace?.RecordEvidence("b1_setup_failed",
                ("reason", reason ?? "unknown"),
                ("cid", player != null ? player.OwnerClientId : ulong.MaxValue),
                ("client_index", player != null ? player.ServerScenarioClientIndex : 0));
            Debug.LogError("[B1] Evidence run failed: " + (reason ?? "unknown"), this);
            enabled = false;
            if (Application.isBatchMode) Application.Quit(5);
        }


static bool TrySampleGround(Vector3 position, out float height)
        {
            Terrain terrain = Terrain.activeTerrain;
            if (terrain == null)
            {
                height = 0f;
                return false;
            }
            height = terrain.SampleHeight(position) + terrain.transform.position.y;
            return true;
        }

        readonly struct B1Config
        {
            public readonly bool Enabled;
            public readonly int ClientIndex;

            B1Config(bool enabled, int clientIndex)
            {
                Enabled = enabled;
                ClientIndex = clientIndex;
            }

            public static B1Config Parse(IReadOnlyList<string> args)
            {
                string scenario = "";
                int clientIndex = 0;
                for (int i = 0; args != null && i < args.Count; i++)
                {
                    string token = args[i] ?? "";
                    if (!TryRead(token, "b1Scenario", out string value))
                        continue;
                    if (value == null && i + 1 < args.Count) value = args[++i];
                    scenario = value ?? "";
                }
                for (int i = 0; args != null && i < args.Count; i++)
                {
                    string token = args[i] ?? "";
                    if (!TryRead(token, "b1ClientIndex", out string value))
                        continue;
                    if (value == null && i + 1 < args.Count) value = args[++i];
                    int.TryParse(value, out clientIndex);
                }

                bool enabled = string.Equals(scenario, ScenarioName, StringComparison.OrdinalIgnoreCase);
                if (enabled && clientIndex != 0 && clientIndex != 1 && clientIndex != 2)
                {
                    Debug.LogError("[B1] b1ClientIndex must be 1 or 2 on a client.");
                    if (Application.isBatchMode) Application.Quit(64);
                    enabled = false;
                }
                return new B1Config(enabled, clientIndex);
            }

            static bool TryRead(string token, string name, out string value)
            {
                value = null;
                string trimmed = token.TrimStart('-');
                int equals = trimmed.IndexOf('=');
                string key = equals >= 0 ? trimmed.Substring(0, equals) : trimmed;
                if (!string.Equals(key, name, StringComparison.OrdinalIgnoreCase)) return false;
                if (equals >= 0) value = trimmed.Substring(equals + 1);
                return true;
            }
        }
    

static int ClientIndexFor(NetworkPlayerOwnership player)
        {
            return player != null ? player.ServerScenarioClientIndex : 0;
        }


void DisableScenarioPlayerCollisions(NetworkPlayerOwnership first,
                                             NetworkPlayerOwnership second)
        {
            if (_scenarioPlayerCollisionsDisabled) return;
            Collider[] firstColliders = first.GetComponentsInChildren<Collider>(true);
            Collider[] secondColliders = second.GetComponentsInChildren<Collider>(true);
            int ignoredPairs = 0;
            for (int i = 0; i < firstColliders.Length; i++)
            {
                Collider a = firstColliders[i];
                if (a == null) continue;
                for (int j = 0; j < secondColliders.Length; j++)
                {
                    Collider b = secondColliders[j];
                    if (b == null) continue;
                    Physics.IgnoreCollision(a, b, true);
                    ignoredPairs++;
                }
            }

            _scenarioPlayerCollisionsDisabled = true;
            _trace?.RecordEvidence("b1_player_collisions_disabled",
                ("collider_pairs", ignoredPairs));
        }
}
}
