using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Tarsiege
{
    /// <summary>
    /// World-space, advected jet ribbon. One point ring drives a soft envelope and
    /// a coincident additive core, keeping both layers registered as the tail curls.
    /// The point spine advects only smooth velocities (inherited carrier + decaying
    /// exhaust); turbulence and sway are BOUNDED DISPLACEMENTS evaluated at build
    /// time. An earlier model integrated noise velocity and contained the random walk
    /// with a hard conical clamp — the straight runs and creases of that projection
    /// are what made the streams read as electricity instead of drapery.
    ///
    /// Exhaust is LEFT IN THE WORLD: a point inherits the emitter velocity it was
    /// born with and then sheds it to drag, so it can only ever fall behind the
    /// nozzle. An earlier model advected every live point by the emitter's CURRENT
    /// velocity, which inverted the trail under any deceleration — and gravity
    /// decelerates every climb, so jetting upward drew the stream upward, ahead of
    /// the player. Never reintroduce a live-velocity term here.
    /// </summary>
    [DefaultExecutionOrder(175)]
    [DisallowMultipleComponent]
    public sealed class RibbonTrail : MonoBehaviour
    {
        [Serializable]
        public struct Point
        {
            public Vector3 worldPos;
            public float birthTime;
            public Vector3 emitVelocity;
            public Vector3 carrierVelocity;
            public Vector3 surfacePoint;
            public Vector3 surfaceNormal;
            public Transform surfaceTransform;
            public Vector3 surfaceLocalPoint;
            public Vector3 surfaceLocalNormal;
            public Vector3 surfaceLocalWorldPosition;
            public bool surfaceContact;

            public float groundY;
            public float pathDistance;
            public uint seed;
            public WakeExpression expression;
        }

        static readonly List<RibbonTrail> ActiveInteractionRibbons =
            new List<RibbonTrail>(256);

        const MeshUpdateFlags UploadFlags =
            MeshUpdateFlags.DontRecalculateBounds |
            MeshUpdateFlags.DontValidateIndices |
            MeshUpdateFlags.DontNotifyMeshUsers;

        [Header("Shared geometry")]
        [SerializeField] MeshFilter envelopeFilter;
        [SerializeField] MeshRenderer envelopeRenderer;
        [SerializeField] MeshFilter coreFilter;
        [SerializeField] MeshRenderer coreRenderer;
        [SerializeField] MeshFilter distortionFilter;
        [SerializeField] MeshRenderer distortionRenderer;

        [Header("Emission")]
        [SerializeField, Min(8)] int maxPoints = 384;
        [SerializeField, Min(0.1f)] float lifetime = 8f;
        [SerializeField, Min(0.001f)] float minVertexDistance = 0.35f;
        [SerializeField, Min(0.005f)] float maxInterval = 0.06f;
        [SerializeField, Min(0f)] float exhaustSpeed = 7.5f;

        [Header("Advection")]
        [SerializeField, Min(0f)] float buoyancy = 0f;
        [SerializeField, Min(0f)] float drag = 1.35f;
        // Rate at which a point sheds the emitter velocity it inherited at birth.
        // Lower = the plume coasts further before the air takes it; it can never
        // coast faster than the emitter, which is what keeps the trail behind.
        [SerializeField, Min(0f)] float carrierDrag = 1.6f;
        // Emission positions are EMA-filtered over ~2 frames: pod-gimbal jitter
        // must never be written into the permanent point history. The rendered
        // head is stitched to the exact live nozzle, so nothing visibly lags.
        [SerializeField, Min(0f)] float nozzleSmoothing = 0.10f;
        [SerializeField] uint fieldSeed = 1u;

        [Header("Turbulence (bounded displacement)")]
        // Amplitudes are hard bounds by construction, which is what lets the tail
        // live without a containment clamp. The braid frequency is radians per metre
        // of traveled route, so the helix keeps the same spatial pitch at every speed.
        [SerializeField, Min(0f)] float turbulenceAmplitude = 0.55f;
        [SerializeField, Min(0.01f)] float turbulenceScale = 0.33f;
        [SerializeField, Min(0f)] float turbulenceEvolve = 0.16f;
        [SerializeField, Min(0f)] float swayAmplitude = 0.22f;
        [SerializeField, Min(0f)] float swayFrequency = 2.3f;
        [SerializeField, Min(0f)] float swayTravel = 1.5f;
        [SerializeField, Range(0.05f, 1f)] float displacementRamp = 0.38f;

        [Header("Terrain hugging")]
        [SerializeField, Min(0.05f)] float hugHeight = 0.9f;
        [SerializeField, Min(0f)] float groundVerticalDamping = 8f;
        [SerializeField, Min(1f)] float groundCurlBoost = 1.8f;
        [SerializeField, Min(0f)] float groundClearance = 0.025f;
        [SerializeField] bool vortexMode;

        [Header("Shape")]
        [SerializeField] float envelopeWidth = 0.6375f;
        [SerializeField] float coreWidth = 0.103f;
        [SerializeField, Range(2, 8)] int curveSubdivisions = 6;
        [SerializeField] AnimationCurve widthOverAge = new AnimationCurve(
            new Keyframe(0f, 0.15f), new Keyframe(0.05f, 0.34f),
            new Keyframe(0.12f, 0.95f),
            new Keyframe(0.58f, 1.22f), new Keyframe(1f, 0f));
        [SerializeField] float rollDegrees = 0f;
        [SerializeField] float braidPhaseDegrees;

        [Header("Heat distortion")]
        [SerializeField] float distortionWidth = 1.8f;

        [Header("Camera proximity fade")]
        [SerializeField, Min(0f)] float cameraFadeNear = 3f;
        [SerializeField, Min(0f)] float cameraFadeFar = 8f;

        [Header("Spectral dispersion")]
        [SerializeField, Range(0f, 1f)] float rainbowStart = 0.45f;
        [SerializeField, Range(0f, 2f)] float dispersion = 1.05f;
        [SerializeField, Range(0f, 0.25f)] float edgeHueShift = 0.055f;
        [SerializeField] Color teamColor = new Color(0.04f, 0.75f, 1f, 1f);
        [SerializeField] Color accentColor = new Color(0.66f, 1f, 0.88f, 1f);

        // Per-instance, not static: a static would survive the disabled domain
        // reload and leak a dead camera from one play session into the next.
        Camera _viewCamera;
        float _exhaustKick;
        float _rollPhaseOffset;
        float _afterburner01;
        int _lodSubdivisions;
        WakeQualityTier _qualityTier = WakeQualityTier.Hero;
        float _qualityPointDistanceScale = 1f;
        float _qualityIntervalScale = 1f;
        float _qualityMeshInterval;
        float _qualityMeshPhase;
        float _qualityLifetimeScale = 1f;
        float _qualityBraidScale = 1f;
        bool _qualitySurfaceResponse = true;
        bool _qualityParticles = true;
        bool _qualityDistortion = true;
        float _stateEnvelopeScale = 1f;
        float _stateCoreScale = 1f;
        float _stateTurbulenceScale = 1f;
        float _stateLifetimeScale = 1f;
        float _stateHeat = 1f;
        WakeClassStyle _classStyle;
        WakeExpression _currentExpression = WakeExpression.Healthy;
        int _emitterIndex;
        int _emitterCount = 1;
        float _emitterLateralSign;
        float _emitterPhase;
        float _interactionRadius = 1.35f;
        float _interactionStrength = 0.72f;
        JetpackVisualController _owner;
        bool _keyCarrier;
        Color _keyCoreColor = new Color(0.82f, 0.74f, 1f, 1f);
        float _keyCoreBlend;
        bool _surfaceContact;
        Vector3 _surfacePoint;
        Vector3 _surfaceNormal = Vector3.up;
        Transform _surfaceTransform;
        Vector3 _surfaceLocalPoint;
        Vector3 _surfaceLocalNormal = Vector3.up;

        bool _lodSkipDisplacement;

        Point[] _points;
        Vector3[] _scratchPositions;
        float[] _scratchBirths;
        WakeExpression[] _scratchExpressions;
        Vector3[] _controlTangents;
        Vector3[] _renderPositions;
        float[] _renderBirthTimes;
        WakeExpression[] _renderExpressions;
        Vector3[] _tangents;
        Vector3[] _frames;
        Vector3[] _envelopeVertices;
        Vector3[] _coreVertices;
        Vector3[] _distortionVertices;
        Vector3[] _normals;
        Color[] _envelopeColors;
        Color[] _coreColors;
        Color[] _distortionColors;
        Vector2[] _uvs;
        int[] _triangles;
        Mesh _envelopeMesh;
        Mesh _coreMesh;
        Mesh _distortionMesh;
        int _head;
        int _count;
        int _uploadedPointCount = -1;
        int _renderCount;
        bool _emitting;
        bool _hasLastEmitterPosition;
        Vector3 _lastEmitterPosition;
        Vector3 _sourceVelocity;
        Vector3 _exhaustDirection;
        Vector3 _smoothedEmitter;
        bool _hasSmoothedEmitter;
        Vector3 _liveEmitterPosition;
        bool _liveEmitterValid;
        Vector3 _lastEmissionPosition;
        bool _hasLastEmissionPosition;
        float _emittedDistance;
        float _lastEmitTime = float.NegativeInfinity;
        float _lastMeshBuildTime = float.NegativeInfinity;
        float _speed01;
        float _groundEffect;
        float _teamHue;
        float _teamSaturation;
        float _teamValue = 1f;
        uint _sequence;

        public int LivePointCount => _count;
        public float Lifetime => lifetime;
        public float ExhaustSpeed => exhaustSpeed;
        public float Buoyancy => buoyancy;
        public float EnvelopeWidth => envelopeWidth;
        public float CoreWidth => coreWidth;
        public int CurveSubdivisions => curveSubdivisions;
        public int MaxPoints => maxPoints;
        public float RollDegrees => rollDegrees;
        public float BraidPhaseDegrees => braidPhaseDegrees;
        public float GroundHugHeight => hugHeight;
        public bool VortexMode => vortexMode;
        public WakeQualityTier QualityTier => _qualityTier;
        public float EffectiveLifetime => lifetime * _stateLifetimeScale *
            _qualityLifetimeScale * Mathf.Max(0.4f,
                _classStyle.persistence > 0f ? _classStyle.persistence : 1f);
        public bool SurfaceContact => _surfaceContact;
        public bool ParticlesAllowed => _qualityParticles;

        public bool Emitting => _emitting;
        public Mesh EnvelopeMesh => _envelopeMesh;
        public Mesh CoreMesh => _coreMesh;
        public int EmitterIndex => _emitterIndex;
        public int EmitterCount => _emitterCount;
        public WakeExpression CurrentExpression => _currentExpression;

        public void Configure(
            MeshFilter envelope, MeshRenderer envelopeRender,
            MeshFilter core, MeshRenderer coreRender, uint seed = 1u)
        {
            envelopeFilter = envelope;
            envelopeRenderer = envelopeRender;
            coreFilter = core;
            coreRenderer = coreRender;
            fieldSeed = seed == 0u ? 1u : seed;
            if (Application.isPlaying) EnsureMeshes();
        }

        /// <summary>
        /// Applies the approved long Wake profile. Keeping this in code prevents a
        /// Player prefab re-forge or an older serialized prefab from restoring the
        /// short exhaust plume that preceded the braided movement ribbon.
        /// </summary>
        public void ConfigureMainExhaust()
        {
            vortexMode = false;
            if (isActiveAndEnabled && !ActiveInteractionRibbons.Contains(this))
                ActiveInteractionRibbons.Add(this);
            lifetime = 4.8f;
            maxPoints = 384;
            minVertexDistance = 0.45f;
            maxInterval = 0.075f;
            exhaustSpeed = 2.0f;
            buoyancy = 0f;
            drag = 0.75f;
            carrierDrag = 0.48f;
            turbulenceAmplitude = 0.16f;
            turbulenceScale = 0.45f;
            turbulenceEvolve = 0.08f;
            swayAmplitude = 1.30f;
            swayFrequency = 0.285f;
            swayTravel = 0.8f;
            displacementRamp = 0.075f;
            envelopeWidth = 1.15f;
            coreWidth = 0.18f;
            curveSubdivisions = 6;
            rollDegrees = 0f;
            braidPhaseDegrees = BraidPhaseForName(name);
            rainbowStart = 0.42f;
            dispersion = 0.22f;
            edgeHueShift = 0.035f;
            widthOverAge = new AnimationCurve(
                new Keyframe(0f, 0.38f),
                new Keyframe(0.035f, 0.68f),
                new Keyframe(0.10f, 0.92f),
                new Keyframe(0.72f, 1.05f),
                new Keyframe(0.92f, 0.58f),
                new Keyframe(1f, 0f));
            _points = null;
            if (Application.isPlaying) EnsureMeshes();
        }

        static float BraidPhaseForName(string ribbonName)
        {
            if (ribbonName.EndsWith("_LR", StringComparison.Ordinal)) return 270f;
            if (ribbonName.EndsWith("_LL", StringComparison.Ordinal)) return 90f;
            if (ribbonName.EndsWith("_UR", StringComparison.Ordinal) ||
                ribbonName.EndsWith("_R", StringComparison.Ordinal)) return 180f;
            return 0f;
        }

        public void SetEmitting(bool value, bool clear = false)
        {
            bool restarting = value && !_emitting && _count > 0;
            if (clear || restarting) ClearRibbon();
            _emitting = value;
            if (!value)
            {
                _hasLastEmitterPosition = false;
                _hasLastEmissionPosition = false;
            }
        }

        public void SetMotion(float normalizedSpeed, Vector3 worldVelocity)
        {
            SetMotion(normalizedSpeed, worldVelocity, transform.forward);
        }

        public void SetMotion(
            float normalizedSpeed, Vector3 worldVelocity, Vector3 worldExhaustDirection)
        {
            _speed01 = Mathf.Clamp01(normalizedSpeed);
            _sourceVelocity = worldVelocity;
            _exhaustDirection = worldExhaustDirection.sqrMagnitude > 0.000001f
                ? worldExhaustDirection.normalized
                : transform.forward;
        }

        public void SetViewCamera(Camera camera)
        {
            _viewCamera = camera;
        }

        public void SetTeamColor(Color color)
        {
            SetWakePalette(color, Color.Lerp(color, Color.white, 0.56f));
        }

        public void SetWakePalette(Color color, Color accent)
        {
            float max = Mathf.Max(color.r, Mathf.Max(color.g, color.b));
            teamColor = max > 1f ? color / max : color;
            teamColor.a = 1f;
            float accentMax = Mathf.Max(accent.r, Mathf.Max(accent.g, accent.b));
            accentColor = accentMax > 1f ? accent / accentMax : accent;
            accentColor.a = 1f;
            Color.RGBToHSV(teamColor,
                out _teamHue, out _teamSaturation, out _teamValue);
        }

        public void SetGroundEffect(float proximity)
        {
            _groundEffect = Mathf.Clamp01(proximity);
        }

        public void SetJerk(float jerkMagnitude)
        {
            _exhaustKick = Mathf.Max(_exhaustKick, Mathf.Clamp01(jerkMagnitude / 120f));
        }

        public void SetRollPhaseOffset(float degrees)
        {
            _rollPhaseOffset = degrees;
        }

        public void SetAfterburner(float intensity)
        {
            _afterburner01 = Mathf.Clamp01(intensity);
        }

        public void SetFrameCharacter(in WakeClassStyle style)
        {
            _classStyle = style;
            if (_classStyle.physicalWingCount <= 0)
                _classStyle.physicalWingCount =
                    style.tier == JetpackArmorTier.Heavy ? 2 : 4;
            if (_classStyle.elasticity <= 0f) _classStyle.elasticity = 1f;
            if (_classStyle.persistence <= 0f) _classStyle.persistence = 1f;
            if (_classStyle.compression <= 0f) _classStyle.compression = 1f;
            if (_classStyle.eventPulse <= 0f) _classStyle.eventPulse = 1f;
        }

        /// <summary>
        /// Identifies the real hardware source for this strand. This never creates
        /// presentation-only trails; it only lets the recorded ribbon distinguish an
        /// inner wing from an outer wing while turning.
        /// </summary>
        public void SetEmitterSignature(
            int emitterIndex, int emitterCount, float lateralSign)
        {
            _emitterCount = Mathf.Max(1, emitterCount);
            _emitterIndex = Mathf.Clamp(emitterIndex, 0, _emitterCount - 1);
            _emitterLateralSign = Mathf.Clamp(lateralSign, -1f, 1f);
            _emitterPhase = _emitterIndex / (float)_emitterCount *
                Mathf.PI * 2f;
        }

        public void SetExpression(
            in WakeExpression expression, float interactionRadius,
            float interactionStrength)
        {
            _currentExpression = expression;
            _currentExpression.signedTurn = Mathf.Clamp(
                _currentExpression.signedTurn, -1f, 1f);
            _currentExpression.braking = Mathf.Clamp01(
                _currentExpression.braking);
            _currentExpression.launch = Mathf.Clamp01(_currentExpression.launch);
            _currentExpression.energy = Mathf.Clamp01(_currentExpression.energy);
            _currentExpression.damage = Mathf.Clamp01(_currentExpression.damage);
            _currentExpression.interference = Mathf.Clamp01(
                _currentExpression.interference);
            _interactionRadius = Mathf.Max(0.1f, interactionRadius);
            _interactionStrength = Mathf.Max(0f, interactionStrength);
        }

        public void SetPresentation(
            in WakeStateStyle style,
            in WakeQualitySettings quality,
            float frameWidth,
            bool keyCarrier,
            Color keyCoreColor,
            float keyPulse)
        {
            _stateEnvelopeScale = Mathf.Max(0f, style.envelopeWidth) *
                Mathf.Max(0.1f, frameWidth) *
                Mathf.Clamp(quality.widthScale > 0f ? quality.widthScale : 1f,
                    0.1f, 1f);
            _stateCoreScale = Mathf.Max(0f, style.coreWidth) *
                Mathf.Lerp(0.96f, 1.05f, Mathf.Clamp01(style.heat));
            _stateTurbulenceScale = Mathf.Max(0f, style.turbulence);
            _stateLifetimeScale = Mathf.Max(0.1f, style.lifetime);
            _stateHeat = Mathf.Max(0f, style.heat);
            _qualityTier = quality.tier;
            _qualityPointDistanceScale = Mathf.Max(1f, quality.pointDistanceScale);
            _qualityIntervalScale = Mathf.Max(1f, quality.intervalScale);
            _qualityMeshInterval = quality.meshHz >= 59f
                ? 0f : 1f / Mathf.Max(1f, quality.meshHz);
            uint cadenceHash = unchecked((uint)GetEntityId().GetHashCode() * 2654435761u);
            _qualityMeshPhase = _qualityMeshInterval *
                ((cadenceHash & 1023u) / 1024f);
            _qualityLifetimeScale = Mathf.Clamp(quality.lifetimeScale, 0.1f, 1f);
            _qualityBraidScale = Mathf.Clamp01(quality.braidScale);
            _qualitySurfaceResponse = quality.surfaceResponse;
            _qualityParticles = quality.particles;
            _qualityDistortion = quality.distortion;
            _lodSubdivisions = Mathf.Clamp(quality.subdivisions, 2, curveSubdivisions);
            _lodSkipDisplacement = _qualityBraidScale <= 0.001f;
            _keyCarrier = keyCarrier;
            _keyCoreColor = keyCoreColor;
            _keyCoreBlend = keyCarrier ? Mathf.Clamp01(keyPulse) : 0f;

            bool visible = quality.tier != WakeQualityTier.Culled;
            if (envelopeRenderer != null) envelopeRenderer.enabled = visible;
            if (coreRenderer != null) coreRenderer.enabled = visible;
            if (distortionRenderer != null)
                distortionRenderer.enabled = visible && quality.distortion &&
                    _stateHeat > 0.78f;
        }

        public void SetSurfaceContact(
            bool valid, Vector3 point, Vector3 normal)
        {
            SetSurfaceContact(valid, point, normal, null);
        }

        public void SetSurfaceContact(
            bool valid, Vector3 point, Vector3 normal, Transform surfaceTransform)
        {
            _surfaceContact = valid && IsFinite(normal) &&
                normal.sqrMagnitude > 0.000001f;
            _surfacePoint = point;
            _surfaceNormal = _surfaceContact ? normal.normalized : Vector3.up;
            _surfaceTransform = _surfaceContact ? surfaceTransform : null;
            if (_surfaceTransform != null)
            {
                _surfaceLocalPoint = _surfaceTransform.InverseTransformPoint(
                    _surfacePoint);
                _surfaceLocalNormal = _surfaceTransform.InverseTransformDirection(
                    _surfaceNormal).normalized;
            }
            else
            {
                _surfaceLocalPoint = _surfacePoint;
                _surfaceLocalNormal = _surfaceNormal;
            }
            if (_surfaceContact) _groundEffect = 1f;
        }

        static void RefreshSurface(ref Point point)
        {
            if (!point.surfaceContact || point.surfaceTransform == null) return;
            point.surfacePoint = point.surfaceTransform.TransformPoint(
                point.surfaceLocalPoint);
            Vector3 normal = point.surfaceTransform.TransformDirection(
                point.surfaceLocalNormal);
            if (IsFinite(normal) && normal.sqrMagnitude > 0.000001f)
                point.surfaceNormal = normal.normalized;
            point.worldPos = point.surfaceTransform.TransformPoint(
                point.surfaceLocalWorldPosition);
        }

        static void StoreDynamicSurfacePosition(ref Point point)
        {
            if (!point.surfaceContact || point.surfaceTransform == null) return;
            point.surfaceLocalWorldPosition =
                point.surfaceTransform.InverseTransformPoint(point.worldPos);
        }

        static bool IsFinite(Vector3 value)
        {
            return !float.IsNaN(value.x) && !float.IsInfinity(value.x) &&
                !float.IsNaN(value.y) && !float.IsInfinity(value.y) &&
                !float.IsNaN(value.z) && !float.IsInfinity(value.z);
        }


        public void ConfigureDistortion(MeshFilter filter, MeshRenderer renderer)
        {
            distortionFilter = filter;
            distortionRenderer = renderer;
            if (Application.isPlaying) EnsureMeshes();
        }

        /// <summary>Applies the short, tight helical profile used at ski speed.</summary>
        public void ConfigureWingtipVortex()
        {
            vortexMode = true;
            ActiveInteractionRibbons.Remove(this);
            lifetime = 1.1f;
            maxPoints = 128;
            exhaustSpeed = 3.2f;
            turbulenceAmplitude = 0.35f;
            turbulenceScale = 1.1f;
            turbulenceEvolve = 0.4f;
            swayAmplitude = 0.18f;
            swayFrequency = 7.5f;
            swayTravel = 9f;
            displacementRamp = 0.25f;
            // A shed vortex loses the wing's speed fast; it is a mark in the air,
            // not a plume that coasts.
            carrierDrag = 2.8f;
            envelopeWidth = 0.08f;
            coreWidth = 0.045f;
            // One turn, not two: a fast-twisting flat strip strobes every time it
            // sweeps edge-on, which read as flicker at ski speed.
            rollDegrees = 360f;
            _points = null;
            EnsureMeshes();
        }

        public void ClearRibbon()
        {
            _head = 0;
            _count = 0;
            _renderCount = 0;
            _uploadedPointCount = -1;
            _hasLastEmitterPosition = false;
            _hasSmoothedEmitter = false;
            _liveEmitterValid = false;
            _hasLastEmissionPosition = false;
            _emittedDistance = 0f;
            _lastEmitTime = float.NegativeInfinity;
            _lastMeshBuildTime = _qualityMeshInterval > 0f
                ? -_qualityMeshInterval + _qualityMeshPhase
                : float.NegativeInfinity;
            if (_envelopeMesh != null) _envelopeMesh.Clear(false);
            if (_coreMesh != null) _coreMesh.Clear(false);
            if (_distortionMesh != null) _distortionMesh.Clear(false);
        }

        void Awake()
        {
            // Prefabs baked before the displacement fields existed deserialize
            // them at main-ribbon defaults; the vortex profile is authoritative
            // and idempotent, so re-apply it rather than trusting stale bakes.
            if (vortexMode) ConfigureWingtipVortex();
            else ConfigureMainExhaust();
            EnsureMeshes();
        }

        void OnEnable()
        {
            EnsureMeshes();
            _owner = GetComponentInParent<JetpackVisualController>();
            if (!vortexMode && !ActiveInteractionRibbons.Contains(this))
                ActiveInteractionRibbons.Add(this);
        }

        void OnDisable()
        {
            _emitting = false;
            _hasLastEmitterPosition = false;
            ActiveInteractionRibbons.Remove(this);
        }

        void OnDestroy()
        {
            ActiveInteractionRibbons.Remove(this);
            DestroyMesh(_envelopeMesh);
            DestroyMesh(_coreMesh);
            DestroyMesh(_distortionMesh);
        }

        void LateUpdate()
        {
            PresentationTick(Time.time, Mathf.Min(Time.deltaTime, 0.05f));
        }

        /// <summary>
        /// Advances bounded Wake presentation. Public for deterministic scale and
        /// allocation fixtures; gameplay uses LateUpdate and never supplies its own time.
        /// </summary>
        public void PresentationTick(float now, float dt)
        {
            EnsureMeshes();
            dt = Mathf.Clamp(dt, 0f, 0.05f);
            Vector3 emitterPosition = transform.position;
            _liveEmitterPosition = emitterPosition;
            _liveEmitterValid = true;
            if (!_emitting || !_hasSmoothedEmitter || nozzleSmoothing <= 0f || dt <= 0f)
                _smoothedEmitter = emitterPosition;
            else
                _smoothedEmitter = Vector3.Lerp(_smoothedEmitter, emitterPosition,
                    1f - Mathf.Exp(-dt / nozzleSmoothing));
            _hasSmoothedEmitter = true;

            RetireExpired(now);
            if (_qualityTier >= WakeQualityTier.Near)
                Advect(now, dt);
            if (_emitting && _qualityTier != WakeQualityTier.Culled &&
                ShouldEmit(_smoothedEmitter, now))
                Append(_smoothedEmitter, now);
            if (_qualityTier != WakeQualityTier.Culled &&
                now - _lastMeshBuildTime + 0.00001f >= _qualityMeshInterval)
            {
                BuildMeshes(now);
                _lastMeshBuildTime = now;
            }

            _exhaustKick *= Mathf.Exp(-12f * dt);
            _lastEmitterPosition = emitterPosition;
            _hasLastEmitterPosition = true;
        }

        bool ShouldEmit(Vector3 emitterPosition, float now)
        {
            if (_count == 0 || !_hasLastEmitterPosition) return true;
            float distance = minVertexDistance * _qualityPointDistanceScale;
            return (emitterPosition - LastPoint().worldPos).sqrMagnitude >=
                       distance * distance ||
                   now - _lastEmitTime >= maxInterval * _qualityIntervalScale;
        }

        void Append(Vector3 worldPosition, float now)
        {
            if (_count == maxPoints)
            {
                _head = (_head + 1) % maxPoints;
                _count--;
            }

            if (_hasLastEmissionPosition)
                _emittedDistance += Vector3.Distance(
                    worldPosition, _lastEmissionPosition);
            _lastEmissionPosition = worldPosition;
            _hasLastEmissionPosition = true;

            WakeExpression expression = _currentExpression;
            if (_qualityTier >= WakeQualityTier.Near &&
                _interactionStrength > 0f)
            {
                float crossing = SampleWakeCrossing(worldPosition);
                expression.interference = Mathf.Max(
                    expression.interference,
                    Mathf.Clamp01(crossing * _interactionStrength));
            }

            int index = PhysicalIndex(_count);
            _points[index] = new Point
            {
                worldPos = worldPosition,
                birthTime = now,
                emitVelocity = _exhaustDirection *
                    (exhaustSpeed * (1f + _exhaustKick * 0.6f)),
                carrierVelocity = vortexMode
                    ? new Vector3(_sourceVelocity.x,
                        _sourceVelocity.y * 0.15f, _sourceVelocity.z)
                    : Vector3.zero,
                surfacePoint = _surfacePoint,
                surfaceNormal = _surfaceNormal,
                surfaceTransform = _surfaceTransform,
                surfaceLocalPoint = _surfaceLocalPoint,
                surfaceLocalNormal = _surfaceLocalNormal,
                surfaceLocalWorldPosition = _surfaceTransform != null
                    ? _surfaceTransform.InverseTransformPoint(worldPosition)
                    : worldPosition,
                surfaceContact = _surfaceContact && _qualitySurfaceResponse,
                groundY = float.NegativeInfinity,
                pathDistance = _emittedDistance,
                seed = HashSequence(_sequence++),
                expression = expression,
            };
            _count++;
            _lastEmitTime = now;
        }

        float SampleWakeCrossing(Vector3 worldPosition)
        {
            float radiusSq = _interactionRadius * _interactionRadius;
            float nearestSq = radiusSq;
            for (int trailIndex = ActiveInteractionRibbons.Count - 1;
                 trailIndex >= 0; trailIndex--)
            {
                RibbonTrail other = ActiveInteractionRibbons[trailIndex];
                if (other == null)
                {
                    ActiveInteractionRibbons.RemoveAt(trailIndex);
                    continue;
                }
                if (other == this || other._owner == _owner ||
                    other._qualityTier < WakeQualityTier.Near || other._count == 0)
                    continue;

                int start = Mathf.Max(0, other._count - 18);
                for (int pointIndex = start; pointIndex < other._count; pointIndex++)
                {
                    float sq = (other.PointAt(pointIndex).worldPos - worldPosition)
                        .sqrMagnitude;
                    if (sq < nearestSq) nearestSq = sq;
                }
            }
            if (nearestSq >= radiusSq) return 0f;
            float proximity = 1f - Mathf.Sqrt(nearestSq) / _interactionRadius;
            return proximity * proximity * (3f - 2f * proximity);
        }

        void RetireExpired(float now)
        {
            float activeLifetime = Mathf.Max(0.1f, EffectiveLifetime);
            while (_count > 0 &&
                   now - _points[_head].birthTime >= activeLifetime)
            {
                _head = (_head + 1) % maxPoints;
                _count--;
            }
        }

        /// <summary>
        /// Spine integration: each point coasts on the two velocities it was born
        /// with, both decaying to drag — nothing here reads the live emitter, which
        /// is what guarantees the trail trails. All turbulence lives in
        /// <see cref="Displacement"/>, so the spine stays smooth and bounded.
        /// </summary>
        void Advect(float now, float dt)
        {
            if (dt <= 0f || _count == 0) return;
            float decay = Mathf.Exp(-drag * dt);
            float carrierDecay = Mathf.Exp(-carrierDrag * dt);

            for (int i = 0; i < _count; i++)
            {
                int index = PhysicalIndex(i);
                Point point = _points[index];
                RefreshSurface(ref point);
                float age01 = Mathf.Clamp01(
                    (now - point.birthTime) / EffectiveLifetime);
                point.emitVelocity *= decay;
                point.emitVelocity.y += buoyancy * age01 * dt;
                point.carrierVelocity *= carrierDecay;

                Vector3 advection = point.carrierVelocity + point.emitVelocity;
                if (_qualitySurfaceResponse && point.surfaceContact &&
                    IsFinite(point.surfaceNormal) &&
                    point.surfaceNormal.sqrMagnitude > 0.000001f)
                {
                    Vector3 normal = point.surfaceNormal.normalized;
                    float tangentDamping = Mathf.Exp(-groundVerticalDamping * dt);
                    float normalSpeed = Vector3.Dot(advection, normal);
                    advection -= normal * normalSpeed * (1f - tangentDamping);
                    point.worldPos += advection * dt;
                    float separation = Vector3.Dot(
                        point.worldPos - point.surfacePoint, normal);
                    if (separation < groundClearance)
                        point.worldPos += normal * (groundClearance - separation);
                }
                else
                {
                    point.worldPos += advection * dt;
                }
                StoreDynamicSurfacePosition(ref point);
                _points[index] = point;
            }

            if (_count > 2)
            {
                for (int i = 0; i < _count; i++)
                    _scratchPositions[i] = PointAt(i).worldPos;
                float response = 1f - Mathf.Exp(-9f * dt);
                for (int i = 1; i < _count - 1; i++)
                {
                    int index = PhysicalIndex(i);
                    Point point = _points[index];
                    float age01 = Mathf.Clamp01(
                        (now - point.birthTime) / EffectiveLifetime);
                    Vector3 smooth = (_scratchPositions[i - 1] +
                        _scratchPositions[i] * 2f + _scratchPositions[i + 1]) * 0.25f;
                    point.worldPos = Vector3.LerpUnclamped(
                        point.worldPos, smooth, response * Mathf.Max(age01, 0.15f));
                    if (_qualitySurfaceResponse && point.surfaceContact &&
                        point.surfaceNormal.sqrMagnitude > 0.000001f)
                    {
                        Vector3 normal = point.surfaceNormal.normalized;
                        float separation = Vector3.Dot(
                            point.worldPos - point.surfacePoint, normal);
                        if (separation < groundClearance)
                            point.worldPos += normal * (groundClearance - separation);
                    }
                    StoreDynamicSurfacePosition(ref point);
                    _points[index] = point;
                }
            }
        }

        /// <summary>
        /// Bounded turbulence, evaluated (never integrated). Parameterized by
        /// emission time rather than world position, so the weave is woven into the
        /// trail's material points and evolves slowly instead of flickering as the
        /// player moves through a spatial field. Amplitude ramps in over
        /// <see cref="displacementRamp"/> of the lifetime: the nozzle stays laminar
        /// and the render head can stitch exactly onto the live emitter.
        /// </summary>
        Vector3 Displacement(
            in Point point, float now, Vector3 tangent, float surface01)
        {
            float age01 = Mathf.Clamp01(
                (now - point.birthTime) / EffectiveLifetime);
            float amp = Smoothstep(0f, displacementRamp, age01);
            if (amp <= 0f) return Vector3.zero;

            float u = point.birthTime * turbulenceScale;
            Vector3 q = new Vector3(u, 0f, 0f) + SeedOffset(fieldSeed);
            Vector3 curl = NoiseUtil.CurlNoise(
                q + new Vector3(0.31f, 0.47f, 0.59f) *
                    (now * turbulenceEvolve), fieldSeed);
            Vector3 displacement =
                Vector3.ClampMagnitude(curl * 0.8f, 1f) *
                (turbulenceAmplitude * _stateTurbulenceScale);

            Vector3 planeNormal = surface01 > 0f &&
                point.surfaceNormal.sqrMagnitude > 0.000001f
                    ? point.surfaceNormal.normalized
                    : Vector3.up;
            Vector3 side = Vector3.Cross(tangent, planeNormal);
            if (side.sqrMagnitude < 0.001f)
                side = Vector3.Cross(tangent, Vector3.right);
            side.Normalize();
            Vector3 lift = Vector3.Cross(tangent, side);
            float elasticity = Mathf.Max(0.4f,
                _classStyle.elasticity > 0f ? _classStyle.elasticity : 1f);
            float compression = Mathf.Max(0.4f,
                _classStyle.compression > 0f ? _classStyle.compression : 1f);
            float phase = point.pathDistance * swayFrequency * elasticity +
                          now * swayTravel + braidPhaseDegrees * Mathf.Deg2Rad;
            float breathe = 0.88f + 0.12f * NoiseUtil.Value3D(
                new Vector3(now * 0.11f, u * 0.5f, 7.3f), fieldSeed);
            displacement += (side * Mathf.Sin(phase) +
                             lift * Mathf.Cos(phase)) *
                (swayAmplitude * breathe * _qualityBraidScale *
                 Mathf.Lerp(0.88f, 1.12f, elasticity - 0.4f));

            WakeExpression expression = point.expression;
            float turnMagnitude = Mathf.Abs(expression.signedTurn);
            float outerWing = -expression.signedTurn * _emitterLateralSign;
            displacement += side * outerWing * turnMagnitude *
                swayAmplitude * 0.46f * elasticity;

            // Braking folds the material Wake into short bounded loops. This is a
            // deformation of the physical emitter trail, never an extra spawned line.
            float brakePhase = phase * 2.35f + _emitterPhase;
            displacement += (side * Mathf.Sin(brakePhase) +
                             lift * Mathf.Cos(brakePhase)) *
                (swayAmplitude * 0.62f * expression.braking * compression);

            float launchBloom = Mathf.Sin(
                Mathf.Clamp01(age01 / 0.34f) * Mathf.PI) * expression.launch;
            displacement += (side * Mathf.Sin(_emitterPhase) +
                             lift * Mathf.Cos(_emitterPhase)) *
                (swayAmplitude * 0.42f * launchBloom);

            float damageNoise = NoiseUtil.Value3D(
                q + new Vector3(13.7f, now * 0.7f, point.seed * 0.0001f),
                point.seed);
            displacement += side * (damageNoise - 0.5f) * swayAmplitude *
                expression.damage * 0.72f;

            if (expression.interference > 0f)
            {
                float kink = Mathf.Sin(
                    point.pathDistance * 5.4f + _emitterPhase) *
                    expression.interference;
                displacement += (side + lift * 0.35f) *
                    (swayAmplitude * 0.68f * kink);
            }

            if (surface01 > 0f)
            {
                Vector3 tangentPlane = Vector3.ProjectOnPlane(
                    displacement, planeNormal);
                displacement = Vector3.Lerp(
                    displacement, tangentPlane * groundCurlBoost, surface01);
            }

            float billow = 1f + _afterburner01 * 0.35f * _stateHeat;
            return displacement * amp * billow;
        }

        /// <summary>
        /// Displaces the spine, optionally stitches a zero-age head at the exact
        /// live nozzle, and Hermite-subdivides the result into render positions.
        /// </summary>
        void BuildSmoothedPath(float now)
        {
            Vector3 fallbackTangent = _exhaustDirection.sqrMagnitude > 0.000001f
                ? _exhaustDirection
                : transform.forward;

            int spineCount = _count;
            for (int i = 0; i < _count; i++)
            {
                Point point = PointAt(i);
                float surface01 = _qualitySurfaceResponse && point.surfaceContact
                    ? 1f : 0f;
                Vector3 tangent = PointTangent(i, fallbackTangent);
                Vector3 position = point.worldPos +
                    (_lodSkipDisplacement ? Vector3.zero
                        : Displacement(point, now, tangent, surface01));
                if (surface01 > 0f &&
                    point.surfaceNormal.sqrMagnitude > 0.000001f)
                {
                    Vector3 normal = point.surfaceNormal.normalized;
                    float separation = Vector3.Dot(
                        position - point.surfacePoint, normal);
                    if (separation < groundClearance)
                        position += normal * (groundClearance - separation);
                }
                _scratchPositions[i] = position;
                _scratchBirths[i] = point.birthTime;
                _scratchExpressions[i] = point.expression;
            }
            if (_emitting && _liveEmitterValid)
            {
                _scratchPositions[spineCount] = _liveEmitterPosition;
                _scratchBirths[spineCount] = now;
                _scratchExpressions[spineCount] = _currentExpression;
                spineCount++;
            }

            for (int i = 0; i < spineCount; i++)
            {
                Vector3 current = _scratchPositions[i];
                Vector3 previous = _scratchPositions[Mathf.Max(0, i - 1)];
                Vector3 next = _scratchPositions[Mathf.Min(spineCount - 1, i + 1)];
                Vector3 tangent = i == 0 ? next - current :
                    i == spineCount - 1 ? current - previous :
                    (next - previous) * 0.5f;
                float previousLength = Vector3.Distance(current, previous);
                float nextLength = Vector3.Distance(next, current);
                float tangentLimit = i == 0 ? nextLength :
                    i == spineCount - 1 ? previousLength :
                    Mathf.Min(previousLength, nextLength) * 1.5f;
                _controlTangents[i] = Vector3.ClampMagnitude(
                    tangent, tangentLimit);
            }

            int subdivisions = Mathf.Max(2, _lodSubdivisions);
            int write = 0;
            for (int i = 0; i < spineCount - 1; i++)
            {
                for (int sample = 0; sample < subdivisions; sample++)
                {
                    float t = sample / (float)subdivisions;
                    _renderPositions[write] = Hermite(
                        _scratchPositions[i], _scratchPositions[i + 1],
                        _controlTangents[i], _controlTangents[i + 1], t);
                    _renderBirthTimes[write] = Mathf.Lerp(
                        _scratchBirths[i], _scratchBirths[i + 1], t);
                    _renderExpressions[write] = WakeExpression.Lerp(
                        _scratchExpressions[i], _scratchExpressions[i + 1], t);
                    write++;
                }
            }
            _renderPositions[write] = _scratchPositions[spineCount - 1];
            _renderBirthTimes[write] = _scratchBirths[spineCount - 1];
            _renderExpressions[write] = _scratchExpressions[spineCount - 1];
            _renderCount = write + 1;
        }

        void BuildMeshes(float now)
        {
            if (_count < 2)
            {
                if (_uploadedPointCount != _count)
                {
                    _envelopeMesh.Clear(false);
                    _coreMesh.Clear(false);
                    if (_distortionMesh != null) _distortionMesh.Clear(false);
                    _uploadedPointCount = _count;
                }
                return;
            }

            BuildSmoothedPath(now);

            Matrix4x4 worldToLocal = transform.worldToLocalMatrix;
            Matrix4x4 normalWorldToLocal = transform.localToWorldMatrix.transpose;
            Vector3 fallbackTangent = _exhaustDirection.sqrMagnitude > 0.000001f
                ? _exhaustDirection
                : transform.forward;
            float totalLength = 0f;
            for (int i = 0; i < _renderCount; i++)
            {
                _tangents[i] = RenderTangent(i, fallbackTangent);
                if (i > 0)
                    totalLength += Vector3.Distance(
                        _renderPositions[i - 1], _renderPositions[i]);
            }
            totalLength = Mathf.Max(totalLength, 0.0001f);

            Vector3 firstFrame = Vector3.ProjectOnPlane(transform.right, _tangents[0]);
            if (firstFrame.sqrMagnitude < 0.001f)
                firstFrame = Vector3.ProjectOnPlane(Vector3.up, _tangents[0]);
            _frames[0] = firstFrame.normalized;

            // A flat strip left in the world goes edge-on and vanishes. Untwisted
            // ribbons therefore billboard to the viewer; only the rolled vortex
            // profile needs the transported frame, whose twist is the whole point.
            Vector3 viewPosition = Vector3.zero;
            bool hasView = TryGetViewPosition(out viewPosition);
            bool viewAligned = Mathf.Abs(rollDegrees) <= 0.001f && hasView;
            float fadeNearSq = cameraFadeNear * cameraFadeNear;
            float fadeFarSq = cameraFadeFar * cameraFadeFar;
            float fadeRangeSq = Mathf.Max(fadeFarSq - fadeNearSq, 0.0001f);

            float traveled = 0f;
            Bounds bounds = new Bounds(
                worldToLocal.MultiplyPoint3x4(_renderPositions[0]), Vector3.zero);
            for (int i = 0; i < _renderCount; i++)
            {
                Vector3 pointPosition = _renderPositions[i];
                if (i > 0)
                {
                    traveled += Vector3.Distance(
                        _renderPositions[i - 1], pointPosition);
                    Quaternion transport = Quaternion.FromToRotation(
                        _tangents[i - 1], _tangents[i]);
                    _frames[i] = Vector3.ProjectOnPlane(
                        transport * _frames[i - 1], _tangents[i]).normalized;
                    if (_frames[i].sqrMagnitude < 0.001f)
                        _frames[i] = _frames[i - 1];
                }

                float age01 = Mathf.Clamp01(
                    (now - _renderBirthTimes[i]) / EffectiveLifetime);
                Vector3 across = Mathf.Abs(rollDegrees) > 0.001f
                    ? Quaternion.AngleAxis(
                        rollDegrees * age01 + _rollPhaseOffset,
                        _tangents[i]) * _frames[i]
                    : _frames[i];
                if (viewAligned)
                {
                    Vector3 billboard = Vector3.Cross(
                        _tangents[i], pointPosition - viewPosition);
                    if (billboard.sqrMagnitude > 0.000001f)
                        across = billboard.normalized;
                }
                Vector3 normal = Vector3.Cross(_tangents[i], across).normalized;
                float width = Mathf.Max(0f, widthOverAge.Evaluate(age01));
                float arc01 = traveled / totalLength;
                int vertex = i * 2;
                WakeExpression expression = _renderExpressions[i];

                float elasticity = Mathf.Max(0.4f,
                    _classStyle.elasticity > 0f ? _classStyle.elasticity : 1f);
                float compression = Mathf.Max(0.4f,
                    _classStyle.compression > 0f ? _classStyle.compression : 1f);
                float eventPulse = Mathf.Max(0.4f,
                    _classStyle.eventPulse > 0f ? _classStyle.eventPulse : 1f);
                float outerWing = -expression.signedTurn * _emitterLateralSign;
                float turnWidth = 1f + Mathf.Max(0f, outerWing) *
                    0.34f * elasticity - Mathf.Max(0f, -outerWing) * 0.18f;
                float compressionKnot = 1f + expression.braking * compression *
                    0.20f * Mathf.Sin(arc01 * Mathf.PI * 10f - now * 5.2f +
                                      _emitterPhase);
                float launchWidth = 1f + expression.launch * eventPulse * 0.48f *
                    Mathf.Sin(Mathf.Clamp01(age01 / 0.32f) * Mathf.PI);
                float heavyPressure = 1f + Mathf.Max(0f, compression - 1f) * 0.10f *
                    Mathf.Sin(arc01 * Mathf.PI * 7f - now * 2.4f + _emitterPhase);
                float expressiveWidth = Mathf.Max(0.42f,
                    turnWidth * compressionKnot * launchWidth * heavyPressure);

                // Speed widens the Wake without turning the paired helix into a smoke
                // wall. Its separate strands must stay readable at maximum speed.
                float envBurst = 1f + _afterburner01 * 0.55f;
                float coreBurst = 1f + _afterburner01 * 0.85f;
                Vector3 envelopeOffset = across * (envelopeWidth *
                    _stateEnvelopeScale * envBurst * width * expressiveWidth * 0.5f);
                Vector3 coreOffset = across * (coreWidth * _stateCoreScale *
                    coreBurst * width * Mathf.Lerp(1f, expressiveWidth, 0.58f) * 0.5f);
                _envelopeVertices[vertex] = worldToLocal.MultiplyPoint3x4(
                    pointPosition - envelopeOffset);
                _envelopeVertices[vertex + 1] = worldToLocal.MultiplyPoint3x4(
                    pointPosition + envelopeOffset);
                _coreVertices[vertex] = worldToLocal.MultiplyPoint3x4(
                    pointPosition - coreOffset);
                _coreVertices[vertex + 1] = worldToLocal.MultiplyPoint3x4(
                    pointPosition + coreOffset);
                Vector3 localNormal = normalWorldToLocal.MultiplyVector(normal).normalized;
                _normals[vertex] = _normals[vertex + 1] = localNormal;
                _uvs[vertex] = new Vector2(arc01, 0f);
                _uvs[vertex + 1] = new Vector2(arc01, 1f);
                float cameraFade = 1f;
                if (hasView)
                {
                    float sqDist = (pointPosition - viewPosition).sqrMagnitude;
                    cameraFade = Mathf.Clamp01((sqDist - fadeNearSq) / fadeRangeSq);
                    cameraFade = cameraFade * cameraFade * (3f - 2f * cameraFade);
                }
                if (_distortionMesh != null)
                {
                    Vector3 distOffset = across * (distortionWidth * width * 0.5f);
                    _distortionVertices[vertex] = worldToLocal.MultiplyPoint3x4(
                        pointPosition - distOffset);
                    _distortionVertices[vertex + 1] = worldToLocal.MultiplyPoint3x4(
                        pointPosition + distOffset);
                    float pressure = Mathf.Clamp01(expression.braking * 0.45f +
                        expression.interference * 0.9f + expression.launch * 0.35f);
                    float distAlpha = Mathf.Pow(1f - age01, 2f) * cameraFade *
                        (_qualityDistortion ? _stateHeat : 0f) * (1f + pressure);
                    _distortionColors[vertex] = new Color(1f, 1f, 1f, distAlpha);
                    _distortionColors[vertex + 1] = new Color(1f, 1f, 1f, distAlpha);
                }
                WriteColors(
                    vertex, arc01, age01, now, expression, cameraFade);
                bounds.Encapsulate(_envelopeVertices[vertex]);
                bounds.Encapsulate(_envelopeVertices[vertex + 1]);
            }

            bounds.Expand(envelopeWidth * _stateEnvelopeScale + 0.25f);
            bool pointCountChanged = _uploadedPointCount != _renderCount;
            if (pointCountChanged)
            {
                _envelopeMesh.Clear(false);
                _coreMesh.Clear(false);
                if (_distortionMesh != null) _distortionMesh.Clear(false);
            }
            UploadLayer(_envelopeMesh, _envelopeVertices, _envelopeColors, bounds);
            UploadLayer(_coreMesh, _coreVertices, _coreColors, bounds);
            if (_distortionMesh != null)
                UploadLayer(_distortionMesh, _distortionVertices, _distortionColors, bounds);

            if (pointCountChanged)
            {
                int triangleCount = (_renderCount - 1) * 6;
                _envelopeMesh.SetTriangles(_triangles, 0, triangleCount, 0, false);
                _coreMesh.SetTriangles(_triangles, 0, triangleCount, 0, false);
                if (_distortionMesh != null)
                    _distortionMesh.SetTriangles(_triangles, 0, triangleCount, 0, false);
                _uploadedPointCount = _renderCount;
            }
        }

        void WriteColors(
            int vertex, float arc01, float age01, float now,
            in WakeExpression expression,
            float cameraFade = 1f)
        {
            Color baseColor = teamColor;
            float atmosphericBlend = Smoothstep(0.62f, 0.98f, age01) *
                Mathf.Lerp(0.08f, 0.38f, _speed01);
            Color atmospheric = new Color(0.82f, 0.78f, 1f);
            baseColor = Color.Lerp(baseColor, atmospheric, atmosphericBlend);

            float fade = 1f - age01;
            float envelopeAlpha = Mathf.Pow(fade, 0.85f) *
                Mathf.Lerp(0.72f, 0.90f, _speed01);
            float coreAlpha = Mathf.Pow(fade, 1.8f) *
                Mathf.Lerp(0.82f, 1.18f, Mathf.Clamp01(_stateHeat));
            float lowEnergy = 1f - Smoothstep(0.12f, 0.42f, expression.energy);
            float sputter = 0.72f + 0.28f * Mathf.Sin(
                now * 19f + arc01 * 31f + _emitterPhase);
            coreAlpha *= Mathf.Lerp(1f, 0.46f + 0.54f * sputter, lowEnergy);
            envelopeAlpha *= Mathf.Lerp(1f, 0.70f + 0.30f * sputter,
                expression.damage);
            float surface01 = _surfaceContact ? 1f : _groundEffect;
            float coreWhiten = Mathf.Lerp(0.44f, 0.72f,
                (1f - surface01) * _speed01);

            float burnCore = _afterburner01 * Mathf.Pow(fade, 1.5f) *
                Mathf.Clamp01(_stateHeat);
            coreWhiten = Mathf.Lerp(coreWhiten, 1f, burnCore);
            coreAlpha *= 1f + burnCore * 1.6f;

            Color envColor = baseColor;
            envelopeAlpha = Mathf.Lerp(envelopeAlpha,
                Mathf.Max(envelopeAlpha, 0.52f * fade),
                _afterburner01 * 0.65f);

            envelopeAlpha *= cameraFade;
            coreAlpha *= cameraFade;
            Color coreColor = Color.Lerp(baseColor, accentColor,
                0.24f + 0.18f * Mathf.Clamp01(_stateHeat));
            coreColor = Color.Lerp(coreColor, Color.white, coreWhiten);
            coreColor = Color.Lerp(coreColor, accentColor, lowEnergy * 0.42f);

            float maneuver = Mathf.Clamp01(Mathf.Max(
                expression.launch,
                Mathf.Max(expression.braking, Mathf.Abs(expression.signedTurn))));
            float travelingPulse = Mathf.Pow(Mathf.Clamp01(
                1f - Mathf.Abs(Mathf.Repeat(
                    now * 0.92f - arc01 * 2.8f + _emitterPhase, 1f) - 0.5f) * 2f),
                7f) * maneuver;
            coreColor = Color.Lerp(coreColor, accentColor, travelingPulse * 0.68f);
            coreAlpha *= 1f + travelingPulse * 0.58f;

            if (expression.interference > 0f)
            {
                float interference = expression.interference *
                    (0.72f + 0.28f * Mathf.Sin(now * 16f + arc01 * 24f));
                envColor = Color.Lerp(envColor, accentColor,
                    interference * 0.46f);
                coreColor = Color.Lerp(coreColor, Color.white,
                    interference * 0.72f);
                envelopeAlpha *= 1f + interference * 0.30f;
                coreAlpha *= 1f + interference * 0.82f;
            }
            if (_keyCarrier)
            {
                float filament = _keyCoreBlend *
                    (0.58f + 0.42f * Mathf.Pow(fade, 0.35f));
                coreColor = Color.Lerp(coreColor, _keyCoreColor, filament);
                coreAlpha *= 1f + filament * 0.32f;
            }

            float spectral = Smoothstep(rainbowStart, 0.96f, age01) *
                _speed01 * Mathf.Clamp(dispersion, 0f, 0.35f);
            Color violetEdge = Color.Lerp(
                accentColor, new Color(0.72f, 0.64f, 1f), 0.28f);
            Color pearlEdge = Color.Lerp(accentColor, Color.white, 0.62f);
            Color envLeft = Color.Lerp(envColor, violetEdge, spectral);
            Color envRight = Color.Lerp(envColor, pearlEdge,
                spectral * (0.55f + edgeHueShift));
            Color coreLeft = Color.Lerp(coreColor, pearlEdge, spectral * 0.42f);
            Color coreRight = Color.Lerp(coreColor, violetEdge, spectral * 0.28f);

            _envelopeColors[vertex] = WithAlpha(envLeft, envelopeAlpha);
            _envelopeColors[vertex + 1] = WithAlpha(envRight, envelopeAlpha);
            _coreColors[vertex] = WithAlpha(coreLeft, coreAlpha);
            _coreColors[vertex + 1] = WithAlpha(coreRight, coreAlpha);
        }

        void UploadLayer(Mesh mesh, Vector3[] vertices, Color[] colors, Bounds bounds)
        {
            int vertexCount = _renderCount * 2;
            mesh.SetVertices(vertices, 0, vertexCount, UploadFlags);
            mesh.SetNormals(_normals, 0, vertexCount, UploadFlags);
            mesh.SetColors(colors, 0, vertexCount, UploadFlags);
            mesh.SetUVs(0, _uvs, 0, vertexCount, UploadFlags);
            mesh.bounds = bounds;
        }

        void EnsureMeshes()
        {
            maxPoints = Mathf.Max(8, maxPoints);
            curveSubdivisions = Mathf.Clamp(curveSubdivisions, 2, 8);
            if (_lodSubdivisions <= 0) _lodSubdivisions = curveSubdivisions;
            // +1 spine slot and +1 segment for the live-nozzle head stitch.
            int renderCapacity = maxPoints * curveSubdivisions + 1;
            if (_points == null || _points.Length != maxPoints ||
                _renderPositions == null || _renderPositions.Length != renderCapacity)
            {
                _points = new Point[maxPoints];
                _scratchPositions = new Vector3[maxPoints + 1];
                _scratchBirths = new float[maxPoints + 1];
                _scratchExpressions = new WakeExpression[maxPoints + 1];
                _controlTangents = new Vector3[maxPoints + 1];
                _renderPositions = new Vector3[renderCapacity];
                _renderBirthTimes = new float[renderCapacity];
                _renderExpressions = new WakeExpression[renderCapacity];
                _tangents = new Vector3[renderCapacity];
                _frames = new Vector3[renderCapacity];
                int vertexCapacity = renderCapacity * 2;
                _envelopeVertices = new Vector3[vertexCapacity];
                _coreVertices = new Vector3[vertexCapacity];
                _distortionVertices = new Vector3[vertexCapacity];
                _normals = new Vector3[vertexCapacity];
                _envelopeColors = new Color[vertexCapacity];
                _coreColors = new Color[vertexCapacity];
                _distortionColors = new Color[vertexCapacity];
                _uvs = new Vector2[vertexCapacity];
                _triangles = new int[(renderCapacity - 1) * 6];
                for (int i = 0; i < renderCapacity - 1; i++)
                {
                    int t = i * 6;
                    int v = i * 2;
                    _triangles[t] = v;
                    _triangles[t + 1] = v + 2;
                    _triangles[t + 2] = v + 1;
                    _triangles[t + 3] = v + 1;
                    _triangles[t + 4] = v + 2;
                    _triangles[t + 5] = v + 3;
                }
                ClearRibbon();
            }

            if (_envelopeMesh == null)
            {
                _envelopeMesh = NewMesh(name + "_Envelope");
                if (envelopeFilter != null) envelopeFilter.sharedMesh = _envelopeMesh;
            }
            if (_coreMesh == null)
            {
                _coreMesh = NewMesh(name + "_Core");
                if (coreFilter != null) coreFilter.sharedMesh = _coreMesh;
            }
            if (_distortionMesh == null && distortionFilter != null)
            {
                _distortionMesh = NewMesh(name + "_Distortion");
                distortionFilter.sharedMesh = _distortionMesh;
            }
        }

        Mesh NewMesh(string meshName)
        {
            var mesh = new Mesh { name = meshName };
            mesh.MarkDynamic();
            return mesh;
        }

        bool TryGetViewPosition(out Vector3 position)
        {
            if (_viewCamera == null) _viewCamera = Camera.main;
            if (_viewCamera == null)
            {
                position = Vector3.zero;
                return false;
            }
            position = _viewCamera.transform.position;
            return true;
        }

        Point LastPoint() => PointAt(_count - 1);
        Point PointAt(int logicalIndex) => _points[PhysicalIndex(logicalIndex)];
        int PhysicalIndex(int logicalIndex) => (_head + logicalIndex) % maxPoints;

        Vector3 PointTangent(int logicalIndex, Vector3 fallback)
        {
            if (_count <= 1) return fallback;
            Vector3 tangent;
            if (logicalIndex == 0)
                tangent = PointAt(1).worldPos - PointAt(0).worldPos;
            else if (logicalIndex == _count - 1)
                tangent = PointAt(_count - 1).worldPos - PointAt(_count - 2).worldPos;
            else
                tangent = PointAt(logicalIndex + 1).worldPos -
                          PointAt(logicalIndex - 1).worldPos;
            return tangent.sqrMagnitude > 0.000001f ? tangent.normalized : fallback;
        }

        Vector3 RenderTangent(int index, Vector3 fallback)
        {
            if (_renderCount <= 1) return fallback;
            Vector3 tangent = index == 0
                ? _renderPositions[1] - _renderPositions[0]
                : index == _renderCount - 1
                    ? _renderPositions[index] - _renderPositions[index - 1]
                    : _renderPositions[index + 1] - _renderPositions[index - 1];
            return tangent.sqrMagnitude > 0.000001f
                ? tangent.normalized
                : fallback;
        }

        static Vector3 Hermite(
            Vector3 from, Vector3 to, Vector3 fromTangent, Vector3 toTangent, float t)
        {
            float t2 = t * t;
            float t3 = t2 * t;
            return (2f * t3 - 3f * t2 + 1f) * from +
                   (t3 - 2f * t2 + t) * fromTangent +
                   (-2f * t3 + 3f * t2) * to +
                   (t3 - t2) * toTangent;
        }

        static Vector3 SeedOffset(uint seed) => new Vector3(
            (seed & 255u) * (1f / 37f),
            ((seed >> 8) & 255u) * (1f / 41f),
            ((seed >> 16) & 255u) * (1f / 43f));

        static uint HashSequence(uint value)
        {
            unchecked
            {
                value += 0x9e3779b9u;
                value ^= value >> 16;
                value *= 0x7feb352du;
                value ^= value >> 15;
                value *= 0x846ca68bu;
                return value ^ (value >> 16);
            }
        }

        static float Smoothstep(float min, float max, float value)
        {
            float t = Mathf.Clamp01((value - min) / Mathf.Max(max - min, 0.0001f));
            return t * t * (3f - 2f * t);
        }

        static Color WithAlpha(Color color, float alpha)
        {
            color.a = alpha;
            return color;
        }

        static void DestroyMesh(Mesh mesh)
        {
            if (mesh == null) return;
            if (Application.isPlaying) Destroy(mesh);
            else DestroyImmediate(mesh);
        }
    }
}
