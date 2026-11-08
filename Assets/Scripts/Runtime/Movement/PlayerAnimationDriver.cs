using UnityEngine;

namespace Tarsiege
{
    /// <summary>Where a frame's locomotion facts come from. See
    /// <see cref="PlayerAnimationDriver.ResolveLocomotionSource"/>.</summary>
    public enum LocomotionSource : byte
    {
        /// <summary>No motor and nothing replicated: there is nothing to animate from.</summary>
        None = 0,

        /// <summary>This peer's own <c>PlayerMotor</c> — the only source that ever existed.</summary>
        LocalMotor = 1,

        /// <summary>
        /// The authoritative snapshot stream, via <c>PlayerAvatar.SetReplicatedBodyMotion</c>.
        /// A remote proxy, whose motor this peer deliberately does not step.
        /// </summary>
        ReplicatedBody = 2
    }

    /// <summary>
    /// Feeds the 1P arms and 3P body Animators (built by CharacterForge) from locomotion
    /// state, and layers a procedural ski/jet lean onto the 3P spine in LateUpdate (after
    /// the Animator writes the pose). Degrades gracefully: with no character rigs present
    /// (fetch failed -> capsule body) every path no-ops.
    ///
    /// <para>TWO SOURCES, ONE DRIVER (see <see cref="ResolveLocomotionSource"/>). A peer that
    /// steps this avatar's <c>PlayerMotor</c> reads the motor. A REMOTE PROXY has no stepped
    /// motor — the networking layer disables it — and reads the authoritative snapshot instead,
    /// through <c>PlayerAvatar.SetReplicatedBodyMotion</c>. Reading the disabled motor anyway is
    /// what made every other player on the server animate from spawn-time state.</para>
    ///
    /// 3P params: VelX, VelZ, Grounded, Jetting, Skiing, SkiSpeed01,
    /// AimPitch01, Shoot, Reload, Die.
    /// 1P params: Speed, Grounded, Shoot, Reload, Equip.
    /// Skiing owns a dedicated low/high-speed crouch blend, with lean layered on top.
    /// </summary>
    public class PlayerAnimationDriver : MonoBehaviour
    {
        [Tooltip("3P body animator. Auto-resolved from children when left empty.")]
        public Animator thirdPersonAnimator;
        [Tooltip("1P arms animator (under CameraRig). Auto-resolved when left empty.")]
        public Animator firstPersonAnimator;

        [Header("Procedural lean")]
        public float maxSkiPitchDegrees = 18f;
        public float maxCarveRollDegrees = 12f;
        public float jetBackLeanDegrees = 10f;
        public float leanDamping = 8f;

        [Header("Flying pose")]
        [Tooltip("Degrees of extra extension applied to the lower legs while jetting.")]
        public float flyLegExtensionDegrees = 9f;
        [Tooltip("Makes one flying leg more extended than the other.")]
        public float flyLegAsymmetryDegrees = 4f;
        [Tooltip("Small roll sway layered over the existing fly animation.")]
        public float flySwayDegrees = 1.5f;
        public float flySwayFrequency = 1.6f;

        static readonly int HashVelX = Animator.StringToHash("VelX");
        static readonly int HashVelZ = Animator.StringToHash("VelZ");
        static readonly int HashGrounded = Animator.StringToHash("Grounded");
        static readonly int HashJetting = Animator.StringToHash("Jetting");
        static readonly int HashSkiing = Animator.StringToHash("Skiing");
        static readonly int HashSkiSpeed = Animator.StringToHash("SkiSpeed01");
        static readonly int HashAimPitch = Animator.StringToHash("AimPitch01");
        static readonly int HashSpeed = Animator.StringToHash("Speed");
        static readonly int HashShoot = Animator.StringToHash("Shoot");
        static readonly int HashReload = Animator.StringToHash("Reload");
        static readonly int HashEquip = Animator.StringToHash("Equip");
        static readonly int HashDie = Animator.StringToHash("Die");

        PlayerAvatar _avatar;
        PlayerMotor _motor;
        GroundProbe _probe;
        Transform _spine;
        Transform _leftLowerLeg;
        Transform _rightLowerLeg;
        Transform _weaponSocket;

        float _lastFiredSeen = -999f;
        float _leanPitch;
        float _leanRoll;
        Vector3 _prevHorizontalVel;
        bool _jetting;
        int _pendingWeaponTrigger;
        int _pendingFirstPersonTrigger;
        bool _resolved;

        void Awake()
        {
            _avatar = GetComponent<PlayerAvatar>();
            _motor = GetComponent<PlayerMotor>();
            _probe = GetComponent<GroundProbe>();
        }

        bool _subscribed;

        void OnEnable() => TrySubscribe();

        void OnDisable()
        {
            if (!_subscribed) return;
            _subscribed = false;
            if (_avatar != null && _avatar.health != null)
            {
                _avatar.health.Died -= OnDied;
                _avatar.health.Revived -= OnRevived;
            }
            if (_avatar != null && _avatar.weapons != null)
                _avatar.weapons.WeaponChanged -= OnWeaponChanged;
        }

        void Start()
        {
            TrySubscribe(); // PlayerAvatar wiring is complete by now
            ResolveAnimators();
        }

        void TrySubscribe()
        {
            if (_subscribed || _avatar == null) return;
            if (_avatar.health == null && _avatar.weapons == null) return;
            _subscribed = true;
            if (_avatar.health != null)
            {
                _avatar.health.Died += OnDied;
                _avatar.health.Revived += OnRevived;
            }
            if (_avatar.weapons != null)
                _avatar.weapons.WeaponChanged += OnWeaponChanged;
        }

        /// <summary>
        /// Finds child animators: the one under the camera rig is the 1P arms, any
        /// other is the 3P body. Callable again after visuals are (re)spawned.
        /// </summary>
        public void ResolveAnimators()
        {
            _resolved = true;
            Transform rig = _avatar != null ? _avatar.cameraRig : null;

            // Clear first — this used to be fill-only, so it could never actually
            // re-resolve and the armor-tier swap would keep driving the old body.
            thirdPersonAnimator = null;
            firstPersonAnimator = null;

            // Pass 1 prefers ACTIVE objects. ThirdPersonBody holds one TIER_* body per
            // armor class with exactly one active, and an inactive-inclusive sweep
            // would bind whichever sorts first rather than the one on screen. (The 1P
            // arms are only ever renderer-disabled, never deactivated, so they are
            // found here too.) Pass 2 keeps the old behaviour as a fallback for a body
            // that is off for an unrelated reason, e.g. while seated in a vehicle.
            Bind(rig, true);
            if (thirdPersonAnimator == null || firstPersonAnimator == null) Bind(rig, false);

            _spine = null;
            _leftLowerLeg = null;
            _rightLowerLeg = null;
            _weaponSocket = null;
            if (thirdPersonAnimator != null && thirdPersonAnimator.isHuman)
            {
                _spine = thirdPersonAnimator.GetBoneTransform(HumanBodyBones.Spine);
                _leftLowerLeg = thirdPersonAnimator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
                _rightLowerLeg = thirdPersonAnimator.GetBoneTransform(HumanBodyBones.RightLowerLeg);
                foreach (var t in thirdPersonAnimator.GetComponentsInChildren<Transform>(true))
                    if (t.name == "WeaponSocket_R") { _weaponSocket = t; break; }
            }
        }

        /// <summary>One resolve pass; null-fill semantics are preserved within a pass.</summary>
        void Bind(Transform rig, bool activeOnly)
        {
            foreach (var anim in GetComponentsInChildren<Animator>(true))
            {
                // Only the character's own humanoid Animators are candidates: every
                // weapon viewmodel under the sockets is a model prefab and brings its
                // own generic, avatar-less Animator along.
                if (anim.avatar == null || !anim.avatar.isHuman) continue;
                if (activeOnly && !anim.gameObject.activeInHierarchy) continue;

                bool underRig = rig != null && anim.transform.IsChildOf(rig);
                if (underRig)
                {
                    if (firstPersonAnimator == null) firstPersonAnimator = anim;
                }
                else if (thirdPersonAnimator == null)
                {
                    thirdPersonAnimator = anim;
                }
            }
        }

        /// <summary>
        /// WHICH SET OF LOCOMOTION FACTS THIS FRAME USES. Pure, so the rule is provable without a
        /// session — and it is the whole of the remote-animation defect.
        ///
        /// <para><b>A peer that STEPS the motor holds the truth</b> and outranks the wire, exactly
        /// as <c>ReplicatedWeaponFireCue.ResolveAimSource</c> lets a locally authored aim outrank
        /// a replicated one. The two can never both be live in a correct composition —
        /// <c>PlayerAvatar.SetReplicatedBodyMotion</c> refuses the authority and
        /// <c>NetworkPlayerOwnership.PublishRemoteBaselineSample</c> refuses the predicting owner —
        /// so this arm is a stated precedence, not a routine choice.</para>
        ///
        /// <para><b>The proxy arm is the fix.</b> A remote proxy has a <c>PlayerMotor</c> component
        /// that is switched OFF (<c>_motor.enabled = simulatesMovement</c>), and a disabled motor
        /// still answers every property — with its spawn-time values, forever. That is what shipped:
        /// remote players animated at zero velocity, never grounded, never skiing, never jetting,
        /// while their interpolated bodies slid past at 60 m/s.</para>
        ///
        /// <para><b>The last arm preserves the pre-change behaviour deliberately.</b> A motor that
        /// is present but not being stepped, with no replicated body either — a seated avatar, a
        /// proxy that has not yet received a baseline — still reads from that motor. It is stale,
        /// and it is exactly as stale as it was before this seam existed; inventing a different
        /// degradation for it here would be an unrelated change hiding inside a fix.</para>
        /// </summary>
        public static LocomotionSource ResolveLocomotionSource(
            bool hasMotor, bool motorIsSteppedLocally, bool bodyMotionIsReplicated)
        {
            if (hasMotor && motorIsSteppedLocally) return LocomotionSource.LocalMotor;
            if (bodyMotionIsReplicated) return LocomotionSource.ReplicatedBody;
            return hasMotor ? LocomotionSource.LocalMotor : LocomotionSource.None;
        }

        LocomotionSource CurrentLocomotionSource() =>
            ResolveLocomotionSource(
                _motor != null,
                _motor != null && _motor.isActiveAndEnabled,
                _avatar != null && _avatar.HasReplicatedBodyMotion);

        void Update()
        {
            if (!_resolved) ResolveAnimators();
            LocomotionSource source = CurrentLocomotionSource();
            if (source == LocomotionSource.None ||
                (_avatar != null && _avatar.VehicleCameraActive))
            {
                // Nothing is driving this body: drop the flying pose rather than leaving the last
                // one latched into LateUpdate.
                _jetting = false;
                return;
            }

            bool replicated = source == LocomotionSource.ReplicatedBody;
            Vector3 v = replicated ? _avatar.ReplicatedVelocity : _motor.Velocity;
            Vector3 horizontal = new Vector3(v.x, 0f, v.z);
            bool grounded = replicated ? _avatar.ReplicatedGrounded : _motor.Grounded;
            bool skiing = replicated ? _avatar.ReplicatedSkiing : _motor.Skiing;
            bool jetting = replicated ? _avatar.ReplicatedJetting : _motor.Jetting;

            // Latched for LateUpdate, which poses the flying legs and the spine sway AFTER the
            // Animator has written the frame. It used to re-read _motor.Jetting there, which on a
            // proxy is the same dead component this method just stopped trusting.
            _jetting = jetting;

            if (thirdPersonAnimator != null && thirdPersonAnimator.isActiveAndEnabled)
            {
                // Body-relative, and it only became body-relative for a proxy in this same
                // change: PlayerAvatar.Update used to re-pin the root to its frozen spawn yaw
                // every Update, so this InverseTransformDirection ran against a heading the
                // player had left minutes ago and the strafe blend was nonsense.
                Vector3 local = transform.InverseTransformDirection(horizontal);
                thirdPersonAnimator.SetFloat(HashVelX, Mathf.Clamp(local.x, -10f, 10f));
                thirdPersonAnimator.SetFloat(HashVelZ, Mathf.Clamp(local.z, -10f, 10f));
                thirdPersonAnimator.SetBool(HashGrounded, grounded);
                thirdPersonAnimator.SetBool(HashJetting, jetting);
                thirdPersonAnimator.SetBool(HashSkiing, skiing);
                thirdPersonAnimator.SetFloat(
                    HashSkiSpeed, Mathf.Clamp01(horizontal.magnitude / 40f));
                thirdPersonAnimator.SetFloat(HashAimPitch, AimPitch01());
            }

            if (firstPersonAnimator != null && firstPersonAnimator.isActiveAndEnabled)
            {
                firstPersonAnimator.SetFloat(HashSpeed, horizontal.magnitude);
                firstPersonAnimator.SetBool(HashGrounded, grounded);
                if (_pendingFirstPersonTrigger != 0 &&
                    HasParameter(firstPersonAnimator, _pendingFirstPersonTrigger))
                {
                    firstPersonAnimator.SetTrigger(_pendingFirstPersonTrigger);
                    _pendingFirstPersonTrigger = 0;
                }
            }
            DriveWeaponAnimators(horizontal.magnitude, grounded);
            if (_pendingWeaponTrigger != 0 && TriggerWeaponAnimators(_pendingWeaponTrigger))
                _pendingWeaponTrigger = 0;

            // Fire detection without touching WeaponController: PlayerAvatar.MarkFired
            // stamps TargetableEntity.LastFiredTime on every shot.
            var targetable = _avatar != null ? _avatar.targetable : null;
            if (targetable != null && targetable.LastFiredTime > _lastFiredSeen)
            {
                _lastFiredSeen = targetable.LastFiredTime;
                SetTriggerBoth(HashShoot);
            }

            UpdateLeanTargets(v, skiing, jetting, replicated, Time.deltaTime);
        }

        void LateUpdate()
        {
            // Additive spine lean AFTER the Animator has written the pose.
            if (_spine != null)
            {
                float flySway = _jetting
                    ? Mathf.Sin(Time.time * Mathf.PI * 2f * flySwayFrequency) * flySwayDegrees
                    : 0f;
                if (Mathf.Abs(_leanPitch) >= 0.01f || Mathf.Abs(_leanRoll) >= 0.01f ||
                    Mathf.Abs(flySway) >= 0.01f)
                    _spine.localRotation = _spine.localRotation *
                                           Quaternion.Euler(_leanPitch, 0f, _leanRoll + flySway);
            }

            ApplyFlyingLegPose();

            // ...then point the 3P weapon down the aim vector. Must come after both the
            // Animator and the lean above, since either can move the hand it hangs off.
            AimWeaponSocket();
        }

        void ApplyFlyingLegPose()
        {
            if (!_jetting) return;

            // The imported fly clip tucks both knees symmetrically. Extending the
            // lower legs after Mecanim keeps the original pose while making the
            // flight silhouette longer and slightly asymmetric.
            if (_leftLowerLeg != null)
                _leftLowerLeg.localRotation *= Quaternion.Euler(
                    -flyLegExtensionDegrees - flyLegAsymmetryDegrees, 0f, 0f);
            if (_rightLowerLeg != null)
                _rightLowerLeg.localRotation *= Quaternion.Euler(
                    -flyLegExtensionDegrees + flyLegAsymmetryDegrees, 0f, 0f);
        }

        /// <summary>
        /// Locks the 3P weapon's ROTATION to where the player is actually aiming, every
        /// frame, after the Animator has posed the arm. Position still comes from the
        /// hand it is parented to, so the weapon stays in the grip.
        ///
        /// This deliberately replaces the obvious approach — bake a hand-relative
        /// rotation once at forge time — because that cannot be made correct. The right
        /// arm is driven by AC_Terraformer_3P's "Aim" layer: an override layer, masked
        /// to the upper body, whose normalized time is driven live from camera pitch via
        /// AimPitch01. The hand's orientation is therefore a function of where the player
        /// is looking at that instant, and no pose sampled in the editor reproduces it —
        /// sampling the base locomotion clip lands the weapon ~76 deg out, sampling the
        /// aim sweep at its midpoint still misses because the live normalized time is
        /// wherever the camera happens to be pointing. Reading the aim vector directly is
        /// exact by construction, survives any reanimation, retarget or rig swap, and has
        /// the gameplay property we want anyway: what the 3P weapon points at is what the
        /// crosshair points at.
        /// </summary>
        void AimWeaponSocket()
        {
            if (_weaponSocket == null) return;
            Transform rig = _avatar != null ? _avatar.cameraRig : null;
            if (rig == null) return;

            Vector3 aim = rig.forward;
            if (aim.sqrMagnitude < 1e-6f) return;
            _weaponSocket.rotation = Quaternion.LookRotation(aim, Vector3.up);
        }

        /// <summary>Camera pitch mapped to 0 (aim down) .. 1 (aim up).</summary>
        float AimPitch01()
        {
            Transform rig = _avatar != null ? _avatar.cameraRig : null;
            if (rig == null) return 0.5f;
            float pitch = rig.localEulerAngles.x;           // + looks down in this rig
            if (pitch > 180f) pitch -= 360f;                // -> [-180, 180]
            return Mathf.Clamp01((90f - pitch) / 180f);
        }

        /// <summary>
        /// The downhill term for a body whose GROUND is not knowable here.
        ///
        /// <para><b>Why a proxy needs its own answer.</b> <c>GroundProbe.Probe</c> is called by
        /// <c>PlayerMotor.Tick</c> and by nothing else, so on a remote proxy — whose motor this
        /// peer never steps — the probe's <c>Grounded</c> and smoothed normal keep their spawn
        /// values for the life of the avatar. The local branch's slope reading is therefore not
        /// merely stale for a proxy; it never existed. Nothing replicates a ground normal, and
        /// nothing should: it is a per-frame geometric query, not state.</para>
        ///
        /// <para><b>What is derived, and from what.</b> Vertical speed over horizontal speed is
        /// the tangent of the path's descent angle, and it comes straight out of the replicated
        /// velocity — a measured quantity, not a guess. Descending gives a forward lean that grows
        /// with the slope, a flat run-out gives none, and climbing leans back, which is the same
        /// three-way behaviour the local dot produces. It UNDERSTATES the local reading (a
        /// straight 30° descent yields 0.58 where the ground-normal dot yields ~1.0), and
        /// understating is the right direction to be wrong in: the alternative — assuming a proxy
        /// travelling fast is descending — would slam every remote skier into a full downhill lean
        /// on flat ground.</para>
        /// </summary>
        public static float ReplicatedDownhillTerm(Vector3 velocity)
        {
            float horizontalSpeed = new Vector3(velocity.x, 0f, velocity.z).magnitude;
            if (horizontalSpeed < 0.01f) return 0f;
            return Mathf.Clamp(-velocity.y / horizontalSpeed, -1f, 1f);
        }

        void UpdateLeanTargets(
            Vector3 velocity, bool skiing, bool jetting, bool replicated, float dt)
        {
            Vector3 horizontalVel = new Vector3(velocity.x, 0f, velocity.z);
            float targetPitch = 0f;
            float targetRoll = 0f;

            if (skiing && horizontalVel.sqrMagnitude > 1f)
            {
                // Lean downhill: how much of our motion runs down the slope.
                float downhillDot = 0f;
                if (replicated)
                {
                    downhillDot = ReplicatedDownhillTerm(velocity);
                }
                else if (_probe != null && _probe.Grounded)
                {
                    // Lean is presentation, so it takes the temporally smoothed normal —
                    // physics reads GroundProbe.Normal, which is spatial and unlagged.
                    Vector3 n = _probe.VisualNormal;
                    Vector3 downhill = new Vector3(n.x, 0f, n.z);
                    if (downhill.sqrMagnitude > 0.0001f)
                        downhillDot = Vector3.Dot(horizontalVel.normalized, downhill.normalized);
                }
                float speedFactor = Mathf.Clamp01(horizontalVel.magnitude / 30f);
                targetPitch = maxSkiPitchDegrees * speedFactor * Mathf.Clamp(downhillDot, -0.5f, 1f);

                // Carve roll from lateral acceleration.
                if (dt > 0.0001f)
                {
                    Vector3 accel = (horizontalVel - _prevHorizontalVel) / dt;
                    float lateral = Vector3.Dot(accel, transform.right);
                    targetRoll = Mathf.Clamp(lateral * 0.8f, -maxCarveRollDegrees, maxCarveRollDegrees);
                }
            }

            if (jetting)
                targetPitch -= jetBackLeanDegrees;

            float k = MathsUtil.ExpDamp(leanDamping, dt);
            _leanPitch = Mathf.Lerp(_leanPitch, targetPitch, k);
            _leanRoll = Mathf.Lerp(_leanRoll, targetRoll, k);
            _prevHorizontalVel = horizontalVel;
        }

        void OnWeaponChanged(WeaponDefinition def)
        {
            if (def == null) return;

            // Equip/switch is its own semantic event in 1P even though the source pack
            // supplies one shared ready/reload motion. Keeping a distinct trigger lets
            // a dedicated draw clip replace it later without changing gameplay code.
            if (firstPersonAnimator != null && firstPersonAnimator.isActiveAndEnabled &&
                HasParameter(firstPersonAnimator, HashEquip))
                firstPersonAnimator.SetTrigger(HashEquip);
            else
                _pendingFirstPersonTrigger = HashEquip;

            // Third person does not yet have a dedicated draw clip.
            if (thirdPersonAnimator != null && thirdPersonAnimator.isActiveAndEnabled)
                thirdPersonAnimator.SetTrigger(HashReload);

            _pendingWeaponTrigger = HashEquip;
            if (TriggerWeaponAnimators(HashEquip)) _pendingWeaponTrigger = 0;
        }

        /// <summary>Public hook for the future magazine/ammo reload mechanic.</summary>
        public void PlayReloadAnimation() => SetTriggerBoth(HashReload);

        /// <summary>Immediate presentation hook; gameplay fire detection uses the same path.</summary>
        public void PlayFireAnimation() => SetTriggerBoth(HashShoot);

        /// <summary>Public hook for scripted equips that do not change weapon slots.</summary>
        public void PlayEquipAnimation() => OnWeaponChanged(
            _avatar != null && _avatar.weapons != null
                ? _avatar.weapons.Current
                : null);

        void OnDied(Health h, DamageInfo info)
        {
            if (thirdPersonAnimator != null && thirdPersonAnimator.isActiveAndEnabled)
                thirdPersonAnimator.SetTrigger(HashDie);
        }

        void OnRevived(Health h)
        {
            if (thirdPersonAnimator != null && thirdPersonAnimator.isActiveAndEnabled)
            {
                thirdPersonAnimator.ResetTrigger(HashDie);
                thirdPersonAnimator.Play("Locomotion", 0, 0f);
            }
        }

        void SetTriggerBoth(int hash)
        {
            if (thirdPersonAnimator != null && thirdPersonAnimator.isActiveAndEnabled)
                thirdPersonAnimator.SetTrigger(hash);
            if (firstPersonAnimator != null && firstPersonAnimator.isActiveAndEnabled)
                firstPersonAnimator.SetTrigger(hash);
            _pendingWeaponTrigger = hash;
            if (TriggerWeaponAnimators(hash))
                _pendingWeaponTrigger = 0;
        }

        /// <summary>
        /// FPSSample splits character/arms and weapon motion into synchronized
        /// humanoid + generic clips. CharacterForge gives only compatible
        /// Terraformer weapon models one of these controllers; procedural and sniper
        /// viewmodels remain untouched.
        /// </summary>
        void DriveWeaponAnimators(float speed, bool grounded)
        {
            foreach (var anim in GetComponentsInChildren<Animator>(true))
            {
                if (!anim.isActiveAndEnabled || !anim.isInitialized) continue;
                if (!IsWeaponAnimator(anim, "_1P")) continue;
                if (HasParameter(anim, HashSpeed)) anim.SetFloat(HashSpeed, speed);
                if (HasParameter(anim, HashGrounded)) anim.SetBool(HashGrounded, grounded);
            }
        }

        bool TriggerWeaponAnimators(int hash)
        {
            bool triggered = false;
            foreach (var anim in GetComponentsInChildren<Animator>(true))
            {
                if (!anim.isActiveAndEnabled || !anim.isInitialized) continue;
                if (IsWeaponAnimator(anim, null) && HasParameter(anim, hash))
                {
                    anim.SetTrigger(hash);
                    triggered = true;
                }
            }
            return triggered;
        }

        static bool IsWeaponAnimator(Animator anim, string controllerSuffix)
        {
            if (anim == null || anim.runtimeAnimatorController == null) return false;
            string n = anim.runtimeAnimatorController.name;
            if (!n.StartsWith("AC_Terraformer_Weapon_")) return false;
            return controllerSuffix == null || n.EndsWith(controllerSuffix);
        }

        static bool HasParameter(Animator anim, int hash)
        {
            foreach (var p in anim.parameters)
                if (p.nameHash == hash) return true;
            return false;
        }
    }
}
