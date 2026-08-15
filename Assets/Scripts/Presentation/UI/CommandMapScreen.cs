using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace Tarsiege
{
    /// <summary>
    /// M toggles a full-map modal on its own UIDocument overlay: the MinimapSystem
    /// 1024 overview render with live icons (bases, turrets, sensors, vehicles,
    /// player, pings) projected via WorldToOverviewUv. Esc or M closes.
    /// </summary>
    public class CommandMapScreen : MonoBehaviour
    {
        public static CommandMapScreen Instance { get; private set; }

        public bool IsOpen { get; private set; }

        const float MapSize = 900f;

        UIDocument _doc;
        VisualElement _rootLayer;
        VisualElement _map;
        VisualElement _iconLayer;
        readonly List<VisualElement> _icons = new List<VisualElement>();

        PlayerInputRelay _boundRelay;

        void Awake()
        {
            Instance = this;
            _doc = gameObject.GetComponent<UIDocument>();
            if (_doc == null) _doc = gameObject.AddComponent<UIDocument>();
            if (_doc.panelSettings == null)
                _doc.panelSettings = Resources.Load<PanelSettings>(TarsiegePaths.PanelSettings);
            _doc.sortingOrder = 40f; // above HUD, below settings
        }

        void OnDisable() => BindRelay(null);

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        void Update()
        {
            var avatar = RegistryOf<PlayerAvatar>.Items.Count > 0
                ? RegistryOf<PlayerAvatar>.Items[0] : null;
            BindRelay(avatar != null ? avatar.relay : null);

            if (IsOpen) UpdateIcons();
        }

        void BindRelay(PlayerInputRelay relay)
        {
            if (ReferenceEquals(_boundRelay, relay)) return;
            if (_boundRelay != null)
            {
                _boundRelay.MapToggled -= OnMapToggled;
                _boundRelay.MenuToggled -= OnMenuToggled;
            }
            _boundRelay = relay;
            if (_boundRelay != null)
            {
                _boundRelay.MapToggled += OnMapToggled;
                _boundRelay.MenuToggled += OnMenuToggled;
            }
        }

        void OnMapToggled()
        {
            if (IsOpen)
            {
                Close();
                return;
            }
            if (MenuLayer.Above(MenuLayerId.CommandMap)) return;
            Open();
        }

        void OnMenuToggled()
        {
            // Must respect precedence, not close unconditionally: Tuning outranks this
            // screen and can sit above it, and without this guard a single Esc would
            // dismiss both surfaces at once.
            if (MenuLayer.Above(MenuLayerId.CommandMap)) return;
            if (IsOpen) Close();
        }

        public void Open()
        {
            if (IsOpen || MinimapSystem.Instance == null) return;
            IsOpen = true;
            MenuLayer.Set(MenuLayerId.CommandMap, true);
            MinimapSystem.Instance.SetOverviewActive(true);
            BuildUi();
            SetInputCaptured(true);
        }

        public void Close()
        {
            if (!IsOpen) return;
            IsOpen = false;
            if (MinimapSystem.Instance != null)
                MinimapSystem.Instance.SetOverviewActive(false);
            if (_rootLayer != null)
            {
                _rootLayer.RemoveFromHierarchy();
                _rootLayer = null;
                _map = null;
                _iconLayer = null;
                _icons.Clear();
            }
            MenuLayer.Set(MenuLayerId.CommandMap, false);
            SetInputCaptured(false);
        }

        /// <summary>
        /// Capture is derived from the whole MenuLayer stack, not from this screen alone
        /// — closing one surface must not re-lock the cursor while another is still up.
        /// The parameter is now redundant and kept only so call sites read unchanged.
        /// </summary>
        void SetInputCaptured(bool captured) => MenuLayer.ApplyCapture();

        void BuildUi()
        {
            var root = _doc != null ? _doc.rootVisualElement : null;
            if (root == null) return;

            _rootLayer = Styles.FullScreen();
            _rootLayer.pickingMode = PickingMode.Position;
            _rootLayer.style.backgroundColor = new Color(0f, 0f, 0f, 0.6f);
            _rootLayer.style.justifyContent = Justify.Center;
            _rootLayer.style.alignItems = Align.Center;
            root.Add(_rootLayer);

            var column = Styles.Column();
            column.style.alignItems = Align.Center;
            _rootLayer.Add(column);

            column.Add(Styles.Header("COMMAND MAP"));

            _map = new VisualElement();
            _map.style.width = MapSize;
            _map.style.height = MapSize;
            _map.style.backgroundImage =
                Background.FromRenderTexture(MinimapSystem.Instance.OverviewTexture);
            Styles.Border(_map, 1f, Styles.OutlineDim, 4f);
            column.Add(_map);

            _iconLayer = Styles.FullScreen();
            _iconLayer.pickingMode = PickingMode.Ignore;
            _map.Add(_iconLayer);

            var hint = Styles.Label("M / ESC — close", 11, Styles.TextDim);
            hint.style.marginTop = 8f;
            column.Add(hint);
        }

        // -------------------------------------------------------------------- icons

        void UpdateIcons()
        {
            if (_iconLayer == null || MinimapSystem.Instance == null) return;
            int used = 0;

            // Player wedge.
            var avatar = RegistryOf<PlayerAvatar>.Items.Count > 0
                ? RegistryOf<PlayerAvatar>.Items[0] : null;
            if (avatar != null)
                PlaceIcon(ref used, avatar.transform.position, Styles.Accent, 10f);

            // Hostile + friendly targetables (turrets, vehicles, sensors, deployables).
            var targets = RegistryOf<TargetableEntity>.Items;
            for (int i = 0; i < targets.Count; i++)
            {
                var t = targets[i];
                if (t == null || !t.IsAlive) continue;
                if (avatar != null && t.transform.root == avatar.transform.root) continue;
                Color c = TeamUtil.AccentColor(t.team);
                if (TeamUtil.IsHostile(Team.Alpha, t.team) &&
                    !SensorNetwork.Detects(Team.Alpha, t)) c.a = 0.35f;
                PlaceIcon(ref used, t.transform.position, c, 6f);
            }

            // Waypoints + pings.
            var waypoints = RegistryOf<Waypoint>.Items;
            for (int i = 0; i < waypoints.Count; i++)
                if (waypoints[i] != null)
                    PlaceIcon(ref used, waypoints[i].transform.position, Styles.Accent, 7f);

            var pings = RegistryOf<PingMarker>.Items;
            for (int i = 0; i < pings.Count; i++)
                if (pings[i] != null)
                    PlaceIcon(ref used, pings[i].transform.position, pings[i].Color, 9f);

            // Hide unused pooled icons.
            for (int i = used; i < _icons.Count; i++)
                _icons[i].style.display = DisplayStyle.None;
        }

        void PlaceIcon(ref int used, Vector3 world, Color color, float size)
        {
            VisualElement icon;
            if (used < _icons.Count)
            {
                icon = _icons[used];
            }
            else
            {
                icon = new VisualElement();
                icon.pickingMode = PickingMode.Ignore;
                icon.style.position = Position.Absolute;
                _icons.Add(icon);
                _iconLayer.Add(icon);
            }
            used++;

            Vector2 uv = MinimapSystem.Instance.WorldToOverviewUv(world);
            icon.style.display = DisplayStyle.Flex;
            icon.style.width = size;
            icon.style.height = size;
            icon.style.borderTopLeftRadius = size * 0.5f;
            icon.style.borderTopRightRadius = size * 0.5f;
            icon.style.borderBottomLeftRadius = size * 0.5f;
            icon.style.borderBottomRightRadius = size * 0.5f;
            icon.style.backgroundColor = color;
            icon.style.left = uv.x * MapSize - size * 0.5f;
            icon.style.top = (1f - uv.y) * MapSize - size * 0.5f;
        }
    }
}
