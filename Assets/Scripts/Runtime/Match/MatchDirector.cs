using UnityEngine;
using Tarsiege.Simulation;

namespace Tarsiege
{
    /// <summary>
    /// Runs the raid. Owns the <see cref="MatchCore"/>, feeds it world events, and is
    /// the ONLY thing permitted to change match state — and then only while
    /// <see cref="MatchAuthority.IsAuthority"/> holds. Flags and stands ask; this
    /// decides. That is the "clients request actions, the server validates and
    /// performs" rule from docs/MULTIPLAYER_DESIGN.md §C11, and it costs nothing
    /// offline because the offline authority always answers yes.
    ///
    /// Authoritative state is read back through this component rather than pushed out
    /// as static events. Only one-shot presentation beats go through GameEvents.
    /// </summary>
    public class MatchDirector : MonoBehaviour, IAuthoritativeMatchTermination
    {
        public static MatchDirector Instance { get; private set; }

        [Tooltip("Begin the match as soon as the local player first spawns.")]
        public bool autoStart = true;

        [Tooltip("XP for bringing an enemy flag home.")]
        public int captureXp = 300;

        [Tooltip("XP for winning the match.")]
        public int winXp = 500;

        /// <summary>
        /// Root of every per-match deterministic stream (§C7). §C8 wants this frozen into
        /// an immutable per-match <c>SimulationConfig</c> alongside the rest of the
        /// network-sensitive content; that config is Phase A2 work, so this is its interim
        /// home. When it lands, the seed moves and this field goes away.
        /// </summary>
        const ulong DefaultSeedBase = 0x5EED7A251E6EUL;

        MatchCore _core;
        RaidStage _lastStage = RaidStage.Done;
        Team _lastViewTeam = Team.Neutral;
        TargetableEntity _baitedCarrier;
        bool _started;
        ulong _seedBase = DefaultSeedBase;
        int _matchOrdinal;

        /// <summary>
        /// The seed the current match's deterministic streams hang off. Derived from the
        /// seed base and the match ordinal, so restarting advances it — two matches in one
        /// session should not spawn identically — while a session replayed from the same
        /// base reproduces both exactly.
        /// </summary>
        public ulong MatchSeed { get; private set; }

        /// <summary>Test hook: pins the seed base so a fixture can assert exact sequences.</summary>
        public void SetSeedBase(ulong seedBase)
        {
            _seedBase = seedBase;
            _matchOrdinal = 0;
        }

        /// <summary>Read-only for HUD and the pause screen. Never mutate from outside.</summary>
        public MatchCore Core => _core;

        /// <summary>The team the local UI is reporting for.</summary>
        public Team ViewTeam =>
            LocalPlayerContext.Avatar != null ? LocalPlayerContext.Avatar.team : Team.Alpha;

        public RaidStage ViewStage => _core.StageFor(ViewTeam);

        public bool MatchRunning => _core.State == MatchState.Active;

        // ------------------------------------------------------------------ lifecycle

        void Awake()
        {
            Instance = this;
            _core = new MatchCore(SettingsStore.Current.ToMatchRules());

            // Seed the spawn epoch here, not in StartMatch: GameBootstrap spawns the player
            // from Start, and StartMatch is triggered *by* that spawn — so the very first
            // allocation would otherwise run against seed 0 while every later one ran
            // against the match seed. Every Awake precedes every Start, so this is ordered
            // without touching script execution order.
            MatchSeed = DeterministicRng.Mix(_seedBase);
            SpawnAllocator.Reset(MatchSeed);
        }

        void OnDestroy()
        {
            ClearBait();
            if (Instance == this) Instance = null;
        }

        void OnEnable()
        {
            GameEvents.PowerChanged += OnPowerChanged;
            GameEvents.ObjectDestroyed += OnObjectDestroyed;
            GameEvents.PlayerSpawned += OnPlayerSpawned;
            SyncPowerFromWorld();
        }

        void OnDisable()
        {
            GameEvents.PowerChanged -= OnPowerChanged;
            GameEvents.ObjectDestroyed -= OnObjectDestroyed;
            GameEvents.PlayerSpawned -= OnPlayerSpawned;
        }

        void Update()
        {
            if (MatchAuthority.IsAuthority)
            {
                MatchState before = _core.State;
                _core.Tick(Time.deltaTime);
                if (before == MatchState.Active && _core.State == MatchState.Ended)
                    OnMatchEnded();
            }

            PublishStageChanges();
        }

        // ------------------------------------------------------------------ control

        /// <summary>Starts a fresh match under the given rules.</summary>
        public void StartMatch(MatchRules rules)
        {
            if (!MatchAuthority.IsAuthority) return;
            ClearBait();
            AccoladeSession.Clear();
            _core.Restart(rules);

            MatchSeed = DeterministicRng.Mix(_seedBase ^ (ulong)(uint)_matchOrdinal);
            _matchOrdinal++;

            // Physically restore the map before reading any world state back into the core.
            // Order matters: the reset repairs generators, which raises PowerChanged, which
            // is what SyncPowerFromWorld below then observes. Reversing the two would seed
            // the core from the *previous* match's wreckage.
            //
            // Skipped on the very first start of a session — nothing has happened to the
            // world yet, and respawning the player would discard the avatar that
            // GameBootstrap has only just placed.
            MatchWorldReset.Report reset = default;
            bool didReset = _started;
            if (didReset) reset = MatchWorldReset.Run(MatchSeed);
            else SpawnAllocator.Reset(MatchSeed);

            ReturnAllFlags();
            _core.Begin();
            _started = true;
            SyncPowerFromWorld();
            ApplyEscalation();
            _lastStage = RaidStage.Done; // force a stage announcement next frame

            if (didReset) Debug.Log($"[MatchDirector] World reset for restart — {reset}");
        }

        /// <summary>Restarts with whatever the player currently has configured.</summary>
        public void RestartMatch() => StartMatch(SettingsStore.Current.ToMatchRules());

        /// <summary>Ends an in-progress match early — the Endless exit.</summary>
        public void EndMatch()
        {
            if (!MatchAuthority.IsAuthority || _core.State != MatchState.Active) return;
            _core.EndNow();
            OnMatchEnded();
        }

        /// <summary>
        /// Ends an in-progress match with no results presentation, no XP and no
        /// personal-best recording — the "return to the front end" exit. Flags return
        /// home first so a carried flag cannot be destroyed with the departing avatar;
        /// the rest of the world is left as-is because the next StartMatch resets it.
        /// </summary>
        public void AbandonMatch()
        {
            if (!MatchAuthority.IsAuthority || _core.State != MatchState.Active) return;
            _core.EndNow();
            ClearBait();
            ReturnAllFlags();
            BaseAlarmSystem.Instance?.SetLatched(false);
        }

public bool TryAbort(
            SimTick completedTick,
            string reasonCode,
            out MatchAbortReceipt receipt)
        {
            bool wasActive = _core != null && _core.State == MatchState.Active;
            if (!MatchAuthority.IsAuthority || string.IsNullOrWhiteSpace(reasonCode))
            {
                receipt = new MatchAbortReceipt(
                    completedTick, reasonCode, wasActive, matchEnded: false);
                return false;
            }

            if (wasActive)
                AbandonMatch();

            bool ended = _core == null || _core.State != MatchState.Active;
            receipt = new MatchAbortReceipt(
                completedTick, reasonCode, wasActive, ended);
            return ended;
        }


        // ------------------------------------------------------------------ flag requests

        /// <summary>Returns true when the pickup was granted and applied.</summary>
        public bool RequestPickup(CarryableFlag flag, TargetableEntity taker)
        {
            if (!MatchAuthority.IsAuthority || flag == null || taker == null) return false;
            if (_core.State != MatchState.Active) return false;
            if (!TeamUtil.IsHostile(flag.team, taker.team)) return false;
            if (!_core.CanTakeFlagOf(flag.team)) return false;

            flag.ApplyCarried(taker);
            _core.NotifyFlagState(flag.team, FlagCarryState.Carried);
            SetBait(taker);

            BaseAlarmSystem.Instance?.SetLatched(true);
            GameEvents.RaiseFlagStateChanged(flag.team, FlagCarryState.Carried);
            GameEvents.Notify(flag.team + " flag taken");
            return true;
        }

        /// <summary>The carrier died or vanished; the flag falls where they stood.</summary>
        public void RequestDrop(CarryableFlag flag)
        {
            if (!MatchAuthority.IsAuthority || flag == null) return;
            if (flag.State != FlagCarryState.Carried) return;

            flag.ApplyDropped();
            _core.NotifyFlagState(flag.team, FlagCarryState.Dropped);
            ClearBait();

            BaseAlarmSystem.Instance?.SetLatched(false);
            GameEvents.RaiseFlagStateChanged(flag.team, FlagCarryState.Dropped);
            GameEvents.Notify(flag.team + " flag dropped");
        }

        /// <summary>
        /// Sends a dropped flag home — either because a friendly touched it, or
        /// because its timer ran out (<paramref name="byActor"/> null).
        /// </summary>
        public bool RequestReturn(CarryableFlag flag, TargetableEntity byActor)
        {
            if (!MatchAuthority.IsAuthority || flag == null) return false;
            if (flag.State != FlagCarryState.Dropped) return false;
            if (byActor != null && byActor.team != flag.team) return false;

            flag.ApplyHome();
            _core.NotifyFlagState(flag.team, FlagCarryState.AtStand);

            GameEvents.RaiseFlagStateChanged(flag.team, FlagCarryState.AtStand);
            GameEvents.Notify(flag.team + " flag returned");
            return true;
        }

        /// <summary>A carrier reached their own stand with an enemy flag.</summary>
        public bool RequestCapture(FlagStand stand, CarryableFlag flag)
        {
            if (!MatchAuthority.IsAuthority || stand == null || flag == null) return false;
            if (_core.State != MatchState.Active) return false;
            if (flag.State != FlagCarryState.Carried) return false;

            Team scorer = stand.team;
            int before = _core.Stats(scorer).captures;
            _core.NotifyCaptured(scorer);
            if (_core.Stats(scorer).captures == before) return false; // core refused

            flag.ApplyHome();
            ClearBait();
            BaseAlarmSystem.Instance?.SetLatched(false);
            ApplyEscalation();

            GameEvents.RaiseFlagStateChanged(flag.team, FlagCarryState.AtStand);
            GameEvents.Notify(scorer + " captured the " + flag.team + " flag");
            if (scorer == ViewTeam) ProgressionHooks.Award(captureXp, "Flag captured");

            if (_core.State == MatchState.Ended) OnMatchEnded();
            return true;
        }

        // ------------------------------------------------------------------ world events

        void OnPowerChanged(Team team, bool powered)
        {
            if (!MatchAuthority.IsAuthority) return;
            _core.NotifyPower(team, powered);
            // F0029 note: the "force field DOWN — flag vulnerable" beat lives in
            // HudScreen.OnPowerChanged (presentation), not here — §C9 keeps new
            // GameEvents traffic out of simulation-classified files.
        }

        void OnObjectDestroyed(Health victim, DamageInfo info)
        {
            if (!MatchAuthority.IsAuthority || victim == null) return;

            if (victim.category == HealthCategory.Player)
            {
                _core.NotifyDeath(victim.team);
                return;
            }

            // Objective credit goes to whoever landed the blow, not to a fixed team.
            if (victim.category != HealthCategory.BaseObject) return;
            if (!TeamUtil.IsHostile(victim.team, info.sourceTeam)) return;

            string name = victim.displayName ?? "";
            if (name.IndexOf("Generator", System.StringComparison.OrdinalIgnoreCase) >= 0)
                _core.NotifyGeneratorDestroyed(info.sourceTeam);
            else if (name.IndexOf("Turret", System.StringComparison.OrdinalIgnoreCase) >= 0)
                _core.NotifyTurretDestroyed(info.sourceTeam);
        }

        // ── WHY THERE IS NO RETIRED-VICTIM HANDLER HERE (D-2.5) ──────────────────────────
        //
        // R27bis asks both kill-feed consumers to handle the retired path. HudScreen does.
        // THIS ONE MUST NOT, and the reason is a fact about the content rather than a
        // preference: the only categories this director scores are Player and BaseObject, and
        // EVERY prefab in both carries `destroyOnDeath: 0` — the disabled-repairable pattern.
        // Generator, BaseTurret, ForceField, ForceField_Large, InventoryStation,
        // PulseSensorMast, VehicleStation and Player all stay in the world at 0 hp, so none of
        // them ever unbinds, none of them ever gets a tombstone, and a retired handler here
        // could not be reached by anything. `destroyOnDeath: 1` belongs to deployables,
        // vehicles, the drone and the sandbox dummy — none of which this director scores.
        //
        // Writing it anyway cost something real: the two GameEvents subscription lines took
        // this file from 16 to 18 SIM004 findings and REGRESSED the Roslyn ratchet, which is a
        // gate a bundle may not raise. So the dead handler was removed rather than the budget,
        // and MatchDirectorRetiredScoringTests pins the premise — if a future prefab flips a
        // Player or BaseObject to destroyOnDeath: 1, that test fails and says that objective
        // credit for it now needs a consumer, and that the consumer may not be a new static
        // GameEvents subscription in a simulation-classified file (SIM004: "raise it on the
        // world instead").

        void OnPlayerSpawned(GameObject player)
        {
            if (!MatchAuthority.IsAuthority || _started || !autoStart) return;
            StartMatch(SettingsStore.Current.ToMatchRules());
        }

        // ------------------------------------------------------------------ internals

        void OnMatchEnded()
        {
            ClearBait();
            BaseAlarmSystem.Instance?.SetLatched(false);
            RecordPersonalBest();

            bool won = (_core.Outcome == MatchOutcome.AlphaWin && ViewTeam == Team.Alpha) ||
                       (_core.Outcome == MatchOutcome.BetaWin && ViewTeam == Team.Beta);
            if (won) ProgressionHooks.Award(winXp, "Match won");

            GameEvents.RaiseMatchEnded(_core.Outcome);

            // Offline, the results screen gives the moment a beat (brief slow motion
            // under the sting and HUD banner) before opening. Presentation owns that
            // — timescale theatrics have no business in match logic. A session shows
            // results immediately: one client's drama must never stretch the server.
            if (!MatchAuthority.IsNetworked)
                PauseScreen.Instance?.ShowResultsAfterBeat();
            else
                PauseScreen.Instance?.ShowResults();
        }

        /// <summary>
        /// Personal best is a local, default-rules, offline statistic. Recording it for
        /// custom rules or for a networked match would compare things that are not
        /// comparable.
        /// </summary>
        void RecordPersonalBest()
        {
            if (MatchAuthority.IsNetworked) return;
            if (_core.Outcome == MatchOutcome.Draw) return;

            Team view = ViewTeam;
            bool won = (_core.Outcome == MatchOutcome.AlphaWin && view == Team.Alpha) ||
                       (_core.Outcome == MatchOutcome.BetaWin && view == Team.Beta);
            if (!won) return;

            MatchRules defaults = MatchRules.Default;
            if (_core.Rules.capTarget != defaults.capTarget || _core.Rules.HasTimeLimit) return;

            var profile = ProfileStore.Current;
            float time = _core.EffectiveTime(view);
            profile.raidsCompleted++;
            if (profile.bestRaidSeconds < 0f || time < profile.bestRaidSeconds)
                profile.bestRaidSeconds = time;
            ProfileStore.Save(profile);
        }

        /// <summary>Beta's defences stiffen for every capture Alpha has taken off them.</summary>
        void ApplyEscalation() =>
            BaseAlarmSystem.Instance?.SetEscalation(_core.Stats(Team.Alpha).captures);

        /// <summary>
        /// Makes the flag carrier the priority target for hostile turrets by reusing
        /// TurretBrain's existing decoy-bait hook — no changes to targeting logic.
        /// </summary>
        void SetBait(TargetableEntity carrier)
        {
            _baitedCarrier = carrier;
            TurretBrain.PreferredTarget = carrier;
        }

        /// <summary>
        /// Only clears the bait if it is still ours. The companion drone's decoy mode
        /// writes the same field, and stomping it here would silently break decoys.
        /// </summary>
        void ClearBait()
        {
            if (_baitedCarrier != null && TurretBrain.PreferredTarget == _baitedCarrier)
                TurretBrain.PreferredTarget = null;
            _baitedCarrier = null;
        }

        void ReturnAllFlags()
        {
            var flags = RegistryOf<CarryableFlag>.Items;
            for (int i = 0; i < flags.Count; i++)
            {
                if (flags[i] == null) continue;
                flags[i].ApplyHome();
                _core.NotifyFlagState(flags[i].team, FlagCarryState.AtStand);
            }
        }

        /// <summary>
        /// Seeds power state from the live PowerNetwork. Needed because the core starts
        /// optimistic (both bases intact) and a match may be started after a base has
        /// already been damaged.
        /// </summary>
        void SyncPowerFromWorld()
        {
            _core.NotifyPower(Team.Alpha, PowerNetwork.IsPowered(Team.Alpha));
            _core.NotifyPower(Team.Beta, PowerNetwork.IsPowered(Team.Beta));
        }

        void PublishStageChanges()
        {
            Team view = ViewTeam;
            RaidStage stage = _core.StageFor(view);
            if (stage == _lastStage && view == _lastViewTeam) return;

            _lastStage = stage;
            _lastViewTeam = view;
            GameEvents.RaiseMatchStageChanged(view, stage);

            // The beat, not the objective sentence: the strip already carries the
            // sentence, and alerting the same words on top of it read as a redraw
            // rather than as a transition (playtest F0029 "surface stage progression").
            // Reaching the flag is the payoff moment of the mode, so it rings positive
            // rather than in the default warning amber.
            if (stage != RaidStage.Done)
                UIRouter.Instance?.Hud?.ShowAlert(
                    MatchCore.StageBeatText(stage, MatchCore.Opponent(view)), 4f,
                    stage == RaidStage.BreachPower ? Styles.Warn : Styles.Positive);
        }
    }
}
