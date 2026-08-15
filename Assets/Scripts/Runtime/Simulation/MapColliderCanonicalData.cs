using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using Tarsiege.Simulation;
using UnityEngine;
using UnityEngine.Rendering;

namespace Tarsiege
{
    /// <summary>
    /// Canonical, explicitly supported collider shapes for manifest row 6101.
    /// New Unity collider subtypes are unsupported until a canonical rule is added.
    /// </summary>
    public enum MapColliderShapeKind : byte
    {
        Box = 1,
        Sphere = 2,
        Capsule = 3,
        Mesh = 4,
        Terrain = 5,
    }

    /// <summary>
    /// Fixed-layout canonical shape data. Primitive dimensions and centres are
    /// millimetres. Mesh and terrain source geometry are represented by a SHA-256
    /// digest over canonical, platform-independent source values, never cooked PhysX.
    /// Fields that do not apply to a shape are required to be zero.
    /// </summary>
    public readonly struct MapColliderShapeData
    {
        public readonly MapColliderShapeKind Kind;
        public readonly int CenterXMillimetres;
        public readonly int CenterYMillimetres;
        public readonly int CenterZMillimetres;
        public readonly int SizeXMillimetres;
        public readonly int SizeYMillimetres;
        public readonly int SizeZMillimetres;
        public readonly int RadiusMillimetres;
        public readonly int HeightMillimetres;
        public readonly byte CapsuleDirection;
        public readonly bool Convex;
        public readonly int CookingOptions;
        public readonly ContentHash256 GeometryDigest;

        public MapColliderShapeData(
            MapColliderShapeKind kind,
            int centerXMillimetres,
            int centerYMillimetres,
            int centerZMillimetres,
            int sizeXMillimetres,
            int sizeYMillimetres,
            int sizeZMillimetres,
            int radiusMillimetres,
            int heightMillimetres,
            byte capsuleDirection,
            bool convex,
            int cookingOptions,
            ContentHash256 geometryDigest)
        {
            Kind = kind;
            CenterXMillimetres = centerXMillimetres;
            CenterYMillimetres = centerYMillimetres;
            CenterZMillimetres = centerZMillimetres;
            SizeXMillimetres = sizeXMillimetres;
            SizeYMillimetres = sizeYMillimetres;
            SizeZMillimetres = sizeZMillimetres;
            RadiusMillimetres = radiusMillimetres;
            HeightMillimetres = heightMillimetres;
            CapsuleDirection = capsuleDirection;
            Convex = convex;
            CookingOptions = cookingOptions;
            GeometryDigest = geometryDigest;
        }

        public void ValidateOrThrow(uint stableColliderId)
        {
            if (!Enum.IsDefined(typeof(MapColliderShapeKind), Kind))
                throw new InvalidOperationException(
                    $"Map collider {stableColliderId} has unsupported shape tag {(byte)Kind}.");

            bool hasGeometry = !MapColliderCanonicalizer.IsZero(GeometryDigest);
            switch (Kind)
            {
                case MapColliderShapeKind.Box:
                    if (SizeXMillimetres <= 0 || SizeYMillimetres <= 0 ||
                        SizeZMillimetres <= 0)
                        throw InvalidDimension(stableColliderId);
                    RequireZero(stableColliderId, RadiusMillimetres, HeightMillimetres,
                        CapsuleDirection, Convex, CookingOptions, hasGeometry);
                    break;
                case MapColliderShapeKind.Sphere:
                    if (RadiusMillimetres <= 0)
                        throw InvalidDimension(stableColliderId);
                    if (SizeXMillimetres != 0 || SizeYMillimetres != 0 ||
                        SizeZMillimetres != 0 || HeightMillimetres != 0 ||
                        CapsuleDirection != 0 || Convex || CookingOptions != 0 ||
                        hasGeometry)
                        throw UnsupportedField(stableColliderId);
                    break;
                case MapColliderShapeKind.Capsule:
                    if (RadiusMillimetres <= 0 || HeightMillimetres <= 0)
                        throw InvalidDimension(stableColliderId);
                    if (CapsuleDirection > 2)
                        throw new InvalidOperationException(
                            $"Map collider {stableColliderId} has invalid capsule direction {CapsuleDirection}.");
                    if (SizeXMillimetres != 0 || SizeYMillimetres != 0 ||
                        SizeZMillimetres != 0 || Convex || CookingOptions != 0 || hasGeometry)
                        throw UnsupportedField(stableColliderId);
                    break;
                case MapColliderShapeKind.Mesh:
                    const MeshColliderCookingOptions supportedCooking =
                        MeshColliderCookingOptions.CookForFasterSimulation |
                        MeshColliderCookingOptions.EnableMeshCleaning |
                        MeshColliderCookingOptions.WeldColocatedVertices |
                        MeshColliderCookingOptions.UseFastMidphase;
                    if ((((MeshColliderCookingOptions)CookingOptions) &
                         ~supportedCooking) != 0)
                        throw new InvalidOperationException(
                            $"Map collider {stableColliderId} has unsupported mesh cooking option bits {CookingOptions}.");
                    if (CenterXMillimetres != 0 || CenterYMillimetres != 0 ||
                        CenterZMillimetres != 0 || SizeXMillimetres != 0 ||
                        SizeYMillimetres != 0 || SizeZMillimetres != 0 ||
                        RadiusMillimetres != 0 || HeightMillimetres != 0 ||
                        CapsuleDirection != 0 || !hasGeometry)
                        throw UnsupportedField(stableColliderId);
                    break;
                case MapColliderShapeKind.Terrain:
                    if (SizeXMillimetres <= 0 || SizeYMillimetres <= 0 ||
                        SizeZMillimetres <= 0)
                        throw InvalidDimension(stableColliderId);
                    if (CenterXMillimetres != 0 || CenterYMillimetres != 0 ||
                        CenterZMillimetres != 0 || RadiusMillimetres != 0 ||
                        HeightMillimetres != 0 || CapsuleDirection != 0 ||
                        Convex || CookingOptions != 0 || !hasGeometry)
                        throw UnsupportedField(stableColliderId);
                    break;
            }
        }

        static void RequireZero(
            uint id, int a, int b, byte c, bool d, int e, bool digest)
        {
            if (a != 0 || b != 0 || c != 0 || d || e != 0 || digest)
                throw UnsupportedField(id);
        }

        static InvalidOperationException UnsupportedField(uint id) =>
            new InvalidOperationException(
                $"Map collider {id} carries shape data outside its explicit canonical rule.");

        static InvalidOperationException InvalidDimension(uint id) =>
            new InvalidOperationException(
                $"Map collider {id} has a non-positive canonical shape dimension.");
    }

    /// <summary>
    /// Canonical physics-material assignment. Identity is the AssetDatabase GUID
    /// split into two 64-bit words; values are micro-units so simulation edits do
    /// not disappear under display precision. A null material is an explicit zero row.
    /// </summary>
    public readonly struct MapPhysicsMaterialData
    {
        public readonly bool IsAssigned;
        public readonly ulong IdentityA;
        public readonly ulong IdentityB;
        public readonly int DynamicFrictionMicro;
        public readonly int StaticFrictionMicro;
        public readonly int BouncinessMicro;
        public readonly byte FrictionCombine;
        public readonly byte BounceCombine;

        public MapPhysicsMaterialData(
            bool isAssigned,
            ulong identityA,
            ulong identityB,
            int dynamicFrictionMicro,
            int staticFrictionMicro,
            int bouncinessMicro,
            byte frictionCombine,
            byte bounceCombine)
        {
            IsAssigned = isAssigned;
            IdentityA = identityA;
            IdentityB = identityB;
            DynamicFrictionMicro = dynamicFrictionMicro;
            StaticFrictionMicro = staticFrictionMicro;
            BouncinessMicro = bouncinessMicro;
            FrictionCombine = frictionCombine;
            BounceCombine = bounceCombine;
        }

        public void ValidateOrThrow(uint stableColliderId)
        {
            if (!IsAssigned)
            {
                if (IdentityA != 0UL || IdentityB != 0UL ||
                    DynamicFrictionMicro != 0 || StaticFrictionMicro != 0 ||
                    BouncinessMicro != 0 || FrictionCombine != 0 || BounceCombine != 0)
                    throw new InvalidOperationException(
                        $"Map collider {stableColliderId} has material data without an assignment.");
                return;
            }

            if (IdentityA == 0UL && IdentityB == 0UL)
                throw new InvalidOperationException(
                    $"Map collider {stableColliderId} has an assigned physics material without stable identity.");
            if (!Enum.IsDefined(typeof(PhysicsMaterialCombine),
                    (PhysicsMaterialCombine)(int)FrictionCombine) ||
                !Enum.IsDefined(typeof(PhysicsMaterialCombine),
                    (PhysicsMaterialCombine)(int)BounceCombine))
                throw new InvalidOperationException(
                    $"Map collider {stableColliderId} has an invalid physics-material combine mode.");
        }
    }

    /// <summary>
    /// Canonical capture and source-geometry digests for map colliders.
    /// The reflected property allowlists are intentional: an engine upgrade that
    /// adds a serialized collision property fails the forge until it is classified.
    /// </summary>
    internal static class MapColliderCanonicalizer
    {
        const int MicroScale = 1000000;

        static readonly string[] ColliderProperties =
        {
            "GeometryHolder", "attachedArticulationBody", "attachedRigidbody",
            "bounds", "contactOffset", "enabled", "excludeLayers",
            "hasModifiableContacts", "includeLayers", "isTrigger",
            "layerOverridePriority", "material", "providesContacts", "sharedMaterial",
        };
        static readonly string[] BoxProperties = { "center", "size" };
        static readonly string[] SphereProperties = { "center", "radius" };
        static readonly string[] CapsuleProperties = { "center", "direction", "height", "radius" };
        static readonly string[] MeshProperties = { "convex", "cookingOptions", "sharedMesh" };
        static readonly string[] TerrainProperties = { "terrainData" };

        internal static void ValidateSupportedPropertySurface(Collider collider, bool requireStatic = true)
        {
            if (collider == null) throw new ArgumentNullException(nameof(collider));
            AssertPropertySurface(typeof(Collider), ColliderProperties);

            Type exact = collider.GetType();
            if (exact == typeof(BoxCollider)) AssertPropertySurface(exact, BoxProperties);
            else if (exact == typeof(SphereCollider)) AssertPropertySurface(exact, SphereProperties);
            else if (exact == typeof(CapsuleCollider)) AssertPropertySurface(exact, CapsuleProperties);
            else if (exact == typeof(MeshCollider)) AssertPropertySurface(exact, MeshProperties);
            else if (exact == typeof(TerrainCollider)) AssertPropertySurface(exact, TerrainProperties);
            else
                throw new InvalidOperationException(
                    collider.name + ": unsupported static collider subtype " +
                    exact.FullName + "; row 6101 has no canonical shape rule.");

            if (requireStatic && (collider.attachedRigidbody != null || collider.attachedArticulationBody != null))
                throw new InvalidOperationException(
                    collider.name + ": a static map collider may not be attached to a " +
                    "Rigidbody or ArticulationBody; encode it as dynamic content.");
        }

        static void AssertPropertySurface(Type type, string[] expected)
        {
            PropertyInfo[] properties = type.GetProperties(
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly);
            var actual = new List<string>(properties.Length);
            for (int i = 0; i < properties.Length; i++) actual.Add(properties[i].Name);
            actual.Sort(StringComparer.Ordinal);

            var wanted = new List<string>(expected);
            wanted.Sort(StringComparer.Ordinal);
            if (actual.Count == wanted.Count)
            {
                bool equal = true;
                for (int i = 0; i < actual.Count; i++)
                    if (!string.Equals(actual[i], wanted[i], StringComparison.Ordinal))
                    {
                        equal = false;
                        break;
                    }
                if (equal) return;
            }

            throw new InvalidOperationException(
                type.FullName + ": public collider property surface changed. Actual=[" +
                string.Join(",", actual) + "], canonical rule=[" +
                string.Join(",", wanted) + "]. Classify every new collision property " +
                "before regenerating row 6101.");
        }

        internal static MapColliderShapeData CaptureShape(Collider collider, bool requireStatic = true)
        {
            ValidateSupportedPropertySurface(collider, requireStatic);

            if (collider.GetType() == typeof(BoxCollider))
            {
                var box = (BoxCollider)collider;
                return new MapColliderShapeData(
                    MapColliderShapeKind.Box,
                    Q(box.center.x, MapColliderIdentity.PositionScale),
                    Q(box.center.y, MapColliderIdentity.PositionScale),
                    Q(box.center.z, MapColliderIdentity.PositionScale),
                    Q(box.size.x, MapColliderIdentity.PositionScale),
                    Q(box.size.y, MapColliderIdentity.PositionScale),
                    Q(box.size.z, MapColliderIdentity.PositionScale),
                    0, 0, 0, false, 0, default);
            }
            if (collider.GetType() == typeof(SphereCollider))
            {
                var sphere = (SphereCollider)collider;
                return new MapColliderShapeData(
                    MapColliderShapeKind.Sphere,
                    Q(sphere.center.x, MapColliderIdentity.PositionScale),
                    Q(sphere.center.y, MapColliderIdentity.PositionScale),
                    Q(sphere.center.z, MapColliderIdentity.PositionScale),
                    0, 0, 0,
                    Q(sphere.radius, MapColliderIdentity.PositionScale),
                    0, 0, false, 0, default);
            }
            if (collider.GetType() == typeof(CapsuleCollider))
            {
                var capsule = (CapsuleCollider)collider;
                if (capsule.direction < 0 || capsule.direction > 2)
                    throw new InvalidOperationException(
                        collider.name + ": unsupported capsule direction " + capsule.direction + ".");
                return new MapColliderShapeData(
                    MapColliderShapeKind.Capsule,
                    Q(capsule.center.x, MapColliderIdentity.PositionScale),
                    Q(capsule.center.y, MapColliderIdentity.PositionScale),
                    Q(capsule.center.z, MapColliderIdentity.PositionScale),
                    0, 0, 0,
                    Q(capsule.radius, MapColliderIdentity.PositionScale),
                    Q(capsule.height, MapColliderIdentity.PositionScale),
                    (byte)capsule.direction, false, 0, default);
            }
            if (collider.GetType() == typeof(MeshCollider))
            {
                var meshCollider = (MeshCollider)collider;
                if (meshCollider.sharedMesh == null)
                    throw new InvalidOperationException(
                        collider.name + ": MeshCollider has no source mesh.");
                return new MapColliderShapeData(
                    MapColliderShapeKind.Mesh,
                    0, 0, 0, 0, 0, 0, 0, 0, 0,
                    meshCollider.convex,
                    (int)meshCollider.cookingOptions,
                    ComputeMeshGeometryDigest(meshCollider.sharedMesh));
            }

            var terrainCollider = (TerrainCollider)collider;
            if (terrainCollider.terrainData == null)
                throw new InvalidOperationException(
                    collider.name + ": TerrainCollider has no TerrainData.");
            Vector3 size = terrainCollider.terrainData.size;
            return new MapColliderShapeData(
                MapColliderShapeKind.Terrain,
                0, 0, 0,
                Q(size.x, MapColliderIdentity.PositionScale),
                Q(size.y, MapColliderIdentity.PositionScale),
                Q(size.z, MapColliderIdentity.PositionScale),
                0, 0, 0, false, 0,
                ComputeTerrainGeometryDigest(terrainCollider.terrainData));
        }

        internal static MapPhysicsMaterialData CaptureMaterial(
            PhysicsMaterial material, string assetGuid)
        {
            if (material == null)
            {
                if (!string.IsNullOrEmpty(assetGuid))
                    throw new InvalidOperationException(
                        "A physics-material GUID was supplied for a collider with no material.");
                return default;
            }

            if (!TryParseGuid(assetGuid, out ulong a, out ulong b) ||
                (a == 0UL && b == 0UL))
                throw new InvalidOperationException(
                    "Assigned physics material '" + material.name +
                    "' has no stable 32-hex AssetDatabase GUID.");

            return new MapPhysicsMaterialData(
                true, a, b,
                Q(material.dynamicFriction, MicroScale),
                Q(material.staticFriction, MicroScale),
                Q(material.bounciness, MicroScale),
                (byte)material.frictionCombine,
                (byte)material.bounceCombine);
        }

        internal static ContentHash256 ComputeMeshGeometryDigest(Mesh mesh)
        {
            if (mesh == null) throw new ArgumentNullException(nameof(mesh));
            if (!mesh.isReadable)
                throw new InvalidOperationException(
                    "Mesh '" + mesh.name + "' is not readable; canonical source " +
                    "geometry cannot be inspected. Enable Read/Write for map collision meshes.");

            Vector3[] vertices = mesh.vertices;
            if (vertices == null || vertices.Length == 0)
                throw new InvalidOperationException(
                    "Mesh '" + mesh.name + "' has no source vertices.");
            if (mesh.subMeshCount <= 0)
                throw new InvalidOperationException(
                    "Mesh '" + mesh.name + "' has no submeshes.");

            using (var writer = new DigestWriter())
            {
                writer.Byte(1);
                writer.UInt((uint)vertices.Length);
                for (int i = 0; i < vertices.Length; i++)
                {
                    writer.Int(Q(vertices[i].x, MapColliderIdentity.PositionScale));
                    writer.Int(Q(vertices[i].y, MapColliderIdentity.PositionScale));
                    writer.Int(Q(vertices[i].z, MapColliderIdentity.PositionScale));
                }

                writer.UInt((uint)mesh.subMeshCount);
                for (int submesh = 0; submesh < mesh.subMeshCount; submesh++)
                {
                    MeshTopology topology = mesh.GetTopology(submesh);
                    if (topology != MeshTopology.Triangles)
                        throw new InvalidOperationException(
                            "Mesh '" + mesh.name + "' submesh " + submesh +
                            " uses unsupported topology " + topology +
                            "; MeshCollider geometry must be explicit triangles.");
                    int[] indices = mesh.GetIndices(submesh, true);
                    if (indices.Length == 0 || indices.Length % 3 != 0)
                        throw new InvalidOperationException(
                            "Mesh '" + mesh.name + "' submesh " + submesh +
                            " has an invalid triangle index count " + indices.Length + ".");
                    writer.Byte((byte)topology);
                    writer.UInt((uint)indices.Length);
                    for (int i = 0; i < indices.Length; i++)
                    {
                        if (indices[i] < 0 || indices[i] >= vertices.Length)
                            throw new InvalidOperationException(
                                "Mesh '" + mesh.name + "' contains an out-of-range index.");
                        writer.UInt((uint)indices[i]);
                    }
                }
                return writer.Finish();
            }
        }

        internal static ContentHash256 ComputeTerrainGeometryDigest(TerrainData terrain)
        {
            if (terrain == null) throw new ArgumentNullException(nameof(terrain));
            int resolution = terrain.heightmapResolution;
            if (resolution <= 1)
                throw new InvalidOperationException(
                    "TerrainData '" + terrain.name + "' has no usable heightmap.");

            float[,] heights = terrain.GetHeights(0, 0, resolution, resolution);
            int holesResolution = terrain.holesResolution;
            bool[,] holes = terrain.GetHoles(0, 0, holesResolution, holesResolution);
            Vector3 size = terrain.size;

            using (var writer = new DigestWriter())
            {
                writer.Byte(2);
                writer.UInt((uint)resolution);
                writer.Int(Q(size.x, MapColliderIdentity.PositionScale));
                writer.Int(Q(size.y, MapColliderIdentity.PositionScale));
                writer.Int(Q(size.z, MapColliderIdentity.PositionScale));
                for (int y = 0; y < resolution; y++)
                    for (int x = 0; x < resolution; x++)
                        writer.Int(Q(heights[y, x], MicroScale));

                writer.UInt((uint)holesResolution);
                for (int y = 0; y < holesResolution; y++)
                    for (int x = 0; x < holesResolution; x++)
                        writer.Byte(holes[y, x] ? (byte)1 : (byte)0);
                return writer.Finish();
            }
        }

        internal static bool IsZero(ContentHash256 hash) =>
            hash.A == 0UL && hash.B == 0UL && hash.C == 0UL && hash.D == 0UL;

        internal static int Q(float value, int scale)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
                throw new InvalidOperationException(
                    "Non-finite collider content cannot be quantized.");
            double scaled = Math.Round((double)value * scale, MidpointRounding.AwayFromZero);
            if (scaled > int.MaxValue || scaled < int.MinValue)
                throw new InvalidOperationException(
                    "Collider content " + value + " overflows the quantized range.");
            return (int)scaled;
        }

        static bool TryParseGuid(string guid, out ulong a, out ulong b)
        {
            a = 0UL;
            b = 0UL;
            return guid != null && guid.Length == 32 &&
                ulong.TryParse(guid.Substring(0, 16), NumberStyles.HexNumber,
                    CultureInfo.InvariantCulture, out a) &&
                ulong.TryParse(guid.Substring(16, 16), NumberStyles.HexNumber,
                    CultureInfo.InvariantCulture, out b);
        }

        sealed class DigestWriter : IDisposable
        {
            readonly SHA256 _sha = SHA256.Create();
            readonly byte[] _buffer = new byte[32768];
            int _count;
            bool _finished;

            public void Byte(byte value)
            {
                if (_count == _buffer.Length) Flush();
                _buffer[_count++] = value;
            }

            public void Int(int value) => UInt(unchecked((uint)value));

            public void UInt(uint value)
            {
                Byte((byte)value);
                Byte((byte)(value >> 8));
                Byte((byte)(value >> 16));
                Byte((byte)(value >> 24));
            }

            public ContentHash256 Finish()
            {
                if (_finished) throw new InvalidOperationException("Digest already finalized.");
                _finished = true;
                _sha.TransformFinalBlock(_buffer, 0, _count);
                byte[] digest = _sha.Hash;
                return new ContentHash256(
                    ReadUInt64(digest, 0), ReadUInt64(digest, 8),
                    ReadUInt64(digest, 16), ReadUInt64(digest, 24));
            }

            void Flush()
            {
                _sha.TransformBlock(_buffer, 0, _count, null, 0);
                _count = 0;
            }

            static ulong ReadUInt64(byte[] bytes, int offset)
            {
                ulong value = 0UL;
                for (int i = 0; i < 8; i++)
                    value |= (ulong)bytes[offset + i] << (i * 8);
                return value;
            }

            public void Dispose()
            {
                _sha.Dispose();
            }
        }
    }
}
