using UnityEngine;
using UnityEngine.UIElements;

namespace Tarsiege
{
    /// <summary>
    /// Main menu / intro, on its own UIDocument at sortingOrder 70 — above every in-game
    /// overlay (Tuning is the highest at 60) because the menu must cover the world rather
    /// than float inside it. Its own GameObject because UIDocument is
    /// [DisallowMultipleComponent] (SceneForge.cs:473-475).
    ///
    /// It owns the boot gate: Awake sets GameBootstrap.HoldForMenu so the player is not
    /// spawned and the cursor is not locked until the menu is dismissed.
    ///
    /// Esc is read from Keyboard.current directly rather than from
    /// PlayerInputRelay.MenuToggled. That is not a style choice — the relay lives on the
    /// player prefab (RespawnManager.cs:46), so with the spawn held there is no
    /// MenuToggled event in existence at the main menu.
    /// </summary>
    public class MenuScreen : MonoBehaviour
    {
        public const float SortingOrder = 70f;

        public static MenuScreen Instance { get; private set; }

        /// <summary>Uncheck to boot straight into the world (benchmarks, capture runs).</summary>
        public bool showAtBoot = true;

        public bool IsOpen { get; private set; }

        UIDocument _doc;
        VisualElement _rootLayer;
        VisualElement _panel;

        /// <summary>The document root the current tree was built onto, so Update can tell
        /// a genuine root swap from a healthy frame.</summary>
        VisualElement _builtOnRoot;

        bool _blockedLastFrame;
        ISettingsPresentation _hookedSettings;

        void Awake()
        {
            Instance = this;

            _doc = GetComponent<UIDocument>();
            if (_doc == null) _doc = gameObject.AddComponent<UIDocument>();
            if (_doc.panelSettings == null)
                _doc.panelSettings = Resources.Load<PanelSettings>(TarsiegePaths.PanelSettings);
            _doc.sortingOrder = SortingOrder;

            // Awake beats every Start, so the gate is set before GameBootstrap.Start runs.
            // Batch mode is a dedicated-server, smoke or capture run and must never stop
            // at a menu.
            if (ShouldShow) GameBootstrap.HoldForMenu = true;
        }

        bool ShouldShow => showAtBoot && !Application.isBatchMode;

        void Start()
        {
            if (ShouldShow) Open();
        }

        void OnDisable() => ReleaseLayer();

        void OnDestroy()
        {
            UnhookSettings();
            ReleaseLayer();
            if (Instance == this) Instance = null;
        }

        /// <summary>
        /// Idempotent teardown. The open bit is otherwise released only through Dismiss, so
        /// disabling or destroying this object while it is up would strand a surface that no
        /// longer exists: AnyOpen stays true forever, every Esc consumer stays blocked, and
        /// the cursor stays unlocked with gameplay input disabled.
        /// </summary>
        void ReleaseLayer()
        {
            // UIDocument can replace its root while entering Play Mode or rebuilding its
            // panel. Never trust IsOpen or the cached element as proof that no visual
            // remains: an orphaned live-root tree can otherwise cover gameplay after the
            // state bit has already been released.
            IsOpen = false;
            UnhookSettings();
            RemoveVisualTree();
            MenuLayer.Set(MenuLayerId.Menu, false);
            MenuLayer.ApplyCapture();
        }

        void RemoveVisualTree()
        {
            if (_rootLayer != null)
                _rootLayer.RemoveFromHierarchy();

            // This UIDocument is exclusively owned by MenuScreen. Clearing the current
            // root is the authoritative cleanup when _rootLayer belongs to an older root
            // generation (the exact state that produced the frozen-looking menu).
            var liveRoot = _doc != null ? _doc.rootVisualElement : null;
            liveRoot?.Clear();

            _rootLayer = null;
            _panel = null;
            _builtOnRoot = null;
        }
        void Update()
        {
            // UIDocument REPLACES rootVisualElement when sortingOrder changes, and Awake
            // sets it. This screen is the only one that builds during Start — the others
            // build in Open() on a user click, long after the document has settled — so it
            // is the only one that can attach its tree to a root that is then thrown away.
            // The symptom is silent and total: the tree exists, every element reports
            // visible, and resolvedStyle is NaN because the orphaned root is in no panel,
            // so absolutely nothing draws. Rebuild whenever the tree is not on the CURRENT
            // root. Same defence-in-depth as UIRouter.Update re-running BuildTree.
            // Keyed on root IDENTITY, not on attachment: a guard that retried while the
            // root stayed detached would rebuild every frame forever. This fires once per
            // genuine root swap and then goes quiet.
            if (IsOpen && _doc != null && !ReferenceEquals(_builtOnRoot, _doc.rootVisualElement))
                BuildUi();

            // MenuScreen is the root surface and deliberately swallows Esc: there is
            // nothing beneath it to fall back to. The snapshot is kept so the shape
            // matches its peers and a future "Esc = quit prompt" is a one-line change.
            _blockedLastFrame = MenuLayer.Above(MenuLayerId.Menu);
        }

        // ------------------------------------------------------------------ public API

        public void Open()
        {
            if (IsOpen) return;
            IsOpen = true;
            BuildUi();
            MenuLayer.Set(MenuLayerId.Menu, true);
            UIRouter.Instance?.SetHudVisible(false);
            MenuLayer.ApplyCapture();
        }

        /// <summary>Dismiss for good and hand the world to the player.</summary>
        public void StartPlay() => Dismiss(true);

        /// <summary>
        /// Dismiss without spawning — a network session owns spawning, and instantiating
        /// locally would leave a second, unowned avatar in the scene.
        /// </summary>
        public void ReleaseForSession() => Dismiss(false);

        /// <summary>
        /// Hide without tearing down, and drop out of the Esc ladder, so a screen that
        /// draws BELOW this document can be seen and can own the key. Exactly one screen
        /// needs this: SettingsScreen at sortingOrder 50.
        /// </summary>
        public void Suspend()
        {
            if (_rootLayer != null) _rootLayer.style.display = DisplayStyle.None;
            MenuLayer.Set(MenuLayerId.Menu, false);
        }

        public void Resume()
        {
            if (!IsOpen) return;
            if (_rootLayer != null) _rootLayer.style.display = DisplayStyle.Flex;
            MenuLayer.Set(MenuLayerId.Menu, true);

            // Mandatory. SettingsScreen.Close() runs its own capture path on the way out,
            // and without this the menu comes back with a hidden, locked cursor — which is
            // invisible until you actually click OPTIONS and then CLOSE.
            MenuLayer.ApplyCapture();
        }

        // ------------------------------------------------------------------- internals

        void Dismiss(bool spawnLocalPlayer)
        {
            if (!IsOpen) return;
            IsOpen = false;

            UnhookSettings();
            RemoveVisualTree();

            MenuLayer.Set(MenuLayerId.Menu, false);
            UIRouter.Instance?.SetHudVisible(true);

            GameBootstrap.Instance?.BeginPlay(spawnLocalPlayer);

            // A reopened menu (MAIN MENU from pause) dismisses long after BeginPlay
            // latched PlayStarted, so hand spawning to the handler directly and start a
            // fresh raid — StartMatch resets the world, so the new run begins clean.
            if (spawnLocalPlayer && LocalPlayerContext.Avatar == null &&
                GameBootstrap.Instance != null && GameBootstrap.Instance.PlayStarted)
            {
                GameBootstrap.Instance.SpawnHandler?.SpawnInitialPlayer();
                MatchDirector.Instance?.RestartMatch();
            }

            // AFTER BeginPlay: that locks the cursor itself, and if anything else is still
            // open the stack must win.
            MenuLayer.ApplyCapture();
        }

        void BuildUi()
        {
            var root = _doc != null ? _doc.rootVisualElement : null;
            if (root == null) return;

            if (_rootLayer != null) _rootLayer.RemoveFromHierarchy();
            _builtOnRoot = root;

            // Defence-in-depth for the zero-height-root bug: a degenerate theme can leave
            // the document root at 0x0 and collapse the whole layout (UIRouter.cs:74-77).
            Styles.AbsoluteFill(root);

            _rootLayer = Styles.FullScreen();
            _rootLayer.pickingMode = PickingMode.Position;
            _rootLayer.style.backgroundColor = new Color(0f, 0f, 0f, 0.25f);
            _rootLayer.style.justifyContent = Justify.Center;
            _rootLayer.style.alignItems = Align.FlexStart;
            _rootLayer.style.paddingLeft = Length.Percent(6f);
            root.Add(_rootLayer);

            _panel = Styles.Column();
            Styles.Panel(_panel);
            SkinLibrary.PanelChrome(_panel);   // no-op without the optional skin
            // 560 rather than 380: the skin frame is a 2.4:1 landscape ornament, and a
            // wider panel keeps its nine-slice centre closer to the source aspect. Also
            // simply reads better with the letter-spaced wordmark.
            _panel.style.width = 560f;
            _panel.style.paddingTop = 22f;
            _panel.style.paddingBottom = 22f;
            _rootLayer.Add(_panel);

            BuildBranding(_panel);
            BuildButtons(_panel);
        }

        void BuildBranding(VisualElement parent)
        {
            var title = Styles.Label("LET GRAVITY WAIT", 32, Styles.Accent, true);
            title.style.unityTextAlign = TextAnchor.MiddleCenter;
            title.style.letterSpacing = 3.5f;
            Styles.Shadow(title);
            parent.Add(title);

            var subtitle = Styles.Label("EVERY SURFACE IS MOVEMENT.", 11, Styles.TextDim, true);
            subtitle.style.unityTextAlign = TextAnchor.MiddleCenter;
            subtitle.style.letterSpacing = 2.5f;
            subtitle.style.marginTop = 5f;
            parent.Add(subtitle);

            var movementLine = Styles.Label("DIVE.  DRIFT.  FLY.", 10, Styles.Accent);
            movementLine.style.unityTextAlign = TextAnchor.MiddleCenter;
            movementLine.style.letterSpacing = 2f;
            movementLine.style.marginTop = 4f;
            movementLine.style.marginBottom = 16f;
            parent.Add(movementLine);

            var rule = new VisualElement();
            rule.style.height = 1f;
            rule.style.backgroundColor = Styles.OutlineDim;
            rule.style.marginBottom = 16f;
            parent.Add(rule);
        }

        void BuildButtons(VisualElement parent)
        {
            parent.Add(WideButton("PLAY", StartPlay));
            parent.Add(WideButton("MULTIPLAYER", OpenMultiplayer));
            parent.Add(WideButton("OPTIONS", OpenOptions));
            parent.Add(WideButton("CREDITS", OpenCredits));

            var quit = WideButton("QUIT", Quit);
            quit.style.marginTop = 16f;
            quit.style.color = Styles.TextDim;
            parent.Add(quit);
        }

        static Button WideButton(string text, System.Action onClick)
        {
            var b = Styles.Button(text, onClick);
            b.style.width = Length.Percent(100);
            b.style.height = 34f;
            b.style.marginTop = 6f;
            b.style.letterSpacing = 2f;
            return b;
        }

        void OpenMultiplayer()
        {
            // Draws at 71, above this document — no suspend needed, and leaving the menu
            // visible behind it is the better look anyway.
            MultiplayerScreen.Instance?.Open();
        }

        void OpenCredits() => CreditsScreen.Instance?.Open();

        void OpenOptions()
        {
            ISettingsPresentation settings = SettingsPresentation.Current;
            if (settings == null) return;

            // SettingsScreen draws at 50, BELOW this document at 70, so it would open
            // behind an opaque backdrop. Suspending is what makes it visible.
            Suspend();
            HookSettings(settings);
            settings.Open();
        }

        void HookSettings(ISettingsPresentation settings)
        {
            if (_hookedSettings != null) return;
            settings.Closed += OnSettingsClosed;
            _hookedSettings = settings;
        }

        /// <summary>
        /// Unsubscribes from the instance we actually subscribed to. Resolving
        /// SettingsScreen.Instance here instead would detach from whatever happens to be
        /// current — if the original screen was replaced, the real subscription leaks and
        /// the suspended menu never resumes.
        /// </summary>
        void UnhookSettings()
        {
            if (_hookedSettings == null) return;
            _hookedSettings.Closed -= OnSettingsClosed;
            _hookedSettings = null;
        }

        void OnSettingsClosed()
        {
            UnhookSettings();
            Resume();
        }

        void Quit()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }
    }
}
