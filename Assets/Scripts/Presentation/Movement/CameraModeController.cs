using System;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

namespace Tarsiege
{
    /// <summary>
    /// V toggles first-person / third-person chase camera, and owns the camera zoom.
    ///  - 1P: FirstPersonRig visible, 3P body renders ShadowsOnly (free grounded
    ///    contact shadow, no clipping), PlayerChaseCam priority 0.
    ///  - 3P: PlayerChaseCam priority 25 (beats FPS cam 20, loses to vehicle cam 30 so
    ///    the seat handoff still wins), body fully rendered, FP rig hidden.
    ///
    /// Blend: the scene brain keeps its 2 s DefaultBlend (vehicle handoffs read as a
    /// deliberate cinematic move), but this component installs a Cinemachine custom
    /// blend for the two player cameras only — FpsCamera &lt;-&gt; PlayerChaseCam at
    /// <see cref="toggleBlendSeconds"/> with an EaseInOut curve. Name-matched custom
    /// blends are why the player chase cam is called "PlayerChaseCam" and not
    /// "ChaseCam" like the vehicle ones: a "ChaseCam" rule would also have caught the
    /// vehicle enter/exit blends.
    ///
    /// Visibility is gated on the blend, not just the mode: nothing of the avatar
    /// renders to the player's own view while the toggle blend is in flight (the body
    /// is hidden the instant a toggle starts and only comes back once the camera has
    /// arrived behind you; the viewmodel arms likewise only appear once the camera is
    /// back at the eye). Without that gate the body pops to solid on frame 0 of the
    /// 1P->3P blend while the camera is still inside the head.
    ///
    /// STOCK 3P IS STARSIEGE: TRIBES (1998), and deliberately so — verified against
    /// the Darkstar engine source, not recollection:
    ///  - The boom is rigidly behind on the AIMED frame. T1 built its camera as
    ///    EulerF(viewPitch,0,0) x getTransform(), so it swings with mouse Y; the orbit
    ///    pivot carries that pitch and the follow binding is LockToTarget, NOT
    ///    LockToTargetWithWorldUp (which would zero the tilt and ignore pitch outright).
    ///  - This project uses its older 4.2 m boom tuning (slightly beyond T1's
    ///    CAM_MAX_DIST 4.0), centred with zero lateral offset.
    ///  - No view yaw exists. T1's player had viewPitch only — no orbit, no free look.
    ///  - No reticle: fearGuiCrosshair hard-returns on !isFirstPerson. See HudScreen.
    ///  - No zoom: entering 3P clamped FOV to DefaultFov 90, overriding the FOV pref.
    ///  - Dolly at CAM_SPEED 15, about 0.27 s.
    ///
    /// Everything past that is opt-in via SettingsData (all default false), because
    /// each one re-enables something Tribes 1 refused:
    ///  - tpFreeLook: hold Z for Tribes 2's view swing, +/-171.9 deg (maxFreelookAngle
    ///    3.0 rad), recentring by halving per 32 ms. Body keeps heading and trajectory.
    ///  - tpOrbitCamera: Shift+Z latches that swing unclamped, for screenshots/flying.
    ///  - tpCrosshair / tpZoom: restore the reticle and the zoom T1 withheld.
    ///
    /// The view offset is PRESENTATION ONLY. It never reaches moveInput, the motor's
    /// yaw reference, or the muzzle, so movement stays body-relative (which is the
    /// entire point of free look in a momentum game) and nothing touches the frozen
    /// command protocol. While swung, the gun still fires along body facing — Tribes 2
    /// did the same, its getMuzzleTransform excluding free-look yaw — which is why the
    /// reticle hides whenever the offset is non-zero.
    ///
    /// Zoom (Left Alt or Left Ctrl + scroll — plain scroll stays weapon cycling):
    ///  - 3P: chase distance between <see cref="chaseDistanceMin"/> and
    ///    <see cref="chaseDistanceMax"/>, only when tpZoom is on.
    ///  - 1P: FOV pulled in by up to <see cref="firstPersonZoomMax"/> degrees via
    ///    CameraDirector.zoomFovOffset (so the speed-FOV kick and the Settings screen
    ///    FOV slider keep working).
    ///
    /// Owns its own <Keyboard>/v, /z and Shift+/z actions (PlayerInputRelay untouched).
    /// Default mode is the public field below; a settings system can set it later via
    /// SetMode. Degrades gracefully: with no character/chase-cam present it no-ops.
    /// </summary>
    // This target writer must run before CinemachineBrain.LateUpdate.  Leaving both at
    // the default order lets SmartUpdate observe our LateUpdate motion on the next physics
    // pass and misclassify the chase target as FixedUpdate-driven (50 Hz in this project).
    [DefaultExecutionOrder(-100)]
    public class CameraModeController : MonoBehaviour, IAvatarViewModeState
    {
        [Tooltip("Start in third person. Settings system may override via SetMode.")]
        public bool thirdPersonDefault;
        public int chasePriority = 25;

        [Header("Blend")]
        [Tooltip("1P<->3P blend seconds (EaseInOut). Installed as a Cinemachine custom " +
                 "blend for FpsCamera<->PlayerChaseCam only; the brain default (used by " +
                 "the vehicle cameras) is left alone. Tribes 1 dollied at CAM_SPEED 15, " +
                 "about 0.27 s.")]
        public float toggleBlendSeconds = 0.27f;

        [Header("3P chase")]
        [Tooltip("Chase-cam height above the player pivot (local +Y).")]
        public float chaseHeight = 1.85f;
        [Tooltip("Resting chase distance behind the player.")]
        public float chaseDistance = 4.05f;
        [Tooltip("Distance ahead at which the aim target sits. The boom looks at this " +
                 "point, so it also sets the range at which a centred reticle converges.")]
        public float aimTargetDistance = 60f;
        // Must sit below chaseDistance: Start() clamps the resting distance into this
        // range, so a floor above it would silently push the camera back out again.
        public float chaseDistanceMin = 2.5f;
        public float chaseDistanceMax = 9f;
        [Tooltip("Metres of chase distance per scroll notch.")]
        public float chaseZoomStep = 0.6f;

        [Header("1P zoom")]
        // NOTE: these are FOV degrees SUBTRACTED, not absolute FOVs. 25 against a 75
        // base means 50 degrees effective, not 25.
        [Tooltip("Maximum FOV pulled in at full 1P zoom (a light aim zoom).")]
        public float firstPersonZoomMax = 25f;
        [Tooltip("Maximum FOV pulled in for scoped weapons (reticleId \"sniper\"). " +
                 "Against a 75 base this reaches ~22 degrees effective, well past the " +
                 "normal aim zoom, and is why CameraDirector.minFov had to drop to 20.")]
        public float sniperZoomMax = 53f;
        [Tooltip("Degrees of FOV per scroll notch.")]
        public float firstPersonZoomStep = 5f;
        [Tooltip("Fraction of THIS WEAPON's max zoom applied the moment aim (RMB) is " +
                 "held, before any wheel input. A fraction rather than a flat number so " +
                 "a scoped weapon opens deeper than a normal one instead of needing the " +
                 "wheel to reach its own range.")]
        [Range(0.1f, 1f)] public float aimZoomFraction = 0.7f;

        [Tooltip("Exponential damping toward the zoom target (higher = snappier).")]
        public float zoomDamping = 10f;

        [Header("3P speed height")]
        [Tooltip("Extra height added at full speed so the camera looks down at the model.")]
        public float chaseHeightBoost = 0.6f;
        [Tooltip("Speed (m/s) at which the full height boost is reached.")]
        public float chaseHeightBoostSpeed = 80f;
        [Tooltip("Damping for the speed-based height boost (higher = snappier).")]
        public float chaseHeightBoostDamping = 4f;
        [Tooltip("Fraction of the boom pulled in at full speed. The height boost alone " +
                 "grows the 3D camera distance (sqrt(h^2+d^2)) and tilts the view down, " +
                 "which shrinks the player exactly when the action is fastest; this " +
                 "shortens the boom on the same curve to hold their on-screen size.")]
        [Range(0f, 0.75f)] public float chaseSpeedPullIn = 0.25f;

        [Header("3P glue comfort")]
        [Tooltip("Maximum third-person camera bank while glued. The avatar/surface can " +
                 "turn through walls and ceilings, but the viewing horizon stays readable.")]
        public float glueRollMaxDegrees = 12f;
        [Tooltip("Exponential damping toward the glue bank target.")]
        public float glueRollDamping = 8f;

        [Tooltip("3P body root. Auto-resolved by name when left empty.")]
        public Transform thirdPersonBody;
        [Tooltip("1P arms rig root (under CameraRig). Auto-resolved when left empty.")]
        public Transform firstPersonRig;
        [Tooltip("Chase CinemachineCamera. Auto-resolved from a 'PlayerChaseCam' child.")]
        public CinemachineCamera chaseCam;

        public bool IsThirdPerson { get; private set; }

        /// <summary>Current smoothed chase distance (3P) — HUD/tools may read it.</summary>
        public float CurrentChaseDistance => _chaseDistance;

        /// <summary>
        /// View-only yaw offset from body facing, written by PlayerAvatar each frame.
        /// Presentation only — never reaches movement, the muzzle, or the wire.
        /// </summary>
        public float FreeLookYaw { get; set; }

        /// <summary>
        /// Orbit mode: free look latched on, unclamped, no auto-recentre. Distinct
        /// from the held free look, which is Tribes 2's momentary check-your-six.
        /// </summary>
        public bool FreeLookLatched { get; private set; }

        /// <summary>
        /// True while mouse yaw should be diverted to the view instead of the body.
        /// Tribes 2 gated free look to third person (or piloting a vehicle) in the
        /// engine — holding it in 1P on foot did nothing. Same rule here, plus the
        /// opt-in: Tribes 1 had no view yaw at all, so stock V never diverts.
        /// </summary>
        public bool FreeLookActive =>
            IsThirdPerson &&
            (FreeLookLatched || (_freeLookHeld && SettingsStore.Current.tpFreeLook));

        /// <summary>Orbit mode drops the ±172° clamp and the recentre.</summary>
        public bool FreeLookUnclamped => FreeLookLatched;

        /// <summary>Darkstar's DefaultFov, which Tribes 1 clamped to on entering 3P.</summary>
        const float TribesOneThirdPersonFov = 90f;

        static bool? s_sessionPreference;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => s_sessionPreference = null;

        PlayerAvatar _avatar;
        CameraDirector _director;
        PlayerMotor _motor;
        CinemachineFollow _chaseFollow;
        InputAction _toggle;
        bool _wasInVehicle;
        bool _zoomSubscribed;

        Renderer[] _bodyRenderers = Array.Empty<Renderer>();
        Renderer[] _armRenderers = Array.Empty<Renderer>();
        bool _bodyShown;
        bool _armsShown;
        bool _visibilityDirty = true;

        // Time.time at which the current toggle blend is considered finished.
        float _blendDoneTime;

        float _chaseDistance;
        float _chaseDistanceTarget;
        float _fpZoom;
        float _fpZoomTarget;
        float _heightBoost;
        float _speedPull;
        float _glueChaseRoll;

        Transform _orbitPivot;
        Transform _aimTarget;
        Transform _originalFollow;
        Transform _originalLookAt;
        InputAction _freeLook;
        InputAction _orbitToggle;
        bool _freeLookHeld;

        void Awake()
        {
            _avatar = GetComponent<PlayerAvatar>();
            _motor = GetComponent<PlayerMotor>();
            _director = GetComponentInChildren<CameraDirector>(true);
            _toggle = new InputAction("CameraToggle", InputActionType.Button, "<Keyboard>/v");
            _toggle.performed += _ => OnToggle();

            // Z = free look (hold), matching Tribes 2's default bind. Left Shift + Z
            // latches it as the orbit camera.
            _freeLook = new InputAction("FreeLook", InputActionType.Button, "<Keyboard>/z");
            _freeLook.started += _ => _freeLookHeld = true;
            _freeLook.canceled += _ => _freeLookHeld = false;

            _orbitToggle = new InputAction("OrbitToggle", InputActionType.Button);
            _orbitToggle.AddCompositeBinding("OneModifier")
                .With("Modifier", "<Keyboard>/leftShift")
                .With("Binding", "<Keyboard>/z");
            _orbitToggle.performed += _ => ToggleOrbit();
        }

        void OnEnable()
        {
            _toggle.Enable();
            _freeLook.Enable();
            _orbitToggle.Enable();
            SubscribeZoom(); // PlayerAvatar.relay may not exist yet — retried in Start
        }

        void OnDisable()
        {
            _toggle.Disable();
            _freeLook.Disable();
            _orbitToggle.Disable();
            _freeLookHeld = false;
            if (_zoomSubscribed && _avatar != null && _avatar.relay != null)
                _avatar.relay.CameraZoomed -= OnZoom;
            _zoomSubscribed = false;
        }

        void OnDestroy()
        {
            _toggle.Dispose();
            _freeLook.Dispose();
            _orbitToggle.Dispose();
            if (_orbitPivot != null) Destroy(_orbitPivot.gameObject);
            if (_aimTarget != null) Destroy(_aimTarget.gameObject);
        }

        /// <summary>Latch/unlatch the orbit camera. Public for tests and tools.</summary>
        public void ToggleOrbit()
        {
            if (!IsThirdPerson) return; // orbit is a 3P camera, same gate as free look
            if (!FreeLookLatched && !SettingsStore.Current.tpOrbitCamera) return;
            FreeLookLatched = !FreeLookLatched;
        }

        void SubscribeZoom()
        {
            if (_zoomSubscribed || _avatar == null || _avatar.relay == null) return;
            _avatar.relay.CameraZoomed += OnZoom;
            _zoomSubscribed = true;
        }

        void Start()
        {
            SubscribeZoom();
            Resolve();
            RefreshRenderers();
            InstallToggleBlend();

            _chaseDistance = _chaseDistanceTarget =
                Mathf.Clamp(chaseDistance, chaseDistanceMin, chaseDistanceMax);
            _fpZoom = _fpZoomTarget = 0f;

            // Runtime-only rig: the pivot carries the full aim frame (pitch + body yaw
            // + any view offset), and the boom looks at a point along that aim ray
            // rather than at the player's chest — a chest look-at pins the model over
            // the screen centre, which is the occlusion Hi-Rez patched out of Tribes:
            // Ascend in v1.1 by raising the camera per armour class.
            _orbitPivot = new GameObject("OrbitPivot").transform;
            _orbitPivot.gameObject.hideFlags = HideFlags.HideAndDontSave;
            _aimTarget = new GameObject("ChaseAimTarget").transform;
            _aimTarget.gameObject.hideFlags = HideFlags.HideAndDontSave;
            if (chaseCam != null)
            {
                _originalFollow = chaseCam.Follow;
                _originalLookAt = chaseCam.LookAt;
            }

            _blendDoneTime = 0f; // spawn is a cut, not a toggle: show immediately
            SetMode(s_sessionPreference ?? SettingsStore.Current.thirdPersonDefault);
            ApplyZoom();
        }

        /// <summary>
        /// LateUpdate so the vehicle-exit re-apply lands in the same frame as
        /// PlayerAvatar.EnableAfterSeat (which blanket-enables every child renderer
        /// from Update) instead of leaving one frame of solid body in 1P.
        /// </summary>
        void LateUpdate()
        {
            bool inVehicle = _avatar != null && _avatar.VehicleCameraActive;
            if (_wasInVehicle && !inVehicle)
            {
                _blendDoneTime = 0f;      // vehicle exit is not a toggle blend
                _visibilityDirty = true;  // EnableAfterSeat clobbered our renderer state
            }
            _wasInVehicle = inVehicle;
            if (inVehicle) return;

            // Pivot carries the full aim frame. Pitch always comes from aim — Tribes 2
            // kept pitch body-relative even while free-looking; only yaw ever swung.
            if (IsThirdPerson && _orbitPivot != null)
            {
                float pitch = _avatar != null ? _avatar.PitchDegrees : 0f;
                _orbitPivot.position = transform.position;
                Quaternion aimed = Quaternion.Euler(
                    pitch, transform.eulerAngles.y + FreeLookYaw, 0f);

                float targetRoll = 0f;
                if (_motor != null && _motor.GlueActive)
                {
                    Vector3 viewForward = aimed * Vector3.forward;
                    Vector3 referenceUp = Vector3.ProjectOnPlane(Vector3.up, viewForward);
                    Vector3 surfaceUp = Vector3.ProjectOnPlane(
                        _motor.GlueVisualUp, viewForward);
                    if (referenceUp.sqrMagnitude > 0.0001f &&
                        surfaceUp.sqrMagnitude > 0.0001f)
                    {
                        targetRoll = Mathf.Clamp(
                            Vector3.SignedAngle(referenceUp, surfaceUp, viewForward),
                            -Mathf.Abs(glueRollMaxDegrees),
                            Mathf.Abs(glueRollMaxDegrees));
                    }
                }
                _glueChaseRoll = Mathf.Lerp(
                    _glueChaseRoll, targetRoll,
                    MathsUtil.ExpDamp(glueRollDamping, Time.deltaTime));
                Vector3 rollAxis = aimed * Vector3.forward;
                _orbitPivot.rotation =
                    Quaternion.AngleAxis(_glueChaseRoll, rollAxis) * aimed;
                if (_aimTarget != null)
                    _aimTarget.position = _orbitPivot.position +
                        _orbitPivot.forward * Mathf.Max(1f, aimTargetDistance);
            }

            ApplyZoom();
            ApplyVisibility();
        }

        /// <summary>Find visual roots by the names CharacterForge/PrefabForge use.</summary>
        public void Resolve()
        {
            if (thirdPersonBody == null)
                thirdPersonBody = FindDeep(transform, "ThirdPersonBody") ??
                                  FindDeep(transform, "TerraformerBody_3P");
            if (firstPersonRig == null)
                firstPersonRig = FindDeep(transform, "FirstPersonRig") ??
                                 FindDeep(transform, "TerraformerArms_1P");
            if (chaseCam == null)
            {
                Transform t = FindDeep(transform, "PlayerChaseCam") ??
                              FindDeep(transform, "ChaseCam");
                if (t != null) chaseCam = t.GetComponent<CinemachineCamera>();
            }
            if (_director == null) _director = GetComponentInChildren<CameraDirector>(true);
            if (chaseCam != null) _chaseFollow = chaseCam.GetComponent<CinemachineFollow>();
            // Binding mode and damping are deliberately NOT written here. PrefabForge
            // authors both on PlayerChaseCam (LockToTarget so the boom swings with
            // pitch, plus the per-axis damping) and they ship serialized. This method
            // used to stamp its own damping on every spawn, which turned the forge's
            // numbers into a knob that looked live and did nothing — the exact
            // silent-override trap the movement contract warns about. One owner.
        }

        /// <summary>
        /// Cache the renderer sweeps (inactive included — every weapon viewmodel is
        /// pre-instantiated and toggled by SetActive, so they must be captured once and
        /// stay captured). Call again if visuals are ever re-parented at runtime.
        /// </summary>
        public void RefreshRenderers()
        {
            _bodyRenderers = thirdPersonBody != null
                ? thirdPersonBody.GetComponentsInChildren<Renderer>(true)
                : Array.Empty<Renderer>();
            _armRenderers = firstPersonRig != null
                ? firstPersonRig.GetComponentsInChildren<Renderer>(true)
                : Array.Empty<Renderer>();
            _visibilityDirty = true;
        }

        public void SetMode(bool thirdPerson)
        {
            IsThirdPerson = thirdPerson;
            ApplyCameras();
            ApplyVisibility();
        }

        /// <summary>
        /// Hands a destroyed local avatar to the scene-root death camera as a coherent
        /// third-person subject. This is an immediate presentation cut: an in-flight
        /// 1P/3P toggle must not keep both rigs hidden, and the player's session preference
        /// is deliberately untouched so the next spawn returns to the chosen mode.
        /// </summary>
        public void PrepareForDeathCamera()
        {
            _blendDoneTime = 0f;
            _visibilityDirty = true;
            SetMode(true);
        }

        void OnToggle() => Toggle();

        /// <summary>Public 1P/3P toggle — same path as the V key (used by tests/tools).</summary>
        public void Toggle()
        {
            if (_avatar != null && _avatar.VehicleCameraActive) return; // vehicle cam owns the view
            // Blend is in flight from here: hide the avatar for its duration.
            _blendDoneTime = Time.time + Mathf.Max(0f, toggleBlendSeconds);
            SetMode(!IsThirdPerson);
            s_sessionPreference = IsThirdPerson;
        }

        /// <summary>Scroll notch while the zoom modifier is held. +1 = in, -1 = out.</summary>
        /// <summary>
        /// Max zoom offset for the equipped weapon. Scoped weapons declare themselves
        /// with reticleId "sniper" (only the Laser Rifle does today) and get materially
        /// more than the general aim zoom.
        /// </summary>
        public float CurrentZoomMax
        {
            get
            {
                WeaponDefinition def = _avatar != null && _avatar.weapons != null
                    ? _avatar.weapons.Current
                    : null;
                return def != null && def.reticleId == "sniper"
                    ? sniperZoomMax
                    : firstPersonZoomMax;
            }
        }

        /// <summary>True while aim (RMB) is held on foot in first person.</summary>
        bool AimHeld =>
            _avatar != null && !_avatar.VehicleCameraActive && !IsThirdPerson &&
            _avatar.relay != null && _avatar.relay.AltHeld;

        void OnZoom(int direction)
        {
            if (_avatar != null && _avatar.VehicleCameraActive) return;
            if (IsThirdPerson)
            {
                // Tribes 1 exposed no third-person zoom at all — the boom distance was
                // an engine constant and switching to 3P clamped FOV to DefaultFov,
                // overriding the player's own FOV pref.
                if (!SettingsStore.Current.tpZoom) return;
                _chaseDistanceTarget = Mathf.Clamp(
                    _chaseDistanceTarget - direction * chaseZoomStep,
                    chaseDistanceMin, chaseDistanceMax);
            }
            else
                _fpZoomTarget = Mathf.Clamp(
                    _fpZoomTarget + direction * firstPersonZoomStep,
                    0f, CurrentZoomMax);
        }

        void ApplyCameras()
        {
            if (_avatar != null && _avatar.VehicleCameraActive) return;
            if (chaseCam == null) return;
            chaseCam.gameObject.SetActive(IsThirdPerson);
            chaseCam.Priority = IsThirdPerson ? chasePriority : 0;

            if (_orbitPivot != null)
            {
                if (IsThirdPerson)
                {
                    chaseCam.Follow = _orbitPivot;
                    if (_aimTarget != null) chaseCam.LookAt = _aimTarget;
                }
                else
                {
                    // Leaving 3P drops both the offset and the latch, so 1P can never
                    // inherit a swung view and returning to 3P starts centred.
                    FreeLookYaw = 0f;
                    FreeLookLatched = false;
                    _glueChaseRoll = 0f;
                    if (_originalFollow != null) chaseCam.Follow = _originalFollow;
                    if (_originalLookAt != null) chaseCam.LookAt = _originalLookAt;
                }
            }
        }

        void ApplyZoom()
        {
            float k = MathsUtil.ExpDamp(zoomDamping, Time.deltaTime);
            // Stock 3P holds the boom at the configured legacy distance; opting into
            // zoom lets the scroll target move it.
            if (IsThirdPerson && !SettingsStore.Current.tpZoom)
                _chaseDistanceTarget = chaseDistance;
            _chaseDistance = Mathf.Lerp(_chaseDistance, _chaseDistanceTarget, k);

            // Aim is HOLD-to-zoom on RMB. The wheel still trims the level while held —
            // OnZoom writes _fpZoomTarget either way — but letting go always returns to
            // normal FOV, so the zoom can never be left latched on.
            //
            // RMB is the relay's "Alt" action. AimHeld excludes vehicles, which is what
            // keeps VehicleSeat's own AltHeld read (descend) working untouched.
            if (AimHeld)
            {
                // Open at a FRACTION OF THIS WEAPON'S MAX, not a flat number. A flat 18
                // gave the sniper the same opening zoom as everything else, so its extra
                // range was only reachable by scrolling — and the wheel was still cycling
                // weapons, so in practice it was unreachable. 0.7 of max puts the scoped
                // weapon meaningfully deeper on the first press and still leaves headroom.
                if (_fpZoomTarget <= 0.01f) _fpZoomTarget = CurrentZoomMax * aimZoomFraction;
                _fpZoomTarget = Mathf.Min(_fpZoomTarget, CurrentZoomMax);
            }
            else _fpZoomTarget = 0f;

            // 1P zoom releases while in 3P so a mode swap never lands zoomed.
            _fpZoom = Mathf.Lerp(_fpZoom, IsThirdPerson ? 0f : _fpZoomTarget, k);

            // Third person now honours the player's own FOV.
            //
            // Tribes 1 forced DefaultFov (90) here, overriding $pref::PlayerFov, and we
            // matched it. That fidelity is the single biggest reason the avatar read as
            // tiny: against a default 75 pref, 90 is 20% less on-screen height, and it
            // applied at ALL times, not just at speed. The boom geometry below is only
            // worth ~5% by comparison. TribesOneThirdPersonFov is retained as the
            // documented historical constant, not as behaviour.
            if (IsThirdPerson && chaseCam != null)
            {
                float fov = SettingsStore.Current.fov;
                if (!Mathf.Approximately(chaseCam.Lens.FieldOfView, fov))
                    chaseCam.Lens.FieldOfView = fov;
            }

            // One speed curve drives both the height boost and the pull-in, so they
            // move together instead of fighting each other mid-ski.
            float speed01 = 0f;
            if (_motor != null && chaseHeightBoostSpeed > 0f)
                speed01 = Mathf.Clamp01(_motor.Speed / chaseHeightBoostSpeed);
            float speedCurve = speed01 * speed01;

            float boostK = MathsUtil.ExpDamp(chaseHeightBoostDamping, Time.deltaTime);
            _heightBoost = Mathf.Lerp(_heightBoost, chaseHeightBoost * speedCurve, boostK);
            _speedPull = Mathf.Lerp(_speedPull, chaseSpeedPullIn * speedCurve, boostK);

            if (_chaseFollow != null)
                _chaseFollow.FollowOffset = new Vector3(
                    0f,
                    chaseHeight + _heightBoost,
                    -_chaseDistance * (1f - _speedPull));
            if (_director != null)
                _director.zoomFovOffset = _fpZoom;
        }

        /// <summary>
        /// The avatar is only ever shown to its own camera once the toggle blend has
        /// landed: in 1P the body is shadows-only, in 3P the viewmodel arms are off,
        /// and mid-blend both are off (which is what stops you flying through your own
        /// head on the way out to third person).
        /// </summary>
        void ApplyVisibility()
        {
            if (_avatar != null && _avatar.VehicleCameraActive) return;

            bool settled = Time.time >= _blendDoneTime;
            bool showBody = IsThirdPerson && settled;
            bool showArms = !IsThirdPerson && settled;

            if (!_visibilityDirty && showBody == _bodyShown && showArms == _armsShown) return;
            _visibilityDirty = false;
            _bodyShown = showBody;
            _armsShown = showArms;

            // Body always stays renderer-enabled so it keeps casting its contact
            // shadow; only the camera-visible pass is switched off.
            var mode = showBody ? ShadowCastingMode.On : ShadowCastingMode.ShadowsOnly;
            for (int i = 0; i < _bodyRenderers.Length; i++)
            {
                Renderer r = _bodyRenderers[i];
                if (r == null) continue;
                r.enabled = true;
                r.shadowCastingMode = mode;
            }

            for (int i = 0; i < _armRenderers.Length; i++)
            {
                Renderer r = _armRenderers[i];
                if (r == null) continue;
                r.enabled = showArms;
            }
        }

        const string RuntimeBlendsName = "PlayerToggleBlends (runtime)";

        /// <summary>
        /// Register the fast FpsCamera &lt;-&gt; PlayerChaseCam blend on the scene brain
        /// without touching CinemachineBrain.DefaultBlend (2 s EaseInOut), which the
        /// vehicle cameras rely on. Any brain-authored blender asset is cloned first so
        /// Play mode never dirties a project asset.
        /// </summary>
        void InstallToggleBlend()
        {
            if (chaseCam == null || _director == null || _director.fpsCamera == null) return;

            var cam = Camera.main;
            var brain = cam != null ? cam.GetComponent<CinemachineBrain>() : null;
            if (brain == null) brain = FindAnyObjectByType<CinemachineBrain>();
            if (brain == null) return;
            // The player root is render-interpolated in Update and this component publishes
            // the 3P pivot before the Brain in LateUpdate.  SmartUpdate can mistake a target
            // written late in the frame for a FixedUpdate target, reducing the chase camera to
            // the 50 Hz physics cadence.  Pin the render camera to the render clock.
            brain.UpdateMethod = CinemachineBrain.UpdateMethods.LateUpdate;


            var settings = brain.CustomBlends;
            if (settings == null || settings.name != RuntimeBlendsName)
            {
                // Respawns re-run this: reuse our own runtime asset instead of cloning
                // a fresh one every life.
                settings = settings != null
                    ? Instantiate(settings)
                    : ScriptableObject.CreateInstance<CinemachineBlenderSettings>();
                settings.name = RuntimeBlendsName;
                settings.CustomBlends ??= Array.Empty<CinemachineBlenderSettings.CustomBlend>();
                settings.hideFlags = HideFlags.HideAndDontSave;
            }

            var blend = new CinemachineBlendDefinition(
                CinemachineBlendDefinition.Styles.EaseInOut, Mathf.Max(0f, toggleBlendSeconds));
            string fps = _director.fpsCamera.name;
            string chase = chaseCam.name;
            Upsert(ref settings.CustomBlends, fps, chase, blend);
            Upsert(ref settings.CustomBlends, chase, fps, blend);

            // Menu vista -> player is a cut, not the brain's 2 s spatial blend: the
            // vista orbits 90 m above Alpha base, and a positional blend from there to
            // a spawn point interpolates straight through terrain and structures.
            var vista = FindAnyObjectByType<MenuCinematicController>(FindObjectsInactive.Include);
            if (vista != null)
            {
                var cut = new CinemachineBlendDefinition(
                    CinemachineBlendDefinition.Styles.Cut, 0f);
                Upsert(ref settings.CustomBlends, vista.name, fps, cut);
                Upsert(ref settings.CustomBlends, vista.name, chase, cut);
            }

            brain.CustomBlends = settings;
        }

        static void Upsert(ref CinemachineBlenderSettings.CustomBlend[] blends,
                           string from, string to, CinemachineBlendDefinition blend)
        {
            blends ??= Array.Empty<CinemachineBlenderSettings.CustomBlend>();
            for (int i = 0; i < blends.Length; i++)
            {
                if (blends[i].From != from || blends[i].To != to) continue;
                blends[i].Blend = blend;
                return;
            }
            Array.Resize(ref blends, blends.Length + 1);
            blends[blends.Length - 1] = new CinemachineBlenderSettings.CustomBlend
            {
                From = from,
                To = to,
                Blend = blend
            };
        }

        static Transform FindDeep(Transform t, string childName)
        {
            for (int i = 0; i < t.childCount; i++)
            {
                Transform c = t.GetChild(i);
                if (c.name == childName || c.name == childName + "(Clone)") return c;
                Transform found = FindDeep(c, childName);
                if (found != null) return found;
            }
            return null;
        }
    }
}
