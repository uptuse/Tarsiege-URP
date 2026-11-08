using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace Tarsiege
{
    /// <summary>
    /// Always-on HUD layer, v2: minimal military-sci-fi style — thin naked bars and
    /// shadowed numerals, no boxy panels (boxes remain only on feed lines and prompts).
    /// Plain class (not a MonoBehaviour): UIRouter constructs it with the HUD layer
    /// element and calls Update(avatar) every frame. Call Dispose() to detach static
    /// event subscriptions.
    ///
    /// Feature systems push into the HUD through the public API (SetMinimapTexture,
    /// SetMinimapView, ShowAlert, SetDroneStatus, AddCompassPip/RemoveCompassPip,
    /// SetTeamMarkers) — reachable via UIRouter.Instance.Hud — and via GameEvents
    /// (DamageDealt / XpGained / LevelUp). Waypoints are pulled from RegistryOf&lt;Waypoint&gt;.
    /// </summary>
    public class HudScreen
    {
        const int FeedMax = 3;
        const float FeedLifetime = 5f;
        const float FeedFadeTime = 0.8f;
        const int PipMax = 8;
        const float PipLifetime = 0.8f;
        const float PipRadius = 110f;
        const float LockBannerSeconds = 1f;
        const float MinimapSize = Hud2026Layout.CornerInstrumentSize;
        const float MinimapDefaultOrtho = 150f;
        const int DamageNumberMax = 12;
        const float DamageNumberLifetime = 0.7f;
        const float DamageNumberRisePx = 40f;
        const float DamageAggregateWindow = 0.25f;
        /// <summary>Element name of the kill-feed column (test query handle).</summary>
        public const string FeedElementName = "hud-feed";
        const float SpotEdgeMarginPx = 46f;
        const float MortarUnreachableDropPx = 54f;
        const int ToastMax = 3;
        const float ToastLifetime = 2.6f;
        const float ToastFadeTime = 0.6f;
        /// <summary>P43 tube green, matching Tarsiege/NightVision's body colour.</summary>
        static readonly Color NvgPhosphor = new Color(0.42f, 0.95f, 0.52f, 1f);

        readonly VisualElement _root;
        bool _visible = true;

        // Full-screen ski-flow streaks (bottom of the z-order).
        SpeedLinesElement _speedLines;
        bool _speedLinesEnabled = true;

        // Friend/foe triangles above heads (pushed per frame by TeamMarkers).
        /// <summary>One friend/foe marker for this frame (world-space anchor above the head).</summary>
        public struct TeamMarkerInfo
        {
            public TargetableEntity target;
            public Vector3 worldPos;
            public bool flagCarrier;
            public bool friendly;
            public float distance;
            public float alpha;
        }
        VisualElement _teamMarkerLayer;
        readonly List<TeamMarkerElement> _teamMarkerPool = new List<TeamMarkerElement>(16);
        List<TeamMarkerInfo> _teamMarkers; // owned by TeamMarkers; re-pushed every frame

        // Laser-designated spots + the mortar firing cue (pushed per frame by SpotHud).
        /// <summary>One team-visible laser spot for this frame.</summary>
        public struct SpotCueInfo
        {
            public Vector3 worldPos;
            public float remaining01; // 1 while lased, decaying across the linger
            public bool held;         // laser still on it this frame (pulses)
            public float distance;    // metres from the viewer
        }

        /// <summary>
        /// Where to put the crosshair so a lofted mortar shell lands on the spot.
        /// SpotHud solves the arc; the HUD only projects and draws it.
        /// </summary>
        public struct MortarCueInfo
        {
            public bool active;         // a mortar is out and a spot exists
            public bool solvable;       // false = spot out of mortar range
            public Vector3 aimWorldPos; // point along the solved launch direction
            public float pitchDegrees;  // loft angle, for the readout
            public float rangeMetres;
        }

        VisualElement _spotLayer, _spotMarkerLayer;
        readonly List<SpotMarkerElement> _spotPool = new List<SpotMarkerElement>(8);
        List<SpotCueInfo> _spotCues;   // owned by SpotHud; re-pushed every frame
        MortarCueElement _mortarCue;
        MortarCueInfo _mortarCueInfo;

        // Top-left: minimap circle (RT pushed by the features layer) + icon overlay.

        SensorRadarElement _sensorRadar;
        readonly List<RadarContact> _radarContacts = new List<RadarContact>(32);
        SupplyCrate[] _radarDrops;
        float _radarNextDropScan;
VisualElement _minimapRoot, _minimapImage, _minimapIconLayer, _minimapBezel;
        readonly List<VisualElement> _mapIcons = new List<VisualElement>();
        RenderTexture _minimapRt;
        Vector3 _minimapCenter;
        float _minimapYaw, _minimapOrtho = MinimapDefaultOrtho;
        bool _minimapViewPushed;

        // Top-left, below minimap: ski-course timer line.
        Label _courseLabel;
        bool _courseRunning;
        float _courseStartedAt;
        float _courseProgressAt;
        int _courseGate, _courseTotal;
        float _courseFinishedTime = -1f, _courseFinishedAt = -999f;

        // Top-center, under the alert banner: live match objective + tally/clock.
        VisualElement _matchStrip;
        Label _matchObjective, _matchTally, _matchStage, _matchLock;
        // Compass pip following whichever flag currently matters. Re-issued when the
        // target changes so a stale handle can never point at a returned flag.
        int _flagPip = -1;
        Transform _flagPipTarget;
        Color _flagPipColor;

        // Top-center: compass strip + alert banner.
        CompassElement _compass;
        readonly List<CompassElement.Pip> _compassPips = new List<CompassElement.Pip>(12);
        Label _banner;
        HudArtRole _bannerArtRole = HudArtRole.None;
        string _alertMessage = "";
        Color _alertColor = Color.white;
        float _alertUntil = -999f;
        float _alertShownAt = -999f;
        float _lockWarnedAt = -999f;
        TargetableEntity _lockWarnTarget;
        string _lastBannerText = "";

        // Ping / marker registry (compass + minimap). Features add/remove by handle.
        class HudMarker
        {
            public int id;
            public Transform follow; // optional; when set, tracks it
            public Vector3 pos;
            public Color color;
        }
        readonly List<HudMarker> _markers = new List<HudMarker>(8);
        int _nextMarkerId = 1;

        // Top-right: kill feed (boxed lines by design).
        VisualElement _feed;
        PlayerInputRelay _relay;
        VisualElement _scoreboard;
        VisualElement _deathOverlay;
        Label _deathTitle;
        Label _deathCountdown;
        float _deathAt = float.MinValue;
        float _respawnDelay = 3f;
        VisualElement _damageFlash;
        float _damageFlashUntil = float.MinValue;
        VisualElement _lowHealthFrame;
        float _lastHpFrac = 1f;
        Label _sbObjective;
        Label _sbClock;
        readonly Label[] _sbAlphaCells = new Label[5];
        readonly Label[] _sbBetaCells = new Label[5];
        float _sbNextFill;
        // message/count carry the collapse state for repeated lines (see AddFeedLine).
        class FeedLine { public Label label; public float time; public string message; public int count; }
        readonly List<FeedLine> _feedLines = new List<FeedLine>();

        // Center: reticle (carries the hit-marker flash).
        ReticleElement _reticle;
        Label _reticleSubText;
        bool _hitMarkersEnabled = true;

        // Floating damage numbers.
        class DamageNumber
        {
            public Label label;
            public Vector3 worldPos;
            public float amount;
            public float time = -999f;
            public bool lethal;
            public bool active;
        }
        readonly DamageNumber[] _damageNumbers = new DamageNumber[DamageNumberMax];
        int _damageCursor;
        bool _damageNumbersEnabled = true;

        // Center-low: interaction prompt (boxed) + drone status feed line.
        Label _prompt;
        Label _droneStatus;

        // Damage direction pips.
        class Pip { public VisualElement root; public float time = -999f; }
        readonly Pip[] _pips = new Pip[PipMax];
        int _pipCursor;

        // Waypoint world labels (naked text).
        readonly List<Label> _wpLabels = new List<Label>();
        float _wpNextTextUpdate;

        // Declutter scratch: screen-space placements, sorted nearest-first so the
        // closest label of an overlapping cluster keeps its spot and the farther
        // ones stack below it (playtest F0004: labels collided into an unreadable
        // pile at screen center).
        struct WpPlacement
        {
            public Label label;
            public float x, y, dist;
        }
        readonly List<WpPlacement> _wpPlacements = new List<WpPlacement>(12);
        readonly Comparison<WpPlacement> _wpByDistance =
            (a, b) => a.dist.CompareTo(b.dist);
        const float WpOverlapX = 40f;
        const float WpOverlapY = 16f;
        const float WpStackStepPx = 15f;

        // Mirrored edge status rails and a standalone bottom-centre speed instrument.
        PlayerStatusRailElement _leftStatusRail, _rightStatusRail;
        TraversalSpeedElement _speedInstrument;
VisualElement _barsCluster, _healthFill, _energyFill;
        Label _healthValue, _energyValue, _armorTag, _nvgTag;

        // Bottom-center: traversal instrument + XP toasts above it.
        VisualElement _speedPanel;
        SkiSpeedMeterElement _skiMeter;
        Label _speedTitle, _speedLabel, _speedUnit, _moveTag, _speedTrend;
        float _lastSpeedSampleTime = -999f;
        float _lastSpeedSampleValue;
        float _smoothedAcceleration;
        VisualElement _toastColumn;
        class Toast { public Label label; public float time; }
        readonly List<Toast> _toasts = new List<Toast>();

        // Bottom-right: infantry / vehicle clusters (naked).
        VisualElement _infantryCluster, _vehicleCluster, _packDot;

        Label _ammoReserveLabel;
        WeaponReadinessLineElement _weaponReadyLine;
        WeaponController _boundWeapons;
        float _weaponFiredAt = -999f;
        float _weaponFireInterval = 0.1f;
Label _weaponName, _ammoLabel, _carriedLabel, _packLabel;
        Label _vehName, _vehAltLabel, _vehFlareLabel;
        VisualElement _vehHealthFill, _vehEnergyFill;

        // Avatar bindings.
        PlayerAvatar _avatar;
        Health _boundHealth;
        MissileLock _missileLock;
        PackController _boundPacks;
        float _lastDeployBlockedNotice = -10f;

        // Vehicle component caches (resolved generically off avatar.transform.root).
        Transform _vehRoot;
        Rigidbody _vehRb;
        Health _vehHealth;
        EnergyPool _vehEnergy;
        FlareDispenser _vehFlares;
        VehicleRoot _vehVr;
        FlyerMotor _vehFlyer;

        // Change caches to avoid per-frame string churn.
        WeaponDefinition _lastWeapon;
        int _lastSpeed = int.MinValue, _lastAmmo = int.MinValue, _lastCap = int.MinValue;
        int _lastGren = -1, _lastMine = -1, _lastHp = -1, _lastEn = -1, _lastSniperPct = -1;
        int _lastVehAlt = int.MinValue, _lastVehFlares = int.MinValue;
        string _lastTag = "", _lastPrompt = "", _lastPack = null, _lastVehName = null;
        string _lastArmor = null;

        public HudScreen(VisualElement parent)
        {
            _root = Styles.FullScreen();
            parent.Add(_root);

            // z-order bottom -> top follows Add order.
            BuildSpeedLines();
            BuildTeamMarkerLayer();
            BuildSpotLayer();
            BuildMinimap();
            BuildCourseLine();
            BuildCompass();
            BuildBanner();
            BuildMatchStrip();
            BuildFeed();
            BuildScoreboard();
            BuildDeathOverlay();
            BuildReticle();
            BuildDamageNumbers();
            BuildPromptAndDrone();
            BuildBars();
            BuildSpeedometer();
            BuildBottomRight();
            BuildPips();

            GameEvents.ObjectDestroyed += OnObjectDestroyed;
            GameEvents.ObjectDestroyedRetired += OnObjectDestroyedRetired;
            GameEvents.PlayerSpawned += OnPlayerSpawnedHud;

            GameEvents.FlagStateChanged += OnFlagStateChangedHud;
GameEvents.MatchEnded += OnMatchEndedHud;
            GameEvents.PowerChanged += OnPowerChanged;
            GameEvents.Notification += OnNotification;
            GameEvents.DamageDealt += OnDamageDealt;
            GameEvents.XpGained += OnXpGained;
            GameEvents.LevelUp += OnLevelUp;
            MissileLock.LockWarning += OnLockWarning;
            PracticeCourse.CourseStarted += OnCourseStarted;
            PracticeCourse.GateReached += OnGateReached;
            PracticeCourse.CourseFinished += OnCourseFinished;
            PracticeCourse.CourseReset += OnCourseReset;
        }

public void Dispose()
        {
            GameEvents.ObjectDestroyed -= OnObjectDestroyed;
            GameEvents.ObjectDestroyedRetired -= OnObjectDestroyedRetired;
            GameEvents.PlayerSpawned -= OnPlayerSpawnedHud;
            GameEvents.MatchEnded -= OnMatchEndedHud;
            GameEvents.FlagStateChanged -= OnFlagStateChangedHud;
            GameEvents.PowerChanged -= OnPowerChanged;
            GameEvents.Notification -= OnNotification;
            GameEvents.DamageDealt -= OnDamageDealt;
            GameEvents.XpGained -= OnXpGained;
            GameEvents.LevelUp -= OnLevelUp;
            MissileLock.LockWarning -= OnLockWarning;
            PracticeCourse.CourseStarted -= OnCourseStarted;
            PracticeCourse.GateReached -= OnGateReached;
            PracticeCourse.CourseFinished -= OnCourseFinished;
            PracticeCourse.CourseReset -= OnCourseReset;
            if (_boundHealth != null) _boundHealth.Damaged -= OnLocalDamaged;
            if (_boundPacks != null) _boundPacks.DeployBlocked -= OnDeployBlocked;
            if (_boundWeapons != null) _boundWeapons.Fired -= OnWeaponFired;
            _boundHealth = null;
            _boundPacks = null;
            _boundWeapons = null;
            _root.RemoveFromHierarchy();
        }

        // ------------------------------------------------------------------ public API
        // (called by feature systems via UIRouter.Instance.Hud)

        /// <summary>Hide/show the whole HUD (photo mode).</summary>
        public void SetHudVisible(bool visible)
        {
            _visible = visible;
            _root.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
        }

        /// <summary>
        /// Minimap render texture from MinimapSystem. Null hides the minimap circle.
        /// </summary>
public void SetMinimapTexture(RenderTexture texture)
        {
            // The 2026 HUD intentionally uses a transparent combat sensor rather than
            // a terrain minimap. Keep this API for MinimapSystem compatibility, but never
            // place its render texture behind the tactical contacts.
            _minimapRt = texture;
            if (_minimapRoot != null) _minimapRoot.style.display = DisplayStyle.Flex;
            PositionCourseLine();
        }

        /// <summary>
        /// Per-frame minimap view state for icon projection (world center of the map camera,
        /// its yaw in degrees, orthographic half-size). Optional: when never pushed, the HUD
        /// derives center/yaw from the avatar/camera and assumes orthoSize 150.
        /// </summary>
        public void SetMinimapView(Vector3 worldCenter, float yawDegrees, float orthoSize)
        {
            _minimapCenter = worldCenter;
            _minimapYaw = yawDegrees;
            _minimapOrtho = Mathf.Max(1f, orthoSize);
            _minimapViewPushed = true;
        }

        /// <summary>Top-center alert banner (BASE ALARM / EVENT / ...). Lock warnings outrank it.</summary>
        public void ShowAlert(string message, float duration = 3f)
        {
            ShowAlert(message, duration, Styles.Warn);
        }

        public void ShowAlert(string message, float duration, Color color)
        {
            _alertMessage = message ?? "";
            _alertColor = color;
            _alertShownAt = Time.time;
            _alertUntil = Time.time + Mathf.Max(0.1f, duration);
        }

        /// <summary>Goggle state tag, pushed by NightVisionController on every toggle.</summary>
        public void SetNightVision(bool on)
        {
            if (_nvgTag == null) return;
            _nvgTag.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
        }

        /// <summary>
        /// Queue a toast in the column above the speedometer — the same lane XP awards use, so
        /// feature systems never build their own transient labels.
        /// </summary>
        public void ShowToast(string text, Color color)
        {
            if (string.IsNullOrEmpty(text)) return;
            var l = Styles.HudText(text, 13, color, true);
            l.style.letterSpacing = 1f;
            _toastColumn.Add(l);
            _toasts.Add(new Toast { label = l, time = Time.time });
            while (_toasts.Count > ToastMax)
            {
                _toasts[0].label.RemoveFromHierarchy();
                _toasts.RemoveAt(0);
            }
        }

        /// <summary>Persistent drone status line (e.g. "DRONE ▸ SCOUT"). Null/empty hides it.</summary>
        public void SetDroneStatus(string status)
        {
            bool has = !string.IsNullOrEmpty(status);
            _droneStatus.style.display = has ? DisplayStyle.Flex : DisplayStyle.None;
            if (has) _droneStatus.text = status;
        }

        /// <summary>
        /// Add a compass/minimap pip that follows a transform (enemy ping). Returns a handle
        /// for RemoveCompassPip. The pip disappears automatically if the transform dies.
        /// </summary>
        public int AddCompassPip(Transform follow, Color color)
        {
            var m = new HudMarker { id = _nextMarkerId++, follow = follow, color = color };
            if (follow != null) m.pos = follow.position;
            _markers.Add(m);
            return m.id;
        }

        /// <summary>Add a static compass/minimap pip at a world position (location ping).</summary>
        public int AddCompassPip(Vector3 worldPos, Color color)
        {
            var m = new HudMarker { id = _nextMarkerId++, pos = worldPos, color = color };
            _markers.Add(m);
            return m.id;
        }

        public void RemoveCompassPip(int handle)
        {
            for (int i = _markers.Count - 1; i >= 0; i--)
                if (_markers[i].id == handle) _markers.RemoveAt(i);
        }

        /// <summary>
        /// Per-frame friend/foe marker set from TeamMarkers. The HUD keeps the list
        /// reference and projects it during Update; pass null (or an empty list) to
        /// clear. Markers off-screen or behind the camera are hidden automatically.
        /// </summary>
        public void SetTeamMarkers(List<TeamMarkerInfo> markers)
        {
            _teamMarkers = markers;
        }

        /// <summary>
        /// Per-frame laser-spot set from SpotHud (already filtered to the viewer's team).
        /// The HUD keeps the list reference and projects it during Update; pass null to
        /// clear. Unlike waypoints these are drawn through walls and clamped to the
        /// screen edge when off-view, so a spot is always findable.
        /// </summary>
        public void SetSpotCues(List<SpotCueInfo> cues)
        {
            _spotCues = cues;
        }

        /// <summary>Per-frame mortar firing cue from SpotHud; pass default to clear.</summary>
        public void SetMortarCue(MortarCueInfo cue)
        {
            _mortarCueInfo = cue;
        }

        // Settings toggles (SettingsScreen wiring).
        public void SetSpeedLinesEnabled(bool enabled) => _speedLinesEnabled = enabled;
        public void SetHitMarkersEnabled(bool enabled) => _hitMarkersEnabled = enabled;
        public void SetDamageNumbersEnabled(bool enabled) => _damageNumbersEnabled = enabled;

        // ------------------------------------------------------------------ build

        void BuildSpeedLines()
        {
            _speedLines = new SpeedLinesElement();
            _root.Add(_speedLines);
        }

        void BuildTeamMarkerLayer()
        {
            _teamMarkerLayer = new VisualElement { pickingMode = PickingMode.Ignore };
            Styles.AbsoluteFill(_teamMarkerLayer);
            _root.Add(_teamMarkerLayer);
        }

        void BuildSpotLayer()
        {
            _spotLayer = new VisualElement { pickingMode = PickingMode.Ignore };
            Styles.AbsoluteFill(_spotLayer);
            _root.Add(_spotLayer);

            // Spots go in their own sub-layer so the mortar cue, added after it, always
            // draws on top — the firing solution is the element being acted on.
            _spotMarkerLayer = new VisualElement { pickingMode = PickingMode.Ignore };
            Styles.AbsoluteFill(_spotMarkerLayer);
            _spotLayer.Add(_spotMarkerLayer);

            _mortarCue = new MortarCueElement();
            _spotLayer.Add(_mortarCue);
        }

void BuildMinimap()
        {
            _minimapRoot = new VisualElement { pickingMode = PickingMode.Ignore };
            Styles.Absolute(_minimapRoot, right: Hud2026Layout.SafeMargin,
                top: Hud2026Layout.CornerOpticalTop);
            _minimapRoot.style.width = MinimapSize;
            _minimapRoot.style.height = MinimapSize;

            _sensorRadar = new SensorRadarElement();
            _minimapRoot.Add(_sensorRadar);

            // Retained as empty compatibility layers: existing minimap callers can keep
            // pushing view state while the sensor owns actual rendering.
            _minimapImage = new VisualElement { pickingMode = PickingMode.Ignore };
            _minimapIconLayer = new VisualElement { pickingMode = PickingMode.Ignore };
            _minimapBezel = new VisualElement { pickingMode = PickingMode.Ignore };
            _minimapRoot.style.display = DisplayStyle.Flex;
            _root.Add(_minimapRoot);
        }

        void BuildCourseLine()
        {
            _courseLabel = Styles.HudText("", 14, Styles.Accent, true);
            _courseLabel.style.letterSpacing = 1f;
            _courseLabel.style.display = DisplayStyle.None;
            PositionCourseLine();
            _root.Add(_courseLabel);
        }

void PositionCourseLine()
        {
            Styles.Absolute(_courseLabel, left: Hud2026Layout.SafeMargin,
                top: Hud2026Layout.CornerOpticalTop + MinimapSize + 12f);
        }

void BuildCompass()
        {
            _compass = new CompassElement();
            Styles.Absolute(_compass, top: 14f);
            _compass.style.left = Length.Percent(50);
            _compass.style.translate = new Translate(Length.Percent(-50), 0f);
            _root.Add(_compass);
        }

void BuildBanner()
        {
            _banner = Styles.HudText("", 15, Hud2026Layout.Amber, true);
            _banner.style.letterSpacing = 1.8f;
            Styles.Absolute(_banner, top: 118f);
            _banner.style.left = Length.Percent(50);
            _banner.style.translate = new Translate(Length.Percent(-50), 0f);
            _banner.style.minWidth = 270f;
            _banner.style.height = 38f;
            _banner.style.paddingLeft = 18f;
            _banner.style.paddingRight = 18f;
            _banner.style.backgroundColor = new Color(0.012f, 0.028f, 0.040f, 0.18f);
            _banner.style.borderLeftWidth = 2f;
            _banner.style.borderRightWidth = 2f;
            _banner.style.borderLeftColor = Hud2026Layout.Amber;
            _banner.style.borderRightColor = Hud2026Layout.Amber;
            _banner.style.unityTextAlign = TextAnchor.MiddleCenter;
            _banner.style.display = DisplayStyle.None;
            _root.Add(_banner);
        }

        /// <summary>
        /// Objective + tally, centred under the alert banner. Hidden entirely when no
        /// match is running so the sandbox HUD is unchanged.
        /// </summary>
void BuildMatchStrip()
        {
            _matchStrip = Styles.Column();
            Styles.Absolute(_matchStrip, top: 52f);
            _matchStrip.style.left = Length.Percent(50f);
            _matchStrip.style.translate = new Translate(Length.Percent(-50), 0f);
            _matchStrip.style.width = 520f;
            _matchStrip.style.height = 54f;
            _matchStrip.style.alignItems = Align.Center;
            _matchStrip.style.justifyContent = Justify.Center;
            _matchStrip.style.backgroundColor = Hud2026Layout.Glass;
            _matchStrip.style.borderTopWidth = 1f;
            _matchStrip.style.borderBottomWidth = 1f;
            _matchStrip.style.borderTopColor = new Color(
                Hud2026Layout.Cyan.r, Hud2026Layout.Cyan.g, Hud2026Layout.Cyan.b, 0.42f);
            _matchStrip.style.borderBottomColor = new Color(
                Hud2026Layout.Cyan.r, Hud2026Layout.Cyan.g, Hud2026Layout.Cyan.b, 0.42f);
            _matchStrip.style.display = DisplayStyle.None;
            _matchStrip.pickingMode = PickingMode.Ignore;

            _matchTally = Styles.HudText("", 20, Hud2026Layout.Ice, true);
            _matchTally.style.letterSpacing = 2.1f;
            _matchTally.style.unityTextAlign = TextAnchor.MiddleCenter;
            _matchStrip.Add(_matchTally);

            // Retained as non-rendered compatibility handles for scoreboard logic.
            _matchStage = Styles.HudText("", 1, Color.clear);
            _matchObjective = Styles.HudText("", 1, Color.clear);
            _matchLock = Styles.HudText("", 1, Color.clear);
            _matchStage.style.display = DisplayStyle.None;
            _matchObjective.style.display = DisplayStyle.None;
            _matchLock.style.display = DisplayStyle.None;
            _root.Add(_matchStrip);
        }

void BuildFeed()
        {
            _feed = Styles.Column();
            _feed.name = FeedElementName;
            Styles.Absolute(_feed, right: Hud2026Layout.SafeMargin,
                top: Hud2026Layout.CornerOpticalTop +
                     Hud2026Layout.CornerInstrumentSize + 14f);
            _feed.style.width = 292f;
            _feed.pickingMode = PickingMode.Ignore;
            _feed.style.alignItems = Align.FlexEnd;
            _root.Add(_feed);
        }

        /// <summary>
        /// Hold-Tab match summary. Deliberately NOT a MenuLayer surface: it must not
        /// free the cursor, must not disable gameplay input and must never eat an Esc —
        /// it is HUD content that hides itself whenever a real menu is up.
        /// </summary>
        void BuildScoreboard()
        {
            Label Cell(string text, Color color, bool bold)
            {
                var l = Styles.Label(text, 13, color, bold);
                l.style.height = 22f;
                l.style.unityTextAlign = TextAnchor.MiddleLeft;
                return l;
            }

            _scoreboard = Styles.Column();
            _scoreboard.pickingMode = PickingMode.Ignore;
            _scoreboard.style.position = Position.Absolute;
            _scoreboard.style.left = Length.Percent(50f);
            _scoreboard.style.top = Length.Percent(38f);
            _scoreboard.style.translate = new Translate(Length.Percent(-50), Length.Percent(-50));
            _scoreboard.style.width = 560f;
            Styles.Panel(_scoreboard);
            SkinLibrary.PanelChrome(_scoreboard);
            Styles.Pad(_scoreboard, 18f);
            _scoreboard.style.display = DisplayStyle.None;

            var title = Styles.Row();
            title.style.justifyContent = Justify.SpaceBetween;
            title.Add(Styles.Label("CLAIM STATUS", 16, Styles.Accent, true));
            _sbClock = Styles.Label("", 16, Styles.Text, true);
            title.Add(_sbClock);
            _scoreboard.Add(title);

            _sbObjective = Styles.Label("", 12, Styles.TextDim);
            _sbObjective.style.marginTop = 2f;
            _sbObjective.style.marginBottom = 10f;
            _scoreboard.Add(_sbObjective);

            var grid = Styles.Row();
            grid.style.justifyContent = Justify.SpaceBetween;

            var names = Styles.Column();
            names.Add(Cell(" ", Styles.TextDim, true));
            string[] rows = { "SCORE", "CLAIMS", "GENERATORS", "SENTRIES", "DEATHS" };
            foreach (string r in rows) names.Add(Cell(r, Styles.TextDim, false));
            grid.Add(names);

            for (int t = 0; t < 2; t++)
            {
                Team team = t == 0 ? Team.Alpha : Team.Beta;
                Label[] cells = t == 0 ? _sbAlphaCells : _sbBetaCells;
                var col = Styles.Column();
                col.style.alignItems = Align.FlexEnd;
                col.style.minWidth = 110f;
                var header = Cell(TeamUtil.DisplayName(team).ToUpperInvariant(),
                    TeamUtil.AccentColor(team), true);
                col.Add(header);
                for (int i = 0; i < cells.Length; i++)
                {
                    cells[i] = Cell("-", Styles.Text, i == 0);
                    col.Add(cells[i]);
                }
                grid.Add(col);
            }
            _scoreboard.Add(grid);

            var hint = Styles.Label("hold TAB", 10, Styles.TextDim);
            hint.style.alignSelf = Align.Center;
            hint.style.marginTop = 12f;
            _scoreboard.Add(hint);

            _root.Add(_scoreboard);
        }

        /// <summary>
        /// The death beat's HUD half: attribution, redeploy countdown, a red damage
        /// flash and a low-health frame. HUD content, deliberately not a MenuLayer
        /// surface — Esc and the pause menu keep working over a corpse.
        /// </summary>
void BuildDeathOverlay()
        {
            _damageFlash = Styles.FullScreen();
            _damageFlash.style.display = DisplayStyle.None;
            _root.Add(_damageFlash);
            _lowHealthFrame = Styles.FullScreen();
            _lowHealthFrame.style.display = DisplayStyle.None;
            _root.Add(_lowHealthFrame);

            _deathOverlay = Styles.Column();
            _deathOverlay.pickingMode = PickingMode.Ignore;
            _deathOverlay.style.position = Position.Absolute;
            _deathOverlay.style.left = Length.Percent(50f);
            _deathOverlay.style.top = Length.Percent(30f);
            _deathOverlay.style.translate =
                new Translate(Length.Percent(-50), Length.Percent(-50));
            _deathOverlay.style.alignItems = Align.Center;
            _deathOverlay.style.display = DisplayStyle.None;
            _deathTitle = Styles.HudText("DESTROYED", 26, Hud2026Layout.Amber, true);
            _deathTitle.style.letterSpacing = 3f;
            _deathOverlay.Add(_deathTitle);
            _deathCountdown = Styles.HudText("", 14, Hud2026Layout.Ice);
            _deathCountdown.style.marginTop = 6f;
            _deathOverlay.Add(_deathCountdown);
            _root.Add(_deathOverlay);
        }

        void OnPlayerSpawnedHud(GameObject player)
        {
            _deathAt = float.MinValue;
            if (_deathOverlay != null) _deathOverlay.style.display = DisplayStyle.None;
        }

        /// <summary>The victory/defeat beat's HUD half — a moment before the results.</summary>
        void OnMatchEndedHud(MatchOutcome outcome)
        {
            var director = MatchDirector.Instance;
            Team view = director != null ? director.ViewTeam : Team.Alpha;
            bool won = (outcome == MatchOutcome.AlphaWin && view == Team.Alpha) ||
                       (outcome == MatchOutcome.BetaWin && view == Team.Beta);
            string text = outcome == MatchOutcome.Draw ? "DRAW"
                : won ? "VICTORY" : "DEFEAT";
            ShowAlert(text, 2.4f, won ? Styles.Positive : Styles.Danger);
            // Course timing is over with the match, whatever state it was in.
            _courseRunning = false;
            _courseFinishedTime = -1f;
        }

void OnFlagStateChangedHud(Team flagTeam, FlagCarryState state)
        {
            MatchDirector director = MatchDirector.Instance;
            Team view = director != null ? director.ViewTeam : Team.Alpha;
            bool ours = flagTeam == view;
            switch (state)
            {
                case FlagCarryState.Carried:
                    ShowAlert(ours ? "ENEMY RUN MOVING" : "OUR RUN MOVING",
                        2f, Hud2026Layout.Amber);
                    break;
                case FlagCarryState.Dropped:
                    ShowAlert("KEY LOOSE", 2f, Hud2026Layout.Amber);
                    break;
                default:
                    ShowAlert(ours ? "KEY RESET TO OUR RELAY" : "KEY RESET TO ENEMY RELAY",
                        2f, Hud2026Layout.Mint);
                    break;
            }
        }


        void UpdateDeathOverlay(float now)
        {
            if (_deathOverlay == null ||
                _deathOverlay.style.display == DisplayStyle.None) return;
            float left = Mathf.Max(0f, _respawnDelay - (now - _deathAt));
            _deathCountdown.text = left > 0.05f
                ? "REDEPLOY IN " + left.ToString("0.0") + "s"
                : "REDEPLOYING…";
        }

void UpdateDamageFeedback(float now, bool hasAvatar)
        {
            // Health urgency is communicated by the health arc itself.
        }

        void UpdateScoreboard(float now)
        {
            var director = MatchDirector.Instance;
            MatchCore core = director != null ? director.Core : null;
            bool show = _relay != null && _relay.ScoreboardHeld
                && !MenuLayer.AnyOpen && core != null;
            _scoreboard.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
            if (!show) return;
            if (now < _sbNextFill) return;
            _sbNextFill = now + 0.25f;

            _sbClock.text = core.Rules.HasTimeLimit
                ? MatchCore.FormatTime(core.Remaining)
                : MatchCore.FormatTime(core.Elapsed);

            Team view = director.ViewTeam;
            _sbObjective.text = core.State == MatchState.Active
                ? MatchCore.ObjectiveText(core.StageFor(view), MatchCore.Opponent(view))
                : "MATCH " + core.State.ToString().ToUpperInvariant();

            for (int t = 0; t < 2; t++)
            {
                Team team = t == 0 ? Team.Alpha : Team.Beta;
                Label[] cells = t == 0 ? _sbAlphaCells : _sbBetaCells;
                TeamStats s = core.Stats(team);
                cells[0].text = core.Score(team).ToString();
                cells[1].text = core.Rules.HasCapTarget
                    ? s.captures + " / " + core.Rules.capTarget
                    : s.captures.ToString();
                cells[2].text = s.generatorsDestroyed.ToString();
                cells[3].text = s.turretsDestroyed.ToString();
                cells[4].text = s.deaths.ToString();
            }
        }

        void BuildReticle()
        {
            _reticle = new ReticleElement();
            _root.Add(_reticle);

            _reticleSubText = Styles.HudText("", 12, Styles.Accent, true);
            _reticleSubText.style.position = Position.Absolute;
            _reticleSubText.style.left = Length.Percent(50);
            _reticleSubText.style.top = Length.Percent(50);
            _reticleSubText.style.translate = new Translate(Length.Percent(-50), 26f);
            _reticleSubText.style.unityTextAlign = TextAnchor.MiddleCenter;
            _reticleSubText.style.display = DisplayStyle.None;
            _root.Add(_reticleSubText);
        }

        void BuildDamageNumbers()
        {
            for (int i = 0; i < DamageNumberMax; i++)
            {
                var l = Styles.HudText("", 14, Color.white, true);
                l.style.position = Position.Absolute;
                l.style.translate = new Translate(Length.Percent(-50), Length.Percent(-50));
                l.style.display = DisplayStyle.None;
                _root.Add(l);
                _damageNumbers[i] = new DamageNumber { label = l };
            }
        }

        void BuildPromptAndDrone()
        {
            _prompt = Styles.Label("", 14, Styles.Text, false);
            _prompt.style.position = Position.Absolute;
            _prompt.style.left = Length.Percent(50);
            _prompt.style.top = Length.Percent(60);
            _prompt.style.translate = new Translate(Length.Percent(-50), 0f);
            _prompt.style.backgroundColor = Styles.Bg;
            Styles.Border(_prompt, 1f, Styles.OutlineDim, 4f);
            _prompt.style.paddingLeft = 10f;
            _prompt.style.paddingRight = 10f;
            _prompt.style.paddingTop = 4f;
            _prompt.style.paddingBottom = 4f;
            _prompt.style.display = DisplayStyle.None;
            _root.Add(_prompt);

            _droneStatus = Styles.HudText("", 11, Styles.Accent, true);
            _droneStatus.style.position = Position.Absolute;
            _droneStatus.style.left = Length.Percent(50);
            _droneStatus.style.top = Length.Percent(65);
            _droneStatus.style.translate = new Translate(Length.Percent(-50), 0f);
            _droneStatus.style.letterSpacing = 2f;
            _droneStatus.style.unityTextAlign = TextAnchor.MiddleCenter;
            _droneStatus.style.display = DisplayStyle.None;
            _root.Add(_droneStatus);
        }

void BuildBars()
        {
            _barsCluster = new VisualElement { pickingMode = PickingMode.Ignore };
            Styles.AbsoluteFill(_barsCluster);

            _leftStatusRail = new PlayerStatusRailElement(false);
            _leftStatusRail.style.position = Position.Absolute;
            _leftStatusRail.style.left = Hud2026Layout.SideRailEdge;
            _leftStatusRail.style.top = Length.Percent(Hud2026Layout.SideRailTopPercent);
            _leftStatusRail.style.height = Length.Percent(Hud2026Layout.SideRailHeightPercent);
            _barsCluster.Add(_leftStatusRail);

            _rightStatusRail = new PlayerStatusRailElement(true);
            _rightStatusRail.style.position = Position.Absolute;
            _rightStatusRail.style.right = Hud2026Layout.SideRailEdge;
            _rightStatusRail.style.top = Length.Percent(Hud2026Layout.SideRailTopPercent);
            _rightStatusRail.style.height = Length.Percent(Hud2026Layout.SideRailHeightPercent);
            _barsCluster.Add(_rightStatusRail);
            _root.Add(_barsCluster);

            // Legacy fields remain null intentionally; status rails are color-only.
            _healthFill = null;
            _energyFill = null;
            _healthValue = null;
            _energyValue = null;
            _armorTag = null;
            _nvgTag = null;
        }

        VisualElement MakeThinBarRow(string tag, Color fillColor, out VisualElement fill, out Label value,
            float barWidth = 286f)
        {
            var row = Styles.Row();
            row.pickingMode = PickingMode.Ignore;
            row.style.alignSelf = Align.Stretch;
            row.style.marginLeft = 14f;
            row.style.marginRight = 14f;
            row.style.alignItems = Align.Center;

            var tagLabel = Styles.HudText(tag, 12, Styles.TextDim, true);
            tagLabel.style.width = 28f;
            tagLabel.style.letterSpacing = 1.2f;
            row.Add(tagLabel);

            var bar = Styles.ThinBar(barWidth, 8f);
            bar.style.flexGrow = 1f;
            bar.style.flexShrink = 1f;
            fill = Styles.BarFill(fillColor);
            bar.Add(fill);
            row.Add(bar);

            value = Styles.HudText("0", 17, Styles.Text, true);
            value.style.width = 46f;
            value.style.marginLeft = 9f;
            value.style.unityTextAlign = TextAnchor.MiddleRight;
            row.Add(value);
            return row;
        }

void BuildSpeedometer()
        {
            _speedPanel = new VisualElement { pickingMode = PickingMode.Ignore };
            Styles.Absolute(_speedPanel, bottom: 24f);
            _speedPanel.style.left = Length.Percent(50f);
            _speedPanel.style.translate = new Translate(Length.Percent(-50f), 0f);
            _speedPanel.style.width = Hud2026Layout.SpeedInstrumentWidth;
            _speedPanel.style.height = Hud2026Layout.SpeedInstrumentHeight;
            _speedInstrument = new TraversalSpeedElement();
            _speedPanel.Add(_speedInstrument);
            _root.Add(_speedPanel);

            _skiMeter = null;
            _speedTitle = null;
            _speedLabel = null;
            _speedUnit = null;
            _moveTag = null;
            _speedTrend = null;

            _toastColumn = Styles.Column();
            Styles.Absolute(_toastColumn, top: 142f);
            _toastColumn.style.left = Length.Percent(50);
            _toastColumn.style.translate = new Translate(Length.Percent(-50), 0f);
            _toastColumn.pickingMode = PickingMode.Ignore;
            _toastColumn.style.alignItems = Align.Center;
            _root.Add(_toastColumn);
        }

void BuildBottomRight()
        {
            var holder = Styles.Column();
            Styles.Absolute(holder, right: Hud2026Layout.SafeMargin, bottom: 30f);
            holder.style.width = 310f;
            holder.style.height = 104f;
            holder.style.alignItems = Align.Stretch;
            holder.pickingMode = PickingMode.Ignore;

            _infantryCluster = Styles.Column();
            _infantryCluster.pickingMode = PickingMode.Ignore;
            _infantryCluster.style.width = Length.Percent(100f);
            _infantryCluster.style.alignItems = Align.FlexEnd;

            _weaponName = Styles.HudText("—", 16, Hud2026Layout.Ice, true);
            _weaponName.style.letterSpacing = 1.4f;
            _weaponName.style.unityTextAlign = TextAnchor.MiddleRight;
            _infantryCluster.Add(_weaponName);

            var ammoRow = Styles.Row();
            ammoRow.style.alignSelf = Align.FlexEnd;
            ammoRow.style.alignItems = Align.FlexEnd;
            _ammoLabel = Styles.HudText("∞", 42, Hud2026Layout.Ice, true);
            _ammoLabel.style.unityTextAlign = TextAnchor.LowerRight;
            ammoRow.Add(_ammoLabel);
            _ammoReserveLabel = Styles.HudText("", 24, Hud2026Layout.Cyan, true);
            _ammoReserveLabel.style.marginLeft = 7f;
            _ammoReserveLabel.style.marginBottom = 5f;
            _ammoReserveLabel.style.unityTextAlign = TextAnchor.LowerRight;
            ammoRow.Add(_ammoReserveLabel);
            _infantryCluster.Add(ammoRow);

            _weaponReadyLine = new WeaponReadinessLineElement();
            _weaponReadyLine.style.width = 210f;
            _weaponReadyLine.style.alignSelf = Align.FlexEnd;
            _infantryCluster.Add(_weaponReadyLine);
            holder.Add(_infantryCluster);

            _vehicleCluster = Styles.Column();
            _vehicleCluster.style.alignItems = Align.FlexEnd;
            _vehicleCluster.style.display = DisplayStyle.None;
            _vehName = Styles.HudText("VEHICLE", 16, Hud2026Layout.Ice, true);
            _vehAltLabel = Styles.HudText("ALT —", 24, Hud2026Layout.Cyan, true);
            _vehFlareLabel = Styles.HudText("FLARES —", 13, Styles.TextDim, false);
            _vehicleCluster.Add(_vehName);
            _vehicleCluster.Add(_vehAltLabel);
            _vehicleCluster.Add(_vehFlareLabel);
            holder.Add(_vehicleCluster);

            _carriedLabel = null;
            _packDot = null;
            _packLabel = null;
            _vehHealthFill = null;
            _vehEnergyFill = null;
            _root.Add(holder);
        }

        void BuildPips()
        {
            for (int i = 0; i < PipMax; i++)
            {
                var container = new VisualElement { pickingMode = PickingMode.Ignore };
                container.style.position = Position.Absolute;
                container.style.left = Length.Percent(50);
                container.style.top = Length.Percent(50);
                container.style.width = 34f;
                container.style.height = PipRadius * 2f;
                container.style.translate = new Translate(Length.Percent(-50), Length.Percent(-50));
                container.style.flexDirection = FlexDirection.Column;
                container.style.alignItems = Align.Center;
                container.style.display = DisplayStyle.None;

                var bar = new VisualElement { pickingMode = PickingMode.Ignore };
                bar.style.width = 34f;
                bar.style.height = 7f;
                bar.style.backgroundColor = Styles.Danger;
                Styles.Border(bar, 0f, Color.clear, 2f);
                container.Add(bar);

                _root.Add(container);
                _pips[i] = new Pip { root = container };
            }
        }

        // ------------------------------------------------------------------ events

void OnObjectDestroyed(Health victim, DamageInfo info)
        {
            if (victim == null) return;

            PlayerAvatar local = LocalPlayerContext.Avatar;
            PlayerAvatar victimAvatar = victim.GetComponentInParent<PlayerAvatar>();
            bool victimIsLocal = local != null && victimAvatar == local;
            string victimName = victimIsLocal ? "YOU" :
                string.IsNullOrEmpty(victim.displayName) ? "UNKNOWN" :
                victim.displayName.ToUpperInvariant();

            Health killer = null;
            PlayerAvatar killerAvatar = null;
            string killerName = null;
            if (!info.selfInflicted && info.source != null)
            {
                killer = info.source.GetComponentInParent<Health>();
                killerAvatar = info.source.GetComponentInParent<PlayerAvatar>();
                if (killer != null && killer != victim)
                    killerName = local != null && killerAvatar == local ? "YOU" :
                        string.IsNullOrEmpty(killer.displayName) ? "UNKNOWN" :
                        killer.displayName.ToUpperInvariant();
            }

            bool localBeat = victimIsLocal || killerName == "YOU";
            string line;
            if (killerName != null)
            {
                string weapon = WeaponFeedTag(info.source);
                line = killerName + "  › " + weapon + " ›  " + victimName;
                if (killer != null && killer.team == victim.team)
                    line += "  TEAM";
            }
            else
            {
                line = victimName + (info.selfInflicted ? "  › SELF" : "  › WORLD");
            }

            if (victimAvatar != null && victimAvatar.motor != null &&
                !victimAvatar.motor.Grounded)
                line += "  ◇";
            TargetableEntity victimTarget = victim.GetComponentInParent<TargetableEntity>();
            if (IsFlagCarrier(victimTarget)) line += "  ⚑";
            AddFeedLine(line, localBeat);

            if (victimIsLocal && _deathOverlay != null)
            {
                if (_respawnDelay <= 0f || _deathAt == float.MinValue)
                {
                    RespawnManager rm = UnityEngine.Object.FindAnyObjectByType<RespawnManager>();
                    if (rm != null) _respawnDelay = rm.respawnDelay;
                }
                _deathAt = Time.time;
                _deathTitle.text = killerName != null && killerName != "YOU"
                    ? "DESTROYED BY " + killerName : "DESTROYED";
                _deathOverlay.style.display = DisplayStyle.Flex;
            }
        }

static string WeaponFeedTag(GameObject source)
        {
            if (source == null) return "WORLD";
            WeaponController weapons = source.GetComponentInParent<WeaponController>();
            WeaponDefinition current = weapons != null ? weapons.Current : null;
            if (current == null || string.IsNullOrEmpty(current.displayName)) return "IMPACT";
            string name = current.displayName.ToUpperInvariant();
            if (name.Contains("DISC") || name.Contains("SPIN")) return "◉";
            if (name.Contains("CHAIN")) return "≋";
            if (name.Contains("MORTAR") || name.Contains("GRENADE")) return "✦";
            if (name.Contains("LASER") || name.Contains("BEAM")) return "─";
            return name;
        }

        static bool IsFlagCarrier(TargetableEntity target)
        {
            if (target == null) return false;
            var flags = RegistryOf<CarryableFlag>.Items;
            for (int i = 0; i < flags.Count; i++)
                if (flags[i] != null && flags[i].Carrier == target) return true;
            return false;
        }


        /// <summary>
        /// The victim is already gone (R27 §2(b)). Same feed line, sourced from the tombstone.
        ///
        /// <para>Deliberately NOT folded into <see cref="OnObjectDestroyed"/> with a null check:
        /// that method returns on <c>victim == null</c>, and teaching one null to mean two
        /// different things is the conflation this project keeps splitting. What it cannot do is
        /// the LOCAL-PLAYER branch — a retired victim has no <c>PlayerAvatar</c> to compare
        /// against, so there is no death overlay here. That is correct rather than missing: the
        /// local player's own body is despawned by respawn, not by the commit drain, and it
        /// still arrives on the live path.</para>
        /// </summary>
void OnObjectDestroyedRetired(RetiredEntity victim, DamageInfo info)
        {
            string victimName = string.IsNullOrEmpty(victim.DisplayName)
                ? "UNKNOWN" : victim.DisplayName.ToUpperInvariant();
            string killerName = null;
            if (!info.selfInflicted && info.source != null)
            {
                Health killer = info.source.GetComponentInParent<Health>();
                if (killer != null)
                {
                    PlayerAvatar local = LocalPlayerContext.Avatar;
                    killerName = local != null &&
                        info.source.GetComponentInParent<PlayerAvatar>() == local
                        ? "YOU" : string.IsNullOrEmpty(killer.displayName)
                            ? "UNKNOWN" : killer.displayName.ToUpperInvariant();
                }
            }

            string line = killerName != null
                ? killerName + "  › " + WeaponFeedTag(info.source) + " ›  " + victimName
                : victimName + (info.selfInflicted ? "  › SELF" : "  › WORLD");
            AddFeedLine(line, killerName == "YOU");
        }

        // Identical notifications inside this window are one event stuttering
        // (playtest: "Resupplied" fired 3-6x per pad visit — multi-collider trigger
        // enters plus pad-edge flutter), not information. Dedupe at the display.
        const float NotificationDedupeSeconds = 2.5f;
        string _lastNotification;
        float _lastNotificationAt = -999f;

        // F0029: power IS the flag shield, but its flip only ever surfaced as a
        // quiet objective-text change. Announce the beat that changes what players
        // may do. Edge-tracked per team, because PowerNetwork re-raises with an
        // unchanged value on every generator register (scene load, world reset);
        // the first observation per session is baseline, not a flip.
        readonly System.Collections.Generic.Dictionary<Team, bool> _lastPower =
            new System.Collections.Generic.Dictionary<Team, bool>();

        void OnPowerChanged(Team team, bool powered)
        {
            bool known = _lastPower.TryGetValue(team, out bool prev);
            _lastPower[team] = powered;
            if (!known || prev == powered) return;
            // World-reset repairs re-power both bases under SuppressNotifications;
            // honor the same mute here so a restart doesn't open with beat spam.
            if (GameEvents.NotificationsMuted) return;

            var director = MatchDirector.Instance;
            MatchCore core = director != null ? director.Core : null;
            if (core == null || core.State != MatchState.Active) return;

            bool enemy = director.ViewTeam != team;
            string faction = TeamUtil.DisplayName(team).ToUpperInvariant();
            string msg = powered
                ? faction + " POWER RESTORED"
                : enemy
                    ? faction + " POWER DOWN — TAKE THE KEY"
                    : faction + " POWER DOWN — RELAY BLOCKED";
            AddFeedLine(msg);
            // The enemy field dropping is the "go" moment of the whole mode — give
            // it the big alert treatment, not just a feed line.
            if (enemy && !powered) ShowAlert(msg, 4f);
        }

        void OnNotification(string message)
        {
            float now = Time.time;
            if (message == _lastNotification &&
                now - _lastNotificationAt < NotificationDedupeSeconds)
                return; // window anchored at the shown line, so a real repeat still shows
            _lastNotification = message;
            _lastNotificationAt = now;
            AddFeedLine(message);
        }

        // GameEvents.DamageDealt — raised by the combat layer for local-player-dealt hits.
        void OnDamageDealt(Vector3 worldPos, float amount, bool lethal)
        {
            if (_hitMarkersEnabled) _reticle.FlashHit(lethal);
            if (!_damageNumbersEnabled) return;

            float now = Time.time;
            // Aggregate rapid hits on (approximately) the same victim.
            for (int i = 0; i < DamageNumberMax; i++)
            {
                var n = _damageNumbers[i];
                if (!n.active || now - n.time > DamageAggregateWindow) continue;
                if ((n.worldPos - worldPos).sqrMagnitude > 4f) continue;
                n.amount += amount;
                n.lethal |= lethal;
                n.worldPos = worldPos;
                ApplyDamageNumberText(n);
                return;
            }

            var num = _damageNumbers[_damageCursor];
            _damageCursor = (_damageCursor + 1) % DamageNumberMax;
            num.active = true;
            num.time = now;
            num.worldPos = worldPos;
            num.amount = amount;
            num.lethal = lethal;
            ApplyDamageNumberText(num);
            num.label.style.display = DisplayStyle.Flex;
        }

        static void ApplyDamageNumberText(DamageNumber n)
        {
            n.label.text = Mathf.Max(1, Mathf.RoundToInt(n.amount)).ToString();
            n.label.style.color = n.lethal ? Styles.Danger : Color.white;
            n.label.style.fontSize = n.lethal ? 17 : 14;
        }

        void OnXpGained(int amount, string reason)
        {
            ShowToast("+" + amount + " XP" +
                      (string.IsNullOrEmpty(reason) ? "" : " — " + reason), Styles.XpGold);
        }

        void OnLevelUp(int newLevel)
        {
            ShowAlert("LEVEL " + newLevel + " REACHED", 4f, Styles.XpGold);
        }

        void OnLockWarning(TargetableEntity target)
        {
            _lockWarnTarget = target;
            _lockWarnedAt = Time.time;
        }

        void OnCourseStarted()
        {
            _courseRunning = true;
            _courseStartedAt = Time.time;
            _courseProgressAt = Time.time;
            _courseGate = 0;
            _courseTotal = 0;
            _courseFinishedTime = -1f;
        }

        void OnGateReached(int gate, int total)
        {
            _courseGate = gate;
            _courseTotal = total;
            _courseProgressAt = Time.time;
        }

        void OnCourseReset()
        {
            _courseRunning = false;
            _courseFinishedTime = -1f;
        }

        void OnCourseFinished(float seconds)
        {
            _courseRunning = false;
            _courseFinishedTime = seconds;
            _courseFinishedAt = Time.time;
        }

        void OnLocalDamaged(DamageInfo info)
        {
            if (_avatar == null) return;
            _damageFlashUntil = Time.time +
                Mathf.Clamp(info.amount * 0.006f, 0.12f, 0.4f);
            Vector3 origin = _avatar.transform.position + Vector3.up;
            Vector3 dir = MathsUtil.Horizontal(info.hitPoint - origin);
            if (dir.sqrMagnitude < 0.01f) return;
            var cam = Camera.main;
            Transform view = cam != null ? cam.transform : _avatar.transform;
            Vector3 fwd = MathsUtil.Horizontal(view.forward);
            if (fwd.sqrMagnitude < 0.001f) fwd = Vector3.forward;
            float angle = Vector3.SignedAngle(fwd, dir, Vector3.up);

            var pip = _pips[_pipCursor];
            _pipCursor = (_pipCursor + 1) % PipMax;
            pip.time = Time.time;
            pip.root.style.rotate = new Rotate(angle);
            pip.root.style.display = DisplayStyle.Flex;
            pip.root.style.opacity = 1f;
        }

        /// <summary>
        /// Append a feed line, collapsing repeats into a ×N counter on the line that
        /// is already showing them (playtest: turrets farming the training dummies
        /// pinned the feed at permanent spam and pushed every real event off-screen).
        /// Scans every live line rather than only the newest — the farm alternated
        /// two victims, so last-line-only matching would never catch A/B/A/B. Lines
        /// already fading out are skipped, so a repeat after the beat has visually
        /// ended reads as a fresh event rather than resurrecting an old one.
        /// </summary>
void AddFeedLine(string message, bool highlight = false)
        {
            if (_feed == null || string.IsNullOrEmpty(message)) return;

            float t = Time.time;
            for (int i = 0; i < _feedLines.Count; i++)
            {
                FeedLine live = _feedLines[i];
                if (live.message != message || t - live.time > FeedLifetime) continue;
                live.count++;
                live.time = t;
                live.label.text = message + "  ×" + live.count;
                live.label.style.opacity = 1f;
                return;
            }

            var l = Styles.HudText(message, 16,
                highlight
                    ? Hud2026Layout.Ice
                    : new Color(0.90f, 0.96f, 1f, 0.96f),
                highlight);
            l.style.minHeight = 32f;
            l.style.maxWidth = 292f;
            l.style.backgroundColor = new Color(0.012f, 0.028f, 0.040f,
                highlight ? 0.46f : 0.32f);
            l.style.borderRightWidth = highlight ? 3f : 1f;
            l.style.borderRightColor = highlight
                ? Hud2026Layout.Cyan : new Color(0.45f, 0.82f, 0.92f, 0.52f);
            l.style.paddingLeft = 11f;
            l.style.paddingRight = 11f;
            l.style.paddingTop = 5f;
            l.style.paddingBottom = 5f;
            l.style.unityTextAlign = TextAnchor.MiddleRight;
            l.style.marginTop = 5f;
            _feed.Add(l);
            _feedLines.Add(new FeedLine
            {
                label = l, time = t, message = message, count = 1
            });
            while (_feedLines.Count > FeedMax)
            {
                _feedLines[0].label.RemoveFromHierarchy();
                _feedLines.RemoveAt(0);
            }
        }

        // ------------------------------------------------------------------ update

        public void Update(PlayerAvatar avatar)
        {
            if (!_visible) return;
            float now = Time.time;
            if (avatar != _avatar) Rebind(avatar);
            UpdateScoreboard(now);
            UpdateDeathOverlay(now);
            UpdateDamageFeedback(now, avatar != null);

            UpdateFeed(now);
            UpdateCourse(now);
            UpdateMatch();
            UpdatePips(now);
            UpdateTeamMarkers();
            UpdateSpotCues(now);
            UpdateWaypoints(now);
            UpdateCompass();
            UpdateMinimap();
            UpdateDamageNumbers(now);
            UpdateToasts(now);

            bool hasAvatar = _avatar != null;
            bool inVehicle = hasAvatar && _avatar.InVehicle;
            if (inVehicle) ResolveVehicle(_avatar);
            else ClearVehicle();

            UpdateBars(now, hasAvatar);
            UpdateSpeed(hasAvatar, inVehicle, now);
            UpdateBottomRight(hasAvatar, inVehicle, now);
            UpdateBanner(now, inVehicle);
            UpdateReticle(hasAvatar, inVehicle);
            _reticle.Tick(now);
            UpdatePrompt(hasAvatar, inVehicle);
        }

void Rebind(PlayerAvatar avatar)
        {
            if (_boundHealth != null) _boundHealth.Damaged -= OnLocalDamaged;
            if (_boundPacks != null) _boundPacks.DeployBlocked -= OnDeployBlocked;
            if (_boundWeapons != null) _boundWeapons.Fired -= OnWeaponFired;

            _avatar = avatar;
            _boundHealth = avatar != null ? avatar.health : null;
            if (_boundHealth != null) _boundHealth.Damaged += OnLocalDamaged;
            _boundPacks = avatar != null ? avatar.packs : null;
            if (_boundPacks != null) _boundPacks.DeployBlocked += OnDeployBlocked;
            _boundWeapons = avatar != null ? avatar.weapons : null;
            if (_boundWeapons != null) _boundWeapons.Fired += OnWeaponFired;
            _missileLock = avatar != null ? avatar.GetComponent<MissileLock>() : null;
            _relay = avatar != null ? avatar.GetComponent<PlayerInputRelay>() : null;
            ClearVehicle();
        }

void OnWeaponFired(WeaponDefinition definition)
        {
            _weaponFiredAt = Time.time;
            _weaponFireInterval = definition != null
                ? Mathf.Max(0.05f, definition.fireInterval) : 0.1f;
        }


        /// <summary>
        /// F0048: a refused deploy used to be a silent no-op. The sim side
        /// (<see cref="PackController.DeployBlocked"/>) only names the reason;
        /// showing it — and not spamming it under a mashed key — is HUD policy.
        /// </summary>
        void OnDeployBlocked(string reason)
        {
            if (Time.unscaledTime - _lastDeployBlockedNotice < 0.5f) return;
            _lastDeployBlockedNotice = Time.unscaledTime;
            GameEvents.Notify("Cannot deploy: " + reason);
        }

        /// <summary>
        /// Bind the readouts for whatever the avatar is sitting in.
        ///
        /// Asking transform.root was wrong twice over: VehicleSeat only reparents
        /// avatars WITHOUT a NetworkObject and pose-follows the rest, so a seated
        /// player's root stays "Player(Clone)"; and vehicles live under a scene
        /// organizer, so even a reparented avatar roots at "Vehicles" rather than the
        /// rig. Both cases missed every GetComponent below — aboard a fully-built
        /// Shrike the panel read "VEHICLE" with empty HULL/BOOST bars and FLARES "—",
        /// while the ALT fallback raycast quietly measured the PLAYER's height and
        /// looked plausible (playtest F0027). The seat knows what it is; ask it, and
        /// keep the old root walk for rigs that expose no seat.
        /// </summary>
        void ResolveVehicle(PlayerAvatar avatar)
        {
            Transform root;
            bool seated;
            if (avatar.CurrentSeat is VehicleSeat seat)
            {
                var vr = seat.GetComponentInParent<VehicleRoot>();
                root = vr != null ? vr.transform : seat.transform.root;
                seated = true;
            }
            else
            {
                root = avatar.transform.root;
                seated = root != avatar.transform;
            }

            if (root == _vehRoot) return;
            _vehRoot = root;
            _vehRb = avatar.GetComponentInParent<Rigidbody>();
            _vehHealth = seated ? root.GetComponent<Health>() : null;
            _vehEnergy = seated ? root.GetComponent<EnergyPool>() : null;
            _vehFlares = seated ? root.GetComponentInChildren<FlareDispenser>() : null;
            _vehVr = root.GetComponent<VehicleRoot>();
            _vehFlyer = root.GetComponent<FlyerMotor>();
            _lastVehName = null;
            _lastVehAlt = int.MinValue;
            _lastVehFlares = int.MinValue;
        }

        void ClearVehicle()
        {
            _vehRoot = null;
            _vehRb = null;
            _vehHealth = null;
            _vehEnergy = null;
            _vehFlares = null;
            _vehVr = null;
            _vehFlyer = null;
        }

void UpdateBars(float now, bool hasAvatar)
        {
            _barsCluster.style.display = hasAvatar ? DisplayStyle.Flex : DisplayStyle.None;
            if (!hasAvatar) return;
            float hp = _avatar.health != null ? _avatar.health.Fraction : 0f;
            float energy = _avatar.energy != null ? _avatar.energy.Fraction : 0f;
            _lastHpFrac = hp;
            _leftStatusRail.SetState(hp, energy, now);
            _rightStatusRail.SetState(hp, energy, now);
        }

void UpdateSpeed(bool hasAvatar, bool inVehicle, float now)
        {
            _speedPanel.style.display = hasAvatar ? DisplayStyle.Flex : DisplayStyle.None;
            if (!hasAvatar)
            {
                _lastSpeedSampleTime = -999f;
                _smoothedAcceleration = 0f;
                _speedLines.SetState(0f, now);
                return;
            }

            float speed = inVehicle && _vehRb != null
                ? _vehRb.linearVelocity.magnitude
                : _avatar.motor != null ? _avatar.motor.Speed : 0f;
            _lastSpeed = Mathf.RoundToInt(speed);
            float cap = inVehicle ? 140f :
                _avatar.Armor != null ? Mathf.Max(60f, _avatar.Armor.absoluteSpeedCap) : 120f;
            _speedInstrument.SetState(speed, cap);

            bool ski = !inVehicle && _avatar.motor != null && _avatar.motor.Skiing;
            float intensity = 0f;
            if (_speedLinesEnabled && !inVehicle)
            {
                intensity = Mathf.Clamp01((speed - 38f) / 48f);
                if (!ski) intensity *= 0.45f;
            }
            _speedLines.SetState(intensity, now);
        }

void UpdateBottomRight(bool hasAvatar, bool inVehicle, float now)
        {
            _infantryCluster.style.display = hasAvatar && !inVehicle
                ? DisplayStyle.Flex : DisplayStyle.None;
            _vehicleCluster.style.display = inVehicle ? DisplayStyle.Flex : DisplayStyle.None;

            if (hasAvatar && !inVehicle)
            {
                WeaponDefinition def = _avatar.weapons != null ? _avatar.weapons.Current : null;
                if (def != _lastWeapon)
                {
                    _lastWeapon = def;
                    _weaponName.text = def != null
                        ? def.displayName.ToUpperInvariant() : "—";
                    _lastAmmo = int.MinValue;
                    _lastCap = int.MinValue;
                }

                AmmoInventory inv = _avatar.ammo;
                bool available = true;
                if (def != null && inv != null && !string.IsNullOrEmpty(def.ammoType))
                {
                    int current = inv.GetAmmo(def.ammoType);
                    int reserve = inv.GetCap(def.ammoType);
                    if (current != _lastAmmo || reserve != _lastCap)
                    {
                        _lastAmmo = current;
                        _lastCap = reserve;
                        _ammoLabel.text = current.ToString();
                        _ammoReserveLabel.text = reserve > 0 ? "/ " + reserve : "";
                    }
                    available = current > 0;
                }
                else
                {
                    _ammoLabel.text = "∞";
                    _ammoReserveLabel.text = "";
                }

                float readiness = Mathf.Clamp01((now - _weaponFiredAt) /
                    Mathf.Max(0.05f, _weaponFireInterval));
                _weaponReadyLine.SetState(readiness, available);
                _ammoLabel.style.color = available
                    ? Hud2026Layout.Ice : Hud2026Layout.Amber;
            }

            if (inVehicle)
            {
                string vname = _vehVr != null && _vehVr.def != null &&
                    !string.IsNullOrEmpty(_vehVr.def.displayName)
                    ? _vehVr.def.displayName.ToUpperInvariant() : "VEHICLE";
                if (vname != _lastVehName)
                {
                    _lastVehName = vname;
                    _vehName.text = vname;
                }

                float alt = _vehFlyer != null ? _vehFlyer.Altitude : -1f;
                int altI = alt >= 0f ? Mathf.RoundToInt(alt) : -1;
                if (altI != _lastVehAlt)
                {
                    _lastVehAlt = altI;
                    _vehAltLabel.text = altI >= 0 ? altI + " m" : "— m";
                }
                int flares = _vehFlares != null ? _vehFlares.flares : -1;
                if (flares != _lastVehFlares)
                {
                    _lastVehFlares = flares;
                    _vehFlareLabel.text = flares >= 0 ? "FLARES " + flares : "FLARES —";
                }
            }
        }

        void UpdateFeed(float now)
        {
            for (int i = _feedLines.Count - 1; i >= 0; i--)
            {
                float age = now - _feedLines[i].time;
                if (age > FeedLifetime + FeedFadeTime)
                {
                    _feedLines[i].label.RemoveFromHierarchy();
                    _feedLines.RemoveAt(i);
                }
                else if (age > FeedLifetime)
                {
                    _feedLines[i].label.style.opacity = 1f - (age - FeedLifetime) / FeedFadeTime;
                }
            }
        }

        /// <summary>
        /// Match objective, tally and clock. Reads authoritative state off
        /// MatchDirector rather than caching it from events, so a late-joining or
        /// rebuilt HUD is correct on its first frame.
        /// </summary>
void UpdateMatch()
        {
            MatchDirector director = MatchDirector.Instance;
            MatchCore core = director != null ? director.Core : null;
            if (core == null || core.State != MatchState.Active)
            {
                _matchStrip.style.display = DisplayStyle.None;
                SetFlagPip(null, Color.white);
                return;
            }

            Team view = director.ViewTeam;
            Team enemy = MatchCore.Opponent(view);
            FlagCarryState friendlyState = core.FlagOf(view);
            FlagCarryState enemyState = core.FlagOf(enemy);
            string friendlyFlag = friendlyState == FlagCarryState.AtStand ? "◆" : "◇";
            string enemyFlag = enemyState == FlagCarryState.AtStand ? "◆" : "◇";
            string clock = core.Rules.HasTimeLimit
                ? MatchCore.FormatTime(core.Remaining)
                : MatchCore.FormatTime(core.Elapsed);

            _matchStrip.style.display = DisplayStyle.Flex;
            _matchTally.text = friendlyFlag + "  " + core.Stats(view).captures +
                "     " + clock + "     " + core.Stats(enemy).captures + "  " + enemyFlag;

            RaidStage stage = core.StageFor(view);
            if (stage == RaidStage.ReturnFlag)
            {
                FlagStand home = FlagStand.For(view);
                SetFlagPip(home != null ? home.transform : null, Hud2026Layout.Mint);
            }
            else
            {
                CarryableFlag flag = CarryableFlag.For(enemy);
                SetFlagPip(flag != null ? flag.transform : null,
                    core.CanTakeFlagOf(enemy) ? Hud2026Layout.Amber : Styles.TextDim);
            }
        }

        /// <summary>
        /// The one-line status of whichever flag the player currently has a stake in:
        /// the enemy's lock while raiding it, or a loose flag's contest countdown.
        ///
        /// Both were invisible in the 2026-08-02 playtest. The lock was carried only by
        /// a dimmed compass pip, and the dropped window (F0034) by nothing at all — the
        /// tester concluded the flag insta-returned on carrier death because a state
        /// with no readout is indistinguishable from a state that never happened.
        /// </summary>
        void UpdateFlagStatusLine(MatchCore core, Team view, Team enemy)
        {
            // A loose flag outranks the lock: it is on a clock, and either side can
            // decide it. Own flag first — losing it is the more urgent of the two.
            for (int i = 0; i < 2; i++)
            {
                Team side = i == 0 ? view : enemy;
                CarryableFlag loose = CarryableFlag.For(side);
                if (loose == null || loose.State != FlagCarryState.Dropped) continue;

                bool ours = side == view;
                _matchLock.text = (ours ? "OUR KEY LOOSE — RECOVER IT  " : "KEY LOOSE — TAKE IT  ") +
                                  Mathf.CeilToInt(Mathf.Max(0f, loose.ReturnCountdown)) + "s";
                _matchLock.style.color = ours ? Styles.Danger : Styles.Positive;
                _matchLock.style.display = DisplayStyle.Flex;
                return;
            }

            if (!core.CanTakeFlagOf(enemy) &&
                core.FlagOf(enemy) == FlagCarryState.AtStand)
            {
                _matchLock.text = "◇ KEY SEALED — CUT " +
                                  TeamUtil.DisplayName(enemy).ToUpperInvariant() + " POWER";
                _matchLock.style.color = Styles.Warn;
                _matchLock.style.display = DisplayStyle.Flex;
                return;
            }

            _matchLock.style.display = DisplayStyle.None;
        }

        void SetFlagPip(Transform target, Color color)
        {
            if (ReferenceEquals(target, _flagPipTarget) && color == _flagPipColor) return;
            if (_flagPip >= 0)
            {
                RemoveCompassPip(_flagPip);
                _flagPip = -1;
            }
            _flagPipTarget = target;
            _flagPipColor = color;
            if (target != null) _flagPip = AddCompassPip(target, color);
        }

        void UpdateCourse(float now)
        {
            // Belt-and-braces against a stale timer (playtest: COURSE ran forever):
            // PracticeCourse.CourseReset is authoritative, but if the course object
            // died without firing it, dismiss after a minute of no gate progress.
            if (_courseRunning &&
                now - _courseProgressAt > PracticeCourse.ProgressTimeout + 15f)
                _courseRunning = false;

            if (_courseRunning)
            {
                _courseLabel.style.display = DisplayStyle.Flex;
                _courseLabel.style.color = Styles.Accent;
                _courseLabel.text = string.Format("LINES {0:0.0}s   GATE {1}/{2}",
                    now - _courseStartedAt, _courseGate, _courseTotal);
            }
            else if (_courseFinishedTime >= 0f && now - _courseFinishedAt < 8f)
            {
                _courseLabel.style.display = DisplayStyle.Flex;
                _courseLabel.style.color = Styles.Warn;
                _courseLabel.text = string.Format("LINES FINISHED — {0:0.00}s", _courseFinishedTime);
            }
            else
            {
                _courseLabel.style.display = DisplayStyle.None;
            }
        }

        void UpdatePips(float now)
        {
            for (int i = 0; i < PipMax; i++)
            {
                var pip = _pips[i];
                float age = now - pip.time;
                if (age > PipLifetime)
                {
                    pip.root.style.display = DisplayStyle.None;
                }
                else
                {
                    pip.root.style.opacity = 1f - age / PipLifetime;
                }
            }
        }

void UpdateWaypoints(float now)
        {
            // Generic POI names are intentionally absent from the combat HUD.
            for (int i = 0; i < _wpLabels.Count; i++)
                _wpLabels[i].style.display = DisplayStyle.None;
        }

void UpdateTeamMarkers()
        {
            int used = 0;
            Camera cam = Camera.main;
            int focused = -1;
            float focusedDistance = 0.145f * 0.145f;

            if (cam != null && _teamMarkers != null)
            {
                for (int i = 0; i < _teamMarkers.Count; i++)
                {
                    Vector3 vp = cam.WorldToViewportPoint(_teamMarkers[i].worldPos);
                    if (vp.z <= 0f || vp.x < 0f || vp.x > 1f || vp.y < 0f || vp.y > 1f)
                        continue;
                    float dx = vp.x - 0.5f;
                    float dy = vp.y - 0.5f;
                    float d2 = dx * dx + dy * dy;
                    if (d2 < focusedDistance)
                    {
                        focusedDistance = d2;
                        focused = i;
                    }
                }

                for (int i = 0; i < _teamMarkers.Count; i++)
                {
                    TeamMarkerInfo marker = _teamMarkers[i];
                    Vector3 vp = cam.WorldToViewportPoint(marker.worldPos);
                    if (vp.z <= 0f || vp.x < 0f || vp.x > 1f || vp.y < 0f || vp.y > 1f)
                        continue;
                    if (used >= _teamMarkerPool.Count)
                    {
                        TeamMarkerElement element = new TeamMarkerElement();
                        _teamMarkerLayer.Add(element);
                        _teamMarkerPool.Add(element);
                    }
                    bool isFocused = i == focused;
                    TeamMarkerElement tri = _teamMarkerPool[used++];
                    tri.style.display = DisplayStyle.Flex;
                    tri.style.left = Length.Percent(vp.x * 100f);
                    tri.style.top = Length.Percent((1f - vp.y) * 100f);
                    tri.style.opacity = isFocused ? 1f :
                        Mathf.Clamp01(marker.alpha) * (marker.friendly ? 0.52f : 1f);
                    tri.SetState(marker.friendly, marker.flagCarrier,
                        isFocused, Mathf.RoundToInt(marker.distance));
                }
            }
            for (int i = used; i < _teamMarkerPool.Count; i++)
                _teamMarkerPool[i].style.display = DisplayStyle.None;
        }

        /// <summary>
        /// Projects the team's laser spots and the mortar cue. Spots are deliberately
        /// not routed through the waypoint label path: that layer is already the source
        /// of the centre-screen label pile-up (F0004), and a designation has to stay
        /// legible on top of it. On-screen a spot is a compact amber reticle with a
        /// draining ring; off-screen it collapses to an edge chevron pointing at it, so
        /// a spotter's call is findable without adding another text label.
        /// </summary>
        void UpdateSpotCues(float now)
        {
            int used = 0;
            var cam = Camera.main;
            float panelW = _root.resolvedStyle.width;
            float panelH = _root.resolvedStyle.height;
            if (float.IsNaN(panelW) || panelW <= 0f) panelW = Screen.width;
            if (float.IsNaN(panelH) || panelH <= 0f) panelH = Screen.height;

            if (cam != null && _spotCues != null)
            {
                for (int i = 0; i < _spotCues.Count; i++)
                {
                    var cue = _spotCues[i];
                    if (!ProjectClamped(cam, cue.worldPos, panelW, panelH,
                            SpotEdgeMarginPx, out Vector2 screen, out bool offscreen,
                            out float edgeAngleDeg))
                        continue;

                    if (used >= _spotPool.Count)
                    {
                        var made = new SpotMarkerElement();
                        _spotMarkerLayer.Add(made);
                        _spotPool.Add(made);
                    }
                    var e = _spotPool[used++];
                    e.style.display = DisplayStyle.Flex;
                    e.style.left = screen.x;
                    e.style.top = screen.y;
                    e.SetState(cue.remaining01, cue.held, offscreen, edgeAngleDeg,
                        Mathf.RoundToInt(cue.distance), now);
                }
            }
            for (int i = used; i < _spotPool.Count; i++)
                _spotPool[i].style.display = DisplayStyle.None;

            UpdateMortarCue(cam, panelW, panelH);
        }

        void UpdateMortarCue(Camera cam, float panelW, float panelH)
        {
            if (_mortarCue == null) return;
            var info = _mortarCueInfo;
            if (!info.active || cam == null)
            {
                _mortarCue.style.display = DisplayStyle.None;
                return;
            }

            if (!info.solvable)
            {
                // Still worth drawing: "the spot exists but you cannot reach it" is the
                // answer a mortarman needs, and silence reads as a broken cue.
                _mortarCue.style.display = DisplayStyle.Flex;
                _mortarCue.style.left = panelW * 0.5f;
                _mortarCue.style.top = panelH * 0.5f + MortarUnreachableDropPx;
                _mortarCue.SetUnreachable(Mathf.RoundToInt(info.rangeMetres));
                return;
            }

            if (!ProjectClamped(cam, info.aimWorldPos, panelW, panelH,
                    SpotEdgeMarginPx, out Vector2 screen, out bool offscreen,
                    out float edgeAngleDeg))
            {
                _mortarCue.style.display = DisplayStyle.None;
                return;
            }

            _mortarCue.style.display = DisplayStyle.Flex;
            _mortarCue.style.left = screen.x;
            _mortarCue.style.top = screen.y;
            _mortarCue.SetSolution(info.pitchDegrees, Mathf.RoundToInt(info.rangeMetres),
                offscreen, edgeAngleDeg);
        }

        /// <summary>
        /// World point to panel pixels, clamped into the viewport with a margin when it
        /// falls outside. <paramref name="edgeAngleDeg"/> is the screen-space bearing
        /// from centre to the point, for pointing an off-screen chevron at it.
        ///
        /// Points behind the camera project with an inverted viewport position, so they
        /// are mirrored through centre before clamping — otherwise a spot directly
        /// behind the player pins the chevron to the wrong edge.
        /// </summary>
        static bool ProjectClamped(Camera cam, Vector3 worldPos, float panelW, float panelH,
            float marginPx, out Vector2 screen, out bool offscreen, out float edgeAngleDeg)
        {
            Vector3 vp = cam.WorldToViewportPoint(worldPos);
            bool behind = vp.z <= 0f;
            Vector2 v = new Vector2(vp.x, vp.y);
            if (behind) v = new Vector2(0.5f, 0.5f) - (v - new Vector2(0.5f, 0.5f));

            offscreen = behind || v.x < 0f || v.x > 1f || v.y < 0f || v.y > 1f;

            float x = v.x * panelW;
            float y = (1f - v.y) * panelH;
            edgeAngleDeg = 0f;

            if (offscreen)
            {
                float cx = panelW * 0.5f;
                float cy = panelH * 0.5f;
                Vector2 d = new Vector2(x - cx, y - cy);
                if (d.sqrMagnitude < 1e-4f) d = new Vector2(0f, 1f);
                edgeAngleDeg = Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg;

                // Slide out along the centre→target ray to the inset border. Clamping
                // x and y independently would bunch every off-screen spot into the
                // corners instead of sitting on the edge it actually lies past.
                float halfW = Mathf.Max(1f, panelW * 0.5f - marginPx);
                float halfH = Mathf.Max(1f, panelH * 0.5f - marginPx);
                float tx = Mathf.Abs(d.x) > 1e-4f ? halfW / Mathf.Abs(d.x) : float.MaxValue;
                float ty = Mathf.Abs(d.y) > 1e-4f ? halfH / Mathf.Abs(d.y) : float.MaxValue;
                float t = Mathf.Min(tx, ty);
                x = cx + d.x * t;
                y = cy + d.y * t;
            }

            screen = new Vector2(x, y);
            return true;
        }

        Label MakeWaypointLabel()
        {
            var l = Styles.HudText("", 11, Styles.Accent, false);
            l.style.position = Position.Absolute;
            l.style.translate = new Translate(Length.Percent(-50), Length.Percent(-50));
            _root.Add(l);
            return l;
        }

void UpdateCompass()
        {
            Camera cam = Camera.main;
            float yaw = cam != null ? cam.transform.eulerAngles.y
                : _avatar != null ? _avatar.transform.eulerAngles.y : 0f;
            Vector3 origin = _avatar != null ? _avatar.transform.position
                : cam != null ? cam.transform.position : Vector3.zero;
            _compassPips.Clear();

            for (int i = _markers.Count - 1; i >= 0; i--)
            {
                HudMarker marker = _markers[i];
                if (marker.follow != null) marker.pos = marker.follow.position;
                else if (!ReferenceEquals(marker.follow, null))
                {
                    _markers.RemoveAt(i);
                    continue;
                }
                // Only the current flag objective is allowed on the sparse ribbon.
                if (marker.id != _flagPip) continue;
                _compassPips.Add(new CompassElement.Pip
                {
                    bearing = BearingTo(origin, marker.pos),
                    color = marker.color,
                });
            }
            _compass.SetState(yaw, _compassPips);
        }

        static float BearingTo(Vector3 from, Vector3 to)
        {
            return Mathf.Atan2(to.x - from.x, to.z - from.z) * Mathf.Rad2Deg;
        }

void UpdateMinimap()
        {
            if (_sensorRadar == null) return;

            Camera cam = Camera.main;
            Vector3 origin = _avatar != null ? _avatar.transform.position
                : cam != null ? cam.transform.position : Vector3.zero;
            float yaw = cam != null ? cam.transform.eulerAngles.y
                : _avatar != null ? _avatar.transform.eulerAngles.y : 0f;
            float range = Mathf.Max(220f, _minimapOrtho);
            float rad = yaw * Mathf.Deg2Rad;
            float cos = Mathf.Cos(rad);
            float sin = Mathf.Sin(rad);
            _radarContacts.Clear();

            if (_avatar != null)
            {
                Team team = _avatar.team;
                TargetableEntity friendlyCarrier = null;
                CarryableFlag enemyFlag = CarryableFlag.For(MatchCore.Opponent(team));
                if (enemyFlag != null && enemyFlag.State == FlagCarryState.Carried)
                    friendlyCarrier = enemyFlag.Carrier;

                var targets = RegistryOf<TargetableEntity>.Items;
                for (int i = 0; i < targets.Count; i++)
                {
                    TargetableEntity target = targets[i];
                    if (target == null || target == _avatar.targetable || !target.IsAlive)
                        continue;
                    float distance = Vector3.Distance(origin, target.transform.position);
                    if (target == friendlyCarrier)
                    {
                        AddRadarContact(target.transform.position,
                            RadarContactKind.FriendlyFlagCarrier, 0f);
                    }
                    else if (TeamUtil.IsHostile(team, target.team) &&
                        (distance <= 75f || SensorNetwork.Detects(team, target)))
                    {
                        AddRadarContact(target.transform.position,
                            RadarContactKind.Enemy, 0f);
                    }
                }

                var sensors = RegistryOf<PulseSensor>.Items;
                for (int i = 0; i < sensors.Count; i++)
                {
                    PulseSensor sensor = sensors[i];
                    if (sensor == null || sensor.team != team || !sensor.IsOperational) continue;
                    AddRadarContact(sensor.transform.position, RadarContactKind.Sensor,
                        sensor.radius / range);
                }

                if (Time.time >= _radarNextDropScan)
                {
                    _radarNextDropScan = Time.time + 0.5f;
                    _radarDrops = UnityEngine.Object.FindObjectsByType<SupplyCrate>(
                        FindObjectsSortMode.None);
                }
                if (_radarDrops != null)
                {
                    for (int i = 0; i < _radarDrops.Length; i++)
                    {
                        SupplyCrate drop = _radarDrops[i];
                        if (drop == null || !DropDetected(drop.transform.position, team)) continue;
                        AddRadarContact(drop.transform.position, RadarContactKind.Drop, 0f);
                    }
                }
            }

            _sensorRadar.SetState(yaw, _radarContacts);

            void AddRadarContact(Vector3 world, RadarContactKind kind, float coverage)
            {
                float ox = world.x - origin.x;
                float oz = world.z - origin.z;
                float sx = ox * cos - oz * sin;
                float sy = ox * sin + oz * cos;
                Vector2 local = new Vector2(sx / range, -sy / range);
                if (local.magnitude > 0.92f) local = local.normalized * 0.92f;
                _radarContacts.Add(new RadarContact
                {
                    local = local,
                    kind = kind,
                    coverage01 = Mathf.Clamp01(coverage),
                });
            }
        }

bool DropDetected(Vector3 position, Team team)
        {
            var sensors = RegistryOf<PulseSensor>.Items;
            for (int i = 0; i < sensors.Count; i++)
            {
                PulseSensor sensor = sensors[i];
                if (sensor == null || sensor.team != team || !sensor.IsOperational) continue;
                if ((sensor.transform.position - position).sqrMagnitude <=
                    sensor.radius * sensor.radius) return true;
            }
            return false;
        }


        void PlaceMapIcon(ref int used, Vector3 worldPos, Color color,
            Vector3 center, float cos, float sin, float ortho, float half)
        {
            float ox = worldPos.x - center.x;
            float oz = worldPos.z - center.z;
            // View-relative: x along the map camera's right, y along its forward.
            float sx = ox * cos - oz * sin;
            float sy = ox * sin + oz * cos;
            float px = sx / ortho * half;
            float py = sy / ortho * half;

            // Clamp to the circle edge so off-range markers read as direction hints.
            float r = Mathf.Sqrt(px * px + py * py);
            float maxR = half - 8f;
            if (r > maxR && r > 0.001f)
            {
                float k = maxR / r;
                px *= k;
                py *= k;
            }

            if (used >= _mapIcons.Count)
            {
                var icon = new VisualElement { pickingMode = PickingMode.Ignore };
                icon.style.position = Position.Absolute;
                icon.style.width = 6f;
                icon.style.height = 6f;
                Styles.Border(icon, 0f, Color.clear, 3f);
                _minimapIconLayer.Add(icon);
                _mapIcons.Add(icon);
            }
            var ve = _mapIcons[used++];
            ve.style.display = DisplayStyle.Flex;
            ve.style.left = half + px - 3f;
            ve.style.top = half - py - 3f;
            ve.style.backgroundColor = color;
        }

        void UpdateDamageNumbers(float now)
        {
            var cam = Camera.main;
            for (int i = 0; i < DamageNumberMax; i++)
            {
                var n = _damageNumbers[i];
                if (!n.active) continue;
                float age = now - n.time;
                if (age > DamageNumberLifetime || cam == null)
                {
                    n.active = false;
                    n.label.style.display = DisplayStyle.None;
                    continue;
                }
                Vector3 vp = cam.WorldToViewportPoint(n.worldPos);
                if (vp.z <= 0f)
                {
                    n.label.style.display = DisplayStyle.None;
                    continue;
                }
                float t = age / DamageNumberLifetime;
                n.label.style.display = DisplayStyle.Flex;
                n.label.style.left = Length.Percent(Mathf.Clamp01(vp.x) * 100f);
                n.label.style.top = Length.Percent((1f - Mathf.Clamp01(vp.y)) * 100f);
                n.label.style.marginTop = -DamageNumberRisePx * t;
                n.label.style.opacity = 1f - t * t;
            }
        }

        void UpdateToasts(float now)
        {
            for (int i = _toasts.Count - 1; i >= 0; i--)
            {
                float age = now - _toasts[i].time;
                if (age > ToastLifetime)
                {
                    _toasts[i].label.RemoveFromHierarchy();
                    _toasts.RemoveAt(i);
                }
                else
                {
                    float fade = age > ToastLifetime - ToastFadeTime
                        ? 1f - (age - (ToastLifetime - ToastFadeTime)) / ToastFadeTime : 1f;
                    _toasts[i].label.style.opacity = fade;
                    _toasts[i].label.style.translate =
                        new Translate(0f, -18f * (age / ToastLifetime));
                }
            }
        }

void UpdateBanner(float now, bool inVehicle)
        {
            bool lockWarned = now - _lockWarnedAt < LockBannerSeconds &&
                IsLocalTarget(_lockWarnTarget);
            if (inVehicle && _vehVr != null && _vehVr.IncomingLock) lockWarned = true;

            string text;
            bool flash;
            if (lockWarned)
            {
                text = "INCOMING LOCK";
                flash = true;
            }
            else if (now < _alertUntil && _alertMessage.Length > 0)
            {
                text = _alertMessage;
                flash = now - _alertShownAt < 0.45f;
            }
            else
            {
                if (_lastBannerText.Length != 0)
                {
                    _lastBannerText = "";
                    _banner.style.display = DisplayStyle.None;
                }
                return;
            }

            _banner.style.display = DisplayStyle.Flex;
            if (text != _lastBannerText)
            {
                _lastBannerText = text;
                _banner.text = text.ToUpperInvariant();
            }
            _banner.style.color = Hud2026Layout.Amber;
            _banner.style.opacity = flash && Mathf.FloorToInt(now * 8f) % 2 != 0
                ? 0.55f : 1f;
        }

        bool IsLocalTarget(TargetableEntity t)
        {
            return t != null && _avatar != null && t.transform.root == _avatar.transform.root;
        }

void UpdateReticle(bool hasAvatar, bool inVehicle)
        {
            if (!hasAvatar)
            {
                _reticle.style.display = DisplayStyle.None;
                _reticleSubText.style.display = DisplayStyle.None;
                return;
            }

            bool swung = Mathf.Abs(_avatar.FreeLookYawDegrees) > 0.5f;
            bool hideFor3P = _avatar.IsThirdPerson && !SettingsStore.Current.tpCrosshair;
            if (swung || hideFor3P)
            {
                _reticle.style.display = DisplayStyle.None;
                _reticleSubText.style.display = DisplayStyle.None;
                return;
            }
            _reticle.style.display = DisplayStyle.Flex;

            string id = "default";
            float spreadPx = 0f;
            float lockProgress = 0f;
            float spinup = 0f;
            WeaponController wc = !inVehicle ? _avatar.weapons : null;
            WeaponDefinition def = wc != null ? wc.Current : null;
            if (def != null)
            {
                id = string.IsNullOrEmpty(def.reticleId) ? "default" : def.reticleId;
                spreadPx = SpreadToPixels(wc.CurrentSpreadDegrees);
                spinup = wc.SpinupFraction;
            }
            if (id == "missile" && _missileLock != null)
                lockProgress = _missileLock.Progress;

            float recovery = Mathf.Clamp01((Time.time - _weaponFiredAt) /
                Mathf.Max(0.05f, _weaponFireInterval));
            if (def != null && _avatar.ammo != null &&
                !string.IsNullOrEmpty(def.ammoType) &&
                _avatar.ammo.GetAmmo(def.ammoType) <= 0)
                recovery = 0f;

            bool validEnemy = false;
            Camera cam = Camera.main;
            if (cam != null && Physics.Raycast(cam.transform.position,
                cam.transform.forward, out RaycastHit hit, 2500f,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                TargetableEntity target = hit.collider.GetComponentInParent<TargetableEntity>();
                validEnemy = target != null && target.IsAlive &&
                    TeamUtil.IsHostile(_avatar.team, target.team);
            }

            _reticle.SetState(id, spreadPx, lockProgress, spinup);
            _reticle.SetCombatState(recovery, validEnemy);

            if (id == "sniper" && _avatar.energy != null)
            {
                _reticleSubText.style.display = DisplayStyle.Flex;
                int pct = Mathf.RoundToInt(_avatar.energy.Fraction * 100f);
                if (pct != _lastSniperPct)
                {
                    _lastSniperPct = pct;
                    _reticleSubText.text = pct + "%";
                }
            }
            else
            {
                _reticleSubText.style.display = DisplayStyle.None;
            }
        }

        static float SpreadToPixels(float spreadDegrees)
        {
            var cam = Camera.main;
            float fov = cam != null ? cam.fieldOfView : 75f;
            float focal = Screen.height * 0.5f / Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad);
            return Mathf.Clamp(Mathf.Tan(Mathf.Max(0f, spreadDegrees) * Mathf.Deg2Rad) * focal, 0f, 70f);
        }

        void UpdatePrompt(bool hasAvatar, bool inVehicle)
        {
            string prompt = null;
            if (hasAvatar && !inVehicle && _avatar.interaction != null)
                prompt = _avatar.interaction.CurrentPrompt;

            if (string.IsNullOrEmpty(prompt))
            {
                _prompt.style.display = DisplayStyle.None;
                _lastPrompt = "";
            }
            else
            {
                _prompt.style.display = DisplayStyle.Flex;
                if (prompt != _lastPrompt)
                {
                    _lastPrompt = prompt;
                    _prompt.text = prompt;
                }
            }
        }
    }

    /// <summary>
    /// A laser-designated spot. On screen it is a hollow amber diamond inside a ring
    /// that drains as the designation ages, with corner ticks; off screen it becomes a
    /// chevron on the viewport border pointing at the spot. Amber and diamond-shaped so
    /// it cannot be confused with the green/red team chevrons, the yellow ping, or the
    /// accent-coloured waypoint text.
    /// </summary>
    public class SpotMarkerElement : VisualElement
    {
        static readonly Color Amber = new Color32(0xFF, 0x8C, 0x1A, 0xFF);
        static readonly Color AmberDim = new Color32(0x8A, 0x46, 0x08, 0xFF);
        static readonly Color Shadow = new Color(0f, 0f, 0f, 0.45f);

        readonly Label _distance;
        float _remaining01 = 1f;
        bool _held, _offscreen;
        float _angleDeg;
        float _pulse = 1f;

        public SpotMarkerElement()
        {
            pickingMode = PickingMode.Ignore;
            style.position = Position.Absolute;
            style.width = 30f;
            style.height = 30f;
            style.translate = new Translate(Length.Percent(-50), Length.Percent(-50));
            style.display = DisplayStyle.None;
            generateVisualContent += OnGenerateVisualContent;

            _distance = Styles.HudText("", 10, Amber);
            _distance.style.position = Position.Absolute;
            _distance.style.top = 30f;
            _distance.style.left = Length.Percent(50);
            _distance.style.translate = new Translate(Length.Percent(-50), 0f);
            _distance.pickingMode = PickingMode.Ignore;
            Add(_distance);
        }

        public void SetState(float remaining01, bool held, bool offscreen,
            float angleDeg, int distanceMetres, float now)
        {
            _remaining01 = Mathf.Clamp01(remaining01);
            _held = held;
            _offscreen = offscreen;
            _angleDeg = angleDeg;
            // A held designation breathes so the spotter can see their own laser is
            // still on target; a lingering one sits still and just drains.
            _pulse = held ? 0.82f + 0.18f * Mathf.Sin(now * 7f) : 1f;
            style.opacity = _held ? 1f : Mathf.Lerp(0.35f, 1f, _remaining01);
            _distance.text = distanceMetres + "m";
            MarkDirtyRepaint();
        }

        void OnGenerateVisualContent(MeshGenerationContext ctx)
        {
            var p = ctx.painter2D;
            Rect r = contentRect;
            Vector2 c = r.center;

            if (_offscreen)
            {
                DrawChevron(p, c, _angleDeg, Shadow, 1.4f);
                DrawChevron(p, c, _angleDeg, Amber, 0f);
                return;
            }

            float ringR = Mathf.Min(r.width, r.height) * 0.42f * _pulse;

            // Drain ring: full circle at full life, sweeping away as the spot ages.
            p.lineWidth = 2f;
            p.strokeColor = AmberDim;
            p.BeginPath();
            p.Arc(c, ringR, 0f, 360f);
            p.Stroke();

            if (_remaining01 > 0.001f)
            {
                p.strokeColor = Amber;
                p.BeginPath();
                p.Arc(c, ringR, -90f, -90f + 360f * _remaining01);
                p.Stroke();
            }

            // Centre diamond.
            float d = ringR * 0.46f;
            p.fillColor = Amber;
            p.BeginPath();
            p.MoveTo(new Vector2(c.x, c.y - d));
            p.LineTo(new Vector2(c.x + d, c.y));
            p.LineTo(new Vector2(c.x, c.y + d));
            p.LineTo(new Vector2(c.x - d, c.y));
            p.ClosePath();
            p.Fill();
        }

        static void DrawChevron(Painter2D p, Vector2 c, float angleDeg, Color color, float offset)
        {
            float rad = angleDeg * Mathf.Deg2Rad;
            Vector2 fwd = new Vector2(Mathf.Cos(rad), Mathf.Sin(rad));
            Vector2 side = new Vector2(-fwd.y, fwd.x);
            Vector2 o = c + fwd * offset + new Vector2(0f, offset);

            p.fillColor = color;
            p.BeginPath();
            p.MoveTo(o + fwd * 11f);
            p.LineTo(o - fwd * 5f + side * 8f);
            p.LineTo(o - fwd * 1f);
            p.LineTo(o - fwd * 5f - side * 8f);
            p.ClosePath();
            p.Fill();
        }
    }

    /// <summary>
    /// Where to put the crosshair for a mortar shell to land on the current spot: a
    /// cyan ring with a loft readout, or an edge chevron when the solution sits off
    /// screen (a high loft usually does). Cyan separates "your firing solution" from
    /// the amber "someone painted this".
    /// </summary>
    public class MortarCueElement : VisualElement
    {
        static readonly Color Cyan = new Color32(0x4F, 0xE3, 0xFF, 0xFF);
        static readonly Color CyanDim = new Color32(0x16, 0x6E, 0x84, 0xFF);
        static readonly Color Warn = new Color32(0xFF, 0x6B, 0x4A, 0xFF);

        readonly Label _readout;
        bool _offscreen, _solvable = true;
        float _angleDeg;

        public MortarCueElement()
        {
            pickingMode = PickingMode.Ignore;
            style.position = Position.Absolute;
            style.width = 34f;
            style.height = 34f;
            style.translate = new Translate(Length.Percent(-50), Length.Percent(-50));
            style.display = DisplayStyle.None;
            generateVisualContent += OnGenerateVisualContent;

            _readout = Styles.HudText("", 11, Cyan, true);
            _readout.style.position = Position.Absolute;
            _readout.style.top = 34f;
            _readout.style.left = Length.Percent(50);
            _readout.style.translate = new Translate(Length.Percent(-50), 0f);
            _readout.pickingMode = PickingMode.Ignore;
            Add(_readout);
        }

        public void SetSolution(float pitchDegrees, int rangeMetres, bool offscreen, float angleDeg)
        {
            _solvable = true;
            _offscreen = offscreen;
            _angleDeg = angleDeg;
            _readout.style.color = Cyan;
            _readout.text = "LOFT " + Mathf.RoundToInt(pitchDegrees) + "°  " + rangeMetres + "m";
            MarkDirtyRepaint();
        }

        public void SetUnreachable(int rangeMetres)
        {
            _solvable = false;
            _offscreen = false;
            _readout.style.color = Warn;
            _readout.text = "SPOT OUT OF RANGE  " + rangeMetres + "m";
            MarkDirtyRepaint();
        }

        void OnGenerateVisualContent(MeshGenerationContext ctx)
        {
            var p = ctx.painter2D;
            Rect r = contentRect;
            Vector2 c = r.center;
            if (!_solvable) return; // text-only warning

            if (_offscreen)
            {
                p.fillColor = Cyan;
                float rad = _angleDeg * Mathf.Deg2Rad;
                Vector2 fwd = new Vector2(Mathf.Cos(rad), Mathf.Sin(rad));
                Vector2 side = new Vector2(-fwd.y, fwd.x);
                p.BeginPath();
                p.MoveTo(c + fwd * 13f);
                p.LineTo(c - fwd * 6f + side * 9f);
                p.LineTo(c - fwd * 6f - side * 9f);
                p.ClosePath();
                p.Fill();
                return;
            }

            float ringR = Mathf.Min(r.width, r.height) * 0.38f;
            p.lineWidth = 2f;
            p.strokeColor = CyanDim;
            p.BeginPath();
            p.Arc(c, ringR + 1.5f, 0f, 360f);
            p.Stroke();

            p.strokeColor = Cyan;
            p.BeginPath();
            p.Arc(c, ringR, 0f, 360f);
            p.Stroke();

            // Cross ticks: put the crosshair here.
            p.BeginPath();
            p.MoveTo(new Vector2(c.x - ringR - 6f, c.y));
            p.LineTo(new Vector2(c.x - ringR + 2f, c.y));
            p.MoveTo(new Vector2(c.x + ringR - 2f, c.y));
            p.LineTo(new Vector2(c.x + ringR + 6f, c.y));
            p.MoveTo(new Vector2(c.x, c.y - ringR - 6f));
            p.LineTo(new Vector2(c.x, c.y - ringR + 2f));
            p.MoveTo(new Vector2(c.x, c.y + ringR - 2f));
            p.LineTo(new Vector2(c.x, c.y + ringR + 6f));
            p.Stroke();
        }
    }

    /// <summary>
    /// A compact, notched chevron for the friend/foe layer. It uses layered vector
    /// fills (shadow, rim, bevel, face and glint) so the indicator reads as a small
    /// physical enamel marker instead of a flat HUD triangle.
    /// </summary>
    public class TeamMarkerElement : VisualElement
    {
        static readonly Color FriendGreen = Hud2026Layout.Mint;
        static readonly Color FriendDark = new Color(0.02f, 0.18f, 0.15f, 1f);
        static readonly Color FriendShade = new Color(0.20f, 0.64f, 0.52f, 1f);
        static readonly Color FriendHighlight = Hud2026Layout.Ice;
        // Hostile chevrons were amber at half opacity — the same accent hue as half the HUD,
        // invisible against a warm sky in the 2026-09 playtest. Now hot red, near-opaque.
        static readonly Color FoeRed = Hud2026Layout.Hostile;
        static readonly Color FoeDark = new Color(0.20f, 0.04f, 0.03f, 1f);
        static readonly Color FoeShade = new Color(0.70f, 0.16f, 0.10f, 1f);
        static readonly Color FoeHighlight = Hud2026Layout.Ice;


        bool _flagCarrier;
        bool _focused;
        readonly Label _distanceLabel;
bool _friendly = true;

public TeamMarkerElement()
        {
            pickingMode = PickingMode.Ignore;
            style.position = Position.Absolute;
            style.width = 40f;
            style.height = 40f;
            style.translate = new Translate(Length.Percent(-50), Length.Percent(-100));
            style.display = DisplayStyle.None;
            _distanceLabel = Styles.HudText("", 13, Hud2026Layout.Ice, true);
            _distanceLabel.style.position = Position.Absolute;
            _distanceLabel.style.left = Length.Percent(50f);
            _distanceLabel.style.top = 41f;
            _distanceLabel.style.translate = new Translate(Length.Percent(-50), 0f);
            _distanceLabel.style.display = DisplayStyle.None;
            Add(_distanceLabel);
            generateVisualContent += OnGenerateVisualContent;
        }

        public void SetFriendly(bool friendly)
        {
            if (_friendly == friendly) return;
            _friendly = friendly;
            MarkDirtyRepaint();
        }

public void SetState(bool friendly, bool flagCarrier,
            bool focused, int distance)
        {
            bool dirty = friendly != _friendly || flagCarrier != _flagCarrier ||
                focused != _focused;
            _friendly = friendly;
            _flagCarrier = flagCarrier;
            _focused = focused;
            _distanceLabel.text = distance + "m";
            _distanceLabel.style.display = focused
                ? DisplayStyle.Flex : DisplayStyle.None;
            style.scale = new Scale(new Vector3(focused ? 1.18f : 1f,
                focused ? 1.18f : 1f, 1f));
            if (dirty) MarkDirtyRepaint();
        }


        void OnGenerateVisualContent(MeshGenerationContext ctx)
        {
            var p = ctx.painter2D;
            Rect r = contentRect;
            Color dark = _friendly ? FriendDark : FoeDark;
            Color shade = _friendly ? FriendShade : FoeShade;
            Color face = _friendly ? FriendGreen : FoeRed;
            Color highlight = _friendly ? FriendHighlight : FoeHighlight;

            // Drop shadow, then a nearly-black enamel rim.
            FillChevron(p, new Rect(r.x + 1.2f, r.y + 1.5f, r.width - 2.4f, r.height - 2.2f),
                new Color(0f, 0f, 0f, 0.42f));
            FillChevron(p, new Rect(r.x + 0.5f, r.y + 0.5f, r.width - 1f, r.height - 1f), dark);

            // The inset face is split into lit and shaded planes. The seam follows
            // the central notch-to-tip ridge, giving the marker a raised, faceted look.
            Rect inset = new Rect(r.x + 2.2f, r.y + 2.1f, r.width - 4.4f, r.height - 4.2f);
            FillChevron(p, inset, face);
            p.fillColor = shade;
            p.BeginPath();
            p.MoveTo(new Vector2(inset.center.x, inset.y + inset.height * 0.23f));
            p.LineTo(new Vector2(inset.xMax, inset.yMin));
            p.LineTo(new Vector2(inset.center.x, inset.yMax));
            p.ClosePath();
            p.Fill();

            // A narrow upper-left glint sells the glossy, dimensional finish without
            // reducing red/green team recognition at gameplay distance.
            p.fillColor = new Color(highlight.r, highlight.g, highlight.b, 0.78f);
            p.BeginPath();
            p.MoveTo(new Vector2(inset.xMin + 1.0f, inset.yMin + 0.7f));
            p.LineTo(new Vector2(inset.center.x, inset.y + inset.height * 0.27f));
            p.LineTo(new Vector2(inset.center.x - 1.4f, inset.y + inset.height * 0.34f));
            p.ClosePath();
            p.Fill();
        }

        static void FillChevron(Painter2D p, Rect r, Color color)
        {
            p.fillColor = color;
            p.BeginPath();
            p.MoveTo(new Vector2(r.xMin, r.yMin));
            p.LineTo(new Vector2(r.center.x, r.y + r.height * 0.24f));
            p.LineTo(new Vector2(r.xMax, r.yMin));
            p.LineTo(new Vector2(r.center.x, r.yMax)); // point faces the marked unit
            p.ClosePath();
            p.Fill();
        }
    }

    /// <summary>
    /// Segmented momentum gauge for infantry skiing and vehicle travel. The scale follows
    /// the active armor speed cap, while the needle lean communicates acceleration.
    /// </summary>
    public class SkiSpeedMeterElement : VisualElement
    {
        const int SegmentCount = 14;
        float _speed;
        float _cap = 120f;
        float _acceleration;
        bool _skiing;
        bool _vehicle;

        public SkiSpeedMeterElement()
        {
            pickingMode = PickingMode.Ignore;
            style.height = 34f;
            generateVisualContent += OnGenerateVisualContent;
        }

        public void SetState(float speed, float cap, float acceleration, bool skiing, bool vehicle)
        {
            bool dirty = Mathf.Abs(speed - _speed) > 0.05f
                || Mathf.Abs(cap - _cap) > 0.05f
                || Mathf.Abs(acceleration - _acceleration) > 0.1f
                || skiing != _skiing
                || vehicle != _vehicle;
            _speed = Mathf.Max(0f, speed);
            _cap = Mathf.Max(1f, cap);
            _acceleration = acceleration;
            _skiing = skiing;
            _vehicle = vehicle;
            if (dirty) MarkDirtyRepaint();
        }

        void OnGenerateVisualContent(MeshGenerationContext ctx)
        {
            var p = ctx.painter2D;
            Rect r = contentRect;
            float gap = 4f;
            float segmentWidth = (r.width - gap * (SegmentCount - 1)) / SegmentCount;
            float speed01 = Mathf.Clamp01(_speed / _cap);
            int lit = Mathf.CeilToInt(speed01 * SegmentCount);
            float centerY = r.center.y + 2f;

            p.strokeColor = new Color(0.30f, 0.48f, 0.55f, 0.45f);
            p.lineWidth = 1.5f;
            p.BeginPath();
            p.MoveTo(new Vector2(r.xMin, centerY));
            p.LineTo(new Vector2(r.xMax, centerY));
            p.Stroke();

            for (int i = 0; i < SegmentCount; i++)
            {
                float t = (i + 1f) / SegmentCount;
                Color active = t > 0.82f ? Styles.Warn
                    : _skiing ? Styles.Accent
                    : _vehicle ? Styles.Warn
                    : Styles.Text;
                Color color = i < lit
                    ? active
                    : new Color(0.28f, 0.42f, 0.48f, 0.58f);
                float x = r.x + i * (segmentWidth + gap);
                float h = i < lit ? 13f : 7f;
                FillRect(p, new Rect(x, centerY - h * 0.5f, segmentWidth, h), color);
            }

            float needleX = Mathf.Lerp(r.x + 2f, r.xMax - 2f, speed01);
            float lean = Mathf.Clamp(_acceleration * 0.15f, -4f, 4f);
            Color needle = _skiing ? Color.white : Styles.Text;
            float tipY = r.yMin + 2f;
            float baseY = r.yMax - 2f;

            p.fillColor = new Color(0f, 0f, 0f, 0.9f);
            p.BeginPath();
            p.MoveTo(new Vector2(needleX - 5f, baseY));
            p.LineTo(new Vector2(needleX + 5f, baseY));
            p.LineTo(new Vector2(needleX + lean, tipY));
            p.ClosePath();
            p.Fill();

            p.fillColor = needle;
            p.BeginPath();
            p.MoveTo(new Vector2(needleX - 3f, baseY - 1f));
            p.LineTo(new Vector2(needleX + 3f, baseY - 1f));
            p.LineTo(new Vector2(needleX + lean, tipY + 3f));
            p.ClosePath();
            p.Fill();
        }

        static void FillRect(Painter2D p, Rect r, Color color)
        {
            p.fillColor = color;
            p.BeginPath();
            p.MoveTo(new Vector2(r.xMin, r.yMin));
            p.LineTo(new Vector2(r.xMax, r.yMin));
            p.LineTo(new Vector2(r.xMax, r.yMax));
            p.LineTo(new Vector2(r.xMin, r.yMax));
            p.ClosePath();
            p.Fill();
        }
    }

    /// <summary>
    /// Adaptive vector reticle. Weapon families get distinct silhouettes, live spread is
    /// represented spatially, and every stroke carries a dark contrast halo.
    /// </summary>
    public class ReticleElement : VisualElement
    {
        const float HitFlashSeconds = 0.25f;

        // Playtest F0005: the thin cyan reticle vanished against sky and lit
        // structures. Every stroke gets a dark halo pass underneath so it reads on
        // any background.
        static readonly Color OutlineColor = new Color(0f, 0f, 0f, 0.8f);
        const float OutlineExtraWidth = 2f;

        string _id = "default";
        float _spreadPx;
        float _lockProgress;
        float _spinup;
        float _hitTime = -999f;

        float _recovery = 1f;
        bool _validEnemy;
bool _hitLethal;
        bool _artBacked;
        HudArtRole _artRole = HudArtRole.None;

public ReticleElement()
        {
            pickingMode = PickingMode.Ignore;
            style.position = Position.Absolute;
            style.width = 112f;
            style.height = 112f;
            style.left = Length.Percent(50);
            style.top = Length.Percent(50);
            style.translate = new Translate(Length.Percent(-50), Length.Percent(-50));
            _artBacked = false;
            generateVisualContent += OnGenerateVisualContent;
        }

public void SetState(string id, float spreadPx, float lockProgress, float spinup)
        {
            bool dirty = id != _id
                || Mathf.Abs(spreadPx - _spreadPx) > 0.1f
                || Mathf.Abs(lockProgress - _lockProgress) > 0.004f
                || Mathf.Abs(spinup - _spinup) > 0.02f;
            _id = id;
            _spreadPx = spreadPx;
            _lockProgress = lockProgress;
            _spinup = spinup;
            _artBacked = false;
            if (dirty) MarkDirtyRepaint();
        }

public void SetCombatState(float recovery01, bool validEnemy)
        {
            float next = Mathf.Clamp01(recovery01);
            if (Mathf.Abs(next - _recovery) < 0.003f && validEnemy == _validEnemy) return;
            _recovery = next;
            _validEnemy = validEnemy;
            MarkDirtyRepaint();
        }


        /// <summary>Flash the hit-marker X (red when the hit was lethal).</summary>
        public void FlashHit(bool lethal)
        {
            _hitTime = Time.time;
            _hitLethal = lethal;
            MarkDirtyRepaint();
        }

        /// <summary>Keep repainting while the hit flash animates (called once per frame).</summary>
        public void Tick(float now)
        {
            if (now - _hitTime < HitFlashSeconds) MarkDirtyRepaint();
        }

void OnGenerateVisualContent(MeshGenerationContext ctx)
        {
            Painter2D p = ctx.painter2D;
            Vector2 c = contentRect.center;
            float spread = _id == "chain" || _id == "default"
                ? Mathf.Clamp(_spreadPx * 0.35f, 0f, 15f) : 0f;
            float radius = 22f + spread;

            // Four equal arcs form one stable ballistics ring. Recovery lights them
            // clockwise; fixed-accuracy weapons keep the radius fixed.
            for (int i = 0; i < 4; i++)
            {
                float start = -78f + i * 90f;
                float end = start + 66f;
                p.BeginPath();
                p.Arc(c, radius, start, end);
                StrokeOutlined(p, new Color(
                    Hud2026Layout.Cyan.r, Hud2026Layout.Cyan.g,
                    Hud2026Layout.Cyan.b, 0.25f), 1.5f);

                float segmentStart = i * 0.25f;
                float localFill = Mathf.Clamp01((_recovery - segmentStart) * 4f);
                if (localFill > 0.001f)
                {
                    p.BeginPath();
                    p.Arc(c, radius, start, Mathf.Lerp(start, end, localFill));
                    StrokeOutlined(p, Hud2026Layout.Cyan, 2f);
                }

                float mid = (start + end) * 0.5f * Mathf.Deg2Rad;
                Vector2 inward = new Vector2(Mathf.Cos(mid), Mathf.Sin(mid));
                p.BeginPath();
                Tick(p, c, inward, radius - 5f, 4f);
                StrokeOutlined(p, Hud2026Layout.Ice, 1.2f);
            }

            Dot(p, c, 1.7f,
                _validEnemy ? Hud2026Layout.Amber : Hud2026Layout.Ice);

            float age = Time.time - _hitTime;
            if (age >= 0f && age < HitFlashSeconds)
            {
                float t = age / HitFlashSeconds;
                Color col = _hitLethal ? Hud2026Layout.Amber : Hud2026Layout.Ice;
                col.a = 1f - t;
                float gap = Mathf.Lerp(12f, 6f, t);
                float len = _hitLethal ? 10f : 8f;
                const float d = 0.7071f;
                p.BeginPath();
                Tick(p, c, new Vector2(-d, -d), gap, len);
                Tick(p, c, new Vector2(d, -d), gap, len);
                Tick(p, c, new Vector2(-d, d), gap, len);
                Tick(p, c, new Vector2(d, d), gap, len);
                StrokeOutlined(p, col, 2.2f);
            }
        }

        /// <summary>Stroke the current path twice: a wider dark halo, then the real
        /// color on top. The path persists across Stroke calls (only BeginPath
        /// resets it), so this needs no path rebuild.</summary>
        static void StrokeOutlined(Painter2D p, Color color, float width)
        {
            Color halo = OutlineColor;
            halo.a *= color.a;
            p.strokeColor = halo;
            p.lineWidth = width + OutlineExtraWidth;
            p.Stroke();
            p.strokeColor = color;
            p.lineWidth = width;
            p.Stroke();
        }

        static void Tick(Painter2D p, Vector2 c, Vector2 dir, float from, float length)
        {
            p.MoveTo(c + dir * from);
            p.LineTo(c + dir * (from + length));
        }

        static void CrossPaths(Painter2D p, Vector2 c, float gap, float length)
        {
            Tick(p, c, new Vector2(0f, -1f), gap, length);
            Tick(p, c, new Vector2(0f, 1f), gap, length);
            Tick(p, c, new Vector2(-1f, 0f), gap, length);
            Tick(p, c, new Vector2(1f, 0f), gap, length);
        }

        static void DiamondPath(Painter2D p, Vector2 c, float r)
        {
            p.BeginPath();
            p.MoveTo(c + new Vector2(0f, -r));
            p.LineTo(c + new Vector2(r, 0f));
            p.LineTo(c + new Vector2(0f, r));
            p.LineTo(c + new Vector2(-r, 0f));
            p.ClosePath();
        }

        static void Dot(Painter2D p, Vector2 c, float r, Color color)
        {
            p.fillColor = OutlineColor;
            p.BeginPath();
            p.Arc(c, r + 1f, 0f, 360f);
            p.Fill();
            p.fillColor = color;
            p.BeginPath();
            p.Arc(c, r, 0f, 360f);
            p.Fill();
        }
    }
}
