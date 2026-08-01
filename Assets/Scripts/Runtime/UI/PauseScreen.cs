using UnityEngine;
using UnityEngine.UIElements;

namespace Tarsiege
{
    /// <summary>
    /// The Esc screen: match setup, pause, and results in one surface.
    ///
    /// Collapsing results into the pause menu rather than shipping a separate modal
    /// means a player sees one consistent place for "what are the rules and how did I
    /// do", and can re-open Esc after a run to review it instead of losing the summary
    /// to a dismissed dialog.
    ///
    /// Lives on its own UIDocument below SettingsScreen's (so Settings, opened from
    /// here, draws on top) and deliberately not on UIRouter's modal layer, keeping
    /// feature UI decoupled from HUD code — the same call SettingsScreen makes.
    /// </summary>
    public class PauseScreen : MonoBehaviour
    {
        public static PauseScreen Instance { get; private set; }

        public bool IsOpen { get; private set; }

        enum Mode { Setup, Paused, Results }

        UIDocument _doc;
        VisualElement _rootLayer;
        VisualElement _panel;
        Label _statusLine, _detailLine, _rulesSummary, _capValue, _timeValue;
        MatchRules _edit;
        Mode _mode;

        PlayerInputRelay _boundRelay;
        bool _blockedLastFrame;

        /// <summary>Saved so closing restores whatever the game was running at.</summary>
        float _restoreTimeScale = 1f;
        bool _timeFrozen;

        void Awake()
        {
            Instance = this;
            _doc = GetComponent<UIDocument>();
            if (_doc == null) _doc = gameObject.AddComponent<UIDocument>();
            if (_doc.panelSettings == null)
                _doc.panelSettings = Resources.Load<PanelSettings>(TarsiegePaths.PanelSettings);
            // Above the HUD, below SettingsScreen (50), which opens from this screen.
            _doc.sortingOrder = 45f;
        }

        void OnDestroy()
        {
            RestoreTime();
            if (Instance == this) Instance = null;
        }

        void OnDisable()
        {
            RestoreTime();
            BindRelay(null);
        }

        void Update()
        {
            BindRelay(LocalPlayerContext.Avatar != null ? LocalPlayerContext.Avatar.relay : null);

            // Other Esc consumers close their own surfaces on the same event; use last
            // frame's state so we never reopen over something that just closed.
            _blockedLastFrame =
                (UIRouter.Instance != null && UIRouter.Instance.AnyModalOpen) ||
                (SettingsScreen.Instance != null && SettingsScreen.Instance.IsOpen) ||
                (CommandMapScreen.Instance != null && CommandMapScreen.Instance.IsOpen) ||
                PhotoMode.Active;

            // A networked session keeps running while this is up, so the readout must.
            if (IsOpen && MatchAuthority.IsNetworked) RefreshStatus();
        }

        void BindRelay(PlayerInputRelay relay)
        {
            if (ReferenceEquals(_boundRelay, relay)) return;
            if (_boundRelay != null) _boundRelay.MenuToggled -= OnMenuToggled;
            _boundRelay = relay;
            if (_boundRelay != null) _boundRelay.MenuToggled += OnMenuToggled;
        }

        void OnMenuToggled()
        {
            if (_blockedLastFrame) return;
            if (IsOpen) Close();
            else Open();
        }

        // ------------------------------------------------------------------ open/close

        public void Open()
        {
            var director = MatchDirector.Instance;
            Open(director != null && director.MatchRunning ? Mode.Paused
               : director != null && director.Core.IsOver ? Mode.Results
               : Mode.Setup);
        }

        /// <summary>Called by MatchDirector the moment a match resolves.</summary>
        public void ShowResults() => Open(Mode.Results);

        void Open(Mode mode)
        {
            _mode = mode;
            _edit = SettingsStore.Current.ToMatchRules();
            BuildUi();
            if (!IsOpen)
            {
                IsOpen = true;
                SetInputCaptured(true);
                FreezeTime();
            }
        }

        public void Close()
        {
            if (!IsOpen) return;
            IsOpen = false;
            if (_rootLayer != null)
            {
                _rootLayer.RemoveFromHierarchy();
                _rootLayer = null;
            }
            SetInputCaptured(false);
            RestoreTime();
        }

        /// <summary>
        /// Freezing is legal offline only. In a session the world belongs to the
        /// server and one client's menu must never stop it.
        /// </summary>
        void FreezeTime()
        {
            if (_timeFrozen || MatchAuthority.IsNetworked) return;
            _restoreTimeScale = Time.timeScale;
            Time.timeScale = 0f;
            _timeFrozen = true;
        }

        void RestoreTime()
        {
            if (!_timeFrozen) return;
            Time.timeScale = _restoreTimeScale <= 0f ? 1f : _restoreTimeScale;
            _timeFrozen = false;
        }

        void SetInputCaptured(bool captured)
        {
            UnityEngine.Cursor.lockState = captured ? CursorLockMode.None : CursorLockMode.Locked;
            UnityEngine.Cursor.visible = captured;
            var avatar = LocalPlayerContext.Avatar;
            if (avatar != null && avatar.relay != null)
                avatar.relay.SetGameplayEnabled(!captured);
        }

        // ------------------------------------------------------------------ UI build

        void BuildUi()
        {
            var root = _doc != null ? _doc.rootVisualElement : null;
            if (root == null) return;

            if (_rootLayer != null) _rootLayer.RemoveFromHierarchy();

            _rootLayer = Styles.FullScreen();
            _rootLayer.pickingMode = PickingMode.Position;
            _rootLayer.style.backgroundColor = new Color(0f, 0f, 0f, 0.55f);
            _rootLayer.style.justifyContent = Justify.Center;
            _rootLayer.style.alignItems = Align.Center;
            root.Add(_rootLayer);

            _panel = Styles.Column();
            Styles.Panel(_panel);
            _panel.style.width = 520f;
            _rootLayer.Add(_panel);

            _panel.Add(Styles.Header(_mode == Mode.Results ? "RAID COMPLETE" : "RAID"));

            _statusLine = Styles.Label("", 17, Styles.Accent, true);
            _statusLine.style.marginBottom = 2f;
            _panel.Add(_statusLine);

            _detailLine = Styles.Label("", 12, Styles.TextDim);
            _detailLine.style.whiteSpace = WhiteSpace.Normal;
            _detailLine.style.marginBottom = 12f;
            _panel.Add(_detailLine);

            BuildRulesEditor();
            BuildButtons();
            RefreshStatus();
        }

        void BuildRulesEditor()
        {
            bool editable = MatchAuthority.IsAuthority;

            var title = Styles.Label("MATCH RULES", 12, Styles.TextDim, true);
            title.style.letterSpacing = 2f;
            title.style.marginBottom = 6f;
            _panel.Add(title);

            // Capture target: a stepper, because the meaningful range is 0-10 and a
            // slider would make "unlimited" fiddly to land on.
            var capRow = Styles.Row();
            capRow.style.alignItems = Align.Center;
            capRow.style.marginBottom = 6f;
            var capName = Styles.Label("Captures to win", 12, Styles.Text);
            capName.style.width = 190f;
            capRow.Add(capName);
            if (editable) capRow.Add(Styles.Button("-", () => StepCaps(-1)));
            _capValue = Styles.Label("", 13, Styles.Text, true);
            _capValue.style.width = 90f;
            _capValue.style.unityTextAlign = TextAnchor.MiddleCenter;
            capRow.Add(_capValue);
            if (editable) capRow.Add(Styles.Button("+", () => StepCaps(1)));
            _panel.Add(capRow);

            var timeRow = Styles.Row();
            timeRow.style.alignItems = Align.Center;
            timeRow.style.marginBottom = 6f;
            var timeName = Styles.Label("Time limit", 12, Styles.Text);
            timeName.style.width = 190f;
            timeRow.Add(timeName);
            var slider = new Slider(0f, MatchRules.MaxTimeLimitSeconds / 60f)
            {
                value = _edit.timeLimitSeconds / 60f
            };
            slider.style.flexGrow = 1f;
            slider.SetEnabled(editable);
            slider.RegisterValueChangedCallback(evt =>
            {
                _edit.timeLimitSeconds = Mathf.Round(evt.newValue) * 60f;
                CommitRules();
            });
            timeRow.Add(slider);
            _timeValue = Styles.Label("", 12, Styles.TextDim);
            _timeValue.style.width = 70f;
            _timeValue.style.unityTextAlign = TextAnchor.MiddleRight;
            timeRow.Add(_timeValue);
            _panel.Add(timeRow);

            // The two settings interact, so spell the combination out rather than
            // leaving the player to infer it.
            _rulesSummary = Styles.Label("", 12, Styles.Accent);
            _rulesSummary.style.marginBottom = 12f;
            _panel.Add(_rulesSummary);

            RefreshRules();
        }

        void BuildButtons()
        {
            var row = Styles.Row();
            row.style.justifyContent = Justify.FlexEnd;
            row.style.marginTop = 4f;

            var director = MatchDirector.Instance;
            bool canControl = MatchAuthority.IsAuthority && director != null;

            if (_mode == Mode.Paused)
            {
                row.Add(Styles.Button("RESUME", Close));
                if (canControl) row.Add(Styles.Button("RESTART", Restart));
                if (canControl && director.Core.Rules.IsEndless)
                    row.Add(Styles.Button("END RUN", EndRun));
            }
            else
            {
                if (canControl)
                    row.Add(Styles.Button(_mode == Mode.Results ? "RUN IT BACK" : "START RAID",
                                          Restart));
                row.Add(Styles.Button("CLOSE", Close));
            }

            row.Add(Styles.Button("SETTINGS", OpenSettings));
            _panel.Add(row);
        }

        // ------------------------------------------------------------------ actions

        void StepCaps(int delta)
        {
            _edit.capTarget = Mathf.Clamp(_edit.capTarget + delta, 0, MatchRules.MaxCapTarget);
            CommitRules();
        }

        void CommitRules()
        {
            _edit = _edit.Clamped();
            var data = SettingsStore.Current.Clone();
            data.SetMatchRules(_edit);
            SettingsStore.Save(data);
            RefreshRules();
        }

        void Restart()
        {
            MatchDirector.Instance?.StartMatch(_edit);
            Close();
        }

        void EndRun()
        {
            MatchDirector.Instance?.EndMatch();
            Open(Mode.Results);
        }

        void OpenSettings()
        {
            Close();
            SettingsScreen.Instance?.Open();
        }

        // ------------------------------------------------------------------ readout

        void RefreshRules()
        {
            if (_capValue != null)
                _capValue.text = _edit.HasCapTarget ? _edit.capTarget.ToString() : "Unlimited";
            if (_timeValue != null)
                _timeValue.text = _edit.HasTimeLimit
                    ? Mathf.RoundToInt(_edit.timeLimitSeconds / 60f) + " min"
                    : "Off";
            if (_rulesSummary != null) _rulesSummary.text = _edit.Summary();
        }

        void RefreshStatus()
        {
            if (_statusLine == null) return;
            var director = MatchDirector.Instance;
            if (director == null)
            {
                _statusLine.text = "No match director in the scene";
                _detailLine.text = "";
                return;
            }

            MatchCore core = director.Core;
            Team view = director.ViewTeam;
            TeamStats stats = core.Stats(view);

            if (_mode == Mode.Results)
            {
                _statusLine.text = OutcomeHeadline(core.Outcome, view);
                _detailLine.text = ResultsDetail(core, view, stats);
                return;
            }

            if (core.State != MatchState.Active)
            {
                _statusLine.text = "No raid in progress";
                _detailLine.text = "Start one to put an objective on the board.";
                return;
            }

            _statusLine.text = MatchCore.ObjectiveText(
                core.StageFor(view), MatchCore.Opponent(view));

            string caps = core.Rules.HasCapTarget
                ? "Captures " + stats.captures + " / " + core.Rules.capTarget
                : "Captures " + stats.captures;
            string clock = core.Rules.HasTimeLimit
                ? "   Time left " + MatchCore.FormatTime(core.Remaining)
                : "";
            _detailLine.text = caps + clock + "   Elapsed " +
                               MatchCore.FormatTime(core.EffectiveTime(view));
        }

        static string OutcomeHeadline(MatchOutcome outcome, Team view)
        {
            if (outcome == MatchOutcome.Draw) return "DRAW";
            bool won = (outcome == MatchOutcome.AlphaWin && view == Team.Alpha) ||
                       (outcome == MatchOutcome.BetaWin && view == Team.Beta);
            return won ? "VICTORY" : "DEFEAT";
        }

        static string ResultsDetail(MatchCore core, Team view, TeamStats stats)
        {
            string line = "Captures " + stats.captures +
                          "   Time " + MatchCore.FormatTime(core.EffectiveTime(view)) +
                          "   Deaths " + stats.deaths +
                          "\nGenerators " + stats.generatorsDestroyed +
                          "   Turrets " + stats.turretsDestroyed +
                          "   Score " + core.Score(view);

            if (core.TryGrade(view, out RaidGrade grade))
                line += "   Grade " + MatchCore.GradeLabel(grade);

            float best = ProfileStore.Current.bestRaidSeconds;
            if (best >= 0f) line += "\nPersonal best " + MatchCore.FormatTime(best);
            return line;
        }
    }
}
