using UnityEngine;
using UnityEngine.UIElements;
#if ENABLE_INPUT_SYSTEM
#endif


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
        Label _statusLine, _detailLine, _accoladeLine, _rulesSummary, _capValue, _timeValue;
        MatchRules _edit;
        Mode _mode;

        PlayerInputRelay _boundRelay;
        bool _blockedLastFrame;
        bool _contentHidden;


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

            if (IsOpen && HideKeyPressed()) ToggleOverlay();


            // Other Esc consumers close their own surfaces on the same event; use last
            // frame's state so we never reopen over something that just closed.
            // Pause is the precedence floor: it is the only screen that OPENS on Esc,
            // so it must lose to every other surface.
            _blockedLastFrame = MenuLayer.Above(MenuLayerId.Pause);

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
            if (_contentHidden)
            {
                ShowOverlay();
                return;
            }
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

        /// <summary>
        /// The offline end-of-match beat: ~1.2 real seconds at 0.4× under the sting
        /// and HUD banner, then the results screen. Lives here rather than in
        /// MatchDirector because timescale is presentation, not match logic.
        /// </summary>
        public void ShowResultsAfterBeat()
        {
            if (!isActiveAndEnabled || MatchAuthority.IsNetworked)
            {
                ShowResults();
                return;
            }
            StartCoroutine(EndBeatThenResults());
        }

        System.Collections.IEnumerator EndBeatThenResults()
        {
            _inEndBeat = true;
            Time.timeScale = 0.4f;
            yield return new WaitForSecondsRealtime(1.2f);
            _inEndBeat = false;
            if (!IsOpen) Time.timeScale = 1f;   // an Esc mid-beat froze it; leave that be
            ShowResults();
        }

        void Open(Mode mode)
        {
            _mode = mode;
            _edit = SettingsStore.Current.ToMatchRules();
            _contentHidden = false;
            BuildUi();
            if (!IsOpen)
            {
                IsOpen = true;
                MenuLayer.Set(MenuLayerId.Pause, true);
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
            MenuLayer.Set(MenuLayerId.Pause, false);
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
            // Never capture the end-beat's 0.4× as the restore value — RESUME after
            // an Esc during the beat would leave the whole game in slow motion.
            _restoreTimeScale = _inEndBeat ? 1f : Time.timeScale;
            Time.timeScale = 0f;
            _timeFrozen = true;
        }

        bool _inEndBeat;

        void RestoreTime()
        {
            if (!_timeFrozen) return;
            Time.timeScale = _restoreTimeScale <= 0f ? 1f : _restoreTimeScale;
            _timeFrozen = false;
        }

        /// <summary>
        /// Capture is derived from the whole MenuLayer stack, not from this screen alone
        /// — closing one surface must not re-lock the cursor while another is still up.
        /// The parameter is now redundant and kept only so call sites read unchanged.
        /// </summary>
        void SetInputCaptured(bool captured) => MenuLayer.ApplyCapture();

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

            // The personal record line only earns its place on the results screen.
            _accoladeLine = Styles.Label("", 12, Styles.XpGold);
            _accoladeLine.style.whiteSpace = WhiteSpace.Normal;
            _accoladeLine.style.marginBottom = 10f;
            string record = _mode == Mode.Results ? AccoladeSession.Summary() : null;
            _accoladeLine.text = record ?? "";
            _accoladeLine.style.display =
                record == null ? DisplayStyle.None : DisplayStyle.Flex;
            _panel.Add(_accoladeLine);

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
                row.Add(Styles.Button("HIDE UI · F7", HideOverlay));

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

            // Meta exits on their own row: they leave the match, so they should not sit
            // beside RESUME where a mis-click costs the run.
            var metaRow = Styles.Row();
            metaRow.style.justifyContent = Justify.FlexEnd;
            metaRow.style.marginTop = 6f;
            metaRow.Add(Styles.Button("CONTROLS", () => ControlsScreen.Instance?.Open()));
            metaRow.Add(Styles.Button("MAIN MENU", ReturnToMenu));
            metaRow.Add(Styles.Button("QUIT", Quit));
            _panel.Add(metaRow);
        }

        /// <summary>
        /// Close the loop back to the front end: silently end the raid, release the
        /// avatar, and reopen the boot menu. Order matters — Close() first so the
        /// pause layer and timescale are restored before the menu takes capture.
        /// </summary>
        static bool HideKeyPressed()
        {
            return ClientInputBackendRegistry.WasPressed(ClientShortcut.Diagnostics);
        }

        void ToggleOverlay()
        {
            if (_contentHidden) ShowOverlay();
            else HideOverlay();
        }

        void HideOverlay()
        {
            if (!IsOpen || _rootLayer == null) return;
            _contentHidden = true;
            _rootLayer.style.display = DisplayStyle.None;
        }

        void ShowOverlay()
        {
            _contentHidden = false;
            if (_rootLayer != null)
                _rootLayer.style.display = DisplayStyle.Flex;
        }

        void ReturnToMenu()
        {
            Close();
            MatchDirector.Instance?.AbandonMatch();
            SessionControl.Current?.Shutdown();
            (GameBootstrap.Instance?.SpawnHandler as RespawnManager)?.DespawnLocalAvatar();
            MenuScreen.Instance?.Open();
        }

        void Quit()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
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
            SettingsPresentation.Current?.Open();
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
