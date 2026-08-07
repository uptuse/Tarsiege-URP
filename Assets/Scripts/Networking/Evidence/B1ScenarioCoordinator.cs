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
            }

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

            Vector3 position = targetPosition - Vector3.forward * 30f;
            if (!TrySampleGround(position, out float ground))
            {
                FailEvidenceRun("combat_terrain_missing", player);
                return;
            }

            position.y = ground + 1f;
            motor.Teleport(position, Vector3.zero);
            player.transform.rotation = Quaternion.identity;
            _trace?.RecordEvidence("b1_combat_setup",
                ("cid", player.OwnerClientId), ("client_index", clientIndex),
                ("target", target.gameObject.name),
                ("x", position.x), ("y", position.y), ("z", position.z),
                ("target_x", targetPosition.x), ("target_y", targetPosition.y),
                ("target_z", targetPosition.z),
                ("weapon", avatar.weapons.Current.name),
                ("spread_degrees", avatar.weapons.CurrentSpreadDegrees),
                ("aim_override", true));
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
