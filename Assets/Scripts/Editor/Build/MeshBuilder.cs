using System.Collections.Generic;
using UnityEngine;

namespace Tarsiege.EditorBuild
{
    internal enum MeshUvMode
    {
        PerFace,
        WorldAligned,
    }

    /// <summary>
    /// Appending mesh composer shared by the forges (MeshForge, ArchitectureForge,
    /// SkyForge). Quads are emitted with duplicated vertices, so RecalculateNormals
    /// yields hard (flat) edges; cylinder/lathe/loft rings share vertices around
    /// the circumference for smooth curvature. Extracted from MeshForge so other
    /// forges can compose meshes; behavior of the original primitives is unchanged.
    /// </summary>
    internal class MeshBuilder
    {
        readonly List<Vector3> _v = new List<Vector3>();
        readonly List<Vector2> _uv = new List<Vector2>();
        readonly List<int> _t = new List<int>();
        readonly MeshUvMode _uvMode;

        public MeshBuilder(MeshUvMode uvMode = MeshUvMode.PerFace)
        {
            _uvMode = uvMode;
        }

        public Mesh Build(string name, float smoothingAngleDeg = 180f)
        {
            var mesh = new Mesh { name = name };
            if (_v.Count > 65000 ||
                (smoothingAngleDeg < 179.999f && _t.Count > 65000))
                mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            if (smoothingAngleDeg >= 179.999f)
            {
                mesh.SetVertices(_v);
                mesh.SetUVs(0, _uv);
                mesh.SetTriangles(_t, 0);
                mesh.RecalculateNormals();
            }
            else
            {
                BuildWithSmoothingAngle(mesh, smoothingAngleDeg);
            }
            // Neutral surface-history channels (R=AO 1, G=scorch 0, B=wear 0,
            // A=emission gain 1) so composed meshes can share materials with the
            // vertex-baked FBX hardware without inheriting scorch or wear.
            var neutral = new Color32(255, 0, 0, 255);
            var bakeColors = new Color32[mesh.vertexCount];
            for (int i = 0; i < bakeColors.Length; i++) bakeColors[i] = neutral;
            mesh.colors32 = bakeColors;
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            return mesh;
        }

        readonly struct PositionKey : System.IEquatable<PositionKey>
        {
            const float Quantize = 100000f;
            readonly int _x;
            readonly int _y;
            readonly int _z;

            public PositionKey(Vector3 value)
            {
                _x = Mathf.RoundToInt(value.x * Quantize);
                _y = Mathf.RoundToInt(value.y * Quantize);
                _z = Mathf.RoundToInt(value.z * Quantize);
            }

            public bool Equals(PositionKey other) =>
                _x == other._x && _y == other._y && _z == other._z;
            public override bool Equals(object obj) =>
                obj is PositionKey other && Equals(other);
            public override int GetHashCode()
            {
                unchecked
                {
                    int hash = _x;
                    hash = hash * 397 ^ _y;
                    return hash * 397 ^ _z;
                }
            }
        }

        /// <summary>
        /// Builds one vertex per triangle corner, then welds only the normal field
        /// across coincident positions whose incident faces fall inside the supplied
        /// angle. Geometry and UV seams remain untouched, while sharp loft stations
        /// gain the split normals needed for a stable machined highlight line.
        /// </summary>
        void BuildWithSmoothingAngle(Mesh mesh, float smoothingAngleDeg)
        {
            int faceCount = _t.Count / 3;
            var faceNormals = new Vector3[faceCount];
            var faceAreaNormals = new Vector3[faceCount];
            var incidentFaces = new Dictionary<PositionKey, List<int>>();

            for (int face = 0; face < faceCount; face++)
            {
                int tri = face * 3;
                Vector3 a = _v[_t[tri]];
                Vector3 b = _v[_t[tri + 1]];
                Vector3 c = _v[_t[tri + 2]];
                Vector3 areaNormal = Vector3.Cross(b - a, c - a);
                faceAreaNormals[face] = areaNormal;
                faceNormals[face] = areaNormal.sqrMagnitude > 0.0000000001f
                    ? areaNormal.normalized
                    : Vector3.up;

                for (int corner = 0; corner < 3; corner++)
                {
                    var key = new PositionKey(_v[_t[tri + corner]]);
                    if (!incidentFaces.TryGetValue(key, out List<int> faces))
                    {
                        faces = new List<int>(6);
                        incidentFaces.Add(key, faces);
                    }
                    if (faces.Count == 0 || faces[faces.Count - 1] != face)
                        faces.Add(face);
                }
            }

            float minDot = Mathf.Cos(
                Mathf.Clamp(smoothingAngleDeg, 0f, 180f) * Mathf.Deg2Rad);
            var vertices = new List<Vector3>(_t.Count);
            var uvs = new List<Vector2>(_t.Count);
            var normals = new List<Vector3>(_t.Count);
            var triangles = new int[_t.Count];

            for (int corner = 0; corner < _t.Count; corner++)
            {
                int source = _t[corner];
                int face = corner / 3;
                Vector3 position = _v[source];
                Vector3 normal = Vector3.zero;
                List<int> neighbours = incidentFaces[new PositionKey(position)];
                for (int i = 0; i < neighbours.Count; i++)
                {
                    int neighbour = neighbours[i];
                    if (Vector3.Dot(faceNormals[face], faceNormals[neighbour]) >= minDot)
                        normal += faceAreaNormals[neighbour];
                }
                if (normal.sqrMagnitude < 0.0000000001f)
                    normal = faceNormals[face];
                else
                    normal.Normalize();

                vertices.Add(position);
                uvs.Add(source < _uv.Count ? _uv[source] : Vector2.zero);
                normals.Add(normal);
                triangles[corner] = corner;
            }

            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uvs);
            mesh.SetNormals(normals);
            mesh.SetTriangles(triangles, 0);
        }

        // ------------------------------------------------------------ primitives

        /// <summary>Flat quad a-b-c-d (triangles abc, acd). Normal = cross(b-a, c-a).</summary>
        public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            int i = _v.Count;
            _v.Add(a); _v.Add(b); _v.Add(c); _v.Add(d);
            if (_uvMode == MeshUvMode.WorldAligned)
            {
                Vector3 n = Vector3.Cross(b - a, c - a).normalized;
                Vector3 abs = new Vector3(Mathf.Abs(n.x), Mathf.Abs(n.y), Mathf.Abs(n.z));
                Vector2 Project(Vector3 p)
                {
                    if (abs.y >= abs.x && abs.y >= abs.z)
                        return new Vector2(p.x, p.z);
                    if (abs.x >= abs.z)
                        return new Vector2(p.z, p.y);
                    return new Vector2(p.x, p.y);
                }
                _uv.Add(Project(a));
                _uv.Add(Project(b));
                _uv.Add(Project(c));
                _uv.Add(Project(d));
            }
            else
            {
                float w = (b - a).magnitude, h = (d - a).magnitude;
                _uv.Add(new Vector2(0f, 0f));
                _uv.Add(new Vector2(w, 0f));
                _uv.Add(new Vector2(w, h));
                _uv.Add(new Vector2(0f, h));
            }
            _t.Add(i); _t.Add(i + 1); _t.Add(i + 2);
            _t.Add(i); _t.Add(i + 2); _t.Add(i + 3);
        }

        /// <summary>Face centered at c spanning +/-right, +/-up; outward normal = up x right.</summary>
        void Face(Matrix4x4 m, Vector3 c, Vector3 right, Vector3 up)
        {
            Quad(m.MultiplyPoint3x4(c - right - up),
                 m.MultiplyPoint3x4(c - right + up),
                 m.MultiplyPoint3x4(c + right + up),
                 m.MultiplyPoint3x4(c + right - up));
        }

        public void Box(Vector3 center, Vector3 size) =>
            Box(Matrix4x4.TRS(center, Quaternion.identity, Vector3.one), size);

        public void Box(Matrix4x4 m, Vector3 size)
        {
            float hx = size.x * 0.5f, hy = size.y * 0.5f, hz = size.z * 0.5f;
            Face(m, new Vector3(hx, 0, 0), new Vector3(0, 0, hz), new Vector3(0, hy, 0));
            Face(m, new Vector3(-hx, 0, 0), new Vector3(0, 0, -hz), new Vector3(0, hy, 0));
            Face(m, new Vector3(0, hy, 0), new Vector3(hx, 0, 0), new Vector3(0, 0, hz));
            Face(m, new Vector3(0, -hy, 0), new Vector3(hx, 0, 0), new Vector3(0, 0, -hz));
            Face(m, new Vector3(0, 0, hz), new Vector3(-hx, 0, 0), new Vector3(0, hy, 0));
            Face(m, new Vector3(0, 0, -hz), new Vector3(hx, 0, 0), new Vector3(0, hy, 0));
        }

        /// <summary>
        /// Box with its four long edges chamfered: an octagonal cross-section in the
        /// local XZ plane extruded along local Y, centered on the matrix origin (same
        /// axis convention as Cylinder, so AlongZ-style matrices orient it).
        ///
        /// A hard 90-degree edge catches no specular highlight, which is most of what
        /// makes an untextured box read as a plastic block rather than a machined
        /// part. size is the full un-chamfered extent; chamfer is clamped so it can
        /// never exceed half the smaller footprint axis.
        /// </summary>
        public void ChamferBox(Matrix4x4 m, Vector3 size, float chamfer)
        {
            float hx = size.x * 0.5f, hy = size.y * 0.5f, hz = size.z * 0.5f;
            float c = Mathf.Clamp(chamfer, 0f, Mathf.Min(hx, hz) * 0.9f);

            // Counter-clockwise around local Y, matching Cylinder's ring direction.
            var ring = new[]
            {
                new Vector2(hx, -hz + c), new Vector2(hx, hz - c),
                new Vector2(hx - c, hz), new Vector2(-hx + c, hz),
                new Vector2(-hx, hz - c), new Vector2(-hx, -hz + c),
                new Vector2(-hx + c, -hz), new Vector2(hx - c, -hz),
            };
            int n = ring.Length;

            int baseIdx = _v.Count;
            for (int j = 0; j <= n; j++)
            {
                Vector2 p = ring[j % n];
                _v.Add(m.MultiplyPoint3x4(new Vector3(p.x, -hy, p.y)));
                _uv.Add(new Vector2(j / (float)n, 0f));
                _v.Add(m.MultiplyPoint3x4(new Vector3(p.x, hy, p.y)));
                _uv.Add(new Vector2(j / (float)n, size.y));
            }
            for (int j = 0; j < n; j++)
            {
                int b0 = baseIdx + j * 2, t0 = b0 + 1, b1 = b0 + 2, t1 = b0 + 3;
                _t.Add(b0); _t.Add(t0); _t.Add(t1);
                _t.Add(b0); _t.Add(t1); _t.Add(b1);
            }
            ChamferCap(m, ring, hy, up: true);
            ChamferCap(m, ring, -hy, up: false);
        }

        void ChamferCap(Matrix4x4 m, Vector2[] ring, float y, bool up)
        {
            int n = ring.Length;
            int c = _v.Count;
            _v.Add(m.MultiplyPoint3x4(new Vector3(0f, y, 0f)));
            _uv.Add(new Vector2(0.5f, 0.5f));
            for (int j = 0; j <= n; j++)
            {
                Vector2 p = ring[j % n];
                _v.Add(m.MultiplyPoint3x4(new Vector3(p.x, y, p.y)));
                _uv.Add(new Vector2(0.5f, 0.5f));
            }
            for (int j = 0; j < n; j++)
            {
                if (up) { _t.Add(c); _t.Add(c + 2 + j); _t.Add(c + 1 + j); }
                else { _t.Add(c); _t.Add(c + 1 + j); _t.Add(c + 2 + j); }
            }
        }

        /// <summary>Prism with rectangular bottom/top footprints (base at y=0, top at y=height).</summary>
        public void TrapezoidPrism(Matrix4x4 m, Vector2 bottomSize, Vector2 topSize, float height)
        {
            float bx = bottomSize.x * 0.5f, bz = bottomSize.y * 0.5f;
            float tx = topSize.x * 0.5f, tz = topSize.y * 0.5f;
            Vector3 P(Vector3 p) => m.MultiplyPoint3x4(p);

            Vector3 b0 = P(new Vector3(-bx, 0, -bz)), b1 = P(new Vector3(bx, 0, -bz));
            Vector3 b2 = P(new Vector3(bx, 0, bz)), b3 = P(new Vector3(-bx, 0, bz));
            Vector3 t0 = P(new Vector3(-tx, height, -tz)), t1 = P(new Vector3(tx, height, -tz));
            Vector3 t2 = P(new Vector3(tx, height, tz)), t3 = P(new Vector3(-tx, height, tz));

            Quad(b0, b1, b2, b3);   // bottom (-Y)
            Quad(t3, t2, t1, t0);   // top (+Y)
            Quad(b0, t0, t1, b1);   // front (-Z)
            Quad(b1, t1, t2, b2);   // right (+X)
            Quad(b2, t2, t3, b3);   // back (+Z)
            Quad(b3, t3, t0, b0);   // left (-X)
        }

        /// <summary>Cylinder along local Y, centered at the matrix origin. Smooth sides, flat caps.</summary>
        public void Cylinder(Matrix4x4 m, float radius, float height, int segments, bool capped)
        {
            float hy = height * 0.5f;
            int baseIdx = _v.Count;
            for (int j = 0; j <= segments; j++)
            {
                float a = j / (float)segments * Mathf.PI * 2f;
                var dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                _v.Add(m.MultiplyPoint3x4(dir * radius + Vector3.down * hy));
                _uv.Add(new Vector2(j / (float)segments, 0f));
                _v.Add(m.MultiplyPoint3x4(dir * radius + Vector3.up * hy));
                _uv.Add(new Vector2(j / (float)segments, 1f));
            }
            for (int j = 0; j < segments; j++)
            {
                int b0 = baseIdx + j * 2, t0 = b0 + 1, b1 = b0 + 2, t1 = b0 + 3;
                _t.Add(b0); _t.Add(t0); _t.Add(t1);
                _t.Add(b0); _t.Add(t1); _t.Add(b1);
            }
            if (!capped) return;
            CapFan(m, radius, hy, segments, up: true);
            CapFan(m, radius, -hy, segments, up: false);
        }

        void CapFan(Matrix4x4 m, float radius, float y, int segments, bool up)
        {
            int c = _v.Count;
            _v.Add(m.MultiplyPoint3x4(new Vector3(0f, y, 0f)));
            _uv.Add(new Vector2(0.5f, 0.5f));
            for (int j = 0; j <= segments; j++)
            {
                float a = j / (float)segments * Mathf.PI * 2f;
                _v.Add(m.MultiplyPoint3x4(new Vector3(Mathf.Cos(a) * radius, y, Mathf.Sin(a) * radius)));
                _uv.Add(new Vector2(0.5f + Mathf.Cos(a) * 0.5f, 0.5f + Mathf.Sin(a) * 0.5f));
            }
            for (int j = 0; j < segments; j++)
            {
                if (up) { _t.Add(c); _t.Add(c + 2 + j); _t.Add(c + 1 + j); }
                else { _t.Add(c); _t.Add(c + 1 + j); _t.Add(c + 2 + j); }
            }
        }

        /// <summary>
        /// Surface of revolution around local Y from a (radius, y) profile.
        /// Each band has its own ring vertices: hard edges between bands, smooth
        /// around the circumference. Profile should start/end at radius 0 to close.
        /// </summary>
        public void Lathe(Matrix4x4 m, Vector2[] profile, int segments) =>
            ArcLathe(m, profile, segments, 0f, 360f);

        /// <summary>Controlled low-sided dome around local Y, optionally flat-capped at the equator.</summary>
        public void Hemisphere(Matrix4x4 m, float radius, int segments = 12,
                               int rings = 3, bool upper = true, bool capped = true)
        {
            rings = Mathf.Max(2, rings);
            var profile = new Vector2[rings + 1 + (capped ? 1 : 0)];
            float sign = upper ? 1f : -1f;
            for (int i = 0; i <= rings; i++)
            {
                float angle = i / (float)rings * Mathf.PI * 0.5f;
                profile[i] = new Vector2(
                    Mathf.Sin(angle) * radius,
                    Mathf.Cos(angle) * radius * sign);
            }
            if (capped) profile[profile.Length - 1] = Vector2.zero;
            Lathe(m, profile, Mathf.Max(6, segments));
        }

        /// <summary>Low-sided capsule around local Y with a controlled lathed profile.</summary>
        public void Capsule(Matrix4x4 m, float radius, float cylinderHeight,
                            int segments = 12, int domeRings = 3)
        {
            domeRings = Mathf.Max(2, domeRings);
            float half = Mathf.Max(0f, cylinderHeight) * 0.5f;
            var profile = new Vector2[domeRings * 2 + 2];
            int cursor = 0;
            for (int i = 0; i <= domeRings; i++)
            {
                float angle = -Mathf.PI * 0.5f +
                              i / (float)domeRings * Mathf.PI * 0.5f;
                profile[cursor++] = new Vector2(
                    Mathf.Cos(angle) * radius,
                    -half + Mathf.Sin(angle) * radius);
            }
            for (int i = 0; i <= domeRings; i++)
            {
                float angle = i / (float)domeRings * Mathf.PI * 0.5f;
                profile[cursor++] = new Vector2(
                    Mathf.Cos(angle) * radius,
                    half + Mathf.Sin(angle) * radius);
            }
            Lathe(m, profile, Mathf.Max(6, segments));
        }

        /// <summary>
        /// Partial surface of revolution: Lathe restricted to
        /// [startDeg, startDeg + sweepDeg]. Open ends are left uncapped — the
        /// profile itself is the visible edge, which is what an open cradle or a
        /// wedge insert wants. A 360 sweep is exactly the full Lathe.
        /// </summary>
        public void ArcLathe(Matrix4x4 m, Vector2[] profile, int segments,
                             float startDeg, float sweepDeg)
        {
            for (int p = 0; p < profile.Length - 1; p++)
            {
                Vector2 p0 = profile[p], p1 = profile[p + 1];
                int baseIdx = _v.Count;
                for (int j = 0; j <= segments; j++)
                {
                    float a = (startDeg + j / (float)segments * sweepDeg) * Mathf.Deg2Rad;
                    var dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                    _v.Add(m.MultiplyPoint3x4(dir * p0.x + Vector3.up * p0.y));
                    _uv.Add(new Vector2(j / (float)segments, p / (float)profile.Length));
                    _v.Add(m.MultiplyPoint3x4(dir * p1.x + Vector3.up * p1.y));
                    _uv.Add(new Vector2(j / (float)segments, (p + 1) / (float)profile.Length));
                }
                // Winding depends on travel direction: ascending y keeps outward normals
                // for outward-facing bands; descending (returning toward axis on top
                // surfaces) is handled by the same winding since radius direction flips.
                for (int j = 0; j < segments; j++)
                {
                    int b0 = baseIdx + j * 2, t0 = b0 + 1, b1 = b0 + 2, t1 = b0 + 3;
                    _t.Add(b0); _t.Add(t0); _t.Add(t1);
                    _t.Add(b0); _t.Add(t1); _t.Add(b1);
                }
            }
        }

        public void Octahedron(Vector3 center, float size)
        {
            Vector3 px = center + Vector3.right * size, nx = center - Vector3.right * size;
            Vector3 py = center + Vector3.up * size, ny = center - Vector3.up * size;
            Vector3 pz = center + Vector3.forward * size, nz = center - Vector3.forward * size;
            Tri(py, pz, px); Tri(py, px, nz); Tri(py, nz, nx); Tri(py, nx, pz);
            Tri(ny, px, pz); Tri(ny, nz, px); Tri(ny, nx, nz); Tri(ny, pz, nx);
        }

        void Tri(Vector3 a, Vector3 b, Vector3 c)
        {
            int i = _v.Count;
            _v.Add(a); _v.Add(b); _v.Add(c);
            _uv.Add(new Vector2(0f, 0f)); _uv.Add(new Vector2(1f, 0f)); _uv.Add(new Vector2(0.5f, 1f));
            _t.Add(i); _t.Add(i + 1); _t.Add(i + 2);
        }

        /// <summary>Noise-displaced icosphere, flat shaded (scatter-fallback rocks).</summary>
        public void IcosphereRock(Matrix4x4 m, float radius, int seed, float noiseAmp, int subdivisions)
        {
            float t = (1f + Mathf.Sqrt(5f)) / 2f;
            var verts = new List<Vector3>
            {
                new Vector3(-1, t, 0), new Vector3(1, t, 0), new Vector3(-1, -t, 0), new Vector3(1, -t, 0),
                new Vector3(0, -1, t), new Vector3(0, 1, t), new Vector3(0, -1, -t), new Vector3(0, 1, -t),
                new Vector3(t, 0, -1), new Vector3(t, 0, 1), new Vector3(-t, 0, -1), new Vector3(-t, 0, 1),
            };
            for (int i = 0; i < verts.Count; i++) verts[i] = verts[i].normalized;
            var faces = new List<int[]>
            {
                new[]{0,11,5}, new[]{0,5,1}, new[]{0,1,7}, new[]{0,7,10}, new[]{0,10,11},
                new[]{1,5,9}, new[]{5,11,4}, new[]{11,10,2}, new[]{10,7,6}, new[]{7,1,8},
                new[]{3,9,4}, new[]{3,4,2}, new[]{3,2,6}, new[]{3,6,8}, new[]{3,8,9},
                new[]{4,9,5}, new[]{2,4,11}, new[]{6,2,10}, new[]{8,6,7}, new[]{9,8,1},
            };
            for (int s = 0; s < subdivisions; s++)
            {
                var next = new List<int[]>();
                var midCache = new Dictionary<long, int>();
                int Mid(int a, int b)
                {
                    long key = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
                    if (midCache.TryGetValue(key, out int idx)) return idx;
                    verts.Add(((verts[a] + verts[b]) * 0.5f).normalized);
                    midCache[key] = verts.Count - 1;
                    return verts.Count - 1;
                }
                foreach (int[] f in faces)
                {
                    int ab = Mid(f[0], f[1]), bc = Mid(f[1], f[2]), ca = Mid(f[2], f[0]);
                    next.Add(new[] { f[0], ab, ca });
                    next.Add(new[] { f[1], bc, ab });
                    next.Add(new[] { f[2], ca, bc });
                    next.Add(new[] { ab, bc, ca });
                }
                faces = next;
            }

            // Displace along the normal with layered perlin (deterministic per seed).
            float o = seed * 7.31f;
            var displaced = new Vector3[verts.Count];
            for (int i = 0; i < verts.Count; i++)
            {
                Vector3 v = verts[i];
                float n = (Mathf.PerlinNoise(v.x * 1.7f + o, v.y * 1.7f + o) +
                           Mathf.PerlinNoise(v.y * 1.7f + o + 31f, v.z * 1.7f + o + 31f) +
                           Mathf.PerlinNoise(v.z * 1.7f + o + 67f, v.x * 1.7f + o + 67f)) / 3f;
                float r = radius * (1f + noiseAmp * (n * 2f - 1f));
                displaced[i] = v * r;
            }

            // Flat shading: unique vertices per triangle. The face list above is
            // wound so that cross(v1-v0, v2-v0) points outward — Unity's
            // front-face convention — so triangles are emitted in order.
            foreach (int[] f in faces)
            {
                Tri(m.MultiplyPoint3x4(displaced[f[0]]),
                    m.MultiplyPoint3x4(displaced[f[1]]),
                    m.MultiplyPoint3x4(displaced[f[2]]));
            }
        }

        // ------------------------------------------------------- swept surfaces (v2)

        /// <summary>
        /// Closed 2D profile polygon swept along a spine polyline. One shared
        /// vertex ring per station — smooth both along the path and around the
        /// section — with optional flat cap fans on both ends. Profile points are
        /// counter-clockwise in the (right, up) frame plane; frames are
        /// parallel-transported along the spine from an initial frame built
        /// against world up (world forward for near-vertical spines). Optional
        /// per-station arrays (length = spine length) scale the profile on its
        /// two axes and roll it in degrees. Note: for a spine along +Z the frame
        /// right axis maps to -X, so asymmetric profiles appear mirrored in X;
        /// symmetric profiles are unaffected.
        /// </summary>
        public void Loft(Vector3[] spine, Vector2[] profile, float[] scaleX = null,
                         float[] scaleY = null, float[] rollDeg = null, bool capEnds = true)
        {
            int n = spine.Length, pn = profile.Length;
            var right = new Vector3[n];
            var up = new Vector3[n];
            var tan = new Vector3[n];
            for (int i = 0; i < n; i++)
            {
                Vector3 d = i == 0 ? spine[1] - spine[0]
                          : i == n - 1 ? spine[i] - spine[i - 1]
                          : spine[i + 1] - spine[i - 1];
                tan[i] = d.normalized;
                if (i == 0)
                {
                    Vector3 upRef = Mathf.Abs(Vector3.Dot(tan[0], Vector3.up)) > 0.92f
                        ? Vector3.forward : Vector3.up;
                    right[0] = Vector3.Cross(tan[0], upRef).normalized;
                    up[0] = Vector3.Cross(right[0], tan[0]);
                }
                else
                {
                    Quaternion q = Quaternion.FromToRotation(tan[i - 1], tan[i]);
                    right[i] = q * right[i - 1];
                    up[i] = q * up[i - 1];
                }
            }

            int baseIdx = _v.Count;
            float vLen = 0f;
            for (int i = 0; i < n; i++)
            {
                if (i > 0) vLen += (spine[i] - spine[i - 1]).magnitude;
                float sx = scaleX?[i] ?? 1f, sy = scaleY?[i] ?? 1f;
                float roll = (rollDeg?[i] ?? 0f) * Mathf.Deg2Rad;
                float cr = Mathf.Cos(roll), sr = Mathf.Sin(roll);
                for (int j = 0; j <= pn; j++)
                {
                    Vector2 p = profile[j % pn];
                    var q = new Vector2(p.x * cr - p.y * sr, p.x * sr + p.y * cr);
                    _v.Add(spine[i] + right[i] * (q.x * sx) + up[i] * (q.y * sy));
                    _uv.Add(new Vector2(j / (float)pn, vLen));
                }
            }
            for (int i = 0; i < n - 1; i++)
            {
                for (int j = 0; j < pn; j++)
                {
                    int b0 = baseIdx + i * (pn + 1) + j;
                    int t0 = b0 + pn + 1, b1 = b0 + 1, t1 = t0 + 1;
                    _t.Add(b0); _t.Add(t0); _t.Add(t1);
                    _t.Add(b0); _t.Add(t1); _t.Add(b1);
                }
            }
            if (!capEnds) return;
            LoftCap(spine[0], right[0], up[0], profile,
                    scaleX?[0] ?? 1f, scaleY?[0] ?? 1f, rollDeg?[0] ?? 0f, start: true);
            LoftCap(spine[n - 1], right[n - 1], up[n - 1], profile,
                    scaleX?[n - 1] ?? 1f, scaleY?[n - 1] ?? 1f, rollDeg?[n - 1] ?? 0f, start: false);
        }

        /// <summary>
        /// Loft with a compact rolled termination at each end. Two extra stations
        /// per end ease the section from a proportionally inset cap back to the full
        /// profile, producing a narrow specular bevel without changing the middle
        /// silhouette or requiring a bespoke profile.
        /// </summary>
        public void LoftRolledEnds(
            Vector3[] spine,
            Vector2[] profile,
            float chamfer,
            float[] scaleX = null,
            float[] scaleY = null,
            float[] rollDeg = null,
            bool capEnds = true)
        {
            if (spine == null || spine.Length < 2 || profile == null ||
                profile.Length < 3 || chamfer <= 0f)
            {
                Loft(spine, profile, scaleX, scaleY, rollDeg, capEnds);
                return;
            }

            int n = spine.Length;
            float startLength = (spine[1] - spine[0]).magnitude;
            float endLength = (spine[n - 1] - spine[n - 2]).magnitude;
            float rolled = Mathf.Min(chamfer,
                Mathf.Min(startLength, endLength) * 0.28f);
            Vector3 startDirection = (spine[1] - spine[0]).normalized;
            Vector3 endDirection = (spine[n - 1] - spine[n - 2]).normalized;

            var rolledSpine = new Vector3[n + 4];
            rolledSpine[0] = spine[0];
            rolledSpine[1] = spine[0] + startDirection * (rolled * 0.38f);
            rolledSpine[2] = spine[0] + startDirection * rolled;
            for (int i = 1; i < n - 1; i++)
                rolledSpine[i + 2] = spine[i];
            rolledSpine[n + 1] = spine[n - 1] - endDirection * rolled;
            rolledSpine[n + 2] = spine[n - 1] - endDirection * (rolled * 0.38f);
            rolledSpine[n + 3] = spine[n - 1];

            float profileRadius = 0f;
            for (int i = 0; i < profile.Length; i++)
                profileRadius = Mathf.Max(profileRadius, profile[i].magnitude);
            float insetScale = profileRadius > 0.0001f
                ? Mathf.Clamp(1f - chamfer / profileRadius, 0.58f, 0.94f)
                : 0.82f;

            var sx = new float[n + 4];
            var sy = new float[n + 4];
            var roll = new float[n + 4];
            float Source(float[] values, int index) => values != null ? values[index] : 1f;
            float SourceRoll(int index) => rollDeg != null ? rollDeg[index] : 0f;

            sx[0] = Source(scaleX, 0) * insetScale;
            sy[0] = Source(scaleY, 0) * insetScale;
            sx[1] = Source(scaleX, 0) * Mathf.Lerp(insetScale, 1f, 0.56f);
            sy[1] = Source(scaleY, 0) * Mathf.Lerp(insetScale, 1f, 0.56f);
            sx[2] = Source(scaleX, 0);
            sy[2] = Source(scaleY, 0);
            roll[0] = roll[1] = roll[2] = SourceRoll(0);
            for (int i = 1; i < n - 1; i++)
            {
                sx[i + 2] = Source(scaleX, i);
                sy[i + 2] = Source(scaleY, i);
                roll[i + 2] = SourceRoll(i);
            }
            sx[n + 1] = Source(scaleX, n - 1);
            sy[n + 1] = Source(scaleY, n - 1);
            sx[n + 2] = Source(scaleX, n - 1) * Mathf.Lerp(insetScale, 1f, 0.56f);
            sy[n + 2] = Source(scaleY, n - 1) * Mathf.Lerp(insetScale, 1f, 0.56f);
            sx[n + 3] = Source(scaleX, n - 1) * insetScale;
            sy[n + 3] = Source(scaleY, n - 1) * insetScale;
            roll[n + 1] = roll[n + 2] = roll[n + 3] = SourceRoll(n - 1);

            Loft(rolledSpine, profile, sx, sy, roll, capEnds);
        }

        void LoftCap(Vector3 center, Vector3 right, Vector3 up, Vector2[] profile,
                     float sx, float sy, float rollDeg, bool start)
        {
            int pn = profile.Length;
            float roll = rollDeg * Mathf.Deg2Rad;
            float cr = Mathf.Cos(roll), sr = Mathf.Sin(roll);
            var pts = new Vector3[pn];
            var flat = new Vector2[pn];
            Vector3 centroid = Vector3.zero;
            for (int j = 0; j < pn; j++)
            {
                Vector2 p = profile[j];
                flat[j] = new Vector2((p.x * cr - p.y * sr) * sx, (p.x * sr + p.y * cr) * sy);
                pts[j] = center + right * flat[j].x + up * flat[j].y;
                centroid += pts[j];
            }
            centroid /= pn;
            int c = _v.Count;
            _v.Add(centroid);
            _uv.Add(new Vector2(0.5f, 0.5f));
            for (int j = 0; j < pn; j++)
            {
                _v.Add(pts[j]);
                _uv.Add(new Vector2(0.5f, 0.5f) + flat[j] * 0.5f);
            }
            for (int j = 0; j < pn; j++)
            {
                int a = c + 1 + j, b = c + 1 + (j + 1) % pn;
                if (start) { _t.Add(c); _t.Add(a); _t.Add(b); }
                else { _t.Add(c); _t.Add(b); _t.Add(a); }
            }
        }

        /// <summary>Path-swept circular tube (cables, pipes, skids, frame rails).</summary>
        public void Tube(Vector3[] spine, float radius, int segments, bool capEnds = true)
        {
            Loft(spine, CirclePoints(segments, radius), null, null, null, capEnds);
        }

        // Symmetric ~10%-thickness airfoil section, closed loop TEupper -> upper
        // surface -> LE -> lower surface -> TElower (blunt trailing edge closed by
        // the wrap). x = chord fraction from the leading edge, y = half-thickness
        // for thickness parameter 1.0.
        static readonly float[] AirfoilF = { 1f, 0.62f, 0.30f, 0.10f, 0f, 0.10f, 0.30f, 0.62f, 1f };
        static readonly float[] AirfoilY = { 0.04f, 0.38f, 0.48f, 0.36f, 0f, -0.36f, -0.48f, -0.38f, -0.04f };

        /// <summary>
        /// Tapered swept wing panel lofted from a symmetric airfoil section.
        /// Root section sits at the matrix origin, the tip at local +X = span
        /// (negative span builds toward -X with correct winding — use it for the
        /// port side instead of mirror matrices). The leading edge points toward
        /// local +Z; the section pivot line sits at 30% chord; sweepDeg shifts
        /// the tip toward -Z. thickness is the thickness-to-chord ratio (~0.1).
        /// Both ends are capped. The matrix must not mirror (no negative scale).
        /// </summary>
        public void Airfoil(Matrix4x4 m, float rootChord, float tipChord, float span,
                            float sweepDeg, float thickness)
        {
            float dir = Mathf.Sign(span);
            span = Mathf.Abs(span);
            float sweep = span * Mathf.Tan(sweepDeg * Mathf.Deg2Rad);
            int pn = AirfoilF.Length;

            var rings = new Vector3[2][];
            for (int i = 0; i < 2; i++)
            {
                float chord = i == 0 ? rootChord : tipChord;
                float x = dir * span * i, zOff = -sweep * i;
                rings[i] = new Vector3[pn];
                for (int j = 0; j < pn; j++)
                    rings[i][j] = new Vector3(
                        x,
                        AirfoilY[j] * thickness * chord,
                        (0.3f - AirfoilF[j]) * chord + zOff);
            }

            int baseIdx = _v.Count;
            for (int i = 0; i < 2; i++)
            {
                for (int j = 0; j <= pn; j++)
                {
                    _v.Add(m.MultiplyPoint3x4(rings[i][j % pn]));
                    _uv.Add(new Vector2(j / (float)pn, i));
                }
            }
            for (int j = 0; j < pn; j++)
            {
                int r0 = baseIdx + j, r0n = r0 + 1;
                int r1 = baseIdx + pn + 1 + j, r1n = r1 + 1;
                if (dir > 0f)
                {
                    _t.Add(r0); _t.Add(r1n); _t.Add(r1);
                    _t.Add(r0); _t.Add(r0n); _t.Add(r1n);
                }
                else
                {
                    _t.Add(r0); _t.Add(r1); _t.Add(r1n);
                    _t.Add(r0); _t.Add(r1n); _t.Add(r0n);
                }
            }
            AirfoilCap(m, rings[0], dir, root: true);
            AirfoilCap(m, rings[1], dir, root: false);
        }

        void AirfoilCap(Matrix4x4 m, Vector3[] ring, float dir, bool root)
        {
            int pn = ring.Length;
            Vector3 centroid = Vector3.zero;
            for (int j = 0; j < pn; j++) centroid += ring[j];
            centroid /= pn;
            int c = _v.Count;
            _v.Add(m.MultiplyPoint3x4(centroid));
            _uv.Add(new Vector2(0.5f, 0.5f));
            for (int j = 0; j < pn; j++)
            {
                _v.Add(m.MultiplyPoint3x4(ring[j]));
                _uv.Add(new Vector2(j / (float)pn, root ? 0f : 1f));
            }
            // Tip cap faces +local X for positive spans; flips with dir/root.
            bool forward = root ^ (dir > 0f);
            for (int j = 0; j < pn; j++)
            {
                int a = c + 1 + j, b = c + 1 + (j + 1) % pn;
                if (forward) { _t.Add(c); _t.Add(a); _t.Add(b); }
                else { _t.Add(c); _t.Add(b); _t.Add(a); }
            }
        }

        /// <summary>Torus around local Y (rim rings, coils, collars). Smooth skin.</summary>
        public void Torus(Matrix4x4 m, float ringRadius, float tubeRadius, int segments, int sides)
        {
            var profile = new Vector2[sides + 1];
            for (int i = 0; i <= sides; i++)
            {
                float t = i / (float)sides * Mathf.PI * 2f;
                profile[i] = new Vector2(ringRadius + tubeRadius * Mathf.Cos(t),
                                         tubeRadius * Mathf.Sin(t));
            }
            Lathe(m, profile, segments);
        }

        // --------------------------------------------------------- profile helpers

        /// <summary>Counter-clockwise circle profile for Loft/Tube.</summary>
        public static Vector2[] CirclePoints(int segments, float radius = 1f)
        {
            var pts = new Vector2[segments];
            for (int j = 0; j < segments; j++)
            {
                float a = j / (float)segments * Mathf.PI * 2f;
                pts[j] = new Vector2(Mathf.Cos(a) * radius, Mathf.Sin(a) * radius);
            }
            return pts;
        }

        /// <summary>
        /// Counter-clockwise superellipse profile: exponent 2 = ellipse, higher
        /// values approach a chamfered rectangle (hull/sponson cross-sections).
        /// </summary>
        public static Vector2[] SuperEllipsePoints(int segments, float rx, float ry, float exponent)
        {
            var pts = new Vector2[segments];
            for (int j = 0; j < segments; j++)
            {
                float a = j / (float)segments * Mathf.PI * 2f;
                float c = Mathf.Cos(a), s = Mathf.Sin(a);
                pts[j] = new Vector2(
                    rx * Mathf.Sign(c) * Mathf.Pow(Mathf.Abs(c), 2f / exponent),
                    ry * Mathf.Sign(s) * Mathf.Pow(Mathf.Abs(s), 2f / exponent));
            }
            return pts;
        }

        /// <summary>Cubic bezier sampled to a polyline (curved spines for Tube/Loft).</summary>
        public static Vector3[] Bezier(Vector3 a, Vector3 b, Vector3 c, Vector3 d, int points)
        {
            var pts = new Vector3[points];
            for (int i = 0; i < points; i++)
            {
                float t = i / (float)(points - 1), u = 1f - t;
                pts[i] = u * u * u * a + 3f * u * u * t * b + 3f * u * t * t * c + t * t * t * d;
            }
            return pts;
        }
    }
}
