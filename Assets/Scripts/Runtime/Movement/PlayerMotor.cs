using System;
using UnityEngine;
using Tarsiege.Simulation;
using Tarsiege.SimulationUnity;


namespace Tarsiege
{
    /// <summary>
    /// Tribes-style movement: kinematic CharacterController with fully manual velocity
    /// integration. Skiing = frictionless slope projection plus a lossless carve (rotate
    /// momentum, don't add to it); jetpack = world-up thrust on the shared energy pool.
    /// This class owns `Velocity`; CharacterController.Move only applies it.
    ///
    /// Movement constants are ported from Firewolf's live Unity gameplay profile:
    /// 14 m/s walk, 40 m/s² jet acceleration, slope-shaped ski grip and lossless carving.
    ///
    /// Skiing is a SURFACE CONSTRAINT, not a per-frame guess. While attached, velocity is
    /// projected fully onto the tangent plane and the capsule is resolved back onto the
    /// ground every tick; you leave the ground only when a ballistic look-ahead says the
    /// terrain genuinely fell away faster than gravity could hold you. That is the Tribes
    /// rule — a crest launch is a physical event with a correct answer, and nothing else
    /// detaches you. The motor runs on a fixed accumulator so the constraint is fed a
    /// stable dt, and interpolates the transform for rendering.
    ///
    /// The loop is jet up -> dive down -> ski, and the three seams between those legs are
    /// where the feel lives: the apex (diveRampTime eases the commit), the landing
    /// (quality-gated redirect converts descent into speed instead of deleting it), and
    /// takeoff (jetDetachGrace). Ski is the free leg — it costs no energy and is where
    /// the pool refills for the next climb.
    ///
    /// Input semantics (split keys):
    ///   LeftShift held + grounded  = ski (skiHeld)
    ///   LeftShift held + airborne  = dive (an aerodynamic tuck: FREE, no fuel — it
    ///                                suppresses the jet so the legs can't fight over
    ///                                one energy pool, and steers onto the fall line)
    ///   Shift + Space while glued = surface thrust along the current tangent
    ///   Space held otherwise       = jet/flight (spaceHeld; grounded-jet gate below
    ///                                allows lift-off on flat/uphill only, so pure
    ///                                downhill skiing never spends energy)
    ///   Space tapped at standstill = small hop (TryJump)
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public class PlayerMotor : MonoBehaviour, IImpulseReceiver
    {
        [SimField(SimFieldClass.SimConfig)]

public ArmorDefinition armor;

        [Header("Tuning constants")]
        [SimField(SimFieldClass.SimConfig)]

public float gravity = 20f;
        [SimField(SimFieldClass.SimConfig)]

public float jumpSpeed = 8.3f;          // Tribes 1 light: JUMPIMPULSE 75 / mass 9
        [SimField(SimFieldClass.SimConfig)]

public float walkableAngle = 45f;
        [SimField(SimFieldClass.SimConfig)]

public float overspeedFriction = 3f;    // 1/s decel when running overspeed without ski
        [SimField(SimFieldClass.SimConfig)]

public float steepSlideFrictionMult = 3f;
        [SimField(SimFieldClass.SimConfig)]

public float verticalTerminal = 80f;
        [SimField(SimFieldClass.SimConfig)]

public float jetDetachGrace = 0.15f;    // s of grounded-physics suppression while jet-lifting
        [SimField(SimFieldClass.SimConfig)]

public float hopGrace = 0.25f;          // s of suppression after a tap-hop

        [Header("Simulation")]
        [Tooltip("Fixed simulation rate. Ground-following is a stiff constraint and a " +
                 "jittering dt jitters it; this also gives the deterministic tick that " +
                 "prediction/reconciliation needs.")]
        [SimField(SimFieldClass.SimConfig)]

public float tickRate = 120f;
        [Tooltip("Ceiling on catch-up ticks per frame, so a hitch can't spiral.")]
        [SimField(SimFieldClass.SimConfig)]

public int maxTicksPerFrame = 8;
        [Tooltip("Interpolate the root for rendering. Disable in authoritative/headless simulation.")]
        [SimField(SimFieldClass.Presentation)]

public bool enableRenderInterpolation = true;

        [Header("Surface attachment — the ski constraint")]
        [Tooltip("Seconds of look-ahead for the ballistic detach test. One tick is far " +
                 "too fine to measure against (sub-millimetre); this is the horizon over " +
                 "which the terrain has to outrun gravity before you launch.")]
        [SimField(SimFieldClass.SimConfig)]

public float detachLookahead = 0.08f;
        [Tooltip("Metres the ballistic path must clear the surface by, within the " +
                 "look-ahead, to count as a real crest launch.")]
        [SimField(SimFieldClass.SimConfig)]

public float detachClearance = 0.20f;
        [Tooltip("Seconds after a detach before re-attaching, so the boundary can't " +
                 "oscillate.")]
        [SimField(SimFieldClass.SimConfig)]

public float reattachLockout = 0.04f;
        [Tooltip("Largest gap the surface snap will close in one tick. Beyond this we " +
                 "are genuinely off a ledge, not drifting off the surface.")]
        [SimField(SimFieldClass.SimConfig)]

public float surfaceSnapMaxGap = 0.5f;
        [Tooltip("Drift past the capsule's natural resting gap before the snap does " +
                 "anything. Keeps the resting case a no-op instead of a wasted " +
                 "CharacterController sweep every tick.")]
        [SimField(SimFieldClass.SimConfig)]

public float surfaceSnapDeadband = 0.02f;
        [Tooltip("Largest downward correction (m) one tick's snap may apply. The " +
                 "detach test owns any gap growing faster than ~2.5 m/s, so while " +
                 "attached this never binds on tracking — it exists for the ENGAGE " +
                 "transition, where a walking capsule floats stepOffset high and the " +
                 "uncapped snap teleported the eye down 0.4 m in one tick (the 'bump " +
                 "when I press ski'). 0.05/tick settles that over ~65 ms instead.")]
        [SimField(SimFieldClass.SimConfig)]
        public float surfaceSnapMaxRate = 0.05f;

        // Ground cast span for the attached player's own position. Deliberately short
        // above: starting metres overhead lets a bridge deck or overhang win the cast and
        // be mistaken for the ground under our feet.
        const float NearCastUp = 1.5f;
        const float NearCastDown = 4f;

        [Header("Firewolf ski")]
        [SimField(SimFieldClass.SimConfig)]

public float skiGripSteep = 0.5f;
        [SimField(SimFieldClass.SimConfig)]

public float skiGripFlat = 8f;
        [SimField(SimFieldClass.SimConfig)]

public float skiGripCurve = 3f;
        [SimField(SimFieldClass.SimConfig)]

public float skiFloorSpeed = 40f;
        [SimField(SimFieldClass.SimConfig)]
        public float skiFloorWidth = 20f;
        [SimField(SimFieldClass.SimConfig)]
        public float skiGravResidual = 0.40f;
        [SimField(SimFieldClass.SimConfig)]
        public float skiGravResidualSteep = 0.95f;
        [SimField(SimFieldClass.SimConfig)]
        public float skiAccelScale = 0.95f;
        [SimField(SimFieldClass.SimConfig)]
        public float skiWishdirPush = 0.375f;
        [SimField(SimFieldClass.SimConfig)]
        public float skiCleanlineGripRelief = 0.22f;
        [SimField(SimFieldClass.SimConfig)]
        public float skiExitGrace = 0.85f;
        [SimField(SimFieldClass.SimConfig)]
        public float skiExitFriction = 1.25f;
        [SimField(SimFieldClass.SimConfig)]
        public float carveTurnRate = 6f;        // rad/s ceiling on heading change
        [SimField(SimFieldClass.SimConfig)]
        public float carveLatAccel = 85f;       // m/s² lateral budget — the faster you go, the wider you turn
        [SimField(SimFieldClass.SimConfig)]
        public float carvePumpGain = 12f;       // m/s² of speed generated by carving across a slope
        [SimField(SimFieldClass.SimConfig)]
        public float carveMinSpeed = 2f;        // below this, walk accel owns steering instead

        // Ski standstill deadlock fix (playtest 2026-08: "ski held below ~3 m/s on
        // flat = zero propulsion; flat base yards give a carrier no ski exit").
        // Below Release, held move input blends walk traction into the ski; at or
        // below Engage the blend is full. The 2.5→4 band IS the hysteresis: it is a
        // continuous ramp, not an on/off latch, so it cannot oscillate — and above
        // Release, skiing is bit-identical to before (skiing stays sacred).
        [Tooltip("Full walk-traction assist at or below this horizontal speed (m/s).")]
        [SimField(SimFieldClass.SimConfig)]
        public float skiLowSpeedAssistEngage = 2.5f;
        [Tooltip("No assist at or above this horizontal speed (m/s); ramp between.")]
        [SimField(SimFieldClass.SimConfig)]
        public float skiLowSpeedAssistRelease = 4f;

        // ------------------------------------------------------------------ ski glue
        //
        // EXPERIMENTAL, STRUCTURALLY PARALLEL — AND ON IN THE SHIPPED PREFAB.
        // PrefabForge.cs sets experimentalSkiGlue = true on the forged Player, so the
        // live motor IS the glue motor. The off-path argument below is still true of the
        // FLAG (and OffFlag_BitIdentity_Replay still measures it), but it is no longer a
        // statement about what players run. Ski-glue lets a skier
        // stick to an INTERIOR surface — a half-pipe wall, a tube's ceiling, the inside
        // of a loop — instead of being a creature that only ever runs along the top of
        // the world. It is reachable only through `experimentalSkiGlue && _glued`; every
        // existing line of the ski constraint (SnapToSurface, BallisticClearsSurface,
        // ApplyCarve, RotateHorizontalToward, the grip damps) is untouched, and with the
        // flag off the glue code is not merely inert, it is not entered at all. That is
        // a control-flow property, provable by diff and asserted by
        // SkiGlueTests.OffFlag_BitIdentity_Replay.
        //
        // Nothing here is protocol. v13 is frozen (A2-006), so these are Runtime-side
        // [SimField] tunables in the same class as PlayerMotor's other forty, and the
        // attachment latch is Runtime state that no message carries. Graduation — one
        // `Glued` flag bit — rides a future version bump, never alone.
        //
        // The capsule stays UPRIGHT (CharacterController.Move is kept; no manual sweep
        // rewrite). That is the one accepted limitation. A continuous 10 m quarter-pipe
        // still pinches the upright capsule; 11 m passes the deterministic transition
        // fixture, so authored interiors use ≥ 12 m with 14 m preferred for margin.
        [Header("Ski glue — EXPERIMENTAL (ON in the forged Player prefab)")]
        [Tooltip("Master switch for the parallel glue branch. OFF is bit-identical to " +
                 "the pre-glue motor. PrefabForge forges this ON.")]
        [SimField(SimFieldClass.SimConfig)]
        public bool experimentalSkiGlue;
        [Tooltip("Tangent speed (m/s) needed before an interior surface will grab you. " +
                 "Glue is a MOMENTUM move: walking into a wall must never stick.")]
        [SimField(SimFieldClass.SimConfig)]
        public float glueMinSpeed = 8f;
        [Tooltip("Speed (m/s) below which glue peels and ordinary physics resumes.")]
        [SimField(SimFieldClass.SimConfig)]
        public float glueDropSpeed = 5f;
        [Tooltip("Gravity multiplier while glued. 0 = 'gravity optional' — the surface " +
                 "owns you, and a wall ride costs only grip. Raise it for a heavier, " +
                 "fall-off-the-ceiling feel.")]
        [SimField(SimFieldClass.SimConfig)]
        public float glueGravityFactor;
        [Tooltip("Degrees/second cap on how fast the glue frame may rotate. THIS is the " +
                 "anti-flip: without it a single bad normal snaps you through 180° and " +
                 "takes your velocity with it.")]
        [SimField(SimFieldClass.SimConfig)]
        public float glueNormalTurnRate = 720f;
        [Tooltip("Seconds of velocity look-ahead for the curvature read. One tick is " +
                 "too fine to measure curvature against, exactly as detachLookahead is.")]
        [SimField(SimFieldClass.SimConfig)]
        public float glueLookahead = 0.06f;
        [Tooltip("Seconds the surface may go missing before glue peels. Covers seams " +
                 "between lofted panels, not a genuine hole.")]
        [SimField(SimFieldClass.SimConfig)]
        public float glueLostGrace = 0.08f;
        [Tooltip("Seconds after a peel before glue may re-grab, so a jump off a wall " +
                 "cannot be re-eaten by the wall it left.")]
        [SimField(SimFieldClass.SimConfig)]
        public float glueReattachLockout = 0.3f;
        [Tooltip("Largest gap (m) past the capsule's resting gap the glue snap will " +
                 "close. Beyond it we have genuinely left the surface — the convex-edge " +
                 "exit, which keeps the full velocity.")]
        [SimField(SimFieldClass.SimConfig)]
        public float glueSnapMaxGap = 0.5f;
        [Tooltip("0..1 share of the frame rotation applied to velocity as the surface " +
                 "curves. 1 = lossless pipe riding; below 1 bleeds speed into every turn.")]
        [SimField(SimFieldClass.SimConfig)]
        public float glueCarryover = 1f;
        [Tooltip("Speed (m/s) a glue boost strip adds along the ride direction.")]
        [SimField(SimFieldClass.SimConfig)]
        public float glueBoostSpeed = 12f;
        [Tooltip("Speed (m/s) beyond which a boost strip adds nothing — pads reward a " +
                 "clean line, they are not an unbounded accelerator stack.")]
        [SimField(SimFieldClass.SimConfig)]
        public float glueBoostCap = 85f;
        [Tooltip("Acceleration (m/s²) paid while Shift + Space is held on a glued " +
                 "surface. It drains the ordinary jet energy pool, but redirects the " +
                 "thrust along the ride tangent instead of peeling away from the wall.")]
        [SimField(SimFieldClass.SimConfig)]
        public float glueThrustAcceleration = 24f;
        [Tooltip("Maximum speed (m/s) that held surface thrust can build. Boost strips " +
                 "share the higher glueBoostCap and can still provide discrete kicks.")]
        [SimField(SimFieldClass.SimConfig)]
        public float glueThrustCap = 72f;

        [Header("Firewolf flight")]
        [SimField(SimFieldClass.SimConfig)]
        public float jetForwardAccel = 9f;
        [Tooltip("One-shot upward impulse (m/s) when jetting begins while skiing uphill. " +
                 "Pops the player off the slope so the jet feels responsive, not sluggish.")]
        [SimField(SimFieldClass.SimConfig)]
        public float jetUphillKick = 5f;
        [Tooltip("Ceiling on the along-wish horizontal speed the jet ITSELF will build " +
                 "— terrain and a good ski line may carry you far past it. Well under " +
                 "dragFreeSpeed (75), so the jet is a strong way to travel and never a " +
                 "better one than skiing.")]
        [SimField(SimFieldClass.SimConfig)]
        public float jetForwardSoftCap = 50f;   // glide-jet pass: was 46
        [Tooltip("Hard clamp on upward velocity while thrusting — THIS is what sets how " +
                 "high a full energy dump goes, not jetThrust. Thrust only sets how fast " +
                 "you reach this ceiling. At 14 m/s a full Light dump apexes ~45 m " +
                 "(was ~110 m at 30); altitude is meant to come from terrain and ski " +
                 "speed, with the jet carrying you across it.")]
        [SimField(SimFieldClass.SimConfig)]
        public float jetVerticalSoftCap = 14f;  // glide-jet pass: was 30
        [SimField(SimFieldClass.SimConfig)]
        public float airControlSpeed = 16f;
        [SimField(SimFieldClass.SimConfig)]
        public float airControlMultiplier = 2.25f;
        [SimField(SimFieldClass.SimConfig)]
        public float dragFreeSpeed = 75f;
        [SimField(SimFieldClass.SimConfig)]
        public float airDrag = 0.03f;

        [Header("Dive — the descent leg of jet-up / dive-down / ski")]
        [Tooltip("Gravity multiplier at full dive commit. Kills the dead airtime that " +
                 "makes ballistic arcs feel floaty.")]
        [SimField(SimFieldClass.SimConfig)]
        public float diveGravityMult = 2.5f;
        [Tooltip("Seconds to ramp the multiplier in. Stepping it at apex reads as a snap.")]
        [SimField(SimFieldClass.SimConfig)]
        public float diveRampTime = 0.15f;
        [SimField(SimFieldClass.SimConfig)]
        public float diveSteerRate = 6.5f;      // rad/s toward the fall line
        [Tooltip("How much the player's own aim can pull the dive off the fall line " +
                 "(0 = always commit straight down the hill, 1 = full player authority).")]
        [SimField(SimFieldClass.SimConfig)]
        public float diveTraverse = 0.5f;
        [SimField(SimFieldClass.SimConfig)]
        public float diveLookahead = 6f;        // m ahead to read the hill
        [SimField(SimFieldClass.SimConfig)]
        public float diveProbeUp = 5f;          // m above the sample point to start the ray
        [SimField(SimFieldClass.SimConfig)]
        public float diveProbeDown = 400f;      // m of ray — must reach ground from dive altitude

        [Header("Landing redirect")]
        [Tooltip("Fraction of into-surface speed converted to slope-tangent speed on a " +
                 "clean landing, instead of being deleted outright.")]
        [SimField(SimFieldClass.SimConfig)]
        public float landingRedirectEfficiency = 1.0f;
        [Tooltip("sin(entry angle) at which landing quality hits zero. 0.7 ≈ 45°: " +
                 "graze the slope and you keep your speed, belly-flop it and you don't.")]
        [SimField(SimFieldClass.SimConfig)]
        public float landingRedirectMaxSin = 0.7f;
        [SimField(SimFieldClass.SimConfig)]
        public float landingRedirectMinSpeed = 8f;
        [Tooltip("Minimum into-surface speed before any redirect is paid. Without this " +
                 "a micro-bounce — tiny impact, near-perfect entry angle, so quality ~1 — " +
                 "collects the full rate, which turns ground chatter into a speed ratchet " +
                 "and a free bunny-hop exploit.")]
        [SimField(SimFieldClass.SimConfig)]
        public float landingRedirectMinImpact = 3f;

        [Header("Ground pound — shockwave on heavy impact")]
        [Tooltip("Impact force (impact * mass) threshold to trigger a ground pound. " +
                 "Heavy (130 mass) clears this at ~20 m/s impact, Light (75) needs ~35.")]
        [SimField(SimFieldClass.SimConfig)]
        public float groundPoundForceThreshold = 2600f;
        [Tooltip("Max damage at the epicenter, scaled by how far above threshold.")]
        [SimField(SimFieldClass.SimConfig)]
        public float groundPoundMaxDamage = 80f;
        [Tooltip("Blast radius at full force.")]
        [SimField(SimFieldClass.SimConfig)]
        public float groundPoundMaxRadius = 12f;
        [Tooltip("Knockback impulse (N·s) at the epicenter.")]
        [SimField(SimFieldClass.SimConfig)]
        public float groundPoundImpulse = 600f;
        [Tooltip("Force value at which damage and radius reach their max.")]
        [SimField(SimFieldClass.SimConfig)]
        public float groundPoundForceCap = 6000f;

        [SimField(SimFieldClass.DerivedCache)]
        CharacterController _controller;
        [SimField(SimFieldClass.DerivedCache)]
        GroundProbe _probe;
        [SimField(SimFieldClass.DerivedCache)]
        EnergyPool _energy;
        [SimField(SimFieldClass.DerivedCache)]
        Health _health;
        [SimField(SimFieldClass.DerivedCache)]
        Transform _yawReference; // camera rig — defines wishDir frame

        [SimField(SimFieldClass.SimState)]
        Vector3 _velocity;
        [SimField(SimFieldClass.SimState)]
        bool _wasGrounded;
        [SimField(SimFieldClass.SimState)]
        bool _skiing;
        [SimField(SimFieldClass.SimState)]
        bool _jetting;
        [SimField(SimFieldClass.SimState)]
        bool _diving;
        [SimField(SimFieldClass.SimState)]
        float _diveRamp;          // 0..1 eased commit, so the apex doesn't snap
        [SimField(SimFieldClass.SimState)]
        float _groundExemptTimer; // > 0: treat as airborne even if the probe says grounded
        [SimField(SimFieldClass.SimState)]
        float _skiExitTimer;
        [SimField(SimFieldClass.SimState)]
        bool _attached;           // surface-constrained (see AttachmentPhase)
        [SimField(SimFieldClass.SimState)]
        float _reattachTimer;
        // Ski-glue runtime state. SimState because it is gameplay state that survives
        // ticks and decides physics — the same class as `_attached` and `_reattachTimer`
        // beside it. It is deliberately NOT in PlayerMovementState: that layout is frozen
        // at v13, so a restore RESETS glue rather than carrying it, which is stated
        // explicitly in RestoreSimulationState.
        [SimField(SimFieldClass.SimState)]
        bool _glued;
        [SimField(SimFieldClass.SimState)]
        Vector3 _glueNormal = Vector3.up;
        [SimField(SimFieldClass.Presentation)]
        Vector3 _glueSurfacePoint;
        [SimField(SimFieldClass.Presentation)]
        StableColliderId _glueSurfaceColliderId;

        [SimField(SimFieldClass.SimState)]
        float _glueLostTimer;
        [SimField(SimFieldClass.SimState)]
        float _glueLockoutTimer;
        // Interior-layer contacts observed during the PREVIOUS tick's Move, consumed and
        // cleared by UpdateGlueAttachment at the top of the next one. This is the
        // frontal-engage path: you ran into the wall, collide-and-slide already turned
        // your velocity along it, and the contact normal is the surface answer no cast
        // had to guess at.
        [SimField(SimFieldClass.TickScratch)]
        readonly Vector3[] _glueContactNormals = new Vector3[8];
        [SimField(SimFieldClass.TickScratch)]
        int _glueContactCount;
        [SimField(SimFieldClass.DerivedCache)]
        readonly SimQueryHit[] _glueQueryHits = new SimQueryHit[8];

        [SimField(SimFieldClass.DerivedCache)]
        float _appliedStepOffset = float.NaN; // native setter is not free; write on change
        [SimField(SimFieldClass.DerivedCache)]
        float _walkableCos = -2f;             // cos(walkableAngle), refreshed per tick
        // Fixed-step simulation + render interpolation.
        [SimField(SimFieldClass.Presentation)]
        double _accumulator;
        [SimField(SimFieldClass.SimState)]
        Vector3 _simPosition;     // authoritative position at the last tick boundary
        [SimField(SimFieldClass.SimState)]
        Vector3 _prevSimPosition; // position at the tick boundary before that
        [SimField(SimFieldClass.SimState)]
        long _simulationTickCount;
        [SimField(SimFieldClass.DerivedCache)]
        bool _simInitialized;
        [SimField(SimFieldClass.DerivedCache)]
        int _discardDeltaThroughFrame = -1;

        /// <summary>Authoritative position at the latest completed simulation tick.</summary>
        public Vector3 SimulationPosition => _simInitialized ? _simPosition : transform.position;

        /// <summary>Prevents the local relay from overwriting server-delivered input intent.</summary>
        [field: SimField(SimFieldClass.SimConfig)]
        public bool ExternalInput { get; set; }
        [SimField(SimFieldClass.DerivedCache)]
        bool _drivenExternally;

        /// <summary>True while the process-wide host owns this motor's tick boundaries.</summary>
        public bool DrivenExternally
        {
            get => _drivenExternally;
            set
            {
                if (_drivenExternally == value) return;
                _drivenExternally = value;
                _accumulator = 0d;
                if (!value) _discardDeltaThroughFrame = -1;
            }
        }

public long SimulationTickCount => _simulationTickCount;
        public Vector3 Velocity => _velocity;
        public float Speed => _velocity.magnitude;
        public bool Grounded => _probe != null && _probe.Grounded;
        public bool Skiing => _skiing;
        public bool Jetting => _jetting;
        public bool Diving => _diving;
        /// <summary>0..1 dive commit — visuals/audio can read the ramp, not just the flag.</summary>
        public float DiveRamp => _diveRamp;
        /// <summary>Quality of the most recent landing (0 = belly-flop, 1 = clean graze).</summary>
        [field: SimField(SimFieldClass.SimState)]
        public float LastLandingQuality { get; private set; }
        public float Mass => armor != null ? armor.mass : 100f;
        /// <summary>True while the ski constraint holds us to the surface.</summary>
        public bool Attached => _attached;
        /// <summary>True while the EXPERIMENTAL glue branch owns this body.</summary>
        public bool GlueActive => _glued;
        /// <summary>
        /// The surface up-axis presentation may tilt toward. Vector3.up whenever glue is
        /// not holding, so a consumer that reads it unconditionally sees the ordinary
        /// world up and composes to identity.
        /// </summary>
        public Vector3 GlueVisualUp => _glued ? _glueNormal : Vector3.up;
        /// <summary>Latest validated glue contact point for presentation only.</summary>
        public Vector3 GlueSurfacePoint => _glueSurfacePoint;
        /// <summary>Stable identity of the latest validated glue surface.</summary>
        public StableColliderId GlueSurfaceColliderId =>
            _glued ? _glueSurfaceColliderId : default;

        /// <summary>
        /// Velocity change over the last fixed tick. Presentation reads this instead of
        /// differencing <see cref="Velocity"/> itself — at render rate a frame that ran
        /// zero ticks would otherwise report a spurious zero acceleration.
        /// </summary>
        [field: SimField(SimFieldClass.SimState)]
        public Vector3 Acceleration { get; private set; }

        // Input intents. moveInput + spaceHeld (Space = jet/flight) are pushed each
        // frame by PlayerAvatar; skiHeld (LeftShift = ski) is pulled from the sibling
        // relay in Update. Tests drive both fields directly (no relay present).
        [SimField(SimFieldClass.TickScratch)]
        [HideInInspector] public Vector2 moveInput;
        [SimField(SimFieldClass.TickScratch)]
        [HideInInspector] public bool spaceHeld;
        [SimField(SimFieldClass.TickScratch)]
        [HideInInspector] public bool skiHeld;

        [SimField(SimFieldClass.DerivedCache)]
        PlayerInputRelay _relay;

void Awake()
        {
#if UNITY_SERVER
            enableRenderInterpolation = false;
#endif
            _controller = GetComponent<CharacterController>();
            _probe = GetComponent<GroundProbe>();
            if (_probe == null) _probe = gameObject.AddComponent<GroundProbe>();
            _energy = GetComponent<EnergyPool>();
            _health = GetComponent<Health>();
            _relay = GetComponent<PlayerInputRelay>();

            // A multiplayer process can instantiate the shared player prefab before NGO
            // invokes NetworkPlayerOwnership.OnNetworkSpawn. Gate at the motor itself so
            // no script-order or spawn-frame hitch can advance an unauthorised body.
            // NetworkPlayerOwnership re-enables the authoritative motor after placement.
            if (Tarsiege.Networking.LaunchConfigProvider.Current.Role !=
                Tarsiege.Networking.LaunchRole.None)
                enabled = false;
        }

        public void SetYawReference(Transform t) => _yawReference = t;

        public void BeginExternalTick()
        {
            if (!DrivenExternally)
                throw new InvalidOperationException("The host tried to begin an unowned motor.");
            if (!_simInitialized)
            {
                _simPosition = _prevSimPosition = transform.position;
                _simInitialized = true;
            }

            transform.position = _simPosition;
            _prevSimPosition = transform.position;
        }

        public void EndExternalTick()
        {
            if (!DrivenExternally)
                throw new InvalidOperationException("The host tried to end an unowned motor.");
            _simPosition = transform.position;
        }

        public void ApplyExternalRenderAlpha(float alpha)
        {
            if (!DrivenExternally) return;
            float clamped = Mathf.Clamp01(alpha);
            transform.position = enableRenderInterpolation
                ? Vector3.Lerp(_prevSimPosition, _simPosition, clamped)
                : _simPosition;
        }

        public void ApplyArmor(ArmorDefinition def)
        {
            armor = def;
            _controller.radius = def.capsuleRadius;
            _controller.height = def.capsuleHeight;
            _controller.center = new Vector3(0f, def.capsuleHeight * 0.5f, 0f);
            _controller.stepOffset = def.stepOffset;
            // The probe's grounded reach derives from the ARMOR's step offset, not the
            // live controller value this motor zeroes while skiing — see
            // GroundProbe.restStepOffset (F0062: ski press read as a fall).
            if (_probe == null) _probe = GetComponent<GroundProbe>();
            if (_probe != null) _probe.restStepOffset = def.stepOffset;
            _controller.slopeLimit = 90f; // never blocks; walkability is manual
            _controller.skinWidth = 0.06f;
            _controller.minMoveDistance = 0f;
            if (_energy != null)
            {
                _energy.capacity = def.energyCapacity;
                _energy.regenPerSecond = def.energyRegen;
            }
            if (_health != null) _health.maxHealth = def.maxHealth;
            ArmorChanged?.Invoke(def);
        }

        /// <summary>Raised after an armor definition is applied (visuals subscribe).</summary>
        [field: SimField(SimFieldClass.Presentation)]
        public event Action<ArmorDefinition> ArmorChanged;

public void Teleport(Vector3 position, Vector3 velocity,
                             bool discardCurrentFrameDelta = false)
        {
            _controller.enabled = false;
            transform.position = position;
            _controller.enabled = true;
            _velocity = velocity;
            _probe.ResetNormal();
            _simPosition = _prevSimPosition = position;
            _accumulator = 0f;
            _simInitialized = true;
            _discardDeltaThroughFrame = discardCurrentFrameDelta
                ? Time.frameCount + 1
                : -1;
            _attached = false;
            _reattachTimer = 0f;
            // A teleport is a new place with new geometry; a glue frame measured against
            // the old one would rotate this body against a surface that is not there.
            ClearGlue();
        }

        /// <summary>
        /// Moves the complete simulation frame without changing the player's relative
        /// velocity. Vehicle passenger tethers use this to carry a freely moving avatar
        /// with the dropship while keeping render interpolation coherent.
        /// </summary>
        public void ApplyExternalFrameMotion(Vector3 displacement)
        {
            if (displacement.sqrMagnitude < 0.0000001f) return;

            bool controllerWasEnabled = _controller != null && _controller.enabled;
            if (_controller != null) _controller.enabled = false;
            transform.position += displacement;
            if (_controller != null) _controller.enabled = controllerWasEnabled;

            if (_simInitialized)
            {
                _simPosition += displacement;
                _prevSimPosition += displacement;
            }
        }

public PlayerMovementState CaptureSimulationState()
        {
            Vector3 position = _simInitialized ? _simPosition : transform.position;
            Vector3 previous = _simInitialized ? _prevSimPosition : position;
            return new PlayerMovementState
            {
                Position = new SimVec3(position.x, position.y, position.z),
                PreviousPosition = new SimVec3(previous.x, previous.y, previous.z),
                Velocity = new SimVec3(_velocity.x, _velocity.y, _velocity.z),
                Acceleration = new SimVec3(Acceleration.x, Acceleration.y, Acceleration.z),
                SimulationTick = _simulationTickCount,
                DiveRamp = _diveRamp,
                GroundExemptTimer = _groundExemptTimer,
                SkiExitTimer = _skiExitTimer,
                ReattachTimer = _reattachTimer,
                LastLandingQuality = LastLandingQuality,
                WasGrounded = _wasGrounded,
                Skiing = _skiing,
                Jetting = _jetting,
                Diving = _diving,
                Attached = _attached
            };
        }

        public void RestoreSimulationState(in PlayerMovementState state)
        {
            StateValidationResult validation = state.Validate();
            if (!validation.IsValid)
                throw new ArgumentException(
                    $"Invalid movement state: {validation.Code}",
                    nameof(state));

            Vector3 position = new Vector3(state.Position.X, state.Position.Y, state.Position.Z);
            bool controllerWasEnabled = _controller != null && _controller.enabled;
            if (_controller != null) _controller.enabled = false;
            transform.position = position;
            if (_controller != null) _controller.enabled = controllerWasEnabled;

            _simPosition = position;
            _prevSimPosition = new Vector3(
                state.PreviousPosition.X,
                state.PreviousPosition.Y,
                state.PreviousPosition.Z);
            _velocity = new Vector3(state.Velocity.X, state.Velocity.Y, state.Velocity.Z);
            Acceleration = new Vector3(
                state.Acceleration.X,
                state.Acceleration.Y,
                state.Acceleration.Z);
            _simulationTickCount = state.SimulationTick;
            _diveRamp = state.DiveRamp;
            _groundExemptTimer = state.GroundExemptTimer;
            _skiExitTimer = state.SkiExitTimer;
            _reattachTimer = state.ReattachTimer;
            LastLandingQuality = state.LastLandingQuality;
            _wasGrounded = state.WasGrounded;
            _skiing = state.Skiing;
            _jetting = state.Jetting;
            _diving = state.Diving;
            _attached = state.Attached;

            _accumulator = 0d;
            _simInitialized = true;
            _discardDeltaThroughFrame = -1;
            _appliedStepOffset = float.NaN;
            _walkableCos = -2f;
            _collisionNormalCount = 0;
            if (_probe != null) _probe.ResetNormal();
            // Glue is NOT in PlayerMovementState — v13 is frozen, so there is no field to
            // restore from. Resetting it is the honest answer: a restored body re-engages
            // from the geometry it actually finds, rather than inheriting a frame the
            // wire never carried. Stated here so the omission cannot be read as an
            // oversight when glue graduates into a bumped protocol.
            ClearGlue();
        }


        public void SetVelocity(Vector3 v) => _velocity = v;

        /// <summary>
        /// One boost-strip kick (Mario-Kart pad, glue circuits only). Reachable ONLY
        /// while the experimental glue latch is held, so with the flag off — or on
        /// but riding ordinary terrain — this is dead code and the off-flag replay
        /// stays exact. The kick is along the CURRENT velocity direction, not the
        /// pad's, so a strip taken backwards boosts you backwards: the pad rewards
        /// the line you chose, it does not steer.
        /// </summary>
        public void ApplyGlueBoost()
        {
            if (!experimentalSkiGlue || !_glued) return;
            float speed = _velocity.magnitude;
            if (speed < 0.5f || speed >= glueBoostCap) return;
            _velocity += _velocity / speed *
                         Mathf.Min(glueBoostSpeed, glueBoostCap - speed);
        }

        public void AddImpulse(Vector3 impulseNs, Vector3 origin)
        {
            _velocity += impulseNs / Mass;
        }

        /// <summary>Hop used when space is tapped from near-standstill.</summary>
        public void TryJump()
        {
            // Shift + Space is surface thrust while glued. PlayerInputRelay also emits
            // SpaceTapped when that same key is released quickly; consuming the tap here
            // prevents the old GlueJump path from turning a short acceleration press into
            // an unrequested detach. Releasing Shift is now the one glue-peel language.
            if (experimentalSkiGlue && _glued) return;
            if (Grounded && MathsUtil.Horizontal(_velocity).magnitude < 2f)
            {
                _velocity.y = Mathf.Max(_velocity.y, jumpSpeed);
                // Suppress grounded projection + snap so the hop isn't wiped next frame.
                _groundExemptTimer = hopGrace;
            }
        }

        /// <summary>
        /// Fixed-step accumulator with render interpolation.
        ///
        /// The transform carries two different positions across a frame: the authoritative
        /// simulation position at a tick boundary, and the interpolated render position
        /// everything visual should see. We restore the former at the top of Update, run
        /// whole ticks, then leave the latter behind for LateUpdate consumers (Cinemachine,
        /// the animation driver, ribbons). Rendering one tick behind costs <= 8.3 ms of
        /// visual latency at 120 Hz and is what stops a 144 Hz display from stuttering on
        /// a 120 Hz sim — the alternative is a dropped tick every sixth frame, which at
        /// 60 m/s is a half-metre jolt 24 times a second.
        ///
        /// Doing it this way keeps the whole fix inside this component: no interpolated
        /// visual root, so PrefabForge, the jetpack rig, and JetpackVisualTests are all
        /// untouched.
        /// </summary>
void Update()
        {
            if (armor == null || !_controller.enabled) return;
            if (_relay != null && !ExternalInput) skiHeld = _relay.SkiHeld;

            if (DrivenExternally) return;

            double fixedDt = 1d / Mathf.Max(tickRate, 1f);

            // deltaTime observed by the first Update after activation describes the frame
            // that was already in progress before this motor became authoritative. If
            // activation happens before this frame's Update, that stale delta appears on
            // the following frame, so discard through activationFrame + 1.
            if (_discardDeltaThroughFrame >= 0)
            {
                if (Time.frameCount <= _discardDeltaThroughFrame)
                {
                    _simPosition = _prevSimPosition = transform.position;
                    _simInitialized = true;
                    _accumulator = 0d;
                    return;
                }

                _discardDeltaThroughFrame = -1;
            }

            if (!_simInitialized)
            {
                _simPosition = _prevSimPosition = transform.position;
                _simInitialized = true;
            }

            // Undo last frame's render interpolation before simulating.
            transform.position = _simPosition;

            _accumulator += Time.deltaTime;
            int ticks = 0;
            while (_accumulator >= fixedDt && ticks < maxTicksPerFrame)
            {
                _prevSimPosition = transform.position;
                Tick((float)fixedDt);
                _accumulator -= fixedDt;
                ticks++;
            }

            if (_accumulator >= fixedDt)
                SimulationDiagnostics.ReportTickOverrun(
                    (int)Math.Floor(_accumulator / fixedDt),
                    0,
                    gameObject.name);

            _simPosition = transform.position;
            if (enableRenderInterpolation)
                transform.position = Vector3.Lerp(
                    _prevSimPosition,
                    _simPosition,
                    Mathf.Clamp01((float)(_accumulator / fixedDt)));
        }

        /// <summary>Public so PlayMode tests can drive fixed steps deterministically.</summary>
        public void Tick(float dt)
        {
            _simulationTickCount++;
            Vector3 tickStartVelocity = _velocity;
            _probe.Probe(dt);
            bool grounded = _probe.Grounded;
            Vector3 n = _probe.Normal;
            float groundAngle = _probe.GroundAngle;
            bool walkable = groundAngle < walkableAngle;
            // Cached for OnControllerColliderHit, which can fire several times per Move.
            _walkableCos = Mathf.Cos(walkableAngle * Mathf.Deg2Rad);

            // Ground-exemption latch: while jet-lifting or freshly hopped, run airborne
            // physics even though the probe still reports grounded, so the grounded
            // projections + snap can't wipe vertical velocity before it clears the probe.
            _groundExemptTimer = Mathf.Max(0f, _groundExemptTimer - dt);

            // A ski detach suppresses grounded physics for the lockout too. Without this
            // the walk branch grabs us the instant we crest and brakes off the launch we
            // just earned.
            _reattachTimer = Mathf.Max(0f, _reattachTimer - dt);
            bool skiDetached = skiHeld && _reattachTimer > 0f;
            bool effectiveGrounded = grounded && _groundExemptTimer <= 0f && !skiDetached;

            // SKI GLUE — the one new decision in this method, and the ONLY thing the
            // additions below are gated on. Short-circuited on the flag, so with glue off
            // UpdateGlueAttachment is never entered, the three brace-wrapped regions
            // below run exactly as they always did, and this tick is bit-identical to the
            // pre-glue motor. Every existing line in this method is byte-untouched; the
            // wrappers add braces around them and change no character of their content.
            bool glueActive = experimentalSkiGlue && UpdateGlueAttachment(dt);

            // Wish direction in the camera-yaw frame, horizontal only.
            Vector3 wishDir = Vector3.zero;
            if (moveInput.sqrMagnitude > 0.001f)
            {
                Transform frame = _yawReference != null ? _yawReference : transform;
                Vector3 fwd = MathsUtil.Horizontal(frame.forward).normalized;
                Vector3 right = MathsUtil.Horizontal(frame.right).normalized;
                wishDir = (fwd * moveInput.y + right * moveInput.x).normalized;
            }

            // Landing. This is the dive -> ski seam, and it used to be the jerkiest thing
            // in the motor: the grounded branch below deletes the into-surface component
            // outright, so a fast steep landing lost a chunk of speed in a single frame.
            // Now a quality-scaled share of it is CONVERTED to slope-tangent speed first.
            // Quality is the entry angle: graze the slope and you keep nearly everything,
            // belly-flop it and you keep nothing — which is also what gates the damage,
            // so holding ski is no longer blanket fall-damage immunity.
            // <skiglue> Region 1 — the landing seam and the ski-attachment latch belong to
            // the world-up constraint. While glue holds, the ground probe's answer is
            // about a floor we are not on, and letting it run would pay landing damage
            // for touching a wall and hand the tail's SnapToSurface a body it does not
            // own. Brace-only wrapper: every line inside is unchanged.
            if (!glueActive) {
            if (effectiveGrounded && !_wasGrounded)
            {
                float impact = -Vector3.Dot(_velocity, n);
                if (impact > 0f)
                {
                    float landSpeed = _velocity.magnitude;
                    float sinEntry = landSpeed > 0.01f ? Mathf.Clamp01(impact / landSpeed) : 1f;
                    float quality = Mathf.Clamp01(1f - sinEntry / Mathf.Max(landingRedirectMaxSin, 0.01f));
                    LastLandingQuality = quality;

                    if (skiHeld && landSpeed > landingRedirectMinSpeed &&
                        impact > landingRedirectMinImpact)
                    {
                        Vector3 tangent = _velocity + n * impact; // velocity minus its normal part
                        if (tangent.sqrMagnitude > 0.0001f)
                            _velocity += tangent.normalized *
                                         (impact * landingRedirectEfficiency * quality);
                    }

                    // Ski landings only shed the damage they actually earned.
                    //
                    // Feel contract after the 2026-08 physics pass (softCaps raised
                    // in AssetForge: Light/Medium 40, Heavy 35 — were 22/20/18):
                    // a 45 m/s shallow-angle ski landing has quality ≈ 1, so its
                    // effective impact is ~0 — free, as ordinary ski-route landings
                    // should be. Even a no-ski 40 m/s flat landing is now damage-
                    // free. A steep 60+ m/s pancake has quality ≈ 0 and pays
                    // (60 − cap) ≈ 20-25 hp — still a real mistake, no longer a
                    // death sentence for simply traversing the map.
                    float effectiveImpact = skiHeld ? impact * (1f - quality) : impact;
                    if (effectiveImpact > armor.landingSoftCap && _health != null)
                    {
                        // Attributed to ourselves: a default-initialised info here
                        // fed the feeds "? (Neutral)" for every fall death.
                        _health.ApplyDamage(new DamageInfo
                        {
                            amount = effectiveImpact - armor.landingSoftCap,
                            type = DamageType.Kinetic,
                            hitPoint = transform.position,
                            source = gameObject,
                            sourceTeam = _health.team,
                            selfInflicted = true
                        });

                        // A lethal landing runs the corpse path synchronously from
                        // Health.Died (RespawnManager disables this motor and its
                        // CharacterController mid-call); finishing the tick would
                        // Move a disabled controller, which errors on every fall
                        // death. The corpse stays where it hit.
                        if (!enabled || !_controller.enabled) return;
                    }

                    float poundForce = impact * Mass;
                    if (poundForce > groundPoundForceThreshold && _health != null)
                    {
                        float t = Mathf.Clamp01(
                            (poundForce - groundPoundForceThreshold) /
                            (groundPoundForceCap - groundPoundForceThreshold));
                        float dmg = groundPoundMaxDamage * t;
                        float rad = Mathf.Lerp(4f, groundPoundMaxRadius, t);
                        Explosion.Apply(
                            transform.position, dmg, rad, groundPoundImpulse * t,
                            DamageType.Explosive, _health.team, gameObject,
                            skipSelf: true);

                        // Sized in a live match, not in edit mode — real bloom/HDR make
                        // the ring read far larger than an offline render suggests.
                        // Scale 6 whited out the whole screen in game; 3.5 reads as a
                        // burst around the player.
                        float fxScale = Mathf.Lerp(1.5f, 3.5f, t);
                        var fx = FxUtil.Spawn("FX_GroundPound",
                            transform.position, Quaternion.identity, 2f);
                        if (fx != null)
                            fx.transform.localScale = Vector3.one * fxScale;

                        RuntimePresentationHooks.GroundPoundImpulse?.Invoke(
                            this, Vector3.up * Mathf.Lerp(0.3f, 1.2f, t));
                    }
                }
            }

            // Surface attachment. While attached the ski constraint is HARD — velocity is
            // tangent to the surface, and the capsule is resolved back onto it every tick.
            // Leaving the ground is decided once, at the end of the tick, by a ballistic
            // test. Never by a velocity threshold: the old model asked "does my velocity
            // point away from a normal measured 80 ms ago?", which answers yes on every
            // convex rollover and hopped the player off perfectly smooth terrain.
            if (_attached) { if (!effectiveGrounded || !skiHeld) _attached = false; }
            else if (effectiveGrounded && skiHeld) _attached = true;

            _skiing = _attached || (skiHeld && effectiveGrounded && _skiExitTimer > 0f);
            _skiExitTimer = _skiing
                ? skiExitGrace
                : Mathf.Max(0f, _skiExitTimer - dt);
            } // </skiglue> Region 1
            Vector3 g = Vector3.down * gravity;

            // <skiglue> Region 2 — the movement branches. GluedSkiMove is the surface-frame
            // transcription of the grounded ski branch: same shape, read against the glue
            // normal instead of world up. `g` is declared ABOVE the wrapper on purpose —
            // the jet gate below reads it, so it must stay in scope for both paths.
            if (glueActive) { GluedSkiMove(dt); } else {
            if (effectiveGrounded)
            {
                _diving = false;
                _diveRamp = diveRampTime > 0f
                    ? Mathf.Max(0f, _diveRamp - dt / diveRampTime)
                    : 0f;

                if (_skiing)
                {
                    // Firewolf grounded ski (:1939-2017): project onto the slope, shape
                    // gravity at speed, apply slope-dependent exponential grip, then carve.
                    // Attached means the constraint is hard: cancel the WHOLE normal
                    // component, both directions. Preserving away-from-surface velocity is
                    // what let a lagged normal fling us off flat ground; genuine launches
                    // now come from the ballistic detach test, which reads real terrain
                    // curvature instead of measurement error.
                    _velocity -= n * Vector3.Dot(_velocity, n);

                    float nyAbs = Mathf.Abs(n.y);
                    float hSpeed = MathsUtil.Horizontal(_velocity).magnitude;
                    float steepFactor = SteepFactor(n);
                    float residual = Mathf.Lerp(skiGravResidual, skiGravResidualSteep, steepFactor);
                    float overFloor = Mathf.Clamp01(
                        (hSpeed - skiFloorSpeed) / Mathf.Max(skiFloorWidth, 0.1f));
                    float gravScale = Mathf.Lerp(1f, residual, overFloor);
                    float slopeBoost = Mathf.Min(1f + (1f - nyAbs) * 2f, 2.5f);
                    _velocity += (g - n * Vector3.Dot(g, n)) *
                                 (dt * slopeBoost * gravScale * skiAccelScale);

                    if (wishDir != Vector3.zero)
                        _velocity += wishDir * (armor.runSpeed * skiWishdirPush * dt);

                    float grip = Mathf.Lerp(skiGripSteep, skiGripFlat,
                        Mathf.Pow(nyAbs, skiGripCurve));
                    if (wishDir != Vector3.zero && hSpeed > carveMinSpeed)
                    {
                        float alignment = Mathf.Clamp01(Vector3.Dot(
                            MathsUtil.Horizontal(_velocity).normalized, wishDir));
                        grip *= 1f - skiCleanlineGripRelief * alignment;
                    }
                    float skiDamp = Mathf.Exp(-armor.skiFriction * grip * dt);
                    _velocity.x *= skiDamp;
                    _velocity.z *= skiDamp;

                    ApplyCarve(wishDir, steepFactor, dt);

                    // Low-speed assist: a stationary skier holding a direction gets
                    // walk traction blended in (see skiLowSpeedAssistEngage above)
                    // so the ski key can never deadlock movement on flat ground.
                    // Only on walkable ground — a skier stalled on a steep face
                    // should slide back down, not walk up it.
                    if (wishDir != Vector3.zero && walkable)
                    {
                        Vector3 hVel = MathsUtil.Horizontal(_velocity);
                        float band = Mathf.Max(
                            skiLowSpeedAssistRelease - skiLowSpeedAssistEngage, 0.01f);
                        float assist = Mathf.Clamp01(
                            (skiLowSpeedAssistRelease - hVel.magnitude) / band);
                        if (assist > 0f)
                        {
                            hVel = Vector3.MoveTowards(hVel, wishDir * armor.runSpeed,
                                armor.groundAccel * assist * dt);
                            _velocity.x = hVel.x;
                            _velocity.z = hVel.z;
                        }
                    }
                }
                else if (walkable)
                {
                    _velocity -= n * Vector3.Dot(_velocity, n);
                    float hSpeed = MathsUtil.Horizontal(_velocity).magnitude;
                    if (_skiExitTimer > 0f && hSpeed > armor.runSpeed)
                    {
                        // Firewolf preserves an overspeed ski line briefly after release.
                        float coastDamp = Mathf.Exp(-skiExitFriction * dt);
                        _velocity.x *= coastDamp;
                        _velocity.z *= coastDamp;
                        if (wishDir != Vector3.zero)
                            _velocity += wishDir * (armor.runSpeed * skiWishdirPush * dt);
                    }
                    else
                    {
                        Vector3 target = wishDir * armor.runSpeed;
                        Vector3 h = MathsUtil.Horizontal(_velocity);
                        h = Vector3.MoveTowards(h, target, armor.groundAccel * dt);
                        _velocity.x = h.x;
                        _velocity.z = h.z;
                    }
                }
                else
                {
                    // Too steep, not skiing: forced slide with extra friction.
                    _velocity -= n * Vector3.Dot(_velocity, n);
                    _velocity += (g - n * Vector3.Dot(g, n)) * dt;
                    ApplyConstantDecel(armor.skiFriction * steepSlideFrictionMult * gravity, dt);
                }
            }
            else
            {
                // Dive = ski input while airborne. Same key as ski by design: the press
                // that commits you downward is the same press you land skiing on, so the
                // whole jet-up / dive-down / ski loop runs under one held key.
                // Firewolf's dive is an aerodynamic tuck, not powered thrust: it is
                // available without fuel and does not drain the shared jet pool.
                bool wantsDive = skiHeld;
                _diving = wantsDive;

                // Ease into and out of the commit so the apex never snaps.
                float rampTarget = _diving ? 1f : 0f;
                _diveRamp = diveRampTime > 0f
                    ? Mathf.MoveTowards(_diveRamp, rampTarget, dt / diveRampTime)
                    : rampTarget;

                float gMult = Mathf.Lerp(1f, diveGravityMult, _diveRamp);
                _velocity += g * gMult * dt;

                ApplyAirControl(wishDir, armor.airAccel, dt);
            }
            } // </skiglue> Region 2

            // Jetpack (Space held): airborne always; grounded only where skiing can't
            // help (flat ground, or fighting uphill) so pure downhill skiing stays free.
            // The gate reads RAW grounded — the latch must never open it mid-ski.
            // Diving owns the descent: ski-held airborne suppresses thrust so the two
            // legs of the loop can't fight each other on the same energy pool.
            bool wasJetting = _jetting;
            _jetting = false;
            // Shift + Space on glue was already consumed by GluedSkiMove as tangent
            // thrust. It must not also pay vertical thrust or reach the peel below.
            bool glueThrusting = glueActive && skiHeld && spaceHeld;
            if (spaceHeld && !glueThrusting && !_diving &&
                _energy != null && !_energy.IsStarved)
            {
                Vector3 downhill = (g - n * Vector3.Dot(g, n));
                bool movingUphill = downhill.sqrMagnitude > 0.01f &&
                    Vector3.Dot(MathsUtil.Horizontal(_velocity), MathsUtil.Horizontal(downhill).normalized) < -0.5f;
                bool groundedJetAllowed = !_skiing || groundAngle < 8f || movingUphill;

                if (!grounded || groundedJetAllowed)
                {
                    float fraction = _energy.DrainUpTo(armor.jetEnergyDrain * dt);
                    if (fraction > 0f)
                    {
                        _jetting = true;
                        if (!wasJetting && _skiing && movingUphill && jetUphillKick > 0f)
                            _velocity += Vector3.up * jetUphillKick;
                        _velocity += Vector3.up * armor.jetThrust * fraction * dt;
                        if (wishDir != Vector3.zero)
                        {
                            // Physics pass 2026-08 ("jetpack is a vertical rocket"):
                            // directional authority now comes from the armor row —
                            // jetThrust * jetDirectionalFactor (26 * 0.75 = 19.5 m/s²
                            // after the glide-jet pass) instead of the fixed
                            // jetForwardAccel = 9 m/s²; the armor's 0.28 factor was
                            // never read by the motor at all. The jet should glide
                            // you forward across country, not only pogo you upward.
                            float dirAccel = armor.jetDirectionalFactor > 0f
                                ? armor.jetThrust * armor.jetDirectionalFactor
                                : jetForwardAccel; // legacy armor assets: old feel
                            _velocity += wishDir * dirAccel * fraction * dt;
                        }
                        // Time-based detach: while lifting off the ground, keep the
                        // exemption alive so thrust integrates frame-rate independently
                        // until the probe naturally reports airborne.
                        if (grounded)
                            _groundExemptTimer = jetDetachGrace;
                    }
                }
            }

            // Air drag — the only speed governor. No artificial caps.
            float speed = _velocity.magnitude;
            float overDragFree = speed - dragFreeSpeed;
            if (overDragFree > 0f && airDrag > 0f)
            {
                float newSpeed = Mathf.Max(
                    speed - airDrag * overDragFree * overDragFree * dt, dragFreeSpeed);
                _velocity *= newSpeed / speed;
                speed = newSpeed;
            }

            // stepOffset teleports the capsule upward INSIDE each Move() call, and the
            // substep loop below can call Move sixteen times in a single tick. Those
            // teleports never touch _velocity, so the motor can neither see nor correct
            // them — on heightfield terrain, where triangle seams present as small
            // near-vertical faces at speed, they read as the player spontaneously hopping.
            // Steps only mean anything while walking.
            float wantStepOffset = (_skiing || !effectiveGrounded) ? 0f : armor.stepOffset;
            if (wantStepOffset != _appliedStepOffset)
            {
                // Native property, and it holds for hundreds of ticks at a time — write
                // it on transitions rather than 120 times a second.
                _controller.stepOffset = wantStepOffset;
                _appliedStepOffset = wantStepOffset;
            }

            // Move with substepping so high speed can't tunnel the capsule.
            Vector3 delta = _velocity * dt;

            _collisionNormalCount = 0;
            // Cap was 4, which silently under-stepped above ~72 m/s (maxStep 0.30 m for
            // light armor => 1.2 m/frame at 60 Hz) — i.e. through the whole top half of
            // the speed range this loop is built to produce, the capsule was taking steps
            // larger than its own safe step and catching on geometry.
            float maxStep = Mathf.Max(_controller.radius * 0.75f, 0.05f);
            int steps = Mathf.Clamp(Mathf.CeilToInt(delta.magnitude / maxStep), 1, 16);
            for (int i = 0; i < steps; i++)
                _controller.Move(delta / steps);

            // Collide-and-slide: project velocity off anything we hit this frame.
            for (int i = 0; i < _collisionNormalCount; i++)
            {
                Vector3 hitN = _collisionNormals[i];
                float into = Vector3.Dot(_velocity, hitN);
                if (into < 0f) _velocity -= hitN * into;
            }
            if ((_controller.collisionFlags & CollisionFlags.Above) != 0 && _velocity.y > 0f)
                _velocity.y = 0f;

            // Resolve the ski constraint. Either the terrain genuinely outran gravity —
            // a crest launch, and we keep every bit of velocity — or we stay attached and
            // the capsule is put back on the surface. No fixed downward shove, so nothing
            // here is frame-rate dependent and there is no snap/no-snap alternation left
            // to chatter on.
            if (_jetting)
            {
                // Thrust owns the tick. Don't pull the capsule back down onto a surface we
                // are deliberately leaving; jetDetachGrace carries the lift-off from here.
                _attached = false;
                // Same rule for glue, for the same reason: the jet is the player saying
                // "off this surface". The lockout PeelGlue sets stops the wall you just
                // pushed away from re-grabbing you on the next tick.
                if (experimentalSkiGlue) PeelGlue();
            }
            else if (_attached)
            {
                // One downward cast serves both the detach test and the snap — same
                // origin, same direction, same tick. They used to cast separately, and
                // with different vertical spans, which was both duplicate work and a way
                // for the two to disagree about which collider "the ground" is.
                bool haveGround = GroundProbe.SampleGroundAt(
                    _probe.World, _groundQueryHits, transform.position,
                    NearCastUp, NearCastDown, out SimQueryHit groundHit);

                if (!haveGround || BallisticClearsSurface(groundHit))
                {
                    _attached = false;
                    _skiing = false;
                    _reattachTimer = reattachLockout;
                }
                else
                {
                    SnapToSurface(groundHit, n);
                }
            }

            // <skiglue> the glue counterpart of the resolve above, appended rather than
            // folded into it: SnapToSurface is world-up arithmetic and stays that way.
            if (glueActive && _glued) GlueResolve();

            _wasGrounded = effectiveGrounded;
            Acceleration = (_velocity - tickStartVelocity) / dt;
        }

        /// <summary>
        /// The detach test: does a ballistic path over the next <see cref="detachLookahead"/>
        /// seconds clear the ground by more than <see cref="detachClearance"/>? If so, the
        /// terrain fell away faster than gravity could hold us, and we launch. That is
        /// exactly the Tribes crest — and it now happens at the speed and angle the
        /// geometry dictates, rather than because a threshold tripped.
        ///
        /// The horizon has to be much longer than a tick. At 120 Hz the ballistic drop over
        /// one tick is 0.7 mm, and a 50 m-radius crest falls 2.5 mm below it — both well
        /// inside probe noise. Over 80 ms those become 10 cm and 36 cm, which is a
        /// measurement worth trusting. Looking ahead also means we detach just before the
        /// crest rather than clipping over it, so the launch reads as deliberate.
        /// </summary>
        bool BallisticClearsSurface(in SimQueryHit nowHit)
        {
            // The look-ahead point can legitimately sit far above the surface (climbing at
            // 120 m/s puts it ~10 m up), so its cast needs range below and only enough
            // above to avoid starting inside geometry.
            const float aheadCastUp = 2f;
            const float aheadCastDown = 400f;

            Vector3 here = transform.position;
            float t = Mathf.Max(detachLookahead, 0.001f);
            Vector3 predicted = here + _velocity * t
                                + Vector3.down * (0.5f * gravity * t * t);
            if (!GroundProbe.SampleGroundAt(_probe.World, _groundQueryHits, predicted,
                    aheadCastUp, aheadCastDown, out SimQueryHit aheadHit))
                return true; // nothing under the predicted path at all

            // Compare GAPS, not absolute heights. The capsule rests a skinWidth above the
            // surface, and an absolute test spends that margin against the threshold — at
            // 0.06 skin versus a 0.064 m ballistic drop it sits four millimetres from
            // detaching on dead-flat ground. What matters is how much further the surface
            // falls away from us across the horizon, which is skin-independent.
            float gapNow = here.y - nowHit.Point.Y;
            float gapAhead = predicted.y - aheadHit.Point.Y;
            return gapAhead - gapNow > detachClearance;
        }

        /// <summary>
        /// Put the capsule back on the surface. Replaces the old fixed
        /// `delta += down * groundSnapDistance`, which was a per-FRAME distance — 21 m/s at
        /// 60 Hz, 10.5 m/s at 30 Hz — gated on `Dot(velocity, n) &lt;= 0.1`, so it only
        /// engaged when we were already going to stay attached and declined at exactly the
        /// crest where it was needed.
        /// </summary>
        void SnapToSurface(in SimQueryHit hit, Vector3 n)
        {
            float gap = transform.position.y - hit.Point.Y;

            // A capsule at rest does NOT sit at zero gap. Its bottom sphere touches the
            // slope along the normal, so the vertical distance from the capsule's lowest
            // point to the surface directly beneath it is (r + skin)/n.y - r. On flat
            // ground that is just skinWidth (0.06 m); on a 45 degree slope it is 0.25 m.
            // Snapping toward zero therefore tried to drive the capsule a quarter-metre
            // into every steep slope, every tick — the controller pushed back out, so the
            // net effect was a wasted CharacterController.Move sweep 120 times a second
            // that also fought the solver. Correct only the EXCESS over the resting gap.
            float restingGap = (_controller.radius + _controller.skinWidth)
                               / Mathf.Max(n.y, 0.25f) - _controller.radius;
            float excess = gap - restingGap;

            // Both gates apply to the EXCESS, never the raw gap. The resting gap alone
            // passes 0.5 m by about 58 degrees of slope, so testing the raw gap against
            // surfaceSnapMaxGap would make the snap quietly give up on steep terrain —
            // exactly where holding the surface matters most.
            if (Mathf.Abs(excess) > surfaceSnapMaxGap) return;  // genuinely off a ledge
            if (Mathf.Abs(excess) < surfaceSnapDeadband) return; // resting; nothing to do

            // Downward closes are rate-capped (see surfaceSnapMaxRate); upward pushes
            // stay instant — they are penetration relief, and easing those would let
            // the capsule ride inside geometry.
            if (excess > 0f) excess = Mathf.Min(excess, surfaceSnapMaxRate);
            _controller.Move(Vector3.down * excess);
        }

        void ApplyConstantDecel(float decel, float dt)
        {
            float speed = _velocity.magnitude;
            if (speed <= 0.01f) return;
            _velocity *= Mathf.Max(0f, speed - decel * dt) / speed;
        }

        /// <summary>
        /// 0 on flat ground, ramping to 1 by ~47° (|n.y| = 0.68). Gates the carve pump so speed can only
        /// be generated on terrain steep enough to actually have potential energy to spend.
        /// </summary>
        static float SteepFactor(Vector3 n)
        {
            return Mathf.Clamp01((1f - Mathf.Abs(n.y) - 0.10f) / 0.22f);
        }

        /// <summary>
        /// Lossless carve, ported from Firewolf's ski model. Rotates horizontal velocity
        /// toward wishDir at a capped rate while PRESERVING magnitude — unlike ApplyAirControl,
        /// which could only add a small sideways vector and so never redirected existing
        /// momentum (at 40 m/s the old 2-3.5 m/s² nudge barely moved the heading at all).
        /// The lateral-accel budget means the faster you go, the wider you turn. Carving
        /// across a slope then pumps speed back in, so skiing can GENERATE speed rather
        /// than only bleeding it off gravity.
        /// </summary>
        void ApplyCarve(Vector3 wishDir, float steepFactor, float dt)
        {
            if (wishDir == Vector3.zero) return;
            Vector3 h = MathsUtil.Horizontal(_velocity);
            float hSpeed = h.magnitude;
            if (hSpeed <= carveMinSpeed) return;

            Vector3 fd = MathsUtil.Horizontal(wishDir).normalized;
            if (fd.sqrMagnitude < 0.0001f) return;
            Vector3 cur = h / hSpeed;

            float carveAmt = 1f - Mathf.Clamp01(Vector3.Dot(cur, fd));
            // Lateral-accel budget: at speed the turn rate is the limiting factor.
            RotateHorizontalToward(fd, Mathf.Min(carveTurnRate, carveLatAccel / Mathf.Max(hSpeed, 1f)), dt);

            // Pump: only while actually turning (carveAmt) and only on a real slope.
            if (steepFactor <= 0f || carveAmt <= 0.05f || carvePumpGain <= 0f) return;
            float pump = carvePumpGain * steepFactor * carveAmt * dt;
            Vector3 nh = MathsUtil.Horizontal(_velocity);
            float nhLen = nh.magnitude;
            if (nhLen > 0.001f)
            {
                nh += nh * (pump / nhLen);
                _velocity.x = nh.x;
                _velocity.z = nh.z;
            }
        }

        /// <summary>
        /// The shared rotation primitive behind both carve and dive: turn horizontal
        /// velocity toward <paramref name="target"/> at up to turnRateRad rad/s WITHOUT
        /// changing its magnitude. Redirecting momentum rather than adding to it is what
        /// makes both moves feel like steering instead of nudging.
        /// </summary>
        void RotateHorizontalToward(Vector3 target, float turnRateRad, float dt)
        {
            Vector3 h = MathsUtil.Horizontal(_velocity);
            float hSpeed = h.magnitude;
            if (hSpeed < 0.001f || target.sqrMagnitude < 0.0001f) return;

            Vector3 cur = h / hSpeed;
            float capDeg = turnRateRad * Mathf.Rad2Deg * dt;
            float stepDeg = Mathf.Clamp(Vector3.SignedAngle(cur, target, Vector3.up), -capDeg, capDeg);
            Vector3 rot = Quaternion.AngleAxis(stepDeg, Vector3.up) * cur * hSpeed;
            _velocity.x = rot.x;
            _velocity.z = rot.z;
        }

        /// <summary>
        /// Steer the dive onto the hill's fall line. This is the skill-floor assist: you
        /// don't have to read the terrain perfectly, the dive maps your fall onto it for
        /// you. diveTraverse leaves room to hold a line across the face instead.
        /// </summary>
        void ApplyDiveSteer(Vector3 wishDir, float dt)
        {
            if (!SampleDiveSlope(out Vector3 slopeNormal))
            {
                // Nothing under us to read — fall back to normal air control rather than
                // locking the player out of steering entirely.
                ApplyAirControl(wishDir, armor.airAccel, dt);
                return;
            }

            Vector3 fall = MathsUtil.Horizontal(Vector3.down * gravity -
                                                slopeNormal * Vector3.Dot(Vector3.down * gravity, slopeNormal));
            if (fall.sqrMagnitude < 0.0001f)
            {
                ApplyAirControl(wishDir, armor.airAccel, dt);
                return;
            }

            Vector3 target = fall.normalized;
            if (wishDir != Vector3.zero && diveTraverse > 0f)
                target = Vector3.Slerp(target, wishDir, Mathf.Clamp01(diveTraverse)).normalized;

            RotateHorizontalToward(target, diveSteerRate, dt);
        }

        /// <summary>
        /// Read the hill ahead with two downward casts — one near, one at full lookahead —
        /// and average the normals. The single far sample Firewolf started with lets one
        /// lone bump snap the dive direction; blending a nearer sample de-jerks it.
        /// Uses the same mask as GroundProbe, so the dive follows exactly what you can ski.
        /// </summary>
        bool SampleDiveSlope(out Vector3 normal)
        {
            normal = Vector3.up;
            Vector3 dir = MathsUtil.Horizontal(_velocity).normalized;
            if (dir == Vector3.zero) return false;

            Vector3 origin = transform.position;
            bool farHit = SampleDown(origin + dir * diveLookahead, out Vector3 nFar);
            bool nearHit = SampleDown(origin + dir * (diveLookahead * 0.4f), out Vector3 nNear);

            if (farHit && nearHit) normal = (nFar + nNear).normalized;
            else if (farHit) normal = nFar;
            else if (nearHit) normal = nNear;
            else return false;
            return true;
        }

        bool SampleDown(Vector3 point, out Vector3 hitNormal)
        {
            hitNormal = Vector3.up;
            if (!GroundProbe.SampleGroundAt(
                _probe.World, _groundQueryHits, point,
                diveProbeUp, diveProbeDown, out SimQueryHit hit))
                return false;
            hitNormal = SimVectors.ToUnity(hit.Normal);
            return true;
        }

        void ApplyAirControl(Vector3 wishDir, float accel, float dt)
        {
            if (wishDir == Vector3.zero) return;
            Vector3 h = MathsUtil.Horizontal(_velocity);
            float cur = Vector3.Dot(h, wishDir);
            float addSpeed = airControlSpeed - cur;
            if (addSpeed > 0f)
            {
                float firewolfAccel = armor.runSpeed * airControlMultiplier;
                _velocity += wishDir * Mathf.Min(
                    Mathf.Max(accel, firewolfAccel) * dt, addSpeed);
            }
        }
        [SimField(SimFieldClass.DerivedCache)]
        readonly SimQueryHit[] _groundQueryHits = new SimQueryHit[8];
        [SimField(SimFieldClass.TickScratch)]
        readonly Vector3[] _collisionNormals = new Vector3[8];
        [SimField(SimFieldClass.TickScratch)]
        int _collisionNormalCount;

        void OnControllerColliderHit(ControllerColliderHit hit)
        {
            // Glue needs the exact contact over the WHOLE transition, including the
            // walkable first half of a fillet. Keep that contact in its private buffer
            // before the ordinary collision path discards ground-like normals below.
            // This does not add the contact to collide-and-slide and is inert off-flag.
            if (experimentalSkiGlue && hit.collider != null &&
                hit.collider.gameObject.layer == GameLayers.InteriorSkiable &&
                _glueContactCount < _glueContactNormals.Length)
                _glueContactNormals[_glueContactCount++] = hit.normal;

            if (_collisionNormalCount >= _collisionNormals.Length) return;

            // Ground is the probe's job. The old guard here was `> 5f`, which excluded
            // nothing you can actually ski — every skiable slope is steeper than that — so
            // terrain was projected TWICE per tick: once against the probe's normal in the
            // ski branch, then again against the raw contact normal in the collide-and-slide
            // pass below. The disagreement between those two normals is precisely what the
            // smoothing existed to create, and it landed as a velocity discontinuity every
            // frame. Only genuinely unwalkable geometry — walls, cliff faces — belongs in
            // the buffer. Angle-gating rather than collider-gating matters on Unity Terrain,
            // where the whole heightfield including its cliffs is one collider.
            // A contact normal is unit length, so normal.y IS cos(angle to up) — compare
            // against the cached cosine instead of paying Vector3.Angle's normalize +
            // acos + rad2deg on every contact of every substepped Move.
            if (hit.normal.y >= _walkableCos) return;

            _collisionNormals[_collisionNormalCount++] = hit.normal;

        }

        // ------------------------------------------------------------------ ski glue
        //
        // Everything below this line is reachable only through `experimentalSkiGlue`.

        /// <summary>
        /// How far the capsule's CENTRE sits from a surface with normal
        /// <paramref name="n"/> when it is resting on it — the capsule support function
        /// in the direction −n, plus the skin the controller keeps.
        ///
        /// <para>(h/2 − r)·|n.y| + r + skin. On a floor (|n.y| = 1) that is h/2 + skin:
        /// the feet a skin above the ground, which is exactly where a
        /// CharacterController comes to rest. On a wall (n.y = 0) it collapses to
        /// r + skin, because the capsule touches a vertical surface on the side of its
        /// cylinder, not with an end cap. The capsule never tips — that is the accepted
        /// limitation of keeping CharacterController.Move — so this single expression
        /// covers every orientation between the two.</para>
        /// </summary>
        float GlueRestingGap(Vector3 n)
        {
            float r = _controller.radius;
            float halfHeight = Mathf.Max(_controller.height * 0.5f, r);
            return (halfHeight - r) * Mathf.Abs(n.y) + r + _controller.skinWidth;
        }

        Vector3 GlueCentre() => transform.position + _controller.center;

        /// <summary>
        /// Reads the interior surface along <paramref name="dir"/> and reports the gap
        /// measured ALONG THE NORMAL, not along the cast — a cast that comes in at an
        /// angle overstates the distance, and the snap that consumes this is a
        /// normal-direction correction.
        /// </summary>
        bool GlueSample(
            Vector3 origin, Vector3 dir, float maxDistance,
            out Vector3 normal, out float gap)
        {
            normal = Vector3.up;
            gap = 0f;
            ISimWorldQuery world = _probe != null ? _probe.WorldOrNull : null;
            if (world == null) return false;

            // Half the capsule radius: big enough to average a lofted panel's triangle
            // seams away, small enough that the sphere never starts already overlapping
            // the surface (Exclude policy would then report nothing at all).
            float radius = Mathf.Max(_controller.radius * 0.5f, 0.05f);
            if (!GroundProbe.SampleSurfaceSphereAlong(
                    world, _glueQueryHits, origin, dir, radius, maxDistance,
                    GameLayers.InteriorSkiMask, out SimQueryHit hit))
                return false;

            normal = SimVectors.ToUnity(hit.Normal);
            if (normal.sqrMagnitude < 0.0001f) return false;
            normal = normal.normalized;
            _glueSurfacePoint = SimVectors.ToUnity(hit.Point);
            _glueSurfaceColliderId = hit.ColliderId;
            gap = Vector3.Dot(origin - _glueSurfacePoint, normal);
            return true;
        }

        /// <summary>
        /// The glue latch: hold and follow the surface if we are on one, otherwise ask
        /// whether one should take us. Returns true when the glue branch owns this tick.
        /// </summary>
        bool UpdateGlueAttachment(float dt)
        {
            _glueLockoutTimer = Mathf.Max(0f, _glueLockoutTimer - dt);
            bool result;
            if (_glued && !skiHeld)
            {
                // Shift owns the latch. Letting go is an immediate, impulse-free peel;
                // velocity is preserved so players can intentionally launch from a lip.
                PeelGlue();
                result = false;
            }
            else result = _glued ? HoldGlue(dt) : TryEngageGlue();
            // Contacts are consumed once, at the top of the tick after the Move that
            // produced them. Clearing here rather than beside `_collisionNormalCount = 0`
            // keeps the collision path itself append-only.
            _glueContactCount = 0;
            return result;
        }

        /// <summary>
        /// ENGAGE. Three gates, all of them about momentum rather than proximity: you
        /// must be asking to ski, you must be moving fast enough ALONG the candidate
        /// surface, and the last peel must have expired. A slow player who wanders into
        /// a half-pipe wall is not glued to it — that is a design rule, not a tuning
        /// accident.
        ///
        /// <para>Candidates come from two sources. Contacts recorded during the previous
        /// Move are the frontal case (you hit the wall; collide-and-slide already turned
        /// your velocity along it). The casts cover everything you have not touched yet:
        /// straight down for a floor or quarter-pipe you are skiing onto, straight up for
        /// a ceiling, and the two horizontal normals to your own velocity for a wall you
        /// are running past. All of them are masked to
        /// <see cref="GameLayers.InteriorSkiMask"/>, so terrain can never glue you.</para>
        /// </summary>
        bool TryEngageGlue()
        {
            if (!skiHeld) return false;
            if (_glueLockoutTimer > 0f) return false;
            if (_velocity.magnitude < glueMinSpeed) return false;

            Vector3 centre = GlueCentre();
            Vector3 best = Vector3.zero;
            float bestTangent = glueMinSpeed;

            for (int i = 0; i < _glueContactCount; i++)
            {
                Vector3 candidate = _glueContactNormals[i];
                if (candidate.sqrMagnitude < 0.0001f) continue;
                candidate = candidate.normalized;
                if (!GlueTraversalSpeed(candidate, out float tangent)) continue;
                if (tangent < bestTangent) continue;
                bestTangent = tangent;
                best = candidate;
            }

            Vector3 vDir = _velocity.sqrMagnitude > 0.0001f
                ? _velocity.normalized
                : Vector3.forward;
            Vector3 lateral = Vector3.Cross(Vector3.up, vDir);
            if (lateral.sqrMagnitude < 0.0001f) lateral = Vector3.right;
            lateral = lateral.normalized;

            // Reach from the capsule centre: the far side of the deepest resting gap
            // (a floor) plus the snap budget. Anything further away is not a surface
            // this body could be resting on. Four casts, spelled out rather than looped
            // over an array, so this path allocates nothing per tick.
            float reach = GlueRestingGap(Vector3.up) + glueSnapMaxGap;
            ConsiderGlueCast(centre, Vector3.down, reach, ref best, ref bestTangent);
            ConsiderGlueCast(centre, Vector3.up, reach, ref best, ref bestTangent);
            ConsiderGlueCast(centre, lateral, reach, ref best, ref bestTangent);
            ConsiderGlueCast(centre, -lateral, reach, ref best, ref bestTangent);

            if (best == Vector3.zero) return false;

            _glued = true;
            _glueNormal = best;
            _glueLostTimer = 0f;
            // The world-up ski constraint and the glue constraint are mutually exclusive
            // by construction: leaving `_attached` set would let the tail's SnapToSurface
            // pull this body toward a floor while glue holds it against a wall.
            _attached = false;
            return true;
        }

        /// <summary>
        /// HOLD and FOLLOW. The frame is re-measured every tick from the surface itself
        /// (a spherecast from the capsule centre along −normal) and from where the player
        /// will BE in <see cref="glueLookahead"/> seconds, so a curving pipe is entered
        /// on the curve rather than a tick late.
        ///
        /// <para>The rotation is capped by <see cref="glueNormalTurnRate"/> and velocity
        /// is rotated WITH the frame: on a smooth pipe that is lossless — you keep every
        /// metre per second you brought in, which is the whole reason to build interiors
        /// out of curves. Peel is either the surface going missing for longer than
        /// <see cref="glueLostGrace"/> or the speed falling under
        /// <see cref="glueDropSpeed"/>; both hand the body back to gravity with its
        /// velocity intact.</para>
        /// </summary>
        bool HoldGlue(float dt)
        {
            Vector3 centre = GlueCentre();
            float reach = GlueRestingGap(_glueNormal) + glueSnapMaxGap + 0.5f;
            Vector3 target = _glueNormal;
            bool found = false;

            if (GlueSample(centre, -_glueNormal, reach, out Vector3 here, out _))
            {
                target = here;
                found = true;

                Vector3 ahead = centre + _velocity * Mathf.Max(glueLookahead, 0f);
                if (glueLookahead > 0f && GlueSample(
                        ahead, -_glueNormal, reach + _velocity.magnitude * glueLookahead,
                        out Vector3 aheadNormal, out _))
                {
                    Vector3 blended = here + aheadNormal;
                    if (blended.sqrMagnitude > 0.0001f) target = blended.normalized;
                }

            }

            // THE THIRD DIRECTION, and the one the other two structurally cannot
            // supply: STRAIGHT AHEAD, along travel.
            //
            // This must run OUTSIDE the current-normal sample above. Once a floor-to-wall
            // transition passes roughly ninety degrees, a cast along −_glueNormal can stop
            // intersecting the continuing surface entirely. The previous placement made
            // the forward recovery conditional on the very cast it existed to recover
            // from, so the grace timer expired at a deterministic ~0.63 wall alignment.
            float horizon = _controller.radius +
                            _velocity.magnitude * Mathf.Max(glueLookahead, 0f);
            Vector3 travel = _velocity - _glueNormal * Vector3.Dot(_velocity, _glueNormal);
            if (horizon > 0.01f && travel.sqrMagnitude > 0.0001f &&
                GlueSample(centre, travel.normalized, horizon,
                    out Vector3 frontNormal, out _))
            {
                Vector3 frontTangent = _velocity -
                    frontNormal * Vector3.Dot(_velocity, frontNormal);
                float deviation = Vector3.Angle(frontNormal, _glueNormal);
                if (frontTangent.magnitude >= glueDropSpeed && deviation <= 100f)
                {
                    if (!found)
                    {
                        // Recovery phase: the old surface is no longer visible, so the
                        // continuing face becomes the full target and resets lost time.
                        target = frontNormal;
                        found = true;
                    }
                    // While the current face is still measurable it remains authoritative.
                    // Steering the frame toward a predicted panel early makes the carried
                    // velocity point into the face actually under the capsule; the native
                    // controller then wedges at the first steep seam. The forward cast is
                    // therefore a continuity fallback, not an anticipatory steering vote.
                }
            }

            // THE FLOOR-TO-WALL SEAM, and the reason the two casts above are not enough.
            //
            // Both of them are fired along −_glueNormal, so while the frame still says
            // "up" they both look DOWN. Skiing along an interior floor toward a
            // quarter-pipe, the look-ahead point is ahead HORIZONTALLY and its downward
            // ray keeps landing on floor — the wall arriving in front of the player is in
            // a direction neither cast is pointed, so the frame has no path off the floor
            // and the transition never happens. Measured: the normal never left vertical
            // for the whole run.
            //
            // The contact normals do know. The capsule is physically touching the fillet
            // (that is what makes it climb at all), those contacts are already captured
            // and already filtered to the interior layer, and a contact normal is the
            // surface answering back rather than a cast guessing at it. Taking the
            // candidate that deviates FURTHEST from the current frame is what makes this
            // a transition detector: agreeing contacts (riding a wall you are already
            // glued to) deviate by zero and change nothing.
            //
            // It stays safe because it feeds the SAME RotateTowards cap below — a contact
            // cannot snap the frame, only pull it at glueNormalTurnRate like everything
            // else, and the next tick's cast gets a vote too.
            Vector3 reseat = GlueContactReseat();
            if (reseat != Vector3.zero &&
                Vector3.Angle(reseat, _glueNormal) > Vector3.Angle(target, _glueNormal))
            {
                target = reseat;
                found = true;
            }

            // Touching the surface counts as finding it. Without this the grace window
            // could expire mid-transition — exactly when the casts are least useful and
            // the contacts are most certain.
            if (found) _glueLostTimer = 0f;
            else _glueLostTimer += dt;

            if (_glueLostTimer > glueLostGrace) { PeelGlue(); return false; }
            // TANGENT speed, not total. Any into-surface component an external write left
            // behind (an impulse, a SetVelocity, a collision the tail has not projected
            // yet) inflates the total and would hold glue on for a body that has stopped
            // travelling along the surface. Checked every tick, hit or miss.
            Vector3 tangent = _velocity - _glueNormal * Vector3.Dot(_velocity, _glueNormal);
            if (tangent.magnitude < glueDropSpeed) { PeelGlue(); return false; }

            Vector3 rotated = Vector3.RotateTowards(
                _glueNormal, target,
                Mathf.Max(glueNormalTurnRate, 0f) * Mathf.Deg2Rad * dt, 0f);
            if (rotated.sqrMagnitude < 0.0001f) return true;
            rotated = rotated.normalized;

            Quaternion frame = Quaternion.FromToRotation(_glueNormal, rotated);
            Vector3 carried = frame * _velocity;
            _velocity = Vector3.Lerp(_velocity, carried, Mathf.Clamp01(glueCarryover));
            _glueNormal = rotated;
            return true;
        }

        /// <summary>
        /// The grounded ski branch, transcribed into the surface frame. Same order, same
        /// constants, read against <c>_glueNormal</c> instead of world up:
        /// normal component cancelled outright (the constraint is hard), gravity scaled
        /// by <see cref="glueGravityFactor"/> and projected tangent, the wish push, the
        /// slope-shaped grip damp, then the carve.
        ///
        /// <para>Two deliberate differences. The grip damp applies to the WHOLE velocity
        /// rather than x/z: on a wall the tangent plane is vertical, so damping only the
        /// horizontal components would brake a wall ride sideways and leave a vertical
        /// climb untouched. And the wish frame is built from the ROOT transform, never
        /// the camera rig — the rig carries the presentation tilt, and a tilt feeding
        /// back into the movement frame is a feedback loop that spins the player.</para>
        /// </summary>
        void GluedSkiMove(float dt)
        {
            Vector3 n = _glueNormal;
            _skiing = true;
            _diving = false;
            _diveRamp = diveRampTime > 0f
                ? Mathf.Max(0f, _diveRamp - dt / diveRampTime)
                : 0f;

            // Hard constraint: no velocity into or out of the surface.
            _velocity -= n * Vector3.Dot(_velocity, n);

            if (glueGravityFactor != 0f)
            {
                Vector3 g = Vector3.down * (gravity * glueGravityFactor);
                _velocity += (g - n * Vector3.Dot(g, n)) * dt;
            }

            Vector3 wish = GlueWishDir(n);
            if (wish != Vector3.zero)
                _velocity += wish * (armor.runSpeed * skiWishdirPush * dt);

            // Surface thrust: the same Space intent and energy pool as the jet, redirected
            // into the constrained tangent while Shift owns glue. It follows existing
            // momentum rather than wish input, so steering remains the carve's job and a
            // player cannot rotate ninety degrees merely by pressing the accelerator.
            float tangentSpeed = _velocity.magnitude;
            if (skiHeld && spaceHeld && tangentSpeed > 0.001f &&
                tangentSpeed < glueThrustCap && _energy != null && !_energy.IsStarved)
            {
                float fraction = _energy.DrainUpTo(armor.jetEnergyDrain * dt);
                if (fraction > 0f)
                {
                    float gain = Mathf.Min(
                        Mathf.Max(0f, glueThrustAcceleration) * fraction * dt,
                        Mathf.Max(0f, glueThrustCap - tangentSpeed));
                    _velocity += _velocity / tangentSpeed * gain;
                }
            }

            float grip = Mathf.Lerp(skiGripSteep, skiGripFlat,
                Mathf.Pow(Mathf.Abs(n.y), skiGripCurve));
            if (wish != Vector3.zero && _velocity.magnitude > carveMinSpeed)
            {
                float alignment = Mathf.Clamp01(
                    Vector3.Dot(_velocity.normalized, wish));
                grip *= 1f - skiCleanlineGripRelief * alignment;
            }
            _velocity *= Mathf.Exp(-armor.skiFriction * grip * dt);

            GlueCarve(wish, n, dt);
        }

        /// <summary>
        /// Wish direction in the SURFACE frame, built from the root transform's own
        /// facing and projected into the tangent plane. Facing straight into the surface
        /// leaves no projection at all, in which case the current heading is the honest
        /// answer rather than a direction invented out of a degenerate cross product.
        /// </summary>
        Vector3 GlueWishDir(Vector3 n)
        {
            if (moveInput.sqrMagnitude <= 0.001f) return Vector3.zero;

            Vector3 fwd = transform.forward - n * Vector3.Dot(transform.forward, n);
            if (fwd.sqrMagnitude < 0.0001f)
            {
                fwd = _velocity - n * Vector3.Dot(_velocity, n);
                if (fwd.sqrMagnitude < 0.0001f) return Vector3.zero;
            }
            fwd = fwd.normalized;
            Vector3 right = Vector3.Cross(n, fwd);
            if (right.sqrMagnitude < 0.0001f) return Vector3.zero;
            right = right.normalized;

            // Same handedness as the world-up wish frame above: for n = up and the root
            // facing +Z, Cross(n, fwd) is +X, which is exactly transform.right.
            Vector3 wish = fwd * moveInput.y + right * moveInput.x;
            return wish.sqrMagnitude > 0.0001f ? wish.normalized : Vector3.zero;
        }

        /// <summary>
        /// <see cref="ApplyCarve"/> about the surface normal instead of world up:
        /// rotate velocity toward the wish direction at a capped rate while PRESERVING
        /// magnitude. No pump term — the pump exists to trade a hill's potential energy
        /// for speed, and an interior surface with gravity scaled to zero has none to
        /// spend. Adding one here would be a free speed generator on a flat wall.
        /// </summary>
        void GlueCarve(Vector3 wish, Vector3 n, float dt)
        {
            if (wish == Vector3.zero) return;
            float speed = _velocity.magnitude;
            if (speed <= carveMinSpeed) return;

            Vector3 cur = _velocity / speed;
            float capDeg = Mathf.Min(
                carveTurnRate, carveLatAccel / Mathf.Max(speed, 1f)) *
                Mathf.Rad2Deg * dt;
            float stepDeg = Mathf.Clamp(
                Vector3.SignedAngle(cur, wish, n), -capDeg, capDeg);
            _velocity = Quaternion.AngleAxis(stepDeg, n) * cur * speed;
        }

        /// <summary>
        /// Put the capsule back onto the interior surface after the Move, along the glue
        /// normal, using the capsule support function as the target.
        ///
        /// <para>The excess-only rule is <see cref="SnapToSurface"/>'s, for the same
        /// reason: correcting toward zero would drive the capsule into every wall it
        /// rides. The MAX-gap case is different though — here it is the CREST MOMENT.
        /// Running off the convex lip of a loop or the end of a wall means the surface is
        /// suddenly further away than any snap should close, and the right answer is to
        /// let go with the full velocity you earned, not to yank the body back.</para>
        /// </summary>
        void GlueResolve()
        {
            Vector3 centre = GlueCentre();
            float reach = GlueRestingGap(_glueNormal) + glueSnapMaxGap + 0.5f;
            if (!GlueSample(centre, -_glueNormal, reach, out Vector3 surface, out float gap))
                return; // grace window owns the miss; HoldGlue decides on the next tick

            // The resting gap belongs to the surface we just MEASURED, not to the frame we
            // are still rotating toward it. Mid-transition the two disagree by exactly the
            // lag the turn-rate cap creates, and pairing a gap measured along the fillet's
            // normal with a resting gap computed for the floor's makes the snap fight the
            // capsule up the very curve it is supposed to be following.
            float excess = gap - GlueRestingGap(surface);
            if (Mathf.Abs(excess) > glueSnapMaxGap) { PeelGlue(); return; }
            if (Mathf.Abs(excess) < surfaceSnapDeadband) return;

            // `gap` and the resting support above were both measured in `surface`'s
            // frame. Correct in that same frame. Using the older, turn-rate-lagged
            // `_glueNormal` makes the resolver push partly along the fillet instead of
            // toward it; the upright capsule then wedges at the first steep panel even
            // though its velocity continues rotating correctly.
            _controller.Move(-surface * excess);
        }

        /// <summary>Let go, keeping the full velocity, and hold the re-grab off.</summary>
void PeelGlue()
        {
            if (!_glued)
            {
                _glueSurfacePoint = default;
                _glueSurfaceColliderId = default;
                _glueLostTimer = 0f;
                return;
            }

            _glued = false;
            _glueLostTimer = 0f;
            _glueLockoutTimer = glueReattachLockout;
            _glueSurfacePoint = default;
            _glueSurfaceColliderId = default;
        }

        /// <summary>Full reset — teleport, state restore, respawn.</summary>
        void ClearGlue()
        {
            _glued = false;
            _glueNormal = Vector3.up;
            _glueLostTimer = 0f;
            _glueSurfacePoint = default;
            _glueSurfaceColliderId = default;

            _glueLockoutTimer = 0f;
            _glueContactCount = 0;
        }

        /// <summary>
        /// One engage candidate: cast, reject anything further away than a body could be
        /// resting on, and keep it only if it carries MORE tangent speed than the best so
        /// far. Ranking by tangent speed rather than by proximity is what makes a wall you
        /// are running along beat a floor you are barely brushing.
        /// </summary>
        void ConsiderGlueCast(
            Vector3 centre, Vector3 dir, float reach,
            ref Vector3 best, ref float bestTangent)
        {
            if (!GlueSample(centre, dir, reach, out Vector3 n, out float gap)) return;
            if (gap > GlueRestingGap(n) + glueSnapMaxGap) return;
            if (!GlueTraversalSpeed(n, out float tangent)) return;
            if (tangent < bestTangent) return;
            bestTangent = tangent;
            best = n;
        }

        /// <summary>
        /// The ENGAGE speed rule, in one place because both candidate sources use it:
        /// enough tangent speed to count as momentum, AND enough of it going somewhere
        /// other than DOWN.
        ///
        /// <para><b>Why the second half exists.</b> The tangent test alone is satisfied by
        /// free fall. A player who peels off a wall for being too slow is still within the
        /// capsule's resting gap of it, and gravity hands them 13 m/s of perfectly
        /// tangent speed inside the re-attach lockout — so the wall grabs them again, and
        /// because glue zeroes gravity they then hang there descending at a constant rate
        /// forever. That is a climbing mechanic this game does not have, arrived at by
        /// accident. Requiring <see cref="glueDropSpeed"/> of NON-VERTICAL tangent speed
        /// says the rule out loud: glue is traversal, not descent. It costs nothing on a
        /// real approach — a wall ride, a ceiling run and a quarter-pipe entry are all
        /// horizontal by definition — and it is an ENGAGE gate only, so a rider already
        /// glued may climb straight up a wall until <see cref="glueDropSpeed"/> stops
        /// them.</para>
        /// </summary>
        bool GlueTraversalSpeed(Vector3 n, out float tangentSpeed)
        {
            Vector3 tangent = _velocity - n * Vector3.Dot(_velocity, n);
            tangentSpeed = tangent.magnitude;
            if (tangentSpeed < glueMinSpeed) return false;
            return MathsUtil.Horizontal(tangent).magnitude >= glueDropSpeed;
        }

        /// <summary>
        /// The most-deviating interior-layer contact normal from the previous Move, or
        /// zero when nothing useful was touched. See the call site in
        /// <see cref="HoldGlue"/> for why a touched surface outranks a cast one.
        ///
        /// <para>Two gates. A contact we are not travelling along is not a surface to
        /// transition onto, so it must carry <see cref="glueDropSpeed"/> of tangent speed.
        /// And a normal more than <see cref="MaxReseatDegrees"/> from the current frame is
        /// something we ran INTO — a pillar, the far wall of a channel, the end of a
        /// tube — not a continuation of the surface under us; following it would spin the
        /// frame through the geometry instead of around it.</para>
        /// </summary>
        Vector3 GlueContactReseat()
        {
            const float MaxReseatDegrees = 100f;
            const float MinReseatDegrees = 0.5f;

            Vector3 best = Vector3.zero;
            float bestDeviation = MinReseatDegrees;
            for (int i = 0; i < _glueContactCount; i++)
            {
                Vector3 candidate = _glueContactNormals[i];
                if (candidate.sqrMagnitude < 0.0001f) continue;
                candidate = candidate.normalized;

                Vector3 tangent = _velocity - candidate * Vector3.Dot(_velocity, candidate);
                if (tangent.magnitude < glueDropSpeed) continue;

                float deviation = Vector3.Angle(candidate, _glueNormal);
                if (deviation > MaxReseatDegrees || deviation <= bestDeviation) continue;
                bestDeviation = deviation;
                best = candidate;
            }
            return best;
        }
    }
}
