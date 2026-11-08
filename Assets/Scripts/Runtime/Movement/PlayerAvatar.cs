using System;
using System.Collections.Generic;
using Tarsiege.Simulation;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Top-level player hub: wires input relay → motor / weapons / packs / interaction,
    /// owns the camera rig look, applies loadouts, and handles vehicle-seat handoff.
    /// </summary>
    public class PlayerAvatar : MonoBehaviour
    {        [SimField(SimFieldClass.SimConfig)] public Team team = Team.Alpha;
        [SimField(SimFieldClass.Presentation)] public Transform cameraRig;   // pitch pivot at eye height (assigned by PrefabForge)

        [HideInInspector] public PlayerMotor motor;
        [HideInInspector] public PlayerInputRelay relay;
        [HideInInspector] public EnergyPool energy;
        [HideInInspector] public Health health;
        [HideInInspector] public WeaponController weapons;
        [HideInInspector] public PackController packs;
        [HideInInspector] public AmmoInventory ammo;
        [HideInInspector] public InteractionProbe interaction;
        [HideInInspector] public TargetableEntity targetable;

        public Loadout CurrentLoadout { get; private set; } = new Loadout();
        public bool InVehicle { get; private set; }
        public ArmorDefinition Armor => motor != null ? motor.armor : null;

        /// <summary>A visible passenger who can walk within a dropship tether.</summary>
        public bool IsTetheredPassenger =>
            InVehicle && CurrentSeat is VehicleSeat seat && seat.AllowsPassengerMovement;

        /// <summary>True only when a conventional seat camera owns this player's view.</summary>
        public bool VehicleCameraActive => InVehicle && !IsTetheredPassenger;

        /// <summary>Set while seated so vehicles can read intents. Null otherwise.</summary>


        public float YawDegrees => _externalInput ? _externalYaw : _yaw;

        /// <summary>
        /// The pitch this peer AUTHORS. Deliberately blind to
        /// <see cref="SetReplicatedAimPitch"/>: this is the value
        /// <c>NetworkPlayerOwnership</c> quantizes into the outgoing command and the value the
        /// server re-quantizes onto the wire, so letting a received pitch reach it would let a
        /// peer echo the server's copy back as if it were fresh input. Read
        /// <see cref="AimPitchDegrees"/> to ask "where is this avatar looking", whoever drives it.
        /// </summary>
        public float PitchDegrees => _externalInput ? _externalPitch : _pitch;

        /// <summary>
        /// WHERE THIS AVATAR IS LOOKING, from whichever source actually knows — external input on
        /// the authority, the v13 replicated pitch on a remote proxy, local look otherwise.
        /// Presentation surface: cues and rig posing read this, command building does not.
        /// </summary>
        public float AimPitchDegrees =>
            _externalInput ? _externalPitch
            : _hasReplicatedPitch ? _replicatedPitch
            : _pitch;

        /// <summary>
        /// True when this avatar's aim pitch arrived over the wire — i.e. it is a REMOTE PROXY
        /// whose elevation is known rather than assumed. The three v13 consumption sites
        /// (<c>ReplicatedBeamCue</c>, <c>ReplicatedWeaponFireCue</c>, the 3P aim posture) all gate
        /// on this, and all degrade to their pre-v13 refusal when it is false.
        /// </summary>
        public bool HasReplicatedAimPitch => _hasReplicatedPitch;

        /// <summary>
        /// WHERE THIS AVATAR'S BODY IS FACING, from whichever source actually knows — the
        /// authority's applied command, the replicated snapshot on a remote proxy, or local look.
        /// The exact counterpart of <see cref="AimPitchDegrees"/>, and separate from
        /// <see cref="YawDegrees"/> for the same reason: <c>YawDegrees</c> is what this peer
        /// AUTHORS and quantizes into its outgoing command, so a value that arrived over the wire
        /// must never reach it.
        /// </summary>
        public float HeadingDegrees =>
            _externalInput ? _externalYaw
            : _hasReplicatedBodyMotion ? _replicatedHeading
            : _yaw;

        /// <summary>
        /// True when this avatar's BODY state — heading, velocity and locomotion mode — arrives
        /// from the authoritative snapshot stream rather than from a motor this peer steps. It is
        /// the movement counterpart of <see cref="HasReplicatedAimPitch"/>, and the single answer
        /// to "is this a remote proxy?" that <c>Tarsiege.Runtime</c> is allowed to ask (the
        /// asmdef ladder puts <c>Tarsiege.Networking</c> above this assembly, so nothing here may
        /// consult ownership directly).
        /// </summary>
        public bool HasReplicatedBodyMotion => _hasReplicatedBodyMotion;

        /// <summary>World-space velocity from the last applied snapshot. Presentation only.</summary>
        public Vector3 ReplicatedVelocity => _replicatedVelocity;

        /// <summary>
        /// Grounded as of the last applied snapshot. This is the authority's
        /// <c>PlayerMovementState.WasGrounded</c> — the motor's own <c>effectiveGrounded</c>,
        /// which already accounts for the ground-exempt and ski-detach lockouts — and NOT the raw
        /// <c>GroundProbe</c> hit the local arm reads. The two differ for the few frames after a
        /// ski detach, where the replicated answer (airborne) is the one that matches what the
        /// player being watched is actually doing.
        /// </summary>
        public bool ReplicatedGrounded => _replicatedGrounded;

        /// <summary>Skiing as of the last applied snapshot. Presentation only.</summary>
        public bool ReplicatedSkiing => _replicatedSkiing;

        /// <summary>Jetting as of the last applied snapshot. Presentation only.</summary>
        public bool ReplicatedJetting => _replicatedJetting;

        /// <summary>
        /// WHO WRITES THIS AVATAR'S BODY YAW THIS FRAME. Pure, so the rule is provable without a
        /// session — and it is a rule worth proving, because getting it wrong produced two
        /// writers racing inside one frame.
        ///
        /// <para>The authority writes yaw from the command it applied; a remote proxy's yaw is
        /// written by <c>RemoteSnapshotPresenter</c> in LateUpdate, interpolated six ticks behind.
        /// Everyone else authors their own look. A proxy that ALSO re-pinned yaw from its own
        /// frozen <c>_yaw</c> in <see cref="Update"/> would leave every Update-phase reader —
        /// notably <c>PlayerAnimationDriver</c>, which resolves body-relative VelX/VelZ through
        /// <c>transform</c> — looking at the spawn heading for the whole session.</para>
        /// </summary>
        public static bool BodyYawIsLocallyAuthored(
            bool externalInput, bool bodyMotionIsReplicated) =>
            !externalInput && !bodyMotionIsReplicated;

public object CurrentSeat { get; set; }


        float _yaw;
        bool _externalInput;
        Vector2 _externalMove;
        bool _externalSpace;
        bool _externalSki;
        bool _externalFire;
        float _externalYaw;
        float _externalPitch;
float _pitch;
        bool _hasReplicatedPitch;
        float _replicatedPitch;
        bool _hasReplicatedBodyMotion;
        float _replicatedHeading;
        Vector3 _replicatedVelocity;
        bool _replicatedGrounded;
        bool _replicatedSkiing;
        bool _replicatedJetting;

        // Tribes 2 PlayerData: maxFreelookAngle = 3.0 rad. Deliberately just short of
        // a full 180° — you can check your six, but never quite see straight back.
        const float MaxFreeLookAngle = 171.9f;
        // T2 recentred by halving the view offset each 32 ms tick.
        const float FreeLookRecenterTick = 0.032f;

        float _freeLookYaw;
        IAvatarViewModeState _cameraMode;

        /// <summary>View-only yaw offset from body facing, degrees. Presentation.</summary>
        public float FreeLookYawDegrees => _freeLookYaw;

        /// <summary>True while the chase camera owns the view. Presentation.</summary>
        public bool IsThirdPerson => _cameraMode != null && _cameraMode.IsThirdPerson;

void Awake()
        {
            motor = GetComponent<PlayerMotor>();
            relay = GetComponent<PlayerInputRelay>();
            energy = GetComponent<EnergyPool>();
            health = GetComponent<Health>();
            weapons = GetComponent<WeaponController>();
            packs = GetComponent<PackController>();
            ammo = GetComponent<AmmoInventory>();
            interaction = GetComponent<InteractionProbe>();
            targetable = GetComponent<TargetableEntity>();
            _cameraMode = GetComponent<IAvatarViewModeState>();

            _yaw = transform.eulerAngles.y;
            if (cameraRig != null)
            {
                motor.SetYawReference(cameraRig);
                if (interaction != null) interaction.viewOrigin = cameraRig;
            }
        }

        void OnEnable()
        {
            RegistryOf<PlayerAvatar>.Register(this);
            if (relay == null) return;
            relay.SpaceTapped += OnSpaceTapped;
            relay.Interacted += OnInteract;
            relay.WeaponSlotSelected += OnSlotSelected;
            relay.WeaponCycle += OnWeaponCycle;
            relay.FirePressed += OnFirePressed;
            relay.FireReleased += OnFireReleased;
            relay.GrenadeThrown += OnGrenade;
            relay.MineDropped += OnMine;
            relay.PackActivated += OnPack;
        }

        void OnDisable()
        {
            RegistryOf<PlayerAvatar>.Unregister(this);
            if (relay == null) return;
            relay.SpaceTapped -= OnSpaceTapped;
            relay.Interacted -= OnInteract;
            relay.WeaponSlotSelected -= OnSlotSelected;
            relay.WeaponCycle -= OnWeaponCycle;
            relay.FirePressed -= OnFirePressed;
            relay.FireReleased -= OnFireReleased;
            relay.GrenadeThrown -= OnGrenade;
            relay.MineDropped -= OnMine;
            relay.PackActivated -= OnPack;
        }

void Update()
        {
            if (VehicleCameraActive) return;

            if (_externalInput)
            {
                transform.rotation = Quaternion.Euler(0f, _externalYaw, 0f);
                if (cameraRig != null)
                    cameraRig.localRotation = Quaternion.Euler(_externalPitch, 0f, 0f);
                if (motor != null)
                {
                    motor.moveInput = _externalMove;
                    motor.spaceHeld = !IsTetheredPassenger && _externalSpace;
                    motor.skiHeld = _externalSki;
                }
                if (weapons != null) weapons.SetFireHeld(_externalFire);
                return;
            }

            // Look: yaw on root, pitch on camera rig.
            //
            // Free look follows the Tribes 2 model (Player::updateMove): while held,
            // mouse yaw is diverted to a VIEW-ONLY offset and the body does not turn,
            // so heading and trajectory are preserved — that is the entire point of
            // the feature in a momentum game. Released, the offset decays back to
            // centre and yaw returns to the body, which turns instantly (T2 applied
            // mRot.z directly; there was no lerp and no turn-in-place animation).
            //
            // The offset is presentation-only: it never reaches moveInput, the motor's
            // yaw reference, or the muzzle, so it stays off the wire and out of the
            // frozen command protocol.
            Vector2 look = relay != null ? relay.Look : Vector2.zero;
            bool freeLook = _cameraMode != null && _cameraMode.FreeLookActive;

            if (freeLook)
            {
                _freeLookYaw += look.x;
                // Latched orbit is a free camera: full 360°, no recentre. Held free
                // look keeps T2's clamp just shy of straight back.
                _freeLookYaw = _cameraMode.FreeLookUnclamped
                    ? Mathf.Repeat(_freeLookYaw + 180f, 360f) - 180f
                    : Mathf.Clamp(_freeLookYaw, -MaxFreeLookAngle, MaxFreeLookAngle);
            }
            else
            {
                _yaw = Mathf.Repeat(_yaw + look.x, 360f);
                // T2 halved the view offset every 32 ms tick on release (~0.2 s to
                // settle). Framerate-independent form of the same curve.
                _freeLookYaw *= Mathf.Pow(0.5f, Time.deltaTime / FreeLookRecenterTick);
                if (Mathf.Abs(_freeLookYaw) < 0.01f) _freeLookYaw = 0f;
            }

            // THE SECOND WRITER IS GONE. On a REMOTE PROXY this line used to re-pin the root to
            // `_yaw` — frozen at spawn, because the relay is disabled and `look` is always zero —
            // every Update, and RemoteSnapshotPresenter then overwrote it in LateUpdate. The
            // rendered result looked right, so the defect hid: everything reading `transform`
            // during the UPDATE phase (PlayerAnimationDriver's body-relative VelX/VelZ, most of
            // all) saw the spawn heading instead. Suppressing the write leaves exactly one yaw
            // writer per composition, which is the property that makes script order irrelevant.
            if (BodyYawIsLocallyAuthored(_externalInput, _hasReplicatedBodyMotion))
                transform.rotation = Quaternion.Euler(0f, _yaw, 0f);
            _pitch = Mathf.Clamp(_pitch - look.y, -89f, 89f);
            // v13. On a REMOTE PROXY there is no look device — the relay is disabled, so `look`
            // is zero and `_pitch` would sit at 0 forever, pinning every other player's aim flat
            // no matter where they were actually looking. The replicated value takes precedence
            // when it exists, and only then; on a peer that authors its own look nothing here
            // changes at all.
            // SKI GLUE — PRESENTATION ONLY, and structurally so. The tilt is composed
            // ONTO the pitch statement below, never into it: when the motor is not glued
            // the tilt converges to identity, the guard fails, and the ORIGINAL line runs
            // unchanged as the else. Nothing here writes gameplay state, and the motor's
            // own wish frame is built from the root transform precisely so this tilt can
            // never leak back into movement.
            Quaternion glueTilt = UpdateGlueVisualTilt();
            if (cameraRig != null && glueTilt != Quaternion.identity)
                cameraRig.localRotation = glueTilt * Quaternion.Euler(
                    _hasReplicatedPitch ? _replicatedPitch : _pitch, 0f, 0f);
            else
            if (cameraRig != null)
                cameraRig.localRotation = Quaternion.Euler(
                    _hasReplicatedPitch ? _replicatedPitch : _pitch, 0f, 0f);
            if (_cameraMode != null) _cameraMode.FreeLookYaw = _freeLookYaw;

            // Movement is BODY-relative in every camera mode — the motor's yaw
            // reference is the camera rig, which carries body yaw and pitch only.
            // Making it camera-relative would defeat free look entirely.
            if (motor != null && relay != null)
            {
                motor.moveInput = relay.Move;
                // Space breaks a dropship cord. VehicleSeat consumes that intent and
                // releases us; the jet receives it normally on the following frame.
                motor.spaceHeld = !IsTetheredPassenger && relay.SpaceHeld;
            }
        }

/// <summary>
        /// v13 CONSUMPTION — poses this avatar's aim from the REPLICATED pitch of a player some
        /// other peer is driving. Presentation only: it moves the camera rig and nothing else,
        /// writes no gameplay state, and decides no outcome.
        ///
        /// <para><b>Why the camera rig is the right thing to move.</b> The rig is this game's aim
        /// frame — <c>PrefabForge</c> parents both the FPS camera and the weapon <c>Muzzle</c>
        /// under it, and <c>PlayerAnimationDriver</c> derives the 3P upper-body posture
        /// (<c>AimPitch01</c>) and the 3P weapon's rotation (<c>AimWeaponSocket</c>) from
        /// <c>rig.localEulerAngles.x</c> and <c>rig.forward</c>. Posing one transform therefore
        /// fixes the whole read: the chest tilts, the gun points where the shooter is pointing it,
        /// and every direction-consuming cue gets a true ray for free. The alternative — each cue
        /// rebuilding a direction from heading and a pitch of its own — is three approximations
        /// that can disagree.</para>
        ///
        /// <para><b>Why not the root transform.</b> Yaw is the body's and lives on the root;
        /// pitch is the view's and does not. Pitching the root would tip the capsule collider, the
        /// ground probe and the movement frame, which is a simulation change wearing a cue's
        /// clothes.</para>
        ///
        /// <para><b>Not for the owner, and refused for the authority.</b> The pitch a peer authors
        /// is the pitch it SENDS; feeding a received copy back would close a loop between the
        /// command stream and its own consumer. <c>NetworkPlayerOwnership</c> guards the owner
        /// case upstream and this method refuses the external-input (server) case outright, so the
        /// only avatars posed here are proxies for players this peer does not drive.</para>
        ///
        /// <para>Clamped to the same ±89° band as every other pitch in the game, so a corrupt or
        /// out-of-band value cannot fold the rig through vertical.</para>
        /// </summary>
        public void SetReplicatedAimPitch(float pitchDegrees)
        {
            if (_externalInput) return;
            if (float.IsNaN(pitchDegrees) || float.IsInfinity(pitchDegrees)) return;

            _hasReplicatedPitch = true;
            _replicatedPitch = Mathf.Clamp(pitchDegrees, -89f, 89f);

            // Applied HERE as well as in Update, for the same reason SetExternalInput applies
            // immediately: the publisher runs in LateUpdate, and waiting for the next Update
            // would leave the rig — and therefore this frame's beam line and tracer — one frame
            // behind the sample that produced them.
            if (cameraRig != null)
                cameraRig.localRotation = Quaternion.Euler(_replicatedPitch, 0f, 0f);
        }

        /// <summary>
        /// Returns the avatar to authoring its own pitch. Called when a proxy is promoted, or a
        /// pooled avatar is reused, so a stale elevation cannot outlive the player it came from.
        /// </summary>
        public void ClearReplicatedAimPitch()
        {
            _hasReplicatedPitch = false;
            _replicatedPitch = 0f;
        }

        /// <summary>
        /// Makes the local corpse a valid subject for the scene-root death camera without
        /// coupling Runtime to the Presentation assembly. The view-mode implementation
        /// owns which renderer roots and cameras correspond to third person.
        /// </summary>
        public void PrepareForDeathCamera()
        {
            if (_cameraMode == null) _cameraMode = GetComponent<IAvatarViewModeState>();
            _cameraMode?.PrepareForDeathCamera();
        }

        /// <summary>
        /// THE BODY HALF OF THE SAME SEAM — what a player this peer does not drive is DOING, as
        /// opposed to where they are looking.
        ///
        /// <para><b>The defect it closes.</b> <c>NetworkPlayerOwnership</c> disables the motor on
        /// a remote proxy, and <c>PlayerAnimationDriver</c> read that dead motor anyway. Every
        /// other player therefore animated from spawn-time state forever: velocity zero, never
        /// grounded, never skiing, never jetting — a whole server's worth of players sliding
        /// around the terrain in an idle pose. The interpolated transform was correct the entire
        /// time; nothing had ever handed the ANIMATION the same facts.</para>
        ///
        /// <para><b>Every value here is already on the wire — no new protocol.</b> Velocity,
        /// <c>WasGrounded</c>, <c>Skiing</c> and <c>Jetting</c> are fields of
        /// <c>PlayerMovementState</c>, component 0 of the D-6 avatar baseline, which
        /// <c>BaselineApplySystem</c> already decodes on every apply to read the position it
        /// publishes. This is a presentation seam for state the client HAS and was throwing away,
        /// not a request for more bytes: v13 is untouched and no atom is spent.</para>
        ///
        /// <para><b>Why the avatar and not the driver directly.</b> The publisher lives in
        /// <c>Tarsiege.Networking</c>, which sits ABOVE this assembly on the asmdef ladder — the
        /// animation driver cannot legally see it. <c>SetReplicatedAimPitch</c> solved the same
        /// problem the same way, and reusing its shape means one place answers "is this avatar
        /// driven from the wire?" rather than two that can disagree.</para>
        ///
        /// <para><b>Refused for the authority</b>, exactly as the pitch path is: a server applying
        /// its own validated command holds the truth, and feeding a snapshot built from that
        /// command back into the avatar that produced it would close a loop. Non-finite samples
        /// are dropped rather than clamped — a NaN velocity would poison the animator's blend
        /// parameters for the rest of the session.</para>
        ///
        /// <para><b>One frame of presentation lag, stated plainly.</b> The publisher runs in
        /// LateUpdate and the driver reads in Update, so the animation follows the transform by a
        /// frame. On a proxy already rendered six ticks behind
        /// (<c>RemoteSnapshotBuffer.InterpolationDelayTicks</c>) that is not a quantity anyone can
        /// see, and it buys single-writer ordering, which is.</para>
        /// </summary>
        public void SetReplicatedBodyMotion(
            float headingDegrees,
            Vector3 velocity,
            bool grounded,
            bool skiing,
            bool jetting)
        {
            if (_externalInput) return;
            if (!IsFinite(headingDegrees) || !IsFinite(velocity.x) ||
                !IsFinite(velocity.y) || !IsFinite(velocity.z)) return;

            _hasReplicatedBodyMotion = true;
            _replicatedHeading = Mathf.Repeat(headingDegrees, 360f);
            _replicatedVelocity = velocity;
            _replicatedGrounded = grounded;
            _replicatedSkiing = skiing;
            _replicatedJetting = jetting;
        }

        /// <summary>
        /// Hands the body back to the local look path. Called when the presenter stops — despawn,
        /// teardown, or a proxy promoted to a locally driven avatar — for the same reason
        /// <see cref="ClearReplicatedAimPitch"/> exists: left latched, this avatar would refuse
        /// its own yaw input forever and animate from a dead player's last velocity.
        /// </summary>
        public void ClearReplicatedBodyMotion()
        {
            _hasReplicatedBodyMotion = false;
            _replicatedHeading = 0f;
            _replicatedVelocity = Vector3.zero;
            _replicatedGrounded = false;
            _replicatedSkiing = false;
            _replicatedJetting = false;
        }

        static bool IsFinite(float value) =>
            !float.IsNaN(value) && !float.IsInfinity(value);

        [SimField(SimFieldClass.Presentation)]
        Quaternion _visualTilt = Quaternion.identity;

        /// <summary>
        /// Cues the view toward the surface the motor is glued to. The rig's local frame is
        /// the ROOT's, so the glue normal is converted into root space first — otherwise
        /// the tilt would fight body yaw and read as a spin.
        ///
        /// <para>The damping itself lives in <see cref="GlueViewTilt"/>, under
        /// <c>Runtime/Presentation/</c>. This file is SIMULATION under the §C9 role table
        /// and may not read wall-clock time; a camera roll is frame-timed by nature, so
        /// the clock belongs on the presentation side of that boundary rather than being
        /// argued past it here.</para>
        ///
        /// <para>The first-person comfort cap lives in <see cref="GlueViewTilt"/>. The
        /// third-person chase camera owns a smaller independent bank in
        /// <see cref="CameraModeController"/>; the two modes never share accumulated state.</para>
        /// </summary>
        Quaternion UpdateGlueVisualTilt()
        {
            Vector3 up = motor != null && motor.GlueActive ? motor.GlueVisualUp : Vector3.up;
            _visualTilt = GlueViewTilt.Advance(
                _visualTilt, transform.InverseTransformDirection(up));
            return _visualTilt;
        }

        /// <summary>
        /// Applies validated input intent supplied by the authoritative networking adapter.
        /// No displacement, velocity, damage, or hit result crosses this boundary.
        /// </summary>
public void SetExternalInput(
            Vector2 move,
            bool space,
            bool ski,
            bool fire,
            float yawDegrees,
            float pitchDegrees)
        {
            _externalInput = true;
            // The authority's own command outranks any replicated echo. Clearing rather than
            // merely out-prioritising it keeps exactly one pitch source live at a time — and the
            // same for the body: an avatar the server is stepping from a validated command is not
            // a proxy, whatever a snapshot handed it a moment earlier.
            //
            // THE BODY DROPS ITS VALUES, NOT JUST ITS FLAG, and the asymmetry with the pitch line
            // above is deliberate. `AimPitchDegrees` tests `_externalInput` FIRST, so a latched
            // `_replicatedPitch` is unreachable. The body's accessors are raw
            // (`ReplicatedSkiing` and friends are the values themselves), so leaving them set
            // would let this avatar answer "skiing" while `HasReplicatedBodyMotion` — the gate
            // every consumer checks — says it is not wire-driven at all. Two properties
            // disagreeing about the same avatar is the trap this whole seam exists to remove.
            _hasReplicatedPitch = false;
            ClearReplicatedBodyMotion();
            _externalMove = Vector2.ClampMagnitude(move, 1f);
            _externalSpace = space;
            _externalSki = ski;
            _externalFire = fire;
            _externalYaw = Mathf.Repeat(yawDegrees, 360f);
            _externalPitch = Mathf.Clamp(pitchDegrees, -89f, 89f);

            // This method is called by SimCommandIngestSystem at the acceptance stage.
            // Apply intent immediately so movement substep 1 sees it in the same tick;
            // waiting for this MonoBehaviour's Update would add a frame of input delay.
            transform.rotation = Quaternion.Euler(0f, _externalYaw, 0f);
            if (cameraRig != null)
                cameraRig.localRotation = Quaternion.Euler(_externalPitch, 0f, 0f);
            if (motor != null)
            {
                motor.ExternalInput = true;
                motor.moveInput = _externalMove;
                motor.spaceHeld = _externalSpace;
                motor.skiHeld = _externalSki;
            }
            if (weapons != null) weapons.SetFireHeld(_externalFire);
        }

        /// <summary>
        /// Applies the four v13 ACTION EDGES the authoritative command applier derived. NEW AT
        /// v13, and it is deliberately the only new seam this bump opens on the avatar.
        ///
        /// <para>EDGES, NOT LEVELS, AND THAT ASYMMETRY WITH <see cref="SetExternalInput"/> IS THE
        /// POINT. Move/jet/ski/fire are continuous states the motor and the weapon re-read every
        /// tick, so the wire carries a level and the consumer holds it. Pack, grenade, mine and
        /// interact are one-shot ACTIONS whose consumers (<c>PackController.ToggleActive</c>,
        /// <c>WeaponController.ThrowGrenade</c> / <c>DropMine</c>,
        /// <c>InteractionProbe.TryInteract</c>) have no level to hold — calling them once per tick
        /// while a button is down would toggle a cloak sixty times a second. The wire still
        /// carries LEVELS (§C16); the edge is derived from consecutive applied levels by
        /// <c>ButtonEdges.Pressed</c> in <c>PlayerAvatarCommandApplier</c>, which is the one place
        /// that holds the previous level, and only the resulting press edges arrive here.</para>
        ///
        /// <para>It routes into the SAME four private handlers the local input path uses, so the
        /// in-vehicle guard and the null checks are shared rather than duplicated: a rule that
        /// held for a local player and not for a networked one is exactly the divergence
        /// server-authority exists to prevent.</para>
        /// </summary>
        public void ApplyExternalActionEdges(
            bool packPressed, bool grenadePressed, bool minePressed, bool interactPressed)
        {
            if (packPressed) OnPack();
            if (grenadePressed) OnGrenade();
            if (minePressed) OnMine();
            if (interactPressed) OnInteract();
        }

        public void ClearExternalInput()
        {
            _externalInput = false;
            _externalMove = Vector2.zero;
            _externalSpace = false;
            _externalSki = false;
            _externalFire = false;
            if (motor != null)
            {
                motor.ExternalInput = false;
                motor.moveInput = Vector2.zero;
                motor.spaceHeld = false;
                motor.skiHeld = false;
            }
            if (weapons != null) weapons.SetFireHeld(false);
        }


        void OnSpaceTapped() { if (!InVehicle) motor.TryJump(); }
        void OnInteract() { if (!InVehicle) interaction?.TryInteract(); }
        void OnSlotSelected(int slot) { if (!InVehicle && weapons != null) weapons.SelectSlot(slot); }
        void OnWeaponCycle(int dir) { if (!InVehicle && weapons != null) weapons.Cycle(dir); }
        void OnFirePressed() { if (!InVehicle && weapons != null) weapons.SetFireHeld(true); }
        void OnFireReleased() { if (weapons != null) weapons.SetFireHeld(false); }
        void OnGrenade() { if (!InVehicle && weapons != null) weapons.ThrowGrenade(); }
        void OnMine() { if (!InVehicle && weapons != null) weapons.DropMine(); }
        void OnPack() { if (!InVehicle && packs != null) packs.ToggleActive(); }

        /// <summary>Applies a loadout by loading SO assets from Resources by name.</summary>
        public void ApplyLoadout(Loadout loadout, bool refill = true)
        {
            CurrentLoadout = loadout.Clone();

            var armorDef = Resources.Load<ArmorDefinition>(TarsiegePaths.ArmorDir + loadout.armor);
            if (armorDef != null) motor.ApplyArmor(armorDef);

            if (weapons != null)
            {
                var defs = new List<WeaponDefinition>();
                foreach (var name in loadout.weapons)
                {
                    if (armorDef != null && !armorDef.AllowsWeapon(name)) continue;
                    var def = Resources.Load<WeaponDefinition>(TarsiegePaths.WeaponDir + name);
                    if (def != null) defs.Add(def);
                }
                int slots = armorDef != null ? armorDef.weaponSlots : 4;
                if (defs.Count > slots) defs.RemoveRange(slots, defs.Count - slots);
                weapons.SetLoadout(defs);
            }

            if (packs != null)
            {
                var packDef = string.IsNullOrEmpty(loadout.pack)
                    ? null
                    : Resources.Load<PackDefinition>(TarsiegePaths.PackDir + loadout.pack);
                packs.Equip(packDef);
            }

            if (ammo != null)
            {
                ammo.SetCarriedCounts(loadout.grenades, loadout.mines);
                if (refill) ammo.RestockFull();
            }

            if (refill)
            {
                if (health != null) health.SetHealth(health.maxHealth);
                if (energy != null) energy.SetFull();
            }

            var cosmetics = GetComponent<SpinfusorCosmeticController>();
            if (cosmetics == null) cosmetics = gameObject.AddComponent<SpinfusorCosmeticController>();
            cosmetics.Apply(CurrentLoadout);
            GetComponent<ViewmodelController>()?.RefreshViewmodel();
        }

        /// <summary>
        /// Equips a weapon earned from a world drop without making it available at an
        /// inventory station. A free armor slot is filled first; otherwise the currently
        /// held slot is replaced. The runtime loadout mirror is updated so later systems
        /// see the weapon, but station filtering remains the authority for station stock.
        /// </summary>
        public bool TryEquipDroppedWeapon(string weaponName, out string equippedDisplayName,
            out string replacedDisplayName)
        {
            equippedDisplayName = string.Empty;
            replacedDisplayName = string.Empty;
            if (weapons == null || string.IsNullOrEmpty(weaponName)) return false;

            WeaponDefinition dropped = Resources.Load<WeaponDefinition>(
                TarsiegePaths.WeaponDir + weaponName);
            if (dropped == null) return false;

            ArmorDefinition armorDef = Resources.Load<ArmorDefinition>(
                TarsiegePaths.ArmorDir + CurrentLoadout.armor);
            if (armorDef != null && !armorDef.AllowsWeapon(dropped.name)) return false;

            var defs = new List<WeaponDefinition>();
            foreach (WeaponDefinition existing in weapons.Slots)
            {
                if (existing == null) continue;
                if (existing.name == dropped.name) return false;
                defs.Add(existing);
            }

            int capacity = armorDef != null ? armorDef.weaponSlots : 4;
            int selectedSlot;
            if (defs.Count < capacity)
            {
                defs.Add(dropped);
                selectedSlot = defs.Count - 1;
            }
            else if (defs.Count > 0)
            {
                selectedSlot = Mathf.Clamp(weapons.CurrentSlot, 0, defs.Count - 1);
                replacedDisplayName = string.IsNullOrEmpty(defs[selectedSlot].displayName)
                    ? defs[selectedSlot].name
                    : defs[selectedSlot].displayName;
                defs[selectedSlot] = dropped;
            }
            else
            {
                defs.Add(dropped);
                selectedSlot = 0;
            }

            weapons.SetLoadout(defs);
            if (selectedSlot > 0) weapons.SelectSlot(selectedSlot);

            CurrentLoadout.weapons.Clear();
            foreach (WeaponDefinition def in defs) CurrentLoadout.weapons.Add(def.name);
            if (ammo != null) ammo.RestockFull();

            equippedDisplayName = string.IsNullOrEmpty(dropped.displayName)
                ? dropped.name
                : dropped.displayName;
            return true;
        }

        /// <summary>
        /// Applies a team to every component on this avatar that carries one.
        ///
        /// Team is currently duplicated across the avatar, health, targetable entity and
        /// weapon controller (BOT_PLAN.md T1.4 catalogues the full set). Unifying that
        /// behind an authority-owned roster is T1.4 work, gated on A2 — this is not that.
        /// It is the one seam that makes the duplication *consistent*, so that spawning as
        /// Beta produces an avatar hostile turrets shoot at and flags respond to, instead
        /// of one wearing three different teams.
        ///
        /// <see cref="WeaponController.Initialize"/> is called rather than written through,
        /// because it caches the team in <c>Awake</c> from <c>Health</c> — by the time a
        /// spawner holds this reference, that read has already happened. Its other
        /// arguments are null-tolerant by design, which is what makes it usable as a
        /// team-only update. BOT_PLAN.md T1.4 names it as the existing seam; this uses it
        /// rather than adding a competing one.
        /// </summary>
        public void SetTeam(Team value)
        {
            team = value;
            if (health != null) health.team = value;
            if (targetable != null) targetable.team = value;
            if (weapons != null) weapons.Initialize(null, value, null, null, null);
        }

        /// <summary>Vehicle seat handoff: hide + freeze the avatar while seated.</summary>
        public void DisableForSeat()
        {
            InVehicle = true;
            motor.enabled = false;
            GetComponent<CharacterController>().enabled = false;
            foreach (var r in GetComponentsInChildren<Renderer>()) r.enabled = false;
            foreach (var c in GetComponentsInChildren<Collider>()) c.enabled = false;
            if (weapons != null) weapons.SetFireHeld(false);
        }

        /// <summary>
        /// Enters a visible, movable passenger tether. Gameplay actions remain disabled
        /// through InVehicle, but locomotion, collision, animation, and the player camera
        /// stay live.
        /// </summary>
        public void EnableTetheredSeat(Vector3 position, Vector3 velocity)
        {
            InVehicle = true;
            var controller = GetComponent<CharacterController>();
            if (controller != null) controller.enabled = true;
            if (motor != null)
            {
                motor.enabled = true;
                motor.spaceHeld = false;
                motor.Teleport(position, velocity, true);
            }
            if (weapons != null) weapons.SetFireHeld(false);
        }

        /// <summary>
        /// Releases a movable tether without the renderer/collider reset needed by a
        /// hidden conventional seat. This preserves the player's current camera-mode
        /// visibility and immediately hands Space back to the jet.
        /// </summary>
        public void ReleaseTetheredSeat(Vector3 position, Vector3 velocity)
        {
            InVehicle = false;
            CurrentSeat = null;
            if (motor != null)
            {
                motor.enabled = true;
                motor.Teleport(position, velocity);
            }
        }

        public void EnableAfterSeat(Vector3 position, Vector3 velocity)
        {
            InVehicle = false;
            CurrentSeat = null;
            foreach (var c in GetComponentsInChildren<Collider>()) c.enabled = true;
            foreach (var r in GetComponentsInChildren<Renderer>()) r.enabled = true;
            var controller = GetComponent<CharacterController>();
            if (controller != null) controller.enabled = true;
            if (motor != null)
            {
                motor.enabled = true;
                motor.Teleport(position, velocity);
            }
        }

        public void MarkFired()
        {
            if (targetable != null) targetable.MarkFiredForLegacyPresentation();
        }
    }
}
