using System;
using System.Collections.Generic;
using System.Text;
using Tarsiege.Simulation;
using Tarsiege.SimulationUnity;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Tarsiege
{
    /// <summary>
    /// One static map collider's permanent identity, explicit collision semantics,
    /// and already-quantized world transform: the unit manifest row 6101 hashes.
    ///
    /// <para>Quantization happens on the WRITE side (the forge) so the shipped table
    /// carries the integers that are hashed — no float re-rounding, no platform
    /// difference between the forge machine and a dedicated server.</para>
    /// </summary>
    public readonly struct MapColliderRevisionEntry
    {
        public readonly uint StableColliderId;
        public readonly byte ColliderClass;
        public readonly int GameplayLayer;
        public readonly bool GameObjectActiveInHierarchy;
        public readonly bool ColliderEnabled;
        public readonly bool IsTrigger;
        public readonly bool ProvidesContacts;
        public readonly bool HasModifiableContacts;
        public readonly int ContactOffsetMicro;
        public readonly uint IncludeLayers;
        public readonly uint ExcludeLayers;
        public readonly int LayerOverridePriority;
        public readonly MapColliderShapeData Shape;
        public readonly MapPhysicsMaterialData PhysicsMaterial;
        public readonly int PositionXMillimetres;
        public readonly int PositionYMillimetres;
        public readonly int PositionZMillimetres;
        public readonly int RotationXMicro;
        public readonly int RotationYMicro;
        public readonly int RotationZMicro;
        public readonly int RotationWMicro;
        public readonly int ScaleXMillimetres;
        public readonly int ScaleYMillimetres;
        public readonly int ScaleZMillimetres;

        public MapColliderRevisionEntry(
            uint stableColliderId,
            byte colliderClass,
            int gameplayLayer,
            bool gameObjectActiveInHierarchy,
            bool colliderEnabled,
            bool isTrigger,
            bool providesContacts,
            bool hasModifiableContacts,
            int contactOffsetMicro,
            uint includeLayers,
            uint excludeLayers,
            int layerOverridePriority,
            MapColliderShapeData shape,
            MapPhysicsMaterialData physicsMaterial,
            int positionXMillimetres,
            int positionYMillimetres,
            int positionZMillimetres,
            int rotationXMicro,
            int rotationYMicro,
            int rotationZMicro,
            int rotationWMicro,
            int scaleXMillimetres,
            int scaleYMillimetres,
            int scaleZMillimetres)
        {
            StableColliderId = stableColliderId;
            ColliderClass = colliderClass;
            GameplayLayer = gameplayLayer;
            GameObjectActiveInHierarchy = gameObjectActiveInHierarchy;
            ColliderEnabled = colliderEnabled;
            IsTrigger = isTrigger;
            ProvidesContacts = providesContacts;
            HasModifiableContacts = hasModifiableContacts;
            ContactOffsetMicro = contactOffsetMicro;
            IncludeLayers = includeLayers;
            ExcludeLayers = excludeLayers;
            LayerOverridePriority = layerOverridePriority;
            Shape = shape;
            PhysicsMaterial = physicsMaterial;
            PositionXMillimetres = positionXMillimetres;
            PositionYMillimetres = positionYMillimetres;
            PositionZMillimetres = positionZMillimetres;
            RotationXMicro = rotationXMicro;
            RotationYMicro = rotationYMicro;
            RotationZMicro = rotationZMicro;
            RotationWMicro = rotationWMicro;
            ScaleXMillimetres = scaleXMillimetres;
            ScaleYMillimetres = scaleYMillimetres;
            ScaleZMillimetres = scaleZMillimetres;
        }
        public void ValidateOrThrow()
        {
            if (StableColliderId == 0U)
                throw new InvalidOperationException(
                    "Map collider revision entry has no stable collider id.");
            if (ColliderClass != (byte)SimColliderClass.StaticLevel)
                throw new InvalidOperationException(
                    $"Map collider {StableColliderId} has non-static class {ColliderClass}.");
            if (GameplayLayer < 0 || GameplayLayer > 31)
                throw new InvalidOperationException(
                    $"Map collider {StableColliderId} has invalid gameplay layer {GameplayLayer}.");
            if (ContactOffsetMicro <= 0)
                throw new InvalidOperationException(
                    $"Map collider {StableColliderId} has invalid contact offset {ContactOffsetMicro}.");
            Shape.ValidateOrThrow(StableColliderId);
            PhysicsMaterial.ValidateOrThrow(StableColliderId);
        }
    }

    /// <summary>
    /// The permanent-identity rules for static map colliders: how an id is DERIVED
    /// from a scene key, how a transform is quantized, and how the authoring
    /// component is stamped. Manifest closure step 2.
    ///
    /// <para>This lives in Runtime rather than in the forge for two reasons. The
    /// asmdef ladder is <c>Simulation → Simulation.Unity → Runtime → Networking</c>
    /// and <c>Tarsiege.Editor</c> deliberately does NOT reference
    /// <c>Simulation.Unity</c>, so the forge cannot touch
    /// <see cref="SimColliderAuthoring"/> directly; and these rules are what the
    /// EditMode tests must pin, independent of an open scene.</para>
    ///
    /// <para>Nothing here runs inside a tick. It is composition-time content
    /// authoring, in the same class as <see cref="CanonicalManifestSource"/>.</para>
    /// </summary>
    public static class MapColliderIdentity
    {
        /// <summary>Millimetres per metre — the position/scale quantum.</summary>
        public const int PositionScale = 1000;

        /// <summary>Micro-units per unit quaternion component — the rotation quantum.</summary>
        public const int RotationScale = 1000000;

        /// <summary>
        /// FNV-1a 32-bit over the UTF-8 scene key, FOLDED INTO THE FORGE-AUTHORED HALF
        /// of the id space (bit 31 cleared — ADR-0007 R3). Deliberately a PURE FUNCTION
        /// of forged scene structure: re-running the forge on the same scene yields the
        /// same ids, and inserting an unrelated object does not renumber neighbours
        /// the way a counter would. Zero is remapped because zero means "no id".
        /// </summary>
        public static uint StableId(string sceneKey)
        {
            if (string.IsNullOrEmpty(sceneKey))
                throw new ArgumentException("Scene key is required.", nameof(sceneKey));

            const uint offset = 2166136261U;
            const uint prime = 16777619U;
            uint hash = offset;
            byte[] bytes = Encoding.UTF8.GetBytes(sceneKey);
            for (int i = 0; i < bytes.Length; i++)
            {
                hash ^= bytes[i];
                hash *= prime;
            }
            return SimColliderIdSpace.ToForgeAuthored(hash);
        }

        /// <summary>
        /// Deterministic depth-first walk yielding every GameObject that carries at
        /// least one collider, paired with its stable scene key. Duplicate sibling names
        /// are disambiguated by occurrence (<c>name#occurrence</c>), so a key never
        /// depends on an instance id or on enumeration luck.
        ///
        /// <para>It lives here, in Runtime, rather than in the forge because BOTH sides
        /// must derive the same key from the same scene: the forge stamps static
        /// identity with it at build time, and the session derives scene-authored entity
        /// ids with it at bind time (ADR-0007 R3). Two copies of this walk would be two
        /// definitions of "the same object".</para>
        /// </summary>
        public static IEnumerable<(string key, GameObject go)> EnumerateColliderObjects(
            Scene scene)
        {
            var stack = new Stack<(Transform t, string key)>();
            GameObject[] roots = scene.GetRootGameObjects();
            var rootNames = new Dictionary<string, int>(StringComparer.Ordinal);
            var rootKeys = new string[roots.Length];
            for (int i = 0; i < roots.Length; i++)
                rootKeys[i] = "/" + Segment(rootNames, roots[i].name);
            for (int i = roots.Length - 1; i >= 0; i--)
                stack.Push((roots[i].transform, rootKeys[i]));

            while (stack.Count > 0)
            {
                (Transform t, string key) = stack.Pop();
                if (t.GetComponent<Collider>() != null)
                    yield return (key, t.gameObject);

                var childNames = new Dictionary<string, int>(StringComparer.Ordinal);
                var childKeys = new string[t.childCount];
                for (int i = 0; i < t.childCount; i++)
                    childKeys[i] = key + "/" + Segment(childNames, t.GetChild(i).name);
                for (int i = t.childCount - 1; i >= 0; i--)
                    stack.Push((t.GetChild(i), childKeys[i]));
            }
        }

        static string Segment(Dictionary<string, int> seen, string name)
        {
            seen.TryGetValue(name, out int occurrence);
            seen[name] = occurrence + 1;
            return name + "#" + occurrence;
        }

        /// <summary>
        /// Stamps permanent identity onto one static map collider and returns its
        /// revision entry. Fails closed: an object carrying two colliders cannot be
        /// told apart by a hit, so it is a registration failure, not a guess.
        /// </summary>
        public static MapColliderRevisionEntry AuthorStaticLevel(
            GameObject target, uint stableColliderId, string physicsMaterialGuid = null)
        {
            if (target == null) throw new ArgumentNullException(nameof(target));
            if (stableColliderId == 0U)
                throw new ArgumentOutOfRangeException(nameof(stableColliderId));

            Collider[] colliders = target.GetComponents<Collider>();
            if (colliders.Length != 1)
                throw new InvalidOperationException(
                    target.name + ": expected exactly one Collider, found " +
                    colliders.Length + " — a stable id cannot address two shapes.");

            Collider collider = colliders[0];
            MapColliderCanonicalizer.ValidateSupportedPropertySurface(collider);

            SimColliderAuthoring authoring = target.GetComponent<SimColliderAuthoring>();
            if (authoring == null) authoring = target.AddComponent<SimColliderAuthoring>();
            authoring.Configure(stableColliderId, 0UL, SimColliderClass.StaticLevel);

            return CaptureStaticLevel(collider, stableColliderId, physicsMaterialGuid);
        }

        /// <summary>
        /// Captures every explicitly classified collision input for one static map
        /// collider without mutating its identity stamp.
        /// </summary>
        public static MapColliderRevisionEntry CaptureStaticLevel(
            Collider collider, uint stableColliderId, string physicsMaterialGuid = null)
        {
            if (collider == null) throw new ArgumentNullException(nameof(collider));
            if (stableColliderId == 0U)
                throw new ArgumentOutOfRangeException(nameof(stableColliderId));

            MapColliderCanonicalizer.ValidateSupportedPropertySurface(collider);
            Transform transform = collider.transform;
            Vector3 position = transform.position;
            Quaternion rotation = transform.rotation;
            Vector3 scale = transform.lossyScale;

            if (rotation.w < 0f)
                rotation = new Quaternion(
                    -rotation.x, -rotation.y, -rotation.z, -rotation.w);

            var entry = new MapColliderRevisionEntry(
                stableColliderId,
                (byte)SimColliderClass.StaticLevel,
                collider.gameObject.layer,
                collider.gameObject.activeInHierarchy,
                collider.enabled,
                collider.isTrigger,
                collider.providesContacts,
                collider.hasModifiableContacts,
                MapColliderCanonicalizer.Q(collider.contactOffset, RotationScale),
                unchecked((uint)collider.includeLayers.value),
                unchecked((uint)collider.excludeLayers.value),
                collider.layerOverridePriority,
                MapColliderCanonicalizer.CaptureShape(collider),
                MapColliderCanonicalizer.CaptureMaterial(
                    collider.sharedMaterial, physicsMaterialGuid),
                MapColliderCanonicalizer.Q(position.x, PositionScale),
                MapColliderCanonicalizer.Q(position.y, PositionScale),
                MapColliderCanonicalizer.Q(position.z, PositionScale),
                MapColliderCanonicalizer.Q(rotation.x, RotationScale),
                MapColliderCanonicalizer.Q(rotation.y, RotationScale),
                MapColliderCanonicalizer.Q(rotation.z, RotationScale),
                MapColliderCanonicalizer.Q(rotation.w, RotationScale),
                MapColliderCanonicalizer.Q(scale.x, PositionScale),
                MapColliderCanonicalizer.Q(scale.y, PositionScale),
                MapColliderCanonicalizer.Q(scale.z, PositionScale));
            entry.ValidateOrThrow();
            return entry;
        }


        /// <summary>Canonical source-mesh geometry digest used by row 6101.</summary>
        public static ContentHash256 MeshGeometryDigest(Mesh mesh) =>
            MapColliderCanonicalizer.ComputeMeshGeometryDigest(mesh);

        /// <summary>Canonical terrain height/hole geometry digest used by row 6101.</summary>
        public static ContentHash256 TerrainGeometryDigest(TerrainData terrain) =>
            MapColliderCanonicalizer.ComputeTerrainGeometryDigest(terrain);
    }
}
