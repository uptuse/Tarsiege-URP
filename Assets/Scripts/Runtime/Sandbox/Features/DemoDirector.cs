using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Stages the demo. Two responsibilities, both presentation/parameter-level:
    ///
    /// 1. A guided first-raid objective chain for brand-new pilots (xp == 0 and the
    ///    Guided intro setting on): ski → course → breach → flag → capture, told
    ///    through HUD alerts and compass pips. The ladder is tolerant — any
    ///    later-step event jumps forward, so a player who ignores the script never
    ///    fights it.
    ///
    /// 2. The pressure arc that makes the raid timer legible: as the clock runs
    ///    down, the bot defence thickens (OfflineBotDirector counts/difficulty), the
    ///    weather turns, and the combat music layer holds. Loss should feel earned,
    ///    not arbitrary.
    ///
    /// Owns no gameplay rules — it drives parameters other systems expose.
    /// </summary>
    public class DemoDirector : MonoBehaviour
    {
        enum Step { Ski, Course, Breach, TakeFlag, Capture, Done }

        Step _step = Step.Done;
        int _pip = -1;
        int _capturesAtStepStart;
        float _stormBase;
        bool _pressureHigh;
        int _betaBotsBase = -1;
        int _betaBotsWritten = -1;
        ISkyDirector _sky;

        void Start()
        {
            _sky = SkyHook.Director;
            bool guide = !Application.isBatchMode &&
                         !MatchAuthority.IsNetworked &&
                         SettingsStore.Current.guidedIntro &&
                         ProfileStore.Current.xp <= 0;
            _step = guide ? Step.Ski : Step.Done;
        }

        void OnEnable()
        {
            PracticeCourse.CourseStarted += OnCourseStarted;
            PracticeCourse.CourseFinished += OnCourseFinished;
            GameEvents.PowerChanged += OnPowerChanged;
            GameEvents.FlagStateChanged += OnFlagState;
            GameEvents.PlayerSpawned += OnPlayerSpawned;
        }

        void OnDisable()
        {
            PracticeCourse.CourseStarted -= OnCourseStarted;
            PracticeCourse.CourseFinished -= OnCourseFinished;
            GameEvents.PowerChanged -= OnPowerChanged;
            GameEvents.FlagStateChanged -= OnFlagState;
            GameEvents.PlayerSpawned -= OnPlayerSpawned;
            ClearPip();
        }

        // ------------------------------------------------------------------ guidance

        void OnPlayerSpawned(GameObject player)
        {
            // First spawn of a guided run kicks the opening prompt.
            if (_step == Step.Ski) Announce(Step.Ski);
        }

        void OnCourseStarted()
        {
            if (_step == Step.Ski) Advance(Step.Course);
        }

        void OnCourseFinished(float seconds)
        {
            if (_step <= Step.Course) Advance(Step.Breach);
        }

        void OnPowerChanged(Team team, bool powered)
        {
            var director = MatchDirector.Instance;
            Team enemy = director != null ? MatchCore.Opponent(director.ViewTeam) : Team.Beta;
            if (team == enemy && !powered && _step <= Step.Breach)
                Advance(Step.TakeFlag);
        }

        void OnFlagState(Team flagTeam, FlagCarryState state)
        {
            var director = MatchDirector.Instance;
            Team enemy = director != null ? MatchCore.Opponent(director.ViewTeam) : Team.Beta;
            if (flagTeam == enemy && state == FlagCarryState.Carried &&
                _step <= Step.TakeFlag)
                Advance(Step.Capture);
        }

        void Advance(Step step)
        {
            if (_step == Step.Done) return;
            _step = step;
            Announce(step);
        }

        void Announce(Step step)
        {
            var director = MatchDirector.Instance;
            Team view = director != null ? director.ViewTeam : Team.Alpha;
            Team enemy = MatchCore.Opponent(view);
            var core = director != null ? director.Core : null;
            if (_step == Step.Capture && core != null)
                _capturesAtStepStart = core.Stats(view).captures;

            string text;
            Transform target = null;
            switch (step)
            {
                case Step.Ski:
                    var course = FindAnyObjectByType<PracticeCourse>();
                    target = course != null ? course.transform : null;
                    text = "FIRST FLIGHT — hold SHIFT to Drift, SPACE to Fly. " +
                           "Reach the Lines.";
                    break;
                case Step.Course:
                    text = "Dive. Drift. Fly. Find a line through the gates.";
                    break;
                case Step.Breach:
                    var enemyStand = FlagStand.For(enemy);
                    target = enemyStand != null ? enemyStand.transform : null;
                    text = "CLAIM — cut " + TeamUtil.DisplayName(enemy) +
                           " power to open the Relay.";
                    break;
                case Step.TakeFlag:
                    var flag = CarryableFlag.For(enemy);
                    target = flag != null ? flag.transform : null;
                    text = "Power down. TAKE THE KEY.";
                    break;
                case Step.Capture:
                    var home = FlagStand.For(view);
                    target = home != null ? home.transform : null;
                    text = "Bring the Key home. SECURE THE CLAIM.";
                    break;
                default:
                    text = "First Flight complete. Every surface is movement.";
                    break;
            }

            var hud = UIRouter.Instance != null ? UIRouter.Instance.Hud : null;
            hud?.ShowAlert(text, 5f, Styles.Accent);
            GameEvents.Notify(text);

            ClearPip();
            if (target != null && hud != null)
                _pip = hud.AddCompassPip(target, Styles.XpGold);
        }

        void ClearPip()
        {
            if (_pip < 0) return;
            UIRouter.Instance?.Hud?.RemoveCompassPip(_pip);
            _pip = -1;
        }

        // ------------------------------------------------------------------ pressure

        void Update()
        {
            // Guided capture completion is a tally watch — the world only says "flag
            // went home", and only the tally distinguishes capture from return.
            var director = MatchDirector.Instance;
            MatchCore core = director != null ? director.Core : null;
            if (_step == Step.Capture && core != null &&
                core.Stats(director.ViewTeam).captures > _capturesAtStepStart)
            {
                _step = Step.Done;
                Announce(Step.Done);
                ClearPip();
            }

            UpdatePressure(core);
        }

        void UpdatePressure(MatchCore core)
        {
            var bots = OfflineBotDirector.Instance;
            bool active = core != null && core.State == MatchState.Active &&
                          core.Rules.HasTimeLimit && !MatchAuthority.IsNetworked;
            float frac = active
                ? Mathf.Clamp01(core.Remaining / core.Rules.timeLimitSeconds)
                : 1f;

            if (bots != null)
            {
                // Re-capture the base when someone else reconfigured the roster
                // since our last write (a 16v16 setup, an inspector edit, a test).
                // Pressure is a delta on top of the CURRENT roster, not on top of
                // whatever the count happened to be when this component woke —
                // holding the first-seen value silently reverted every external
                // change once the bot director began honouring live count edits.
                if (_betaBotsBase < 0 || bots.betaBots != _betaBotsWritten)
                    _betaBotsBase = bots.betaBots;
                int extra = !active ? 0 : frac < 0.25f ? 2 : frac < 0.5f ? 1 : 0;
                bots.betaBots = _betaBotsBase + extra;
                _betaBotsWritten = bots.betaBots;
                if (active && frac < 0.25f &&
                    bots.difficulty == OfflineBotDirector.Difficulty.Normal)
                    bots.difficulty = OfflineBotDirector.Difficulty.Hard;
            }

            bool high = active && frac < 0.25f;
            if (high != _pressureHigh)
            {
                _pressureHigh = high;
                if (high)
                {
                    _stormBase = _sky != null ? _sky.StormWeight01 : 0f;
                    UIRouter.Instance?.Hud?.ShowAlert(
                        "FINAL QUARTER — their defence is committing everything.",
                        4f, Styles.Warn);
                }
            }
            if (_sky != null)
            {
                float target = high ? Mathf.Max(_stormBase, 0.6f) : _stormBase;
                _sky.StormWeight01 = Mathf.MoveTowards(
                    _sky.StormWeight01, target, Time.deltaTime * 0.05f);
            }
            if (high)
                RuntimePresentationHooks.CombatMusic?.Invoke(4f);
        }
    }
}
