using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using Tarsiege.Simulation;
using UnityEngine;

namespace Tarsiege
{
    public readonly struct MapInitialPopulationSource
    {
        public readonly string StableSceneKey;
        public readonly GameObject GameObject;

        public MapInitialPopulationSource(string stableSceneKey, GameObject gameObject)
        {
            StableSceneKey = stableSceneKey;
            GameObject = gameObject;
        }
    }

    public readonly struct MapInitialPopulationRevisionEntry
    {
        public readonly int EntityCount;
        public readonly ContentHash256 CanonicalDigest;

        public MapInitialPopulationRevisionEntry(
            int entityCount, ContentHash256 canonicalDigest)
        {
            EntityCount = entityCount;
            CanonicalDigest = canonicalDigest;
        }

        public void ValidateOrThrow()
        {
            if (EntityCount <= 0)
                throw new InvalidOperationException(
                    "Map initial population must contain at least one entity.");
            if (MapColliderCanonicalizer.IsZero(CanonicalDigest))
                throw new InvalidOperationException(
                    "Map initial population has an empty canonical digest.");
        }
    }

    /// <summary>
    /// Canonical initial state of scene-authored simulation entities. Selection is
    /// explicit: every scene GameObject with Health is an initial entity. Rows sort by
    /// the same stable scene key used for SceneAuthoredEntityIds and encode identity,
    /// active/layer/transform, root gameplay-component composition, collision/body
    /// configuration, initial health/energy/team and archetype references.
    /// </summary>
    public static class MapInitialPopulationCanonicalizer
    {
        static readonly HashSet<string> PresentationRootComponents =
            new HashSet<string>(StringComparer.Ordinal)
            {
                "Tarsiege.SfxSourceTag",
                "Tarsiege.VehicleJetRig",
                "Tarsiege.SimulationUnity.SimColliderAuthoring",
            };

        public static ContentHash256 ComputeDigest(
            IReadOnlyList<MapInitialPopulationSource> sources,
            Func<UnityEngine.Object, uint> stableContentId,
            Func<PhysicsMaterial, string> physicsMaterialGuid)
        {
            byte[] bytes = Encode(sources, stableContentId, physicsMaterialGuid);
            using (SHA256 sha = SHA256.Create())
            {
                byte[] digest = sha.ComputeHash(bytes);
                return new ContentHash256(
                    ReadULong(digest, 0), ReadULong(digest, 8),
                    ReadULong(digest, 16), ReadULong(digest, 24));
            }
        }

        public static byte[] Encode(
            IReadOnlyList<MapInitialPopulationSource> sources,
            Func<UnityEngine.Object, uint> stableContentId,
            Func<PhysicsMaterial, string> physicsMaterialGuid)
        {
            if (sources == null) throw new ArgumentNullException(nameof(sources));
            if (stableContentId == null) throw new ArgumentNullException(nameof(stableContentId));
            if (physicsMaterialGuid == null)
                throw new ArgumentNullException(nameof(physicsMaterialGuid));
            if (sources.Count == 0)
                throw new InvalidOperationException("Map initial population is empty.");

            var sorted = new List<MapInitialPopulationSource>(sources);
            sorted.Sort((left, right) =>
                string.CompareOrdinal(left.StableSceneKey, right.StableSceneKey));

            var writer = new Writer();
            writer.Byte(1);
            writer.UInt((uint)sorted.Count);
            string previous = null;
            for (int i = 0; i < sorted.Count; i++)
            {
                MapInitialPopulationSource source = sorted[i];
                if (string.IsNullOrEmpty(source.StableSceneKey) ||
                    source.GameObject == null)
                    throw new InvalidOperationException(
                        "Initial population row has no stable scene key or GameObject.");
                if (string.Equals(previous, source.StableSceneKey, StringComparison.Ordinal))
                    throw new InvalidOperationException(
                        "Duplicate initial-population scene key " + source.StableSceneKey + ".");
                previous = source.StableSceneKey;

                GameObject go = source.GameObject;
                Health health = go.GetComponent<Health>();
                if (health == null)
                    throw new InvalidOperationException(
                        source.StableSceneKey + " is not a Health-owned scene entity.");

                writer.String(source.StableSceneKey);
                writer.ULong(SceneAuthoredEntityIds.Derive(source.StableSceneKey).Value);
                writer.Bool(go.activeInHierarchy);
                writer.Int(go.layer);
                writer.Vector3(go.transform.position);
                writer.Quaternion(go.transform.rotation);
                writer.Vector3(go.transform.lossyScale);

                var types = new List<string>();
                Component[] components = go.GetComponents<Component>();
                for (int c = 0; c < components.Length; c++)
                {
                    Component component = components[c];
                    if (component == null)
                        throw new InvalidOperationException(
                            source.StableSceneKey + " contains a missing script.");
                    if (component is Transform) continue;
                    string typeName = component.GetType().FullName;
                    if (!PresentationRootComponents.Contains(typeName))
                        types.Add(typeName);
                }
                types.Sort(StringComparer.Ordinal);
                writer.UInt((uint)types.Count);
                for (int c = 0; c < types.Count; c++) writer.String(types[c]);

                writer.Float(health.maxHealth);
                writer.Float(health.maxHealth); // initial Current is derived from maxHealth
                writer.Int((int)health.team);
                writer.Int((int)health.category);
                writer.Bool(health.destroyOnDeath);

                EnergyPool energy = go.GetComponent<EnergyPool>();
                writer.Bool(energy != null);
                if (energy != null)
                {
                    writer.Float(energy.capacity);
                    writer.Float(energy.capacity); // initial Value
                    writer.Float(energy.regenPerSecond);
                    writer.Float(energy.emptyRegenDelay);
                    writer.Float(energy.drainRegenDelay);
                    writer.Float(energy.regenMultiplier);
                }

                TargetableEntity targetable = go.GetComponent<TargetableEntity>();
                writer.Bool(targetable != null);
                if (targetable != null)
                {
                    writer.Int((int)targetable.team);
                    writer.Int((int)targetable.kind);
                    writer.Vector3(targetable.aimOffset);
                }

                PoweredObject powered = go.GetComponent<PoweredObject>();
                writer.Bool(powered != null);
                if (powered != null) writer.Int((int)powered.team);

                BaseTurret turret = go.GetComponent<BaseTurret>();
                writer.Bool(turret != null);
                if (turret != null)
                {
                    writer.Int((int)turret.team);
                    writer.UInt(ResolveId(turret.barrel, stableContentId));
                    WriteTransformReference(writer, go.transform, turret.yawPivot);
                    WriteTransformReference(writer, go.transform, turret.pitchPivot);
                    WriteTransformReference(writer, go.transform, turret.muzzle);
                }

                VehicleRoot vehicle = go.GetComponent<VehicleRoot>();
                writer.Bool(vehicle != null);
                if (vehicle != null)
                    writer.UInt(ResolveId(vehicle.def, stableContentId));

                TargetDummy dummy = go.GetComponent<TargetDummy>();
                writer.Bool(dummy != null);
                if (dummy != null)
                {
                    writer.Float(dummy.patrolSpeed);
                    writer.Float(dummy.reviveDelay);
                    Transform[] points = dummy.patrolPoints ?? Array.Empty<Transform>();
                    writer.UInt((uint)points.Length);
                    for (int p = 0; p < points.Length; p++)
                        WriteTransformReference(writer, go.transform, points[p]);
                }

                Collider[] colliders = go.GetComponents<Collider>();
                writer.UInt((uint)colliders.Length);
                for (int c = 0; c < colliders.Length; c++)
                    WriteCollider(writer, colliders[c], physicsMaterialGuid);

                Rigidbody body = go.GetComponent<Rigidbody>();
                writer.Bool(body != null);
                if (body != null)
                {
                    writer.Float(body.mass);
                    writer.Float(body.linearDamping);
                    writer.Float(body.angularDamping);
                    writer.Bool(body.useGravity);
                    writer.Bool(body.isKinematic);
                    writer.Bool(body.detectCollisions);
                    writer.Int((int)body.collisionDetectionMode);
                    writer.Int((int)body.constraints);
                }
            }
            return writer.ToArray();
        }

        static uint ResolveId(
            UnityEngine.Object asset, Func<UnityEngine.Object, uint> resolver)
        {
            if (asset == null) return 0U;
            uint id = resolver(asset);
            if (id == 0U)
                throw new InvalidOperationException(
                    asset.GetType().FullName + " '" + asset.name +
                    "' has no stable content id.");
            return id;
        }

static void WriteTransformReference(Writer writer, Transform root, Transform target)
        {
            writer.Bool(target != null);
            if (target == null) return;

            var segments = new List<int>();
            Transform current = target;
            while (current != null && current != root)
            {
                segments.Add(current.GetSiblingIndex());
                current = current.parent;
            }
            if (current == root)
            {
                segments.Reverse();
                writer.Bool(true);
                writer.UInt((uint)segments.Count);
                for (int i = 0; i < segments.Count; i++) writer.Int(segments[i]);
                Matrix4x4 local = root.worldToLocalMatrix * target.localToWorldMatrix;
                writer.Vector3(local.GetPosition());
                writer.Quaternion(local.rotation);
                writer.Vector3(local.lossyScale);
                return;
            }

            writer.Bool(false);
            var names = new List<string>();
            current = target;
            while (current != null)
            {
                names.Add(current.name + "#" + current.GetSiblingIndex());
                current = current.parent;
            }
            names.Reverse();
            writer.String("/" + string.Join("/", names));
            writer.Vector3(target.position);
            writer.Quaternion(target.rotation);
            writer.Vector3(target.lossyScale);
        }

        static void WriteCollider(
            Writer writer, Collider collider, Func<PhysicsMaterial, string> guid)
        {
            writer.String(collider.GetType().FullName);
            writer.Bool(collider.enabled);
            writer.Bool(collider.isTrigger);
            writer.Float(collider.contactOffset);
            writer.UInt(unchecked((uint)collider.includeLayers.value));
            writer.UInt(unchecked((uint)collider.excludeLayers.value));
            writer.Int(collider.layerOverridePriority);
            if (collider is CharacterController controller)
            {
                writer.Byte(1);
                writer.Vector3(controller.center);
                writer.Float(controller.radius);
                writer.Float(controller.height);
                writer.Float(controller.slopeLimit);
                writer.Float(controller.stepOffset);
                writer.Float(controller.skinWidth);
            }
            else
            {
                writer.Byte(2);
                MapColliderShapeData shape =
                    MapColliderCanonicalizer.CaptureShape(collider, false);
                writer.Byte((byte)shape.Kind);
                writer.Int(shape.CenterXMillimetres);
                writer.Int(shape.CenterYMillimetres);
                writer.Int(shape.CenterZMillimetres);
                writer.Int(shape.SizeXMillimetres);
                writer.Int(shape.SizeYMillimetres);
                writer.Int(shape.SizeZMillimetres);
                writer.Int(shape.RadiusMillimetres);
                writer.Int(shape.HeightMillimetres);
                writer.Byte(shape.CapsuleDirection);
                writer.Bool(shape.Convex);
                writer.Int(shape.CookingOptions);
                writer.ULong(shape.GeometryDigest.A);
                writer.ULong(shape.GeometryDigest.B);
                writer.ULong(shape.GeometryDigest.C);
                writer.ULong(shape.GeometryDigest.D);
            }
            string materialGuid = collider.sharedMaterial == null
                ? null : guid(collider.sharedMaterial);
            MapPhysicsMaterialData material =
                MapColliderCanonicalizer.CaptureMaterial(
                    collider.sharedMaterial, materialGuid);
            writer.Bool(material.IsAssigned);
            writer.ULong(material.IdentityA);
            writer.ULong(material.IdentityB);
            writer.Int(material.DynamicFrictionMicro);
            writer.Int(material.StaticFrictionMicro);
            writer.Int(material.BouncinessMicro);
            writer.Byte(material.FrictionCombine);
            writer.Byte(material.BounceCombine);
        }

        static ulong ReadULong(byte[] bytes, int offset)
        {
            ulong value = 0UL;
            for (int i = 0; i < 8; i++) value |= (ulong)bytes[offset + i] << (i * 8);
            return value;
        }

        sealed class Writer
        {
            readonly List<byte> _bytes = new List<byte>(4096);
            public void Byte(byte value) { _bytes.Add(value); }
            public void Bool(bool value) { Byte(value ? (byte)1 : (byte)0); }
            public void Int(int value) { UInt(unchecked((uint)value)); }
            public void UInt(uint value)
            {
                Byte((byte)value); Byte((byte)(value >> 8));
                Byte((byte)(value >> 16)); Byte((byte)(value >> 24));
            }
            public void ULong(ulong value) { UInt((uint)value); UInt((uint)(value >> 32)); }
            public void Float(float value)
            {
                if (float.IsNaN(value) || float.IsInfinity(value))
                    throw new InvalidOperationException(
                        "Non-finite initial-population content.");
                Int(BitConverter.SingleToInt32Bits(value));
            }
            public void Vector3(Vector3 value) { Float(value.x); Float(value.y); Float(value.z); }
            public void Quaternion(Quaternion value)
            {
                if (value.w < 0f)
                    value = new Quaternion(-value.x, -value.y, -value.z, -value.w);
                Float(value.x); Float(value.y); Float(value.z); Float(value.w);
            }
            public void String(string value)
            {
                byte[] bytes = Encoding.UTF8.GetBytes(value);
                UInt((uint)bytes.Length);
                _bytes.AddRange(bytes);
            }
            public byte[] ToArray() { return _bytes.ToArray(); }
        }
    }
}