using System.Collections.Generic;
using Tarsiege.Simulation;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Tarsiege
{
    /// <summary>
    /// Offline single-player bot match composition. Self-installs on sandbox scene
    /// load (code only — no scene or forge edits, so it cannot collide with the
    /// serialized C2 integration lane), then:
    ///  - binds every avatar's GroundProbe to the shared OfflineWorldQuery when, and
    ///    only when, no simulation session is bound (an unbound probe throws, and this
    ///    is what makes the HUMAN playable in a session-less sandbox). A bound session
    ///    owns that binding instead — R23bis, see BindUnboundProbes;
    ///  - tops up runtime spawn markers when the roster outgrows the authored four
    ///    per team;
    ///  - continuously reconciles the live roster against alphaBots/betaBots, so
    ///    the counts are editable mid-match (DemoDirector pressure, a 16v16 menu
    ///    option, an inspector slider) — spawns arrive in small waves, surplus
    ///    bots retire on their next death;
    ///  - respawns the fallen on a jittered timer, and stands everyone down when
    ///    the match ends;
    ///  - steps the gameplay stage (energy regen, packs, weapon discharge) for
    ///    EVERY offline avatar, human included. The C2 refactor moved those out
    ///    of MonoBehaviour Update into AvatarGameplaySystem, which only runs
    ///    under a bound SimulationHostBootstrap — and the shipping scene cannot
    ///    bind a session yet, so without this nobody offline can fire at all.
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

        /// <summary>Hard ceiling per team, so a bad write can't spawn until the frame dies.</summary>
        public const int MaxTeamBots = 24;

        const float RosterTickSeconds = 0.4f;
        /// <summary>Spawns per team per roster tick. Waves keep a 16-bot fill from
        /// instantiating 32 rigs in one frame, and let spawn-marker reservations
        /// (1.5 s) expire between waves so the allocator rotates markers instead
        /// of stacking bodies on the first one.</summary>
        const int SpawnsPerTickPerTeam = 2;
        const int MaxRuntimeMarkersPerTeam = 12;

        /// <summary>Read by BotAim. Static so per-bot classes need no director reference.</summary>
        public static BotSkill Skill { get; private set; } = BotSkill.Normal;

        public static OfflineBotDirector Instance { get; private set; }

        readonly OfflineWorldQuery _world = new OfflineWorldQuery();
        readonly List<BotEntry> _bots = new List<BotEntry>(2 * MaxTeamBots);
        readonly int[] _roleCursor = new int[3];   // per-team, indexes RoleOrder
        readonly Transform[] _markerGroups = new Transform[3];
        readonly bool[] _warnedNoStand = new bool[3];
        GameObject _playerPrefab;
        bool _prefabMissingLogged;
        bool _rosterAnnounced;
        bool _matchOver;
        float _nextRosterTick;
        uint _nextSeed = 1;

        // Offline gameplay-stage clock (see StepOfflineGameplay).
        double _gameplayAccumulator;
        float _lastGameplayNow = -1f;
        ulong _gameplayTick;

        sealed class BotEntry
        {
            public PlayerAvatar Avatar;
            public BotBrain Brain;
            public DirectAvatarActuator Actuator;
            public BotRole Role;
            public Team Team;

            /// <summary>This bot's seat key in <see cref="TeamRoster"/> (T1.4).</summary>
            public ulong ParticipantId;
            public float RespawnAt = -1f;
            public int Deaths;
            /// <summary>Surplus against the current target: removed at the next
            /// respawn boundary instead of respawning.</summary>
            public bool Retiring;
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

            float now = Time.time; // the frame's single wall-clock read (SIM001)

            // Before any early return: the human's trigger must work through
            // menu beats and match-over freezes too.
            StepOfflineGameplay(now);

            var director = MatchDirector.Instance;
            bool matchOver = director != null && director.Core.IsOver;
            if (matchOver != _matchOver)
            {
                _matchOver = matchOver;
                // Stand down at the horn: zero held inputs so the tableau behind
                // the victory overlay is bots standing, not bots strafing. World
                // reset flips IsOver back and everything resumes untouched.
                if (matchOver)
                    for (int i = 0; i < _bots.Count; i++)
                        if (_bots[i].Avatar != null) _bots[i].Actuator.Clear();
            }
            if (matchOver) return;

            // Bots enter only after the human is placed.
            //
            // The ORIGINAL reason is retired: this used to be load-bearing because a dozen
            // local-player inference sites read RegistryOf<PlayerAvatar>.Items[0], so a bot
            // registering first would have become "the local player" for the HUD, the minimap,
            // the ping and the ski FX. Those sites are migrated to LocalPlayerContext (T1.7),
            // and match auto-start no longer keys off the human either — TeamRoster admission
            // triggers it, for humans and bots alike (T1.6).
            //
            // The ordering is KEPT anyway, on a narrower and still-true reason: this is the
            // OFFLINE sandbox, where there is always exactly one human and the director's
            // probe binding, void rescue and respawn paths all assume the human's avatar is
            // already in the world. Removing the gate here would be a change to the offline
            // lane's behaviour with no offline benefit; the unattended case is the dedicated
            // server's, and that path does not run this director at all.
            if (now >= _nextRosterTick && LocalPlayerContext.Avatar != null)
            {
                _nextRosterTick = now + RosterTickSeconds;
                ReconcileRoster(now);
            }

            for (int i = _bots.Count - 1; i >= 0; i--)
            {
                BotEntry bot = _bots[i];

                // Something external destroyed the avatar (world reset, future
                // lifecycle service). Free the slot; reconcile refills it.
                if (bot.Avatar == null)
                {
                    TeamRoster.Release(bot.ParticipantId);
                    _bots.RemoveAt(i);
                    continue;
                }

                if (bot.RespawnAt >= 0f)
                {
                    if (now >= bot.RespawnAt)
                    {
                        if (bot.Retiring) RemoveBot(i);
                        else Respawn(bot, now);
                    }
                    continue;
                }

                if (bot.Avatar.health != null && !bot.Avatar.health.IsAlive)
                {
                    OnBotDied(bot, now);
                    continue;
                }

                // Void rescue moved to WorldBoundsSentinel (Sandbox), which
                // covers every avatar — the human included — not just this
                // roster (playtest S1: the player fell for ever, bots didn't).

                bot.Actuator.Apply(bot.Brain.Think(now));
            }
        }

        /// <summary>
        /// The offline stand-in for the pipeline's WeaponsAndActions stage.
        /// Mirrors AvatarGameplaySystem.Tick — energy, packs, weapons, in that
        /// order — at the authoritative tick rate, for every offline avatar.
        /// Nothing else calls WeaponController.StepWeaponsAndActions offline, so
        /// without this no trigger (human or bot) ever discharges and energy
        /// never regenerates. Uses the director's clock (scaled time), so pause
        /// and slow-mo beats behave like the rest of the world.
        /// </summary>
        void StepOfflineGameplay(float now)
        {
            // A bound session owns the gameplay stage; two steppers double-fire.
            if (SimulationHostBootstrap.Instance != null) return;

            if (_lastGameplayNow < 0f)
            {
                _lastGameplayNow = now;
                return;
            }
            _gameplayAccumulator += Mathf.Min(now - _lastGameplayNow, 0.25f);
            _lastGameplayNow = now;

            const double TickSeconds = 1.0 / SimulationProtocol.AuthoritativeTickRate;
            const int MaxTicksPerFrame = 8; // hitch guard: drop time, never spiral
            int steps = 0;
            while (_gameplayAccumulator >= TickSeconds && steps < MaxTicksPerFrame)
            {
                _gameplayAccumulator -= TickSeconds;
                steps++;
                _gameplayTick++;
                var time = new SimTime(new SimTick(_gameplayTick),
                    SimulationProtocol.AuthoritativeTickRate,
                    SimulationProtocol.MovementSubsteps);
                var avatars = RegistryOf<PlayerAvatar>.Items;
                for (int i = 0; i < avatars.Count; i++)
                {
                    PlayerAvatar avatar = avatars[i];
                    if (avatar == null || !avatar.isActiveAndEnabled) continue;
                    if (avatar.energy != null)
                        avatar.energy.Step(time.Tick, (float)time.TickSeconds);
                    if (avatar.packs != null) avatar.packs.StepPack(time);
                    if (avatar.weapons != null)
                        avatar.weapons.StepWeaponsAndActions(time);
                }
            }
            if (steps == MaxTicksPerFrame) _gameplayAccumulator = 0.0;
        }

        /// <summary>
        /// GroundProbe.World throws until something binds it. This was written when
        /// nothing bound it offline — "BindSession is blocked on the canonical collider
        /// manifest" — and that premise DIED with the C1 fix that made every role except
        /// pure client compose a session (<c>SandboxSimulationSessionInstaller</c>). After
        /// it, the director and the host both bound offline probes and the director won,
        /// which made <c>SimulationHostBootstrap.AdoptOfflineAvatars</c> dead code: it
        /// refuses any avatar already bound to a foreign world, so no offline avatar was
        /// ever adopted, driven, or given collider identity. Measured at the point of
        /// discovery: 9 avatars, 0 resolvable, a 400-damage blast dealing 0
        /// (<c>Artifacts/c5-m3-splash-live-4-offline/</c>).
        ///
        /// <para>R23bis: the host wins when it is there. The director keeps its
        /// <see cref="OfflineWorldQuery"/> and everything else it does — this stand-down
        /// is one guard and nothing more, so a session-less sandbox (tests, tools, a
        /// composition that refuses to bind) still gets its probes bound here.</para>
        ///
        /// <para>Idempotent per instance: rebinding the same query is a no-op; a probe
        /// bound elsewhere (tests) throws, which we treat as already-handled.</para>
        /// </summary>
        void BindUnboundProbes()
        {
            // Stand down for a bound session. Not "if a host object exists" — an
            // installed-but-unbound host owns nothing, and binding nothing while the
            // director also declines would leave every probe throwing.
            SimulationHostBootstrap host = SimulationHostBootstrap.Instance;
            if (host != null && host.IsSessionBound) return;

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

        // ------------------------------------------------------------- roster

        /// <summary>
        /// Drives the live roster toward (alphaBots, betaBots). Reading the
        /// targets every tick rather than once is what makes them editable
        /// mid-match — DemoDirector thickens the defence by writing betaBots,
        /// and before this reconcile existed that write silently did nothing.
        /// </summary>
        void ReconcileRoster(float now)
        {
            ReconcileTeam(Team.Alpha, Mathf.Clamp(alphaBots, 0, MaxTeamBots), now);
            ReconcileTeam(Team.Beta, Mathf.Clamp(betaBots, 0, MaxTeamBots), now);

            if (!_rosterAnnounced && _bots.Count > 0 &&
                CountFor(Team.Alpha) >= Mathf.Clamp(alphaBots, 0, MaxTeamBots) &&
                CountFor(Team.Beta) >= Mathf.Clamp(betaBots, 0, MaxTeamBots))
            {
                _rosterAnnounced = true;
                Debug.Log($"[Bots] Roster up: {CountFor(Team.Alpha)} " +
                          $"{TeamUtil.DisplayName(Team.Alpha)}, " +
                          $"{CountFor(Team.Beta)} {TeamUtil.DisplayName(Team.Beta)} " +
                          $"({difficulty}).");
            }
        }

        int CountFor(Team team)
        {
            int n = 0;
            for (int i = 0; i < _bots.Count; i++)
                if (_bots[i].Team == team && !_bots[i].Retiring) n++;
            return n;
        }

        void ReconcileTeam(Team team, int target, float now)
        {
            int live = CountFor(team);

            // Target rose while surplus was still waiting to leave: cheaper to
            // un-retire a marked bot than to destroy and respawn a fresh one.
            if (live < target)
            {
                for (int i = 0; i < _bots.Count && live < target; i++)
                {
                    BotEntry bot = _bots[i];
                    if (bot.Team != team || !bot.Retiring) continue;
                    bot.Retiring = false;
                    live++;
                }
            }

            if (live < target)
            {
                EnsureSpawnCapacity(team, target);
                int wave = Mathf.Min(target - live, SpawnsPerTickPerTeam);
                for (int i = 0; i < wave; i++)
                    SpawnBot(team, now);
                if (_rosterAnnounced)
                    Debug.Log($"[Bots] {team} roster {live} → {live + wave} (target {target}).");
            }
            else if (live > target)
            {
                // Mark the surplus, dead first — a corpse leaves invisibly, a
                // living bot fights on and leaves at its natural death.
                int surplus = live - target;
                for (int pass = 0; pass < 2 && surplus > 0; pass++)
                {
                    bool wantDead = pass == 0;
                    for (int i = _bots.Count - 1; i >= 0 && surplus > 0; i--)
                    {
                        BotEntry bot = _bots[i];
                        if (bot.Team != team || bot.Retiring) continue;
                        if (wantDead != bot.RespawnAt >= 0f) continue;
                        bot.Retiring = true;
                        surplus--;
                    }
                }
            }
        }

        void RemoveBot(int index)
        {
            BotEntry bot = _bots[index];
            TeamRoster.Release(bot.ParticipantId);
            if (bot.Avatar != null) Destroy(bot.Avatar.gameObject);
            _bots.RemoveAt(index);
        }

        // ------------------------------------------------------- spawn markers

        /// <summary>
        /// Authored supply is four markers per team — fine for the shipped 3v4,
        /// starvation at 16v16 (the allocator degrades to Occupied and stacks
        /// bodies). Tops up with runtime markers fanned on the enemy-away side of
        /// the team's flag stand. Anchoring on the FLAG STAND — a positioned
        /// gameplay object — matters: the BaseLabel rides the base ROOT transform,
        /// which sits at identity, and anchoring there once put spawns on the
        /// map-corner rim where bots fell into the void.
        /// </summary>
        void EnsureSpawnCapacity(Team team, int targetRoster)
        {
            int want = Mathf.Min(Mathf.Max(4, targetRoster), MaxRuntimeMarkersPerTeam);

            int have = 0;
            var markers = RegistryOf<SpawnPoint>.Items;
            for (int i = 0; i < markers.Count; i++)
            {
                SpawnPoint p = markers[i];
                if (p != null && p.team == team && p.isActiveAndEnabled) have++;
            }
            if (have >= want) return;

            var stand = FlagStand.For(team);
            if (stand == null)
            {
                int slot = TeamIndex(team);
                if (!_warnedNoStand[slot])
                {
                    _warnedNoStand[slot] = true;
                    Debug.LogWarning($"[Bots] No {team} FlagStand; cannot add spawn markers.");
                }
                return;
            }

            Vector3 basePos = stand.RestPosition;
            var enemyStand = FlagStand.For(MatchCore.Opponent(team));
            Vector3 toEnemy = enemyStand != null
                ? MathsUtil.Horizontal(enemyStand.RestPosition - basePos).normalized
                : Vector3.forward;
            if (toEnemy.sqrMagnitude < 0.5f) toEnemy = Vector3.forward;
            float awayYaw = Mathf.Atan2(-toEnemy.x, -toEnemy.z) * Mathf.Rad2Deg;

            Transform group = _markerGroups[TeamIndex(team)];
            if (group == null)
            {
                group = new GameObject($"SpawnPoints_Runtime_{team}").transform;
                _markerGroups[TeamIndex(team)] = group;
            }

            Terrain terrain = Terrain.activeTerrain;
            for (int i = have; i < want; i++)
            {
                // Deterministic fan behind the stand: 0°, ±36°, ±72° … radius
                // varies by slot so simultaneous waves land apart.
                float fan = ((i & 1) == 0 ? 1f : -1f) * (18f * ((i + 1) >> 1));
                fan = Mathf.Clamp(fan, -85f, 85f);
                float radius = 24f + 4f * (i % 3);
                Vector3 dir = Quaternion.Euler(0f, awayYaw + fan, 0f) * Vector3.forward;
                Vector3 pos = basePos + dir * radius;

                if (terrain != null)
                {
                    // Keep runtime markers well inside the terrain rect — the
                    // void-edge lesson, again.
                    Vector3 tPos = terrain.GetPosition();
                    Vector3 tSize = terrain.terrainData.size;
                    pos.x = Mathf.Clamp(pos.x, tPos.x + 30f, tPos.x + tSize.x - 30f);
                    pos.z = Mathf.Clamp(pos.z, tPos.z + 30f, tPos.z + tSize.z - 30f);
                    pos.y = terrain.SampleHeight(pos) + tPos.y + 0.5f;
                }

                var sp = new GameObject($"SpawnPoint_Runtime_{team}_{i}");
                sp.transform.SetParent(group, true);
                sp.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(toEnemy));
                var marker = sp.AddComponent<SpawnPoint>();
                marker.team = team;
                // Same century as the forge's authored ordinals ((int)team * 100 + i),
                // offset past any plausible authored count so identity never collides
                // and canonical order keeps authored markers first.
                marker.ordinal = (int)team * 100 + 50 + i;
            }
        }

        static int TeamIndex(Team team)
        {
            int i = (int)team;
            return i >= 0 && i < 3 ? i : 0;
        }

        // -------------------------------------------------------------- spawn

        static readonly BotRole[] RoleOrder =
            { BotRole.Capper, BotRole.Defender, BotRole.Rover, BotRole.Chaser };

        static readonly string[] Callsigns =
        {
            "Vector", "Nomad", "Cirrus", "Talon", "Onyx", "Halide", "Draft", "Ember",
            "Krait", "Sable", "Mesa", "Quill", "Rho", "Static", "Umbra", "Verge",
        };

        void SpawnBot(Team team, float now)
        {
            if (_playerPrefab == null)
            {
                _playerPrefab = Resources.Load<GameObject>(
                    TarsiegePaths.PlayerPrefabDir + "Player");
                if (_playerPrefab == null)
                {
                    if (!_prefabMissingLogged)
                    {
                        _prefabMissingLogged = true;
                        Debug.LogError("[Bots] Player prefab missing; no bots.");
                    }
                    return;
                }
            }

            int slot = TeamIndex(team);
            BotRole role = RoleOrder[_roleCursor[slot] % RoleOrder.Length];
            _roleCursor[slot]++;

            var go = Instantiate(_playerPrefab);
            string callsign = Callsigns[_nextSeed % (uint)Callsigns.Length] +
                              "-" + _nextSeed;
            go.name = $"Bot_{team}_{role}_{callsign}";

            // Strip the human-facing organs. The relay would repossess skiHeld;
            // an enabled CinemachineCamera at priority 20 would steal the brain.
            DestroyAll<PlayerInputRelay>(go);
            DestroyAll<ViewmodelController>(go);
            // JetpackMotionState is NOT a human organ — it is a presentation driver
            // that self-ticks off this bot's own PlayerMotor (speed01, posture, jerk).
            // Stripping it left every bot's jet trails and vapor-snap/afterburner FX
            // dead on the field; distant bots are already culled by the ribbon's
            // maxRibbonDistance, so keeping it is cheap and makes the battlefield live.
            RuntimePresentationHooks.SanitizeOfflineBot?.Invoke(go);
            // Netcode components by name: Tarsiege.Runtime cannot reference the
            // Networking assembly or Unity.Netcode (the dependency is one-way).
            // NetworkObject stays: RequireComponent ordering makes its removal
            // race deferred destruction of its dependents (console errors), and
            // it is inert offline with no listening NetworkManager.
            DestroyByTypeName(go, "NetworkPlayerOwnership", "NetworkTransform");
            // Human organs are gone; mark what is left as AI so damage-time rules
            // (FriendlyFire) can tell this shot from a player's.
            if (go.GetComponent<AiControlled>() == null) go.AddComponent<AiControlled>();

            var avatar = go.GetComponent<PlayerAvatar>();

            // T1.4 — the offline path joins the same roster the network path uses, with the
            // team it already decided (authored alphaBots/betaBots counts, not the balance
            // rule). Going through the roster rather than around it is what makes
            // TeamRoster.CountOf and TeamRoster.HasHuman agree with the world, and is what
            // lets the zero-human match start (T1.6) see a bot arrive.
            ulong participantId = TeamRoster.BotParticipantId + _nextSeed;
            TeamRoster.AdmitAndApplyAs(participantId, ParticipantKind.Bot, team, avatar);
            if (avatar.health != null) avatar.health.displayName = callsign;

            // The SECOND binding site, and it needs the same stand-down as
            // BindUnboundProbes — the R23bis §1 guard applied to one site left the census
            // reading `adopted=1 refusedForeignBound=8`, because a bot is bound HERE, one
            // frame before the adopt loop ever sees it. Standing down at one site and not
            // the other is not a partial fix, it is no fix for eight of nine avatars.
            // (Reported as an amendment; §1's intent is "the host wins when it is there",
            // and this is the same act at a different line, not new behaviour.)
            SimulationHostBootstrap host = SimulationHostBootstrap.Instance;
            bool sessionOwnsProbes = host != null && host.IsSessionBound;
            var probe = go.GetComponent<GroundProbe>();
            if (probe != null && !sessionOwnsProbes)
            {
                try { probe.BindWorldQuery(_world); }
                catch (System.InvalidOperationException) { }
            }

            avatar.ApplyLoadout(LoadoutFor(role), refill: true);

            if (!SpawnAllocator.TryAllocate(team, now, out SpawnPlacement placement))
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
                ParticipantId = participantId,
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
            bot.Deaths++;
            // Jitter respawns so a mortar that kills four bots doesn't produce a
            // synchronized four-body wave onto the same markers 5 s later.
            // Deterministic (§C7): keyed by bot seed and death ordinal.
            float jitter = 1.5f * NoiseUtil.Value3D(
                new Vector3(bot.Deaths * 3.1f, 7.7f, 0f), bot.Brain.Seed);
            bot.RespawnAt = now + respawnSeconds + jitter;
            bot.Actuator.Clear();
            // Freeze the corpse where it fell; renderers stay for the kill to read.
            if (bot.Avatar.motor != null) bot.Avatar.motor.enabled = false;
            var controller = bot.Avatar.GetComponent<CharacterController>();
            if (controller != null) controller.enabled = false;
        }

        void Respawn(BotEntry bot, float now)
        {
            bot.RespawnAt = -1f;
            if (bot.Avatar == null) return;

            var controller = bot.Avatar.GetComponent<CharacterController>();
            if (controller != null) controller.enabled = true;
            if (bot.Avatar.motor != null) bot.Avatar.motor.enabled = true;

            SpawnAllocator.TryAllocate(bot.Team, now, out SpawnPlacement placement);
            bot.Avatar.transform.SetPositionAndRotation(
                placement.Position, placement.Rotation);
            bot.Avatar.motor.Teleport(placement.Position, Vector3.zero);
            bot.Avatar.ApplyLoadout(LoadoutFor(bot.Role), refill: true);
        }
    }
}
