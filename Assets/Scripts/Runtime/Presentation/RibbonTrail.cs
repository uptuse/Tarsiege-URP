using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace Tarsiege
{
    /// <summary>
    /// World-space, advected jet ribbon. One point ring drives a soft envelope and
    /// a coincident additive core, keeping both layers registered as the tail curls.
    /// The point spine advects only smooth velocities (carrier + decaying exhaust);
    /// turbulence and sway are BOUNDED DISPLACEMENTS evaluated at build time. An
    /// earlier model integrated noise velocity and contained the random walk with a
    /// hard conical clamp — the straight runs and creases of that projection are
    /// what made the streams read as electricity instead of drapery.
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
            public float groundY;
            public uint seed;
        }

        const MeshUpdateFlags UploadFlags =
            MeshUpdateFlags.DontRecalculateBounds |
            MeshUpdateFlags.DontValidateIndices |
            MeshUpdateFlags.DontNotifyMeshUsers;

        [Header("Shared geometry")]
        [SerializeField] MeshFilter envelopeFilter;
        [SerializeField] MeshRenderer envelopeRenderer;
        [SerializeField] MeshFilter coreFilter;
        [SerializeField] MeshRenderer coreRenderer;

        [Header("Emission")]
        [SerializeField, Min(8)] int maxPoints = 192;
        [SerializeField, Min(0.1f)] float lifetime = 5f;
        [SerializeField, Min(0.001f)] float minVertexDistance = 0.03f;
        [SerializeField, Min(0.005f)] float maxInterval = 0.033f;
        [SerializeField, Min(0f)] float exhaustSpeed = 7.5f;

        [Header("Advection")]
        [SerializeField, Min(0f)] float buoyancy = 0f;
        [SerializeField, Min(0f)] float drag = 1.35f;
        // Old points follow this EMA of the carrier rather than the live velocity,
        // so input jinks ripple down the tail instead of whipping it rigidly.
        [SerializeField, Min(0.01f)] float carrierSmoothing = 0.5f;
        // Emission positions are EMA-filtered over ~2 frames: pod-gimbal jitter
        // must never be written into the permanent point history. The rendered
        // head is stitched to the exact live nozzle, so nothing visibly lags.
        [SerializeField, Min(0f)] float nozzleSmoothing = 0.035f;
        [SerializeField] uint fieldSeed = 1u;

        [Header("Turbulence (bounded displacement)")]
        // Amplitudes are hard bounds by construction, which is what lets the tail
        // live without a containment clamp. Scales are per second of emission
        // history, not per metre, so the weave looks the same at every speed.
        [SerializeField, Min(0f)] float turbulenceAmplitude = 0.55f;
        [SerializeField, Min(0.01f)] float turbulenceScale = 0.33f;
        [SerializeField, Min(0f)] float turbulenceEvolve = 0.16f;
        [SerializeField, Min(0f)] float swayAmplitude = 0.22f;
        [SerializeField, Min(0f)] float swayFrequency = 2.3f;
        [SerializeField, Min(0f)] float swayTravel = 1.5f;
        [SerializeField, Range(0.05f, 1f)] float displacementRamp = 0.38f;

        [Header("Terrain hugging")]
        [SerializeField, Min(0.1f)] float groundRayDistance = 4f;
        [SerializeField, Min(0.05f)] float hugHeight = 0.9f;
        [SerializeField, Min(0f)] float groundVerticalDamping = 8f;
        [SerializeField, Min(1f)] float groundCurlBoost = 1.8f;
        [SerializeField, Min(0f)] float groundClearance = 0.025f;
        [SerializeField] bool vortexMode;

        [Header("Shape")]
        [SerializeField] float envelopeWidth = 0.51f;
        [SerializeField] float coreWidth = 0.0825f;
        [SerializeField, Range(2, 8)] int curveSubdivisions = 6;
        [SerializeField] AnimationCurve widthOverAge = new AnimationCurve(
            new Keyframe(0f, 0.34f), new Keyframe(0.12f, 0.95f),
            new Keyframe(0.58f, 1.22f), new Keyframe(1f, 0f));
        [SerializeField] float rollDegrees = 0f;

        [Header("Spectral dispersion")]
        [SerializeField, Range(0f, 1f)] float rainbowStart = 0.45f;
        [SerializeField, Range(0f, 2f)] float dispersion = 1.05f;
        [SerializeField, Range(0f, 0.25f)] float edgeHueShift = 0.055f;
        [SerializeField] Color teamColor = new Color(0.04f, 0.75f, 1f, 1f);

        Point[] _points;
        Vector3[] _scratchPositions;
        float[] _scratchBirths;
        Vector3[] _controlTangents;
        Vector3[] _renderPositions;
        float[] _renderBirthTimes;
        Vector3[] _tangents;
        Vector3[] _frames;
        Vector3[] _envelopeVertices;
        Vector3[] _coreVertices;
        Vector3[] _normals;
        Color[] _envelopeColors;
        Color[] _coreColors;
        Vector2[] _uvs;
        int[] _triangles;
        Mesh _envelopeMesh;
        Mesh _coreMesh;
        int _head;
        int _count;
        int _uploadedPointCount = -1;
        int _renderCount;
        bool _emitting;
        bool _hasLastEmitterPosition;
        Vector3 _lastEmitterPosition;
        Vector3 _sourceVelocity;
        Vector3 _exhaustDirection;
        Vector3 _smoothedCarrier;
        bool _hasSmoothedCarrier;
        Vector3 _smoothedEmitter;
        bool _hasSmoothedEmitter;
        Vector3 _liveEmitterPosition;
        bool _liveEmitterValid;
        float _lastEmitTime = float.NegativeInfinity;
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
        public float GroundHugHeight => hugHeight;
        public bool VortexMode => vortexMode;
        public bool Emitting => _emitting;
        public Mesh EnvelopeMesh => _envelopeMesh;
        public Mesh CoreMesh => _coreMesh;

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

        public void SetEmitting(bool value, bool clear = false)
        {
            _emitting = value;
            if (clear) ClearRibbon();
            if (!value) _hasLastEmitterPosition = false;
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

        public void SetTeamColor(Color color)
        {
            float max = Mathf.Max(color.r, Mathf.Max(color.g, color.b));
            teamColor = max > 1f ? color / max : color;
            teamColor.a = 1f;
            Color.RGBToHSV(teamColor,
                out _teamHue, out _teamSaturation, out _teamValue);
        }

        public void SetGroundEffect(float proximity)
        {
            _groundEffect = Mathf.Clamp01(proximity);
        }

        /// <summary>Applies the short, tight helical profile used at ski speed.</summary>
        public void ConfigureWingtipVortex()
        {
            vortexMode = true;
            lifetime = 1.15f;
            maxPoints = 96;
            exhaustSpeed = 2.4f;
            turbulenceAmplitude = 0.20f;
            turbulenceScale = 1.1f;
            turbulenceEvolve = 0.4f;
            swayAmplitude = 0.10f;
            swayFrequency = 7.5f;
            swayTravel = 9f;
            displacementRamp = 0.25f;
            carrierSmoothing = 0.22f;
            envelopeWidth = 0.070f;
            coreWidth = 0.018f;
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
            _hasSmoothedCarrier = false;
            _hasSmoothedEmitter = false;
            _liveEmitterValid = false;
            _lastEmitTime = float.NegativeInfinity;
            if (_envelopeMesh != null) _envelopeMesh.Clear(false);
            if (_coreMesh != null) _coreMesh.Clear(false);
        }

        void Awake()
        {
            // Prefabs baked before the displacement fields existed deserialize
            // them at main-ribbon defaults; the vortex profile is authoritative
            // and idempotent, so re-apply it rather than trusting stale bakes.
            if (vortexMode) ConfigureWingtipVortex();
            EnsureMeshes();
        }

        void OnEnable() => EnsureMeshes();

        void OnDisable()
        {
            _emitting = false;
            _hasLastEmitterPosition = false;
        }

        void OnDestroy()
        {
            DestroyMesh(_envelopeMesh);
            DestroyMesh(_coreMesh);
        }

        void LateUpdate()
        {
            EnsureMeshes();
            float now = Time.time;
            float dt = Mathf.Min(Time.deltaTime, 0.05f);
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
            Advect(now, dt);
            if (_emitting && ShouldEmit(_smoothedEmitter, now))
                Append(_smoothedEmitter, now);
            BuildMeshes(now);

            _lastEmitterPosition = emitterPosition;
            _hasLastEmitterPosition = true;
        }

        bool ShouldEmit(Vector3 emitterPosition, float now)
        {
            if (_count == 0 || !_hasLastEmitterPosition) return true;
            return (emitterPosition - LastPoint().worldPos).sqrMagnitude >=
                       minVertexDistance * minVertexDistance ||
                   now - _lastEmitTime >= maxInterval;
        }

        void Append(Vector3 worldPosition, float now)
        {
            if (_count == maxPoints)
            {
                _head = (_head + 1) % maxPoints;
                _count--;
            }

            int index = PhysicalIndex(_count);
            float groundY = float.NegativeInfinity;
            Vector3 rayOrigin = worldPosition + Vector3.up * 0.08f;
            if (Physics.Raycast(rayOrigin, Vector3.down, out RaycastHit hit,
                    groundRayDistance + 0.08f, GameLayers.GroundMask,
                    QueryTriggerInteraction.Ignore))
                groundY = hit.point.y;

            _points[index] = new Point
            {
                worldPos = worldPosition,
                birthTime = now,
                // Carrier motion is applied uniformly during advection. Keeping it
                // separate from this relative exhaust velocity prevents old points
                // from decelerating away from the player into hundred-metre scribbles.
                emitVelocity = _exhaustDirection * exhaustSpeed,
                groundY = groundY,
                seed = HashSequence(_sequence++),
            };
            _count++;
            _lastEmitTime = now;
        }

        void RetireExpired(float now)
        {
            while (_count > 0 && now - _points[_head].birthTime >= lifetime)
            {
                _head = (_head + 1) % maxPoints;
                _count--;
            }
        }

        /// <summary>
        /// Spine integration: carrier + decaying exhaust only. All turbulence lives
        /// in <see cref="Displacement"/>, so the spine stays smooth and bounded
        /// (relative to the player it converges to nozzle + exhaustSpeed/drag).
        /// </summary>
        void Advect(float now, float dt)
        {
            if (dt <= 0f) return;
            if (!_hasSmoothedCarrier)
            {
                _smoothedCarrier = _sourceVelocity;
                _hasSmoothedCarrier = true;
            }
            else
            {
                _smoothedCarrier = Vector3.Lerp(_smoothedCarrier, _sourceVelocity,
                    1f - Mathf.Exp(-dt / Mathf.Max(carrierSmoothing, 0.01f)));
            }
            if (_count == 0) return;
            float decay = Mathf.Exp(-drag * dt);

            for (int i = 0; i < _count; i++)
            {
                int index = PhysicalIndex(i);
                Point point = _points[index];
                float age01 = Mathf.Clamp01((now - point.birthTime) / lifetime);
                point.emitVelocity *= decay;
                point.emitVelocity.y += buoyancy * age01 * dt;
                float ground01 = 0f;
                if (!float.IsNegativeInfinity(point.groundY))
                {
                    float height = point.worldPos.y - point.groundY;
                    ground01 = _groundEffect *
                        (1f - Mathf.Clamp01(height / hugHeight));
                    point.emitVelocity.y *= Mathf.Exp(
                        -groundVerticalDamping * ground01 * dt);
                }

                // Young points ride the live carrier so the stream stays glued to
                // the nozzle; old points follow the smoothed average, which is what
                // turns jinks into arcs that travel down the tail.
                Vector3 carrier = Vector3.Lerp(
                    _sourceVelocity, _smoothedCarrier, age01);
                Vector3 advection = carrier + point.emitVelocity;
                advection.y *= Mathf.Lerp(1f, 0.08f, ground01);
                point.worldPos += advection * dt;
                if (ground01 > 0f)
                    point.worldPos.y = Mathf.Max(
                        point.worldPos.y, point.groundY + groundClearance);
                _points[index] = point;
            }

            // A light age-weighted Laplacian pass removes historical kinks (sharp
            // exhaust-direction changes at emission time) without touching the
            // crisp nozzle end. The scratch buffer is fixed-size and Burst-friendly.
            if (_count > 2)
            {
                for (int i = 0; i < _count; i++)
                    _scratchPositions[i] = PointAt(i).worldPos;
                float response = 1f - Mathf.Exp(-9f * dt);
                for (int i = 1; i < _count - 1; i++)
                {
                    int index = PhysicalIndex(i);
                    Point point = _points[index];
                    float age01 = Mathf.Clamp01((now - point.birthTime) / lifetime);
                    Vector3 smooth = (_scratchPositions[i - 1] +
                        _scratchPositions[i] * 2f + _scratchPositions[i + 1]) * 0.25f;
                    point.worldPos = Vector3.LerpUnclamped(
                        point.worldPos, smooth, response * age01);
                    if (!float.IsNegativeInfinity(point.groundY))
                        point.worldPos.y = Mathf.Max(
                            point.worldPos.y, point.groundY + groundClearance);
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
        Vector3 Displacement(in Point point, float now, Vector3 tangent, float ground01)
        {
            float age01 = Mathf.Clamp01((now - point.birthTime) / lifetime);
            float amp = Smoothstep(0f, displacementRamp, age01);
            if (amp <= 0f) return Vector3.zero;

            float u = point.birthTime * turbulenceScale;
            Vector3 q = new Vector3(u, 0f, 0f) + SeedOffset(fieldSeed);
            Vector3 curl = NoiseUtil.CurlNoise(
                q + new Vector3(0.31f, 0.47f, 0.59f) * (now * turbulenceEvolve),
                fieldSeed);
            Vector3 displacement =
                Vector3.ClampMagnitude(curl * 0.8f, 1f) * turbulenceAmplitude;

            // Helical sway: two detuned axes in quadrature. A single-axis sine is
            // an oscilloscope trace; the quadrature pair draws slow figure-work.
            Vector3 side = Vector3.Cross(tangent, Vector3.up);
            if (side.sqrMagnitude < 0.001f)
                side = Vector3.Cross(tangent, Vector3.right);
            side.Normalize();
            Vector3 lift = Vector3.Cross(tangent, side);
            float phase = point.birthTime * swayFrequency + now * swayTravel +
                          (fieldSeed & 1023u) * (Mathf.PI * 2f / 1024f);
            float breathe = 0.62f + 0.38f * NoiseUtil.Value3D(
                new Vector3(now * 0.11f, u * 0.5f, 7.3f), fieldSeed);
            displacement += (side * Mathf.Sin(phase) +
                             lift * (0.7f * Mathf.Cos(phase * 0.73f))) *
                            (swayAmplitude * breathe);

            // Near ground: flatten vertically and swirl horizontally instead.
            if (ground01 > 0f)
            {
                Vector3 horizontal = Vector3.ProjectOnPlane(displacement, Vector3.up);
                displacement = Vector3.Lerp(
                    displacement, horizontal * groundCurlBoost, ground01);
            }
            return displacement * amp;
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
                float ground01 = 0f;
                if (_groundEffect > 0f && !float.IsNegativeInfinity(point.groundY))
                    ground01 = _groundEffect * (1f - Mathf.Clamp01(
                        (point.worldPos.y - point.groundY) / hugHeight));
                Vector3 tangent = PointTangent(i, fallbackTangent);
                Vector3 position = point.worldPos +
                    Displacement(point, now, tangent, ground01);
                if (ground01 > 0f)
                    position.y = Mathf.Max(
                        position.y, point.groundY + groundClearance);
                _scratchPositions[i] = position;
                _scratchBirths[i] = point.birthTime;
            }
            if (_emitting && _liveEmitterValid)
            {
                // Zero-age displacement is zero, so the head lands exactly on the
                // live nozzle even though emitted history is EMA-smoothed.
                _scratchPositions[spineCount] = _liveEmitterPosition;
                _scratchBirths[spineCount] = now;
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

            int subdivisions = Mathf.Max(2, curveSubdivisions);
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
                    write++;
                }
            }
            _renderPositions[write] = _scratchPositions[spineCount - 1];
            _renderBirthTimes[write] = _scratchBirths[spineCount - 1];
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
                    (now - _renderBirthTimes[i]) / lifetime);
                Vector3 across = Mathf.Abs(rollDegrees) > 0.001f
                    ? Quaternion.AngleAxis(
                        rollDegrees * age01, _tangents[i]) * _frames[i]
                    : _frames[i];
                Vector3 normal = Vector3.Cross(_tangents[i], across).normalized;
                float width = Mathf.Max(0f, widthOverAge.Evaluate(age01));
                float arc01 = traveled / totalLength;
                int vertex = i * 2;

                Vector3 envelopeOffset = across * (envelopeWidth * width * 0.5f);
                Vector3 coreOffset = across * (coreWidth * width * 0.5f);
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
                WriteColors(vertex, arc01, age01, now);
                bounds.Encapsulate(_envelopeVertices[vertex]);
                bounds.Encapsulate(_envelopeVertices[vertex + 1]);
            }

            bounds.Expand(envelopeWidth + 0.25f);
            bool pointCountChanged = _uploadedPointCount != _renderCount;
            if (pointCountChanged)
            {
                // Unity validates every retained channel when vertexCount changes.
                // Drop the previous frame's larger index/normal/color buffers first,
                // then upload the new coherent set below.
                _envelopeMesh.Clear(false);
                _coreMesh.Clear(false);
            }
            UploadLayer(_envelopeMesh, _envelopeVertices, _envelopeColors, bounds);
            UploadLayer(_coreMesh, _coreVertices, _coreColors, bounds);

            if (pointCountChanged)
            {
                int triangleCount = (_renderCount - 1) * 6;
                _envelopeMesh.SetTriangles(_triangles, 0, triangleCount, 0, false);
                _coreMesh.SetTriangles(_triangles, 0, triangleCount, 0, false);
                _uploadedPointCount = _renderCount;
            }
        }

        void WriteColors(int vertex, float arc01, float age01, float now)
        {
            float rainbow01 = Smoothstep(rainbowStart, 1f, _speed01);
            float travel = now * 0.06f * rainbow01;
            float hue = Mathf.Repeat(_teamHue +
                (arc01 + travel) * dispersion * rainbow01, 1f);
            float opposingShift = edgeHueShift * rainbow01;
            // Saturation caps at 0.85: full saturation turned the dispersion bands
            // into neon stripes; just under full reads as spectral sheen.
            float saturation = Mathf.Lerp(_teamSaturation, 0.85f, rainbow01);
            Color left = Color.HSVToRGB(Mathf.Repeat(hue - opposingShift, 1f),
                saturation, _teamValue);
            Color right = Color.HSVToRGB(Mathf.Repeat(hue + opposingShift, 1f),
                saturation, _teamValue);
            float fade = 1f - age01;
            float envelopeAlpha = Mathf.Pow(fade, 1.25f) * 0.78f;
            // The white-hot filament exists only in the fresh exhaust; a full-length
            // bright core line is the single strongest "electric arc" cue.
            float coreAlpha = Mathf.Pow(fade, 2.6f);
            _envelopeColors[vertex] = WithAlpha(left, envelopeAlpha);
            _envelopeColors[vertex + 1] = WithAlpha(right, envelopeAlpha);
            _coreColors[vertex] = WithAlpha(Color.Lerp(left, Color.white, 0.42f), coreAlpha);
            _coreColors[vertex + 1] = WithAlpha(Color.Lerp(right, Color.white, 0.42f), coreAlpha);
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
            // +1 spine slot and +1 segment for the live-nozzle head stitch.
            int renderCapacity = maxPoints * curveSubdivisions + 1;
            if (_points == null || _points.Length != maxPoints ||
                _renderPositions == null || _renderPositions.Length != renderCapacity)
            {
                _points = new Point[maxPoints];
                _scratchPositions = new Vector3[maxPoints + 1];
                _scratchBirths = new float[maxPoints + 1];
                _controlTangents = new Vector3[maxPoints + 1];
                _renderPositions = new Vector3[renderCapacity];
                _renderBirthTimes = new float[renderCapacity];
                _tangents = new Vector3[renderCapacity];
                _frames = new Vector3[renderCapacity];
                int vertexCapacity = renderCapacity * 2;
                _envelopeVertices = new Vector3[vertexCapacity];
                _coreVertices = new Vector3[vertexCapacity];
                _normals = new Vector3[vertexCapacity];
                _envelopeColors = new Color[vertexCapacity];
                _coreColors = new Color[vertexCapacity];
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
        }

        Mesh NewMesh(string meshName)
        {
            var mesh = new Mesh { name = meshName };
            mesh.MarkDynamic();
            return mesh;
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
