using System;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>Lifecycle of a single match.</summary>
    public enum MatchState
    {
        /// <summary>Built but not started; the clock is not running.</summary>
        Briefing,
        Active,
        Ended
    }

    public enum MatchOutcome { None, AlphaWin, BetaWin, Draw }

    /// <summary>
    /// What a given team is being asked to do right now. Derived from world state
    /// rather than advanced by hand, so a repaired generator or a dropped flag
    /// walks the objective backwards on its own.
    /// </summary>
    public enum RaidStage
    {
        /// <summary>The enemy still has power, so their flag is locked.</summary>
        BreachPower,
        TakeFlag,
        ReturnFlag,
        /// <summary>The match is over.</summary>
        Done
    }

    public enum FlagCarryState
    {
        AtStand,
        Carried,
        /// <summary>Lying in the field after a carrier died; recoverable by either side.</summary>
        Dropped
    }

    public enum RaidGrade { Bronze, Silver, Gold }

    /// <summary>
    /// Player-configurable win conditions. Zero means "unlimited" on both fields;
    /// with both unlimited the match is Endless and only ends when someone ends it.
    /// In a network session these are server-owned — clients request, they do not set.
    /// </summary>
    [Serializable]
    public struct MatchRules
    {
        /// <summary>Captures needed to win. 0 = unlimited.</summary>
        public int capTarget;

        /// <summary>Match length in seconds. 0 = unlimited.</summary>
        public float timeLimitSeconds;

        /// <summary>
        /// When set, clock expiry is a defensive hold: Beta wins the timeout outright
        /// unless Alpha already captured out. This is the offline raid's loss
        /// condition — the attacker beats the clock or loses to it. Symmetric modes
        /// leave it false and keep most-captures-wins.
        /// </summary>
        public bool timeoutFavorsDefender;

        public const int MaxCapTarget = 10;
        public const float MaxTimeLimitSeconds = 30f * 60f;

        public static MatchRules Default => new MatchRules { capTarget = 3, timeLimitSeconds = 0f };

        public bool HasCapTarget => capTarget > 0;
        public bool HasTimeLimit => timeLimitSeconds > 0f;
        public bool IsEndless => !HasCapTarget && !HasTimeLimit;

        public MatchRules Clamped() => new MatchRules
        {
            capTarget = Mathf.Clamp(capTarget, 0, MaxCapTarget),
            timeLimitSeconds = Mathf.Clamp(timeLimitSeconds, 0f, MaxTimeLimitSeconds),
            timeoutFavorsDefender = timeoutFavorsDefender
        };

        /// <summary>
        /// Plain-language summary for the setup screen. The two settings interact,
        /// so spelling the combination out is the difference between a player
        /// understanding the rules and guessing at them.
        /// </summary>
        public string Summary()
        {
            if (IsEndless) return "Endless";
            string caps = HasCapTarget ? "First to " + capTarget : null;
            string clock = HasTimeLimit
                ? Mathf.RoundToInt(timeLimitSeconds / 60f) + " minutes"
                : null;
            if (caps != null && clock != null) return caps + " or " + clock;
            return caps ?? clock;
        }
    }

    /// <summary>Per-team running totals. Value type: copied out, never aliased.</summary>
    [Serializable]
    public struct TeamStats
    {
        public int captures;
        public int generatorsDestroyed;
        public int turretsDestroyed;
        public int deaths;

        /// <summary>
        /// Seconds of dead time this team has accrued. Deliberately NOT subtracted
        /// from the shared match clock — see MatchCore.EffectiveTime.
        /// </summary>
        public float penaltySeconds;
    }

    /// <summary>
    /// Pure match rules: the clock, the state machine, per-team objective derivation
    /// and scoring. Free of scene, MonoBehaviour and networking dependencies so the
    /// whole mode is EditMode-testable without entering play mode, and so a future
    /// Networking/World/NetworkMatchState adapter can replicate it without
    /// Tarsiege.Runtime ever referencing Tarsiege.Networking.
    ///
    /// The core never reaches out for world state and never raises events.
    /// MatchDirector pushes changes in through the Notify* methods — and only when it
    /// holds authority — then reads Stage/State back out. That keeps the failure modes
    /// to arithmetic, which is what the tests can actually pin down.
    /// </summary>
    public sealed class MatchCore
    {
        /// <summary>
        /// What a death costs its team. Charged to that team's effective time and
        /// score rather than to the shared clock: with two teams playing against one
        /// match clock, letting one side's deaths shorten a shared timer is incoherent.
        /// A life counter was rejected outright — it turns a bad approach into a
        /// restart screen, where time pressure keeps players moving.
        /// </summary>
        public const float DeathTimePenalty = 45f;

        /// <summary>Per-capture pace thresholds for the offline grade.</summary>
        public const float GoldSeconds = 300f;
        public const float SilverSeconds = 480f;

        // Score weights. Captures dominate; objectives pay out whether or not the
        // match was won, so a losing run that gutted a base still reads as progress.
        const int PointsPerSecondLeft = 10;
        const int CapturePoints = 1000;
        const int GeneratorPoints = 250;
        const int TurretPoints = 100;
        const int DeathPenaltyPoints = 150;

        const int TeamSlots = 3; // Neutral / Alpha / Beta

        readonly TeamStats[] _stats = new TeamStats[TeamSlots];
        readonly FlagCarryState[] _flags = new FlagCarryState[TeamSlots];
        readonly bool[] _powered = new bool[TeamSlots];

        public MatchRules Rules { get; private set; }
        public MatchState State { get; private set; }
        public MatchOutcome Outcome { get; private set; }

        /// <summary>Shared wall-clock seconds since Begin(). Never adjusted by penalties.</summary>
        public float Elapsed { get; private set; }

        public MatchCore(MatchRules rules)
        {
            Rules = rules.Clamped();
            ResetWorldState();
        }

        public MatchCore() : this(MatchRules.Default) { }

        public bool IsOver => State == MatchState.Ended;

        /// <summary>
        /// Seconds left on the shared clock. Always positive-or-zero, and always
        /// float.PositiveInfinity when the rules carry no time limit — callers that
        /// display it must check Rules.HasTimeLimit first.
        /// </summary>
        public float Remaining => Rules.HasTimeLimit
            ? Mathf.Max(0f, Rules.timeLimitSeconds - Elapsed)
            : float.PositiveInfinity;

        public TeamStats Stats(Team team) => _stats[Index(team)];

        public FlagCarryState FlagOf(Team team) => _flags[Index(team)];

        public bool IsPowered(Team team) => _powered[Index(team)];

        /// <summary>
        /// A team's own elapsed time including its death penalties. This is what the
        /// offline grade and personal best are measured against, so dying still costs
        /// the player something real without corrupting a clock two teams share.
        /// </summary>
        public float EffectiveTime(Team team) => Elapsed + _stats[Index(team)].penaltySeconds;

        /// <summary>
        /// The live objective for one team. A carried flag outranks everything — once
        /// it is off the stand the enemy force field is irrelevant — and a dropped
        /// flag sends the team after it rather than back to the generators.
        /// </summary>
        public RaidStage StageFor(Team team)
        {
            // No objective exists outside a running match — including during Briefing,
            // or the HUD would announce "destroy the generators" before anyone started.
            if (State != MatchState.Active) return RaidStage.Done;
            Team enemy = Opponent(team);
            if (enemy == Team.Neutral) return RaidStage.Done;

            switch (FlagOf(enemy))
            {
                case FlagCarryState.Carried: return RaidStage.ReturnFlag;
                case FlagCarryState.Dropped: return RaidStage.TakeFlag;
            }
            return IsPowered(enemy) ? RaidStage.BreachPower : RaidStage.TakeFlag;
        }

        /// <summary>
        /// Whether the enemy may lift this flag right now. The authoritative gate for
        /// the whole mode: on its stand it is the owner's POWER state that decides, not
        /// their geometry, because players have jetpacks and can fly over any wall or
        /// door field. Placement is flavour; this is the rule.
        ///
        /// A dropped flag is already out of the base, so restoring power does not put
        /// it back under guard — it can be lifted wherever it fell.
        /// </summary>
        public bool CanTakeFlagOf(Team flagTeam)
        {
            switch (FlagOf(flagTeam))
            {
                case FlagCarryState.Carried: return false;
                case FlagCarryState.Dropped: return true;
                default: return !IsPowered(flagTeam);
            }
        }

        // ------------------------------------------------------------------ driving

        /// <summary>Briefing -> Active. No-op once the match has started.</summary>
        public void Begin()
        {
            if (State != MatchState.Briefing) return;
            State = MatchState.Active;
        }

        /// <summary>Advances the shared clock and ends the match when it runs out.</summary>
        public void Tick(float deltaTime)
        {
            if (State != MatchState.Active || deltaTime <= 0f) return;
            Elapsed += deltaTime;
            if (Rules.HasTimeLimit && Remaining <= 0f) EndOnTimeout();
        }

        /// <summary>Clears everything back to a fresh briefing under new rules.</summary>
        public void Restart(MatchRules rules)
        {
            Rules = rules.Clamped();
            State = MatchState.Briefing;
            Outcome = MatchOutcome.None;
            Elapsed = 0f;
            Array.Clear(_stats, 0, _stats.Length);
            ResetWorldState();
        }

        public void Restart() => Restart(Rules);

        /// <summary>Ends an in-progress match early (player quit an Endless run).</summary>
        public void EndNow()
        {
            if (State != MatchState.Active) return;
            EndOnTimeout();
        }

        // ------------------------------------------------------------------ notifications

        /// <summary>A member of <paramref name="team"/> died.</summary>
        public void NotifyDeath(Team team)
        {
            if (State != MatchState.Active) return;
            int i = Index(team);
            if (i == 0) return;
            _stats[i].deaths++;
            _stats[i].penaltySeconds += DeathTimePenalty;
        }

        public void NotifyPower(Team team, bool powered)
        {
            int i = Index(team);
            if (i != 0) _powered[i] = powered;
        }

        /// <summary><paramref name="destroyer"/> killed a generator belonging to the other side.</summary>
        public void NotifyGeneratorDestroyed(Team destroyer)
        {
            if (State != MatchState.Active) return;
            int i = Index(destroyer);
            if (i != 0) _stats[i].generatorsDestroyed++;
        }

        public void NotifyTurretDestroyed(Team destroyer)
        {
            if (State != MatchState.Active) return;
            int i = Index(destroyer);
            if (i != 0) _stats[i].turretsDestroyed++;
        }

        public void NotifyFlagState(Team flagTeam, FlagCarryState state)
        {
            int i = Index(flagTeam);
            if (i != 0) _flags[i] = state;
        }

        /// <summary>
        /// <paramref name="scorer"/> brought the enemy flag to their own stand. Only
        /// counts while that flag is actually being carried, so a stand trigger can
        /// fire freely without having to know the rules. The captured flag returns to
        /// its home stand — and note that nothing here heals the raided base.
        /// </summary>
        public void NotifyCaptured(Team scorer)
        {
            if (State != MatchState.Active) return;
            Team enemy = Opponent(scorer);
            if (enemy == Team.Neutral) return;
            if (FlagOf(enemy) != FlagCarryState.Carried) return;

            _flags[Index(enemy)] = FlagCarryState.AtStand;
            _stats[Index(scorer)].captures++;

            if (Rules.HasCapTarget && _stats[Index(scorer)].captures >= Rules.capTarget)
            {
                State = MatchState.Ended;
                Outcome = scorer == Team.Alpha ? MatchOutcome.AlphaWin : MatchOutcome.BetaWin;
            }
        }

        // ------------------------------------------------------------------ scoring

        /// <summary>
        /// A team's score. Captures dominate; objectives pay regardless of outcome;
        /// deaths bite but never invert the total. The time term only applies when the
        /// rules carry a limit — there is no "time left" in an untimed match.
        /// </summary>
        public int Score(Team team)
        {
            TeamStats s = Stats(team);
            int total = s.captures * CapturePoints
                        + s.generatorsDestroyed * GeneratorPoints
                        + s.turretsDestroyed * TurretPoints
                        - s.deaths * DeathPenaltyPoints;
            if (Rules.HasTimeLimit)
                total += Mathf.RoundToInt(Remaining) * PointsPerSecondLeft;
            return Mathf.Max(0, total);
        }

        /// <summary>
        /// Offline pace grade, measured on effective time per capture rather than on
        /// score: a player can act on "beat five minutes a cap"; they cannot act on a
        /// point total. Returns false when the rules set no capture target, because
        /// there is then no pace to grade against.
        /// </summary>
        public bool TryGrade(Team team, out RaidGrade grade)
        {
            grade = RaidGrade.Bronze;
            if (!Rules.HasCapTarget) return false;

            float perCap = EffectiveTime(team) / Rules.capTarget;
            grade = perCap <= GoldSeconds ? RaidGrade.Gold
                  : perCap <= SilverSeconds ? RaidGrade.Silver
                  : RaidGrade.Bronze;
            return true;
        }

        // ------------------------------------------------------------------ presentation

        /// <summary>
        /// One-line objective for the HUD. Lives here rather than in HudScreen so the
        /// wording is covered by the same tests that cover the transitions.
        /// </summary>
        public static string ObjectiveText(RaidStage stage, Team enemy) => stage switch
        {
            RaidStage.BreachPower => "Cut " + TeamUtil.DisplayName(enemy) + " power to unseal the Key",
            RaidStage.TakeFlag => "Take the Key from the " + TeamUtil.DisplayName(enemy) + " Relay",
            RaidStage.ReturnFlag => "Bring the Key to the " + TeamUtil.DisplayName(Opponent(enemy)) + " Relay",
            _ => ""
        };

        /// <summary>
        /// Short stage name for the persistent HUD chip — "where am I in the raid",
        /// readable at a glance without parsing the objective sentence.
        /// </summary>
        public static string StageLabel(RaidStage stage) => stage switch
        {
            RaidStage.BreachPower => "STAGE 1 — CUT POWER",
            RaidStage.TakeFlag => "STAGE 2 — TAKE THE KEY",
            RaidStage.ReturnFlag => "STAGE 3 — RUN IT HOME",
            _ => ""
        };

        /// <summary>
        /// The transition announcement, as distinct from <see cref="ObjectiveText"/>.
        /// The 2026-08-02 playtest showed the objective sentence being re-alerted on
        /// every stage change directly above the identical sentence in the objective
        /// strip — two copies of the same words read as a redraw, not as a beat, and
        /// the player never registered that anything had changed. This is the short,
        /// loud version: what just HAPPENED, then what to do about it.
        /// </summary>
        public static string StageBeatText(RaidStage stage, Team enemy) => stage switch
        {
            RaidStage.BreachPower => "KEY SEALED — CUT " +
                                     TeamUtil.DisplayName(enemy).ToUpperInvariant() + " POWER",
            RaidStage.TakeFlag => "POWER DOWN — TAKE THE KEY",
            RaidStage.ReturnFlag => "KEY TAKEN — BRING IT HOME",
            _ => ""
        };

        public static string GradeLabel(RaidGrade grade) => grade switch
        {
            RaidGrade.Gold => "GOLD",
            RaidGrade.Silver => "SILVER",
            _ => "BRONZE"
        };

        /// <summary>M:SS for the HUD clock and the results screen.</summary>
        public static string FormatTime(float seconds)
        {
            if (float.IsInfinity(seconds)) return "--:--";
            if (seconds < 0f) seconds = 0f;
            int whole = Mathf.FloorToInt(seconds);
            return (whole / 60) + ":" + (whole % 60).ToString("00");
        }

        public static Team Opponent(Team team) => team switch
        {
            Team.Alpha => Team.Beta,
            Team.Beta => Team.Alpha,
            _ => Team.Neutral
        };

        // ------------------------------------------------------------------ internals

        static int Index(Team team)
        {
            int i = (int)team;
            return i >= 0 && i < TeamSlots ? i : 0;
        }

        void ResetWorldState()
        {
            for (int i = 0; i < TeamSlots; i++)
            {
                _flags[i] = FlagCarryState.AtStand;
                // Both bases start intact, so both start powered.
                _powered[i] = true;
            }
        }

        /// <summary>
        /// Clock expiry, and the early-end path. Most captures wins; a tie is a draw.
        /// This covers score-attack (no capture target) with the same rule, including
        /// the 0-0 case.
        /// </summary>
        void EndOnTimeout()
        {
            State = MatchState.Ended;
            if (Rules.timeoutFavorsDefender)
            {
                // The raid rule: reaching the cap ends the match through NotifyCaptured
                // long before this runs, so surviving to the whistle IS the defence's win.
                Outcome = MatchOutcome.BetaWin;
                return;
            }
            int alpha = _stats[Index(Team.Alpha)].captures;
            int beta = _stats[Index(Team.Beta)].captures;
            Outcome = alpha > beta ? MatchOutcome.AlphaWin
                    : beta > alpha ? MatchOutcome.BetaWin
                    : MatchOutcome.Draw;
        }
    }
}
