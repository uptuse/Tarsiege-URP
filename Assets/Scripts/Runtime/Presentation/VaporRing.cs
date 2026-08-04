using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// The Prandtl–Glauert vapour cone that flashes off a jetpack when it crosses the
    /// vapor-snap speed threshold. A trumpet-flared cone shell is built once, its apex
    /// riding at the player and its mouth flaring out behind along the flight path. On
    /// <see cref="Trigger"/> it snaps open — scaling up while its skin fades — reading
    /// as the shock condensation blowing off and dissipating in under half a second.
    ///
    /// The renderer is disabled between bursts; nothing allocates per shot.
    /// </summary>
    [DefaultExecutionOrder(176)]
    [DisallowMultipleComponent]
    public sealed class VaporRing : MonoBehaviour
    {
        [SerializeField] MeshFilter meshFilter;
        [SerializeField] MeshRenderer meshRenderer;

        [Header("Cone shape (unit, scaled at runtime)")]
        [SerializeField, Min(6)] int radialSegments = 40;
        [SerializeField, Min(1)] int lengthSegments = 6;
        [SerializeField, Min(0.1f)] float coneLength = 3.2f;
        [SerializeField, Min(0.1f)] float mouthRadius = 2.4f;
        [SerializeField, Range(0.2f, 1.5f)] float flareCurve = 0.65f;

        [Header("Animation")]
        [SerializeField, Min(0.05f)] float duration = 0.45f;
        [SerializeField, Min(0.05f)] float startScale = 0.35f;
        [SerializeField, Min(0.1f)] float endScale = 1.35f;
        [SerializeField, Range(0f, 1f)] float peakAlpha = 0.85f;

        Mesh _mesh;
        Color[] _colors;
        int _vertexCount;
        float _t = float.PositiveInfinity;
        Color _tint = Color.white;

        public void Configure(MeshFilter filter, MeshRenderer renderer)
        {
            meshFilter = filter;
            meshRenderer = renderer;
            if (Application.isPlaying) EnsureMesh();
        }

        /// <summary>Team colour faintly warms the vapour; it stays mostly white.</summary>
        public void SetTint(Color color)
        {
            _tint = Color.Lerp(Color.white, color, 0.2f);
            _tint.a = 1f;
        }

        /// <summary>Fire a vapour cone from <paramref name="worldPos"/> facing travel.</summary>
        public void Trigger(Vector3 worldPos, Vector3 travelDir)
        {
            EnsureMesh();
            transform.position = worldPos;
            if (travelDir.sqrMagnitude > 0.000001f)
                transform.rotation = Quaternion.LookRotation(travelDir.normalized);
            _t = 0f;
            if (meshRenderer != null) meshRenderer.enabled = true;
        }

        void Awake() => EnsureMesh();
        void OnEnable() => EnsureMesh();

        void OnDisable()
        {
            if (meshRenderer != null) meshRenderer.enabled = false;
        }

        void LateUpdate()
        {
            if (_t > duration)
            {
                if (meshRenderer != null && meshRenderer.enabled)
                    meshRenderer.enabled = false;
                return;
            }
            _t += Mathf.Min(Time.deltaTime, 0.05f);
            float p = Mathf.Clamp01(_t / duration);

            float ease = 1f - (1f - p) * (1f - p);
            float scale = Mathf.Lerp(startScale, endScale, ease);
            float fadeIn = Mathf.Clamp01(p / 0.06f);
            float alpha = fadeIn * Mathf.Pow(1f - p, 1.4f) * peakAlpha;

            transform.localScale = Vector3.one * scale;
            WriteAlpha(alpha);
        }

        void WriteAlpha(float alpha)
        {
            if (_mesh == null || _colors == null) return;
            Color c = _tint;
            c.a = alpha;
            for (int i = 0; i < _vertexCount; i++) _colors[i] = c;
            _mesh.SetColors(_colors);
        }

        void EnsureMesh()
        {
            if (_mesh != null) return;
            int radial = Mathf.Max(6, radialSegments);
            int len = Mathf.Max(1, lengthSegments);
            _vertexCount = (len + 1) * (radial + 1);
            var verts = new Vector3[_vertexCount];
            var normals = new Vector3[_vertexCount];
            var uvs = new Vector2[_vertexCount];
            _colors = new Color[_vertexCount];

            // Apex at local origin, mouth flaring back along -Z. LookRotation(travel)
            // then points the apex into the flight path and the mouth out behind, so
            // the cone trails the player like the reference vapour cone.
            for (int i = 0; i <= len; i++)
            {
                float t = i / (float)len;
                float z = -coneLength * t;
                float r = mouthRadius * Mathf.Pow(t, flareCurve);
                for (int j = 0; j <= radial; j++)
                {
                    float a = (j / (float)radial) * Mathf.PI * 2f;
                    float cos = Mathf.Cos(a), sin = Mathf.Sin(a);
                    int idx = i * (radial + 1) + j;
                    verts[idx] = new Vector3(cos * r, sin * r, z);
                    // Outward radial normal, tilted slightly down the taper for rim.
                    normals[idx] = new Vector3(cos, sin, mouthRadius / coneLength).normalized;
                    uvs[idx] = new Vector2(j / (float)radial, t);
                    _colors[idx] = new Color(1f, 1f, 1f, 0f);
                }
            }

            var tris = new int[len * radial * 6];
            int ti = 0;
            for (int i = 0; i < len; i++)
            {
                for (int j = 0; j < radial; j++)
                {
                    int aI = i * (radial + 1) + j;
                    int bI = aI + radial + 1;
                    tris[ti++] = aI; tris[ti++] = bI; tris[ti++] = aI + 1;
                    tris[ti++] = aI + 1; tris[ti++] = bI; tris[ti++] = bI + 1;
                }
            }

            _mesh = new Mesh { name = name + "_ConeMesh" };
            _mesh.MarkDynamic();
            _mesh.SetVertices(verts);
            _mesh.SetNormals(normals);
            _mesh.SetUVs(0, uvs);
            _mesh.SetColors(_colors);
            _mesh.SetTriangles(tris, 0, false);
            _mesh.bounds = new Bounds(
                new Vector3(0f, 0f, -coneLength * 0.5f),
                new Vector3(mouthRadius * 2f, mouthRadius * 2f, coneLength * 1.5f));
            if (meshFilter != null) meshFilter.sharedMesh = _mesh;
            if (meshRenderer != null) meshRenderer.enabled = false;
        }

        void OnDestroy()
        {
            if (_mesh == null) return;
            if (Application.isPlaying) Destroy(_mesh); else DestroyImmediate(_mesh);
        }
    }
}
