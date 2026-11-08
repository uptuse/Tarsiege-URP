using System.Collections.Generic;
using Tarsiege.Networking;
using UnityEngine;
using UnityEngine.UIElements;

namespace Tarsiege
{
    /// <summary>
    /// Direct-connect host/join, on its own UIDocument at sortingOrder 71 — above
    /// MenuScreen (70), so the menu stays visible behind it and no suspend is needed.
    ///
    /// Talks only to SessionControl, never to Unity.Netcode: Tarsiege.Runtime does not
    /// reference Tarsiege.Networking, and this screen must compile and run with no
    /// networking assembly present at all (SessionControl then reports IsSupported false
    /// and the screen says so honestly instead of showing a fake Offline).
    ///
    /// State is driven by SessionControl.StatusChanged, never by polling in Update.
    /// docs/MULTIPLAYER_TEMPLATE_AUDIT.md:116-122 rejects the template's poll-every-frame
    /// connection UI explicitly; this is that decision honoured.
    ///
    /// The recents list is not a discovery mechanism. The project has no Lobby/Relay by
    /// design, so there is nothing to enumerate — every row here is an endpoint this
    /// machine actually connected to before.
    /// </summary>
    public class MultiplayerScreen : MonoBehaviour
    {
        public const float SortingOrder = 71f;

        public static MultiplayerScreen Instance { get; private set; }

        public bool IsOpen { get; private set; }

        UIDocument _doc;
        VisualElement _rootLayer;
        VisualElement _recentsColumn;
        VisualElement _serversColumn;
        Label _serversStatus;
        TextField _registryField;
        TextField _addressField;
        TextField _portField;
        Label _statusLabel;
        VisualElement _errorBox;
        Label _errorHeadline;
        Label _errorRemedy;
        Label _errorToken;
        Button _hostButton;
        Button _joinButton;
        Button _leaveButton;

        bool _blockedLastFrame;
        string _pendingAddress;
        ushort _pendingPort;

        void Awake()
        {
            Instance = this;

            _doc = GetComponent<UIDocument>();
            if (_doc == null) _doc = gameObject.AddComponent<UIDocument>();
            if (_doc.panelSettings == null)
                _doc.panelSettings = Resources.Load<PanelSettings>(TarsiegePaths.PanelSettings);
            _doc.sortingOrder = SortingOrder;
        }

        void OnEnable() => SessionControl.StatusChanged += OnSessionStatusChanged;

        void OnDisable()
        {
            SessionControl.StatusChanged -= OnSessionStatusChanged;
            ReleaseLayer();
        }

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
            MenuLayer.Set(MenuLayerId.Multiplayer, false);
            MenuLayer.ApplyCapture();
        }

        void Update()
        {
            if (IsOpen && !_blockedLastFrame)
            {
                // No PlayerInputRelay exists before the player spawns, so Esc is read
                // directly here (the TuningScreen.cs:209-229 idiom).
                if (ClientInputBackendRegistry.WasPressed(ClientShortcut.Escape)) Close();
            }

            _blockedLastFrame = MenuLayer.Above(MenuLayerId.Multiplayer);
        }

        // ------------------------------------------------------------------ public API

        public void Open()
        {
            if (IsOpen) return;
            IsOpen = true;
            BuildUi();
            MenuLayer.Set(MenuLayerId.Multiplayer, true);
            MenuLayer.ApplyCapture();
            Refresh(SessionControl.Status, SessionControl.Role);
        }

        /// <summary>
        /// True for an explicit Failed, and for an Offline that carries an error — a
        /// refused or timed-out connection reports the latter, not the former.
        /// </summary>
        static bool IsFailure(SessionStatus status) =>
            status == SessionStatus.Failed ||
            (status == SessionStatus.Offline && !string.IsNullOrEmpty(SessionControl.LastError));

        public void Close()
        {
            if (!IsOpen) return;

            // Cancel anything still in flight. Closing only the UI left a Starting attempt
            // alive, so pressing JOIN then BACK could drop the player into a session
            // seconds later with no screen up to explain it.
            if (SessionControl.Status == SessionStatus.Starting)
            {
                _pendingAddress = null;
                SessionControl.Shutdown();
            }

            IsOpen = false;
            if (_rootLayer != null)
            {
                _rootLayer.RemoveFromHierarchy();
                _rootLayer = null;
            }
            MenuLayer.Set(MenuLayerId.Multiplayer, false);
            MenuLayer.ApplyCapture();
        }

        // ------------------------------------------------------------------- internals

        void OnSessionStatusChanged(SessionStatus status, SessionRoleKind role)
        {
            if (status == SessionStatus.Connected && !string.IsNullOrEmpty(_pendingAddress))
            {
                ServerBookmarkStore.Remember(_pendingAddress, _pendingPort);
                ServerBookmarkStore.RecordResult(_pendingAddress, _pendingPort, true);
                _pendingAddress = null;
                RebuildRecents();
            }
            // A refused or timed-out join does NOT arrive as Failed — the controller
            // publishes Offline with LastError populated. Treating only Failed as failure
            // meant the screen silently fell back to OFFLINE with no error text, the
            // attempt was never recorded against the bookmark, and _pendingAddress leaked.
            else if (IsFailure(status) && !string.IsNullOrEmpty(_pendingAddress))
            {
                ServerBookmarkStore.RecordResult(_pendingAddress, _pendingPort, false);
                _pendingAddress = null;
                RebuildRecents();
            }

            if (IsOpen) Refresh(status, role);

            // A live session owns spawning, so the menu must let go without instantiating
            // a local avatar of its own.
            if (status == SessionStatus.Connected)
            {
                Close();
                MenuScreen.Instance?.ReleaseForSession();
            }
        }

        void Refresh(SessionStatus status, SessionRoleKind role)
        {
            if (_statusLabel == null) return;

            bool supported = SessionControl.IsSupported;
            bool busy = status == SessionStatus.Starting || status == SessionStatus.ShuttingDown;
            bool live = status == SessionStatus.Connected;

            _statusLabel.text = supported
                ? (role == SessionRoleKind.None ? status.ToString().ToUpperInvariant()
                                                : status.ToString().ToUpperInvariant() + "  ·  " + role.ToString().ToUpperInvariant())
                : "NETWORKING UNAVAILABLE";
            _statusLabel.style.color = !supported ? Styles.TextDim
                : live ? Styles.Positive
                : status == SessionStatus.Failed ? Styles.Danger
                : busy ? Styles.Warn
                : Styles.TextDim;

            string error = SessionControl.LastError;
            bool showError = !supported || (IsFailure(status) && !string.IsNullOrEmpty(error));
            ShowError(showError, error);

            _hostButton?.SetEnabled(supported && !busy && !live);
            _joinButton?.SetEnabled(supported && !busy && !live);
            _leaveButton?.SetEnabled(supported && (live || status == SessionStatus.Failed));
        }

        /// <summary>
        /// The refusal, in three lines: what happened, what to do about it, and the
        /// raw reason code in small print so a host can be shown it.
        ///
        /// <para>The raw token is kept on screen deliberately. It is what the server
        /// wrote, what the trace recorded and what the runbook's troubleshooting table
        /// is indexed by, so hiding it would cost the operator the one string that
        /// makes a support conversation short.</para>
        /// </summary>
        void ShowError(bool show, string rawError)
        {
            if (_errorBox == null) return;

            _errorBox.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
            if (!show)
            {
                _errorHeadline.text = "";
                _errorRemedy.text = "";
                _errorToken.text = "";
                return;
            }

            SessionRefusalText.Refusal refusal = SessionRefusalText.Describe(rawError);

            _errorHeadline.text = refusal.Headline;

            _errorRemedy.text = refusal.Remedy;
            _errorRemedy.style.display =
                refusal.Remedy.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;

            _errorToken.text = refusal.HasToken ? "reason code: " + refusal.Token : "";
            _errorToken.style.display =
                refusal.HasToken ? DisplayStyle.Flex : DisplayStyle.None;
        }

        void BuildUi()
        {
            var root = _doc != null ? _doc.rootVisualElement : null;
            if (root == null) return;

            if (_rootLayer != null) _rootLayer.RemoveFromHierarchy();
            Styles.AbsoluteFill(root);   // zero-height-root defence (UIRouter.cs:74-77)

            _rootLayer = Styles.FullScreen();
            _rootLayer.pickingMode = PickingMode.Position;
            _rootLayer.style.backgroundColor = new Color(0f, 0f, 0f, 0.55f);
            _rootLayer.style.justifyContent = Justify.Center;
            _rootLayer.style.alignItems = Align.Center;
            root.Add(_rootLayer);

            var panel = Styles.Column();
            Styles.Panel(panel);
            SkinLibrary.PanelChrome(panel);
            panel.style.width = 560f;
            _rootLayer.Add(panel);

            panel.Add(Styles.Header("MULTIPLAYER"));

            _statusLabel = Styles.Label("", 13, Styles.TextDim, true);
            _statusLabel.style.letterSpacing = 2f;
            _statusLabel.style.marginBottom = 4f;
            panel.Add(_statusLabel);

            // A refusal is the one thing on this screen a player has to READ, so it is
            // the one thing that gets panel chrome and body-copy sizes. It used to be
            // an 11px line of raw machine token (PLAN_PRESSURE_TEST F9).
            _errorBox = Styles.Column();
            Styles.Border(_errorBox, 1f, Styles.Danger, 3f);
            Styles.Pad(_errorBox, 8f);
            _errorBox.style.backgroundColor = new Color(0f, 0f, 0f, 0.35f);
            _errorBox.style.marginBottom = 8f;
            _errorBox.style.display = DisplayStyle.None;

            _errorHeadline = Styles.Label("", 14, Styles.Danger, true);
            _errorHeadline.style.whiteSpace = WhiteSpace.Normal;
            _errorBox.Add(_errorHeadline);

            _errorRemedy = Styles.Label("", 13, Styles.Text);
            _errorRemedy.style.whiteSpace = WhiteSpace.Normal;
            _errorRemedy.style.marginTop = 4f;
            _errorBox.Add(_errorRemedy);

            // Small print, and deliberately still present: this is the string the
            // server wrote, the trace recorded, and the ops runbook is indexed by.
            _errorToken = Styles.Label("", 10, Styles.TextDim);
            _errorToken.style.whiteSpace = WhiteSpace.Normal;
            _errorToken.style.marginTop = 6f;
            _errorBox.Add(_errorToken);

            panel.Add(_errorBox);

            BuildEndpointRow(panel);
            BuildActionRow(panel);

            BuildServersSection(panel);

            panel.Add(Styles.Header("RECENT SERVERS"));
            _recentsColumn = Styles.Column();
            panel.Add(_recentsColumn);
            RebuildRecents();

            var closeRow = Styles.Row();
            closeRow.style.justifyContent = Justify.FlexEnd;
            closeRow.style.marginTop = 10f;
            closeRow.Add(Styles.Button("BACK", Close));
            panel.Add(closeRow);
        }

        void BuildEndpointRow(VisualElement parent)
        {
            var row = Styles.Row();
            row.style.alignItems = Align.Center;
            row.style.marginBottom = 6f;

            var addrName = Styles.Label("Address", 12, Styles.Text);
            addrName.style.width = 90f;
            row.Add(addrName);

            _addressField = new TextField { value = SessionControl.Current.DefaultAddress };
            _addressField.style.flexGrow = 1f;
            row.Add(_addressField);

            var portName = Styles.Label("Port", 12, Styles.Text);
            portName.style.width = 46f;
            portName.style.marginLeft = 10f;
            portName.style.unityTextAlign = TextAnchor.MiddleRight;
            row.Add(portName);

            _portField = new TextField { value = SessionControl.Current.DefaultPort.ToString() };
            _portField.style.width = 76f;
            _portField.style.marginLeft = 6f;
            row.Add(_portField);

            parent.Add(row);
        }

        void BuildActionRow(VisualElement parent)
        {
            var row = Styles.Row();
            row.style.marginBottom = 10f;

            _hostButton = Styles.Button("HOST", OnHost);
            _hostButton.style.flexGrow = 1f;
            row.Add(_hostButton);

            _joinButton = Styles.Button("JOIN", OnJoin);
            _joinButton.style.flexGrow = 1f;
            row.Add(_joinButton);

            _leaveButton = Styles.Button("DISCONNECT", OnLeave);
            _leaveButton.style.flexGrow = 1f;
            row.Add(_leaveButton);

            parent.Add(row);
        }

        /// <summary>
        /// The server browser. One address to type — the registry's — and everything
        /// after it is click-to-join.
        ///
        /// <para>Every row is an UNVERIFIED claim: DISCOVERY_PROTOCOL.md §9 is explicit
        /// that nothing in the registry has dialled the addresses it publishes. So the
        /// section says so in words, and a row that cannot be reached simply fails to
        /// join — which is the honest outcome, not an error to hide.</para>
        /// </summary>
        void BuildServersSection(VisualElement parent)
        {
            parent.Add(Styles.Header("SERVERS"));

            var row = Styles.Row();
            row.style.alignItems = Align.Center;
            row.style.marginBottom = 6f;

            var label = Styles.Label("Registry", 12, Styles.Text);
            label.style.width = 90f;
            row.Add(label);

            _registryField = new TextField { value = ServerBookmarkStore.RegistryUrl };
            _registryField.style.flexGrow = 1f;
            row.Add(_registryField);

            var refresh = Styles.Button("REFRESH", OnRefreshServers);
            refresh.style.marginLeft = 6f;
            row.Add(refresh);
            parent.Add(row);

            _serversStatus = Styles.Label(
                "Server names come from the servers themselves and are not verified. " +
                "Joining confirms compatibility.", 11, Styles.TextDim);
            _serversStatus.style.whiteSpace = WhiteSpace.Normal;
            parent.Add(_serversStatus);

            _serversColumn = Styles.Column();
            parent.Add(_serversColumn);
        }

        void OnRefreshServers()
        {
            string url = _registryField != null ? _registryField.value : "";
            ServerBookmarkStore.RegistryUrl = url;

            if (string.IsNullOrWhiteSpace(url))
            {
                SetServersStatus("Enter your group's registry address, then press REFRESH.");
                if (_serversColumn != null) _serversColumn.Clear();
                return;
            }

            SetServersStatus("Asking " + url + " …");
            RegistryBrowserClient.Instance.FetchServers(
                url,
                TarsiegeProtocol.Version,
                new string('0', DiscoveryProtocol.ContentHashHexLength),
                OnServersFetched);
        }

        void OnServersFetched(List<DiscoveryServerRow> rows, string error)
        {
            // The screen can be closed while a request is in flight; the callback still
            // runs, and writing into a torn-down hierarchy is how a UI throws on exit.
            if (_serversColumn == null) return;
            _serversColumn.Clear();

            if (!string.IsNullOrEmpty(error))
            {
                SetServersStatus(error);
                return;
            }
            if (rows == null || rows.Count == 0)
            {
                SetServersStatus("No servers listed right now.");
                return;
            }

            int joinable = 0;
            foreach (var server in rows)
            {
                if (server == null) continue;
                var captured = server;
                bool canJoin = DiscoveryProtocol.IsJoinable(captured, TarsiegeProtocol.Version);
                if (canJoin) joinable++;

                var line = Styles.Row();
                line.style.alignItems = Align.Center;
                line.style.justifyContent = Justify.SpaceBetween;
                line.style.marginTop = 3f;

                string shown = DiscoveryProtocol.SanitizeForDisplay(captured.name);
                if (shown.Length == 0) shown = captured.address + ":" + captured.PortValue;

                var name = Styles.Label(
                    shown + "   " + captured.player_count + "/" + captured.max_players,
                    12, canJoin ? Styles.Text : Styles.TextDim);
                name.style.flexGrow = 1f;
                line.Add(name);

                if (canJoin)
                {
                    line.Add(Styles.Button("JOIN", () => JoinListed(captured)));
                }
                else
                {
                    // Greyed with the number, not hidden: "there is a server there and
                    // your build cannot join it" is information, and the actual refusal
                    // still happens at approval where it belongs.
                    var version = Styles.Label("v" + captured.protocol_version, 11, Styles.TextDim);
                    version.style.marginLeft = 8f;
                    line.Add(version);
                }

                _serversColumn.Add(line);
            }

            SetServersStatus(rows.Count + " listed, " + joinable + " joinable by this build. " +
                             "Listings are unverified — joining confirms compatibility.");
        }

        void JoinListed(DiscoveryServerRow server)
        {
            if (_addressField != null) _addressField.value = server.address;
            if (_portField != null) _portField.value = server.PortValue.ToString();
            OnJoin();
        }

        void SetServersStatus(string message)
        {
            if (_serversStatus != null) _serversStatus.text = message;
        }

        void RebuildRecents()
        {
            if (_recentsColumn == null) return;
            _recentsColumn.Clear();

            var book = ServerBookmarkStore.Current;
            if (book.entries.Count == 0)
            {
                var empty = Styles.Label("No servers joined yet.", 11, Styles.TextDim);
                empty.style.marginTop = 4f;
                _recentsColumn.Add(empty);
                return;
            }

            foreach (var entry in book.entries)
            {
                var captured = entry;

                var row = Styles.Row();
                row.style.alignItems = Align.Center;
                row.style.justifyContent = Justify.SpaceBetween;
                row.style.marginTop = 3f;

                var name = Styles.Label(captured.DisplayLabel, 12,
                    captured.lastJoinSucceeded ? Styles.Text : Styles.TextDim);
                name.style.flexGrow = 1f;
                row.Add(name);

                var join = Styles.Button("JOIN", () => JoinBookmark(captured));
                row.Add(join);

                var forget = Styles.Button("✕", () =>
                {
                    ServerBookmarkStore.Forget(captured.address, captured.PortValue);
                    RebuildRecents();
                });
                forget.style.width = 30f;
                row.Add(forget);

                _recentsColumn.Add(row);
            }
        }

        void JoinBookmark(ServerBookmark entry)
        {
            if (_addressField != null) _addressField.value = entry.address;
            if (_portField != null) _portField.value = entry.PortValue.ToString();
            OnJoin();
        }

        void OnHost()
        {
            ushort port = ReadPort();
            _pendingAddress = null;
            SessionControl.StartHost(port);
            Refresh(SessionControl.Status, SessionControl.Role);
        }

        void OnJoin()
        {
            string address = _addressField != null ? _addressField.value : "";
            if (string.IsNullOrWhiteSpace(address)) address = SessionControl.Current.DefaultAddress;
            ushort port = ReadPort();

            // Remembered on a successful connect, not here — a typo should not accumulate
            // in the recents list.
            _pendingAddress = address.Trim();
            _pendingPort = port;

            SessionControl.StartClient(_pendingAddress, port);
            Refresh(SessionControl.Status, SessionControl.Role);
        }

        void OnLeave()
        {
            _pendingAddress = null;
            SessionControl.Shutdown();
            Refresh(SessionControl.Status, SessionControl.Role);
        }

        ushort ReadPort()
        {
            ushort fallback = SessionControl.Current.DefaultPort;
            if (_portField == null) return fallback;
            if (!int.TryParse(_portField.value, out int parsed)) return fallback;
            if (parsed < 1 || parsed > 65535) return fallback;
            return (ushort)parsed;
        }
    }
}
