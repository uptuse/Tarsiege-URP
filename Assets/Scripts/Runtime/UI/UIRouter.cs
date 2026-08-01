using UnityEngine;
using UnityEngine.UIElements;

namespace Tarsiege
{
    /// <summary>
    /// Single owner of the UI: builds the whole visual tree in C# on the scene's UIDocument,
    /// drives the HUD every frame, and arbitrates modal screens (inventory / vehicle menu)
    /// together with cursor lock and gameplay-input enablement.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public class UIRouter : MonoBehaviour
    {
        public static UIRouter Instance { get; private set; }

        UIDocument _doc;
        VisualElement _hudLayer;
        VisualElement _modalLayer;
        HudScreen _hud;
        InventoryScreen _inventory;
        VehicleMenuScreen _vehicleMenu;

        PlayerAvatar _avatar;
        PlayerInputRelay _boundRelay;
        bool _modalOpen;
        bool _hudVisible = true;

        public bool AnyModalOpen => _modalOpen;

        /// <summary>The always-on HUD; features push minimap RT / alerts / pips through this.</summary>
        public HudScreen Hud => _hud;

        public bool HudVisible => _hudVisible;

        void Awake()
        {
            Instance = this;
            _doc = GetComponent<UIDocument>();
            if (_doc != null && _doc.panelSettings == null)
                _doc.panelSettings = Resources.Load<PanelSettings>(TarsiegePaths.PanelSettings);
        }

        void OnEnable()
        {
            GameEvents.PlayerSpawned += OnPlayerSpawned;
            BuildTree();
        }

        void OnDisable()
        {
            GameEvents.PlayerSpawned -= OnPlayerSpawned;
            BindRelay(null);
            if (_hud != null)
            {
                _hud.Dispose();
                _hud = null;
            }
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        void BuildTree()
        {
            if (_doc == null) return;
            var root = _doc.rootVisualElement;
            if (root == null) return; // panel not attached yet; retried from Update

            root.Clear();
            root.pickingMode = PickingMode.Ignore;

            // Defense-in-depth for the zero-height-root bug: a degenerate theme (empty
            // ThemeStyleSheet) leaves the root without the default flex sizing, collapsing
            // the whole layout to 0x0 at the top edge. Pin the root to all four edges so
            // the HUD lays out full-screen no matter what the theme resolves to.
            Styles.AbsoluteFill(root);

            _hudLayer = Styles.FullScreen();
            _hudLayer.style.display = _hudVisible ? DisplayStyle.Flex : DisplayStyle.None;
            root.Add(_hudLayer);

            _modalLayer = Styles.FullScreen();
            _modalLayer.pickingMode = PickingMode.Position;
            _modalLayer.style.backgroundColor = new Color(0f, 0f, 0f, 0.45f);
            _modalLayer.style.justifyContent = Justify.Center;
            _modalLayer.style.alignItems = Align.Center;
            _modalLayer.style.display = DisplayStyle.None;
            root.Add(_modalLayer);

            _hud = new HudScreen(_hudLayer);
            _inventory = new InventoryScreen(_modalLayer);
            _vehicleMenu = new VehicleMenuScreen(_modalLayer);
        }

        void Update()
        {
            if (_hud == null)
            {
                BuildTree();
                if (_hud == null) return;
            }

            var avatar = ResolveAvatar();
            _hud.Update(avatar);
            if (_modalOpen && avatar == null) CloseAll();
        }

        PlayerAvatar ResolveAvatar()
        {
            if (_avatar == null)
            {
                var items = RegistryOf<PlayerAvatar>.Items;
                _avatar = items.Count > 0 ? items[0] : null;
            }
            if (_avatar != null && !ReferenceEquals(_avatar.relay, _boundRelay))
                BindRelay(_avatar.relay);
            return _avatar;
        }

        void OnPlayerSpawned(GameObject player)
        {
            _avatar = player != null ? player.GetComponent<PlayerAvatar>() : null;
            if (_avatar != null) BindRelay(_avatar.relay);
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
            // Esc precedence: a UIRouter modal closes first. When nothing is open here,
            // SettingsScreen closes itself if up, and otherwise PauseScreen takes the
            // key. Each of those guards on last frame's state, so exactly one surface
            // reacts per press regardless of handler order on the shared event.
            if (_modalOpen) CloseAll();
        }

        // ------------------------------------------------------------------ public API

        public void OpenInventory(InventoryStation station, PlayerAvatar avatar)
        {
            if (_inventory == null || _modalLayer == null) return;
            if (avatar != null) _avatar = avatar;
            if (_vehicleMenu != null) _vehicleMenu.Hide();
            _inventory.Show(station, avatar != null ? avatar : _avatar);
            SetModalOpen(true);
        }

        public void OpenVehicleMenu(VehicleStation station, PlayerAvatar avatar)
        {
            if (_vehicleMenu == null || _modalLayer == null) return;
            if (avatar != null) _avatar = avatar;
            if (_inventory != null) _inventory.Hide();
            _vehicleMenu.Show(station, avatar != null ? avatar : _avatar);
            SetModalOpen(true);
        }

        public void CloseAll()
        {
            if (_inventory != null) _inventory.Hide();
            if (_vehicleMenu != null) _vehicleMenu.Hide();
            SetModalOpen(false);
        }

        /// <summary>Hide/show the entire HUD layer (photo mode). Modals are unaffected.</summary>
        public void SetHudVisible(bool visible)
        {
            _hudVisible = visible;
            if (_hudLayer != null)
                _hudLayer.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
            if (_hud != null) _hud.SetHudVisible(visible);
        }

        // ------------------------------------------------------------------ internals

        void SetModalOpen(bool open)
        {
            bool was = _modalOpen;
            _modalOpen = open;
            if (_modalLayer != null)
                _modalLayer.style.display = open ? DisplayStyle.Flex : DisplayStyle.None;

            UnityEngine.Cursor.lockState = open ? CursorLockMode.None : CursorLockMode.Locked;
            UnityEngine.Cursor.visible = open;

            // Disable gameplay input while any modal is up; only re-enable on a real close
            // transition so spurious CloseAll() calls can't stomp other systems.
            if (_avatar != null && _avatar.relay != null && (open || was))
                _avatar.relay.SetGameplayEnabled(!open);
        }
    }
}
