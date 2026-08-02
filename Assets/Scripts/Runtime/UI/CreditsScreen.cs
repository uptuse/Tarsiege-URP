using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace Tarsiege
{
    /// <summary>
    /// Third-party attribution, on its own UIDocument at sortingOrder 72 — the highest
    /// surface, above MenuScreen (70) and MultiplayerScreen (71), so it can be opened from
    /// either without a suspend dance.
    ///
    /// Entirely data-driven from the forged CreditsManifest. Nothing here is hardcoded:
    /// this screen is a legal surface, and a hand-maintained list in C# is exactly the
    /// thing that drifts out of date and starts asserting wrong licences. Adding a
    /// third-party source means editing CreditsForge's table and re-running ForgeCredits;
    /// CreditsTests fails if the two disagree.
    /// </summary>
    public class CreditsScreen : MonoBehaviour
    {
        public const float SortingOrder = 72f;

        public static CreditsScreen Instance { get; private set; }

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

        /// <summary>
        /// Idempotent teardown — see MenuScreen.ReleaseLayer. A destroyed screen that never
        /// released its bit strands MenuLayer permanently.
        /// </summary>
        void ReleaseLayer()
        {
            if (!IsOpen) return;
            IsOpen = false;
            MenuLayer.Set(MenuLayerId.Credits, false);
            MenuLayer.ApplyCapture();
        }

        void Update()
        {
            if (IsOpen && !_blockedLastFrame)
            {
                // Read directly: there is no PlayerInputRelay before the player spawns,
                // and this screen is reachable from the pre-spawn main menu.
                var kb = Keyboard.current;
                if (kb != null && kb.escapeKey.wasPressedThisFrame) Close();
            }

            _blockedLastFrame = MenuLayer.Above(MenuLayerId.Credits);
        }

        public void Open()
        {
            if (IsOpen) return;
            IsOpen = true;
            BuildUi();
            MenuLayer.Set(MenuLayerId.Credits, true);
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
            MenuLayer.Set(MenuLayerId.Credits, false);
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
            SkinLibrary.PanelChrome(_panel);
            // Definite pixel height + a geometry hook, the TuningScreen.cs:554-580 shape:
            // a ScrollView only clips inside a parent whose height is actually resolved.
            _panel.style.position = Position.Absolute;
            _panel.style.width = 640f;
            _panel.style.left = Length.Percent(50);
            _panel.style.translate = new Translate(Length.Percent(-50), 0);
            _panel.style.top = 40f;
            _panel.style.height = PanelHeightPx();
            _rootLayer.Add(_panel);

            _rootLayer.RegisterCallback<GeometryChangedEvent>(_ => ResizePanel());

            var title = Styles.Header("CREDITS & THIRD-PARTY CONTENT");
            title.style.flexShrink = 0f;
            _panel.Add(title);

            var scroll = new ScrollView(ScrollViewMode.Vertical);
            scroll.style.flexGrow = 1f;
            scroll.style.flexShrink = 1f;
            // minHeight 0 is what lets flex actually clip, and therefore what makes this
            // scroll at all. Without it the content just grows past the panel.
            scroll.style.minHeight = 0f;
            _panel.Add(scroll);

            BuildEntries(scroll);

            var closeRow = Styles.Row();
            closeRow.style.justifyContent = Justify.FlexEnd;
            closeRow.style.marginTop = 8f;
            closeRow.style.flexShrink = 0f;
            closeRow.Add(Styles.Button("CLOSE", Close));
            _panel.Add(closeRow);
        }

        void BuildEntries(VisualElement parent)
        {
            var manifest = CreditsManifest.Load();
            if (manifest == null || manifest.entries == null || manifest.entries.Length == 0)
            {
                var missing = Styles.Label(
                    "Credits data is missing. Run:\n"
                    + "Unity -batchmode -executeMethod Tarsiege.EditorBuild.Pipeline.ForgeCredits",
                    12, Styles.Warn);
                missing.style.whiteSpace = WhiteSpace.Normal;
                parent.Add(missing);
                return;
            }

            foreach (CreditsSection section in System.Enum.GetValues(typeof(CreditsSection)))
            {
                bool wroteHeader = false;
                foreach (var entry in manifest.entries)
                {
                    if (entry == null || entry.section != section) continue;

                    if (!wroteHeader)
                    {
                        var header = Styles.Header(SectionTitle(section));
                        header.style.marginTop = 12f;
                        parent.Add(header);
                        wroteHeader = true;
                    }

                    parent.Add(BuildEntry(entry));
                }
            }
        }

        static string SectionTitle(CreditsSection section)
        {
            switch (section)
            {
                case CreditsSection.Engine: return "ENGINE & PACKAGES";
                case CreditsSection.ThirdPartyArt: return "ART & AUDIO";
                case CreditsSection.ThirdPartyCode: return "CODE & SAMPLES";
                case CreditsSection.Tools: return "TOOLS";
                default: return section.ToString().ToUpperInvariant();
            }
        }

        static VisualElement BuildEntry(CreditsEntry entry)
        {
            var block = Styles.Column();
            block.style.marginBottom = 10f;

            var title = Styles.Label(entry.title, 13, Styles.Text, true);
            title.style.whiteSpace = WhiteSpace.Normal;
            block.Add(title);

            var author = Styles.Label(entry.author, 11, Styles.Accent);
            block.Add(author);

            if (!string.IsNullOrEmpty(entry.role))
            {
                var role = Styles.Label(entry.role, 11, Styles.TextDim);
                role.style.whiteSpace = WhiteSpace.Normal;
                block.Add(role);
            }

            // An unverified licence is shown as such rather than quietly omitted — stating
            // a licence we have not read would be worse than admitting we have not.
            bool unverified = !entry.licenseVerified;
            var license = Styles.Label(
                unverified ? "Licence not yet verified" : "Licence: " + entry.license,
                11, unverified ? Styles.Warn : Styles.TextDim);
            license.style.whiteSpace = WhiteSpace.Normal;
            block.Add(license);

            if (entry.requiresAttribution && !string.IsNullOrEmpty(entry.attribution))
            {
                var attribution = Styles.Label(entry.attribution, 11, Styles.Text);
                attribution.style.whiteSpace = WhiteSpace.Normal;
                attribution.style.marginTop = 2f;
                attribution.style.paddingLeft = 8f;
                attribution.style.borderLeftWidth = 2f;
                attribution.style.borderLeftColor = Styles.OutlineDim;
                block.Add(attribution);
            }

            if (!string.IsNullOrEmpty(entry.sourceUrl))
                block.Add(Styles.Label(entry.sourceUrl, 10, Styles.TextDim));

            return block;
        }

        float PanelHeightPx()
        {
            float h = _rootLayer != null && _rootLayer.resolvedStyle.height > 1f
                ? _rootLayer.resolvedStyle.height
                : Screen.height;
            return Mathf.Max(240f, h - 80f);
        }

        void ResizePanel()
        {
            if (_panel == null) return;
            _panel.style.height = PanelHeightPx();
        }
    }
}
