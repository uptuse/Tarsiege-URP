using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace Tarsiege
{
    /// <summary>
    /// Read-only control manual on its own UIDocument at sortingOrder 55 — above both
    /// of its openers (SettingsScreen 50, PauseScreen 45), below the front-end trio
    /// (Menu 70 / Multiplayer 71 / Credits 72), so no suspend dance is needed anywhere.
    ///
    /// Esc precedence is Controls = 45: above Settings (40) so the OPTIONS path unwinds
    /// Controls → Settings → menu one key at a time, below Menu (50) so a reopened
    /// front end outranks it.
    ///
    /// The table comes from <see cref="PlayerInputRelay.BindingCatalog"/> — the manual
    /// and the bindings live in the same file, which is what keeps them honest. This
    /// screen deliberately does not rebind; for the demo the catalog plus invert-Y and
    /// the two sensitivity sliders cover what players actually reach for.
    /// </summary>
    public class ControlsScreen : MonoBehaviour
    {
        public const float SortingOrder = 55f;

        public static ControlsScreen Instance { get; private set; }

        public bool IsOpen { get; private set; }

        UIDocument _doc;
        VisualElement _rootLayer;
        VisualElement _panel;
        bool _blockedLastFrame;

        void Awake()
        {
            Instance = this;

            _doc = GetComponent<UIDocument>();
            if (_doc == null) _doc = gameObject.AddComponent<UIDocument>();
            if (_doc.panelSettings == null)
                _doc.panelSettings = Resources.Load<PanelSettings>(TarsiegePaths.PanelSettings);
            _doc.sortingOrder = SortingOrder;
        }

        void OnDisable() => ReleaseLayer();

        void OnDestroy()
        {
            ReleaseLayer();
            if (Instance == this) Instance = null;
        }

        void ReleaseLayer()
        {
            if (!IsOpen) return;
            IsOpen = false;
            MenuLayer.Set(MenuLayerId.Controls, false);
            MenuLayer.ApplyCapture();
        }

        void Update()
        {
            if (IsOpen && !_blockedLastFrame)
            {
                // Read directly: there is no PlayerInputRelay before the player spawns,
                // and this screen is reachable from the pre-spawn main menu via OPTIONS.
                var kb = Keyboard.current;
                if (kb != null && kb.escapeKey.wasPressedThisFrame) Close();
            }

            _blockedLastFrame = MenuLayer.Above(MenuLayerId.Controls);
        }

        public void Open()
        {
            if (IsOpen) return;
            IsOpen = true;
            BuildUi();
            MenuLayer.Set(MenuLayerId.Controls, true);
            MenuLayer.ApplyCapture();
        }

        public void Close()
        {
            if (!IsOpen) return;
            IsOpen = false;
            if (_rootLayer != null)
            {
                _rootLayer.RemoveFromHierarchy();
                _rootLayer = null;
                _panel = null;
            }
            MenuLayer.Set(MenuLayerId.Controls, false);
            MenuLayer.ApplyCapture();
        }

        // ------------------------------------------------------------------- internals

        void BuildUi()
        {
            var root = _doc != null ? _doc.rootVisualElement : null;
            if (root == null) return;

            if (_rootLayer != null) _rootLayer.RemoveFromHierarchy();
            Styles.AbsoluteFill(root);   // zero-height-root defence (UIRouter.cs:74-77)

            _rootLayer = Styles.FullScreen();
            _rootLayer.pickingMode = PickingMode.Position;
            _rootLayer.style.backgroundColor = new Color(0f, 0f, 0f, 0.72f);
            root.Add(_rootLayer);

            _panel = Styles.Column();
            Styles.Panel(_panel);
            SkinLibrary.PanelChrome(_panel);   // no-op without the optional skin
            _panel.style.position = Position.Absolute;
            _panel.style.width = 620f;
            _panel.style.left = Length.Percent(50);
            _panel.style.top = Length.Percent(50);
            _panel.style.translate = new Translate(Length.Percent(-50), Length.Percent(-50));
            _panel.style.maxHeight = Length.Percent(88);
            _rootLayer.Add(_panel);

            var title = Styles.Header("CONTROLS");
            title.style.flexShrink = 0f;
            _panel.Add(title);

            var scroll = new ScrollView(ScrollViewMode.Vertical);
            scroll.style.flexGrow = 1f;
            scroll.style.flexShrink = 1f;
            scroll.style.minHeight = 0f;   // what lets flex actually clip (SettingsScreen)
            _panel.Add(scroll);

            string lastGroup = null;
            foreach (var (group, action, key, pad) in PlayerInputRelay.BindingCatalog())
            {
                if (group != lastGroup)
                {
                    lastGroup = group;
                    var header = Styles.Label(group, 12, Styles.Accent, true);
                    header.style.marginTop = 10f;
                    header.style.marginBottom = 4f;
                    scroll.Add(header);
                }

                var row = Styles.Row();
                row.style.alignItems = Align.Center;
                row.style.marginBottom = 2f;

                var name = Styles.Label(action, 12, Styles.Text);
                name.style.width = 250f;
                row.Add(name);

                var kb = Styles.Label(key, 12, Styles.Text, true);
                kb.style.width = 170f;
                row.Add(kb);

                var pd = Styles.Label(string.IsNullOrEmpty(pad) ? "—" : pad, 12,
                    Styles.TextDim);
                pd.style.flexGrow = 1f;
                row.Add(pd);

                scroll.Add(row);
            }

            var buttons = Styles.Row();
            buttons.style.justifyContent = Justify.FlexEnd;
            buttons.style.marginTop = 10f;
            buttons.style.flexShrink = 0f;
            buttons.Add(Styles.Button("CLOSE", Close));
            _panel.Add(buttons);
        }
    }
}
