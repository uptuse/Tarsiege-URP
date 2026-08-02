using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace Tarsiege
{
    /// <summary>
    /// World-space, advected jet ribbon. One point ring drives a soft envelope and
    /// a coincident additive core, keeping both layers registered as the tail curls.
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
        [SerializeField, Min(0f)] float curlScale = 0.42f;
        [SerializeField, Min(0f)] float curlStrength = 0.18f;
        [SerializeField, Min(0f)] float waveStrength = 0.06f;
        [SerializeField, Min(0f)] float waveFrequency = 4.4f;
        [SerializeField, Min(0f)] float waveTravelSpeed = 7.5f;
        [SerializeField, Min(0f)] float buoyancy = 0f;
        [SerializeField, Min(0f)] float drag = 1.35f;
        [SerializeField, Min(0f)] float maxLateralDrift = 0.55f;
        [SerializeField] uint fieldSeed = 1u;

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
            curlStrength = 0.38f;
            waveStrength = 0.11f;
            waveFrequency = 8.2f;
            waveTravelSpeed = 13f;
            maxLateralDrift = 0.24f;
            envelopeWidth = 0.070f;
            coreWidth = 0.018f;
            rollDegrees = 720f;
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
            _lastEmitTime = float.NegativeInfinity;
            if (_envelopeMesh != null) _envelopeMesh.Clear(false);
            if (_coreMesh != null) _coreMesh.Clear(false);
        }

        void Awake() => EnsureMeshes();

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
            Vector3 fallbackTangent = _exhaustDirection.sqrMagnitude > 0.000001f
                ? _exhaustDirection
                : transform.forward;

            RetireExpired(now);
            Advect(now, dt, fallbackTangent, emitterPosition);
            if (_emitting && ShouldEmit(emitterPosition, now))
                Append(emitterPosition, now);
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

        void Advect(
            float now, float dt, Vector3 fallbackTangent, Vector3 emitterPosition)
        {
            if (_count == 0 || dt <= 0f) return;
            float decay = Mathf.Exp(-drag * dt);

            for (int i = 0; i < _count; i++)
            {
                int index = PhysicalIndex(i);
                Point point = _points[index];
                float age01 = Mathf.Clamp01((now - point.birthTime) / lifetime);
                Vector3 tangent = PointTangent(i, fallbackTangent);
                Vector3 binormal = Vector3.Cross(tangent, Vector3.up);
                if (binormal.sqrMagnitude < 0.001f)
                    binormal = Vector3.Cross(tangent, Vector3.right);
                binormal.Normalize();

                Vector3 curl = NoiseUtil.CurlNoise(
                    point.worldPos * curlScale + SeedOffset(fieldSeed), fieldSeed);
                float wavePhase = now * waveTravelSpeed - age01 * waveFrequency * Mathf.PI * 2f +
                                  (fieldSeed & 1023u) * (Mathf.PI * 2f / 1024f);
                Vector3 wave = binormal * (Mathf.Sin(wavePhase) * waveStrength * age01);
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
                    Vector3 horizontalCurl = Vector3.ProjectOnPlane(curl, Vector3.up);
                    curl = Vector3.Lerp(curl,
                        horizontalCurl * groundCurlBoost, ground01);
                }

                Vector3 advection = _sourceVelocity + point.emitVelocity +
                    curl * (curlStrength * age01) + wave;
                advection.y *= Mathf.Lerp(1f, 0.08f, ground01);
                point.worldPos += advection * dt;

                // Keep the tail inside a widening corridor behind the player. Curl
                // can still animate the old end, but can never fold the stream into
                // loops or send it across the screen as an angular knot.
                Vector3 fromEmitter = point.worldPos - emitterPosition;
                float along = Mathf.Max(0f,
                    Vector3.Dot(fromEmitter, fallbackTangent));
                Vector3 axisPoint = emitterPosition + fallbackTangent * along;
                Vector3 lateral = point.worldPos - axisPoint;
                float lateralLimit = Mathf.Lerp(0.04f, maxLateralDrift, age01);
                if (lateral.sqrMagnitude > lateralLimit * lateralLimit)
                    point.worldPos = axisPoint + lateral.normalized * lateralLimit;
                if (ground01 > 0f)
                    point.worldPos.y = Mathf.Max(
                        point.worldPos.y, point.groundY + groundClearance);
                _points[index] = point;
            }

            // Curl remains fully advected, but a light age-weighted Laplacian pass
            // removes integration kinks between samples without touching the crisp
            // nozzle end. The scratch buffer is fixed-size and Burst-friendly.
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

            BuildSmoothedPath();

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

        void BuildSmoothedPath()
        {
            int subdivisions = Mathf.Max(2, curveSubdivisions);
            for (int i = 0; i < _count; i++)
            {
                Vector3 current = PointAt(i).worldPos;
                Vector3 previous = PointAt(Mathf.Max(0, i - 1)).worldPos;
                Vector3 next = PointAt(Mathf.Min(_count - 1, i + 1)).worldPos;
                Vector3 tangent = i == 0 ? next - current :
                    i == _count - 1 ? current - previous :
                    (next - previous) * 0.5f;
                float previousLength = Vector3.Distance(current, previous);
                float nextLength = Vector3.Distance(next, current);
                float tangentLimit = i == 0 ? nextLength :
                    i == _count - 1 ? previousLength :
                    Mathf.Min(previousLength, nextLength) * 1.5f;
                _controlTangents[i] = Vector3.ClampMagnitude(
                    tangent, tangentLimit);
            }

            int write = 0;
            for (int i = 0; i < _count - 1; i++)
            {
                Point from = PointAt(i);
                Point to = PointAt(i + 1);
                for (int sample = 0; sample < subdivisions; sample++)
                {
                    float t = sample / (float)subdivisions;
                    _renderPositions[write] = Hermite(
                        from.worldPos, to.worldPos,
                        _controlTangents[i], _controlTangents[i + 1], t);
                    _renderBirthTimes[write] =
                        Mathf.Lerp(from.birthTime, to.birthTime, t);
                    write++;
                }
            }
            Point last = PointAt(_count - 1);
            _renderPositions[write] = last.worldPos;
            _renderBirthTimes[write] = last.birthTime;
            _renderCount = write + 1;
        }

        void WriteColors(int vertex, float arc01, float age01, float now)
        {
            float rainbow01 = Smoothstep(rainbowStart, 1f, _speed01);
            float travel = now * 0.06f * rainbow01;
            float hue = Mathf.Repeat(_teamHue +
                (arc01 + travel) * dispersion * rainbow01, 1f);
            float opposingShift = edgeHueShift * rainbow01;
            Color left = Color.HSVToRGB(Mathf.Repeat(hue - opposingShift, 1f),
                Mathf.Lerp(_teamSaturation, 1f, rainbow01), _teamValue);
            Color right = Color.HSVToRGB(Mathf.Repeat(hue + opposingShift, 1f),
                Mathf.Lerp(_teamSaturation, 1f, rainbow01), _teamValue);
            float fade = 1f - age01;
            float envelopeAlpha = Mathf.Pow(fade, 1.25f) * 0.78f;
            float coreAlpha = Mathf.Pow(fade, 1.15f);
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
            int renderCapacity = (maxPoints - 1) * curveSubdivisions + 1;
            if (_points == null || _points.Length != maxPoints ||
                _renderPositions == null || _renderPositions.Length != renderCapacity)
            {
                _points = new Point[maxPoints];
                _scratchPositions = new Vector3[maxPoints];
                _controlTangents = new Vector3[maxPoints];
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
