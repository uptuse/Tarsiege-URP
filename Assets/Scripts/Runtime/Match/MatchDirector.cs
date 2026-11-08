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

        [Tooltip("Begin the match as soon as the local Rider first spawns.")]
        public bool autoStart = true;

        [Tooltip("XP for bringing an enemy Key home and securing a Claim.")]
        public int captureXp = 300;

        [Tooltip("XP for winning the match.")]
        public int winXp = 500;

        [Tooltip("Play matches back-to-back when nobody in this process is watching " +
                 "(dedicated server, soak, unattended bot run).")]
        public bool loopUnattendedMatches = true;

        [Tooltip("Seconds between an unattended match ending and the next one starting.")]
        public float intermissionSeconds = 15f;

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
        /// Seconds left in the unattended intermission, or a negative value when none is
        /// running. Counted down from the SAME <c>deltaTime</c> that advances the match clock,
        /// deliberately: a second clock read here would be a second §C9 SIM001 finding in a
        /// simulation-classified file, and the intermission has no business running on a
        /// different timebase from the match it sits between.
        /// </summary>
        float _intermissionRemaining = -1f;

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

        /// <summary>
        /// THE NON-HUMAN RUN POLICY (BOT_PLAN.md T1.7).
        ///
        /// <para><see cref="ViewTeam"/> falls back to Alpha when nothing is bound, because a
        /// HUD needs an answer. Progression does not: an unattended bot match, a load-driver
        /// fleet or a soak would otherwise credit Alpha's captures and Alpha's win to whichever
        /// human last played on this machine, and <c>ProfileStore.Save</c> would write it to
        /// disk. So every profile-writing path asks this first, and "there is no local human"
        /// is answered by the binding, never by the fallback.</para>
        ///
        /// <para>Deliberately <c>LocalPlayerContext</c> rather than <c>TeamRoster.HasHuman</c>:
        /// the question is not "is a human in this match" but "is a human at THIS process's
        /// keyboard, so that this process's profile is theirs". A dedicated server hosting
        /// sixteen humans still has no profile to write.</para>
        /// </summary>
        public static bool HasLocalHuman => LocalPlayerContext.Avatar != null;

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
            TickAuthority(Time.deltaTime);
            PublishStageChanges();
        }

        /// <summary>
        /// The authoritative half of a frame, taking <paramref name="deltaTime"/> as an
        /// argument rather than reading the clock.
        ///
        /// <para>Split out of <c>Update</c> for two reasons, both real. It is the only clock
        /// read in this file, so keeping it to one call site keeps the §C9 SIM001 count where
        /// the ratchet recorded it. And a match lifecycle that only advances when Unity calls
        /// <c>Update</c> is a lifecycle no EditMode test can drive — which is exactly why "a
        /// dedicated server plays one match and then idles forever" was never caught.</para>
        /// </summary>
        internal void TickAuthority(float deltaTime)
        {
            if (!MatchAuthority.IsAuthority) return;

            MatchState before = _core.State;
            _core.Tick(deltaTime);
            if (before == MatchState.Active && _core.State == MatchState.Ended)
                OnMatchEnded();

            TickIntermission(deltaTime);
        }

        // ------------------------------------------------------------------ control

        /// <summary>Starts a fresh match under the given rules.</summary>
        public void StartMatch(MatchRules rules)
        {
            if (!MatchAuthority.IsAuthority) return;

            // Whoever started this match owns it now — a pending intermission is stale the
            // moment anything else starts one, and leaving it armed would restart the match a
            // few seconds after a human pressed Restart.
            _intermissionRemaining = -1f;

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

            // Abandon is terminal by intent — the front-door exit, and the path E8's overrun
            // ladder aborts through (TryAbort). Neither wants a new match fifteen seconds
            // later; a server that aborted itself for overruns must stay down, not loop.
            _intermissionRemaining = -1f;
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

            // Unconditional, because an abort can arrive while a match is already over and an
            // intermission is counting down — E8's ladder aborts a server that is failing, and
            // a failing server must not schedule itself another match.
            _intermissionRemaining = -1f;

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
            GameEvents.Notify(TeamUtil.DisplayName(taker.team) + " has the Key");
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
            GameEvents.Notify("Key loose");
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
            GameEvents.Notify("Key reset to the " + TeamUtil.DisplayName(flag.team) + " Relay");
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
            GameEvents.Notify(TeamUtil.DisplayName(scorer) + " Claim secured");
            // HasLocalHuman first: with nothing bound, ViewTeam falls back to Alpha, so an
            // unattended bot match would award every Alpha capture to the human profile.
            if (HasLocalHuman && scorer == ViewTeam)
                ProgressionHooks.Award(captureXp, "Claim secured");

            if (_core.State == MatchState.Ended) OnMatchEnded();
            return true;
        }

        // ------------------------------------------------------------------ world events

        void OnPowerChanged(Team team, bool powered)
        {
            if (!MatchAuthority.IsAuthority) return;
            _core.NotifyPower(team, powered);
            // F0029 note: the "power down — take the Key" beat lives in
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
            else if (name.IndexOf("Turret", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                     name.IndexOf("Sentry", System.StringComparison.OrdinalIgnoreCase) >= 0)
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

        /// <summary>
        /// The LOCAL player's avatar appeared. Kept because it is the offline path's trigger,
        /// but it is no longer the only one — see <see cref="NotifyParticipantAdmitted"/>.
        /// </summary>
        void OnPlayerSpawned(GameObject player) => TryAutoStart();

        /// <summary>
        /// A participant — human or bot — was admitted to <see cref="TeamRoster"/>.
        ///
        /// <para>THIS IS THE ZERO-HUMAN MATCH START (BOT_PLAN.md T1.6). Auto-start used to hang
        /// off <c>GameEvents.PlayerSpawned</c> alone, which is raised only by the avatar's own
        /// owner (<c>NetworkPlayerOwnership</c> raises it inside <c>if (ownsPresentation)</c>,
        /// and <c>RespawnManager</c> raises it for the offline local player). A dedicated server
        /// owns no presentation and has no local player, so nothing raised it, so a server whose
        /// clients are all bots or load drivers sat in Briefing forever with a full lobby — the
        /// clock never started, the flag stands never armed, and the run produced no match.</para>
        ///
        /// <para>Roster admission is the correct trigger because it is the one event every
        /// participant path passes through, and it happens on the authority before activation.
        /// Gating is unchanged: authority only, once only, and only when <c>autoStart</c> is
        /// set — a match started by the rules editor or by a lobby is still the caller's.</para>
        /// </summary>
        public void NotifyParticipantAdmitted() => TryAutoStart();

        void TryAutoStart()
        {
            if (!MatchAuthority.IsAuthority || !autoStart) return;

            // The intermission owns the next start. A player arriving eight seconds into a
            // fifteen-second break must not cut it short — that would restart the world under
            // the feet of everyone already waiting.
            if (IntermissionPending) return;

            // ONCE PER MATCH, NOT ONCE PER SESSION. `_started` used to latch for the life of
            // the process, which was invisible while the only trigger was the local player's
            // first spawn. It is not invisible on a server that finishes a match, empties out,
            // and then has to greet the next arrival with a match rather than a lobby that
            // never ends.
            if (_started && _core.State != MatchState.Ended) return;

            StartMatch(SettingsStore.Current.ToMatchRules());
        }

        /// <summary>True while the unattended loop is counting down to the next match.</summary>
        public bool IntermissionPending => _intermissionRemaining >= 0f;

        /// <summary>Seconds until the next unattended match, or −1 when none is scheduled.</summary>
        public float IntermissionRemaining => _intermissionRemaining;

        /// <summary>
        /// THE UNATTENDED MATCH LOOP (adversarial review F4).
        ///
        /// <para>Nothing authoritative ever started a second match. Every
        /// <c>StartMatch</c>/<c>RestartMatch</c> caller was a human surface — <c>MenuScreen</c>,
        /// <c>PauseScreen</c>, the playtest bridge — and none of them exists in a headless
        /// server build. So a dedicated server played exactly one match, reached its cap
        /// target, and then idled forever with a full lobby and a dead clock: a soak, a scale
        /// capture or a fleet run measured whatever happened in the first few minutes and then
        /// measured nothing at all.</para>
        ///
        /// <para><b>Why it is gated on there being no local human, not on being networked.</b>
        /// When somebody is watching, the results screen is theirs and the decision to play
        /// again is theirs — auto-restarting the world under an open results screen would be a
        /// regression, and a listen host is a human's session. "No local binding" is exactly
        /// the population that has nobody to ask.</para>
        ///
        /// <para><b>Why an empty roster schedules nothing.</b> A server with no participants
        /// looping matches forever burns a machine to simulate nobody. It waits instead, and
        /// the next admission starts a match through <see cref="TryAutoStart"/> — which is why
        /// that latch had to become per-match.</para>
        /// </summary>
        void ScheduleNextMatch()
        {
            _intermissionRemaining = -1f;

            if (!MatchAuthority.IsAuthority || !loopUnattendedMatches) return;
            if (HasLocalHuman) return;
            if (TeamRoster.Count == 0) return;

            // Never zero: a same-frame restart would re-enter StartMatch from inside
            // OnMatchEnded's own call stack.
            _intermissionRemaining = Mathf.Max(0.01f, intermissionSeconds);
        }

        void TickIntermission(float deltaTime)
        {
            if (_intermissionRemaining < 0f) return;

            _intermissionRemaining -= deltaTime;
            if (_intermissionRemaining > 0f) return;

            _intermissionRemaining = -1f;

            // Re-checked at the moment of firing rather than trusted from when it was
            // scheduled: fifteen seconds is long enough for every participant to leave, or for
            // a human to bind, and starting a match for nobody is the thing this loop exists
            // to avoid doing forever.
            if (HasLocalHuman || TeamRoster.Count == 0) return;

            StartMatch(SettingsStore.Current.ToMatchRules());
        }

        // ------------------------------------------------------------------ internals

        void OnMatchEnded()
        {
            ClearBait();
            BaseAlarmSystem.Instance?.SetLatched(false);
            RecordPersonalBest();

            bool won = HasLocalHuman &&
                       ((_core.Outcome == MatchOutcome.AlphaWin && ViewTeam == Team.Alpha) ||
                        (_core.Outcome == MatchOutcome.BetaWin && ViewTeam == Team.Beta));
            if (won) ProgressionHooks.Award(winXp, "Match won");

            GameEvents.RaiseMatchEnded(_core.Outcome);

            // Last, so the results beat, the XP and the event have all happened against the
            // match that just finished before anything schedules the next one.
            ScheduleNextMatch();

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
            // T1.7: an unattended run has no human whose best this could be. Without this an
            // offline bot-only soak would write raidsCompleted and bestRaidSeconds into the
            // profile of whoever owns the machine.
            if (!HasLocalHuman) return;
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
