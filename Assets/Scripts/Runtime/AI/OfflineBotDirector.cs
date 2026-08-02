using System.Collections.Generic;
using Tarsiege.Simulation;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Tarsiege
{
    /// <summary>
    /// Offline single-player bot match composition. Self-installs on sandbox scene
    /// load (code only — no scene or forge edits, so it cannot collide with the
    /// serialized C2 integration lane), then:
    ///  - binds every avatar's GroundProbe to the shared OfflineWorldQuery (the
    ///    stable-ID session cannot bind in the shipping scene yet, and an unbound
    ///    probe throws — this is also what makes the HUMAN playable offline);
    ///  - forges runtime Team.Beta spawn points when the scene has none;
    ///  - spawns bot avatars on both teams after the human exists, and respawns
    ///    them on a timer.
    /// Disposable by design: a bound simulation session replaces the actuator and
    /// this director wholesale; BotBrain/BotPilot/BotAim survive unchanged.
    /// </summary>
    [DefaultExecutionOrder(-100)] // bind probes before any PlayerMotor.Update ticks
    public sealed class OfflineBotDirector : MonoBehaviour
    {
        public enum Difficulty { Easy, Normal, Hard }

        public int alphaBots = 3;
        public int betaBots = 4;
        public float respawnSeconds = 5f;
        public Difficulty difficulty = Difficulty.Normal;

        /// <summary>Read by BotAim. Static so per-bot classes need no director reference.</summary>
        public static BotSkill Skill { get; private set; } = BotSkill.Normal;

        public static OfflineBotDirector Instance { get; private set; }

        readonly OfflineWorldQuery _world = new OfflineWorldQuery();
        readonly List<BotEntry> _bots = new List<BotEntry>(16);
        GameObject _playerPrefab;
        bool _rosterSpawned;
        uint _nextSeed = 1;

        sealed class BotEntry
        {
            public PlayerAvatar Avatar;
            public BotBrain Brain;
            public DirectAvatarActuator Actuator;
            public BotRole Role;
            public Team Team;
            public float RespawnAt = -1f;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            Instance = null;
            Skill = BotSkill.Normal;
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (Application.isBatchMode) return;
            if (!scene.name.Contains("TarsiegeSandbox")) return;
            if (Networking.LaunchConfigProvider.Current.Role != Networking.LaunchRole.None)
                return;
            if (Instance != null) return;

            var go = new GameObject("OfflineBotDirector");
            go.AddComponent<OfflineBotDirector>();
        }

        void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        // Kill-feed lines for infantry kills used to be pushed from here via
        // GameEvents.Notify; HudScreen.OnObjectDestroyed now renders every
        // destruction with killer attribution directly, so the duplicate was
        // removed. (Vertical-slice integration note: this is the one edit the
        // slice task made in the bots lane.)

        void Update()
        {
            Skill = difficulty switch
            {
                Difficulty.Easy => BotSkill.Easy,
                Difficulty.Hard => BotSkill.Hard,
                _ => BotSkill.Normal,
            };

            BindUnboundProbes();

            // Bots enter only after the human is placed: keeps the human as
            // RegistryOf<PlayerAvatar>.Items[0] for the unmigrated local-player
            // inference sites, and lets match auto-start key off the human spawn.
            if (!_rosterSpawned)
            {
                if (LocalPlayerContext.Avatar == null) return;
                EnsureBetaSpawnPoints();
                SpawnRoster();
                _rosterSpawned = true;
            }

            float now = Time.time;
            for (int i = 0; i < _bots.Count; i++)
            {
                BotEntry bot = _bots[i];
                if (bot.Avatar == null) continue;

                if (bot.RespawnAt >= 0f)
                {
                    if (now >= bot.RespawnAt) Respawn(bot);
                    continue;
                }

                if (bot.Avatar.health != null && !bot.Avatar.health.IsAlive)
                {
                    OnBotDied(bot, now);
                    continue;
                }

                // Void rescue: anything below the world (fell off the terrain
                // edge, bad spawn, physics mishap) teleports home instead of
                // falling forever.
                if (bot.Avatar.transform.position.y < -40f)
                {
                    var home = FlagStand.For(bot.Team);
                    if (home != null)
                        bot.Avatar.motor.Teleport(
                            home.RestPosition + Vector3.up * 2f, Vector3.zero);
                }

                bot.Actuator.Apply(bot.Brain.Think(now));
            }
        }

        /// <summary>
        /// GroundProbe.World throws until something binds it, and nothing does
        /// offline (BindSession is blocked on the canonical collider manifest).
        /// Idempotent per instance: rebinding the same query is a no-op; a probe
        /// bound elsewhere (tests) throws, which we treat as already-handled.
        /// </summary>
        void BindUnboundProbes()
        {
            var avatars = RegistryOf<PlayerAvatar>.Items;
            for (int i = 0; i < avatars.Count; i++)
            {
                PlayerAvatar avatar = avatars[i];
                if (avatar == null) continue;
                var probe = avatar.GetComponent<GroundProbe>();
                if (probe == null) continue;
                try { probe.BindWorldQuery(_world); }
                catch (System.InvalidOperationException) { /* already bound elsewhere */ }
            }
        }

        void EnsureBetaSpawnPoints()
        {
            var existing = FindObjectsByType<SpawnPoint>();
            for (int i = 0; i < existing.Length; i++)
                if (existing[i].team == Team.Beta) return;

            // Anchor on the Beta FLAG STAND — a positioned gameplay object. The
            // BaseLabel rides the base ROOT transform, which sits at identity
            // (children carry the real positions), so label.position is (0,0,0):
            // playtested spawns landed on the map-corner rim and bots fell off
            // the world edge into the void.
            var stand = FlagStand.For(Team.Beta);
            if (stand == null)
            {
                Debug.LogWarning("[Bots] No Beta FlagStand; Beta spawns unavailable.");
                return;
            }
            Vector3 basePos = stand.RestPosition;

            var group = new GameObject("BetaSpawnPoints_Runtime");
            Vector2[] offsets = { new(24f, -16f), new(40f, -16f), new(24f, 4f), new(40f, 4f) };
            Terrain terrain = Terrain.activeTerrain;
            for (int i = 0; i < offsets.Length; i++)
            {
                Vector3 pos = basePos + new Vector3(offsets[i].x, 0f, offsets[i].y);
                if (terrain != null)
                    pos.y = terrain.SampleHeight(pos) + terrain.GetPosition().y + 0.5f;
                var alphaStand = FlagStand.For(Team.Alpha);
                Vector3 face = alphaStand != null
                    ? MathsUtil.Horizontal(alphaStand.RestPosition - basePos).normalized
                    : Vector3.forward;
                var sp = new GameObject("SpawnPoint_Beta_" + (i + 1));
                sp.transform.SetParent(group.transform, true);
                sp.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(face));
                sp.AddComponent<SpawnPoint>().team = Team.Beta;
            }
        }

        static readonly BotRole[] RoleOrder =
            { BotRole.Capper, BotRole.Defender, BotRole.Rover, BotRole.Chaser };

        void SpawnRoster()
        {
            _playerPrefab = Resources.Load<GameObject>(
                TarsiegePaths.PlayerPrefabDir + "Player");
            if (_playerPrefab == null)
            {
                Debug.LogError("[Bots] Player prefab missing; no bots.");
                return;
            }

            for (int i = 0; i < alphaBots; i++)
                SpawnBot(Team.Alpha, RoleOrder[i % RoleOrder.Length]);
            for (int i = 0; i < betaBots; i++)
                SpawnBot(Team.Beta, RoleOrder[i % RoleOrder.Length]);

            Debug.Log($"[Bots] Roster up: {alphaBots} Alpha, {betaBots} Beta ({difficulty}).");
        }

        static readonly string[] Callsigns =
        {
            "Vector", "Nomad", "Cirrus", "Talon", "Onyx", "Halide", "Draft", "Ember",
            "Krait", "Sable", "Mesa", "Quill", "Rho", "Static", "Umbra", "Verge",
        };

        void SpawnBot(Team team, BotRole role)
        {
            var go = Instantiate(_playerPrefab);
            string callsign = Callsigns[_nextSeed % (uint)Callsigns.Length] +
                              "-" + _nextSeed;
            go.name = $"Bot_{team}_{role}_{callsign}";

            // Strip the human-facing organs. The relay would repossess skiHeld;
            // an enabled CinemachineCamera at priority 20 would steal the brain.
            DestroyAll<PlayerInputRelay>(go);
            DestroyAll<CameraDirector>(go);
            DestroyAll<CameraModeController>(go);
            DestroyAll<ViewmodelController>(go);
            DestroyAll<JetpackMotionState>(go);
            DestroyAll<CinemachineCamera>(go);
            // Netcode components by name: Tarsiege.Runtime cannot reference the
            // Networking assembly or Unity.Netcode (the dependency is one-way).
            // NetworkObject stays: RequireComponent ordering makes its removal
            // race deferred destruction of its dependents (console errors), and
            // it is inert offline with no listening NetworkManager.
            DestroyByTypeName(go, "NetworkPlayerOwnership", "NetworkTransform");

            var avatar = go.GetComponent<PlayerAvatar>();
            avatar.SetTeam(team);
            if (avatar.health != null) avatar.health.displayName = callsign;

            var probe = go.GetComponent<GroundProbe>();
            if (probe != null)
            {
                try { probe.BindWorldQuery(_world); }
                catch (System.InvalidOperationException) { }
            }

            avatar.ApplyLoadout(LoadoutFor(role), refill: true);

            if (!SpawnAllocator.TryAllocate(team, Time.time, out SpawnPlacement placement))
                Debug.LogWarning($"[Bots] Fallback spawn for {go.name}.");
            go.transform.SetPositionAndRotation(placement.Position, placement.Rotation);
            avatar.motor.Teleport(placement.Position, Vector3.zero);
            if (avatar.energy != null) avatar.energy.SetFull();

            var entry = new BotEntry
            {
                Avatar = avatar,
                Brain = new BotBrain(avatar, role, _nextSeed),
                Actuator = new DirectAvatarActuator(avatar),
                Role = role,
                Team = team,
            };
            _nextSeed++;
            _bots.Add(entry);
        }

        static void DestroyAll<T>(GameObject root) where T : Component
        {
            var found = root.GetComponentsInChildren<T>(true);
            for (int i = 0; i < found.Length; i++) Destroy(found[i]);
        }

        static void DestroyByTypeName(GameObject root, params string[] typeNames)
        {
            var all = root.GetComponentsInChildren<Component>(true);
            for (int i = 0; i < all.Length; i++)
            {
                Component c = all[i];
                if (c == null) continue;
                string name = c.GetType().Name;
                for (int j = 0; j < typeNames.Length; j++)
                {
                    if (name == typeNames[j])
                    {
                        Destroy(c);
                        break;
                    }
                }
            }
        }

        static Loadout LoadoutFor(BotRole role) => role switch
        {
            BotRole.Capper => new Loadout
            {
                armor = "Light",
                weapons = new List<string> { "Spinfusor", "Blaster" },
                pack = "EnergyPack",
            },
            BotRole.Chaser => new Loadout
            {
                armor = "Light",
                weapons = new List<string> { "Chaingun", "Blaster" },
                pack = "EnergyPack",
            },
            BotRole.Defender => new Loadout
            {
                armor = "Medium",
                weapons = new List<string> { "Spinfusor", "Chaingun" },
                pack = "ShieldPack",
            },
            _ => new Loadout
            {
                armor = "Heavy",
                weapons = new List<string> { "Spinfusor", "Mortar", "Chaingun" },
                pack = "AmmoPack",
            },
        };

        void OnBotDied(BotEntry bot, float now)
        {
            bot.RespawnAt = now + respawnSeconds;
            bot.Actuator.Clear();
            // Freeze the corpse where it fell; renderers stay for the kill to read.
            if (bot.Avatar.motor != null) bot.Avatar.motor.enabled = false;
            var controller = bot.Avatar.GetComponent<CharacterController>();
            if (controller != null) controller.enabled = false;
        }

        void Respawn(BotEntry bot)
        {
            bot.RespawnAt = -1f;
            if (bot.Avatar == null) return;

            var controller = bot.Avatar.GetComponent<CharacterController>();
            if (controller != null) controller.enabled = true;
            if (bot.Avatar.motor != null) bot.Avatar.motor.enabled = true;

            SpawnAllocator.TryAllocate(bot.Team, Time.time, out SpawnPlacement placement);
            bot.Avatar.transform.SetPositionAndRotation(
                placement.Position, placement.Rotation);
            bot.Avatar.motor.Teleport(placement.Position, Vector3.zero);
            bot.Avatar.ApplyLoadout(LoadoutFor(bot.Role), refill: true);
        }
    }
}
